using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering.Universal;

public class ManifoldPortal : MonoBehaviour
{
    [Header("Portal Configuration")]
    [SerializeField] private MeshRenderer screenRenderer;
    [SerializeField] private BoxCollider triggerCollider;
    [SerializeField] private float nearClipOffset = 0.02f;
    [SerializeField] private Color voidBackgroundColor = new Color(0.02f, 0.02f, 0.02f, 1f);
    [SerializeField] private float playerRadiusMargin = 0.42f;
    [SerializeField] private float playerHeight = 2.0f;

    [Header("Teleport Anti-Bounce")]
    [SerializeField] private float postTeleportCooldown = 0.25f;
    [SerializeField] private float reentryClearanceDistance = 0.65f;
    [SerializeField] private float minFloorExitBoost = 4.5f;

    [Header("Size Shifting & Backside")]
    [SerializeField] private bool prioritizeSizeShifting = true;
    [SerializeField] private bool resizePlayerOnCross = true;
    [SerializeField] private float minPlayerScale = 0.4f;
    [SerializeField] private float maxPlayerScale = 3.0f;

    [Header("Performance")]
    [Range(0.25f, 1.0f)]
    [SerializeField] private float renderResolutionScale = 0.7f;
    [SerializeField] private float maxPortalRenderDistance = 100f;

    [Header("Ground Portal & Boundary Streaming")]
    [SerializeField] private float groundBypassMaxHeight = 2.5f;
    [SerializeField] private float boundaryActivationDistance = 65f;
    [SerializeField] private float boundaryUnloadDistance = 80f;
    [SerializeField] private float boundaryFadeEndDistance = 45f;

    public ManifoldPortal LinkedPortal { get; private set; }
    public Vector2 PortalSize { get; private set; } = Vector2.one;
    public bool IsBoundaryPortal { get; private set; }

    private List<Vector3Int> _frameVoxels;
    private Camera _portalCamera;
    private RenderTexture _renderTexture;
    private Material _portalMaterialInstance;

    private MomentumPlayerController _trackedPlayer;
    private PlayerCharacterVisuals _trackedVisuals;
    private bool _isBypassingDesert;
    private float _previousSideDot;
    private float _teleportCooldown;
    private bool _awaitingExitClearance;
    private float _exitClearanceSign;

    private static readonly int MainTexId = Shader.PropertyToID("_MainTex");
    private static readonly int IsBoundaryId = Shader.PropertyToID("_IsBoundary");
    private static readonly int FadeAlphaId = Shader.PropertyToID("_FadeAlpha");
    private static readonly int ExitApertureScaleId = Shader.PropertyToID("_ExitApertureScale");
    private static readonly int ViewingBacksideId = Shader.PropertyToID("_ViewingBackside");

    private bool IsHorizontalPortal => Mathf.Abs(transform.forward.y) > 0.5f;

    private bool ShouldBypassDesert =>
        !IsBoundaryPortal && IsHorizontalPortal && transform.position.y <= groundBypassMaxHeight;

    public void Initialize(Vector3 center, Quaternion rotation, Vector2 size, Shader portalShader, List<Vector3Int> frameVoxels = null, bool isBoundary = false)
    {
        PortalSize = size;
        IsBoundaryPortal = isBoundary;
        _frameVoxels = frameVoxels;

        transform.position = center;
        transform.rotation = rotation;
        transform.localScale = Vector3.one;

        if (screenRenderer != null)
        {
            screenRenderer.transform.localScale = new Vector3(size.x, size.y, 0.01f);
            screenRenderer.transform.localPosition = Vector3.zero;

            _portalMaterialInstance = new Material(portalShader);
            _portalMaterialInstance.SetFloat(IsBoundaryId, isBoundary ? 1f : 0f);
            _portalMaterialInstance.SetFloat(FadeAlphaId, isBoundary ? 0f : 1f);
            _portalMaterialInstance.SetVector(ExitApertureScaleId, new Vector4(1f, 1f, 0f, 0f));
            screenRenderer.sharedMaterial = _portalMaterialInstance;

            screenRenderer.enabled = !isBoundary;
        }

        if (triggerCollider != null)
        {
            triggerCollider.isTrigger = true;
            float inset = isBoundary ? 0.99f : 0.98f;
            float depth = isBoundary ? 2.5f : (IsHorizontalPortal ? 4.0f : 2.4f);
            triggerCollider.size = new Vector3(size.x * inset, size.y * inset, depth);
        }

        SetupPortalCamera();

        if (PortalManager.Instance != null)
            PortalManager.Instance.RegisterPortal(this);
    }

