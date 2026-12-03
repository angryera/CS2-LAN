using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Short-lived, source-textured world feedback for flashbangs and the
/// repeated fake shots from a decoy. Gameplay remains in the projectile.
/// </summary>
[DisallowMultipleComponent]
public sealed class Cs2GrenadeUtilityVfx : MonoBehaviour
{
    private struct Card
    {
        public Transform Transform;
        public Renderer Renderer;
    }

    private static readonly MaterialPropertyBlock Properties =
        new MaterialPropertyBlock();
    private static Material flashMaterial;
    private static Material muzzleMaterial;
    private static Material muzzleGlowMaterial;
    private static Material smokeMaterial;
    private static Material starMaterial;
    private static Material ringMaterial;
    private static Material rayMaterial;

    private Card core;
    private Card surfaceRing;
    private Card[] wisps;
    private Card[] rays;
    private Card[] smoke;
    private Light glow;
    private bool decoy;
    private bool initialized;
    private float age;
    private float pulseAt;
    private Vector3 groundOffset;
    private Vector3 groundNormal;
    private bool hasGround;

    public static Cs2GrenadeUtilityVfx SpawnFlash(GameObject owner)
    {
        Cs2GrenadeUtilityVfx vfx = GetOrAdd(owner);
        vfx.Build(false);
        return vfx;
    }

    public static Cs2GrenadeUtilityVfx SpawnDecoy(GameObject owner)
    {
        Cs2GrenadeUtilityVfx vfx = GetOrAdd(owner);
        vfx.Build(true);
        vfx.Pulse();
        return vfx;
    }

    /// <summary>Call with each decoy's recurring fake shot.</summary>
    public void Pulse()
    {
        if (!initialized || !decoy) return;
        pulseAt = age;
        UpdateVisuals();
    }

    /// <summary>Pose a deterministic frame for the editor preview.</summary>
    public void PreviewAtAge(float seconds)
    {
        if (!initialized) return;
        age = Mathf.Max(0f, seconds);
        UpdateVisuals();
    }

    private static Cs2GrenadeUtilityVfx GetOrAdd(GameObject owner)
    {
        Cs2GrenadeUtilityVfx vfx = owner.GetComponent<Cs2GrenadeUtilityVfx>();
        return vfx != null ? vfx : owner.AddComponent<Cs2GrenadeUtilityVfx>();
    }

    private void Build(bool isDecoy)
    {
        if (initialized) return;
        initialized = true;
        decoy = isDecoy;
        age = 0f;
        pulseAt = 0f;

        core = CreateCard(isDecoy ? "Decoy muzzle bloom" : "Flash core",
            GetStarMaterial());
        surfaceRing = CreateCard(isDecoy ? "Decoy contact wave" :
            "Flash surface wave", GetRingMaterial());
        ResolveGround();
        wisps = new Card[isDecoy ? 2 : 3];
        for (int i = 0; i < wisps.Length; i++)
            wisps[i] = CreateCard((isDecoy ? "Decoy flame " : "Flash vapor ") + i,
                isDecoy ? (i == 0 ? GetMuzzleMaterial() :
                    GetMuzzleGlowMaterial()) : GetFlashMaterial());
        rays = new Card[isDecoy ? 4 : 8];
        for (int i = 0; i < rays.Length; i++)
            rays[i] = CreateCard((isDecoy ? "Decoy spark " : "Flash ray ") + i,
                GetRayMaterial());
        smoke = new Card[isDecoy ? 4 : 6];
        for (int i = 0; i < smoke.Length; i++)
            smoke[i] = CreateCard((isDecoy ? "Decoy smoke " : "Flash residue ") + i,
                GetSmokeMaterial());

        GameObject lightObject = new GameObject(isDecoy
            ? "Decoy shot light" : "Flashbang light", typeof(Light));
        lightObject.transform.SetParent(transform, false);
        lightObject.transform.localPosition = Vector3.up * (isDecoy ? 0.22f : 0.05f);
        glow = lightObject.GetComponent<Light>();
        glow.type = LightType.Point;
        glow.color = isDecoy
            ? new Color(1f, 0.49f, 0.18f)
            : new Color(0.97f, 0.97f, 1f);
        glow.range = isDecoy ? 3.8f : 11f;
        glow.shadows = LightShadows.None;
        UpdateVisuals();
    }

