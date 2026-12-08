using UnityEngine;

public class RedPushProjectile : MonoBehaviour
{
    private Vector3 _velocity;
    private LayerMask _solidMask;
    private float _burstRadius;
    private float _burstImpulse;
    private float _lifetime;
    private int _bouncesRemaining;
    private ManifoldPortal _ignorePortal;
    private MomentumPlayerController _player;

    public static void Spawn(
        Vector3 origin,
        Vector3 direction,
        LayerMask solidMask,
        MomentumPlayerController player,
        float speed = 42f,
        float burstRadius = 8.5f,
        float burstImpulse = 22f,
        int maxPortalBounces = 4)
    {
        GameObject go = new GameObject("RedPushProjectile");
        go.transform.position = origin;
        go.transform.rotation = Quaternion.LookRotation(direction.normalized);

        // Brutalist cube projectile core
        GameObject visual = GameObject.CreatePrimitive(PrimitiveType.Cube);
        visual.transform.SetParent(go.transform, false);
        visual.transform.localScale = Vector3.one * 0.26f;
        Destroy(visual.GetComponent<Collider>());

        MeshRenderer mr = visual.GetComponent<MeshRenderer>();
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        mr.receiveShadows = false;

        Shader s = Shader.Find("Universal Render Pipeline/Unlit");
        if (s == null) s = Shader.Find("Unlit/Color");
        Material mat = new Material(s);
        Color red = new Color(1f, 0.22f, 0.22f, 1f);
        mat.SetColor("_BaseColor", red);
        mat.SetColor("_Color", red);
        mr.sharedMaterial = mat;

        TrailRenderer tr = go.AddComponent<TrailRenderer>();
        tr.time = 0.14f;
        tr.startWidth = 0.22f;
        tr.endWidth = 0.02f;
        tr.sharedMaterial = mat;
        tr.startColor = red;
        tr.endColor = new Color(1f, 0.2f, 0.2f, 0f);
        tr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        tr.receiveShadows = false;

        RedPushProjectile proj = go.AddComponent<RedPushProjectile>();
        proj._velocity = direction.normalized * speed;
        proj._solidMask = solidMask;
        proj._player = player;
        proj._burstRadius = burstRadius;
        proj._burstImpulse = burstImpulse;
        proj._bouncesRemaining = maxPortalBounces;
        proj._lifetime = 4f;
    }

    private void FixedUpdate()
    {
        _lifetime -= Time.fixedDeltaTime;
        if (_lifetime <= 0f)
        {
            Destroy(gameObject);
            return;
        }

        // Subtle spin on the cube projectile in flight
        transform.Rotate(new Vector3(180f, 240f, 120f) * Time.fixedDeltaTime, Space.Self);

        float stepDist = _velocity.magnitude * Time.fixedDeltaTime;
        Vector3 dir = _velocity.normalized;
        Ray stepRay = new Ray(transform.position, dir);

        bool hitSolid = Physics.Raycast(stepRay, out RaycastHit solidHit, stepDist, _solidMask, QueryTriggerInteraction.Ignore);
        float maxPortalCheckDist = hitSolid ? solidHit.distance : stepDist;

        if (_bouncesRemaining > 0 && PortalManager.Instance != null &&
            PortalManager.Instance.RaycastNearestPortal(stepRay, maxPortalCheckDist, _ignorePortal, out ManifoldPortal portal, out float portalDist, out Vector3 portalHitPt))
        {
            Vector3 exitPos = portal.TransformPointToLinked(portalHitPt);
            Vector3 exitDir = portal.TransformDirectionToLinked(dir);

            transform.position = exitPos + exitDir * 0.08f;
            transform.rotation = Quaternion.LookRotation(exitDir);
            _velocity = exitDir * _velocity.magnitude;
            _ignorePortal = portal.LinkedPortal;
            _bouncesRemaining--;

            if (TryGetComponent(out TrailRenderer tr))
                tr.Clear();

            return;
        }

        _ignorePortal = null;

        if (hitSolid)
        {
            transform.position = solidHit.point;
            Detonate(solidHit.point);
            return;
        }

        transform.position += _velocity * Time.fixedDeltaTime;
    }

    private void Detonate(Vector3 impactPoint)
    {
        SpawnBurstParticles(impactPoint);

        if (_player == null)
            _player = FindFirstObjectByType<MomentumPlayerController>();

        if (_player != null && _player.Body != null)
        {
            Vector3 playerCenter = _player.transform.position + Vector3.up * 1.0f;

            Vector3 bestOrigin = impactPoint;
            float bestDist = Vector3.Distance(impactPoint, playerCenter);

            if (PortalManager.Instance != null)
            {
                foreach (ManifoldPortal portal in PortalManager.Instance.AllPortals)
                {
                    if (portal == null || portal.LinkedPortal == null) continue;

                    float distToPortal = Vector3.Distance(impactPoint, portal.transform.position);
                    if (distToPortal > _burstRadius + Mathf.Max(portal.PortalSize.x, portal.PortalSize.y) * 0.5f)
                        continue;

                    Vector3 virtualOrigin = portal.TransformPointToLinked(impactPoint);
                    float virtualDist = Vector3.Distance(virtualOrigin, playerCenter);
                    if (virtualDist < bestDist)
                    {
                        bestDist = virtualDist;
                        bestOrigin = virtualOrigin;
                    }
                }
            }

            if (bestDist <= _burstRadius)
            {
                float falloff = Mathf.Lerp(0.4f, 1.0f, 1f - (bestDist / _burstRadius));
                Vector3 pushDir = (playerCenter - bestOrigin);
                pushDir = pushDir.sqrMagnitude > 0.001f ? pushDir.normalized : Vector3.up;
                pushDir = (pushDir + Vector3.up * 0.25f).normalized;

                _player.Body.AddForce(pushDir * (_burstImpulse * falloff), ForceMode.VelocityChange);
            }
        }

        Destroy(gameObject);
    }

    private static void SpawnBurstParticles(Vector3 position)
    {
        GameObject fx = new GameObject("RedPushBurstFX");
        fx.transform.position = position;
        ParticleSystem ps = fx.AddComponent<ParticleSystem>();

        Color red = new Color(1f, 0.25f, 0.25f, 1f);

        var main = ps.main;
        main.loop = false;
        main.duration = 0.45f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.18f, 0.38f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(8f, 22f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.08f, 0.18f);
        main.startColor = red;
        main.stopAction = ParticleSystemStopAction.Destroy;

        var emission = ps.emission;
        emission.rateOverTime = 0f;
        emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 40) });

        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = 0.15f;

        var colLife = ps.colorOverLifetime;
        colLife.enabled = true;
        Gradient grad = new Gradient();
        grad.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(red, 0.35f), new GradientColorKey(red, 1f) },
            new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0f, 1f) }
        );
        colLife.color = new ParticleSystem.MinMaxGradient(grad);

        ParticleSystemRenderer psRend = fx.GetComponent<ParticleSystemRenderer>();
        psRend.renderMode = ParticleSystemRenderMode.Mesh;
        GameObject tempCube = GameObject.CreatePrimitive(PrimitiveType.Cube);
        psRend.mesh = tempCube.GetComponent<MeshFilter>().sharedMesh;
        Destroy(tempCube);

        psRend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        psRend.receiveShadows = false;

        Shader pShader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
        if (pShader == null) pShader = Shader.Find("Sprites/Default");
        Material pMat = new Material(pShader);
        pMat.SetColor("_BaseColor", red);
        pMat.SetColor("_Color", red);
        psRend.sharedMaterial = pMat;

        ps.Play();
    }
}