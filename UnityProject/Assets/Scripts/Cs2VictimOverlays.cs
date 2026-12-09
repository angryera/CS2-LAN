using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Presents directional damage and a compact death recap for the local match.
/// The indicator keeps Panorama's ring geometry, while the recap uses the
/// same color and type hierarchy as the in-match HUD.
/// </summary>
[DisallowMultipleComponent]
public sealed class Cs2VictimOverlays : MonoBehaviour
{
    private const float DeathPanelFadeSeconds = 0.3f;
    private const int IndicatorSize = 300;
    private const int DamageFlashTextureSize = 128;
    private static readonly Color32 IndicatorColor = new Color32(237, 79, 49, 255);
    private static readonly Color32 White = new Color32(243, 241, 230, 255);
    private static readonly Color32 Muted = new Color32(184, 192, 194, 255);
    private static readonly Color32 CtBlue = new Color32(149, 194, 232, 255);
    private static readonly Color32 TGold = new Color32(237, 194, 98, 255);
    private static readonly Color32 Alert = new Color32(238, 111, 82, 255);

    [Header("Damage indicator game-code approximation")]
    [SerializeField, Min(0f)] private float indicatorHoldSeconds = 0.15f;
    [SerializeField, Min(0.01f)] private float indicatorFadeSeconds = 0.45f;
    [SerializeField, Min(0.01f)] private float damageFlashFadeSeconds = 0.42f;

    private readonly RawImage[] indicatorSegments = new RawImage[4];
    private readonly float[] indicatorHitAt = new float[4];
    private GameObject canvasObject;
    private Texture2D indicatorTexture;
    private Texture2D damageFlashTexture;
    private RawImage damageFlash;
    private float damageFlashOpacity;
    private RectTransform deathPanel;
    private CanvasGroup deathGroup;
    private Text killerName;
    private Text deathDescription;
    private Text takenText;
    private Text givenText;
    private Text weaponNameText;
    private RectTransform givenRow;
    private Image portraitFrame;
    private RawImage killerPortrait;
    private RawImage weaponImage;
    private float deathShownAt;
    private int savedGiven;
    private int savedGivenHits;

    public bool IsDeathPanelVisible => deathPanel != null && deathPanel.gameObject.activeSelf;
    public int LastIndicatorDirection { get; private set; } = -1;
    public float CurrentDamageFlashOpacity => damageFlashOpacity;

    private void Awake()
    {
        BuildCanvas();
        ResetForRound();
    }

    public void PresentDamage(Cs2DamageResult result)
    {
        if (!result.Applied || result.Victim == null || !result.Victim.IsLocalPlayer ||
            (result.HealthDamage <= 0 && result.ArmorDamage <= 0)) return;
        if (canvasObject == null) BuildCanvas();
        float damageWeight = result.HealthDamage + result.ArmorDamage * 0.5f;
        float flashOpacity = Mathf.Clamp(0.22f + damageWeight * 0.0055f,
            0.22f, 0.55f);
        damageFlashOpacity = Mathf.Max(damageFlashOpacity, flashOpacity);
        SetDamageFlashOpacity(damageFlashOpacity);
        Vector3 towardSource = -result.HitDirection;
        if (towardSource.sqrMagnitude < 0.0001f && result.Attacker != null)
            towardSource = result.Attacker.transform.position - transform.position;
        if (towardSource.sqrMagnitude < 0.0001f)
            return;
        towardSource.y = 0f;
        if (towardSource.sqrMagnitude < 0.0001f) return;
        Vector3 local = transform.InverseTransformDirection(towardSource.normalized);
        int direction = Mathf.Abs(local.x) > Mathf.Abs(local.z)
            ? (local.x > 0f ? 1 : 3) : (local.z > 0f ? 0 : 2);
        indicatorHitAt[direction] = Time.unscaledTime;
        LastIndicatorDirection = direction;
        indicatorSegments[direction].color = IndicatorColor;
    }

