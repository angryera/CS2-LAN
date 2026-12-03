#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;

/// <summary>Play-mode travel telemetry; no gameplay behavior is changed.</summary>
public sealed class Cs2BotTravelPlayProbeRunner : MonoBehaviour
{
    private const string ArmKey = "Cs2.BotTravelPlayProbe.Armed";
    private const string EncounterKey = "Cs2.BotTravelPlayProbe.Encounter";
    private const float MapReadyTimeout = 110f;
    private const float LiveDuration = 25f;
    private const float EncounterTimeout = 91f;
    private static readonly string[] Maps = { "de_dust2", "de_inferno", "de_nuke" };

    private sealed class BotTrack
    {
        public Cs2Bot Bot;
        public Vector3 Start;
        public Vector3 Last;
        public float Travel;
        public float MaxDisplacement;
        public float StartRoute = -1f;
        public float EndRoute = -1f;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Install()
    {
        if (!SessionState.GetBool(ArmKey, false) ||
            FindObjectOfType<Cs2BotTravelPlayProbeRunner>() != null) return;
        GameObject owner = new GameObject("Bot travel play probe");
        DontDestroyOnLoad(owner);
        owner.AddComponent<Cs2BotTravelPlayProbeRunner>();
    }

    private void Start()
    {
        StartCoroutine(RunMaps());
    }

    private IEnumerator RunMaps()
    {
        if (SessionState.GetBool(EncounterKey, false))
        {
            yield return RunEncounterMaps();
            yield break;
        }

        for (int mapIndex = 0; mapIndex < Maps.Length; mapIndex++)
        {
            string map = Maps[mapIndex];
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
                Fail(map, "wrong active scene: " + SceneManager.GetActiveScene().name);
                yield break;
            }

            Cs2BotNavigation navigation = null;
            Cs2LocalMatch match = null;
            bool configuredBots = false;
            float deadline = Time.realtimeSinceStartup + MapReadyTimeout;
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
                    Fail(map, "navigation failed: " + navigation.FailureReason);
                    yield break;
                }
                if (navigation != null && navigation.IsReady && match != null &&
                    match.IsRunning && match.BotCount == 5 && match.ShotsCount) break;
                yield return null;
            }
            if (navigation == null || !navigation.IsReady || match == null ||
                !match.IsRunning || match.BotCount != 5 || !match.ShotsCount)
            {
                Fail(map, "match or five bots were not ready within " +
                    MapReadyTimeout + " seconds");
                yield break;
            }

            deadline = Time.realtimeSinceStartup + 10f;
            while (match.Phase == Cs2RoundPhase.Buy &&
                   Time.realtimeSinceStartup < deadline) yield return null;
            if (match.Phase != Cs2RoundPhase.Live)
            {
                Fail(map, "match did not enter live play: " + match.Phase);
                yield break;
            }

            BotTrack[] tracks = new BotTrack[match.BotCount];
            List<Cs2Damageable> trackedBodies = new List<Cs2Damageable>();
            for (int i = 0; i < tracks.Length; i++)
            {
                Cs2Bot bot = match.GetBot(i);
                if (bot == null || bot.Body == null)
                {
                    Fail(map, "bot " + i + " disappeared before live telemetry");
                    yield break;
                }
                tracks[i] = new BotTrack
                {
                    Bot = bot,
                    Start = bot.transform.position,
                    Last = bot.transform.position,
                    StartRoute = RouteToEnemySpawn(map, navigation, bot)
                };
                trackedBodies.Add(bot.Body);
            }
            if (match.PlayerBody != null) trackedBodies.Add(match.PlayerBody);
            int botHitEvents = 0;
            int playerHitEvents = 0;
            Action<Cs2Damageable, Cs2DamageResult> onDamage = (victim, hit) =>
            {
                if (hit.Attacker == null) return;
                for (int i = 0; i < tracks.Length; i++)
                {
                    if (tracks[i].Bot.Body != hit.Attacker) continue;
                    botHitEvents++;
                    if (victim == match.PlayerBody) playerHitEvents++;
                    break;
                }
            };
            foreach (Cs2Damageable body in trackedBodies) body.Damaged += onDamage;

