using System;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Scope state for one player. Right click cycles zoom levels. FOV, zoom time,
/// cycle, unzoom-after-shot, and hide-viewmodel come from Cs2WeaponZoomTable.
/// </summary>
public sealed class Cs2ScopeController
{
    private const float TimeSlop = 0.00001f;

    private string weaponId = string.Empty;
    private Cs2ZoomInfo profile;
    private bool hasProfile;
    private int targetLevel;
    private float currentSourceFov = Cs2WeaponZoomTable.DefaultSourceFov;
    private float fovFrom = Cs2WeaponZoomTable.DefaultSourceFov;
    private float fovTo = Cs2WeaponZoomTable.DefaultSourceFov;
    private float scopedReferenceFov = Cs2WeaponZoomTable.DefaultSourceFov;
    private bool hasScopedReference;
    private float zoomDuration;
    private float zoomElapsed;

    public string WeaponId { get { return weaponId; } }
    public int ZoomLevel { get { return targetLevel; } }
    public bool IsZoomed { get { return targetLevel > 0; } }
    public bool OverlayVisible { get { return hasProfile && targetLevel > 0; } }
    public Cs2ScopeStyle Style { get { return hasProfile ? profile.Style : Cs2ScopeStyle.None; } }
    public bool HidesViewModel { get { return OverlayVisible && profile.HideViewModel; } }
    public bool GreenDot { get { return hasProfile && profile.GreenDot; } }
    public float CurrentSourceFov { get { return currentSourceFov; } }
    public float IronSightLooseness { get { return hasProfile ? profile.IronSightLooseness : 0f; } }

    public float SensitivityScale
    {
        get { return Cs2WeaponZoomTable.SensitivityScale(currentSourceFov); }
    }

    public float AimFraction
    {
        get
        {
            if (!hasScopedReference) return 0f;
            float span = Cs2WeaponZoomTable.DefaultSourceFov - scopedReferenceFov;
            if (span <= 0.01f) return 0f;
            return Mathf.Clamp01((Cs2WeaponZoomTable.DefaultSourceFov - currentSourceFov) / span);
        }
    }

    public void SetWeapon(string id)
    {
        id = id ?? string.Empty;
        if (string.Equals(id, weaponId, StringComparison.OrdinalIgnoreCase)) return;
        float zoomOut = hasProfile ? profile.ZoomTime0 : 0.05f;
        weaponId = id;
        hasProfile = Cs2WeaponZoomTable.TryGet(id, out profile);
        if (targetLevel > 0) BeginLevel(0, zoomOut);
    }

    public bool TryCycle()
    {
        if (!hasProfile || profile.ZoomLevels < 1) return false;
        int next = targetLevel <= 0 ? 1
            : targetLevel < profile.ZoomLevels ? targetLevel + 1
            : 0;
        BeginLevel(next, DurationFor(next));
        return true;
    }

    public void Cancel()
    {
        if (targetLevel <= 0) return;
        BeginLevel(0, DurationFor(0));
    }

    public void NotifyFired()
    {
        if (!hasProfile || !profile.UnzoomAfterShot || targetLevel <= 0) return;
        BeginLevel(0, DurationFor(0));
    }

    public void Tick(float dt)
    {
        if (dt < 0f) dt = 0f;
        if (zoomDuration <= TimeSlop)
        {
            currentSourceFov = fovTo;
            return;
        }

        zoomElapsed += dt;
        if (zoomElapsed + TimeSlop >= zoomDuration)
        {
            currentSourceFov = fovTo;
            zoomDuration = 0f;
            return;
        }

        float fraction = zoomElapsed / zoomDuration;
        if (hasProfile && profile.Style == Cs2ScopeStyle.Dot)
            fraction = fraction * fraction * (3f - 2f * fraction);
        currentSourceFov = Mathf.Lerp(fovFrom, fovTo, fraction);
    }

