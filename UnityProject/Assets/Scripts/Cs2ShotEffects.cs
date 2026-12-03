using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Lightweight, visual-only effects for hitscan shots. Damage is resolved by the
/// caller immediately; the tracer travels along the already resolved shot path.
/// </summary>
public sealed partial class Cs2ShotEffects : MonoBehaviour
{
    private const int ViewmodelLayer = 8;
    private const int WorldLayer = 0;
    private const int MaxMuzzleFlashes = 24;
    private const int MaxTracers = 64;
    private static readonly AnimationCurve WorldTracerWidthCurve =
        new AnimationCurve(new Keyframe(0f, 0.12f),
            new Keyframe(0.25f, 0.55f), new Keyframe(0.75f, 1f),
            new Keyframe(1f, 0.55f));
    // The local ray begins less than a metre from the eye. A narrow muzzle end
    // avoids turning its otherwise visible full trail into a wide screen beam.
    private static readonly AnimationCurve FirstPersonTracerWidthCurve =
        new AnimationCurve(new Keyframe(0f, 0.08f),
            new Keyframe(0.1f, 0.18f), new Keyframe(0.35f, 0.65f),
            new Keyframe(1f, 0.7f));

    private enum Kind { Rifle, Pistol, Smg, Shotgun, Sniper, Suppressed, Count }

    private sealed class Flash
    {
        public GameObject Object;
        public Transform Transform;
        public ParticleSystem Particles;
        public ParticleSystemRenderer Renderer;
        public ParticleSystem AccentParticles;
        public ParticleSystemRenderer AccentRenderer;
        public ParticleSystem SparkParticles;
        public ParticleSystemRenderer SparkRenderer;
        public float Born;
        public float Lifetime;
        public float Size;
        public Transform SourceMuzzle;
        public Vector3 LocalOffset;
        public Quaternion LocalRotation;
        public MaterialPropertyBlock Properties;
        public MaterialPropertyBlock AccentProperties;
        public MaterialPropertyBlock SparkProperties;
        public Color Tint;
        public int BornFrame;
        public bool AnimatedFire;
        public int FireSequence;
        public int FirePhase;
        public float FireLifetime;
        public float AccentLifetime;
    }

    private sealed class Tracer
    {
        public GameObject Object;
        public LineRenderer Renderer;
        public LineRenderer SecondaryRenderer;
        public Transform HeadTransform;
        public MeshRenderer HeadRenderer;
        public MaterialPropertyBlock Properties;
        public MaterialPropertyBlock SecondaryProperties;
        public MaterialPropertyBlock HeadProperties;
        public Color Tint;
        public Vector3 Start;
        public Vector3 Direction;
        public float Distance;
        public float Progress;
        public float Speed;
        public float Tail;
        public float TrailSeconds;
        public float Width;
        public float LaunchAt;
        public float HoldSeconds;
        public float TravelSeconds;
        public bool Incoming;
        public bool FirstPerson;
        public int BornFrame;
    }

    [Serializable]
    private struct Style
    {
        public float FlashSize;
        public float FlashLifetime;
        public float TracerWidth;
        public float TracerTail;
        public float TracerSpeed;
        public float TracerHoldSeconds;
        public float TracerBrightness;
        [Min(0)] public int TracerEvery;
        public Color FlashColor;
        public Color TracerColor;
    }

    [Serializable]
    private struct WeaponStyleOverride
    {
        public string WeaponId;
        [Min(0)] public float FlashSize;
        [Min(0)] public float FlashLifetime;
        [Min(0)] public float TracerWidth;
        [Min(0)] public float TracerTail;
        [Min(0)] public float TracerSpeed;
        [Min(0)] public float TracerHoldSeconds;
        [Min(0)] public float TracerBrightness;
        [Min(0)] public int TracerEvery;
    }

    // A zero override field retains its weapon-class default. Add a weapon ID
    // here when a specific gun needs different presentation timing or tracing.
    [SerializeField] private WeaponStyleOverride[] weaponStyleOverrides =
        new WeaponStyleOverride[0];

    [Header("Weapon presentation")]
    [SerializeField] private Style rifleStyle = new Style
    {
        FlashSize = 0.26f, FlashLifetime = 0.05f, TracerWidth = 0.012f,
        TracerTail = 30.48f, TracerSpeed = 520.7f,
        TracerHoldSeconds = 0.075f, TracerBrightness = 1f,
        TracerEvery = 3,
        FlashColor = new Color(1f, 0.87f, 0.72f, 0.52f),
        TracerColor = new Color(1f, 0.87f, 0.7f, 0.65f)
    };
    [SerializeField] private Style pistolStyle = new Style
    {
        FlashSize = 0.17f, FlashLifetime = 0.05f, TracerWidth = 0.011f,
        TracerTail = 22.86f, TracerSpeed = 457.2f,
        TracerHoldSeconds = 0.075f, TracerBrightness = 1f,
        TracerEvery = 1,
        FlashColor = new Color(1f, 0.91f, 0.77f, 0.63f),
        TracerColor = new Color(1f, 0.88f, 0.72f, 0.45f)
    };
    [SerializeField] private Style smgStyle = new Style
    {
        FlashSize = 0.19f, FlashLifetime = 0.05f, TracerWidth = 0.011f,
        TracerTail = 22.86f, TracerSpeed = 520.7f,
        TracerHoldSeconds = 0.075f, TracerBrightness = 1f,
        TracerEvery = 3,
        FlashColor = new Color(1f, 0.87f, 0.72f, 0.65f),
        TracerColor = new Color(1f, 0.86f, 0.7f, 0.46f)
    };
    [SerializeField] private Style shotgunStyle = new Style
    {
        FlashSize = 0.28f, FlashLifetime = 0.05f, TracerWidth = 0.013f,
        TracerTail = 22.86f, TracerSpeed = 457.2f,
        TracerHoldSeconds = 0.075f, TracerBrightness = 1f,
        TracerEvery = 1,
        FlashColor = new Color(1f, 0.89f, 0.73f, 0.8f),
        TracerColor = new Color(1f, 0.84f, 0.68f, 0.48f)
    };
    [SerializeField] private Style sniperStyle = new Style
    {
        FlashSize = 0.29f, FlashLifetime = 0.05f, TracerWidth = 0.013f,
        TracerTail = 30.48f, TracerSpeed = 762f,
        TracerHoldSeconds = 0.075f, TracerBrightness = 1f,
        TracerEvery = 1,
        FlashColor = new Color(1f, 0.94f, 0.84f, 0.85f),
        TracerColor = new Color(1f, 0.94f, 0.81f, 0.56f)
    };
    [SerializeField] private Style suppressedStyle = new Style
    {
        FlashSize = 0f, FlashLifetime = 0f, TracerWidth = 0.01f,
        TracerTail = 22.86f, TracerSpeed = 520.7f,
        TracerHoldSeconds = 0.075f, TracerBrightness = 1f,
        TracerEvery = 0,
        FlashColor = Color.clear,
        TracerColor = new Color(0.82f, 0.78f, 0.7f, 0.34f)
    };
    private readonly Dictionary<string, int> tracerCounters =
        new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

