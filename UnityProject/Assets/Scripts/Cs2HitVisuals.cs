using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Unity adapter for exported CS2 blood and helmet particle textures. Source 2
/// VPCFs do not run in Unity; this pooled renderer uses their original pixels
/// and keeps unresolved operator differences visible in the asset map.
/// </summary>
public sealed class Cs2HitVisuals
{
    private const int MaxBursts = 48;
    private const int MaxDecals = 96;
    private const int MaxProjectionHits = 16;
    private const float ProjectionDistance = 2f; // Unity adapter bound, not a CS2 constant.

    [Serializable]
    private sealed class VisualManifest
    {
        public string bodyTexture;
        public string bodySmokeTexture;
        public string headTexture;
        public string helmetTexture;
        public string bloodDecalTexture;
        public string bodySource;
        public string headSource;
        public string helmetSource;
        public string bloodDecalSource;
        public float bodyLifetime;
        public float headLifetime;
        public float helmetLifetime;
        public float bodyLifetimeMin;
        public float bodyLifetimeMax;
        public float headLifetimeMin;
        public float headLifetimeMax;
        public float helmetLifetimeMin;
        public float helmetLifetimeMax;
        public float bodySize;
        public float headSize;
        public float helmetSize;
        public float helmetRadiusSourceUnits;
        public float bloodDecalSize;
        public int bodyParticleCount;
        public int headParticleCount;
        public int helmetParticleCount;
        public int bodyFrameCount;
        public int bodyVariantCount;
        public int bodySmokeVariantCount;
        public int headFrameCount;
        public int helmetFrameCount;
        public int headVariantCount;
        public int helmetVariantCount;
    }

    internal sealed class Burst
    {
        public GameObject Object;
        public ParticleSystem System;
        public ParticleSystemRenderer Renderer;
        public float AvailableAt;
        public int Generation;
        public Texture2D[] Frames;
        public MaterialPropertyBlock Properties;
        public float StartedAt;
        public float Lifetime;
        public int CurrentFrame;
        public ParticleSystem SmokeSystem;
        public ParticleSystemRenderer SmokeRenderer;
        public MaterialPropertyBlock SmokeProperties;
    }

    private sealed class Decal
    {
        public GameObject Object;
        public Transform Transform;
        public MeshRenderer Renderer;
        public MaterialPropertyBlock Properties;
        public float SpawnedAt;
        public float Lifetime;
        public int Generation;
    }

    public struct Ticket
    {
        internal Burst Burst;
        internal int BurstGeneration;
        internal GameObject PredictedRagdoll;
        internal Renderer[] HiddenRenderers;
        internal bool[] WasEnabled;
    }

    private readonly Transform owner;
    private readonly List<Burst> bursts = new List<Burst>(MaxBursts);
    private readonly List<Decal> decals = new List<Decal>(MaxDecals);
    private readonly RaycastHit[] projectionHits = new RaycastHit[MaxProjectionHits];
    private readonly Material[] particleMaterials = new Material[3];
    private readonly Texture2D[][] particleFrames = new Texture2D[3][];
    private readonly Texture2D[][] particleVariants = new Texture2D[3][];
    private Texture2D[][] bodySequences;
    private Texture2D[] bodySmokeTextures;
    private Material bodySmokeMaterial;
    private bool bodySmokeLoadAttempted;
    private Material decalMaterial;
    private VisualManifest manifest;
    private bool loaded;
    private bool warnedMissing;

    public Cs2HitVisuals(Transform owner)
    {
        this.owner = owner;
    }

