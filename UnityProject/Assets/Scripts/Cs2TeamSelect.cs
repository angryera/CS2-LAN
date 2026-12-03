using System;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Team selection view based on CS2's teamselectmenu Panorama layout. The
/// surrounding game UI controller owns input and decides when this view opens.
/// </summary>
[DisallowMultipleComponent]
public sealed class Cs2TeamSelect : MonoBehaviour
{
    private static readonly Color TerroristColor = new Color32(237, 194, 98, 255);
    private static readonly Color CounterTerroristColor = new Color32(149, 194, 232, 255);
    private static readonly Color White = new Color32(243, 241, 230, 255);
    private static readonly Color Muted = new Color32(184, 192, 194, 255);

    private GameObject canvasObject;
    private Texture2D terroristGradient;
    private Texture2D counterTerroristGradient;
    private Font regularFont;
    private Font boldFont;
    private Text terroristCount;
    private Text counterTerroristCount;
    private Text countdownText;
    private GameObject countdownRoot;
    private Button spectateButton;
    private Button autoButton;

    public bool IsOpen { get; private set; }
    public event Action<bool> TeamSelected;
    public event Action BackRequested;
    public event Action SpectateRequested;
    public event Action AutoSelectRequested;

    private void Awake()
    {
        regularFont = Resources.Load<Font>("Hud/Fonts/Barlow-Regular");
        boldFont = Resources.Load<Font>("Hud/Fonts/Barlow-Semibold");
        if (regularFont == null) regularFont = Resources.GetBuiltinResource<Font>("Arial.ttf");
        if (boldFont == null) boldFont = regularFont;

        terroristGradient = MakeTopGradient(new Color32(92, 74, 33, 255));
        counterTerroristGradient = MakeTopGradient(new Color32(37, 75, 105, 255));
        BuildCanvas();
        SetTeamCounts(-1, -1);
        SetJoinCountdown(-1);
        SetOpen(false);
    }

    public void SetOpen(bool open)
    {
        IsOpen = open;
        if (canvasObject != null) canvasObject.SetActive(open);
    }

    /// <summary>Pass -1 when a team count is unavailable.</summary>
    public void SetTeamCounts(int terrorists, int counterTerrorists)
    {
        if (terroristCount != null)
            terroristCount.text = terrorists < 0 ? "" : CountLabel(terrorists);
        if (counterTerroristCount != null)
            counterTerroristCount.text = counterTerrorists < 0 ? "" : CountLabel(counterTerrorists);
    }

    /// <summary>Pass -1 when there is no automatic join countdown.</summary>
    public void SetJoinCountdown(int seconds)
    {
        if (countdownRoot != null) countdownRoot.SetActive(seconds >= 0);
        if (countdownText != null && seconds >= 0) countdownText.text = seconds.ToString();
    }

