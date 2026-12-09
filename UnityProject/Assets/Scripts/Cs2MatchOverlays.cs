using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

public enum Cs2MatchTeam
{
    Neutral,
    CounterTerrorists,
    Terrorists
}

/// <summary>A kill event from the local match.</summary>
public sealed class Cs2KillNotice
{
    public string Attacker;
    public string Victim;
    public Texture2D WeaponIcon;
    public Cs2MatchTeam AttackerTeam;
    public Cs2MatchTeam VictimTeam;
    public bool Headshot;
    public bool PenetratedSurface;
    public bool ThroughSmoke;
    public bool LocalPlayerKill;
}

/// <summary>
/// Event-driven kill feed and round result, styled to match the match HUD.
/// </summary>
[DisallowMultipleComponent]
public sealed class Cs2MatchOverlays : MonoBehaviour
{
    private const float DeathNoticeLifetime = 5f;
    private const float LocalPlayerLifetimeMultiplier = 1.5f;
    private const float DeathNoticeFadeTime = 1f;
    private const int MaxVisibleNotices = 6;

    private static readonly Color32 CtName = new Color32(149, 194, 232, 255);
    private static readonly Color32 TName = new Color32(237, 194, 98, 255);
    private static readonly Color32 MutedName = new Color32(184, 192, 194, 255);
    private static readonly Color32 White = new Color32(243, 241, 230, 255);
    private static readonly Color32 SoftWhite = new Color32(190, 197, 196, 255);

    private sealed class LiveNotice
    {
        public RectTransform Rect;
        public CanvasGroup Group;
        public Image Background;
        public float Expiry;
    }

    private readonly List<LiveNotice> notices = new List<LiveNotice>();
    private GameObject canvasObject;
    private RectTransform killContainer;
    private RectTransform roundPanel;
    private CanvasGroup roundGroup;
    private Image roundBackground;
    private Image roundLeftEdge;
    private Image roundRightEdge;
    private Image roundTopRule;
    private Text roundTitle;
    private Text roundReason;
    private float roundExpiry;
    private float roundFadeDuration;
    private Font regularFont;
    private Font boldFont;
    private Texture2D headshotIcon;
    private Texture2D penetrationIcon;
    private Texture2D smokeKillIcon;
    private Cs2Hud hud;
    private Material sceneBackdropMaterial;

    public bool IsRoundWinVisible => roundPanel != null && roundPanel.gameObject.activeSelf;
    public int VisibleKillCount => notices.Count;

    private void Awake()
    {
        regularFont = Resources.Load<Font>("Hud/Fonts/Barlow-Regular");
        boldFont = Resources.Load<Font>("Hud/Fonts/Barlow-Semibold");
        if (regularFont == null) regularFont = Resources.GetBuiltinResource<Font>("Arial.ttf");
        if (boldFont == null) boldFont = regularFont;
        headshotIcon = Resources.Load<Texture2D>(
            "HitFeedback/panorama/images/hud/deathnotice/icon_headshot");
        penetrationIcon = Resources.Load<Texture2D>(
            "HitFeedback/panorama/images/hud/deathnotice/penetrate");
        smokeKillIcon = Resources.Load<Texture2D>(
            "HitFeedback/panorama/images/hud/deathnotice/smoke_kill");
        Shader backdropShader = Resources.Load<Shader>(
            "Hud/Shaders/Cs2HudWorldBlur");
        if (backdropShader != null && backdropShader.isSupported)
            sceneBackdropMaterial = new Material(backdropShader)
            {
                name = "CS2 match overlay scene backdrop",
                hideFlags = HideFlags.HideAndDontSave
            };

        BuildCanvas();
    }

