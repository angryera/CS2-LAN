using UnityEngine;
using UnityEngine.UI;

/// <summary>Visibility and local feedback shared by flashbangs and decoys.</summary>
public static class Cs2GrenadeUtilityEffects
{
    private const float FlashReachMeters = 20f;
    private const float DecoyHearingMeters = 25f;

    /// <summary>
    /// An intentionally approximate exposure value. Solid cover blocks the
    /// flash; facing and distance scale the remaining effect.
    /// </summary>
    public static float FlashExposure(Vector3 origin, Vector3 eye,
        Vector3 forward, Transform observerRoot)
    {
        Vector3 toFlash = origin - eye;
        float distance = toFlash.magnitude;
        if (distance > FlashReachMeters) return 0f;

        if (distance > 0.1f)
        {
            Vector3 direction = toFlash / distance;
            RaycastHit[] hits = Physics.RaycastAll(eye, direction,
                distance, Cs2LocalMatch.HitMask,
                QueryTriggerInteraction.Ignore);
            for (int i = 0; i < hits.Length; i++)
            {
                Collider blocker = hits[i].collider;
                if (blocker == null || hits[i].distance >= distance - 0.12f ||
                    (observerRoot != null &&
                     blocker.transform.IsChildOf(observerRoot))) continue;
                return 0f;
            }
        }

        float distanceFactor = 1f - Mathf.Clamp01(distance / FlashReachMeters);
        distanceFactor *= distanceFactor;
        float facing = distance > 0.1f && forward.sqrMagnitude > 0.0001f
            ? Vector3.Dot(forward.normalized, toFlash / distance) : 1f;
        float frontFactor = Mathf.InverseLerp(-0.35f, 0.75f, facing);
        float closeBackscatter = Mathf.Clamp01(1f - distance / 4f) * 0.22f;
        return Mathf.Clamp01(distanceFactor *
            Mathf.Max(frontFactor, closeBackscatter));
    }

    public static void FlashAt(Vector3 origin, bool authoritative)
    {
        if (!Application.isPlaying) return;

        FirstPersonViewer viewer = Object.FindObjectOfType<FirstPersonViewer>();
        Camera camera = viewer != null ? viewer.ViewCamera : Camera.main;
        if (camera != null && camera.isActiveAndEnabled)
        {
            Transform observer = viewer != null ? viewer.transform : camera.transform;
            float exposure = FlashExposure(origin, camera.transform.position,
                camera.transform.forward, observer);
            if (exposure > 0.03f)
            {
                Cs2FlashBlindness overlay = camera.GetComponent<Cs2FlashBlindness>();
                if (overlay == null)
                    overlay = camera.gameObject.AddComponent<Cs2FlashBlindness>();
                overlay.Present(exposure);
            }
        }

        // A LAN replica presents local blindness, while only the host's
        // authoritative projectile can change bot perception.
        if (!authoritative) return;
        Cs2Bot[] bots = Object.FindObjectsOfType<Cs2Bot>();
        for (int i = 0; i < bots.Length; i++)
            if (bots[i] != null) bots[i].ApplyFlash(origin);
    }

    public static void DecoyPulseAt(Vector3 origin, Transform thrower,
        bool authoritative)
    {
        if (!authoritative || !Application.isPlaying) return;
        Cs2Damageable source = thrower != null
            ? thrower.GetComponentInParent<Cs2Damageable>() : null;
        Cs2MatchTeam sourceTeam = source != null
            ? source.Team : Cs2MatchTeam.Neutral;
        Cs2Bot[] bots = Object.FindObjectsOfType<Cs2Bot>();
        for (int i = 0; i < bots.Length; i++)
        {
            Cs2Bot bot = bots[i];
            if (bot == null ||
                (bot.transform.position - origin).sqrMagnitude >
                DecoyHearingMeters * DecoyHearingMeters) continue;
            bot.HearDecoy(origin, sourceTeam);
        }
    }
}

/// <summary>Full-screen flash response on the local player's active camera.</summary>
[DisallowMultipleComponent]
public sealed class Cs2FlashBlindness : MonoBehaviour
{
    private Image flashImage;
    private Image washImage;
    private Image vignetteImage;
    private Image afterimageImage;
    private GameObject canvasObject;
    private float peakOpacity;
    private float peakExposure;
    private float holdUntil;
    private float fadeUntil;
    private float afterUntil;
    private static Sprite vignetteSprite;
    private static Sprite afterimageSprite;

    public float CurrentOpacity => flashImage != null ? flashImage.color.a : 0f;

    public void Present(float exposure)
    {
        exposure = Mathf.Clamp01(exposure);
        if (exposure <= 0f) return;
        if (flashImage == null) BuildCanvas();

        float now = Time.unscaledTime;
        if (now >= afterUntil) peakExposure = 0f;
        peakOpacity = Mathf.Clamp01(Mathf.Max(CurrentOpacity,
            0.11f + exposure * 0.89f));
        peakExposure = Mathf.Max(peakExposure, exposure);
        holdUntil = Mathf.Max(holdUntil, now + 0.06f + exposure * 0.72f);
        fadeUntil = Mathf.Max(fadeUntil, holdUntil + 0.50f + exposure * 2.10f);
        afterUntil = Mathf.Max(afterUntil, fadeUntil + 0.40f + exposure * 0.85f);
        SetOpacity(peakOpacity);
        SetRecovery(0f);
    }

