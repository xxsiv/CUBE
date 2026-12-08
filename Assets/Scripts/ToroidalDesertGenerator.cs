using UnityEngine;

[RequireComponent(typeof(MeshFilter), typeof(MeshRenderer), typeof(MeshCollider))]
public class ToroidalDesertGenerator : MonoBehaviour
{
    public static ToroidalDesertGenerator Instance { get; private set; }

    [Header("Toroidal Grid Dimensions")]
    [SerializeField] private int desertSize = 400;
    [SerializeField] private int meshResolution = 200;

    [Header("Dune Shape")]
    [SerializeField] private float sandBaseHeight = 0.4f;
    [SerializeField] private float duneAmplitude = 0.45f;
    [SerializeField] private float noiseFrequency = 3.0f;
    [SerializeField] private float centerFlatRadius = 22f;
    [SerializeField] private int seed = 42;

    private Mesh _desertMesh;

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;
        GenerateToroidalMesh();
    }

    public float SampleDuneHeight(float worldX, float worldZ)
    {
        float half = desertSize * 0.5f;

        float wx = Mathf.Repeat(worldX + half, desertSize) - half;
        float wz = Mathf.Repeat(worldZ + half, desertSize) - half;

        float radialDist = new Vector2(wx, wz).magnitude;
        float centerMask = Mathf.SmoothStep(centerFlatRadius * 0.6f, centerFlatRadius, radialDist);

        float angleX = (wx + half) / desertSize * Mathf.PI * 2f;
        float angleZ = (wz + half) / desertSize * Mathf.PI * 2f;

        float nx1 = Mathf.Cos(angleX) * noiseFrequency + seed;
        float ny1 = Mathf.Sin(angleX) * noiseFrequency + seed;
        float nx2 = Mathf.Cos(angleZ) * noiseFrequency + seed * 1.7f;
        float ny2 = Mathf.Sin(angleZ) * noiseFrequency + seed * 1.7f;

        float nA = Mathf.PerlinNoise(nx1 + nx2 * 0.5f, ny1 + ny2 * 0.5f);
        float nB = Mathf.PerlinNoise(nx2 - ny1 * 0.5f, ny2 + nx1 * 0.5f);
        float combined = (nA + nB) * 0.5f;

        float ridge = 1f - Mathf.Abs(combined * 2f - 1f);
        return sandBaseHeight + (ridge - 0.35f) * duneAmplitude * centerMask;
    }

    public void GenerateToroidalMesh()
    {
        _desertMesh = new Mesh { name = "ToroidalBlackDesert" };
        _desertMesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;

        int vertsPerSide = meshResolution + 1;
        Vector3[] vertices = new Vector3[vertsPerSide * vertsPerSide];
        Vector2[] uvs = new Vector2[vertices.Length];
        int[] triangles = new int[meshResolution * meshResolution * 6];

        float half = desertSize * 0.5f;
        float step = (float)desertSize / meshResolution;

        for (int z = 0; z < vertsPerSide; z++)
        {
            for (int x = 0; x < vertsPerSide; x++)
            {
                int idx = z * vertsPerSide + x;
                float worldX = -half + x * step;
                float worldZ = -half + z * step;
                float worldY = SampleDuneHeight(worldX, worldZ);

                vertices[idx] = new Vector3(worldX, worldY, worldZ);
                uvs[idx] = new Vector2((float)x / meshResolution, (float)z / meshResolution);
            }
        }

        int triIdx = 0;
        for (int z = 0; z < meshResolution; z++)
        {
            for (int x = 0; x < meshResolution; x++)
            {
                int bl = z * vertsPerSide + x;
                int br = bl + 1;
                int tl = bl + vertsPerSide;
                int tr = tl + 1;

                triangles[triIdx++] = bl;
                triangles[triIdx++] = tl;
                triangles[triIdx++] = br;

                triangles[triIdx++] = br;
                triangles[triIdx++] = tl;
                triangles[triIdx++] = tr;
            }
        }

        _desertMesh.vertices = vertices;
        _desertMesh.uv = uvs;
        _desertMesh.triangles = triangles;
        _desertMesh.RecalculateNormals();
        _desertMesh.RecalculateBounds();

        GetComponent<MeshFilter>().sharedMesh = _desertMesh;
        GetComponent<MeshCollider>().sharedMesh = _desertMesh;
    }
}