    public void AddKill(string attacker, string victim, Texture2D weaponIcon,
        Cs2MatchTeam attackerTeam = Cs2MatchTeam.Neutral,
        Cs2MatchTeam victimTeam = Cs2MatchTeam.Neutral,
        bool headshot = false, bool localPlayerKill = false,
        bool penetratedSurface = false, bool throughSmoke = false)
    {
        AddKill(new Cs2KillNotice
        {
            Attacker = attacker,
            Victim = victim,
            WeaponIcon = weaponIcon,
            AttackerTeam = attackerTeam,
            VictimTeam = victimTeam,
            Headshot = headshot,
            PenetratedSurface = penetratedSurface,
            ThroughSmoke = throughSmoke,
            LocalPlayerKill = localPlayerKill
        });
    }

    public void AddKill(Cs2KillNotice notice)
    {
        if (notice == null || string.IsNullOrEmpty(notice.Victim)) return;
        if (killContainer == null) BuildCanvas();

        while (notices.Count >= MaxVisibleNotices)
        {
            Destroy(notices[0].Rect.gameObject);
            notices.RemoveAt(0);
        }

        LiveNotice live = BuildKillNotice(notice);
        live.Expiry = Time.unscaledTime + DeathNoticeLifetime
            * (notice.LocalPlayerKill ? LocalPlayerLifetimeMultiplier : 1f);
        notices.Add(live);
        LayoutNotices();
        UpdateSceneBackdrops();
    }

    public void ShowRoundWin(Cs2MatchTeam winner, string reason = null,
        float duration = 5f)
    {
        if (roundPanel == null) BuildCanvas();
        Color accent;
        switch (winner)
        {
            case Cs2MatchTeam.CounterTerrorists:
                roundTitle.text = "COUNTER-TERRORISTS WIN";
                roundBackground.color = new Color(0.034f, 0.061f, 0.075f, 0.96f);
                accent = CtName;
                break;
            case Cs2MatchTeam.Terrorists:
                roundTitle.text = "TERRORISTS WIN";
                roundBackground.color = new Color(0.074f, 0.059f, 0.035f, 0.96f);
                accent = TName;
                break;
            default:
                roundTitle.text = "ROUND OVER";
                roundBackground.color = new Color(0.036f, 0.044f, 0.048f, 0.96f);
                accent = White;
                break;
        }

        roundLeftEdge.color = accent;
        roundRightEdge.color = accent;
        roundTopRule.color = new Color(accent.r, accent.g, accent.b, 0.5f);
        roundTitle.color = accent;
        roundReason.text = reason ?? string.Empty;
        roundPanel.gameObject.SetActive(true);
        roundGroup.alpha = 1f;
        roundFadeDuration = 0.3f;
        roundExpiry = Time.unscaledTime + Mathf.Max(0.1f, duration);
        UpdateSceneBackdrops();
    }

    public void ClearKills()
    {
        for (int i = 0; i < notices.Count; i++)
            if (notices[i].Rect != null) Destroy(notices[i].Rect.gameObject);
        notices.Clear();
    }

    public void ClearRoundWin()
    {
        roundExpiry = 0f;
        if (roundPanel != null) roundPanel.gameObject.SetActive(false);
    }

    private void Update()
    {
        UpdateSceneBackdrops();
        float now = Time.unscaledTime;
        bool removed = false;
        for (int i = notices.Count - 1; i >= 0; i--)
        {
            float remaining = notices[i].Expiry - now;
            if (remaining <= 0f)
            {
                Destroy(notices[i].Rect.gameObject);
                notices.RemoveAt(i);
                removed = true;
            }
            else
                notices[i].Group.alpha = Mathf.Clamp01(remaining /
                    DeathNoticeFadeTime);
        }
        if (removed) LayoutNotices();

        if (IsRoundWinVisible)
        {
            float remaining = roundExpiry - now;
            if (remaining <= 0f) ClearRoundWin();
            else roundGroup.alpha = Mathf.Clamp01(remaining / roundFadeDuration);
        }
    }

