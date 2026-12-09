using System;
using UnityEngine;

/// <summary>
/// Team spawn candidates. Official map origins use MapSceneBuilder's source
/// transform; authored maps provide points directly in Unity metres.
/// </summary>
public static class Cs2BotSpawns
{
    private const float FeetLift = 0.08f;
    private const float NavigationSampleRadius = 0.8f;
    private const float MaximumVerticalCorrection = 0.9f;
    private const float FloorProbeHeight = 0.75f;
    private const float FloorProbeDistance = 2.75f;
    private const float MinimumFloorNormalY = 0.7f;

    // Source: maps/<map>/entities/default_ents.vents_c in Valve's map VPKs.
    // Local extraction: Logs/overlay-worlds/maps/<map>/entities/default_ents.vents.
    // Only enabled [PR#]spawnpoints.standard entities are included; disabled
    // spawnpoints.2v2 entities on Inferno and Nuke are deliberately omitted.
    private static readonly Vector3[] Dust2T = ConvertSource(new float[]
    {
        -822.365173f, -795.64209f, 150.709f,
        -857.506531f, -738.361328f, 150.709f,
        -760.662964f, -836.174011f, 150.709f,
        -696.844604f, -806.623718f, 150.709f,
        -657.271362f, -755.879639f, 150.709f,
        -1141.0f, -808.0f, 150.709f,
        -1181.0f, -754.0f, 150.709f,
        -1076.0f, -843.0f, 150.709f,
        -1015.0f, -808.0f, 150.709f,
        -980.0f, -754.0f, 150.709f,
        -493.0f, -808.0f, 134.709f,
        -533.0f, -754.0f, 134.709f,
        -428.0f, -843.0f, 134.709f,
        -367.0f, -808.0f, 134.709f,
        -332.0f, -754.0f, 134.709f,
    });

    private static readonly Vector3[] Dust2CT = ConvertSource(new float[]
    {
        382.134918f, 2102.437012f, -109.0f,
        454.834656f, 2099.009033f, -109.0f,
        322.361481f, 2165.008057f, -109.0f,
        347.861938f, 2250.738525f, -109.0f,
        421.494202f, 2288.092285f, -109.0f,
        222.911575f, 2286.301025f, -109.0f,
        153.576233f, 2308.428223f, -109.0f,
        264.453705f, 2210.391602f, -109.0f,
        217.633453f, 2134.182129f, -109.0f,
        136.842346f, 2117.158936f, -109.0f,
        182.249908f, 2439.011719f, -110.0f,
        160.122742f, 2369.67627f, -110.0f,
        258.159393f, 2480.553711f, -110.0f,
        334.368744f, 2433.733643f, -110.0f,
        351.39212f, 2352.942383f, -110.0f,
    });

    private static readonly Vector3[] InfernoT = ConvertSource(new float[]
    {
        -1586.52002f, 440.790009f, -46.0f,
        -1520.060059f, 430.890991f, -46.0f,
        -1657.22998f, 419.576996f, -46.0f,
        -1675.619995f, 351.695007f, -46.0f,
        -1662.180054f, 288.761993f, -46.0f,
        -1531.0f, 544.0f, -46.0f,
        -1491.0f, 490.0f, -46.0f,
        -1596.0f, 579.0f, -46.0f,
        -1657.0f, 544.0f, -46.0f,
        -1668.0f, 489.0f, -46.0f,
        -1533.0f, 745.0f, -24.0f,
        -1518.0f, 624.0f, -24.0f,
        -1603.0f, 768.0f, -24.0f,
        -1650.0f, 718.0f, -24.0f,
        -1649.0f, 641.0f, -24.0f,
        -1579.0f, 673.0f, -40.0f,
    });

    private static readonly Vector3[] InfernoCT = ConvertSource(new float[]
    {
        2483.560059f, 2299.900146f, 140.843002f,
        2436.0f, 2355.0f, 140.843002f,
        2479.320068f, 2213.470215f, 140.843002f,
        2374.469971f, 2171.850098f, 140.843002f,
        2296.679932f, 2199.540039f, 140.843002f,
        2493.0f, 2090.0f, 140.843002f,
        2456.830078f, 2153.159912f, 140.843002f,
        2472.349854f, 2005.969971f, 140.843002f,
        2353.0f, 1977.0f, 140.843002f,
        2292.060059f, 2027.689941f, 140.843002f,
        2438.0f, 1900.0f, 140.843002f,
        2420.98999f, 1965.77002f, 140.843002f,
        2417.0f, 1824.0f, 140.843002f,
        2342.830078f, 1792.109985f, 140.843002f,
        2270.0f, 1831.0f, 140.843002f,
        2397.0f, 2079.0f, 155.0f,
    });

