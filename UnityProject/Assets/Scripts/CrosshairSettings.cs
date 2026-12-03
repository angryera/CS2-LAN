using System;
using UnityEngine;

/// <summary>Visual response to the existing weapon inaccuracy value.</summary>
public enum CrosshairMode
{
    Static = 0,
    Dynamic = 1,
    Hybrid = 2
}

/// <summary>
/// Project-specific crosshair settings. Dimensions are 1920x1080 reference UI
/// units: gap reaches the inner arm edge, length runs along an arm, thickness
/// runs across it, and the outline expands outside each visible rectangle.
/// RGB and opacity are separate; color alpha is always normalized to one.
/// </summary>
[Serializable]
public sealed class CrosshairSettings
{
    public const int CurrentSchemaVersion = 2;

    public const float MinLength = 1f;
    public const float MaxLength = 64f;
    public const float MinThickness = 0.5f;
    public const float MaxThickness = 16f;
    public const float MinGap = -16f;
    public const float MaxGap = 64f;
    public const float MinDotSize = 1f;
    public const float MaxDotSize = 32f;
    public const float MinOutlineThickness = 0f;
    public const float MaxOutlineThickness = 8f;
    public const float MinDynamicResponseSpeed = 0.5f;
    public const float MaxDynamicResponseSpeed = 30f;
    public const float MinDynamicExpansionScale = 0f;
    public const float MaxDynamicExpansionScale = 10f;
    public const float MinDynamicMaxExpansion = 0f;
    public const float MaxDynamicMaxExpansion = 200f;

    public int SchemaVersion = CurrentSchemaVersion;
    public CrosshairMode Mode = CrosshairMode.Static;
    public float Length = 5f;
    public float Thickness = 2f;
    public float Gap = 4f;
    public bool CenterDot;
    public float DotSize = 2f;
    public bool TShape;
    public bool Outline = true;
    public float OutlineThickness = 1f;
    public Color Color = new Color(0.46f, 1f, 0.37f, 1f);
    public Color OutlineColor = new Color(0f, 0f, 0f, 1f);
    public float Opacity = 1f;
    public bool FollowRecoil;
    // Response speed is an exponential interpolation rate in inverse seconds.
    public float DynamicResponseSpeed = 12f;
    // Expansion scale multiplies the presenter's projected inaccuracy distance.
    public float DynamicExpansionScale = 1f;
    public float DynamicMaxExpansion = 80f;
    public float HybridOuterLength = 4f;
    public float HybridOuterThickness = 1.5f;
    public bool ShowWhenReloading = true;
    public bool ShowWhenSprinting = true;
    public bool ShotgunSpreadIndicator;
    public bool ShowOnMelee = true;
    public bool ShowOnUtility = true;
    public bool HideWhenScoped = true;

    public static CrosshairSettings Defaults()
    {
        return new CrosshairSettings();
    }

    public CrosshairSettings Clone()
    {
        return (CrosshairSettings)MemberwiseClone();
    }

    /// <summary>
    /// Safe normalization for menu edits and persisted data. Non-finite values
    /// become defaults; finite out-of-range values are clamped. Share-code
    /// decoding uses IsValid instead and rejects out-of-range input.
    /// </summary>
    public void Normalize()
    {
        SchemaVersion = CurrentSchemaVersion;
        if (Mode < CrosshairMode.Static || Mode > CrosshairMode.Hybrid)
            Mode = CrosshairMode.Static;
        Length = ClampFinite(Length, 5f, MinLength, MaxLength);
        Thickness = ClampFinite(Thickness, 2f, MinThickness, MaxThickness);
        Gap = ClampFinite(Gap, 4f, MinGap, MaxGap);
        DotSize = ClampFinite(DotSize, 2f, MinDotSize, MaxDotSize);
        OutlineThickness = ClampFinite(OutlineThickness, 1f,
            MinOutlineThickness, MaxOutlineThickness);
        Color = NormalizeRgb(Color, new Color(0.46f, 1f, 0.37f, 1f));
        OutlineColor = NormalizeRgb(OutlineColor, new Color(0f, 0f, 0f, 1f));
        Opacity = ClampFinite(Opacity, 1f, 0f, 1f);
        DynamicResponseSpeed = ClampFinite(DynamicResponseSpeed, 12f,
            MinDynamicResponseSpeed, MaxDynamicResponseSpeed);
        DynamicExpansionScale = ClampFinite(DynamicExpansionScale, 1f,
            MinDynamicExpansionScale, MaxDynamicExpansionScale);
        DynamicMaxExpansion = ClampFinite(DynamicMaxExpansion, 80f,
            MinDynamicMaxExpansion, MaxDynamicMaxExpansion);
        HybridOuterLength = ClampFinite(HybridOuterLength, 4f, MinLength, MaxLength);
        HybridOuterThickness = ClampFinite(HybridOuterThickness, 1.5f,
            MinThickness, MaxThickness);
    }

    /// <summary>Strict validation used after reading untrusted share-code bytes.</summary>
    public bool IsValid(out string error)
    {
        if (SchemaVersion != CurrentSchemaVersion)
        {
            error = "Unsupported settings schema.";
            return false;
        }
        if (Mode < CrosshairMode.Static || Mode > CrosshairMode.Hybrid)
        {
            error = "Unknown crosshair mode.";
            return false;
        }
        if (!InRange(Length, MinLength, MaxLength) ||
            !InRange(Thickness, MinThickness, MaxThickness) ||
            !InRange(Gap, MinGap, MaxGap) ||
            !InRange(DotSize, MinDotSize, MaxDotSize) ||
            !InRange(OutlineThickness, MinOutlineThickness, MaxOutlineThickness) ||
            !InRange(Opacity, 0f, 1f) ||
            !InRange(DynamicResponseSpeed, MinDynamicResponseSpeed,
                MaxDynamicResponseSpeed) ||
            !InRange(DynamicExpansionScale, MinDynamicExpansionScale,
                MaxDynamicExpansionScale) ||
            !InRange(DynamicMaxExpansion, MinDynamicMaxExpansion,
                MaxDynamicMaxExpansion) ||
            !InRange(HybridOuterLength, MinLength, MaxLength) ||
            !InRange(HybridOuterThickness, MinThickness, MaxThickness) ||
            !RgbValid(Color) || !RgbValid(OutlineColor))
        {
            error = "A crosshair value is outside its supported range.";
            return false;
        }
        error = null;
        return true;
    }

    private static float ClampFinite(float value, float fallback, float min, float max)
    {
        return float.IsNaN(value) || float.IsInfinity(value)
            ? fallback : Mathf.Clamp(value, min, max);
    }

    private static bool InRange(float value, float min, float max)
    {
        return !float.IsNaN(value) && !float.IsInfinity(value) &&
            value >= min && value <= max;
    }

    private static bool RgbValid(Color value)
    {
        return InRange(value.r, 0f, 1f) && InRange(value.g, 0f, 1f) &&
            InRange(value.b, 0f, 1f);
    }

    private static Color NormalizeRgb(Color value, Color fallback)
    {
        return new Color(
            ClampFinite(value.r, fallback.r, 0f, 1f),
            ClampFinite(value.g, fallback.g, 0f, 1f),
            ClampFinite(value.b, fallback.b, 0f, 1f), 1f);
    }
}