    public Ticket Play(Cs2ShotImpactReport impact, bool predicted)
    {
        Ticket ticket = default(Ticket);
        if (!Load()) return ticket;
        int kind = impact.Damage.Headshot
            ? impact.Damage.HelmetProtected ? 2 : 1 : 0;
        Material material = ParticleMaterial(kind);
        if (material != null)
        {
            Burst burst = AcquireBurst();
            if (burst != null)
            {
                float lifetime = Lifetime(kind);
                burst.System.Stop(true,
                    ParticleSystemStopBehavior.StopEmittingAndClear);
                Vector3 incoming = impact.IncomingDirection.sqrMagnitude > 0.0001f
                    ? impact.IncomingDirection.normalized : -impact.Normal;
                if (incoming.sqrMagnitude < 0.0001f)
                    incoming = Vector3.forward;
                Vector3 outward = impact.Normal.sqrMagnitude > 0.0001f
                    ? impact.Normal.normalized : -incoming;
                if (Vector3.Dot(outward, -incoming) < 0.3f)
                    outward = -incoming;
                // Body hitboxes can sit inside the visible bot mesh. Start the
                // burst on the shooter's side so the model cannot depth-hide it.
                burst.Object.transform.position = impact.Point + outward *
                    (kind == 2 ? 0.04f : 0.055f);
                burst.Renderer.sharedMaterial = material;
                burst.Renderer.renderMode = kind == 2
                    ? ParticleSystemRenderMode.Stretch : ParticleSystemRenderMode.Billboard;
                burst.Renderer.lengthScale = kind == 2 ? 1.6f : 1f;
                burst.Renderer.velocityScale = kind == 2 ? 0.45f : 0f;
                burst.Frames = kind == 0 && bodySequences != null &&
                    bodySequences.Length > 0
                    ? bodySequences[UnityEngine.Random.Range(0,
                        bodySequences.Length)] : particleFrames[kind];
                burst.Properties.Clear();
                burst.CurrentFrame = -1;
                burst.StartedAt = Time.unscaledTime;
                burst.Lifetime = lifetime;
                UpdateBurstFrame(burst, 0);
                if (kind > 0 && particleVariants[kind] != null &&
                    particleVariants[kind].Length > 0)
                {
                    Texture2D[] variants = particleVariants[kind];
                    burst.Properties.SetTexture("_MainTex",
                        variants[UnityEngine.Random.Range(0, variants.Length)]);
                    burst.Renderer.SetPropertyBlock(burst.Properties);
                }
                ParticleSystem.MainModule main = burst.System.main;
                main.startLifetime = lifetime;
                main.maxParticles = Mathf.Max(1, ParticleCount(kind));
                main.gravityModifier = kind == 2 ? 0.65f :
                    kind == 1 ? 0.25f : 0.16f;
                // The helmet VPCF also has a blood-flash child. Its flame
                // texture is absent from this archive, so reuse the sourced
                // red smoke sprite for a short flash beside the sparks.
                Material smokeMaterial = kind == 0 || kind == 2
                    ? BodySmokeMaterial() : null;
                if (smokeMaterial != null)
                {
                    EnsureSmokeBurst(burst);
                    burst.SmokeRenderer.sharedMaterial = smokeMaterial;
                    burst.SmokeProperties.Clear();
                    burst.SmokeProperties.SetTexture("_MainTex",
                        bodySmokeTextures[UnityEngine.Random.Range(0,
                            bodySmokeTextures.Length)]);
                    burst.SmokeRenderer.SetPropertyBlock(burst.SmokeProperties);
                    ParticleSystem.MainModule smokeMain = burst.SmokeSystem.main;
                    smokeMain.startLifetime = kind == 2
                        ? Mathf.Min(lifetime, 0.09f) : lifetime;
                    smokeMain.maxParticles = kind == 2
                        ? 1 : Mathf.Max(1, ParticleCount(kind));
                }
                burst.Object.SetActive(true);
                burst.System.Play();
                if (smokeMaterial != null) burst.SmokeSystem.Play();
                int count = ParticleCount(kind);
                float size = ParticleSize(kind);
                for (int i = 0; i < count; i++)
                {
                    // Blood follows the bullet; helmet fragments ricochet back
                    // from the struck surface. The secondary sprite stays at
                    // the entrance wound as a compact, short-lived puff.
                    Vector3 axis = kind == 2 ? outward : incoming;
                    Vector3 direction = (axis +
                        UnityEngine.Random.insideUnitSphere *
                        (kind == 2 ? 0.8f : 0.55f)).normalized;
                    ParticleSystem.EmitParams particle = new ParticleSystem.EmitParams
                    {
                        position = Vector3.zero,
                        velocity = direction * (kind == 2
                            ? UnityEngine.Random.Range(1.7f, 3.2f)
                            : kind == 1 ? UnityEngine.Random.Range(0.8f, 1.5f)
                            : UnityEngine.Random.Range(0.6f, 1.2f)),
                        startColor = kind == 2
                            ? new Color(0.36f, 0.9f, 1f,
                                UnityEngine.Random.Range(0.58f, 1f))
                            : Color.white,
                        startSize = size * UnityEngine.Random.Range(0.7f, 1.15f),
                        startLifetime = lifetime * UnityEngine.Random.Range(0.7f, 1f)
                    };
                    burst.System.Emit(particle, 1);
                    if (kind == 0 && smokeMaterial != null)
                    {
                        particle.velocity = outward * 0.18f +
                            UnityEngine.Random.insideUnitSphere * 0.09f;
                        particle.startColor = new Color(1f, 1f, 1f, 0.48f);
                        particle.startSize = size * 0.7f;
                        particle.startLifetime = Mathf.Min(lifetime, 0.34f);
                        burst.SmokeSystem.Emit(particle, 1);
                    }
                }
                if (kind == 2 && smokeMaterial != null)
                {
                    ParticleSystem.EmitParams bloodFlash =
                        new ParticleSystem.EmitParams
                        {
                            position = Vector3.zero,
                            velocity = outward * 0.15f,
                            startColor = new Color(1f, 1f, 1f, 0.55f),
                            startSize = 0.12f,
                            startLifetime = Mathf.Min(lifetime, 0.09f)
                        };
                    burst.SmokeSystem.Emit(bloodFlash, 1);
                }
                burst.Generation++;
                burst.AvailableAt = Time.unscaledTime + lifetime;
                ticket.Burst = burst;
                ticket.BurstGeneration = burst.Generation;
            }
        }
        if (!predicted) ProjectBloodDecal(impact);
        return ticket;
    }