    private static Cs2ShotEffects instance;
    private static readonly Dictionary<string, Kind> KnownKinds =
        new Dictionary<string, Kind>(StringComparer.OrdinalIgnoreCase)
        {
            { "weapon_awp", Kind.Sniper }, { "weapon_ssg08", Kind.Sniper },
            { "weapon_g3sg1", Kind.Sniper }, { "weapon_scar20", Kind.Sniper },
            { "weapon_mag7", Kind.Shotgun }, { "weapon_sawedoff", Kind.Shotgun },
            { "weapon_nova", Kind.Shotgun }, { "weapon_xm1014", Kind.Shotgun },
            { "weapon_mac10", Kind.Smg }, { "weapon_mp7", Kind.Smg },
            { "weapon_mp9", Kind.Smg }, { "weapon_ump45", Kind.Smg },
            { "weapon_p90", Kind.Smg }, { "weapon_bizon", Kind.Smg },
            { "weapon_mp5sd", Kind.Smg },
            { "weapon_glock", Kind.Pistol }, { "weapon_elite", Kind.Pistol },
            { "weapon_p250", Kind.Pistol }, { "weapon_tec9", Kind.Pistol },
            { "weapon_fiveseven", Kind.Pistol }, { "weapon_deagle", Kind.Pistol },
            { "weapon_hkp2000", Kind.Pistol }, { "weapon_cz75a", Kind.Pistol },
            { "weapon_usp_silencer", Kind.Pistol },
            { "weapon_revolver", Kind.Pistol }
        };
    private readonly List<Flash> flashes = new List<Flash>(MaxMuzzleFlashes);
    private readonly List<Tracer> tracers = new List<Tracer>(MaxTracers);
    private readonly Material[] flashMaterials = new Material[(int)Kind.Count];
    private readonly Material[] tracerMaterials = new Material[(int)Kind.Count];
    private readonly Material[] secondaryTracerMaterials = new Material[(int)Kind.Count];
    private readonly Texture2D[] flashFrames = new Texture2D[4];
    private readonly Texture2D[,] animatedFlashFrames = new Texture2D[4, 3];
    private readonly Texture2D[] alternateFlashFrames = new Texture2D[4];
    private bool flashFramesLoaded;
    private bool animatedFlashFramesLoaded;
    private bool alternateFlashFramesLoaded;
    private Material alternateFlashMaterial;
    private Material compensatorFlashMaterial;
    private Material muzzleSparkMaterial;
    private Shader effectShader;
    private Shader shotTextureShader;

    /// <summary>Show a brief flash at a muzzle, or at fallbackPosition when no muzzle exists.</summary>
    public static void PlayMuzzle(Transform muzzle, Vector3 fallbackPosition,
        Vector3 direction, string weaponId, bool firstPerson)
    {
        Kind kind = GetKind(weaponId);
        Cs2ShotEffects effects = GetInstance();
        if (effects == null) return;
        effects.ShowMuzzle(muzzle, fallbackPosition, direction, kind, weaponId,
            firstPerson);
    }

    /// <summary>Show a visual tracer moving from start to the resolved hit or miss point.</summary>
    public static void PlayTracer(Vector3 start, Vector3 end, string weaponId,
        bool firstPerson = false)
    {
        Vector3 delta = end - start;
        if (delta.sqrMagnitude < 0.0025f) return;
        Cs2ShotEffects effects = GetInstance();
        if (effects == null) return;
        Kind kind = GetKind(weaponId);
        if (!effects.ShouldShowTracer(kind, weaponId)) return;
        effects.ShowTracer(start, delta, kind, weaponId, 0f, false,
            firstPerson);
    }

    /// <summary>
    /// Render one resolved clear-air segment at a time. The first segment starts
    /// at the visible muzzle; later segments start at their actual exit points.
    /// Frequency is counted once for the whole shot, including penetrations.
    /// </summary>
    public static void PlayTracerPath(Vector3 visualMuzzle, Vector3 direction,
        Vector3[] segmentStarts, Vector3[] segmentEnds, int segmentCount,
        string weaponId, bool incoming = false, bool firstPerson = false)
    {
        if (segmentStarts == null || segmentEnds == null) return;
        int count = Mathf.Min(Mathf.Max(0, segmentCount),
            Mathf.Min(segmentStarts.Length, segmentEnds.Length));
        if (count == 0) return;
        Cs2ShotEffects effects = GetInstance();
        if (effects == null) return;
        Kind kind = GetKind(weaponId);
        if (!incoming && !effects.ShouldShowTracer(kind, weaponId)) return;

        float delay = 0f;
        Style style = effects.GetStyle(kind, weaponId);
        float speed = Mathf.Max(1f, style.TracerSpeed);
        Vector3 shotDirection = direction.sqrMagnitude > 0.0001f
            ? direction.normalized : Vector3.zero;
        Vector3 previousEnd = visualMuzzle;
        for (int i = 0; i < count; i++)
        {
            Vector3 start = i == 0 ? visualMuzzle : segmentStarts[i];
            Vector3 end = segmentEnds[i];
            Vector3 delta = end - start;
            if (delta.sqrMagnitude < 0.0025f ||
                (shotDirection != Vector3.zero &&
                 Vector3.Dot(delta, shotDirection) <= 0f))
            {
                if (i == 0) return;
                continue;
            }

            if (i > 0)
                delay += Mathf.Clamp(Vector3.Distance(previousEnd, start) / speed,
                    0f, 0.05f);
            if (!effects.ShowTracer(start, delta, kind, weaponId, delay,
                    incoming, firstPerson)) break;
            delay += TracerFlightTime(delta.magnitude,
                speed, incoming);
            previousEnd = end;
        }
    }

    private bool ShouldShowTracer(Kind kind, string weaponId)
    {
        int every = GetStyle(kind, weaponId).TracerEvery;
        if (every <= 0) return false;
        string key = weaponId ?? string.Empty;
        int count;
        if (!tracerCounters.TryGetValue(key, out count)) count = 0;
        tracerCounters[key] = count + 1;
        return count % every == 0;
    }

