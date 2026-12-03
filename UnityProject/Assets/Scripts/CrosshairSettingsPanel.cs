using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// Runtime crosshair editor. All preview motion is local to this component;
/// it never reads or changes the player's movement, recoil, or ammunition.
/// </summary>
[DisallowMultipleComponent]
public sealed class CrosshairSettingsPanel : MonoBehaviour
{
    private enum NumericKind
    {
        Length, Thickness, Gap, DotSize, OutlineThickness,
        Red, Green, Blue, OutlineRed, OutlineGreen, OutlineBlue,
        Opacity, Response, ExpansionScale, MaxExpansion,
        HybridLength, HybridThickness
    }

    private enum ToggleKind
    {
        Dot, TShape, Outline, FollowRecoil, Reloading, Sprinting,
        ShotgunIndicator, Melee, Utility, HideWhenScoped
    }

    private sealed class NumericControl
    {
        public NumericKind Kind;
        public Slider Slider;
        public InputField Input;
        public Text Label;
        public Image SliderFill;
        public Image InputRule;
        public float DisplayedValue;
        public bool HasDisplayedValue;
    }

    private sealed class ToggleControl
    {
        public ToggleKind Kind;
        public Button Button;
        public Text Value;
        public Image StateRail;
    }

    private sealed class ColorPresetControl
    {
        public Button Button;
        public Color Value;
        public bool IsOutline;
        public UnityEngine.UI.Outline SelectionOutline;
    }

    private static readonly Color White = Cs2SettingsUiStyle.Text;
    private static readonly Color Muted = Cs2SettingsUiStyle.Muted;
    private static readonly Color Accent = Cs2SettingsUiStyle.Accent;
    private static readonly Color Surface = Cs2SettingsUiStyle.Background;
    private static readonly Color Control = Cs2SettingsUiStyle.Control;
    private static readonly Color Green = new Color32(137, 255, 111, 255);
    private static readonly Color Cyan = new Color32(75, 230, 255, 255);
    private static readonly Color Yellow = new Color32(255, 219, 80, 255);
    private static readonly Color Red = new Color32(255, 94, 89, 255);

    private readonly List<NumericControl> numericControls = new List<NumericControl>(18);
    private readonly List<ToggleControl> toggleControls = new List<ToggleControl>(10);
    private readonly List<ColorPresetControl> colorPresets = new List<ColorPresetControl>(10);
    private readonly List<string> presetNames = new List<string>(16);
    private Font regularFont;
    private Font boldFont;
    private CrosshairSettings currentSettings;
    private CrosshairSettings pendingImport;
    private CrosshairRenderer previewRenderer;
    private Image previewBackground;
    private GameObject busyBackground;
    private Dropdown modeDropdown;
    private Dropdown backgroundDropdown;
    private Dropdown scenarioDropdown;
    private Dropdown presetDropdown;
    private InputField presetNameInput;
    private InputField shareInput;
    private Button importApplyButton;
    private Button importCancelButton;
    private Button recoilDemoButton;
    private Text recoilDemoValue;
    private Text statusText;
    private Text importSummary;
    private GameObject confirmation;
    private Text confirmationText;
    private Button confirmationCancelButton;
    private GameObject selectionBeforeConfirmation;
    private Action confirmedAction;
    private bool initialized;
    private bool refreshing;
    private bool applyingSettings;
    private bool demoRecoil;
    private float previewExpansion;
    private float previewShotgunExpansion;
    private Vector2 previewOffset;

    public void Initialize(RectTransform page, Font regular, Font bold)
    {
        if (initialized || page == null) return;
        regularFont = regular != null ? regular : Resources.GetBuiltinResource<Font>("Arial.ttf");
        boldFont = bold != null ? bold : regularFont;

        Text title = AddText("Crosshair title", page, "CROSSHAIR", 35, boldFont,
            White, TextAnchor.MiddleLeft, new Vector2(-50f, 232f),
            new Vector2(720f, 48f));
        Text description = AddText("Crosshair description", page,
            "Customize the aiming marker. Dimensions use 1920 × 1080 UI units.",
            16, regularFont, Muted, TextAnchor.MiddleLeft,
            new Vector2(-50f, 188f), new Vector2(740f, 28f));
        title.raycastTarget = description.raycastTarget = false;

        RectTransform controlsContent = BuildScrollArea("Crosshair controls", page,
            new Vector2(-188f, -64f), new Vector2(435f, 435f), 1590f);
        BuildControls(controlsContent);
        AddText("Scroll hint", page, "SCROLL FOR MORE SETTINGS", 12,
            regularFont, Muted, TextAnchor.MiddleLeft,
            new Vector2(-315f, -291f), new Vector2(240f, 20f));

        BuildPreview(page);
        RectTransform actionsContent = BuildScrollArea("Presets and sharing", page,
            new Vector2(223f, -207f), new Vector2(350f, 132f), 480f);
        BuildPresetAndShareActions(actionsContent);
        statusText = AddText("Crosshair action status", page,
            "Select a preset or share your own configuration.", 12,
            regularFont, Muted, TextAnchor.MiddleLeft,
            new Vector2(223f, -292f), new Vector2(350f, 32f));
        statusText.horizontalOverflow = HorizontalWrapMode.Wrap;
        BuildConfirmation(page);

        // ScrollRect starts at the bottom when its scrollbar is created. Show
        // the first controls and preset at the top when the tab first opens.
        Canvas.ForceUpdateCanvases();
        controlsContent.GetComponentInParent<ScrollRect>().verticalNormalizedPosition = 1f;
        actionsContent.GetComponentInParent<ScrollRect>().verticalNormalizedPosition = 1f;

        initialized = true;
        RefreshFromStore();
    }

    private void OnEnable()
    {
        CrosshairPresetStore.SettingsChanged += OnSettingsChanged;
        if (initialized) RefreshFromStore();
    }

    private void OnDisable()
    {
        CrosshairPresetStore.SettingsChanged -= OnSettingsChanged;
        confirmedAction = null;
        if (confirmation != null) confirmation.SetActive(false);
        selectionBeforeConfirmation = null;
    }

    private void OnSettingsChanged(CrosshairSettings settings)
    {
        if (!initialized || applyingSettings) return;
        currentSettings = settings != null ? settings.Clone() : CrosshairPresetStore.Active;
        RefreshControls();
        RefreshPreview();
    }

    public void RefreshFromStore()
    {
        if (!initialized) return;
        currentSettings = CrosshairPresetStore.Active;
        pendingImport = null;
        RefreshControls();
        RefreshPresetChoices(null);
        RefreshImportState();
        RefreshPreview();
    }

    public bool TryCancelConfirmation()
    {
        if (confirmation == null || !confirmation.activeSelf) return false;
        confirmedAction = null;
        CloseConfirmation();
        return true;
    }