    public void Confirm(Ticket ticket, Cs2ShotImpactReport impact)
    {
        ClearPredictedRagdoll(ticket);
        if (Load()) ProjectBloodDecal(impact);
    }

    public void ShowPredictedRagdoll(Cs2ShotImpactReport impact,
        ref Ticket ticket)
    {
        if (ticket.PredictedRagdoll != null || impact.Victim == null) return;
        Cs2Bot bot = impact.Victim.GetComponent<Cs2Bot>();
        Transform model = bot != null ? bot.ModelTransform : null;
        if (model == null) return; // No imported local-player world body.
        GameObject preview = UnityEngine.Object.Instantiate(model.gameObject,
            model.position, model.rotation, owner);
        preview.name = "Predicted CS2 ragdoll preview";
        Vector3 force = impact.IncomingDirection.sqrMagnitude > 0.0001f
            ? impact.IncomingDirection : model.forward;
        if (!Cs2BotRagdoll.Activate(preview.transform, impact.Point, force))
        {
            DestroyObject(preview);
            return;
        }
        // Speculative physics may touch the map, but cannot push live actors
        // or dynamic gameplay props before the damage result is confirmed.
        Collider[] previewColliders = preview.GetComponentsInChildren<Collider>(true);
        Collider[] sceneColliders = UnityEngine.Object.FindObjectsOfType<Collider>();
        for (int i = 0; i < previewColliders.Length; i++)
            for (int j = 0; j < sceneColliders.Length; j++)
            {
                Collider other = sceneColliders[j];
                if (other == null || other.transform.IsChildOf(preview.transform) ||
                    (other.attachedRigidbody == null &&
                    !(other is CharacterController) &&
                    other.GetComponentInParent<Cs2Damageable>() == null))
                    continue;
                Physics.IgnoreCollision(previewColliders[i], other);
            }
        Renderer[] sourceRenderers = model.GetComponentsInChildren<Renderer>(true);
        bool[] states = new bool[sourceRenderers.Length];
        for (int i = 0; i < sourceRenderers.Length; i++)
        {
            states[i] = sourceRenderers[i].enabled;
            sourceRenderers[i].enabled = false;
        }
        ticket.PredictedRagdoll = preview;
        ticket.HiddenRenderers = sourceRenderers;
        ticket.WasEnabled = states;
    }

