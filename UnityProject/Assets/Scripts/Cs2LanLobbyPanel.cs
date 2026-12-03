using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>Shared host setup and discovered-server browser for home and pause menus.</summary>
public sealed class Cs2LanLobbyPanel : MonoBehaviour
{
    private static readonly Color White = new Color32(240, 243, 243, 255);
    private static readonly Color Muted = new Color32(158, 170, 173, 255);
    private static readonly Color Gold = new Color32(244, 196, 99, 255);
    private static readonly Color Panel = new Color32(16, 25, 28, 255);
    private static readonly Color Field = new Color32(30, 43, 47, 255);
    private enum StatusSource { Discovery, Selection, Message }
    private sealed class Row
    {
        public string Key;
        public Cs2LanServer Server;
        public Button Button;
        public Text Name, Map, Players, Rules, Ping;
    }

    public event Action<Cs2LanHostOptions> HostRequested;
    public event Action<Cs2LanServer> JoinRequested;
    public event Action BackRequested;
    public bool IsBrowsing => browsing;
    public int PlayerLimit => playerLimit;
    public bool FriendlyFire => friendlyFire;
    public string Status => statusText != null ? statusText.text : string.Empty;
    public InputField ServerNameInput => nameInput;
    public GameObject DefaultSelection => busy ? backButton.gameObject :
        browsing ? refreshButton.gameObject : nameInput.gameObject;
    public Cs2LanServer SelectedServer => FindSelected();

    private Font regular, bold;
    private GameObject hostView, browserView;
    private Text title, hint, mapText, playerText, rulesText, statusText, emptyText, submitText, backText;
    private InputField nameInput;
    private Button fewer, more, rules, submitButton, refreshButton, backButton;
    private RectTransform content;
    private readonly List<Row> rows = new List<Row>();
    private Cs2LanDiscovery discovery;
    private bool browsing, busy, friendlyFire;
    private StatusSource statusSource;
    private int playerLimit = 10;
    private string selectedKey;

    private void Awake()
    {
        regular = Resources.Load<Font>("Hud/Fonts/Barlow-Regular");
        bold = Resources.Load<Font>("Hud/Fonts/Barlow-Semibold");
        if (regular == null) regular = Resources.GetBuiltinResource<Font>("Arial.ttf");
        if (bold == null) bold = regular;
        Build();
    }

    private void OnEnable() { if (browsing && !busy) BeginBrowsing(); }
    private void OnDisable() => EndBrowsing();
    private void OnDestroy() => EndBrowsing();

    public void ShowHost(string map)
    {
        EndBrowsing();
        browsing = busy = false;
        title.text = "CREATE SERVER";
        hint.text = "Set up a match for players on your local network.";
        mapText.text = DisplayMap(map);
        hostView.SetActive(true);
        browserView.SetActive(false);
        refreshButton.gameObject.SetActive(false);
        SetStatus("Your server will appear automatically in the LAN server list.");
        RefreshControls();
    }

    public void ShowBrowser()
    {
        browsing = true;
        busy = false;
        statusSource = StatusSource.Discovery;
        selectedKey = null;
        title.text = "LAN SERVERS";
        hint.text = "Choose a server on your local network and join the match.";
        hostView.SetActive(false);
        browserView.SetActive(true);
        refreshButton.gameObject.SetActive(true);
        if (isActiveAndEnabled) BeginBrowsing();
        RefreshControls();
    }

    public void SetBusy(bool value)
    {
        if (busy == value) { RefreshControls(); return; }
        busy = value;
        if (browsing)
        {
            if (busy) EndBrowsing();
            else if (isActiveAndEnabled) BeginBrowsing();
        }
        RefreshControls();
        Focus(DefaultSelection);
    }

    public void SetStatus(string message, bool error = false)
    {
        // Connection results survive automatic list updates until the player
        // selects another server, refreshes, or opens another lobby view.
        statusSource = StatusSource.Message;
        ShowStatus(message, error);
    }

