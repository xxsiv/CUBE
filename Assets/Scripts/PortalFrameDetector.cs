using System.Collections.Generic;
using UnityEngine;

public struct PortalFrameData
{
    public Vector3 WorldCenter;
    public Vector3 Normal;
    public Vector3 RightAxis;
    public Vector3 UpAxis;
    public Vector2 Size;
    public List<Vector3Int> FrameVoxels;
}

public static class PortalFrameDetector
{
    private const int MaxSpan = 16;
    private const int MaxFloodCells = MaxSpan * MaxSpan;

    public static bool TryDetectFrame(Vector3Int seedEmptyCell, Vector3Int clickedFaceNormal, Vector3 playerForward, out PortalFrameData result)
    {
        result = default;

        if (VoxelWorldManager.Instance == null || VoxelWorldManager.Instance.HasVoxel(seedEmptyCell))
            return false;

        Vector3Int[] candidateNormals = GetPerpendicularAxes(clickedFaceNormal);

        foreach (Vector3Int planeNormal in candidateNormals)
        {
            if (TryFloodPlane(seedEmptyCell, planeNormal, playerForward, out result))
                return true;
        }

        return false;
    }

    /// <summary>
    /// Marches a ray through the voxel grid so the player can aim straight through the empty
    /// center of a portal frame from far away (up to maxDistance) to highlight or confirm it.
    /// </summary>
    public static bool TryDetectFrameAlongRay(Ray ray, float maxDistance, out PortalFrameData result)
    {
        result = default;
        if (VoxelWorldManager.Instance == null) return false;

        Vector3 dir = ray.direction.normalized;
        Vector3 pos = ray.origin;

        int x = Mathf.FloorToInt(pos.x);
        int y = Mathf.FloorToInt(pos.y);
        int z = Mathf.FloorToInt(pos.z);

        int stepX = dir.x >= 0f ? 1 : -1;
        int stepY = dir.y >= 0f ? 1 : -1;
        int stepZ = dir.z >= 0f ? 1 : -1;

        float tDeltaX = Mathf.Abs(dir.x) > 1e-5f ? Mathf.Abs(1f / dir.x) : float.PositiveInfinity;
        float tDeltaY = Mathf.Abs(dir.y) > 1e-5f ? Mathf.Abs(1f / dir.y) : float.PositiveInfinity;
        float tDeltaZ = Mathf.Abs(dir.z) > 1e-5f ? Mathf.Abs(1f / dir.z) : float.PositiveInfinity;

        float tMaxX = Mathf.Abs(dir.x) > 1e-5f ? ((stepX > 0 ? (x + 1 - pos.x) : (pos.x - x)) * tDeltaX) : float.PositiveInfinity;
        float tMaxY = Mathf.Abs(dir.y) > 1e-5f ? ((stepY > 0 ? (y + 1 - pos.y) : (pos.y - y)) * tDeltaY) : float.PositiveInfinity;
        float tMaxZ = Mathf.Abs(dir.z) > 1e-5f ? ((stepZ > 0 ? (z + 1 - pos.z) : (pos.z - z)) * tDeltaZ) : float.PositiveInfinity;

        Vector3Int[] planes = GetPlanesSortedByAlignment(dir);

        float t = 0f;
        int maxSteps = Mathf.CeilToInt(maxDistance * 2.5f);

        for (int i = 0; i < maxSteps && t <= maxDistance; i++)
        {
            if (y >= 0)
            {
                Vector3Int cell = new Vector3Int(x, y, z);
                if (VoxelWorldManager.Instance.HasVoxel(cell))
                    return false;

                if (t > 0.6f)
                {
                    foreach (Vector3Int planeNormal in planes)
                    {
                        if (HasQuickFourWayEnclosure(cell, planeNormal) &&
                            TryFloodPlane(cell, planeNormal, dir, out result))
                        {
                            return true;
                        }
                    }
                }
            }

            if (tMaxX < tMaxY)
            {
                if (tMaxX < tMaxZ) { x += stepX; t = tMaxX; tMaxX += tDeltaX; }
                else { z += stepZ; t = tMaxZ; tMaxZ += tDeltaZ; }
            }
            else
            {
                if (tMaxY < tMaxZ) { y += stepY; t = tMaxY; tMaxY += tDeltaY; }
                else { z += stepZ; t = tMaxZ; tMaxZ += tDeltaZ; }
            }
        }

        return false;
    }

    private static Vector3Int[] GetPlanesSortedByAlignment(Vector3 rayDir)
    {
        Vector3Int[] normals = { Vector3Int.forward, Vector3Int.right, Vector3Int.up };
        System.Array.Sort(normals, (a, b) =>
            Mathf.Abs(Vector3.Dot(rayDir, b)).CompareTo(Mathf.Abs(Vector3.Dot(rayDir, a))));
        return normals;
    }