    public static bool MatchesBehavior(out string detail)
    {
        Cs2ScopeController scope = new Cs2ScopeController();
        if (scope.TryCycle())
        {
            detail = "empty hands accepted a scope";
            return false;
        }

        scope.SetWeapon("weapon_ak47");
        if (scope.TryCycle() || scope.IsZoomed)
        {
            detail = "AK-47 accepted a scope";
            return false;
        }

        scope.SetWeapon("weapon_aug");
        if (!scope.TryCycle() || scope.ZoomLevel != 1 || scope.Style != Cs2ScopeStyle.Dot ||
            scope.HidesViewModel || scope.GreenDot)
        {
            detail = "AUG did not enter the dot scope";
            return false;
        }
        scope.Tick(0.01f);
        if (Mathf.Abs(scope.CurrentSourceFov - 88.74f) > 0.02f)
        {
            detail = "AUG zoom did not ease into its 0.1s transition. fov=" +
                scope.CurrentSourceFov.ToString("0.00");
            return false;
        }
        scope.Tick(0.04f);
        if (Mathf.Abs(scope.CurrentSourceFov - 67.5f) > 0.02f)
        {
            detail = "AUG zoom midpoint is not synchronized with the scope pose";
            return false;
        }
        scope.Tick(1f);
        if (Mathf.Abs(scope.CurrentSourceFov - 45f) > 0.001f ||
            Mathf.Abs(scope.SensitivityScale - 0.5f) > 0.001f ||
            scope.AimFraction < 0.99f)
        {
            detail = "AUG did not finish at fov 45";
            return false;
        }
        scope.NotifyFired();
        if (!scope.IsZoomed)
        {
            detail = "AUG unzoomed after a shot";
            return false;
        }
        if (!scope.TryCycle() || scope.ZoomLevel != 0)
        {
            detail = "AUG second click did not unscope";
            return false;
        }
        scope.Tick(1f);
        if (scope.IsZoomed || Mathf.Abs(scope.CurrentSourceFov - 90f) > 0.001f ||
            Mathf.Abs(scope.SensitivityScale - 1f) > 0.001f)
        {
            detail = "AUG unscope did not return fov 90";
            return false;
        }

        scope.SetWeapon("weapon_sg556");
        if (scope.GreenDot || !scope.TryCycle() || scope.ZoomLevel != 1 || scope.HidesViewModel)
        {
            detail = "SG 553 did not enter the dot scope";
            return false;
        }
        if (!scope.TryCycle() || scope.ZoomLevel != 0)
        {
            detail = "SG 553 cycled into a second zoom";
            return false;
        }

        scope.SetWeapon("weapon_awp");
        if (!scope.TryCycle() || scope.ZoomLevel != 1 || scope.Style != Cs2ScopeStyle.Sniper)
        {
            detail = "AWP did not enter the first zoom";
            return false;
        }
        scope.Tick(1f);
        if (Mathf.Abs(scope.CurrentSourceFov - 40f) > 0.001f || !scope.HidesViewModel ||
            Mathf.Abs(scope.SensitivityScale - (40f / 90f)) > 0.001f)
        {
            detail = "AWP first zoom is not fov 40";
            return false;
        }
        if (!scope.TryCycle() || scope.ZoomLevel != 2)
        {
            detail = "AWP did not enter the second zoom";
            return false;
        }
        scope.Tick(1f);
        if (Mathf.Abs(scope.CurrentSourceFov - 10f) > 0.001f ||
            Mathf.Abs(scope.SensitivityScale - (10f / 90f)) > 0.001f ||
            scope.AimFraction < 0.99f)
        {
            detail = "AWP second zoom is not fov 10";
            return false;
        }
        scope.NotifyFired();
        if (scope.IsZoomed || scope.OverlayVisible)
        {
            detail = "AWP stayed scoped after the shot";
            return false;
        }
        scope.Tick(0.01f);
        if (scope.CurrentSourceFov >= 80f)
        {
            detail = "AWP unscope skipped its zoom-out";
            return false;
        }
        scope.Tick(1f);
        if (Mathf.Abs(scope.CurrentSourceFov - 90f) > 0.001f ||
            Mathf.Abs(scope.SensitivityScale - 1f) > 0.001f)
        {
            detail = "AWP did not return the previous fov";
            return false;
        }

        if (!scope.TryCycle())
        {
            detail = "AWP did not scope again";
            return false;
        }
        scope.Tick(1f);
        scope.SetWeapon("weapon_ak47");
        if (scope.IsZoomed || scope.OverlayVisible || scope.TryCycle())
        {
            detail = "switching weapons left the scope up";
            return false;
        }
        scope.Tick(1f);
        if (Mathf.Abs(scope.CurrentSourceFov - 90f) > 0.001f)
        {
            detail = "weapon switch did not return fov 90";
            return false;
        }

        scope.SetWeapon("weapon_ssg08");
        scope.TryCycle();
        scope.Tick(1f);
        scope.TryCycle();
        scope.Tick(1f);
        if (scope.ZoomLevel != 2 || Mathf.Abs(scope.CurrentSourceFov - 15f) > 0.001f ||
            !scope.HidesViewModel)
        {
            detail = "SSG 08 second zoom is not fov 15";
            return false;
        }
        scope.NotifyFired();
        if (scope.IsZoomed)
        {
            detail = "SSG 08 stayed scoped after the shot";
            return false;
        }

        scope.SetWeapon("weapon_scar20");
        scope.TryCycle();
        scope.NotifyFired();
        if (scope.ZoomLevel != 1 || !scope.HidesViewModel)
        {
            detail = "SCAR-20 unzoomed after a shot";
            return false;
        }

        scope.SetWeapon("weapon_g3sg1");
        scope.TryCycle();
        scope.TryCycle();
        scope.NotifyFired();
        if (scope.ZoomLevel != 2 || !scope.HidesViewModel)
        {
            detail = "G3SG1 did not stay in the second zoom";
            return false;
        }
        scope.Cancel();
        if (scope.IsZoomed)
        {
            detail = "cancel left the scope up";
            return false;
        }

        detail = null;
        return true;
    }