    private static Cs2ShotEffects GetInstance()
    {
        if (!Application.isPlaying) return null;
        if (instance != null) return instance;
        GameObject root = new GameObject("CS2 Shot Effects");
        DontDestroyOnLoad(root);
        instance = root.AddComponent<Cs2ShotEffects>();
        return instance;
    }

    private void Awake()
    {
        if (instance != null && instance != this)
        {
            Destroy(gameObject);
            return;
        }
        instance = this;
        effectShader = Shader.Find("CS2/GrenadeTransparent");
        if (effectShader == null)
            effectShader = Resources.Load<Shader>("Shaders/CS2GrenadeTransparent");
        if (effectShader == null)
            effectShader = Shader.Find("Universal Render Pipeline/Unlit");
        if (effectShader == null) effectShader = Shader.Find("Sprites/Default");
        if (effectShader == null) effectShader = Shader.Find("Unlit/Color");
        if (effectShader == null) effectShader = Shader.Find("Standard");
        shotTextureShader = Shader.Find("CS2/ShotTextured");
        if (shotTextureShader == null)
            shotTextureShader = Resources.Load<Shader>("Shaders/CS2ShotTextured");
        InitializePresentation();
    }

    private void ShowMuzzle(Transform muzzle, Vector3 fallbackPosition,
        Vector3 direction, Kind kind, string weaponId, bool firstPerson)
    {
        Vector3 forward = direction.sqrMagnitude > 0.0001f
            ? direction.normalized
            : muzzle != null ? muzzle.forward : Vector3.forward;
        Vector3 position = muzzle != null ? muzzle.position : fallbackPosition;
        // The first-person gun is rendered by a camera with a different FOV.
        // Smoke and light belong in world space at its projected muzzle point.
        ShowMuzzleExtras(firstPerson ? null : muzzle,
            firstPerson ? fallbackPosition : position, forward, kind, firstPerson);
        if (kind == Kind.Suppressed) return;
        Material gas = GetMaterial(flashMaterials, kind, GetStyle(kind).FlashColor);
        Material wispy = GetMuzzleLayerMaterial(ref alternateFlashMaterial,
            "ShotEffects/Muzzle/wispy_flash", true);
        Material compensator = GetMuzzleLayerMaterial(ref compensatorFlashMaterial,
            "ShotEffects/Muzzle/wispy_beam", true);
        Material sparks = GetMuzzleLayerMaterial(ref muzzleSparkMaterial,
            "ShotEffects/Tracers/spark", false);
        if (gas == null || wispy == null || compensator == null || sparks == null)
            return;
        Flash flash = AcquireFlash();
        if (flash == null) return;

        Style style = GetStyle(kind, weaponId);
        float flashLifeScale = Mathf.Max(0.001f, style.FlashLifetime) / 0.05f;
        // The source parent picks one of fire gas, two wispy variants, and
        // empty, then two of wispy beam, orange sparks, and empty.
        int mainChoice = UnityEngine.Random.Range(0, 4);
        int excludedAccent = UnityEngine.Random.Range(0, 3);
        bool showCompensator = excludedAccent != 0;
        bool showSparks = excludedAccent != 1;
        Vector3 up = Mathf.Abs(Vector3.Dot(forward, Vector3.up)) > 0.97f
            ? Vector3.right : Vector3.up;
        flash.Object.layer = firstPerson ? ViewmodelLayer : WorldLayer;
        flash.AccentParticles.gameObject.layer = flash.Object.layer;
        flash.SparkParticles.gameObject.layer = flash.Object.layer;
        flash.Transform.position = position;
        flash.Transform.rotation = Quaternion.LookRotation(forward, up) *
            Quaternion.AngleAxis(UnityEngine.Random.Range(0f, 360f), Vector3.forward);
        // Store a local pose rather than parenting a pooled flash under a
        // weapon that can be switched or destroyed before its lifetime ends.
        flash.SourceMuzzle = muzzle;
        if (muzzle != null)
        {
            flash.LocalOffset = muzzle.InverseTransformPoint(flash.Transform.position);
            flash.LocalRotation = Quaternion.Inverse(muzzle.rotation) *
                flash.Transform.rotation;
        }
        flash.Transform.localScale = Vector3.one;
        flash.Object.SetActive(true);
        flash.Particles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        flash.AccentParticles.Stop(true,
            ParticleSystemStopBehavior.StopEmittingAndClear);
        flash.SparkParticles.Stop(true,
            ParticleSystemStopBehavior.StopEmittingAndClear);
        flash.FireSequence = UnityEngine.Random.Range(0, 4);
        flash.FirePhase = 0;
        flash.AnimatedFire = mainChoice == 0;
        flash.FireLifetime = (mainChoice == 0 ? 0.05f : 0.095f) *
            flashLifeScale;
        flash.AccentLifetime = 0.05f * flashLifeScale;
        flash.Renderer.enabled = mainChoice != 3;
        flash.AccentRenderer.enabled = showCompensator;
        flash.SparkRenderer.enabled = showSparks;
        if (mainChoice != 3)
        {
            flash.Renderer.sharedMaterial = mainChoice == 0 ? gas : wispy;
            flash.Tint = mainChoice == 0
                ? new Color(1.85f, 1.85f, 1.85f, 1f)
                : new Color(3.5f, 3.5f, 3.5f, 1f);
            flash.Properties.SetColor("_Color", flash.Tint);
            Texture2D frame = mainChoice == 0
                ? GetAnimatedFlashFrame(flash.FireSequence, 0)
                : GetAlternateFlashFrame(flash.FireSequence);
            if (frame != null) flash.Properties.SetTexture("_MainTex", frame);
            flash.Renderer.SetPropertyBlock(flash.Properties);
            flash.Particles.Play();
            for (int i = 0; i < 8; i++)
            {
                float shade = UnityEngine.Random.value;
                float alpha = mainChoice == 0
                    ? UnityEngine.Random.Range(0.235f, 0.588f)
                    : UnityEngine.Random.Range(0.706f, 0.784f);
                ParticleSystem.EmitParams particle = new ParticleSystem.EmitParams
                {
                    position = new Vector3(UnityEngine.Random.Range(-0.012f, 0.012f),
                        UnityEngine.Random.Range(-0.012f, 0.012f),
                        UnityEngine.Random.Range(0.01f, style.FlashSize * 0.65f)),
                    velocity = new Vector3(UnityEngine.Random.Range(-0.1f, 0.1f),
                        UnityEngine.Random.Range(-0.1f, 0.1f),
                        mainChoice == 0
                            ? UnityEngine.Random.Range(0.85f, 1.35f)
                            : UnityEngine.Random.Range(2.5f, 4.5f)),
                    startSize = style.FlashSize * UnityEngine.Random.Range(
                        mainChoice == 0 ? 0.25f : 0.18f,
                        mainChoice == 0 ? 0.46f : 0.38f),
                    startLifetime = (mainChoice == 0 ? 0.05f :
                        UnityEngine.Random.Range(0.05f, 0.095f)) *
                        flashLifeScale,
                    startColor = new Color(Mathf.Lerp(0.78f, 0.85f, shade),
                        Mathf.Lerp(0.51f, 0.85f, shade),
                        Mathf.Lerp(0.31f, 0.85f, shade), alpha),
                    rotation = UnityEngine.Random.Range(0f, 360f)
                };
                flash.Particles.Emit(particle, 1);
            }
        }
        if (showCompensator)
            EmitCompensatorFlash(flash, compensator, style.FlashSize,
                flashLifeScale);
        if (showSparks)
            EmitMuzzleSparks(flash, sparks);
        // Populate the freshly emitted mesh even when this pooled system is
        // reactivated shortly before a camera render.
        flash.Particles.Simulate(0.001f, false, false, false);
        flash.AccentParticles.Simulate(0.001f, false, false, false);
        flash.SparkParticles.Simulate(0.001f, false, false, false);
        // Simulate pauses a ParticleSystem. Resume the emitted layers so
        // sparks travel and the flash animates instead of freezing at spawn.
        if (mainChoice != 3) flash.Particles.Play(false);
        if (showCompensator) flash.AccentParticles.Play(false);
        if (showSparks) flash.SparkParticles.Play(false);
        flash.Born = Time.unscaledTime;
        flash.BornFrame = Time.frameCount;
        flash.Lifetime = Mathf.Max(showSparks ? 0.65f : 0f,
            Mathf.Max(mainChoice != 3 ? flash.FireLifetime : 0f,
                showCompensator ? flash.AccentLifetime : 0f));
        flash.Size = style.FlashSize;
    }

