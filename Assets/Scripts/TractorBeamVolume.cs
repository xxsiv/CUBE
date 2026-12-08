using UnityEngine;

public class TractorBeamVolume : MonoBehaviour
{
    public enum BeamPolarity { BluePull, RedPush }

    [Header("Beam Physics")]
    [SerializeField] private float pullAcceleration = 38f;
    [SerializeField] private float pushAcceleration = 46f;
    [SerializeField] private float centeringStrength = 12f;

    [Header("Visual Materials")]
    [SerializeField] private Material blueBeamMaterial;
    [SerializeField] private Material redBeamMaterial;

    [Header("Particle Settings")]
    [SerializeField] private float particleSpeed = 9f;
    [SerializeField] private float particlesPerMeter = 36f;

    private BeamPolarity _polarity;
    private Vector3 _faceNormal;
    private Vector3 _beamOrigin;
    private float _beamLength;
    private Vector3Int _attachedVoxel;
    private ManifoldPortal _entryPortalDependency;
    private float _remainingLifetime; // <= 0 means persistent until broken

    private MeshRenderer _meshRenderer;
    private BoxCollider _boxCollider;
    private ParticleSystem _particleSystem;

    public Vector3Int AttachedVoxel => _attachedVoxel;
    public Vector3 FaceNormal => _faceNormal;

    private void Awake()
    {
        _meshRenderer = GetComponentInChildren<MeshRenderer>();
        _boxCollider = GetComponent<BoxCollider>();
    }

    public void Initialize(
        BeamPolarity polarity,
        Vector3 origin,
        Vector3 normal,
        float length,
        Vector3Int attachedVoxel,
        ManifoldPortal entryPortalDependency = null,
        float maxLifetime = 0f)
    {
        _polarity = polarity;
        _beamOrigin = origin;
        _faceNormal = normal.normalized;
        _beamLength = Mathf.Max(0.25f, length);
        _attachedVoxel = attachedVoxel;
        _entryPortalDependency = entryPortalDependency;
        _remainingLifetime = maxLifetime;

        transform.position = origin;
        transform.rotation = Quaternion.LookRotation(_faceNormal);
        transform.localScale = Vector3.one;

        if (_boxCollider != null)
        {
            _boxCollider.isTrigger = true;
            _boxCollider.center = new Vector3(0f, 0f, _beamLength * 0.5f);
            _boxCollider.size = new Vector3(0.95f, 0.95f, _beamLength);
        }

        if (_meshRenderer != null)
        {
            _meshRenderer.transform.localPosition = new Vector3(0f, 0f, _beamLength * 0.5f);
            _meshRenderer.transform.localScale = new Vector3(0.28f, 0.28f, _beamLength);
            _meshRenderer.sharedMaterial = polarity == BeamPolarity.BluePull ? blueBeamMaterial : redBeamMaterial;
        }

        BuildProceduralParticles();
    }

