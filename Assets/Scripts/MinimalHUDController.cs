using UnityEngine;

public class MinimalHUDController : MonoBehaviour
{
    [SerializeField] private PlayerHotbarTools hotbarTools;
    [SerializeField] private Transform playerTransform;
    [SerializeField] private MomentumPlayerController playerController;
    [SerializeField] private RisingWhiteFluid risingFluid;
    [SerializeField] private float dangerMarginMeters = 8f;

    private Texture2D _pixelTex;
    private GUIStyle _labelStyle;
    private GUIStyle _scaleNormalStyle;
    private GUIStyle _scaleShiftedStyle;
    private GUIStyle _fluidCountdownStyle;
    private GUIStyle _fluidWarningStyle;
    private GUIStyle _slotStyle;
    private GUIStyle _activeSlotStyle;

    private static readonly string[] ToolLabels = { "1  CUBE", "2  PULL", "3  PUSH", "4  PORTAL" };

    private void Awake()
    {
        _pixelTex = new Texture2D(1, 1);
        _pixelTex.SetPixel(0, 0, Color.white);
        _pixelTex.Apply();

        if (hotbarTools == null)
            hotbarTools = FindFirstObjectByType<PlayerHotbarTools>();

        if (playerTransform == null && hotbarTools != null)
            playerTransform = hotbarTools.transform;

        if (playerController == null && playerTransform != null)
            playerController = playerTransform.GetComponent<MomentumPlayerController>();

        if (risingFluid == null)
            risingFluid = FindFirstObjectByType<RisingWhiteFluid>();
    }

    private void EnsureStyles()
    {
        if (_labelStyle != null) return;

        _labelStyle = new GUIStyle(GUI.skin.label)
        {
            fontSize = 14,
            fontStyle = FontStyle.Bold,
            alignment = TextAnchor.UpperLeft
        };
        _labelStyle.normal.textColor = new Color(0.9f, 0.9f, 0.9f, 1f);

        _scaleNormalStyle = new GUIStyle(_labelStyle);
        _scaleNormalStyle.normal.textColor = new Color(0.6f, 0.6f, 0.6f, 1f);

        _scaleShiftedStyle = new GUIStyle(_labelStyle);
        _scaleShiftedStyle.normal.textColor = Color.white;

        _fluidCountdownStyle = new GUIStyle(_labelStyle);
        _fluidCountdownStyle.normal.textColor = new Color(0.75f, 0.75f, 0.75f, 1f);

        _fluidWarningStyle = new GUIStyle(_labelStyle);
        _fluidWarningStyle.normal.textColor = new Color(1f, 0.25f, 0.25f, 1f);

        _slotStyle = new GUIStyle(GUI.skin.label)
        {
            fontSize = 12,
            fontStyle = FontStyle.Bold,
            alignment = TextAnchor.MiddleCenter
        };
        _slotStyle.normal.textColor = new Color(0.65f, 0.65f, 0.65f, 1f);

        _activeSlotStyle = new GUIStyle(_slotStyle);
        _activeSlotStyle.normal.textColor = Color.black;
    }

    private void OnGUI()
    {
        if (SimpleMenuController.IsMenuOpen)
            return;
        EnsureStyles();

        DrawCrosshair();
        DrawTelemetry();
        DrawHotbar();
    }

    private void DrawCrosshair()
    {
        float cx = Screen.width * 0.5f;
        float cy = Screen.height * 0.5f;

        Color reticleColor = Color.white;
        if (hotbarTools != null)
        {
            switch (hotbarTools.ActiveTool)
            {
                case PlayerHotbarTools.ToolType.BluePull: reticleColor = new Color(0.25f, 0.6f, 1f, 1f); break;
                case PlayerHotbarTools.ToolType.RedPush:  reticleColor = new Color(1f, 0.25f, 0.25f, 1f); break;
                case PlayerHotbarTools.ToolType.PortalTool:
                    DrawBorderedRect(new Rect(cx - 6f, cy - 6f, 12f, 12f), Color.clear, Color.white, 1f);
                    return;
            }
        }

        DrawRect(new Rect(cx - 7f, cy - 0.5f, 5f, 1f), reticleColor);
        DrawRect(new Rect(cx + 2f, cy - 0.5f, 5f, 1f), reticleColor);
        DrawRect(new Rect(cx - 0.5f, cy - 7f, 1f, 5f), reticleColor);
        DrawRect(new Rect(cx - 0.5f, cy + 2f, 1f, 5f), reticleColor);
    }

