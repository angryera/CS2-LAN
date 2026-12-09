using System;
using System.Collections.Generic;
using UnityEngine;

public enum Cs2ScopeStyle
{
    None,
    Dot,
    Sniper
}

/// <summary>
/// Zoom fields from scripts/weapons.vdata for the guns that actually scope.
/// FOV values are CS2 source angles: horizontal at 4:3, same units as default_fov 90.
/// The file has no per-weapon zoom sensitivity. CS2 scales look by
/// zoom_sensitivity_ratio_mouse (default 1) times source FOV / 90.
/// </summary>
public struct Cs2ZoomInfo
{
    public string Id;
    public Cs2ScopeStyle Style;
    public int ZoomLevels;
    public float Fov1;
    public float Fov2;
    public float ZoomTime0;
    public float ZoomTime1;
    public float ZoomTime2;
    public float Cycle0;
    public float Cycle1;
    public bool UnzoomAfterShot;
    public bool HideViewModel;
    public float IronSightPullUpSpeed;
    public float IronSightPutDownSpeed;
    public float IronSightFov;
    public float IronSightPivotForward;
    public float IronSightLooseness;
    public bool GreenDot;

    public float Cycle(int mode)
    {
        return mode == 0 ? Cycle0 : Cycle1;
    }
}

public static class Cs2WeaponZoomTable
{
    public const float DefaultSourceFov = 90f;
    public const float SensitivityRatio = 1f;
    public const float DotScopeScreenRadius = 0.24f;

    public static float DotScopeOpticFov(float aimedViewmodelFov)
    {
        return 2f * Mathf.Atan(DotScopeScreenRadius *
            Mathf.Tan(aimedViewmodelFov * Mathf.Deg2Rad * 0.5f)) * Mathf.Rad2Deg;
    }

    private static readonly Dictionary<string, Cs2ZoomInfo> Weapons = Build();

    public static bool TryGet(string weaponId, out Cs2ZoomInfo zoom)
    {
        return Weapons.TryGetValue(weaponId ?? string.Empty, out zoom);
    }

    public static bool IsSniper(string weaponId)
    {
        Cs2ZoomInfo zoom;
        return TryGet(weaponId, out zoom) && zoom.Style == Cs2ScopeStyle.Sniper;
    }

    public static int Count { get { return Weapons.Count; } }

    public static float SourceHorizontalFovToVertical(float horizontalFov)
    {
        // CS2 stores default_fov and m_nZoomFOV as horizontal angles at 4:3.
        return 2f * Mathf.Atan(Mathf.Tan(horizontalFov * Mathf.Deg2Rad * 0.5f) / (4f / 3f)) *
            Mathf.Rad2Deg;
    }

    public static float SensitivityScale(float sourceFov)
    {
        return SensitivityRatio * sourceFov / DefaultSourceFov;
    }

    public static bool MatchesOfficial(out string detail)
    {
        Cs2ZoomInfo zoom;
        if (Weapons.Count != 6 || TryGet("weapon_ak47", out zoom))
        {
            detail = "zoom table should be the six scoped guns only";
            return false;
        }

        if (!IsSniper("weapon_awp") || !IsSniper("weapon_ssg08") ||
            !IsSniper("weapon_scar20") || !IsSniper("weapon_g3sg1") ||
            IsSniper("weapon_aug") || IsSniper("weapon_sg556"))
        {
            detail = "sniper classification does not match the four sniper rifles";
            return false;
        }

        if (!Matches("weapon_aug", Cs2ScopeStyle.Dot, 1, 45f, 90f, 0.06f, 0.1f, 0f,
                0.1f, false, false, 10f, 8f, 45f, 10f, 0.03f, false, out detail))
            return false;
        if (!Matches("weapon_sg556", Cs2ScopeStyle.Dot, 1, 45f, 90f, 0.06f, 0.1f, 0f,
                0.11f, false, false, 10f, 8f, 45f, 8f, 0.03f, false, out detail))
            return false;
        if (!Matches("weapon_awp", Cs2ScopeStyle.Sniper, 2, 40f, 10f, 0.05f, 0.05f, 0.05f,
                1.455f, true, true, 0f, 0f, 0f, 0f, 0f, false, out detail))
            return false;
        if (!Matches("weapon_ssg08", Cs2ScopeStyle.Sniper, 2, 40f, 15f, 0.05f, 0.05f, 0.05f,
                1.25f, true, true, 0f, 0f, 0f, 0f, 0f, false, out detail))
            return false;
        if (!Matches("weapon_scar20", Cs2ScopeStyle.Sniper, 2, 40f, 15f, 0.05f, 0.05f, 0.05f,
                0.25f, false, true, 0f, 0f, 0f, 0f, 0f, false, out detail))
            return false;
        if (!Matches("weapon_g3sg1", Cs2ScopeStyle.Sniper, 2, 40f, 15f, 0.05f, 0.05f, 0.05f,
                0.25f, false, true, 0f, 0f, 0f, 0f, 0f, false, out detail))
            return false;

        if (Mathf.Abs(SensitivityScale(90f) - 1f) > 0.0001f ||
            Mathf.Abs(SensitivityScale(40f) - (40f / 90f)) > 0.0001f ||
            Mathf.Abs(SensitivityScale(10f) - (10f / 90f)) > 0.0001f ||
            Mathf.Abs(SensitivityScale(45f) - 0.5f) > 0.0001f ||
            Mathf.Abs(SensitivityScale(15f) - (15f / 90f)) > 0.0001f)
        {
            detail = "zoom sensitivity is not source fov / 90";
            return false;
        }

        if (Mathf.Abs(SourceHorizontalFovToVertical(90f) - 73.7398f) > 0.001f ||
            Mathf.Abs(SourceHorizontalFovToVertical(45f) - 34.5159f) > 0.001f ||
            Mathf.Abs(SourceHorizontalFovToVertical(40f) - 30.5369f) > 0.001f ||
            Mathf.Abs(SourceHorizontalFovToVertical(15f) - 11.2781f) > 0.001f ||
            Mathf.Abs(SourceHorizontalFovToVertical(10f) - 7.5083f) > 0.001f)
        {
            detail = "zoom fov was not converted from 4:3 horizontal";
            return false;
        }

        detail = null;
        return true;
    }

