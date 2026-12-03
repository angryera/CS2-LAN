using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Textured, short-lived presentation for HE blasts and burning inferno cells.
/// The projectile owns the lifetime and the authoritative fire footprint.
/// </summary>
public sealed class Cs2GrenadeBlastEffects : MonoBehaviour
{
    private const float FireDamageInterval = 0.25f;
    private const float FireDamageRadius = 0.85f;

    private enum EffectKind { Explosion, Fire }

    private sealed class Card
    {
        public Transform Transform;
        public Renderer Renderer;
    }

    private static readonly MaterialPropertyBlock Properties = new MaterialPropertyBlock();
    private static Material fireMaterial;
    private static Material smokeMaterial;
    private static Material sparkMaterial;
    private static Material blastMaterial;
    private static Material flashMaterial;
    private static Material burnMaterial;
    private static Material unevenBurnMaterial;
    private static Material shockMaterial;
    private static Texture2D[] fireFrames;

    private EffectKind kind;
    private Card[] cards;
    private Card[] smokeCards;
    private Card[] sparks;
    private Card[] debris;
    private Card[] groundCards;
    private Card[] ignitionCards;
    private Card[] embers;
    private Vector4[] fireGroundData;
    private Vector3 fireGroundCenter;
    private float fireGroundSize;
    private bool unevenFireGround;
    private Light glow;
    private Vector3[] fireCells;
    private bool[] fireSupported;
    private float[] ignitionTimes;
    private Transform thrower;
    private string weaponId;
    private bool appliesGameplay;
    private float bornAt;
    private float duration;
    private float nextDamageTime;
    private Vector3 blastGround;

    public static void SpawnExplosion(GameObject owner)
    {
        Cs2GrenadeBlastEffects effect = owner.AddComponent<Cs2GrenadeBlastEffects>();
        effect.kind = EffectKind.Explosion;
        effect.duration = 0.9f;
        effect.bornAt = Time.time;
        effect.BuildExplosion();
    }

    public static void SpawnFire(GameObject owner, Vector3[] cells,
        bool[] supported, float[] ignition, float lifetime,
        Transform attacker, string grenadeId, bool authoritative)
    {
        Cs2GrenadeBlastEffects effect = owner.AddComponent<Cs2GrenadeBlastEffects>();
        effect.kind = EffectKind.Fire;
        effect.fireCells = cells;
        effect.fireSupported = supported;
        effect.ignitionTimes = ignition;
        effect.duration = lifetime;
        effect.thrower = attacker;
        effect.weaponId = grenadeId;
        effect.appliesGameplay = authoritative;
        effect.bornAt = Time.time;
        effect.nextDamageTime = Time.time + FireDamageInterval;
        effect.BuildFire();
    }

    /// <summary>Pose this effect for an editor preview without applying damage.</summary>
    public void PreviewAtAge(float age)
    {
        age = Mathf.Max(0f, age);
        bornAt = Time.time - age;
        appliesGameplay = false;
        if (kind == EffectKind.Explosion) UpdateExplosion(age);
        else UpdateFire(age);
    }

    private void BuildExplosion()
    {
        blastGround = FindBlastGround();
        cards = new Card[2];
        cards[0] = CreateCard("HE flash", GetFlashMaterial());
        cards[1] = CreateCard("HE blast", GetBlastMaterial());
        groundCards = new[] { CreateCard("HE pressure ring", GetShockMaterial()) };
        smokeCards = new Card[16];
        for (int i = 0; i < smokeCards.Length; i++)
            smokeCards[i] = CreateCard("HE rolling smoke " + i, GetSmokeMaterial());
        sparks = new Card[18];
        for (int i = 0; i < sparks.Length; i++)
            sparks[i] = CreateCard("HE spark " + i, GetSparkMaterial());
        debris = new Card[10];
        for (int i = 0; i < debris.Length; i++)
            debris[i] = CreateCard("HE debris " + i, GetSparkMaterial());
        glow = CreateLight(new Color(1f, 0.76f, 0.42f), 9f, 8f);
        UpdateExplosion(0f);
    }

