using System;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Opens Dust II and enters Play mode so the URP material probe can render it.
/// </summary>
public static class Cs2UrpPlayProbe
{
    public const string ArmKey = "Cs2.UrpPlayProbe.Armed";
    private static double playModeStartedAt;

    public static void AuditEditMode()
    {
        EditorSettings.asyncShaderCompilation = false;
        SessionState.SetBool("Cs2.Urp.AsyncShaders", true);
        try
        {
            StampMaterialUpgrade();
            EditorSceneManager.OpenScene("Assets/Scenes/de_dust2.unity");
            int code = Cs2UrpPlayProbeRunner.AuditInEditor();
            EditorSettings.asyncShaderCompilation = true;
            EditorApplication.Exit(code);
        }
        catch (Exception exception)
        {
            Debug.LogError("CS2 Viewer: URP edit audit failed.\n" + exception);
            EditorSettings.asyncShaderCompilation = true;
            EditorApplication.Exit(1);
        }
    }

    public static void RunBatch()
    {
        EditorSettings.asyncShaderCompilation = false;
        SessionState.SetBool("Cs2.Urp.AsyncShaders", true);
        StampMaterialUpgrade();
        Run();
    }

    public static void Run()
    {
        StampMaterialUpgrade();
        SessionState.SetBool(ArmKey, true);
        EditorSceneManager.OpenScene("Assets/Scenes/de_dust2.unity");
        EditorApplication.EnterPlaymode();
    }

    /// <summary>
    /// URP's material upgrader reimports every material when this version is
    /// unset, and that pass crashed the editor. The glTF materials are already
    /// generated for this URP version, so mark the upgrade finished.
    /// </summary>
    public static void StampMaterialUpgrade()
    {
        Type settingsType = FindType("UnityEditor.Rendering.Universal.UniversalProjectSettings");
        Type postprocessor = FindType("UnityEditor.Rendering.Universal.MaterialPostprocessor");
        if (settingsType == null || postprocessor == null)
            throw new InvalidOperationException("URP material upgrade settings are unavailable.");
        FieldInfo upgraders = postprocessor.GetField("k_Upgraders", BindingFlags.NonPublic | BindingFlags.Static);
        int version = ((Array)upgraders.GetValue(null)).Length;
        PropertyInfo property = settingsType.GetProperty(
            "materialVersionForUpgrade", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
        property.SetValue(null, version, null);
        MethodInfo save = settingsType.GetMethod("Save", BindingFlags.NonPublic | BindingFlags.Static);
        save.Invoke(null, null);
    }

    private static Type FindType(string name)
    {
        foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            Type type = assembly.GetType(name);
            if (type != null) return type;
        }
        return null;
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
        if (EditorApplication.timeSinceStartup - playModeStartedAt < 1200d) return;
        Debug.LogError("CS2 Viewer: URP play probe timed out.");
        SessionState.SetBool(ArmKey, false);
        EditorSettings.asyncShaderCompilation = SessionState.GetBool("Cs2.Urp.AsyncShaders", true);
        if (Application.isBatchMode) EditorApplication.Exit(1);
    }
}
