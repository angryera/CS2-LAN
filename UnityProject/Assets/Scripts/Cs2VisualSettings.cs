using UnityEngine;

/// <summary>
/// Player-facing graphics and frame pacing preferences. The image controls are
/// applied to every active world and viewmodel post-processing camera.
/// </summary>
public static class Cs2VisualSettings
{
    public const float DefaultExposure = 0f;
    public const float DefaultContrast = 1.02f;
    public const float DefaultSaturation = 1.02f;
    public const float DefaultSharpen = 0.08f;
    public const bool DefaultEdgeAntiAliasing = true;

    private const string ExposureKey = "Cs2Viewer.Exposure";
    private const string ContrastKey = "Cs2Viewer.Contrast";
    private const string SaturationKey = "Cs2Viewer.Saturation";
    private const string SharpenKey = "Cs2Viewer.Sharpen";
    private const string EdgeAntiAliasingKey = "Cs2Viewer.EdgeAntiAliasing";
    private const string VSyncKey = "Cs2Viewer.VSync";
    private const string FrameRateLimitKey = "Cs2Viewer.FrameRateLimit";
    private const string QualityLevelKey = "Cs2Viewer.QualityLevel";

    public static float Exposure => LoadFloat(ExposureKey, DefaultExposure, -2f, 2f);
    public static float Contrast => LoadFloat(ContrastKey, DefaultContrast, 0.5f, 1.5f);
    public static float Saturation => LoadFloat(SaturationKey, DefaultSaturation, 0f, 2f);
    public static float Sharpen => LoadFloat(SharpenKey, DefaultSharpen, 0f, 0.5f);
    public static bool EdgeAntiAliasing =>
        PlayerPrefs.GetInt(EdgeAntiAliasingKey, DefaultEdgeAntiAliasing ? 1 : 0) != 0;
    public static bool VSyncEnabled =>
        PlayerPrefs.GetInt(VSyncKey, QualitySettings.vSyncCount > 0 ? 1 : 0) != 0;
    public static int FrameRateLimit => ValidFrameRateLimit(
        PlayerPrefs.GetInt(FrameRateLimitKey, 0));
    public static int QualityLevel
    {
        get
        {
            int saved = PlayerPrefs.GetInt(QualityLevelKey,
                QualitySettings.GetQualityLevel());
            return saved >= 0 && saved < QualitySettings.names.Length
                ? saved : QualitySettings.GetQualityLevel();
        }
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void RestoreAtStartup()
    {
        ApplySavedSettings();
    }

    public static void ApplySavedSettings()
    {
        if (!Application.isPlaying) return;
        ApplyQualityLevel();
        ApplyFramePacing();
        ApplyToLiveCameras();
    }

    public static void SetExposure(float value)
    {
        SetFloat(ExposureKey, value, -2f, 2f);
    }

    public static void SetContrast(float value)
    {
        SetFloat(ContrastKey, value, 0.5f, 1.5f);
    }

    public static void SetSaturation(float value)
    {
        SetFloat(SaturationKey, value, 0f, 2f);
    }

    public static void SetSharpen(float value)
    {
        SetFloat(SharpenKey, value, 0f, 0.5f);
    }

    public static void SetEdgeAntiAliasing(bool enabled)
    {
        PlayerPrefs.SetInt(EdgeAntiAliasingKey, enabled ? 1 : 0);
        ApplyToLiveCameras();
    }

    public static void SetVSyncEnabled(bool enabled)
    {
        PlayerPrefs.SetInt(VSyncKey, enabled ? 1 : 0);
        if (Application.isPlaying) ApplyFramePacing();
    }

    /// <summary>Zero is unlimited. Unity ignores this cap while VSync is enabled.</summary>
    public static void SetFrameRateLimit(int limit)
    {
        if (!IsSupportedFrameRateLimit(limit)) return;
        PlayerPrefs.SetInt(FrameRateLimitKey, limit);
        if (Application.isPlaying) ApplyFramePacing();
    }

    public static void SetQualityLevel(int level)
    {
        if (level < 0 || level >= QualitySettings.names.Length) return;
        PlayerPrefs.SetInt(QualityLevelKey, level);
        if (!Application.isPlaying) return;
        ApplyQualityLevel();
        ApplyFramePacing();
    }

    /// <summary>Restores this project's original graphics and pacing choices.</summary>
    public static void ResetToDefaults()
    {
        PlayerPrefs.SetFloat(ExposureKey, DefaultExposure);
        PlayerPrefs.SetFloat(ContrastKey, DefaultContrast);
        PlayerPrefs.SetFloat(SaturationKey, DefaultSaturation);
        PlayerPrefs.SetFloat(SharpenKey, DefaultSharpen);
        PlayerPrefs.SetInt(EdgeAntiAliasingKey, DefaultEdgeAntiAliasing ? 1 : 0);
        PlayerPrefs.SetInt(QualityLevelKey, ProjectDefaultQualityLevel());
        PlayerPrefs.SetInt(VSyncKey, 1);
        PlayerPrefs.SetInt(FrameRateLimitKey, 0);
        ApplySavedSettings();
    }

    /// <summary>Called as cameras are enabled, including cameras made after startup.</summary>
    public static void ApplyToPost(Cs2PostProcessing post)
    {
        if (post == null || !Application.isPlaying) return;
        post.ApplyVisualSettings(Exposure, Contrast, Saturation, Sharpen,
            EdgeAntiAliasing);
    }

    private static void SetFloat(string key, float value, float minimum, float maximum)
    {
        if (float.IsNaN(value) || float.IsInfinity(value)) return;
        PlayerPrefs.SetFloat(key, Mathf.Clamp(value, minimum, maximum));
        ApplyToLiveCameras();
    }

    private static float LoadFloat(string key, float fallback, float minimum,
        float maximum)
    {
        float value = PlayerPrefs.GetFloat(key, fallback);
        return float.IsNaN(value) || float.IsInfinity(value)
            ? fallback : Mathf.Clamp(value, minimum, maximum);
    }

    private static void ApplyToLiveCameras()
    {
        if (!Application.isPlaying) return;
        Cs2PostProcessing[] posts = Object.FindObjectsOfType<Cs2PostProcessing>();
        for (int i = 0; i < posts.Length; i++)
            ApplyToPost(posts[i]);
    }

    private static void ApplyQualityLevel()
    {
        int level = QualityLevel;
        if (QualitySettings.GetQualityLevel() == level) return;
        QualitySettings.SetQualityLevel(level, true);
        Cs2MapRenderProfile.RefreshForQualityChange();
    }

    private static void ApplyFramePacing()
    {
        QualitySettings.vSyncCount = VSyncEnabled ? 1 : 0;
        Application.targetFrameRate = FrameRateLimit == 0 ? -1 : FrameRateLimit;
    }

    private static int ValidFrameRateLimit(int value)
    {
        return IsSupportedFrameRateLimit(value) ? value : 0;
    }

    private static bool IsSupportedFrameRateLimit(int value)
    {
        return value == 0 || value == 60 || value == 120 || value == 144 ||
            value == 240;
    }

    private static int ProjectDefaultQualityLevel()
    {
        string[] names = QualitySettings.names;
        for (int i = 0; i < names.Length; i++)
            if (names[i] == "Ultra") return i;
        return Mathf.Max(0, names.Length - 1);
    }
}
