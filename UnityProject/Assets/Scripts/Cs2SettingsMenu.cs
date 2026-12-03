using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// Runtime controls, audio, display, and graphics settings for the map viewer.
/// Cs2GameUi owns opening, closing, and Escape handling.
/// </summary>
[DisallowMultipleComponent]
public sealed class Cs2SettingsMenu : MonoBehaviour
{
    private struct ResolutionChoice
    {
        public int Width;
        public int Height;

        public ResolutionChoice(int width, int height)
        {
            Width = width;
            Height = height;
        }
    }

    public const float DefaultSensitivity = 0.5f;
    public const float MinSensitivity = 0.05f;
    public const float MaxSensitivity = 10f;
    public const float DefaultViewmodelFov = 68f;
    public const float MinViewmodelFov = 54f;
    public const float MaxViewmodelFov = 68f;
    public const float DefaultViewmodelOffsetX = 2.5f;
    public const float DefaultViewmodelOffsetY = 0f;
    public const float DefaultViewmodelOffsetZ = -1.5f;
    public const float MinViewmodelOffsetX = -2.5f;
    public const float MaxViewmodelOffsetX = 2.5f;
    public const float MinViewmodelOffsetYZ = -2f;
    public const float MaxViewmodelOffsetYZ = 2f;

    private const string SensitivityKey = "Cs2Viewer.MouseSensitivity";
    private const string ViewmodelFovKey = "Cs2Viewer.ViewmodelFov";
    private const string ViewmodelOffsetXKey = "Cs2Viewer.ViewmodelOffsetX";
    private const string ViewmodelOffsetYKey = "Cs2Viewer.ViewmodelOffsetY";
    private const string ViewmodelOffsetZKey = "Cs2Viewer.ViewmodelOffsetZ";
    private const string ResolutionWidthKey = "Cs2Viewer.ResolutionWidth";
    private const string ResolutionHeightKey = "Cs2Viewer.ResolutionHeight";
    private const string FullScreenModeKey = "Cs2Viewer.FullScreenMode";

    private static readonly Color White = new Color32(240, 243, 243, 255);
    private static readonly Color Muted = new Color32(158, 170, 173, 255);
    private static readonly Color Accent = new Color32(233, 190, 92, 255);
    private static readonly Color AccentHover = new Color32(250, 212, 126, 255);
    private static readonly Color AccentPressed = new Color32(205, 160, 64, 255);
    private static readonly Color PanelColor = new Color32(16, 25, 28, 255);
    private static readonly Color RowColor = new Color32(20, 33, 37, 255);
    private static readonly Color ControlColor = new Color32(25, 40, 45, 255);
    private static readonly Color RaisedColor = new Color32(35, 54, 59, 255);
    private static readonly Color FocusColor = new Color32(46, 72, 79, 255);
    private static readonly Color DisabledColor = new Color32(47, 61, 65, 255);
    private static readonly Color TrackColor = new Color32(8, 16, 19, 255);
    private static readonly FullScreenMode[] DisplayModes =
    {
        FullScreenMode.FullScreenWindow,
        FullScreenMode.ExclusiveFullScreen,
        FullScreenMode.Windowed
    };

    private static readonly string[] DisplayModeLabels =
    {
        "Borderless (desktop size)",
        "Exclusive (changes monitor)",
        "Windowed"
    };

    private readonly List<ResolutionChoice> resolutions = new List<ResolutionChoice>();
    private static readonly string[] PageNames =
    {
        "CONTROLS", "VIEWMODEL", "AUDIO", "DISPLAY", "GRAPHICS", "CROSSHAIR"
    };
    private static readonly int[] FrameRateLimits = { 0, 60, 120, 144, 240 };
    private readonly GameObject[] pages = new GameObject[PageNames.Length];
    private readonly Image[] tabBackgrounds = new Image[PageNames.Length];
    private readonly Image[] tabMarkers = new Image[PageNames.Length];
    private readonly Text[] tabLabels = new Text[PageNames.Length];
    private int currentPage;
    private GameObject canvasObject;
    private Font regularFont;
    private Font boldFont;
    private Slider sensitivitySlider;
    private InputField sensitivityInput;
    private readonly Slider[] viewmodelSliders = new Slider[4];
    private readonly InputField[] viewmodelInputs = new InputField[4];
    private Dropdown resolutionDropdown;
    private Dropdown displayModeDropdown;
    private Dropdown frameRateDropdown;
    private Dropdown qualityDropdown;
    private readonly Slider[] audioSliders = new Slider[5];
    private readonly Text[] audioValues = new Text[5];
    private readonly Slider[] graphicSliders = new Slider[4];
    private readonly Text[] graphicValues = new Text[4];
    private Button edgeAaButton;
    private Text edgeAaValue;
    private Button vsyncButton;
    private Text vsyncValue;
    private Button applyDisplayButton;
    private Button resetAudioButton;
    private Button resetGraphicsButton;
    private Text displayStatus;
    private CrosshairSettingsPanel crosshairPanel;
    private FirstPersonViewer viewer;
    private FirstPersonViewmodel viewmodel;
    private bool updatingSensitivityUi;
    private bool updatingViewmodelUi;
    private bool updatingAudioUi;
    private bool updatingGraphicsUi;
    private bool preferencesNeedSave;
    private Coroutine displayApplyRoutine;

    public bool IsOpen { get; private set; }
    public event Action BackRequested;

    public bool TryCancelModal()
    {
        return crosshairPanel != null && crosshairPanel.TryCancelConfirmation();
    }

    private void Awake()
    {
        regularFont = Resources.Load<Font>("Hud/Fonts/Barlow-Regular");
        boldFont = Resources.Load<Font>("Hud/Fonts/Barlow-Semibold");
        if (regularFont == null) regularFont = Resources.GetBuiltinResource<Font>("Arial.ttf");
        if (boldFont == null) boldFont = regularFont;

        viewer = GetComponent<FirstPersonViewer>();
        viewmodel = GetComponent<FirstPersonViewmodel>();
        ApplySavedDisplaySettings();
        Cs2VisualSettings.ApplySavedSettings();
        BuildCanvas();
        SetOpen(false);
    }

    public void SetOpen(bool open)
    {
        if (!open && IsOpen) CrosshairPresetStore.Save();
        if (!open && IsOpen && preferencesNeedSave)
        {
            PlayerPrefs.Save();
            preferencesNeedSave = false;
        }
        IsOpen = open;
        if (open)
        {
            if (viewer == null) viewer = FindObjectOfType<FirstPersonViewer>();
            float sensitivity = viewer != null
                ? viewer.MouseSensitivity : LoadSensitivity(DefaultSensitivity);
            UpdateSensitivityUi(sensitivity);
            if (viewmodel == null) viewmodel = GetComponent<FirstPersonViewmodel>();
            UpdateViewmodelUi();
            RefreshDisplayChoices();
            RefreshAudioUi();
            RefreshGraphicsUi();
            if (crosshairPanel != null) crosshairPanel.RefreshFromStore();
        }
        if (canvasObject != null) canvasObject.SetActive(open);
        if (open) SelectKeyboardTarget(false);
        else if (canvasObject != null && EventSystem.current != null)
        {
            GameObject selected = EventSystem.current.currentSelectedGameObject;
            if (selected != null && selected.transform.IsChildOf(canvasObject.transform))
                EventSystem.current.SetSelectedGameObject(null);
        }
    }

