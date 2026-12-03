using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Standalone CS2 grenade flight simulation. Public positions use Unity metres;
/// velocities and the measured constants stay in Source units until a sweep.
/// </summary>
public sealed class Cs2GrenadeProjectile : MonoBehaviour
{
    public const float MetersPerSourceUnit = 0.0254f;

    private const float TickSeconds = 1f / 64f;
    private const float SubstepSeconds = 1f / 128f;
    private const float GravityPerSubstep = 320f * SubstepSeconds;
    private const float HullRadiusMeters = 2f * MetersPerSourceUnit;
    private const float ContactShortMeters = (1f / 32f) * MetersPerSourceUnit;
    private const float BounceScale = 0.45f;
    private const float GroundRestSpeed = 20f;
    private const float MolotovGroundNormalY = 0.8660254f; // cos(30 degrees)
    private const float MolotovAirFuseSeconds = 2f;
    private const float MaxFlightSeconds = 20f;
    private const float FireCellSpacingMeters = 48f * MetersPerSourceUnit;
    private const float FirePeakSpreadSeconds = 1.83f;
    private const float FireSurfaceHeightToleranceMeters = 1.25f;
    private const float ApproximateSmokeCoverageRadiusMeters = 128f * MetersPerSourceUnit;
    private const float ApproximateSmokeCoverageHeightMeters = 96f * MetersPerSourceUnit;
    private const int MaxSmokeDisturbances = 16;
    private const float SmokeVisualBoundsRadiusMeters = 3.75f;
    private const int SmokePuffCount = 56;
    private const int SmokeCorePuffCount = 22;
    private const int SmokeShellPuffCount = 26;

    // The source does not pin smoke's rest-to-volume delay or the other grenade
    // fuse times. These values only keep this standalone viewer's effects usable.
    private const float ApproximateSmokeDelaySeconds = 0.2f;
    private const float ApproximateOtherFuseSeconds = 1.5f;
    private const float ApproximateDecoyFuseSeconds = 2f;

    private enum GrenadeKind { Smoke, He, Flash, Decoy, Molotov, Incendiary, Other }
    private enum ProjectilePhase { Flying, Resting, Effect }

    private static Material opaqueMaterial;
    private static Material transparentMaterial;
    private static Texture2D[] smokeFrames;
    private static Texture2D[] smokeWispFrames;
    private static Texture2D smokeBodyTexture;
    private static readonly MaterialPropertyBlock ColorBlock = new MaterialPropertyBlock();
    private static readonly List<Cs2GrenadeProjectile> ActiveSmokes = new List<Cs2GrenadeProjectile>();
    private static readonly int SmokeShotCountId = Shader.PropertyToID("_SmokeShotCount");
    private static readonly int SmokeShotStartId = Shader.PropertyToID("_SmokeShotStart");
    private static readonly int SmokeShotEndId = Shader.PropertyToID("_SmokeShotEnd");
    // The 48u spacing, approximate 117-144u footprint, and <=16 cells are
    // measured. This particular placement is a deterministic visual stand-in
    // for the game's unported position-hashed fire spread.
    private static readonly Vector2Int[] FireCellOffsets =
    {
        new Vector2Int(0, 0),
        new Vector2Int(1, 0), new Vector2Int(-1, 0),
        new Vector2Int(0, 1), new Vector2Int(0, -1),
        new Vector2Int(1, 1), new Vector2Int(-1, 1),
        new Vector2Int(1, -1), new Vector2Int(-1, -1),
        new Vector2Int(2, 0), new Vector2Int(-2, 0),
        new Vector2Int(0, 2), new Vector2Int(0, -2),
        new Vector2Int(-2, 2),
        new Vector2Int(2, -2)
    };

    private GrenadeKind kind;
    private string weaponId;
    private ProjectilePhase phase;
    private Transform thrower;
    private bool appliesGameplay;
    private Vector3 velocityUnitsPerSecond;
    private GameObject body;
    private Transform[] effectParts;
    private Renderer[] effectRenderers;
    private Vector3[] fireCellPositions;
    private bool[] fireCellSupported;
    private float accumulatedSeconds;
    private float flightSeconds;
    private float restSeconds;
    private float effectSeconds;
    private float effectDuration;
    private float nextBounceSoundTime;
    private float nextDecoyPulseTime;
    private readonly List<SmokeDisturbance> smokeDisturbances =
        new List<SmokeDisturbance>(MaxSmokeDisturbances);
    private readonly Vector4[] smokeShotStarts = new Vector4[MaxSmokeDisturbances];
    private readonly Vector4[] smokeShotEnds = new Vector4[MaxSmokeDisturbances];
    private int smokeShotCount;
    private SmokePuff[] smokePuffs;

    private struct SmokePuff
    {
        public Vector3 Position;
        public Vector2 Size;
        public float Phase;
        public float Rotation;
        public float Opacity;
        public float Delay;
        public float FadeStart;
        public int FrameOffset;
        public bool Wisp;
    }

