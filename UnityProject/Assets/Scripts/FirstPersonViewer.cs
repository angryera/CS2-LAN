using System;
using UnityEngine;

[RequireComponent(typeof(CharacterController))]
[DefaultExecutionOrder(-100)]
public sealed class FirstPersonViewer : MonoBehaviour
{
    public const float MetersPerSourceUnit = 0.0254f;
    public const float MovementTickSeconds = 1f / 64f;

    // CS2's default_fov is 90. Source-style horizontal expansion uses that
    // angle at 4:3, or 73.74 degrees vertically in Unity. The same vertical
    // angle gives 106.26 degrees horizontally at 16:9.
    public const float Cs2VerticalFieldOfView = 73.7398f;

    public static float SourceHorizontalFovToVertical(float horizontalFov)
    {
        return Cs2WeaponZoomTable.SourceHorizontalFovToVertical(horizontalFov);
    }

    private const float Cs2MouseYawDegreesPerCount = 0.022f;
    private const float UnityMouseAxisSensitivity = 0.1f;
    private const float PlayerGravity = 800f;
    private const float GroundFriction = 5.2f;
    private const float StopSpeed = 80f;
    private const float GroundAcceleration = 5.5f;
    private const float AirAcceleration = 12f;
    private const float AirMaxWishSpeed = 30f;
    private const float StandingHeight = 72f;
    private const float DuckHeight = 54f;
    private const float PlayerRadius = 16f;
    private const float StandingEyeHeight = 64f;
    private const float DuckEyeHeight = 46f;
    private const float JumpImpulse = 301.99338f;
    private const float JumpEndOfTickVelocity = 286.36838f;
    private const float JumpThrowLatchDelay = 0.1f;
    private const float JumpThrowCacheLifetime = 0.2f;
    private const float GroundRecoverySeconds = 0.1f;

    // A community comparison reported 0.478784 degrees of pitch
    // for one armored AK-47 hit. The five-percent armored reduction comes
    // from CS:GO. These calibrate that case only; other weapons, hit regions,
    // and the recovery curve still require controlled current-CS2 measurements.
    private const float ArmoredAkReferenceDamage = 36f;
    private const float ArmoredAkReferencePeakDegrees = 0.478784f;
    private const float ArmoredAimPunchFraction = 0.05f;
    // CS2 exposes view_punch_decay = 18, but does not document how it applies
    // to incoming damage. Keep the value here as a provisional recovery rate.
    private const float DamagePunchDecayExponent = 18f;
    private const float DamagePunchLimitDegrees = 90f;
    private const float DamageTagSpeedFraction = 0.45f;
    private const float DamageTagRecoverySeconds = 0.5f;

    [Header("View")]
    [SerializeField] private Camera viewCamera;
    [SerializeField, Min(0f)] private float mouseSensitivity = 0.5f;
    [SerializeField, Range(1f, 89f)] private float maxPitch = 89f;

    [Header("Unverified movement tagging approximation")]
    [Tooltip("Experimental movement tagging. Disabled until the official flinch modifier selection and recovery are verified.")]
    [SerializeField] private bool enableDamageTaggingApproximation;

    [Header("Fly Mode")]
    [SerializeField, Min(0f)] private float flySpeed = 10f;
    [SerializeField, Min(0f)] private float flySprintSpeed = 25f;
    [SerializeField] private bool showControls = false;