    public void LinkTo(ManifoldPortal other)
    {
        LinkedPortal = other;
        UpdateExitApertureShaderParams();
    }

    public float GetUniformScaleFactorPublic() => GetUniformScaleFactor();

    public float GetApproachSideSign()
    {
        if (_awaitingExitClearance)
            return _exitClearanceSign;

        return _previousSideDot >= 0f ? 1f : -1f;
    }

    private float GetUniformScaleFactor()
    {
        if (IsBoundaryPortal || !prioritizeSizeShifting || LinkedPortal == null)
            return 1f;

        float scaleX = LinkedPortal.PortalSize.x / Mathf.Max(0.01f, PortalSize.x);
        float scaleY = LinkedPortal.PortalSize.y / Mathf.Max(0.01f, PortalSize.y);

        return Mathf.Max(scaleX, scaleY);
    }

    private void UpdateExitApertureShaderParams()
    {
        if (_portalMaterialInstance == null || LinkedPortal == null || IsBoundaryPortal)
            return;

        float s = GetUniformScaleFactor();
        float apX = Mathf.Clamp01(LinkedPortal.PortalSize.x / Mathf.Max(0.01f, PortalSize.x * s));
        float apY = Mathf.Clamp01(LinkedPortal.PortalSize.y / Mathf.Max(0.01f, PortalSize.y * s));

        _portalMaterialInstance.SetVector(ExitApertureScaleId, new Vector4(apX, apY, 0f, 0f));
    }

    public Vector3 TransformPointToLinked(Vector3 worldPoint)
    {
        if (LinkedPortal == null) return worldPoint;
        float s = GetUniformScaleFactor();
        Vector3 localPos = Quaternion.Inverse(transform.rotation) * (worldPoint - transform.position);
        Vector3 mappedLocalPos = new Vector3(-localPos.x * s, localPos.y * s, -localPos.z * s);
        return LinkedPortal.transform.position + LinkedPortal.transform.rotation * mappedLocalPos;
    }

    public Vector3 TransformDirectionToLinked(Vector3 worldDirection)
    {
        if (LinkedPortal == null) return worldDirection;
        Quaternion rotDelta = LinkedPortal.transform.rotation * Quaternion.Euler(0f, 180f, 0f) * Quaternion.Inverse(transform.rotation);
        return (rotDelta * worldDirection).normalized;
    }

    public Quaternion TransformRotationToLinked(Quaternion worldRotation)
    {
        if (LinkedPortal == null) return worldRotation;
        Quaternion rotDelta = LinkedPortal.transform.rotation * Quaternion.Euler(0f, 180f, 0f) * Quaternion.Inverse(transform.rotation);
        return rotDelta * worldRotation;
    }

    public bool RaycastPortalPlane(Ray ray, float maxDistance, out float hitDist, out Vector3 hitPoint)
    {
        hitDist = 0f;
        hitPoint = Vector3.zero;
        if (LinkedPortal == null) return false;

        Plane plane = new Plane(transform.forward, transform.position);
        if (!plane.Raycast(ray, out float enter) || enter <= 0.001f || enter > maxDistance)
            return false;

        Vector3 pt = ray.GetPoint(enter);
        Vector3 localPt = Quaternion.Inverse(transform.rotation) * (pt - transform.position);

        if (Mathf.Abs(localPt.x) <= PortalSize.x * 0.5f && Mathf.Abs(localPt.y) <= PortalSize.y * 0.5f)
        {
            hitDist = enter;
            hitPoint = pt;
            return true;
        }

        return false;
    }

    public void NotifyPlayerExitedHere(MomentumPlayerController player, float exitSideSign)
    {
        _trackedPlayer = player;
        _teleportCooldown = postTeleportCooldown;
        _awaitingExitClearance = true;
        _exitClearanceSign = exitSideSign;
        _previousSideDot = GetSignedDistance(GetTrackingPoint(player));

        if (!IsBoundaryPortal)
        {
            _trackedVisuals = player.GetComponentInChildren<PlayerCharacterVisuals>();
            if (_trackedVisuals != null)
                _trackedVisuals.SetActivePortalProxy(this);
        }

        if (ShouldBypassDesert && !_isBypassingDesert)
        {
            _isBypassingDesert = true;
            player.SetDesertCollisionBypass(true);
        }
    }