    /// <summary>Read a saved value, falling back to the viewer's serialized value.</summary>
    public static float LoadSensitivity(float fallback)
    {
        float value = PlayerPrefs.GetFloat(SensitivityKey, fallback);
        return IsValidSensitivity(value) ? value : fallback;
    }

    public static float LoadViewmodelFov(float fallback)
    {
        float value = PlayerPrefs.GetFloat(ViewmodelFovKey, fallback);
        return IsValidViewmodelFov(value) ? value : DefaultViewmodelFov;
    }

    public static Vector3 LoadViewmodelOffset(Vector3 fallback)
    {
        float x = PlayerPrefs.GetFloat(ViewmodelOffsetXKey, fallback.x);
        float y = PlayerPrefs.GetFloat(ViewmodelOffsetYKey, fallback.y);
        float z = PlayerPrefs.GetFloat(ViewmodelOffsetZKey, fallback.z);
        return new Vector3(
            IsValidViewmodelAxis(1, x) ? x : DefaultViewmodelOffsetX,
            IsValidViewmodelAxis(2, y) ? y : DefaultViewmodelOffsetY,
            IsValidViewmodelAxis(3, z) ? z : DefaultViewmodelOffsetZ);
    }

    public static bool IsValidViewmodelFov(float value)
    {
        return IsFinite(value) && value >= MinViewmodelFov && value <= MaxViewmodelFov;
    }

    public static bool IsValidViewmodelOffset(Vector3 offset)
    {
        return IsValidViewmodelAxis(1, offset.x) &&
            IsValidViewmodelAxis(2, offset.y) &&
            IsValidViewmodelAxis(3, offset.z);
    }

    /// <summary>Restore display choices when each map scene creates its UI.</summary>
    public static void ApplySavedDisplaySettings()
    {
        if (!PlayerPrefs.HasKey(ResolutionWidthKey) ||
            !PlayerPrefs.HasKey(ResolutionHeightKey) ||
            !PlayerPrefs.HasKey(FullScreenModeKey)) return;

        int width = PlayerPrefs.GetInt(ResolutionWidthKey);
        int height = PlayerPrefs.GetInt(ResolutionHeightKey);
        int modeValue = PlayerPrefs.GetInt(FullScreenModeKey);
        if (width <= 0 || height <= 0 ||
            !Enum.IsDefined(typeof(FullScreenMode), modeValue)) return;

        FullScreenMode mode = (FullScreenMode)modeValue;
        if (Screen.width != width || Screen.height != height ||
            Screen.fullScreenMode != mode)
            Screen.SetResolution(width, height, mode);
    }