    private CharacterController characterController;
    private Cs2WeaponInventory weaponInventory;
    private Cs2GameplayAudio gameplayAudio;
    private Cs2Damageable damageable;
    private bool damageSubscribed;
    private Vector2 damagePunchDegrees;
    private int damagePunchAppliedFrame = -1;
    private float lastDamageTagTime = float.NegativeInfinity;
    private float pitch;
    private Vector3 velocityUnits;
    private float movementAccumulator;
    private float duckAmount;
    private float jumpStartedAt = float.NegativeInfinity;
    private float jumpElapsedSeconds = float.PositiveInfinity;
    private float jumpPoseCapturedAt;
    private Vector3 jumpPoseEye;
    private Vector3 jumpPoseVelocity;
    private float jumpPoseYaw;
    private float jumpPosePitch;
    private bool jumpPoseReady;
    private bool jumpRequested;
    private bool grounded;
    private float groundRecoveryRemaining;
    private float groundRecoveryTravel;
    private bool fullyDucked;
    private bool cursorLocked;
    private bool uiInputBlocked;
    private bool combatLocked;
    private bool deathViewActive;
    private bool noClip;
    private int ignoreMouseFrames;
    private Cs2Scope scope;
    private Vector3 previousMovementPosition;
    private Vector3 currentMovementPosition;

    public bool IsNoClip => noClip;
    public bool IsControlsVisible => showControls;
    public bool IsCursorLocked => cursorLocked;
    public bool IsUiInputBlocked => uiInputBlocked;
    public bool IsCombatLocked => combatLocked;
    public bool IsDeathViewActive => deathViewActive;
    public Camera ViewCamera => viewCamera;
    public void ReadAim(out Vector3 forward, out Vector3 up)
    {
        // Incoming damage changes the shot direction and the rendered view
        // together. Weapon recoil remains owned by the separate spray state.
        Quaternion aim = transform.rotation * Quaternion.Euler(
            pitch + damagePunchDegrees.x, damagePunchDegrees.y, 0f);
        forward = aim * Vector3.forward;
        up = aim * Vector3.up;
    }

    public void SetAimDirection(Vector3 direction)
    {
        if (direction.sqrMagnitude < 0.0001f) return;
        direction.Normalize();
        Vector3 flat = Vector3.ProjectOnPlane(direction, Vector3.up);
        if (flat.sqrMagnitude > 0.0001f)
            transform.rotation = Quaternion.LookRotation(flat.normalized, Vector3.up);
        pitch = Mathf.Clamp(-Mathf.Asin(Mathf.Clamp(direction.y, -1f, 1f)) *
            Mathf.Rad2Deg, -maxPitch, maxPitch);
        ApplyRecoilPunch();
    }
    public float MouseSensitivity => mouseSensitivity;
    public Vector3 VelocityUnitsPerSecond => velocityUnits;
    public bool IsDucked => fullyDucked;
    public bool IsAirborne => !noClip && !grounded;
    public float HorizontalSpeedUnits =>
        Mathf.Sqrt(velocityUnits.x * velocityUnits.x + velocityUnits.z * velocityUnits.z);

    public void SetCombatLocked(bool locked)
    {
        if (combatLocked == locked) return;
        combatLocked = locked;
        if (!locked)
        {
            ResetDamageFeedback();
            return;
        }
        jumpRequested = false;
        velocityUnits = Vector3.zero;
        if (gameplayAudio != null) gameplayAudio.ResetMovement();
    }

    /// <summary>
    /// Lets the local death presentation place the existing world camera in
    /// world space. Normal eye-height and recoil updates resume on respawn.
    /// </summary>
    public void SetDeathViewActive(bool active)
    {
        deathViewActive = active;
        if (active) ResetDamageFeedback();
    }

    public void Teleport(Vector3 position, Quaternion rotation)
    {
        if (characterController == null)
            characterController = GetComponent<CharacterController>();
        bool restoreController = characterController != null && characterController.enabled;
        if (noClip)
        {
            noClip = false;
            restoreController = characterController != null;
        }
        if (characterController != null) characterController.enabled = false;
        transform.SetPositionAndRotation(position, rotation);
        pitch = 0f;
        if (viewCamera != null) viewCamera.transform.localRotation = Quaternion.identity;
        velocityUnits = Vector3.zero;
        movementAccumulator = 0f;
        jumpRequested = false;
        groundRecoveryRemaining = 0f;
        groundRecoveryTravel = 0f;
        ResetDamageFeedback();
        previousMovementPosition = position;
        currentMovementPosition = position;
        if (characterController != null) characterController.enabled = restoreController;
        if (gameplayAudio != null) gameplayAudio.ResetMovement();
    }