    private void SetupPortalCamera()
    {
        GameObject camObj = new GameObject($"{name}_PortalCam");
        camObj.transform.SetParent(transform, false);
        _portalCamera = camObj.AddComponent<Camera>();
        _portalCamera.enabled = false;

        UniversalAdditionalCameraData urpData = _portalCamera.GetUniversalAdditionalCameraData();
        urpData.renderPostProcessing = false;
        urpData.requiresDepthOption = CameraOverrideOption.Off;
        urpData.requiresColorOption = CameraOverrideOption.Off;
        urpData.renderShadows = false;
    }

    private void EnsureRenderTextureMatchesCamera(Camera mainCam)
    {
        int targetW = Mathf.Max(64, Mathf.RoundToInt(mainCam.pixelWidth * renderResolutionScale));
        int targetH = Mathf.Max(64, Mathf.RoundToInt(mainCam.pixelHeight * renderResolutionScale));

        if (_renderTexture != null && _renderTexture.width == targetW && _renderTexture.height == targetH)
            return;

        ReleaseRenderTexture();

        _renderTexture = new RenderTexture(targetW, targetH, 16, RenderTextureFormat.Default);
        _renderTexture.Create();

        _portalCamera.targetTexture = _renderTexture;
        if (_portalMaterialInstance != null)
            _portalMaterialInstance.SetTexture(MainTexId, _renderTexture);
    }

    private void ReleaseRenderTexture()
    {
        if (_portalCamera != null)
            _portalCamera.targetTexture = null;

        if (_renderTexture != null)
        {
            _renderTexture.Release();
            Destroy(_renderTexture);
            _renderTexture = null;
        }
    }

    private void Update()
    {
        if (_teleportCooldown > 0f)
            _teleportCooldown -= Time.deltaTime;

        if (!IsBoundaryPortal && _frameVoxels != null && VoxelWorldManager.Instance != null)
        {
            foreach (Vector3Int voxel in _frameVoxels)
            {
                if (!VoxelWorldManager.Instance.HasVoxel(voxel))
                {
                    DestroyPortalPair();
                    return;
                }
            }
        }
    }

    /// <summary>
    /// Pass 1 (called by PortalManager.LateUpdate): Evaluates plane crossings and performs teleports.
    /// </summary>
    public void TickTeleportTracking()
    {
        if (LinkedPortal == null || _trackedPlayer == null)
            return;

        Vector3 trackPos = GetTrackingPoint(_trackedPlayer);
        float currentDot = GetSignedDistance(trackPos);

        if (_awaitingExitClearance)
        {
            _previousSideDot = currentDot;
            float requiredClearance = reentryClearanceDistance * _trackedPlayer.CurrentScale;

            if (_teleportCooldown <= 0f && (currentDot * _exitClearanceSign) >= requiredClearance)
                _awaitingExitClearance = false;

            return;
        }

        if (_teleportCooldown <= 0f)
        {
            if ((_previousSideDot > 0f && currentDot <= 0f) || (_previousSideDot < 0f && currentDot >= 0f))
            {
                // Confirm the camera actually crossed inside the portal opening, not the outer trigger margin
                Vector3 localPt = Quaternion.Inverse(transform.rotation) * (trackPos - transform.position);
                if (Mathf.Abs(localPt.x) <= PortalSize.x * 0.55f && Mathf.Abs(localPt.y) <= PortalSize.y * 0.55f)
                {
                    TeleportPlayer(_trackedPlayer);
                    return;
                }
            }
        }

        _previousSideDot = currentDot;
    }