    private static bool Matches(string id, Cs2ScopeStyle style, int levels, float fov1, float fov2,
        float time0, float time1, float time2, float cycle, bool unzoom, bool hide,
        float pull, float put, float ironFov, float pivot, float looseness, bool green,
        out string detail)
    {
        Cs2ZoomInfo zoom;
        if (!TryGet(id, out zoom) || zoom.Style != style || zoom.ZoomLevels != levels ||
            zoom.Fov1 != fov1 || zoom.Fov2 != fov2 || zoom.ZoomTime0 != time0 ||
            zoom.ZoomTime1 != time1 || zoom.ZoomTime2 != time2 || zoom.Cycle0 != cycle ||
            zoom.Cycle1 != cycle || zoom.UnzoomAfterShot != unzoom ||
            zoom.HideViewModel != hide || zoom.IronSightPullUpSpeed != pull ||
            zoom.IronSightPutDownSpeed != put || zoom.IronSightFov != ironFov ||
            zoom.IronSightPivotForward != pivot || zoom.IronSightLooseness != looseness ||
            zoom.GreenDot != green)
        {
            detail = id + " zoom fields are not the official set";
            return false;
        }

        detail = null;
        return true;
    }

    private static Dictionary<string, Cs2ZoomInfo> Build()
    {
        Dictionary<string, Cs2ZoomInfo> weapons =
            new Dictionary<string, Cs2ZoomInfo>(StringComparer.OrdinalIgnoreCase);
        // m_nZoomFOV, m_flZoomTime, m_flCycleTime, m_bUnzoomsAfterShot,
        // m_bHideViewModelWhenZoomed, and the AUG / SG 553 iron-sight block.
        Add(weapons, "weapon_aug", Cs2ScopeStyle.Dot, 1, 45f, 90f, 0.06f, 0.1f, 0f,
            0.1f, 0.1f, false, false, 10f, 8f, 45f, 10f, 0.03f, false);
        Add(weapons, "weapon_sg556", Cs2ScopeStyle.Dot, 1, 45f, 90f, 0.06f, 0.1f, 0f,
            0.11f, 0.11f, false, false, 10f, 8f, 45f, 8f, 0.03f, false);
        Add(weapons, "weapon_awp", Cs2ScopeStyle.Sniper, 2, 40f, 10f, 0.05f, 0.05f, 0.05f,
            1.455f, 1.455f, true, true, 0f, 0f, 0f, 0f, 0f, false);
        Add(weapons, "weapon_ssg08", Cs2ScopeStyle.Sniper, 2, 40f, 15f, 0.05f, 0.05f, 0.05f,
            1.25f, 1.25f, true, true, 0f, 0f, 0f, 0f, 0f, false);
        Add(weapons, "weapon_scar20", Cs2ScopeStyle.Sniper, 2, 40f, 15f, 0.05f, 0.05f, 0.05f,
            0.25f, 0.25f, false, true, 0f, 0f, 0f, 0f, 0f, false);
        Add(weapons, "weapon_g3sg1", Cs2ScopeStyle.Sniper, 2, 40f, 15f, 0.05f, 0.05f, 0.05f,
            0.25f, 0.25f, false, true, 0f, 0f, 0f, 0f, 0f, false);
        return weapons;
    }

    private static void Add(Dictionary<string, Cs2ZoomInfo> weapons, string id, Cs2ScopeStyle style,
        int levels, float fov1, float fov2, float time0, float time1, float time2,
        float cycle0, float cycle1, bool unzoom, bool hide, float pull, float put,
        float ironFov, float pivot, float looseness, bool greenDot)
    {
        weapons.Add(id, new Cs2ZoomInfo
        {
            Id = id,
            Style = style,
            ZoomLevels = levels,
            Fov1 = fov1,
            Fov2 = fov2,
            ZoomTime0 = time0,
            ZoomTime1 = time1,
            ZoomTime2 = time2,
            Cycle0 = cycle0,
            Cycle1 = cycle1,
            UnzoomAfterShot = unzoom,
            HideViewModel = hide,
            IronSightPullUpSpeed = pull,
            IronSightPutDownSpeed = put,
            IronSightFov = ironFov,
            IronSightPivotForward = pivot,
            IronSightLooseness = looseness,
            GreenDot = greenDot
        });
    }
}
