using UnityEngine;
using UnityEngine.InputSystem;

[RequireComponent(typeof(Rigidbody), typeof(CapsuleCollider))]
public class MomentumPlayerController : MonoBehaviour
{
    [Header("Look Settings")]
    [SerializeField] private Transform cameraPivot;
    [SerializeField] private float mouseSensitivity = 0.15f;
    [SerializeField] private float maxLookAngle = 89f;
    [SerializeField] private float rollRecoverySpeed = 7f;

    [Header("Player Scaling (Spacebar to Reset)")]
    [SerializeField] private float minScale = 0.4f;
    [SerializeField] private float maxScale = 3.0f;
    [SerializeField] private float baseNearClip = 0.04f;

    [Header("Ground Movement (No Jump)")]
    [SerializeField] private float walkSpeed = 7.5f;
    [SerializeField] private float groundAcceleration = 55f;
    [SerializeField] private float groundFriction = 10f;
    [SerializeField] private float groundCheckDistance = 0.18f;
    [SerializeField] private LayerMask groundLayers;

    [Header("1-Cube Step-Up")]
    [SerializeField] private float maxStepHeight = 1.15f;
    [SerializeField] private float stepCheckDistance = 0.30f;
    [SerializeField] private float stepInwardOffset = 0.35f;
    [SerializeField] private float minStepDuration = 0.08f;
    [SerializeField] private float maxStepDuration = 0.15f;

    [Header("Air Control & Momentum")]
    [SerializeField] private float airAcceleration = 14f;
    [SerializeField] private float maxAirWishSpeed = 7.5f;
    [SerializeField] private float extraGravity = 12f;

    private Rigidbody _rb;
    private CapsuleCollider _col;
    private Camera _playerCam;
    private float _yaw;
    private float _pitch;
    private float _roll;
    private Vector2 _moveInput;
    private bool _isGrounded;
    private Vector3 _groundNormal = Vector3.up;

    private bool _isSteppingUp;
    private Vector3 _stepStartPos;
    private Vector3 _stepTargetPos;
    private float _stepTimer;
    private float _stepDuration;

    private int _desertBypassCount;
    private Collider _cachedDesertCollider;
    private RigidbodyInterpolation _savedInterpolation;
    private bool _restoreInterpolationNextFixed;

    public Rigidbody Body => _rb;
    public Transform CameraTransform => cameraPivot;
    public float CurrentScale => transform.localScale.x;
    public float Yaw => _yaw;
    public bool IsGrounded => _isGrounded;
    public float HorizontalSpeed => _rb != null ? new Vector2(_rb.linearVelocity.x, _rb.linearVelocity.z).magnitude : 0f;

    private void Awake()
    {
        _rb = GetComponent<Rigidbody>();
        _col = GetComponent<CapsuleCollider>();
        _playerCam = GetComponentInChildren<Camera>();
        _savedInterpolation = _rb.interpolation;

        if (cameraPivot == null && _playerCam != null)
            cameraPivot = _playerCam.transform;

        if (groundLayers.value == 0)
        {
            groundLayers = ~LayerMask.GetMask("Ignore Raycast");
            Debug.LogWarning("MomentumPlayerController: groundLayers was unassigned; defaulting to all solid layers.");
        }

        _yaw = transform.eulerAngles.y;
        transform.rotation = Quaternion.identity;

        LockCursor();
    }

    private void OnDisable()
    {
        if (_rb != null)
            _rb.useGravity = true;

        _desertBypassCount = 0;
        ApplyDesertCollisionState();
    }

