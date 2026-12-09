using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// Full-screen map browser for the scenes included with the viewer.
/// Cs2GameUi owns the input state and scene transition.
/// </summary>
[DisallowMultipleComponent]
public sealed class Cs2MapSelector : MonoBehaviour
{
    private struct MapChoice
    {
        public readonly string Scene;
        public readonly string Name;
        public readonly string Location;

        public MapChoice(string scene, string name, string location)
        {
            Scene = scene;
            Name = name;
            Location = location;
        }
    }

    private sealed class Card
    {
        public Button Button;
        public Image Accent;
        public Text Status;
    }

    private static readonly MapChoice[] Maps =
    {
        new MapChoice("fy_2000", "$2000$", "CLASSIC ARENA"),
        new MapChoice("de_dust2", "DUST II", "MOROCCO"),
        new MapChoice("de_inferno", "INFERNO", "ITALY"),
        new MapChoice("de_nuke", "NUKE", "UNITED STATES")
    };

    private static readonly Color White = new Color32(240, 243, 240, 255);
    private static readonly Color Muted = new Color32(158, 168, 167, 255);
    private static readonly Color Accent = new Color32(244, 196, 99, 255);
    private static readonly Color Unavailable = new Color32(125, 132, 133, 255);

    private Font regularFont;
    private Font boldFont;
    private GameObject canvasObject;
    private RawImage scenicBackdrop;
    private AspectRatioFitter scenicFit;
    private Text footer;
    private readonly Texture2D[] scenicBackgrounds = new Texture2D[Maps.Length];
    private int defaultBackgroundIndex;
    private readonly Card[] cards = new Card[Maps.Length];
    private Button trainingButton;

    public bool IncludeTraining { get; set; } = true;

    public bool IsOpen { get; private set; }
    public event Action CloseRequested;
    public event Action<string> MapSelected;

    private void Awake()
    {
        regularFont = Resources.Load<Font>("Hud/Fonts/Barlow-Regular");
        boldFont = Resources.Load<Font>("Hud/Fonts/Barlow-Semibold");
        if (regularFont == null) regularFont = Resources.GetBuiltinResource<Font>("Arial.ttf");
        if (boldFont == null) boldFont = regularFont;

        BuildCanvas();
        SetOpen(false);
    }

    public void SetOpen(bool open)
    {
        IsOpen = open;
        if (open)
        {
            RefreshCards();
            if (trainingButton != null)
                trainingButton.gameObject.SetActive(IncludeTraining);
            if (footer != null)
                footer.text = "SELECT A MAP TO LOAD    •    1-" +
                    (IncludeTraining ? "5" : "4") +
                    " TO SELECT    •    ESC TO CLOSE";
            string currentScene = SceneManager.GetActiveScene().name;
            defaultBackgroundIndex = 1; // Dust II is the main menu's location.
            for (int i = 0; i < Maps.Length; i++)
                if (Maps[i].Scene == currentScene) defaultBackgroundIndex = i;
            ShowBackground(defaultBackgroundIndex);
        }
        if (canvasObject != null) canvasObject.SetActive(open);
    }

    private void Update()
    {
        if (!IsOpen) return;

        // The home menu clears its old selection after opening this canvas.
        // Give keyboard and controller navigation a map card to start from.
        if (EventSystem.current != null)
        {
            GameObject selected = EventSystem.current.currentSelectedGameObject;
            if (selected == null || !selected.transform.IsChildOf(canvasObject.transform))
                EventSystem.current.SetSelectedGameObject(cards[defaultBackgroundIndex].Button.gameObject);
        }

        // Number keys select a map only while this browser is open. In normal
        // play they remain dedicated to CS2 weapon slots.
        for (int i = 0; i <= Maps.Length; i++)
        {
            if (!Input.GetKeyDown((KeyCode)((int)KeyCode.Alpha1 + i)) &&
                !Input.GetKeyDown((KeyCode)((int)KeyCode.Keypad1 + i))) continue;
            if (i == Maps.Length)
            {
                if (IncludeTraining) SelectTraining();
                else continue;
            }
            else SelectMap(i);
            return;
        }
    }

