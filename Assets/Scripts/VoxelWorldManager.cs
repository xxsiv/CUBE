using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

public class VoxelWorldManager : MonoBehaviour
{
    public static VoxelWorldManager Instance { get; private set; }

    private const int ChunkSize = 16;

    [Header("Voxel & Toroidal Settings")]
    [SerializeField] private GameObject blackVoxelPrefab;
    [SerializeField] private Material voxelMaterialOverride;
    [SerializeField] private int desertSize = 400;

    [Header("Monolith Tower Settings")]
    [SerializeField] private int towerRadius = 18;
    [SerializeField] private int towerHeight = 120;
    [SerializeField] private int wallThickness = 1;

    [Header("Open-Shaft Puzzle Tower")]
    [SerializeField] private int cornerPillarSize = 2;
    [SerializeField] private int tierCount = 8;
    [SerializeField] private int minChunkGap = 5;
    [SerializeField] private int landingZoneCount = 12;
    [SerializeField] private int prelinkedStairPairs = 3;
    [SerializeField] private int sizeShiftPortalPairs = 3;
    [SerializeField] private int emptyFreestandingFrames = 10;
    [SerializeField] private int floatingWireframeCubes = 6;
    [SerializeField] private int detachedMidAirGates = 6;

    [Header("Floating Charge Pickups")]
    [SerializeField] private int redPickupCount = 18;
    [SerializeField] private int bluePickupCount = 6;

    private class VoxelChunk
    {
        public GameObject GameObject;
        public MeshFilter MeshFilter;
        public MeshCollider MeshCollider;
        public Mesh Mesh;
        public readonly HashSet<Vector3Int> Voxels = new HashSet<Vector3Int>();
    }

    private struct TowerChunkNode
    {
        public Vector3Int MinCorner;
        public Vector3Int Size;
        public int TopY => MinCorner.y + Size.y - 1;
        public Vector3Int TopCenter => new Vector3Int(MinCorner.x + Size.x / 2, TopY, MinCorner.z + Size.z / 2);
    }

    private readonly HashSet<Vector3Int> _voxels = new HashSet<Vector3Int>();
    private readonly Dictionary<Vector3Int, VoxelChunk> _chunks = new Dictionary<Vector3Int, VoxelChunk>();
    private readonly List<GameObject> _activePickups = new List<GameObject>();
    private Material _sharedVoxelMaterial;
    private int _voxelLayer;

    private readonly List<Vector3> _verts = new List<Vector3>(4096);
    private readonly List<Vector3> _norms = new List<Vector3>(4096);
    private readonly List<Vector2> _uvs = new List<Vector2>(4096);
    private readonly List<Color> _colors = new List<Color>(4096);
    private readonly List<int> _tris = new List<int>(6144);

    private struct FaceDef
    {
        public Vector3Int Normal;
        public Vector3Int AxisU;
        public Vector3Int AxisV;
        public Vector3 OriginOffset;
    }

    private static readonly FaceDef[] Faces =
    {
        new FaceDef { Normal = Vector3Int.forward, AxisU = Vector3Int.right,   AxisV = Vector3Int.up,      OriginOffset = new Vector3(0f, 0f, 1f) },
        new FaceDef { Normal = Vector3Int.back,    AxisU = Vector3Int.left,    AxisV = Vector3Int.up,      OriginOffset = new Vector3(1f, 0f, 0f) },
        new FaceDef { Normal = Vector3Int.right,   AxisU = Vector3Int.back,    AxisV = Vector3Int.up,      OriginOffset = new Vector3(1f, 0f, 1f) },
        new FaceDef { Normal = Vector3Int.left,    AxisU = Vector3Int.forward, AxisV = Vector3Int.up,      OriginOffset = new Vector3(0f, 0f, 0f) },
        new FaceDef { Normal = Vector3Int.up,      AxisU = Vector3Int.right,   AxisV = Vector3Int.back,    OriginOffset = new Vector3(0f, 1f, 1f) },
        new FaceDef { Normal = Vector3Int.down,    AxisU = Vector3Int.right,   AxisV = Vector3Int.forward, OriginOffset = new Vector3(0f, 0f, 0f) }
    };

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;

        _sharedVoxelMaterial = voxelMaterialOverride;
        if (_sharedVoxelMaterial == null && blackVoxelPrefab != null && blackVoxelPrefab.TryGetComponent(out Renderer prefabRend))
            _sharedVoxelMaterial = prefabRend.sharedMaterial;

