using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>In-match access to the same LAN setup and browser used by the home menu.</summary>
[DisallowMultipleComponent]
public sealed class Cs2LanMenu : MonoBehaviour
{
    public bool IsOpen { get; private set; }
    public Cs2LanLobbyPanel Lobby => lobby;
    public event Action<Cs2LanHostOptions> HostRequested;
    public event Action<string, int> JoinRequested;
    public event Action LeaveRequested;
    public event Action BackRequested;

    private GameObject canvasObject, overview;
    private Cs2LanLobbyPanel lobby;
    private Text title, detail, status;
    private Button create, browse, leave;
    private bool connected, hosting;
    private string lastStatus = "Create a server or browse matches on your local network.";
    private Font regular, bold;
    private static readonly Color Gold = new Color32(244, 196, 99, 255);
    private static readonly Color White = new Color32(240, 243, 243, 255);
    private static readonly Color Muted = new Color32(158, 170, 173, 255);
    private static readonly Color Panel = new Color32(16, 25, 28, 255);

    private void Awake()
    {
        regular = Resources.Load<Font>("Hud/Fonts/Barlow-Regular");
        bold = Resources.Load<Font>("Hud/Fonts/Barlow-Semibold");
        if (regular == null) regular = Resources.GetBuiltinResource<Font>("Arial.ttf");
        if (bold == null) bold = regular;
        if (EventSystem.current == null)
        {
            GameObject events = new GameObject("CS2 UI Event System", typeof(EventSystem), typeof(StandaloneInputModule));
            DontDestroyOnLoad(events);
        }
        Build();
        SetOpen(false);
    }

    public void SetOpen(bool value)
    {
        IsOpen = value;
        canvasObject.SetActive(value);
        if (value) ShowOverview();
    }

    public void SetStatus(string message)
    {
        lastStatus = message ?? string.Empty;
        status.text = lastStatus;
        lobby.SetStatus(lastStatus);
        UpdateDetails();
    }

    public void SetSession(bool isConnected, bool isHost, string endpoint)
    {
        bool wasConnected = connected;
        connected = isConnected;
        hosting = isHost;
        UpdateDetails();
        if (IsOpen && (connected || wasConnected)) ShowOverview();
    }

    private void ShowOverview()
    {
        lobby.gameObject.SetActive(false);
        overview.SetActive(true);
        UpdateDetails();
        if (EventSystem.current != null)
            EventSystem.current.SetSelectedGameObject(connected ? leave.gameObject : create.gameObject);
    }

    private void UpdateDetails()
    {
        if (title == null) return;
        title.text = connected ? (hosting ? "YOUR LAN SERVER" : "LAN SESSION") : "PLAY ON LAN";
        Cs2LanSession session = Cs2LanSession.Instance;
        if (connected && session != null)
        {
            Cs2LanHostOptions options = session.HostOptions;
            detail.text = options.ServerName + "\n" + Cs2LanLobbyPanel.DisplayMap(SceneManager.GetActiveScene().name) +
                "  /  " + session.PlayerCount + " / " + options.PlayerLimit + " PLAYERS" +
                "  /  FRIENDLY FIRE " + (options.FriendlyFire ? "ON" : "OFF");
        }
        else detail.text = "CURRENT MAP  /  " + Cs2LanLobbyPanel.DisplayMap(SceneManager.GetActiveScene().name) +
            "\nHost a match here, or find a server on your LAN.";
        create.gameObject.SetActive(!connected);
        browse.gameObject.SetActive(!connected);
        leave.gameObject.SetActive(connected);
        status.text = lastStatus;
    }

    private void OpenHost()
    {
        overview.SetActive(false);
        lobby.ShowHost(SceneManager.GetActiveScene().name);
        lobby.gameObject.SetActive(true);
        FocusLobby();
    }

    private void OpenBrowser()
    {
        overview.SetActive(false);
        lobby.ShowBrowser();
        lobby.gameObject.SetActive(true);
        FocusLobby();
    }

    private void FocusLobby()
    {
        if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(lobby.DefaultSelection);
    }

