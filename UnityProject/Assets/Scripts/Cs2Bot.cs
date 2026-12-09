using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// A round-based local opponent. It patrols reachable ground, remembers where it
/// last saw an enemy, and fights only enemies it can currently see.
/// </summary>
[DisallowMultipleComponent]
public sealed class Cs2Bot : MonoBehaviour
{
    private const float EyeHeight = 1.58f;
    private const float SightRange = 32f;
    private const float SightHalfAngle = 78f;
    private const float MemorySeconds = 7f;
    private const float WalkSpeed = 3.1f;
    private const float FightSpeed = 2.4f;
    // Experimental approximation only. Official scripts/weapons.vdata_c has flinch
    // velocity modifiers but not the selector or recovery curve. Kept equal
    // to the local player's optional tag curve until capture verification.
    private const float DamageTagSpeedFraction = 0.45f;
    private const float DamageTagRecoverySeconds = 0.5f;
    private const float ArrivalRadius = 0.55f;
    private const float FootstepStrideMeters = 1.15f;
    private const float ImmediateShotPoseSeconds = 0.035f;
    private const float GroundRecoverySeconds = 0.1f;
    private const float StandingHitboxHeight = 72f *
        FirstPersonViewer.MetersPerSourceUnit;
    private const float CrouchedHitboxHeight = 54f *
        FirstPersonViewer.MetersPerSourceUnit;

    private sealed class EliteMeshPair
    {
        public Mesh Positive;
        public Mesh Negative;
        public Vector3 PositiveMuzzle;
        public Vector3 NegativeMuzzle;
    }

    private static readonly Dictionary<Mesh, EliteMeshPair> eliteMeshes =
        new Dictionary<Mesh, EliteMeshPair>();

    private Cs2BotNavigation navigation;
    private CharacterController controller;
    private CapsuleCollider bodyCollider;
    private SphereCollider headCollider;
    private Transform model;
    private Transform overheadHead;
    private bool hasLanHostVisualPosition;
    private Vector3 lanHostVisualPosition;
    private Vector3 appliedLanVisualLocalOffset;
    private Transform muzzle;
    private GameObject heldWeapon;
    private bool pendingEliteSplit;
    private Transform leftPistolVisual;
    private Transform rightPistolVisual;
    private Transform leftPistolHand;
    private Transform rightPistolHand;
    private Vector3 leftPistolPositionInHand;
    private Vector3 rightPistolPositionInHand;
    private Quaternion leftPistolRotationInHand;
    private Quaternion rightPistolRotationInHand;
    private Transform leftAnkle;
    private Transform rightAnkle;
    private readonly Dictionary<string, AnimationClip> animationClips =
        new Dictionary<string, AnimationClip>(System.StringComparer.OrdinalIgnoreCase);
    private Cs2WorldAnimation worldAnimation;
    private Vector3 animationPosition;
    private Vector3 botVelocity;
    private Vector3 lanVelocity;
    private float lanAimYaw;
    private float lanAimPitch;
    private float botAimPitch;
    private float lanPresentationTime;
    private float lanPoseReceivedAt;
    private float networkActionStartPresentationTime;
    private float previousNetworkActionClock;
    private bool lanExtrapolateClock;
    private Cs2WorldAction worldAction;
    private uint actionSequence;
    private uint receivedActionSequence;
    private float actionElapsed;
    private bool actionFromNetwork;
    private bool shotFxAwaitingAction;
    private uint shotFxTargetActionSequence;
    private Cs2WorldAction immediateStrikeAction;
    private string releasedGrenadeId;
    private uint releasedGrenadeActionSequence;
    private bool facingUpdatedForShot;
    private float deathAnimationTime;
    private bool ragdollActive;
    private GameObject droppedWeapon;
    private string weaponId = "weapon_glock";
    private bool hasPrimaryWeapon;
    private bool hasSecondaryWeapon;
    private float nextDonationPickupTime;
    private string displayName = "BOT";
    private Cs2WeaponCatalog.WeaponInfo weapon;
    private NavMeshPath path;
    private Vector3[] corners;
    private Vector3 rallyPoint;
    private Vector3 lastKnownPosition;
    private Vector3 patrolGoal;
    private Vector3 combatGoal;
    private Cs2Damageable visibleEnemy;
    private bool hasRallyPoint;
    private bool hasMemory;
    private bool hasPath;
    private bool hasPatrolGoal;
    private bool hasCombatGoal;
    private bool combatActive;
    private bool lanMotion;
    private bool lanCrouched;
    private bool lanAirborne;
    private Cs2MatchTeam modelTeam = Cs2MatchTeam.Neutral;
    private int cornerIndex;
    private int magazine;
    private int reserve;
    private int burstShots;
    private int burstLimit;
    private float nextSightTime;
    private float nextPathTime;
    private float nextPatrolTime;
    private float nextCombatPositionTime;
    private float nextFireTime;
    private float reloadUntil;
    private float reloadStartedAt;
    private Cs2GameplayAudio.ReloadSchedule reloadAudioSchedule;
    private float memoryUntil;
    private float alertUntil;
    private float blindedUntil;
    private float verticalSpeed;
    private float groundRecoveryRemaining;
    private float groundRecoveryTravel;
    private float stuckFor;
    private float avoidUntil;
    private float avoidSign;
    private float footstepDistance;
    private float lastFootstepMoveTime;
    private float pendingFootstepSpeedUnits;
    private int pendingFootsteps;
    private bool nextFootstepLeft;
    private bool footstepMoving;
    private float lastDamageTagTime = float.NegativeInfinity;

    [Header("Unverified damage feedback approximation")]
    [Tooltip("Experimental movement tagging. Disabled until the official flinch modifier selection and recovery are verified.")]
    [SerializeField] private bool enableDamageTaggingApproximation;

    public Cs2Damageable Body { get; private set; }
    public bool IsFlashed => Time.time < blindedUntil;
    public string WeaponId => weaponId;
    public byte OverheadGrenadeBits { get; set; }
    public Vector3 OverheadAnchor => overheadHead != null
        ? overheadHead.position + Vector3.up * 0.1f
        : headCollider != null
        ? headCollider.transform.position + Vector3.up * headCollider.radius
        : transform.position + Vector3.up * 1.83f;
    public Transform MuzzleTransform => muzzle;
    /// <summary>The animated muzzle with only the host's visual blend removed.
    /// Gameplay cover traces must follow the approved avatar root.</summary>
    public Vector3 AuthoritativeMuzzlePosition => muzzle != null
        ? muzzle.position - transform.TransformVector(appliedLanVisualLocalOffset)
        : transform.position;
    public Transform ModelTransform => model;
    public Cs2WorldAnimation WorldAnimation => worldAnimation;
    public Cs2WorldAction ActiveWorldAction => worldAction;
    public uint ActiveActionSequence => actionSequence;
    public float ActiveActionElapsed => actionElapsed;
    public float NetworkPresentationTime => lanPresentationTime;
    public Vector3 PresentationVelocity => lanMotion ? lanVelocity : botVelocity;
    public float PresentationAimYaw => lanMotion ? lanAimYaw : transform.eulerAngles.y;
    public float PresentationAimPitch => lanMotion ? lanAimPitch : botAimPitch;
    public bool PresentationCrouched => lanMotion && lanCrouched;
    public bool PresentationAirborne => lanMotion ? lanAirborne :
        controller != null && !controller.isGrounded;
    public bool SuppressDeathWeaponDrop { get; set; }

    public static Cs2Bot Create(string name, Cs2MatchTeam team, string weaponId,
        Cs2BotNavigation navigation)
    {
        GameObject root = new GameObject(string.IsNullOrEmpty(name) ? "Bot" : name);
        // The movement capsule must collide with the world but must not hide
        // the separate body and head hitboxes from the match's raycasts.
        root.layer = 8;
        Cs2Bot bot = root.AddComponent<Cs2Bot>();
        bot.navigation = navigation;
        bot.displayName = string.IsNullOrEmpty(name) ? "BOT" : name;
        bot.weaponId = string.IsNullOrEmpty(weaponId) ? "weapon_glock" : weaponId;
        if (!Cs2WeaponCatalog.TryGet(bot.weaponId, out bot.weapon))
        {
            bot.weaponId = "weapon_glock";
            Cs2WeaponCatalog.TryGet(bot.weaponId, out bot.weapon);
        }
        bot.hasPrimaryWeapon = bot.weapon.Slot ==
            FirstPersonViewmodel.WeaponSlot.Primary;
        bot.hasSecondaryWeapon = bot.weapon.Slot ==
            FirstPersonViewmodel.WeaponSlot.Secondary;
        bot.Body.Configure(bot.displayName, team, false);
        bot.BuildModel(team);
        bot.RefillAmmo();
        return bot;
    }