    public void SetMouseSensitivity(float sensitivity)
    {
        if (float.IsNaN(sensitivity) || float.IsInfinity(sensitivity)) return;
        mouseSensitivity = Mathf.Clamp(sensitivity, 0.05f, 10f);
    }

    public void SetUiInputBlocked(bool blocked)
    {
        if (uiInputBlocked == blocked) return;
        uiInputBlocked = blocked;
        if (blocked) jumpRequested = false;
        if (blocked && gameplayAudio != null) gameplayAudio.ResetMovement();
        SetCursorLocked(!blocked && Application.isFocused);
    }

    private void Awake()
    {
        SetMouseSensitivity(Cs2SettingsMenu.LoadSensitivity(mouseSensitivity));
        characterController = GetComponent<CharacterController>();
        characterController.height = StandingHeight * MetersPerSourceUnit;
        characterController.radius = PlayerRadius * MetersPerSourceUnit;
        characterController.center = Vector3.up * (characterController.height * 0.5f);
        characterController.slopeLimit = Mathf.Acos(0.7f) * Mathf.Rad2Deg;
        characterController.stepOffset = 18f * MetersPerSourceUnit;
        characterController.minMoveDistance = 0f;

        if (viewCamera == null)
        {
            viewCamera = GetComponentInChildren<Camera>(true);
        }

        if (viewCamera == null)
        {
            Debug.LogError("FirstPersonViewer needs a Camera on this object or a child.", this);
            enabled = false;
            return;
        }

        viewCamera.fieldOfView = Cs2VerticalFieldOfView;

        float startingPitch = viewCamera.transform.localEulerAngles.x;
        if (startingPitch > 180f)
        {
            startingPitch -= 360f;
        }

        pitch = Mathf.Clamp(startingPitch, -maxPitch, maxPitch);
        grounded = characterController.isGrounded;
        previousMovementPosition = transform.position;
        currentMovementPosition = transform.position;

        gameplayAudio = GetComponent<Cs2GameplayAudio>();
        if (gameplayAudio == null)
            gameplayAudio = gameObject.AddComponent<Cs2GameplayAudio>();

        // Existing saved map scenes predate the viewmodel component. Add it at
        // runtime so they gain hands and weapons without regenerating the maps.
        if (GetComponent<FirstPersonViewmodel>() == null)
            gameObject.AddComponent<FirstPersonViewmodel>();
    }

    private void Start()
    {
        SubscribeDamage();
        SetCursorLocked(!uiInputBlocked && Application.isFocused);
    }

    private void OnEnable()
    {
        SubscribeDamage();
    }

    private void SubscribeDamage()
    {
        if (damageSubscribed) return;
        if (damageable == null) damageable = GetComponent<Cs2Damageable>();
        if (damageable == null) return;
        damageable.Damaged += OnDamaged;
        damageSubscribed = true;
    }

