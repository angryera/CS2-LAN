using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Surface classes used by bullet collision, penetration, and impact presentation.
/// Names on the imported CS2 physics meshes provide the default classification.
/// </summary>
public enum Cs2BulletMaterial
{
    Unknown,
    Concrete,
    Metal,
    Wood,
    Dirt,
    Glass,
    Water,
    Flesh,
    Sky
}

public static class Cs2BulletMaterials
{
    /// <summary>
    /// Maps Source 2 collision node extras.SurfaceProperty into the shared
    /// impact/penetration material. Unrecognized properties stay Unknown and
    /// therefore cannot be penetrated without an explicit rule override.
    /// </summary>
    public static Cs2BulletMaterial FromSurfaceProperty(string surfaceProperty)
    {
        if (string.IsNullOrEmpty(surfaceProperty)) return Cs2BulletMaterial.Unknown;
        if (string.Equals(surfaceProperty, "tile", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(surfaceProperty, "pottery", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(surfaceProperty, "porcelain", StringComparison.OrdinalIgnoreCase))
            return Cs2BulletMaterial.Concrete;
        return FromName(surfaceProperty);
    }

    /// <summary>
    /// Imported physics_npcclip/playerclip and physics_passbullets meshes are
    /// collision aids, not bullet blockers. Call this before processing a hit.
    /// Sky remains a blocker but must not receive an impact decal.
    /// </summary>
    public static bool BlocksBullets(Collider collider)
    {
        if (collider == null || !collider.enabled) return false;
        Cs2BulletMaterialOverride setting = collider.GetComponentInParent<Cs2BulletMaterialOverride>();
        if (setting != null && setting.IgnoreForBullets) return false;
        for (Transform current = collider.transform; current != null; current = current.parent)
        {
            string name = current.name;
            if (Has(name, "physics_passbullets") || Has(name, "physics_npcclip") ||
                Has(name, "physics_playerclip") || Has(name, "physics_ladder_npcclip"))
                return false;
        }
        return true;
    }

    public static Cs2BulletMaterial Classify(Collider collider)
    {
        if (collider == null) return Cs2BulletMaterial.Unknown;
        Cs2BulletMaterialOverride setting = collider.GetComponentInParent<Cs2BulletMaterialOverride>();
        // An imported SurfaceProperty="default" is an explicit unknown. Do not
        // fall back to a misleading mesh name and accidentally make it penetrable.
        if (setting != null) return setting.Material;
        if (collider.GetComponentInParent<Cs2Damageable>() != null)
            return Cs2BulletMaterial.Flesh;

        // The imported map collision objects have names such as
        // physics_group_wood_panel_tile_... and physics_window_glass_tile_....
        for (Transform current = collider.transform; current != null; current = current.parent)
        {
            Cs2BulletMaterial material = FromName(current.name);
            if (material != Cs2BulletMaterial.Unknown) return material;
        }
        PhysicMaterial physicsMaterial = collider.sharedMaterial;
        if (physicsMaterial != null)
        {
            Cs2BulletMaterial material = FromName(physicsMaterial.name);
            if (material != Cs2BulletMaterial.Unknown) return material;
        }
        Renderer renderer = collider.GetComponent<Renderer>();
        if (renderer != null && renderer.sharedMaterial != null)
        {
            Cs2BulletMaterial material = FromName(renderer.sharedMaterial.name);
            if (material != Cs2BulletMaterial.Unknown) return material;
        }
        return Cs2BulletMaterial.Unknown;
    }

    private static Cs2BulletMaterial FromName(string name)
    {
        if (Has(name, "sky")) return Cs2BulletMaterial.Sky;
        if (Has(name, "glass")) return Cs2BulletMaterial.Glass;
        if (Has(name, "concrete") || Has(name, "stone") || Has(name, "rock") ||
            Has(name, "brick")) return Cs2BulletMaterial.Concrete;
        if (Has(name, "window")) return Cs2BulletMaterial.Glass;
        if (Has(name, "water")) return Cs2BulletMaterial.Water;
        if (Has(name, "wood") || Has(name, "timber") || Has(name, "tree"))
            return Cs2BulletMaterial.Wood;
        if (Has(name, "metal") || Has(name, "steel") || Has(name, "iron") ||
            Has(name, "brass") || Has(name, "chainlink") || Has(name, "grate"))
            return Cs2BulletMaterial.Metal;
        if (Has(name, "dirt") || Has(name, "sand") || Has(name, "soil") ||
            Has(name, "mud") || Has(name, "grass")) return Cs2BulletMaterial.Dirt;
        return Cs2BulletMaterial.Unknown;
    }

    private static bool Has(string value, string token)
    {
        return !string.IsNullOrEmpty(value) &&
            value.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0;
    }
}

/// <summary>
/// Conservative, CS2-inspired wall penetration. These are prototype values,
/// not Valve weapon-script formulas. A successful exit requires a separate hit
/// on the far face of the same collider within the allowed thickness.
/// </summary>
public static class Cs2BulletPenetration
{
    public const int MaxTraceIterations = 12;
    public const float ExitOffsetMeters = 0.012f;
    private const float MinimumThicknessMeters = 0.004f;

    [Serializable]
    public struct WeaponSettings
    {
        public float PenetrationEnergy;
        public int MaxPenetrations;
        public bool PenetrateCharacters;
        public float MinDamageScale;
    }

    [Serializable]
    public struct SurfaceRule
    {
        public bool Penetrable;
        public float MaxThicknessMeters;
        public float BaseEnergyCost;
        public float EnergyCostPerMeter;
        public float DamageRetention;
        public float DamageLossPerMeter;

        public SurfaceRule(bool penetrable, float maxThicknessMeters, float baseEnergyCost,
            float energyCostPerMeter, float damageRetention, float damageLossPerMeter)
        {
            Penetrable = penetrable;
            MaxThicknessMeters = maxThicknessMeters;
            BaseEnergyCost = baseEnergyCost;
            EnergyCostPerMeter = energyCostPerMeter;
            DamageRetention = damageRetention;
            DamageLossPerMeter = damageLossPerMeter;
        }
    }

    public struct State
    {
        public float RemainingEnergy;
        public float DamageScale;
        public int Penetrations;
    }

    public struct ExitResult
    {
        public Cs2BulletMaterial Material;
        public Collider Collider;
        public Vector3 EntryPoint;
        public Vector3 ExitPoint;
        public Vector3 ExitNormal;
        public Vector3 NextOrigin;
        public float ThicknessMeters;
        public float EnergyCost;
        public float DamageRetention;
    }

    private static readonly Dictionary<string, WeaponSettings> WeaponOverrides =
        new Dictionary<string, WeaponSettings>(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, WeaponSettings> WeaponDefaults = BuildWeaponDefaults();
    private static readonly RaycastHit[] InteriorHits = new RaycastHit[16];
    private static readonly RaycastHit[] EntryHits = new RaycastHit[16];
    private static readonly Collider[] EntryOverlaps = new Collider[16];

    /// <summary>Replace a prototype weapon rule at runtime, e.g. from match settings.</summary>
    public static void SetWeaponSettings(string weaponId, WeaponSettings settings)
    {
        if (string.IsNullOrEmpty(weaponId)) return;
        WeaponOverrides[weaponId] = settings;
    }

    public static WeaponSettings GetWeaponSettings(string weaponId)
    {
        WeaponSettings settings;
        if (!string.IsNullOrEmpty(weaponId) && WeaponOverrides.TryGetValue(weaponId, out settings))
            return settings;
        if (string.IsNullOrEmpty(weaponId)) return MakeWeapon(0f, 0);
        if (WeaponDefaults.TryGetValue(weaponId, out settings)) return settings;
        return MakeWeapon(0f, 0);
    }

    public static State Start(WeaponSettings settings)
    {
        return new State
        {
            RemainingEnergy = Mathf.Max(0f, settings.PenetrationEnergy),
            DamageScale = 1f,
            Penetrations = 0
        };
    }

    public static SurfaceRule GetSurfaceRule(Cs2BulletMaterial material)
    {
        switch (material)
        {
            case Cs2BulletMaterial.Glass:
                return new SurfaceRule(true, 0.16f, 0.15f, 1.2f, 0.88f, 0.35f);
            case Cs2BulletMaterial.Wood:
                return new SurfaceRule(true, 0.35f, 0.35f, 3f, 0.78f, 0.55f);
            case Cs2BulletMaterial.Dirt:
                return new SurfaceRule(true, 0.24f, 0.7f, 6f, 0.68f, 0.75f);
            case Cs2BulletMaterial.Metal:
                return new SurfaceRule(true, 0.09f, 1.3f, 13f, 0.58f, 1.5f);
            case Cs2BulletMaterial.Concrete:
                return new SurfaceRule(true, 0.22f, 1.6f, 10f, 0.60f, 1.2f);
            case Cs2BulletMaterial.Flesh:
                return new SurfaceRule(true, 0.55f, 0.8f, 2f, 0.65f, 0.35f);
            default:
                // Unknown geometry and sky block by default.
                return new SurfaceRule(false, 0f, 0f, 0f, 0f, 0f);
        }
    }

    /// <summary>
    /// Attempts an entry-to-exit traversal and commits energy/damage loss only
    /// after the exit and any intervening blockers have been validated. Caller
    /// still enforces MaxTraceIterations and cumulative range falloff.
    /// </summary>
    public static bool TryPenetrate(RaycastHit entry, Vector3 direction,
        float remainingRangeMeters, int hitMask, WeaponSettings settings,
        ref State state, out ExitResult result)
    {
        result = default(ExitResult);
        Collider collider = entry.collider;
        if (collider == null || !Cs2BulletMaterials.BlocksBullets(collider) ||
            direction.sqrMagnitude < 0.0001f || remainingRangeMeters <= ExitOffsetMeters * 3f ||
            settings.MaxPenetrations <= state.Penetrations || state.RemainingEnergy <= 0f ||
            state.DamageScale < Mathf.Max(0f, settings.MinDamageScale)) return false;

        direction.Normalize();
        Cs2BulletMaterial material = Cs2BulletMaterials.Classify(collider);
        if (material == Cs2BulletMaterial.Flesh && !settings.PenetrateCharacters) return false;
        SurfaceRule rule = GetSurfaceRule(material);
        Cs2BulletMaterialOverride materialOverride =
            collider.GetComponentInParent<Cs2BulletMaterialOverride>();
        if (materialOverride != null && materialOverride.UseCustomPenetrationRule)
            rule = materialOverride.CustomPenetrationRule;
        if (!rule.Penetrable || rule.MaxThicknessMeters <= MinimumThicknessMeters) return false;

        float availableEnergy = state.RemainingEnergy - Mathf.Max(0f, rule.BaseEnergyCost);
        if (availableEnergy <= 0f) return false;
        float maxThickness = Mathf.Min(Mathf.Max(0f, rule.MaxThicknessMeters),
            remainingRangeMeters - ExitOffsetMeters * 2f);
        if (rule.EnergyCostPerMeter > 0f)
            maxThickness = Mathf.Min(maxThickness, availableEnergy / rule.EnergyCostPerMeter);
        if (maxThickness <= MinimumThicknessMeters) return false;

        // Casting backwards from beyond the maximum thickness finds the far
        // face. A ray started inside a collider cannot establish a valid exit.
        Vector3 reverseOrigin = entry.point + direction * (maxThickness + ExitOffsetMeters);
        RaycastHit reverseHit;
        if (!collider.Raycast(new Ray(reverseOrigin, -direction), out reverseHit,
            maxThickness + ExitOffsetMeters * 2f)) return false;
        float thickness = Vector3.Dot(reverseHit.point - entry.point, direction);
        if (thickness < MinimumThicknessMeters || thickness > maxThickness + 0.0005f ||
            Vector3.Dot(entry.normal, direction) > -0.15f ||
            Vector3.Dot(reverseHit.normal, direction) < 0.15f) return false;
        if (HasInterveningBlocker(entry.point, reverseHit.point, direction, collider, hitMask))
            return false;

        float energyCost = Mathf.Max(0f, rule.BaseEnergyCost) +
            Mathf.Max(0f, rule.EnergyCostPerMeter) * thickness;
        float damageRetention = Mathf.Clamp01(rule.DamageRetention -
            Mathf.Max(0f, rule.DamageLossPerMeter) * thickness);
        float nextScale = state.DamageScale * damageRetention;
        if (energyCost > state.RemainingEnergy ||
            nextScale < Mathf.Max(0f, settings.MinDamageScale)) return false;

        state.RemainingEnergy -= energyCost;
        state.DamageScale = nextScale;
        state.Penetrations++;
        result = new ExitResult
        {
            Material = material,
            Collider = collider,
            EntryPoint = entry.point,
            ExitPoint = reverseHit.point,
            ExitNormal = reverseHit.normal,
            NextOrigin = reverseHit.point + direction * ExitOffsetMeters,
            ThicknessMeters = thickness,
            EnergyCost = energyCost,
            DamageRetention = damageRetention
        };
        return true;
    }

    private static bool HasInterveningBlocker(Vector3 entry, Vector3 exit,
        Vector3 direction, Collider traversedCollider, int hitMask)
    {
        float distance = Vector3.Dot(exit - entry, direction);
        if (HasEntryOverlap(entry, direction, traversedCollider, hitMask)) return true;
        float interiorDistance = distance - ExitOffsetMeters * 2f;
        if (interiorDistance <= 0f) return false;
        int count = Physics.RaycastNonAlloc(entry + direction * ExitOffsetMeters,
            direction, InteriorHits, interiorDistance, hitMask, QueryTriggerInteraction.Ignore);
        if (count == InteriorHits.Length) return true; // Too many hits: fail closed.
        for (int i = 0; i < count; i++)
        {
            Collider hitCollider = InteriorHits[i].collider;
            if (hitCollider == null || !Cs2BulletMaterials.BlocksBullets(hitCollider)) continue;
            if (hitCollider == traversedCollider &&
                InteriorHits[i].distance >= interiorDistance - 0.001f)
                continue;
            return true;
        }
        return false;
    }

    private static bool HasEntryOverlap(Vector3 entry, Vector3 direction,
        Collider traversedCollider, int hitMask)
    {
        // The ordinary interior ray starts just beyond entry. A second wall
        // beginning within that offset could contain its origin, causing Unity
        // raycasts to miss it. Query across the entry offset from outside.
        Vector3 nearStart = entry - direction * ExitOffsetMeters * 2f;
        int count = Physics.RaycastNonAlloc(nearStart, direction, EntryHits,
            ExitOffsetMeters * 4f, hitMask, QueryTriggerInteraction.Ignore);
        if (count == EntryHits.Length) return true;
        for (int i = 0; i < count; i++)
        {
            Collider candidate = EntryHits[i].collider;
            if (candidate != traversedCollider && Cs2BulletMaterials.BlocksBullets(candidate))
                return true;
        }

        // Also catch a primitive collider whose near face lies before the
        // short ray and whose volume already contains the interior origin.
        Vector3 sample = entry + direction * ExitOffsetMeters;
        count = Physics.OverlapSphereNonAlloc(sample, 0.002f, EntryOverlaps,
            hitMask, QueryTriggerInteraction.Ignore);
        if (count == EntryOverlaps.Length) return true;
        for (int i = 0; i < count; i++)
        {
            Collider candidate = EntryOverlaps[i];
            if (candidate == traversedCollider ||
                !Cs2BulletMaterials.BlocksBullets(candidate)) continue;
            if ((candidate.ClosestPoint(sample) - sample).sqrMagnitude < 0.000001f)
                return true;
        }
        return false;
    }

    private static Dictionary<string, WeaponSettings> BuildWeaponDefaults()
    {
        // Approximate energy classes; armor penetration remains independent in
        // Cs2WeaponDamage.Profile.ArmorPenetration.
        var defaults = new Dictionary<string, WeaponSettings>(StringComparer.OrdinalIgnoreCase);
        Add(defaults, 7f, 3, "weapon_awp");
        Add(defaults, 5f, 2, "weapon_ssg08", "weapon_g3sg1", "weapon_scar20");
        Add(defaults, 4.5f, 2, "weapon_ak47", "weapon_sg556", "weapon_aug");
        Add(defaults, 3.7f, 2, "weapon_galilar", "weapon_famas", "weapon_m4a1",
            "weapon_m4a1_silencer", "weapon_m249", "weapon_negev");
        Add(defaults, 4f, 2, "weapon_deagle", "weapon_revolver");
        Add(defaults, 2.5f, 1, "weapon_p250", "weapon_tec9", "weapon_fiveseven",
            "weapon_cz75a");
        Add(defaults, 1.8f, 1, "weapon_usp_silencer", "weapon_glock", "weapon_elite",
            "weapon_hkp2000");
        Add(defaults, 2.2f, 1, "weapon_mp7", "weapon_p90", "weapon_ump45",
            "weapon_mp5sd", "weapon_bizon");
        Add(defaults, 1.7f, 1, "weapon_mac10", "weapon_mp9");
        Add(defaults, 1.3f, 1, "weapon_sawedoff", "weapon_mag7", "weapon_nova",
            "weapon_xm1014");
        return defaults;
    }

    private static void Add(Dictionary<string, WeaponSettings> defaults,
        float energy, int maxPenetrations, params string[] weaponIds)
    {
        WeaponSettings settings = MakeWeapon(energy, maxPenetrations);
        for (int i = 0; i < weaponIds.Length; i++) defaults.Add(weaponIds[i], settings);
    }

    private static WeaponSettings MakeWeapon(float energy, int maxPenetrations)
    {
        return new WeaponSettings
        {
            PenetrationEnergy = energy,
            MaxPenetrations = maxPenetrations,
            PenetrateCharacters = false,
            MinDamageScale = 0.08f
        };
    }
}
