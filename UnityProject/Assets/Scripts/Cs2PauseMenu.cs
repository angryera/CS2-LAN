using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// In-game menu modeled on CS2's Panorama pause navbar. The scoreboard is a
/// separate overlay and can be placed between this menu's two canvas layers.
/// </summary>
[DisallowMultipleComponent]
public sealed class Cs2PauseMenu : MonoBehaviour
{
    public event Action ResumeRequested;
    public event Action SwitchTeamsRequested;
    public event Action MapSelectionRequested;
    public event Action LanRequested;
    public event Action SettingsRequested;
    public event Action MainMenuRequested;
    public event Action<int, int> BotCountsChanged;
    public event Action QuitRequested;

    public bool IsOpen { get; private set; }

    private GameObject backdropCanvas;
    private GameObject navigationCanvas;
    private Font menuFont;
    private Text teammatesLabel;
    private Text opponentsLabel;
    private GameObject botControls;
    private int teammateBots = 0;
    private int opponentBots = 3;

    private static readonly Color32 MenuWhite = new Color32(240, 243, 240, 255);
    private static readonly Color32 DisabledGrey = new Color32(119, 123, 123, 255);
    private static readonly Color32 Gold = new Color32(244, 196, 99, 255);
    private static readonly Color32 CtBlue = new Color32(150, 200, 250, 255);
    private static readonly Color32 Muted = new Color32(160, 169, 169, 255);
    private static readonly Color32 Panel = new Color32(17, 22, 24, 242);

    private void Awake()
    {
        menuFont = Resources.Load<Font>("Hud/Fonts/Barlow-Semibold");
        if (menuFont == null) menuFont = Resources.GetBuiltinResource<Font>("Arial.ttf");

        EnsureEventSystem();
        BuildBackdrop();
        BuildNavigation();
        SetOpen(false);
    }

    public void SetOpen(bool open)
    {
        IsOpen = open;
        if (backdropCanvas != null) backdropCanvas.SetActive(open);
        if (navigationCanvas != null) navigationCanvas.SetActive(open);
    }

    public void SetBotCounts(int teammates, int opponents)
    {
        teammateBots = Mathf.Clamp(teammates, 0, 9);
        opponentBots = Mathf.Clamp(opponents, 1, 10);
        if (teammatesLabel != null) teammatesLabel.text = "ALLIES  " + teammateBots;
        if (opponentsLabel != null) opponentsLabel.text = "ENEMIES  " + opponentBots;
    }

    public void SetBotControlsVisible(bool visible)
    {
        if (botControls != null && botControls.activeSelf != visible)
            botControls.SetActive(visible);
    }

    private void BuildBackdrop()
    {
        backdropCanvas = MakeCanvas("CS2 pause background", 200, false);
        RectTransform root = backdropCanvas.GetComponent<RectTransform>();
        Image dim = MakeImage("Game dim", root, new Color(0.012f, 0.016f, 0.018f, 0.60f));
        dim.rectTransform.anchorMin = Vector2.zero;
        dim.rectTransform.anchorMax = Vector2.one;
        dim.rectTransform.offsetMin = Vector2.zero;
        dim.rectTransform.offsetMax = Vector2.zero;
        dim.raycastTarget = false;
    }