    private void Update()
    {
        if (!initialized || previewRenderer == null || !gameObject.activeInHierarchy)
            return;

        CrosshairSettings settings = PreviewSettings();
        int scenario = scenarioDropdown != null ? scenarioDropdown.value : 0;
        float targetExpansion = 0f;
        float targetShotgunExpansion = 0f;
        if (settings.Mode != CrosshairMode.Static || settings.ShotgunSpreadIndicator)
        {
            float simulated = 0f;
            if (scenario == 1) simulated = 8f * settings.DynamicExpansionScale;
            else if (scenario == 2) simulated = 22f * settings.DynamicExpansionScale;
            simulated = Mathf.Min(simulated, settings.DynamicMaxExpansion);
            if (settings.Mode != CrosshairMode.Static) targetExpansion = simulated;
            if (settings.ShotgunSpreadIndicator) targetShotgunExpansion = simulated;
        }

        Vector2 targetOffset = Vector2.zero;
        if (demoRecoil && settings.FollowRecoil)
        {
            if (scenario == 2) targetOffset = new Vector2(3f, 11f);
            else if (scenario == 1) targetOffset = new Vector2(1.5f, 3f);
        }

        float response = Mathf.Max(0.5f, settings.DynamicResponseSpeed);
        float blend = 1f - Mathf.Exp(-response * Time.unscaledDeltaTime);
        float nextExpansion = Mathf.Lerp(previewExpansion, targetExpansion, blend);
        float nextShotgunExpansion = Mathf.Lerp(previewShotgunExpansion,
            targetShotgunExpansion, blend);
        Vector2 nextOffset = Vector2.Lerp(previewOffset, targetOffset, blend);
        if (Mathf.Abs(nextExpansion - targetExpansion) < 0.01f)
            nextExpansion = targetExpansion;
        if (Mathf.Abs(nextShotgunExpansion - targetShotgunExpansion) < 0.01f)
            nextShotgunExpansion = targetShotgunExpansion;
        if ((nextOffset - targetOffset).sqrMagnitude < 0.0001f)
            nextOffset = targetOffset;
        if (Mathf.Abs(nextExpansion - previewExpansion) < 0.001f &&
            Mathf.Abs(nextShotgunExpansion - previewShotgunExpansion) < 0.001f &&
            (nextOffset - previewOffset).sqrMagnitude < 0.000001f)
            return;
        previewExpansion = nextExpansion;
        previewShotgunExpansion = nextShotgunExpansion;
        previewOffset = nextOffset;
        RefreshPreview();
    }

    private void BuildControls(RectTransform content)
    {
        float y = -18f;
        AddHeading(content, "BEHAVIOR", ref y);
        modeDropdown = AddDropdown("Behavior mode", content, new Vector2(60f, y),
            new Vector2(290f, 36f), new[] { "Static", "Dynamic", "Hybrid" });
        AddText("Behavior label", content, "MODE", 14, boldFont, White,
            TextAnchor.MiddleLeft, new Vector2(-150f, y), new Vector2(120f, 32f));
        modeDropdown.onValueChanged.AddListener(OnModeChanged);
        y -= 47f;
        AddText("Mode note", content,
            "Dynamic expands with weapon inaccuracy; Hybrid keeps an inner marker.",
            12, regularFont, Muted, TextAnchor.MiddleLeft,
            new Vector2(0f, y), new Vector2(396f, 28f));
        y -= 37f;

        AddHeading(content, "SHAPE  ·  REFERENCE UI UNITS", ref y);
        AddNumeric(content, "LENGTH", NumericKind.Length, ref y);
        AddNumeric(content, "THICKNESS", NumericKind.Thickness, ref y);
        AddNumeric(content, "GAP", NumericKind.Gap, ref y);
        AddToggle(content, "CENTER DOT", ToggleKind.Dot, ref y);
        AddNumeric(content, "DOT SIZE", NumericKind.DotSize, ref y);
        AddToggle(content, "T SHAPE", ToggleKind.TShape, ref y);
        AddToggle(content, "OUTLINE", ToggleKind.Outline, ref y);
        AddNumeric(content, "OUTLINE SIZE", NumericKind.OutlineThickness, ref y);

        AddHeading(content, "COLOR", ref y);
        AddColorPresets(content, false, ref y);
        AddNumeric(content, "RED", NumericKind.Red, ref y);
        AddNumeric(content, "GREEN", NumericKind.Green, ref y);
        AddNumeric(content, "BLUE", NumericKind.Blue, ref y);
        AddNumeric(content, "OPACITY", NumericKind.Opacity, ref y);

        AddHeading(content, "OUTLINE COLOR", ref y);
        AddColorPresets(content, true, ref y);
        AddNumeric(content, "RED", NumericKind.OutlineRed, ref y);
        AddNumeric(content, "GREEN", NumericKind.OutlineGreen, ref y);
        AddNumeric(content, "BLUE", NumericKind.OutlineBlue, ref y);

        AddHeading(content, "INACCURACY RESPONSE", ref y);
        AddNumeric(content, "SPEED / S", NumericKind.Response, ref y);
        AddNumeric(content, "EXPANSION", NumericKind.ExpansionScale, ref y);
        AddNumeric(content, "MAX GAP", NumericKind.MaxExpansion, ref y);
        AddNumeric(content, "OUTER LENGTH", NumericKind.HybridLength, ref y);
        AddNumeric(content, "OUTER WIDTH", NumericKind.HybridThickness, ref y);
        AddToggle(content, "FOLLOW RECOIL", ToggleKind.FollowRecoil, ref y);

        AddHeading(content, "WEAPON VISIBILITY", ref y);
        AddToggle(content, "WHILE RELOADING", ToggleKind.Reloading, ref y);
        AddToggle(content, "WHILE SPRINTING", ToggleKind.Sprinting, ref y);
        AddToggle(content, "MELEE", ToggleKind.Melee, ref y);
        AddToggle(content, "UTILITY", ToggleKind.Utility, ref y);
        AddToggle(content, "HIDE WHEN SCOPED", ToggleKind.HideWhenScoped, ref y);
        AddToggle(content, "SHOTGUN SPREAD", ToggleKind.ShotgunIndicator, ref y);

        Button reset = AddButton("Reset crosshair", content, "RESET TO DEFAULTS",
            new Vector2(0f, y - 4f), new Vector2(390f, 37f), Control);
        reset.onClick.AddListener(() =>
        {
            CrosshairPresetStore.ResetActive();
            pendingImport = null;
            RefreshImportState();
            SetStatus("Crosshair defaults restored.", Accent);
        });
    }

