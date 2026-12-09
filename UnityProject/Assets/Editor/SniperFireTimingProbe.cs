using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>Start the scoped sniper firing timing checks in Play mode.</summary>
public static class SniperFireTimingProbe
{
    public const string ArmKey = "Cs2.SniperFireTimingProbe.Armed";
    private static double startedAt;

    [MenuItem("Tools/CS2 Viewer/Probe Sniper Fire Timing")]
    public static void Run()
    {
        SessionState.SetBool(ArmKey, true);
        ArmWatchdog();
        EditorSceneManager.OpenScene("Assets/Scenes/fy_2000.unity");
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
        if (EditorApplication.timeSinceStartup - startedAt < 90d) return;
        SessionState.SetBool(ArmKey, false);
        Debug.LogError("CS2 Viewer: sniper fire timing probe timed out.");
        if (Application.isBatchMode) EditorApplication.Exit(1);
        else EditorApplication.ExitPlaymode();
    }
}
