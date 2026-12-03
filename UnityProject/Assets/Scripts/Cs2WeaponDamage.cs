using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Approximate CS2 hitscan numbers for the local combat loop. They are close
/// enough for armor, headshots, and kill rewards; they are not the game's
/// weapon scripts.
/// </summary>
public static class Cs2WeaponDamage
{
    public struct Profile
    {
        public int Damage;
        public float ArmorPenetration;
        public float HeadshotMultiplier;
        public float RangeMeters;
        public float RangeModifier;
        public int Pellets;
        public float SpreadDegrees;
        public int KillReward;

        public int DamageAt(float distanceMeters)
        {
            if (Damage <= 0 || distanceMeters > RangeMeters) return 0;
            float units = distanceMeters / FirstPersonViewer.MetersPerSourceUnit;
            float scaled = Damage * Mathf.Pow(Mathf.Clamp(RangeModifier, 0.01f, 1f), units / 500f);
            return Mathf.Max(1, Mathf.RoundToInt(scaled));
        }
    }

    private static readonly Vector2[] PelletOffsets =
    {
        new Vector2(0f, 0f),
        new Vector2(1f, 0f), new Vector2(-1f, 0f),
        new Vector2(0f, 1f), new Vector2(0f, -1f),
        new Vector2(0.7f, 0.7f), new Vector2(-0.7f, 0.7f),
        new Vector2(0.7f, -0.7f), new Vector2(-0.7f, -0.7f)
    };

    private static readonly Dictionary<string, Profile> Profiles = Build();

    public static Profile Get(string weaponId, bool secondary)
    {
        if (secondary && string.Equals(weaponId, "weapon_knife", StringComparison.OrdinalIgnoreCase))
            return Knife(65, 1.7f);
        Profile profile;
        if (weaponId != null && Profiles.TryGetValue(weaponId, out profile)) return profile;
        return new Profile
        {
            Damage = 30,
            ArmorPenetration = 0.5f,
            HeadshotMultiplier = 4f,
            RangeMeters = 60f,
            RangeModifier = 0.9f,
            Pellets = 1,
            KillReward = 300
        };
    }

    public static int KillRewardFor(string weaponId)
    {
        if (string.Equals(weaponId, "weapon_hegrenade", StringComparison.OrdinalIgnoreCase))
            return 300;
        return Get(weaponId, false).KillReward;
    }

    public static Vector3 PelletDirection(Vector3 forward, Vector3 up, Profile profile, int index)
    {
        if (profile.Pellets <= 1 || profile.SpreadDegrees <= 0.01f || forward.sqrMagnitude < 0.0001f)
            return forward.sqrMagnitude < 0.0001f ? Vector3.forward : forward.normalized;
        Vector2 offset = PelletOffsets[index % PelletOffsets.Length];
        Vector3 axis = Vector3.Cross(up, forward);
        if (axis.sqrMagnitude < 0.0001f) axis = Vector3.Cross(Vector3.up, forward);
        if (axis.sqrMagnitude < 0.0001f) axis = Vector3.Cross(Vector3.right, forward);
        axis.Normalize();
        Quaternion spread = Quaternion.AngleAxis(offset.x * profile.SpreadDegrees, up) *
            Quaternion.AngleAxis(-offset.y * profile.SpreadDegrees, axis);
        return (spread * forward).normalized;
    }

    private static Profile Knife(int damage, float rangeMeters)
    {
        return new Profile
        {
            Damage = damage,
            ArmorPenetration = 0.85f,
            HeadshotMultiplier = 1f,
            RangeMeters = rangeMeters,
            RangeModifier = 1f,
            Pellets = 1,
            KillReward = 1500
        };
    }