    private float DurationFor(int level)
    {
        if (!hasProfile) return 0.05f;
        if (level <= 0) return profile.ZoomTime0;
        if (level == 1) return profile.ZoomTime1;
        return profile.ZoomTime2;
    }

    private void BeginLevel(int level, float duration)
    {
        if (hasProfile) level = Mathf.Clamp(level, 0, profile.ZoomLevels);
        else level = 0;
        targetLevel = level;
        fovFrom = currentSourceFov;
        if (level <= 0)
            fovTo = Cs2WeaponZoomTable.DefaultSourceFov;
        else
        {
            fovTo = level <= 1 ? profile.Fov1 : profile.Fov2;
            scopedReferenceFov = profile.Fov1;
            hasScopedReference = profile.Fov1 < Cs2WeaponZoomTable.DefaultSourceFov;
        }

        zoomDuration = duration < 0f ? 0f : duration;
        zoomElapsed = 0f;
        if (zoomDuration <= TimeSlop) currentSourceFov = fovTo;
    }
}

/// <summary>
/// Screen-space scope overlay. Created at play time so map scenes stay untouched.
/// Sniper optics use the extracted CS2 HUD mask, lens, and line-blur textures.
/// </summary>
[DisallowMultipleComponent]
public sealed class Cs2Scope : MonoBehaviour
{
    private readonly Cs2ScopeController state = new Cs2ScopeController();
    private Canvas canvas;
    private RectTransform sniperRoot;
    private RectTransform sniperCircle;
    private RectTransform sniperLens;
    private RectTransform sniperHorizontal;
    private RectTransform sniperVertical;
    private RectTransform sniperHorizontalBlur;
    private RectTransform sniperVerticalBlur;
    private RectTransform[] sniperBars;
    private float sniperSpread;
    private Cs2LocalMatch match;
    private FirstPersonViewer viewer;
    private AudioSource zoomAudio;
    private AudioClip sgZoomIn;
    private AudioClip sgZoomOut;
    private AudioClip ssgZoom;
    private int heardZoomLevel;

    public string WeaponId { get { return state.WeaponId; } }
    public int ZoomLevel { get { return state.ZoomLevel; } }
    public bool IsZoomed { get { return state.IsZoomed; } }
    public bool OverlayVisible { get { return state.OverlayVisible; } }
    public Cs2ScopeStyle Style { get { return state.Style; } }
    public bool HidesViewModel { get { return state.HidesViewModel; } }
    public float CurrentSourceFov { get { return state.CurrentSourceFov; } }
    public float SensitivityScale { get { return state.SensitivityScale; } }
    public float AimFraction { get { return state.AimFraction; } }
    public float IronSightLooseness { get { return state.IronSightLooseness; } }

    public void SetWeapon(string weaponId) { state.SetWeapon(weaponId); }
    public bool TryCycle() { return state.TryCycle(); }
    public void Cancel() { state.Cancel(); }
    public void NotifyFired() { state.NotifyFired(); }
    public void Tick(float dt) { state.Tick(dt); }

    private void Awake()
    {
        if (!Application.isPlaying) return;
        BuildOverlay();
        Cs2AudioSettings.VolumesChanged += RefreshZoomVolume;
    }

