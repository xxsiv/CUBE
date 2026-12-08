using UnityEngine;
using UnityEngine.Rendering;

public class RisingWhiteFluid : MonoBehaviour
{
    [Header("Fluid Appearance")]
    [SerializeField] private Material fluidMaterial;
    [SerializeField] private float planeSize = 400f;

    [Header("Timing & Rise Physics")]
    [SerializeField] private float delayBeforeRising = 60f; // Starts 1 minute after climb begins
    [SerializeField] private float startHeight = -0.25f;
    [SerializeField] private float riseSpeed = 1.25f;       // Meters per second
    [SerializeField] private float touchTolerance = 0.05f;

    [Header("References")]
    [SerializeField] private MomentumPlayerController playerController;

    private GameObject _planeObj;
    private Collider _playerCollider;

    private bool _isCountingDown;
    private bool _isRising;
    private float _delayTimer;
    private float _currentY;
    private int _lastDestroyedLayerY = int.MinValue;

    public bool IsCountingDown => _isCountingDown;
    public bool IsRising => _isRising;
    public float TimeUntilRise => Mathf.Max(0f, _delayTimer);
    public float CurrentHeight => _currentY;

    private void Awake()
    {
        BuildFluidPlane();
        ResetAndHide();
    }

    private void Start()
    {
        ResolvePlayer();
    }

    private void ResolvePlayer()
    {
        if (playerController == null)
            playerController = FindFirstObjectByType<MomentumPlayerController>();

        if (playerController != null && _playerCollider == null)
            _playerCollider = playerController.GetComponent<Collider>();
    }

    private void BuildFluidPlane()
    {
        _planeObj = new GameObject("WhiteFluidSurface");
        _planeObj.transform.SetParent(transform, false);

        MeshFilter mf = _planeObj.AddComponent<MeshFilter>();
        MeshRenderer mr = _planeObj.AddComponent<MeshRenderer>();
        mr.shadowCastingMode = ShadowCastingMode.Off;
        mr.receiveShadows = false;

        if (fluidMaterial != null)
        {
            mr.sharedMaterial = fluidMaterial;
        }
        else
        {
            Shader s = Shader.Find("BlackSquare/WhiteFluidPlane");
            if (s == null) s = Shader.Find("Universal Render Pipeline/Unlit");
            Material fallback = new Material(s);
            fallback.SetColor("_BaseColor", Color.white);
            mr.sharedMaterial = fallback;
        }

        float h = planeSize * 0.5f;
        Mesh mesh = new Mesh { name = "WhiteFluidQuad" };
        mesh.vertices = new[]
        {
            new Vector3(-h, 0f, -h),
            new Vector3(-h, 0f,  h),
            new Vector3( h, 0f,  h),
            new Vector3( h, 0f, -h)
        };
        mesh.normals = new[] { Vector3.up, Vector3.up, Vector3.up, Vector3.up };
        mesh.uv = new[] { new Vector2(0, 0), new Vector2(0, 1), new Vector2(1, 1), new Vector2(1, 0) };
        mesh.triangles = new[] { 0, 1, 2, 0, 2, 3 };
        mesh.RecalculateBounds();

        mf.sharedMesh = mesh;
    }

    public void BeginCountdown()
    {
        _isCountingDown = true;
        _isRising = false;
        _delayTimer = delayBeforeRising;
        _currentY = startHeight;
        _lastDestroyedLayerY = int.MinValue;

        if (_planeObj != null)
            _planeObj.SetActive(false);
    }

    public void ResetAndHide()
    {
        _isCountingDown = false;
        _isRising = false;
        _delayTimer = delayBeforeRising;
        _currentY = startHeight;
        _lastDestroyedLayerY = int.MinValue;

        if (_planeObj != null)
        {
            _planeObj.transform.position = new Vector3(0f, startHeight, 0f);
            _planeObj.SetActive(false);
        }
    }

    private void Update()
    {
        if (GameLoopManager.Instance == null ||
            GameLoopManager.Instance.CurrentState != GameLoopManager.GameState.Climbing)
        {
            return;
        }

        if (_isCountingDown)
        {
            _delayTimer -= Time.deltaTime;
            if (_delayTimer <= 0f)
            {
                _isCountingDown = false;
                _isRising = true;
                _currentY = startHeight;
                _lastDestroyedLayerY = Mathf.FloorToInt(_currentY) - 1;

                if (_planeObj != null)
                {
                    _planeObj.transform.position = new Vector3(0f, _currentY, 0f);
                    _planeObj.SetActive(true);
                }
            }
            return;
        }

        if (!_isRising) return;

        // 1. Advance fluid surface upward
        _currentY += riseSpeed * Time.deltaTime;
        if (_planeObj != null)
            _planeObj.transform.position = new Vector3(0f, _currentY, 0f);

        // 2. Batch-destroy any voxel layer the fluid plane crosses
        int reachedLayerY = Mathf.FloorToInt(_currentY);
        if (reachedLayerY > _lastDestroyedLayerY)
        {
            _lastDestroyedLayerY = reachedLayerY;
            if (VoxelWorldManager.Instance != null)
                VoxelWorldManager.Instance.DestroyVoxelsAtOrBelowY(reachedLayerY);
        }

        // 3. Check if the player touches the fluid (scale-aware via collider bottom)
        if (_playerCollider == null)
            ResolvePlayer();

        if (_playerCollider != null)
        {
            float playerBottomY = _playerCollider.bounds.min.y;
            if (playerBottomY <= _currentY + touchTolerance)
            {
                GameLoopManager.Instance.ResetWorldToSandbox();
            }
        }
    }
}