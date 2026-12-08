using System.Collections.Generic;
using UnityEngine;

public class PlayerCharacterVisuals : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private MomentumPlayerController playerController;
    [SerializeField] private Transform modelRoot;       // Parent transform holding your .fbx
    [SerializeField] private Animator animator;

    [Header("Animation Settings")]
    [SerializeField] private float turnSmoothSpeed = 14f;
    [SerializeField] private float animDampTime = 0.08f;
    [SerializeField] private float maxWalkSpeedRef = 7.5f;
    [SerializeField] private float modelYawOffset = 0f; // Set to 180 if your .fbx faces backwards

    [Header("First-Person Camera Visibility")]
    [Tooltip("If assigned, sets the .fbx hierarchy to this layer so Main Camera can cull it while Portal Cameras still render your body.")]
    [SerializeField] private string playerBodyLayerName = "PlayerBody";

    [Header("Dual Portal Proxy & Oblique Clipping")]
    [SerializeField] private Shader proxyClipShader;
    [SerializeField] private float proxyClipInset = 0f;
    [SerializeField] private float minProxyScale = 0.4f;
    [SerializeField] private float maxProxyScale = 3.0f;

    private Vector3 _baseModelLocalScale = Vector3.one;
    private Quaternion _baseModelLocalRotation = Quaternion.identity;
    private GameObject _proxyRoot;
    private Transform[] _sourceBones;
    private Transform[] _proxyBones;
    private readonly List<Material> _mainClipMaterials = new List<Material>();
    private readonly List<Material> _proxyClipMaterials = new List<Material>();
    private ManifoldPortal _activePortal;

    private static readonly Vector4 UnclippedPlane = new Vector4(0f, 1f, 0f, 100000f);

    private static readonly int SpeedHash = Animator.StringToHash("Speed");
    private static readonly int GroundedHash = Animator.StringToHash("IsGrounded");
    private static readonly int ClipPlaneId = Shader.PropertyToID("_ClipPlane");
    private static readonly int BaseMapId = Shader.PropertyToID("_BaseMap");
    private static readonly int MainTexId = Shader.PropertyToID("_MainTex");
    private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    private static readonly int ColorId = Shader.PropertyToID("_Color");

    private void Awake()
    {
        if (playerController == null)
            playerController = GetComponentInParent<MomentumPlayerController>();

        if (modelRoot == null)
            modelRoot = transform;

        if (animator == null)
            animator = modelRoot.GetComponentInChildren<Animator>();

        if (proxyClipShader == null)
            proxyClipShader = Shader.Find("BlackSquare/PortalProxyClip");

        _baseModelLocalScale = modelRoot.localScale;
        _baseModelLocalRotation = modelRoot.localRotation;

        if (animator != null)
            animator.applyRootMotion = false;

        int bodyLayer = LayerMask.NameToLayer(playerBodyLayerName);
        if (bodyLayer >= 0)
            SetLayerRecursively(modelRoot.gameObject, bodyLayer);

        if (modelRoot == transform)
            Debug.LogWarning("PlayerCharacterVisuals: Assign a child ModelRoot instead of the Player root!");

        EnableOffscreenRendering(modelRoot.gameObject);

        // Clone the proxy BEFORE swapping the main model's materials so we read original textures/colors once
        CreatePortalProxy();
        AssignClipMaterials(modelRoot.gameObject, _mainClipMaterials);
        SetClipPlane(_mainClipMaterials, UnclippedPlane);
    }

    private void LateUpdate()
    {
        if (playerController == null || modelRoot == null)
            return;

        // 1. Rotate strictly around local Y while preserving any .fbx import rotation
        Quaternion targetLocalRot = Quaternion.Euler(0f, playerController.Yaw + modelYawOffset, 0f) * _baseModelLocalRotation;
        modelRoot.localRotation = Quaternion.Slerp(
            modelRoot.localRotation,
            targetLocalRot,
            1f - Mathf.Exp(-turnSmoothSpeed * Time.deltaTime)
        );

        // 2. Scaling: uniform when bigger (>= 1x), vertically squished only when smaller (< 1x)
        float s = Mathf.Max(0.05f, playerController.CurrentScale);
        if (s < 1f)
        {
            modelRoot.localScale = new Vector3(
                _baseModelLocalScale.x / s,
                _baseModelLocalScale.y,
                _baseModelLocalScale.z / s
            );
        }
        else
        {
            modelRoot.localScale = _baseModelLocalScale;
        }

        // 3. Drive Mixamo Animator parameters
        if (animator != null)
        {
            float normalizedSpeed = Mathf.Clamp01(playerController.HorizontalSpeed / Mathf.Max(0.1f, maxWalkSpeedRef));
            animator.SetFloat(SpeedHash, normalizedSpeed, animDampTime, Time.deltaTime);
            animator.SetBool(GroundedHash, playerController.IsGrounded);
        }

        // 4. Keep both the real body and straddling portal proxy synced and obliquely clipped
        SyncPortalProxy();
    }

    public void SnapRotationToYaw()
    {
        if (playerController == null || modelRoot == null) return;
        modelRoot.localRotation = Quaternion.Euler(0f, playerController.Yaw + modelYawOffset, 0f) * _baseModelLocalRotation;
    }

    public void SetProxyTemporarilyHidden(bool hidden)
    {
        if (_proxyRoot == null) return;
        bool shouldShow = !hidden && _activePortal != null && _activePortal.LinkedPortal != null;
        if (_proxyRoot.activeSelf != shouldShow)
            _proxyRoot.SetActive(shouldShow);
    }

    public void SetActivePortalProxy(ManifoldPortal portal)
    {
        _activePortal = portal;

        bool hasPortal = portal != null && portal.LinkedPortal != null;
        if (_proxyRoot != null)
            _proxyRoot.SetActive(hasPortal);

        if (hasPortal)
            SyncPortalProxy();
        else
            SetClipPlane(_mainClipMaterials, UnclippedPlane);
    }

    public void SyncPortalProxy()
    {
        if (_activePortal == null || _activePortal.LinkedPortal == null)
        {
            if (_proxyRoot != null && _proxyRoot.activeSelf)
                _proxyRoot.SetActive(false);

            SetClipPlane(_mainClipMaterials, UnclippedPlane);
            return;
        }

        // Use the portal's camera-locked approach side so feet crossing early never flip the clip planes
        float entrySign = _activePortal.GetApproachSideSign();

        // 1. Clip the REAL body so anything that has already crossed the entry plane is sliced off
        Vector3 entryKeepNormal = _activePortal.transform.forward * entrySign;
        Vector3 entryPlanePoint = _activePortal.transform.position - entryKeepNormal * proxyClipInset;
        Vector4 entryClipPlane = new Vector4(
            entryKeepNormal.x,
            entryKeepNormal.y,
            entryKeepNormal.z,
            -Vector3.Dot(entryKeepNormal, entryPlanePoint)
        );
        SetClipPlane(_mainClipMaterials, entryClipPlane);

        if (_proxyRoot == null) return;

        if (!_proxyRoot.activeSelf)
            _proxyRoot.SetActive(true);

        // 2. Copy exact animated bone poses from the live skeleton
        int count = Mathf.Min(_sourceBones.Length, _proxyBones.Length);
        for (int i = 1; i < count; i++)
        {
            _proxyBones[i].localPosition = _sourceBones[i].localPosition;
            _proxyBones[i].localRotation = _sourceBones[i].localRotation;
            _proxyBones[i].localScale = _sourceBones[i].localScale;
        }

        // 3. Transform proxy root across the active portal onto the exit side
        Transform proxyT = _proxyRoot.transform;
        proxyT.position = _activePortal.TransformPointToLinked(modelRoot.position);
        proxyT.rotation = _activePortal.TransformRotationToLinked(modelRoot.rotation);

        float exitScale = Mathf.Clamp(
            playerController.CurrentScale * _activePortal.GetUniformScaleFactorPublic(),
            minProxyScale,
            maxProxyScale
        );

        proxyT.localScale = exitScale < 1f
            ? new Vector3(_baseModelLocalScale.x, _baseModelLocalScale.y * exitScale, _baseModelLocalScale.z)
            : _baseModelLocalScale * exitScale;

        // 4. TransformPointToLinked negates local Z, so the emerging half sits on +exitPortal.forward * entrySign
        ManifoldPortal exitPortal = _activePortal.LinkedPortal;
        Vector3 exitKeepNormal = exitPortal.transform.forward * entrySign;
        Vector3 exitPlanePoint = exitPortal.transform.position - exitKeepNormal * proxyClipInset;
        Vector4 exitClipPlane = new Vector4(
            exitKeepNormal.x,
            exitKeepNormal.y,
            exitKeepNormal.z,
            -Vector3.Dot(exitKeepNormal, exitPlanePoint)
        );
        SetClipPlane(_proxyClipMaterials, exitClipPlane);
    }

    private void CreatePortalProxy()
    {
        if (modelRoot == null || modelRoot == transform) return;

        _proxyRoot = Instantiate(modelRoot.gameObject);
        _proxyRoot.name = $"{modelRoot.name}_PortalProxy";
        _proxyRoot.transform.SetParent(null, false);

        foreach (Animator a in _proxyRoot.GetComponentsInChildren<Animator>(true)) Destroy(a);
        foreach (Collider c in _proxyRoot.GetComponentsInChildren<Collider>(true)) Destroy(c);
        foreach (Rigidbody r in _proxyRoot.GetComponentsInChildren<Rigidbody>(true)) Destroy(r);

        SetLayerRecursively(_proxyRoot, 0);
        EnableOffscreenRendering(_proxyRoot);
        AssignClipMaterials(_proxyRoot, _proxyClipMaterials);

        _sourceBones = modelRoot.GetComponentsInChildren<Transform>(true);
        _proxyBones = _proxyRoot.GetComponentsInChildren<Transform>(true);

        _proxyRoot.SetActive(false);
    }

    private void AssignClipMaterials(GameObject root, List<Material> materialList)
    {
        if (proxyClipShader == null) return;

        foreach (Renderer rend in root.GetComponentsInChildren<Renderer>(true))
        {
            Material[] srcMats = rend.sharedMaterials;
            Material[] clipMats = new Material[srcMats.Length];

            for (int i = 0; i < srcMats.Length; i++)
            {
                Material src = srcMats[i];
                Material clipMat = new Material(proxyClipShader);

                if (src != null)
                {
                    Texture tex = src.HasProperty(BaseMapId) ? src.GetTexture(BaseMapId)
                                : (src.HasProperty(MainTexId) ? src.GetTexture(MainTexId) : null);
                    if (tex != null)
                        clipMat.SetTexture(BaseMapId, tex);

                    Color col = src.HasProperty(BaseColorId) ? src.GetColor(BaseColorId)
                              : (src.HasProperty(ColorId) ? src.GetColor(ColorId) : Color.white);
                    clipMat.SetColor(BaseColorId, col);
                }

                materialList.Add(clipMat);
                clipMats[i] = clipMat;
            }

            rend.sharedMaterials = clipMats;
        }
    }

    private static void SetClipPlane(List<Material> materials, Vector4 plane)
    {
        for (int i = 0; i < materials.Count; i++)
        {
            if (materials[i] != null)
                materials[i].SetVector(ClipPlaneId, plane);
        }
    }

    private static void EnableOffscreenRendering(GameObject root)
    {
        foreach (Animator a in root.GetComponentsInChildren<Animator>(true))
            a.cullingMode = AnimatorCullingMode.AlwaysAnimate;

        foreach (SkinnedMeshRenderer smr in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            smr.updateWhenOffscreen = true;
    }

    private static void SetLayerRecursively(GameObject obj, int layer)
    {
        obj.layer = layer;
        foreach (Transform child in obj.transform)
            SetLayerRecursively(child.gameObject, layer);
    }

    private void OnDestroy()
    {
        foreach (Material m in _mainClipMaterials)
        {
            if (m != null) Destroy(m);
        }
        _mainClipMaterials.Clear();

        foreach (Material m in _proxyClipMaterials)
        {
            if (m != null) Destroy(m);
        }
        _proxyClipMaterials.Clear();

        if (_proxyRoot != null)
            Destroy(_proxyRoot);
    }
}