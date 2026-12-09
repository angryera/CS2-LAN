using System;
using System.Globalization;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// Connects the imported home menu to this project's maps, settings and LAN
/// session. Keep this component and the EventSystem outside HomeView.
/// </summary>
[DisallowMultipleComponent]
public sealed class Cs2MainMenu : MonoBehaviour
{
    public enum View { Home, PlayMaps, HostMaps, Host, Join, Options, Quit, Loading, Error }

    [Tooltip("The imported menu prefab root, separate from this controller.")]
    public GameObject HomeView;

    public View CurrentView { get; private set; }
    public string SelectedMap { get; private set; } = string.Empty;
    public string Status { get; private set; } = string.Empty;
    public bool IsConnecting => joining;
    public bool IsBusy => joining || quitting || Cs2SceneFlow.IsLoading;
    public Cs2MapSelector MapSelector => mapSelector;
    public Cs2SettingsMenu SettingsMenu => settingsMenu;
    public Cs2LanLobbyPanel Lobby => lobby;

    private static readonly Color White = new Color32(240, 243, 243, 255);
    private static readonly Color Muted = new Color32(158, 170, 173, 255);
    private static readonly Color Gold = new Color32(244, 196, 99, 255);
    private static readonly Color ErrorColor = new Color32(255, 122, 106, 255);
    private static readonly Color Panel = new Color32(16, 25, 28, 255);
    private static readonly Color FieldColor = new Color32(25, 40, 45, 255);

    private Cs2MapSelector mapSelector;
    private Cs2SettingsMenu settingsMenu;
    private Cs2LanSession session;
    private Font regularFont;
    private Font boldFont;
    private GameObject overlayCanvas;
    private GameObject serverPanel;
    private GameObject quitPanel;
    private GameObject loadingPanel;
    private Cs2LanLobbyPanel lobby;
    private Text loadingTitle;
    private Text loadingLabel;
    private Text progressLabel;
    private RectTransform progressFill;
    private GameObject progressTrack;
    private Button loadingBack;
    private bool joining;
    private bool startingJoin;
    private bool attemptedJoin;
    private bool quitting;

    private void Awake()
    {
        Time.timeScale = 1f;
        RestoreCursor();
        regularFont = Resources.Load<Font>("Hud/Fonts/Barlow-Regular");
        boldFont = Resources.Load<Font>("Hud/Fonts/Barlow-Semibold");
        if (regularFont == null) regularFont = Resources.GetBuiltinResource<Font>("Arial.ttf");
        if (boldFont == null) boldFont = regularFont;

        if (FindObjectOfType<EventSystem>() == null)
        {
            GameObject events = new GameObject("Main Menu Event System",
                typeof(EventSystem), typeof(StandaloneInputModule));
            events.transform.SetParent(transform, false);
        }
        mapSelector = GetComponent<Cs2MapSelector>();
        if (mapSelector == null) mapSelector = gameObject.AddComponent<Cs2MapSelector>();
        settingsMenu = GetComponent<Cs2SettingsMenu>();
        if (settingsMenu == null) settingsMenu = gameObject.AddComponent<Cs2SettingsMenu>();
        BuildOverlays();
        mapSelector.CloseRequested += ReturnHome;
        mapSelector.MapSelected += SelectMap;
        settingsMenu.BackRequested += ReturnHome;
        ShowView(View.Home);
    }

    private void OnEnable()
    {
        Cs2SceneFlow.Changed += OnSceneFlowChanged;
        BindSession(Cs2LanSession.Instance);
        OnSessionChanged();
        OnSceneFlowChanged();
    }

    private void Start()
    {
        // Every scene object's OnEnable has run by Start, so the serialized
        // EventSystem is ready even when this controller's Awake ran first.
        if (CurrentView == View.Home) ShowView(View.Home);
        Debug.Log("CS2 Viewer: main menu ready.");
    }

    private void OnDisable()
    {
        Cs2SceneFlow.Changed -= OnSceneFlowChanged;
        BindSession(null);
    }

    private void OnDestroy()
    {
        Cs2SceneFlow.Changed -= OnSceneFlowChanged;
        BindSession(null);
        if (mapSelector != null)
        {
            mapSelector.CloseRequested -= ReturnHome;
            mapSelector.MapSelected -= SelectMap;
        }
        if (settingsMenu != null) settingsMenu.BackRequested -= ReturnHome;
        // Unloading this scene is part of a successful join/host. Disconnect
        // only on explicit cancellation, never as an object-lifecycle cleanup.
    }

    private void Update()
    {
        if (!Input.GetKeyDown(KeyCode.Escape) || Cs2SceneFlow.IsLoading || quitting) return;
        if (CurrentView == View.Options && settingsMenu.TryCancelModal()) return;
        if (CurrentView != View.Home) ReturnHome();
    }

