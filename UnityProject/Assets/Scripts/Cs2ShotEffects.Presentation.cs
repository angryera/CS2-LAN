using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Pooled, cosmetic feedback for resolved hitscan shots. These objects have no
/// gameplay colliders and never participate in hit or damage decisions.
/// </summary>
public sealed partial class Cs2ShotEffects
{
    private const int MaxMuzzleLights = 8;
    private const int MaxMuzzleSmokeBursts = 16;
    private const int MaxImpactBursts = 48;
    private const int MaxImpactMarks = 96;
    private const int MaxWaterRipples = 16;
    private const int MaxCasings = 48;
    private const int MaxAudioVoices = 64;
    private const int NearMissHistory = 64;
    private const int AudioSampleRate = 22050;

    [Header("Shot presentation")]
    [SerializeField] private bool muzzleLightEnabled = true;
    [SerializeField, Range(0f, 5f)] private float muzzleLightIntensity = 1.8f;
    [SerializeField, Range(0.01f, 0.1f)] private float muzzleLightSeconds = 0.03f;
    [SerializeField] private bool barrelSmokeEnabled = true;
    [SerializeField, Range(0.5f, 5f)] private float casingLifetimeSeconds = 3f;
    [SerializeField, Range(0f, 1f)] private float localGunshotVolume = 0.55f;
    [SerializeField, Range(0f, 1f)] private float worldGunshotVolume = 0.7f;
    [SerializeField, Range(0f, 1f)] private float impactVolume = 0.35f;
    [SerializeField, Range(0f, 1f)] private float casingVolume = 0.16f;
    [SerializeField, Range(0f, 1f)] private float nearMissVolume = 0.34f;
    [SerializeField, Range(0.2f, 2f)] private float nearMissRadius = 0.85f;

    private enum SoundKind
    {
        Rifle, Pistol, Smg, Shotgun, Sniper, Suppressed,
        Concrete, Metal, Wood, Dirt, Glass, Water, Flesh, Armor,
        Casing, NearMiss, Count
    }

    private sealed class MuzzleLight
    {
        public GameObject Object;
        public Light Light;
        public float Born;
        public Transform SourceMuzzle;
        public Vector3 LocalOffset;
    }

    private sealed class MuzzleSmoke
    {
        public GameObject Object;
        public ParticleSystem Particles;
        public ParticleSystemRenderer Renderer;
        public MaterialPropertyBlock Properties;
        public float Born;
        public float Lifetime;
    }

    private sealed class ImpactBurst
    {
        public GameObject Object;
        public ParticleSystem Particles;
        public ParticleSystemRenderer Renderer;
        public MaterialPropertyBlock Properties;
        public float AvailableAfter;
    }

    private sealed class ImpactMark
    {
        public GameObject Object;
        public Transform Transform;
        public MeshFilter Filter;
        public MeshRenderer Renderer;
        public MaterialPropertyBlock Properties;
        public Color Color;
        public float Born;
        public float Lifetime;
    }

    private sealed class WaterRipple
    {
        public GameObject Object;
        public Transform Transform;
        public LineRenderer Renderer;
        public MaterialPropertyBlock Properties;
        public Vector3 InitialLocalScale;
        public float Born;
    }

    private sealed class Casing
    {
        public GameObject Object;
        public Transform Transform;
        public Vector3 Velocity;
        public Vector3 AngularVelocity;
        public float Born;
        public float Lifetime;
        public int Contacts;
    }

    private sealed class AudioVoice
    {
        public GameObject Object;
        public AudioSource Source;
        public float Started;
        public float BaseVolume;
        public Cs2AudioChannel Channel;
    }

    private sealed class AudioClipSet
    {
        public AudioClip[] Clips;
        public int LastIndex = -1;

        public AudioClip Next()
        {
            if (Clips.Length == 1) return Clips[0];
            int index = UnityEngine.Random.Range(0, Clips.Length);
            if (index == LastIndex)
                index = (index + 1 + UnityEngine.Random.Range(0, Clips.Length - 1)) % Clips.Length;
            LastIndex = index;
            return Clips[index];
        }
    }

    private readonly List<MuzzleLight> muzzleLights = new List<MuzzleLight>(MaxMuzzleLights);
    private readonly List<MuzzleSmoke> muzzleSmokes =
        new List<MuzzleSmoke>(MaxMuzzleSmokeBursts);
    private readonly List<ImpactBurst> impactBursts = new List<ImpactBurst>(MaxImpactBursts);
    private readonly List<ImpactMark> impactMarks = new List<ImpactMark>(MaxImpactMarks);
    private readonly List<WaterRipple> waterRipples = new List<WaterRipple>(MaxWaterRipples);
    private readonly List<Casing> casings = new List<Casing>(MaxCasings);
    private readonly List<AudioVoice> audioVoices = new List<AudioVoice>(MaxAudioVoices);
    private readonly Dictionary<string, AudioClipSet> gunshotClips =
        new Dictionary<string, AudioClipSet>(StringComparer.OrdinalIgnoreCase);
    private readonly AudioClipSet[] materialClips = new AudioClipSet[(int)SoundKind.Count];
    private readonly bool[] materialClipsLoaded = new bool[(int)SoundKind.Count];
    private readonly int[] recentNearMissIds = new int[NearMissHistory];
    private readonly RaycastHit[] casingContactHits = new RaycastHit[8];
    private int nextNearMissId;
    private AudioClip[] generatedClips;
    private Material particleMaterial;
    private Material muzzleSmokeMaterial;
    private Material markMaterial;
    private Material glassCrackMaterial;
    private Material rippleMaterial;
    private Material casingMaterial;
    private readonly Dictionary<string, Material> sourceDecalMaterials =
        new Dictionary<string, Material>(StringComparer.Ordinal);
    private Mesh markQuadMesh;
    private Mesh glassCrackMesh;
    private Mesh casingMesh;

    /// <summary>Play an immediate local or spatial world gunshot at the weapon.</summary>
    public static void PlayGunshot(Vector3 position, string weaponId, bool firstPerson)
    {
        Cs2ShotEffects effects = GetInstance();
        if (effects == null) return;
        Kind kind = GetKind(weaponId);
        AudioClip clip = effects.GetGunshotClip(weaponId, kind);
        effects.PlayAudio(clip, position,
            firstPerson ? effects.localGunshotVolume : effects.worldGunshotVolume,
            firstPerson, 90f, firstPerson ? 45 : 110,
            Cs2AudioChannel.Weapon);
    }

    /// <summary>Launch a visual casing from the weapon. No physics collider is created.</summary>
    public static void PlayCasing(Vector3 origin, Vector3 forward, Vector3 right,
        string weaponId, bool firstPerson)
    {
        Cs2ShotEffects effects = GetInstance();
        if (effects == null || string.Equals(weaponId, "weapon_revolver",
                StringComparison.OrdinalIgnoreCase)) return;
        effects.ShowCasing(origin, forward, right, GetKind(weaponId), firstPerson);
    }