    private void Update()
    {
        if (Mouse.current != null)
        {
            if (Cursor.lockState != CursorLockMode.Locked &&
                (Mouse.current.leftButton.wasPressedThisFrame || Mouse.current.rightButton.wasPressedThisFrame))
            {
                LockCursor();
            }

            if (Cursor.lockState == CursorLockMode.Locked)
            {
                Vector2 delta = Mouse.current.delta.ReadValue() * mouseSensitivity;
                _yaw += delta.x;
                _pitch = Mathf.Clamp(_pitch - delta.y, -maxLookAngle, maxLookAngle);
            }
        }

        // Smoothly unwind any camera roll inherited from rotated or floor-to-wall portals
        if (Mathf.Abs(_roll) > 0.001f)
        {
            _roll = Mathf.Lerp(_roll, 0f, 1f - Mathf.Exp(-rollRecoverySpeed * Time.deltaTime));
            if (Mathf.Abs(_roll) < 0.05f)
                _roll = 0f;
        }

        if (cameraPivot != null)
            cameraPivot.localRotation = Quaternion.Euler(_pitch, _yaw, _roll);

        if (Keyboard.current != null)
        {
            if (Keyboard.current.escapeKey.wasPressedThisFrame)
            {
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
            }

            if (Keyboard.current.spaceKey.wasPressedThisFrame)
            {
                TryResetScaleToNormal();
            }
        }

        Vector2 rawMove = Vector2.zero;
        if (Keyboard.current != null)
        {
            if (Keyboard.current.wKey.isPressed) rawMove.y += 1f;
            if (Keyboard.current.sKey.isPressed) rawMove.y -= 1f;
            if (Keyboard.current.dKey.isPressed) rawMove.x += 1f;
            if (Keyboard.current.aKey.isPressed) rawMove.x -= 1f;
        }
        _moveInput = rawMove.normalized;
    }

    private void FixedUpdate()
    {
        if (_restoreInterpolationNextFixed)
        {
            _rb.interpolation = _savedInterpolation;
            _restoreInterpolationNextFixed = false;
        }

        if (_isSteppingUp)
        {
            UpdateStepUp();
            return;
        }

        CheckGround();

        Quaternion yawRot = Quaternion.Euler(0f, _yaw, 0f);
        Vector3 wishDir = (yawRot * Vector3.right * _moveInput.x + yawRot * Vector3.forward * _moveInput.y).normalized;

        if (_isGrounded)
        {
            if (TryStartStepUp(wishDir))
                return;

            ApplyGroundMovement(wishDir);
        }
        else
        {
            ApplyAirMovement(wishDir);
            _rb.AddForce(Vector3.down * extraGravity, ForceMode.Acceleration);
        }
    }

    public bool TryResetScaleToNormal()
    {
        float current = transform.localScale.x;
        if (Mathf.Abs(current - 1f) < 0.01f)
            return false;

        if (current < 1f)
        {
            float normalRadius = _col.radius * 0.92f;
            float normalHeight = _col.height;
            Vector3 footPos = new Vector3(_col.bounds.center.x, _col.bounds.min.y + 0.02f, _col.bounds.center.z);
            Vector3 checkBottom = footPos + Vector3.up * normalRadius;
            Vector3 checkTop = footPos + Vector3.up * (normalHeight - normalRadius);

            LayerMask activeMask = _desertBypassCount > 0
                ? groundLayers & ~LayerMask.GetMask("Ground")
                : groundLayers;

            if (Physics.CheckCapsule(checkBottom, checkTop, normalRadius, activeMask, QueryTriggerInteraction.Ignore))
                return false;
        }

        _isSteppingUp = false;
        _rb.useGravity = true;

        SetPlayerScale(1f);
        Physics.SyncTransforms();
        return true;
    }

    public void SetPlayerScale(float targetScale)
    {
        float clamped = Mathf.Clamp(targetScale, minScale, maxScale);
        transform.localScale = Vector3.one * clamped;

        if (_playerCam != null)
            _playerCam.nearClipPlane = Mathf.Clamp(baseNearClip * clamped, 0.015f, 0.1f);
    }

    public void SetDesertCollisionBypass(bool bypass)
    {
        _desertBypassCount = Mathf.Max(0, _desertBypassCount + (bypass ? 1 : -1));
        ApplyDesertCollisionState();
    }

    private void ApplyDesertCollisionState()
    {
        if (_cachedDesertCollider == null && ToroidalDesertGenerator.Instance != null)
            _cachedDesertCollider = ToroidalDesertGenerator.Instance.GetComponent<Collider>();

        if (_cachedDesertCollider != null && _col != null)
            Physics.IgnoreCollision(_col, _cachedDesertCollider, _desertBypassCount > 0);
    }