    private static void ClearPredictedRagdoll(Ticket ticket)
    {
        if (ticket.HiddenRenderers != null)
        {
            for (int i = 0; i < ticket.HiddenRenderers.Length; i++)
                if (ticket.HiddenRenderers[i] != null)
                    ticket.HiddenRenderers[i].enabled = ticket.WasEnabled[i];
        }
        if (ticket.PredictedRagdoll != null)
            DestroyObject(ticket.PredictedRagdoll);
    }

    public void Stop(Ticket ticket)
    {
        if (ticket.Burst != null &&
            ticket.Burst.Generation == ticket.BurstGeneration)
        {
            ticket.Burst.System.Stop(true,
                ParticleSystemStopBehavior.StopEmittingAndClear);
            ticket.Burst.AvailableAt = 0f;
        }
        ClearPredictedRagdoll(ticket);
    }

    private bool Load()
    {
        if (loaded) return manifest != null;
        loaded = true;
        TextAsset file = Resources.Load<TextAsset>("HitFeedback/visuals");
        if (file != null) manifest = JsonUtility.FromJson<VisualManifest>(file.text);
        if (manifest != null) return true;
        if (!warnedMissing)
        {
            warnedMissing = true;
            Debug.LogWarning("CS2 hit visuals: official visual mapping is missing: " +
                "HitFeedback/visuals");
        }
        return false;
    }

    public string SourcePath(Cs2DamageResult damage)
    {
        if (!Load()) return "unavailable";
        if (damage.Headshot)
            return damage.HelmetProtected ? manifest.helmetSource :
                manifest.headSource;
        return manifest.bodySource;
    }

    private Material ParticleMaterial(int kind)
    {
        if (particleMaterials[kind] != null) return particleMaterials[kind];
        string path = kind == 2 ? manifest.helmetTexture :
            kind == 1 ? manifest.headTexture : manifest.bodyTexture;
        Texture2D[] frames = LoadFrames(kind, path);
        Texture2D source = frames.Length > 0 ? frames[0] : null;
        Shader shader = Shader.Find("CS2/ShotTextured");
        if (shader == null) shader = Resources.Load<Shader>("Shaders/CS2ShotTextured");
        if (source == null || shader == null) return null;
        Material material = new Material(shader)
        {
            name = "CS2 sourced hit particle: " + path
        };
        material.SetTexture("_MainTex", source);
        material.SetColor("_Color", Color.white);
        if (kind == 0) material.SetFloat("_BloodLookup", 1f);
        material.SetFloat("_SrcBlend", (float)(kind == 2
            ? BlendMode.One : BlendMode.SrcAlpha));
        material.SetFloat("_DstBlend", (float)(kind == 2
            ? BlendMode.One : BlendMode.OneMinusSrcAlpha));
        if (kind == 2)
        {
            material.SetFloat("_Additive", 1f);
            material.SetFloat("_UseTextureAlpha", 1f);
        }
        material.renderQueue = (int)RenderQueue.Transparent;
        particleMaterials[kind] = material;
        particleFrames[kind] = frames;
        if (kind == 0)
            bodySequences = LoadBodySequences(path, frames);
        else
            particleVariants[kind] = LoadVariants(kind, path);
        return material;
    }

    private Material BodySmokeMaterial()
    {
        if (bodySmokeLoadAttempted) return bodySmokeMaterial;
        bodySmokeLoadAttempted = true;
        string firstPath = manifest.bodySmokeTexture;
        if (string.IsNullOrEmpty(firstPath)) return null;
        int suffixStart = firstPath.Length;
        while (suffixStart > 0 && char.IsDigit(firstPath[suffixStart - 1]))
            suffixStart--;
        int firstSequence;
        if (suffixStart == firstPath.Length ||
            !int.TryParse(firstPath.Substring(suffixStart), out firstSequence))
            return null;
        string prefix = firstPath.Substring(0, suffixStart);
        List<Texture2D> textures = new List<Texture2D>();
        int count = Mathf.Clamp(manifest.bodySmokeVariantCount, 1, 8);
        for (int i = 0; i < count; i++)
        {
            Texture2D texture = Resources.Load<Texture2D>(
                prefix + (firstSequence + i));
            if (texture == null) break;
            textures.Add(texture);
        }
        if (textures.Count == 0) return null;
        Shader shader = Shader.Find("CS2/ShotTextured");
        if (shader == null)
            shader = Resources.Load<Shader>("Shaders/CS2ShotTextured");
        if (shader == null) return null;
        bodySmokeTextures = textures.ToArray();
        bodySmokeMaterial = new Material(shader)
        {
            name = "CS2 sourced blood smoke: " + firstPath
        };
        bodySmokeMaterial.SetTexture("_MainTex", bodySmokeTextures[0]);
        bodySmokeMaterial.SetColor("_Color", Color.white);
        bodySmokeMaterial.SetFloat("_BloodLookup", 2f);
        bodySmokeMaterial.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
        bodySmokeMaterial.SetFloat("_DstBlend",
            (float)BlendMode.OneMinusSrcAlpha);
        bodySmokeMaterial.renderQueue = (int)RenderQueue.Transparent;
        return bodySmokeMaterial;
    }

