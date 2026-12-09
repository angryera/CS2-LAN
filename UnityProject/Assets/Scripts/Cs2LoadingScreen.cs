using UnityEngine;
using UnityEngine.UI;

/// <summary>Map artwork and progress UI that survives a scene transition.</summary>
[DisallowMultipleComponent]
public sealed class Cs2LoadingScreen : MonoBehaviour
{
    private static readonly Color White = new Color32(240, 243, 243, 255);
    private static readonly Color Gold = new Color32(244, 196, 99, 255);
    private static readonly Color Muted = new Color32(184, 194, 194, 255);

    private GameObject canvasObject;
    private RawImage artwork;
    private AspectRatioFitter artworkFit;
    private Text title;
    private Text location;
    private Text status;
    private Text percentage;
    private RectTransform progressFill;

    public Texture BackgroundTexture => artwork != null ? artwork.texture : null;

    private void Awake()
    {
        Font regular = Resources.Load<Font>("Hud/Fonts/Barlow-Regular");
        Font bold = Resources.Load<Font>("Hud/Fonts/Barlow-Semibold");
        if (regular == null) regular = Resources.GetBuiltinResource<Font>("Arial.ttf");
        if (bold == null) bold = regular;

        canvasObject = new GameObject("Map Loading Screen", typeof(RectTransform),
            typeof(Canvas), typeof(CanvasScaler));
        canvasObject.transform.SetParent(transform, false);
        Canvas canvas = canvasObject.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 400;
        CanvasScaler scaler = canvasObject.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
        RectTransform root = canvasObject.GetComponent<RectTransform>();

        artwork = MakeRawImage("Selected map background", root);
        Stretch(artwork.rectTransform);
        artworkFit = artwork.gameObject.AddComponent<AspectRatioFitter>();
        artworkFit.aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent;

        Image dim = MakeImage("Image dim", root, new Color(0.015f, 0.022f, 0.025f, 0.43f));
        Stretch(dim.rectTransform);
        Cs2MenuGradient left = MakeGradient("Text shade", root,
            new Color(0.015f, 0.022f, 0.025f, 0.90f),
            new Color(0.015f, 0.022f, 0.025f, 0.08f), false);
        Stretch(left.rectTransform);
        Cs2MenuGradient bottom = MakeGradient("Progress shade", root,
            new Color(0.015f, 0.022f, 0.025f, 0.90f), Color.clear, true);
        bottom.rectTransform.anchorMin = Vector2.zero;
        bottom.rectTransform.anchorMax = new Vector2(1f, 0f);
        bottom.rectTransform.pivot = new Vector2(0.5f, 0f);
        bottom.rectTransform.anchoredPosition = Vector2.zero;
        bottom.rectTransform.sizeDelta = new Vector2(0f, 390f);

        Text eyebrow = MakeText("Section", root, "COUNTER-STRIKE 2  /  LOCATION",
            bold, 19, Gold);
        Place(eyebrow.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f),
            new Vector2(120f, -143f), new Vector2(900f, 38f));
        title = MakeText("Map title", root, string.Empty, bold, 83, White);
        Place(title.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f),
            new Vector2(114f, -188f), new Vector2(1050f, 120f));
        location = MakeText("Map location", root, string.Empty, regular, 25, Muted);
        Place(location.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f),
            new Vector2(120f, -307f), new Vector2(900f, 50f));

        Text heading = MakeText("Loading heading", root, "LOADING", bold, 23, White);
        Place(heading.rectTransform, Vector2.zero, Vector2.zero,
            new Vector2(120f, 209f), new Vector2(700f, 42f));
        status = MakeText("Loading status", root, string.Empty, regular, 19, Muted);
        Place(status.rectTransform, Vector2.zero, Vector2.zero,
            new Vector2(120f, 166f), new Vector2(1450f, 42f));
        RectTransform track = new GameObject("Progress track", typeof(RectTransform))
            .GetComponent<RectTransform>();
        track.SetParent(root, false);
        Place(track, Vector2.zero, Vector2.zero,
            new Vector2(120f, 142f), new Vector2(1680f, 7f));
        Image trackImage = MakeImage("Track", track, new Color(1f, 1f, 1f, 0.28f));
        Stretch(trackImage.rectTransform);
        Image fillImage = MakeImage("Fill", track, Gold);
        progressFill = fillImage.rectTransform;
        Stretch(progressFill);
        percentage = MakeText("Percentage", root, "0%", bold, 19, Gold);
        percentage.alignment = TextAnchor.MiddleRight;
        Place(percentage.rectTransform, new Vector2(1f, 0f), new Vector2(1f, 0f),
            new Vector2(-120f, 197f), new Vector2(260f, 42f));
        canvasObject.SetActive(false);
    }

    public void Show(string scene, string label)
    {
        string imageScene = scene == Cs2SceneFlow.MainMenuScene ? "de_dust2" : scene;
        Texture2D image = Resources.Load<Texture2D>("Art/MapBackgrounds/" + imageScene);
        if (image == null)
            image = Resources.Load<Texture2D>("Hud/Maps/" + imageScene);
        artwork.texture = image;
        artwork.color = image == null ? Color.clear : Color.white;
        if (image != null) artworkFit.aspectRatio = (float)image.width / image.height;
        title.text = DisplayName(scene);
        location.text = Location(scene);
        status.text = label;
        SetProgress(0f);
        canvasObject.SetActive(true);
    }

    public void SetProgress(float value)
    {
        value = Mathf.Clamp01(value);
        progressFill.anchorMax = new Vector2(value, 1f);
        percentage.text = Mathf.RoundToInt(value * 100f) + "%";
    }

    public void Hide()
    {
        if (canvasObject != null) canvasObject.SetActive(false);
    }

    private static string DisplayName(string scene)
    {
        if (scene == Cs2SceneFlow.TrainingScene) return "TRAINING RANGE";
        if (scene == "fy_2000") return "$2000$";
        if (scene == "de_dust2") return "DUST II";
        if (scene == "de_inferno") return "INFERNO";
        if (scene == "de_nuke") return "NUKE";
        if (scene == Cs2SceneFlow.MainMenuScene) return "MAIN MENU";
        return scene.ToUpperInvariant();
    }

    private static string Location(string scene)
    {
        if (scene == Cs2SceneFlow.TrainingScene) return "PRACTICE / SHOOTING RANGE";
        if (scene == "fy_2000") return "CLASSIC ARENA";
        if (scene == "de_dust2") return "MOROCCO";
        if (scene == "de_inferno") return "ITALY";
        if (scene == "de_nuke") return "UNITED STATES";
        return "COUNTER-STRIKE 2";
    }

    private static RawImage MakeRawImage(string name, Transform parent)
    {
        GameObject item = new GameObject(name, typeof(RectTransform),
            typeof(CanvasRenderer), typeof(RawImage));
        item.transform.SetParent(parent, false);
        RawImage image = item.GetComponent<RawImage>();
        image.raycastTarget = false;
        return image;
    }

    private static Image MakeImage(string name, Transform parent, Color color)
    {
        GameObject item = new GameObject(name, typeof(RectTransform),
            typeof(CanvasRenderer), typeof(Image));
        item.transform.SetParent(parent, false);
        Image image = item.GetComponent<Image>();
        image.color = color;
        image.raycastTarget = false;
        return image;
    }

    private static Cs2MenuGradient MakeGradient(string name, Transform parent,
        Color start, Color end, bool vertical)
    {
        GameObject item = new GameObject(name, typeof(RectTransform),
            typeof(CanvasRenderer), typeof(Cs2MenuGradient));
        item.transform.SetParent(parent, false);
        Cs2MenuGradient shade = item.GetComponent<Cs2MenuGradient>();
        shade.StartColor = start;
        shade.EndColor = end;
        shade.Vertical = vertical;
        shade.raycastTarget = false;
        return shade;
    }

    private static Text MakeText(string name, Transform parent, string value,
        Font font, int size, Color color)
    {
        GameObject item = new GameObject(name, typeof(RectTransform),
            typeof(CanvasRenderer), typeof(Text));
        item.transform.SetParent(parent, false);
        Text text = item.GetComponent<Text>();
        text.text = value;
        text.font = font;
        text.fontSize = size;
        text.color = color;
        text.alignment = TextAnchor.MiddleLeft;
        text.raycastTarget = false;
        text.horizontalOverflow = HorizontalWrapMode.Wrap;
        text.verticalOverflow = VerticalWrapMode.Overflow;
        return text;
    }

    private static void Place(RectTransform rect, Vector2 anchor, Vector2 pivot,
        Vector2 position, Vector2 size)
    {
        rect.anchorMin = rect.anchorMax = anchor;
        rect.pivot = pivot;
        rect.anchoredPosition = position;
        rect.sizeDelta = size;
    }

    private static void Stretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
    }
}