    private void BuildPreview(RectTransform page)
    {
        RectTransform preview = NewRect("Crosshair preview", page,
            new Vector2(223f, 71f), new Vector2(350f, 176f));
        previewBackground = preview.gameObject.AddComponent<Image>();
        previewBackground.color = new Color32(32, 44, 48, 255);
        preview.gameObject.AddComponent<RectMask2D>();

        RectTransform busy = NewRect("Busy preview scene", preview, Vector2.zero,
            new Vector2(350f, 176f));
        busyBackground = busy.gameObject;
        AddBlock(busy, new Vector2(-118f, 8f), new Vector2(84f, 176f),
            new Color32(120, 100, 76, 255));
        AddBlock(busy, new Vector2(-10f, 36f), new Vector2(104f, 120f),
            new Color32(64, 88, 84, 255));
        AddBlock(busy, new Vector2(100f, -20f), new Vector2(115f, 160f),
            new Color32(131, 68, 57, 255));
        AddBlock(busy, new Vector2(-70f, -58f), new Vector2(255f, 10f),
            new Color32(176, 159, 126, 255));
        AddBlock(busy, new Vector2(85f, 55f), new Vector2(9f, 96f),
            new Color32(234, 207, 136, 255));
        AddBlock(busy, new Vector2(-20f, 12f), new Vector2(10f, 70f),
            new Color32(219, 173, 89, 255));
        busyBackground.SetActive(false);

        RectTransform previewHost = NewRect("Preview crosshair host", preview,
            Vector2.zero, new Vector2(112f, 112f));
        previewHost.localScale = new Vector3(3f, 3f, 1f);
        previewRenderer = previewHost.gameObject.AddComponent<CrosshairRenderer>();
        previewRenderer.Initialize(previewHost);
        AddText("Preview zoom", preview, "3× PREVIEW", 11, boldFont,
            new Color(1f, 1f, 1f, 0.8f), TextAnchor.MiddleLeft,
            new Vector2(-126f, 71f), new Vector2(90f, 18f));

        AddText("Background label", page, "BACKGROUND", 12, boldFont, Muted,
            TextAnchor.MiddleLeft, new Vector2(92f, -41f), new Vector2(100f, 24f));
        backgroundDropdown = AddDropdown("Preview background", page,
            new Vector2(278f, -41f), new Vector2(230f, 36f),
            new[] { "Dark", "Light", "Busy" });
        backgroundDropdown.onValueChanged.AddListener(_ => RefreshPreviewBackground());

        AddText("Simulation label", page, "SIMULATE", 12, boldFont, Muted,
            TextAnchor.MiddleLeft, new Vector2(92f, -84f), new Vector2(100f, 24f));
        scenarioDropdown = AddDropdown("Preview simulation", page,
            new Vector2(278f, -84f), new Vector2(230f, 36f),
            new[] { "Idle", "Movement", "Firing", "Recovery" });
        scenarioDropdown.onValueChanged.AddListener(OnScenarioChanged);

        recoilDemoButton = AddButton("Recoil demonstration", page,
            "RECOIL DEMO  OFF", new Vector2(223f, -122f),
            new Vector2(350f, 32f), Control);
        recoilDemoValue = recoilDemoButton.GetComponentInChildren<Text>();
        recoilDemoButton.onClick.AddListener(() =>
        {
            demoRecoil = !demoRecoil;
            RefreshRecoilDemo();
        });
    }

    private void BuildPresetAndShareActions(RectTransform content)
    {
        float y = -18f;
        AddHeading(content, "PRESETS", ref y);
        presetDropdown = AddDropdown("Crosshair preset", content,
            new Vector2(0f, y), new Vector2(318f, 36f), new string[0]);
        y -= 43f;
        presetNameInput = AddInput("Preset name", "New preset name", content,
            new Vector2(0f, y), new Vector2(318f, 36f), false, 40);
        y -= 42f;
        AddActionPair(content, ref y, "SAVE", SavePreset,
            "LOAD", LoadPreset);
        AddActionPair(content, ref y, "DUPLICATE", DuplicatePreset,
            "DELETE", DeletePreset);

        AddHeading(content, "PROJECT SHARE CODE", ref y);
        shareInput = AddInput("Crosshair share code", "Paste a project code here",
            content, new Vector2(0f, y), new Vector2(318f, 36f), false, 256);
        shareInput.onValueChanged.AddListener(_ =>
        {
            if (pendingImport == null) return;
            pendingImport = null;
            RefreshImportState();
            RefreshPreview();
        });
        y -= 43f;
        AddActionPair(content, ref y, "EXPORT", ExportCode,
            "COPY", CopyCode);
        AddActionPair(content, ref y, "PASTE", PasteCode,
            "PREVIEW IMPORT", PreviewImport);

        importSummary = AddText("Import summary", content,
            "No import preview. Active settings are unchanged.", 12,
            regularFont, Muted, TextAnchor.MiddleLeft,
            new Vector2(0f, y - 8f), new Vector2(318f, 38f));
        importSummary.horizontalOverflow = HorizontalWrapMode.Wrap;
        y -= 52f;
        importApplyButton = AddButton("Apply imported crosshair", content,
            "APPLY IMPORT", new Vector2(-82f, y), new Vector2(152f, 34f), Control);
        importApplyButton.onClick.AddListener(ApplyImport);
        importCancelButton = AddButton("Cancel import preview", content,
            "CANCEL", new Vector2(82f, y), new Vector2(152f, 34f), Control);
        importCancelButton.onClick.AddListener(CancelImport);
        y -= 48f;
    }

    private void BuildConfirmation(RectTransform page)
    {
        RectTransform root = NewRect("Crosshair confirmation", page,
            Vector2.zero, new Vector2(850f, 585f));
        confirmation = root.gameObject;
        Image dim = root.gameObject.AddComponent<Image>();
        dim.color = new Color(0f, 0f, 0f, 0.78f);
        dim.raycastTarget = true;
        RectTransform dialog = NewRect("Confirmation dialog", root,
            Vector2.zero, new Vector2(480f, 175f));
        Image background = dialog.gameObject.AddComponent<Image>();
        background.color = new Color32(30, 43, 47, 255);
        confirmationText = AddText("Confirmation text", dialog, "Confirm action?",
            18, boldFont, White, TextAnchor.MiddleCenter,
            new Vector2(0f, 25f), new Vector2(440f, 72f));
        confirmationText.horizontalOverflow = HorizontalWrapMode.Wrap;
        Button yes = AddButton("Confirm", dialog, "CONFIRM",
            new Vector2(-112f, -54f), new Vector2(190f, 42f),
            new Color32(110, 80, 36, 255));
        yes.onClick.AddListener(() =>
        {
            Action action = confirmedAction;
            confirmedAction = null;
            CloseConfirmation();
            if (action != null) action();
        });
        Button no = AddButton("Cancel", dialog, "CANCEL",
            new Vector2(112f, -54f), new Vector2(190f, 42f), Control);
        confirmationCancelButton = no;
        Navigation confirmNavigation = new Navigation { mode = Navigation.Mode.Explicit };
        confirmNavigation.selectOnLeft = no;
        confirmNavigation.selectOnRight = no;
        confirmNavigation.selectOnUp = no;
        confirmNavigation.selectOnDown = no;
        yes.navigation = confirmNavigation;
        Navigation cancelNavigation = new Navigation { mode = Navigation.Mode.Explicit };
        cancelNavigation.selectOnLeft = yes;
        cancelNavigation.selectOnRight = yes;
        cancelNavigation.selectOnUp = yes;
        cancelNavigation.selectOnDown = yes;
        no.navigation = cancelNavigation;
        no.onClick.AddListener(() =>
        {
            confirmedAction = null;
            CloseConfirmation();
        });
        confirmation.SetActive(false);
    }

    private void AddHeading(RectTransform content, string title, ref float y)
    {
        AddText(title + " heading", content, title, 13, boldFont, Accent,
            TextAnchor.MiddleLeft, new Vector2(-8f, y),
            new Vector2(Mathf.Min(380f, content.rect.width - 20f), 24f));
        y -= 36f;
    }