    /// <summary>
    /// Pass 2 (called by PortalManager.LateUpdate): Renders the portal view using the final post-teleport camera pose.
    /// </summary>
    public void RenderPortalIfVisible(Camera mainCam)
    {
        if (mainCam == null || LinkedPortal == null || _portalCamera == null || screenRenderer == null)
            return;

        float signedCamDist = GetSignedDistance(mainCam.transform.position);

        if (IsBoundaryPortal)
        {
            float distToWall = Mathf.Abs(signedCamDist);

            if (distToWall > boundaryActivationDistance)
            {
                screenRenderer.enabled = false;
                if (distToWall > boundaryUnloadDistance && _renderTexture != null)
                    ReleaseRenderTexture();
                return;
            }

            screenRenderer.enabled = true;
            float fadeAlpha = Mathf.InverseLerp(boundaryActivationDistance, boundaryFadeEndDistance, distToWall);
            if (_portalMaterialInstance != null)
                _portalMaterialInstance.SetFloat(FadeAlphaId, fadeAlpha);
        }
        else
        {
            if (Vector3.Distance(mainCam.transform.position, transform.position) > maxPortalRenderDistance)
                return;

            if (_portalMaterialInstance != null)
                _portalMaterialInstance.SetFloat(ViewingBacksideId, signedCamDist < 0f ? 1f : 0f);
        }

        bool isNearPlane = ProtectScreenFromClipping(mainCam, signedCamDist);

        // Never frustum-cull a portal the camera is actively stepping through
        if (!isNearPlane && !IsVisibleFrom(screenRenderer, mainCam))
            return;

        if (_trackedVisuals != null)
            _trackedVisuals.SyncPortalProxy();

        RenderPortalView(mainCam);
    }

    public void RefreshVisualsAfterTeleport(Camera mainCam)
    {
        RenderPortalIfVisible(mainCam);
    }

    private bool ProtectScreenFromClipping(Camera mainCam, float signedDist)
    {
        float halfHeight = mainCam.nearClipPlane * Mathf.Tan(mainCam.fieldOfView * 0.5f * Mathf.Deg2Rad);
        float halfWidth = halfHeight * mainCam.aspect;
        float nearClipCornerDist = new Vector3(halfWidth, halfHeight, mainCam.nearClipPlane).magnitude;
        float thickness = nearClipCornerDist + 0.08f;

        Transform screenT = screenRenderer.transform;

        if (Mathf.Abs(signedDist) < thickness + 0.8f)
        {
            bool camOnPositiveSide = signedDist >= 0f;
            screenT.localScale = new Vector3(PortalSize.x, PortalSize.y, thickness);
            screenT.localPosition = Vector3.forward * (thickness * (camOnPositiveSide ? -0.5f : 0.5f));
            return true;
        }

        screenT.localScale = new Vector3(PortalSize.x, PortalSize.y, 0.01f);
        screenT.localPosition = Vector3.zero;
        return false;
    }

    private void RenderPortalView(Camera mainCam)
    {
        EnsureRenderTextureMatchesCamera(mainCam);

        float s = GetUniformScaleFactor();

        _portalCamera.fieldOfView = mainCam.fieldOfView;
        _portalCamera.aspect = mainCam.aspect;
        _portalCamera.nearClipPlane = Mathf.Max(0.01f, mainCam.nearClipPlane * s);
        _portalCamera.farClipPlane = mainCam.farClipPlane * Mathf.Max(1f, s);
        _portalCamera.clearFlags = CameraClearFlags.SolidColor;
        _portalCamera.backgroundColor = voidBackgroundColor;
        _portalCamera.cullingMask = mainCam.cullingMask;

        int bodyLayer = LayerMask.NameToLayer("PlayerBody");
        if (bodyLayer >= 0)
            _portalCamera.cullingMask |= (1 << bodyLayer);

        Vector3 localCamPos = Quaternion.Inverse(transform.rotation) * (mainCam.transform.position - transform.position);
        Quaternion rotDelta = LinkedPortal.transform.rotation * Quaternion.Euler(0f, 180f, 0f) * Quaternion.Inverse(transform.rotation);
        Vector3 mappedLocalPos = new Vector3(-localCamPos.x * s, localCamPos.y * s, -localCamPos.z * s);

        _portalCamera.transform.position = LinkedPortal.transform.position + LinkedPortal.transform.rotation * mappedLocalPos;
        _portalCamera.transform.rotation = rotDelta * mainCam.transform.rotation;

        _portalCamera.projectionMatrix = mainCam.projectionMatrix;
        ApplyObliqueClippingPlane();

        bool exitWasEnabled = LinkedPortal.screenRenderer != null && LinkedPortal.screenRenderer.enabled;
        if (exitWasEnabled)
            LinkedPortal.screenRenderer.enabled = false;

        // Prevent the portal camera positioned at the exit from rendering the inside of the straddling proxy's head
        bool hideProxyForThisCam = _trackedVisuals != null;
        if (hideProxyForThisCam)
            _trackedVisuals.SetProxyTemporarilyHidden(true);

        _portalCamera.Render();

        if (hideProxyForThisCam)
            _trackedVisuals.SetProxyTemporarilyHidden(false);

        if (exitWasEnabled)
            LinkedPortal.screenRenderer.enabled = true;
    }