    private Material GetMuzzleLayerMaterial(ref Material cache,
        string resourcePath, bool useTextureAlpha)
    {
        if (cache != null) return cache;
        Texture2D source = Resources.Load<Texture2D>(resourcePath);
        if (source == null || shotTextureShader == null) return null;
        cache = new Material(shotTextureShader)
        {
            name = "CS2 muzzle " + resourcePath,
            renderQueue = (int)RenderQueue.Transparent
        };
        cache.SetTexture("_MainTex", source);
        cache.SetFloat("_SrcBlend", (float)BlendMode.One);
        cache.SetFloat("_DstBlend", (float)BlendMode.One);
        cache.SetFloat("_Additive", 1f);
        cache.SetFloat("_UseTextureAlpha", useTextureAlpha ? 1f : 0f);
        return cache;
    }

    private Texture2D GetAnimatedFlashFrame(int sequence, int phase)
    {
        if (!animatedFlashFramesLoaded)
        {
            animatedFlashFramesLoaded = true;
            for (int s = 0; s < 4; s++)
                for (int p = 0; p < 3; p++)
                    animatedFlashFrames[s, p] = Resources.Load<Texture2D>(
                        "ShotEffects/Muzzle/fire_gas_s" + s + "_p" + p);
        }
        return animatedFlashFrames[sequence, phase] ?? GetFlashFrame(sequence);
    }

    private Texture2D GetAlternateFlashFrame(int sequence)
    {
        if (!alternateFlashFramesLoaded)
        {
            alternateFlashFramesLoaded = true;
            for (int i = 0; i < alternateFlashFrames.Length; i++)
                alternateFlashFrames[i] = Resources.Load<Texture2D>(
                    "ShotEffects/Muzzle/wispy_flash" +
                    (i == 0 ? "" : "_" + i));
        }
        return alternateFlashFrames[sequence] ?? alternateFlashFrames[0];
    }

    private void EmitCompensatorFlash(Flash flash, Material material, float size,
        float lifetimeScale)
    {
        flash.AccentRenderer.sharedMaterial = material;
        flash.AccentProperties.SetColor("_Color", new Color(3f, 3f, 3f, 1f));
        flash.AccentRenderer.SetPropertyBlock(flash.AccentProperties);
        flash.AccentParticles.Play();
        for (int i = 0; i < 2; i++)
        {
            float shade = UnityEngine.Random.value;
            ParticleSystem.EmitParams particle = new ParticleSystem.EmitParams
            {
                position = new Vector3(UnityEngine.Random.Range(-0.01f, 0.01f),
                    UnityEngine.Random.Range(-0.01f, 0.01f),
                    UnityEngine.Random.Range(0.02f, size * 0.8f)),
                velocity = Vector3.back * UnityEngine.Random.Range(0.1f, 0.3f),
                startSize = UnityEngine.Random.Range(0.05f, 0.13f),
                startLifetime = 0.05f * lifetimeScale,
                startColor = new Color(Mathf.Lerp(0.78f, 0.85f, shade),
                    Mathf.Lerp(0.51f, 0.85f, shade),
                    Mathf.Lerp(0.31f, 0.85f, shade),
                    UnityEngine.Random.Range(0.706f, 0.784f)),
                rotation = UnityEngine.Random.Range(0f, 360f)
            };
            flash.AccentParticles.Emit(particle, 1);
        }
    }

    private void EmitMuzzleSparks(Flash flash, Material material)
    {
        flash.SparkRenderer.sharedMaterial = material;
        flash.SparkProperties.SetColor("_Color", new Color(4f, 4f, 4f, 1f));
        flash.SparkRenderer.SetPropertyBlock(flash.SparkProperties);
        flash.SparkParticles.Play();
        int count = UnityEngine.Random.Range(4, 13);
        for (int i = 0; i < count; i++)
        {
            float shade = UnityEngine.Random.value;
            // CS2 emits within 1.5 Source units of the barrel, biased
            // forward. Its local X velocity is 200–401 units/s with broad
            // Y/Z spread; Unity's flash transform points local Z forward.
            Vector3 local = UnityEngine.Random.insideUnitSphere * 0.0381f;
            local.z = Mathf.Abs(local.z);
            ParticleSystem.EmitParams particle = new ParticleSystem.EmitParams
            {
                position = flash.Transform.TransformPoint(local),
                velocity = flash.Transform.TransformDirection(new Vector3(
                    UnityEngine.Random.Range(-7.62f, 7.62f),
                    UnityEngine.Random.Range(-7.62f, 7.62f),
                    UnityEngine.Random.Range(5.08f, 10.19f))),
                // Unity's stretched billboard reads wider than Source 2's
                // tapered trail, so use a narrower starting diameter.
                startSize = UnityEngine.Random.Range(0.004f, 0.007f),
                startLifetime = Mathf.Lerp(0.05f, 0.65f,
                    Mathf.Pow(UnityEngine.Random.value, 3f)),
                startColor = new Color(Mathf.Lerp(1f, 0.7f, shade),
                    Mathf.Lerp(0.55f, 0.13f, shade),
                    Mathf.Lerp(0f, 0.13f, shade),
                    UnityEngine.Random.Range(0.125f, 0.25f)),
                rotation = UnityEngine.Random.Range(0f, 360f)
            };
            flash.SparkParticles.Emit(particle, 1);
        }
    }

