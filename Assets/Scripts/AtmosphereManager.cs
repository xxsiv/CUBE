using UnityEngine;

public class AtmosphereManager : MonoBehaviour
{
    [Header("Void & Fog")]
    [SerializeField] private Color voidColor = new Color(0.02f, 0.02f, 0.02f, 1f);
    [SerializeField] private float fogStartDistance = 35f;
    [SerializeField] private float fogEndDistance = 155f;

    [Header("Shadow Removal")]
    [SerializeField] private bool disableAllShadows = true;

    private void Awake()
    {
        ApplyAtmosphere();
    }

    public void ApplyAtmosphere()
    {
        RenderSettings.fog = true;
        RenderSettings.fogMode = FogMode.Linear;
        RenderSettings.fogColor = voidColor;
        RenderSettings.fogStartDistance = fogStartDistance;
        RenderSettings.fogEndDistance = fogEndDistance;
        RenderSettings.skybox = null;
        RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
        RenderSettings.ambientLight = new Color(0.03f, 0.03f, 0.03f, 1f);

        if (disableAllShadows)
        {
            foreach (Light l in FindObjectsByType<Light>(FindObjectsSortMode.None))
            {
                l.shadows = LightShadows.None;
            }

            if (ToroidalDesertGenerator.Instance != null &&
                ToroidalDesertGenerator.Instance.TryGetComponent(out Renderer desertRend))
            {
                desertRend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                desertRend.receiveShadows = false;
            }
        }

        Camera mainCam = Camera.main;
        if (mainCam != null)
        {
            mainCam.clearFlags = CameraClearFlags.SolidColor;
            mainCam.backgroundColor = voidColor;
        }
    }
}