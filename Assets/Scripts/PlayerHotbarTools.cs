using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

public class PlayerHotbarTools : MonoBehaviour
{
    public enum ToolType { BlackCube = 0, BluePull = 1, RedPush = 2, PortalTool = 3 }

    [Header("References")]
    [SerializeField] private Transform cameraTransform;
    [SerializeField] private CapsuleCollider playerCollider;
    [SerializeField] private MomentumPlayerController playerController;
    [SerializeField] private float reachDistance = 12f;
    [SerializeField] private float beamReachDistance = 28f;
    [SerializeField] private float portalReachDistance = 55f;
    [SerializeField] private int maxDragSpan = 12;
    [SerializeField] private LayerMask interactLayers;

    [Header("Red Push Burst Projectile")]
    [SerializeField] private float pushProjectileSpeed = 42f;
    [SerializeField] private float pushBurstRadius = 8.5f;
    [SerializeField] private float pushBurstImpulse = 22f;
    [SerializeField] private float pushFireCooldown = 0.45f;

    [Header("Climb Charge Limits")]
    [SerializeField] private int startingPullCharges = 2;
    [SerializeField] private int startingPushCharges = 5;

    public ToolType ActiveTool { get; private set; } = ToolType.BlackCube;
    public bool IsDraggingFrame { get; private set; }
    public IReadOnlyList<Vector3Int> DragPreviewCoords => _dragPreviewCoords;

    public int PullCharges => _pullCharges;
    public int PushCharges => _pushCharges;
    public bool HasFiniteCharges => GameLoopManager.Instance != null &&
                                    GameLoopManager.Instance.CurrentState == GameLoopManager.GameState.Climbing;

    private int _pullCharges;
    private int _pushCharges;
    private float _pushCooldownTimer;
    private Vector3Int _dragStartCoord;
    private Vector3Int _dragPlaneNormal;
    private Vector3Int _dragAxisU;
    private Vector3Int _dragAxisV;
    private readonly List<Vector3Int> _dragPreviewCoords = new List<Vector3Int>();

    private void Awake()
    {
        if (playerCollider == null)
            playerCollider = GetComponent<CapsuleCollider>();

        if (playerController == null)
            playerController = GetComponent<MomentumPlayerController>();

        if (cameraTransform == null)
        {
            Camera childCam = GetComponentInChildren<Camera>();
            if (childCam != null)
                cameraTransform = childCam.transform;
        }

        if (interactLayers.value == 0)
            interactLayers = LayerMask.GetMask("Ground", "Voxel", "Monolith");
    }

    public void ResetChargesForClimb()
    {
        _pullCharges = startingPullCharges;
        _pushCharges = startingPushCharges;
    }

    public void AddCharge(BeamChargePickup.ChargeType type, int amount = 1)
    {
        if (type == BeamChargePickup.ChargeType.BluePull)
            _pullCharges += amount;
        else
            _pushCharges += amount;
    }

    private void Update()
    {
        if (_pushCooldownTimer > 0f)
            _pushCooldownTimer -= Time.deltaTime;

        HandleHotbarSelection();

        if (Mouse.current == null) return;

        if (IsDraggingFrame)
        {
            if (ActiveTool != ToolType.BlackCube || Mouse.current.leftButton.wasPressedThisFrame)
            {
                CancelFrameDrag();
                return;
            }

            UpdateFrameDrag();

            if (Mouse.current.rightButton.wasReleasedThisFrame)
                CommitFrameDrag();

            return;
        }

        if (Mouse.current.leftButton.wasPressedThisFrame)
            HandlePrimaryPress();

        if (Mouse.current.rightButton.wasPressedThisFrame)
            HandleSecondaryPress();
    }

    private void HandleHotbarSelection()
    {
        if (Keyboard.current != null)
        {
            if (Keyboard.current.digit1Key.wasPressedThisFrame) ActiveTool = ToolType.BlackCube;
            else if (Keyboard.current.digit2Key.wasPressedThisFrame) ActiveTool = ToolType.BluePull;
            else if (Keyboard.current.digit3Key.wasPressedThisFrame) ActiveTool = ToolType.RedPush;
            else if (Keyboard.current.digit4Key.wasPressedThisFrame) ActiveTool = ToolType.PortalTool;
        }

        if (Mouse.current != null)
        {
            float scroll = Mouse.current.scroll.ReadValue().y;
            if (Mathf.Abs(scroll) > 0.01f)
            {
                int next = ((int)ActiveTool + (scroll < 0f ? 1 : -1) + 4) % 4;
                ActiveTool = (ToolType)next;
            }
        }
    }