    private void Awake()
    {
        path = new NavMeshPath();
        controller = gameObject.AddComponent<CharacterController>();
        controller.radius = 0.34f;
        controller.height = 1.82f;
        controller.center = Vector3.up * 0.91f;
        controller.slopeLimit = 48f;
        controller.stepOffset = 18f * FirstPersonViewer.MetersPerSourceUnit;
        controller.skinWidth = 0.04f;
        controller.minMoveDistance = 0f;

        Body = gameObject.AddComponent<Cs2Damageable>();
        Body.Configure(displayName, Cs2MatchTeam.Neutral, false);
        Body.Damaged += OnDamaged;
        Body.Died += OnDied;

        GameObject torso = new GameObject("Body");
        torso.layer = 0;
        torso.transform.SetParent(transform, false);
        torso.transform.localPosition = Vector3.up * 0.78f;
        bodyCollider = torso.AddComponent<CapsuleCollider>();
        bodyCollider.radius = 0.29f;
        bodyCollider.height = 1.42f;
        Physics.IgnoreCollision(controller, bodyCollider);

        GameObject head = new GameObject("Head");
        head.layer = 0;
        head.transform.SetParent(transform, false);
        head.transform.localPosition = Vector3.up * 1.65f;
        headCollider = head.AddComponent<SphereCollider>();
        headCollider.radius = 0.18f;
        Physics.IgnoreCollision(controller, headCollider);

        combatActive = false;
        nextSightTime = Time.time + Random.Range(0f, 0.18f);
    }

    public void Spawn(Vector3 feet, Quaternion facing, Cs2MatchTeam team)
    {
        OverheadGrenadeBits = 0;
        ClearLanHostVisualPosition();
        combatActive = false;
        lanMotion = false;
        lanCrouched = false;
        lanAirborne = false;
        lanVelocity = Vector3.zero;
        botVelocity = Vector3.zero;
        lanAimYaw = facing.eulerAngles.y;
        lanAimPitch = 0f;
        botAimPitch = 0f;
        lanPresentationTime = 0f;
        lanPoseReceivedAt = 0f;
        networkActionStartPresentationTime = 0f;
        previousNetworkActionClock = float.NegativeInfinity;
        lanExtrapolateClock = false;
        worldAction = Cs2WorldAction.None;
        actionSequence = 0;
        receivedActionSequence = 0;
        actionElapsed = 0f;
        actionFromNetwork = false;
        shotFxAwaitingAction = false;
        shotFxTargetActionSequence = 0;
        immediateStrikeAction = Cs2WorldAction.None;
        releasedGrenadeId = null;
        releasedGrenadeActionSequence = 0;
        if (heldWeapon != null) heldWeapon.SetActive(true);
        facingUpdatedForShot = false;
        controller.enabled = false;
        bool hadDroppedWeapon = droppedWeapon != null;
        if (droppedWeapon != null)
        {
            droppedWeapon.SetActive(false);
            Destroy(droppedWeapon);
            droppedWeapon = null;
        }
        transform.SetPositionAndRotation(feet, facing);
        Body.Configure(displayName, team, false);
        Body.ResetVitals(Cs2Damageable.MaxHealth, Cs2Damageable.MaxArmor, true);
        if (ragdollActive || hadDroppedWeapon || modelTeam != team)
            BuildModel(team);
        ragdollActive = false;
        bodyCollider.enabled = true;
        headCollider.enabled = true;
        controller.enabled = true;
        ApplyLanHitboxStance(false);
        // Unity drops ignored pairs when a collider is disabled, so restore
        // the separation between the movement capsule and the hitboxes.
        Physics.IgnoreCollision(controller, bodyCollider);
        Physics.IgnoreCollision(controller, headCollider);
        if (model != null)
        {
            model.localRotation = Quaternion.identity;
            model.localScale = Vector3.one * 0.92f;
        }
        animationPosition = feet;
        if (worldAnimation != null)
            worldAnimation.Reset(Random.Range(0f, 3f));
        if (!hasRallyPoint)
        {
            rallyPoint = feet;
            hasRallyPoint = true;
        }
        visibleEnemy = null;
        hasMemory = false;
        hasPath = false;
        corners = null;
        hasPatrolGoal = false;
        hasCombatGoal = false;
        cornerIndex = 0;
        verticalSpeed = -2f;
        groundRecoveryRemaining = 0f;
        groundRecoveryTravel = 0f;
        stuckFor = 0f;
        footstepDistance = 0f;
        lastFootstepMoveTime = 0f;
        pendingFootsteps = 0;
        nextFootstepLeft = Random.value < 0.5f;
        footstepMoving = false;
        lastDamageTagTime = float.NegativeInfinity;
        avoidUntil = 0f;
        alertUntil = 0f;
        blindedUntil = 0f;
        nextSightTime = Time.time + Random.Range(0.08f, 0.24f);
        nextPathTime = Time.time;
        nextPatrolTime = Time.time + Random.Range(0.3f, 1f);
        nextCombatPositionTime = Time.time;
        nextFireTime = Time.time + Random.Range(0.5f, 0.9f);
        nextDonationPickupTime = Time.time;
        reloadUntil = 0f;
        reloadAudioSchedule = null;
        burstShots = 0;
        burstLimit = Random.Range(3, 7);
        RefillAmmo();
        Physics.SyncTransforms();
    }

    public void SetRallyPoint(Vector3 point)
    {
        rallyPoint = point;
        hasRallyPoint = true;
        hasPatrolGoal = false;
        nextPatrolTime = Time.time;
    }

    /// <summary>Move only the rendered model; the root and hitboxes stay at
    /// the host-approved position for combat and collision.</summary>
    public void SetLanHostVisualPosition(Vector3 worldPosition)
    {
        if (!Finite(worldPosition)) return;
        hasLanHostVisualPosition = true;
        lanHostVisualPosition = worldPosition;
        RemoveLanVisualOffset();
        ApplyLanVisualOffset();
    }

    private void RemoveLanVisualOffset()
    {
        if (model != null) model.localPosition -= appliedLanVisualLocalOffset;
        appliedLanVisualLocalOffset = Vector3.zero;
    }

    private void ApplyLanVisualOffset()
    {
        if (!hasLanHostVisualPosition || model == null) return;
        appliedLanVisualLocalOffset = transform.InverseTransformVector(
            lanHostVisualPosition - transform.position);
        model.localPosition += appliedLanVisualLocalOffset;
    }

    private void ClearLanHostVisualPosition()
    {
        RemoveLanVisualOffset();
        hasLanHostVisualPosition = false;
        lanHostVisualPosition = Vector3.zero;
    }

    /// <summary>Change a network avatar's held weapon without enabling bot AI.</summary>
    public void SetPresentedWeapon(string id)
    {
        if (string.IsNullOrEmpty(id) || weaponId == id) return;
        Cs2WeaponCatalog.WeaponInfo next;
        if (!Cs2WeaponCatalog.TryGet(id, out next)) return;
        releasedGrenadeId = null;
        releasedGrenadeActionSequence = 0;
        weaponId = id;
        weapon = next;
        if (model != null)
        {
            muzzle = null;
            RemoveHeldWeaponVisual();
            if (worldAnimation != null)
                worldAnimation.SetWeapon(weaponId,
                    weapon.Slot == FirstPersonViewmodel.WeaponSlot.Secondary,
                    weapon.ReloadSeconds);
            AttachHeldWeapon();
            if (muzzle == null)
                muzzle = FindBone(model, "muzzle") ?? FindBone(model, "wpnTip");
            StartWorldAction(Cs2WorldAction.Equip);
        }
    }

    /// <summary>Apply a delayed snapshot weapon after any newer shot effect.</summary>
    public void PresentLanBufferedWeapon(string id, uint actionSequence)
    {
        // ShotFx arrives on the live network timeline, while the client's
        // snapshot playhead deliberately trails it. Until the matching action
        // sequence reaches that playhead, an older weapon must not replace the
        // weapon that just fired or restart its Equip pose.
        if (shotFxAwaitingAction &&
            actionSequence < shotFxTargetActionSequence) return;
        if (releasedGrenadeId != null &&
            actionSequence < releasedGrenadeActionSequence) return;
        SetPresentedWeapon(id);
        if (releasedGrenadeId == id &&
            actionSequence <= releasedGrenadeActionSequence &&
            heldWeapon != null) heldWeapon.SetActive(false);
    }

    /// <summary>Remove a thrown grenade from the animated hand when its
    /// authoritative projectile appears, including before delayed snapshots
    /// reach the release action.</summary>
    public void PresentLanGrenadeRelease(string id, uint throwSequence)
    {
        Cs2WeaponCatalog.WeaponInfo released;
        if (!Cs2WeaponCatalog.TryGet(id, out released) ||
            released.Slot != FirstPersonViewmodel.WeaponSlot.Grenade ||
            throwSequence < receivedActionSequence ||
            (releasedGrenadeId != null &&
             throwSequence < releasedGrenadeActionSequence)) return;
        SetPresentedWeapon(id);
        releasedGrenadeId = id;
        releasedGrenadeActionSequence = throwSequence;
        if (heldWeapon != null) heldWeapon.SetActive(false);
    }

    /// <summary>Apply host vitals to a visual LAN replica, including death presentation.</summary>
    public void PresentLanVitals(int health, int armor, bool helmet)
    {
        if (Body == null) return;
        // DeathEquipment and the following buffered snapshots share one
        // presentation timeline. A pre-death frame may still be buffered
        // after the authoritative death event; only Spawn may revive it.
        if (!Body.IsAlive && health > 0) return;
        bool wasAlive = Body.IsAlive;
        Vector3 hitPoint = Body.AimPoint;
        Body.ResetVitals(health, armor, helmet);
        if (wasAlive && !Body.IsAlive)
            OnDied(Body, new Cs2DamageResult
            {
                Victim = Body,
                Killed = true,
                Point = hitPoint,
                HitDirection = -transform.forward,
                WeaponId = weaponId
            });
    }