    private struct SmokeDisturbance
    {
        public Vector3 Start;
        public Vector3 End;
        public float BornAt;
    }

    /// <summary>Radius of the cosmetic corridor removed from smoke, in metres.</summary>
    public static float SmokeDisturbanceRadiusMeters { get; set; } = 0.34f;

    /// <summary>Seconds before a bullet's smoke corridor has fully refilled.</summary>
    public static float SmokeDisturbanceRecoverySeconds { get; set; } = 0.8f;

    /// <summary>
    /// Spawn a grenade at a world position in metres with a launch velocity in
    /// Source units per second. The thrower is ignored by projectile sweeps.
    /// </summary>
    public static void Spawn(string weaponId, Vector3 positionMeters,
        Vector3 velocityUnitsPerSecond, Transform thrower)
    {
        SpawnInternal(weaponId, positionMeters, velocityUnitsPerSecond,
            thrower, true);
    }

    /// <summary>
    /// Replay a throw accepted by the LAN host. The local simulation presents
    /// its flight and effects, while the host alone resolves damage and shots.
    /// </summary>
    public static void SpawnLanReplica(string weaponId, Vector3 positionMeters,
        Vector3 velocityUnitsPerSecond, Transform thrower = null)
    {
        SpawnInternal(weaponId, positionMeters, velocityUnitsPerSecond,
            thrower, false);
    }

    private static void SpawnInternal(string weaponId, Vector3 positionMeters,
        Vector3 velocityUnitsPerSecond, Transform thrower, bool authoritative)
    {
        GameObject projectile = new GameObject("CS2 " + (weaponId ?? "grenade") + " projectile");
        projectile.transform.position = positionMeters;
        Cs2GrenadeProjectile simulation = projectile.AddComponent<Cs2GrenadeProjectile>();
        simulation.Initialize(weaponId, velocityUnitsPerSecond, thrower,
            authoritative);
    }

    /// <summary>Remove in-flight grenades and lingering effects at a round reset.</summary>
    public static void ClearAll()
    {
        Cs2GrenadeProjectile[] projectiles =
            FindObjectsOfType<Cs2GrenadeProjectile>();
        for (int i = 0; i < projectiles.Length; i++)
        {
            Cs2GrenadeProjectile projectile = projectiles[i];
            if (projectile == null) continue;
            projectile.gameObject.SetActive(false);
            Destroy(projectile.gameObject);
        }
        ActiveSmokes.Clear();
    }

    /// <summary>
    /// Temporarily parts visible smoke along a resolved bullet segment. This is
    /// cosmetic: smoke never changes a raycast, damage, or bullet penetration.
    /// </summary>
    public static void DisturbSmoke(Vector3 start, Vector3 end)
    {
        if (!Application.isPlaying || (end - start).sqrMagnitude < 0.0001f) return;

        for (int i = ActiveSmokes.Count - 1; i >= 0; i--)
        {
            Cs2GrenadeProjectile smoke = ActiveSmokes[i];
            if (smoke == null)
            {
                ActiveSmokes.RemoveAt(i);
                continue;
            }
            if (smoke.phase != ProjectilePhase.Effect ||
                smoke.effectSeconds >= smoke.effectDuration ||
                !smoke.IsNearSmokeVolume(start, end)) continue;
            smoke.AddSmokeDisturbance(start, end);
        }
    }

    /// <summary>
    /// Reports whether a shot crosses the active smoke volume used by this
    /// viewer. The volume and growth are existing approximations, so callers
    /// must not use this for damage or claim an exact CS2 visibility test.
    /// </summary>
    public static bool CrossesActiveSmoke(Vector3 start, Vector3 end)
    {
        Vector3 segment = end - start;
        float lengthSquared = segment.sqrMagnitude;
        if (lengthSquared < 0.0001f) return false;
        for (int i = ActiveSmokes.Count - 1; i >= 0; i--)
        {
            Cs2GrenadeProjectile smoke = ActiveSmokes[i];
            if (smoke == null)
            {
                ActiveSmokes.RemoveAt(i);
                continue;
            }
            if (!smoke.appliesGameplay || smoke.phase != ProjectilePhase.Effect ||
                smoke.effectSeconds >= smoke.effectDuration) continue;
            Vector3 centre = smoke.transform.position + Vector3.up;
            float t = Mathf.Clamp01(Vector3.Dot(centre - start, segment) /
                lengthSquared);
            Vector3 nearest = start + segment * t;
            Vector3 delta = nearest - centre;
            float growth = Mathf.SmoothStep(0f, 1f,
                smoke.effectSeconds / 1.2f);
            float radius = ApproximateSmokeCoverageRadiusMeters * growth;
            if (Mathf.Abs(delta.y) <= ApproximateSmokeCoverageHeightMeters &&
                delta.x * delta.x + delta.z * delta.z <= radius * radius)
                return true;
        }
        return false;
    }

