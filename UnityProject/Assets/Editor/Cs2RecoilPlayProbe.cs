using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Opens Dust II and fires an AK burst so the recoil probe can measure impacts.
/// </summary>
public static class Cs2RecoilPlayProbe
{
    public const string ArmKey = "Cs2.RecoilPlayProbe.Armed";
    private static double playModeStartedAt;

    [MenuItem("Tools/CS2 Viewer/Probe Recoil")]
    public static void RunFromMenu()
    {
        Run();
    }

    public static void Run()
    {
        string detail;
        if (!Cs2RecoilPattern.AkKickMatches(out detail) ||
            !Cs2RecoilPattern.Mag7PelletsSeparate(out detail) ||
            !Cs2RecoilPattern.ScopedRecoilMatches(out detail) ||
            !Cs2WeaponZoomTable.MatchesOfficial(out detail) ||
            !Cs2ScopeController.MatchesBehavior(out detail))
        {
            Debug.LogError("CS2 Viewer: recoil pattern check failed: " + detail);
            if (Application.isBatchMode) EditorApplication.Exit(1);
            return;
        }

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
        Debug.LogError("CS2 Viewer: recoil play probe timed out.");
        SessionState.SetBool(ArmKey, false);
        if (Application.isBatchMode) EditorApplication.Exit(1);
    }
}