    /// <summary>Drive a remote player's pose from host-approved movement state.</summary>
    public void PresentLanMotion(float speedUnits, bool crouched, bool airborne)
    {
        if (float.IsNaN(speedUnits) || float.IsInfinity(speedUnits)) return;
        PresentLanPose(transform.forward * Mathf.Clamp(speedUnits, 0f, 500f),
            transform.eulerAngles.y, 0f, crouched, airborne, Time.time);
    }

    /// <summary>Apply coherent interpolated world-pose inputs from one LAN tick.</summary>
    public void PresentLanPose(Vector3 velocityUnitsPerSecond,
        float aimYawDegrees, float aimPitchDegrees, bool crouched,
        bool airborne, float presentationTime,
        bool advanceBetweenUpdates = true)
    {
        if (!Finite(velocityUnitsPerSecond) || !Finite(aimYawDegrees) ||
            !Finite(aimPitchDegrees) || !Finite(presentationTime)) return;
        lanMotion = true;
        lanVelocity = Vector3.ClampMagnitude(velocityUnitsPerSecond, 500f) *
            FirstPersonViewer.MetersPerSourceUnit;
        lanAimYaw = aimYawDegrees;
        lanAimPitch = Mathf.Clamp(aimPitchDegrees, -89f, 89f);
        lanCrouched = crouched;
        ApplyLanHitboxStance(crouched);
        lanAirborne = airborne;
        lanPresentationTime = presentationTime;
        lanPoseReceivedAt = Time.time;
        lanExtrapolateClock = advanceBetweenUpdates;
    }

    private void ApplyLanHitboxStance(bool crouched)
    {
        if (controller == null || bodyCollider == null || headCollider == null)
            return;
        float height = crouched ? CrouchedHitboxHeight :
            StandingHitboxHeight;
        float heightRatio = height / StandingHitboxHeight;
        controller.height = height;
        controller.center = Vector3.up * (height * 0.5f);
        bodyCollider.transform.localPosition = Vector3.up *
            (0.78f * heightRatio);
        bodyCollider.height = Mathf.Max(bodyCollider.radius * 2f,
            1.42f * heightRatio);
        headCollider.transform.localPosition = Vector3.up *
            (height - headCollider.radius);
    }

    private void UpdateLanBodyFacing(float deltaTime)
    {
        float speed = new Vector2(lanVelocity.x, lanVelocity.z).magnitude;
        float yaw = Cs2WorldFacing.Step(transform.eulerAngles.y,
            lanAimYaw, speed, deltaTime);
        transform.rotation = Quaternion.Euler(0f, yaw, 0f);
    }

    /// <summary>Seek an ordered network action without replaying old snapshots.</summary>
    public void PresentLanAction(Cs2WorldAction action, uint sequence,
        float elapsedSeconds)
    {
        if (!Finite(elapsedSeconds) || elapsedSeconds < 0f ||
            sequence < receivedActionSequence) return;
        if (releasedGrenadeId != null)
        {
            if (sequence < releasedGrenadeActionSequence) return;
            // A second grenade of the same type can be equipped after the
            // first is thrown. Its new draw or prime restores the prop.
            if (sequence > releasedGrenadeActionSequence &&
                (action == Cs2WorldAction.Equip ||
                 action == Cs2WorldAction.GrenadePrime))
            {
                if (heldWeapon != null) heldWeapon.SetActive(true);
                releasedGrenadeId = null;
                releasedGrenadeActionSequence = 0;
            }
        }
        // A live hit effect may finish before its buffered Fire or knife
        // snapshot reaches the playhead. Preserve its completed pose time.
        bool expiredImmediateStrike = shotFxAwaitingAction &&
            worldAction == Cs2WorldAction.None &&
            worldAnimation != null &&
            action == immediateStrikeAction &&
            actionElapsed >= worldAnimation.ActionDuration(immediateStrikeAction);
        bool matchingImmediateStrike = !actionFromNetwork &&
            immediateStrikeAction != Cs2WorldAction.None &&
            action == immediateStrikeAction &&
            (worldAction == immediateStrikeAction || expiredImmediateStrike) &&
            (!shotFxAwaitingAction ||
              sequence >= shotFxTargetActionSequence);
        if (shotFxAwaitingAction)
        {
            if (sequence < shotFxTargetActionSequence ||
                (sequence == shotFxTargetActionSequence &&
                  action != immediateStrikeAction &&
                  worldAction == immediateStrikeAction &&
                  actionElapsed < worldAnimation.ActionDuration(
                      immediateStrikeAction))) return;
            shotFxAwaitingAction = false;
        }
        if (sequence > receivedActionSequence)
        {
            receivedActionSequence = sequence;
            worldAction = matchingImmediateStrike && expiredImmediateStrike
                ? Cs2WorldAction.None : action;
            actionSequence = sequence;
            // A live effect can already be partway through its pose when the
            // buffered action catches up. Do not jump backward.
            actionElapsed = matchingImmediateStrike
                ? Mathf.Max(actionElapsed, elapsedSeconds) : elapsedSeconds;
            networkActionStartPresentationTime = lanPresentationTime +
                (lanExtrapolateClock ? Time.time - lanPoseReceivedAt : 0f) -
                actionElapsed;
            previousNetworkActionClock = float.NegativeInfinity;
        }
        else if (action == worldAction && elapsedSeconds >= actionElapsed)
            actionElapsed = elapsedSeconds;
        actionFromNetwork = true;
    }

    /// <summary>Play the third-person fire pose for an accepted LAN shot.</summary>
    public void PresentLanShot()
    {
        BeginImmediateStrike(Cs2WorldAction.Fire);
    }

    private bool BeginImmediateStrike(Cs2WorldAction action)
    {
        if (Body == null || !Body.IsAlive || worldAnimation == null ||
            worldAnimation.ActionDuration(action) <= 0f) return false;
        // An accepted hit is authoritative even when the delayed playhead is
        // still showing a reload or equip. Sample the first gesture now.
        actionSequence++;
        worldAction = action;
        immediateStrikeAction = action;
        actionElapsed = Mathf.Min(ImmediateShotPoseSeconds,
            worldAnimation.ActionDuration(action) * 0.5f);
        actionFromNetwork = false;
        return true;
    }

    /// <summary>Start a live shot ahead of its delayed client snapshot.</summary>
    public void PresentLanShot(uint authoritativeActionSequence)
    {
        if (!BeginImmediateStrike(Cs2WorldAction.Fire)) return;
        ArmImmediateStrike(authoritativeActionSequence);
    }

    /// <summary>Play an accepted knife gesture before its delayed snapshot.</summary>
    public void PresentLanMeleeAttack(Cs2WorldAction action)
    {
        if (action != Cs2WorldAction.KnifeAttack &&
            action != Cs2WorldAction.KnifeHeavyAttack) return;
        BeginImmediateStrike(action);
    }

    public void PresentLanMeleeAttack(Cs2WorldAction action,
        uint authoritativeActionSequence)
    {
        if (action != Cs2WorldAction.KnifeAttack &&
            action != Cs2WorldAction.KnifeHeavyAttack) return;
        if (!BeginImmediateStrike(action)) return;
        ArmImmediateStrike(authoritativeActionSequence);
    }

    private void ArmImmediateStrike(uint authoritativeActionSequence)
    {
        // Several effects can arrive before the first matching snapshot. Only
        // the newest action sequence may return pose control to the playhead.
        shotFxTargetActionSequence = authoritativeActionSequence >
            receivedActionSequence ? authoritativeActionSequence :
            receivedActionSequence == uint.MaxValue ? uint.MaxValue :
            receivedActionSequence + 1;
        shotFxAwaitingAction = true;
    }

    /// <summary>Refresh the animated muzzle before an immediate shot effect.</summary>
    public void RefreshWorldPoseForImmediateEffect()
    {
        if (model == null || worldAnimation == null || Body == null ||
            !Body.IsAlive) return;
        if (lanMotion)
        {
            UpdateLanBodyFacing(Time.deltaTime);
            facingUpdatedForShot = true;
        }
        Vector3 velocity = lanMotion ? lanVelocity : botVelocity;
        if (!combatActive && !lanMotion) velocity = Vector3.zero;
        RemoveLanVisualOffset();
        worldAnimation.Evaluate(velocity,
            lanMotion ? lanAimYaw : transform.eulerAngles.y,
            lanMotion ? lanAimPitch : botAimPitch,
            lanMotion && lanCrouched,
            lanMotion ? lanAirborne : controller != null && !controller.isGrounded,
            worldAction, actionElapsed, 0f, actionSequence);
        ApplyLanVisualOffset();
        UpdateElitePistols();
    }

