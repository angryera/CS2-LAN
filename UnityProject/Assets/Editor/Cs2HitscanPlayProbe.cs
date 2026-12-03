using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>Runs the focused hitscan integration probe in the Dust II match.</summary>
public static class Cs2HitscanPlayProbe
{
    public const string ArmKey = "Cs2.HitscanPlayProbe.Armed";
    private static double playModeStartedAt;

    [MenuItem("Tools/CS2 Viewer/Probe Hitscan Penetration")]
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
        if (EditorApplication.timeSinceStartup - playModeStartedAt < 170d) return;
        Debug.LogError("CS2 Viewer: hitscan penetration play probe timed out.");
        Finish(1);
    }

    public static void Finish(int exitCode)
    {
        SessionState.SetBool(ArmKey, false);
        EditorApplication.update -= Watchdog;
        if (Application.isBatchMode) EditorApplication.Exit(exitCode);
    }
}