    public void PresentDeath(Cs2DamageResult result, Texture2D icon,
        int damageTaken, int hitsTaken, int damageGiven, int hitsGiven,
        bool showDamageGiven)
    {
        if (!result.Killed || result.Victim == null || !result.Victim.IsLocalPlayer)
            return;
        if (canvasObject == null) BuildCanvas();
        string name = result.Attacker != null &&
            !string.IsNullOrEmpty(result.Attacker.DisplayName)
            ? result.Attacker.DisplayName : "WORLD";
        Cs2WeaponCatalog.WeaponInfo weapon;
        string weaponName = Cs2WeaponCatalog.TryGet(result.WeaponId, out weapon)
            ? weapon.DisplayName : "weapon";

        killerName.text = name;
        killerName.color = result.Attacker == null ? White
            : result.Attacker.Team == Cs2MatchTeam.CounterTerrorists ? CtBlue
            : result.Attacker.Team == Cs2MatchTeam.Terrorists ? TGold : White;
        portraitFrame.color = result.Attacker == null
            ? new Color(0.11f, 0.12f, 0.12f, 0.96f)
            : result.Attacker.Team == Cs2MatchTeam.CounterTerrorists
                ? new Color(0.075f, 0.13f, 0.16f, 0.96f)
                : new Color(0.16f, 0.12f, 0.066f, 0.96f);
        deathDescription.text = result.Attacker != null
            ? "ELIMINATED YOU" : "ELIMINATED BY THE ENVIRONMENT";
        weaponNameText.text = string.IsNullOrEmpty(weaponName)
            ? "UNKNOWN" : weaponName.ToUpperInvariant();
        takenText.text = DamageText("Damage taken", damageTaken, hitsTaken);
        savedGiven = damageGiven;
        savedGivenHits = hitsGiven;
        givenText.text = DamageText("Damage given", savedGiven, savedGivenHits);
        givenRow.gameObject.SetActive(showDamageGiven);

        Texture2D portrait = Resources.Load<Texture2D>("Hud/Icons/" +
            (result.Attacker != null &&
             result.Attacker.Team == Cs2MatchTeam.CounterTerrorists
                ? "ct_logo" : "t_logo"));
        killerPortrait.texture = portrait;
        killerPortrait.color = portrait != null ? (Color)White : Color.clear;
        weaponImage.texture = icon;
        weaponImage.color = icon != null ? (Color)White : Color.clear;
        deathShownAt = Time.unscaledTime;
        deathGroup.alpha = 0f;
        deathPanel.gameObject.SetActive(true);
    }

    public void RevealDamageGiven()
    {
        if (!IsDeathPanelVisible || givenRow == null) return;
        givenText.text = DamageText("Damage given", savedGiven, savedGivenHits);
        givenRow.gameObject.SetActive(true);
    }

    public void ResetForRound()
    {
        for (int i = 0; i < indicatorSegments.Length; i++)
        {
            indicatorHitAt[i] = float.NegativeInfinity;
            if (indicatorSegments[i] != null)
                indicatorSegments[i].color = Color.clear;
        }
        LastIndicatorDirection = -1;
        damageFlashOpacity = 0f;
        SetDamageFlashOpacity(0f);
        savedGiven = savedGivenHits = 0;
        if (deathPanel != null) deathPanel.gameObject.SetActive(false);
    }

    private void Update()
    {
        float now = Time.unscaledTime;
        damageFlashOpacity = Mathf.MoveTowards(damageFlashOpacity, 0f,
            Time.unscaledDeltaTime / damageFlashFadeSeconds);
        SetDamageFlashOpacity(damageFlashOpacity);
        for (int i = 0; i < indicatorSegments.Length; i++)
        {
            if (indicatorSegments[i] == null) continue;
            float age = now - indicatorHitAt[i];
            float alpha = age <= indicatorHoldSeconds ? 1f
                : 1f - (age - indicatorHoldSeconds) / indicatorFadeSeconds;
            Color tint = IndicatorColor;
            tint.a = Mathf.Clamp01(alpha);
            indicatorSegments[i].color = tint;
        }
        if (IsDeathPanelVisible)
            deathGroup.alpha = Mathf.Clamp01((now - deathShownAt) /
                DeathPanelFadeSeconds);
    }