    public void SetCombatActive(bool active)
    {
        bool wasActive = combatActive;
        combatActive = active && Body != null && Body.IsAlive;
        if (combatActive) lanMotion = false;
        if (!combatActive)
        {
            visibleEnemy = null;
            footstepDistance = 0f;
            pendingFootsteps = 0;
            footstepMoving = false;
            reloadAudioSchedule = null;
        }
        else if (!wasActive)
        {
            // Stagger bots that start moving together so their steps do not
            // repeatedly coincide at the same distance interval.
            footstepDistance = Random.Range(0.15f, 0.75f) * FootstepStrideMeters;
            lastFootstepMoveTime = Time.time;
            nextFootstepLeft = Random.value < 0.5f;
            footstepMoving = false;
        }
    }

    /// <summary>Temporarily suppress sight and firing after an exposed flash.</summary>
    public void ApplyFlash(Vector3 origin)
    {
        if (!combatActive || Body == null || !Body.IsAlive) return;
        float exposure = Cs2GrenadeUtilityEffects.FlashExposure(origin,
            EyePoint, transform.forward, transform);
        if (exposure <= 0.03f) return;
        blindedUntil = Mathf.Max(blindedUntil,
            Time.time + 0.35f + exposure * 2.6f);
        visibleEnemy = null;
        hasCombatGoal = false;
        nextFireTime = Mathf.Max(nextFireTime, blindedUntil + 0.15f);
        nextSightTime = Time.time;
    }

    /// <summary>Investigate an opposing fake shot if no real enemy is visible.</summary>
    public void HearDecoy(Vector3 origin, Cs2MatchTeam sourceTeam)
    {
        if (!combatActive || Body == null || !Body.IsAlive ||
            visibleEnemy != null || IsFlashed ||
            (sourceTeam != Cs2MatchTeam.Neutral && sourceTeam == Body.Team))
            return;
        lastKnownPosition = origin;
        hasMemory = true;
        memoryUntil = Time.time + 3f;
        alertUntil = Time.time + 3f;
        hasPatrolGoal = false;
        nextPathTime = Time.time;
    }

    private void Update()
    {
        if (navigation != null && Time.time >= nextDonationPickupTime)
        {
            nextDonationPickupTime = Time.time + 0.25f;
            TryCollectNearbyDonation();
        }
        if (!combatActive || Body == null || !Body.IsAlive) return;
        Cs2LocalMatch match = Cs2LocalMatch.Instance;
        if (match == null || !match.ShotsCount) return;

        float now = Time.time;
        if (reloadUntil > 0f)
        {
            UpdateReloadAudio(now);
            if (now >= reloadUntil) FinishReload();
        }
        if (now >= nextSightTime)
        {
            Sense(now);
            nextSightTime = now + Random.Range(0.14f, 0.22f);
        }
        if (hasMemory && now >= memoryUntil) hasMemory = false;

        UpdateGoal(now);
        MoveAlongPath(Time.deltaTime, now);
        Aim(Time.deltaTime);
        TryFire(match, now);
    }

    /// <summary>Local teammate bots can collect an unused donated firearm in
    /// a free slot. LAN avatars and normal death drops use their own pickup path.</summary>
    public bool TryCollectNearbyDonation()
    {
        Cs2LocalMatch match = Cs2LocalMatch.Instance;
        if (navigation == null || Body == null || !Body.IsAlive ||
            match == null || match.IsLanHost || match.IsLanClient ||
            match.PlayerBody == null || Body.Team == Cs2MatchTeam.Neutral ||
            Body.Team != match.PlayerBody.Team) return false;

        Cs2DroppedEquipment drop;
        if (!Cs2DroppedEquipment.TryFindClosest(transform.position, 1.4f,
            out drop, CanCollectDonation)) return false;
        Cs2WeaponCatalog.WeaponInfo pickup;
        if (!Cs2WeaponCatalog.TryGet(drop.ItemId, out pickup)) return false;

        if (pickup.Slot == FirstPersonViewmodel.WeaponSlot.Primary)
        {
            hasPrimaryWeapon = true;
            SetPresentedWeapon(pickup.Id);
            RefillAmmo();
            reloadUntil = 0f;
            reloadAudioSchedule = null;
        }
        else hasSecondaryWeapon = true;

        drop.Consume();
        return true;
    }

    private bool CanCollectDonation(Cs2DroppedEquipment drop)
    {
        if (!drop.RequireUse || drop.DonorPeerId != -1 ||
            Time.time - drop.SpawnTime < 0.5f) return false;
        Cs2WeaponCatalog.WeaponInfo item;
        if (!Cs2WeaponCatalog.TryGet(drop.ItemId, out item)) return false;
        return item.Slot == FirstPersonViewmodel.WeaponSlot.Primary &&
            !hasPrimaryWeapon ||
            item.Slot == FirstPersonViewmodel.WeaponSlot.Secondary &&
            !hasSecondaryWeapon;
    }

    private void LateUpdate()
    {
        if (model == null || worldAnimation == null || Body == null)
        {
            FlushFootsteps();
            return;
        }
        if (!Body.IsAlive)
        {
            if (ragdollActive) return;
            AnimationClip death;
            if (animationClips.TryGetValue("death", out death))
            {
                RemoveLanVisualOffset();
                death.SampleAnimation(model.gameObject,
                    Mathf.Min(death.length, Time.time - deathAnimationTime));
                ApplyLanVisualOffset();
            }
            return;
        }

        animationPosition = transform.position;
        if (lanMotion && !facingUpdatedForShot)
            UpdateLanBodyFacing(Time.deltaTime);
        facingUpdatedForShot = false;
        if (actionFromNetwork)
        {
            float clock = lanPresentationTime +
                (lanExtrapolateClock ? Time.time - lanPoseReceivedAt : 0f);
            actionElapsed = AdvanceNetworkActionElapsed(actionElapsed, clock,
                previousNetworkActionClock,
                networkActionStartPresentationTime, Time.deltaTime,
                lanExtrapolateClock);
            previousNetworkActionClock = clock;
        }
        else actionElapsed += Time.deltaTime;
        if (worldAction != Cs2WorldAction.None &&
            actionElapsed >= worldAnimation.ActionDuration(worldAction,
                actionSequence, lanMotion && lanCrouched))
            worldAction = Cs2WorldAction.None;
        Vector3 velocity = lanMotion ? lanVelocity : botVelocity;
        if (!combatActive && !lanMotion) velocity = Vector3.zero;
        RemoveLanVisualOffset();
        worldAnimation.Evaluate(velocity,
            lanMotion ? lanAimYaw : transform.eulerAngles.y,
            lanMotion ? lanAimPitch : botAimPitch,
            lanMotion && lanCrouched,
            lanMotion ? lanAirborne : controller != null && !controller.isGrounded,
            worldAction, actionElapsed, Time.deltaTime, actionSequence);
        ApplyLanVisualOffset();
        UpdateElitePistols();
        // Sample the pose first, then use the current animated ankle positions
        // for footsteps queued by this frame's CharacterController movement.
        FlushFootsteps();
    }

    private static float AdvanceNetworkActionElapsed(float elapsed,
        float clock, float previousClock, float startClock, float deltaTime,
        bool extrapolateClock)
    {
        // The client playhead stops a short time after the last snapshot.
        // Keep a started action moving until packets resume, while ordinary
        // buffered playback continues to follow the presentation clock.
        if (!extrapolateClock && clock <= previousClock)
            elapsed += Mathf.Max(0f, deltaTime);
        return Mathf.Max(elapsed, clock - startClock);
    }

    private void StartWorldAction(Cs2WorldAction action)
    {
        if (worldAnimation == null || worldAnimation.ActionDuration(action) <= 0f)
            return;
        // A shot cannot interrupt a reload. Gameplay can explicitly cancel a
        // reload by changing weapons, which starts an Equip action instead.
        if (action == Cs2WorldAction.Fire && worldAction == Cs2WorldAction.Reload &&
            actionElapsed < worldAnimation.ActionDuration(worldAction)) return;
        actionSequence++;
        worldAction = action;
        actionElapsed = 0f;
        actionFromNetwork = false;
    }

    private void Sense(float now)
    {
        Cs2Damageable[] bodies = FindObjectsOfType<Cs2Damageable>();
        Cs2Damageable best = null;
        float bestDistance = float.PositiveInfinity;
        for (int i = 0; i < bodies.Length; i++)
        {
            Cs2Damageable candidate = bodies[i];
            if (candidate == null || candidate == Body || !candidate.IsAlive ||
                candidate.Team == Body.Team || candidate.Team == Cs2MatchTeam.Neutral)
                continue;
            Vector3 delta = candidate.AimPoint - EyePoint;
            float distance = delta.magnitude;
            if (distance >= bestDistance || distance > SightRange) continue;
            if (!CanSee(candidate, now, distance, delta)) continue;
            best = candidate;
            bestDistance = distance;
        }

        if (best != null)
        {
            if (visibleEnemy != best)
                nextFireTime = Mathf.Max(nextFireTime,
                    now + Random.Range(hasMemory ? 0.2f : 0.48f,
                        hasMemory ? 0.4f : 0.85f));
            visibleEnemy = best;
            lastKnownPosition = best.transform.position;
            hasMemory = true;
            memoryUntil = now + MemorySeconds;
            alertUntil = now + 4f;
            hasPatrolGoal = false;
        }
        else
        {
            visibleEnemy = null;
            hasCombatGoal = false;
        }
    }

