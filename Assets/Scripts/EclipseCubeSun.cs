using UnityEngine;

[ExecuteAlways]
public class EclipseCubeSun : MonoBehaviour
{
    [Header("Hierarchy")]
    [SerializeField] private Transform blackCubeTransform;
    [SerializeField] private Transform haloQuadTransform;
    [SerializeField] private Light directionalLight;
    [SerializeField] private Camera targetCamera;

    [Header("Sky Placement")]
    [Range(10f, 89f)]
    [SerializeField] private float elevationAngle = 62f;
    [Range(0f, 360f)]
    [SerializeField] private float azimuthAngle = 35f;
    [SerializeField] private float skyDistance = 280f;
    [SerializeField] private float haloOffsetBehindCube = 45f;

    [Header("Rotation")]
    [SerializeField] private Vector3 rotationSpeed = new Vector3(6f, 11f, 4f);

    private Vector3 GetSkyDirection()
    {
        float elevRad = elevationAngle * Mathf.Deg2Rad;
        float azimRad = azimuthAngle * Mathf.Deg2Rad;

        float cosElev = Mathf.Cos(elevRad);
        return new Vector3(
            cosElev * Mathf.Sin(azimRad),
            Mathf.Sin(elevRad),
            cosElev * Mathf.Cos(azimRad)
        ).normalized;
    }

    private void OnEnable()
    {
        ResolveReferences();
        SyncSunAndLight();
    }

    private void OnValidate()
    {
        ResolveReferences();
        SyncSunAndLight();
    }

    private void Update()
    {
        if (Application.isPlaying && blackCubeTransform != null)
            blackCubeTransform.Rotate(rotationSpeed * Time.deltaTime, Space.Self);
    }

    private void LateUpdate()
    {
        SyncSunAndLight();
    }

    private void ResolveReferences()
    {
        if (directionalLight == null)
        {
            foreach (Light l in FindObjectsByType<Light>(FindObjectsSortMode.None))
            {
                if (l.type == LightType.Directional)
                {
                    directionalLight = l;
                    break;
                }
            }
        }

        if (targetCamera == null)
        {
            targetCamera = Camera.main;
            if (targetCamera == null)
                targetCamera = FindFirstObjectByType<Camera>();
        }
    }

    private void SyncSunAndLight()
    {
        Vector3 dir = GetSkyDirection();

        if (directionalLight != null)
            directionalLight.transform.rotation = Quaternion.LookRotation(-dir, Vector3.up);

        Vector3 anchorPos = targetCamera != null ? targetCamera.transform.position : Vector3.zero;
        transform.position = anchorPos + dir * skyDistance;

        if (blackCubeTransform != null)
            blackCubeTransform.localPosition = Vector3.zero;

        if (haloQuadTransform != null)
        {
            haloQuadTransform.position = transform.position + dir * haloOffsetBehindCube;
            Vector3 upVec = targetCamera != null ? targetCamera.transform.up : Vector3.up;
            haloQuadTransform.rotation = Quaternion.LookRotation(haloQuadTransform.position - anchorPos, upVec);
        }
    }
}