    private Texture2D[][] LoadBodySequences(string firstPath,
        Texture2D[] firstFrames)
    {
        if (manifest.bodyVariantCount <= 1 ||
            !firstPath.EndsWith("_seq0_0", StringComparison.Ordinal))
            return new[] { firstFrames };
        List<Texture2D[]> sequences = new List<Texture2D[]>(
            manifest.bodyVariantCount);
        sequences.Add(firstFrames);
        string prefix = firstPath.Substring(0,
            firstPath.Length - "_seq0_0".Length);
        for (int i = 1; i < Mathf.Min(8, manifest.bodyVariantCount); i++)
        {
            Texture2D[] frames = LoadFrames(0, prefix + "_seq" + i + "_0");
            if (frames.Length == 0) break;
            sequences.Add(frames);
        }
        return sequences.ToArray();
    }

    private Texture2D[] LoadVariants(int kind, string firstPath)
    {
        int count = kind == 2 ? manifest.helmetVariantCount :
            manifest.headVariantCount;
        if (count <= 1 || string.IsNullOrEmpty(firstPath))
            return new Texture2D[0];
        count = Mathf.Min(count, 32);
        List<Texture2D> variants = new List<Texture2D>(count);
        int suffixStart = firstPath.Length;
        while (suffixStart > 0 && char.IsDigit(firstPath[suffixStart - 1]))
            suffixStart--;
        int firstSequence;
        if (suffixStart == firstPath.Length ||
            !int.TryParse(firstPath.Substring(suffixStart), out firstSequence))
            return new Texture2D[0];
        string prefix = firstPath.Substring(0, suffixStart);
        for (int i = 0; i < count; i++)
        {
            Texture2D variant = Resources.Load<Texture2D>(prefix + (firstSequence + i));
            if (variant == null) break;
            variants.Add(variant);
        }
        return variants.ToArray();
    }

    private Texture2D[] LoadFrames(int kind, string firstPath)
    {
        int count = kind == 2 ? manifest.helmetFrameCount :
            kind == 1 ? manifest.headFrameCount : manifest.bodyFrameCount;
        if (count <= 0 || string.IsNullOrEmpty(firstPath))
        {
            Texture2D one = Resources.Load<Texture2D>(firstPath);
            return one != null ? new[] { one } : new Texture2D[0];
        }
        count = Mathf.Min(count, 64);
        List<Texture2D> frames = new List<Texture2D>(count);
        for (int i = 0; i < count; i++)
        {
            string path;
            if (kind == 0 && firstPath.EndsWith("_0", StringComparison.Ordinal))
                path = firstPath.Substring(0, firstPath.Length - 1) + i;
            else if (firstPath.EndsWith("0", StringComparison.Ordinal))
                path = firstPath.Substring(0, firstPath.Length - 1) + i;
            else path = firstPath;
            Texture2D frame = Resources.Load<Texture2D>(path);
            if (frame == null) break;
            frames.Add(frame);
        }
        return frames.ToArray();
    }