    private void BuildCanvas()
    {
        canvasObject = new GameObject("CS2 Settings", typeof(RectTransform),
            typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        canvasObject.transform.SetParent(transform, false);
        Canvas canvas = canvasObject.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 250;
        CanvasScaler scaler = canvasObject.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 0.5f;

        RectTransform root = canvasObject.GetComponent<RectTransform>();
        Image shade = MakeImage("Full-screen dim", root,
            new Color(0.012f, 0.016f, 0.018f, 0.93f));
        Stretch(shade.rectTransform);
        shade.raycastTarget = true;

        RectTransform panel = MakeRect("Settings panel", root,
            Vector2.zero, new Vector2(1160f, 830f));
        panel.anchorMin = panel.anchorMax = new Vector2(0.5f, 0.5f);
        panel.anchoredPosition = Vector2.zero;
        Image panelBackground = panel.gameObject.AddComponent<Image>();
        panelBackground.color = PanelColor;

        Image topBar = MakeImage("Accent bar", panel,
            new Color(Accent.r, Accent.g, Accent.b, 0.72f));
        Place(topBar.rectTransform, new Vector2(0.5f, 1f),
            new Vector2(0f, -1f), new Vector2(1160f, 2f));
        topBar.raycastTarget = false;

        AddText("Eyebrow", panel, "CS2  /  PREFERENCES", 16,
            boldFont, Accent, TextAnchor.MiddleLeft,
            new Vector2(0f, -36f), new Vector2(1030f, 24f),
            new Vector2(0.5f, 1f), Vector2.zero);
        AddText("Title", panel, "SETTINGS", 43, boldFont, White,
            TextAnchor.MiddleLeft, new Vector2(0f, -83f),
            new Vector2(1030f, 60f), new Vector2(0.5f, 1f),
            Vector2.zero);

        Image sidebar = MakeImage("Navigation rail", panel,
            new Color32(18, 30, 34, 255));
        Place(sidebar.rectTransform, new Vector2(0.5f, 0.5f),
            new Vector2(-430f, -27f), new Vector2(260f, 590f));
        sidebar.raycastTarget = false;
        AddText("Category heading", panel, "CATEGORIES", 13,
            boldFont, Muted, TextAnchor.MiddleLeft,
            new Vector2(-425f, 255f), new Vector2(210f, 20f));
        Image navDivider = MakeImage("Navigation divider", panel,
            new Color(1f, 1f, 1f, 0.11f));
        Place(navDivider.rectTransform, new Vector2(0.5f, 0.5f),
            new Vector2(-294f, -28f), new Vector2(1f, 590f));
        navDivider.raycastTarget = false;
        for (int i = 0; i < PageNames.Length; i++)
        {
            int page = i;
            BuildTab(panel, page, 215f - i * 57f);
            RectTransform content = MakeRect(PageNames[i] + " page", panel,
                new Vector2(130f, -20f), new Vector2(850f, 585f));
            pages[i] = content.gameObject;
        }
        AddText("Navigation hint", panel, "ESC   BACK", 13,
            regularFont, Muted, TextAnchor.MiddleLeft,
            new Vector2(-425f, -286f), new Vector2(210f, 23f));

        BuildControlsSection(pages[0].GetComponent<RectTransform>());
        BuildViewmodelSection(pages[1].GetComponent<RectTransform>());
        BuildAudioSection(pages[2].GetComponent<RectTransform>());
        BuildVideoSection(pages[3].GetComponent<RectTransform>());
        BuildGraphicsSection(pages[4].GetComponent<RectTransform>());
        crosshairPanel = pages[5].AddComponent<CrosshairSettingsPanel>();
        crosshairPanel.Initialize(pages[5].GetComponent<RectTransform>(),
            regularFont, boldFont);

        Image footerDivider = MakeImage("Footer divider", panel,
            new Color(1f, 1f, 1f, 0.11f));
        Place(footerDivider.rectTransform, new Vector2(0.5f, 0.5f),
            new Vector2(0f, -343f), new Vector2(1040f, 1f));
        footerDivider.raycastTarget = false;
        Button back = MakeButton("Back", panel, "BACK", new Vector2(-425f, -378f),
            new Vector2(210f, 48f), ControlColor);
        back.onClick.AddListener(() => BackRequested?.Invoke());

        applyDisplayButton = MakeButton("Apply display", panel, "APPLY DISPLAY",
            new Vector2(425f, -378f), new Vector2(210f, 48f), Accent);
        applyDisplayButton.onClick.AddListener(ApplyDisplayChoices);
        resetAudioButton = MakeButton("Reset audio", panel, "RESET AUDIO",
            new Vector2(425f, -378f), new Vector2(210f, 48f), ControlColor);
        resetAudioButton.onClick.AddListener(ResetAudio);
        resetGraphicsButton = MakeButton("Reset graphics", panel, "RESET GRAPHICS",
            new Vector2(425f, -378f), new Vector2(210f, 48f), ControlColor);
        resetGraphicsButton.onClick.AddListener(ResetGraphics);
        SetPage(currentPage);
    }

    private void BuildControlsSection(RectTransform panel)
    {
        AddPageHeading(panel, "CONTROLS", "Tune how the viewer responds to your mouse.");
        AddSettingRow(panel, "Sensitivity", 56f, 54f);
        AddSectionHeading(panel, "MOUSE", 118f);
        AddText("Sensitivity label", panel, "MOUSE SENSITIVITY", 20,
            boldFont, White, TextAnchor.MiddleLeft,
            new Vector2(-290f, 56f), new Vector2(245f, 34f));
        AddText("Sensitivity help", panel, "Changes take effect immediately", 15,
            regularFont, Muted, TextAnchor.MiddleLeft,
            new Vector2(-251f, 20f), new Vector2(325f, 28f));

        sensitivitySlider = BuildSlider("Sensitivity slider", panel, new Vector2(79f, 56f),
            new Vector2(370f, 32f));
        sensitivitySlider.onValueChanged.AddListener(OnSensitivitySliderChanged);

        sensitivityInput = BuildInput("Sensitivity value", "0.50", panel,
            new Vector2(350f, 56f), new Vector2(100f, 40f));
        sensitivityInput.onEndEdit.AddListener(OnSensitivityTextChanged);

        AddText("Sensitivity range", panel, "0.05  –  10.00", 14,
            regularFont, Muted, TextAnchor.MiddleRight,
            new Vector2(340f, 20f), new Vector2(135f, 24f));

        AddSectionHeading(panel, "IN GAME", -68f);
        AddText("Control hint", panel,
            "Esc opens the pause menu. F1 toggles the controls overlay.", 16,
            regularFont, Muted, TextAnchor.MiddleLeft,
            new Vector2(-65f, -124f), new Vector2(640f, 30f));
    }

    private void BuildViewmodelSection(RectTransform panel)
    {
        AddPageHeading(panel, "VIEWMODEL",
            "Position the first-person weapon without changing aim.");
        AddSectionHeading(panel, "WEAPON CAMERA", 118f);
        string[] labels =
        {
            "FOV", "OFFSET X  LEFT / RIGHT", "OFFSET Y  NEAR / FAR",
            "OFFSET Z  DOWN / UP"
        };
        for (int i = 0; i < labels.Length; i++)
        {
            int setting = i;
            float y = 55f - i * 58f;
            AddSettingRow(panel, "Viewmodel " + i, y, 51f);
            AddText("Viewmodel " + i + " label", panel, labels[i], 17,
                boldFont, White, TextAnchor.MiddleLeft,
                new Vector2(-273f, y), new Vector2(300f, 32f));
            viewmodelSliders[i] = BuildSlider("Viewmodel " + i + " slider", panel,
                new Vector2(78f, y), new Vector2(370f, 30f));
            viewmodelSliders[i].onValueChanged.AddListener(
                value => OnViewmodelSliderChanged(setting, value));
            viewmodelInputs[i] = BuildInput("Viewmodel " + i + " value", "0.00",
                panel, new Vector2(350f, y), new Vector2(100f, 38f));
            viewmodelInputs[i].onEndEdit.AddListener(
                value => OnViewmodelTextChanged(setting, value));
        }
        AddText("Viewmodel note", panel, "CS2 console values. Changes take effect immediately.", 15,
            regularFont, Muted, TextAnchor.MiddleLeft,
            new Vector2(-60f, -215f), new Vector2(700f, 26f));
    }

    private void BuildVideoSection(RectTransform panel)
    {
        AddPageHeading(panel, "DISPLAY",
            "Choose the window and how often frames are shown.");
        AddSettingRow(panel, "Resolution", 60f, 54f);
        AddSettingRow(panel, "Display mode", -5f, 54f);
        AddSettingRow(panel, "Vertical sync", -132f, 48f);
        AddSettingRow(panel, "Frame rate", -188f, 48f);
        AddSectionHeading(panel, "SCREEN", 118f);
        AddText("Resolution label", panel, "RESOLUTION", 20,
            boldFont, White, TextAnchor.MiddleLeft,
            new Vector2(-285f, 60f), new Vector2(245f, 34f));
        resolutionDropdown = BuildDropdown("Resolution", panel,
            new Vector2(154f, 60f), new Vector2(490f, 42f));

        AddText("Display mode label", panel, "DISPLAY MODE", 20,
            boldFont, White, TextAnchor.MiddleLeft,
            new Vector2(-285f, -5f), new Vector2(245f, 34f));
        displayModeDropdown = BuildDropdown("Display mode", panel,
            new Vector2(154f, -5f), new Vector2(490f, 42f));
        displayModeDropdown.ClearOptions();
        displayModeDropdown.AddOptions(new List<string>(DisplayModeLabels));
        Cs2SettingsUiStyle.RefreshDropdownHeight(displayModeDropdown);

        AddSectionHeading(panel, "FRAME PACING", -78f);
        AddText("VSync label", panel, "VERTICAL SYNC", 18,
            boldFont, White, TextAnchor.MiddleLeft,
            new Vector2(-285f, -132f), new Vector2(245f, 34f));
        vsyncButton = MakeButton("Vertical sync", panel, "ON",
            new Vector2(225f, -132f), new Vector2(345f, 40f),
            ControlColor);
        vsyncValue = vsyncButton.GetComponentInChildren<Text>();
        vsyncButton.onClick.AddListener(() =>
        {
            Cs2VisualSettings.SetVSyncEnabled(!Cs2VisualSettings.VSyncEnabled);
            preferencesNeedSave = true;
            RefreshGraphicsUi();
        });
        AddText("Frame cap label", panel, "FRAME RATE LIMIT", 18,
            boldFont, White, TextAnchor.MiddleLeft,
            new Vector2(-285f, -188f), new Vector2(245f, 34f));
        frameRateDropdown = BuildDropdown("Frame rate limit", panel,
            new Vector2(225f, -188f), new Vector2(345f, 42f));
        frameRateDropdown.ClearOptions();
        frameRateDropdown.AddOptions(new List<string>
        {
            "Unlimited", "60 FPS", "120 FPS", "144 FPS", "240 FPS"
        });
        Cs2SettingsUiStyle.RefreshDropdownHeight(frameRateDropdown);
        frameRateDropdown.onValueChanged.AddListener(OnFrameRateChanged);

        AddText("Frame pacing note", panel,
            "Frame rate limit takes effect when vertical sync is off.", 14,
            regularFont, Muted, TextAnchor.MiddleLeft,
            new Vector2(-45f, -227f), new Vector2(715f, 24f));

        displayStatus = AddText("Display status", panel,
            "Choose a resolution and display mode, then apply.", 16,
            regularFont, Muted, TextAnchor.MiddleLeft,
            new Vector2(-45f, -255f), new Vector2(715f, 34f));
    }

    private void BuildAudioSection(RectTransform panel)
    {
        AddPageHeading(panel, "AUDIO",
            "Balance the sounds you hear during a round.");
        AddSectionHeading(panel, "VOLUME", 118f);
        string[] labels =
        {
            "MASTER VOLUME", "WEAPONS", "FOOTSTEPS", "EFFECTS", "ROUND CUES"
        };
        string[] descriptions =
        {
            "All game audio", "Gunfire and weapon handling",
            "Player and bot movement", "Impacts, grenades and near misses",
            "Buy and round start cues"
        };
        for (int i = 0; i < labels.Length; i++)
        {
            int channel = i;
            float y = 59f - i * 59f;
            AddSettingRow(panel, "Audio " + i, y, 55f);
            AddText("Audio " + i + " label", panel, labels[i], 17,
                boldFont, White, TextAnchor.MiddleLeft,
                new Vector2(-270f, y + 9f), new Vector2(280f, 26f));
            AddText("Audio " + i + " help", panel, descriptions[i], 13,
                regularFont, Muted, TextAnchor.MiddleLeft,
                new Vector2(-270f, y - 14f), new Vector2(290f, 21f));
            audioSliders[i] = BuildSlider("Audio " + i + " slider", panel,
                new Vector2(77f, y), new Vector2(375f, 30f));
            audioSliders[i].onValueChanged.AddListener(
                value => OnAudioSliderChanged(channel, value));
            audioValues[i] = AddText("Audio " + i + " value", panel, "100%", 18,
                boldFont, White, TextAnchor.MiddleRight,
                new Vector2(349f, y), new Vector2(100f, 30f));
        }
        AddText("Audio note", panel, "Changes take effect immediately and are saved when you leave settings.",
            14, regularFont, Muted, TextAnchor.MiddleLeft,
            new Vector2(-40f, -254f), new Vector2(720f, 25f));
    }

    private void BuildGraphicsSection(RectTransform panel)
    {
        AddPageHeading(panel, "GRAPHICS",
            "Adjust scene quality and the final image.");
        AddSettingRow(panel, "Quality", 69f, 54f);
        AddSectionHeading(panel, "QUALITY", 124f);
        AddText("Quality label", panel, "QUALITY PRESET", 18,
            boldFont, White, TextAnchor.MiddleLeft,
            new Vector2(-270f, 69f), new Vector2(265f, 32f));
        qualityDropdown = BuildDropdown("Quality preset", panel,
            new Vector2(174f, 69f), new Vector2(445f, 42f));
        qualityDropdown.ClearOptions();
        qualityDropdown.AddOptions(new List<string>(QualitySettings.names));
        Cs2SettingsUiStyle.RefreshDropdownHeight(qualityDropdown);
        qualityDropdown.onValueChanged.AddListener(OnQualityChanged);

        AddSectionHeading(panel, "IMAGE", 8f);
        string[] labels = { "EXPOSURE", "CONTRAST", "SATURATION", "SHARPNESS" };
        for (int i = 0; i < labels.Length; i++)
        {
            int setting = i;
            float y = -42f - i * 50f;
            AddSettingRow(panel, "Image " + i, y, 46f);
            AddText("Graphics " + i + " label", panel, labels[i], 17,
                boldFont, White, TextAnchor.MiddleLeft,
                new Vector2(-270f, y), new Vector2(270f, 30f));
            graphicSliders[i] = BuildSlider("Graphics " + i + " slider", panel,
                new Vector2(75f, y), new Vector2(375f, 30f));
            graphicSliders[i].onValueChanged.AddListener(
                value => OnGraphicSliderChanged(setting, value));
            graphicValues[i] = AddText("Graphics " + i + " value", panel,
                "1.00", 18, boldFont, White, TextAnchor.MiddleRight,
                new Vector2(349f, y), new Vector2(100f, 30f));
        }
        AddSettingRow(panel, "Edge anti-aliasing", -247f, 46f);
        AddText("Anti-aliasing label", panel, "EDGE ANTI-ALIASING", 17,
            boldFont, White, TextAnchor.MiddleLeft,
            new Vector2(-270f, -247f), new Vector2(285f, 30f));
        edgeAaButton = MakeButton("Edge anti-aliasing", panel, "ON",
            new Vector2(225f, -247f), new Vector2(345f, 40f),
            ControlColor);
        edgeAaValue = edgeAaButton.GetComponentInChildren<Text>();
        edgeAaButton.onClick.AddListener(() =>
        {
            Cs2VisualSettings.SetEdgeAntiAliasing(!Cs2VisualSettings.EdgeAntiAliasing);
            preferencesNeedSave = true;
            RefreshGraphicsUi();
        });
    }

    private void BuildTab(RectTransform panel, int index, float y)
    {
        RectTransform rect = MakeRect(PageNames[index] + " tab", panel,
            new Vector2(-425f, y), new Vector2(225f, 50f));
        Image background = rect.gameObject.AddComponent<Image>();
        background.color = ControlColor;
        Button button = rect.gameObject.AddComponent<Button>();
        button.targetGraphic = background;
        button.colors = new ColorBlock
        {
            normalColor = Color.white,
            highlightedColor = new Color(1.28f, 1.27f, 1.23f, 1f),
            pressedColor = new Color(0.80f, 0.83f, 0.83f, 1f),
            selectedColor = new Color(1.4f, 1.35f, 1.25f, 1f),
            disabledColor = new Color(0.55f, 0.60f, 0.60f, 1f),
            colorMultiplier = 1f,
            fadeDuration = 0.08f
        };
        button.onClick.AddListener(() => SetPage(index));
        tabBackgrounds[index] = background;
        tabLabels[index] = AddText("Tab label", rect, PageNames[index], 19,
            boldFont, Muted, TextAnchor.MiddleLeft,
            new Vector2(10f, 0f), new Vector2(180f, 40f));
        tabMarkers[index] = MakeImage("Active marker", rect, Accent);
        Place(tabMarkers[index].rectTransform, new Vector2(0f, 0.5f),
            new Vector2(2f, 0f), new Vector2(4f, 34f));
        tabMarkers[index].raycastTarget = false;
    }

    private void SetPage(int index)
    {
        if (currentPage == 5 && index != 5 && crosshairPanel != null)
            crosshairPanel.TryCancelConfirmation();
        currentPage = Mathf.Clamp(index, 0, pages.Length - 1);
        for (int i = 0; i < pages.Length; i++)
        {
            bool active = i == currentPage;
            if (pages[i] != null) pages[i].SetActive(active);
            if (tabBackgrounds[i] != null)
                tabBackgrounds[i].color = active ? RaisedColor : ControlColor;
            if (tabLabels[i] != null) tabLabels[i].color = active ? White : Muted;
            if (tabMarkers[i] != null) tabMarkers[i].gameObject.SetActive(active);
        }
        if (applyDisplayButton != null) applyDisplayButton.gameObject.SetActive(currentPage == 3);
        if (resetAudioButton != null) resetAudioButton.gameObject.SetActive(currentPage == 2);
        if (resetGraphicsButton != null) resetGraphicsButton.gameObject.SetActive(currentPage == 4);
        if (IsOpen) SelectKeyboardTarget(true);
    }

    private void SelectKeyboardTarget(bool preferPageControl)
    {
        if (EventSystem.current == null || canvasObject == null ||
            !canvasObject.activeInHierarchy) return;

        Selectable target = null;
        if (preferPageControl && pages[currentPage] != null)
        {
            Selectable[] controls = pages[currentPage]
                .GetComponentsInChildren<Selectable>(false);
            for (int i = 0; i < controls.Length; i++)
            {
                if (!controls[i].IsActive() || !controls[i].IsInteractable()) continue;
                target = controls[i];
                break;
            }
        }
        if (target == null && tabBackgrounds[currentPage] != null)
            target = tabBackgrounds[currentPage].GetComponent<Button>();
        if (target == null) return;

        EventSystem.current.SetSelectedGameObject(null);
        EventSystem.current.SetSelectedGameObject(target.gameObject);
    }

    private void AddPageHeading(RectTransform page, string title, string description)
    {
        AddText(title + " title", page, title, 35, boldFont, White,
            TextAnchor.MiddleLeft, new Vector2(-50f, 232f), new Vector2(720f, 48f));
        AddText(title + " description", page, description, 16, regularFont,
            Muted, TextAnchor.MiddleLeft, new Vector2(-50f, 188f),
            new Vector2(720f, 28f));
    }

    private void AddSettingRow(RectTransform panel, string name, float y, float height)
    {
        Image row = MakeImage(name + " row", panel, RowColor);
        Place(row.rectTransform, new Vector2(0.5f, 0.5f),
            new Vector2(0f, y), new Vector2(840f, height));
        row.raycastTarget = false;
    }

    private void AddSectionHeading(RectTransform panel, string title, float y)
    {
        AddText(title + " section", panel, title, 17, boldFont, Accent,
            TextAnchor.MiddleLeft, new Vector2(-320f, y), new Vector2(190f, 28f));
        Image divider = MakeImage(title + " divider", panel,
            new Color(1f, 1f, 1f, 0.14f));
        Place(divider.rectTransform, new Vector2(0.5f, 0.5f),
            new Vector2(105f, y), new Vector2(600f, 1f));
        divider.raycastTarget = false;
    }

    private void OnAudioSliderChanged(int channel, float value)
    {
        if (updatingAudioUi) return;
        switch (channel)
        {
            case 0: Cs2AudioSettings.SetMasterVolume(value); break;
            case 1: Cs2AudioSettings.SetWeaponVolume(value); break;
            case 2: Cs2AudioSettings.SetFootstepVolume(value); break;
            case 3: Cs2AudioSettings.SetEffectsVolume(value); break;
            case 4: Cs2AudioSettings.SetRoundVolume(value); break;
        }
        preferencesNeedSave = true;
        RefreshAudioUi();
    }

    private void RefreshAudioUi()
    {
        if (audioSliders[0] == null) return;
        float[] values =
        {
            Cs2AudioSettings.MasterVolume, Cs2AudioSettings.WeaponVolume,
            Cs2AudioSettings.FootstepVolume, Cs2AudioSettings.EffectsVolume,
            Cs2AudioSettings.RoundVolume
        };
        updatingAudioUi = true;
        for (int i = 0; i < values.Length; i++)
        {
            audioSliders[i].SetValueWithoutNotify(values[i]);
            audioValues[i].text = Mathf.RoundToInt(values[i] * 100f) + "%";
        }
        updatingAudioUi = false;
    }

    private void ResetAudio()
    {
        Cs2AudioSettings.ResetToDefaults();
        preferencesNeedSave = true;
        RefreshAudioUi();
    }

    private void OnGraphicSliderChanged(int setting, float normalized)
    {
        if (updatingGraphicsUi) return;
        float value = Mathf.Lerp(GraphicMinimum(setting),
            GraphicMaximum(setting), normalized);
        switch (setting)
        {
            case 0: Cs2VisualSettings.SetExposure(value); break;
            case 1: Cs2VisualSettings.SetContrast(value); break;
            case 2: Cs2VisualSettings.SetSaturation(value); break;
            case 3: Cs2VisualSettings.SetSharpen(value); break;
        }
        preferencesNeedSave = true;
        RefreshGraphicsUi();
    }

    private void OnQualityChanged(int level)
    {
        if (updatingGraphicsUi) return;
        Cs2VisualSettings.SetQualityLevel(level);
        preferencesNeedSave = true;
        RefreshGraphicsUi();
    }

    private void OnFrameRateChanged(int index)
    {
        if (updatingGraphicsUi || index < 0 || index >= FrameRateLimits.Length) return;
        Cs2VisualSettings.SetFrameRateLimit(FrameRateLimits[index]);
        preferencesNeedSave = true;
        RefreshGraphicsUi();
    }

    private void RefreshGraphicsUi()
    {
        if (graphicSliders[0] == null) return;
        float[] values =
        {
            Cs2VisualSettings.Exposure, Cs2VisualSettings.Contrast,
            Cs2VisualSettings.Saturation, Cs2VisualSettings.Sharpen
        };
        updatingGraphicsUi = true;
        for (int i = 0; i < values.Length; i++)
        {
            graphicSliders[i].SetValueWithoutNotify(Mathf.InverseLerp(
                GraphicMinimum(i), GraphicMaximum(i), values[i]));
            graphicValues[i].text = values[i].ToString(i == 0 ? "+0.00;-0.00;0.00" : "0.00",
                CultureInfo.InvariantCulture);
        }
        edgeAaValue.text = Cs2VisualSettings.EdgeAntiAliasing ? "ON" : "OFF";
        vsyncValue.text = Cs2VisualSettings.VSyncEnabled ? "ON" : "OFF";
        SetToggleStyle(edgeAaButton, edgeAaValue, Cs2VisualSettings.EdgeAntiAliasing);
        SetToggleStyle(vsyncButton, vsyncValue, Cs2VisualSettings.VSyncEnabled);
        qualityDropdown.SetValueWithoutNotify(Cs2VisualSettings.QualityLevel);
        qualityDropdown.RefreshShownValue();
        int frameIndex = Array.IndexOf(FrameRateLimits, Cs2VisualSettings.FrameRateLimit);
        frameRateDropdown.SetValueWithoutNotify(frameIndex < 0 ? 0 : frameIndex);
        frameRateDropdown.RefreshShownValue();
        updatingGraphicsUi = false;
    }

    private void ResetGraphics()
    {
        Cs2VisualSettings.ResetToDefaults();
        preferencesNeedSave = true;
        RefreshGraphicsUi();
    }

    private static float GraphicMinimum(int setting)
    {
        switch (setting)
        {
            case 0: return -2f;
            case 1: return 0.5f;
            default: return 0f;
        }
    }

    private static float GraphicMaximum(int setting)
    {
        switch (setting)
        {
            case 0: return 2f;
            case 1: return 1.5f;
            case 2: return 2f;
            default: return 0.5f;
        }
    }

    private void RefreshDisplayChoices()
    {
        resolutions.Clear();
        HashSet<long> seen = new HashSet<long>();
        Resolution[] supported = Screen.resolutions;
        for (int i = 0; i < supported.Length; i++)
            AddResolution(supported[i].width, supported[i].height, seen);

        // The current window size may not be a monitor mode (especially in
        // Windowed mode), but it must still remain visible in the selector.
        AddResolution(Screen.width, Screen.height, seen);
        resolutions.Sort((a, b) =>
        {
            int heightOrder = b.Height.CompareTo(a.Height);
            return heightOrder != 0 ? heightOrder : b.Width.CompareTo(a.Width);
        });

        List<string> labels = new List<string>(resolutions.Count);
        int selected = 0;
        for (int i = 0; i < resolutions.Count; i++)
        {
            ResolutionChoice choice = resolutions[i];
            labels.Add(choice.Width + " × " + choice.Height);
            if (choice.Width == Screen.width && choice.Height == Screen.height)
                selected = i;
        }
        resolutionDropdown.ClearOptions();
        resolutionDropdown.AddOptions(labels);
        Cs2SettingsUiStyle.RefreshDropdownHeight(resolutionDropdown);
        resolutionDropdown.SetValueWithoutNotify(selected);
        resolutionDropdown.RefreshShownValue();

        int modeIndex = Array.IndexOf(DisplayModes, Screen.fullScreenMode);
        displayModeDropdown.SetValueWithoutNotify(modeIndex < 0 ? 0 : modeIndex);
        displayModeDropdown.RefreshShownValue();
        displayStatus.text = "Choose a resolution and display mode, then apply.";
        displayStatus.color = Muted;
    }

    private void AddResolution(int width, int height, HashSet<long> seen)
    {
        if (width <= 0 || height <= 0) return;
        long key = ((long)width << 32) | (uint)height;
        if (seen.Add(key)) resolutions.Add(new ResolutionChoice(width, height));
    }

    private void ApplyDisplayChoices()
    {
        int resolutionIndex = resolutionDropdown.value;
        int modeIndex = displayModeDropdown.value;
        if (resolutionIndex < 0 || resolutionIndex >= resolutions.Count ||
            modeIndex < 0 || modeIndex >= DisplayModes.Length)
        {
            displayStatus.text = "Select a valid resolution and display mode.";
            displayStatus.color = White;
            return;
        }

        ResolutionChoice resolution = resolutions[resolutionIndex];
        FullScreenMode mode = DisplayModes[modeIndex];
        if (displayApplyRoutine != null) StopCoroutine(displayApplyRoutine);
        displayStatus.text = "Applying display settings...";
        displayStatus.color = Muted;

        // Persist the request now so a quick map switch does not discard it.
        // Confirmation below replaces it with Unity's actual result if needed.
        PlayerPrefs.SetInt(ResolutionWidthKey, resolution.Width);
        PlayerPrefs.SetInt(ResolutionHeightKey, resolution.Height);
        PlayerPrefs.SetInt(FullScreenModeKey, (int)mode);
        PlayerPrefs.Save();
        preferencesNeedSave = false;

        if (Screen.width != resolution.Width || Screen.height != resolution.Height ||
            Screen.fullScreenMode != mode)
            Screen.SetResolution(resolution.Width, resolution.Height, mode);

        displayApplyRoutine = StartCoroutine(ConfirmDisplayChoice(resolution, mode));
    }

    private IEnumerator ConfirmDisplayChoice(ResolutionChoice requested,
        FullScreenMode requestedMode)
    {
        // Unity applies SetResolution at the end of the current frame.
        yield return null;
        yield return null;

        int actualWidth = Screen.width;
        int actualHeight = Screen.height;
        FullScreenMode actualMode = Screen.fullScreenMode;
        PlayerPrefs.SetInt(ResolutionWidthKey, actualWidth);
        PlayerPrefs.SetInt(ResolutionHeightKey, actualHeight);
        PlayerPrefs.SetInt(FullScreenModeKey, (int)actualMode);
        PlayerPrefs.Save();
        preferencesNeedSave = false;
        RefreshDisplayChoices();

        if (actualWidth == requested.Width && actualHeight == requested.Height &&
            actualMode == requestedMode)
        {
            displayStatus.text = actualWidth + " × " + actualHeight +
                (actualMode == FullScreenMode.FullScreenWindow
                    ? " render; borderless fills the desktop."
                    : " applied and saved.");
            displayStatus.color = Accent;
        }
        else
        {
            displayStatus.text = "Display used " + actualWidth + " × " + actualHeight +
                " in " + actualMode + ".";
            displayStatus.color = White;
        }
        displayApplyRoutine = null;
    }

    private void OnSensitivitySliderChanged(float normalized)
    {
        if (updatingSensitivityUi) return;
        float sensitivity = MinSensitivity *
            Mathf.Pow(MaxSensitivity / MinSensitivity, normalized);
        SaveSensitivity(sensitivity);
        UpdateSensitivityUi(sensitivity);
    }

    private void OnSensitivityTextChanged(string entered)
    {
        float value;
        bool parsed = float.TryParse(entered, NumberStyles.Float,
            CultureInfo.InvariantCulture, out value) ||
            float.TryParse(entered, NumberStyles.Float,
                CultureInfo.CurrentCulture, out value);
        if (!parsed || !IsValidSensitivity(value))
        {
            float current = viewer != null
                ? viewer.MouseSensitivity : LoadSensitivity(DefaultSensitivity);
            UpdateSensitivityUi(current);
            return;
        }

        SaveSensitivity(value);
        UpdateSensitivityUi(value);
    }

    private void SaveSensitivity(float sensitivity)
    {
        if (!IsValidSensitivity(sensitivity)) return;
        if (viewer == null) viewer = FindObjectOfType<FirstPersonViewer>();
        if (viewer != null) viewer.SetMouseSensitivity(sensitivity);
        PlayerPrefs.SetFloat(SensitivityKey, sensitivity);
        preferencesNeedSave = true;
    }

    private void OnViewmodelSliderChanged(int setting, float normalized)
    {
        if (updatingViewmodelUi) return;
        float value = Mathf.Lerp(ViewmodelMinimum(setting),
            ViewmodelMaximum(setting), normalized);
        SaveViewmodelValue(setting, value);
        UpdateViewmodelUi();
    }

    private void OnViewmodelTextChanged(int setting, string entered)
    {
        float value;
        bool parsed = float.TryParse(entered, NumberStyles.Float,
            CultureInfo.InvariantCulture, out value) ||
            float.TryParse(entered, NumberStyles.Float,
                CultureInfo.CurrentCulture, out value);
        if (parsed && IsValidViewmodelValue(setting, value))
            SaveViewmodelValue(setting, value);
        UpdateViewmodelUi();
    }

    private void SaveViewmodelValue(int setting, float value)
    {
        if (!IsValidViewmodelValue(setting, value)) return;
        if (viewmodel == null) viewmodel = GetComponent<FirstPersonViewmodel>();
        float fov = viewmodel != null ? viewmodel.ViewmodelFov
            : LoadViewmodelFov(DefaultViewmodelFov);
        Vector3 offset = viewmodel != null ? viewmodel.ViewmodelOffset
            : LoadViewmodelOffset(new Vector3(DefaultViewmodelOffsetX,
                DefaultViewmodelOffsetY, DefaultViewmodelOffsetZ));
        switch (setting)
        {
            case 0: fov = value; break;
            case 1: offset.x = value; break;
            case 2: offset.y = value; break;
            case 3: offset.z = value; break;
        }
        if (viewmodel != null) viewmodel.SetViewmodelSettings(fov, offset);
        PlayerPrefs.SetFloat(ViewmodelKey(setting), value);
        preferencesNeedSave = true;
    }

    private void UpdateViewmodelUi()
    {
        float fov = viewmodel != null ? viewmodel.ViewmodelFov
            : LoadViewmodelFov(DefaultViewmodelFov);
        Vector3 offset = viewmodel != null ? viewmodel.ViewmodelOffset
            : LoadViewmodelOffset(new Vector3(DefaultViewmodelOffsetX,
                DefaultViewmodelOffsetY, DefaultViewmodelOffsetZ));
        float[] values = { fov, offset.x, offset.y, offset.z };
        updatingViewmodelUi = true;
        for (int i = 0; i < values.Length; i++)
        {
            float normalized = Mathf.InverseLerp(ViewmodelMinimum(i),
                ViewmodelMaximum(i), values[i]);
            viewmodelSliders[i].SetValueWithoutNotify(normalized);
            viewmodelInputs[i].SetTextWithoutNotify(
                values[i].ToString(i == 0 ? "0.0" : "0.00",
                    CultureInfo.InvariantCulture));
        }
        updatingViewmodelUi = false;
    }

    private static string ViewmodelKey(int setting)
    {
        switch (setting)
        {
            case 0: return ViewmodelFovKey;
            case 1: return ViewmodelOffsetXKey;
            case 2: return ViewmodelOffsetYKey;
            default: return ViewmodelOffsetZKey;
        }
    }

    private static float ViewmodelMinimum(int setting)
    {
        if (setting == 0) return MinViewmodelFov;
        return setting == 1 ? MinViewmodelOffsetX : MinViewmodelOffsetYZ;
    }

    private static float ViewmodelMaximum(int setting)
    {
        if (setting == 0) return MaxViewmodelFov;
        return setting == 1 ? MaxViewmodelOffsetX : MaxViewmodelOffsetYZ;
    }

    private static bool IsValidViewmodelValue(int setting, float value)
    {
        return IsFinite(value) && value >= ViewmodelMinimum(setting) &&
            value <= ViewmodelMaximum(setting);
    }

    private static bool IsValidViewmodelAxis(int setting, float value)
    {
        return IsValidViewmodelValue(setting, value);
    }

    private void OnDestroy()
    {
        if (preferencesNeedSave) PlayerPrefs.Save();
        CrosshairPresetStore.Save();
    }

    private void UpdateSensitivityUi(float sensitivity)
    {
        if (!IsValidSensitivity(sensitivity)) sensitivity = DefaultSensitivity;
        updatingSensitivityUi = true;
        float normalized = Mathf.Log(sensitivity / MinSensitivity) /
            Mathf.Log(MaxSensitivity / MinSensitivity);
        sensitivitySlider.SetValueWithoutNotify(Mathf.Clamp01(normalized));
        sensitivityInput.SetTextWithoutNotify(
            sensitivity.ToString("0.00", CultureInfo.InvariantCulture));
        updatingSensitivityUi = false;
    }

    private static bool IsValidSensitivity(float value)
    {
        return IsFinite(value) &&
            value >= MinSensitivity && value <= MaxSensitivity;
    }

    private static bool IsFinite(float value)
    {
        return !float.IsNaN(value) && !float.IsInfinity(value);
    }

    private Slider BuildSlider(string name, Transform parent, Vector2 position, Vector2 size)
    {
        RectTransform rect = MakeRect(name, parent, position, size);
        // The slider needs a Graphic across its full bounds to receive pointer
        // clicks on the track, not only drags that begin on the handle.
        Image hitTarget = rect.gameObject.AddComponent<Image>();
        hitTarget.color = Color.clear;
        hitTarget.raycastTarget = true;
        Slider slider = rect.gameObject.AddComponent<Slider>();
        slider.direction = Slider.Direction.LeftToRight;
        slider.minValue = 0f;
        slider.maxValue = 1f;

        Image track = MakeImage("Track", rect, TrackColor);
        Place(track.rectTransform, new Vector2(0.5f, 0.5f), Vector2.zero,
            new Vector2(size.x, 8f));
        track.raycastTarget = false;

        RectTransform fillArea = MakeRect("Fill area", rect, Vector2.zero, Vector2.zero);
        Stretch(fillArea);
        Image fill = MakeImage("Fill", fillArea, Accent);
        Stretch(fill.rectTransform);
        float fillInset = (size.y - 8f) * 0.5f;
        fill.rectTransform.offsetMin = new Vector2(0f, fillInset);
        fill.rectTransform.offsetMax = new Vector2(0f, -fillInset);
        fill.raycastTarget = false;
        slider.fillRect = fill.rectTransform;

        RectTransform handleArea = MakeRect("Handle area", rect,
            Vector2.zero, Vector2.zero);
        Stretch(handleArea);
        RectTransform handlePosition = MakeRect("Handle position", handleArea,
            Vector2.zero, Vector2.zero);
        Image handle = MakeImage("Handle", handlePosition, Color.white);
        Place(handle.rectTransform, new Vector2(0.5f, 0.5f), Vector2.zero,
            new Vector2(16f, 24f));
        Outline handleOutline = handle.gameObject.AddComponent<Outline>();
        handleOutline.effectColor = PanelColor;
        handleOutline.effectDistance = new Vector2(1f, -1f);
        slider.handleRect = handlePosition;
        slider.targetGraphic = handle;
        slider.colors = new ColorBlock
        {
            normalColor = Accent,
            highlightedColor = AccentHover,
            pressedColor = AccentPressed,
            selectedColor = AccentHover,
            disabledColor = DisabledColor,
            colorMultiplier = 1f,
            fadeDuration = 0.08f
        };
        return slider;
    }

    private InputField BuildInput(string name, string initialValue, Transform parent,
        Vector2 position, Vector2 size)
    {
        RectTransform rect = MakeRect(name, parent, position, size);
        Image background = rect.gameObject.AddComponent<Image>();
        background.color = Color.white;
        InputField input = rect.gameObject.AddComponent<InputField>();
        input.targetGraphic = background;
        input.contentType = InputField.ContentType.DecimalNumber;
        input.characterLimit = 7;
        input.colors = ControlColors();
        input.selectionColor = new Color(Accent.r, Accent.g, Accent.b, 0.45f);
        input.customCaretColor = true;
        input.caretColor = Accent;

        Text value = MakeText("Value", rect, initialValue, 19, boldFont, White,
            TextAnchor.MiddleCenter);
        Stretch(value.rectTransform);
        value.rectTransform.offsetMin = new Vector2(7f, 3f);
        value.rectTransform.offsetMax = new Vector2(-7f, -3f);
        input.textComponent = value;
        Image inputRule = MakeImage("Input rule", rect, Accent);
        Place(inputRule.rectTransform, new Vector2(0.5f, 0f),
            Vector2.zero, new Vector2(size.x, 2f));
        inputRule.raycastTarget = false;
        return input;
    }

    private Dropdown BuildDropdown(string name, Transform parent,
        Vector2 position, Vector2 size)
    {
        GameObject widget = DefaultControls.CreateDropdown(
            new DefaultControls.Resources());
        widget.name = name;
        widget.transform.SetParent(parent, false);
        RectTransform rect = widget.GetComponent<RectTransform>();
        Place(rect, new Vector2(0.5f, 0.5f), position, size);

        Dropdown dropdown = widget.GetComponent<Dropdown>();
        Cs2SettingsUiStyle.StyleDropdown(dropdown, regularFont, boldFont, 19);
        return dropdown;
    }

    private Button MakeButton(string name, Transform parent, string label,
        Vector2 position, Vector2 size, Color color)
    {
        RectTransform rect = MakeRect(name, parent, position, size);
        Image image = rect.gameObject.AddComponent<Image>();
        image.color = Color.white;
        Button button = rect.gameObject.AddComponent<Button>();
        button.targetGraphic = image;
        bool primary = color == Accent;
        button.colors = primary ? AccentButtonColors() : ControlColors();
        Text text = MakeText("Label", rect, label, 18, boldFont,
            primary ? PanelColor : White, TextAnchor.MiddleCenter);
        Stretch(text.rectTransform);
        return button;
    }

    private static ColorBlock ControlColors()
    {
        return new ColorBlock
        {
            normalColor = ControlColor,
            highlightedColor = RaisedColor,
            pressedColor = PanelColor,
            selectedColor = FocusColor,
            disabledColor = DisabledColor,
            colorMultiplier = 1f,
            fadeDuration = 0.08f
        };
    }

    private static ColorBlock AccentButtonColors()
    {
        return new ColorBlock
        {
            normalColor = Accent,
            highlightedColor = AccentHover,
            pressedColor = AccentPressed,
            selectedColor = AccentHover,
            disabledColor = DisabledColor,
            colorMultiplier = 1f,
            fadeDuration = 0.08f
        };
    }

    private static void SetToggleStyle(Button button, Text label, bool enabled)
    {
        if (button == null || label == null) return;
        button.colors = enabled ? AccentButtonColors() : ControlColors();
        label.color = enabled ? PanelColor : White;
    }

    private Text AddText(string name, Transform parent, string value, int size,
        Font font, Color color, TextAnchor alignment, Vector2 position,
        Vector2 dimensions)
    {
        return AddText(name, parent, value, size, font, color, alignment,
            position, dimensions, new Vector2(0.5f, 0.5f), Vector2.zero);
    }

    private Text AddText(string name, Transform parent, string value, int size,
        Font font, Color color, TextAnchor alignment, Vector2 position,
        Vector2 dimensions, Vector2 anchor, Vector2 offset)
    {
        Text text = MakeText(name, parent, value, size, font, color, alignment);
        Place(text.rectTransform, anchor, position + offset, dimensions);
        return text;
    }

    private static RectTransform MakeRect(string name, Transform parent,
        Vector2 position, Vector2 size)
    {
        RectTransform rect = new GameObject(name, typeof(RectTransform))
            .GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        Place(rect, new Vector2(0.5f, 0.5f), position, size);
        return rect;
    }

    private static Image MakeImage(string name, Transform parent, Color color)
    {
        RectTransform rect = MakeRect(name, parent, Vector2.zero, Vector2.zero);
        Image image = rect.gameObject.AddComponent<Image>();
        image.color = color;
        return image;
    }

    private static Text MakeText(string name, Transform parent, string value,
        int size, Font font, Color color, TextAnchor alignment)
    {
        RectTransform rect = MakeRect(name, parent, Vector2.zero, Vector2.zero);
        Text text = rect.gameObject.AddComponent<Text>();
        text.text = value;
        text.font = font;
        text.fontSize = size;
        text.color = color;
        text.alignment = alignment;
        text.horizontalOverflow = HorizontalWrapMode.Overflow;
        text.verticalOverflow = VerticalWrapMode.Truncate;
        text.raycastTarget = false;
        return text;
    }

    private static void Place(RectTransform rect, Vector2 anchor,
        Vector2 position, Vector2 size)
    {
        rect.anchorMin = rect.anchorMax = anchor;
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