    private bool ShowTracer(Vector3 start, Vector3 delta, Kind kind,
        string weaponId, float delay, bool incoming = false,
        bool firstPerson = false)
    {
        Style style = GetStyle(kind, weaponId);
        Material material = GetMaterial(tracerMaterials, kind, GetStyle(kind).TracerColor);
        Material secondary = GetMaterial(secondaryTracerMaterials, kind,
            GetStyle(kind).TracerColor);
        if (material == null || secondary == null) return false;
        Tracer tracer = AcquireTracer();
        if (tracer == null) return false;

        tracer.Start = start;
        tracer.Distance = delta.magnitude;
        tracer.Direction = delta / tracer.Distance;
        tracer.Progress = 0f;
        // Preserve the source particle's travel speed. The trail remains after
        // the head arrives so nearby shots are still legible on later frames.
        float travelTime = TracerFlightTime(tracer.Distance,
            style.TracerSpeed,
            incoming);
        tracer.Speed = tracer.Distance / travelTime;
        tracer.Tail = Mathf.Max(0.1f, style.TracerTail);
        // The Source trail-length attribute is a speed multiplier in seconds,
        // then the renderer grows it over the first 80–95 ms and caps it.
        tracer.TrailSeconds = UnityEngine.Random.Range(0.085f, 0.10f) *
            UnityEngine.Random.Range(0.6f, 1f);
        tracer.Width = Mathf.Max(incoming ? 0.026f : 0.012f,
            style.TracerWidth);
        tracer.TravelSeconds = travelTime;
        tracer.HoldSeconds = incoming
            ? Mathf.Max(0.10f, style.TracerHoldSeconds)
            : Mathf.Max(0.01f, style.TracerHoldSeconds);
        tracer.LaunchAt = Time.unscaledTime + Mathf.Max(0f, delay);
        tracer.BornFrame = Time.frameCount;
        tracer.Incoming = incoming;
        tracer.FirstPerson = firstPerson;
        tracer.Renderer.sharedMaterial = material;
        tracer.SecondaryRenderer.sharedMaterial = secondary;
        tracer.HeadRenderer.sharedMaterial = secondary;
        AnimationCurve widthCurve = firstPerson
            ? FirstPersonTracerWidthCurve : WorldTracerWidthCurve;
        tracer.Renderer.widthCurve = widthCurve;
        tracer.SecondaryRenderer.widthCurve = widthCurve;
        float brightness = Mathf.Clamp(
            style.TracerBrightness > 0f ? style.TracerBrightness : 1f, 0f, 2f);
        tracer.Tint = GetStyle(kind).TracerColor * brightness;
        if (incoming) tracer.Tint.a = Mathf.Min(0.78f, tracer.Tint.a * 1.18f);
        if (firstPerson)
        {
            // The near-camera streak competes with the viewmodel and bright
            // map surfaces, while its thin core stays world-space and clipped.
            tracer.Tint *= 1.5f;
            tracer.Tint.a = Mathf.Clamp(tracer.Tint.a, 0.85f, 0.95f);
        }
        SetTracerColors(tracer, 1f);
        tracer.Renderer.widthMultiplier = tracer.Width;
        tracer.SecondaryRenderer.widthMultiplier = tracer.Width * 3.2f;
        tracer.Renderer.SetPosition(0, start);
        tracer.Renderer.SetPosition(1,
            start + tracer.Direction * Mathf.Min(0.16f, tracer.Distance));
        tracer.SecondaryRenderer.SetPosition(0, tracer.Renderer.GetPosition(0));
        tracer.SecondaryRenderer.SetPosition(1, tracer.Renderer.GetPosition(1));
        tracer.Renderer.enabled = delay <= 0f;
        tracer.SecondaryRenderer.enabled = delay <= 0f;
        tracer.HeadRenderer.enabled = delay <= 0f;
        tracer.HeadTransform.position = tracer.Renderer.GetPosition(1);
        UpdateTracerHead(tracer, tracer.HeadTransform.position, 1f);
        tracer.Object.SetActive(true);
        return true;
    }

    private static float TracerFlightTime(float distance, float speed,
        bool incoming = false)
    {
        return Mathf.Clamp(distance / Mathf.Max(1f, speed), 0.008f,
            incoming ? 0.22f : 0.27f);
    }