    private void BuildNavigation()
    {
        navigationCanvas = MakeCanvas("CS2 pause navigation", 220, true);
        RectTransform root = navigationCanvas.GetComponent<RectTransform>();

        Text section = MakeText("Pause section", root, "MATCH MENU", 18,
            menuFont, Gold, TextAnchor.MiddleLeft);
        SetRect(section.rectTransform, new Vector2(0.5f, 1f),
            new Vector2(-470f, -76f), new Vector2(200f, 28f));
        Text hint = MakeText("Resume hint", root, "ESC  RESUME GAME", 15,
            menuFont, Muted, TextAnchor.MiddleRight);
        SetRect(hint.rectTransform, new Vector2(0.5f, 1f),
            new Vector2(475f, -76f), new Vector2(190f, 28f));

        // Keep the match visible beneath the compact Panorama-style navbar.
        const float barWidth = 1136f;
        RectTransform bar = MakeRect("Pause navbar", root,
            new Vector2(0.5f, 1f), new Vector2(0f, -128f),
            new Vector2(barWidth, 64f));
        Image barBackground = MakeImage("Navbar backing", bar, Panel);
        Stretch(barBackground.rectTransform);
        barBackground.raycastTarget = false;
        Image upperLine = MakeImage("Top hairline", bar, new Color(1f, 1f, 1f, 0.15f));
        SetRect(upperLine.rectTransform, new Vector2(0.5f, 1f),
            Vector2.zero, new Vector2(barWidth, 1f));
        upperLine.raycastTarget = false;
        Image lowerLine = MakeImage("Bottom hairline", bar, new Color(1f, 1f, 1f, 0.10f));
        SetRect(lowerLine.rectTransform, new Vector2(0.5f, 0f),
            Vector2.zero, new Vector2(barWidth, 1f));
        lowerLine.raycastTarget = false;

        float x = -barWidth * 0.5f;
        x = MakeNavButton(bar, x, 222f, "RESUME GAME", "pause_resume", true,
            () => { if (ResumeRequested != null) ResumeRequested(); });
        x = MakeNavButton(bar, x, 244f, "SWITCH TEAMS", "pause_switch", true,
            () => { if (SwitchTeamsRequested != null) SwitchTeamsRequested(); });
        x = MakeNavButton(bar, x, 139f, "VOTE", "pause_vote", false, null);
        x = MakeNavButton(bar, x, 265f, "REPORT SERVER", "pause_report", false, null);
        MakeNavButton(bar, x, 266f, "EXIT GAME", "pause_leave", true,
            () => { if (QuitRequested != null) QuitRequested(); });

        // Application navigation sits below the scoreboard and bot controls.
        Button mapsButton = MakeSmallButton(root, "VIEWER MAPS",
            new Vector2(0.5f, 0f), new Vector2(148f, 35f),
            new Vector2(196f, 36f));
        mapsButton.onClick.AddListener(() => MapSelectionRequested?.Invoke());

        Button settingsButton = MakeSmallButton(root, "SETTINGS",
            new Vector2(0.5f, 0f), new Vector2(-444f, 35f),
            new Vector2(196f, 36f));
        settingsButton.onClick.AddListener(() => SettingsRequested?.Invoke());
        Button lanButton = MakeSmallButton(root, "LAN MATCH",
            new Vector2(0.5f, 0f), new Vector2(-148f, 35f),
            new Vector2(196f, 36f));
        lanButton.onClick.AddListener(() => LanRequested?.Invoke());
        Button mainMenuButton = MakeSmallButton(root, "MAIN MENU",
            new Vector2(0.5f, 0f), new Vector2(444f, 35f),
            new Vector2(196f, 36f));
        mainMenuButton.interactable = Application.CanStreamedLevelBeLoaded("MainMenu");
        if (!mainMenuButton.interactable)
            mainMenuButton.GetComponentInChildren<Text>().color = DisabledGrey;
        mainMenuButton.onClick.AddListener(() => MainMenuRequested?.Invoke());
        Image footerRule = MakeImage("Footer rule", root,
            new Color(1f, 1f, 1f, 0.12f));
        SetRect(footerRule.rectTransform, new Vector2(0.5f, 0f),
            new Vector2(0f, 76f), new Vector2(barWidth, 1f));
        footerRule.raycastTarget = false;
        // Keep bot controls below a full 5v5 scoreboard instead of covering
        // its map and team headers.
        RectTransform botRow = MakeRect("Bot counts", root,
            new Vector2(0.5f, 0f), new Vector2(0f, 117f),
            new Vector2(740f, 64f));
        botControls = botRow.gameObject;
        Image botBackground = MakeImage("Bot controls backing", botRow, Panel);
        Stretch(botBackground.rectTransform);
        botBackground.raycastTarget = false;
        Image divider = MakeImage("Team control divider", botRow,
            new Color(1f, 1f, 1f, 0.12f));
        SetRect(divider.rectTransform, new Vector2(0.5f, 0.5f),
            Vector2.zero, new Vector2(1f, 44f));
        divider.raycastTarget = false;
        Image allyMarker = MakeImage("Allies marker", botRow, CtBlue);
        SetRect(allyMarker.rectTransform, new Vector2(0f, 0.5f),
            new Vector2(2f, 0f), new Vector2(3f, 42f));
        allyMarker.raycastTarget = false;
        Image enemyMarker = MakeImage("Enemies marker", botRow, Gold);
        SetRect(enemyMarker.rectTransform, new Vector2(0.5f, 0.5f),
            new Vector2(2f, 0f), new Vector2(3f, 42f));
        enemyMarker.raycastTarget = false;
        MakeSmallButton(botRow, "−", new Vector2(0.5f, 0.5f),
            new Vector2(-331f, 0f), new Vector2(38f, 38f)).onClick
            .AddListener(() => ChangeBotCounts(-1, 0));
        teammatesLabel = MakeText("Allied bot count", botRow, "", 18,
            menuFont, CtBlue, TextAnchor.MiddleCenter);
        SetRect(teammatesLabel.rectTransform, new Vector2(0.5f, 0.5f),
            new Vector2(-185f, 0f), new Vector2(220f, 42f));
        MakeSmallButton(botRow, "+", new Vector2(0.5f, 0.5f),
            new Vector2(-39f, 0f), new Vector2(38f, 38f)).onClick
            .AddListener(() => ChangeBotCounts(1, 0));
        MakeSmallButton(botRow, "−", new Vector2(0.5f, 0.5f),
            new Vector2(39f, 0f), new Vector2(38f, 38f)).onClick
            .AddListener(() => ChangeBotCounts(0, -1));
        opponentsLabel = MakeText("Enemy bot count", botRow, "", 18,
            menuFont, Gold, TextAnchor.MiddleCenter);
        SetRect(opponentsLabel.rectTransform, new Vector2(0.5f, 0.5f),
            new Vector2(185f, 0f), new Vector2(220f, 42f));
        MakeSmallButton(botRow, "+", new Vector2(0.5f, 0.5f),
            new Vector2(331f, 0f), new Vector2(38f, 38f)).onClick
            .AddListener(() => ChangeBotCounts(0, 1));
        SetBotCounts(teammateBots, opponentBots);
    }