    /// <summary>
    /// Present an actual ray impact. The shared material classifier used by
    /// penetration selects visual and audio response. The hit collider keeps
    /// marks attached to moving geometry. Sky and empty space emit nothing.
    /// </summary>
    public static void PlayImpact(Vector3 point, Vector3 normal, Vector3 incoming,
        Collider hitCollider, bool flesh, bool armored = false, bool isExit = false)
    {
        if (hitCollider == null) return;
        Cs2ShotEffects effects = GetInstance();
        if (effects == null) return;
        Cs2BulletMaterial material = flesh
            ? Cs2BulletMaterial.Flesh : Cs2BulletMaterials.Classify(hitCollider);
        if (material == Cs2BulletMaterial.Sky) return;
        effects.ShowImpact(point, normal, incoming, hitCollider, material, armored, isExit);
    }

    /// <summary>
    /// Play at most one near miss per shot ID for the local listener. Call only
    /// for an unobstructed, resolved shot segment; a wall must truncate it.
    /// </summary>
    public static void PlayNearMiss(Vector3 segmentStart, Vector3 segmentEnd,
        Vector3 listenerPosition, int shotId)
    {
        Cs2ShotEffects effects = GetInstance();
        if (effects == null) return;
        Vector3 segment = segmentEnd - segmentStart;
        float lengthSquared = segment.sqrMagnitude;
        if (lengthSquared < 0.25f) return;
        float t = Vector3.Dot(listenerPosition - segmentStart, segment) / lengthSquared;
        if (t <= 0.05f || t >= 0.98f) return;
        Vector3 closest = segmentStart + segment * t;
        if ((listenerPosition - closest).sqrMagnitude >
            effects.nearMissRadius * effects.nearMissRadius) return;
        if (shotId != 0)
        {
            for (int i = 0; i < NearMissHistory; i++)
                if (effects.recentNearMissIds[i] == shotId) return;
            effects.recentNearMissIds[effects.nextNearMissId++ % NearMissHistory] = shotId;
        }
        effects.PlayAudio(effects.GetClip(SoundKind.NearMiss), closest,
            effects.nearMissVolume, false, 12f, 100);
    }

    private void InitializePresentation()
    {
        generatedClips = new AudioClip[(int)SoundKind.Count];
        Cs2AudioSettings.VolumesChanged += RefreshAudioVoiceVolumes;
    }

    private void ShowMuzzleExtras(Transform muzzle, Vector3 position,
        Vector3 forward, Kind kind,
        bool firstPerson)
    {
        if (barrelSmokeEnabled)
            ShowMuzzleSmoke(position, forward, firstPerson);
        if (!muzzleLightEnabled || kind == Kind.Suppressed || muzzleLightIntensity <= 0f)
            return;
        MuzzleLight light = AcquireMuzzleLight();
        light.Object.transform.position = position;
        light.SourceMuzzle = muzzle;
        if (muzzle != null)
            light.LocalOffset = muzzle.InverseTransformPoint(position);
        light.Light.intensity = muzzleLightIntensity *
            (kind == Kind.Sniper || kind == Kind.Shotgun ? 1.2f : 1f);
        light.Light.range = firstPerson ? 1.25f : 1.7f;
        light.Born = Time.unscaledTime;
        light.Object.SetActive(true);
    }

    private void ShowMuzzleSmoke(Vector3 position, Vector3 forward,
        bool firstPerson)
    {
        if (muzzleSmokeMaterial == null)
        {
            Texture2D source = Resources.Load<Texture2D>(
                "ShotEffects/Muzzle/smoke");
            if (source == null || shotTextureShader == null) return;
            muzzleSmokeMaterial = new Material(shotTextureShader)
            {
                name = "CS2 sourced muzzle smoke"
            };
            muzzleSmokeMaterial.SetTexture("_MainTex", source);
            muzzleSmokeMaterial.SetColor("_Color", Color.white);
            muzzleSmokeMaterial.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            muzzleSmokeMaterial.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            muzzleSmokeMaterial.SetFloat("_Additive", 0f);
            muzzleSmokeMaterial.renderQueue = (int)RenderQueue.Transparent;
        }

        MuzzleSmoke smoke = AcquireMuzzleSmoke();
        smoke.Object.layer = WorldLayer;
        smoke.Object.transform.position = position;
        smoke.Object.SetActive(true);
        smoke.Particles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        smoke.Born = Time.unscaledTime;
        smoke.Lifetime = 0.5f;
        smoke.Properties.SetColor("_Color", new Color(0.8f, 0.82f, 0.83f, 0.24f));
        smoke.Renderer.SetPropertyBlock(smoke.Properties);
        smoke.Particles.Play();

        Vector3 axis = forward.sqrMagnitude > 0.0001f
            ? forward.normalized : Vector3.forward;
        for (int i = 0; i < 2; i++)
        {
            ParticleSystem.EmitParams emission = new ParticleSystem.EmitParams
            {
                position = axis * (i == 0 ? 0.012f : 0.028f),
                velocity = axis * UnityEngine.Random.Range(0.10f, 0.18f) +
                    Vector3.up * UnityEngine.Random.Range(0.035f, 0.085f) +
                    UnityEngine.Random.insideUnitSphere * 0.025f,
                startSize = UnityEngine.Random.Range(0.065f, 0.09f),
                startLifetime = i == 0
                    ? UnityEngine.Random.Range(0.22f, 0.32f)
                    : UnityEngine.Random.Range(0.38f, 0.48f),
                rotation = UnityEngine.Random.Range(0f, Mathf.PI * 2f)
            };
            smoke.Particles.Emit(emission, 1);
        }
    }