    private void ShowStatus(string message, bool error = false)
    {
        statusText.text = message ?? string.Empty;
        statusText.color = error ? new Color32(255, 144, 126, 255) : Muted;
    }

    private void BeginBrowsing()
    {
        if (discovery == null) discovery = Cs2LanDiscovery.EnsureInstance();
        discovery.ServersChanged -= UpdateServers;
        discovery.ServersChanged += UpdateServers;
        discovery.StartBrowsing();
        UpdateServers();
    }

    private void EndBrowsing()
    {
        if (discovery == null) return;
        discovery.ServersChanged -= UpdateServers;
        discovery.StopBrowsing();
    }

    private void RefreshServers()
    {
        if (busy || discovery == null) return;
        statusSource = StatusSource.Discovery;
        discovery.Refresh();
        UpdateServers();
    }

    private static string Key(Cs2LanServer server) => server.Id + ":" + server.Port;

    private Cs2LanServer FindSelected()
    {
        if (discovery == null || selectedKey == null) return null;
        foreach (Cs2LanServer server in discovery.Servers)
            if (Key(server) == selectedKey) return server;
        return null;
    }

    private void UpdateServers()
    {
        if (!browsing || busy || discovery == null) return;
        string focusedServerKey = null;
        GameObject focused = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
        foreach (Row row in rows)
            if (row.Button.gameObject == focused) { focusedServerKey = row.Key; break; }
        IReadOnlyList<Cs2LanServer> servers = discovery.Servers;
        while (rows.Count < servers.Count) rows.Add(BuildRow(rows.Count));
        for (int i = 0; i < rows.Count; i++)
        {
            Row row = rows[i];
            row.Button.gameObject.SetActive(i < servers.Count);
            if (i >= servers.Count) { row.Server = null; continue; }
            Cs2LanServer server = servers[i];
            row.Key = Key(server);
            row.Server = server;
            row.Name.text = server.Name;
            row.Map.text = DisplayMap(server.Map);
            row.Players.text = server.Players + " / " + server.MaxPlayers + (server.IsFull ? "  FULL" : "");
            row.Rules.text = server.IsCompatible ? (server.FriendlyFire ? "ON" : "OFF") : "UPDATE NEEDED";
            row.Rules.color = server.IsCompatible ? Muted : Gold;
            row.Ping.text = server.PingMilliseconds + " ms";
        }
        content.sizeDelta = new Vector2(0, Mathf.Max(330, servers.Count * 66));
        emptyText.gameObject.SetActive(servers.Count == 0);
        emptyText.text = "NO SERVERS FOUND\nCreate a server on another computer on this LAN.\nThis list refreshes automatically.";
        Cs2LanServer selected = FindSelected();
        if (selected == null)
        {
            selectedKey = null;
            if (statusSource == StatusSource.Selection) statusSource = StatusSource.Discovery;
        }
        if (statusSource == StatusSource.Selection) ShowSelectionStatus(selected);
        else if (statusSource == StatusSource.Discovery) ShowStatus(discovery.Status);
        RefreshControls();
        // Row objects are reused as the sorted list changes. Keep keyboard
        // focus on the same server, or return to Refresh if it disappeared.
        if (focusedServerKey != null)
        {
            GameObject nextFocus = DefaultSelection;
            foreach (Row row in rows)
                if (row.Server != null && row.Key == focusedServerKey)
                {
                    nextFocus = row.Button.gameObject;
                    break;
                }
            Focus(nextFocus);
        }
    }

    private void SelectServer(Row row)
    {
        if (busy || row.Server == null) return;
        selectedKey = row.Key;
        statusSource = StatusSource.Selection;
        ShowSelectionStatus(row.Server);
        RefreshControls();
    }