    private void BuildCanvas()
    {
        if (canvasObject != null) return;
        Font regular = Resources.Load<Font>("Hud/Fonts/Barlow-Regular");
        Font bold = Resources.Load<Font>("Hud/Fonts/Barlow-Semibold");
        if (regular == null) regular = Resources.GetBuiltinResource<Font>("Arial.ttf");
        if (bold == null) bold = regular;

        canvasObject = new GameObject("CS2 victim feedback", typeof(RectTransform),
            typeof(Canvas), typeof(CanvasScaler));
        canvasObject.transform.SetParent(transform, false);
        Canvas canvas = canvasObject.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 125;
        CanvasScaler scaler = canvasObject.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 0.5f;
        RectTransform root = canvasObject.GetComponent<RectTransform>();
        damageFlashTexture = BuildDamageFlashTexture();
        damageFlash = NewRaw("Damage edge flash", root, damageFlashTexture,
            new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
        damageFlash.rectTransform.anchorMin = Vector2.zero;
        damageFlash.rectTransform.anchorMax = Vector2.one;
        damageFlash.rectTransform.offsetMin = Vector2.zero;
        damageFlash.rectTransform.offsetMax = Vector2.zero;
        SetDamageFlashOpacity(0f);
        indicatorTexture = BuildIndicatorTexture();

        for (int i = 0; i < indicatorSegments.Length; i++)
        {
            RawImage segment = NewRaw("Damage " + i, root, indicatorTexture,
                new Vector2(0.5f, 0.5f), Vector2.zero,
                new Vector2(IndicatorSize, IndicatorSize));
            segment.rectTransform.localRotation = Quaternion.Euler(0f, 0f, -90f * i);
            segment.color = Color.clear;
            indicatorSegments[i] = segment;
        }

        // Keep the recap below the score strip and above the round result.
        deathPanel = NewRect("Death panel", root, new Vector2(0.5f, 1f),
            new Vector2(0f, -169f), new Vector2(620f, 176f));
        NewImage("Death panel background", deathPanel,
            new Color(0.025f, 0.035f, 0.040f, 0.96f), Vector2.zero,
            new Vector2(620f, 176f));
        NewImage("Alert rule", deathPanel, Alert,
            new Vector2(0f, 87f), new Vector2(620f, 2f));
        NewImage("Alert edge", deathPanel, Alert,
            new Vector2(-309f, 0f), new Vector2(2f, 176f));
        NewImage("Weapon well", deathPanel,
            new Color(0.055f, 0.066f, 0.070f, 0.92f),
            new Vector2(225f, -1f), new Vector2(170f, 172f));
        NewImage("Weapon separator", deathPanel,
            new Color(1f, 1f, 1f, 0.11f),
            new Vector2(139f, -1f), new Vector2(1f, 172f));
        deathGroup = deathPanel.gameObject.AddComponent<CanvasGroup>();
        deathGroup.interactable = false;
        deathGroup.blocksRaycasts = false;

        RectTransform portraitArea = NewRect("Killer avatar", deathPanel,
            new Vector2(0.5f, 0.5f), new Vector2(-258f, 20f),
            new Vector2(72f, 72f));
        portraitFrame = NewImage("Avatar background", portraitArea,
            new Color(0.11f, 0.12f, 0.12f, 0.96f), Vector2.zero,
            new Vector2(72f, 72f));
        killerPortrait = NewRaw("Killer team portrait fallback", portraitArea,
            null, new Vector2(0.5f, 0.5f), Vector2.zero,
            new Vector2(48f, 48f));

        NewText("Recap label", deathPanel, "KILLED BY", 12,
            bold, Muted, new Vector2(0.5f, 0.5f),
            new Vector2(-38f, 61f), new Vector2(320f, 17f));
        killerName = NewText("Killer name", deathPanel, string.Empty, 27,
            bold, White, new Vector2(0.5f, 0.5f),
            new Vector2(-38f, 33f), new Vector2(320f, 34f));
        killerName.resizeTextForBestFit = true;
        killerName.resizeTextMinSize = 16;
        killerName.resizeTextMaxSize = 27;
        deathDescription = NewText("Death description", deathPanel,
            string.Empty, 15, bold, Alert,
            new Vector2(0.5f, 0.5f), new Vector2(-38f, 7f),
            new Vector2(320f, 22f));

        RectTransform takenRow = NewRect("Damage taken", deathPanel,
            new Vector2(0.5f, 0.5f), new Vector2(-38f, -35f),
            new Vector2(324f, 26f));
        NewImage("Taken background", takenRow,
            new Color(0.095f, 0.050f, 0.042f, 0.92f),
            Vector2.zero, new Vector2(324f, 26f));
        NewImage("Taken edge", takenRow, Alert,
            new Vector2(-161f, 0f), new Vector2(2f, 26f));
        takenText = NewText("Damage taken text", takenRow, string.Empty, 15,
            bold, White, new Vector2(0.5f, 0.5f), Vector2.zero,
            new Vector2(306f, 26f));

        givenRow = NewRect("Damage given", deathPanel,
            new Vector2(0.5f, 0.5f), new Vector2(-38f, -67f),
            new Vector2(324f, 26f));
        NewImage("Given background", givenRow,
            new Color(0.076f, 0.067f, 0.043f, 0.92f),
            Vector2.zero, new Vector2(324f, 26f));
        NewImage("Given edge", givenRow, TGold,
            new Vector2(-161f, 0f), new Vector2(2f, 26f));
        givenText = NewText("Damage given text", givenRow, string.Empty, 15,
            bold, White, new Vector2(0.5f, 0.5f), Vector2.zero,
            new Vector2(306f, 26f));

        NewText("Weapon label", deathPanel, "WEAPON", 12, bold,
            Muted, new Vector2(0.5f, 0.5f),
            new Vector2(225f, 61f), new Vector2(145f, 18f));
        weaponImage = NewRaw("Killing weapon", deathPanel, null,
            new Vector2(0.5f, 0.5f), new Vector2(225f, 3f),
            new Vector2(140f, 76f));
        weaponNameText = NewText("Weapon name", deathPanel, string.Empty, 14,
            bold, White, new Vector2(0.5f, 0.5f),
            new Vector2(225f, -59f), new Vector2(145f, 24f));
        weaponNameText.alignment = TextAnchor.MiddleCenter;
        weaponNameText.resizeTextForBestFit = true;
        weaponNameText.resizeTextMinSize = 11;
        weaponNameText.resizeTextMaxSize = 14;
        deathPanel.gameObject.SetActive(false);
    }

    private static Texture2D BuildIndicatorTexture()
    {
        // Radial stops adapt the two white rings of huddamageindicator.vcss.
        // Panorama's wash-color supplies the actual red tint at render time.
        Texture2D texture = new Texture2D(IndicatorSize, IndicatorSize,
            TextureFormat.RGBA32, false, false);
        texture.name = "CS2 CSS damage indicator segment";
        texture.wrapMode = TextureWrapMode.Clamp;
        texture.filterMode = FilterMode.Bilinear;
        Color32[] pixels = new Color32[IndicatorSize * IndicatorSize];
        float center = (IndicatorSize - 1) * 0.5f;
        for (int y = 0; y < IndicatorSize; y++)
        for (int x = 0; x < IndicatorSize; x++)
        {
            float dx = x - center;
            float dy = y - center;
            if (dy <= 0f || Mathf.Abs(dx) > dy) continue;
            float radius = Mathf.Sqrt(dx * dx + dy * dy);
            bool innerRing = radius >= 0.862f * 147f &&
                radius <= 0.889f * 147f;
            bool outerRing = radius >= 0.920f * 147f &&
                radius <= 0.999f * 147f;
            if (innerRing || outerRing)
                pixels[y * IndicatorSize + x] = Color.white;
        }
        texture.SetPixels32(pixels);
        texture.Apply(false, true);
        return texture;
    }

    private static Texture2D BuildDamageFlashTexture()
    {
        Texture2D texture = new Texture2D(DamageFlashTextureSize,
            DamageFlashTextureSize, TextureFormat.RGBA32, false, false);
        texture.name = "Damage edge flash vignette";
        texture.wrapMode = TextureWrapMode.Clamp;
        texture.filterMode = FilterMode.Bilinear;
        Color32[] pixels = new Color32[DamageFlashTextureSize *
            DamageFlashTextureSize];
        for (int y = 0; y < DamageFlashTextureSize; y++)
        for (int x = 0; x < DamageFlashTextureSize; x++)
        {
            float horizontal = (x + 0.5f) / DamageFlashTextureSize * 2f - 1f;
            float vertical = (y + 0.5f) / DamageFlashTextureSize * 2f - 1f;
            float radius = Mathf.Sqrt(horizontal * horizontal + vertical * vertical);
            float edge = Mathf.SmoothStep(0f, 1f,
                Mathf.Clamp01((radius - 0.52f) / 0.63f));
            pixels[y * DamageFlashTextureSize + x] =
                new Color32(255, 255, 255, (byte)Mathf.RoundToInt(edge * 255f));
        }
        texture.SetPixels32(pixels);
        texture.Apply(false, true);
        return texture;
    }

    private void SetDamageFlashOpacity(float opacity)
    {
        if (damageFlash != null)
            damageFlash.color = new Color(0.72f, 0.055f, 0.025f,
                Mathf.Clamp01(opacity));
    }

    private static string DamageText(string label, int amount, int hits)
    {
        int safeHits = Mathf.Max(0, hits);
        return label + "    " + Mathf.Max(0, amount) + "  /  " + safeHits +
            (safeHits == 1 ? " HIT" : " HITS");
    }

    private static RectTransform NewRect(string name, RectTransform parent,
        Vector2 anchor, Vector2 position, Vector2 size)
    {
        RectTransform rect = new GameObject(name, typeof(RectTransform))
            .GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        rect.anchorMin = rect.anchorMax = anchor;
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = position;
        rect.sizeDelta = size;
        return rect;
    }

    private static Image NewImage(string name, RectTransform parent,
        Color color, Vector2 position, Vector2 size)
    {
        Image image = new GameObject(name, typeof(RectTransform), typeof(Image))
            .GetComponent<Image>();
        image.transform.SetParent(parent, false);
        image.rectTransform.anchorMin = image.rectTransform.anchorMax =
            new Vector2(0.5f, 0.5f);
        image.rectTransform.anchoredPosition = position;
        image.rectTransform.sizeDelta = size;
        image.color = color;
        image.raycastTarget = false;
        return image;
    }

    private static RawImage NewRaw(string name, RectTransform parent,
        Texture2D texture, Vector2 anchor, Vector2 position, Vector2 size)
    {
        RawImage image = new GameObject(name, typeof(RectTransform),
            typeof(RawImage)).GetComponent<RawImage>();
        image.transform.SetParent(parent, false);
        image.rectTransform.anchorMin = image.rectTransform.anchorMax = anchor;
        image.rectTransform.anchoredPosition = position;
        image.rectTransform.sizeDelta = size;
        image.texture = texture;
        image.raycastTarget = false;
        return image;
    }

    private static Text NewText(string name, RectTransform parent,
        string value, int size, Font font, Color color, Vector2 anchor,
        Vector2 position, Vector2 dimensions)
    {
        Text label = new GameObject(name, typeof(RectTransform), typeof(Text))
            .GetComponent<Text>();
        label.transform.SetParent(parent, false);
        label.rectTransform.anchorMin = label.rectTransform.anchorMax = anchor;
        label.rectTransform.anchoredPosition = position;
        label.rectTransform.sizeDelta = dimensions;
        label.font = font;
        label.fontSize = size;
        label.color = color;
        label.alignment = TextAnchor.MiddleLeft;
        label.horizontalOverflow = HorizontalWrapMode.Wrap;
        label.verticalOverflow = VerticalWrapMode.Truncate;
        label.raycastTarget = false;
        label.text = value;
        return label;
    }

    private void OnDestroy()
    {
        if (indicatorTexture != null) Destroy(indicatorTexture);
        if (damageFlashTexture != null) Destroy(damageFlashTexture);
        if (canvasObject != null) Destroy(canvasObject);
    }
}
