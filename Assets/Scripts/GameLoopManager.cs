using UnityEngine;
using TMPro;

public class GameLoopManager : MonoBehaviour
{
    public static GameLoopManager Instance { get; private set; }

    public enum GameState { Sandbox, Climbing, Finished }
    public GameState CurrentState { get; private set; } = GameState.Sandbox;

    [Header("Timer & Tracking")]
    [SerializeField] private float climbDurationSeconds = 300f;
    [SerializeField] private Transform playerTransform;
    [SerializeField] private Vector3 playerResetPosition = new Vector3(0f, 1.5f, -24f);

    [Header("World Reset References")]
    [SerializeField] private MonolithTrigger monolith;
    [SerializeField] private RisingWhiteFluid risingFluid;

    [Header("Optional UI References")]
    [SerializeField] private TextMeshProUGUI timerText;
    [SerializeField] private TextMeshProUGUI heightText;

    private MomentumPlayerController _playerController;
    private PlayerHotbarTools _hotbarTools;

    public float TimeRemaining { get; private set; }
    public float MaxHeightReached { get; private set; }

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;
        TimeRemaining = climbDurationSeconds;

        if (monolith == null)
            monolith = FindFirstObjectByType<MonolithTrigger>(FindObjectsInactive.Include);

        if (risingFluid == null)
            risingFluid = FindFirstObjectByType<RisingWhiteFluid>();

        if (playerTransform != null)
        {
            _playerController = playerTransform.GetComponent<MomentumPlayerController>();
            _hotbarTools = playerTransform.GetComponent<PlayerHotbarTools>();
        }
    }

    private void Update()
    {
        if (CurrentState == GameState.Climbing)
        {
            TimeRemaining -= Time.deltaTime;

            if (playerTransform != null)
            {
                float currentHeight = Mathf.Max(0f, playerTransform.position.y);
                if (currentHeight > MaxHeightReached)
                    MaxHeightReached = currentHeight;
            }

            if (TimeRemaining <= 0f)
            {
                TimeRemaining = 0f;
                CurrentState = GameState.Finished;
                OnTimerExpired();
            }
        }

        UpdateHUD();
    }

    public void StartTowerClimb()
    {
        if (CurrentState != GameState.Sandbox) return;

        VoxelWorldManager.Instance.GenerateHollowTower();

        if (playerTransform != null && new Vector2(playerTransform.position.x, playerTransform.position.z).magnitude < 22f)
        {
            playerTransform.position = playerResetPosition;
        }

        MaxHeightReached = 0f;
        TimeRemaining = climbDurationSeconds;
        CurrentState = GameState.Climbing;

        if (_hotbarTools == null && playerTransform != null)
            _hotbarTools = playerTransform.GetComponent<PlayerHotbarTools>();

        if (_hotbarTools != null)
            _hotbarTools.ResetChargesForClimb();

        if (risingFluid != null)
            risingFluid.BeginCountdown();
    }

    public void ResetWorldToSandbox()
    {
        if (risingFluid != null)
            risingFluid.ResetAndHide();

        if (VoxelWorldManager.Instance != null)
            VoxelWorldManager.Instance.ClearAllVoxels();

        if (TractorBeamManager.Instance != null)
            TractorBeamManager.Instance.ClearAllBeams();

        if (PortalManager.Instance != null)
            PortalManager.Instance.ClearAllPlayerPortals();

        if (monolith != null)
            monolith.gameObject.SetActive(true);

        if (_playerController == null && playerTransform != null)
            _playerController = playerTransform.GetComponent<MomentumPlayerController>();

        if (_playerController != null)
        {
            _playerController.TeleportThroughPortal(playerResetPosition, Vector3.zero, Vector3.forward, 1f);
        }
        else if (playerTransform != null)
        {
            playerTransform.position = playerResetPosition;
            playerTransform.localScale = Vector3.one;
        }

        MaxHeightReached = 0f;
        TimeRemaining = climbDurationSeconds;
        CurrentState = GameState.Sandbox;
    }

    private void OnTimerExpired()
    {
        Debug.Log($"Time's up! Peak height reached: {MaxHeightReached:F1}m");
    }

    private void UpdateHUD()
    {
        if (timerText != null)
        {
            if (CurrentState == GameState.Sandbox)
            {
                timerText.text = "SANDBOX // RIGHT-CLICK MONOLITH TO BEGIN";
            }
            else
            {
                int mins = Mathf.FloorToInt(TimeRemaining / 60f);
                int secs = Mathf.FloorToInt(TimeRemaining % 60f);
                timerText.text = $"{mins:00}:{secs:00}";
            }
        }

        if (heightText != null && playerTransform != null)
        {
            heightText.text = $"ALT: {playerTransform.position.y:F1}m  |  PEAK: {MaxHeightReached:F1}m";
        }
    }
}