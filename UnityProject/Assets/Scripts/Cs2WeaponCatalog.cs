using System.Collections.Generic;

/// <summary>
/// Presentation settings for the weapons offered by the viewer buy menu.
/// ResourceKey matches the directory produced by Export-CS2Viewmodels.ps1.
/// Ammo and timing values drive local firearm handling and animations.
/// </summary>
public static class Cs2WeaponCatalog
{
    public sealed class WeaponInfo
    {
        public readonly string Id;
        public readonly string DisplayName;
        public readonly string IconKey;
        public readonly string ResourceKey;
        public readonly FirstPersonViewmodel.WeaponSlot Slot;
        public readonly int MagazineSize;
        public readonly int ReserveAmmo;
        public readonly float FireInterval;
        public readonly float ReloadSeconds;
        public readonly bool Automatic;
        public readonly bool IsConsumable;

        public WeaponInfo(string id, string displayName, string iconKey, string resourceKey,
            FirstPersonViewmodel.WeaponSlot slot, int magazineSize, int reserveAmmo,
            float fireInterval, float reloadSeconds, bool automatic, bool isConsumable = false)
        {
            Id = id;
            DisplayName = displayName;
            IconKey = iconKey;
            ResourceKey = resourceKey;
            Slot = slot;
            MagazineSize = magazineSize;
            ReserveAmmo = reserveAmmo;
            FireInterval = fireInterval;
            ReloadSeconds = reloadSeconds;
            Automatic = automatic;
            IsConsumable = isConsumable;
        }
    }

    private static readonly Dictionary<string, WeaponInfo> Weapons = Build();

    public static IEnumerable<WeaponInfo> AllWeapons => Weapons.Values;

    public static bool TryGet(string id, out WeaponInfo info)
    {
        return Weapons.TryGetValue(id ?? string.Empty, out info);
    }

    public static bool IsShellFed(string id)
    {
        return id == "weapon_sawedoff" || id == "weapon_nova" ||
            id == "weapon_xm1014";
    }

