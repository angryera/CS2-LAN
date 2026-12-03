using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Runs the corpse-on-slope probe in an isolated scene. Omit -nographics to
/// capture the rendered body as well as the mesh-to-ground measurements.
/// </summary>
public static class Cs2BotSlopePlayProbe
{
    public const string ArmKey = "Cs2.BotSlopePlayProbe.Armed";
    private static double playModeStartedAt;

    [MenuItem("Tools/CS2 Viewer/Probe Bot Corpse on Slope")]
    public static void RunFromMenu()
    {
        Run();
    }

    public static void Run()
    {
        SessionState.SetBool(ArmKey, true);
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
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
        if (EditorApplication.timeSinceStartup - playModeStartedAt < 150d) return;
        Debug.LogError("CS2 Viewer: bot corpse slope play probe timed out.");
        SessionState.SetBool(ArmKey, false);
        if (Application.isBatchMode) EditorApplication.Exit(1);
        else if (EditorApplication.isPlaying) EditorApplication.ExitPlaymode();
    }
}