    private bool IsNearSmokeVolume(Vector3 start, Vector3 end)
    {
        // Broad phase only. The shader computes the narrow, exact distance
        // from each smoke fragment to this finite shot segment.
        Vector3 centre = transform.position + Vector3.up;
        Vector3 segment = end - start;
        float t = Mathf.Clamp01(Vector3.Dot(centre - start, segment) /
            segment.sqrMagnitude);
        return (start + segment * t - centre).sqrMagnitude <=
            SmokeVisualBoundsRadiusMeters * SmokeVisualBoundsRadiusMeters;
    }

    private void AddSmokeDisturbance(Vector3 start, Vector3 end)
    {
        if (smokeDisturbances.Count == MaxSmokeDisturbances)
            smokeDisturbances.RemoveAt(0);
        smokeDisturbances.Add(new SmokeDisturbance
        {
            Start = start,
            End = end,
            BornAt = effectSeconds
        });
    }

    private void Initialize(string weaponId, Vector3 launchVelocity,
        Transform source, bool authoritative)
    {
        this.weaponId = weaponId;
        kind = Classify(weaponId);
        phase = ProjectilePhase.Flying;
        velocityUnitsPerSecond = launchVelocity;
        thrower = source;
        appliesGameplay = authoritative;

        body = Cs2GrenadeWorldModel.Create(weaponId, transform);
        if (body == null)
        {
            body = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            body.name = "Grenade body fallback";
            body.transform.SetParent(transform, false);
            body.transform.localScale = Vector3.one * (4f * MetersPerSourceUnit);
            Collider bodyCollider = body.GetComponent<Collider>();
            if (bodyCollider != null) bodyCollider.enabled = false;
            Renderer bodyRenderer = body.GetComponent<Renderer>();
            bodyRenderer.sharedMaterial = GetOpaqueMaterial();
            bodyRenderer.shadowCastingMode =
                UnityEngine.Rendering.ShadowCastingMode.On;
            bodyRenderer.receiveShadows = true;
            SetRendererColor(bodyRenderer, BodyColor(kind));
        }
    }

    private void Update()
    {
        if (phase == ProjectilePhase.Effect)
        {
            effectSeconds += Time.deltaTime;
            if (kind == GrenadeKind.Decoy && effectSeconds >= nextDecoyPulseTime)
            {
                Cs2GameplayAudio.Instance?.PlayDecoyPulse(transform.position);
                Cs2GrenadeUtilityEffects.DecoyPulseAt(transform.position,
                    thrower, appliesGameplay);
                GetComponent<Cs2GrenadeUtilityVfx>()?.Pulse();
                nextDecoyPulseTime = effectSeconds + 0.55f;
            }
            UpdateEffect();
            if ((kind == GrenadeKind.Molotov || kind == GrenadeKind.Incendiary) &&
                IsExtinguishedBySmoke())
            {
                Cs2GrenadeBlastEffects blast =
                    GetComponent<Cs2GrenadeBlastEffects>();
                if (blast != null) blast.enabled = false;
                Destroy(gameObject);
                return;
            }
            if (effectSeconds >= effectDuration) Destroy(gameObject);
            return;
        }

        accumulatedSeconds += Time.deltaTime;
        while (accumulatedSeconds >= TickSeconds && phase != ProjectilePhase.Effect)
        {
            accumulatedSeconds -= TickSeconds;
            SimulateTick();
        }
    }

    private void SimulateTick()
    {
        flightSeconds += TickSeconds;

        if (phase == ProjectilePhase.Flying)
        {
            // The current build uses two 1/128 s substeps per 64 Hz tick. It
            // lowers vertical velocity by 2.5 u/s in each one and advances Z
            // using the average of pre- and post-gravity velocity. No air drag.
            for (int substep = 0; substep < 2 && phase == ProjectilePhase.Flying; substep++)
                AdvanceSubstep();
        }
        else if (phase == ProjectilePhase.Resting)
        {
            restSeconds += TickSeconds;
            if (restSeconds >= ApproximateSmokeDelaySeconds)
                Detonate();
        }

        if (phase != ProjectilePhase.Flying) return;

        if ((kind == GrenadeKind.Molotov || kind == GrenadeKind.Incendiary) &&
            flightSeconds >= MolotovAirFuseSeconds)
        {
            Detonate();
        }
        else if (kind == GrenadeKind.Decoy && flightSeconds >= ApproximateDecoyFuseSeconds)
        {
            Detonate();
        }
        else if (kind != GrenadeKind.Smoke && kind != GrenadeKind.Molotov &&
                 kind != GrenadeKind.Incendiary && flightSeconds >= ApproximateOtherFuseSeconds)
        {
            Detonate();
        }
        else if (flightSeconds >= MaxFlightSeconds)
        {
            Destroy(gameObject);
        }
    }

