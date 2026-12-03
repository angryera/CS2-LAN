#if UNITY_EDITOR
using System.Collections;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;

/// <summary>
/// Play-mode runner for the map navigation probe. It lives outside the
/// Editor folder so Unity can attach it to a GameObject during Play mode.
/// </summary>
public sealed class Cs2BotNavigationPlayProbeRunner : MonoBehaviour
{
    private const string ArmKey = "Cs2.BotNavigationPlayProbe.Armed";
    private const string TargetMapKey = "Cs2.BotNavigationPlayProbe.TargetMap";
    private const float MapTimeoutSeconds = 110f;
    private const float SpawnSampleRadius = 0.85f;
    private const float BotSampleRadius = 0.8f;
    private const float FeetLift = 0.08f;
    private static readonly string[] MapScenes =
    {
        "de_dust2", "de_inferno", "de_nuke"
    };

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Install()
    {
        if (!SessionState.GetBool(ArmKey, false) ||
            FindObjectOfType<Cs2BotNavigationPlayProbeRunner>() != null) return;
        GameObject owner = new GameObject("Bot navigation play probe");
        DontDestroyOnLoad(owner);
        owner.AddComponent<Cs2BotNavigationPlayProbeRunner>();
    }

    private void Start()
    {
        StartCoroutine(RunMaps());
    }

    private IEnumerator RunMaps()
    {
        string targetMap = SessionState.GetString(TargetMapKey, string.Empty);
        string[] maps = targetMap == "fy_2000"
            ? new[] { targetMap } : MapScenes;
        for (int mapIndex = 0; mapIndex < maps.Length; mapIndex++)
        {
            string map = maps[mapIndex];
            if (mapIndex > 0)
            {
                AsyncOperation load = SceneManager.LoadSceneAsync(map, LoadSceneMode.Single);
                if (load == null)
                {
                    Fail(map, "scene load did not start");
                    yield break;
                }
                while (!load.isDone) yield return null;
                yield return null;
            }
            if (SceneManager.GetActiveScene().name != map)
            {
                Fail(map, "active scene is " + SceneManager.GetActiveScene().name);
                yield break;
            }

            Cs2BotNavigation navigation = null;
            Cs2LocalMatch match = null;
            bool configuredBots = false;
            float deadline = Time.realtimeSinceStartup + MapTimeoutSeconds;
            while (Time.realtimeSinceStartup < deadline)
            {
                if (navigation == null) navigation = FindObjectOfType<Cs2BotNavigation>();
                if (match == null) match = FindObjectOfType<Cs2LocalMatch>();
                if (match != null && !configuredBots)
                {
                    match.ConfigureBots(2, 3);
                    configuredBots = true;
                }
                if (navigation != null && navigation.HasFailed)
                {
                    Fail(map, "navigation build failed: " + navigation.FailureReason);
                    yield break;
                }
                if (navigation != null && navigation.IsReady && match != null &&
                    match.IsRunning && match.BotCount == 5)
                    break;
                yield return null;
            }
            if (navigation == null || !navigation.IsReady || match == null ||
                !match.IsRunning || match.BotCount != 5)
            {
                Fail(map, "match was not ready within " + MapTimeoutSeconds +
                    " seconds (nav=" + (navigation == null ? "missing" :
                        navigation.HasFailed ? navigation.FailureReason : "building") +
                    ", bots=" + (match == null ? -1 : match.BotCount) + ")");
                yield break;
            }

            string error = ValidateMap(map, navigation, match, out int cornerCount);
            if (error != null)
            {
                Fail(map, error);
                yield break;
            }
            Debug.Log("CS2 Viewer: bot navigation passed on " + map +
                " (5 active bots, complete cross-team route with " + cornerCount +
                " corners).");
        }

        Debug.Log("CS2 Viewer: bot navigation play probe passed on " +
            string.Join(", ", maps) + ".");
        Finish(0);
    }

