using System.Collections.Generic;

/// <summary>Compact, bounded grenade inventory for LAN snapshots and overhead UI.</summary>
public static class Cs2GrenadeLoadout
{
    private const int He = 1 << 0;
    private const int FlashShift = 1;
    private const int Smoke = 1 << 3;
    private const int Decoy = 1 << 4;
    private const int Molotov = 1 << 5;
    private const int Incendiary = 1 << 6;

    public static byte Pack(IReadOnlyList<string> grenades, int flashbangCount = -1)
    {
        if (grenades == null) return 0;
        int bits = 0;
        int flashes = 0;
        for (int i = 0; i < grenades.Count; i++)
        {
            switch (grenades[i])
            {
                case "weapon_hegrenade": bits |= He; break;
                case "weapon_flashbang": flashes++; break;
                case "weapon_smokegrenade": bits |= Smoke; break;
                case "weapon_decoy": bits |= Decoy; break;
                case "weapon_molotov": bits |= Molotov; break;
                case "weapon_incgrenade": bits |= Incendiary; break;
            }
        }
        if (flashbangCount >= 0) flashes = flashbangCount;
        return (byte)(bits | (flashes > 2 ? 2 : flashes) << FlashShift);
    }

    public static bool IsValid(byte bits)
    {
        return (bits & 0x80) == 0 && ((bits >> FlashShift) & 3) != 3;
    }

    public static int Count(byte bits)
    {
        int count = (bits >> FlashShift) & 3;
        if ((bits & He) != 0) count++;
        if ((bits & Smoke) != 0) count++;
        if ((bits & Decoy) != 0) count++;
        if ((bits & Molotov) != 0) count++;
        if ((bits & Incendiary) != 0) count++;
        return count;
    }

    public static string GetId(byte bits, int index)
    {
        if ((bits & He) != 0 && index-- == 0) return "weapon_hegrenade";
        int flashes = (bits >> FlashShift) & 3;
        if (index < flashes) return "weapon_flashbang";
        index -= flashes;
        if ((bits & Smoke) != 0 && index-- == 0) return "weapon_smokegrenade";
        if ((bits & Decoy) != 0 && index-- == 0) return "weapon_decoy";
        if ((bits & Molotov) != 0 && index-- == 0) return "weapon_molotov";
        if ((bits & Incendiary) != 0 && index == 0) return "weapon_incgrenade";
        return null;
    }
}