    private void BuildFire()
    {
        if (fireCells == null || fireSupported == null || ignitionTimes == null)
            return;
        cards = new Card[fireCells.Length * 2];
        smokeCards = new Card[fireCells.Length];
        ignitionCards = new Card[fireCells.Length];
        embers = new Card[fireCells.Length];
        fireGroundData = new Vector4[16];
        float minX = float.PositiveInfinity;
        float maxX = float.NegativeInfinity;
        float minZ = float.PositiveInfinity;
        float maxZ = float.NegativeInfinity;
        float minY = float.PositiveInfinity;
        float maxY = float.NegativeInfinity;
        float groundHeight = 0f;
        int supportedCount = 0;
        for (int i = 0; i < fireCells.Length; i++)
        {
            if (!fireSupported[i]) continue;
            Vector3 cell = fireCells[i];
            minX = Mathf.Min(minX, cell.x);
            maxX = Mathf.Max(maxX, cell.x);
            minZ = Mathf.Min(minZ, cell.z);
            maxZ = Mathf.Max(maxZ, cell.z);
            minY = Mathf.Min(minY, cell.y);
            maxY = Mathf.Max(maxY, cell.y);
            groundHeight += cell.y;
            supportedCount++;
            ignitionCards[i] = CreateCard("Inferno ignition " + i,
                GetBlastMaterial());
            for (int tongue = 0; tongue < 2; tongue++)
                cards[i * 2 + tongue] = CreateCard(
                    "Inferno flame " + i + "." + tongue, GetFireMaterial());
            embers[i] = CreateCard("Inferno ember " + i,
                GetSparkMaterial());
            if (i % 2 == 0 || i == 0)
                smokeCards[i] = CreateCard("Inferno smoke " + i,
                    GetSmokeMaterial());
        }
        unevenFireGround = supportedCount > 0 && maxY - minY > 0.18f;
        groundCards = new Card[unevenFireGround ? fireCells.Length : 1];
        if (supportedCount > 0)
        {
            fireGroundCenter = new Vector3((minX + maxX) * 0.5f,
                groundHeight / supportedCount + 0.025f,
                (minZ + maxZ) * 0.5f);
            fireGroundSize = Mathf.Max(maxX - minX, maxZ - minZ) + 3.2f;
            if (unevenFireGround)
            {
                for (int i = 0; i < fireCells.Length; i++)
                    if (fireSupported[i])
                        groundCards[i] = CreateCard(
                            "Inferno surface burn " + i,
                            GetUnevenBurnMaterial());
            }
            else
                groundCards[0] = CreateCard("Inferno joined burning ground",
                    GetBurnMaterial());
        }
        glow = CreateLight(new Color(1f, 0.36f, 0.08f), 3.8f, 4.5f);
        UpdateFire(0f);
    }

    private void Update()
    {
        float age = Time.time - bornAt;
        if (kind == EffectKind.Explosion)
        {
            UpdateExplosion(age);
            return;
        }

        UpdateFire(age);
        if (!appliesGameplay || age >= duration ||
            Time.time < nextDamageTime) return;
        Cs2GrenadeProjectile projectile = GetComponent<Cs2GrenadeProjectile>();
        if (projectile != null && projectile.IsExtinguishedBySmoke()) return;
        nextDamageTime += FireDamageInterval;
        if (nextDamageTime < Time.time)
            nextDamageTime = Time.time + FireDamageInterval;

        // A single hit per victim per tick, even when multiple cells overlap.
        int damage = Mathf.RoundToInt(Mathf.Lerp(2f, 7f,
            Mathf.Clamp01(age / 1.5f)));
        Cs2LocalMatch.NotifyFire(fireCells, fireSupported, ignitionTimes,
            age, thrower, weaponId, damage, FireDamageRadius);
    }