    private void Update()
    {
        if (flashImage == null) return;
        float now = Time.unscaledTime;
        float fade = Mathf.Clamp01((fadeUntil - now) /
            Mathf.Max(0.01f, fadeUntil - holdUntil));
        float opacity = now < holdUntil ? peakOpacity :
            peakOpacity * fade * fade;
        SetOpacity(opacity);
        float afterFade = Mathf.Clamp01((afterUntil - now) /
            Mathf.Max(0.01f, afterUntil - holdUntil));
        SetRecovery(now < holdUntil ? 0f :
            afterFade * afterFade * (1f - Mathf.Clamp01(opacity)));
        if (now >= afterUntil) peakExposure = 0f;
    }

    private void BuildCanvas()
    {
        canvasObject = new GameObject("CS2 flash blindness",
            typeof(RectTransform), typeof(Canvas));
        canvasObject.transform.SetParent(transform, false);
        Canvas canvas = canvasObject.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 32000;

        GameObject imageObject = new GameObject("Flash",
            typeof(RectTransform), typeof(Image));
        imageObject.transform.SetParent(canvasObject.transform, false);
        RectTransform rect = imageObject.GetComponent<RectTransform>();
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
        flashImage = imageObject.GetComponent<Image>();
        flashImage.raycastTarget = false;
        flashImage.color = Color.clear;

        // Static, low-resolution masks supply a gentle retinal halo and
        // edge darkening without camera readback or a render feature.
        if (vignetteSprite == null)
            vignetteSprite = MakeRadialSprite(false);
        if (afterimageSprite == null)
            afterimageSprite = MakeRadialSprite(true);
        washImage = CreateLayer("Flash color recovery", null,
            new Color(1f, 0.92f, 0.78f, 0f));
        vignetteImage = CreateLayer("Flash edge veil", vignetteSprite,
            new Color(0.17f, 0.23f, 0.29f, 0f));
        afterimageImage = CreateLayer("Flash retinal glow", afterimageSprite,
            new Color(0.91f, 0.96f, 1f, 0f));
    }

    private Image CreateLayer(string label, Sprite sprite, Color tint)
    {
        GameObject go = new GameObject(label,
            typeof(RectTransform), typeof(Image));
        go.transform.SetParent(canvasObject.transform, false);
        RectTransform rect = go.GetComponent<RectTransform>();
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
        Image image = go.GetComponent<Image>();
        image.sprite = sprite;
        image.raycastTarget = false;
        image.color = tint;
        image.enabled = false;
        return image;
    }

    private static Sprite MakeRadialSprite(bool halo)
    {
        const int size = 64;
        Texture2D texture = new Texture2D(size, size, TextureFormat.RGBA32,
            false, true)
        {
            name = halo ? "Flash afterimage mask" : "Flash vignette mask",
            hideFlags = HideFlags.HideAndDontSave,
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp
        };
        Color32[] pixels = new Color32[size * size];
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float dx = (x + 0.5f) / size * 2f - 1f;
            float dy = (y + 0.5f) / size * 2f - 1f;
            float radius = Mathf.Sqrt(dx * dx + dy * dy);
            float alpha = halo
                ? Mathf.Exp(-radius * radius * 7f)
                : Mathf.SmoothStep(0f, 1f,
                    Mathf.Clamp01((radius - 0.18f) / 0.95f));
            pixels[y * size + x] = new Color32(255, 255, 255,
                (byte)Mathf.RoundToInt(alpha * 255f));
        }
        texture.SetPixels32(pixels);
        texture.Apply(false, true);
        Sprite sprite = Sprite.Create(texture, new Rect(0f, 0f, size, size),
            new Vector2(0.5f, 0.5f));
        sprite.hideFlags = HideFlags.HideAndDontSave;
        return sprite;
    }

    private void SetOpacity(float value)
    {
        Color color = Color.white;
        color.a = Mathf.Clamp01(value);
        flashImage.color = color;
        flashImage.enabled = color.a > 0.001f;
    }

    private void SetRecovery(float fade)
    {
        if (washImage == null) return;
        Color wash = washImage.color;
        wash.a = 0.12f * peakExposure * fade;
        washImage.color = wash;
        washImage.enabled = wash.a > 0.001f;
        Color veil = vignetteImage.color;
        veil.a = 0.26f * peakExposure * fade;
        vignetteImage.color = veil;
        vignetteImage.enabled = veil.a > 0.001f;
        Color glow = afterimageImage.color;
        glow.a = 0.18f * peakExposure * fade;
        afterimageImage.color = glow;
        afterimageImage.enabled = glow.a > 0.001f;
    }

    private void OnDestroy()
    {
        if (canvasObject != null) Destroy(canvasObject);
    }
}