    private void ShowImpact(Vector3 point, Vector3 normal, Vector3 incoming,
        Collider hitCollider, Cs2BulletMaterial material, bool armored, bool isExit)
    {
        if (normal.sqrMagnitude < 0.1f)
            normal = incoming.sqrMagnitude > 0.0001f ? -incoming.normalized : Vector3.up;
        else normal.Normalize();

        Color particles;
        Color mark;
        int count;
        float speed;
        float size;
        float lifetime;
        float gravity;
        float markSize;
        SoundKind sound;
        switch (material)
        {
            case Cs2BulletMaterial.Metal:
                particles = new Color(1f, 0.73f, 0.32f, 0.9f);
                mark = new Color(0.11f, 0.095f, 0.07f, 0.75f);
                count = 7; speed = 2.2f; size = 0.014f; lifetime = 0.24f;
                gravity = 0.45f; markSize = 6.6f * FirstPersonViewer.MetersPerSourceUnit;
                sound = SoundKind.Metal;
                break;
            case Cs2BulletMaterial.Wood:
                particles = new Color(0.47f, 0.31f, 0.17f, 0.8f);
                mark = new Color(0.12f, 0.08f, 0.045f, 0.7f);
                count = 6; speed = 1.2f; size = 0.027f; lifetime = 0.3f;
                gravity = 0.75f; markSize = 7.7f * FirstPersonViewer.MetersPerSourceUnit;
                sound = SoundKind.Wood;
                break;
            case Cs2BulletMaterial.Dirt:
                particles = new Color(0.52f, 0.43f, 0.31f, 0.62f);
                mark = new Color(0.25f, 0.2f, 0.14f, 0.5f);
                count = 8; speed = 0.9f; size = 0.035f; lifetime = 0.38f;
                gravity = 0.4f; markSize = 5.8f * FirstPersonViewer.MetersPerSourceUnit;
                sound = SoundKind.Dirt;
                break;
            case Cs2BulletMaterial.Glass:
                particles = new Color(0.72f, 0.88f, 0.94f, 0.7f);
                mark = new Color(0.78f, 0.94f, 1f, 0.72f);
                count = 9; speed = 1.6f; size = 0.017f; lifetime = 0.3f;
                gravity = 0.7f; markSize = 8.1f * FirstPersonViewer.MetersPerSourceUnit;
                sound = SoundKind.Glass;
                break;
            case Cs2BulletMaterial.Water:
                particles = new Color(0.58f, 0.77f, 0.86f, 0.52f);
                mark = Color.clear;
                count = 10; speed = 1.1f; size = 0.035f; lifetime = 0.38f;
                gravity = 1f; markSize = 0f; sound = SoundKind.Water;
                break;
            case Cs2BulletMaterial.Flesh:
                particles = armored
                    ? new Color(0.68f, 0.72f, 0.73f, 0.68f)
                    : new Color(0.56f, 0.085f, 0.06f, 0.62f);
                mark = Color.clear;
                count = armored ? 4 : 6; speed = 0.6f; size = 0.025f;
                lifetime = 0.2f; gravity = 0.55f; markSize = 0f;
                sound = armored ? SoundKind.Armor : SoundKind.Flesh;
                break;
            default:
                particles = new Color(0.58f, 0.56f, 0.52f, 0.65f);
                mark = new Color(0.11f, 0.105f, 0.095f, 0.72f);
                count = 7; speed = 1.05f; size = 0.028f; lifetime = 0.34f;
                gravity = 0.55f; markSize = 5.8f * FirstPersonViewer.MetersPerSourceUnit;
                sound = SoundKind.Concrete;
                break;
        }

        float scale = isExit ? 0.8f : 1f;
        EmitBurst(point + normal * 0.008f, normal, particles,
            Mathf.Max(2, Mathf.RoundToInt(count * scale)), speed * scale,
            size, gravity, lifetime, 0.85f);
        if (markSize > 0f)
            ShowMark(point, normal, hitCollider, material, mark, markSize, scale);
        if (material == Cs2BulletMaterial.Water)
            ShowWaterRipple(point, normal, hitCollider);
        PlayAudio(GetClip(sound), point, impactVolume * (isExit ? 0.7f : 1f),
            false, 25f);
    }

    private void ShowWaterRipple(Vector3 point, Vector3 normal, Collider hitCollider)
    {
        if (rippleMaterial == null)
            rippleMaterial = CreateEffectMaterial("CS2 water ripples", 0f);
        if (rippleMaterial == null) return;
        WaterRipple ripple = AcquireWaterRipple();
        ripple.Transform.SetParent(transform, true);
        ripple.Transform.position = point + normal * 0.005f;
        ripple.Transform.rotation = Quaternion.LookRotation(normal);
        ripple.Transform.localScale = Vector3.one * 0.08f;
        ripple.Transform.SetParent(hitCollider.transform, true);
        ripple.InitialLocalScale = ripple.Transform.localScale;
        ripple.Born = Time.unscaledTime;
        ripple.Renderer.sharedMaterial = rippleMaterial;
        ripple.Properties.SetColor("_Color", new Color(0.65f, 0.85f, 0.95f, 0.45f));
        ripple.Renderer.SetPropertyBlock(ripple.Properties);
        ripple.Object.SetActive(true);
    }

    private void ShowMark(Vector3 point, Vector3 normal, Collider hitCollider,
        Cs2BulletMaterial surface, Color fallbackColor, float fallbackSize, float scale)
    {
        string textureName = GetSourceDecalName(surface, hitCollider);
        Material sourceMaterial = GetSourceDecalMaterial(textureName);
        if (sourceMaterial == null && markMaterial == null)
            markMaterial = CreateEffectMaterial("CS2 bullet marks", 1f);
        if (sourceMaterial == null && markMaterial == null) return;
        float widthSourceUnits;
        float varianceSourceUnits;
        GetSourceDecalFootprint(textureName, out widthSourceUnits,
            out varianceSourceUnits);
        // Preserve each VMAT's projected footprint. The +/- draw is an
        // approximation of its size-variance field in this flat-quad renderer.
        float width = sourceMaterial != null
            ? (widthSourceUnits + UnityEngine.Random.Range(
                -varianceSourceUnits, varianceSourceUnits)) *
                FirstPersonViewer.MetersPerSourceUnit
            : fallbackSize;
        Color color = sourceMaterial != null
            ? SourceDecalTint(surface) : fallbackColor;
        ImpactMark mark = AcquireImpactMark();
        mark.Transform.SetParent(transform, true);
        mark.Filter.sharedMesh = markQuadMesh;
        mark.Transform.position = point + normal * 0.003f;
        mark.Transform.rotation = Quaternion.LookRotation(normal) *
            Quaternion.AngleAxis(UnityEngine.Random.Range(0f, 360f), Vector3.forward);
        mark.Transform.localScale = Vector3.one * (width * scale);
        mark.Transform.SetParent(hitCollider.transform, true);
        mark.Renderer.sharedMaterial = sourceMaterial != null
            ? sourceMaterial : markMaterial;
        mark.Color = color;
        mark.Born = Time.unscaledTime;
        mark.Lifetime = UnityEngine.Random.Range(5f, 9f);
        mark.Properties.SetColor("_Color", color);
        mark.Renderer.SetPropertyBlock(mark.Properties);
        mark.Object.SetActive(true);
    }

    private static string GetSourceDecalName(Cs2BulletMaterial surface,
        Collider hitCollider)
    {
        Cs2BulletMaterialOverride setting = hitCollider != null
            ? hitCollider.GetComponentInParent<Cs2BulletMaterialOverride>() : null;
        string sourceSurface = setting != null ? setting.SurfaceProperty : null;
        if (surface == Cs2BulletMaterial.Concrete ||
            surface == Cs2BulletMaterial.Unknown)
        {
            string name = hitCollider != null ? hitCollider.name : string.Empty;
            if (string.Equals(sourceSurface, "brick", StringComparison.OrdinalIgnoreCase) ||
                name.IndexOf("brick", StringComparison.OrdinalIgnoreCase) >= 0)
                return "brick" + UnityEngine.Random.Range(1, 4);
            if (string.Equals(sourceSurface, "plaster", StringComparison.OrdinalIgnoreCase) ||
                name.IndexOf("plaster", StringComparison.OrdinalIgnoreCase) >= 0)
                return "plaster" + UnityEngine.Random.Range(1, 5);
        }
        switch (surface)
        {
            case Cs2BulletMaterial.Metal:
                return "metal" + UnityEngine.Random.Range(1, 5);
            case Cs2BulletMaterial.Wood:
                return "wood" + UnityEngine.Random.Range(1, 5);
            case Cs2BulletMaterial.Dirt:
                if (string.Equals(sourceSurface, "sand", StringComparison.OrdinalIgnoreCase))
                    return "sand" + UnityEngine.Random.Range(1, 5);
                return "dirt" + UnityEngine.Random.Range(1, 5);
            case Cs2BulletMaterial.Glass:
                return "glass" + UnityEngine.Random.Range(1, 5);
            case Cs2BulletMaterial.Concrete:
                return "concrete" + UnityEngine.Random.Range(1, 6);
            default:
                return "concrete" + UnityEngine.Random.Range(1, 6);
        }
    }

