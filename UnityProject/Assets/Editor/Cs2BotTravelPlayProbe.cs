using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>Logs sustained bot travel and contact on all three maps.</summary>
public static class Cs2BotTravelPlayProbe
{
    public const string ArmKey = "Cs2.BotTravelPlayProbe.Armed";
    public const string EncounterKey = "Cs2.BotTravelPlayProbe.Encounter";
    private const double WatchdogSeconds = 330d;
    private const double EncounterWatchdogSeconds = 660d;
    private static double startedAt;

    [MenuItem("Tools/CS2 Viewer/Probe Bot Travel On All Maps")]
    public static void RunFromMenu()
    {
        Run();
    }

    public static void Run()
    {
        SessionState.SetBool(EncounterKey, false);
        StartProbe();
    }

    [MenuItem("Tools/CS2 Viewer/Probe Solo Bot Encounter On All Maps")]
    public static void RunEncounter()
    {
        SessionState.SetBool(EncounterKey, true);
        StartProbe();
    }

    private static void StartProbe()
    {
        SessionState.SetBool(ArmKey, true);
        ArmWatchdog();
        EditorSceneManager.OpenScene("Assets/Scenes/de_dust2.unity");
        EditorApplication.EnterPlaymode();
    }

    [InitializeOnLoadMethod]
    private static void ArmWatchdog()
    {
        if (!SessionState.GetBool(ArmKey, false)) return;
        startedAt = EditorApplication.timeSinceStartup;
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
        double limit = SessionState.GetBool(EncounterKey, false)
            ? EncounterWatchdogSeconds : WatchdogSeconds;
        if (EditorApplication.timeSinceStartup - startedAt < limit) return;
        Debug.LogError("CS2 Viewer: bot travel probe timed out.");
        Finish(1);
    }

    public static void Finish(int exitCode)
    {
        SessionState.SetBool(ArmKey, false);
        SessionState.SetBool(EncounterKey, false);
        EditorApplication.update -= Watchdog;
        if (Application.isBatchMode) EditorApplication.Exit(exitCode);
        else if (EditorApplication.isPlaying) EditorApplication.ExitPlaymode();
    }
}