    private void LateUpdate()
    {
        if (!Application.isPlaying || canvas == null) return;
        PlayZoomSound();
        UpdateViewport();
        bool show = state.OverlayVisible && state.Style == Cs2ScopeStyle.Sniper;
        if (canvas.enabled != show) canvas.enabled = show;
        if (!show) return;
        LayoutSniper();
    }

    private void PlayZoomSound()
    {
        if (zoomAudio == null || state.ZoomLevel == heardZoomLevel) return;
        bool zoomingIn = state.ZoomLevel > heardZoomLevel;
        heardZoomLevel = state.ZoomLevel;
        AudioClip clip = ZoomClip(zoomingIn);
        if (clip == null) return;
        zoomAudio.PlayOneShot(clip);
    }

    private AudioClip ZoomClip(bool zoomingIn)
    {
        if (state.WeaponId == "weapon_sg556") return zoomingIn ? sgZoomIn : sgZoomOut;
        // vdata uses Weapon_SSG08.Zoom for both directions, and only zoom-in is on disk.
        if (state.WeaponId == "weapon_ssg08") return ssgZoom;
        return null;
    }

    private void OnDestroy()
    {
        Cs2AudioSettings.VolumesChanged -= RefreshZoomVolume;
    }

    private void RefreshZoomVolume()
    {
        if (zoomAudio != null)
            zoomAudio.volume = Cs2AudioSettings.EffectsVolume;
    }

    private void BuildOverlay()
    {
        Texture2D circle = Resources.Load<Texture2D>("Scopes/scope_circle");
        Texture2D lens = Resources.Load<Texture2D>("Scopes/scope_lens");
        Texture2D lineBlur = Resources.Load<Texture2D>("Scopes/scope_line_blur");
        zoomAudio = gameObject.AddComponent<AudioSource>();
        zoomAudio.playOnAwake = false;
        zoomAudio.spatialBlend = 0f;
        zoomAudio.volume = Cs2AudioSettings.EffectsVolume;
        sgZoomIn = Resources.Load<AudioClip>("Sounds/Scopes/sg556_zoom_in");
        sgZoomOut = Resources.Load<AudioClip>("Sounds/Scopes/sg556_zoom_out");
        ssgZoom = Resources.Load<AudioClip>("Sounds/Scopes/ssg08_zoom_in");

        GameObject canvasObject = new GameObject("CS2 Scope Overlay", typeof(RectTransform),
            typeof(Canvas), typeof(CanvasScaler));
        canvasObject.transform.SetParent(transform, false);
        canvas = canvasObject.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 80;
        canvas.enabled = false;
        CanvasScaler scaler = canvasObject.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 0.5f;

        RectTransform root = canvasObject.GetComponent<RectTransform>();
        sniperRoot = NewRect("Sniper scope", root);
        Stretch(sniperRoot);
        sniperLens = NewRawImage("Scope lens", sniperRoot, lens,
            new Color(1f, 1f, 1f, 200f / 255f)).rectTransform;
        sniperHorizontal = NewImage("Scope horizontal line", sniperRoot,
            null, Color.black).rectTransform;
        sniperVertical = NewImage("Scope vertical line", sniperRoot,
            null, Color.black).rectTransform;
        sniperHorizontalBlur = NewRawImage("Scope horizontal blur", sniperRoot,
            lineBlur, Color.black).rectTransform;
        sniperHorizontalBlur.localEulerAngles = new Vector3(0f, 0f, 90f);
        sniperVerticalBlur = NewRawImage("Scope vertical blur", sniperRoot,
            lineBlur, Color.black).rectTransform;
        sniperBars = new RectTransform[4];
        for (int i = 0; i < 4; i++)
            sniperBars[i] = NewImage("Scope mask " + i, sniperRoot, null, Color.black).rectTransform;
        sniperCircle = NewRawImage("Scope circular mask", sniperRoot,
            circle, Color.white).rectTransform;

    }