    private void ShowSelectionStatus(Cs2LanServer server)
    {
        ShowStatus(!server.IsCompatible ? "This server uses a different game build. Both players need the same version." :
            server.IsFull ? "This server is full. Choose another server or wait for a free place." :
            "Join " + server.Name + " on " + DisplayMap(server.Map) + ".", !server.IsCompatible || server.IsFull);
    }

    private void Submit()
    {
        if (busy) return;
        if (!browsing)
        {
            if (string.IsNullOrWhiteSpace(nameInput.text))
            {
                SetStatus("Enter a name for your server.", true);
                return;
            }
            HostRequested?.Invoke(new Cs2LanHostOptions
            {
                ServerName = nameInput.text.Trim(), PlayerLimit = playerLimit, FriendlyFire = friendlyFire
            }.ValidatedCopy());
            return;
        }
        Cs2LanServer server = FindSelected();
        if (server == null || server.IsFull || !server.IsCompatible)
        {
            SetStatus("Select an available server from the list.", true);
            RefreshControls();
            return;
        }
        JoinRequested?.Invoke(server);
    }

    private void RefreshControls()
    {
        EventSystem events = EventSystem.current;
        GameObject previousFocus = events != null ? events.currentSelectedGameObject : null;
        bool ownedFocus = previousFocus != null && previousFocus.transform.IsChildOf(transform);
        nameInput.interactable = !busy;
        fewer.interactable = !busy && playerLimit > Cs2LanHostOptions.MinPlayers;
        more.interactable = !busy && playerLimit < Cs2LanHostOptions.MaxPlayers;
        rules.interactable = !busy;
        refreshButton.interactable = !busy;
        playerText.text = playerLimit + " PLAYERS";
        rulesText.text = friendlyFire ? "FRIENDLY FIRE: ON" : "FRIENDLY FIRE: OFF";
        rulesText.color = friendlyFire ? Gold : White;
        Cs2LanServer selected = FindSelected();
        submitButton.interactable = !busy && (!browsing || selected != null && selected.IsCompatible && !selected.IsFull);
        submitText.text = browsing ? (busy ? "CONNECTING..." : "JOIN SERVER") : "CREATE SERVER";
        backText.text = busy ? "CANCEL CONNECTION" : "BACK";
        foreach (Row row in rows)
        {
            row.Button.interactable = !busy;
            ColorBlock colors = row.Button.colors;
            colors.normalColor = row.Key == selectedKey ? new Color32(64, 64, 45, 255) : Field;
            row.Button.colors = colors;
        }
        if (ownedFocus)
        {
            GameObject currentFocus = events.currentSelectedGameObject;
            Selectable selectable = currentFocus != null ? currentFocus.GetComponent<Selectable>() : null;
            if (currentFocus == null || !currentFocus.activeInHierarchy ||
                selectable != null && !selectable.IsInteractable()) Focus(DefaultSelection);
        }
    }

    private void Focus(GameObject target)
    {
        if (!isActiveAndEnabled || EventSystem.current == null || target == null || !target.activeInHierarchy) return;
        Selectable selectable = target.GetComponent<Selectable>();
        if (selectable != null && selectable.IsInteractable())
            EventSystem.current.SetSelectedGameObject(target);
    }

