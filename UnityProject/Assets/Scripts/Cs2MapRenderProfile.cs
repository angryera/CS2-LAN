using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

/// <summary>
/// Selects an optional render pipeline asset for the active map. Profiles in
/// Resources/MapRenderProfiles are named after their scene; maps without a
/// profile retain the project's selected quality pipeline.
/// </summary>
public static class Cs2MapRenderProfile
{
    private const string ProfileFolder = "MapRenderProfiles/";
    private static RenderPipelineAsset defaultPipeline;
    private static RenderPipelineAsset activeProfile;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Initialize()
    {
        // Play Mode can keep static fields and event handlers between runs.
        RenderPipelineAsset selected = QualitySettings.renderPipeline;
        if (activeProfile == null || selected != activeProfile)
            defaultPipeline = selected;
        else if (defaultPipeline == null)
            defaultPipeline = GraphicsSettings.renderPipelineAsset;

        SceneManager.activeSceneChanged -= OnActiveSceneChanged;
        SceneManager.activeSceneChanged += OnActiveSceneChanged;
        Application.quitting -= Restore;
        Application.quitting += Restore;
#if UNITY_EDITOR
        UnityEditor.EditorApplication.playModeStateChanged -= OnPlayModeChanged;
        UnityEditor.EditorApplication.playModeStateChanged += OnPlayModeChanged;
#endif
        Apply(SceneManager.GetActiveScene());
    }

    private static void OnActiveSceneChanged(Scene previous, Scene current)
    {
        Apply(current);
    }

    /// <summary>Retains the active map's renderer after changing quality level.</summary>
    public static void RefreshForQualityChange()
    {
        RenderPipelineAsset selected = QualitySettings.renderPipeline;
        if (selected != activeProfile) defaultPipeline = selected;
        Scene scene = SceneManager.GetActiveScene();
        if (scene.IsValid() && scene.isLoaded) Apply(scene);
    }

    private static void Apply(Scene scene)
    {
        RenderPipelineAsset profile = scene.IsValid()
            ? Resources.Load<RenderPipelineAsset>(ProfileFolder + scene.name)
            : null;
        RenderPipelineAsset desired = profile != null ? profile : defaultPipeline;
        if (QualitySettings.renderPipeline != desired)
            QualitySettings.renderPipeline = desired;
        activeProfile = profile;
        Debug.Log("CS2 Viewer: render profile " +
                  (profile != null ? profile.name : "project default") +
                  " active for " + scene.name + ".");
    }

    private static void Restore()
    {
        if (activeProfile != null && QualitySettings.renderPipeline == activeProfile)
            QualitySettings.renderPipeline = defaultPipeline;
        activeProfile = null;
    }

#if UNITY_EDITOR
    private static void OnPlayModeChanged(UnityEditor.PlayModeStateChange state)
    {
        if (state == UnityEditor.PlayModeStateChange.ExitingPlayMode)
            Restore();
    }
#endif
}