    private void DrawTelemetry()
    {
        string timerStr = "SANDBOX // RIGHT-CLICK MONOLITH";
        string altStr = "ALT 0.0m  |  PEAK 0.0m";
        float curAlt = playerTransform != null ? Mathf.Max(0f, playerTransform.position.y) : 0f;

        if (GameLoopManager.Instance != null)
        {
            var state = GameLoopManager.Instance.CurrentState;
            if (state == GameLoopManager.GameState.Climbing)
            {
                float rem = GameLoopManager.Instance.TimeRemaining;
                int mins = Mathf.FloorToInt(rem / 60f);
                int secs = Mathf.FloorToInt(rem % 60f);
                timerStr = $"{mins:00}:{secs:00}";
            }
            else if (state == GameLoopManager.GameState.Finished)
            {
                timerStr = "00:00 // FINISHED";
            }

            altStr = $"ALT {curAlt:F1}m  |  PEAK {GameLoopManager.Instance.MaxHeightReached:F1}m";
        }

        float currentScale = playerController != null
            ? playerController.CurrentScale
            : (playerTransform != null ? playerTransform.localScale.x : 1f);

        bool isScaleShifted = Mathf.Abs(currentScale - 1f) >= 0.01f;
        string scaleStr = isScaleShifted
            ? $"SCALE {currentScale:0.0#}x  [SPACE TO RESET]"
            : "SCALE 1.0x";

        if (risingFluid == null)
            risingFluid = FindFirstObjectByType<RisingWhiteFluid>();

        bool showFluidLine = false;
        bool isFluidDanger = false;
        string fluidStr = string.Empty;

        if (risingFluid != null && GameLoopManager.Instance != null &&
            GameLoopManager.Instance.CurrentState == GameLoopManager.GameState.Climbing)
        {
            if (risingFluid.IsCountingDown)
            {
                showFluidLine = true;
                float t = risingFluid.TimeUntilRise;
                int fMins = Mathf.FloorToInt(t / 60f);
                int fSecs = Mathf.FloorToInt(t % 60f);
                fluidStr = $"VOID SURGE IN {fMins:00}:{fSecs:00}";
                isFluidDanger = t <= 10f;
            }
            else if (risingFluid.IsRising)
            {
                showFluidLine = true;
                float fluidY = risingFluid.CurrentHeight;
                float margin = curAlt - fluidY;
                isFluidDanger = margin <= dangerMarginMeters;
                fluidStr = isFluidDanger
                    ? $"FLUID {fluidY:F1}m  |  WARNING +{Mathf.Max(0f, margin):F1}m"
                    : $"FLUID {fluidY:F1}m  |  CLEAR +{margin:F1}m";
            }
        }

        float panelHeight = showFluidLine ? 92f : 72f;
        Rect panel = new Rect(20f, 20f, 330f, panelHeight);

        bool flashAlert = isFluidDanger && (Mathf.FloorToInt(Time.unscaledTime * 4f) % 2 == 0);
        Color borderCol = flashAlert
            ? new Color(1f, 0.25f, 0.25f, 1f)
            : (isScaleShifted || isFluidDanger ? Color.white : new Color(0.35f, 0.35f, 0.35f, 1f));

        DrawBorderedRect(panel, new Color(0.03f, 0.03f, 0.03f, 0.85f), borderCol, 1f);

        GUI.Label(new Rect(panel.x + 10f, panel.y + 6f, panel.width - 20f, 20f), timerStr, _labelStyle);
        GUI.Label(new Rect(panel.x + 10f, panel.y + 26f, panel.width - 20f, 20f), altStr, _labelStyle);
        GUI.Label(new Rect(panel.x + 10f, panel.y + 46f, panel.width - 20f, 20f), scaleStr, isScaleShifted ? _scaleShiftedStyle : _scaleNormalStyle);

        if (showFluidLine)
        {
            GUIStyle activeFluidStyle = (isFluidDanger && flashAlert) ? _fluidWarningStyle : (isFluidDanger ? _scaleShiftedStyle : _fluidCountdownStyle);
            GUI.Label(new Rect(panel.x + 10f, panel.y + 66f, panel.width - 20f, 20f), fluidStr, activeFluidStyle);
        }
    }

    private void DrawHotbar()
    {
        int activeIdx = hotbarTools != null ? (int)hotbarTools.ActiveTool : 0;

        float slotW = 104f;
        float slotH = 28f;
        float gap = 6f;
        float totalW = slotW * 4f + gap * 3f;
        float startX = (Screen.width - totalW) * 0.5f;
        float startY = Screen.height - slotH - 22f;

        for (int i = 0; i < 4; i++)
        {
            Rect r = new Rect(startX + i * (slotW + gap), startY, slotW, slotH);
            bool isActive = (i == activeIdx);

            string label = ToolLabels[i];
            bool depleted = false;

            if (hotbarTools != null && hotbarTools.HasFiniteCharges)
            {
                if (i == 1)
                {
                    label = $"2  PULL [{hotbarTools.PullCharges}]";
                    depleted = hotbarTools.PullCharges <= 0;
                }
                else if (i == 2)
                {
                    label = $"3  PUSH [{hotbarTools.PushCharges}]";
                    depleted = hotbarTools.PushCharges <= 0;
                }
            }

            Color fill = isActive
                ? (depleted ? new Color(0.25f, 0.25f, 0.25f, 0.9f) : GetToolHighlightColor(i))
                : new Color(0.03f, 0.03f, 0.03f, 0.85f);
            Color border = isActive ? Color.white : new Color(0.35f, 0.35f, 0.35f, 1f);

            DrawBorderedRect(r, fill, border, 1f);
            GUI.Label(r, label, isActive && !depleted ? _activeSlotStyle : _slotStyle);
        }
    }

    private Color GetToolHighlightColor(int index)
    {
        return index switch
        {
            1 => new Color(0.35f, 0.7f, 1f, 1f),
            2 => new Color(1f, 0.35f, 0.35f, 1f),
            _ => new Color(0.92f, 0.92f, 0.92f, 1f)
        };
    }

    private void DrawRect(Rect rect, Color col)
    {
        Color prev = GUI.color;
        GUI.color = col;
        GUI.DrawTexture(rect, _pixelTex);
        GUI.color = prev;
    }

    private void DrawBorderedRect(Rect rect, Color fill, Color border, float t)
    {
        if (fill.a > 0f) DrawRect(rect, fill);
        DrawRect(new Rect(rect.x, rect.y, rect.width, t), border);
        DrawRect(new Rect(rect.x, rect.yMax - t, rect.width, t), border);
        DrawRect(new Rect(rect.x, rect.y, t, rect.height), border);
        DrawRect(new Rect(rect.xMax - t, rect.y, t, rect.height), border);
    }

    private void OnDestroy()
    {
        if (_pixelTex != null) Destroy(_pixelTex);
    }
}