    private void BuildProceduralParticles()
    {
        if (_particleSystem != null)
            Destroy(_particleSystem.gameObject);

        GameObject psObj = new GameObject("BeamParticles");
        psObj.transform.SetParent(transform, false);
        _particleSystem = psObj.AddComponent<ParticleSystem>();

        Color beamColor = _polarity == BeamPolarity.BluePull
            ? new Color(0.25f, 0.7f, 1f, 0.9f)
            : new Color(1f, 0.25f, 0.25f, 0.9f);

        // Exact travel lifetime + margin inset so particles terminate cleanly at the portal/player endpoint
        float effectiveSpan = Mathf.Max(0.15f, _beamLength - 0.15f);
        float travelTime = Mathf.Max(0.08f, effectiveSpan / Mathf.Max(1f, particleSpeed));
        float totalEmissionRate = Mathf.Max(35f, _beamLength * particlesPerMeter);

        var main = _particleSystem.main;
        main.loop = true;
        main.prewarm = false;
        main.simulationSpace = ParticleSystemSimulationSpace.Local;
        main.startLifetime = travelTime;
        main.startSpeed = 0f;
        main.startSize = new ParticleSystem.MinMaxCurve(0.06f, 0.13f);
        main.startColor = beamColor;
        main.maxParticles = Mathf.Clamp(Mathf.CeilToInt(totalEmissionRate * travelTime * 1.25f), 60, 1200);

        var emission = _particleSystem.emission;
        emission.rateOverTime = totalEmissionRate;

        // Spawn strictly at the far end (Blue Pull) or origin (Red Push) so every particle travels the exact beam span and dies at the endpoint
        var shape = _particleSystem.shape;
        shape.shapeType = ParticleSystemShapeType.Box;
        shape.scale = new Vector3(0.55f, 0.55f, 0.05f);
        shape.position = new Vector3(0f, 0f, _polarity == BeamPolarity.BluePull ? (_beamLength - 0.08f) : 0.08f);

        var vel = _particleSystem.velocityOverLifetime;
        vel.enabled = true;
        vel.space = ParticleSystemSimulationSpace.Local;
        vel.z = _polarity == BeamPolarity.BluePull ? -particleSpeed : particleSpeed;

        var colLife = _particleSystem.colorOverLifetime;
        colLife.enabled = true;
        Gradient grad = new Gradient();
        grad.SetKeys(
            new[] { new GradientColorKey(beamColor, 0f), new GradientColorKey(Color.white, 0.5f), new GradientColorKey(beamColor, 1f) },
            new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.95f, 0.1f), new GradientAlphaKey(0.95f, 0.9f), new GradientAlphaKey(0f, 1f) }
        );
        colLife.color = new ParticleSystem.MinMaxGradient(grad);

        ParticleSystemRenderer psRend = psObj.GetComponent<ParticleSystemRenderer>();
        psRend.renderMode = ParticleSystemRenderMode.Stretch;
        psRend.velocityScale = 0.05f;
        psRend.lengthScale = 1.25f;
        psRend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        psRend.receiveShadows = false;

        Shader pShader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
        if (pShader == null) pShader = Shader.Find("Sprites/Default");
        Material pMat = new Material(pShader);
        pMat.SetColor("_BaseColor", beamColor);
        pMat.SetColor("_Color", beamColor);
        psRend.sharedMaterial = pMat;

        _particleSystem.Play();
        _particleSystem.Simulate(travelTime, withChildren: true, restart: false, fixedTimeStep: false);
        _particleSystem.Play();
    }

    private void Update()
    {
        if (_remainingLifetime > 0f)
        {
            _remainingLifetime -= Time.deltaTime;
            if (_remainingLifetime <= 0f)
            {
                Destroy(gameObject);
                return;
            }
        }

        bool anchorMissing = VoxelWorldManager.Instance != null && !VoxelWorldManager.Instance.HasVoxel(_attachedVoxel);
        bool portalBroken = _entryPortalDependency != null && _entryPortalDependency.LinkedPortal == null;

        if (anchorMissing || portalBroken)
            Destroy(gameObject);
    }

    private void OnTriggerStay(Collider other)
    {
        if (!other.CompareTag("Player")) return;

        Rigidbody rb = other.attachedRigidbody;
        if (rb == null) return;

        Vector3 forceDir = (_polarity == BeamPolarity.BluePull) ? -_faceNormal : _faceNormal;
        float accel = (_polarity == BeamPolarity.BluePull) ? pullAcceleration : pushAcceleration;

        if (_polarity == BeamPolarity.BluePull)
            rb.AddForce(Vector3.up * 22f, ForceMode.Acceleration);

        Vector3 playerCenter = other.bounds.center;
        Vector3 toPlayer = playerCenter - _beamOrigin;
        Vector3 alongAxis = Vector3.Project(toPlayer, _faceNormal);
        Vector3 lateralOffset = toPlayer - alongAxis;

        rb.AddForce(forceDir * accel - lateralOffset * centeringStrength, ForceMode.Acceleration);
    }
}