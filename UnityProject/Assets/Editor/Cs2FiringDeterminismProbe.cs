using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Checks seeded spread in Edit mode, then the real viewmodel fire path in Play mode.
/// Run with -executeMethod Cs2FiringDeterminismProbe.Run.
/// </summary>
public static class Cs2FiringDeterminismProbe
{
    public const string ArmKey = "Cs2.FiringDeterminismProbe.Armed";
    private static double playModeStartedAt;

    [MenuItem("Tools/CS2 Viewer/Probe Firing Determinism")]
    public static void Run()
    {
        string detail;
        if (!ValidateSpread(out detail))
        {
            Debug.LogError("CS2 Viewer: firing determinism probe failed: " + detail);
            if (Application.isBatchMode) EditorApplication.Exit(1);
            return;
        }

        Debug.Log("CS2 Viewer: seeded AK and MAG-7 spread replay passed.");
        SessionState.SetBool(ArmKey, true);
        EditorSceneManager.OpenScene("Assets/Scenes/de_dust2.unity");
        EditorApplication.EnterPlaymode();
    }

    private static bool ValidateSpread(out string detail)
    {
        Cs2WeaponDamage.Profile mag7Damage = Cs2WeaponDamage.Get("weapon_mag7", false);
        Cs2WeaponDamage.Profile novaDamage = Cs2WeaponDamage.Get("weapon_nova", false);
        if (mag7Damage.HeadshotMultiplier != 4f ||
            novaDamage.HeadshotMultiplier != 4f ||
            mag7Damage.DamageAt(30f) <= 0 ||
            mag7Damage.DamageAt(40f) != 0 ||
            novaDamage.DamageAt(50f) <= 0 ||
            novaDamage.DamageAt(80f) != 0)
        {
            detail = "shotgun headshots or range do not match CS2 weapon data";
            return false;
        }
        Cs2RecoilWeapon ak;
        Cs2RecoilWeapon mag7;
        if (!Cs2WeaponRecoilTable.TryGet("weapon_ak47", out ak) ||
            !Cs2WeaponRecoilTable.TryGet("weapon_mag7", out mag7))
        {
            detail = "AK-47 or MAG-7 recoil profile is missing";
            return false;
        }

        const int owner = 41;
        Cs2SprayBook first = new Cs2SprayBook();
        Cs2SprayBook replay = new Cs2SprayBook();
        Vector3[] firstDirections = new Vector3[1];
        Vector3[] replayDirections = new Vector3[1];
        float[] times = { 0f, 0.1f, 0.2f, 0.3f, 0.65f };
        int previousSeed = 0;
        for (int i = 0; i < times.Length; i++)
        {
            Cs2RecoilStance stance = new Cs2RecoilStance
            {
                SpeedUnits = i == 2 ? 190f : 0f,
                Crouched = i == 4
            };
            int seed;
            int replaySeed;
            int count = first.Fill(owner, ak, times[i], stance,
                Vector3.forward, Vector3.up, firstDirections, out seed);
            int replayCount = replay.Fill(owner, ak, times[i], stance,
                Vector3.forward, Vector3.up, replayDirections, out replaySeed);
            if (count != 1 || replayCount != 1 || seed != replaySeed ||
                (firstDirections[0] - replayDirections[0]).sqrMagnitude > 1e-12f ||
                (i > 0 && seed == previousSeed))
            {
                detail = "AK replay diverged at shot " + (i + 1);
                return false;
            }
            if (i == 0 && Vector3.Angle(Vector3.forward, firstDirections[0]) < 0.01f)
            {
                detail = "AK first shot unexpectedly had no spread";
                return false;
            }
            previousSeed = seed;
        }

        Cs2SprayBook shotgun = new Cs2SprayBook();
        Cs2SprayBook shotgunReplay = new Cs2SprayBook();
        Vector3[] pellets = new Vector3[mag7.Bullets];
        Vector3[] replayPellets = new Vector3[mag7.Bullets];
        int firstShotSeed = 0;
        for (int shot = 0; shot < 2; shot++)
        {
            int seed;
            int replaySeed;
            float time = shot * mag7.Cycle(mag7.Mode);
            int count = shotgun.Fill(owner, mag7, time, default(Cs2RecoilStance),
                Vector3.forward, Vector3.up, pellets, out seed);
            int replayCount = shotgunReplay.Fill(owner, mag7, time,
                default(Cs2RecoilStance), Vector3.forward, Vector3.up,
                replayPellets, out replaySeed);
            if (count != mag7.Bullets || replayCount != count || seed != replaySeed)
            {
                detail = "MAG-7 pellet count or seed diverged at shot " + (shot + 1);
                return false;
            }
            float widest = 0f;
            for (int i = 0; i < count; i++)
            {
                if ((pellets[i] - replayPellets[i]).sqrMagnitude > 1e-12f)
                {
                    detail = "MAG-7 pellet replay diverged at shot " + (shot + 1);
                    return false;
                }
                widest = Mathf.Max(widest, Vector3.Angle(pellets[0], pellets[i]));
            }
            if (widest < 0.5f ||
                (shot == 1 && seed != firstShotSeed))
            {
                detail = "MAG-7 fixed pellet pattern diverged or collapsed at shot " + (shot + 1);
                return false;
            }
            if (shot == 0)
            {
                firstShotSeed = seed;
            }
        }

        // A vertical aim can make world up parallel to the shot direction.
        // The pellet basis must still span a cone instead of collapsing.
        int verticalCount = new Cs2SprayBook().Fill(owner, mag7, 0f,
            default(Cs2RecoilStance), Vector3.up, Vector3.up, pellets);
        float verticalSeparation = 0f;
        for (int i = 1; i < verticalCount; i++)
            verticalSeparation = Mathf.Max(verticalSeparation,
                Vector3.Angle(pellets[0], pellets[i]));
        if (verticalCount != mag7.Bullets || verticalSeparation < 0.5f)
        {
            detail = "MAG-7 vertical spread collapsed";
            return false;
        }

        detail = null;
        return true;
    }

    [InitializeOnLoadMethod]
    private static void ArmWatchdog()
    {
        if (!SessionState.GetBool(ArmKey, false)) return;
        playModeStartedAt = EditorApplication.timeSinceStartup;
        EditorApplication.update -= Watchdog;
        EditorApplication.update += Watchdog;
    }

    private static void Watchdog()
    {
        if (!SessionState.GetBool(ArmKey, false))
        {
            EditorApplication.update -= Watchdog;
            return;
        }
        if (EditorApplication.timeSinceStartup - playModeStartedAt < 90d) return;
        Debug.LogError("CS2 Viewer: firing determinism play probe timed out.");
        Finish(1);
    }

    public static void Finish(int exitCode)
    {
        SessionState.SetBool(ArmKey, false);
        if (Application.isBatchMode) EditorApplication.Exit(exitCode);
    }
}