    private void OnDamaged(Cs2Damageable body, Cs2DamageResult result)
    {
        if (body != damageable || combatLocked ||
            (result.HealthDamage <= 0 && result.ArmorDamage <= 0)) return;
        // Keep the reported armored AK case calibrated. The extrapolation
        // to other hits is provisional until their live CS2 curves are known.
        float degrees;
        if (IsGrenadeOrFireDamage(result.WeaponId))
        {
            // The AK bullet calibration does not describe blast or fire hits.
            degrees = Mathf.Clamp(result.HealthDamage * 0.018f +
                result.ArmorDamage * 0.008f, 0.35f, 1.15f);
        }
        else
        {
            float referenceScale = ArmoredAkReferencePeakDegrees /
                (ArmoredAkReferenceDamage * ArmoredAimPunchFraction);
            float armorScale = result.WasArmored ? ArmoredAimPunchFraction : 1f;
            degrees = Mathf.Clamp(result.IncomingDamage * armorScale *
                referenceScale, 0f, DamagePunchLimitDegrees);
        }
        damagePunchDegrees.x = Mathf.Clamp(damagePunchDegrees.x - degrees,
            -DamagePunchLimitDegrees, DamagePunchLimitDegrees);
        damagePunchAppliedFrame = Time.frameCount;
        ApplyRecoilPunch();
        if (enableDamageTaggingApproximation)
        {
            // Tagging changes movement speed without physically displacing the
            // player. A fresh hit restarts the experimental recovery window.
            lastDamageTagTime = Time.time;
            float cap = GetWeaponMaxSpeed() * DamageTagSpeedFraction;
            Vector3 horizontal = new Vector3(velocityUnits.x, 0f, velocityUnits.z);
            horizontal = Vector3.ClampMagnitude(horizontal, cap);
            velocityUnits.x = horizontal.x;
            velocityUnits.z = horizontal.z;
        }
    }