    private void ApplyObliqueClippingPlane()
    {
        Transform clipPlane = LinkedPortal.transform;
        int dot = System.Math.Sign(Vector3.Dot(clipPlane.forward, clipPlane.position - _portalCamera.transform.position));
        if (dot == 0) return;

        Vector3 viewNormal = clipPlane.forward * dot;
        Vector3 shiftedClipPos = clipPlane.position + viewNormal * nearClipOffset;

        Vector3 camSpacePos = _portalCamera.worldToCameraMatrix.MultiplyPoint(shiftedClipPos);
        Vector3 camSpaceNormal = _portalCamera.worldToCameraMatrix.MultiplyVector(viewNormal).normalized;
        float camSpaceDist = -Vector3.Dot(camSpacePos, camSpaceNormal);

        // Clamp distance instead of skipping when close to the plane so behind-wall geometry never flashes in
        if (camSpaceNormal.z < -0.05f && camSpaceDist < 0.02f)
        {
            float safeDist = Mathf.Min(camSpaceDist, -0.015f);
            Vector4 clipPlaneCameraSpace = new Vector4(camSpaceNormal.x, camSpaceNormal.y, camSpaceNormal.z, safeDist);
            _portalCamera.projectionMatrix = _portalCamera.CalculateObliqueMatrix(clipPlaneCameraSpace);
        }
    }

    private Vector3 GetTrackingPoint(MomentumPlayerController player)
    {
        return player.CameraTransform != null
            ? player.CameraTransform.position
            : player.transform.position + Vector3.up * (0.85f * player.CurrentScale);
    }

    private void OnTriggerEnter(Collider other)
    {
        TryTrackPlayer(other);
    }

    private void OnTriggerStay(Collider other)
    {
        if (_trackedPlayer == null && _teleportCooldown <= 0f)
            TryTrackPlayer(other);
    }

    private void TryTrackPlayer(Collider other)
    {
        if (LinkedPortal == null || !other.CompareTag("Player")) return;

        if (other.TryGetComponent(out MomentumPlayerController player))
        {
            _trackedPlayer = player;
            _awaitingExitClearance = false;
            _previousSideDot = GetSignedDistance(GetTrackingPoint(player));

            if (!IsBoundaryPortal)
            {
                _trackedVisuals = player.GetComponentInChildren<PlayerCharacterVisuals>();
                if (_trackedVisuals != null)
                    _trackedVisuals.SetActivePortalProxy(this);
            }

            if (ShouldBypassDesert && !_isBypassingDesert)
            {
                _isBypassingDesert = true;
                player.SetDesertCollisionBypass(true);
            }
        }
    }

    private void OnTriggerExit(Collider other)
    {
        if (other.CompareTag("Player"))
            ClearTrackedPlayer();
    }

    private void ClearTrackedPlayer()
    {
        if (_trackedVisuals != null)
        {
            _trackedVisuals.SetActivePortalProxy(null);
            _trackedVisuals = null;
        }

        if (_isBypassingDesert && _trackedPlayer != null)
        {
            _trackedPlayer.SetDesertCollisionBypass(false);
        }
        _isBypassingDesert = false;
        _awaitingExitClearance = false;
        _trackedPlayer = null;
    }

    private float GetSignedDistance(Vector3 worldPoint)
    {
        return Vector3.Dot(transform.forward, worldPoint - transform.position);
    }