    private void ChangeBotCounts(int teammatesDelta, int opponentsDelta)
    {
        int teammates = Mathf.Clamp(teammateBots + teammatesDelta, 0, 9);
        int opponents = Mathf.Clamp(opponentBots + opponentsDelta, 1, 10);
        if (teammates == teammateBots && opponents == opponentBots) return;
        SetBotCounts(teammates, opponents);
        BotCountsChanged?.Invoke(teammates, opponents);
    }

    private static float MakeNavButton(RectTransform bar, float left, float width,
        string label, string iconName, bool enabled, Action onClick)
    {
        RectTransform rect = MakeRect(label, bar,
            new Vector2(0.5f, 0.5f),
            new Vector2(left + width * 0.5f, 0f),
            new Vector2(width, 64f));
        Image background = MakeImage("Hover fill", rect, Color.white);
        Stretch(background.rectTransform);
        Button button = rect.gameObject.AddComponent<Button>();
        button.targetGraphic = background;
        button.transition = Selectable.Transition.ColorTint;
        button.colors = new ColorBlock
        {
            normalColor = new Color(1f, 1f, 1f, 0.025f),
            highlightedColor = new Color(1f, 1f, 1f, 0.18f),
            pressedColor = new Color(1f, 1f, 1f, 0.32f),
            selectedColor = new Color(1f, 1f, 1f, 0.09f),
            disabledColor = Color.clear,
            colorMultiplier = 1f,
            fadeDuration = 0.15f
        };
        button.interactable = enabled;
        if (onClick != null) button.onClick.AddListener(() => onClick());
        Image separator = MakeImage("Navigation separator", rect,
            new Color(1f, 1f, 1f, 0.09f));
        SetRect(separator.rectTransform, new Vector2(1f, 0.5f),
            Vector2.zero, new Vector2(1f, 42f));
        separator.raycastTarget = false;
        if (iconName == "pause_resume")
        {
            Image accent = MakeImage("Resume accent", rect, Gold);
            SetRect(accent.rectTransform, new Vector2(0.5f, 0f),
                new Vector2(0f, 1f), new Vector2(width, 2f));
            accent.raycastTarget = false;
        }

        Color tint = enabled ? (Color)MenuWhite : (Color)DisabledGrey;
        Texture2D texture = Resources.Load<Texture2D>("Hud/Icons/" + iconName);
        if (texture != null)
        {
            RawImage icon = new GameObject("Official CS2 icon", typeof(RectTransform),
                typeof(RawImage)).GetComponent<RawImage>();
            icon.transform.SetParent(rect, false);
            icon.texture = texture;
            icon.color = tint;
            icon.raycastTarget = false;
            SetRect(icon.rectTransform, new Vector2(0f, 0.5f),
                new Vector2(34f, 0f), new Vector2(32f, 32f));
        }

        Text title = MakeText("Button label", rect, label, 23,
            Resources.Load<Font>("Hud/Fonts/Barlow-Semibold"), tint,
            TextAnchor.MiddleLeft);
        SetRect(title.rectTransform, new Vector2(0f, 0.5f),
            new Vector2((width + 68f) * 0.5f, 0f),
            new Vector2(width - 68f, 54f));
        title.raycastTarget = false;
        return left + width;
    }