    private void Update()
    {
        if (!initialized) return;
        age += Time.deltaTime;
        UpdateVisuals();
    }

    private void UpdateVisuals()
    {
        if (decoy) UpdateDecoy();
        else UpdateFlash();
    }

    private void UpdateFlash()
    {
        float flash = Mathf.Clamp01(1f - age / 0.34f);
        float smokeFade = Mathf.Clamp01(1f - age / 0.34f);
        float expand = Mathf.Clamp01(age / 0.25f);
        float wave = Mathf.Clamp01(1f - age / 0.26f);

        Place(ref core, flash > 0f, Vector3.up * 0.08f,
            new Vector2(Mathf.Lerp(2.0f, 4.3f, expand),
                Mathf.Lerp(1.7f, 3.3f, expand)), 0f,
            new Color(1f, 1f, 0.95f, flash));

        float waveRadius = 0.35f + age * 9f;
        PlaceFlat(ref surfaceRing, hasGround && wave > 0f,
            groundOffset, Vector2.one * (waveRadius * 2.8f),
            new Color(0.95f, 0.94f, 0.87f, wave * wave * 0.55f));

        for (int i = 0; i < wisps.Length; i++)
        {
            float angle = i * 120f + 17f;
            float radians = angle * Mathf.Deg2Rad;
            Vector3 offset = new Vector3(Mathf.Cos(radians),
                0.24f + 0.14f * i,
                Mathf.Sin(radians)) * (0.14f + expand * 0.42f);
            float size = (0.75f + i * 0.12f) * (0.7f + expand * 0.75f);
            Place(ref wisps[i], flash > 0f && age > 0.035f, offset,
                Vector2.one * size, angle + age * 75f,
                new Color(0.93f, 0.96f, 1f,
                    flash * (0.32f - i * 0.04f)));
        }

        for (int i = 0; i < rays.Length; i++)
        {
            float angle = i * 45f + 11f;
            float radians = angle * Mathf.Deg2Rad;
            Vector3 offset = new Vector3(Mathf.Sin(radians),
                Mathf.Cos(radians), 0f) * (0.31f + expand * 0.52f);
            Place(ref rays[i], flash > 0f, Vector3.up * 0.08f + offset,
                new Vector2(0.20f + expand * 0.06f,
                    1.35f + expand * 1.80f), angle,
                new Color(1f, 0.99f, 0.91f,
                    flash * flash * (i % 2 == 0 ? 0.75f : 0.48f)));
        }

        for (int i = 0; i < smoke.Length; i++)
        {
            float angle = i * 2.3999632f;
            float drift = 0.17f + age * (0.32f + 0.035f * i);
            Vector3 offset = new Vector3(Mathf.Cos(angle) * drift,
                0.12f + age * (0.45f + 0.055f * (i % 3)),
                Mathf.Sin(angle) * drift);
            float size = 0.33f + age * (0.95f + 0.1f * i);
            Place(ref smoke[i], smokeFade > 0f, offset,
                Vector2.one * size, i * 53f + age * 17f,
                new Color(0.65f, 0.67f, 0.68f,
                    smokeFade * (0.24f + 0.04f * (i % 3))));
        }

        if (glow != null)
        {
            glow.enabled = age < 0.20f;
            glow.intensity = 9f * flash * flash;
        }
    }