    // Full projected widths and size variance from CS2's impact VMATs, in Source units.
    private static void GetSourceDecalFootprint(string textureName,
        out float width, out float variance)
    {
        switch (textureName)
        {
            case "concrete1": width = 5.8f; variance = 0.5f; return;
            case "concrete2": width = 6.9f; variance = 1.25f; return;
            case "concrete3":
            case "concrete4": width = 6.9f; variance = 1.25f; return;
            case "concrete5": width = 6.9f; variance = 1f; return;
            case "metal1":
            case "metal2":
            case "metal3":
            case "metal4": width = 6.6f; variance = 0.5f; return;
            case "wood1": width = 7.7f; variance = 0.6f; return;
            case "wood2": width = 8.8f; variance = 1f; return;
            case "wood3": width = 7.7f; variance = 0.2f; return;
            case "wood4": width = 8.8f; variance = 1f; return;
            case "dirt1": width = 5.8f; variance = 0.75f; return;
            case "dirt2": width = 5.8f; variance = 0.5f; return;
            case "dirt3": width = 5.8f; variance = 1f; return;
            case "dirt4": width = 5.8f; variance = 0.75f; return;
            case "sand1": width = 5.8f; variance = 0.75f; return;
            case "sand2": width = 5.8f; variance = 0.5f; return;
            case "sand3": width = 5.8f; variance = 1f; return;
            case "sand4": width = 5.8f; variance = 0.75f; return;
            case "glass1":
            case "glass2":
            case "glass3":
            case "glass4": width = 8.1f; variance = 0.5f; return;
            case "brick1":
            case "brick2":
            case "brick3": width = 5.8f; variance = 1f; return;
            case "plaster1": width = 9.2f; variance = 0.5f; return;
            case "plaster2": width = 8.1f; variance = 0.5f; return;
            case "plaster3": width = 5.8f; variance = 0.5f; return;
            case "plaster4": width = 6.9f; variance = 0.5f; return;
            default: width = 5.8f; variance = 0f; return;
        }
    }

    private Material GetSourceDecalMaterial(string textureName)
    {
        if (shotTextureShader == null) return null;
        Material material;
        if (sourceDecalMaterials.TryGetValue(textureName, out material))
            return material;
        Texture2D source = Resources.Load<Texture2D>(
            "ShotEffects/Decals/" + textureName);
        if (source == null) return null;
        material = new Material(shotTextureShader)
        {
            name = "CS2 source decal " + textureName,
            renderQueue = (int)RenderQueue.Transparent
        };
        material.SetTexture("_MainTex", source);
        material.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
        material.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
        sourceDecalMaterials.Add(textureName, material);
        return material;
    }

    private static Color SourceDecalTint(Cs2BulletMaterial surface)
    {
        switch (surface)
        {
            case Cs2BulletMaterial.Metal:
                return new Color(0.63f, 0.65f, 0.67f, 0.72f);
            case Cs2BulletMaterial.Wood:
                return new Color(1f, 1f, 1f, 0.86f);
            case Cs2BulletMaterial.Dirt:
                return new Color(0.82f, 0.8f, 0.75f, 0.64f);
            case Cs2BulletMaterial.Glass:
                return new Color(0.85f, 0.95f, 1f, 0.72f);
            default:
                return new Color(0.72f, 0.72f, 0.72f, 0.77f);
        }
    }

    private void ShowGlassCrack(Vector3 point, Vector3 normal,
        Collider hitCollider, Color color, float size)
    {
        if (glassCrackMaterial == null)
            glassCrackMaterial = CreateEffectMaterial("CS2 glass cracks", 0f);
        if (glassCrackMaterial == null) return;
        if (glassCrackMesh == null) glassCrackMesh = BuildGlassCrackMesh();
        ImpactMark crack = AcquireImpactMark();
        crack.Transform.SetParent(transform, true);
        crack.Transform.position = point + normal * 0.004f;
        crack.Transform.rotation = Quaternion.LookRotation(normal) *
            Quaternion.AngleAxis(UnityEngine.Random.Range(0f, 360f), Vector3.forward);
        crack.Transform.localScale = Vector3.one *
            (size * UnityEngine.Random.Range(0.85f, 1.15f));
        crack.Transform.SetParent(hitCollider.transform, true);
        crack.Filter.sharedMesh = glassCrackMesh;
        crack.Renderer.sharedMaterial = glassCrackMaterial;
        crack.Color = color;
        crack.Born = Time.unscaledTime;
        crack.Lifetime = UnityEngine.Random.Range(8f, 14f);
        crack.Properties.SetColor("_Color", color);
        crack.Renderer.SetPropertyBlock(crack.Properties);
        crack.Object.SetActive(true);
    }

    private void EmitBurst(Vector3 position, Vector3 direction, Color color,
        int count, float speed, float size, float gravity, float lifetime,
        float spread)
    {
        if (particleMaterial == null)
            particleMaterial = CreateEffectMaterial("CS2 shot particles", 1f);
        if (particleMaterial == null) return;
        ImpactBurst burst = AcquireImpactBurst();
        burst.Object.transform.position = position;
        burst.Object.SetActive(true);
        ParticleSystem particles = burst.Particles;
        particles.Clear();
        burst.Properties.SetColor("_Color", color);
        burst.Renderer.SetPropertyBlock(burst.Properties);
        ParticleSystem.MainModule main = particles.main;
        main.gravityModifier = gravity;
        particles.Play();
        Vector3 axis = direction.sqrMagnitude > 0.0001f ? direction.normalized : Vector3.up;
        for (int i = 0; i < count; i++)
        {
            Vector3 random = UnityEngine.Random.onUnitSphere;
            Vector3 velocity = (axis + random * spread).normalized *
                speed * UnityEngine.Random.Range(0.4f, 1.1f);
            ParticleSystem.EmitParams emission = new ParticleSystem.EmitParams
            {
                position = Vector3.zero,
                velocity = velocity,
                startColor = color,
                startSize = size * UnityEngine.Random.Range(0.65f, 1.35f),
                startLifetime = lifetime * UnityEngine.Random.Range(0.7f, 1.2f)
            };
            particles.Emit(emission, 1);
        }
        burst.AvailableAfter = Time.time + lifetime * 1.3f;
    }