    public void Tick()
    {
        float now = Time.unscaledTime;
        for (int i = 0; i < bursts.Count; i++)
        {
            Burst burst = bursts[i];
            if (burst.AvailableAt <= now || burst.Frames == null ||
                burst.Frames.Length <= 1) continue;
            float fraction = Mathf.Clamp01((now - burst.StartedAt) /
                Mathf.Max(0.001f, burst.Lifetime));
            int frame = Mathf.Min(burst.Frames.Length - 1,
                Mathf.FloorToInt(fraction * burst.Frames.Length));
            UpdateBurstFrame(burst, frame);
        }
        for (int i = 0; i < decals.Count; i++)
        {
            Decal decal = decals[i];
            if (decal.Object == null || !decal.Object.activeSelf) continue;
            float remaining = decal.Lifetime - (now - decal.SpawnedAt);
            if (remaining <= 0f)
            {
                decal.Object.SetActive(false);
                continue;
            }
            decal.Properties.SetColor("_Color", new Color(1f, 1f, 1f,
                0.86f * Mathf.Clamp01(remaining / 3f)));
            decal.Renderer.SetPropertyBlock(decal.Properties);
        }
    }

    private static void UpdateBurstFrame(Burst burst, int frame)
    {
        if (burst.Frames == null || burst.Frames.Length == 0 ||
            burst.CurrentFrame == frame) return;
        burst.CurrentFrame = frame;
        burst.Properties.SetTexture("_MainTex", burst.Frames[frame]);
        burst.Renderer.SetPropertyBlock(burst.Properties);
    }

    private Material BloodDecalMaterial()
    {
        if (decalMaterial != null) return decalMaterial;
        Texture2D source = Resources.Load<Texture2D>(manifest.bloodDecalTexture);
        Shader shader = Shader.Find("CS2/ShotTextured");
        if (shader == null) shader = Resources.Load<Shader>("Shaders/CS2ShotTextured");
        if (source == null || shader == null) return null;
        decalMaterial = new Material(shader)
        {
            name = "CS2 sourced blood decal: " + manifest.bloodDecalTexture
        };
        decalMaterial.SetTexture("_MainTex", source);
        decalMaterial.SetColor("_Color", Color.white);
        decalMaterial.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
        decalMaterial.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
        decalMaterial.renderQueue = (int)RenderQueue.Transparent;
        return decalMaterial;
    }

    private float Lifetime(int kind)
    {
        float minimum = kind == 2 ? manifest.helmetLifetimeMin :
            kind == 1 ? manifest.headLifetimeMin : manifest.bodyLifetimeMin;
        float maximum = kind == 2 ? manifest.helmetLifetimeMax :
            kind == 1 ? manifest.headLifetimeMax : manifest.bodyLifetimeMax;
        if (minimum > 0f && maximum >= minimum)
            return UnityEngine.Random.Range(minimum, maximum);
        float source = kind == 2 ? manifest.helmetLifetime :
            kind == 1 ? manifest.headLifetime : manifest.bodyLifetime;
        return source > 0f ? source : 0.25f;
    }

    private float ParticleSize(int kind)
    {
        if (kind == 2 && manifest.helmetRadiusSourceUnits > 0f)
            return 2f * manifest.helmetRadiusSourceUnits *
                FirstPersonViewer.MetersPerSourceUnit;
        float source = kind == 2 ? manifest.helmetSize :
            kind == 1 ? manifest.headSize : manifest.bodySize;
        return source > 0f ? source : kind == 0 ? 0.17f : 0.08f;
    }

    private int ParticleCount(int kind)
    {
        int source = kind == 2 ? manifest.helmetParticleCount :
            kind == 1 ? manifest.headParticleCount : manifest.bodyParticleCount;
        return source > 0 ? Mathf.Min(source, 32) : 3;
    }