    private void AddNumeric(RectTransform content, string label,
        NumericKind kind, ref float y)
    {
        NumericControl control = new NumericControl();
        control.Kind = kind;
        control.Label = AddText(label + " label", content, label, 13,
            boldFont, White, TextAnchor.MiddleLeft,
            new Vector2(-143f, y), new Vector2(130f, 31f));
        control.Slider = AddSlider(label + " slider", content,
            new Vector2(20f, y), new Vector2(175f, 28f));
        control.Slider.minValue = Minimum(kind);
        control.Slider.maxValue = Maximum(kind);
        control.Slider.wholeNumbers = IsRgb(kind);
        control.Slider.onValueChanged.AddListener(value => OnNumericChanged(kind, value));
        control.Input = AddInput(label + " value", "0", content,
            new Vector2(157f, y), new Vector2(66f, 34f), true, 9);
        control.SliderFill = control.Slider.fillRect.GetComponent<Image>();
        control.InputRule = control.Input.transform.Find("Input rule")
            .GetComponent<Image>();
        control.Input.onEndEdit.AddListener(value => OnNumericTextChanged(kind, value));
        numericControls.Add(control);
        y -= 41f;
    }

    private void AddToggle(RectTransform content, string label,
        ToggleKind kind, ref float y)
    {
        AddText(label + " label", content, label, 13, boldFont, White,
            TextAnchor.MiddleLeft, new Vector2(-118f, y),
            new Vector2(180f, 31f));
        Button button = AddButton(label + " button", content, "OFF",
            new Vector2(96f, y), new Vector2(188f, 34f), Control);
        RectTransform rail = NewRect("State rail", button.transform,
            new Vector2(-91f, 0f), new Vector2(3f, 27f));
        Image stateRail = rail.gameObject.AddComponent<Image>();
        stateRail.color = Accent;
        stateRail.raycastTarget = false;
        ToggleControl control = new ToggleControl
        {
            Kind = kind,
            Button = button,
            Value = button.GetComponentInChildren<Text>(),
            StateRail = stateRail
        };
        button.onClick.AddListener(() => OnToggleChanged(kind));
        toggleControls.Add(control);
        y -= 39f;
    }

    private void AddColorPresets(RectTransform content, bool outline, ref float y)
    {
        Color[] colors = outline
            ? new[] { Color.black, Color.white, Green, Yellow, Red }
            : new[] { Green, Cyan, Yellow, White, Red };
        string[] names = outline
            ? new[] { "BLACK", "WHITE", "GREEN", "YELLOW", "RED" }
            : new[] { "GREEN", "CYAN", "YELLOW", "WHITE", "RED" };
        for (int i = 0; i < colors.Length; i++)
        {
            Color choice = colors[i];
            Button button = AddButton((outline ? "Outline " : "Color ") + names[i],
                content, names[i], new Vector2(-156f + i * 78f, y),
                new Vector2(74f, 30f), choice);
            Text value = button.GetComponentInChildren<Text>();
            value.fontSize = 10;
            value.color = (choice.r + choice.g + choice.b) > 1.6f
                ? Color.black : White;
            UnityEngine.UI.Outline selectionOutline =
                button.gameObject.AddComponent<UnityEngine.UI.Outline>();
            selectionOutline.effectColor = Accent;
            selectionOutline.effectDistance = new Vector2(2f, 2f);
            selectionOutline.enabled = false;
            button.onClick.AddListener(() =>
            {
                if (currentSettings == null) return;
                CrosshairSettings next = currentSettings.Clone();
                if (outline) next.OutlineColor = choice;
                else next.Color = choice;
                ApplySettings(next);
            });
            colorPresets.Add(new ColorPresetControl
            {
                Button = button,
                Value = choice,
                IsOutline = outline,
                SelectionOutline = selectionOutline
            });
        }
        y -= 39f;
    }

    private void AddActionPair(RectTransform parent, ref float y,
        string leftName, Action leftAction, string rightName, Action rightAction)
    {
        Button left = AddButton(leftName, parent, leftName,
            new Vector2(-82f, y), new Vector2(152f, 34f), Control);
        Button right = AddButton(rightName, parent, rightName,
            new Vector2(82f, y), new Vector2(152f, 34f), Control);
        left.onClick.AddListener(() => leftAction());
        right.onClick.AddListener(() => rightAction());
        y -= 42f;
    }

    private void OnModeChanged(int index)
    {
        if (refreshing || currentSettings == null) return;
        CrosshairSettings next = currentSettings.Clone();
        next.Mode = (CrosshairMode)Mathf.Clamp(index, 0, 2);
        ApplySettings(next);
    }

    private void OnNumericChanged(NumericKind kind, float value)
    {
        if (refreshing || currentSettings == null) return;
        CrosshairSettings next = currentSettings.Clone();
        SetValue(next, kind, value);
        ApplySettings(next);
    }

    private void OnNumericTextChanged(NumericKind kind, string entered)
    {
        if (refreshing || currentSettings == null) return;
        for (int i = 0; i < numericControls.Count; i++)
            if (numericControls[i].Kind == kind)
                numericControls[i].HasDisplayedValue = false;
        float value;
        bool parsed = float.TryParse(entered, NumberStyles.Float,
            CultureInfo.InvariantCulture, out value) ||
            float.TryParse(entered, NumberStyles.Float,
                CultureInfo.CurrentCulture, out value);
        if (!parsed || float.IsNaN(value) || float.IsInfinity(value))
        {
            SetStatus("Enter a valid number.", White);
            RefreshControls();
            return;
        }
        CrosshairSettings next = currentSettings.Clone();
        SetValue(next, kind, Mathf.Clamp(value, Minimum(kind), Maximum(kind)));
        ApplySettings(next);
    }

    private void OnToggleChanged(ToggleKind kind)
    {
        if (currentSettings == null) return;
        CrosshairSettings next = currentSettings.Clone();
        switch (kind)
        {
            case ToggleKind.Dot: next.CenterDot = !next.CenterDot; break;
            case ToggleKind.TShape: next.TShape = !next.TShape; break;
            case ToggleKind.Outline: next.Outline = !next.Outline; break;
            case ToggleKind.FollowRecoil: next.FollowRecoil = !next.FollowRecoil; break;
            case ToggleKind.Reloading: next.ShowWhenReloading = !next.ShowWhenReloading; break;
            case ToggleKind.Sprinting: next.ShowWhenSprinting = !next.ShowWhenSprinting; break;
            case ToggleKind.ShotgunIndicator: next.ShotgunSpreadIndicator = !next.ShotgunSpreadIndicator; break;
            case ToggleKind.Melee: next.ShowOnMelee = !next.ShowOnMelee; break;
            case ToggleKind.Utility: next.ShowOnUtility = !next.ShowOnUtility; break;
            case ToggleKind.HideWhenScoped: next.HideWhenScoped = !next.HideWhenScoped; break;
        }
        ApplySettings(next);
    }

    private void ApplySettings(CrosshairSettings next)
    {
        pendingImport = null;
        applyingSettings = true;
        try { CrosshairPresetStore.SetActive(next, false); }
        finally { applyingSettings = false; }
        currentSettings = CrosshairPresetStore.Active;
        RefreshControls();
        RefreshImportState();
        RefreshPreview();
    }