    private bool CanSee(Cs2Damageable candidate, float now, float distance, Vector3 delta)
    {
        if (now < blindedUntil ||
            Cs2GrenadeProjectile.CrossesActiveSmoke(EyePoint,
                candidate.AimPoint)) return false;
        if (distance < 0.05f) return false;
        Vector3 flat = Vector3.ProjectOnPlane(delta, Vector3.up);
        if (flat.sqrMagnitude > 0.01f)
        {
            float halfAngle = now < alertUntil ? 110f : SightHalfAngle;
            if (Vector3.Angle(transform.forward, flat) > halfAngle) return false;
        }

        Vector3 direction = delta / distance;
        RaycastHit[] hits = Physics.RaycastAll(EyePoint, direction, distance + 0.12f,
            Cs2LocalMatch.HitMask, QueryTriggerInteraction.Ignore);
        float nearest = float.PositiveInfinity;
        Cs2Damageable firstBody = null;
        for (int i = 0; i < hits.Length; i++)
        {
            Collider collider = hits[i].collider;
            if (collider == null || collider.transform.IsChildOf(transform)) continue;
            if (hits[i].distance >= nearest) continue;
            nearest = hits[i].distance;
            firstBody = collider.GetComponentInParent<Cs2Damageable>();
        }
        return firstBody == candidate;
    }

    private void UpdateGoal(float now)
    {
        if (navigation == null || !navigation.IsReady) return;

        if (visibleEnemy != null)
        {
            float distance = Vector3.Distance(transform.position, lastKnownPosition);
            if (distance > 10.5f)
            {
                PlanTo(lastKnownPosition, now);
                return;
            }
            if (now >= nextCombatPositionTime || !hasCombatGoal)
            {
                nextCombatPositionTime = now + Random.Range(1.7f, 3.2f);
                hasCombatGoal = ChooseCombatPosition(out combatGoal);
            }
            if (hasCombatGoal) PlanTo(combatGoal, now);
            return;
        }

        if (hasMemory)
        {
            if (Vector3.Distance(transform.position, lastKnownPosition) < 1.5f)
            {
                hasMemory = false;
                hasPath = false;
            }
            else PlanTo(lastKnownPosition, now);
            return;
        }

        if (!hasRallyPoint) rallyPoint = transform.position;
        if (Vector3.Distance(transform.position, rallyPoint) > 14f)
        {
            PlanTo(rallyPoint, now);
            return;
        }
        if (!hasPatrolGoal || Vector3.Distance(transform.position, patrolGoal) < 1.2f)
        {
            if (now < nextPatrolTime) return;
            nextPatrolTime = now + Random.Range(1.5f, 3.5f);
            hasPatrolGoal = ChoosePatrolPoint(out patrolGoal);
        }
        if (hasPatrolGoal) PlanTo(patrolGoal, now);
    }

    private bool ChooseCombatPosition(out Vector3 point)
    {
        Vector3 toEnemy = lastKnownPosition - transform.position;
        toEnemy.y = 0f;
        Vector3 side = Vector3.Cross(Vector3.up,
            toEnemy.sqrMagnitude > 0.01f ? toEnemy.normalized : transform.forward);
        float sign = Random.value < 0.5f ? -1f : 1f;
        Vector3 desired = transform.position + side * sign * Random.Range(2.5f, 4.5f);
        if (Vector3.Distance(transform.position, lastKnownPosition) < 4f)
            desired -= toEnemy.normalized * 2.5f;
        return TryReachable(desired, 2f, out point);
    }

    private bool ChoosePatrolPoint(out Vector3 point)
    {
        for (int i = 0; i < 8; i++)
        {
            Vector2 offset = Random.insideUnitCircle.normalized * Random.Range(4f, 14f);
            Vector3 desired = rallyPoint + new Vector3(offset.x, 0f, offset.y);
            if (TryReachable(desired, 3f, out point) &&
                Vector3.Distance(transform.position, point) > 2f)
                return true;
        }
        point = rallyPoint;
        return TryReachable(point, 2f, out point);
    }

    private bool TryReachable(Vector3 desired, float radius, out Vector3 point)
    {
        point = desired;
        if (navigation == null || !navigation.IsReady ||
            !navigation.TrySample(desired, radius, out point)) return false;
        NavMeshPath probe = new NavMeshPath();
        return navigation.TryPath(transform.position, point, probe) &&
            probe.status == NavMeshPathStatus.PathComplete;
    }

    private void PlanTo(Vector3 desired, float now)
    {
        if (now < nextPathTime) return;
        nextPathTime = now + Random.Range(0.55f, 0.85f);
        Vector3 sampled;
        if (!navigation.TrySample(desired, 2.5f, out sampled) ||
            !navigation.TryPath(transform.position, sampled, path) ||
            path.status != NavMeshPathStatus.PathComplete || path.corners.Length < 2)
        {
            hasPath = false;
            corners = null;
            return;
        }
        corners = path.corners;
        cornerIndex = 1;
        hasPath = true;
    }