    private void BuildCanvas()
    {
        canvasObject = new GameObject("CS2 Team Select", typeof(RectTransform),
            typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        canvasObject.transform.SetParent(transform, false);
        Canvas canvas = canvasObject.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 230;
        CanvasScaler scaler = canvasObject.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 0.5f;

        RectTransform root = canvasObject.GetComponent<RectTransform>();
        AddRectImage("Map backdrop shade", root, new Color(0.005f, 0.01f, 0.012f, 0.70f),
            new Vector2(0f, 0f), new Vector2(1f, 1f), Vector2.zero, Vector2.zero);

        BuildTeamButton(root, false, terroristGradient, "t_logo", "TERRORISTS",
            TerroristColor, out terroristCount);
        BuildTeamButton(root, true, counterTerroristGradient, "ct_logo",
            "COUNTER-TERRORISTS", CounterTerroristColor, out counterTerroristCount);

        AddRectImage("Team divider", root, new Color(1f, 1f, 1f, 0.22f),
            new Vector2(0.5f, 0.1f), new Vector2(0.5f, 1f),
            new Vector2(-1f, 0f), new Vector2(1f, 0f));
        Text title = NewText("Team select title", root, "CHOOSE YOUR SIDE", 19,
            boldFont, White, TextAnchor.MiddleCenter);
        AnchorTopCenter(title.rectTransform, 0f, 19f, 360f, 37f);
        AddShadow(title, new Color(0f, 0f, 0f, 0.8f));
        BuildCountdown(root);
        BuildActionBar(root);
    }

    private void BuildTeamButton(RectTransform root, bool ct, Texture2D gradient,
        string logoName, string title, Color accent, out Text count)
    {
        RectTransform panel = NewRect(ct ? "Counter-Terrorist choice" : "Terrorist choice", root);
        panel.anchorMin = new Vector2(ct ? 0.5f : 0f, 0.1f);
        panel.anchorMax = new Vector2(ct ? 1f : 0.5f, 1f);
        panel.offsetMin = panel.offsetMax = Vector2.zero;

        RawImage background = panel.gameObject.AddComponent<RawImage>();
        background.texture = gradient;
        background.color = Color.white;
        background.raycastTarget = true;
        Button button = panel.gameObject.AddComponent<Button>();
        button.targetGraphic = background;
        button.transition = Selectable.Transition.ColorTint;
        ColorBlock colors = button.colors;
        colors.normalColor = Color.white;
        colors.highlightedColor = new Color(1.2f, 1.2f, 1.2f, 1f);
        colors.pressedColor = new Color(0.7f, 0.7f, 0.7f, 1f);
        colors.selectedColor = colors.highlightedColor;
        colors.fadeDuration = 0.12f;
        button.colors = colors;
        bool selectedCt = ct;
        button.onClick.AddListener(() => TeamSelected?.Invoke(selectedCt));

        AddRectImage("Team color rule", panel, accent,
            new Vector2(0f, 1f), new Vector2(1f, 1f),
            new Vector2(0f, -3f), Vector2.zero);
        Text role = NewText("Team role", panel, ct ? "CT SIDE" : "T SIDE", 13,
            boldFont, accent, TextAnchor.MiddleCenter);
        AnchorTopCenter(role.rectTransform, 0f, 82f, 320f, 22f);

        Texture2D logo = Resources.Load<Texture2D>("Hud/Icons/" + logoName);
        if (logo != null)
        {
            RectTransform logoRect = NewRect("Team emblem", panel);
            AnchorTopCenter(logoRect, 0f, 32f, 48f, 48f);
            RawImage image = logoRect.gameObject.AddComponent<RawImage>();
            image.texture = logo;
            image.color = accent;
            image.raycastTarget = false;
        }

        Text heading = NewText("Team title", panel, title, 46, boldFont,
            White, TextAnchor.MiddleCenter);
        AnchorTopCenter(heading.rectTransform, 0f, 117f, 820f, 65f);
        heading.resizeTextForBestFit = true;
        heading.resizeTextMinSize = 29;
        heading.resizeTextMaxSize = 46;
        AddShadow(heading, new Color(0f, 0f, 0f, 0.9f));

        count = NewText("Team player count", panel, "", 17, boldFont,
            Muted, TextAnchor.UpperCenter);
        AnchorTopCenter(count.rectTransform, 0f, 187f, 400f, 30f);
        AddShadow(count, new Color(0f, 0f, 0f, 0.9f));
    }

    private void BuildCountdown(RectTransform root)
    {
        RectTransform timer = NewRect("Auto-join timer", root);
        AnchorTopCenter(timer, 0f, 67f, 72f, 64f);
        countdownRoot = timer.gameObject;
        AddRectImage("Timer background", timer, new Color(0.02f, 0.03f, 0.032f, 0.92f),
            Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
        countdownText = NewText("Remaining time", timer, "", 27, boldFont,
            White, TextAnchor.MiddleCenter);
        Stretch(countdownText.rectTransform, Vector2.zero, Vector2.one,
            Vector2.zero, Vector2.zero);
    }

    private void BuildActionBar(RectTransform root)
    {
        RectTransform bar = NewRect("Team select actions", root);
        bar.anchorMin = new Vector2(0f, 0f);
        bar.anchorMax = new Vector2(1f, 0.1f);
        bar.offsetMin = bar.offsetMax = Vector2.zero;
        AddRectImage("Actions backdrop", bar, new Color(0.018f, 0.025f, 0.027f, 0.96f),
            Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
        AddRectImage("Actions top rule", bar, new Color(1f, 1f, 1f, 0.17f),
            new Vector2(0f, 1f), new Vector2(1f, 1f),
            new Vector2(0f, -1f), Vector2.zero);
        Text instruction = NewText("Selection instruction", bar,
            "SELECT A TEAM TO JOIN", 18, boldFont, White,
            TextAnchor.MiddleLeft);
        Stretch(instruction.rectTransform, new Vector2(0f, 0.5f),
            new Vector2(0f, 0.5f), new Vector2(58f, -24f),
            new Vector2(580f, 24f));

        Button cancel = BuildFooterButton(bar, "CANCEL", 505f);
        cancel.onClick.AddListener(() => BackRequested?.Invoke());
        spectateButton = BuildFooterButton(bar, "SPECTATE", 335f);
        spectateButton.onClick.AddListener(() => SpectateRequested?.Invoke());
        autoButton = BuildFooterButton(bar, "AUTO SELECT", 165f);
        autoButton.onClick.AddListener(() => AutoSelectRequested?.Invoke());
    }

    private Button BuildFooterButton(RectTransform parent, string title, float fromRight)
    {
        RectTransform rect = NewRect(title + " button", parent);
        rect.anchorMin = rect.anchorMax = new Vector2(1f, 0.5f);
        rect.pivot = new Vector2(1f, 0.5f);
        rect.anchoredPosition = new Vector2(-fromRight, 0f);
        rect.sizeDelta = new Vector2(154f, 48f);
        Image background = rect.gameObject.AddComponent<Image>();
        background.color = new Color(1f, 1f, 1f, 0.11f);
        background.raycastTarget = true;
        Button button = rect.gameObject.AddComponent<Button>();
        button.targetGraphic = background;
        ColorBlock colors = button.colors;
        colors.normalColor = Color.white;
        colors.highlightedColor = new Color(1.32f, 1.28f, 1.18f, 1f);
        colors.pressedColor = new Color(0.7f, 0.7f, 0.7f, 1f);
        colors.fadeDuration = 0.1f;
        button.colors = colors;
        Text label = NewText(title + " label", rect, title, 16,
            boldFont, White, TextAnchor.MiddleCenter);
        Stretch(label.rectTransform, Vector2.zero, Vector2.one,
            Vector2.zero, Vector2.zero);
        return button;
    }

    private static string CountLabel(int count)
    {
        return count + (count == 1 ? " PLAYER" : " PLAYERS");
    }

    private static RectTransform NewRect(string name, Transform parent)
    {
        GameObject gameObject = new GameObject(name, typeof(RectTransform));
        RectTransform rect = gameObject.GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        return rect;
    }

    private static Image AddRectImage(string name, Transform parent, Color color,
        Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin, Vector2 offsetMax)
    {
        RectTransform rect = NewRect(name, parent);
        Stretch(rect, anchorMin, anchorMax, offsetMin, offsetMax);
        Image image = rect.gameObject.AddComponent<Image>();
        image.color = color;
        image.raycastTarget = false;
        return image;
    }

    private static Text NewText(string name, Transform parent, string value,
        int size, Font font, Color color, TextAnchor alignment)
    {
        RectTransform rect = NewRect(name, parent);
        Text text = rect.gameObject.AddComponent<Text>();
        text.font = font;
        text.fontSize = size;
        text.text = value;
        text.color = color;
        text.alignment = alignment;
        text.supportRichText = false;
        text.raycastTarget = false;
        text.horizontalOverflow = HorizontalWrapMode.Wrap;
        text.verticalOverflow = VerticalWrapMode.Truncate;
        return text;
    }

    private static void AddShadow(Text text, Color color)
    {
        Shadow shadow = text.gameObject.AddComponent<Shadow>();
        shadow.effectColor = color;
        shadow.effectDistance = new Vector2(1f, -2f);
    }

    private static void Stretch(RectTransform rect, Vector2 min, Vector2 max,
        Vector2 minOffset, Vector2 maxOffset)
    {
        rect.anchorMin = min;
        rect.anchorMax = max;
        rect.offsetMin = minOffset;
        rect.offsetMax = maxOffset;
    }

    private static void AnchorTopCenter(RectTransform rect, float x, float y,
        float width, float height)
    {
        rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 1f);
        rect.pivot = new Vector2(0.5f, 1f);
        rect.anchoredPosition = new Vector2(x, -y);
        rect.sizeDelta = new Vector2(width, height);
    }

    private static Texture2D MakeTopGradient(Color32 topColor)
    {
        Texture2D texture = new Texture2D(2, 256, TextureFormat.RGBA32, false);
        texture.name = "Team select panel gradient";
        texture.wrapMode = TextureWrapMode.Clamp;
        texture.filterMode = FilterMode.Bilinear;
        Color32[] pixels = new Color32[512];
        Color baseColor = new Color(0.025f, 0.035f, 0.038f, 0.96f);
        Color teamColor = new Color(topColor.r / 255f, topColor.g / 255f,
            topColor.b / 255f, 0.98f);
        for (int y = 0; y < 256; y++)
        {
            float progress = y / 255f;
            Color32 pixel = Color.Lerp(baseColor, teamColor,
                progress * progress * 0.58f);
            pixels[y * 2] = pixel;
            pixels[y * 2 + 1] = pixel;
        }
        texture.SetPixels32(pixels);
        texture.Apply();
        return texture;
    }

    private void OnDestroy()
    {
        if (canvasObject != null) Destroy(canvasObject);
        if (terroristGradient != null) Destroy(terroristGradient);
        if (counterTerroristGradient != null) Destroy(counterTerroristGradient);
    }
}