    private static bool HasQuickFourWayEnclosure(Vector3Int cell, Vector3Int planeNormal)
    {
        GetPlaneBasis(planeNormal, out Vector3Int axisU, out Vector3Int axisV);
        return RayHitsVoxelWithinSpan(cell, axisU) &&
               RayHitsVoxelWithinSpan(cell, -axisU) &&
               RayHitsVoxelWithinSpan(cell, axisV) &&
               RayHitsVoxelWithinSpan(cell, -axisV);
    }

    private static bool RayHitsVoxelWithinSpan(Vector3Int start, Vector3Int step)
    {
        for (int s = 1; s <= MaxSpan; s++)
        {
            Vector3Int check = start + step * s;
            if (check.y < 0) return false;
            if (VoxelWorldManager.Instance.HasVoxel(check))
                return true;
        }
        return false;
    }

    private static Vector3Int[] GetPerpendicularAxes(Vector3Int n)
    {
        if (Mathf.Abs(n.x) > 0)
            return new[] { Vector3Int.forward, Vector3Int.up };
        if (Mathf.Abs(n.y) > 0)
            return new[] { Vector3Int.forward, Vector3Int.right };

        return new[] { Vector3Int.right, Vector3Int.up };
    }

    private static void GetPlaneBasis(Vector3Int normal, out Vector3Int axisU, out Vector3Int axisV)
    {
        if (Mathf.Abs(normal.y) > 0)
        {
            axisU = Vector3Int.right;
            axisV = Vector3Int.forward;
        }
        else if (Mathf.Abs(normal.z) > 0)
        {
            axisU = Vector3Int.right;
            axisV = Vector3Int.up;
        }
        else
        {
            axisU = Vector3Int.forward;
            axisV = Vector3Int.up;
        }
    }

    private static bool TryFloodPlane(Vector3Int seed, Vector3Int rawNormal, Vector3 playerForward, out PortalFrameData frame)
    {
        frame = default;
        GetPlaneBasis(rawNormal, out Vector3Int axisU, out Vector3Int axisV);

        HashSet<Vector2Int> visited = new HashSet<Vector2Int>();
        Queue<Vector2Int> queue = new Queue<Vector2Int>();

        visited.Add(Vector2Int.zero);
        queue.Enqueue(Vector2Int.zero);

        int minU = 0, maxU = 0, minV = 0, maxV = 0;

        Vector2Int[] dirs = { Vector2Int.right, Vector2Int.left, Vector2Int.up, Vector2Int.down };

        while (queue.Count > 0)
        {
            if (visited.Count > MaxFloodCells)
                return false;

            Vector2Int cur = queue.Dequeue();
            minU = Mathf.Min(minU, cur.x);
            maxU = Mathf.Max(maxU, cur.x);
            minV = Mathf.Min(minV, cur.y);
            maxV = Mathf.Max(maxV, cur.y);

            if ((maxU - minU + 1) > MaxSpan || (maxV - minV + 1) > MaxSpan)
                return false;

            foreach (Vector2Int d in dirs)
            {
                Vector2Int next = cur + d;
                if (visited.Contains(next)) continue;

                Vector3Int worldCell = seed + axisU * next.x + axisV * next.y;
                if (worldCell.y < 0)
                    return false;

                if (!VoxelWorldManager.Instance.HasVoxel(worldCell))
                {
                    visited.Add(next);
                    queue.Enqueue(next);
                }
            }
        }

        int width = maxU - minU + 1;
        int height = maxV - minV + 1;

        if (visited.Count != width * height)
            return false;

        List<Vector3Int> frameVoxels = new List<Vector3Int>();
        for (int u = minU - 1; u <= maxU + 1; u++)
        {
            for (int v = minV - 1; v <= maxV + 1; v++)
            {
                bool isInterior = (u >= minU && u <= maxU && v >= minV && v <= maxV);
                if (isInterior) continue;

                Vector3Int borderCell = VoxelWorldManager.Instance.WrapGridCoord(seed + axisU * u + axisV * v);
                if (!VoxelWorldManager.Instance.HasVoxel(borderCell))
                    return false;

                frameVoxels.Add(borderCell);
            }
        }

        Vector3 normal = rawNormal;
        if (Vector3.Dot(normal, playerForward) > 0f)
            normal = -normal;

        Vector3 up = axisV;
        Vector3 right = Vector3.Cross(up, normal).normalized;
        if (right.sqrMagnitude < 0.01f)
            right = Vector3.Cross(Vector3.forward, normal).normalized;

        Vector3 minCorner = VoxelWorldManager.Instance.GridToWorldCenter(seed + axisU * minU + axisV * minV);
        Vector3 maxCorner = VoxelWorldManager.Instance.GridToWorldCenter(seed + axisU * maxU + axisV * maxV);

        frame = new PortalFrameData
        {
            WorldCenter = (minCorner + maxCorner) * 0.5f,
            Normal = normal,
            RightAxis = right,
            UpAxis = up,
            Size = new Vector2(width, height),
            FrameVoxels = frameVoxels
        };

        return true;
    }
}