    private void MoveAlongPath(float dt, float now)
    {
        if (controller == null || !controller.enabled) return;
        Vector3 direction = Vector3.zero;
        if (hasPath)
        {
            while (cornerIndex < corners.Length &&
                   FlatDistance(transform.position, corners[cornerIndex]) < ArrivalRadius)
                cornerIndex++;
            if (cornerIndex >= corners.Length) hasPath = false;
            else
            {
                direction = corners[cornerIndex] - transform.position;
                direction.y = 0f;
                if (direction.sqrMagnitude > 0.001f) direction.Normalize();
            }
        }

        if (now < avoidUntil && direction.sqrMagnitude > 0f)
        {
            Vector3 side = Vector3.Cross(Vector3.up, direction) * avoidSign;
            direction = (direction * 0.35f + side * 0.9f).normalized;
        }

        float speed = visibleEnemy != null ? FightSpeed : WalkSpeed;
        if (enableDamageTaggingApproximation) speed *= DamageTagScale(now);
        Vector3 before = transform.position;
        bool wasGrounded = controller.isGrounded;
        verticalSpeed = wasGrounded ? -2f :
            Mathf.Max(-25f, verticalSpeed - 22f * dt);
        CollisionFlags flags = controller.Move(direction * speed * dt +
            Vector3.up * verticalSpeed * dt);
        bool grounded = (flags & CollisionFlags.Below) != 0;
        if (!grounded && (wasGrounded || groundRecoveryRemaining > 0f))
        {
            Vector3 travel = transform.position - before;
            travel.y = 0f;
            groundRecoveryTravel += travel.magnitude;
            grounded = Cs2Grounding.TrySnapToGround(controller,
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
        if (grounded) verticalSpeed = -2f;
        botVelocity = dt > 0.0001f
            ? (transform.position - before) / dt : Vector3.zero;

        float travelled = FlatDistance(before, transform.position);
        if (dt > 0.0001f && combatActive &&
            grounded &&
            direction.sqrMagnitude > 0f && travelled > 0.001f &&
            travelled <= speed * dt * 1.5f)
        {
            footstepMoving = true;
            lastFootstepMoveTime = now;
            footstepDistance += travelled;
            if (footstepDistance >= FootstepStrideMeters)
            {
                footstepDistance %= FootstepStrideMeters;
                pendingFootsteps = Mathf.Min(2, pendingFootsteps + 1);
                pendingFootstepSpeedUnits = travelled /
                    (dt * FirstPersonViewer.MetersPerSourceUnit);
            }
        }
        else if (!grounded)
        {
            footstepDistance = 0f;
            footstepMoving = false;
        }
        else if (footstepMoving && now - lastFootstepMoveTime > 0.2f)
        {
            // Preserve a distinct starting phase after a longer stop.
            footstepDistance = Random.Range(0.15f, 0.75f) * FootstepStrideMeters;
            footstepMoving = false;
        }

        if (direction.sqrMagnitude > 0f &&
            travelled < speed * dt * 0.2f)
            stuckFor += dt;
        else stuckFor = 0f;
        if (stuckFor > 0.55f)
        {
            avoidSign = Random.value < 0.5f ? -1f : 1f;
            avoidUntil = now + 0.55f;
            nextPathTime = now + 0.6f;
            stuckFor = 0f;
        }
    }

    private void FlushFootsteps()
    {
        while (pendingFootsteps > 0)
        {
            pendingFootsteps--;
            Collider surface = FootstepSurface(nextFootstepLeft,
                out Vector3 footPosition);
            nextFootstepLeft = !nextFootstepLeft;
            Cs2GameplayAudio.Instance?.PlayBotFootstep(
                surface, footPosition, pendingFootstepSpeedUnits);
        }
    }

    private Collider FootstepSurface(bool left, out Vector3 footPosition)
    {
        Transform ankle = left ? leftAnkle : rightAnkle;
        Vector3 foot = ankle != null ? ankle.position :
            transform.position + transform.right * (left ? -0.15f : 0.15f) +
            transform.forward * 0.1f;
        footPosition = new Vector3(foot.x, transform.position.y, foot.z);
        RaycastHit[] hits = Physics.RaycastAll(
            footPosition + Vector3.up * 0.6f, Vector3.down, 1.3f,
            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        Collider closest = null;
        float distance = float.PositiveInfinity;
        for (int i = 0; i < hits.Length; i++)
        {
            Collider candidate = hits[i].collider;
            if (candidate == null || candidate.transform.IsChildOf(transform) ||
                candidate.GetComponentInParent<Cs2Damageable>() != null ||
                hits[i].distance >= distance) continue;
            closest = candidate;
            distance = hits[i].distance;
            footPosition = hits[i].point;
        }
        return closest;
    }

    private void Aim(float dt)
    {
        Vector3 direction = visibleEnemy != null
            ? visibleEnemy.AimPoint - EyePoint
            : hasMemory ? lastKnownPosition - transform.position
                : hasPath && corners != null && cornerIndex < corners.Length
                    ? corners[cornerIndex] - transform.position
                    : Vector3.zero;
        float horizontalLength = new Vector2(direction.x, direction.z).magnitude;
        botAimPitch = horizontalLength > 0.001f
            ? -Mathf.Atan2(direction.y, horizontalLength) * Mathf.Rad2Deg : 0f;
        direction.y = 0f;
        if (direction.sqrMagnitude < 0.001f)
        {
            if (!hasMemory && !hasPath)
                transform.Rotate(Vector3.up, 28f * dt, Space.World);
            return;
        }
        Quaternion desired = Quaternion.LookRotation(direction.normalized, Vector3.up);
        transform.rotation = Quaternion.RotateTowards(transform.rotation, desired, 300f * dt);
    }

    private void TryFire(Cs2LocalMatch match, float now)
    {
        if (visibleEnemy == null || !visibleEnemy.IsAlive || now < nextFireTime) return;
        if (reloadUntil > 0f)
        {
            if (now < reloadUntil) return;
            FinishReload();
        }
        if (magazine <= 0)
        {
            BeginReload(now);
            return;
        }
        Vector3 aim = visibleEnemy.AimPoint - EyePoint;
        float distance = aim.magnitude;
        if (distance > SightRange || distance < 0.05f ||
            !CanSee(visibleEnemy, now, distance, aim))
        {
            visibleEnemy = null;
            return;
        }
        if (Vector3.Angle(transform.forward, Vector3.ProjectOnPlane(aim, Vector3.up)) > 12f)
            return;

        // Small, distance-dependent error makes contact possible without
        // granting the bot perfect aim. The match then applies weapon recoil.
        float error = 0.06f + distance * 0.009f;
        if (hasPath) error += 0.08f;
        Vector3 direction = (aim + Random.insideUnitSphere * error).normalized;
        RefreshWorldPoseForImmediateEffect();
        match.FireHitscan(EyePoint + direction * 0.24f, direction, Vector3.up,
            weaponId, false, Body);
        StartWorldAction(Cs2WorldAction.Fire);
        magazine--;
        burstShots++;
        float interval = weapon != null ? weapon.FireInterval : 0.17f;
        nextFireTime = now + Mathf.Max(0.12f, interval * Random.Range(1.25f, 1.8f));
        if (burstShots >= burstLimit)
        {
            nextFireTime += Random.Range(0.4f, 0.95f);
            burstShots = 0;
            burstLimit = Random.Range(3, 7);
        }
        if (magazine <= 0) BeginReload(now);
    }

    private void BeginReload(float now)
    {
        if (reserve <= 0 || reloadUntil > 0f) return;
        reloadStartedAt = now;
        reloadUntil = now + Mathf.Max(0.1f, weapon != null ? weapon.ReloadSeconds : 2f);
        string action = magazine <= 0 ? "reload_empty" : "reload";
        reloadAudioSchedule = Cs2GameplayAudio.Instance?.CreateReloadSchedule(
            weaponId, action, reloadUntil - now);
        StartWorldAction(Cs2WorldAction.Reload);
        nextFireTime = reloadUntil + Random.Range(0.1f, 0.25f);
    }

    private void UpdateReloadAudio(float now)
    {
        if (reloadAudioSchedule == null) return;
        float progress = (now - reloadStartedAt) / (reloadUntil - reloadStartedAt);
        Cs2GameplayAudio audio = Cs2GameplayAudio.Instance;
        Vector3 position = transform.position + Vector3.up * 1.1f;
        if (audio != null)
            audio.PlayBotReloadEvents(reloadAudioSchedule, progress, position);
    }

    private void FinishReload()
    {
        int capacity = weapon != null ? weapon.MagazineSize : 20;
        bool shellFed = Cs2WeaponCatalog.IsShellFed(weaponId);
        int loaded = Mathf.Min(shellFed ? capacity - magazine : capacity, reserve);
        magazine = shellFed ? magazine + loaded : loaded;
        reserve -= loaded;
        reloadUntil = 0f;
        reloadAudioSchedule = null;
    }

    private void RefillAmmo()
    {
        magazine = weapon != null ? weapon.MagazineSize : 20;
        reserve = weapon != null ? weapon.ReserveAmmo : 120;
    }

    private void OnDamaged(Cs2Damageable body, Cs2DamageResult result)
    {
        if (enableDamageTaggingApproximation && body != null && body.IsAlive &&
            (result.HealthDamage > 0 || result.ArmorDamage > 0))
            lastDamageTagTime = Time.time;
        // Damage feedback remains a cosmetic overlay; no game state is driven
        // by a flinch event from the animation graph.
        Cs2Damageable attacker = result.Attacker;
        if (attacker == null || attacker == Body || !attacker.IsAlive ||
            attacker.Team == Body.Team) return;
        // A hit reveals its source once; subsequent pursuit uses only this
        // remembered position until the attacker is seen again.
        lastKnownPosition = attacker.transform.position;
        hasMemory = true;
        memoryUntil = Time.time + MemorySeconds;
        alertUntil = Time.time + 5f;
        nextSightTime = Time.time;
        nextPathTime = Time.time;
        nextPatrolTime = Time.time + MemorySeconds;
        hasPatrolGoal = false;
    }

    private float DamageTagScale(float now)
    {
        float elapsed = now - lastDamageTagTime;
        if (elapsed >= DamageTagRecoverySeconds) return 1f;
        return Mathf.Lerp(DamageTagSpeedFraction, 1f,
            Mathf.Clamp01(elapsed / DamageTagRecoverySeconds));
    }

    private void OnDied(Cs2Damageable body, Cs2DamageResult result)
    {
        if (model != null) model.localScale = Vector3.one * 0.92f;
        lastDamageTagTime = float.NegativeInfinity;
        combatActive = false;
        reloadUntil = 0f;
        reloadAudioSchedule = null;
        footstepDistance = 0f;
        pendingFootsteps = 0;
        footstepMoving = false;
        visibleEnemy = null;
        hasPath = false;
        corners = null;
        bool finalAirborne = lanMotion ? lanAirborne :
            controller != null && !controller.isGrounded;
        if (controller != null) controller.enabled = false;
        if (bodyCollider != null) bodyCollider.enabled = false;
        if (headCollider != null) headCollider.enabled = false;
        if (model != null && worldAnimation != null)
        {
            Vector3 finalVelocity = lanMotion ? lanVelocity : botVelocity;
            RemoveLanVisualOffset();
            worldAnimation.Evaluate(finalVelocity,
                lanMotion ? lanAimYaw : transform.eulerAngles.y,
                lanMotion ? lanAimPitch : botAimPitch,
                lanMotion && lanCrouched, finalAirborne,
                worldAction, actionElapsed, 0f, actionSequence);
            ApplyLanVisualOffset();
        }
        worldAction = Cs2WorldAction.None;
        actionElapsed = 0f;
        deathAnimationTime = Time.time;
        Vector3 impulse = result.HitDirection;
        if (impulse.sqrMagnitude < 0.0001f)
        {
            // Explosions do not provide a bullet direction.
            impulse = result.Attacker != null
                ? transform.position - result.Attacker.transform.position
                : -transform.forward;
            impulse.y = 0f;
        }
        impulse = impulse.sqrMagnitude > 0.001f
            ? impulse.normalized : -transform.forward;
        if (SuppressDeathWeaponDrop)
        {
            Transform held = heldWeapon != null ? heldWeapon.transform : null;
            if (held != null)
            {
                droppedWeapon = held.gameObject;
                droppedWeapon.SetActive(false);
                heldWeapon = null;
            }
        }
        else DropHeldWeapon(impulse);
        ragdollActive = model != null &&
            Cs2BotRagdoll.Activate(model, result.Point, impulse,
                lanMotion ? lanVelocity : botVelocity);
        if (ragdollActive && droppedWeapon != null)
        {
            Collider weaponCollider = droppedWeapon.GetComponent<Collider>();
            if (weaponCollider != null)
                foreach (Collider collider in model.GetComponentsInChildren<Collider>())
                    if (collider.gameObject.name == "Ragdoll Collider")
                        Physics.IgnoreCollision(weaponCollider, collider);
        }
        if (!ragdollActive && model != null &&
            !animationClips.ContainsKey("death"))
            model.localRotation = Quaternion.Euler(0f, 0f, 75f);
    }

    private void DropHeldWeapon(Vector3 impulse)
    {
        Transform held = heldWeapon != null ? heldWeapon.transform : null;
        if (held == null) return;
        held.SetParent(transform, true);
        droppedWeapon = held.gameObject;
        heldWeapon = null;
        Bounds localBounds = new Bounds();
        bool found = false;
        foreach (Renderer renderer in held.GetComponentsInChildren<Renderer>(true))
        {
            Bounds world = renderer.bounds;
            Vector3 min = world.min;
            Vector3 max = world.max;
            for (int x = 0; x < 2; x++)
            for (int y = 0; y < 2; y++)
            for (int z = 0; z < 2; z++)
            {
                Vector3 point = held.InverseTransformPoint(new Vector3(
                    x == 0 ? min.x : max.x,
                    y == 0 ? min.y : max.y,
                    z == 0 ? min.z : max.z));
                if (!found)
                {
                    localBounds = new Bounds(point, Vector3.zero);
                    found = true;
                }
                else localBounds.Encapsulate(point);
            }
        }
        held.gameObject.layer = 2;
        BoxCollider box = held.gameObject.AddComponent<BoxCollider>();
        box.center = found ? localBounds.center : Vector3.zero;
        box.size = found ? localBounds.size : new Vector3(0.5f, 0.1f, 0.1f);
        Rigidbody body = held.gameObject.AddComponent<Rigidbody>();
        body.mass = 2.5f;
        body.drag = 0.15f;
        body.angularDrag = 0.2f;
        body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        body.interpolation = RigidbodyInterpolation.Interpolate;
        body.AddForce(impulse * 1.5f + Vector3.up * 0.7f, ForceMode.Impulse);
    }

    private void BuildModel(Cs2MatchTeam team)
    {
        releasedGrenadeId = null;
        releasedGrenadeActionSequence = 0;
        ClearLanHostVisualPosition();
        muzzle = null;
        heldWeapon = null;
        ClearElitePistols();
        leftAnkle = null;
        rightAnkle = null;
        overheadHead = null;
        worldAnimation = null;
        if (model != null)
        {
            model.gameObject.SetActive(false);
            Destroy(model.gameObject);
            model = null;
        }
        animationClips.Clear();
        string side = team == Cs2MatchTeam.Terrorists ? "Leet" : "SAS";
        string resource = "Agents/Animated/" + side + "/animated";
        GameObject prefab = Resources.Load<GameObject>(resource);
        AnimationClip[] imported = prefab != null
            ? Resources.LoadAll<AnimationClip>(resource) : null;
        if (imported != null)
        {
            foreach (AnimationClip clip in imported)
            {
                if (clip == null || clip.empty) continue;
                string name = clip.name;
                int separator = Mathf.Max(name.LastIndexOf('/'), name.LastIndexOf('\\'));
                if (separator >= 0) name = name.Substring(separator + 1);
                if (!animationClips.ContainsKey(name)) animationClips.Add(name, clip);
            }
        }
        string[] required = { "idle_pistol", "walk_n_pistol", "run_n_pistol",
            "idle_rifle", "walk_n_rifle", "run_n_rifle", "fire_pistol",
            "fire_rifle", "hit", "death" };
        bool animated = prefab != null;
        foreach (string action in required)
            if (!animationClips.ContainsKey(action)) animated = false;
        if (!animated)
        {
            Debug.LogError("CS2 animated bot agent is incomplete: " + resource, this);
            animationClips.Clear();
            resource = "Agents/" + side + "/" + side;
            prefab = Resources.Load<GameObject>(resource);
        }
        if (prefab == null)
        {
            Debug.LogError("CS2 bot agent model is missing: " + resource, this);
            return;
        }
        GameObject instance = Instantiate(prefab, transform, false);
        instance.name = "Agent model";
        model = instance.transform;
        modelTeam = team;
        model.localPosition = Vector3.zero;
        model.localRotation = Quaternion.identity;
        model.localScale = Vector3.one * 0.92f;
        leftAnkle = FindBone(model, "ankle_L");
        rightAnkle = FindBone(model, "ankle_R");
        overheadHead = FindBone(model, "head_0");
        animationPosition = transform.position;
        worldAction = Cs2WorldAction.None;
        actionElapsed = 0f;
        foreach (Collider collider in instance.GetComponentsInChildren<Collider>(true))
            collider.enabled = false;
        foreach (Renderer renderer in instance.GetComponentsInChildren<Renderer>(true))
        {
            renderer.gameObject.layer = 0;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            renderer.receiveShadows = true;
        }
        foreach (Animator animator in instance.GetComponentsInChildren<Animator>(true))
            animator.enabled = false;
        foreach (Animation animation in instance.GetComponentsInChildren<Animation>(true))
            animation.enabled = false;
        if (animationClips.Count > 0)
        {
            worldAnimation = new Cs2WorldAnimation(model, animationClips);
            worldAnimation.AnimateIdle = true;
            worldAnimation.SetWeapon(weaponId,
                weapon != null &&
                weapon.Slot == FirstPersonViewmodel.WeaponSlot.Secondary,
                weapon != null ? weapon.ReloadSeconds : 2f);
        }
        AttachHeldWeapon();
        // AttachHeldWeapon places a marker at the end of the held weapon's
        // barrel. Prefer it over an agent-rig muzzle bone, which can be at a
        // different pose from the attached weapon during fire animations.
        if (muzzle == null)
            muzzle = FindBone(model, "muzzle") ?? FindBone(model, "wpnTip");
    }

    private void AttachHeldWeapon()
    {
        if (model == null || weapon == null) return;
        Transform socket = FindBone(model, "wpn");
        string resource = "Viewmodels/" + weapon.ResourceKey + "/weapon/weapon";
        GameObject prefab = Resources.Load<GameObject>(resource);
        if (socket == null || prefab == null)
        {
            Debug.LogError("CS2 bot weapon attachment is missing: " + resource, this);
            return;
        }

        GameObject held = Instantiate(prefab, model, false);
        held.name = "Held weapon";
        Transform attachment = FindBone(held.transform, "weapon");
        if (attachment == null)
        {
            Debug.LogError("CS2 bot weapon has no attachment bone: " + resource, this);
            held.SetActive(false);
            Destroy(held);
            return;
        }
        // Align the official weapon mount with the animated world-model wpn
        // socket. Its exported origin varies by weapon, so a fixed offset
        // would misplace rifles and pistols differently.
        Vector3 rootToMount = held.transform.InverseTransformPoint(attachment.position);
        Quaternion rootToMountRotation =
            Quaternion.Inverse(held.transform.rotation) * attachment.rotation;
        held.transform.SetParent(socket, false);
        held.transform.localRotation = Quaternion.Inverse(rootToMountRotation);
        held.transform.localPosition = -(held.transform.localRotation * rootToMount);
        held.transform.localScale = Vector3.one;
        heldWeapon = held;
        foreach (Collider collider in held.GetComponentsInChildren<Collider>(true))
            collider.enabled = false;
        foreach (Renderer renderer in held.GetComponentsInChildren<Renderer>(true))
        {
            renderer.gameObject.layer = 0;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            renderer.receiveShadows = true;
        }
        foreach (Animator animator in held.GetComponentsInChildren<Animator>(true))
            animator.enabled = false;
        foreach (Animation animation in held.GetComponentsInChildren<Animation>(true))
            animation.enabled = false;
        CreateMuzzleMarker(held.transform);
        pendingEliteSplit = weaponId == "weapon_elite";
    }

    private void RemoveHeldWeaponVisual()
    {
        ClearElitePistols();
        // Destroy is deferred until the end of the frame. The host can apply
        // several weapon updates in one frame, so remove every previous model
        // from the socket immediately before attaching the next one.
        Transform socket = model != null ? FindBone(model, "wpn") : null;
        if (socket != null)
        {
            for (int i = socket.childCount - 1; i >= 0; i--)
            {
                Transform child = socket.GetChild(i);
                if (child.name != "Held weapon") continue;
                child.gameObject.SetActive(false);
                child.SetParent(null, true);
                Destroy(child.gameObject);
            }
        }
        heldWeapon = null;
    }

    private void ClearElitePistols()
    {
        pendingEliteSplit = false;
        leftPistolVisual = null;
        rightPistolVisual = null;
        leftPistolHand = null;
        rightPistolHand = null;
    }

    private void UpdateElitePistols()
    {
        if (pendingEliteSplit)
        {
            pendingEliteSplit = false;
            if (!AttachElitePistols())
                Debug.LogWarning("CS2 Dual Berettas could not follow both hands; " +
                    "using the original held model.", this);
        }
        if (leftPistolVisual == null || rightPistolVisual == null ||
            leftPistolHand == null || rightPistolHand == null) return;
        leftPistolVisual.SetPositionAndRotation(
            leftPistolHand.TransformPoint(leftPistolPositionInHand),
            leftPistolHand.rotation * leftPistolRotationInHand);
        rightPistolVisual.SetPositionAndRotation(
            rightPistolHand.TransformPoint(rightPistolPositionInHand),
            rightPistolHand.rotation * rightPistolRotationInHand);
    }

    private bool AttachElitePistols()
    {
        if (heldWeapon == null || model == null) return false;
        Transform leftHand = FindBone(model, "hand_L");
        Transform rightHand = FindBone(model, "hand_R");
        Transform leftGrip = FindBone(heldWeapon.transform, "weapon_hand_l");
        Transform rightGrip = FindBone(heldWeapon.transform, "weapon_hand_r");
        MeshFilter sourceFilter = null;
        foreach (MeshFilter filter in heldWeapon.GetComponentsInChildren<MeshFilter>(true))
            if (filter.sharedMesh != null &&
                (sourceFilter == null || filter.sharedMesh.vertexCount >
                 sourceFilter.sharedMesh.vertexCount)) sourceFilter = filter;
        if (leftHand == null || rightHand == null || leftGrip == null ||
            rightGrip == null || sourceFilter == null ||
            sourceFilter.GetComponent<MeshRenderer>() == null) return false;
        Mesh source = sourceFilter.sharedMesh;
        if (!source.isReadable || source.subMeshCount != 1 ||
            !TryGetEliteMeshes(source, out EliteMeshPair pair)) return false;
        float leftX = sourceFilter.transform.InverseTransformPoint(
            leftGrip.position).x;
        float rightX = sourceFilter.transform.InverseTransformPoint(
            rightGrip.position).x;
        if (Mathf.Abs(leftX - rightX) < 0.04f) return false;

        GameObject leftObject = Instantiate(sourceFilter.gameObject,
            heldWeapon.transform, true);
        GameObject rightObject = Instantiate(sourceFilter.gameObject,
            heldWeapon.transform, true);
        MeshFilter leftFilter = leftObject.GetComponent<MeshFilter>();
        MeshFilter rightFilter = rightObject.GetComponent<MeshFilter>();
        if (leftFilter == null || rightFilter == null)
        {
            Destroy(leftObject);
            Destroy(rightObject);
            return false;
        }
        leftObject.name = "Elite left pistol";
        rightObject.name = "Elite right pistol";
        bool leftPositive = leftX > rightX;
        leftFilter.sharedMesh = leftPositive ? pair.Positive : pair.Negative;
        rightFilter.sharedMesh = leftPositive ? pair.Negative : pair.Positive;
        Transform leftVisual = leftObject.transform;
        Transform rightVisual = rightObject.transform;
        Transform leftMarker = CreateEliteGripMarker(leftVisual, leftGrip,
            "Elite left grip");
        Transform rightMarker = CreateEliteGripMarker(rightVisual, rightGrip,
            "Elite right grip");
        AlignEliteGripToHand(leftVisual, leftMarker, leftHand);
        AlignEliteGripToHand(rightVisual, rightMarker, rightHand);
        leftPistolPositionInHand = leftHand.InverseTransformPoint(
            leftVisual.position);
        rightPistolPositionInHand = rightHand.InverseTransformPoint(
            rightVisual.position);
        leftPistolRotationInHand = Quaternion.Inverse(leftHand.rotation) *
            leftVisual.rotation;
        rightPistolRotationInHand = Quaternion.Inverse(rightHand.rotation) *
            rightVisual.rotation;
        leftPistolVisual = leftVisual;
        rightPistolVisual = rightVisual;
        leftPistolHand = leftHand;
        rightPistolHand = rightHand;
        // The pair alternates firing hands in first person. World shots use
        // the right pistol until a per-shot left/right action is replicated.
        // Anchoring here keeps muzzle effects on a visible pistol as both
        // hands move independently during fire and reload.
        muzzle = new GameObject("muzzle").transform;
        muzzle.SetParent(rightVisual, false);
        muzzle.localPosition = leftPositive ? pair.NegativeMuzzle :
            pair.PositiveMuzzle;
        sourceFilter.GetComponent<MeshRenderer>().enabled = false;
        return true;
    }

    private static Transform CreateEliteGripMarker(Transform visual,
        Transform sourceGrip, string markerName)
    {
        Transform marker = new GameObject(markerName).transform;
        marker.SetParent(visual, false);
        marker.SetPositionAndRotation(sourceGrip.position,
            sourceGrip.rotation);
        return marker;
    }

    private static void AlignEliteGripToHand(Transform visual,
        Transform grip, Transform hand)
    {
        Quaternion correction = hand.rotation * Quaternion.Inverse(grip.rotation);
        visual.rotation = correction * visual.rotation;
        visual.position += hand.position - grip.position;
    }

    private static bool TryGetEliteMeshes(Mesh source,
        out EliteMeshPair pair)
    {
        if (eliteMeshes.TryGetValue(source, out pair)) return true;
        Vector3[] vertices = source.vertices;
        int[] triangles = source.GetTriangles(0);
        if (vertices.Length == 0 || triangles.Length < 600) return false;
        float separator = (source.bounds.min.x + source.bounds.max.x) * 0.5f;
        List<int> positive = new List<int>(triangles.Length / 2);
        List<int> negative = new List<int>(triangles.Length / 2);
        for (int i = 0; i < triangles.Length; i += 3)
        {
            float x0 = vertices[triangles[i]].x;
            float x1 = vertices[triangles[i + 1]].x;
            float x2 = vertices[triangles[i + 2]].x;
            bool firstPositive = x0 > separator;
            if (firstPositive != (x1 > separator) ||
                firstPositive != (x2 > separator)) return false;
            List<int> target = firstPositive ? positive : negative;
            target.Add(triangles[i]);
            target.Add(triangles[i + 1]);
            target.Add(triangles[i + 2]);
        }
        if (positive.Count < 300 || negative.Count < 300) return false;
        pair = new EliteMeshPair
        {
            Positive = Instantiate(source),
            Negative = Instantiate(source),
            PositiveMuzzle = EliteMuzzlePosition(vertices, separator, true),
            NegativeMuzzle = EliteMuzzlePosition(vertices, separator, false)
        };
        pair.Positive.name = "Elite positive pistol";
        pair.Negative.name = "Elite negative pistol";
        pair.Positive.SetTriangles(positive, 0, true);
        pair.Negative.SetTriangles(negative, 0, true);
        eliteMeshes.Add(source, pair);
        return true;
    }

    private static Vector3 EliteMuzzlePosition(Vector3[] vertices,
        float separator, bool positive)
    {
        float front = float.NegativeInfinity;
        for (int i = 0; i < vertices.Length; i++)
            if ((vertices[i].x > separator) == positive)
                front = Mathf.Max(front, vertices[i].z);
        Vector3 total = Vector3.zero;
        int count = 0;
        for (int i = 0; i < vertices.Length; i++)
            if ((vertices[i].x > separator) == positive &&
                vertices[i].z >= front - 0.012f)
            {
                total += vertices[i];
                count++;
            }
        Vector3 tip = count > 0 ? total / count : Vector3.zero;
        tip.z = front + 0.008f;
        return tip;
    }

    private void CreateMuzzleMarker(Transform held)
    {
        Transform barrel = FindBone(held, "weapon_offset");
        if (barrel == null) return;
        float farthest = 0f;
        foreach (MeshFilter filter in held.GetComponentsInChildren<MeshFilter>(true))
            if (filter.sharedMesh != null)
                farthest = FarthestForward(barrel, filter.transform,
                    filter.sharedMesh.bounds, farthest);
        foreach (SkinnedMeshRenderer renderer in held.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            if (renderer.sharedMesh != null)
                farthest = FarthestForward(barrel, renderer.transform,
                    renderer.sharedMesh.bounds, farthest);
        if (farthest < 0.05f) return;
        muzzle = new GameObject("muzzle").transform;
        muzzle.SetParent(barrel, false);
        muzzle.localPosition = new Vector3(farthest + 0.008f, 0f, 0f);
    }

    private static float FarthestForward(Transform barrel, Transform mesh,
        Bounds bounds, float current)
    {
        Vector3 min = bounds.min;
        Vector3 max = bounds.max;
        for (int x = 0; x < 2; x++)
        for (int y = 0; y < 2; y++)
        for (int z = 0; z < 2; z++)
        {
            Vector3 point = mesh.TransformPoint(new Vector3(
                x == 0 ? min.x : max.x,
                y == 0 ? min.y : max.y,
                z == 0 ? min.z : max.z));
            current = Mathf.Max(current, barrel.InverseTransformPoint(point).x);
        }
        return current;
    }

    private static Transform FindBone(Transform root, string name)
    {
        if (root.name == name) return root;
        for (int i = 0; i < root.childCount; i++)
        {
            Transform bone = FindBone(root.GetChild(i), name);
            if (bone != null) return bone;
        }
        return null;
    }

    private Vector3 EyePoint => transform.position + Vector3.up * EyeHeight;

    private static float FlatDistance(Vector3 a, Vector3 b)
    {
        a.y = b.y = 0f;
        return Vector3.Distance(a, b);
    }

    private static bool Finite(float value)
    {
        return !float.IsNaN(value) && !float.IsInfinity(value);
    }

    private static bool Finite(Vector3 value)
    {
        return Finite(value.x) && Finite(value.y) && Finite(value.z);
    }

    private void OnDestroy()
    {
        if (Body != null)
        {
            Body.Damaged -= OnDamaged;
            Body.Died -= OnDied;
        }
    }
}
