using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>Enter a small Play-mode scene and capture the sourced shot effects.</summary>
public static class Cs2ShotVisualPreviewProbe
{
    public const string ArmKey = "Cs2.ShotVisualPreview.Armed";
    private static double startedAt;

    [MenuItem("Tools/CS2 Viewer/Capture Shot Visual Preview")]
    public static void Run()
    {
        Cs2UrpPlayProbe.StampMaterialUpgrade();
        SessionState.SetBool("Cs2.ShotVisualPreview.AsyncShaders",
            EditorSettings.asyncShaderCompilation);
        EditorSettings.asyncShaderCompilation = false;
        SessionState.SetBool(ArmKey, true);
        EditorSceneManager.OpenScene("Assets/Scenes/SampleScene.unity");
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
        Debug.LogError("CS2 Viewer: shot visual preview timed out.");
        Finish(1);
    }

    public static void Finish(int code)
    {
        SessionState.SetBool(ArmKey, false);
        EditorApplication.update -= Watchdog;
        EditorSettings.asyncShaderCompilation = SessionState.GetBool(
            "Cs2.ShotVisualPreview.AsyncShaders", true);
        if (Application.isBatchMode) EditorApplication.Exit(code);
        else if (EditorApplication.isPlaying) EditorApplication.ExitPlaymode();
    }
}
