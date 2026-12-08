using System.Collections.Generic;
using UnityEngine;

public struct PortalRayHit
{
    public RaycastHit Hit;
    public Vector3 TransformedPlayerPos;
    public int PortalHops;
}

[DefaultExecutionOrder(100)]
public class PortalManager : MonoBehaviour
{
    public static PortalManager Instance { get; private set; }

    [Header("Portal Setup")]
    [SerializeField] private ManifoldPortal portalPrefab;
    [SerializeField] private Shader portalShader;
    [SerializeField] private int maxPlayerPortalPairs = 4;
    [SerializeField] private int maxRaycastPortalHops = 4;

    private readonly List<ManifoldPortal> _allPortals = new List<ManifoldPortal>();
    private readonly List<ManifoldPortal> _playerPortals = new List<ManifoldPortal>();
    private ManifoldPortal _pendingPortal;
    private PortalFrameData? _pendingFrameA;

    public bool HasPendingFrameA => _pendingFrameA.HasValue;
    public PortalFrameData? PendingFrameA => _pendingFrameA;
    public IReadOnlyList<ManifoldPortal> AllPortals => _allPortals;

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;

        if (portalShader == null)
            portalShader = Shader.Find("BlackSquare/PortalScreen");
    }

    private void LateUpdate()
    {
        // Pass 1: Process all portal crossings & teleports first so no portal renders a stale pre-teleport frame
        for (int i = _allPortals.Count - 1; i >= 0; i--)
        {
            if (_allPortals[i] == null)
            {
                _allPortals.RemoveAt(i);
                continue;
            }
            _allPortals[i].TickTeleportTracking();
        }

        // Pass 2: Render all visible portals using the final post-teleport camera pose
        Camera mainCam = Camera.main;
        if (mainCam == null) return;

        for (int i = 0; i < _allPortals.Count; i++)
        {
            if (_allPortals[i] != null)
                _allPortals[i].RenderPortalIfVisible(mainCam);
        }
    }

    public void RegisterPortal(ManifoldPortal portal)
    {
        if (portal != null && !_allPortals.Contains(portal))
            _allPortals.Add(portal);
    }

    public void UnregisterPortal(ManifoldPortal portal)
    {
        if (portal == null) return;
        _allPortals.Remove(portal);
        _playerPortals.Remove(portal);
        if (_pendingPortal == portal)
        {
            _pendingPortal = null;
            _pendingFrameA = null;
        }
    }

    public void TryPlacePortalFromFrame(PortalFrameData frame)
    {
        Quaternion rot = Quaternion.LookRotation(frame.Normal, frame.UpAxis);
        ManifoldPortal spawned = CreatePortalInstance(frame.WorldCenter, rot, frame.Size, frame.FrameVoxels, isBoundary: false);
        LinkOrQueuePlayerPortal(spawned, frame);
    }

    public void TryPlacePortalAt(Vector3 hitPoint, Vector3 hitNormal, Vector3 cameraForward)
    {
        Vector3 up = Mathf.Abs(hitNormal.y) > 0.5f
            ? Vector3.ProjectOnPlane(-cameraForward, hitNormal).normalized
            : Vector3.up;

        if (up.sqrMagnitude < 0.001f)
            up = Vector3.forward;

        Vector3 right = Vector3.Cross(up, hitNormal).normalized;
        Quaternion rot = Quaternion.LookRotation(hitNormal, up);
        Vector3 center = hitPoint + hitNormal * 0.02f;
        Vector2 size = new Vector2(2f, 3f);

        PortalFrameData fallbackFrame = new PortalFrameData
        {
            WorldCenter = center,
            Normal = hitNormal.normalized,
            RightAxis = right,
            UpAxis = up,
            Size = size,
            FrameVoxels = null
        };

        ManifoldPortal spawned = CreatePortalInstance(center, rot, size, frameVoxels: null, isBoundary: false);
        LinkOrQueuePlayerPortal(spawned, fallbackFrame);
    }

    public void SpawnPrelinkedPortalPair(PortalFrameData frameA, PortalFrameData frameB)
    {
        Quaternion rotA = Quaternion.LookRotation(frameA.Normal, frameA.UpAxis);
        Quaternion rotB = Quaternion.LookRotation(frameB.Normal, frameB.UpAxis);

        ManifoldPortal portalA = CreatePortalInstance(frameA.WorldCenter, rotA, frameA.Size, frameA.FrameVoxels, isBoundary: false);
        ManifoldPortal portalB = CreatePortalInstance(frameB.WorldCenter, rotB, frameB.Size, frameB.FrameVoxels, isBoundary: false);

        portalA.LinkTo(portalB);
        portalB.LinkTo(portalA);

        _playerPortals.Add(portalA);
        _playerPortals.Add(portalB);
    }

    private void LinkOrQueuePlayerPortal(ManifoldPortal portal, PortalFrameData frameData)
    {
        if (portal == null) return;

        _playerPortals.Add(portal);

        if (_pendingPortal == null)
        {
            _pendingPortal = portal;
            _pendingFrameA = frameData;
            return;
        }

        _pendingPortal.LinkTo(portal);
        portal.LinkTo(_pendingPortal);
        _pendingPortal = null;
        _pendingFrameA = null;

        int maxPortals = Mathf.Max(2, maxPlayerPortalPairs * 2);
        while (_playerPortals.Count > maxPortals)
        {
            ManifoldPortal oldest = _playerPortals[0];
            _playerPortals.RemoveAt(0);
            if (oldest != null)
                oldest.DestroyPortalPair();
        }
    }

    private ManifoldPortal CreatePortalInstance(
        Vector3 center,
        Quaternion rotation,
        Vector2 size,
        List<Vector3Int> frameVoxels,
        bool isBoundary)
    {
        ManifoldPortal portal;
        if (portalPrefab != null)
        {
            portal = Instantiate(portalPrefab, center, rotation, transform);
        }
        else
        {
            GameObject root = new GameObject("ManifoldPortal");
            root.transform.SetParent(transform, false);
            portal = root.AddComponent<ManifoldPortal>();
        }

        portal.Initialize(center, rotation, size, portalShader, frameVoxels, isBoundary);
        RegisterPortal(portal);
        return portal;
    }

    public void ClearAllPlayerPortals()
    {
        _pendingPortal = null;
        _pendingFrameA = null;
        for (int i = _playerPortals.Count - 1; i >= 0; i--)
        {
            if (_playerPortals[i] != null)
                _playerPortals[i].DestroyPortalPair();
        }
        _playerPortals.Clear();
    }

    public bool RaycastNearestPortal(
        Ray ray,
        float maxDistance,
        ManifoldPortal ignorePortal,
        out ManifoldPortal hitPortal,
        out float hitDistance,
        out Vector3 hitPoint)
    {
        hitPortal = null;
        hitDistance = maxDistance;
        hitPoint = Vector3.zero;

        for (int i = 0; i < _allPortals.Count; i++)
        {
            ManifoldPortal p = _allPortals[i];
            if (p == null || p == ignorePortal || p.LinkedPortal == null)
                continue;

            if (p.RaycastPortalPlane(ray, hitDistance, out float pDist, out Vector3 pHit))
            {
                hitDistance = pDist;
                hitPoint = pHit;
                hitPortal = p;
            }
        }

        return hitPortal != null;
    }

    public bool RaycastThroughPortals(
        Ray ray,
        float maxDistance,
        LayerMask interactLayers,
        Vector3 playerPos,
        out PortalRayHit result)
    {
        result = default;
        float remainingDist = maxDistance;
        Ray currentRay = ray;
        Vector3 currentPlayerPos = playerPos;
        ManifoldPortal ignorePortal = null;

        for (int hop = 0; hop <= maxRaycastPortalHops; hop++)
        {
            bool hitSolid = Physics.Raycast(currentRay, out RaycastHit solidHit, remainingDist, interactLayers, QueryTriggerInteraction.Ignore);
            float solidDist = hitSolid ? solidHit.distance : remainingDist;

            if (hop < maxRaycastPortalHops &&
                RaycastNearestPortal(currentRay, solidDist, ignorePortal, out ManifoldPortal closestPortal, out float closestPortalDist, out Vector3 closestPortalHitPt))
            {
                float s = closestPortal.GetUniformScaleFactorPublic();
                Vector3 nextOrigin = closestPortal.TransformPointToLinked(closestPortalHitPt);
                Vector3 nextDir = closestPortal.TransformDirectionToLinked(currentRay.direction);

                currentPlayerPos = closestPortal.TransformPointToLinked(currentPlayerPos);
                currentRay = new Ray(nextOrigin + nextDir * 0.02f, nextDir);
                remainingDist = Mathf.Max(0f, (remainingDist - closestPortalDist) * s);
                ignorePortal = closestPortal.LinkedPortal;
                continue;
            }

            if (hitSolid)
            {
                result = new PortalRayHit
                {
                    Hit = solidHit,
                    TransformedPlayerPos = currentPlayerPos,
                    PortalHops = hop
                };
                return true;
            }

            return false;
        }

        return false;
    }
}