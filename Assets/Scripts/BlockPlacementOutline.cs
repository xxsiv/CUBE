using System.Collections.Generic;
using UnityEngine;

public class BlockPlacementOutline : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private PlayerHotbarTools hotbarTools;
    [SerializeField] private Transform cameraTransform;
    [SerializeField] private CapsuleCollider playerCollider;
    [SerializeField] private float reachDistance = 12f;
    [SerializeField] private LayerMask interactLayers;

    [Header("Outline Appearance")]
    [SerializeField] private Color validColor = new Color(0.9f, 0.9f, 0.9f, 1f);
    [SerializeField] private Color blockedColor = new Color(0.85f, 0.15f, 0.15f, 1f);
    [SerializeField] private float outlineScale = 0.996f;

    private Mesh _wireMesh;
    private Material _validMat;
    private Material _blockedMat;
    private readonly List<MeshRenderer> _pool = new List<MeshRenderer>();

    private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    private static readonly int ColorId = Shader.PropertyToID("_Color");

    private void Awake()
    {
        if (hotbarTools == null) hotbarTools = GetComponent<PlayerHotbarTools>();
        if (playerCollider == null) playerCollider = GetComponent<CapsuleCollider>();

        if (cameraTransform == null)
        {
            Camera childCam = GetComponentInChildren<Camera>();
            if (childCam != null) cameraTransform = childCam.transform;
        }

        if (interactLayers.value == 0)
            interactLayers = LayerMask.GetMask("Ground", "Voxel", "Monolith");

        BuildSharedResources();
    }

    private void BuildSharedResources()
    {
        Shader unlitShader = Shader.Find("Universal Render Pipeline/Unlit");
        if (unlitShader == null) unlitShader = Shader.Find("Unlit/Color");

        _validMat = new Material(unlitShader);
        _validMat.SetColor(BaseColorId, validColor);
        _validMat.SetColor(ColorId, validColor);

        _blockedMat = new Material(unlitShader);
        _blockedMat.SetColor(BaseColorId, blockedColor);
        _blockedMat.SetColor(ColorId, blockedColor);

        float h = 0.5f * outlineScale;
        Vector3[] verts =
        {
            new Vector3(-h, -h, -h), new Vector3( h, -h, -h),
            new Vector3( h, -h,  h), new Vector3(-h, -h,  h),
            new Vector3(-h,  h, -h), new Vector3( h,  h, -h),
            new Vector3( h,  h,  h), new Vector3(-h,  h,  h)
        };

        int[] indices =
        {
            0, 1, 1, 2, 2, 3, 3, 0,
            4, 5, 5, 6, 6, 7, 7, 4,
            0, 4, 1, 5, 2, 6, 3, 7
        };

        _wireMesh = new Mesh { name = "WireframeVoxelOutline" };
        _wireMesh.vertices = verts;
        _wireMesh.SetIndices(indices, MeshTopology.Lines, 0);
    }

    private MeshRenderer GetOrCreateOutline(int index)
    {
        while (_pool.Count <= index)
        {
            GameObject go = new GameObject($"VoxelOutline_{_pool.Count}");
            go.AddComponent<MeshFilter>().sharedMesh = _wireMesh;
            MeshRenderer mr = go.AddComponent<MeshRenderer>();
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            go.SetActive(false);
            _pool.Add(mr);
        }
        return _pool[index];
    }

    private void HideFrom(int startIndex)
    {
        for (int i = startIndex; i < _pool.Count; i++)
        {
            if (_pool[i] != null && _pool[i].gameObject.activeSelf)
                _pool[i].gameObject.SetActive(false);
        }
    }

    private void LateUpdate()
    {
        if (hotbarTools == null || cameraTransform == null || VoxelWorldManager.Instance == null ||
            hotbarTools.ActiveTool != PlayerHotbarTools.ToolType.BlackCube)
        {
            HideFrom(0);
            return;
        }

        if (hotbarTools.IsDraggingFrame)
        {
            var coords = hotbarTools.DragPreviewCoords;
            for (int i = 0; i < coords.Count; i++)
            {
                ShowOutlineAt(i, coords[i]);
            }
            HideFrom(coords.Count);
            return;
        }

        if (!Physics.Raycast(cameraTransform.position, cameraTransform.forward, out RaycastHit hit, reachDistance, interactLayers, QueryTriggerInteraction.Ignore))
        {
            HideFrom(0);
            return;
        }

        int hitLayer = hit.collider.gameObject.layer;
        bool isVoxel = hitLayer == LayerMask.NameToLayer("Voxel");
        bool isGround = hitLayer == LayerMask.NameToLayer("Ground");

        if (!isVoxel && !isGround)
        {
            HideFrom(0);
            return;
        }

        Vector3Int placeCoord = isGround
            ? VoxelWorldManager.Instance.WorldToGrid(new Vector3(hit.point.x, 0.1f, hit.point.z))
            : VoxelWorldManager.Instance.WorldToGrid(hit.point + hit.normal * 0.5f);

        ShowOutlineAt(0, placeCoord);
        HideFrom(1);
    }

    private void ShowOutlineAt(int poolIndex, Vector3Int coord)
    {
        Vector3 center = VoxelWorldManager.Instance.GridToWorldCenter(coord);
        bool blocked = playerCollider != null && new Bounds(center, Vector3.one * 0.9f).Intersects(playerCollider.bounds);

        MeshRenderer mr = GetOrCreateOutline(poolIndex);
        mr.transform.position = center;
        mr.sharedMaterial = blocked ? _blockedMat : _validMat;
        if (!mr.gameObject.activeSelf)
            mr.gameObject.SetActive(true);
    }

    private void OnDestroy()
    {
        foreach (MeshRenderer mr in _pool)
        {
            if (mr != null) Destroy(mr.gameObject);
        }
        if (_wireMesh != null) Destroy(_wireMesh);
        if (_validMat != null) Destroy(_validMat);
        if (_blockedMat != null) Destroy(_blockedMat);
    }
}