    private static string ValidateMap(string map, Cs2BotNavigation navigation,
        Cs2LocalMatch match, out int cornerCount)
    {
        cornerCount = 0;
        if (match.TeammateBotCount != 2 || match.OpponentBotCount != 3)
            return "probe did not configure 2 teammates and 3 opponents";

        Vector3 terroristSpawn;
        Vector3 counterTerroristSpawn;
        if (!TrySampleOfficialSpawn(map, Cs2MatchTeam.Terrorists, navigation,
            out terroristSpawn)) return "no Terrorist spawn samples onto navigation";
        if (!TrySampleOfficialSpawn(map, Cs2MatchTeam.CounterTerrorists, navigation,
            out counterTerroristSpawn))
            return "no Counter-Terrorist spawn samples onto navigation";

        int terrorists = 0;
        int counterTerrorists = 0;
        Vector3 firstTerrorist = Vector3.zero;
        Vector3 firstCounterTerrorist = Vector3.zero;
        for (int i = 0; i < match.BotCount; i++)
        {
            Cs2Bot bot = match.GetBot(i);
            if (bot == null || bot.Body == null || !bot.gameObject.activeInHierarchy ||
                !bot.Body.IsAlive) return "bot " + i + " was missing, inactive, or dead";

            Cs2MatchTeam team = bot.Body.Team;
            if (team != Cs2MatchTeam.Terrorists &&
                team != Cs2MatchTeam.CounterTerrorists)
                return "bot " + i + " was assigned a non-playing team";
            Vector3 sampled;
            if (!navigation.TrySample(bot.transform.position, BotSampleRadius, out sampled) ||
                Mathf.Abs(sampled.y - bot.transform.position.y) > 0.25f)
                return "bot " + i + " is off its navigation surface";
            if (!NearOfficialSpawn(bot.transform.position,
                Cs2BotSpawns.GetCandidates(map, team)))
                return "bot " + i + " did not occupy a team spawn";

            if (team == Cs2MatchTeam.Terrorists)
            {
                if (terrorists == 0) firstTerrorist = sampled;
                terrorists++;
            }
            else
            {
                if (counterTerrorists == 0) firstCounterTerrorist = sampled;
                counterTerrorists++;
            }
        }
        if (terrorists != 2 || counterTerrorists != 3)
            return "expected two T and three CT bots, got " + terrorists +
                " T and " + counterTerrorists + " CT";

        NavMeshPath path = new NavMeshPath();
        if (!navigation.TryPath(firstTerrorist, firstCounterTerrorist, path) ||
            path.status != NavMeshPathStatus.PathComplete)
            return "no complete route between the active T and CT bot spawns";
        cornerCount = path.corners.Length;
        if (cornerCount < 2) return "cross-team route has fewer than two corners";
        return null;
    }

    private static bool TrySampleOfficialSpawn(string map, Cs2MatchTeam team,
        Cs2BotNavigation navigation, out Vector3 point)
    {
        Vector3[] candidates = Cs2BotSpawns.GetCandidates(map, team);
        for (int i = 0; i < candidates.Length; i++)
        {
            if (!navigation.TrySample(candidates[i], SpawnSampleRadius, out point)) continue;
            if (Mathf.Abs(point.y - (candidates[i].y - FeetLift)) <= 0.9f) return true;
        }
        point = Vector3.zero;
        return false;
    }

    private static bool NearOfficialSpawn(Vector3 position, Vector3[] candidates)
    {
        for (int i = 0; i < candidates.Length; i++)
        {
            Vector3 delta = position - candidates[i];
            if (Mathf.Abs(delta.y) <= 0.9f &&
                new Vector2(delta.x, delta.z).magnitude <= 2f)
                return true;
        }
        return false;
    }

    private static void Fail(string map, string reason)
    {
        Debug.LogError("CS2 Viewer: bot navigation play probe failed on " + map +
            ": " + reason + ".");
        Finish(1);
    }

    private static void Finish(int exitCode)
    {
        SessionState.SetBool(ArmKey, false);
        SessionState.SetString(TargetMapKey, string.Empty);
        if (Application.isBatchMode) EditorApplication.Exit(exitCode);
        else if (EditorApplication.isPlaying) EditorApplication.ExitPlaymode();
    }
}
#endif