    private void HandlePrimaryPress()
    {
        if (ActiveTool == ToolType.RedPush)
        {
            if (HasFiniteCharges && _pushCharges <= 0)
                return;

            if (_pushCooldownTimer <= 0f && cameraTransform != null)
            {
                if (HasFiniteCharges)
                    _pushCharges--;

                _pushCooldownTimer = pushFireCooldown;
                Vector3 spawnPos = cameraTransform.position + cameraTransform.forward * 0.65f;
                RedPushProjectile.Spawn(
                    spawnPos,
                    cameraTransform.forward,
                    interactLayers,
                    playerController,
                    pushProjectileSpeed,
                    pushBurstRadius,
                    pushBurstImpulse
                );
            }
            return;
        }

        if (!Physics.Raycast(cameraTransform.position, cameraTransform.forward, out RaycastHit hit, reachDistance, interactLayers, QueryTriggerInteraction.Ignore))
            return;

        if (hit.collider.gameObject.layer == LayerMask.NameToLayer("Voxel"))
        {
            Vector3Int targetCoord = VoxelWorldManager.Instance.WorldToGrid(hit.point - hit.normal * 0.25f);
            VoxelWorldManager.Instance.BreakVoxel(targetCoord);
        }
    }

    private void HandleSecondaryPress()
    {
        Ray aimRay = new Ray(cameraTransform.position, cameraTransform.forward);

        if (ActiveTool == ToolType.PortalTool && PortalManager.Instance != null)
        {
            if (PortalFrameDetector.TryDetectFrameAlongRay(aimRay, portalReachDistance, out PortalFrameData centerFrame))
            {
                PortalManager.Instance.TryPlacePortalFromFrame(centerFrame);
                return;
            }

            if (Physics.Raycast(aimRay, out RaycastHit portalHit, portalReachDistance, interactLayers, QueryTriggerInteraction.Ignore) &&
                portalHit.collider.gameObject.layer == LayerMask.NameToLayer("Voxel"))
            {
                PortalManager.Instance.TryPlacePortalAt(portalHit.point, portalHit.normal, cameraTransform.forward);
            }
            return;
        }

        if (ActiveTool == ToolType.BluePull)
        {
            Vector3 playerCenter = transform.position + Vector3.up * 1.0f;
            bool gotHit = PortalManager.Instance != null
                ? PortalManager.Instance.RaycastThroughPortals(aimRay, beamReachDistance, interactLayers, playerCenter, out PortalRayHit pHit)
                : FallbackDirectHit(aimRay, beamReachDistance, playerCenter, out pHit);

            if (!gotHit) return;

            if (pHit.Hit.collider.TryGetComponent(out MonolithTrigger mono))
            {
                ClearAndStartMonolith(mono);
                return;
            }

            if (HasFiniteCharges && _pullCharges <= 0)
                return;

            if (pHit.Hit.collider.gameObject.layer == LayerMask.NameToLayer("Voxel"))
            {
                Vector3Int voxelCoord = VoxelWorldManager.Instance.WorldToGrid(pHit.Hit.point - pHit.Hit.normal * 0.25f);
                Vector3 anchorPoint = pHit.Hit.point + pHit.Hit.normal * 0.05f;
                Vector3 toPlayer = pHit.TransformedPlayerPos - anchorPoint;
                float distToPlayer = toPlayer.magnitude;
                Vector3 dirToPlayer = distToPlayer > 0.001f ? (toPlayer / distToPlayer) : pHit.Hit.normal;

                if (HasFiniteCharges)
                    _pullCharges--;

                TractorBeamManager.Instance.PlaceDirectionalPullBeam(voxelCoord, pHit.Hit.normal, anchorPoint, dirToPlayer, distToPlayer);
            }
            return;
        }

        if (!Physics.Raycast(aimRay, out RaycastHit hit, reachDistance, interactLayers, QueryTriggerInteraction.Ignore))
            return;

        if (hit.collider.TryGetComponent(out MonolithTrigger monolith))
        {
            ClearAndStartMonolith(monolith);
            return;
        }

        int hitLayer = hit.collider.gameObject.layer;
        bool isVoxel = hitLayer == LayerMask.NameToLayer("Voxel");
        bool isGround = hitLayer == LayerMask.NameToLayer("Ground");

        if (ActiveTool == ToolType.BlackCube && (isVoxel || isGround))
        {
            Vector3Int startCoord = isGround
                ? VoxelWorldManager.Instance.WorldToGrid(new Vector3(hit.point.x, 0.1f, hit.point.z))
                : VoxelWorldManager.Instance.WorldToGrid(hit.point + hit.normal * 0.5f);

            BeginFrameDrag(startCoord);
        }
    }