    private static Dictionary<string, WeaponInfo> Build()
    {
        var weapons = new Dictionary<string, WeaponInfo>();
        Add(weapons, "weapon_ak47", "AK-47", "ak47", "ak47", FirstPersonViewmodel.WeaponSlot.Primary, 30, 90, .10f, 2.4f, true);
        Add(weapons, "weapon_galilar", "Galil AR", "galilar", "galilar", FirstPersonViewmodel.WeaponSlot.Primary, 35, 105, .10f, 2.4f, true);
        Add(weapons, "weapon_sg556", "SG 553", "sg556", "sg556", FirstPersonViewmodel.WeaponSlot.Primary, 30, 90, .10f, 2.5f, true);
        Add(weapons, "weapon_ssg08", "SSG 08", "ssg08", "ssg08", FirstPersonViewmodel.WeaponSlot.Primary, 10, 90, 1.2f, 3f, false);
        Add(weapons, "weapon_awp", "AWP", "awp", "awp", FirstPersonViewmodel.WeaponSlot.Primary, 5, 30, 1.4f, 3.6f, false);
        Add(weapons, "weapon_famas", "FAMAS", "famas", "famas", FirstPersonViewmodel.WeaponSlot.Primary, 25, 100, .09f, 2.5f, true);
        Add(weapons, "weapon_aug", "AUG", "aug", "aug", FirstPersonViewmodel.WeaponSlot.Primary, 30, 90, .10f, 3.3f, true);
        Add(weapons, "weapon_m4a1", "M4A4", "m4a1", "m4a1", FirstPersonViewmodel.WeaponSlot.Primary, 30, 90, .09f, 2.5f, true);
        Add(weapons, "weapon_m4a1_silencer", "M4A1-S", "m4a1_silencer", "m4a1_silencer", FirstPersonViewmodel.WeaponSlot.Primary, 20, 80, .10f, 2.5f, true);
        Add(weapons, "weapon_g3sg1", "G3SG1", "g3sg1", "g3sg1", FirstPersonViewmodel.WeaponSlot.Primary, 20, 40, .25f, 4.7f, true);
        Add(weapons, "weapon_scar20", "SCAR-20", "scar20", "scar20", FirstPersonViewmodel.WeaponSlot.Primary, 20, 40, .25f, 3.1f, true);
        Add(weapons, "weapon_m249", "M249", "m249", "m249", FirstPersonViewmodel.WeaponSlot.Primary, 100, 200, .08f, 5.7f, true);
        Add(weapons, "weapon_negev", "Negev", "negev", "negev", FirstPersonViewmodel.WeaponSlot.Primary, 150, 300, .075f, 5.7f, true);

        Add(weapons, "weapon_mac10", "MAC-10", "mac10", "mac10", FirstPersonViewmodel.WeaponSlot.Primary, 30, 90, .075f, 2.5f, true);
        Add(weapons, "weapon_mp7", "MP7", "mp7", "mp7", FirstPersonViewmodel.WeaponSlot.Primary, 30, 120, .08f, 2.5f, true);
        Add(weapons, "weapon_ump45", "UMP-45", "ump45", "ump45", FirstPersonViewmodel.WeaponSlot.Primary, 25, 100, .09f, 2.6f, true);
        Add(weapons, "weapon_p90", "P90", "p90", "p90", FirstPersonViewmodel.WeaponSlot.Primary, 50, 100, .07f, 3f, true);
        Add(weapons, "weapon_mp9", "MP9", "mp9", "mp9", FirstPersonViewmodel.WeaponSlot.Primary, 30, 120, .075f, 2.4f, true);
        Add(weapons, "weapon_mp5sd", "MP5-SD", "mp5sd", "mp5sd", FirstPersonViewmodel.WeaponSlot.Primary, 30, 90, .08f, 3f, true);
        Add(weapons, "weapon_bizon", "PP-Bizon", "bizon", "bizon", FirstPersonViewmodel.WeaponSlot.Primary, 64, 128, .08f, 2.4f, true);
        Add(weapons, "weapon_sawedoff", "Sawed-Off", "sawedoff", "sawedoff", FirstPersonViewmodel.WeaponSlot.Primary, 7, 32, .8f, 3.5f, false);
        Add(weapons, "weapon_mag7", "MAG-7", "mag7", "mag7", FirstPersonViewmodel.WeaponSlot.Primary, 5, 30, .8f, 3.2f, false);
        Add(weapons, "weapon_nova", "Nova", "nova", "nova", FirstPersonViewmodel.WeaponSlot.Primary, 8, 32, .88f, 3.8f, false);
        Add(weapons, "weapon_xm1014", "XM1014", "xm1014", "xm1014", FirstPersonViewmodel.WeaponSlot.Primary, 7, 32, .35f, 4f, true);

        Add(weapons, "weapon_glock", "Glock-18", "glock", "glock18", FirstPersonViewmodel.WeaponSlot.Secondary, 20, 120, .16f, 1.8f, false);
        Add(weapons, "weapon_usp_silencer", "USP-S", "usp_silencer", "usp_silencer", FirstPersonViewmodel.WeaponSlot.Secondary, 12, 24, .17f, 2.2f, false);
        Add(weapons, "weapon_elite", "Dual Berettas", "elite", "elite", FirstPersonViewmodel.WeaponSlot.Secondary, 30, 120, .13f, 2.6f, false);
        Add(weapons, "weapon_p250", "P250", "p250", "p250", FirstPersonViewmodel.WeaponSlot.Secondary, 13, 26, .16f, 2.2f, false);
        Add(weapons, "weapon_tec9", "Tec-9", "tec9", "tec9", FirstPersonViewmodel.WeaponSlot.Secondary, 18, 90, .12f, 2.4f, false);
        Add(weapons, "weapon_fiveseven", "Five-SeveN", "fiveseven", "fiveseven", FirstPersonViewmodel.WeaponSlot.Secondary, 20, 100, .14f, 2.2f, false);
        Add(weapons, "weapon_deagle", "Desert Eagle", "deagle", "deagle", FirstPersonViewmodel.WeaponSlot.Secondary, 7, 35, .23f, 2.2f, false);
        Add(weapons, "weapon_cz75a", "CZ75-Auto", "cz75a", "cz75a", FirstPersonViewmodel.WeaponSlot.Secondary, 12, 24, .10f, 2.7f, true);
        Add(weapons, "weapon_hkp2000", "P2000", "hkp2000", "hkp2000", FirstPersonViewmodel.WeaponSlot.Secondary, 13, 52, .17f, 2.3f, false);
        Add(weapons, "weapon_revolver", "R8 Revolver", "revolver", "revolver", FirstPersonViewmodel.WeaponSlot.Secondary, 8, 16, .50f, 2.3f, false);

        Add(weapons, "weapon_knife", "Knife", "knife", "knife", FirstPersonViewmodel.WeaponSlot.Melee, 0, 0, .45f, 0f, false);
        Add(weapons, "weapon_taser", "Zeus x27", "taser", "taser", FirstPersonViewmodel.WeaponSlot.Equipment, 1, 0, .45f, 0f, false, true);

        Add(weapons, "weapon_flashbang", "Flashbang", "flashbang", "flashbang", FirstPersonViewmodel.WeaponSlot.Grenade, 1, 0, .8f, 0f, false, true);
        Add(weapons, "weapon_smokegrenade", "Smoke Grenade", "smokegrenade", "smokegrenade", FirstPersonViewmodel.WeaponSlot.Grenade, 1, 0, .8f, 0f, false, true);
        Add(weapons, "weapon_hegrenade", "HE Grenade", "hegrenade", "hegrenade", FirstPersonViewmodel.WeaponSlot.Grenade, 1, 0, .8f, 0f, false, true);
        Add(weapons, "weapon_molotov", "Molotov", "molotov", "molotov", FirstPersonViewmodel.WeaponSlot.Grenade, 1, 0, .8f, 0f, false, true);
        Add(weapons, "weapon_incgrenade", "Incendiary Grenade", "incgrenade", "incgrenade", FirstPersonViewmodel.WeaponSlot.Grenade, 1, 0, .8f, 0f, false, true);
        Add(weapons, "weapon_decoy", "Decoy Grenade", "decoy", "decoy", FirstPersonViewmodel.WeaponSlot.Grenade, 1, 0, .8f, 0f, false, true);
        return weapons;
    }

    private static void Add(Dictionary<string, WeaponInfo> weapons, string id, string displayName,
        string iconKey, string resourceKey, FirstPersonViewmodel.WeaponSlot slot,
        int magazineSize, int reserveAmmo, float fireInterval, float reloadSeconds,
        bool automatic, bool isConsumable = false)
    {
        weapons.Add(id, new WeaponInfo(id, displayName, iconKey, resourceKey, slot,
            magazineSize, reserveAmmo, fireInterval, reloadSeconds, automatic, isConsumable));
    }
}