    private void AdvanceSubstep()
    {
        float verticalBeforeGravity = velocityUnitsPerSecond.y;
        velocityUnitsPerSecond.y -= GravityPerSubstep;
        Vector3 displacementUnits = new Vector3(
            velocityUnitsPerSecond.x * SubstepSeconds,
            (verticalBeforeGravity + velocityUnitsPerSecond.y) * 0.5f * SubstepSeconds,
            velocityUnitsPerSecond.z * SubstepSeconds);
        Vector3 displacementMeters = displacementUnits * MetersPerSourceUnit;

        // Continue through the unused part of a substep after a bounce. The
        // native engine has additional contact branches; the 2u hull, 1/32u
        // contact shortfall and velocity response below are the measured core.
        for (int contact = 0; contact < 3 && phase == ProjectilePhase.Flying; contact++)
        {
            float distance = displacementMeters.magnitude;
            if (distance <= 0f) return;

            Vector3 direction = displacementMeters / distance;
            RaycastHit hit;
            if (!FindCollision(direction, distance, out hit))
            {
                transform.position += displacementMeters;
                return;
            }

            float travelled = Mathf.Max(0f, hit.distance - ContactShortMeters);
            transform.position += direction * travelled;
            if (hit.distance <= ContactShortMeters)
                transform.position += hit.normal * ContactShortMeters;

            if ((kind == GrenadeKind.Molotov || kind == GrenadeKind.Incendiary) &&
                hit.normal.y >= MolotovGroundNormalY)
            {
                Detonate();
                return;
            }

            if (Time.time >= nextBounceSoundTime)
            {
                Cs2GameplayAudio.Instance?.PlayGrenadeBounce(weaponId,
                    hit.point, velocityUnitsPerSecond.magnitude);
                nextBounceSoundTime = Time.time + 0.09f;
            }

            float dot = Vector3.Dot(velocityUnitsPerSecond, hit.normal);
            // The +1/32 backoff is the native clip's small normal component.
            velocityUnitsPerSecond = (velocityUnitsPerSecond -
                hit.normal * (2f * dot + 1f / 32f)) * BounceScale;

            if (kind == GrenadeKind.Smoke && hit.normal.y > 0.1f &&
                velocityUnitsPerSecond.magnitude < GroundRestSpeed)
            {
                velocityUnitsPerSecond = Vector3.zero;
                phase = ProjectilePhase.Resting;
                if (body != null)
                {
                    Cs2GrenadeWorldModel worldModel =
                        body.GetComponent<Cs2GrenadeWorldModel>();
                    if (worldModel != null) worldModel.enabled = false;
                }
                return;
            }

            float remainingFraction = 1f - Mathf.Clamp01(hit.distance / distance);
            displacementMeters = velocityUnitsPerSecond *
                (SubstepSeconds * remainingFraction * MetersPerSourceUnit);
        }
    }

