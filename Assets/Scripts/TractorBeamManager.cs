using System.Collections.Generic;
using UnityEngine;

public class TractorBeamManager : MonoBehaviour
{
    public static TractorBeamManager Instance { get; private set; }

    [SerializeField] private TractorBeamVolume beamPrefab;
    [SerializeField] private float maxBeamLength = 32f;
    [SerializeField] private float bluePullDuration = 15f;
    [SerializeField] private int maxPortalBounces = 4;
    [SerializeField] private LayerMask blockerLayers;

    private readonly Dictionary<(Vector3Int, Vector3Int), List<TractorBeamVolume>> _activeBeams = new();

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;
    }

    public void ToggleOrSetBeam(Vector3Int voxelCoord, Vector3 hitNormal, TractorBeamVolume.BeamPolarity polarity)
    {
        Vector3Int wrappedCoord = VoxelWorldManager.Instance.WrapGridCoord(voxelCoord);
        Vector3Int gridNormal = Vector3Int.RoundToInt(hitNormal);
        var key = (wrappedCoord, gridNormal);

        Vector3 voxelCenter = VoxelWorldManager.Instance.GridToWorldCenter(wrappedCoord);
        Vector3 faceOrigin = voxelCenter + (Vector3)gridNormal * 0.5f;

        float life = polarity == TractorBeamVolume.BeamPolarity.BluePull ? bluePullDuration : 0f;
        SpawnSegmentedBeam(key, wrappedCoord, faceOrigin, ((Vector3)gridNormal).normalized, maxBeamLength, polarity, life);
    }

    /// <summary>
    /// Places a 15-second magnetic grappling-hook pull beam starting at the looked-at block
    /// and terminating cleanly at the player's position (clipping seamlessly through portals).
    /// </summary>
    public void PlaceDirectionalPullBeam(
        Vector3Int voxelCoord,
        Vector3 hitNormal,
        Vector3 anchorPoint,
        Vector3 dirTowardPlayer,
        float distanceToPlayer)
    {
        Vector3Int wrappedCoord = VoxelWorldManager.Instance.WrapGridCoord(voxelCoord);
        Vector3Int gridNormal = Vector3Int.RoundToInt(hitNormal);
        var key = (wrappedCoord, gridNormal);

        float clampedLength = Mathf.Min(maxBeamLength, distanceToPlayer + 0.35f);
        SpawnSegmentedBeam(key, wrappedCoord, anchorPoint, dirTowardPlayer.normalized, clampedLength, TractorBeamVolume.BeamPolarity.BluePull, bluePullDuration);
    }

    private void SpawnSegmentedBeam(
        (Vector3Int, Vector3Int) key,
        Vector3Int anchorVoxel,
        Vector3 startOrigin,
        Vector3 startDir,
        float totalMaxLength,
        TractorBeamVolume.BeamPolarity polarity,
        float maxLifetime)
    {
        if (_activeBeams.TryGetValue(key, out List<TractorBeamVolume> existingSegments))
        {
            foreach (TractorBeamVolume seg in existingSegments)
            {
                if (seg != null) Destroy(seg.gameObject);
            }
            _activeBeams.Remove(key);
        }

        Vector3 currentOrigin = startOrigin;
        Vector3 currentDir = startDir.normalized;
        float remainingLength = totalMaxLength;

        List<TractorBeamVolume> spawnedSegments = new List<TractorBeamVolume>();
        ManifoldPortal incomingPortal = null;
        ManifoldPortal ignorePortal = null;

        for (int bounce = 0; bounce <= maxPortalBounces && remainingLength > 0.2f; bounce++)
        {
            Ray segRay = new Ray(currentOrigin + currentDir * 0.04f, currentDir);

            // 1. Find nearest solid blocker
            float solidDist = remainingLength;
            if (Physics.Raycast(segRay, out RaycastHit solidHit, remainingLength, blockerLayers, QueryTriggerInteraction.Ignore))
            {
                solidDist = solidHit.distance + 0.04f;
            }

            // 2. Check exact portal plane intersection (clipped flush at the portal plane, zero overshoot)
            ManifoldPortal hitPortal = null;
            float portalDist = solidDist;
            Vector3 portalHitPoint = Vector3.zero;

            if (PortalManager.Instance != null &&
                PortalManager.Instance.RaycastNearestPortal(segRay, solidDist, ignorePortal, out ManifoldPortal p, out float pDist, out Vector3 pPt))
            {
                hitPortal = p;
                portalDist = pDist + 0.04f; // Compensates for the 0.04f ray origin offset so segLength ends flush on the plane
                portalHitPoint = pPt;
            }

            float segLength = (hitPortal != null) ? portalDist : solidDist;
            TractorBeamVolume seg = Instantiate(beamPrefab, transform);
            seg.Initialize(polarity, currentOrigin, currentDir, segLength, anchorVoxel, incomingPortal, maxLifetime);
            spawnedSegments.Add(seg);

            remainingLength -= segLength;

            if (hitPortal == null)
                break;

            // 3. Continue seamlessly out the linked portal plane
            Vector3 exitPoint = hitPortal.TransformPointToLinked(portalHitPoint);
            Vector3 exitDir = hitPortal.TransformDirectionToLinked(currentDir);

            currentOrigin = exitPoint + exitDir * 0.02f;
            currentDir = exitDir;
            incomingPortal = hitPortal;
            ignorePortal = hitPortal.LinkedPortal;
        }

        _activeBeams[key] = spawnedSegments;
    }

    public void ClearAllBeams()
    {
        foreach (var kvp in _activeBeams)
        {
            foreach (TractorBeamVolume seg in kvp.Value)
            {
                if (seg != null) Destroy(seg.gameObject);
            }
        }
        _activeBeams.Clear();
    }
}