            float startTime = Time.realtimeSinceStartup;
            float nextLog = 5f;
            float closestOpponents = float.PositiveInfinity;
            Debug.Log("CS2 Viewer: bot travel " + map + " live start: " +
                Snapshot(tracks, match, 0f, botHitEvents, playerHitEvents));
            while (Time.realtimeSinceStartup - startTime < LiveDuration &&
                   match.Phase == Cs2RoundPhase.Live)
            {
                for (int i = 0; i < tracks.Length; i++)
                {
                    BotTrack track = tracks[i];
                    if (track.Bot == null || track.Bot.Body == null ||
                        !track.Bot.Body.IsAlive) continue;
                    Vector3 current = track.Bot.transform.position;
                    track.Travel += FlatDistance(track.Last, current);
                    track.MaxDisplacement = Mathf.Max(track.MaxDisplacement,
                        FlatDistance(track.Start, current));
                    track.Last = current;
                }
                closestOpponents = Mathf.Min(closestOpponents,
                    ClosestOpponents(tracks, match));
                float elapsed = Time.realtimeSinceStartup - startTime;
                if (elapsed >= nextLog)
                {
                    Debug.Log("CS2 Viewer: bot travel " + map + " " +
                        Snapshot(tracks, match, elapsed, botHitEvents, playerHitEvents));
                    nextLog += 5f;
                }
                yield return null;
            }
            foreach (Cs2Damageable body in trackedBodies)
                if (body != null) body.Damaged -= onDamage;
            for (int i = 0; i < tracks.Length; i++)
                if (tracks[i].Bot != null && tracks[i].Bot.Body != null &&
                    tracks[i].Bot.Body.IsAlive)
                    tracks[i].EndRoute = RouteToEnemySpawn(map, navigation,
                        tracks[i].Bot);
            float duration = Time.realtimeSinceStartup - startTime;
            Debug.Log("CS2 Viewer: bot travel " + map + " final: " +
                Snapshot(tracks, match, duration, botHitEvents, playerHitEvents) +
                " closestOpponents=" +
                (float.IsPositiveInfinity(closestOpponents) ? "n/a" :
                    closestOpponents.ToString("0.0")) + "m");
            for (int i = 0; i < tracks.Length; i++)
            {
                BotTrack track = tracks[i];
                Debug.Log("CS2 Viewer: bot travel " + map + " bot " + i +
                    " team=" + track.Bot.Body.Team +
                    " start=" + track.Start.ToString("0.0") +
                    " end=" + track.Bot.transform.position.ToString("0.0") +
                    " traveled=" + track.Travel.ToString("0.0") +
                    " displacement=" + track.MaxDisplacement.ToString("0.0") +
                    " routeToEnemySpawn=" + RouteLabel(track.StartRoute) +
                    "->" + RouteLabel(track.EndRoute) +
                    " alive=" + track.Bot.Body.IsAlive);
            }
        }
        Debug.Log("CS2 Viewer: bot travel telemetry completed on all three maps.");
        Finish(0);
    }

    private IEnumerator RunEncounterMaps()
    {
        for (int mapIndex = 0; mapIndex < Maps.Length; mapIndex++)
        {
            string map = Maps[mapIndex];
            if (mapIndex > 0)
            {
                AsyncOperation load = SceneManager.LoadSceneAsync(map, LoadSceneMode.Single);
                if (load == null)
                {
                    Fail(map, "solo encounter scene load did not start");
                    yield break;
                }
                while (!load.isDone) yield return null;
                yield return null;
            }
            if (SceneManager.GetActiveScene().name != map)
            {
                Fail(map, "solo encounter opened " + SceneManager.GetActiveScene().name);
                yield break;
            }

            Cs2BotNavigation navigation = null;
            Cs2LocalMatch match = null;
            bool checkedDefaults = false;
            float deadline = Time.realtimeSinceStartup + MapReadyTimeout;
            while (Time.realtimeSinceStartup < deadline)
            {
                if (navigation == null) navigation = FindObjectOfType<Cs2BotNavigation>();
                if (match == null) match = FindObjectOfType<Cs2LocalMatch>();
                if (match != null && !checkedDefaults)
                {
                    checkedDefaults = true;
                    if (match.TeammateBotCount != 0 || match.OpponentBotCount != 3)
                    {
                        Fail(map, "default match is not 0 allies and 3 enemies");
                        yield break;
                    }
                }
                if (navigation != null && navigation.HasFailed)
                {
                    Fail(map, "solo encounter navigation failed: " +
                        navigation.FailureReason);
                    yield break;
                }
                if (navigation != null && navigation.IsReady && match != null &&
                    match.IsRunning && match.BotCount == 3) break;
                yield return null;
            }
            if (navigation == null || !navigation.IsReady || match == null ||
                !match.IsRunning || match.BotCount != 3 ||
                match.TeammateBotCount != 0 || match.OpponentBotCount != 3)
            {
                Fail(map, "solo encounter did not start with 0 allies and 3 enemies");
                yield break;
            }

            FirstPersonViewer viewer = match.GetComponent<FirstPersonViewer>();
            Cs2Damageable player = match.PlayerBody;
            if (viewer == null || player == null || !player.IsAlive)
            {
                Fail(map, "stationary player is unavailable");
                yield break;
            }
            Cs2Bot[] enemies = new Cs2Bot[3];
            for (int i = 0; i < enemies.Length; i++)
            {
                Cs2Bot enemy = match.GetBot(i);
                if (enemy == null || enemy.Body == null || !enemy.Body.IsAlive ||
                    enemy.Body.Team == player.Team)
                {
                    Fail(map, "solo opponent " + i + " was missing or on the player team");
                    yield break;
                }
                enemies[i] = enemy;
            }

            // Disabling only movement input leaves the player's body and camera
            // in the match. The bots must route to this stationary target.
            viewer.enabled = false;
            Vector3 playerStart = viewer.transform.position;
            deadline = Time.realtimeSinceStartup + 12f;
            while (match.Phase == Cs2RoundPhase.Buy &&
                   Time.realtimeSinceStartup < deadline) yield return null;
            if (match.Phase != Cs2RoundPhase.Live)
            {
                Fail(map, "solo round did not enter live play: " + match.Phase);
                yield break;
            }

            int hits = 0;
            Action<Cs2Damageable, Cs2DamageResult> onPlayerDamaged = (body, hit) =>
            {
                if (hit.Attacker == null) return;
                for (int i = 0; i < enemies.Length; i++)
                    if (enemies[i] != null && enemies[i].Body == hit.Attacker)
                    {
                        hits++;
                        break;
                    }
            };
            player.Damaged += onPlayerDamaged;
            float start = Time.realtimeSinceStartup;
            float closest = float.PositiveInfinity;
            float nextLog = 10f;
            while (match.Phase == Cs2RoundPhase.Live &&
                   Time.realtimeSinceStartup - start < EncounterTimeout)
            {
                for (int i = 0; i < enemies.Length; i++)
                {
                    Cs2Bot enemy = enemies[i];
                    if (enemy == null || enemy.Body == null || !enemy.Body.IsAlive) continue;
                    closest = Mathf.Min(closest, Vector3.Distance(
                        enemy.transform.position, player.transform.position));
                }
                float elapsed = Time.realtimeSinceStartup - start;
                if (closest <= 32f || hits > 0) break;
                if (elapsed >= nextLog)
                {
                    Debug.Log("CS2 Viewer: solo encounter " + map + " t=" +
                        elapsed.ToString("0.0") + "s nearest=" +
                        (float.IsPositiveInfinity(closest) ? "n/a" :
                            closest.ToString("0.0") + "m") + " playerHits=" + hits);
                    nextLog += 10f;
                }
                yield return null;
            }
            player.Damaged -= onPlayerDamaged;
            float drift = Vector3.Distance(playerStart, viewer.transform.position);
            if (drift > 0.2f)
            {
                Fail(map, "stationary player drifted " + drift.ToString("0.00") + "m");
                yield break;
            }
            if (closest > 32f && hits == 0)
            {
                Fail(map, "no solo opponent came within 32m or damaged the player " +
                    "during the live round; nearest=" +
                    (float.IsPositiveInfinity(closest) ? "n/a" :
                        closest.ToString("0.0") + "m") + " phase=" + match.Phase);
                yield break;
            }
            Debug.Log("CS2 Viewer: solo encounter passed on " + map + " after " +
                (Time.realtimeSinceStartup - start).ToString("0.0") +
                "s (nearest=" + closest.ToString("0.0") + "m, playerHits=" + hits + ").");
        }
        Debug.Log("CS2 Viewer: solo encounter passed on all three maps.");
        Finish(0);
    }

    private static string Snapshot(BotTrack[] tracks, Cs2LocalMatch match,
        float elapsed, int botHits, int playerHits)
    {
        int alive = 0;
        float maxTravel = 0f;
        for (int i = 0; i < tracks.Length; i++)
        {
            if (tracks[i].Bot != null && tracks[i].Bot.Body != null &&
                tracks[i].Bot.Body.IsAlive) alive++;
            maxTravel = Mathf.Max(maxTravel, tracks[i].Travel);
        }
        float nearest = ClosestOpponents(tracks, match);
        StringBuilder result = new StringBuilder();
        result.Append("t=").Append(elapsed.ToString("0.0"));
        result.Append("s phase=").Append(match.Phase);
        result.Append(" alive=").Append(alive).Append("/").Append(tracks.Length);
        result.Append(" maxTravel=").Append(maxTravel.ToString("0.0")).Append("m");
        result.Append(" nearestOpponents=").Append(float.IsPositiveInfinity(nearest)
            ? "n/a" : nearest.ToString("0.0") + "m");
        result.Append(" botHits=").Append(botHits);
        result.Append(" playerHits=").Append(playerHits);
        return result.ToString();
    }

    private static float ClosestOpponents(BotTrack[] tracks, Cs2LocalMatch match)
    {
        float closest = float.PositiveInfinity;
        for (int i = 0; i < tracks.Length; i++)
        {
            Cs2Bot left = tracks[i].Bot;
            if (left == null || left.Body == null || !left.Body.IsAlive) continue;
            for (int j = i + 1; j < tracks.Length; j++)
            {
                Cs2Bot right = tracks[j].Bot;
                if (right == null || right.Body == null || !right.Body.IsAlive ||
                    right.Body.Team == left.Body.Team) continue;
                closest = Mathf.Min(closest,
                    Vector3.Distance(left.transform.position, right.transform.position));
            }
            if (match.PlayerBody != null && match.PlayerBody.IsAlive &&
                left.Body.Team != match.PlayerBody.Team)
                closest = Mathf.Min(closest, Vector3.Distance(
                    left.transform.position, match.PlayerBody.transform.position));
        }
        return closest;
    }

    private static float RouteToEnemySpawn(string map, Cs2BotNavigation navigation,
        Cs2Bot bot)
    {
        Cs2MatchTeam enemy = bot.Body.Team == Cs2MatchTeam.Terrorists
            ? Cs2MatchTeam.CounterTerrorists : Cs2MatchTeam.Terrorists;
        Vector3[] candidates = Cs2BotSpawns.GetCandidates(map, enemy);
        if (candidates.Length == 0) return -1f;
        NavMeshPath path = new NavMeshPath();
        if (!navigation.TryPath(bot.transform.position, candidates[0], path) ||
            path.corners.Length < 2) return -1f;
        float length = 0f;
        for (int i = 1; i < path.corners.Length; i++)
            length += Vector3.Distance(path.corners[i - 1], path.corners[i]);
        return length;
    }

    private static float FlatDistance(Vector3 a, Vector3 b)
    {
        return new Vector2(a.x - b.x, a.z - b.z).magnitude;
    }

    private static string RouteLabel(float route)
    {
        return route < 0f ? "n/a" : route.ToString("0.0") + "m";
    }

    private static void Fail(string map, string reason)
    {
        Debug.LogError("CS2 Viewer: bot travel probe failed on " + map +
            ": " + reason + ".");
        Finish(1);
    }

    private static void Finish(int exitCode)
    {
        SessionState.SetBool(ArmKey, false);
        SessionState.SetBool(EncounterKey, false);
        if (Application.isBatchMode) EditorApplication.Exit(exitCode);
        else if (EditorApplication.isPlaying) EditorApplication.ExitPlaymode();
    }
}
#endif