    private void RefreshControls()
    {
        if (currentSettings == null || modeDropdown == null) return;
        refreshing = true;
        modeDropdown.SetValueWithoutNotify((int)currentSettings.Mode);
        modeDropdown.RefreshShownValue();
        for (int i = 0; i < numericControls.Count; i++)
        {
            NumericControl control = numericControls[i];
            float value = GetValue(currentSettings, control.Kind);
            control.Slider.SetValueWithoutNotify(value);
            if (!control.HasDisplayedValue || control.DisplayedValue != value)
            {
                control.Input.SetTextWithoutNotify(FormatValue(control.Kind, value));
                control.DisplayedValue = value;
                control.HasDisplayedValue = true;
            }
            bool enabled = NumericEnabled(currentSettings, control.Kind);
            control.Slider.interactable = enabled;
            control.Input.interactable = enabled;
            control.Label.color = enabled ? White : Muted;
            control.Input.textComponent.color = enabled ? White : Muted;
            control.SliderFill.color = enabled ? Accent :
                new Color(Accent.r, Accent.g, Accent.b, 0.3f);
            control.InputRule.color = new Color(Accent.r, Accent.g, Accent.b,
                enabled ? 0.55f : 0.18f);
        }
        for (int i = 0; i < toggleControls.Count; i++)
        {
            ToggleControl control = toggleControls[i];
            bool on = GetToggle(currentSettings, control.Kind);
            control.Value.text = on ? "ON" : "OFF";
            control.Value.color = on ? Accent : Muted;
            control.Button.image.color = on ? Cs2SettingsUiStyle.Raised : Control;
            control.StateRail.enabled = on;
        }
        for (int i = 0; i < colorPresets.Count; i++)
        {
            ColorPresetControl control = colorPresets[i];
            control.Button.interactable = !control.IsOutline || currentSettings.Outline;
            Color selected = control.IsOutline
                ? currentSettings.OutlineColor : currentSettings.Color;
            control.SelectionOutline.enabled = control.Button.interactable &&
                Mathf.Abs(selected.r - control.Value.r) < 0.005f &&
                Mathf.Abs(selected.g - control.Value.g) < 0.005f &&
                Mathf.Abs(selected.b - control.Value.b) < 0.005f;
        }
        RefreshRecoilDemo();
        refreshing = false;
    }

    private static bool NumericEnabled(CrosshairSettings settings, NumericKind kind)
    {
        if (kind == NumericKind.DotSize) return settings.CenterDot;
        if (kind == NumericKind.OutlineThickness ||
            kind == NumericKind.OutlineRed || kind == NumericKind.OutlineGreen ||
            kind == NumericKind.OutlineBlue) return settings.Outline;
        if (kind == NumericKind.Response)
            return settings.Mode != CrosshairMode.Static;
        if (kind == NumericKind.ExpansionScale || kind == NumericKind.MaxExpansion)
            return settings.Mode != CrosshairMode.Static || settings.ShotgunSpreadIndicator;
        if (kind == NumericKind.HybridLength || kind == NumericKind.HybridThickness)
            return settings.Mode == CrosshairMode.Hybrid || settings.ShotgunSpreadIndicator;
        return true;
    }

    private static bool GetToggle(CrosshairSettings settings, ToggleKind kind)
    {
        switch (kind)
        {
            case ToggleKind.Dot: return settings.CenterDot;
            case ToggleKind.TShape: return settings.TShape;
            case ToggleKind.Outline: return settings.Outline;
            case ToggleKind.FollowRecoil: return settings.FollowRecoil;
            case ToggleKind.Reloading: return settings.ShowWhenReloading;
            case ToggleKind.Sprinting: return settings.ShowWhenSprinting;
            case ToggleKind.ShotgunIndicator: return settings.ShotgunSpreadIndicator;
            case ToggleKind.Melee: return settings.ShowOnMelee;
            case ToggleKind.Utility: return settings.ShowOnUtility;
            default: return settings.HideWhenScoped;
        }
    }

    private static float GetValue(CrosshairSettings settings, NumericKind kind)
    {
        switch (kind)
        {
            case NumericKind.Length: return settings.Length;
            case NumericKind.Thickness: return settings.Thickness;
            case NumericKind.Gap: return settings.Gap;
            case NumericKind.DotSize: return settings.DotSize;
            case NumericKind.OutlineThickness: return settings.OutlineThickness;
            case NumericKind.Red: return settings.Color.r * 255f;
            case NumericKind.Green: return settings.Color.g * 255f;
            case NumericKind.Blue: return settings.Color.b * 255f;
            case NumericKind.OutlineRed: return settings.OutlineColor.r * 255f;
            case NumericKind.OutlineGreen: return settings.OutlineColor.g * 255f;
            case NumericKind.OutlineBlue: return settings.OutlineColor.b * 255f;
            case NumericKind.Opacity: return settings.Opacity * 100f;
            case NumericKind.Response: return settings.DynamicResponseSpeed;
            case NumericKind.ExpansionScale: return settings.DynamicExpansionScale;
            case NumericKind.MaxExpansion: return settings.DynamicMaxExpansion;
            case NumericKind.HybridLength: return settings.HybridOuterLength;
            default: return settings.HybridOuterThickness;
        }
    }

    private static void SetValue(CrosshairSettings settings, NumericKind kind,
        float value)
    {
        switch (kind)
        {
            case NumericKind.Length: settings.Length = value; break;
            case NumericKind.Thickness: settings.Thickness = value; break;
            case NumericKind.Gap: settings.Gap = value; break;
            case NumericKind.DotSize: settings.DotSize = value; break;
            case NumericKind.OutlineThickness: settings.OutlineThickness = value; break;
            case NumericKind.Red: settings.Color =
                new Color(value / 255f, settings.Color.g, settings.Color.b, 1f); break;
            case NumericKind.Green: settings.Color =
                new Color(settings.Color.r, value / 255f, settings.Color.b, 1f); break;
            case NumericKind.Blue: settings.Color =
                new Color(settings.Color.r, settings.Color.g, value / 255f, 1f); break;
            case NumericKind.OutlineRed: settings.OutlineColor =
                new Color(value / 255f, settings.OutlineColor.g, settings.OutlineColor.b, 1f); break;
            case NumericKind.OutlineGreen: settings.OutlineColor =
                new Color(settings.OutlineColor.r, value / 255f, settings.OutlineColor.b, 1f); break;
            case NumericKind.OutlineBlue: settings.OutlineColor =
                new Color(settings.OutlineColor.r, settings.OutlineColor.g, value / 255f, 1f); break;
            case NumericKind.Opacity: settings.Opacity = value / 100f; break;
            case NumericKind.Response: settings.DynamicResponseSpeed = value; break;
            case NumericKind.ExpansionScale: settings.DynamicExpansionScale = value; break;
            case NumericKind.MaxExpansion: settings.DynamicMaxExpansion = value; break;
            case NumericKind.HybridLength: settings.HybridOuterLength = value; break;
            case NumericKind.HybridThickness: settings.HybridOuterThickness = value; break;
        }
    }

    private static float Minimum(NumericKind kind)
    {
        switch (kind)
        {
            case NumericKind.Length: return 1f;
            case NumericKind.Thickness: return 0.5f;
            case NumericKind.Gap: return -16f;
            case NumericKind.DotSize: return 1f;
            case NumericKind.OutlineThickness: return 0f;
            case NumericKind.Response: return 0.5f;
            case NumericKind.HybridLength: return 1f;
            case NumericKind.HybridThickness: return 0.5f;
            default: return 0f;
        }
    }