    private void Build()
    {
        canvasObject = new GameObject("CS2 LAN Menu", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        canvasObject.transform.SetParent(transform, false);
        Canvas canvas = canvasObject.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 250;
        CanvasScaler scaler = canvasObject.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
        RectTransform root = (RectTransform)canvasObject.transform;
        Image shade = Rect("Shade", root, Vector2.zero, Vector2.zero).gameObject.AddComponent<Image>();
        shade.color = new Color(.012f, .016f, .018f, .94f);
        shade.rectTransform.anchorMin = Vector2.zero;
        shade.rectTransform.anchorMax = Vector2.one;
        RectTransform panel = Rect("LAN overview", root, Vector2.zero, new Vector2(980, 570));
        overview = panel.gameObject;
        panel.gameObject.AddComponent<Image>().color = Panel;
        Label(panel, "Section", "CS2  /  LOCAL NETWORK", 16, Gold, 220, 34);
        title = Label(panel, "Title", "PLAY ON LAN", 40, White, 160, 64);
        detail = Label(panel, "Session details", "", 22, White, 62, 110);
        status = Label(panel, "LAN status", "", 18, Muted, -122, 96);
        create = Button(panel, "Create LAN server", "CREATE SERVER", -224, -36, true, OpenHost);
        browse = Button(panel, "Browse LAN servers", "BROWSE SERVERS", 224, -36, true, OpenBrowser);
        leave = Button(panel, "Leave session", "LEAVE SESSION", 224, -36, true, () => LeaveRequested?.Invoke());
        Button(panel, "Back", "BACK", -224, -222, false, () => BackRequested?.Invoke());
        GameObject lobbyObject = new GameObject("LAN lobby", typeof(RectTransform));
        lobbyObject.transform.SetParent(root, false);
        lobby = lobbyObject.AddComponent<Cs2LanLobbyPanel>();
        lobby.HostRequested += options => { SetStatus("Starting your LAN server..."); HostRequested?.Invoke(options); };
        lobby.JoinRequested += server => { SetStatus("Joining " + server.Name + "..."); JoinRequested?.Invoke(server.Address, server.Port); };
        lobby.BackRequested += ShowOverview;
        lobbyObject.SetActive(false);
        UpdateDetails();
    }

    private Text Label(RectTransform parent, string name, string value, int size, Color color, float y, float height)
    {
        Text text = Rect(name, parent, new Vector2(0, y), new Vector2(884, height)).gameObject.AddComponent<Text>();
        text.text = value;
        text.font = size >= 30 ? bold : regular;
        text.fontSize = size;
        text.color = color;
        text.supportRichText = false;
        text.alignment = TextAnchor.MiddleLeft;
        text.horizontalOverflow = HorizontalWrapMode.Wrap;
        text.verticalOverflow = VerticalWrapMode.Truncate;
        text.raycastTarget = false;
        return text;
    }

    private Button Button(RectTransform parent, string name, string text, float x, float y, bool primary, Action action)
    {
        RectTransform rect = Rect(name, parent, new Vector2(x, y), new Vector2(436, 54));
        Image image = rect.gameObject.AddComponent<Image>();
        Button button = rect.gameObject.AddComponent<Button>();
        button.targetGraphic = image;
        button.colors = new ColorBlock { normalColor = primary ? Gold : new Color32(30, 43, 47, 255),
            highlightedColor = new Color32(250, 214, 136, 255), pressedColor = new Color32(180, 145, 80, 255),
            selectedColor = primary ? Gold : new Color32(55, 72, 76, 255), disabledColor = Color.gray,
            colorMultiplier = 1, fadeDuration = .12f };
        Text label = Label(rect, "Label", text, 20, primary ? Panel : White, 0, 54);
        label.rectTransform.sizeDelta = new Vector2(416, 54);
        label.alignment = TextAnchor.MiddleCenter;
        button.onClick.AddListener(() => action());
        return button;
    }

    private static RectTransform Rect(string name, Transform parent, Vector2 position, Vector2 size)
    {
        RectTransform rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(.5f, .5f);
        rect.anchoredPosition = position;
        rect.sizeDelta = size;
        return rect;
    }
}