    private void UpdateExplosion(float age)
    {
        if (cards == null) return;
        float detonationHeight = Mathf.Max(0f,
            transform.position.y - blastGround.y);
        float groundContact = 1f - Mathf.SmoothStep(0.7f, 2.4f,
            detonationHeight);
        Vector3 center = Vector3.Lerp(transform.position,
            blastGround + Vector3.up * 0.24f,
            groundContact * 0.62f);
        float flash = Mathf.Clamp01(1f - age / 0.12f);
        float fireball = Mathf.Clamp01(1f - age / 0.32f);
        float fireballGrow = Mathf.SmoothStep(0f, 1f, age / 0.11f);
        SetBillboard(cards[0], center + Vector3.up * 0.08f,
            new Vector2(Mathf.Lerp(2.0f, 4.1f, 1f - flash),
                Mathf.Lerp(1.25f, 2.35f, 1f - flash)),
            new Color(1f, 0.97f, 0.78f, flash * flash * 0.92f));
        SetBillboard(cards[1], center + Vector3.up *
            (0.06f + fireballGrow * 0.12f),
            new Vector2(Mathf.Lerp(1.65f, 4.75f, fireballGrow),
                Mathf.Lerp(1.05f, 2.55f, fireballGrow)),
            new Color(1f, 0.88f, 0.71f, fireball * 0.88f),
            FireFrame(Mathf.FloorToInt(age * 23f)));

        float wave = Mathf.SmoothStep(0f, 1f, age / 0.33f);
        SetFlat(groundCards[0], blastGround + Vector3.up * 0.035f,
            0.9f + wave * 6.8f, age * 20f,
            new Color(1f, 0.77f, 0.53f,
                Mathf.Clamp01((0.46f - age) / 0.37f) *
                    0.85f * groundContact));

        for (int i = 0; i < smokeCards.Length; i++)
        {
            float phase = i * 2.3999632f;
            float birth = 0.025f + (i % 5) * 0.018f;
            float particleAge = Mathf.Max(0f, age - birth);
            float grow = Mathf.SmoothStep(0f, 1f, particleAge / 0.28f);
            float fade = Mathf.Clamp01((duration - age) / 0.46f);
            float ring = i < 6 ? 0.58f : 1.65f + (i % 3) * 0.13f;
            Vector3 offset = new Vector3(Mathf.Cos(phase), 0f,
                Mathf.Sin(phase)) * ring * grow;
            offset.y = 0.12f + (i % 4) * 0.16f + particleAge *
                (i < 6 ? 0.78f : 0.37f);
            float size = (i < 6 ? 1.0f : 0.82f) *
                (0.82f + (i % 3) * 0.14f) * Mathf.Lerp(0.45f, 2.5f, grow);
            SetBillboard(smokeCards[i], center + offset,
                Vector2.one * size,
                new Color(0.39f, 0.36f, 0.33f,
                    0.62f * fade * Mathf.Clamp01((age - birth) / 0.11f)));
        }

        for (int i = 0; i < sparks.Length; i++)
        {
            float angle = i * 2.3999632f;
            float speed = 5.2f + (i % 5) * 0.78f;
            float life = Mathf.Clamp01(1f - age / (0.28f + (i % 4) * 0.07f));
            Vector3 velocity = new Vector3(Mathf.Cos(angle) * speed,
                2.0f + (i % 4) * 0.8f, Mathf.Sin(angle) * speed);
            Vector3 point = center + Vector3.up * 0.12f +
                velocity * age - Vector3.up * (9f * age * age);
            SetBillboard(sparks[i], point,
                new Vector2(0.08f, 0.24f + speed * 0.023f) * life,
                new Color(1f, 0.81f + (i % 3) * 0.06f, 0.42f,
                    life * 0.93f));
        }
        for (int i = 0; i < debris.Length; i++)
        {
            float angle = i * 2.3999632f + 0.42f;
            float life = Mathf.Clamp01(1f - age / (0.39f + (i % 3) * 0.06f));
            float speed = 2.7f + (i % 4) * 0.65f;
            Vector3 point = center + new Vector3(
                Mathf.Cos(angle) * speed * age,
                0.12f + (2.1f + (i % 3) * 0.6f) * age - 7f * age * age,
                Mathf.Sin(angle) * speed * age);
            SetBillboard(debris[i], point,
                new Vector2(0.08f, 0.14f) * life,
                new Color(0.17f, 0.13f, 0.09f, life * 0.8f));
        }
        if (glow != null)
        {
            glow.transform.position = center + Vector3.up * 0.12f;
            glow.intensity = 8f * flash + 2.1f * fireball;
        }
    }