    private void Build()
    {
        RectTransform root = (RectTransform)transform;
        Place(root, Vector2.zero, new Vector2(1200, 740));
        Image panel = gameObject.AddComponent<Image>();
        panel.color = Panel;
        Label(root, "Section", "CS2  /  LOCAL NETWORK", 16, Gold, 0, 322, 1104, 28);
        title = Label(root, "Title", "", 40, White, 0, 270, 1104, 56);
        hint = Label(root, "Hint", "", 18, Muted, 0, 222, 1104, 34);
        hostView = Rect("Host setup", root, Vector2.zero, new Vector2(1104, 380)).gameObject;
        RectTransform host = (RectTransform)hostView.transform;
        Label(host, "Name label", "SERVER NAME", 15, Muted, -220, 144, 640, 26);
        nameInput = Input(host, "Server name", "CS2 LAN Server", -220, 102, 640, 50);
        nameInput.characterLimit = 40;
        nameInput.onValidateInput = (value, index, ch) => char.IsControl(ch) || ch == '<' || ch == '>' ? '\0' : ch;
        Label(host, "Limit label", "PLAYER LIMIT  /  INCLUDING YOU", 15, Muted, -220, 35, 640, 26);
        fewer = Button(host, "Fewer players", "−", -510, -12, 60, 50, false,
            () => { playerLimit = Mathf.Max(Cs2LanHostOptions.MinPlayers, playerLimit - 1); RefreshControls(); });
        playerText = Label(host, "Player limit", "", 24, White, -338, -12, 250, 50);
        playerText.alignment = TextAnchor.MiddleCenter;
        more = Button(host, "More players", "+", -166, -12, 60, 50, false,
            () => { playerLimit = Mathf.Min(Cs2LanHostOptions.MaxPlayers, playerLimit + 1); RefreshControls(); });
        rules = Button(host, "Friendly fire", "", -220, -96, 640, 54, false,
            () => { friendlyFire = !friendlyFire; RefreshControls(); });
        rulesText = rules.GetComponentInChildren<Text>();
        Label(host, "Rules hint", "Allow damage between teammates.", 17, Muted, -220, -146, 640, 28);
        Label(host, "Map label", "SELECTED MAP", 15, Muted, 355, 144, 350, 26);
        mapText = Label(host, "Selected map", "", 34, Gold, 355, 94, 350, 70);
        Label(host, "Discovery hint", "Visible to everyone\non your LAN.\n\nNetwork settings are automatic.",
            20, Muted, 355, -40, 350, 160);

        browserView = Rect("LAN browser", root, Vector2.zero, new Vector2(1104, 420)).gameObject;
        RectTransform browser = (RectTransform)browserView.transform;
        Label(browser, "Name heading", "SERVER", 15, Muted, -330, 166, 400, 26);
        Label(browser, "Map heading", "MAP", 15, Muted, -30, 166, 160, 26);
        Label(browser, "Players heading", "PLAYERS", 15, Muted, 160, 166, 160, 26);
        Label(browser, "Rules heading", "FRIENDLY FIRE", 15, Muted, 330, 166, 160, 26);
        Label(browser, "Ping heading", "PING", 15, Muted, 480, 166, 100, 26);
        RectTransform viewport = Rect("Server viewport", browser, new Vector2(0, -26), new Vector2(1104, 340));
        viewport.gameObject.AddComponent<RectMask2D>();
        Image scrollBacking = viewport.gameObject.AddComponent<Image>();
        scrollBacking.color = new Color32(11, 19, 22, 255);
        content = Rect("Server rows", viewport, Vector2.zero, new Vector2(0, 340));
        content.anchorMin = new Vector2(0, 1);
        content.anchorMax = Vector2.one;
        content.pivot = new Vector2(.5f, 1);
        ScrollRect scroll = viewport.gameObject.AddComponent<ScrollRect>();
        scroll.viewport = viewport;
        scroll.content = content;
        scroll.horizontal = false;
        scroll.movementType = ScrollRect.MovementType.Clamped;
        scroll.scrollSensitivity = 35;
        emptyText = Label(browser, "Empty servers", "", 22, Muted, 0, -20, 1020, 180);
        emptyText.alignment = TextAnchor.MiddleCenter;

        statusText = Label(root, "Connection status", "", 18, Muted, 0, -248, 1104, 70);
        backButton = Button(root, "Back", "BACK", -420, -320, 264, 50, false, () => BackRequested?.Invoke());
        backText = backButton.GetComponentInChildren<Text>();
        refreshButton = Button(root, "Refresh servers", "REFRESH", 142, -320, 220, 50, false, RefreshServers);
        submitButton = Button(root, "Submit", "CREATE SERVER", 420, -320, 264, 50, true, Submit);
        submitText = submitButton.GetComponentInChildren<Text>();
        ShowHost("fy_2000");
    }