    private void TeleportPlayer(MomentumPlayerController player)
    {
        float s = GetUniformScaleFactor();
        Quaternion rotDelta = LinkedPortal.transform.rotation * Quaternion.Euler(0f, 180f, 0f) * Quaternion.Inverse(transform.rotation);

        float exitSign = _previousSideDot >= 0f ? 1f : -1f;
        Vector3 exitOutwardDir = LinkedPortal.transform.forward * exitSign;

        float targetScale = (resizePlayerOnCross && !IsBoundaryPortal)
            ? Mathf.Clamp(player.CurrentScale * s, minPlayerScale, maxPlayerScale)
            : player.CurrentScale;

        Vector3 localPos = Quaternion.Inverse(transform.rotation) * (player.transform.position - transform.position);
        Vector3 mappedLocalPos = new Vector3(-localPos.x * s, localPos.y * s, -localPos.z * s);

        bool exitIsHorizontal = LinkedPortal.IsHorizontalPortal;
        bool exitingUpwardOutOfFloor = !IsBoundaryPortal && exitIsHorizontal && exitOutwardDir.y > 0.5f;

        if (!IsBoundaryPortal)
        {
            float scaledRadius = playerRadiusMargin * targetScale;
            float scaledHeight = playerHeight * targetScale;

            float maxHalfX = Mathf.Max(0f, LinkedPortal.PortalSize.x * 0.5f - scaledRadius);
            mappedLocalPos.x = Mathf.Clamp(mappedLocalPos.x, -maxHalfX, maxHalfX);

            if (exitIsHorizontal)
            {
                float maxHalfY = Mathf.Max(0f, LinkedPortal.PortalSize.y * 0.5f - scaledRadius);
                mappedLocalPos.y = Mathf.Clamp(mappedLocalPos.y, -maxHalfY, maxHalfY);

                if (exitingUpwardOutOfFloor)
                    mappedLocalPos.z = exitSign * Mathf.Max(Mathf.Abs(mappedLocalPos.z), 0.12f * targetScale);
            }
            else
            {
                float minY = -LinkedPortal.PortalSize.y * 0.5f;
                float maxY = Mathf.Max(minY, LinkedPortal.PortalSize.y * 0.5f - scaledHeight);
                mappedLocalPos.y = Mathf.Clamp(mappedLocalPos.y, minY, maxY);
            }
        }

        Vector3 newWorldPos = LinkedPortal.transform.position + LinkedPortal.transform.rotation * mappedLocalPos;
        if (!IsBoundaryPortal && !exitingUpwardOutOfFloor)
            newWorldPos += exitOutwardDir * (0.06f * targetScale);

        if (!exitIsHorizontal && ToroidalDesertGenerator.Instance != null)
        {
            float sandY = ToroidalDesertGenerator.Instance.SampleDuneHeight(newWorldPos.x, newWorldPos.z);
            if (newWorldPos.y < sandY + 0.05f)
                newWorldPos.y = sandY + 0.05f;
        }

        float velScale = resizePlayerOnCross ? Mathf.Clamp(s, 0.5f, 2.0f) : 1f;
        Vector3 newVelocity = rotDelta * player.Body.linearVelocity * velScale;

        if (exitingUpwardOutOfFloor && newVelocity.y < minFloorExitBoost)
            newVelocity.y = minFloorExitBoost;

        Quaternion newCameraRot = rotDelta * player.CameraTransform.rotation;
        Vector3 newLookForward = newCameraRot * Vector3.forward;

        _teleportCooldown = postTeleportCooldown;
        ClearTrackedPlayer();

        // Match the exact rendered portal camera orientation on cross; MomentumPlayerController smoothly recovers roll to 0
        player.TeleportThroughPortal(newWorldPos, newVelocity, newLookForward, targetScale, preserveCameraOrientation: false, exactCameraRotation: newCameraRot);
        Physics.SyncTransforms();

        PlayerCharacterVisuals visuals = player.GetComponentInChildren<PlayerCharacterVisuals>();
        if (visuals != null)
            visuals.SnapRotationToYaw();

        // Lock return teleportation on the exit portal until the player moves clear of the exit plane
        LinkedPortal.NotifyPlayerExitedHere(player, exitSign);

        if (visuals != null)
            visuals.SyncPortalProxy();
    }

    private bool IsVisibleFrom(Renderer rend, Camera cam)
    {
        Plane[] planes = GeometryUtility.CalculateFrustumPlanes(cam);
        return GeometryUtility.TestPlanesAABB(planes, rend.bounds);
    }

    public void DestroyPortalPair()
    {
        ClearTrackedPlayer();
        if (LinkedPortal != null)
        {
            ManifoldPortal partner = LinkedPortal;
            LinkedPortal = null;
            partner.LinkedPortal = null;
            Destroy(partner.gameObject);
        }
        Destroy(gameObject);
    }

    private void OnDestroy()
    {
        if (PortalManager.Instance != null)
            PortalManager.Instance.UnregisterPortal(this);

        ClearTrackedPlayer();
        ReleaseRenderTexture();
        if (_portalMaterialInstance != null)
            Destroy(_portalMaterialInstance);
    }
}