    public void TeleportThroughPortal(
        Vector3 newPosition,
        Vector3 newVelocity,
        Vector3 newLookForward,
        float newUniformScale = -1f,
        bool preserveCameraOrientation = false,
        Quaternion? exactCameraRotation = null)
    {
        _desertBypassCount = 0;
        ApplyDesertCollisionState();

        _isSteppingUp = false;
        _rb.useGravity = true;

        _rb.interpolation = RigidbodyInterpolation.None;
        _restoreInterpolationNextFixed = true;

        if (newUniformScale > 0f)
            SetPlayerScale(newUniformScale);

        transform.position = newPosition;
        _rb.position = newPosition;
        _rb.linearVelocity = newVelocity;

        if (!preserveCameraOrientation)
        {
            Vector3 forward = exactCameraRotation.HasValue
                ? (exactCameraRotation.Value * Vector3.forward)
                : newLookForward;

            Vector3 flatForward = new Vector3(forward.x, 0f, forward.z);
            if (flatForward.sqrMagnitude > 0.0001f)
                _yaw = Mathf.Atan2(flatForward.x, flatForward.z) * Mathf.Rad2Deg;

            _pitch = Mathf.Clamp(-Mathf.Asin(Mathf.Clamp(forward.y, -1f, 1f)) * Mathf.Rad2Deg, -maxLookAngle, maxLookAngle);

            if (exactCameraRotation.HasValue)
            {
                Quaternion uprightRot = Quaternion.Euler(_pitch, _yaw, 0f);
                Quaternion rollDelta = Quaternion.Inverse(uprightRot) * exactCameraRotation.Value;
                Vector3 rolledUp = rollDelta * Vector3.up;
                _roll = Mathf.Atan2(-rolledUp.x, rolledUp.y) * Mathf.Rad2Deg;
            }
            else
            {
                _roll = 0f;
            }

            if (cameraPivot != null)
                cameraPivot.localRotation = Quaternion.Euler(_pitch, _yaw, _roll);
        }

        Physics.SyncTransforms();
    }

    private void LockCursor()
    {
        Cursor.lockState = CursorLockMode.Locked;
        Cursor.visible = false;
    }

    private void CheckGround()
    {
        float scale = transform.localScale.x;
        float sphereRadius = _col.radius * 0.9f * scale;
        float scaledGroundDist = groundCheckDistance * Mathf.Max(0.5f, scale);
        Vector3 bottomPoint = new Vector3(_col.bounds.center.x, _col.bounds.min.y, _col.bounds.center.z);
        Vector3 origin = bottomPoint + Vector3.up * (sphereRadius + 0.05f);

        LayerMask activeGroundMask = _desertBypassCount > 0
            ? groundLayers & ~LayerMask.GetMask("Ground")
            : groundLayers;

        if (Physics.SphereCast(origin, sphereRadius, Vector3.down, out RaycastHit hit, scaledGroundDist + 0.05f, activeGroundMask, QueryTriggerInteraction.Ignore))
        {
            _isGrounded = hit.normal.y >= 0.65f;
            _groundNormal = hit.normal;
        }
        else
        {
            _isGrounded = false;
            _groundNormal = Vector3.up;
        }
    }

    private bool TryStartStepUp(Vector3 wishDir)
    {
        if (wishDir.sqrMagnitude < 0.01f || _rb.linearVelocity.y > 2.0f)
            return false;

        float scale = transform.localScale.x;
        float scaledMaxStep = maxStepHeight * scale;
        float scaledRadius = _col.radius * scale;
        float scaledHeight = _col.height * scale;

        float bottomY = _col.bounds.min.y;
        float footOffset = bottomY - _rb.position.y;
        Vector3 footPos = new Vector3(_col.bounds.center.x, bottomY, _col.bounds.center.z);
        float probeReach = scaledRadius + stepCheckDistance * scale;

        LayerMask activeGroundMask = _desertBypassCount > 0
            ? groundLayers & ~LayerMask.GetMask("Ground")
            : groundLayers;

        Vector3 lowOrigin = footPos + Vector3.up * (0.15f * scale);
        if (!Physics.Raycast(lowOrigin, wishDir, out RaycastHit hitLow, probeReach, activeGroundMask, QueryTriggerInteraction.Ignore))
            return false;

        if (hitLow.normal.y >= 0.5f)
            return false;

        Vector3 intoWall = -new Vector3(hitLow.normal.x, 0f, hitLow.normal.z).normalized;
        if (Vector3.Dot(wishDir, intoWall) < 0.25f)
            return false;

        Vector3 topXZ = new Vector3(hitLow.point.x, bottomY, hitLow.point.z) + intoWall * (stepInwardOffset * scale);
        Vector3 topProbeOrigin = topXZ + Vector3.up * (scaledMaxStep + 0.1f);

        if (!Physics.Raycast(topProbeOrigin, Vector3.down, out RaycastHit hitTop, scaledMaxStep + 0.15f, activeGroundMask, QueryTriggerInteraction.Ignore))
            return false;

        if (hitTop.normal.y < 0.65f)
            return false;

        float stepDelta = hitTop.point.y - bottomY;
        if (stepDelta <= 0.05f || stepDelta > scaledMaxStep)
            return false;

        Vector3 landingFoot = new Vector3(hitTop.point.x, hitTop.point.y + 0.02f, hitTop.point.z);
        Vector3 checkBottom = landingFoot + Vector3.up * scaledRadius;
        Vector3 checkTop = landingFoot + Vector3.up * (scaledHeight - scaledRadius);

        if (Physics.CheckCapsule(checkBottom, checkTop, scaledRadius * 0.88f, activeGroundMask, QueryTriggerInteraction.Ignore))
            return false;

        _isSteppingUp = true;
        _stepStartPos = _rb.position;
        _stepTargetPos = new Vector3(landingFoot.x, landingFoot.y - footOffset, landingFoot.z);
        _stepTimer = 0f;
        _stepDuration = Mathf.Lerp(minStepDuration, maxStepDuration, stepDelta / scaledMaxStep);

        _rb.useGravity = false;
        _rb.linearVelocity = Vector3.zero;
        return true;
    }