    private void LateUpdate() => RestoreCursor();

    public void OpenPlay()
    {
        if (IsBusy) return;
        SetStatus(string.Empty);
        ShowView(View.PlayMaps);
    }

    public void OpenHost()
    {
        if (IsBusy) return;
        SetStatus(string.Empty);
        ShowView(View.HostMaps);
    }

    public void OpenJoin()
    {
        if (IsBusy) return;
        attemptedJoin = false;
        lobby.ShowBrowser();
        ShowView(View.Join);
        RefreshServerControls();
    }

    public void OpenOptions()
    {
        if (IsBusy) return;
        ShowView(View.Options);
    }

    public void RequestQuit()
    {
        if (IsBusy) return;
        ShowView(View.Quit);
    }

    public void ReturnHome()
    {
        if (Cs2SceneFlow.IsLoading || quitting) return;
        CancelJoin();
        ShowView(View.Home);
        SetStatus(string.Empty);
    }

    private void SelectMap(string scene)
    {
        if (IsBusy || (CurrentView != View.PlayMaps && CurrentView != View.HostMaps)) return;
        if (!Cs2SceneFlow.IsPlayableMap(scene) &&
            !(CurrentView == View.PlayMaps && scene == Cs2SceneFlow.TrainingScene &&
              Application.CanStreamedLevelBeLoaded(scene)))
        {
            ShowLoadError("This map is not included in this build.");
            return;
        }
        SelectedMap = scene;
        if (CurrentView == View.HostMaps)
        {
            lobby.ShowHost(SelectedMap);
            SetStatus("Your server will appear automatically in the LAN server list.");
            ShowView(View.Host);
            RefreshServerControls();
        }
        else if (!Cs2SceneFlow.Play(scene))
            ShowLoadError("The selected map could not be started.");
    }

    private void CreateServer(Cs2LanHostOptions options)
    {
        if (IsBusy || CurrentView != View.Host) return;
        if (!Cs2SceneFlow.Host(SelectedMap, options))
            SetStatus("The server could not be started. Choose an available map and try again.", true);
    }

    private void JoinServer(Cs2LanServer server)
    {
        if (IsBusy || CurrentView != View.Join || server == null || server.IsFull || !server.IsCompatible) return;
        BindSession(Cs2LanSession.EnsureInstance());
        attemptedJoin = joining = true;
        RefreshServerControls();
        startingJoin = true;
        string failure = null;
        try { joining = Cs2SceneFlow.Join(server.Address, server.Port); }
        catch (Exception exception)
        {
            joining = false;
            session.LeaveScene();
            failure = "Could not connect: " + exception.Message;
            Debug.LogException(exception);
        }
        finally { startingJoin = false; }
        OnSessionChanged();
        if (failure != null) SetStatus(failure, true);
    }