    private void UpdateFire(float age)
    {
        if (cards == null) return;
        float endFade = Mathf.SmoothStep(0f, 1f,
            Mathf.Clamp01((duration - age) / 1.15f));
        int active = 0;
        int groundCellCount = 0;
        for (int i = 0; i < fireCells.Length; i++)
        {
            if (!fireSupported[i]) continue;
            float ignition = ignitionTimes[i];
            float ignitionAge = age - ignition;
            float growth = Mathf.SmoothStep(0f, 1f,
                Mathf.Clamp01(ignitionAge / 0.31f));
            if (growth > 0f) active++;
            if (groundCellCount < fireGroundData.Length)
                fireGroundData[groundCellCount++] = new Vector4(
                    fireCells[i].x, fireCells[i].z, growth, 0f);
            if (unevenFireGround)
                SetFlat(groundCards[i],
                    fireCells[i] + Vector3.up * 0.026f,
                    2.1f * growth, i * 37f,
                    new Color(1f, 1f, 1f, endFade * growth));

            float ignitionFade = Mathf.Clamp01(1f - ignitionAge / 0.33f);
            SetBillboard(ignitionCards[i], fireCells[i] + Vector3.up * 0.23f,
                Vector2.one * Mathf.Lerp(0.28f, 1.1f,
                    Mathf.Clamp01(ignitionAge / 0.18f)),
                new Color(1f, 0.87f, 0.65f,
                    ignitionAge >= 0f ? ignitionFade * 0.8f * endFade : 0f),
                FireFrame(i + Mathf.FloorToInt(age * 15f)));

            for (int tongue = 0; tongue < 2; tongue++)
            {
                Card card = cards[i * 2 + tongue];
                float phase = i * 1.78f + tongue * 2.35f;
                float flicker = 0.80f + 0.20f * Mathf.Sin(
                    age * (7.3f + tongue * 1.7f) + phase);
                float height = (tongue == 0 ? 1.12f : 0.82f) *
                    (0.78f + (i % 5) * 0.07f) * flicker * growth;
                float width = (tongue == 0 ? 1.13f : 0.77f) * growth;
                float sway = Mathf.Sin(age * (5.3f + tongue) + phase);
                Vector3 point = fireCells[i] + new Vector3(
                    Mathf.Cos(phase) * (tongue == 0 ? 0.09f : 0.25f) +
                        sway * 0.065f,
                    height * 0.51f + 0.025f,
                    Mathf.Sin(phase) * (tongue == 0 ? 0.09f : 0.25f));
                SetBillboard(card, point, new Vector2(width, height),
                    new Color(1f, 0.91f - (i % 3) * 0.035f, 0.77f,
                        endFade * growth * (tongue == 0 ? 0.83f : 0.60f)),
                    FireFrame(Mathf.FloorToInt((age - ignition) * 12f) +
                        i * 3 + tongue * 2), sway * 7f,
                    i * 1.71f + tongue * 2.39f);
            }

            float emberPhase = Mathf.Repeat(
                Mathf.Max(0f, ignitionAge) * (0.67f + i % 3 * 0.08f) +
                i * 0.37f, 1f);
            float emberFade = Mathf.Sin(emberPhase * Mathf.PI) * growth *
                endFade;
            Vector3 emberPoint = fireCells[i] + new Vector3(
                Mathf.Sin(i * 2.17f + age * 0.7f) * 0.37f,
                0.10f + emberPhase * (0.55f + (i % 4) * 0.12f),
                Mathf.Cos(i * 1.83f + age * 0.6f) * 0.37f);
            SetBillboard(embers[i], emberPoint,
                new Vector2(0.035f, 0.065f) * (1f - emberPhase * 0.4f),
                new Color(1f, 0.64f, 0.19f, emberFade * 0.67f));

            Card smoke = smokeCards[i];
            if (smoke == null) continue;
            float smokeAge = Mathf.Max(0f, ignitionAge);
            float driftAge = Mathf.Repeat(smokeAge * 0.55f + i * 0.31f, 1.7f);
            float smokeFade = Mathf.SmoothStep(0f, 1f,
                Mathf.Clamp01(driftAge / 0.27f)) *
                Mathf.Clamp01((1.7f - driftAge) / 0.47f);
            Vector3 smokePoint = fireCells[i] + new Vector3(
                Mathf.Sin(age * 0.74f + i) * 0.26f,
                0.36f + driftAge * 0.75f,
                Mathf.Cos(age * 0.68f + i) * 0.26f);
            float smokeSize = 0.5f + driftAge * 0.34f;
            SetBillboard(smoke, smokePoint, Vector2.one * smokeSize,
                new Color(0.25f, 0.24f, 0.22f,
                    0.29f * growth * endFade * smokeFade));
        }
        if (!unevenFireGround)
            SetFireGround(groundCards[0], fireGroundCenter, fireGroundSize,
                fireGroundData, groundCellCount,
                new Color(1f, 1f, 1f, endFade));
        if (glow != null)
        {
            glow.transform.position = transform.position + Vector3.up * 0.5f;
            glow.intensity = active > 0
                ? (2.9f + 0.35f * Mathf.Sin(age * 9f)) * endFade : 0f;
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

    private Light CreateLight(Color color, float intensity, float range)
    {
        GameObject go = new GameObject("Grenade light");
        go.transform.SetParent(transform, false);
        go.transform.localPosition = Vector3.up * 0.5f;
        Light light = go.AddComponent<Light>();
        light.type = LightType.Point;
        light.color = color;
        light.intensity = intensity;
        light.range = range;
        light.shadows = LightShadows.None;
        return light;
    }

    private static void SetBillboard(Card card, Vector3 point, Vector2 size,
        Color color, Texture2D texture = null, float roll = 0f,
        float variation = 0f)
    {
        if (card == null) return;
        card.Renderer.enabled = color.a > 0.002f && size.x > 0.002f &&
            size.y > 0.002f;
        if (!card.Renderer.enabled) return;
        card.Transform.position = point;
        card.Transform.localScale = new Vector3(size.x, size.y, 1f);
        Camera camera = Camera.main;
        if (camera != null)
        {
            Vector3 facing = camera.transform.position - point;
            if (facing.sqrMagnitude > 0.0001f)
                card.Transform.rotation = Quaternion.LookRotation(facing);
        }
        if (roll != 0f) card.Transform.Rotate(0f, 0f, roll, Space.Self);
        Properties.Clear();
        Properties.SetColor("_Color", color);
        if (texture != null) Properties.SetTexture("_MainTex", texture);
        if (variation != 0f) Properties.SetFloat("_Variation", variation);
        card.Renderer.SetPropertyBlock(Properties);
    }

    private static void SetFlat(Card card, Vector3 point, float size,
        float angle, Color color)
    {
        if (card == null) return;
        card.Renderer.enabled = color.a > 0.002f && size > 0.002f;
        if (!card.Renderer.enabled) return;
        card.Transform.position = point;
        card.Transform.rotation = Quaternion.Euler(90f, 0f, angle);
        card.Transform.localScale = new Vector3(size, size, 1f);
        Properties.Clear();
        Properties.SetColor("_Color", color);
        card.Renderer.SetPropertyBlock(Properties);
    }

    private static void SetFireGround(Card card, Vector3 point, float size,
        Vector4[] cells, int count, Color color)
    {
        if (card == null) return;
        card.Renderer.enabled = color.a > 0.002f && count > 0;
        if (!card.Renderer.enabled) return;
        card.Transform.position = point;
        card.Transform.rotation = Quaternion.Euler(90f, 0f, 0f);
        card.Transform.localScale = new Vector3(size, size, 1f);
        Properties.Clear();
        Properties.SetColor("_Color", color);
        Properties.SetFloat("_FireCellCount", count);
        Properties.SetVectorArray("_FireCells", cells);
        card.Renderer.SetPropertyBlock(Properties);
    }

    private static Texture2D FireFrame(int index)
    {
        if (fireFrames == null)
        {
            fireFrames = new Texture2D[4];
            const string path = "ShotEffects/Muzzle/fire_gas";
            fireFrames[0] = Resources.Load<Texture2D>(path);
            for (int i = 1; i < fireFrames.Length; i++)
                fireFrames[i] = Resources.Load<Texture2D>(path + "_" + i);
        }
        return fireFrames[(index & int.MaxValue) % fireFrames.Length];
    }

    private Vector3 FindBlastGround()
    {
        RaycastHit[] hits = Physics.RaycastAll(transform.position +
            Vector3.up * 0.45f, Vector3.down, 5f,
            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        float nearest = float.PositiveInfinity;
        Vector3 ground = transform.position;
        for (int i = 0; i < hits.Length; i++)
        {
            RaycastHit hit = hits[i];
            if (hit.collider == null || hit.normal.y < 0.55f ||
                hit.collider.transform.IsChildOf(transform) ||
                hit.collider.GetComponentInParent<Cs2Damageable>() != null ||
                hit.distance >= nearest) continue;
            nearest = hit.distance;
            ground = hit.point;
        }
        return ground;
    }

    private static Material GetFireMaterial()
    {
        if (fireMaterial != null) return fireMaterial;
        Shader shader = Resources.Load<Shader>("Shaders/CS2GrenadeFlame");
        if (shader == null) shader = Resources.Load<Shader>("Shaders/CS2ShotTextured");
        fireMaterial = MakeMaterial("Grenade flame", shader,
            "ShotEffects/Muzzle/fire_gas");
        return fireMaterial;
    }

    private static Material GetBurnMaterial()
    {
        if (burnMaterial != null) return burnMaterial;
        burnMaterial = MakeGroundMaterial("Inferno burning ground", 0f);
        return burnMaterial;
    }

    private static Material GetUnevenBurnMaterial()
    {
        if (unevenBurnMaterial != null) return unevenBurnMaterial;
        unevenBurnMaterial = MakeGroundMaterial("Inferno uneven surface burn", 2f);
        return unevenBurnMaterial;
    }

    private static Material GetShockMaterial()
    {
        if (shockMaterial != null) return shockMaterial;
        shockMaterial = MakeGroundMaterial("HE pressure ring", 1f);
        return shockMaterial;
    }

    private static Material MakeGroundMaterial(string label, float mode)
    {
        Shader shader = Resources.Load<Shader>("Shaders/CS2GrenadeGround");
        if (shader == null)
            throw new System.InvalidOperationException(
                "Missing CS2 grenade ground shader resource.");
        Material material = new Material(shader)
        {
            name = label,
            hideFlags = HideFlags.HideAndDontSave
        };
        material.SetFloat("_Mode", mode);
        material.renderQueue = (int)RenderQueue.Transparent;
        return material;
    }

    private static Material GetBlastMaterial()
    {
        if (blastMaterial != null) return blastMaterial;
        blastMaterial = MakeMaterial("Grenade blast",
            Resources.Load<Shader>("Shaders/CS2ShotTextured"),
            "ShotEffects/Muzzle/fire_gas");
        return blastMaterial;
    }

    private static Material GetFlashMaterial()
    {
        if (flashMaterial != null) return flashMaterial;
        Shader shader = Resources.Load<Shader>("Shaders/CS2GrenadeTransparent");
        flashMaterial = new Material(shader)
        {
            name = "Grenade flash bloom",
            hideFlags = HideFlags.HideAndDontSave
        };
        flashMaterial.SetColor("_Color", Color.white);
        flashMaterial.SetFloat("_Shape", 1f);
        flashMaterial.renderQueue = (int)RenderQueue.Transparent;
        return flashMaterial;
    }

    private static Material GetSmokeMaterial()
    {
        if (smokeMaterial != null) return smokeMaterial;
        smokeMaterial = MakeMaterial("Grenade blast smoke",
            Resources.Load<Shader>("Shaders/CS2ShotTextured"),
            "ShotEffects/Muzzle/smoke");
        return smokeMaterial;
    }

    private static Material GetSparkMaterial()
    {
        if (sparkMaterial != null) return sparkMaterial;
        sparkMaterial = MakeMaterial("Grenade sparks",
            Resources.Load<Shader>("Shaders/CS2ShotTextured"),
            "ShotEffects/Tracers/sparks");
        return sparkMaterial;
    }

    private static Material MakeMaterial(string label, Shader shader,
        string texturePath)
    {
        Material material = new Material(shader)
        {
            name = label,
            hideFlags = HideFlags.HideAndDontSave
        };
        material.SetTexture("_MainTex", Resources.Load<Texture2D>(texturePath));
        material.SetColor("_Color", Color.white);
        if (shader.name == "CS2/ShotTextured")
        {
            material.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            material.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            material.SetFloat("_Additive", 0f);
        }
        material.renderQueue = (int)RenderQueue.Transparent;
        return material;
    }
}