    private void UpdateSceneBackdrops()
    {
        if (sceneBackdropMaterial == null) return;
        if (hud == null) hud = GetComponent<Cs2Hud>();
        bool useSceneBackdrop = hud != null && hud.UsesSceneBackdrop;
        for (int i = 0; i < notices.Count; i++)
        {
            Image background = notices[i].Background;
            if (background == null) continue;
            if (useSceneBackdrop)
            {
                if (background.material != sceneBackdropMaterial)
                    background.material = sceneBackdropMaterial;
            }
            else if (background.material == sceneBackdropMaterial)
                background.material = null;
        }

        if (roundBackground == null) return;
        if (useSceneBackdrop)
        {
            if (roundBackground.material != sceneBackdropMaterial)
                roundBackground.material = sceneBackdropMaterial;
        }
        else if (roundBackground.material == sceneBackdropMaterial)
            roundBackground.material = null;

        float alpha = useSceneBackdrop ? 0.92f : 0.96f;
        if (Mathf.Approximately(roundBackground.color.a, alpha)) return;
        Color color = roundBackground.color;
        color.a = alpha;
        roundBackground.color = color;
    }

    private void OnDestroy()
    {
        if (sceneBackdropMaterial == null) return;
        if (Application.isPlaying) Destroy(sceneBackdropMaterial);
        else DestroyImmediate(sceneBackdropMaterial);
        sceneBackdropMaterial = null;
    }

