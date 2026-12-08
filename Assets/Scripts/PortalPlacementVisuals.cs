using UnityEngine;

public class PortalPlacementVisuals : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private PlayerHotbarTools hotbarTools;
    [SerializeField] private Transform cameraTransform;
    [SerializeField] private float reachDistance = 55f;
    [SerializeField] private LayerMask interactLayers;

    [Header("Selector & Line Colors")]
    [SerializeField] private Color hoverValidColor = new Color(0.85f, 0.85f, 0.85f, 1f);
    [SerializeField] private Color lockedFrameAColor = new Color(1f, 1f, 1f, 1f);
    [SerializeField] private Color tetherAimingColor = new Color(0.65f, 0.65f, 0.65f, 0.9f);
    [SerializeField] private Color tetherSnapColor = new Color(1f, 1f, 1f, 1f);
    [SerializeField] private float lineWidth = 0.045f;

    private LineRenderer _hoverFrameLine;
    private LineRenderer _lockedFrameALine;
    private LineRenderer _connectionTether;

    private void Awake()
    {
        if (hotbarTools == null) hotbarTools = GetComponent<PlayerHotbarTools>();
        if (cameraTransform == null)
        {
            Camera childCam = GetComponentInChildren<Camera>();
            if (childCam != null) cameraTransform = childCam.transform;
        }
        if (interactLayers.value == 0)
            interactLayers = LayerMask.GetMask("Ground", "Voxel", "Monolith");

        _hoverFrameLine = CreateLine("PortalHoverSelector", 4, true, lineWidth);
        _lockedFrameALine = CreateLine("PortalLockedSelectorA", 4, true, lineWidth * 1.35f);
        _connectionTether = CreateLine("PortalConnectionTether", 24, false, lineWidth * 0.9f);
    }

    private LineRenderer CreateLine(string objName, int pointCount, bool loop, float width)
    {
        GameObject go = new GameObject(objName);
        LineRenderer lr = go.AddComponent<LineRenderer>();
        lr.positionCount = pointCount;
        lr.loop = loop;
        lr.useWorldSpace = true;
        lr.startWidth = width;
        lr.endWidth = width;
        lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        lr.receiveShadows = false;

        Shader s = Shader.Find("Universal Render Pipeline/Unlit");
        if (s == null) s = Shader.Find("Sprites/Default");
        lr.sharedMaterial = new Material(s);
        lr.enabled = false;
        return lr;
    }

    private void LateUpdate()
    {
        bool isPortalTool = hotbarTools != null && hotbarTools.ActiveTool == PlayerHotbarTools.ToolType.PortalTool;
        bool hasPendingA = PortalManager.Instance != null && PortalManager.Instance.HasPendingFrameA;

        if (!isPortalTool && !hasPendingA)
        {
            HideAll();
            return;
        }

        bool hoveringValid = false;
        PortalFrameData hoveredFrame = default;
        Vector3 aimFallbackPoint = cameraTransform.position + cameraTransform.forward * 6f;

        if (isPortalTool && cameraTransform != null)
        {
            Ray aimRay = new Ray(cameraTransform.position, cameraTransform.forward);
            hoveringValid = PortalFrameDetector.TryDetectFrameAlongRay(aimRay, reachDistance, out hoveredFrame);

            if (!hoveringValid && Physics.Raycast(aimRay, out RaycastHit hit, reachDistance, interactLayers, QueryTriggerInteraction.Ignore))
            {
                aimFallbackPoint = hit.point;
                if (hit.collider.gameObject.layer == LayerMask.NameToLayer("Voxel"))
                {
                    Vector3Int seedEmpty = VoxelWorldManager.Instance.WorldToGrid(hit.point + hit.normal * 0.5f);
                    Vector3Int gridNormal = Vector3Int.RoundToInt(hit.normal);
                    hoveringValid = PortalFrameDetector.TryDetectFrame(seedEmpty, gridNormal, cameraTransform.forward, out hoveredFrame);
                }
            }
        }

        if (hoveringValid)
            DrawFrameOutline(_hoverFrameLine, hoveredFrame, hoverValidColor);
        else
            _hoverFrameLine.enabled = false;

        if (hasPendingA && PortalManager.Instance.PendingFrameA.HasValue)
        {
            PortalFrameData frameA = PortalManager.Instance.PendingFrameA.Value;
            DrawFrameOutline(_lockedFrameALine, frameA, lockedFrameAColor);

            bool snappingToB = hoveringValid && Vector3.Distance(frameA.WorldCenter, hoveredFrame.WorldCenter) >= 0.5f;
            Vector3 endPos = snappingToB ? hoveredFrame.WorldCenter : aimFallbackPoint;
            Vector3 endNormal = snappingToB ? hoveredFrame.Normal : -cameraTransform.forward;

            DrawCurvedTether(_connectionTether, frameA.WorldCenter, frameA.Normal, endPos, endNormal, snappingToB ? tetherSnapColor : tetherAimingColor);
        }
        else
        {
            _lockedFrameALine.enabled = false;
            _connectionTether.enabled = false;
        }
    }

    private void DrawFrameOutline(LineRenderer lr, PortalFrameData frame, Color color)
    {
        float halfW = frame.Size.x * 0.5f - 0.03f;
        float halfH = frame.Size.y * 0.5f - 0.03f;
        Vector3 c = frame.WorldCenter;
        Vector3 r = frame.RightAxis * halfW;
        Vector3 u = frame.UpAxis * halfH;

        lr.positionCount = 4;
        lr.SetPosition(0, c - r - u);
        lr.SetPosition(1, c + r - u);
        lr.SetPosition(2, c + r + u);
        lr.SetPosition(3, c - r + u);

        SetLineColor(lr, color);
        lr.enabled = true;
    }

    private void DrawCurvedTether(LineRenderer lr, Vector3 start, Vector3 startNormal, Vector3 end, Vector3 endNormal, Color color)
    {
        float dist = Vector3.Distance(start, end);
        float tangentLen = Mathf.Clamp(dist * 0.35f, 0.5f, 6f);

        Vector3 p0 = start;
        Vector3 p1 = start + startNormal * tangentLen;
        Vector3 p2 = end + endNormal * tangentLen;
        Vector3 p3 = end;

        int segments = 24;
        lr.positionCount = segments;
        for (int i = 0; i < segments; i++)
        {
            float t = i / (float)(segments - 1);
            float omt = 1f - t;
            Vector3 pt = (omt * omt * omt) * p0
                       + (3f * omt * omt * t) * p1
                       + (3f * omt * t * t) * p2
                       + (t * t * t) * p3;
            lr.SetPosition(i, pt);
        }

        SetLineColor(lr, color);
        lr.enabled = true;
    }

    private void SetLineColor(LineRenderer lr, Color col)
    {
        lr.startColor = col;
        lr.endColor = col;
        if (lr.sharedMaterial != null)
        {
            lr.sharedMaterial.SetColor("_BaseColor", col);
            lr.sharedMaterial.SetColor("_Color", col);
        }
    }

    private void HideAll()
    {
        if (_hoverFrameLine != null) _hoverFrameLine.enabled = false;
        if (_lockedFrameALine != null) _lockedFrameALine.enabled = false;
        if (_connectionTether != null) _connectionTether.enabled = false;
    }

    private void OnDestroy()
    {
        if (_hoverFrameLine != null) Destroy(_hoverFrameLine.gameObject);
        if (_lockedFrameALine != null) Destroy(_lockedFrameALine.gameObject);
        if (_connectionTether != null) Destroy(_connectionTether.gameObject);
    }
}