    private void ShowCasing(Vector3 origin, Vector3 forward, Vector3 right,
        Kind kind, bool firstPerson)
    {
        if (casingMesh == null) casingMesh = BuildCasingMesh();
        if (casingMaterial == null) casingMaterial = CreateCasingMaterial();
        if (casingMaterial == null) return;
        Casing casing = AcquireCasing();
        Vector3 aim = forward.sqrMagnitude > 0.0001f ? forward.normalized : Vector3.forward;
        Vector3 eject = right.sqrMagnitude > 0.0001f ? right.normalized : Vector3.right;
        casing.Transform.position = origin + eject * 0.045f - aim * 0.065f;
        casing.Transform.rotation = UnityEngine.Random.rotation;
        float power = kind == Kind.Sniper || kind == Kind.Shotgun ? 0.8f : 1f;
        if (firstPerson) power *= 0.85f;
        casing.Velocity = (eject * UnityEngine.Random.Range(1.2f, 2.2f) +
            Vector3.up * UnityEngine.Random.Range(1.1f, 2.1f) - aim * 0.35f) * power;
        casing.AngularVelocity = UnityEngine.Random.onUnitSphere *
            UnityEngine.Random.Range(700f, 1250f);
        casing.Born = Time.unscaledTime;
        casing.Lifetime = casingLifetimeSeconds * UnityEngine.Random.Range(0.85f, 1.15f);
        casing.Contacts = 0;
        // The position supplied by the caller is in world-camera space, even
        // when the weapon model is drawn on the separate viewmodel layer.
        casing.Object.layer = WorldLayer;
        casing.Object.SetActive(true);
    }

    private void UpdatePresentation(float now, float dt)
    {
        for (int i = 0; i < muzzleSmokes.Count; i++)
        {
            MuzzleSmoke smoke = muzzleSmokes[i];
            if (!smoke.Object.activeSelf) continue;
            float fraction = (now - smoke.Born) / smoke.Lifetime;
            if (fraction >= 1f)
            {
                smoke.Particles.Stop(true,
                    ParticleSystemStopBehavior.StopEmittingAndClear);
                smoke.Object.SetActive(false);
                continue;
            }
            float fade = 1f - Mathf.SmoothStep(0f, 1f, fraction);
            smoke.Properties.SetColor("_Color",
                new Color(0.8f, 0.82f, 0.83f, 0.24f * fade));
            smoke.Renderer.SetPropertyBlock(smoke.Properties);
        }
        for (int i = 0; i < muzzleLights.Count; i++)
        {
            MuzzleLight light = muzzleLights[i];
            if (!light.Object.activeSelf) continue;
            if (now - light.Born >= muzzleLightSeconds)
            {
                light.Object.SetActive(false);
                light.SourceMuzzle = null;
                continue;
            }
            if (light.SourceMuzzle != null)
                light.Object.transform.position =
                    light.SourceMuzzle.TransformPoint(light.LocalOffset);
        }
        for (int i = 0; i < impactMarks.Count; i++)
        {
            ImpactMark mark = impactMarks[i];
            if (mark.Object == null)
            {
                impactMarks.RemoveAt(i--);
                continue;
            }
            if (!mark.Object.activeSelf) continue;
            float fraction = (now - mark.Born) / mark.Lifetime;
            if (fraction >= 1f)
            {
                mark.Object.SetActive(false);
                mark.Transform.SetParent(transform, true);
                continue;
            }
            if (fraction < 0.7f) continue;
            Color tint = mark.Color;
            tint.a *= Mathf.Clamp01((1f - fraction) / 0.3f);
            mark.Properties.SetColor("_Color", tint);
            mark.Renderer.SetPropertyBlock(mark.Properties);
        }
        for (int i = 0; i < waterRipples.Count; i++)
        {
            WaterRipple ripple = waterRipples[i];
            if (ripple.Object == null)
            {
                waterRipples.RemoveAt(i--);
                continue;
            }
            if (!ripple.Object.activeSelf) continue;
            float age = (now - ripple.Born) / 0.55f;
            if (age >= 1f)
            {
                ripple.Object.SetActive(false);
                ripple.Transform.SetParent(transform, true);
                continue;
            }
            ripple.Transform.localScale = ripple.InitialLocalScale * (1f + age * 2.625f);
            Color tint = new Color(0.65f, 0.85f, 0.95f, 0.45f * (1f - age));
            ripple.Properties.SetColor("_Color", tint);
            ripple.Renderer.SetPropertyBlock(ripple.Properties);
        }
        for (int i = 0; i < casings.Count; i++)
        {
            Casing casing = casings[i];
            if (!casing.Object.activeSelf) continue;
            if (now - casing.Born >= casing.Lifetime)
            {
                casing.Object.SetActive(false);
                continue;
            }
            if (casing.Contacts >= 2) continue;
            Vector3 start = casing.Transform.position;
            casing.Velocity += Physics.gravity * dt;
            Vector3 motion = casing.Velocity * dt;
            float distance = motion.magnitude;
            bool contact = false;
            if (distance > 0.0001f)
            {
                int hits = Physics.RaycastNonAlloc(start, motion / distance,
                    casingContactHits, distance + 0.012f, Cs2LocalMatch.HitMask,
                    QueryTriggerInteraction.Ignore);
                float nearest = float.PositiveInfinity;
                RaycastHit ground = default(RaycastHit);
                for (int h = 0; h < hits; h++)
                {
                    RaycastHit hit = casingContactHits[h];
                    if (hit.collider == null || hit.normal.y < 0.25f ||
                        hit.collider.GetComponentInParent<Cs2Damageable>() != null ||
                        hit.distance >= nearest) continue;
                    nearest = hit.distance;
                    ground = hit;
                    contact = true;
                }
                if (contact)
                {
                    casing.Transform.position = ground.point + ground.normal * 0.012f;
                    casing.Contacts++;
                    if (casing.Contacts == 1)
                    {
                        casing.Velocity = Vector3.Reflect(casing.Velocity, ground.normal) * 0.25f;
                        casing.AngularVelocity *= 0.45f;
                        PlayAudio(GetClip(SoundKind.Casing), ground.point,
                            casingVolume, false, 8f);
                    }
                    else casing.Velocity = Vector3.zero;
                }
            }
            if (!contact) casing.Transform.position += motion;
            casing.Transform.Rotate(casing.AngularVelocity * dt, Space.World);
        }
    }

    private MuzzleLight AcquireMuzzleLight()
    {
        for (int i = 0; i < muzzleLights.Count; i++)
            if (!muzzleLights[i].Object.activeSelf) return muzzleLights[i];
        if (muzzleLights.Count >= MaxMuzzleLights)
        {
            MuzzleLight oldest = muzzleLights[0];
            for (int i = 1; i < muzzleLights.Count; i++)
                if (muzzleLights[i].Born < oldest.Born) oldest = muzzleLights[i];
            return oldest;
        }
        GameObject go = new GameObject("Muzzle light");
        go.transform.SetParent(transform, false);
        Light source = go.AddComponent<Light>();
        source.type = LightType.Point;
        source.color = new Color(1f, 0.68f, 0.32f);
        source.shadows = LightShadows.None;
        MuzzleLight created = new MuzzleLight { Object = go, Light = source };
        muzzleLights.Add(created);
        return created;
    }