    private static readonly Vector3[] NukeT = ConvertSource(new float[]
    {
        -1808.0f, -1025.0f, -400.634003f,
        -2001.01001f, -973.109985f, -400.634003f,
        -1947.01001f, -965.109985f, -400.634003f,
        -2036.01001f, -1038.109985f, -400.634003f,
        -2001.01001f, -1099.109985f, -400.634003f,
        -1947.01001f, -1102.109985f, -400.634003f,
        -2134.0f, -968.0f, -400.634003f,
        -2072.0f, -960.0f, -400.634003f,
        -2097.0f, -1033.0f, -400.634003f,
        -2134.0f, -1094.0f, -400.634003f,
        -2072.0f, -1097.0f, -400.634003f,
        -1878.0f, -980.0f, -400.634003f,
        -1832.0f, -1160.0f, -400.634003f,
        -1929.0f, -1025.0f, -400.634003f,
        -1874.0f, -1076.0f, -400.634003f,
        -1808.0f, -1089.0f, -400.634003f,
    });

    private static readonly Vector3[] NukeCT = ConvertSource(new float[]
    {
        2323.0f, -411.0f, -335.0f,
        2504.0f, -344.0f, -335.0f,
        2430.850098f, -370.582001f, -335.0f,
        2552.0f, -424.0f, -335.0f,
        2512.0f, -504.0f, -335.0f,
        2440.0f, -496.0f, -335.0f,
        2351.0f, -352.0f, -335.0f,
        2280.0f, -336.0f, -335.0f,
        2399.0f, -440.0f, -335.0f,
        2343.0f, -488.0f, -335.0f,
        2280.0f, -496.0f, -335.0f,
        2656.0f, -360.0f, -335.0f,
        2585.0f, -344.0f, -335.0f,
        2704.0f, -416.0f, -335.0f,
        2664.0f, -496.0f, -335.0f,
        2584.0f, -504.0f, -335.0f,
    });

    // Authored fy_2000 feet positions. Slot 0 is the central team anchor;
    // the other slots alternate between two staggered rear-floor rows.
    // Keep these inside the clear floor between the long block and rear shelf.
    private static readonly Vector3[] Fy2000T =
    {
        new Vector3(0f, FeetLift, 16.5f),
        new Vector3(-2.8f, FeetLift, 15f),
        new Vector3(2.8f, FeetLift, 15f),
        new Vector3(-5.5f, FeetLift, 17f),
        new Vector3(5.5f, FeetLift, 17f),
        new Vector3(-8.2f, FeetLift, 15f),
        new Vector3(8.2f, FeetLift, 15f),
        new Vector3(-10.9f, FeetLift, 17f),
        new Vector3(10.9f, FeetLift, 17f),
        new Vector3(-13.2f, FeetLift, 15f),
        new Vector3(13.2f, FeetLift, 15f),
        new Vector3(0f, FeetLift, 13.8f)
    };

    private static readonly Vector3[] Fy2000CT =
    {
        new Vector3(0f, FeetLift, -16.5f),
        new Vector3(-2.8f, FeetLift, -15f),
        new Vector3(2.8f, FeetLift, -15f),
        new Vector3(-5.5f, FeetLift, -17f),
        new Vector3(5.5f, FeetLift, -17f),
        new Vector3(-8.2f, FeetLift, -15f),
        new Vector3(8.2f, FeetLift, -15f),
        new Vector3(-10.9f, FeetLift, -17f),
        new Vector3(10.9f, FeetLift, -17f),
        new Vector3(-13.2f, FeetLift, -15f),
        new Vector3(13.2f, FeetLift, -15f),
        new Vector3(0f, FeetLift, -13.8f)
    };

    /// <summary>Returns a caller-owned copy of team feet-position estimates.</summary>
    public static Vector3[] GetCandidates(string sceneName, Cs2MatchTeam team)
    {
        Vector3[] source = Candidates(sceneName, team);
        if (source.Length == 0) return Array.Empty<Vector3>();
        Vector3[] copy = new Vector3[source.Length];
        Array.Copy(source, copy, source.Length);
        return copy;
    }

    /// <summary>
    /// Approximate the team buy area from its authored spawn cluster. The
    /// Source func_buyzone brush models are not present in the Unity scenes.
    /// Keep the vertical bound so an upper floor cannot buy above a spawn.
    /// </summary>
    public static bool IsInBuyZone(string sceneName, Cs2MatchTeam team,
        Vector3 feetPosition)
    {
        if (float.IsNaN(feetPosition.x) || float.IsNaN(feetPosition.y) ||
            float.IsNaN(feetPosition.z) || float.IsInfinity(feetPosition.x) ||
            float.IsInfinity(feetPosition.y) || float.IsInfinity(feetPosition.z))
            return false;
        const float radius = 7f;
        const float maximumHeightDifference = 2.5f;
        Vector3[] candidates = Candidates(sceneName, team);
        for (int i = 0; i < candidates.Length; i++)
        {
            Vector3 candidate = candidates[i];
            if (Mathf.Abs(feetPosition.y - candidate.y) > maximumHeightDifference)
                continue;
            float dx = feetPosition.x - candidate.x;
            float dz = feetPosition.z - candidate.z;
            if (dx * dx + dz * dz <= radius * radius) return true;
        }
        return false;
    }