    private bool FallbackDirectHit(Ray ray, float dist, Vector3 playerPos, out PortalRayHit result)
    {
        result = default;
        if (!Physics.Raycast(ray, out RaycastHit hit, dist, interactLayers, QueryTriggerInteraction.Ignore))
            return false;

        result = new PortalRayHit { Hit = hit, TransformedPlayerPos = playerPos, PortalHops = 0 };
        return true;
    }

    private void ClearAndStartMonolith(MonolithTrigger monolith)
    {
        if (TractorBeamManager.Instance != null)
            TractorBeamManager.Instance.ClearAllBeams();

        if (PortalManager.Instance != null)
            PortalManager.Instance.ClearAllPlayerPortals();

        monolith.Interact();
    }

    private void BeginFrameDrag(Vector3Int startCoord)
    {
        IsDraggingFrame = true;
        _dragStartCoord = startCoord;

        Vector3 fwd = cameraTransform.forward;
        float ax = Mathf.Abs(fwd.x);
        float ay = Mathf.Abs(fwd.y);
        float az = Mathf.Abs(fwd.z);

        if (ay >= ax && ay >= az)
        {
            _dragPlaneNormal = Vector3Int.up;
            _dragAxisU = Vector3Int.right;
            _dragAxisV = Vector3Int.forward;
        }
        else if (az >= ax)
        {
            _dragPlaneNormal = Vector3Int.forward;
            _dragAxisU = Vector3Int.right;
            _dragAxisV = Vector3Int.up;
        }
        else
        {
            _dragPlaneNormal = Vector3Int.right;
            _dragAxisU = Vector3Int.forward;
            _dragAxisV = Vector3Int.up;
        }

        UpdateFrameDrag();
    }

    private void UpdateFrameDrag()
    {
        _dragPreviewCoords.Clear();

        Vector3 startCenter = VoxelWorldManager.Instance.GridToWorldCenter(_dragStartCoord);
        Plane dragPlane = new Plane((Vector3)_dragPlaneNormal, startCenter);
        Ray aimRay = new Ray(cameraTransform.position, cameraTransform.forward);

        Vector3Int endCoord = _dragStartCoord;
        if (dragPlane.Raycast(aimRay, out float enter) && enter > 0f && enter < reachDistance * 3f)
        {
            Vector3 hitPt = aimRay.GetPoint(enter);
            endCoord = VoxelWorldManager.Instance.WorldToGrid(hitPt);
        }

        Vector3Int delta = endCoord - _dragStartCoord;
        int du = Mathf.Clamp(Mathf.RoundToInt(Vector3.Dot(delta, _dragAxisU)), -maxDragSpan, maxDragSpan);
        int dv = Mathf.Clamp(Mathf.RoundToInt(Vector3.Dot(delta, _dragAxisV)), -maxDragSpan, maxDragSpan);

        int minU = Mathf.Min(0, du);
        int maxU = Mathf.Max(0, du);
        int minV = Mathf.Min(0, dv);
        int maxV = Mathf.Max(0, dv);

        for (int u = minU; u <= maxU; u++)
        {
            for (int v = minV; v <= maxV; v++)
            {
                bool isPerimeter = (u == minU || u == maxU || v == minV || v == maxV);
                if (!isPerimeter) continue;

                Vector3Int cell = _dragStartCoord + _dragAxisU * u + _dragAxisV * v;
                if (cell.y >= 0)
                    _dragPreviewCoords.Add(cell);
            }
        }
    }

    private void CommitFrameDrag()
    {
        List<Vector3Int> validToPlace = new List<Vector3Int>(_dragPreviewCoords.Count);
        foreach (Vector3Int coord in _dragPreviewCoords)
        {
            Bounds cubeBounds = new Bounds(VoxelWorldManager.Instance.GridToWorldCenter(coord), Vector3.one * 0.9f);
            if (playerCollider == null || !cubeBounds.Intersects(playerCollider.bounds))
                validToPlace.Add(coord);
        }

        if (validToPlace.Count > 0)
            VoxelWorldManager.Instance.PlaceVoxelsBatch(validToPlace);

        CancelFrameDrag();
    }

    private void CancelFrameDrag()
    {
        IsDraggingFrame = false;
        _dragPreviewCoords.Clear();
    }
}