    private MuzzleSmoke AcquireMuzzleSmoke()
    {
        for (int i = 0; i < muzzleSmokes.Count; i++)
            if (!muzzleSmokes[i].Object.activeSelf) return muzzleSmokes[i];
        if (muzzleSmokes.Count >= MaxMuzzleSmokeBursts)
        {
            MuzzleSmoke oldest = muzzleSmokes[0];
            for (int i = 1; i < muzzleSmokes.Count; i++)
                if (muzzleSmokes[i].Born < oldest.Born) oldest = muzzleSmokes[i];
            return oldest;
        }

        GameObject go = new GameObject("Muzzle smoke");
        go.transform.SetParent(transform, false);
        ParticleSystem particles = go.AddComponent<ParticleSystem>();
        particles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        ParticleSystem.MainModule main = particles.main;
        main.loop = false;
        main.playOnAwake = false;
        main.duration = 0.05f;
        main.startSpeed = 0f;
        main.startLifetime = 0.5f;
        main.startSize = 0.075f;
        main.maxParticles = 4;
        // The effect root is placed at the muzzle for each shot, then remains
        // stationary while these short-lived particles drift away from it.
        main.simulationSpace = ParticleSystemSimulationSpace.Local;
        ParticleSystem.EmissionModule emission = particles.emission;
        emission.enabled = false;
        ParticleSystem.ShapeModule shape = particles.shape;
        shape.enabled = false;
        ParticleSystemRenderer renderer = go.GetComponent<ParticleSystemRenderer>();
        renderer.renderMode = ParticleSystemRenderMode.Billboard;
        renderer.sharedMaterial = muzzleSmokeMaterial;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        MuzzleSmoke created = new MuzzleSmoke
        {
            Object = go,
            Particles = particles,
            Renderer = renderer,
            Properties = new MaterialPropertyBlock()
        };
        muzzleSmokes.Add(created);
        return created;
    }

    private ImpactBurst AcquireImpactBurst()
    {
        float now = Time.time;
        for (int i = 0; i < impactBursts.Count; i++)
            if (impactBursts[i].AvailableAfter <= now) return impactBursts[i];
        if (impactBursts.Count >= MaxImpactBursts)
        {
            ImpactBurst oldest = impactBursts[0];
            for (int i = 1; i < impactBursts.Count; i++)
                if (impactBursts[i].AvailableAfter < oldest.AvailableAfter)
                    oldest = impactBursts[i];
            return oldest;
        }
        GameObject go = new GameObject("Bullet impact particles");
        go.transform.SetParent(transform, false);
        ParticleSystem particles = go.AddComponent<ParticleSystem>();
        particles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        ParticleSystem.MainModule main = particles.main;
        main.loop = false;
        main.playOnAwake = false;
        main.duration = 0.05f;
        main.startSpeed = 0f;
        main.startLifetime = 0.3f;
        main.startSize = 0.025f;
        main.maxParticles = 32;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        ParticleSystem.EmissionModule emission = particles.emission;
        emission.enabled = false;
        ParticleSystem.ShapeModule shape = particles.shape;
        shape.enabled = false;
        ParticleSystemRenderer renderer = go.GetComponent<ParticleSystemRenderer>();
        renderer.renderMode = ParticleSystemRenderMode.Billboard;
        renderer.sharedMaterial = particleMaterial;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        ImpactBurst created = new ImpactBurst
        {
            Object = go, Particles = particles, Renderer = renderer,
            Properties = new MaterialPropertyBlock()
        };
        impactBursts.Add(created);
        return created;
    }

    private ImpactMark AcquireImpactMark()
    {
        ImpactMark oldest = null;
        for (int i = 0; i < impactMarks.Count; i++)
        {
            ImpactMark mark = impactMarks[i];
            if (mark.Object == null)
            {
                impactMarks.RemoveAt(i--);
                continue;
            }
            if (!mark.Object.activeSelf) return mark;
            if (oldest == null || mark.Born < oldest.Born) oldest = mark;
        }
        if (impactMarks.Count >= MaxImpactMarks)
        {
            oldest.Transform.SetParent(transform, true);
            return oldest;
        }
        GameObject go = GameObject.CreatePrimitive(PrimitiveType.Quad);
        go.name = "Bullet impact mark";
        go.transform.SetParent(transform, false);
        Collider collider = go.GetComponent<Collider>();
        if (collider != null) collider.enabled = false;
        MeshRenderer renderer = go.GetComponent<MeshRenderer>();
        MeshFilter filter = go.GetComponent<MeshFilter>();
        if (markQuadMesh == null) markQuadMesh = filter.sharedMesh;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.sharedMaterial = markMaterial;
        ImpactMark created = new ImpactMark
        {
            Object = go, Transform = go.transform, Filter = filter, Renderer = renderer,
            Properties = new MaterialPropertyBlock()
        };
        impactMarks.Add(created);
        return created;
    }

    private Casing AcquireCasing()
    {
        Casing oldest = null;
        for (int i = 0; i < casings.Count; i++)
        {
            Casing casing = casings[i];
            if (!casing.Object.activeSelf) return casing;
            if (oldest == null || casing.Born < oldest.Born) oldest = casing;
        }
        if (casings.Count >= MaxCasings) return oldest;
        GameObject go = new GameObject("Spent casing");
        go.transform.SetParent(transform, false);
        MeshFilter filter = go.AddComponent<MeshFilter>();
        filter.sharedMesh = casingMesh;
        MeshRenderer renderer = go.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = casingMaterial;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        Casing created = new Casing { Object = go, Transform = go.transform };
        casings.Add(created);
        return created;
    }