    public static bool TryParsePort(string value, out int port)
    {
        value = value == null ? string.Empty : value.Trim();
        return int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out port)
            && port >= 1 && port <= 65535;
    }

    public static bool TryParseIpv4(string value, out string address)
    {
        address = null;
        if (string.IsNullOrWhiteSpace(value)) return false;
        string[] parts = value.Trim().Split('.');
        if (parts.Length != 4) return false;
        for (int i = 0; i < parts.Length; i++)
        {
            // Avoid shorthand, signs, hex, whitespace inside octets and octal
            // interpretations: the submitted address is always decimal IPv4.
            if (parts[i].Length < 1 || parts[i].Length > 3) return false;
            for (int j = 0; j < parts[i].Length; j++)
                if (parts[i][j] < '0' || parts[i][j] > '9') return false;
            if (!byte.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out byte octet))
                return false;
            parts[i] = octet.ToString(CultureInfo.InvariantCulture);
        }
        address = string.Join(".", parts);
        return true;
    }

    private void BindSession(Cs2LanSession next)
    {
        if (session == next) return;
        if (session != null) session.StateChanged -= OnSessionChanged;
        session = next;
        if (session != null) session.StateChanged += OnSessionChanged;
    }

    private void OnSessionChanged()
    {
        if (startingJoin || CurrentView != View.Join || !attemptedJoin) return;
        joining = session != null && session.IsClient;
        SetStatus(session != null ? session.Status : "The LAN session is unavailable.", !joining);
        RefreshServerControls();
    }

    private void CancelJoin()
    {
        if (!joining) return;
        joining = false;
        attemptedJoin = false;
        if (session != null) session.LeaveScene();
    }

    private void OnSceneFlowChanged()
    {
        if (overlayCanvas == null) return;
        if (Cs2SceneFlow.IsLoading)
        {
            ShowView(View.Loading);
            Status = Cs2SceneFlow.LoadingLabel;
            loadingTitle.text = "LOADING";
            loadingLabel.text = Status;
            float progress = Mathf.Clamp01(Cs2SceneFlow.LoadingProgress);
            progressFill.anchorMax = new Vector2(progress, 1f);
            progressLabel.text = Mathf.RoundToInt(progress * 100f) + "%";
        }
        else if (CurrentView == View.Loading)
        {
            if (!string.IsNullOrEmpty(Cs2SceneFlow.LoadingLabel))
            {
                CancelJoin();
                ShowLoadError(Cs2SceneFlow.LoadingLabel);
            }
            else ShowView(View.Home);
        }
    }

    private void ShowLoadError(string message)
    {
        Status = message;
        ShowView(View.Error);
        loadingTitle.text = "UNABLE TO LOAD";
        loadingLabel.text = message;
    }

    private void ShowView(View view)
    {
        CurrentView = view;
        if (HomeView != null) HomeView.SetActive(view == View.Home);
        if (mapSelector != null)
        {
            mapSelector.IncludeTraining = view != View.HostMaps;
            mapSelector.SetOpen(view == View.PlayMaps || view == View.HostMaps);
        }
        if (settingsMenu != null) settingsMenu.SetOpen(view == View.Options);
        bool showServer = view == View.Host || view == View.Join;
        bool showLoading = view == View.Loading || view == View.Error;
        serverPanel.SetActive(showServer);
        quitPanel.SetActive(view == View.Quit);
        loadingPanel.SetActive(showLoading);
        overlayCanvas.SetActive(showServer || showLoading || view == View.Quit);
        progressTrack.SetActive(view == View.Loading);
        progressLabel.gameObject.SetActive(view == View.Loading);
        loadingBack.gameObject.SetActive(view == View.Error);
        RestoreCursor();
        if (EventSystem.current != null && view != View.Options)
        {
            GameObject selection = null;
            if (view == View.Home && HomeView != null)
            {
                foreach (Button button in HomeView.GetComponentsInChildren<Button>())
                {
                    if (!button.IsActive() || !button.IsInteractable()) continue;
                    selection = button.gameObject;
                    break;
                }
            }
            else if (showServer) selection = lobby.DefaultSelection;
            else if (view == View.Quit)
            {
                Button cancel = quitPanel.GetComponentInChildren<Button>();
                if (cancel != null) selection = cancel.gameObject;
            }
            else if (view == View.Error) selection = loadingBack.gameObject;
            EventSystem.current.SetSelectedGameObject(selection);
        }
    }

    private void RefreshServerControls() => lobby.SetBusy(IsBusy);

    private void SetStatus(string message, bool error = false)
    {
        Status = message ?? string.Empty;
        lobby.SetStatus(Status, error);
    }

    private void ConfirmQuit()
    {
        if (IsBusy) return;
        quitting = true;
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }

    private void BuildOverlays()
    {
        overlayCanvas = new GameObject("Main Menu Overlays", typeof(RectTransform),
            typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        overlayCanvas.transform.SetParent(transform, false);
        Canvas canvas = overlayCanvas.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 300;
        CanvasScaler scaler = overlayCanvas.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;
        RectTransform root = overlayCanvas.GetComponent<RectTransform>();
        Image shade = MakeImage("Background", root, new Color(0.012f, 0.016f, 0.018f, 0.97f));
        Stretch(shade.rectTransform);
        BuildServerPanel(root);
        BuildQuitPanel(root);
        BuildLoadingPanel(root);
    }

    private void BuildServerPanel(RectTransform root)
    {
        serverPanel = new GameObject("LAN lobby", typeof(RectTransform));
        serverPanel.transform.SetParent(root, false);
        lobby = serverPanel.AddComponent<Cs2LanLobbyPanel>();
        lobby.HostRequested += CreateServer;
        lobby.JoinRequested += JoinServer;
        lobby.BackRequested += ReturnHome;
    }

    private void BuildQuitPanel(RectTransform root)
    {
        RectTransform panel = MakePanel("Exit confirmation", root, new Vector2(680f, 330f));
        quitPanel = panel.gameObject;
        MakeText("Title", panel, "EXIT GAME?", new Vector2(0f, 91f), new Vector2(584f, 56f), 38, White);
        MakeText("Description", panel, "Close the application and return to your desktop.", new Vector2(0f, 27f),
            new Vector2(584f, 64f), 20, Muted, false).horizontalOverflow = HorizontalWrapMode.Wrap;
        MakeButton("Cancel", panel, "CANCEL", new Vector2(-146f, -100f), new Vector2(260f, 48f), false, ReturnHome);
        MakeButton("Exit", panel, "EXIT GAME", new Vector2(146f, -100f), new Vector2(260f, 48f), true, ConfirmQuit);
    }

    private void BuildLoadingPanel(RectTransform root)
    {
        RectTransform panel = MakePanel("Scene loading", root, new Vector2(780f, 360f));
        loadingPanel = panel.gameObject;
        loadingTitle = MakeText("Title", panel, "LOADING", new Vector2(0f, 105f), new Vector2(684f, 56f), 38, White);
        loadingLabel = MakeText("Loading status", panel, "", new Vector2(0f, 25f), new Vector2(684f, 84f), 20, Muted, false);
        loadingLabel.horizontalOverflow = HorizontalWrapMode.Wrap;
        RectTransform track = MakeRect("Progress track", panel, new Vector2(0f, -64f), new Vector2(684f, 6f));
        progressTrack = track.gameObject;
        Image backing = MakeImage("Track", track, FieldColor);
        Stretch(backing.rectTransform);
        Image fill = MakeImage("Progress", track, Gold);
        progressFill = fill.rectTransform;
        Stretch(progressFill);
        progressFill.anchorMax = new Vector2(0f, 1f);
        progressLabel = MakeText("Percentage", panel, "0%", new Vector2(0f, -108f), new Vector2(684f, 32f), 19, Gold);
        loadingBack = MakeButton("Back home", panel, "MAIN MENU", new Vector2(210f, -112f), new Vector2(264f, 48f), false, ReturnHome);
    }

    private RectTransform MakePanel(string name, RectTransform root, Vector2 size)
    {
        RectTransform panel = MakeRect(name, root, Vector2.zero, size);
        Image backing = MakeImage("Panel backing", panel, Panel);
        Stretch(backing.rectTransform);
        MakeRule(panel, size.y * 0.5f, size.x);
        return panel;
    }

    private static void MakeRule(RectTransform parent, float y, float width)
    {
        Image line = MakeImage("Rule", parent, new Color(1f, 1f, 1f, 0.15f));
        Place(line.rectTransform, new Vector2(0f, y), new Vector2(width, 1f));
        line.raycastTarget = false;
    }

    private Button MakeButton(string name, RectTransform parent, string label,
        Vector2 position, Vector2 size, bool primary, Action clicked)
    {
        RectTransform rect = MakeRect(name, parent, position, size);
        Image image = rect.gameObject.AddComponent<Image>();
        Button button = rect.gameObject.AddComponent<Button>();
        button.targetGraphic = image;
        button.colors = new ColorBlock
        {
            normalColor = primary ? Gold : FieldColor,
            highlightedColor = primary ? new Color(1f, 0.88f, 0.57f, 1f) : new Color(0.23f, 0.30f, 0.32f, 1f),
            pressedColor = primary ? new Color(0.75f, 0.56f, 0.25f, 1f) : new Color(0.32f, 0.38f, 0.38f, 1f),
            selectedColor = primary ? Gold : new Color(0.20f, 0.25f, 0.26f, 1f),
            disabledColor = new Color(0.30f, 0.33f, 0.34f, 1f),
            colorMultiplier = 1f,
            fadeDuration = 0.12f
        };
        Text text = MakeText("Label", rect, label, Vector2.zero, size, 18, primary ? Panel : White);
        text.alignment = TextAnchor.MiddleCenter;
        Stretch(text.rectTransform);
        button.onClick.AddListener(() => clicked());
        return button;
    }

    private Text MakeText(string name, RectTransform parent, string value, Vector2 position,
        Vector2 size, int fontSize, Color color, bool bold = true)
    {
        RectTransform rect = MakeRect(name, parent, position, size);
        Text text = rect.gameObject.AddComponent<Text>();
        text.text = value;
        text.font = bold ? boldFont : regularFont;
        text.fontSize = fontSize;
        text.color = color;
        text.alignment = TextAnchor.MiddleLeft;
        text.horizontalOverflow = HorizontalWrapMode.Overflow;
        text.verticalOverflow = VerticalWrapMode.Truncate;
        text.raycastTarget = false;
        return text;
    }

    private static RectTransform MakeRect(string name, RectTransform parent, Vector2 position, Vector2 size)
    {
        RectTransform rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        Place(rect, position, size);
        return rect;
    }

    private static Image MakeImage(string name, RectTransform parent, Color color)
    {
        Image image = new GameObject(name, typeof(RectTransform), typeof(Image)).GetComponent<Image>();
        image.transform.SetParent(parent, false);
        image.color = color;
        return image;
    }

    private static void Place(RectTransform rect, Vector2 position, Vector2 size)
    {
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = position;
        rect.sizeDelta = size;
    }

    private static void Stretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
    }

    private static string DisplayMapName(string scene)
    {
        if (scene == "fy_2000") return "$2000$";
        if (scene == "de_dust2") return "DUST II";
        if (scene == "de_inferno") return "INFERNO";
        if (scene == "de_nuke") return "NUKE";
        return scene;
    }

    private static void RestoreCursor()
    {
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
    }
}