    private void BuildCanvas()
    {
        if (canvasObject != null) return;
        canvasObject = new GameObject("CS2 match overlays", typeof(RectTransform),
            typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        canvasObject.transform.SetParent(transform, false);
        Canvas canvas = canvasObject.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 120;
        CanvasScaler scaler = canvasObject.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 0.5f;
        canvasObject.GetComponent<GraphicRaycaster>().enabled = false;

        RectTransform root = canvasObject.GetComponent<RectTransform>();
        killContainer = MakeRect("Kill feed", root, new Vector2(1f, 1f),
            new Vector2(-18f, -110f), new Vector2(550f, 360f),
            new Vector2(1f, 1f));
        BuildRoundPanel(root);
    }

    private LiveNotice BuildKillNotice(Cs2KillNotice notice)
    {
        RectTransform row = MakeRect("Kill notice", killContainer,
            new Vector2(1f, 1f), Vector2.zero,
            new Vector2(280f, 38f), new Vector2(1f, 1f));
        Image background = row.gameObject.AddComponent<Image>();
        background.color = notice.LocalPlayerKill
            ? new Color(0.095f, 0.075f, 0.040f, 0.94f)
            : new Color(0.025f, 0.035f, 0.040f, 0.88f);
        background.raycastTarget = false;
        CanvasGroup group = row.gameObject.AddComponent<CanvasGroup>();
        group.interactable = false;
        group.blocksRaycasts = false;

        Text attacker = MakeText("Attacker", row,
            string.IsNullOrEmpty(notice.Attacker) ? "WORLD" : notice.Attacker,
            17, boldFont, TeamNameColor(notice.AttackerTeam),
            TextAnchor.MiddleCenter);
        float attackerWidth = Mathf.Clamp(attacker.preferredWidth + 4f, 34f, 160f);
        attacker.horizontalOverflow = HorizontalWrapMode.Wrap;
        attacker.resizeTextForBestFit = true;
        attacker.resizeTextMinSize = 12;
        attacker.resizeTextMaxSize = 17;

        float weaponWidth = 28f;
        if (notice.WeaponIcon != null)
            weaponWidth = Mathf.Clamp(24f * notice.WeaponIcon.width /
                Mathf.Max(1f, notice.WeaponIcon.height), 24f, 102f);
        Text victim = MakeText("Victim", row, notice.Victim, 17,
            boldFont, TeamNameColor(notice.VictimTeam),
            TextAnchor.MiddleCenter);
        float victimWidth = Mathf.Clamp(victim.preferredWidth + 4f, 34f, 160f);
        victim.horizontalOverflow = HorizontalWrapMode.Wrap;
        victim.resizeTextForBestFit = true;
        victim.resizeTextMinSize = 12;
        victim.resizeTextMaxSize = 17;
        float indicatorWidth =
            (notice.Headshot && headshotIcon != null ? 18f : 0f) +
            (notice.PenetratedSurface && penetrationIcon != null ? 18f : 0f) +
            (notice.ThroughSmoke && smokeKillIcon != null ? 18f : 0f);
        float width = 20f + attackerWidth + 8f + weaponWidth +
            indicatorWidth + 8f + victimWidth;
        row.sizeDelta = new Vector2(width, 38f);

        float x = 10f;
        SetRect(attacker.rectTransform, new Vector2(0f, 0.5f),
            new Vector2(x + attackerWidth * 0.5f, 0f),
            new Vector2(attackerWidth, 32f));
        x += attackerWidth + 8f;

        if (notice.WeaponIcon != null)
        {
            RawImage icon = new GameObject("Weapon icon", typeof(RectTransform),
                typeof(RawImage)).GetComponent<RawImage>();
            icon.transform.SetParent(row, false);
            icon.texture = notice.WeaponIcon;
            icon.color = White;
            icon.raycastTarget = false;
            SetRect(icon.rectTransform, new Vector2(0f, 0.5f),
                new Vector2(x + weaponWidth * 0.5f, 0f),
                new Vector2(weaponWidth, 24f));
        }
        else
        {
            Text fallback = MakeText("Unknown weapon", row, "×", 20,
                regularFont, White, TextAnchor.MiddleCenter);
            SetRect(fallback.rectTransform, new Vector2(0f, 0.5f),
                new Vector2(x + weaponWidth * 0.5f, 0f),
                new Vector2(weaponWidth, 28f));
        }
        x += weaponWidth;

        if (notice.PenetratedSurface)
            x = AddKillIcon("Penetration marker", row, penetrationIcon, x);
        if (notice.ThroughSmoke)
            x = AddKillIcon("Smoke kill marker", row, smokeKillIcon, x);
        if (notice.Headshot)
            x = AddKillIcon("Headshot marker", row, headshotIcon, x);
        x += 8f;
        SetRect(victim.rectTransform, new Vector2(0f, 0.5f),
            new Vector2(x + victimWidth * 0.5f, 0f),
            new Vector2(victimWidth, 32f));

        if (notice.LocalPlayerKill)
        {
            Image border = MakeImage("Local player kill outline", row,
                TName);
            SetRect(border.rectTransform, new Vector2(0f, 0.5f),
                new Vector2(1.5f, 0f), new Vector2(3f, 38f));
            border.raycastTarget = false;
        }
        else
        {
            Image border = MakeImage("Team edge", row,
                TeamNameColor(notice.AttackerTeam));
            SetRect(border.rectTransform, new Vector2(0f, 0.5f),
                new Vector2(1f, 0f), new Vector2(2f, 38f));
            border.raycastTarget = false;
        }

        return new LiveNotice { Rect = row, Group = group,
            Background = background };
    }

    private static float AddKillIcon(string name, RectTransform row,
        Texture2D texture, float x)
    {
        if (texture == null) return x;
        const float width = 18f;
        RawImage icon = new GameObject(name, typeof(RectTransform),
            typeof(RawImage)).GetComponent<RawImage>();
        icon.transform.SetParent(row, false);
        icon.texture = texture;
        icon.color = White;
        icon.raycastTarget = false;
        SetRect(icon.rectTransform, new Vector2(0f, 0.5f),
            new Vector2(x + width * 0.5f, 0f),
            new Vector2(width, 18f));
        return x + width;
    }

    private void LayoutNotices()
    {
        for (int i = 0; i < notices.Count; i++)
            notices[i].Rect.anchoredPosition = new Vector2(0f, -i * 42f);
    }

    private void BuildRoundPanel(RectTransform root)
    {
        // The compact banner sits below the score strip and death recap.
        roundPanel = MakeRect("Round result", root,
            new Vector2(0.5f, 1f), new Vector2(0f, -330f),
            new Vector2(520f, 112f), new Vector2(0.5f, 0.5f));
        roundBackground = roundPanel.gameObject.AddComponent<Image>();
        roundBackground.raycastTarget = false;
        roundGroup = roundPanel.gameObject.AddComponent<CanvasGroup>();
        roundGroup.interactable = false;
        roundGroup.blocksRaycasts = false;
        roundLeftEdge = MakeImage("Left team edge", roundPanel, White);
        SetRect(roundLeftEdge.rectTransform, new Vector2(0f, 0.5f),
            new Vector2(2f, 0f), new Vector2(4f, 112f));
        roundLeftEdge.raycastTarget = false;
        roundRightEdge = MakeImage("Right team edge", roundPanel, White);
        SetRect(roundRightEdge.rectTransform, new Vector2(1f, 0.5f),
            new Vector2(-2f, 0f), new Vector2(4f, 112f));
        roundRightEdge.raycastTarget = false;
        roundTopRule = MakeImage("Team top rule", roundPanel, White);
        SetRect(roundTopRule.rectTransform, new Vector2(0.5f, 1f),
            new Vector2(0f, -1f), new Vector2(512f, 2f));
        roundTopRule.raycastTarget = false;
        Text eyebrow = MakeText("Result label", roundPanel, "ROUND COMPLETE",
            13, boldFont, SoftWhite, TextAnchor.MiddleCenter);
        SetRect(eyebrow.rectTransform, new Vector2(0.5f, 0.5f),
            new Vector2(0f, 36f), new Vector2(480f, 18f));
        roundTitle = MakeText("Winning team", roundPanel, string.Empty,
            30, boldFont, White, TextAnchor.MiddleCenter);
        SetRect(roundTitle.rectTransform, new Vector2(0.5f, 0.5f),
            new Vector2(0f, 3f), new Vector2(490f, 43f));
        roundReason = MakeText("Round reason", roundPanel, string.Empty,
            15, regularFont, SoftWhite, TextAnchor.MiddleCenter);
        SetRect(roundReason.rectTransform, new Vector2(0.5f, 0f),
            new Vector2(0f, 18f), new Vector2(480f, 24f));
        roundReason.horizontalOverflow = HorizontalWrapMode.Wrap;
        roundReason.resizeTextForBestFit = true;
        roundReason.resizeTextMinSize = 12;
        roundReason.resizeTextMaxSize = 15;
        roundPanel.gameObject.SetActive(false);
    }

    private static Color TeamNameColor(Cs2MatchTeam team)
    {
        switch (team)
        {
            case Cs2MatchTeam.CounterTerrorists: return CtName;
            case Cs2MatchTeam.Terrorists: return TName;
            default: return MutedName;
        }
    }

    private static RectTransform MakeRect(string name, RectTransform parent,
        Vector2 anchor, Vector2 position, Vector2 size, Vector2 pivot)
    {
        RectTransform rect = new GameObject(name, typeof(RectTransform))
            .GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        rect.anchorMin = anchor;
        rect.anchorMax = anchor;
        rect.pivot = pivot;
        rect.anchoredPosition = position;
        rect.sizeDelta = size;
        return rect;
    }

    private static void SetRect(RectTransform rect, Vector2 anchor,
        Vector2 position, Vector2 size)
    {
        rect.anchorMin = anchor;
        rect.anchorMax = anchor;
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = position;
        rect.sizeDelta = size;
    }

    private static Image MakeImage(string name, RectTransform parent, Color color)
    {
        Image image = new GameObject(name, typeof(RectTransform),
            typeof(Image)).GetComponent<Image>();
        image.transform.SetParent(parent, false);
        image.color = color;
        return image;
    }

    private static Text MakeText(string name, RectTransform parent, string value,
        int size, Font font, Color color, TextAnchor alignment)
    {
        Text label = new GameObject(name, typeof(RectTransform),
            typeof(Text)).GetComponent<Text>();
        label.transform.SetParent(parent, false);
        label.text = value;
        label.font = font;
        label.fontSize = size;
        label.color = color;
        label.alignment = alignment;
        label.horizontalOverflow = HorizontalWrapMode.Overflow;
        label.verticalOverflow = VerticalWrapMode.Truncate;
        label.raycastTarget = false;
        return label;
    }
}