    private void Update()
    {
        float now = Time.unscaledTime;
        for (int i = 0; i < flashes.Count; i++)
        {
            Flash flash = flashes[i];
            if (flash.Object == null || !flash.Object.activeSelf) continue;
            float elapsed = now - flash.Born;
            if (elapsed >= flash.Lifetime &&
                Time.frameCount > flash.BornFrame + 1)
            {
                flash.Object.SetActive(false);
                flash.SourceMuzzle = null;
                continue;
            }
            if (flash.SourceMuzzle != null)
            {
                flash.Transform.position = flash.SourceMuzzle.TransformPoint(flash.LocalOffset);
                flash.Transform.rotation = flash.SourceMuzzle.rotation *
                    flash.LocalRotation;
            }
            if (flash.Renderer.enabled)
            {
                if (flash.AnimatedFire)
                {
                    int phase = Mathf.Clamp(Mathf.FloorToInt(elapsed / 0.017f),
                        0, 2);
                    if (phase != flash.FirePhase)
                    {
                        flash.FirePhase = phase;
                        Texture2D frame = GetAnimatedFlashFrame(
                            flash.FireSequence, phase);
                        if (frame != null)
                            flash.Properties.SetTexture("_MainTex", frame);
                    }
                }
                Color flashColor = flash.Tint;
                flashColor.a *= Mathf.Clamp01(
                    (flash.FireLifetime - elapsed) / 0.015f);
                flash.Properties.SetColor("_Color", flashColor);
                flash.Renderer.SetPropertyBlock(flash.Properties);
            }
            if (flash.AccentRenderer.enabled)
            {
                flash.AccentProperties.SetColor("_Color",
                    new Color(3f, 3f, 3f,
                        Mathf.Clamp01((flash.AccentLifetime - elapsed) / 0.015f)));
                flash.AccentRenderer.SetPropertyBlock(flash.AccentProperties);
            }
            if (flash.SparkRenderer.enabled)
            {
                flash.SparkProperties.SetColor("_Color",
                    new Color(4f, 4f, 4f,
                        Mathf.Clamp01(1f - elapsed / 0.65f)));
                flash.SparkRenderer.SetPropertyBlock(flash.SparkProperties);
            }
        }

        float dt = Time.unscaledDeltaTime;
        for (int i = 0; i < tracers.Count; i++)
        {
            Tracer tracer = tracers[i];
            if (tracer.Object == null || !tracer.Object.activeSelf) continue;
            if (now < tracer.LaunchAt) continue;
            if (!tracer.Renderer.enabled) tracer.BornFrame = Time.frameCount;
            tracer.Renderer.enabled = true;
            tracer.SecondaryRenderer.enabled = true;
            tracer.HeadRenderer.enabled = true;
            tracer.Progress = (now - tracer.LaunchAt) * tracer.Speed;
            float age = now - tracer.LaunchAt;
            float afterArrival = age - tracer.TravelSeconds;
            if (afterArrival >= tracer.HoldSeconds &&
                Time.frameCount > tracer.BornFrame + 2)
            {
                tracer.Object.SetActive(false);
                continue;
            }
            // A render stall must not consume the entire effect between two
            // presented frames. Normal frame rates use the full fade curve.
            if (Time.frameCount <= tracer.BornFrame + 2)
                afterArrival = Mathf.Min(afterArrival,
                    tracer.HoldSeconds * 0.5f);
            float head = Mathf.Min(tracer.Progress, tracer.Distance);
            float fullTrail = Mathf.Min(tracer.Tail,
                tracer.Speed * tracer.TrailSeconds);
            float coreLength = fullTrail * Mathf.Clamp01(age / 0.08f);
            float haloLength = fullTrail * Mathf.Clamp01(age / 0.095f);
            float coreTail = Mathf.Max(0f, head - coreLength);
            float haloTail = Mathf.Max(0f, head - haloLength);
            if (tracer.FirstPerson)
            {
                // A shot travelling nearly along the view axis projects its
                // moving world-space tail to only a few pixels. Keep the
                // local trail connected to the projected muzzle during flight,
                // then retract it as the shot fades after arrival.
                // Short-range shots arrive in roughly one frame. Preserve the
                // whole streak through most of their brief hold, so the first
                // presented frame cannot show only its far end.
                float retreat = afterArrival > tracer.HoldSeconds * 0.65f
                    ? Mathf.InverseLerp(tracer.HoldSeconds * 0.65f,
                        tracer.HoldSeconds, afterArrival) * head
                    : 0f;
                coreTail = haloTail = retreat;
            }
            tracer.Renderer.SetPosition(0,
                tracer.Start + tracer.Direction * coreTail);
            tracer.Renderer.SetPosition(1, tracer.Start + tracer.Direction * head);
            tracer.SecondaryRenderer.SetPosition(0,
                tracer.Start + tracer.Direction * haloTail);
            tracer.SecondaryRenderer.SetPosition(1,
                tracer.Renderer.GetPosition(1));
            float fade = afterArrival > 0f
                ? Mathf.Clamp01(1f - afterArrival / tracer.HoldSeconds)
                : 1f;
            float width = ScreenClampedTracerWidth(tracer);
            tracer.Renderer.widthMultiplier = width * fade;
            tracer.SecondaryRenderer.widthMultiplier = width * 3.2f * fade;
            SetTracerColors(tracer, fade);
            UpdateTracerHead(tracer, tracer.Renderer.GetPosition(1), fade);
        }
        UpdatePresentation(now, dt);
    }

    private Flash AcquireFlash()
    {
        Flash oldest = null;
        for (int i = 0; i < flashes.Count; i++)
        {
            Flash flash = flashes[i];
            if (flash.Object == null)
            {
                flashes.RemoveAt(i--);
                continue;
            }
            if (!flash.Object.activeSelf) return flash;
            if (oldest == null || flash.Born < oldest.Born) oldest = flash;
        }
        if (flashes.Count >= MaxMuzzleFlashes) return oldest;
        GameObject go = new GameObject("Muzzle flash");
        go.transform.SetParent(transform, false);
        ParticleSystem particles = go.AddComponent<ParticleSystem>();
        particles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        ParticleSystem.MainModule main = particles.main;
        main.loop = false;
        main.playOnAwake = false;
        main.duration = 0.05f;
        main.startSpeed = 0f;
        main.startLifetime = 0.05f;
        main.startSize = 0.05f;
        main.maxParticles = 6;
        main.simulationSpace = ParticleSystemSimulationSpace.Local;
        ParticleSystem.EmissionModule emission = particles.emission;
        emission.enabled = false;
        ParticleSystem.ShapeModule shape = particles.shape;
        shape.enabled = false;
        ParticleSystemRenderer renderer = go.GetComponent<ParticleSystemRenderer>();
        renderer.renderMode = ParticleSystemRenderMode.Billboard;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.lightProbeUsage = LightProbeUsage.Off;
        renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        ParticleSystem accent = CreateFlashParticleLayer(go.transform,
            "Wispy muzzle flash", 2, false);
        ParticleSystem spark = CreateFlashParticleLayer(go.transform,
            "Muzzle sparks", 12, true);
        ParticleSystemRenderer accentRenderer =
            accent.GetComponent<ParticleSystemRenderer>();
        ParticleSystemRenderer sparkRenderer =
            spark.GetComponent<ParticleSystemRenderer>();
        sparkRenderer.renderMode = ParticleSystemRenderMode.Stretch;
        sparkRenderer.velocityScale = 0.006f;
        sparkRenderer.lengthScale = 1f;
        ParticleSystem.ForceOverLifetimeModule sparkForce =
            spark.forceOverLifetime;
        sparkForce.enabled = true;
        sparkForce.space = ParticleSystemSimulationSpace.World;
        sparkForce.y = new ParticleSystem.MinMaxCurve(-12.7f);
        ParticleSystem.ColorOverLifetimeModule sparkColor =
            spark.colorOverLifetime;
        sparkColor.enabled = true;
        Gradient sparkFade = new Gradient();
        sparkFade.SetKeys(new[]
        {
            new GradientColorKey(Color.white, 0f),
            new GradientColorKey(Color.white, 0.25f),
            new GradientColorKey(Color.black, 1f)
        }, new[]
        {
            new GradientAlphaKey(1f, 0f),
            new GradientAlphaKey(1f, 1f)
        });
        sparkColor.color = new ParticleSystem.MinMaxGradient(sparkFade);
        Flash created = new Flash
        {
            Object = go, Transform = go.transform, Particles = particles,
            Renderer = renderer, AccentParticles = accent,
            AccentRenderer = accentRenderer, SparkParticles = spark,
            SparkRenderer = sparkRenderer,
            Properties = new MaterialPropertyBlock(),
            AccentProperties = new MaterialPropertyBlock(),
            SparkProperties = new MaterialPropertyBlock()
        };
        flashes.Add(created);
        return created;
    }