    private Row BuildRow(int index)
    {
        Row row = new Row();
        row.Button = Button(content, "LAN server row " + index, "", 0, -32 - index * 66, 1104, 60, false, () => SelectServer(row));
        RectTransform rect = (RectTransform)row.Button.transform;
        rect.anchorMin = rect.anchorMax = new Vector2(.5f, 1);
        row.Name = Label(rect, "Server", "", 21, White, -330, 0, 400, 48);
        row.Map = Label(rect, "Map", "", 18, Muted, -30, 0, 160, 48);
        row.Players = Label(rect, "Players", "", 18, White, 160, 0, 160, 48);
        row.Rules = Label(rect, "Friendly fire", "", 17, Muted, 330, 0, 160, 48);
        row.Ping = Label(rect, "Ping", "", 17, Muted, 480, 0, 100, 48);
        return row;
    }

    private Text Label(RectTransform parent, string name, string value, int size, Color color,
        float x, float y, float width, float height)
    {
        Text text = Rect(name, parent, new Vector2(x, y), new Vector2(width, height)).gameObject.AddComponent<Text>();
        text.font = size >= 24 ? bold : regular;
        text.fontSize = size;
        text.text = value;
        text.color = color;
        text.alignment = TextAnchor.MiddleLeft;
        text.supportRichText = false;
        text.horizontalOverflow = HorizontalWrapMode.Wrap;
        text.verticalOverflow = VerticalWrapMode.Truncate;
        text.raycastTarget = false;
        return text;
    }

    private Button Button(RectTransform parent, string name, string label, float x, float y,
        float width, float height, bool primary, Action callback)
    {
        RectTransform rect = Rect(name, parent, new Vector2(x, y), new Vector2(width, height));
        Image image = rect.gameObject.AddComponent<Image>();
        Button button = rect.gameObject.AddComponent<Button>();
        button.targetGraphic = image;
        button.colors = new ColorBlock { normalColor = primary ? Gold : Field,
            highlightedColor = primary ? new Color32(255, 224, 145, 255) : new Color32(55, 72, 76, 255),
            pressedColor = new Color32(117, 102, 65, 255), selectedColor = primary ? Gold : new Color32(55, 72, 76, 255),
            disabledColor = new Color32(48, 55, 57, 255), colorMultiplier = 1, fadeDuration = .12f };
        Text text = Label(rect, "Label", label, 18, primary ? Panel : White, 0, 0, width - 20, height);
        text.alignment = TextAnchor.MiddleCenter;
        button.onClick.AddListener(() => callback());
        return button;
    }

    private InputField Input(RectTransform parent, string name, string initial, float x, float y, float width, float height)
    {
        RectTransform rect = Rect(name, parent, new Vector2(x, y), new Vector2(width, height));
        Image image = rect.gameObject.AddComponent<Image>();
        image.color = Field;
        Text text = Label(rect, "Value", initial, 22, White, 0, 0, width - 28, height);
        InputField input = rect.gameObject.AddComponent<InputField>();
        input.textComponent = text;
        input.targetGraphic = image;
        input.text = initial;
        input.customCaretColor = true;
        input.caretColor = Gold;
        return input;
    }

    private static RectTransform Rect(string name, Transform parent, Vector2 position, Vector2 size)
    {
        RectTransform rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        Place(rect, position, size);
        return rect;
    }

    private static void Place(RectTransform rect, Vector2 position, Vector2 size)
    {
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(.5f, .5f);
        rect.anchoredPosition = position;
        rect.sizeDelta = size;
    }

    public static string DisplayMap(string scene)
    {
        switch (scene) { case "fy_2000": return "$2000$"; case "de_dust2": return "DUST II";
            case "de_inferno": return "INFERNO"; case "de_nuke": return "NUKE"; default: return scene ?? ""; }
    }
}