    private bool FindCollision(Vector3 direction, float distance, out RaycastHit nearest)
    {
        RaycastHit[] hits = Physics.SphereCastAll(transform.position, HullRadiusMeters,
            direction, distance, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        nearest = default(RaycastHit);
        float nearestDistance = float.PositiveInfinity;
        bool found = false;
        for (int i = 0; i < hits.Length; i++)
        {
            Collider hitCollider = hits[i].collider;
            if (hitCollider == null ||
                (thrower != null && hitCollider.transform.IsChildOf(thrower))) continue;
            if (hits[i].distance >= nearestDistance) continue;
            nearest = hits[i];
            nearestDistance = hits[i].distance;
            found = true;
        }
        return found;
    }

    private void Detonate()
    {
        if (phase == ProjectilePhase.Effect) return;
        phase = ProjectilePhase.Effect;
        velocityUnitsPerSecond = Vector3.zero;
        accumulatedSeconds = 0f;
        Cs2GameplayAudio.Instance?.PlayGrenadeExplode(weaponId, transform.position);
        if (kind == GrenadeKind.Decoy)
        {
            Cs2GameplayAudio.Instance?.PlayDecoyPulse(transform.position);
            Cs2GrenadeUtilityEffects.DecoyPulseAt(transform.position,
                thrower, appliesGameplay);
            nextDecoyPulseTime = 0.55f;
        }
        if (body != null)
        {
            if (kind == GrenadeKind.Decoy)
            {
                Cs2GrenadeWorldModel worldModel =
                    body.GetComponent<Cs2GrenadeWorldModel>();
                if (worldModel != null) worldModel.enabled = false;
            }
            else body.SetActive(false);
        }
        if (kind == GrenadeKind.He && appliesGameplay)
            Cs2LocalMatch.NotifyExplosion(transform.position, thrower,
                "weapon_hegrenade", 98, 350f * MetersPerSourceUnit);

        // The documented smoke grid and inferno footprint require server
        // occupancy and fire-cell data. These are local visual approximations.
        if (kind == GrenadeKind.Smoke)
        {
            effectDuration = 18f; // visual stand-in; detonation timing unmeasured
            CreateEffectParts(SmokePuffCount);
            InitializeSmokePuffs();
            ActiveSmokes.Add(this);
        }
        else if (kind == GrenadeKind.Molotov || kind == GrenadeKind.Incendiary)
        {
            effectDuration = 6.5f; // measured burnout range is about 6-7 s
            ResolveFireCellPositions();
            float[] ignitionTimes = new float[FireCellOffsets.Length];
            for (int i = 0; i < ignitionTimes.Length; i++)
                ignitionTimes[i] = FireIgnitionTime(i);
            Cs2GrenadeBlastEffects.SpawnFire(gameObject, fireCellPositions,
                fireCellSupported, ignitionTimes, effectDuration, thrower,
                weaponId, appliesGameplay);
        }
        else if (kind == GrenadeKind.He)
        {
            effectDuration = 0.9f;
            Cs2GrenadeBlastEffects.SpawnExplosion(gameObject);
        }
        else if (kind == GrenadeKind.Decoy)
        {
            effectDuration = 15f; // local approximation of a sustained fake-shot effect
            Cs2GrenadeUtilityVfx.SpawnDecoy(gameObject);
        }
        else if (kind == GrenadeKind.Flash)
        {
            effectDuration = 0.35f;
            Cs2GrenadeUtilityVfx.SpawnFlash(gameObject);
            Cs2GrenadeUtilityEffects.FlashAt(transform.position,
                appliesGameplay);
        }
        else
        {
            effectDuration = 0.3f;
            CreateEffectParts(1);
        }
        UpdateEffect();
    }

    private void CreateEffectParts(int count)
    {
        effectParts = new Transform[count];
        effectRenderers = new Renderer[count];
        for (int i = 0; i < count; i++)
        {
            GameObject part = GameObject.CreatePrimitive(PrimitiveType.Quad);
            part.name = "Grenade effect " + i;
            part.transform.SetParent(transform, false);
            Collider partCollider = part.GetComponent<Collider>();
            if (partCollider != null) partCollider.enabled = false;
            Renderer renderer = part.GetComponent<Renderer>();
            renderer.sharedMaterial = GetTransparentMaterial();
            renderer.shadowCastingMode =
                UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            effectParts[i] = part.transform;
            effectRenderers[i] = renderer;
        }
    }

    private void UpdateEffect()
    {
        if (effectParts == null) return;
        float age = effectSeconds;
        if (kind == GrenadeKind.Smoke)
        {
            PrepareSmokeDisturbances();
            Camera camera = Camera.main;
            Vector3 cameraDirection = camera != null
                ? camera.transform.position - transform.position
                : Vector3.forward;
            cameraDirection.y = 0f;
            cameraDirection.Normalize();
            for (int i = 0; i < effectParts.Length; i++)
            {
                SmokePuff puff = smokePuffs[i];
                bool core = i < SmokeCorePuffCount;
                bool ground = i >= SmokeCorePuffCount + SmokeShellPuffCount;
                // Smoke blossoms quickly at the canister, then the outer
                // puffs finish filling the gameplay volume over the next beat.
                float growth = Mathf.Sqrt(Mathf.Clamp01(
                    (age - puff.Delay) / (ground ? 0.72f : 0.98f)));
                float motion = age * 0.26f + puff.Phase;
                float breathing = 1f + 0.025f * Mathf.Sin(age * 0.7f + puff.Phase);
                Vector3 position = puff.Position;
                position.x = position.x * growth * breathing +
                    Mathf.Sin(motion) * 0.075f * growth;
                position.z = position.z * growth * breathing +
                    Mathf.Cos(motion * 0.83f) * 0.075f * growth;
                position.y = ground ? 0.025f :
                    Mathf.Lerp(0.16f, position.y, growth) +
                    Mathf.Sin(motion * 1.15f) * 0.055f * growth;
                effectParts[i].localPosition = position;
                effectParts[i].localScale = new Vector3(
                    Mathf.Lerp(0.06f, puff.Size.x * breathing, growth),
                    Mathf.Lerp(0.06f, puff.Size.y * breathing, growth), 1f);
                if (ground)
                    effectParts[i].rotation = Quaternion.Euler(90f, 0f,
                        puff.Rotation + Mathf.Sin(motion) * 3f);
                else
                {
                    FaceSmokeCamera(effectParts[i], camera);
                    effectParts[i].Rotate(0f, 0f, puff.Rotation +
                        Mathf.Sin(motion) * 5f, Space.Self);
                }
                float frameTime = age * (puff.Wisp ? 1.1f : 1.45f) +
                    puff.FrameOffset;
                int frameCount = puff.Wisp ? 4 : 5;
                int frame = Mathf.FloorToInt(frameTime) % frameCount;
                float frameBlend = frameTime - Mathf.Floor(frameTime);
                float fade = Mathf.SmoothStep(0f, 1f,
                    Mathf.Clamp01((effectDuration - age) / puff.FadeStart));
                float cameraDepth = Vector3.Dot(
                    new Vector3(puff.Position.x, 0f, puff.Position.z),
                    cameraDirection) / 3f;
                float heightLight = Mathf.Clamp01(puff.Position.y / 2.7f);
                float shade = ground ? 0.34f :
                    Mathf.Lerp(0.46f, 0.63f, heightLight) +
                    (core ? -0.035f : 0.025f) -
                    0.065f * Mathf.Clamp01(cameraDepth) +
                    0.025f * Mathf.Sin(puff.Phase * 2.7f);
                SetSmokeRendererColor(effectRenderers[i],
                    new Color(shade, shade + 0.014f, shade + 0.03f,
                        puff.Opacity * growth * fade),
                    SmokeFrame(frame, puff.Wisp),
                    SmokeFrame((frame + 1) % frameCount, puff.Wisp),
                    frameBlend, ground);
            }
        }
        else
        {
            float progress = Mathf.Clamp01(age / effectDuration);
            effectParts[0].localScale = Vector3.one *
                Mathf.Lerp(0.10f, 1.2f, progress);
            FaceCamera(effectParts[0]);
            SetRendererColor(effectRenderers[0],
                new Color(1f, 0.55f, 0.05f, 1f - progress), 1f);
        }
    }

    private void PrepareSmokeDisturbances()
    {
        float recoverySeconds = Mathf.Max(0.05f, SmokeDisturbanceRecoverySeconds);
        float radius = Mathf.Max(0.01f, SmokeDisturbanceRadiusMeters);
        for (int i = smokeDisturbances.Count - 1; i >= 0; i--)
        {
            if (effectSeconds - smokeDisturbances[i].BornAt >= recoverySeconds)
                smokeDisturbances.RemoveAt(i);
        }

        smokeShotCount = smokeDisturbances.Count;
        for (int i = 0; i < smokeShotCount; i++)
        {
            SmokeDisturbance shot = smokeDisturbances[i];
            float progress = Mathf.Clamp01((effectSeconds - shot.BornAt) /
                recoverySeconds);
            float recovery = progress * progress * (3f - 2f * progress);
            smokeShotStarts[i] = new Vector4(shot.Start.x, shot.Start.y,
                shot.Start.z, 1f - recovery);
            smokeShotEnds[i] = new Vector4(shot.End.x, shot.End.y,
                shot.End.z, radius);
        }
    }

    private void InitializeSmokePuffs()
    {
        smokePuffs = new SmokePuff[SmokePuffCount];
        for (int i = 0; i < smokePuffs.Length; i++)
        {
            bool core = i < SmokeCorePuffCount;
            bool skirt = i >= SmokeCorePuffCount + SmokeShellPuffCount;
            float randomRadius = SmokeHash(i * 13 + 2);
            float angle = i * 2.3999632f + SmokeHash(i * 13 + 3) * 0.45f;
            float radius = core
                ? Mathf.Sqrt(randomRadius) * 1.45f
                : skirt
                    ? i == SmokeCorePuffCount + SmokeShellPuffCount
                        ? 0f : Mathf.Sqrt(randomRadius) * 2.2f
                    : 1.1f + randomRadius * 1.55f;
            float height = skirt
                ? 0.025f
                : core
                    ? 0.65f + SmokeHash(i * 13 + 4) * 1.72f
                    : 0.48f + SmokeHash(i * 13 + 4) *
                        (1.65f - radius * 0.22f);
            float size = skirt
                ? 2.45f + SmokeHash(i * 13 + 5) * 0.75f
                : core
                    ? 2.15f + SmokeHash(i * 13 + 5) * 0.95f
                    : 1.7f + SmokeHash(i * 13 + 5) * 0.8f;
            smokePuffs[i] = new SmokePuff
            {
                Position = new Vector3(Mathf.Cos(angle) * radius, height,
                    Mathf.Sin(angle) * radius),
                Size = new Vector2(size *
                    (0.86f + SmokeHash(i * 13 + 6) * 0.28f),
                    skirt ? size * (0.80f + SmokeHash(i * 13 + 7) * 0.20f)
                        : size * (0.86f + SmokeHash(i * 13 + 7) * 0.25f)),
                Phase = SmokeHash(i * 13 + 8) * Mathf.PI * 2f,
                Rotation = SmokeHash(i * 13 + 9) * 360f,
                Opacity = skirt ? 0.21f : core ? 0.60f : 0.50f,
                Delay = skirt ? 0.05f : core ? SmokeHash(i * 13 + 10) * 0.19f
                    : 0.10f + SmokeHash(i * 13 + 10) * 0.18f,
                FadeStart = 2.25f + 0.45f * SmokeHash(i * 13 + 12),
                FrameOffset = Mathf.FloorToInt(SmokeHash(i * 13 + 11) * 4f),
                Wisp = !core && i % 3 == 0
            };
        }
    }

    private static float SmokeHash(int seed)
    {
        float value = Mathf.Sin(seed * 12.9898f) * 43758.5453f;
        return value - Mathf.Floor(value);
    }

    private static Texture2D SmokeFrame(int index, bool wisp)
    {
        Texture2D[] frames = wisp ? smokeWispFrames : smokeFrames;
        if (frames == null)
        {
            frames = new Texture2D[wisp ? 4 : 5];
            string path = wisp
                ? "HitFeedback/materials/particle/smoke_wisp_breakup_01/smoke_wisp_breakup_01_seq"
                : "HitFeedback/materials/particle/smoke/static/static_smoke_seq";
            for (int i = 0; i < frames.Length; i++)
                frames[i] = Resources.Load<Texture2D>(path + i);
            if (wisp) smokeWispFrames = frames;
            else smokeFrames = frames;
        }
        return frames[Mathf.Clamp(index, 0, frames.Length - 1)];
    }

    private void SetSmokeRendererColor(Renderer renderer, Color color,
        Texture2D frame, Texture2D nextFrame, float frameBlend, bool ground)
    {
        if (renderer == null) return;
        if (smokeBodyTexture == null)
            smokeBodyTexture = Resources.Load<Texture2D>("ShotEffects/Muzzle/smoke");
        ColorBlock.Clear();
        ColorBlock.SetColor("_Color", color);
        ColorBlock.SetFloat("_Shape", ground ? 4f : 3f);
        if (frame != null) ColorBlock.SetTexture("_SmokeTex", frame);
        if (nextFrame != null) ColorBlock.SetTexture("_SmokeTexNext", nextFrame);
        if (smokeBodyTexture != null)
            ColorBlock.SetTexture("_SmokeBodyTex", smokeBodyTexture);
        ColorBlock.SetFloat("_SmokeBlend", frameBlend);
        ColorBlock.SetFloat(SmokeShotCountId, smokeShotCount);
        if (smokeShotCount > 0)
        {
            ColorBlock.SetVectorArray(SmokeShotStartId, smokeShotStarts);
            ColorBlock.SetVectorArray(SmokeShotEndId, smokeShotEnds);
        }
        renderer.SetPropertyBlock(ColorBlock);
    }

    private void ResolveFireCellPositions()
    {
        fireCellPositions = new Vector3[FireCellOffsets.Length];
        fireCellSupported = new bool[FireCellOffsets.Length];

        Vector3 baseFloor;
        if (!TryFindFireFloor(transform.position + Vector3.up * 0.5f,
            40f, out baseFloor)) return;

        transform.position = baseFloor + Vector3.up * 0.05f;
        for (int i = 0; i < FireCellOffsets.Length; i++)
        {
            Vector2Int cell = FireCellOffsets[i];
            Vector3 probe = baseFloor + new Vector3(
                cell.x * FireCellSpacingMeters, 1.5f,
                cell.y * FireCellSpacingMeters);
            Vector3 cellFloor;
            if (!TryFindFireFloor(probe, 3f, out cellFloor) ||
                Mathf.Abs(cellFloor.y - baseFloor.y) > FireSurfaceHeightToleranceMeters ||
                !IsFirePathClear(baseFloor, cellFloor))
                continue;
            fireCellPositions[i] = cellFloor;
            fireCellSupported[i] = true;
        }
    }

    private bool TryFindFireFloor(Vector3 origin, float distance, out Vector3 floor)
    {
        RaycastHit[] hits = Physics.RaycastAll(origin, Vector3.down, distance,
            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        floor = Vector3.zero;
        float nearestDistance = float.PositiveInfinity;
        bool found = false;
        for (int i = 0; i < hits.Length; i++)
        {
            RaycastHit hit = hits[i];
            if (hit.collider == null ||
                hit.collider.GetComponentInParent<Cs2Damageable>() != null ||
                hit.normal.y < MolotovGroundNormalY ||
                (thrower != null && hit.collider.transform.IsChildOf(thrower)) ||
                hit.distance >= nearestDistance) continue;
            floor = hit.point;
            nearestDistance = hit.distance;
            found = true;
        }
        return found;
    }

    private bool IsFirePathClear(Vector3 from, Vector3 to)
    {
        Vector3 start = from + Vector3.up * 0.4f;
        Vector3 end = to + Vector3.up * 0.4f;
        Vector3 delta = end - start;
        float distance = delta.magnitude;
        if (distance < 0.05f) return true;
        RaycastHit[] hits = Physics.RaycastAll(start, delta / distance,
            distance - 0.05f, Physics.DefaultRaycastLayers,
            QueryTriggerInteraction.Ignore);
        for (int i = 0; i < hits.Length; i++)
        {
            Collider hitCollider = hits[i].collider;
            if (hitCollider != null &&
                hitCollider.GetComponentInParent<Cs2Damageable>() == null &&
                (thrower == null || !hitCollider.transform.IsChildOf(thrower)))
                return false;
        }
        return true;
    }

    private static void FaceCamera(Transform part, bool yawOnly = false)
    {
        Camera camera = Camera.main;
        if (camera == null) return;
        Vector3 towards = camera.transform.position - part.position;
        if (yawOnly) towards.y = 0f;
        if (towards.sqrMagnitude < 0.0001f) return;
        Vector3 up = !yawOnly &&
            Mathf.Abs(Vector3.Dot(towards.normalized, Vector3.up)) > 0.98f ?
            camera.transform.up : Vector3.up;
        part.rotation = Quaternion.LookRotation(towards, up);
    }

    private static void FaceSmokeCamera(Transform part, Camera camera)
    {
        if (camera == null) return;
        Vector3 towards = camera.transform.position - part.position;
        if (towards.sqrMagnitude < 0.0001f) return;
        Vector3 up = Mathf.Abs(Vector3.Dot(towards.normalized,
            Vector3.up)) > 0.98f ? camera.transform.up : Vector3.up;
        part.rotation = Quaternion.LookRotation(towards, up);
    }

    private static float FireIgnitionTime(int cellIndex)
    {
        // Furthest cells are 48*sqrt(8) = 135.76u from the centre, within the
        // measured 117-144u footprint. The last cells ignite at ~1.83s.
        return FireCellOffsets[cellIndex].magnitude / Mathf.Sqrt(8f) * FirePeakSpreadSeconds;
    }

    internal bool IsExtinguishedBySmoke()
    {
        // Exact rule: more than one third of fire areas are smoke-covered.
        // Coverage geometry is not published. Approximation: a growing 128u
        // horizontal smoke radius, with a 96u vertical centre tolerance.
        int burningCount = 0;
        int coveredCount = 0;
        for (int i = 0; i < FireCellOffsets.Length; i++)
        {
            if (effectSeconds < FireIgnitionTime(i) ||
                fireCellSupported == null || !fireCellSupported[i]) continue;
            burningCount++;
            Vector3 cellPosition = fireCellPositions[i];
            for (int smokeIndex = 0; smokeIndex < ActiveSmokes.Count; smokeIndex++)
            {
                Cs2GrenadeProjectile smoke = ActiveSmokes[smokeIndex];
                if (smoke == null || smoke.phase != ProjectilePhase.Effect) continue;
                float smokeGrowth = Mathf.SmoothStep(0f, 1f, smoke.effectSeconds / 1.2f);
                float coverageRadius = ApproximateSmokeCoverageRadiusMeters * smokeGrowth;
                Vector3 delta = cellPosition - smoke.transform.position;
                if (Mathf.Abs(delta.y) > ApproximateSmokeCoverageHeightMeters) continue;
                if (delta.x * delta.x + delta.z * delta.z > coverageRadius * coverageRadius) continue;
                coveredCount++;
                break;
            }
        }
        return burningCount > 0 && coveredCount * 3 > burningCount;
    }

    private void OnDestroy()
    {
        if (kind == GrenadeKind.Smoke) ActiveSmokes.Remove(this);
    }

    private static GrenadeKind Classify(string weaponId)
    {
        string id = (weaponId ?? string.Empty).ToLowerInvariant();
        if (id.Contains("smoke")) return GrenadeKind.Smoke;
        if (id.Contains("molotov")) return GrenadeKind.Molotov;
        if (id.Contains("incendiary") || id.Contains("incgrenade")) return GrenadeKind.Incendiary;
        if (id.Contains("flash")) return GrenadeKind.Flash;
        if (id.Contains("decoy")) return GrenadeKind.Decoy;
        if (id.Contains("hegrenade") || id.Contains("frag")) return GrenadeKind.He;
        return GrenadeKind.Other;
    }

    private static Color BodyColor(GrenadeKind grenadeKind)
    {
        switch (grenadeKind)
        {
            case GrenadeKind.Smoke: return new Color(0.72f, 0.75f, 0.73f);
            case GrenadeKind.He: return new Color(0.25f, 0.40f, 0.18f);
            case GrenadeKind.Flash: return new Color(0.90f, 0.88f, 0.73f);
            case GrenadeKind.Decoy: return new Color(0.30f, 0.30f, 0.30f);
            case GrenadeKind.Molotov: return new Color(0.55f, 0.25f, 0.12f);
            case GrenadeKind.Incendiary: return new Color(0.40f, 0.22f, 0.13f);
            default: return Color.gray;
        }
    }

    private static Material GetOpaqueMaterial()
    {
        if (opaqueMaterial != null) return opaqueMaterial;
        Shader shader = Resources.Load<Shader>("Shaders/CS2GrenadeOpaque");
        if (shader == null)
            throw new InvalidOperationException("Missing CS2 grenade opaque shader resource.");
        opaqueMaterial = new Material(shader) { name = "CS2 grenade opaque", hideFlags = HideFlags.HideAndDontSave };
        return opaqueMaterial;
    }

    private static Material GetTransparentMaterial()
    {
        if (transparentMaterial != null) return transparentMaterial;
        Shader shader = Resources.Load<Shader>("Shaders/CS2GrenadeTransparent");
        if (shader == null)
            throw new InvalidOperationException("Missing CS2 grenade transparent shader resource.");
        transparentMaterial = new Material(shader) { name = "CS2 grenade transparent", hideFlags = HideFlags.HideAndDontSave };
        return transparentMaterial;
    }

    private static void SetRendererColor(Renderer renderer, Color color, float shape = 0f)
    {
        if (renderer == null) return;
        ColorBlock.Clear();
        ColorBlock.SetColor("_Color", color);
        ColorBlock.SetFloat("_Shape", shape);
        renderer.SetPropertyBlock(ColorBlock);
    }
}