    private Button MakeSmallButton(RectTransform parent, string label,
        Vector2 anchor, Vector2 position, Vector2 size)
    {
        RectTransform rect = MakeRect(label, parent, anchor, position, size);
        Image background = MakeImage("Button backing", rect, Color.white);
        Stretch(background.rectTransform);
        Button button = rect.gameObject.AddComponent<Button>();
        button.targetGraphic = background;
        button.colors = new ColorBlock
        {
            normalColor = new Color(0.10f, 0.13f, 0.14f, 0.96f),
            highlightedColor = new Color(0.24f, 0.27f, 0.27f, 1f),
            pressedColor = new Color(0.38f, 0.34f, 0.27f, 1f),
            selectedColor = new Color(0.17f, 0.19f, 0.18f, 1f),
            disabledColor = new Color(0.1f, 0.1f, 0.1f, 0.5f),
            colorMultiplier = 1f,
            fadeDuration = 0.12f
        };
        Text title = MakeText("Map label", rect, label, 18, menuFont,
            MenuWhite, TextAnchor.MiddleCenter);
        Stretch(title.rectTransform);
        title.raycastTarget = false;
        return button;
    }

    private GameObject MakeCanvas(string name, int sortingOrder, bool raycast)
    {
        GameObject canvasObject = new GameObject(name, typeof(RectTransform),
            typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        canvasObject.transform.SetParent(transform, false);
        Canvas canvas = canvasObject.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = sortingOrder;
        CanvasScaler scaler = canvasObject.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 0.5f;
        canvasObject.GetComponent<GraphicRaycaster>().enabled = raycast;
        return canvasObject;
    }

    private static void EnsureEventSystem()
    {
        if (EventSystem.current != null) return;
        GameObject eventSystem = new GameObject("CS2 UI Event System",
            typeof(EventSystem), typeof(StandaloneInputModule));
        DontDestroyOnLoad(eventSystem);
    }

    private static RectTransform MakeRect(string name, RectTransform parent,
        Vector2 anchor, Vector2 position, Vector2 size)
    {
        RectTransform rect = new GameObject(name, typeof(RectTransform))
            .GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        SetRect(rect, anchor, position, size);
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

    private static void Stretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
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
        label.font = font != null ? font : Resources.GetBuiltinResource<Font>("Arial.ttf");
        label.fontSize = size;
        label.color = color;
        label.alignment = alignment;
        label.horizontalOverflow = HorizontalWrapMode.Overflow;
        label.verticalOverflow = VerticalWrapMode.Truncate;
        label.raycastTarget = false;
        return label;
    }
}