    /// <summary>
    /// Finds a clear spawn near a team candidate. The selected slot is tried
    /// first, then the remaining locations in defined order.
    /// </summary>
    public static bool TryFindSpawn(string sceneName, Cs2MatchTeam team, int slot,
        Cs2BotNavigation navigation, out Vector3 position)
    {
        position = default;
        Vector3[] candidates = Candidates(sceneName, team);
        if (candidates.Length == 0) return false;

        int first = slot % candidates.Length;
        if (first < 0) first += candidates.Length;
        Transform collisionRoot = null;
        GameObject collisionObject = GameObject.Find("Map Collision (" + sceneName + ")");
        if (collisionObject != null) collisionRoot = collisionObject.transform;

        for (int attempt = 0; attempt < candidates.Length; attempt++)
        {
            Vector3 estimate = candidates[(first + attempt) % candidates.Length];
            if (navigation != null &&
                navigation.TrySample(estimate, NavigationSampleRadius, out Vector3 floor) &&
                Mathf.Abs(floor.y - (estimate.y - FeetLift)) <= MaximumVerticalCorrection)
            {
                Vector3 spawn = floor + Vector3.up * FeetLift;
                if (HasBodyClearance(spawn))
                {
                    position = spawn;
                    return true;
                }
            }

            if (collisionRoot != null && TryFindCollisionFloor(estimate, collisionRoot, out Vector3 fallback))
            {
                // A visible mesh floor alone is not sufficient for a moving bot.
                // When navigation is supplied, return its sampled floor point.
                if (navigation != null)
                {
                    if (!navigation.TrySample(fallback, 0.45f, out Vector3 navigableFloor) ||
                        Mathf.Abs(navigableFloor.y - (fallback.y - FeetLift)) > 0.25f)
                        continue;
                    fallback = navigableFloor + Vector3.up * FeetLift;
                    if (!HasBodyClearance(fallback)) continue;
                }
                position = fallback;
                return true;
            }
        }

        return false;
    }

    private static Vector3[] Candidates(string sceneName, Cs2MatchTeam team)
    {
        if (team == Cs2MatchTeam.Neutral || string.IsNullOrEmpty(sceneName))
            return Array.Empty<Vector3>();
        if (string.Equals(sceneName, "de_dust2", StringComparison.OrdinalIgnoreCase))
            return team == Cs2MatchTeam.Terrorists ? Dust2T : Dust2CT;
        if (string.Equals(sceneName, "de_inferno", StringComparison.OrdinalIgnoreCase))
            return team == Cs2MatchTeam.Terrorists ? InfernoT : InfernoCT;
        if (string.Equals(sceneName, "de_nuke", StringComparison.OrdinalIgnoreCase))
            return team == Cs2MatchTeam.Terrorists ? NukeT : NukeCT;
        if (string.Equals(sceneName, "fy_2000", StringComparison.OrdinalIgnoreCase))
            return team == Cs2MatchTeam.Terrorists ? Fy2000T : Fy2000CT;
        return Array.Empty<Vector3>();
    }

    private static Vector3[] ConvertSource(float[] xyz)
    {
        Vector3[] points = new Vector3[xyz.Length / 3];
        for (int i = 0; i < points.Length; i++)
        {
            float x = xyz[i * 3];
            float y = xyz[i * 3 + 1];
            float z = xyz[i * 3 + 2];
            // Source -> glTF (y,z,x), then glTFast flips X into Unity.
            points[i] = new Vector3(-y, z, x) * FirstPersonViewer.MetersPerSourceUnit +
                        Vector3.up * FeetLift;
        }
        return points;
    }

    private static bool TryFindCollisionFloor(Vector3 estimate, Transform collisionRoot,
        out Vector3 position)
    {
        position = default;
        float bestScore = float.PositiveInfinity;
        float[] offsets = { 0f, -0.4f, 0.4f };
        foreach (float xOffset in offsets)
        {
            foreach (float zOffset in offsets)
            {
                Vector3 rayOrigin = estimate + new Vector3(xOffset, FloorProbeHeight, zOffset);
                RaycastHit[] hits = Physics.RaycastAll(rayOrigin, Vector3.down,
                    FloorProbeDistance, ~0, QueryTriggerInteraction.Ignore);
                foreach (RaycastHit hit in hits)
                {
                    if (!hit.collider.transform.IsChildOf(collisionRoot) ||
                        hit.normal.y < MinimumFloorNormalY ||
                        Mathf.Abs(hit.point.y - (estimate.y - FeetLift)) > MaximumVerticalCorrection)
                        continue;
                    Vector3 spawn = hit.point + Vector3.up * FeetLift;
                    if (!HasBodyClearance(spawn)) continue;
                    float score = Mathf.Abs(hit.point.y - (estimate.y - FeetLift)) +
                                  new Vector2(xOffset, zOffset).magnitude;
                    if (score >= bestScore) continue;
                    bestScore = score;
                    position = spawn;
                }
            }
        }
        return !float.IsPositiveInfinity(bestScore);
    }

    private static bool HasBodyClearance(Vector3 feet)
    {
        // Match the bot CharacterController's full 1.82 m height and 0.34 m radius.
        return !Physics.CheckCapsule(feet + Vector3.up * 0.35f,
            feet + Vector3.up * 1.47f, 0.35f, ~0, QueryTriggerInteraction.Ignore);
    }
}