    private static Dictionary<string, Profile> Build()
    {
        Dictionary<string, Profile> weapons =
            new Dictionary<string, Profile>(StringComparer.OrdinalIgnoreCase);
        Add(weapons, "weapon_ak47", 36, 0.775f, 4f, 250f, 0.98f, 1, 0f, 300);
        Add(weapons, "weapon_galilar", 30, 0.70f, 4f, 250f, 0.98f, 1, 0f, 300);
        Add(weapons, "weapon_sg556", 30, 1f, 4f, 250f, 0.98f, 1, 0f, 300);
        Add(weapons, "weapon_ssg08", 88, 0.85f, 4f, 250f, 0.98f, 1, 0f, 300);
        Add(weapons, "weapon_awp", 115, 0.975f, 4f, 250f, 0.99f, 1, 0f, 100);
        Add(weapons, "weapon_famas", 30, 0.70f, 4f, 250f, 0.96f, 1, 0f, 300);
        Add(weapons, "weapon_aug", 28, 0.90f, 4f, 250f, 0.98f, 1, 0f, 300);
        Add(weapons, "weapon_m4a1", 33, 0.70f, 4f, 250f, 0.97f, 1, 0f, 300);
        Add(weapons, "weapon_m4a1_silencer", 38, 0.70f, 4f, 250f, 0.99f, 1, 0f, 300);
        Add(weapons, "weapon_g3sg1", 80, 0.825f, 4f, 250f, 0.98f, 1, 0f, 300);
        Add(weapons, "weapon_scar20", 80, 0.825f, 4f, 250f, 0.98f, 1, 0f, 300);
        Add(weapons, "weapon_m249", 32, 0.80f, 4f, 250f, 0.97f, 1, 0f, 300);
        Add(weapons, "weapon_negev", 35, 0.71f, 4f, 250f, 0.97f, 1, 0f, 300);
        Add(weapons, "weapon_mac10", 29, 0.575f, 4f, 100f, 0.8f, 1, 0f, 600);
        Add(weapons, "weapon_mp7", 29, 0.625f, 4f, 100f, 0.85f, 1, 0f, 600);
        Add(weapons, "weapon_ump45", 35, 0.65f, 4f, 100f, 0.75f, 1, 0f, 600);
        Add(weapons, "weapon_p90", 26, 0.69f, 4f, 100f, 0.86f, 1, 0f, 600);
        Add(weapons, "weapon_mp9", 26, 0.60f, 4f, 100f, 0.87f, 1, 0f, 600);
        Add(weapons, "weapon_mp5sd", 28, 0.625f, 4f, 100f, 0.87f, 1, 0f, 600);
        Add(weapons, "weapon_bizon", 27, 0.63f, 4f, 100f, 0.8f, 1, 0f, 600);
        // Buckshot values come from CS2 weapons.vdata. Range is stored there
        // in Source units; this combat loop traces in metres.
        Add(weapons, "weapon_sawedoff", 32, 0.75f, 4f, 1400f * FirstPersonViewer.MetersPerSourceUnit, 0.45f, 8, 12f, 900);
        Add(weapons, "weapon_mag7", 30, 0.75f, 4f, 1400f * FirstPersonViewer.MetersPerSourceUnit, 0.45f, 8, 5f, 900);
        Add(weapons, "weapon_nova", 26, 0.50f, 4f, 3000f * FirstPersonViewer.MetersPerSourceUnit, 0.70f, 9, 9f, 900);
        Add(weapons, "weapon_xm1014", 20, 0.80f, 4f, 3000f * FirstPersonViewer.MetersPerSourceUnit, 0.70f, 6, 7f, 600);
        Add(weapons, "weapon_glock", 30, 0.47f, 3f, 80f, 0.85f, 1, 0f, 300);
        Add(weapons, "weapon_usp_silencer", 35, 0.505f, 4f, 80f, 0.91f, 1, 0f, 300);
        Add(weapons, "weapon_elite", 38, 0.575f, 4f, 80f, 0.75f, 1, 0f, 300);
        Add(weapons, "weapon_p250", 38, 0.64f, 4f, 80f, 0.90f, 1, 0f, 300);
        Add(weapons, "weapon_tec9", 33, 0.90f, 4f, 80f, 0.79f, 1, 0f, 300);
        Add(weapons, "weapon_fiveseven", 32, 0.911f, 4f, 80f, 0.885f, 1, 0f, 300);
        Add(weapons, "weapon_deagle", 53, 0.932f, 4f, 100f, 0.81f, 1, 0f, 300);
        Add(weapons, "weapon_cz75a", 31, 0.7765f, 4f, 80f, 0.85f, 1, 0f, 300);
        Add(weapons, "weapon_hkp2000", 35, 0.505f, 4f, 80f, 0.91f, 1, 0f, 300);
        Add(weapons, "weapon_revolver", 86, 0.932f, 4f, 100f, 0.94f, 1, 0f, 300);
        weapons.Add("weapon_knife", Knife(40, 1.35f));
        Add(weapons, "weapon_taser", 200, 1f, 1f, 2.4f, 1f, 1, 0f, 0);
        return weapons;
    }

    private static void Add(Dictionary<string, Profile> weapons, string id, int damage,
        float penetration, float headshot, float rangeMeters, float rangeModifier,
        int pellets, float spreadDegrees, int killReward)
    {
        weapons.Add(id, new Profile
        {
            Damage = damage,
            ArmorPenetration = penetration,
            HeadshotMultiplier = headshot,
            RangeMeters = rangeMeters,
            RangeModifier = rangeModifier,
            Pellets = pellets,
            SpreadDegrees = spreadDegrees,
            KillReward = killReward
        });
    }
}