    private void LayoutSniper()
    {
        Rect area = sniperRoot.rect;
        float width = area.width;
        float height = area.height;
        if (width < 2f || height < 2f) return;
        // The source scope leaves one fourteenth of screen height at each
        // edge. Inaccuracy slightly closes that opening and blurs the lines.
        float excess = ScopedInaccuracy();
        float blend = 1f - Mathf.Exp(-19f * Mathf.Max(0f, Time.unscaledDeltaTime));
        sniperSpread = Mathf.Lerp(sniperSpread, excess, blend);
        float blurInset = Mathf.Min(0.22f, sniperSpread * (0.4f / 30f) * 0.04f);
        float diameter = Mathf.Min(height * (6f / 7f - blurInset), width);
        float side = Mathf.Max(0f, (width - diameter) * 0.5f);
        float vert = Mathf.Max(0f, (height - diameter) * 0.5f);
        Place(sniperLens, 0f, 0f, diameter, diameter);
        float blurWidth = Mathf.Pow(sniperSpread, 0.75f) * height / 640f;
        bool blurred = blurWidth > 1.5f;
        sniperHorizontal.gameObject.SetActive(!blurred);
        sniperVertical.gameObject.SetActive(!blurred);
        sniperHorizontalBlur.gameObject.SetActive(blurred);
        sniperVerticalBlur.gameObject.SetActive(blurred);
        Place(sniperHorizontal, 0f, 0f, width, 1f);
        Place(sniperVertical, 0f, 0f, 1f, height);
        if (blurred)
        {
            float alpha = Mathf.Clamp(Mathf.Sqrt(1.8f /
                Mathf.Max(1.8f, Mathf.Pow(sniperSpread, 0.75f))), 0.55f, 1f);
            sniperHorizontalBlur.GetComponent<RawImage>().color =
                new Color(0f, 0f, 0f, alpha);
            sniperVerticalBlur.GetComponent<RawImage>().color =
                new Color(0f, 0f, 0f, alpha);
            Place(sniperHorizontalBlur, 0f, 0f, blurWidth * 2f, width);
            Place(sniperVerticalBlur, 0f, 0f, blurWidth * 2f, height);
        }
        Place(sniperBars[0], -width * 0.5f + side * 0.5f, 0f, side, height);
        Place(sniperBars[1], width * 0.5f - side * 0.5f, 0f, side, height);
        Place(sniperBars[2], 0f, height * 0.5f - vert * 0.5f, width, vert);
        Place(sniperBars[3], 0f, -height * 0.5f + vert * 0.5f, width, vert);
        Place(sniperCircle, 0f, 0f, diameter, diameter);
    }

    private float ScopedInaccuracy()
    {
        if (match == null) match = GetComponent<Cs2LocalMatch>();
        if (match == null) return 0f;
        Cs2ShotAccuracySnapshot accuracy;
        Cs2RecoilWeapon weapon;
        if (!match.TryReadCrosshairAccuracy(state.WeaponId, out accuracy) ||
            !Cs2WeaponRecoilTable.TryGet(state.WeaponId, out weapon)) return 0f;
        float excess = Mathf.Max(0f, accuracy.Inaccuracy + accuracy.Spread -
            weapon.Stand(1) - weapon.Spread(1));
        float fov = Mathf.Max(25f, state.CurrentSourceFov);
        return Mathf.Min(100f, excess * 320f /
            Mathf.Tan(fov * Mathf.Deg2Rad * 0.5f));
    }

    private void UpdateViewport()
    {
        if (viewer == null) viewer = GetComponent<FirstPersonViewer>();
        Camera camera = viewer != null ? viewer.ViewCamera : null;
        if (camera == null) return;
        Rect pixels = camera.pixelRect;
        Vector2 min = new Vector2(pixels.xMin / Mathf.Max(1f, Screen.width),
            pixels.yMin / Mathf.Max(1f, Screen.height));
        Vector2 max = new Vector2(pixels.xMax / Mathf.Max(1f, Screen.width),
            pixels.yMax / Mathf.Max(1f, Screen.height));
        sniperRoot.anchorMin = min;
        sniperRoot.anchorMax = max;
    }

    private static void Place(RectTransform rect, float x, float y, float width, float height)
    {
        rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = new Vector2(x, y);
        rect.sizeDelta = new Vector2(width, height);
    }

    private static void Stretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
    }

    private static RectTransform NewRect(string name, Transform parent)
    {
        GameObject go = new GameObject(name, typeof(RectTransform));
        RectTransform rect = go.GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        return rect;
    }

    private static Image NewImage(string name, Transform parent, Sprite sprite, Color color)
    {
        RectTransform rect = NewRect(name, parent);
        Image image = rect.gameObject.AddComponent<Image>();
        image.sprite = sprite;
        image.color = color;
        image.raycastTarget = false;
        return image;
    }

    private static RawImage NewRawImage(string name, Transform parent, Texture texture, Color color)
    {
        RectTransform rect = NewRect(name, parent);
        RawImage image = rect.gameObject.AddComponent<RawImage>();
        image.texture = texture;
        image.color = color;
        image.raycastTarget = false;
        return image;
    }

}