    private void UpdateStepUp()
    {
        _stepTimer += Time.fixedDeltaTime;
        float t = Mathf.Clamp01(_stepTimer / _stepDuration);

        float ty = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t * 1.45f));
        float txz = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((t - 0.2f) / 0.8f));

        Vector3 nextPos = new Vector3(
            Mathf.Lerp(_stepStartPos.x, _stepTargetPos.x, txz),
            Mathf.Lerp(_stepStartPos.y, _stepTargetPos.y, ty),
            Mathf.Lerp(_stepStartPos.z, _stepTargetPos.z, txz)
        );

        _rb.linearVelocity = Vector3.zero;
        _rb.MovePosition(nextPos);

        if (t >= 1f)
        {
            _isSteppingUp = false;
            _rb.position = _stepTargetPos;
            _rb.linearVelocity = Vector3.zero;
            _rb.useGravity = true;
            _isGrounded = true;
        }
    }

    private void ApplyGroundMovement(Vector3 wishDir)
    {
        Vector3 vel = _rb.linearVelocity;
        Vector3 horizontalVel = new Vector3(vel.x, 0f, vel.z);

        if (vel.y <= 1.5f)
        {
            float speed = horizontalVel.magnitude;
            if (speed > 0.001f)
            {
                float drop = speed * groundFriction * Time.fixedDeltaTime;
                horizontalVel *= Mathf.Max(speed - drop, 0f) / speed;
            }
        }

        float speedScale = Mathf.Lerp(1f, transform.localScale.x, 0.65f);
        Vector3 slopeWish = Vector3.ProjectOnPlane(wishDir, _groundNormal).normalized;
        Vector3 targetVel = slopeWish * (walkSpeed * speedScale);
        Vector3 velDiff = targetVel - horizontalVel;

        Vector3 accel = Vector3.ClampMagnitude(velDiff * groundAcceleration * Time.fixedDeltaTime, velDiff.magnitude);
        _rb.linearVelocity = new Vector3(horizontalVel.x + accel.x, vel.y, horizontalVel.z + accel.z);
    }

    private void ApplyAirMovement(Vector3 wishDir)
    {
        if (wishDir.sqrMagnitude < 0.001f) return;

        float speedScale = Mathf.Lerp(1f, transform.localScale.x, 0.65f);
        float scaledAirSpeed = maxAirWishSpeed * speedScale;

        Vector3 vel = _rb.linearVelocity;
        float currentSpeedInWishDir = Vector3.Dot(vel, wishDir);
        float addSpeed = scaledAirSpeed - currentSpeedInWishDir;

        if (addSpeed <= 0f) return;

        float accelSpeed = Mathf.Min(airAcceleration * scaledAirSpeed * Time.fixedDeltaTime, addSpeed);
        _rb.linearVelocity += wishDir * accelSpeed;
    }
}