    private static float Maximum(NumericKind kind)
    {
        switch (kind)
        {
            case NumericKind.Length: return 64f;
            case NumericKind.Thickness: return 16f;
            case NumericKind.Gap: return 64f;
            case NumericKind.DotSize: return 32f;
            case NumericKind.OutlineThickness: return 8f;
            case NumericKind.Response: return 30f;
            case NumericKind.ExpansionScale: return 10f;
            case NumericKind.MaxExpansion: return 200f;
            case NumericKind.HybridLength: return 64f;
            case NumericKind.HybridThickness: return 16f;
            case NumericKind.Opacity: return 100f;
            default: return 255f;
        }
    }

    private static bool IsRgb(NumericKind kind)
    {
        return kind == NumericKind.Red || kind == NumericKind.Green ||
            kind == NumericKind.Blue || kind == NumericKind.OutlineRed ||
            kind == NumericKind.OutlineGreen || kind == NumericKind.OutlineBlue;
    }

    private static string FormatValue(NumericKind kind, float value)
    {
        if (IsRgb(kind) || kind == NumericKind.Opacity)
            return Mathf.RoundToInt(value).ToString(CultureInfo.InvariantCulture);
        return value.ToString("0.##", CultureInfo.InvariantCulture);
    }

    private void OnScenarioChanged(int index)
    {
        if (index == 3)
        {
            CrosshairSettings settings = PreviewSettings();
            float firedExpansion = Mathf.Min(22f * settings.DynamicExpansionScale,
                settings.DynamicMaxExpansion);
            previewExpansion = settings.Mode == CrosshairMode.Static
                ? 0f : firedExpansion;
            previewShotgunExpansion = settings.ShotgunSpreadIndicator
                ? firedExpansion : 0f;
            if (demoRecoil && settings.FollowRecoil)
                previewOffset = new Vector2(3f, 11f);
        }
        RefreshPreview();
    }

    private CrosshairSettings PreviewSettings()
    {
        return pendingImport ?? currentSettings ?? CrosshairSettings.Defaults();
    }

    private void RefreshPreview()
    {
        if (previewRenderer == null) return;
        previewRenderer.Apply(PreviewSettings(), previewExpansion, previewOffset,
            true, previewShotgunExpansion);
    }

    private void RefreshPreviewBackground()
    {
        if (previewBackground == null || backgroundDropdown == null) return;
        int choice = backgroundDropdown.value;
        previewBackground.color = choice == 1
            ? new Color32(232, 235, 225, 255)
            : choice == 2
                ? new Color32(79, 88, 76, 255)
                : new Color32(32, 44, 48, 255);
        if (busyBackground != null) busyBackground.SetActive(choice == 2);
    }

    private void RefreshRecoilDemo()
    {
        if (recoilDemoButton == null || currentSettings == null) return;
        bool canFollow = PreviewSettings().FollowRecoil;
        recoilDemoButton.interactable = canFollow;
        if (!canFollow) demoRecoil = false;
        recoilDemoValue.text = demoRecoil ? "RECOIL DEMO  ON" : "RECOIL DEMO  OFF";
        recoilDemoValue.color = !canFollow ? Muted : demoRecoil ? Accent : White;
        recoilDemoButton.image.color = demoRecoil
            ? Cs2SettingsUiStyle.Raised : Control;
    }

    private void RefreshPresetChoices(string select)
    {
        if (presetDropdown == null) return;
        if (select == null && presetNames.Count > 0 &&
            presetDropdown.value >= 0 && presetDropdown.value < presetNames.Count)
            select = presetNames[presetDropdown.value];
        List<string> labels = new List<string>(16);
        presetNames.Clear();
        IReadOnlyList<string> builtIns = CrosshairPresetStore.BuiltInNames;
        for (int i = 0; i < builtIns.Count; i++)
        {
            presetNames.Add(builtIns[i]);
            labels.Add("BUILT-IN  ·  " + builtIns[i]);
        }
        IReadOnlyList<string> users = CrosshairPresetStore.UserPresetNames;
        for (int i = 0; i < users.Count; i++)
        {
            presetNames.Add(users[i]);
            labels.Add("YOURS  ·  " + users[i]);
        }
        presetDropdown.ClearOptions();
        presetDropdown.AddOptions(labels);
        Cs2SettingsUiStyle.RefreshDropdownHeight(presetDropdown);
        int selected = select != null ? presetNames.IndexOf(select) : -1;
        presetDropdown.SetValueWithoutNotify(selected >= 0 ? selected : 0);
        presetDropdown.RefreshShownValue();
    }

    private string SelectedPreset()
    {
        int index = presetDropdown != null ? presetDropdown.value : -1;
        return index >= 0 && index < presetNames.Count ? presetNames[index] : null;
    }

