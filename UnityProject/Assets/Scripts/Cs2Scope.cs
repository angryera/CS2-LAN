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

        currentSourceFov = Mathf.Lerp(fovFrom, fovTo, zoomElapsed / zoomDuration);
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
        if (scope.CurrentSourceFov <= 45f || scope.CurrentSourceFov >= 88f)
        {
            detail = "AUG zoom ignored its 0.1s zoom-in. fov=" + scope.CurrentSourceFov.ToString("0.00");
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
/// The sniper mask and the rifle ring are generated here; no material or shader asset.
/// </summary>
[DisallowMultipleComponent]
public sealed class Cs2Scope : MonoBehaviour
{
    private readonly Cs2ScopeController state = new Cs2ScopeController();
    private Canvas canvas;
    private RectTransform sniperRoot;
    private RectTransform dotRoot;
    private RectTransform sniperWindow;
    private RectTransform[] sniperBars;
    private RawImage dotImage;
    private Texture2D sniperTexture;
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
        bool show = state.OverlayVisible;
        if (canvas.enabled != show) canvas.enabled = show;
        if (!show) return;

        bool sniper = state.Style == Cs2ScopeStyle.Sniper;
        if (sniperRoot.gameObject.activeSelf != sniper) sniperRoot.gameObject.SetActive(sniper);
        if (dotRoot.gameObject.activeSelf != !sniper) dotRoot.gameObject.SetActive(!sniper);
        if (sniper) LayoutSniper();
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
        DestroyTexture(sniperTexture);
    }

    private void RefreshZoomVolume()
    {
        if (zoomAudio != null)
            zoomAudio.volume = Cs2AudioSettings.EffectsVolume;
    }

    private void BuildOverlay()
    {
        sniperTexture = BuildSniperScope(1024);
        Texture2D officialDot = Resources.Load<Texture2D>("Scopes/scope_dot");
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
        sniperBars = new RectTransform[4];
        for (int i = 0; i < 4; i++)
            sniperBars[i] = NewImage("Scope mask " + i, sniperRoot, null, Color.black).rectTransform;
        sniperWindow = NewRawImage("Scope glass", sniperRoot, sniperTexture, Color.white).rectTransform;

        dotRoot = NewRect("Dot scope", root);
        Stretch(dotRoot);
        // scope.vmat is additive, intensity 6, using the white dot texture. No tint.
        dotImage = NewRawImage("Scope dot", dotRoot, officialDot, Color.white);
        dotImage.rectTransform.sizeDelta = new Vector2(96f, 96f);
        dotRoot.gameObject.SetActive(false);
    }

    private void LayoutSniper()
    {
        Rect area = sniperRoot.rect;
        float width = area.width;
        float height = area.height;
        if (width < 2f || height < 2f) return;
        float diameter = Mathf.Min(height * 0.78f, width * 0.62f);
        float cover = Mathf.Max(0f, diameter - 4f);
        float side = Mathf.Max(0f, (width - cover) * 0.5f);
        float vert = Mathf.Max(0f, (height - cover) * 0.5f);
        Place(sniperBars[0], -width * 0.5f + side * 0.5f, 0f, side, height);
        Place(sniperBars[1], width * 0.5f - side * 0.5f, 0f, side, height);
        Place(sniperBars[2], 0f, height * 0.5f - vert * 0.5f, width, vert);
        Place(sniperBars[3], 0f, -height * 0.5f + vert * 0.5f, width, vert);
        Place(sniperWindow, 0f, 0f, diameter, diameter);
        sniperWindow.SetAsLastSibling();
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

    // panorama/images/hud/scope/scope_lens_tga.vtex_c is the real sniper plate,
    // but it lives in pak01_118.vpk, which is not in the local archives.
    private static Texture2D BuildSniperScope(int size)
    {
        Texture2D texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
        texture.name = "CS2 sniper scope";
        texture.wrapMode = TextureWrapMode.Clamp;
        texture.filterMode = FilterMode.Bilinear;
        Color32[] pixels = new Color32[size * size];
        float center = (size - 1) * 0.5f;
        float radius = size * 0.5f - 2.5f;
        float gap = size * 0.014f;
        float reach = radius - 6f;
        float step = size * 0.07f;
        float line = 2.4f;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = x - center;
                float dy = y - center;
                float dist = Mathf.Sqrt(dx * dx + dy * dy);
                byte alpha = 0;
                if (dist >= radius)
                    alpha = 255;
                else if (dist >= radius - 1.5f)
                    alpha = (byte)(Mathf.Clamp01((dist - (radius - 1.5f)) / 1.5f) * 255f);
                else
                {
                    float ax = Mathf.Abs(dx);
                    float ay = Mathf.Abs(dy);
                    bool cross = (ay <= line && ax >= gap && ax <= reach) ||
                        (ax <= line && ay >= gap && ay <= reach);
                    if (cross || RangeTick(ax, ay, gap, reach, step, line) ||
                        RangeTick(ay, ax, gap, reach, step, line))
                        alpha = 255;
                }
                pixels[y * size + x] = new Color32(0, 0, 0, alpha);
            }
        }
        texture.SetPixels32(pixels);
        texture.Apply(false, true);
        return texture;
    }

    private static bool RangeTick(float along, float across, float gap, float reach,
        float step, float line)
    {
        if (along < gap + step * 0.5f || along > reach || across <= line) return false;
        float n = Mathf.Round((along - gap) / step);
        if (n < 1f) return false;
        float at = gap + n * step;
        if (Mathf.Abs(along - at) > 1.8f) return false;
        float length = Mathf.Repeat(n, 4f) < 0.5f ? step * 0.42f : step * 0.22f;
        return across <= length;
    }

    private static void DestroyTexture(Texture2D texture)
    {
        if (texture == null) return;
        if (Application.isPlaying) Destroy(texture);
        else DestroyImmediate(texture);
    }
}
