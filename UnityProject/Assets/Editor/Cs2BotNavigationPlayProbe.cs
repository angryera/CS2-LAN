using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>Starts the bot navigation play probe for every viewer scene.</summary>
public static class Cs2BotNavigationPlayProbe
{
    public const string ArmKey = "Cs2.BotNavigationPlayProbe.Armed";
    public const string TargetMapKey = "Cs2.BotNavigationPlayProbe.TargetMap";
    private const double WatchdogSeconds = 420d;
    private static double playModeStartedAt;

    [MenuItem("Tools/CS2 Viewer/Probe Bot Navigation On All Maps")]
    public static void RunFromMenu()
    {
        Run();
    }

    public static void Run()
    {
        StartProbe("de_dust2", string.Empty);
    }

    [MenuItem("Tools/CS2 Viewer/Probe Bot Navigation On $2000$")]
    public static void RunFy2000()
    {
        StartProbe("fy_2000", "fy_2000");
    }

    private static void StartProbe(string startingScene, string targetMap)
    {
        SessionState.SetString(TargetMapKey, targetMap);
        SessionState.SetBool(ArmKey, true);
        ArmWatchdog();
        EditorSceneManager.OpenScene("Assets/Scenes/" + startingScene + ".unity");
        EditorApplication.EnterPlaymode();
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
        if (EditorApplication.timeSinceStartup - playModeStartedAt < WatchdogSeconds) return;
        Debug.LogError("CS2 Viewer: bot navigation probe timed out after 420 seconds.");
        Finish(1);
    }

    public static void Finish(int exitCode)
    {
        SessionState.SetBool(ArmKey, false);
        SessionState.SetString(TargetMapKey, string.Empty);
        EditorApplication.update -= Watchdog;
        if (Application.isBatchMode) EditorApplication.Exit(exitCode);
        else if (EditorApplication.isPlaying) EditorApplication.ExitPlaymode();
    }
}