    private Burst AcquireBurst()
    {
        float now = Time.unscaledTime;
        for (int i = 0; i < bursts.Count; i++)
            if (bursts[i].AvailableAt <= now) return bursts[i];
        if (bursts.Count >= MaxBursts) return null;
        GameObject go = new GameObject("CS2 hit particle burst");
        go.transform.SetParent(owner, false);
        ParticleSystem system = go.AddComponent<ParticleSystem>();
        system.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        ParticleSystem.MainModule main = system.main;
        main.playOnAwake = false;
        main.loop = false;
        main.startSpeed = 0f;
        // Emitted positions are local to the pooled burst at the impact point.
        main.simulationSpace = ParticleSystemSimulationSpace.Local;
        ParticleSystem.EmissionModule emission = system.emission;
        emission.enabled = false;
        ConfigureFade(system);
        ParticleSystem.ShapeModule shape = system.shape;
        shape.enabled = false;
        ParticleSystemRenderer renderer = go.GetComponent<ParticleSystemRenderer>();
        renderer.renderMode = ParticleSystemRenderMode.Billboard;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        Burst burst = new Burst
        {
            Object = go, System = system, Renderer = renderer,
            Properties = new MaterialPropertyBlock()
        };
        bursts.Add(burst);
        return burst;
    }

    private static void EnsureSmokeBurst(Burst burst)
    {
        if (burst.SmokeSystem != null) return;
        GameObject go = new GameObject("CS2 secondary blood sprite");
        go.transform.SetParent(burst.Object.transform, false);
        ParticleSystem system = go.AddComponent<ParticleSystem>();
        system.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        ParticleSystem.MainModule main = system.main;
        main.playOnAwake = false;
        main.loop = false;
        main.startSpeed = 0f;
        main.simulationSpace = ParticleSystemSimulationSpace.Local;
        ParticleSystem.EmissionModule emission = system.emission;
        emission.enabled = false;
        ConfigureFade(system);
        ParticleSystem.ShapeModule shape = system.shape;
        shape.enabled = false;
        ParticleSystemRenderer renderer = go.GetComponent<ParticleSystemRenderer>();
        renderer.renderMode = ParticleSystemRenderMode.Billboard;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        burst.SmokeSystem = system;
        burst.SmokeRenderer = renderer;
        burst.SmokeProperties = new MaterialPropertyBlock();
    }

