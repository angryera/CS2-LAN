using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>Runs the graphics-backed shadow check in the $2000$ scene.</summary>
public static class Fy2000ShadowPlayProbe
{
    public const string ArmKey = "Cs2.Fy2000ShadowPlayProbe.Armed";
    private static double playModeStartedAt;

    [MenuItem("Tools/CS2 Viewer/Probe $2000$ Shadows")]
    public static void Run()
    {
        SessionState.SetBool(ArmKey, true);
        EditorSceneManager.OpenScene("Assets/Scenes/fy_2000.unity");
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
        if (EditorApplication.timeSinceStartup - playModeStartedAt < 90d) return;
        Debug.LogError("CS2 Viewer: $2000$ shadow play probe timed out.");
        Finish(1);
    }

    public static void Finish(int exitCode)
    {
        SessionState.SetBool(ArmKey, false);
        if (Application.isBatchMode) EditorApplication.Exit(exitCode);
        else if (EditorApplication.isPlaying) EditorApplication.ExitPlaymode();
    }
}