    private void UpdateDecoy()
    {
        float pulseAge = Mathf.Max(0f, age - pulseAt);
        float burst = Mathf.Clamp01(1f - pulseAge / 0.20f);
        float smokeFade = Mathf.Clamp01(1f - pulseAge / 0.76f);
        float expand = Mathf.Clamp01(pulseAge / 0.20f);
        float wave = Mathf.Clamp01(1f - pulseAge / 0.16f);
        Vector3 tip = Vector3.up * 0.29f;

        Place(ref core, burst > 0f, tip,
            new Vector2(Mathf.Lerp(1.3f, 2.2f, expand),
                Mathf.Lerp(0.8f, 1.6f, expand)),
            25f + pulseAt * 91f,
            new Color(1f, 0.70f, 0.32f, burst * 0.90f));
        float waveRadius = 0.20f + pulseAge * 3.3f;
        PlaceFlat(ref surfaceRing, hasGround && wave > 0f,
            groundOffset, Vector2.one * (waveRadius * 2.8f),
            new Color(1f, 0.54f, 0.22f, wave * wave * 0.31f));
        for (int i = 0; i < wisps.Length; i++)
        {
            float angle = i * 79f + 14f + pulseAt * 41f;
            Place(ref wisps[i], burst > 0f,
                tip + new Vector3((i - 0.5f) * 0.10f, 0.02f, 0f),
                new Vector2(0.64f + i * 0.16f,
                    0.86f + expand * 0.88f), angle,
                new Color(1f, 0.88f, 0.63f,
                    burst * (i == 0 ? 0.95f : 0.66f)));
        }
        for (int i = 0; i < rays.Length; i++)
        {
            float angle = i * 87f + 22f + pulseAt * 31f;
            float radians = angle * Mathf.Deg2Rad;
            Vector3 offset = new Vector3(Mathf.Sin(radians),
                Mathf.Cos(radians), 0f) * (0.10f + expand * 0.18f);
            Place(ref rays[i], burst > 0f, tip + offset,
                new Vector2(0.10f, 0.60f + expand * 0.75f), angle,
                new Color(1f, 0.74f, 0.42f,
                    burst * burst * (i % 2 == 0 ? 0.76f : 0.47f)));
        }
        for (int i = 0; i < smoke.Length; i++)
        {
            float angle = i * 2.3999632f + pulseAt * 0.6f;
            float drift = 0.08f + pulseAge * (0.20f + i * 0.04f);
            Vector3 offset = new Vector3(Mathf.Cos(angle) * drift,
                0.28f + pulseAge * (0.18f + i * 0.05f),
                Mathf.Sin(angle) * drift);
            Place(ref smoke[i], smokeFade > 0f, offset,
                Vector2.one * (0.20f + pulseAge * (0.47f + i * 0.07f)),
                i * 61f + pulseAge * 23f,
                new Color(0.63f, 0.65f, 0.67f,
                    smokeFade * (0.24f + i * 0.025f)));
        }

        if (glow != null)
        {
            glow.enabled = pulseAge < 0.12f;
            glow.intensity = 3.8f * burst * burst;
        }
    }

    private Card CreateCard(string label, Material material)
    {
        GameObject go = GameObject.CreatePrimitive(PrimitiveType.Quad);
        go.name = label;
        go.transform.SetParent(transform, false);
        Collider collider = go.GetComponent<Collider>();
        if (collider != null) collider.enabled = false;
        Renderer renderer = go.GetComponent<Renderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        return new Card { Transform = go.transform, Renderer = renderer };
    }

