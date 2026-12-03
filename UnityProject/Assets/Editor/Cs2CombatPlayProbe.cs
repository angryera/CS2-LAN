using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Opens Dust II and enters Play mode so Cs2CombatPlayProbeRunner can exercise
/// bot navigation, hitscan, armor, scoring, and round respawn. The runner lives
/// outside the Editor folder so Unity can attach it during play mode.
/// </summary>
public static class Cs2CombatPlayProbe
{
    public const string ArmKey = "Cs2.CombatPlayProbe.Armed";
    private static double playModeStartedAt;

    [MenuItem("Tools/CS2 Viewer/Probe Bot Combat")]
    public static void RunFromMenu()
    {
        Run();
    }

    public static void Run()
    {
        SessionState.SetBool(ArmKey, true);
        EditorSceneManager.OpenScene("Assets/Scenes/de_dust2.unity");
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
        Debug.LogError("CS2 Viewer: bot combat play probe timed out.");
        SessionState.SetBool(ArmKey, false);
        if (Application.isBatchMode) EditorApplication.Exit(1);
    }

    public static void Finish(int exitCode)
    {
        SessionState.SetBool(ArmKey, false);
        if (Application.isBatchMode) EditorApplication.Exit(exitCode);
    }
}