        _voxelLayer = LayerMask.NameToLayer("Voxel");
        if (_voxelLayer < 0 && blackVoxelPrefab != null)
            _voxelLayer = blackVoxelPrefab.layer;
        if (_voxelLayer < 0)
            _voxelLayer = 0;
    }

    public Vector3Int WrapGridCoord(Vector3Int rawCoord)
    {
        int half = desertSize / 2;
        int wrappedX = ((rawCoord.x + half) % desertSize + desertSize) % desertSize - half;
        int wrappedZ = ((rawCoord.z + half) % desertSize + desertSize) % desertSize - half;
        return new Vector3Int(wrappedX, rawCoord.y, wrappedZ);
    }

    public Vector3Int WorldToGrid(Vector3 worldPos)
    {
        Vector3Int raw = new Vector3Int(
            Mathf.FloorToInt(worldPos.x),
            Mathf.FloorToInt(worldPos.y),
            Mathf.FloorToInt(worldPos.z)
        );
        return WrapGridCoord(raw);
    }

    public Vector3 GridToWorldCenter(Vector3Int gridPos)
    {
        return new Vector3(gridPos.x + 0.5f, gridPos.y + 0.5f, gridPos.z + 0.5f);
    }

    public bool HasVoxel(Vector3Int gridPos)
    {
        return _voxels.Contains(WrapGridCoord(gridPos));
    }

    public void SetVoxelsVisible(List<Vector3Int> coords, bool visible) { }

    private static Vector3Int GetChunkCoord(Vector3Int voxelCoord)
    {
        return new Vector3Int(
            Mathf.FloorToInt((float)voxelCoord.x / ChunkSize),
            Mathf.FloorToInt((float)voxelCoord.y / ChunkSize),
            Mathf.FloorToInt((float)voxelCoord.z / ChunkSize)
        );
    }

    private VoxelChunk GetOrCreateChunk(Vector3Int chunkCoord)
    {
        if (_chunks.TryGetValue(chunkCoord, out VoxelChunk existing))
            return existing;

        GameObject go = new GameObject($"VoxelChunk_{chunkCoord.x}_{chunkCoord.y}_{chunkCoord.z}");
        go.transform.SetParent(transform, false);
        go.layer = _voxelLayer;

        MeshFilter mf = go.AddComponent<MeshFilter>();
        MeshRenderer mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterial = _sharedVoxelMaterial;
        mr.shadowCastingMode = ShadowCastingMode.Off;
        mr.receiveShadows = false;

        MeshCollider mc = go.AddComponent<MeshCollider>();

        Mesh mesh = new Mesh { name = go.name };
        mesh.indexFormat = IndexFormat.UInt32;
        mf.sharedMesh = mesh;

        VoxelChunk chunk = new VoxelChunk
        {
            GameObject = go,
            MeshFilter = mf,
            MeshCollider = mc,
            Mesh = mesh
        };

        _chunks[chunkCoord] = chunk;
        return chunk;
    }

    private void CollectAffectedChunks(Vector3Int voxelCoord, HashSet<Vector3Int> dirtyChunks)
    {
        Vector3Int centerChunk = GetChunkCoord(voxelCoord);
        dirtyChunks.Add(centerChunk);

        for (int dx = -1; dx <= 1; dx++)
        {
            for (int dy = -1; dy <= 1; dy++)
            {
                for (int dz = -1; dz <= 1; dz++)
                {
                    if (dx == 0 && dy == 0 && dz == 0) continue;
                    Vector3Int neighbor = WrapGridCoord(new Vector3Int(voxelCoord.x + dx, voxelCoord.y + dy, voxelCoord.z + dz));
                    Vector3Int nChunk = GetChunkCoord(neighbor);
                    if (_chunks.ContainsKey(nChunk))
                        dirtyChunks.Add(nChunk);
                }
            }
        }
    }

    private void RebuildChunkMesh(Vector3Int chunkCoord)
    {
        if (!_chunks.TryGetValue(chunkCoord, out VoxelChunk chunk))
            return;

        if (chunk.Voxels.Count == 0)
        {
            Destroy(chunk.Mesh);
            Destroy(chunk.GameObject);
            _chunks.Remove(chunkCoord);
            return;
        }

        _verts.Clear();
        _norms.Clear();
        _uvs.Clear();
        _colors.Clear();
        _tris.Clear();

        foreach (Vector3Int p in chunk.Voxels)
        {
            Vector3 basePos = new Vector3(p.x, p.y, p.z);

            for (int f = 0; f < 6; f++)
            {
                FaceDef face = Faces[f];

                if (HasVoxel(p + face.Normal))
                    continue;

                float hideLeft   = (HasVoxel(p - face.AxisU) && !HasVoxel(p - face.AxisU + face.Normal)) ? 1f : 0f;
                float hideRight  = (HasVoxel(p + face.AxisU) && !HasVoxel(p + face.AxisU + face.Normal)) ? 1f : 0f;
                float hideBottom = (HasVoxel(p - face.AxisV) && !HasVoxel(p - face.AxisV + face.Normal)) ? 1f : 0f;
                float hideTop    = (HasVoxel(p + face.AxisV) && !HasVoxel(p + face.AxisV + face.Normal)) ? 1f : 0f;
                Color edgeMask   = new Color(hideLeft, hideRight, hideBottom, hideTop);

                Vector3 v0 = basePos + face.OriginOffset;
                Vector3 u = (Vector3)face.AxisU;
                Vector3 v = (Vector3)face.AxisV;
                Vector3 n = (Vector3)face.Normal;

                int startIdx = _verts.Count;
                _verts.Add(v0);
                _verts.Add(v0 + u);
                _verts.Add(v0 + u + v);
                _verts.Add(v0 + v);

                _norms.Add(n);
                _norms.Add(n);
                _norms.Add(n);
                _norms.Add(n);

                _uvs.Add(new Vector2(0f, 0f));
                _uvs.Add(new Vector2(1f, 0f));
                _uvs.Add(new Vector2(1f, 1f));
                _uvs.Add(new Vector2(0f, 1f));

                _colors.Add(edgeMask);
                _colors.Add(edgeMask);
                _colors.Add(edgeMask);
                _colors.Add(edgeMask);

                _tris.Add(startIdx);
                _tris.Add(startIdx + 1);
                _tris.Add(startIdx + 2);
                _tris.Add(startIdx);
                _tris.Add(startIdx + 2);
                _tris.Add(startIdx + 3);
            }
        }

        chunk.Mesh.Clear();
        chunk.Mesh.SetVertices(_verts);
        chunk.Mesh.SetNormals(_norms);
        chunk.Mesh.SetUVs(0, _uvs);
        chunk.Mesh.SetColors(_colors);
        chunk.Mesh.SetTriangles(_tris, 0);
        chunk.Mesh.RecalculateBounds();

        chunk.MeshCollider.sharedMesh = null;
        if (_tris.Count > 0)
            chunk.MeshCollider.sharedMesh = chunk.Mesh;
    }

    public bool PlaceVoxel(Vector3Int rawGridPos, bool rebuildMesh = true)
    {
        if (rawGridPos.y < 0) return false;

        Vector3Int gridPos = WrapGridCoord(rawGridPos);
        if (!_voxels.Add(gridPos))
            return false;

        Vector3Int chunkCoord = GetChunkCoord(gridPos);
        VoxelChunk chunk = GetOrCreateChunk(chunkCoord);
        chunk.Voxels.Add(gridPos);

        if (rebuildMesh)
        {
            HashSet<Vector3Int> dirty = new HashSet<Vector3Int>();
            CollectAffectedChunks(gridPos, dirty);
            foreach (Vector3Int c in dirty)
                RebuildChunkMesh(c);
        }

        return true;
    }

    public void PlaceVoxelsBatch(IEnumerable<Vector3Int> coords)
    {
        HashSet<Vector3Int> dirtyChunks = new HashSet<Vector3Int>();
        foreach (Vector3Int raw in coords)
        {
            if (PlaceVoxel(raw, rebuildMesh: false))
            {
                CollectAffectedChunks(WrapGridCoord(raw), dirtyChunks);
            }
        }

        foreach (Vector3Int c in dirtyChunks)
            RebuildChunkMesh(c);
    }

    public bool BreakVoxel(Vector3Int rawGridPos)
    {
        Vector3Int gridPos = WrapGridCoord(rawGridPos);
        if (!_voxels.Remove(gridPos))
            return false;

        Vector3Int chunkCoord = GetChunkCoord(gridPos);
        if (_chunks.TryGetValue(chunkCoord, out VoxelChunk chunk))
            chunk.Voxels.Remove(gridPos);

        HashSet<Vector3Int> dirty = new HashSet<Vector3Int>();
        CollectAffectedChunks(gridPos, dirty);
        foreach (Vector3Int c in dirty)
            RebuildChunkMesh(c);

        return true;
    }

    public int DestroyVoxelsAtOrBelowY(int maxY)
    {
        List<Vector3Int> toRemove = new List<Vector3Int>();
        foreach (Vector3Int coord in _voxels)
        {
            if (coord.y <= maxY)
                toRemove.Add(coord);
        }

        if (toRemove.Count == 0)
            return 0;

        HashSet<Vector3Int> dirtyChunks = new HashSet<Vector3Int>();
        foreach (Vector3Int coord in toRemove)
        {
            _voxels.Remove(coord);

            Vector3Int chunkCoord = GetChunkCoord(coord);
            if (_chunks.TryGetValue(chunkCoord, out VoxelChunk chunk))
                chunk.Voxels.Remove(coord);

            CollectAffectedChunks(coord, dirtyChunks);
        }

        foreach (Vector3Int c in dirtyChunks)
            RebuildChunkMesh(c);

        for (int i = _activePickups.Count - 1; i >= 0; i--)
        {
            if (_activePickups[i] == null || _activePickups[i].transform.position.y <= maxY + 0.5f)
            {
                if (_activePickups[i] != null) Destroy(_activePickups[i]);
                _activePickups.RemoveAt(i);
            }
        }

        return toRemove.Count;
    }

    public void ClearAllVoxels()
    {
        foreach (var kvp in _chunks)
        {
            if (kvp.Value.Mesh != null) Destroy(kvp.Value.Mesh);
            if (kvp.Value.GameObject != null) Destroy(kvp.Value.GameObject);
        }
        _chunks.Clear();
        _voxels.Clear();
        ClearAllPickups();
    }

    public void ClearAllPickups()
    {
        foreach (GameObject p in _activePickups)
        {
            if (p != null) Destroy(p);
        }
        _activePickups.Clear();
    }

    public void GenerateHollowTower()
    {
        ClearAllVoxels();
        if (PortalManager.Instance != null)
            PortalManager.Instance.ClearAllPlayerPortals();

        HashSet<Vector3Int> towerCells = new HashSet<Vector3Int>();
        List<(PortalFrameData a, PortalFrameData b)> prelinkedPairs = new List<(PortalFrameData, PortalFrameData)>();

        BuildOpenMonolithSkeleton(towerCells);

        List<TowerChunkNode> chunks = GenerateFloatingChunks(towerCells);
        List<TowerChunkNode> landingPads = GenerateLandingZones(towerCells, chunks);

        BuildArchitecturalEscherStairs(towerCells, chunks);
        BuildNonEuclideanStairPortals(towerCells, chunks, prelinkedPairs);
        BuildSizeShiftPortalPairs(towerCells, chunks, prelinkedPairs);
        BuildEmptyPuzzleFrames(towerCells, chunks);
        BuildSurrealStrangeness(towerCells, chunks);

        foreach (Vector3Int cell in towerCells)
            PlaceVoxel(cell, rebuildMesh: false);

        List<Vector3Int> allChunkCoords = new List<Vector3Int>(_chunks.Keys);
        foreach (Vector3Int chunkCoord in allChunkCoords)
            RebuildChunkMesh(chunkCoord);

        if (PortalManager.Instance != null)
        {
            foreach (var pair in prelinkedPairs)
                PortalManager.Instance.SpawnPrelinkedPortalPair(pair.a, pair.b);
        }

        SpawnTowerPickups(chunks, landingPads);
    }

    private void SpawnTowerPickups(List<TowerChunkNode> chunks, List<TowerChunkNode> landingPads)
    {
        ClearAllPickups();

        List<TowerChunkNode> surfaces = new List<TowerChunkNode>(chunks.Count + landingPads.Count);
        surfaces.AddRange(chunks);
        surfaces.AddRange(landingPads);
        if (surfaces.Count == 0) return;

        SpawnPickupBatch(BeamChargePickup.ChargeType.RedPush, redPickupCount, surfaces);
        SpawnPickupBatch(BeamChargePickup.ChargeType.BluePull, bluePickupCount, surfaces);
    }

    private void SpawnPickupBatch(BeamChargePickup.ChargeType type, int count, List<TowerChunkNode> surfaces)
    {
        for (int i = 0; i < count; i++)
        {
            TowerChunkNode host = surfaces[Random.Range(0, surfaces.Count)];
            int px = Random.Range(host.MinCorner.x + 1, Mathf.Max(host.MinCorner.x + 2, host.MinCorner.x + host.Size.x - 1));
            int pz = Random.Range(host.MinCorner.z + 1, Mathf.Max(host.MinCorner.z + 2, host.MinCorner.z + host.Size.z - 1));
            Vector3Int airCell = new Vector3Int(px, host.TopY + 1, pz);

            if (HasVoxel(airCell) || HasVoxel(airCell + Vector3Int.up))
                continue;

            Vector3 spawnPos = GridToWorldCenter(airCell) + Vector3.up * 0.65f;
            _activePickups.Add(BeamChargePickup.Spawn(type, spawnPos, transform, amount: 1));
        }
    }

    private void BuildOpenMonolithSkeleton(HashSet<Vector3Int> cells)
    {
        int pSize = Mathf.Max(1, cornerPillarSize);
        int[] signs = { -1, 1 };

        foreach (int sx in signs)
        {
            foreach (int sz in signs)
            {
                int gapStart = Random.Range(24, towerHeight - 30);
                int gapLen = Random.Range(6, 12);

                for (int y = 0; y < towerHeight; y++)
                {
                    if (y >= gapStart && y < gapStart + gapLen)
                        continue;

                    for (int dx = 0; dx < pSize; dx++)
                    {
                        for (int dz = 0; dz < pSize; dz++)
                        {
                            int x = sx > 0 ? towerRadius - dx : -towerRadius + dx;
                            int z = sz > 0 ? towerRadius - dz : -towerRadius + dz;
                            cells.Add(new Vector3Int(x, y, z));
                        }
                    }
                }
            }
        }

        for (int y = 26; y < towerHeight - 8; y += 28)
        {
            int side = Random.Range(0, 4);
            for (int u = -towerRadius; u <= towerRadius; u++)
            {
                if (Mathf.Abs(u) <= 3 && (y / 28) % 2 == 0) continue;

                Vector3Int c = side switch
                {
                    0 => new Vector3Int(u, y, towerRadius),
                    1 => new Vector3Int(u, y, -towerRadius),
                    2 => new Vector3Int(towerRadius, y, u),
                    _ => new Vector3Int(-towerRadius, y, u)
                };
                cells.Add(c);
                cells.Add(c + Vector3Int.up);
            }
        }

        for (int x = -4; x <= 4; x++)
        {
            for (int z = -towerRadius + 2; z <= -towerRadius + 8; z++)
            {
                cells.Add(new Vector3Int(x, 0, z));
            }
        }
    }

    private List<TowerChunkNode> GenerateFloatingChunks(HashSet<Vector3Int> cells)
    {
        List<TowerChunkNode> chunks = new List<TowerChunkNode>();
        int innerSpan = towerRadius - cornerPillarSize - 2;
        int tierStep = Mathf.Max(11, (towerHeight - 12) / Mathf.Max(1, tierCount));

        for (int tier = 0; tier < tierCount; tier++)
        {
            int baseY = 6 + tier * tierStep;
            if (baseY >= towerHeight - 10) break;

            int startQuad = (tier * 2 + Random.Range(0, 2)) % 4;

            for (int c = 0; c < 2; c++)
            {
                int quad = (startQuad + c * 2) % 4;
                int qx = (quad == 0 || quad == 3) ? 1 : -1;
                int qz = (quad == 0 || quad == 1) ? 1 : -1;

                for (int attempt = 0; attempt < 10; attempt++)
                {
                    int w = Random.Range(5, 9);
                    int d = Random.Range(5, 9);
                    int thick = Random.Range(2, 4);
                    int y = baseY + (c == 1 ? Random.Range(4, Mathf.Max(5, tierStep - 3)) : 0);

                    int minX = qx > 0
                        ? Random.Range(minChunkGap / 2 + 1, Mathf.Max(minChunkGap / 2 + 2, innerSpan - w + 1))
                        : Random.Range(-innerSpan, Mathf.Min(-minChunkGap / 2 - w, -innerSpan + 2) + 1);
                    int minZ = qz > 0
                        ? Random.Range(minChunkGap / 2 + 1, Mathf.Max(minChunkGap / 2 + 2, innerSpan - d + 1))
                        : Random.Range(-innerSpan, Mathf.Min(-minChunkGap / 2 - d, -innerSpan + 2) + 1);

                    TowerChunkNode candidate = new TowerChunkNode
                    {
                        MinCorner = new Vector3Int(minX, y, minZ),
                        Size = new Vector3Int(w, thick, d)
                    };

                    if (OverlapsWithGap(candidate, chunks, minChunkGap))
                        continue;

                    chunks.Add(candidate);
                    FillBox(cells, candidate.MinCorner, candidate.Size);
                    break;
                }
            }
        }

        return chunks;
    }

    private static bool OverlapsWithGap(TowerChunkNode a, List<TowerChunkNode> existing, int gap)
    {
        foreach (TowerChunkNode b in existing)
        {
            bool overlapX = a.MinCorner.x < b.MinCorner.x + b.Size.x + gap && a.MinCorner.x + a.Size.x + gap > b.MinCorner.x;
            bool overlapY = a.MinCorner.y < b.MinCorner.y + b.Size.y + gap && a.MinCorner.y + a.Size.y + gap > b.MinCorner.y;
            bool overlapZ = a.MinCorner.z < b.MinCorner.z + b.Size.z + gap && a.MinCorner.z + a.Size.z + gap > b.MinCorner.z;
            if (overlapX && overlapY && overlapZ)
                return true;
        }
        return false;
    }

    private static void FillBox(HashSet<Vector3Int> cells, Vector3Int minCorner, Vector3Int size)
    {
        for (int x = minCorner.x; x < minCorner.x + size.x; x++)
            for (int y = minCorner.y; y < minCorner.y + size.y; y++)
                for (int z = minCorner.z; z < minCorner.z + size.z; z++)
                    cells.Add(new Vector3Int(x, y, z));
    }

    private List<TowerChunkNode> GenerateLandingZones(HashSet<Vector3Int> cells, List<TowerChunkNode> chunks)
    {
        List<TowerChunkNode> placedPads = new List<TowerChunkNode>();
        int innerSpan = towerRadius - cornerPillarSize - 1;
        int yStep = Mathf.Max(6, (towerHeight - 14) / Mathf.Max(1, landingZoneCount));

        for (int i = 0; i < landingZoneCount; i++)
        {
            int y = 9 + i * yStep + Random.Range(-2, 3);
            if (y >= towerHeight - 6) break;

            int padSize = Random.Range(4, 6);
            bool isCornerBalcony = (i % 2 == 0);

            Vector3Int minCorner;
            if (isCornerBalcony)
            {
                int sx = (i % 4 < 2) ? 1 : -1;
                int sz = (i % 4 == 0 || i % 4 == 3) ? 1 : -1;
                int x = sx > 0 ? (towerRadius - cornerPillarSize - padSize + 1) : (-towerRadius + cornerPillarSize);
                int z = sz > 0 ? (towerRadius - cornerPillarSize - padSize + 1) : (-towerRadius + cornerPillarSize);
                minCorner = new Vector3Int(x, y, z);
            }
            else
            {
                int x = Random.Range(-innerSpan + 3, innerSpan - padSize - 2);
                int z = Random.Range(-innerSpan + 3, innerSpan - padSize - 2);
                minCorner = new Vector3Int(x, y, z);
            }

            TowerChunkNode pad = new TowerChunkNode
            {
                MinCorner = minCorner,
                Size = new Vector3Int(padSize, 1, padSize)
            };

            if (OverlapsWithGap(pad, chunks, 2) || OverlapsWithGap(pad, placedPads, 2))
                continue;

            placedPads.Add(pad);
            FillBox(cells, pad.MinCorner, pad.Size);
            if (padSize >= 4)
            {
                FillBox(cells, pad.MinCorner + new Vector3Int(1, -1, 1), new Vector3Int(padSize - 2, 1, padSize - 2));
            }
        }

        return placedPads;
    }

    private void BuildArchitecturalEscherStairs(HashSet<Vector3Int> cells, List<TowerChunkNode> chunks)
    {
        Vector3Int[] cardinalHoriz = { Vector3Int.forward, Vector3Int.right, Vector3Int.back, Vector3Int.left };

        for (int i = 0; i < chunks.Count; i++)
        {
            TowerChunkNode chunk = chunks[i];

            if (Random.value > 0.65f) continue;

            Vector3Int dir = cardinalHoriz[(i + Random.Range(0, 4)) % 4];
            Vector3Int side = new Vector3Int(-dir.z, 0, dir.x);
            int steps = Random.Range(5, 9);

            Vector3Int start = chunk.TopCenter + dir * (Mathf.Min(chunk.Size.x, chunk.Size.z) / 2);
            BuildStairFlight(cells, start, dir, side, steps, stairWidth: 2, turnMidway: Random.value < 0.45f);
        }
    }

    private void BuildStairFlight(HashSet<Vector3Int> cells, Vector3Int start, Vector3Int dir, Vector3Int side, int steps, int stairWidth, bool turnMidway)
    {
        Vector3Int cur = start;
        int turnAt = steps / 2;

        for (int s = 0; s < steps; s++)
        {
            if (turnMidway && s == turnAt)
            {
                for (int lx = 0; lx < stairWidth; lx++)
                    for (int lz = 0; lz < stairWidth; lz++)
                        cells.Add(cur + dir * lx + side * lz);

                Vector3Int nextDir = side;
                side = -dir;
                dir = nextDir;
                cur += dir * stairWidth;
            }

            if (cur.y >= towerHeight - 3 || Mathf.Abs(cur.x) >= towerRadius - 1 || Mathf.Abs(cur.z) >= towerRadius - 1)
                break;

            for (int w = 0; w < stairWidth; w++)
            {
                Vector3Int stepCell = cur + side * w;
                cells.Add(stepCell);
                cells.Add(stepCell + Vector3Int.down);
            }

            cur += dir + Vector3Int.up;
        }
    }

    private void BuildNonEuclideanStairPortals(
        HashSet<Vector3Int> cells,
        List<TowerChunkNode> chunks,
        List<(PortalFrameData a, PortalFrameData b)> prelinkedPairs)
    {
        if (chunks.Count < 4) return;

        int pairsToBuild = Mathf.Min(prelinkedStairPairs, chunks.Count / 2);
        int stride = Mathf.Max(2, chunks.Count / Mathf.Max(1, pairsToBuild));

        for (int p = 0; p < pairsToBuild; p++)
        {
            int idxA = Mathf.Clamp(p * stride, 0, chunks.Count - 3);
            int idxB = Mathf.Clamp(idxA + Random.Range(2, 4), idxA + 1, chunks.Count - 1);

            TowerChunkNode chunkA = chunks[idxA];
            TowerChunkNode chunkB = chunks[idxB];

            Vector3Int dirA = (chunkA.TopCenter.x >= 0) ? Vector3Int.left : Vector3Int.right;
            Vector3Int sideA = new Vector3Int(-dirA.z, 0, dirA.x);
            int stairSteps = 4;

            Vector3Int stairStart = chunkA.TopCenter - dirA * 2;
            BuildStairFlight(cells, stairStart, dirA, sideA, stairSteps, stairWidth: 3, turnMidway: false);

            Vector3Int topStepCenter = stairStart + (dirA + Vector3Int.up) * stairSteps + sideA;
            Vector3Int frameAOrigin = topStepCenter - sideA + Vector3Int.up;
            PortalFrameData frameA = StampPortalFrame(cells, frameAOrigin, sideA, Vector3Int.up, -dirA, width: 3, height: 3);

            Vector3Int normalB = (chunkB.TopCenter.z >= 0) ? Vector3Int.back : Vector3Int.forward;
            Vector3Int axisUB = Vector3Int.right;
            Vector3Int frameBOrigin = new Vector3Int(chunkB.TopCenter.x - 1, chunkB.TopY + 1, chunkB.TopCenter.z);
            PortalFrameData frameB = StampPortalFrame(cells, frameBOrigin, axisUB, Vector3Int.up, normalB, width: 3, height: 3);

            prelinkedPairs.Add((frameA, frameB));
        }
    }

    private void BuildSizeShiftPortalPairs(
        HashSet<Vector3Int> cells,
        List<TowerChunkNode> chunks,
        List<(PortalFrameData a, PortalFrameData b)> prelinkedPairs)
    {
        if (chunks.Count < 4) return;

        int pairsToBuild = Mathf.Min(sizeShiftPortalPairs, chunks.Count / 2);

        for (int p = 0; p < pairsToBuild; p++)
        {
            int idxLow = Mathf.Clamp(1 + p * (chunks.Count / Mathf.Max(1, pairsToBuild)), 0, chunks.Count - 2);
            int idxHigh = Mathf.Clamp(idxLow + Random.Range(2, 4), idxLow + 1, chunks.Count - 1);

            TowerChunkNode lowChunk = chunks[idxLow];
            TowerChunkNode highChunk = chunks[idxHigh];

            bool shrinkGoingUp = (p % 2 == 0);
            int sizeLow = shrinkGoingUp ? 4 : 2;
            int sizeHigh = shrinkGoingUp ? 2 : 4;

            Vector3Int lowOrigin = new Vector3Int(lowChunk.MinCorner.x + 1, lowChunk.TopY + 1, lowChunk.TopCenter.z);
            Vector3Int lowNormal = (lowChunk.TopCenter.z >= 0) ? Vector3Int.back : Vector3Int.forward;
            PortalFrameData frameLow = StampPortalFrame(cells, lowOrigin, Vector3Int.right, Vector3Int.up, lowNormal, sizeLow, sizeLow);

            Vector3Int highOrigin = new Vector3Int(highChunk.TopCenter.x, highChunk.TopY + 1, highChunk.MinCorner.z + 1);
            Vector3Int highNormal = (highChunk.TopCenter.x >= 0) ? Vector3Int.left : Vector3Int.right;
            PortalFrameData frameHigh = StampPortalFrame(cells, highOrigin, Vector3Int.forward, Vector3Int.up, highNormal, sizeHigh, sizeHigh);

            prelinkedPairs.Add((frameLow, frameHigh));
        }
    }

    private void BuildEmptyPuzzleFrames(HashSet<Vector3Int> cells, List<TowerChunkNode> chunks)
    {
        if (chunks.Count == 0) return;

        for (int i = 0; i < emptyFreestandingFrames; i++)
        {
            TowerChunkNode chunk = chunks[Random.Range(0, chunks.Count)];
            bool makeHorizontalFloorFrame = (i % 3 == 0) && chunk.Size.x >= 6 && chunk.Size.z >= 6;

            if (makeHorizontalFloorFrame)
            {
                int holeSize = Random.Range(2, 4);
                int hx = chunk.MinCorner.x + (chunk.Size.x - holeSize) / 2;
                int hz = chunk.MinCorner.z + (chunk.Size.z - holeSize) / 2;

                for (int x = hx; x < hx + holeSize; x++)
                    for (int z = hz; z < hz + holeSize; z++)
                        for (int dy = 0; dy < chunk.Size.y; dy++)
                            cells.Remove(new Vector3Int(x, chunk.MinCorner.y + dy, z));
            }
            else
            {
                int w = Random.Range(2, 5);
                int h = Random.Range(2, 5);
                bool alongX = Random.value < 0.5f;

                Vector3Int axisU = alongX ? Vector3Int.right : Vector3Int.forward;
                Vector3Int normal = alongX ? Vector3Int.forward : Vector3Int.right;
                Vector3Int origin = new Vector3Int(
                    chunk.MinCorner.x + 1,
                    chunk.TopY + 1,
                    chunk.MinCorner.z + 1
                );

                StampPortalFrame(cells, origin, axisU, Vector3Int.up, normal, w, h);
            }
        }
    }

    private void BuildSurrealStrangeness(HashSet<Vector3Int> cells, List<TowerChunkNode> chunks)
    {
        Vector3Int[] cardinalHoriz = { Vector3Int.forward, Vector3Int.right, Vector3Int.back, Vector3Int.left };
        int innerSpan = towerRadius - cornerPillarSize - 3;

        for (int i = 0; i < chunks.Count; i++)
        {
            if (Random.value > 0.4f) continue;

            TowerChunkNode chunk = chunks[i];
            if (chunk.MinCorner.y < 10) continue;

            Vector3Int dir = cardinalHoriz[Random.Range(0, 4)];
            Vector3Int side = new Vector3Int(-dir.z, 0, dir.x);
            int steps = Random.Range(4, 8);

            Vector3Int cur = new Vector3Int(chunk.TopCenter.x, chunk.MinCorner.y - 1, chunk.TopCenter.z);
            for (int s = 0; s < steps; s++)
            {
                if (cur.y <= 2 || Mathf.Abs(cur.x) >= towerRadius - 2 || Mathf.Abs(cur.z) >= towerRadius - 2)
                    break;

                for (int w = 0; w < 2; w++)
                {
                    Vector3Int stepCell = cur + side * w;
                    cells.Add(stepCell);
                    cells.Add(stepCell + Vector3Int.up);
                }
                cur += dir + Vector3Int.down;
            }
        }

        for (int c = 0; c < floatingWireframeCubes; c++)
        {
            int sideLen = Random.Range(4, 6);
            int y = Random.Range(14, Mathf.Max(16, towerHeight - 12));
            int ox = Random.Range(-innerSpan + 2, innerSpan - sideLen - 1);
            int oz = Random.Range(-innerSpan + 2, innerSpan - sideLen - 1);

            TowerChunkNode cubeBounds = new TowerChunkNode
            {
                MinCorner = new Vector3Int(ox, y, oz),
                Size = new Vector3Int(sideLen, sideLen, sideLen)
            };

            if (OverlapsWithGap(cubeBounds, chunks, 3))
                continue;

            StampWireframeCube(cells, cubeBounds.MinCorner, sideLen);
        }

        for (int g = 0; g < detachedMidAirGates; g++)
        {
            int w = Random.Range(2, 5);
            int h = Random.Range(2, 5);
            int y = Random.Range(12, Mathf.Max(14, towerHeight - 12));
            int gx = Random.Range(-innerSpan + 2, innerSpan - w - 2);
            int gz = Random.Range(-innerSpan + 2, innerSpan - h - 2);

            bool horizontalGate = (g % 3 == 0);
            if (horizontalGate)
            {
                StampPortalFrame(cells, new Vector3Int(gx, y, gz), Vector3Int.right, Vector3Int.forward, Vector3Int.up, w, h);
            }
            else
            {
                bool alongX = (g % 2 == 0);
                Vector3Int axisU = alongX ? Vector3Int.right : Vector3Int.forward;
                Vector3Int normal = alongX ? Vector3Int.forward : Vector3Int.right;
                StampPortalFrame(cells, new Vector3Int(gx, y, gz), axisU, Vector3Int.up, normal, w, h);
            }
        }
    }

    private void StampWireframeCube(HashSet<Vector3Int> cells, Vector3Int origin, int sideLen)
    {
        int last = sideLen - 1;
        for (int dx = 0; dx < sideLen; dx++)
        {
            for (int dy = 0; dy < sideLen; dy++)
            {
                for (int dz = 0; dz < sideLen; dz++)
                {
                    int boundaryAxes = 0;
                    if (dx == 0 || dx == last) boundaryAxes++;
                    if (dy == 0 || dy == last) boundaryAxes++;
                    if (dz == 0 || dz == last) boundaryAxes++;

                    Vector3Int cell = WrapGridCoord(origin + new Vector3Int(dx, dy, dz));
                    if (boundaryAxes >= 2)
                        cells.Add(cell);
                    else
                        cells.Remove(cell);
                }
            }
        }
    }

    private PortalFrameData StampPortalFrame(
        HashSet<Vector3Int> cells,
        Vector3Int interiorMinCell,
        Vector3Int axisU,
        Vector3Int axisV,
        Vector3Int normal,
        int width,
        int height)
    {
        List<Vector3Int> frameVoxels = new List<Vector3Int>();

        for (int u = -1; u <= width; u++)
        {
            for (int v = -1; v <= height; v++)
            {
                Vector3Int cell = WrapGridCoord(interiorMinCell + axisU * u + axisV * v);
                if (cell.y < 0) continue;

                bool isInterior = (u >= 0 && u < width && v >= 0 && v < height);
                if (isInterior)
                {
                    cells.Remove(cell);
                    cells.Remove(WrapGridCoord(cell + normal));
                    cells.Remove(WrapGridCoord(cell - normal));
                }
                else
                {
                    cells.Add(cell);
                    frameVoxels.Add(cell);
                }
            }
        }

        Vector3 minCenter = GridToWorldCenter(interiorMinCell);
        Vector3 maxCenter = GridToWorldCenter(interiorMinCell + axisU * (width - 1) + axisV * (height - 1));
        Vector3 right = Vector3.Cross((Vector3)axisV, (Vector3)normal).normalized;
        if (right.sqrMagnitude < 0.01f)
            right = (Vector3)axisU;

        return new PortalFrameData
        {
            WorldCenter = (minCenter + maxCenter) * 0.5f,
            Normal = ((Vector3)normal).normalized,
            RightAxis = right,
            UpAxis = ((Vector3)axisV).normalized,
            Size = new Vector2(width, height),
            FrameVoxels = frameVoxels
        };
    }

    private void OnDestroy()
    {
        ClearAllVoxels();
    }
}