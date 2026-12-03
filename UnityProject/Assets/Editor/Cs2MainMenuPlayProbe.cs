using System;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Run -executeMethod Cs2MainMenuPlayProbe.Run -mainMenuProbe for the complete
/// LAN/navigation/effects probe, or -mainMenuVisualProbe for three display aspects.
/// RebuildAndRun also regenerates the menu before entering Play mode.
/// </summary>
public static class Cs2MainMenuPlayProbe
{
    private const string ArmKey = "Cs2.MainMenuProbe.Armed";
    private const string ExitKey = "Cs2.MainMenuProbe.ExitEditor";
    private const string VisualKey = "Cs2.MainMenuProbe.VisualOnly";
    private const string BackgroundKey = "Cs2.MainMenuProbe.BackgroundOnly";
    private static double startedAt;

    public static void RebuildAndRun()
    {
        try
        {
            MainMenuSceneBuilder.Build();
            Run();
        }
        catch (Exception exception)
        {
            SessionState.SetBool(ExitKey, Application.isBatchMode ||
                Array.IndexOf(Environment.GetCommandLineArgs(), "-mainMenuProbe") >= 0 ||
                Array.IndexOf(Environment.GetCommandLineArgs(), "-mainMenuVisualProbe") >= 0 ||
                Array.IndexOf(Environment.GetCommandLineArgs(), "-mapBackgroundProbe") >= 0);
            Debug.LogError("CS2 MainMenu probe FAIL: scene rebuild failed. " + exception);
            Finish(1);
        }
    }

    [MenuItem("Tools/CS2 Viewer/Probe Main Menu")]
    public static void Run()
    {
        try
        {
            SessionState.SetBool(ExitKey, Application.isBatchMode ||
                Array.IndexOf(Environment.GetCommandLineArgs(), "-mainMenuProbe") >= 0 ||
                Array.IndexOf(Environment.GetCommandLineArgs(), "-mainMenuVisualProbe") >= 0 ||
                Array.IndexOf(Environment.GetCommandLineArgs(), "-mapBackgroundProbe") >= 0);
            SessionState.SetBool(VisualKey,
                Array.IndexOf(Environment.GetCommandLineArgs(), "-mainMenuVisualProbe") >= 0);
            SessionState.SetBool(BackgroundKey,
                Array.IndexOf(Environment.GetCommandLineArgs(), "-mapBackgroundProbe") >= 0);
            ConfigureGameView(1920, 1080);
            EditorSceneManager.OpenScene("Assets/Scenes/MainMenu.unity");
            SessionState.SetBool(ArmKey, true);
            ArmWatchdog();
            EditorApplication.EnterPlaymode();
        }
        catch (Exception exception)
        {
            Debug.LogError("CS2 MainMenu probe FAIL: could not start. " + exception);
            Finish(1);
        }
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
        // Each map may need up to 180 seconds to load and build navigation.
        if (EditorApplication.timeSinceStartup - startedAt < 900d) return;
        Debug.LogError("CS2 MainMenu probe FAIL: editor watchdog exceeded 900 seconds.");
        Finish(1);
    }

    private static void Finish(int code)
    {
        SessionState.SetBool(ArmKey, false);
        if (SessionState.GetBool(ExitKey, false)) EditorApplication.Exit(code);
        else if (EditorApplication.isPlaying) EditorApplication.ExitPlaymode();
    }

    public static void ConfigureGameView(int width, int height)
    {
        // Unity 2021 exposes fixed Game-view resolution only through editor APIs.
        Assembly editor = typeof(Editor).Assembly;
        Type sizesType = editor.GetType("UnityEditor.GameViewSizes", true);
        Type groupType = editor.GetType("UnityEditor.GameViewSizeGroupType", true);
        Type sizeType = editor.GetType("UnityEditor.GameViewSize", true);
        Type sizeKind = editor.GetType("UnityEditor.GameViewSizeType", true);
        Type singleton = typeof(ScriptableSingleton<>).MakeGenericType(sizesType);
        object sizes = singleton.GetProperty("instance").GetValue(null, null);
        object group = sizesType.GetMethod("GetGroup").Invoke(sizes,
            new[] { Enum.Parse(groupType, "Standalone") });
        Type actualGroup = group.GetType();
        int count = (int)actualGroup.GetMethod("GetTotalCount").Invoke(group, null);
        int selected = -1;
        for (int i = 0; i < count; i++)
        {
            object size = actualGroup.GetMethod("GetGameViewSize").Invoke(group, new object[] { i });
            if ((int)sizeType.GetProperty("width").GetValue(size, null) == width &&
                (int)sizeType.GetProperty("height").GetValue(size, null) == height &&
                sizeType.GetProperty("sizeType").GetValue(size, null).ToString() == "FixedResolution")
            {
                selected = i;
                break;
            }
        }
        if (selected < 0)
        {
            object size = Activator.CreateInstance(sizeType,
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                null, new object[] { Enum.Parse(sizeKind, "FixedResolution"),
                    width, height, "CS2 main-menu probe " + width + "x" + height }, null);
            actualGroup.GetMethod("AddCustomSize").Invoke(group, new[] { size });
            selected = count;
        }
        Type gameViewType = editor.GetType("UnityEditor.GameView", true);
        EditorWindow gameView = EditorWindow.GetWindow(gameViewType, false, "Game", true);
        gameViewType.GetProperty("selectedSizeIndex", BindingFlags.Instance |
            BindingFlags.Public | BindingFlags.NonPublic).SetValue(gameView, selected, null);
        gameView.Show();
        gameView.Focus();
    }
}
