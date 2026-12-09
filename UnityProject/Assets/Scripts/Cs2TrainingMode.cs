using UnityEngine;

/// <summary>Training weapon shortcuts. Target health is shown on the targets.</summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(FirstPersonViewer))]
public sealed class Cs2TrainingMode : MonoBehaviour
{
    private static readonly string[] PracticeWeapons =
    {
        "weapon_ak47", "weapon_m4a1", "weapon_awp",
        "weapon_mp9", "weapon_nova", "weapon_galilar"
    };

    private int weaponIndex;

    private void Update()
    {
        if (Input.GetKeyDown(KeyCode.F7)) NextWeapon();
    }

    private void NextWeapon()
    {
        Cs2WeaponInventory inventory = GetComponent<Cs2WeaponInventory>();
        if (inventory == null) return;
        for (int attempt = 0; attempt < PracticeWeapons.Length; attempt++)
        {
            weaponIndex = (weaponIndex + 1) % PracticeWeapons.Length;
            if (inventory.TryEquipTrainingWeapon(PracticeWeapons[weaponIndex])) return;
        }
    }
}