    private bool IsUserPreset(string name)
    {
        IReadOnlyList<string> users = CrosshairPresetStore.UserPresetNames;
        for (int i = 0; i < users.Count; i++)
            if (string.Equals(users[i], name, StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }

    private void SavePreset()
    {
        string name = presetNameInput.text.Trim();
        if (name.Length == 0)
        {
            SetStatus("Enter a preset name first.", White);
            return;
        }
        if (IsUserPreset(name))
        {
            Confirm("Overwrite your preset ‘" + name + "’?", () =>
            {
                bool saved = CrosshairPresetStore.SaveUserPreset(
                    name, currentSettings, true);
                SetStatus(saved ? "Preset overwritten." : "Could not overwrite preset.",
                    saved ? Accent : White);
                if (saved) RefreshPresetChoices(name);
            });
            return;
        }
        bool success = CrosshairPresetStore.SaveUserPreset(name, currentSettings);
        SetStatus(success ? "Preset saved." : "Could not save that preset name.",
            success ? Accent : White);
        if (success) RefreshPresetChoices(name);
    }

    private void LoadPreset()
    {
        string name = SelectedPreset();
        CrosshairSettings settings;
        if (name == null || !CrosshairPresetStore.TryLoadPreset(name, out settings))
        {
            SetStatus("Choose a valid preset.", White);
            return;
        }
        ApplySettings(settings);
        SetStatus("Loaded preset: " + name + ".", Accent);
    }

    private void DuplicatePreset()
    {
        string source = SelectedPreset();
        string target = presetNameInput.text.Trim();
        if (source == null || target.Length == 0)
        {
            SetStatus("Choose a preset and enter a new name.", White);
            return;
        }
        if (string.Equals(source, target, StringComparison.OrdinalIgnoreCase))
        {
            SetStatus("Choose a different name for the copy.", White);
            return;
        }
        if (IsUserPreset(target))
        {
            Confirm("Overwrite your preset ‘" + target + "’ with a copy of ‘" +
                source + "’?", () =>
            {
                CrosshairSettings sourceSettings;
                bool saved = CrosshairPresetStore.TryLoadPreset(source,
                    out sourceSettings) && CrosshairPresetStore.SaveUserPreset(
                        target, sourceSettings, true);
                SetStatus(saved ? "Preset copied." : "Could not copy preset.",
                    saved ? Accent : White);
                if (saved) RefreshPresetChoices(target);
            });
            return;
        }
        bool success = CrosshairPresetStore.DuplicatePreset(source, target);
        SetStatus(success ? "Preset copied." : "Could not copy preset.",
            success ? Accent : White);
        if (success) RefreshPresetChoices(target);
    }

    private void DeletePreset()
    {
        string name = SelectedPreset();
        if (name == null || !IsUserPreset(name))
        {
            SetStatus("Choose one of your presets to delete.", White);
            return;
        }
        Confirm("Delete your preset ‘" + name + "’?", () =>
        {
            bool deleted = CrosshairPresetStore.DeleteUserPreset(name, true);
            SetStatus(deleted ? "Preset deleted." : "Could not delete preset.",
                deleted ? Accent : White);
            if (deleted) RefreshPresetChoices(null);
        });
    }

    private void ExportCode()
    {
        pendingImport = null;
        shareInput.SetTextWithoutNotify(CrosshairShareCodec.Encode(currentSettings));
        RefreshImportState();
        RefreshPreview();
        SetStatus("Project share code generated.", Accent);
    }

    private void CopyCode()
    {
        if (shareInput.text.Length == 0) ExportCode();
        GUIUtility.systemCopyBuffer = shareInput.text;
        SetStatus("Code copied to clipboard.", Accent);
    }

    private void PasteCode()
    {
        string copied = GUIUtility.systemCopyBuffer;
        if (string.IsNullOrEmpty(copied))
        {
            pendingImport = null;
            RefreshImportState();
            RefreshPreview();
            SetStatus("Clipboard is empty.", White);
            return;
        }
        if (copied.Length > 256)
        {
            pendingImport = null;
            RefreshImportState();
            RefreshPreview();
            SetStatus("Clipboard text is too long for a project code.", White);
            return;
        }
        shareInput.SetTextWithoutNotify(copied.Trim());
        PreviewImport();
    }

    private void PreviewImport()
    {
        CrosshairSettings decoded;
        string error;
        if (!CrosshairShareCodec.TryDecode(shareInput.text, out decoded, out error))
        {
            pendingImport = null;
            RefreshImportState();
            RefreshPreview();
            SetStatus("Import rejected: " + error, White);
            return;
        }
        pendingImport = decoded;
        previewExpansion = 0f;
        previewShotgunExpansion = 0f;
        previewOffset = Vector2.zero;
        RefreshImportState();
        RefreshPreview();
        SetStatus("Import preview ready. Apply it to replace active settings.", Accent);
    }

    private void ApplyImport()
    {
        if (pendingImport == null) return;
        CrosshairSettings accepted = pendingImport;
        pendingImport = null;
        CrosshairPresetStore.SetActive(accepted);
        currentSettings = CrosshairPresetStore.Active;
        RefreshControls();
        RefreshImportState();
        RefreshPreview();
        SetStatus("Imported crosshair applied.", Accent);
    }

    private void CancelImport()
    {
        pendingImport = null;
        RefreshImportState();
        RefreshPreview();
        SetStatus("Import preview canceled.", Muted);
    }

    private void RefreshImportState()
    {
        if (importApplyButton == null) return;
        bool hasPreview = pendingImport != null;
        importApplyButton.interactable = hasPreview;
        importCancelButton.interactable = hasPreview;
        importSummary.text = hasPreview
            ? "PREVIEW ONLY  ·  " + pendingImport.Mode + "  ·  length " +
              pendingImport.Length.ToString("0.0", CultureInfo.InvariantCulture) +
              "  ·  gap " + pendingImport.Gap.ToString("0.0", CultureInfo.InvariantCulture)
            : "No import preview. Active settings are unchanged.";
        importSummary.color = hasPreview ? Accent : Muted;
        RefreshRecoilDemo();
    }

    private void Confirm(string message, Action action)
    {
        confirmationText.text = message;
        confirmedAction = action;
        selectionBeforeConfirmation = EventSystem.current != null
            ? EventSystem.current.currentSelectedGameObject : null;
        confirmation.SetActive(true);
        if (EventSystem.current != null && confirmationCancelButton != null)
            EventSystem.current.SetSelectedGameObject(
                confirmationCancelButton.gameObject);
    }

    private void CloseConfirmation()
    {
        confirmation.SetActive(false);
        if (EventSystem.current != null)
            EventSystem.current.SetSelectedGameObject(
                selectionBeforeConfirmation != null &&
                selectionBeforeConfirmation.activeInHierarchy
                    ? selectionBeforeConfirmation : null);
        selectionBeforeConfirmation = null;
    }

    private void SetStatus(string message, Color color)
    {
        if (statusText == null) return;
        statusText.text = message;
        statusText.color = color;
    }

    private RectTransform BuildScrollArea(string name, RectTransform parent,
        Vector2 position, Vector2 size, float contentHeight)
    {
        RectTransform root = NewRect(name, parent, position, size);
        Image background = root.gameObject.AddComponent<Image>();
        background.color = Surface;
        ScrollRect scroll = root.gameObject.AddComponent<ScrollRect>();
        scroll.horizontal = false;
        scroll.vertical = true;
        scroll.movementType = ScrollRect.MovementType.Clamped;
        scroll.scrollSensitivity = 35f;

        RectTransform viewport = NewRect("Viewport", root, Vector2.zero,
            new Vector2(size.x - 16f, size.y - 8f));
        viewport.gameObject.AddComponent<RectMask2D>();
        scroll.viewport = viewport;

        RectTransform content = NewRect("Content", viewport, Vector2.zero,
            new Vector2(size.x - 25f, contentHeight));
        content.anchorMin = new Vector2(0.5f, 1f);
        content.anchorMax = new Vector2(0.5f, 1f);
        content.pivot = new Vector2(0.5f, 1f);
        content.anchoredPosition = new Vector2(0f, -3f);
        scroll.content = content;

        RectTransform barRect = NewRect("Scroll bar", root,
            new Vector2(size.x * 0.5f - 8f, 0f),
            new Vector2(8f, size.y - 10f));
        Image track = barRect.gameObject.AddComponent<Image>();
        track.color = Cs2SettingsUiStyle.Control;
        Scrollbar bar = barRect.gameObject.AddComponent<Scrollbar>();
        bar.direction = Scrollbar.Direction.BottomToTop;
        bar.colors = Cs2SettingsUiStyle.SelectableColors();
        RectTransform handle = NewRect("Handle", barRect, Vector2.zero,
            Vector2.zero);
        handle.anchorMin = Vector2.zero;
        handle.anchorMax = Vector2.one;
        handle.offsetMin = Vector2.zero;
        handle.offsetMax = Vector2.zero;
        Image thumb = handle.gameObject.AddComponent<Image>();
        thumb.color = Accent;
        bar.targetGraphic = thumb;
        bar.handleRect = handle;
        scroll.verticalScrollbar = bar;
        scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.Permanent;
        scroll.verticalScrollbarSpacing = 0f;
        root.gameObject.AddComponent<Cs2ScrollSelectionFollower>().Initialize(scroll);
        return content;
    }

    private static void AddBlock(RectTransform parent, Vector2 position,
        Vector2 size, Color color)
    {
        RectTransform block = NewRect("Preview scenery", parent, position, size);
        Image image = block.gameObject.AddComponent<Image>();
        image.color = color;
        image.raycastTarget = false;
    }

    private Slider AddSlider(string name, Transform parent, Vector2 position,
        Vector2 size)
    {
        RectTransform rect = NewRect(name, parent, position, size);
        Image hit = rect.gameObject.AddComponent<Image>();
        hit.color = Color.clear;
        Slider slider = rect.gameObject.AddComponent<Slider>();
        slider.direction = Slider.Direction.LeftToRight;

        RectTransform track = NewRect("Track", rect, Vector2.zero,
            new Vector2(size.x, 6f));
        Image trackImage = track.gameObject.AddComponent<Image>();
        trackImage.color = Cs2SettingsUiStyle.Raised;
        trackImage.raycastTarget = false;

        RectTransform fillArea = NewRect("Fill area", rect, Vector2.zero,
            new Vector2(size.x, 6f));
        RectTransform fill = NewRect("Fill", fillArea, Vector2.zero,
            Vector2.zero);
        fill.anchorMin = Vector2.zero;
        fill.anchorMax = Vector2.one;
        fill.offsetMin = Vector2.zero;
        fill.offsetMax = Vector2.zero;
        Image fillImage = fill.gameObject.AddComponent<Image>();
        fillImage.color = Accent;
        fillImage.raycastTarget = false;
        slider.fillRect = fill;

        RectTransform handleArea = NewRect("Handle area", rect, Vector2.zero,
            size);
        RectTransform handlePosition = NewRect("Handle position", handleArea,
            Vector2.zero, Vector2.zero);
        RectTransform handle = NewRect("Handle", handlePosition, Vector2.zero,
            new Vector2(11f, 20f));
        Image handleImage = handle.gameObject.AddComponent<Image>();
        handleImage.color = Accent;
        UnityEngine.UI.Outline handleOutline =
            handle.gameObject.AddComponent<UnityEngine.UI.Outline>();
        handleOutline.effectColor = Surface;
        handleOutline.effectDistance = new Vector2(1f, 1f);
        slider.handleRect = handlePosition;
        slider.targetGraphic = handleImage;
        slider.colors = Cs2SettingsUiStyle.SelectableColors();
        return slider;
    }

    private InputField AddInput(string name, string initialValue, Transform parent,
        Vector2 position, Vector2 size, bool numeric, int limit)
    {
        RectTransform rect = NewRect(name, parent, position, size);
        Image background = rect.gameObject.AddComponent<Image>();
        background.color = Control;
        InputField input = rect.gameObject.AddComponent<InputField>();
        input.targetGraphic = background;
        input.colors = Cs2SettingsUiStyle.SelectableColors();
        input.lineType = InputField.LineType.SingleLine;
        input.selectionColor = new Color(Accent.r, Accent.g, Accent.b, 0.45f);
        input.customCaretColor = true;
        input.caretColor = Accent;
        input.contentType = numeric
            ? InputField.ContentType.DecimalNumber
            : InputField.ContentType.Standard;
        input.characterLimit = limit;
        Text text = AddText("Value", rect, numeric ? initialValue : string.Empty,
            14, boldFont,
            White, numeric ? TextAnchor.MiddleCenter : TextAnchor.MiddleLeft,
            Vector2.zero,
            new Vector2(size.x - (numeric ? 8f : 20f), size.y - 4f));
        text.raycastTarget = false;
        text.horizontalOverflow = HorizontalWrapMode.Overflow;
        input.textComponent = text;
        if (numeric)
            input.SetTextWithoutNotify(initialValue);
        else
        {
            Text placeholder = AddText("Placeholder", rect, initialValue, 12,
                regularFont, Muted, TextAnchor.MiddleLeft, Vector2.zero,
                new Vector2(size.x - 20f, size.y - 4f));
            placeholder.horizontalOverflow = HorizontalWrapMode.Overflow;
            input.placeholder = placeholder;
            input.SetTextWithoutNotify(string.Empty);
        }
        RectTransform rule = NewRect("Input rule", rect,
            new Vector2(0f, -size.y * 0.5f + 1f),
            new Vector2(size.x, 2f));
        Image ruleImage = rule.gameObject.AddComponent<Image>();
        ruleImage.color = new Color(Accent.r, Accent.g, Accent.b, 0.55f);
        ruleImage.raycastTarget = false;
        return input;
    }

    private Dropdown AddDropdown(string name, Transform parent, Vector2 position,
        Vector2 size, string[] options)
    {
        GameObject widget = DefaultControls.CreateDropdown(new DefaultControls.Resources());
        widget.name = name;
        widget.transform.SetParent(parent, false);
        RectTransform rect = widget.GetComponent<RectTransform>();
        Place(rect, position, size);
        Dropdown dropdown = widget.GetComponent<Dropdown>();
        dropdown.ClearOptions();
        dropdown.AddOptions(new List<string>(options));
        Transform arrow = widget.transform.Find("Arrow");
        if (arrow != null)
        {
            Image arrowImage = arrow.GetComponent<Image>();
            if (arrowImage != null) arrowImage.enabled = false;
            Text arrowLabel = AddText("Arrow label", arrow, "▼", 13,
                regularFont, Accent, TextAnchor.MiddleCenter, Vector2.zero,
                new Vector2(20f, 22f));
            arrowLabel.raycastTarget = false;
        }
        Cs2SettingsUiStyle.StyleDropdown(dropdown, regularFont, boldFont, 14);
        return dropdown;
    }

    private Button AddButton(string name, Transform parent, string label,
        Vector2 position, Vector2 size, Color color)
    {
        RectTransform rect = NewRect(name, parent, position, size);
        Image image = rect.gameObject.AddComponent<Image>();
        image.color = color;
        Button button = rect.gameObject.AddComponent<Button>();
        button.targetGraphic = image;
        button.colors = Cs2SettingsUiStyle.SelectableColors();
        Text text = AddText("Label", rect, label, 13, boldFont, White,
            TextAnchor.MiddleCenter, Vector2.zero,
            new Vector2(size.x - 8f, size.y - 4f));
        text.raycastTarget = false;
        return button;
    }

    private static Text AddText(string name, Transform parent, string value,
        int fontSize, Font font, Color color, TextAnchor alignment,
        Vector2 position, Vector2 size)
    {
        RectTransform rect = NewRect(name, parent, position, size);
        Text text = rect.gameObject.AddComponent<Text>();
        text.text = value;
        text.font = font;
        text.fontSize = fontSize;
        text.color = color;
        text.alignment = alignment;
        text.horizontalOverflow = HorizontalWrapMode.Overflow;
        text.verticalOverflow = VerticalWrapMode.Truncate;
        text.raycastTarget = false;
        return text;
    }

    private static RectTransform NewRect(string name, Transform parent,
        Vector2 position, Vector2 size)
    {
        RectTransform rect = new GameObject(name, typeof(RectTransform))
            .GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        Place(rect, position, size);
        return rect;
    }

    private static void Place(RectTransform rect, Vector2 position, Vector2 size)
    {
        bool underScrollContent = rect.parent != null && rect.parent.name == "Content";
        rect.anchorMin = rect.anchorMax = underScrollContent
            ? new Vector2(0.5f, 1f) : new Vector2(0.5f, 0.5f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = position;
        rect.sizeDelta = size;
    }
}
