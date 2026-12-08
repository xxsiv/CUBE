using UnityEngine;
using UnityEngine.Events;
using UnityEngine.InputSystem;

public class SimpleMenuController : MonoBehaviour
{
    public static bool IsMenuOpen { get; private set; }

    [Header("Menu Settings")]
    [SerializeField] private bool startInMenu = true;
    [SerializeField] private string titleText = "■";
    [SerializeField] private string playButtonText = "PLAY";
    [SerializeField] private string resetButtonText = "RESET RUN";
    [SerializeField] private string quitButtonText = "QUIT";
    [SerializeField] private string controlHintText = "WASD: Move  •  Mouse: Tools  •  Space: Reset Scale  •  Esc: Menu";
    [SerializeField] private Color backgroundColor = new Color(0f, 0f, 0f, 0.92f);

    [Header("Reset Run References")]
    [SerializeField] private MomentumPlayerController playerController;
    [Tooltip("Optional. If left empty, caches the player's starting position at Awake.")]
    [SerializeField] private Transform spawnPoint;
    [Tooltip("Hook up your climb-charge manager's ResetCharges() method here.")]
    [SerializeField] private UnityEvent onResetRun;

    private Vector3 _initialSpawnPos;
    private Quaternion _initialSpawnRot = Quaternion.identity;

    private Texture2D _bgTex;
    private Texture2D _whiteTex;
    private Texture2D _blackTex;
    private GUIStyle _titleStyle;
    private GUIStyle _buttonStyle;
    private GUIStyle _hintStyle;
    private bool _stylesReady;

    private void Awake()
    {
        _bgTex = MakeSolidTex(backgroundColor);
        _whiteTex = MakeSolidTex(Color.white);
        _blackTex = MakeSolidTex(Color.black);

        if (playerController == null)
            playerController = FindFirstObjectByType<MomentumPlayerController>();

        if (spawnPoint != null)
        {
            _initialSpawnPos = spawnPoint.position;
            _initialSpawnRot = spawnPoint.rotation;
        }
        else if (playerController != null)
        {
            _initialSpawnPos = playerController.transform.position;
            _initialSpawnRot = playerController.CameraTransform != null
                ? playerController.CameraTransform.rotation
                : playerController.transform.rotation;
        }

        if (startInMenu)
            OpenMenu();
        else
            CloseMenu();
    }

    private void Update()
    {
        if (Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame)
        {
            if (!IsMenuOpen)
                OpenMenu();
        }

        if (!IsMenuOpen) return;

        // Guarantee no other script or Awake execution order keeps the cursor locked
        if (Cursor.lockState != CursorLockMode.None)
            Cursor.lockState = CursorLockMode.None;
        if (!Cursor.visible)
            Cursor.visible = true;

        // Trigger on release so clicking PLAY never leaks a mouse-down press into tool scripts
        if (Mouse.current != null && Mouse.current.leftButton.wasReleasedThisFrame)
        {
            Vector2 guiMouse = GetGuiMousePosition();
            if (GetButtonRect(0).Contains(guiMouse)) CloseMenu();
            else if (GetButtonRect(1).Contains(guiMouse)) ResetRun();
            else if (GetButtonRect(2).Contains(guiMouse)) QuitGame();
        }
    }

    public void OpenMenu()
    {
        IsMenuOpen = true;
        Time.timeScale = 0f;
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
    }

    public void CloseMenu()
    {
        IsMenuOpen = false;
        Time.timeScale = 1f;
        Cursor.lockState = CursorLockMode.Locked;
        Cursor.visible = false;
    }

    public void ResetRun()
    {
        if (PortalManager.Instance != null)
            PortalManager.Instance.ClearAllPlayerPortals();

        if (playerController != null)
        {
            Vector3 targetPos = spawnPoint != null ? spawnPoint.position : _initialSpawnPos;
            Quaternion targetRot = spawnPoint != null ? spawnPoint.rotation : _initialSpawnRot;

            playerController.TeleportThroughPortal(
                targetPos,
                Vector3.zero,
                targetRot * Vector3.forward,
                newUniformScale: 1f,
                preserveCameraOrientation: false,
                exactCameraRotation: targetRot
            );

            PlayerCharacterVisuals visuals = playerController.GetComponentInChildren<PlayerCharacterVisuals>();
            if (visuals != null)
                visuals.SnapRotationToYaw();

            playerController.BroadcastMessage("ResetCharges", SendMessageOptions.DontRequireReceiver);
        }

        onResetRun?.Invoke();

        CloseMenu();
    }

