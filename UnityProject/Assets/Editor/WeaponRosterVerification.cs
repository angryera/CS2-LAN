using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>Checks that the complete standard CS2 firearm roster is playable.</summary>
public static class WeaponRosterVerification
{
    private static readonly string[] Firearms =
    {
        "weapon_glock", "weapon_hkp2000", "weapon_usp_silencer", "weapon_elite",
        "weapon_p250", "weapon_cz75a", "weapon_fiveseven", "weapon_tec9",
        "weapon_revolver", "weapon_deagle",
        "weapon_mac10", "weapon_ump45", "weapon_mp9", "weapon_bizon",
        "weapon_mp5sd", "weapon_mp7", "weapon_p90",
        "weapon_galilar", "weapon_famas", "weapon_ak47", "weapon_m4a1_silencer",
        "weapon_m4a1", "weapon_sg556", "weapon_aug",
        "weapon_ssg08", "weapon_awp", "weapon_g3sg1", "weapon_scar20",
        "weapon_nova", "weapon_sawedoff", "weapon_mag7", "weapon_xm1014",
        "weapon_negev", "weapon_m249"
    };

    [MenuItem("Tools/CS2 Viewer/Verify Complete Weapon Roster")]
    public static void Verify()
    {
        try
        {
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            var expected = new HashSet<string>(Firearms, StringComparer.Ordinal);
            var actual = new HashSet<string>(StringComparer.Ordinal);
            foreach (Cs2WeaponCatalog.WeaponInfo weapon in Cs2WeaponCatalog.AllWeapons)
            {
                if (weapon.Slot == FirstPersonViewmodel.WeaponSlot.Primary ||
                    weapon.Slot == FirstPersonViewmodel.WeaponSlot.Secondary)
                    Require(actual.Add(weapon.Id), "Duplicate firearm: " + weapon.Id);
            }
            Require(actual.SetEquals(expected), "Weapon catalog does not match the 34 CS2 firearms. " +
                "Missing: " + string.Join(", ", Missing(expected, actual)) + "; extra: " +
                string.Join(", ", Missing(actual, expected)));

            TextAsset availability = Resources.Load<TextAsset>("Viewmodels/available");
            Require(availability != null, "Missing viewmodel availability manifest.");
            var availableKeys = new HashSet<string>(
                availability.text.Split(new[] { '\r', '\n' },
                    StringSplitOptions.RemoveEmptyEntries),
                StringComparer.OrdinalIgnoreCase);

            foreach (string id in Firearms)
            {
                Cs2WeaponCatalog.WeaponInfo weapon;
                Require(Cs2WeaponCatalog.TryGet(id, out weapon), "Missing catalog entry: " + id);
                Require(availableKeys.Contains(weapon.ResourceKey),
                    "Unavailable viewmodel: " + id);
                string modelPath = "Viewmodels/" + weapon.ResourceKey;
                Require(Resources.Load<GameObject>(modelPath + "/animated/animated") != null,
                    "Missing animated viewmodel: " + id);
                Require(Resources.Load<GameObject>(modelPath + "/arms/arms") != null &&
                    Resources.Load<GameObject>(modelPath + "/weapon/weapon") != null,
                    "Missing posed viewmodel: " + id);
                Require(Resources.Load<GameObject>("Viewmodels/ct/" + weapon.ResourceKey +
                    "/animated/animated") != null, "Missing CT viewmodel: " + id);
                Require(Resources.Load<Texture2D>("Hud/Icons/" + weapon.IconKey) != null,
                    "Missing HUD icon: " + id);
                Require(Resources.Load<AudioClip>("Sounds/Shots/" + id) != null,
                    "Missing firing sound: " + id);
                Cs2RecoilWeapon recoil;
                Require(Cs2WeaponRecoilTable.TryGet(id, out recoil), "Missing recoil: " + id);
                Require(Cs2BulletPenetration.GetWeaponSettings(id).PenetrationEnergy > 0f,
                    "Missing penetration profile: " + id);
            }

            Debug.Log("CS2 Viewer: all 34 CS2 firearms have catalog entries, T and CT " +
                "viewmodels, HUD icons, shot audio, recoil, and penetration profiles.");
            if (Application.isBatchMode) EditorApplication.Exit(0);
        }
        catch (Exception error)
        {
            Debug.LogException(error);
            if (Application.isBatchMode) EditorApplication.Exit(1);
            else throw;
        }
    }

    private static List<string> Missing(HashSet<string> source, HashSet<string> other)
    {
        var result = new List<string>();
        foreach (string id in source)
            if (!other.Contains(id)) result.Add(id);
        result.Sort(StringComparer.Ordinal);
        return result;
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