    private static ParticleSystem CreateFlashParticleLayer(Transform parent,
        string name, int maxParticles, bool worldSimulation)
    {
        GameObject go = new GameObject(name);
        go.transform.SetParent(parent, false);
        ParticleSystem particles = go.AddComponent<ParticleSystem>();
        particles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        ParticleSystem.MainModule main = particles.main;
        main.loop = false;
        main.playOnAwake = false;
        main.duration = worldSimulation ? 0.65f : 0.05f;
        main.startSpeed = 0f;
        main.startLifetime = 0.05f;
        main.startSize = 0.05f;
        main.maxParticles = maxParticles;
        main.simulationSpace = worldSimulation
            ? ParticleSystemSimulationSpace.World
            : ParticleSystemSimulationSpace.Local;
        ParticleSystem.EmissionModule emission = particles.emission;
        emission.enabled = false;
        ParticleSystem.ShapeModule shape = particles.shape;
        shape.enabled = false;
        ParticleSystemRenderer renderer = go.GetComponent<ParticleSystemRenderer>();
        renderer.renderMode = ParticleSystemRenderMode.Billboard;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.lightProbeUsage = LightProbeUsage.Off;
        renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        return particles;
    }

    private Tracer AcquireTracer()
    {
        for (int i = 0; i < tracers.Count; i++)
        {
            Tracer tracer = tracers[i];
            if (tracer.Object == null)
            {
                tracers.RemoveAt(i--);
                continue;
            }
            if (!tracer.Object.activeSelf) return tracer;
        }
        if (tracers.Count >= MaxTracers) return null;
        GameObject go = new GameObject("Bullet tracer");
        go.layer = WorldLayer;
        go.transform.SetParent(transform, false);
        LineRenderer line = go.AddComponent<LineRenderer>();
        line.useWorldSpace = true;
        line.positionCount = 2;
        line.alignment = LineAlignment.View;
        line.textureMode = LineTextureMode.Stretch;
        line.numCapVertices = 0;
        line.widthCurve = WorldTracerWidthCurve;
        line.shadowCastingMode = ShadowCastingMode.Off;
        line.receiveShadows = false;
        line.lightProbeUsage = LightProbeUsage.Off;
        line.reflectionProbeUsage = ReflectionProbeUsage.Off;
        GameObject secondary = new GameObject("Secondary spark trail");
        secondary.layer = WorldLayer;
        secondary.transform.SetParent(go.transform, false);
        LineRenderer secondaryLine = secondary.AddComponent<LineRenderer>();
        secondaryLine.useWorldSpace = true;
        secondaryLine.positionCount = 2;
        secondaryLine.alignment = LineAlignment.View;
        secondaryLine.textureMode = LineTextureMode.Stretch;
        secondaryLine.numCapVertices = 0;
        secondaryLine.widthCurve = line.widthCurve;
        secondaryLine.shadowCastingMode = ShadowCastingMode.Off;
        secondaryLine.receiveShadows = false;
        secondaryLine.lightProbeUsage = LightProbeUsage.Off;
        secondaryLine.reflectionProbeUsage = ReflectionProbeUsage.Off;
        GameObject tip = GameObject.CreatePrimitive(PrimitiveType.Quad);
        tip.name = "Tracer head glint";
        tip.layer = WorldLayer;
        tip.transform.SetParent(go.transform, false);
        Collider tipCollider = tip.GetComponent<Collider>();
        if (tipCollider != null) tipCollider.enabled = false;
        MeshRenderer tipRenderer = tip.GetComponent<MeshRenderer>();
        tipRenderer.shadowCastingMode = ShadowCastingMode.Off;
        tipRenderer.receiveShadows = false;
        tipRenderer.lightProbeUsage = LightProbeUsage.Off;
        tipRenderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        Tracer created = new Tracer
        {
            Object = go, Renderer = line, SecondaryRenderer = secondaryLine,
            HeadTransform = tip.transform, HeadRenderer = tipRenderer,
            Properties = new MaterialPropertyBlock(),
            SecondaryProperties = new MaterialPropertyBlock(),
            HeadProperties = new MaterialPropertyBlock()
        };
        tracers.Add(created);
        return created;
    }

    private Material GetMaterial(Material[] cache, Kind kind, Color color)
    {
        if (effectShader == null) return null;
        int index = (int)kind;
        if (cache[index] != null) return cache[index];
        bool flash = cache == flashMaterials;
        bool secondary = cache == secondaryTracerMaterials;
        string resource = flash ? "ShotEffects/Muzzle/fire_gas" :
            secondary ? "ShotEffects/Tracers/sparks" :
            "ShotEffects/Tracers/spark";
        Texture2D source = Resources.Load<Texture2D>(resource);
        if (source == null)
            source = Resources.Load<Texture2D>(flash
                ? "ShotEffects/Muzzle/flash1" : "ShotEffects/Tracers/bullet");
        bool textured = shotTextureShader != null && source != null;
        Material material = new Material(textured ? shotTextureShader : effectShader);
        material.name = "CS2 shot " + kind;
        material.color = color;
        if (textured)
        {
            material.SetTexture("_MainTex", source);
            material.SetFloat("_SrcBlend", (float)BlendMode.One);
            material.SetFloat("_DstBlend", (float)BlendMode.One);
            material.SetFloat("_UvMode", flash ? 0f : 1f);
            material.SetFloat("_Additive", 1f);
            material.SetFloat("_UseTextureAlpha", flash || secondary ? 1f : 0f);
            material.SetFloat("_TracerLookup", flash ? 0f : secondary ? 2f : 1f);
            material.renderQueue = (int)RenderQueue.Transparent;
            cache[index] = material;
            return material;
        }
        if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", color);
        if (material.HasProperty("_Shape"))
            material.SetFloat("_Shape", flash ? 1f : 0f);
        if (material.HasProperty("_Surface"))
        {
            material.SetFloat("_Surface", 1f);
            material.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            material.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            material.SetFloat("_ZWrite", 0f);
            material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            material.SetOverrideTag("RenderType", "Transparent");
            material.renderQueue = (int)RenderQueue.Transparent;
        }
        if (material.HasProperty("_Cull")) material.SetFloat("_Cull", (float)CullMode.Off);
        cache[index] = material;
        return material;
    }