    public void QuitGame()
    {
        Time.timeScale = 1f;
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }

    private Rect GetButtonRect(int index)
    {
        float btnW = 190f;
        float btnH = 44f;
        float gap = 12f;
        float startX = (Screen.width - btnW) * 0.5f;
        float startY = Screen.height * 0.5f + 25f;
        return new Rect(startX, startY + (btnH + gap) * index, btnW, btnH);
    }

    private Vector2 GetGuiMousePosition()
    {
        if (Mouse.current != null)
        {
            Vector2 raw = Mouse.current.position.ReadValue();
            return new Vector2(raw.x, Screen.height - raw.y);
        }
        return Event.current != null ? Event.current.mousePosition : Vector2.zero;
    }

    private void InitStyles()
    {
        if (_stylesReady) return;

        _titleStyle = new GUIStyle(GUI.skin.label)
        {
            alignment = TextAnchor.MiddleCenter,
            fontSize = 96,
            fontStyle = FontStyle.Normal
        };
        _titleStyle.normal.textColor = Color.white;

        _buttonStyle = new GUIStyle(GUI.skin.label)
        {
            alignment = TextAnchor.MiddleCenter,
            fontSize = 22,
            fontStyle = FontStyle.Bold,
            border = new RectOffset(0, 0, 0, 0),
            padding = new RectOffset(0, 0, 0, 0)
        };
        _buttonStyle.normal.textColor = Color.white;
        _buttonStyle.normal.background = null;

        _hintStyle = new GUIStyle(GUI.skin.label)
        {
            alignment = TextAnchor.MiddleCenter,
            fontSize = 14,
            fontStyle = FontStyle.Normal,
            wordWrap = false
        };
        _hintStyle.normal.textColor = new Color(0.75f, 0.75f, 0.75f, 1f);

        _stylesReady = true;
    }

    private void OnGUI()
    {
        if (!IsMenuOpen) return;

        GUI.depth = -1000;
        InitStyles();

        float w = Screen.width;
        float h = Screen.height;

        // Fullscreen dark backdrop
        GUI.DrawTexture(new Rect(0f, 0f, w, h), _bgTex);

        // Centered white ASCII square
        float titleSize = 140f;
        Rect titleRect = new Rect((w - titleSize) * 0.5f, h * 0.5f - 145f, titleSize, titleSize);
        GUI.Label(titleRect, titleText, _titleStyle);

        // Stacked sharp 1px white-bordered buttons with New Input System hover state
        Vector2 guiMouse = GetGuiMousePosition();
        DrawMenuButton(GetButtonRect(0), playButtonText, guiMouse);
        DrawMenuButton(GetButtonRect(1), resetButtonText, guiMouse);
        DrawMenuButton(GetButtonRect(2), quitButtonText, guiMouse);

        // Compact single-line control hint beneath the button stack
        if (!string.IsNullOrWhiteSpace(controlHintText))
        {
            float hintW = Mathf.Min(w - 32f, 680f);
            float hintH = 24f;
            float hintY = GetButtonRect(2).yMax + 16f;
            GUI.Label(new Rect((w - hintW) * 0.5f, hintY, hintW, hintH), controlHintText, _hintStyle);
        }
    }

    private void DrawMenuButton(Rect rect, string label, Vector2 guiMouse)
    {
        bool hovered = rect.Contains(guiMouse);
        Rect border = new Rect(rect.x - 1f, rect.y - 1f, rect.width + 2f, rect.height + 2f);
        GUI.DrawTexture(border, _whiteTex);
        GUI.DrawTexture(rect, hovered ? _whiteTex : _blackTex);

        Color prevText = _buttonStyle.normal.textColor;
        _buttonStyle.normal.textColor = hovered ? Color.black : Color.white;
        GUI.Label(rect, label, _buttonStyle);
        _buttonStyle.normal.textColor = prevText;
    }

    private static Texture2D MakeSolidTex(Color color)
    {
        Texture2D tex = new Texture2D(1, 1, TextureFormat.RGBA32, false);
        tex.SetPixel(0, 0, color);
        tex.Apply();
        return tex;
    }

    private void OnDestroy()
    {
        Time.timeScale = 1f;
        IsMenuOpen = false;
        if (_bgTex != null) Destroy(_bgTex);
        if (_whiteTex != null) Destroy(_whiteTex);
        if (_blackTex != null) Destroy(_blackTex);
    }
}