using UnityEngine;
using UnityEngine.Rendering;

public class BeamChargePickup : MonoBehaviour
{
    public enum ChargeType { BluePull, RedPush }

    private ChargeType _type;
    private int _amount;
    private Vector3 _basePosition;
    private float _phaseOffset;

    public static GameObject Spawn(ChargeType type, Vector3 worldPosition, Transform parent, int amount = 1)
    {
        GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.name = type == ChargeType.BluePull ? "Pickup_BluePull" : "Pickup_RedPush";
        go.transform.SetParent(parent, false);
        go.transform.position = worldPosition;
        go.transform.localScale = Vector3.one * 0.42f;
        go.layer = LayerMask.NameToLayer("Ignore Raycast");

        BoxCollider col = go.GetComponent<BoxCollider>();
        col.isTrigger = true;
        col.size = Vector3.one * 1.9f; // Generous pickup radius while mid-air

        MeshRenderer mr = go.GetComponent<MeshRenderer>();
        mr.shadowCastingMode = ShadowCastingMode.Off;
        mr.receiveShadows = false;

        Shader s = Shader.Find("Universal Render Pipeline/Unlit");
        if (s == null) s = Shader.Find("Unlit/Color");
        Material mat = new Material(s);
        Color colTint = type == ChargeType.BluePull
            ? new Color(0.25f, 0.7f, 1f, 1f) * 1.8f
            : new Color(1f, 0.22f, 0.22f, 1f) * 1.8f;
        mat.SetColor("_BaseColor", colTint);
        mat.SetColor("_Color", colTint);
        mr.sharedMaterial = mat;

        BeamChargePickup pickup = go.AddComponent<BeamChargePickup>();
        pickup._type = type;
        pickup._amount = amount;
        pickup._basePosition = worldPosition;
        pickup._phaseOffset = Random.Range(0f, Mathf.PI * 2f);

        return go;
    }

    private void Update()
    {
        float bob = Mathf.Sin(Time.time * 2.6f + _phaseOffset) * 0.18f;
        transform.position = _basePosition + Vector3.up * bob;
        transform.Rotate(new Vector3(38f, 65f, 22f) * Time.deltaTime, Space.Self);
    }

    private void OnTriggerEnter(Collider other)
    {
        if (!other.CompareTag("Player")) return;

        PlayerHotbarTools tools = other.GetComponent<PlayerHotbarTools>();
        if (tools == null)
            tools = other.GetComponentInParent<PlayerHotbarTools>();

        if (tools != null)
        {
            tools.AddCharge(_type, _amount);
            Destroy(gameObject);
        }
    }
}