    private void BuildCanvas()
    {
        canvasObject = new GameObject("CS2 Map Selector", typeof(RectTransform),
            typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        canvasObject.transform.SetParent(transform, false);
        Canvas canvas = canvasObject.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 240;
        CanvasScaler scaler = canvasObject.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 0.5f;

        RectTransform root = canvasObject.GetComponent<RectTransform>();
        scenicBackdrop = new GameObject("Selected map background", typeof(RectTransform),
            typeof(RawImage)).GetComponent<RawImage>();
        scenicBackdrop.transform.SetParent(root, false);
        scenicBackdrop.raycastTarget = false;
        Stretch(scenicBackdrop.rectTransform);
        scenicFit = scenicBackdrop.gameObject.AddComponent<AspectRatioFitter>();
        scenicFit.aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent;
        for (int i = 0; i < Maps.Length; i++)
            scenicBackgrounds[i] = Resources.Load<Texture2D>("Art/MapBackgrounds/" + Maps[i].Scene);

        Image shade = MakeImage("Full-screen dim", root,
            new Color(0.012f, 0.016f, 0.018f, 0.68f));
        Stretch(shade.rectTransform);
        shade.raycastTarget = true;

        Text eyebrow = MakeText("Section label", root, "CS2  /  LOCATIONS",
            16, boldFont, Accent, TextAnchor.MiddleLeft);
        Place(eyebrow.rectTransform, new Vector2(0.5f, 1f),
            new Vector2(0f, -73f), new Vector2(1090f, 28f));

        Text title = MakeText("Title", root, "SELECT MAP", 46, boldFont,
            White, TextAnchor.MiddleLeft);
        Place(title.rectTransform, new Vector2(0.5f, 1f),
            new Vector2(0f, -127f), new Vector2(1090f, 70f));

        Image line = MakeImage("Title underline", root,
            new Color(1f, 1f, 1f, 0.16f));
        Place(line.rectTransform, new Vector2(0.5f, 1f),
            new Vector2(0f, -176f), new Vector2(1090f, 1f));
        line.raycastTarget = false;
        Image titleAccent = MakeImage("Title accent", root, Accent);
        Place(titleAccent.rectTransform, new Vector2(0.5f, 1f),
            new Vector2(-502f, -176f), new Vector2(86f, 2f));
        titleAccent.raycastTarget = false;

        Button close = MakeButton("Close map selector", root,
            new Vector2(0.5f, 1f), new Vector2(477f, -105f),
            new Vector2(136f, 42f), new Color(0.12f, 0.15f, 0.16f, 1f));
        Text closeLabel = MakeText("Close label", close.transform, "CLOSE  [ESC]",
            17, boldFont, White, TextAnchor.MiddleCenter);
        Stretch(closeLabel.rectTransform);
        close.onClick.AddListener(() => CloseRequested?.Invoke());

        for (int i = 0; i < Maps.Length; i++)
            cards[i] = BuildCard(root, Maps[i], i);

        trainingButton = MakeButton("Training range", root,
            new Vector2(0.5f, 0f), new Vector2(0f, 147f),
            new Vector2(1090f, 76f), new Color(0.12f, 0.19f, 0.20f, 1f));
        Text trainingLabel = MakeText("Training label", trainingButton.transform,
            "5   TRAINING RANGE     •     MOVING TARGETS  /  DAMAGE STATS", 21,
            boldFont, Accent, TextAnchor.MiddleCenter);
        Stretch(trainingLabel.rectTransform);
        trainingButton.onClick.AddListener(SelectTraining);

        footer = MakeText("Map selector help", root,
            "SELECT A MAP TO LOAD    •    1-5 TO SELECT    •    ESC TO CLOSE",
            16, regularFont, Muted, TextAnchor.MiddleCenter);
        Place(footer.rectTransform, new Vector2(0.5f, 0f),
            new Vector2(0f, 54f), new Vector2(1090f, 36f));
    }

    private Card BuildCard(RectTransform root, MapChoice map, int index)
    {
        float cardWidth = Maps.Length > 3 ? 300f : 350f;
        float previewSize = cardWidth - 36f;
        float x = (index - (Maps.Length - 1) * 0.5f) * (cardWidth + 14f);
        Button button = MakeButton(map.Name + " map", root,
            new Vector2(0.5f, 0.5f), new Vector2(x, 4f),
            new Vector2(cardWidth, 550f), new Color(0.075f, 0.088f, 0.093f, 1f));
        button.onClick.AddListener(() => SelectMap(index));
        EventTrigger focus = button.gameObject.AddComponent<EventTrigger>();
        AddBackgroundTrigger(focus, EventTriggerType.PointerEnter, index);
        AddBackgroundTrigger(focus, EventTriggerType.Select, index);
        RectTransform card = button.transform as RectTransform;

        Image accent = MakeImage("Map accent", card, Accent);
        Place(accent.rectTransform, new Vector2(0.5f, 1f),
            new Vector2(0f, -1f), new Vector2(cardWidth, 2f));
        accent.raycastTarget = false;

        Image previewFrame = MakeImage("Map preview frame", card,
            new Color(0.025f, 0.032f, 0.034f, 1f));
        Place(previewFrame.rectTransform, new Vector2(0.5f, 0.5f),
            new Vector2(0f, 85f), new Vector2(previewSize, previewSize));
        previewFrame.raycastTarget = false;

        RawImage preview = new GameObject("Official map overview", typeof(RectTransform),
            typeof(RawImage)).GetComponent<RawImage>();
        preview.transform.SetParent(card, false);
        preview.texture = Resources.Load<Texture2D>("Hud/Maps/" + map.Scene);
        preview.color = preview.texture == null
            ? new Color(1f, 1f, 1f, 0f) : new Color(0.94f, 0.95f, 0.94f, 1f);
        preview.raycastTarget = false;
        Place(preview.rectTransform, new Vector2(0.5f, 0.5f),
            new Vector2(0f, 85f), new Vector2(previewSize - 8f, previewSize - 8f));

        Text shortcut = MakeText("Keyboard number", card, (index + 1).ToString(),
            20, boldFont, Accent, TextAnchor.MiddleCenter);
        Place(shortcut.rectTransform, new Vector2(0f, 1f),
            new Vector2(43f, -40f), new Vector2(50f, 30f));
        shortcut.raycastTarget = false;

        Text location = MakeText("Map location", card, map.Location,
            15, boldFont, White, TextAnchor.MiddleRight);
        Place(location.rectTransform, new Vector2(1f, 1f),
            new Vector2(-80f, -40f), new Vector2(120f, 30f));

        Text name = MakeText("Map name", card, map.Name,
            34, boldFont, White, TextAnchor.MiddleLeft);
        Place(name.rectTransform, new Vector2(0.5f, 0.5f),
            new Vector2(0f, -142f), new Vector2(cardWidth - 40f, 50f));

        Image divider = MakeImage("Map details divider", card,
            new Color(1f, 1f, 1f, 0.13f));
        Place(divider.rectTransform, new Vector2(0.5f, 0.5f),
            new Vector2(0f, -180f), new Vector2(cardWidth - 40f, 1f));
        divider.raycastTarget = false;

        Text sceneName = MakeText("Scene name", card, map.Scene,
            17, regularFont, Muted, TextAnchor.MiddleLeft);
        Place(sceneName.rectTransform, new Vector2(0.5f, 0.5f),
            new Vector2(-65f, -220f), new Vector2(150f, 33f));
        Text status = MakeText("Map status", card, "",
            17, boldFont, Accent, TextAnchor.MiddleRight);
        Place(status.rectTransform, new Vector2(0.5f, 0.5f),
            new Vector2(75f, -220f), new Vector2(115f, 33f));

        return new Card { Button = button, Accent = accent, Status = status };
    }

    private void RefreshCards()
    {
        string currentScene = SceneManager.GetActiveScene().name;
        for (int i = 0; i < Maps.Length; i++)
        {
            bool available = Application.CanStreamedLevelBeLoaded(Maps[i].Scene);
            bool current = Maps[i].Scene == currentScene;
            cards[i].Button.interactable = available;
            cards[i].Accent.color = current ? Accent : new Color(1f, 1f, 1f, 0.12f);
            cards[i].Status.text = !available ? "UNAVAILABLE" :
                current ? "CURRENT MAP" : "OPEN MAP  →";
            cards[i].Status.color = available ? Accent : Unavailable;
        }
    }

    private void SelectMap(int index)
    {
        if (!IsOpen || index < 0 || index >= Maps.Length) return;
        if (!Application.CanStreamedLevelBeLoaded(Maps[index].Scene)) return;
        MapSelected?.Invoke(Maps[index].Scene);
    }

    private void SelectTraining()
    {
        if (!IsOpen || !IncludeTraining ||
            !Application.CanStreamedLevelBeLoaded(Cs2SceneFlow.TrainingScene))
            return;
        MapSelected?.Invoke(Cs2SceneFlow.TrainingScene);
    }

    private void ShowBackground(int index)
    {
        if (scenicBackdrop == null || index < 0 || index >= scenicBackgrounds.Length) return;
        Texture2D texture = scenicBackgrounds[index];
        scenicBackdrop.texture = texture;
        scenicBackdrop.color = texture == null ? Color.clear : Color.white;
        if (texture != null) scenicFit.aspectRatio = (float)texture.width / texture.height;
    }

    private void AddBackgroundTrigger(EventTrigger trigger, EventTriggerType type, int index)
    {
        EventTrigger.Entry entry = new EventTrigger.Entry { eventID = type };
        entry.callback.AddListener(_ => ShowBackground(index));
        trigger.triggers.Add(entry);
    }

    private static Button MakeButton(string name, Transform parent, Vector2 anchor,
        Vector2 position, Vector2 size, Color backgroundColor)
    {
        RectTransform rect = new GameObject(name, typeof(RectTransform))
            .GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        Place(rect, anchor, position, size);
        Image background = rect.gameObject.AddComponent<Image>();
        background.color = backgroundColor;
        Button button = rect.gameObject.AddComponent<Button>();
        button.targetGraphic = background;
        button.colors = new ColorBlock
        {
            normalColor = Color.white,
            highlightedColor = new Color(1.16f, 1.14f, 1.10f, 1f),
            pressedColor = new Color(0.82f, 0.78f, 0.70f, 1f),
            selectedColor = Color.white,
            disabledColor = new Color(0.58f, 0.58f, 0.58f, 1f),
            colorMultiplier = 1f,
            fadeDuration = 0.12f
        };
        return button;
    }

    private static Image MakeImage(string name, Transform parent, Color color)
    {
        RectTransform rect = new GameObject(name, typeof(RectTransform))
            .GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        Image image = rect.gameObject.AddComponent<Image>();
        image.color = color;
        return image;
    }

    private static Text MakeText(string name, Transform parent, string value, int size,
        Font font, Color color, TextAnchor alignment)
    {
        RectTransform rect = new GameObject(name, typeof(RectTransform))
            .GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        Text label = rect.gameObject.AddComponent<Text>();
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

    private static void Place(RectTransform rect, Vector2 anchor, Vector2 position,
        Vector2 size)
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
}