    private Texture2D GetFlashFrame(int sequence)
    {
        if (!flashFramesLoaded)
        {
            flashFramesLoaded = true;
            for (int i = 0; i < flashFrames.Length; i++)
                flashFrames[i] = Resources.Load<Texture2D>(
                    "ShotEffects/Muzzle/fire_gas" + (i == 0 ? "" : "_" + i));
        }
        return flashFrames[sequence] ?? flashFrames[0];
    }

    private static void SetTracerColors(Tracer tracer, float fade)
    {
        Color core = tracer.Tint;
        float white = Mathf.Max(core.r, Mathf.Max(core.g, core.b));
        core.r = core.g = core.b = white;
        core.a *= fade;
        tracer.Properties.SetColor("_Color", core);
        tracer.Properties.SetFloat("_FirstPersonTracer",
            tracer.FirstPerson ? 1f : 0f);
        tracer.Renderer.SetPropertyBlock(tracer.Properties);
        Color glow = core;
        glow.a *= 0.9f;
        tracer.SecondaryProperties.SetColor("_Color", glow);
        tracer.SecondaryProperties.SetFloat("_FirstPersonTracer",
            tracer.FirstPerson ? 1f : 0f);
        tracer.SecondaryRenderer.SetPropertyBlock(tracer.SecondaryProperties);
        glow.a = core.a * (tracer.Incoming ? 0.85f : 0.6f);
        tracer.HeadProperties.SetColor("_Color", glow);
        tracer.HeadRenderer.SetPropertyBlock(tracer.HeadProperties);
    }

    private static float ScreenClampedTracerWidth(Tracer tracer)
    {
        Camera camera = GetShotCamera();
        if (camera == null) return tracer.Width;
        Vector3 midpoint = (tracer.Renderer.GetPosition(0) +
            tracer.Renderer.GetPosition(1)) * 0.5f;
        float depth = Vector3.Dot(midpoint - camera.transform.position,
            camera.transform.forward);
        if (depth <= 0f) return tracer.Width;
        float worldPerPixel = 2f * depth *
            Mathf.Tan(camera.fieldOfView * 0.5f * Mathf.Deg2Rad) /
            Mathf.Max(1, camera.pixelHeight);
        // CS2's trail renderers clamp their apparent width. Keep the bright
        // core readable at distance without turning a nearby shot into a beam.
        float referenceWidth = tracer.Incoming ? 0.026f : 0.012f;
        float styleScale = Mathf.Clamp(tracer.Width / referenceWidth,
            0.75f, 1.5f);
        return Mathf.Clamp(worldPerPixel *
            (tracer.Incoming ? 3.6f : tracer.FirstPerson ? 4f : 3f) * styleScale,
            tracer.FirstPerson ? 0.02f : 0.004f,
            tracer.FirstPerson ? 0.035f : 0.09f);
    }

    private static void UpdateTracerHead(Tracer tracer, Vector3 position,
        float fade)
    {
        tracer.HeadTransform.position = position;
        Camera camera = GetShotCamera();
        if (camera != null)
        {
            tracer.HeadTransform.rotation = camera.transform.rotation;
            float depth = Vector3.Dot(position - camera.transform.position,
                camera.transform.forward);
            if (depth > 0f)
            {
                float worldPerPixel = 2f * depth *
                    Mathf.Tan(camera.fieldOfView * 0.5f * Mathf.Deg2Rad) /
                    Mathf.Max(1, camera.pixelHeight);
                float pixels = tracer.Incoming ? 7f : 4f;
                tracer.HeadTransform.localScale = Vector3.one *
                    Mathf.Clamp(worldPerPixel * pixels * fade,
                        0.004f, 0.075f);
            }
        }
    }

    private static Camera GetShotCamera()
    {
        Camera camera = Camera.main;
        return camera != null ? camera : FindObjectOfType<Camera>();
    }

    private static Kind GetKind(string weaponId)
    {
        if (string.IsNullOrEmpty(weaponId)) return Kind.Rifle;
        if (weaponId.IndexOf("silenc", StringComparison.OrdinalIgnoreCase) >= 0 ||
            weaponId.IndexOf("suppress", StringComparison.OrdinalIgnoreCase) >= 0 ||
            weaponId.IndexOf("mp5sd", StringComparison.OrdinalIgnoreCase) >= 0)
            return Kind.Suppressed;
        Kind kind;
        return KnownKinds.TryGetValue(weaponId, out kind) ? kind : Kind.Rifle;
    }

    private Style GetStyle(Kind kind, string weaponId = null)
    {
        Style style;
        switch (kind)
        {
            case Kind.Pistol: style = pistolStyle; break;
            case Kind.Smg: style = smgStyle; break;
            case Kind.Shotgun: style = shotgunStyle; break;
            case Kind.Sniper: style = sniperStyle; break;
            case Kind.Suppressed: style = suppressedStyle; break;
            default: style = rifleStyle; break;
        }
        if (string.IsNullOrEmpty(weaponId) || weaponStyleOverrides == null)
            return style;
        for (int i = 0; i < weaponStyleOverrides.Length; i++)
        {
            WeaponStyleOverride tuning = weaponStyleOverrides[i];
            if (!string.Equals(tuning.WeaponId, weaponId,
                    StringComparison.OrdinalIgnoreCase)) continue;
            if (tuning.FlashSize > 0f) style.FlashSize = tuning.FlashSize;
            if (tuning.FlashLifetime > 0f) style.FlashLifetime = tuning.FlashLifetime;
            if (tuning.TracerWidth > 0f) style.TracerWidth = tuning.TracerWidth;
            if (tuning.TracerTail > 0f) style.TracerTail = tuning.TracerTail;
            if (tuning.TracerSpeed > 0f) style.TracerSpeed = tuning.TracerSpeed;
            if (tuning.TracerHoldSeconds > 0f)
                style.TracerHoldSeconds = tuning.TracerHoldSeconds;
            if (tuning.TracerBrightness > 0f)
                style.TracerBrightness = tuning.TracerBrightness;
            if (tuning.TracerEvery > 0) style.TracerEvery = tuning.TracerEvery;
            break;
        }
        return style;
    }

    private void OnDestroy()
    {
        if (instance == this) instance = null;
        CleanupPresentation();
        for (int i = 0; i < flashMaterials.Length; i++)
        {
            if (flashMaterials[i] != null) Destroy(flashMaterials[i]);
            if (tracerMaterials[i] != null) Destroy(tracerMaterials[i]);
            if (secondaryTracerMaterials[i] != null)
                Destroy(secondaryTracerMaterials[i]);
        }
        if (alternateFlashMaterial != null) Destroy(alternateFlashMaterial);
        if (compensatorFlashMaterial != null) Destroy(compensatorFlashMaterial);
        if (muzzleSparkMaterial != null) Destroy(muzzleSparkMaterial);
    }
}