    private WaterRipple AcquireWaterRipple()
    {
        WaterRipple oldest = null;
        for (int i = 0; i < waterRipples.Count; i++)
        {
            WaterRipple ripple = waterRipples[i];
            if (ripple.Object == null)
            {
                waterRipples.RemoveAt(i--);
                continue;
            }
            if (!ripple.Object.activeSelf) return ripple;
            if (oldest == null || ripple.Born < oldest.Born) oldest = ripple;
        }
        if (waterRipples.Count >= MaxWaterRipples)
        {
            oldest.Transform.SetParent(transform, true);
            return oldest;
        }
        GameObject go = new GameObject("Bullet water ripple");
        go.transform.SetParent(transform, false);
        LineRenderer line = go.AddComponent<LineRenderer>();
        line.useWorldSpace = false;
        line.positionCount = 17;
        line.alignment = LineAlignment.View;
        line.startWidth = 0.006f;
        line.endWidth = 0.006f;
        line.shadowCastingMode = ShadowCastingMode.Off;
        line.receiveShadows = false;
        for (int i = 0; i < line.positionCount; i++)
        {
            float angle = i * Mathf.PI * 2f / (line.positionCount - 1);
            line.SetPosition(i, new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0f));
        }
        WaterRipple created = new WaterRipple
        {
            Object = go, Transform = go.transform, Renderer = line,
            Properties = new MaterialPropertyBlock()
        };
        waterRipples.Add(created);
        return created;
    }

    private AudioVoice AcquireAudioVoice(int incomingPriority)
    {
        AudioVoice victim = null;
        for (int i = 0; i < audioVoices.Count; i++)
        {
            AudioVoice voice = audioVoices[i];
            if (!voice.Source.isPlaying) return voice;
            if (voice.Source.priority < incomingPriority) continue;
            if (victim == null || voice.Source.priority > victim.Source.priority ||
                (voice.Source.priority == victim.Source.priority &&
                 voice.Started < victim.Started)) victim = voice;
        }
        if (audioVoices.Count >= MaxAudioVoices) return victim;
        GameObject go = new GameObject("Shot audio voice");
        go.transform.SetParent(transform, false);
        AudioSource source = go.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.loop = false;
        source.dopplerLevel = 0f;
        source.rolloffMode = AudioRolloffMode.Logarithmic;
        source.minDistance = 0.8f;
        AudioVoice created = new AudioVoice { Object = go, Source = source };
        audioVoices.Add(created);
        return created;
    }

    private void PlayAudio(AudioClip clip, Vector3 position, float volume,
        bool local, float maxDistance, int priority = 150,
        Cs2AudioChannel channel = Cs2AudioChannel.Effects)
    {
        if (clip == null || volume <= 0f) return;
        AudioVoice voice = AcquireAudioVoice(priority);
        if (voice == null) return;
        voice.Source.Stop();
        voice.Object.transform.position = position;
        voice.Source.clip = clip;
        voice.Source.spatialBlend = local ? 0f : 1f;
        voice.Source.maxDistance = maxDistance;
        voice.Source.priority = priority;
        voice.BaseVolume = Mathf.Clamp01(
            volume * UnityEngine.Random.Range(0.92f, 1.06f));
        voice.Channel = channel;
        voice.Source.volume = voice.BaseVolume * Cs2AudioSettings.GetVolume(channel);
        voice.Source.pitch = UnityEngine.Random.Range(0.96f, 1.04f);
        voice.Started = Time.unscaledTime;
        voice.Source.Play();
    }

    private void RefreshAudioVoiceVolumes()
    {
        for (int i = 0; i < audioVoices.Count; i++)
        {
            AudioVoice voice = audioVoices[i];
            if (voice.Source != null)
                voice.Source.volume = voice.BaseVolume *
                    Cs2AudioSettings.GetVolume(voice.Channel);
        }
    }

    private AudioClip GetGunshotClip(string weaponId, Kind kind)
    {
        if (string.IsNullOrEmpty(weaponId)) return GetClip((SoundKind)kind);
        AudioClipSet clips;
        if (!gunshotClips.TryGetValue(weaponId, out clips))
        {
            clips = LoadClipSet("Sounds/Shots/" + weaponId);
            gunshotClips.Add(weaponId, clips);
        }
        return clips != null ? clips.Next() : GetClip((SoundKind)kind);
    }

    private AudioClip GetClip(SoundKind kind)
    {
        int index = (int)kind;
        if (materialClipsLoaded[index]) return materialClips[index].Next();
        string path;
        if (index <= (int)SoundKind.Suppressed)
            path = "Sounds/Shots/" + kind.ToString().ToLowerInvariant();
        else
            path = "Sounds/Impacts/" + kind.ToString().ToLowerInvariant();
        AudioClipSet clips = LoadClipSet(path);
        if (clips == null)
            clips = new AudioClipSet { Clips = new[] { CreateProceduralClip(kind) } };
        materialClips[index] = clips;
        materialClipsLoaded[index] = true;
        return clips.Next();
    }

    private static AudioClipSet LoadClipSet(string path)
    {
        List<AudioClip> clips = new List<AudioClip>(3);
        AudioClip primary = Resources.Load<AudioClip>(path);
        if (primary != null) clips.Add(primary);
        for (int variation = 2; variation <= 3; variation++)
        {
            AudioClip clip = Resources.Load<AudioClip>(path + "_" + variation);
            if (clip != null) clips.Add(clip);
        }
        return clips.Count == 0 ? null : new AudioClipSet { Clips = clips.ToArray() };
    }

    // Keep a generated fallback for unknown weapons and missing source clips.
    private AudioClip CreateProceduralClip(SoundKind kind)
    {
        float duration;
        if (kind == SoundKind.Sniper) duration = 0.48f;
        else if (kind == SoundKind.Shotgun || kind == SoundKind.Rifle) duration = 0.34f;
        else if (kind == SoundKind.Pistol || kind == SoundKind.Smg) duration = 0.25f;
        else if (kind == SoundKind.Suppressed) duration = 0.16f;
        else if (kind == SoundKind.NearMiss) duration = 0.16f;
        else duration = kind == SoundKind.Casing ? 0.09f : 0.19f;
        int count = Mathf.CeilToInt(duration * AudioSampleRate);
        float[] samples = new float[count];
        uint state = 0x9e3779b9u ^ ((uint)kind + 1u) * 2654435761u;
        float low = 0f;
        for (int i = 0; i < count; i++)
        {
            float t = i / (float)AudioSampleRate;
            state ^= state << 13;
            state ^= state >> 17;
            state ^= state << 5;
            float noise = ((state & 65535u) / 32767.5f) - 1f;
            low = low * 0.84f + noise * 0.16f;
            float high = noise - low;
            float value;
            if (kind <= SoundKind.Suppressed)
            {
                float sharp = kind == SoundKind.Suppressed ? 0.25f :
                    kind == SoundKind.Sniper ? 0.85f : 0.65f;
                float decay = kind == SoundKind.Sniper ? 11f :
                    kind == SoundKind.Suppressed ? 30f : 18f;
                float crack = high * Mathf.Exp(-t * 95f) * sharp;
                float body = (low * 0.55f + high * 0.18f) * Mathf.Exp(-t * decay);
                float thumpFrequency = kind == SoundKind.Sniper ? 70f : 95f;
                float thump = Mathf.Sin(t * thumpFrequency * Mathf.PI * 2f) *
                    Mathf.Exp(-t * 32f) * 0.27f;
                value = crack + body + thump;
            }
            else if (kind == SoundKind.NearMiss)
            {
                float phase = (1700f * t - 2300f * t * t) * Mathf.PI * 2f;
                float envelope = Mathf.Sin(Mathf.PI * t / duration);
                value = (Mathf.Sin(phase) * 0.18f + high * 0.08f) * envelope;
            }
            else if (kind == SoundKind.Casing || kind == SoundKind.Metal ||
                     kind == SoundKind.Glass)
            {
                float frequency = kind == SoundKind.Glass ? 2400f :
                    kind == SoundKind.Casing ? 1550f : 900f;
                float ring = Mathf.Sin(frequency * t * Mathf.PI * 2f) *
                    Mathf.Exp(-t * (kind == SoundKind.Casing ? 55f : 22f));
                value = ring * 0.2f + high * Mathf.Exp(-t * 45f) * 0.25f;
            }
            else
            {
                float decay = kind == SoundKind.Water || kind == SoundKind.Dirt
                    ? 16f : 28f;
                float tone = kind == SoundKind.Flesh || kind == SoundKind.Armor
                    ? low : high * 0.45f + low * 0.35f;
                value = tone * Mathf.Exp(-t * decay) * 0.45f;
            }
            float fadeIn = Mathf.Clamp01(t * 2500f);
            float fadeOut = Mathf.Clamp01((duration - t) * 80f);
            samples[i] = Mathf.Clamp(value * fadeIn * fadeOut, -0.9f, 0.9f);
        }
        AudioClip clip = AudioClip.Create("CS2 prototype " + kind,
            count, 1, AudioSampleRate, false);
        clip.SetData(samples, 0);
        generatedClips[(int)kind] = clip;
        return clip;
    }

    private Material CreateEffectMaterial(string label, float shape)
    {
        if (effectShader == null) return null;
        Material material = new Material(effectShader) { name = label };
        material.color = Color.white;
        if (material.HasProperty("_Shape")) material.SetFloat("_Shape", shape);
        return material;
    }

    private Material CreateCasingMaterial()
    {
        Shader shader = Shader.Find("CS2/GrenadeOpaque");
        if (shader == null) shader = Resources.Load<Shader>("Shaders/CS2GrenadeOpaque");
        if (shader == null) shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null) return null;
        Material material = new Material(shader) { name = "CS2 brass casing" };
        Color brass = new Color(0.55f, 0.4f, 0.15f, 1f);
        material.color = brass;
        if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", brass);
        return material;
    }

    private static Mesh BuildGlassCrackMesh()
    {
        // Thin radial fractures and broken rings read as cracked glass rather
        // than the soft round impact card used for opaque surfaces. One mesh is
        // shared by every pooled mark; random orientation varies each hit.
        const int spokes = 9;
        var vertices = new List<Vector3>(256);
        var triangles = new List<int>(384);
        var uv = new List<Vector2>(256);
        Vector2[] inner = new Vector2[spokes];
        Vector2[] middle = new Vector2[spokes];
        Vector2[] outer = new Vector2[spokes];
        for (int i = 0; i < spokes; i++)
        {
            float angle = i * Mathf.PI * 2f / spokes;
            inner[i] = new Vector2(Mathf.Cos(angle + 0.05f),
                Mathf.Sin(angle + 0.05f)) * 0.11f;
            middle[i] = new Vector2(Mathf.Cos(angle - 0.075f),
                Mathf.Sin(angle - 0.075f)) * (0.27f + 0.025f * Mathf.Sin(i * 4.2f));
            outer[i] = new Vector2(Mathf.Cos(angle + 0.045f),
                Mathf.Sin(angle + 0.045f)) * (0.46f + 0.045f * Mathf.Sin(i * 2.7f));
            AddGlassCrackStroke(vertices, triangles, uv, Vector2.zero, inner[i], 0.017f);
            AddGlassCrackStroke(vertices, triangles, uv, inner[i], middle[i], 0.009f);
            AddGlassCrackStroke(vertices, triangles, uv, middle[i], outer[i], 0.006f);
            if (i % 3 == 0)
            {
                Vector2 branch = middle[i] +
                    new Vector2(Mathf.Cos(angle + 0.4f), Mathf.Sin(angle + 0.4f)) * 0.14f;
                AddGlassCrackStroke(vertices, triangles, uv, middle[i], branch, 0.005f);
            }
        }
        for (int i = 0; i < spokes; i++)
        {
            int next = (i + 1) % spokes;
            if ((i & 1) == 0)
                AddGlassCrackStroke(vertices, triangles, uv, inner[i], inner[next], 0.006f);
            if (i % 3 != 1)
                AddGlassCrackStroke(vertices, triangles, uv,
                    middle[i], middle[next], 0.0045f);
        }
        Mesh mesh = new Mesh { name = "CS2 glass crack" };
        mesh.SetVertices(vertices);
        mesh.SetTriangles(triangles, 0);
        mesh.SetUVs(0, uv);
        mesh.RecalculateBounds();
        return mesh;
    }

    private static void AddGlassCrackStroke(List<Vector3> vertices,
        List<int> triangles, List<Vector2> uv, Vector2 from, Vector2 to,
        float width)
    {
        Vector2 edge = to - from;
        if (edge.sqrMagnitude < 0.000001f) return;
        Vector2 side = new Vector2(-edge.y, edge.x).normalized * (width * 0.5f);
        int index = vertices.Count;
        vertices.Add(new Vector3(from.x - side.x, from.y - side.y, 0f));
        vertices.Add(new Vector3(from.x + side.x, from.y + side.y, 0f));
        vertices.Add(new Vector3(to.x - side.x, to.y - side.y, 0f));
        vertices.Add(new Vector3(to.x + side.x, to.y + side.y, 0f));
        uv.Add(new Vector2(0f, 0f));
        uv.Add(new Vector2(1f, 0f));
        uv.Add(new Vector2(0f, 1f));
        uv.Add(new Vector2(1f, 1f));
        triangles.Add(index);
        triangles.Add(index + 2);
        triangles.Add(index + 1);
        triangles.Add(index + 1);
        triangles.Add(index + 2);
        triangles.Add(index + 3);
    }

    private static Mesh BuildCasingMesh()
    {
        const int sides = 8;
        Vector3[] vertices = new Vector3[sides * 4];
        int[] triangles = new int[sides * 12];
        for (int i = 0; i < sides; i++)
        {
            float angle = i * Mathf.PI * 2f / sides;
            float x = Mathf.Cos(angle) * 0.0045f;
            float z = Mathf.Sin(angle) * 0.0045f;
            vertices[i * 2] = new Vector3(x, -0.011f, z);
            vertices[i * 2 + 1] = new Vector3(x, 0.011f, z);
            vertices[sides * 2 + i] = new Vector3(x, -0.011f, z);
            vertices[sides * 3 + i] = new Vector3(x, 0.011f, z);
            int next = (i + 1) % sides;
            int index = i * 12;
            triangles[index] = i * 2;
            triangles[index + 1] = i * 2 + 1;
            triangles[index + 2] = next * 2;
            triangles[index + 3] = next * 2;
            triangles[index + 4] = i * 2 + 1;
            triangles[index + 5] = next * 2 + 1;
            triangles[index + 6] = sides * 2 + i;
            triangles[index + 7] = sides * 2 + next;
            triangles[index + 8] = sides * 2;
            triangles[index + 9] = sides * 3 + i;
            triangles[index + 10] = sides * 3;
            triangles[index + 11] = sides * 3 + next;
        }
        Mesh mesh = new Mesh { name = "CS2 spent casing" };
        mesh.vertices = vertices;
        mesh.triangles = triangles;
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }

    private void CleanupPresentation()
    {
        Cs2AudioSettings.VolumesChanged -= RefreshAudioVoiceVolumes;
        foreach (Material source in sourceDecalMaterials.Values)
            if (source != null) Destroy(source);
        sourceDecalMaterials.Clear();
        if (particleMaterial != null) Destroy(particleMaterial);
        if (muzzleSmokeMaterial != null) Destroy(muzzleSmokeMaterial);
        if (markMaterial != null) Destroy(markMaterial);
        if (glassCrackMaterial != null) Destroy(glassCrackMaterial);
        if (rippleMaterial != null) Destroy(rippleMaterial);
        if (casingMaterial != null) Destroy(casingMaterial);
        if (glassCrackMesh != null) Destroy(glassCrackMesh);
        if (casingMesh != null) Destroy(casingMesh);
        if (generatedClips != null)
            for (int i = 0; i < generatedClips.Length; i++)
                if (generatedClips[i] != null) Destroy(generatedClips[i]);
    }
}