    private static void ConfigureFade(ParticleSystem system)
    {
        Gradient gradient = new Gradient();
        gradient.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f),
                new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(1f, 0f),
                new GradientAlphaKey(0.82f, 0.35f),
                new GradientAlphaKey(0f, 1f) });
        ParticleSystem.ColorOverLifetimeModule color = system.colorOverLifetime;
        color.enabled = true;
        color.color = new ParticleSystem.MinMaxGradient(gradient);
    }

    private void ProjectBloodDecal(Cs2ShotImpactReport impact)
    {
        if (impact.Damage.HelmetProtected ||
            string.IsNullOrEmpty(manifest.bloodDecalTexture)) return;
        Material material = BloodDecalMaterial();
        if (material == null) return;
        Vector3 direction = impact.IncomingDirection.sqrMagnitude > 0.0001f
            ? impact.IncomingDirection.normalized : -impact.Normal;
        if (direction.sqrMagnitude < 0.0001f) return;
        Vector3 origin = impact.Point + direction * 0.04f;
        int count = Physics.RaycastNonAlloc(origin, direction, projectionHits,
            ProjectionDistance, Cs2LocalMatch.HitMask,
            QueryTriggerInteraction.Ignore);
        if (count == MaxProjectionHits) return; // Fail closed on truncated geometry.
        RaycastHit nearest = default(RaycastHit);
        float distance = float.PositiveInfinity;
        for (int i = 0; i < count; i++)
        {
            RaycastHit candidate = projectionHits[i];
            if (candidate.collider == null ||
                candidate.collider == impact.Collider ||
                !Cs2BulletMaterials.BlocksBullets(candidate.collider)) continue;
            Cs2Damageable body = candidate.collider.GetComponentInParent<Cs2Damageable>();
            if (body == impact.Victim) continue;
            if (candidate.distance >= distance) continue;
            nearest = candidate;
            distance = candidate.distance;
        }
        if (nearest.collider == null ||
            nearest.collider.GetComponentInParent<Cs2Damageable>() != null ||
            Cs2BulletMaterials.Classify(nearest.collider) == Cs2BulletMaterial.Sky)
            return;
        Quaternion rotation = Quaternion.LookRotation(nearest.normal) *
            Quaternion.AngleAxis(UnityEngine.Random.Range(0f, 360f),
                Vector3.forward);
        float size = manifest.bloodDecalSize > 0f
            ? manifest.bloodDecalSize : 0.14f;
        if (!CanProjectDecal(nearest.collider, nearest.point,
            nearest.normal, rotation, size)) return;
        Decal decal = AcquireDecal();
        if (decal == null) return;
        decal.Transform.SetParent(owner, true);
        decal.Transform.position = nearest.point + nearest.normal * 0.003f;
        decal.Transform.rotation = rotation;
        decal.Transform.localScale = Vector3.one * size;
        decal.Transform.SetParent(nearest.collider.transform, true);
        decal.Renderer.sharedMaterial = material;
        decal.SpawnedAt = Time.unscaledTime;
        decal.Lifetime = UnityEngine.Random.Range(12f, 18f);
        decal.Properties.Clear();
        decal.Properties.SetColor("_Color", new Color(1f, 1f, 1f, 0.86f));
        decal.Renderer.SetPropertyBlock(decal.Properties);
        decal.Object.SetActive(true);
        decal.Generation++;
    }

    private static bool CanProjectDecal(Collider surface, Vector3 centre,
        Vector3 normal, Quaternion rotation, float size)
    {
        // The texture is a quad. Keep it entirely on the first visible face;
        // a centre ray alone can place half the quad through a wall corner.
        float half = size * 0.5f;
        Vector3 right = rotation * Vector3.right * half;
        Vector3 up = rotation * Vector3.up * half;
        for (int x = -1; x <= 1; x += 2)
            for (int y = -1; y <= 1; y += 2)
            {
                Vector3 corner = centre + right * x + up * y;
                RaycastHit sample;
                if (!Physics.Raycast(corner + normal * 0.03f, -normal,
                    out sample, 0.06f, Cs2LocalMatch.HitMask,
                    QueryTriggerInteraction.Ignore) ||
                    sample.collider != surface ||
                    Vector3.Dot(sample.normal, normal) < 0.98f)
                    return false;
            }
        return true;
    }

    private Decal AcquireDecal()
    {
        for (int i = 0; i < decals.Count; i++)
            if (!decals[i].Object.activeSelf) return decals[i];
        if (decals.Count >= MaxDecals)
        {
            Decal oldest = decals[0];
            decals.RemoveAt(0);
            decals.Add(oldest);
            return oldest;
        }
        GameObject go = GameObject.CreatePrimitive(PrimitiveType.Quad);
        go.name = "CS2 blood decal";
        go.transform.SetParent(owner, false);
        Collider collider = go.GetComponent<Collider>();
        if (collider != null) collider.enabled = false;
        MeshRenderer renderer = go.GetComponent<MeshRenderer>();
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        Decal decal = new Decal
        {
            Object = go, Transform = go.transform, Renderer = renderer,
            Properties = new MaterialPropertyBlock()
        };
        decals.Add(decal);
        return decal;
    }

    public void Reset()
    {
        for (int i = 0; i < bursts.Count; i++)
        {
            if (bursts[i].System != null)
                bursts[i].System.Stop(true,
                    ParticleSystemStopBehavior.StopEmittingAndClear);
            bursts[i].AvailableAt = 0f;
        }
        for (int i = 0; i < decals.Count; i++)
        {
            if (decals[i].Object == null) continue;
            decals[i].Transform.SetParent(owner, true);
            decals[i].Object.SetActive(false);
        }
    }

    public void Dispose()
    {
        for (int i = 0; i < bursts.Count; i++)
            if (bursts[i].Object != null)
                DestroyObject(bursts[i].Object);
        for (int i = 0; i < decals.Count; i++)
            if (decals[i].Object != null)
                DestroyObject(decals[i].Object);
        for (int i = 0; i < particleMaterials.Length; i++)
            if (particleMaterials[i] != null)
                DestroyObject(particleMaterials[i]);
        if (bodySmokeMaterial != null)
            DestroyObject(bodySmokeMaterial);
        if (decalMaterial != null)
            DestroyObject(decalMaterial);
    }

    private static void DestroyObject(UnityEngine.Object value)
    {
        if (value == null) return;
        if (Application.isPlaying) UnityEngine.Object.Destroy(value);
        else UnityEngine.Object.DestroyImmediate(value);
    }
}