    private void ResolveGround()
    {
        RaycastHit[] hits = Physics.RaycastAll(transform.position +
            Vector3.up * 0.25f, Vector3.down, 4.5f,
            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        float nearest = float.PositiveInfinity;
        for (int i = 0; i < hits.Length; i++)
        {
            RaycastHit hit = hits[i];
            if (hit.collider == null ||
                hit.collider.transform.IsChildOf(transform) ||
                hit.distance >= nearest || hit.normal.y < 0.45f) continue;
            nearest = hit.distance;
            groundOffset = transform.InverseTransformPoint(hit.point +
                hit.normal * 0.02f);
            groundNormal = hit.normal;
            hasGround = true;
        }
    }

    private void PlaceFlat(ref Card card, bool active, Vector3 localPosition,
        Vector2 size, Color tint)
    {
        Place(ref card, active, localPosition, size, 0f, tint);
        if (active && card.Transform != null)
            card.Transform.rotation = Quaternion.FromToRotation(
                Vector3.forward, groundNormal);
    }

    private static void Place(ref Card card, bool active, Vector3 localPosition,
        Vector2 size, float roll, Color tint)
    {
        if (card.Renderer == null) return;
        card.Renderer.enabled = active;
        if (!active) return;
        card.Transform.localPosition = localPosition;
        card.Transform.localScale = new Vector3(size.x, size.y, 1f);
        Camera camera = Camera.main;
        if (camera != null)
        {
            Vector3 toward = camera.transform.position - card.Transform.position;
            if (toward.sqrMagnitude > 0.0001f)
                card.Transform.rotation = Quaternion.LookRotation(toward) *
                    Quaternion.AngleAxis(roll, Vector3.forward);
        }
        Properties.Clear();
        Properties.SetColor("_Color", tint);
        card.Renderer.SetPropertyBlock(Properties);
    }

    private static Material GetStarMaterial()
    {
        return starMaterial != null ? starMaterial :
            starMaterial = MakeBurstMaterial("Grenade hot burst", 0f);
    }

    private static Material GetRingMaterial()
    {
        return ringMaterial != null ? ringMaterial :
            ringMaterial = MakeBurstMaterial("Grenade surface wave", 1f);
    }

    private static Material GetRayMaterial()
    {
        return rayMaterial != null ? rayMaterial :
            rayMaterial = MakeBurstMaterial("Grenade burst ray", 2f);
    }

    private static Material MakeBurstMaterial(string label, float mode)
    {
        Material material = new Material(
            Resources.Load<Shader>("Shaders/CS2GrenadeUtilityBurst"))
        {
            name = label,
            hideFlags = HideFlags.HideAndDontSave
        };
        material.SetColor("_Color", Color.white);
        material.SetFloat("_Mode", mode);
        material.renderQueue = (int)RenderQueue.Transparent;
        return material;
    }

    private static Material GetFlashMaterial()
    {
        return flashMaterial != null ? flashMaterial :
            flashMaterial = MakeTexturedMaterial("Flashbang vapor",
                "ShotEffects/Muzzle/wispy_flash", true, true);
    }

    private static Material GetMuzzleMaterial()
    {
        return muzzleMaterial != null ? muzzleMaterial :
            muzzleMaterial = MakeTexturedMaterial("Decoy muzzle flame",
                "ShotEffects/Muzzle/flash3", true, false);
    }

    private static Material GetMuzzleGlowMaterial()
    {
        return muzzleGlowMaterial != null ? muzzleGlowMaterial :
            muzzleGlowMaterial = MakeTexturedMaterial("Decoy muzzle glow",
                "ShotEffects/Muzzle/flash1", true, false);
    }

    private static Material GetSmokeMaterial()
    {
        return smokeMaterial != null ? smokeMaterial :
            smokeMaterial = MakeTexturedMaterial("Grenade residual smoke",
                "ShotEffects/Muzzle/smoke", false, false);
    }

    private static Material MakeTexturedMaterial(string label, string path,
        bool additive, bool useAlpha)
    {
        Material material = new Material(
            Resources.Load<Shader>("Shaders/CS2ShotTextured"))
        {
            name = label,
            hideFlags = HideFlags.HideAndDontSave
        };
        material.SetTexture("_MainTex", Resources.Load<Texture2D>(path));
        material.SetColor("_Color", Color.white);
        material.SetFloat("_SrcBlend", additive
            ? (float)BlendMode.One : (float)BlendMode.SrcAlpha);
        material.SetFloat("_DstBlend", additive
            ? (float)BlendMode.One : (float)BlendMode.OneMinusSrcAlpha);
        material.SetFloat("_Additive", additive ? 1f : 0f);
        material.SetFloat("_UseTextureAlpha", useAlpha ? 1f : 0f);
        material.renderQueue = (int)RenderQueue.Transparent;
        return material;
    }
}