    private static bool IsGrenadeOrFireDamage(string weaponId)
    {
        return string.Equals(weaponId, "weapon_hegrenade", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(weaponId, "weapon_molotov", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(weaponId, "weapon_incgrenade", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(weaponId, "weapon_inferno", StringComparison.OrdinalIgnoreCase);
    }

    private float DamageTagScale(float now)
    {
        float elapsed = now - lastDamageTagTime;
        if (elapsed >= DamageTagRecoverySeconds) return 1f;
        return Mathf.Lerp(DamageTagSpeedFraction, 1f,
            Mathf.Clamp01(elapsed / DamageTagRecoverySeconds));
    }

    private void ResetDamageFeedback()
    {
        damagePunchDegrees = Vector2.zero;
        damagePunchAppliedFrame = -1;
        lastDamageTagTime = float.NegativeInfinity;
    }

    private void Update()
    {
        TickScope();

        if (uiInputBlocked)
        {
            return;
        }

        if (combatLocked)
        {
            jumpRequested = false;
            return;
        }

        if (Input.GetKeyDown(KeyCode.Escape))
        {
            SetCursorLocked(false);
            return;
        }

        if (!cursorLocked)
        {
            if (Input.GetMouseButtonDown(0))
            {
                SetCursorLocked(true);
            }

            return;
        }

        if (Input.GetKeyDown(KeyCode.F2))
        {
            noClip = !noClip;
            characterController.enabled = !noClip;
            velocityUnits = Vector3.zero;
            movementAccumulator = 0f;
            jumpRequested = false;
            groundRecoveryRemaining = 0f;
            groundRecoveryTravel = 0f;
            if (gameplayAudio != null) gameplayAudio.ResetMovement();
            if (!noClip) grounded = (characterController.Move(Vector3.down * 0.001f) & CollisionFlags.Below) != 0;
            previousMovementPosition = transform.position;
            currentMovementPosition = transform.position;
        }

        if (Input.GetKeyDown(KeyCode.F1))
        {
            showControls = !showControls;
        }

        // Locking the cursor may recenter it and report that warp as mouse
        // movement. Ignore the first two input frames after each lock.
        if (ignoreMouseFrames > 0)
        {
            ignoreMouseFrames--;
        }
        else
        {
            Look();
        }

        if (noClip)
        {
            Fly();
        }
        else
        {
            if (Input.GetKeyDown(KeyCode.Space)) jumpRequested = true;
            movementAccumulator += Mathf.Min(Time.deltaTime, 0.5f);
            while (movementAccumulator >= MovementTickSeconds)
            {
                MoveTick(MovementTickSeconds);
                movementAccumulator -= MovementTickSeconds;
            }
        }
    }

    private void TickScope()
    {
        if (!Application.isPlaying) return;
        if (scope == null)
        {
            scope = GetComponent<Cs2Scope>();
            if (scope == null) scope = gameObject.AddComponent<Cs2Scope>();
        }
        scope.Tick(Time.deltaTime);
    }

    private void Look()
    {
        // InputManager's legacy Mouse X/Y axes use sensitivity 0.1. Undo that
        // scaling so m_yaw/m_pitch 0.022 use the inspector sensitivity value.
        float degreesPerUnityUnit = Cs2MouseYawDegreesPerCount / UnityMouseAxisSensitivity;
        float zoomScale = scope != null ? scope.SensitivityScale : 1f;
        float mouseX = Input.GetAxisRaw("Mouse X") * mouseSensitivity * zoomScale * degreesPerUnityUnit;
        float mouseY = Input.GetAxisRaw("Mouse Y") * mouseSensitivity * zoomScale * degreesPerUnityUnit;

        transform.Rotate(Vector3.up, mouseX, Space.Self);
        pitch = Mathf.Clamp(pitch - mouseY, -maxPitch, maxPitch);
        ApplyRecoilPunch();
    }

    public Vector2 ApplyRecoilPunch()
    {
        Vector2 punch = Vector2.zero;
        Vector2 ignored;
        Cs2LocalMatch match = Cs2LocalMatch.Instance;
        if (match != null) match.ReadCameraPunch(out punch, out ignored);
        if (viewCamera != null)
            viewCamera.transform.localRotation = Quaternion.Euler(
                pitch + punch.x + damagePunchDegrees.x,
                punch.y + damagePunchDegrees.y, 0f);
        return punch;
    }

    private void LateUpdate()
    {
        if (viewCamera == null) return;
        if (deathViewActive) return;
        // Preserve the hit frame's full impulse before beginning recovery.
        if (damagePunchAppliedFrame != Time.frameCount)
            damagePunchDegrees *= Mathf.Exp(-DamagePunchDecayExponent * Time.deltaTime);
        if (scope != null)
            viewCamera.fieldOfView = SourceHorizontalFovToVertical(scope.CurrentSourceFov);
        Vector3 visualOffset = Vector3.zero;
        if (!noClip)
        {
            float alpha = Mathf.Clamp01(movementAccumulator / MovementTickSeconds);
            visualOffset = Vector3.Lerp(previousMovementPosition,
                currentMovementPosition, alpha) - transform.position;
        }
        float eyeHeight = Mathf.Lerp(StandingEyeHeight, DuckEyeHeight, duckAmount);
        viewCamera.transform.localPosition = Vector3.up *
            (eyeHeight * MetersPerSourceUnit) + transform.InverseTransformVector(visualOffset);
        ApplyRecoilPunch();
    }

    private void MoveTick(float dt)
    {
        Vector2 input = GetMovementInput();
        UpdateDuck(dt);

        Vector3 wish = transform.right * input.x + transform.forward * input.y;
        wish.y = 0f;
        if (wish.sqrMagnitude > 1f) wish.Normalize();
        float maxSpeed = GetWeaponMaxSpeed();
        if (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift)) maxSpeed *= 0.52f;
        maxSpeed *= Mathf.Lerp(1f, 0.34f, duckAmount);
        if (enableDamageTaggingApproximation)
            maxSpeed *= DamageTagScale(Time.time);
        float wishSpeed = maxSpeed * Mathf.Min(1f, input.magnitude);
        Vector3 wishDir = wish.sqrMagnitude > 0f ? wish.normalized : Vector3.zero;

        bool startingGrounded = grounded || characterController.isGrounded;
        bool jumping = startingGrounded && jumpRequested;
        jumpRequested = false;
        if (jumping)
        {
            groundRecoveryRemaining = 0f;
            groundRecoveryTravel = 0f;
        }
        Vector3 velocityBeforeTick = velocityUnits;
        Vector3 horizontal = new Vector3(velocityUnits.x, 0f, velocityUnits.z);
        if (startingGrounded && !jumping)
        {
            horizontal = ApplyFriction(horizontal, dt);
            horizontal = Accelerate(horizontal, wishDir, wishSpeed, GroundAcceleration, dt);
            if (!Input.GetKey(KeyCode.LeftShift) && !Input.GetKey(KeyCode.RightShift))
                horizontal = Vector3.ClampMagnitude(horizontal, maxSpeed);
        }
        else
        {
            horizontal = AirAccelerate(horizontal, wishDir, wishSpeed, dt);
        }

        float verticalDisplacementUnits;
        if (jumping)
        {
            // The measured first jump tick ends at 286.36838 u/s; later ticks
            // lose 12.5 u/s. Its pre-gravity jump impulse is 301.99338 u/s.
            verticalDisplacementUnits = 0.5f * (JumpImpulse + JumpEndOfTickVelocity) * dt;
            velocityUnits.y = JumpEndOfTickVelocity;
            jumpStartedAt = Time.time;
            jumpElapsedSeconds = 0f;
            jumpPoseReady = false;
            grounded = false;
        }
        else if (startingGrounded)
        {
            verticalDisplacementUnits = -0.1f;
            velocityUnits.y = 0f;
        }
        else
        {
            float previousVertical = velocityUnits.y;
            velocityUnits.y = Mathf.Max(-3500f, previousVertical - PlayerGravity * dt);
            verticalDisplacementUnits = 0.5f * (previousVertical + velocityUnits.y) * dt;
        }

        velocityUnits.x = horizontal.x;
        velocityUnits.z = horizontal.z;
        Vector3 before = transform.position;
        Vector3 displacement = (horizontal * dt + Vector3.up * verticalDisplacementUnits)
            * MetersPerSourceUnit;
        CollisionFlags collisions = characterController.Move(displacement);
        grounded = (collisions & CollisionFlags.Below) != 0;
        if (!grounded && !jumping && velocityUnits.y <= 0f &&
            (startingGrounded || groundRecoveryRemaining > 0f))
        {
            Vector3 travel = transform.position - before;
            travel.y = 0f;
            groundRecoveryTravel += travel.magnitude;
            grounded = Cs2Grounding.TrySnapToGround(characterController,
                groundRecoveryTravel, travel);
        }
        if (grounded)
        {
            groundRecoveryRemaining = GroundRecoverySeconds;
            groundRecoveryTravel = 0f;
        }
        else
        {
            groundRecoveryRemaining = Mathf.Max(0f, groundRecoveryRemaining - dt);
        }
        if ((collisions & CollisionFlags.Above) != 0 && velocityUnits.y > 0f)
            velocityUnits.y = 0f;
        if (grounded && velocityUnits.y < 0f)
            velocityUnits.y = 0f;
        if ((collisions & CollisionFlags.Sides) != 0)
        {
            Vector3 actual = (transform.position - before) / (MetersPerSourceUnit * dt);
            velocityUnits.x = actual.x;
            velocityUnits.z = actual.z;
        }
        previousMovementPosition = before;
        currentMovementPosition = transform.position;
        if (gameplayAudio != null)
            gameplayAudio.RecordPlayerMovement(before, transform.position,
                startingGrounded, grounded, jumping, velocityBeforeTick.y,
                duckAmount, Input.GetKey(KeyCode.LeftShift) ||
                Input.GetKey(KeyCode.RightShift));
        if (!float.IsPositiveInfinity(jumpElapsedSeconds))
        {
            float previousElapsed = jumpElapsedSeconds;
            jumpElapsedSeconds += dt;
            if (!jumpPoseReady && previousElapsed < JumpThrowLatchDelay &&
                jumpElapsedSeconds >= JumpThrowLatchDelay)
            {
                float fraction = (JumpThrowLatchDelay - previousElapsed) / dt;
                CaptureJumpThrowPose(before, transform.position,
                    velocityBeforeTick, velocityUnits, fraction);
            }
        }
    }

    private static Vector3 ApplyFriction(Vector3 velocity, float dt)
    {
        float speed = velocity.magnitude;
        if (speed < 0.001f) return Vector3.zero;
        float drop = Mathf.Max(speed, StopSpeed) * GroundFriction * dt;
        return velocity * (Mathf.Max(0f, speed - drop) / speed);
    }

    private static Vector3 Accelerate(Vector3 velocity, Vector3 wishDir,
        float wishSpeed, float acceleration, float dt)
    {
        if (wishSpeed <= 0f) return velocity;
        float addSpeed = wishSpeed - Vector3.Dot(velocity, wishDir);
        if (addSpeed <= 0f) return velocity;
        return velocity + wishDir * Mathf.Min(acceleration * wishSpeed * dt, addSpeed);
    }

    private static Vector3 AirAccelerate(Vector3 velocity, Vector3 wishDir,
        float fullWishSpeed, float dt)
    {
        if (fullWishSpeed <= 0f) return velocity;
        float addSpeed = Mathf.Min(fullWishSpeed, AirMaxWishSpeed) - Vector3.Dot(velocity, wishDir);
        if (addSpeed <= 0f) return velocity;
        // CS2 uses the 30 u/s cap only for addSpeed, not for this magnitude.
        return velocity + wishDir * Mathf.Min(AirAcceleration * fullWishSpeed * dt, addSpeed);
    }

    private void UpdateDuck(float dt)
    {
        bool wantsDuck = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
        if (!wantsDuck && fullyDucked && !CanStand()) wantsDuck = true;
        duckAmount = Mathf.MoveTowards(duckAmount, wantsDuck ? 1f : 0f, 6.4f * dt);
        bool targetDucked = wantsDuck ? duckAmount >= 1f - 0.0001f : duckAmount > 0f;
        if (targetDucked == fullyDucked) return;
        if (!targetDucked && !CanStand())
        {
            duckAmount = 1f;
            return;
        }
        if (!grounded)
            transform.position += Vector3.up * ((targetDucked ? 9f : -9f) * MetersPerSourceUnit);
        fullyDucked = targetDucked;
        characterController.height = (fullyDucked ? DuckHeight : StandingHeight) * MetersPerSourceUnit;
        characterController.center = Vector3.up * (characterController.height * 0.5f);
    }

    private bool CanStand()
    {
        float radius = characterController.radius;
        Vector3 bottom = transform.position + Vector3.up * (radius + 0.01f);
        Vector3 top = transform.position + Vector3.up *
            (StandingHeight * MetersPerSourceUnit - radius - 0.01f);
        Collider[] hits = Physics.OverlapCapsule(bottom, top, radius - 0.01f,
            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        foreach (Collider hit in hits)
            if (hit != characterController && !hit.transform.IsChildOf(transform)) return false;
        return true;
    }

    private float GetWeaponMaxSpeed()
    {
        if (weaponInventory == null) weaponInventory = GetComponent<Cs2WeaponInventory>();
        string weapon = weaponInventory != null ? weaponInventory.ActiveWeaponId : null;
        bool zoomed = scope != null && scope.IsZoomed &&
            string.Equals(scope.WeaponId, weapon, StringComparison.OrdinalIgnoreCase);
        return WeaponMaxSpeed(weapon, zoomed);
    }

    private static float WeaponMaxSpeed(string weapon, bool zoomed)
    {
        Cs2RecoilWeapon recoilWeapon;
        // All gun caps, including heavy weapons, come from the extracted CS2
        // weapons.vdata instead of a partial list that falls back to knife speed.
        if (Cs2WeaponRecoilTable.TryGet(weapon, out recoilWeapon))
            return recoilWeapon.MaxSpeed(zoomed ? 1 : 0);
        switch (weapon)
        {
            case "weapon_flashbang":
            case "weapon_smokegrenade":
            case "weapon_hegrenade":
            case "weapon_molotov":
            case "weapon_incgrenade":
            case "weapon_decoy": return 245f;
            default: return 250f;
        }
    }

    private void CaptureJumpThrowPose(Vector3 before, Vector3 after,
        Vector3 velocityBefore, Vector3 velocityAfter, float fraction)
    {
        jumpPoseEye = Vector3.Lerp(before, after, fraction) + Vector3.up *
            (Mathf.Lerp(StandingEyeHeight, DuckEyeHeight, duckAmount) * MetersPerSourceUnit);
        jumpPoseYaw = transform.eulerAngles.y;
        jumpPosePitch = pitch;
        jumpPoseVelocity = Vector3.Lerp(velocityBefore, velocityAfter, fraction);
        jumpPoseCapturedAt = jumpStartedAt + JumpThrowLatchDelay;
        jumpPoseReady = true;
    }

    public bool IsJumpThrowLatchPending(float releaseTime)
    {
        return IsJumpThrowRelease(releaseTime) && !jumpPoseReady
            && Time.time < jumpStartedAt + JumpThrowLatchDelay + 2f * MovementTickSeconds;
    }

    public void GetGrenadeThrowPose(float releaseTime, out Vector3 eyePosition,
        out float eyeYaw, out float eyePitch, out Vector3 playerVelocityUnits)
    {
        if (IsJumpThrowRelease(releaseTime) && jumpPoseReady
            && releaseTime + 7f * MovementTickSeconds - jumpPoseCapturedAt
                <= JumpThrowCacheLifetime)
        {
            eyePosition = jumpPoseEye;
            eyeYaw = jumpPoseYaw;
            eyePitch = jumpPosePitch;
            playerVelocityUnits = jumpPoseVelocity;
            return;
        }
        eyePosition = transform.position + Vector3.up *
            (Mathf.Lerp(StandingEyeHeight, DuckEyeHeight, duckAmount) * MetersPerSourceUnit);
        eyeYaw = transform.eulerAngles.y;
        eyePitch = pitch;
        playerVelocityUnits = velocityUnits;
    }

    private bool IsJumpThrowRelease(float releaseTime)
    {
        return releaseTime >= jumpStartedAt - 6f * MovementTickSeconds
            && releaseTime <= jumpStartedAt + 12f * MovementTickSeconds;
    }

    private void Fly()
    {
        Vector2 input = GetMovementInput();
        float vertical = 0f;

        if (Input.GetKey(KeyCode.Space)) vertical += 1f;
        if (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)) vertical -= 1f;

        Vector3 direction = (viewCamera.transform.right * input.x
            + viewCamera.transform.forward * input.y
            + Vector3.up * vertical).normalized;
        float speed = Input.GetKey(KeyCode.LeftShift) ? flySprintSpeed : flySpeed;
        transform.position += direction * speed * Time.deltaTime;
    }

    private static Vector2 GetMovementInput()
    {
        float horizontal = 0f;
        float forward = 0f;

        if (Input.GetKey(KeyCode.A)) horizontal -= 1f;
        if (Input.GetKey(KeyCode.D)) horizontal += 1f;
        if (Input.GetKey(KeyCode.S)) forward -= 1f;
        if (Input.GetKey(KeyCode.W)) forward += 1f;

        return new Vector2(horizontal, forward).normalized;
    }

    private void OnApplicationFocus(bool hasFocus)
    {
        if (!hasFocus)
        {
            SetCursorLocked(false);
        }
    }

    private void OnDisable()
    {
        if (damageSubscribed && damageable != null)
            damageable.Damaged -= OnDamaged;
        damageSubscribed = false;
        ResetDamageFeedback();
        if (noClip && characterController != null)
        {
            characterController.enabled = true;
            noClip = false;
        }

        if (cursorLocked)
        {
            SetCursorLocked(false);
        }
    }

    private void SetCursorLocked(bool locked)
    {
        cursorLocked = locked;
        if (locked)
        {
            ignoreMouseFrames = 2;
        }
        Cursor.lockState = locked ? CursorLockMode.Locked : CursorLockMode.None;
        Cursor.visible = !locked;
    }
}
