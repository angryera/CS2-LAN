#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>Editor-only, explicitly armed menu integration and screenshot probe.</summary>
public sealed class Cs2MainMenuProbeRunner : MonoBehaviour
{
    private const string ArmKey = "Cs2.MainMenuProbe.Armed";
    private const string ExitKey = "Cs2.MainMenuProbe.ExitEditor";
    private const string VisualKey = "Cs2.MainMenuProbe.VisualOnly";
    private int assertions;
    private bool finished;
    private string runtimeError;
    private string captureDirectory;
    private TcpListener probeListener;
    private TcpClient probePeer;
    private bool probeAdvertising;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Install()
    {
        if (!SessionState.GetBool(ArmKey, false) ||
            FindObjectOfType<Cs2MainMenuProbeRunner>() != null) return;
        new GameObject("Main menu integration probe").AddComponent<Cs2MainMenuProbeRunner>();
    }

    private void Awake()
    {
        DontDestroyOnLoad(gameObject);
        captureDirectory = Path.GetFullPath(Path.Combine(Application.dataPath, "..",
            "Logs", "MainMenuProbe", DateTime.Now.ToString("yyyyMMdd-HHmmss")));
        Directory.CreateDirectory(captureDirectory);
        Application.logMessageReceived += OnLog;
    }

    private void Start() => StartCoroutine(Guarded(Run()));

    private void OnDestroy()
    {
        Application.logMessageReceived -= OnLog;
        CloseProbeSockets();
    }

    private void OnLog(string message, string trace, LogType type)
    {
        if (!finished && runtimeError == null &&
            (type == LogType.Exception || type == LogType.Error || type == LogType.Assert))
            runtimeError = message;
    }

    private IEnumerator Guarded(IEnumerator initial)
    {
        // Drain nested enumerators here so failures in wait/capture helpers also
        // produce a failed result and an editor exit, rather than a silent stall.
        Stack<IEnumerator> stack = new Stack<IEnumerator>();
        stack.Push(initial);
        while (stack.Count > 0 && !finished)
        {
            object next = null;
            Exception failure = null;
            bool completed = false;
            try
            {
                if (runtimeError != null) throw new InvalidOperationException(runtimeError);
                IEnumerator routine = stack.Peek();
                if (!routine.MoveNext())
                {
                    stack.Pop();
                    completed = true;
                }
                else next = routine.Current;
            }
            catch (Exception exception) { failure = exception; }
            if (failure != null)
            {
                Finish(1, failure.ToString());
                yield break;
            }
            if (completed) continue;
            if (next is IEnumerator nested) stack.Push(nested);
            else if (stack.Count > 0) yield return next;
        }
    }

    private IEnumerator Run()
    {
        Require(SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null,
            "screenshots require graphics; omit -nographics");
        yield return WaitForHome();
        Cs2MainMenu menu = CheckHome();
        if (SessionState.GetBool(VisualKey, false))
        {
            yield return ProbeHomeVisuals();
            yield break;
        }
        CheckInputValidation();
        yield return ProbeHomeEffects(menu);
        yield return Capture("01-home");

        yield return Click("Btn_Play");
        Require(menu.CurrentView == Cs2MainMenu.View.PlayMaps && menu.MapSelector.IsOpen,
            "PLAY button did not open map selection");
        Require(!menu.HomeView.activeInHierarchy, "home remains active behind map selection");
        yield return SettleUi();
        RawImage selectorArtwork = null;
        foreach (RawImage image in FindObjectsOfType<RawImage>())
            if (image.name == "Selected map background") selectorArtwork = image;
        Require(selectorArtwork != null && selectorArtwork.texture != null &&
            selectorArtwork.texture.name == "de_dust2", "map selector has no Dust II artwork");
        string[] cardNames = { "$2000$ map", "DUST II map", "INFERNO map", "NUKE map" };
        string[] artworkNames = { "fy_2000", "de_dust2", "de_inferno", "de_nuke" };
        for (int i = 0; i < cardNames.Length; i++)
        {
            EventSystem.current.SetSelectedGameObject(ButtonNamed(cardNames[i]).gameObject);
            yield return SettleUi();
            Require(selectorArtwork.texture != null && selectorArtwork.texture.name == artworkNames[i],
                "map selector did not show " + artworkNames[i] + " artwork on focus");
        }
        yield return Capture("02-map-selector");
        if (SessionState.GetBool("Cs2.MainMenuProbe.BackgroundOnly", false))
        {
            SelectMap(menu, "fy_2000");
            Require(Cs2SceneFlow.IsLoading && Cs2SceneFlow.LoadingScene == "fy_2000",
                "map background probe did not start $2000$ loading");
            Cs2LoadingScreen loading = FindObjectOfType<Cs2LoadingScreen>();
            Require(loading != null && loading.BackgroundTexture != null &&
                loading.BackgroundTexture.name == "fy_2000",
                "map loading screen has no $2000$ artwork");
            yield return Capture("03-map-loading", 1920, 1080, 0.1f);
            yield return WaitForMap();
            Cs2GameUi gameUi = FindObjectOfType<Cs2GameUi>();
            gameUi.OpenMapSelector();
            yield return SettleUi();
            RawImage inGameArtwork = null;
            foreach (RawImage image in FindObjectsOfType<RawImage>())
                if (image.name == "Selected map background") inGameArtwork = image;
            Require(inGameArtwork != null && inGameArtwork.texture != null &&
                inGameArtwork.texture.name == "fy_2000",
                "in-game selector did not default to the current map image");
            yield return ReturnViaPause();
            yield return WaitForHome();
            Finish(0, assertions + " assertions; selector art changes with focus and the $2000$ loading art survives scene activation; captures=" + captureDirectory);
            yield break;
        }
        yield return ProbeHiddenEffects(menu);
        yield return SettleUi();
        menu.ReturnHome();
        yield return SettleUi();

        yield return Click("Btn_Host");
        Require(menu.CurrentView == Cs2MainMenu.View.HostMaps, "HOST button did not open map selection");
        yield return SettleUi();
        SelectMap(menu, "fy_2000");
        Require(menu.CurrentView == Cs2MainMenu.View.Host && menu.SelectedMap == "fy_2000",
            "map selection did not open the host form");
        yield return Capture("02-host-form");
        Require(menu.Lobby != null && !menu.Lobby.IsBrowsing, "host setup panel is missing");
        Field(menu, "Server name").text = "   ";
        yield return Click("Submit");
        Require(!Cs2SceneFlow.IsLoading && menu.CurrentView == Cs2MainMenu.View.Host &&
            menu.Lobby.Status.Contains("name"), "blank server name was not rejected by the form");
        yield return CheckHostOptions(menu);
        menu.ReturnHome();
        yield return SettleUi();

        // Keep TCP open without a Welcome so cancellation exercises a pending
        // handshake rather than racing an immediate connection-refused error.
        probeListener = new TcpListener(IPAddress.Loopback, 0);
        probeListener.Start();
        int unusedPort = ((IPEndPoint)probeListener.LocalEndpoint).Port;
        string cancelServerName = "CS2 probe cancel " + Guid.NewGuid().ToString("N").Substring(0, 8);
        yield return DiscoverProbeServer(menu, cancelServerName, unusedPort);
        yield return Capture("03-lan-browser");
        yield return Click("Submit");
        Require(menu.IsConnecting && Cs2LanSession.Instance != null && Cs2LanSession.Instance.IsClient,
            "join request did not start a client session");
        Require(!ButtonNamed("Submit").interactable, "join submit remained enabled while connecting");
        yield return Click("Back");
        Require(!menu.IsConnecting && !Cs2LanSession.Instance.IsLanActive,
            "cancel did not disconnect the client");
        yield return new WaitForSecondsRealtime(6f);
        CheckHome();
        Require(!Cs2LanSession.Instance.IsClient && !Cs2LanTransport.Instance.IsConnected,
            "a cancelled connection became active later");
        StopProbeAdvertising();
        CloseProbeSockets();
        yield return ProbeFailedJoinFocus(menu);
        yield return ProbeSelectedServerUpdates(menu);

        yield return Click("Btn_Options");
        Require(menu.CurrentView == Cs2MainMenu.View.Options && menu.SettingsMenu.IsOpen,
            "OPTIONS button did not open project settings");
        yield return Capture("04-options");
        menu.ReturnHome();
        yield return SettleUi();
        Require(!menu.SettingsMenu.IsOpen, "settings remained open after returning home");

        yield return Click("Btn_Exit");
        Require(menu.CurrentView == Cs2MainMenu.View.Quit && !menu.IsBusy,
            "EXIT button did not open cancellable confirmation");
        yield return SettleUi();
        yield return Click("Cancel");
        yield return SettleUi();
        CheckHome();

        yield return Click("Btn_Play");
        yield return SettleUi();
        SelectMap(menu, "fy_2000");
        Require(Cs2SceneFlow.IsLoading, "offline map launch did not start loading");
        Cs2LoadingScreen loadingArt = FindObjectOfType<Cs2LoadingScreen>();
        Require(loadingArt != null && loadingArt.BackgroundTexture != null &&
            loadingArt.BackgroundTexture.name == "fy_2000",
            "map loading screen has no $2000$ artwork");
        Require(!Cs2SceneFlow.Play("fy_2000"), "duplicate map launch was accepted");
        yield return Capture("05-map-loading", 1920, 1080, 0.1f);
        yield return WaitForMap();
        yield return WaitUntil(() => Cs2LocalMatch.Instance != null &&
            Cs2LocalMatch.Instance.IsRunning && Cs2LocalMatch.Instance.BotCount > 0,
            180f, "offline round and bots did not become playable");
        Require(!Cs2LocalMatch.Instance.IsLanHost && !Cs2LocalMatch.Instance.IsLanClient &&
            !Cs2LanSession.Instance.IsLanActive, "offline launch retained a LAN mode");
        yield return ReturnViaPause();
        yield return WaitForHome();
        menu = CheckHome();

        yield return Click("Btn_Host");
        yield return SettleUi();
        SelectMap(menu, "fy_2000");
        const int hostPort = 27015;
        const string hostName = "CS2 probe hosted match";
        Field(menu, "Server name").text = hostName;
        yield return SetHostOptions(menu, Cs2LanHostOptions.MinPlayers, true);
        yield return Click("Submit");
        Require(Cs2SceneFlow.IsLoading, "host form did not start map loading");
        yield return WaitForMap();
        Require(Cs2LanSession.Instance != null && Cs2LanSession.Instance.IsHost &&
            Cs2LanTransport.Instance.IsHost, "queued hosting did not start after binding the scene");
        Require(Cs2LanSession.Instance.Endpoint.EndsWith(":" + hostPort), "host did not use the automatic gameplay port");
        Cs2LanHostOptions hostedOptions = Cs2LanSession.Instance.HostOptions;
        Require(hostedOptions.ServerName == hostName && hostedOptions.PlayerLimit == 2 && hostedOptions.FriendlyFire,
            "host session did not enforce the form's name, two-player limit and friendly fire setting");
        Require(Cs2LocalMatch.Instance.IsLanHost && !Cs2LocalMatch.Instance.IsLanClient &&
            Cs2LocalMatch.Instance.TeammateBotCount == 0 &&
            Cs2LocalMatch.Instance.OpponentBotCount == 0 && Cs2LocalMatch.Instance.BotCount == 0,
            "hosting started an offline bot match");
        yield return WaitUntil(() => Cs2LocalMatch.Instance != null &&
            Cs2LocalMatch.Instance.RoundNumber > 0, 180f, "host map did not initialize a LAN round");
        Require(Cs2LocalMatch.Instance.BotCount == 0, "host spawned offline bots after initialization");
        yield return ReturnViaPause();
        yield return WaitForHome();
        CheckHome();
        Require(Cs2LanTransport.Instance != null && !Cs2LanTransport.Instance.IsHost &&
            !Cs2LanTransport.Instance.IsConnected, "return left the LAN transport active");
        yield return ProbeOccupiedPortHost();
        yield return ProbeWelcomeJoin();
        Require(FindObjectsOfType<Cs2LanSession>(true).Length == 1 &&
            FindObjectsOfType<Cs2LanTransport>(true).Length == 1 &&
            FindObjectsOfType<Cs2SceneFlow>(true).Length == 1 &&
            FindObjectsOfType<Cs2LanDiscovery>(true).Length == 1,
            "round trips duplicated a persistent service");
        Debug.Log("CS2 MainMenu probe CHECK: menu effects, host rules, discovery cancel/failure/metadata, offline/host round trips, " +
            "occupied-port recovery and version 2 Welcome/Ready passed; checking display aspects.");
        yield return ProbeHomeVisuals("host rules, discovered-server cancel/failure/metadata, offline/host round trips, " +
            "occupied-port recovery, version 2 Welcome/Ready join; ");
    }

    private IEnumerator ProbeHomeVisuals(string completedChecks = "")
    {
        int[,] resolutions = { { 1920, 1080 }, { 1920, 1200 }, { 2560, 1080 } };
        string[] buttons = { "Btn_Play", "Btn_Host", "Btn_Join", "Btn_Options", "Btn_Exit" };
        string[] maps = { "fy_2000", "de_dust2", "de_inferno", "de_nuke" };
        for (int i = 0; i < resolutions.GetLength(0); i++)
        {
            int width = resolutions[i, 0];
            int height = resolutions[i, 1];
            // Runtime scripts cannot reference the later-compiled editor assembly.
            Type helper = Type.GetType("Cs2MainMenuPlayProbe, Assembly-CSharp-Editor", true);
            MethodInfo resize = helper.GetMethod("ConfigureGameView", BindingFlags.Public | BindingFlags.Static);
            if (resize == null) throw new MissingMethodException("Cs2MainMenuPlayProbe.ConfigureGameView");
            resize.Invoke(null, new object[] { width, height });
            yield return WaitUntil(() => Screen.width == width && Screen.height == height,
                15f, "Game view did not resize to " + width + "x" + height);
            yield return SettleUi();
            Cs2MainMenu menu = CheckHome();
            foreach (string map in maps)
                Require(!SceneManager.GetSceneByName(map).isLoaded,
                    "background presentation loaded gameplay map " + map);
            CheckBackdrop();
            yield return ProbeHomeEffects(menu);
            foreach (string name in buttons)
                VerifyButtonPointer(ButtonNamed(name));
            yield return Capture("home-" + width + "x" + height, width, height);
        }
        Cs2MainMenu home = CheckHome();
        yield return Click("Btn_Options");
        yield return ProbeHiddenEffects(home);
        home.ReturnHome();
        yield return SettleUi();
        CheckHome();
        Finish(0, assertions + " assertions; " + completedChecks +
            "animated home backdrop covers 16:9, 16:10 and ultrawide without stretching; " +
            "five buttons respond to focus; effects freeze off-home; no gameplay maps loaded; captures=" + captureDirectory);
    }

    private void CheckBackdrop()
    {
        RawImage backdrop = null;
        foreach (RawImage image in FindObjectsOfType<RawImage>())
        {
            if (image.name != "CS2 key art background") continue;
            Require(backdrop == null, "multiple active CS2 backdrop images");
            backdrop = image;
        }
        Require(backdrop != null && backdrop.isActiveAndEnabled && backdrop.texture != null &&
            backdrop.texture.width > 0 && backdrop.texture.height > 0, "CS2 backdrop texture is missing");
        Require(backdrop.texture.name == "cs2-key-art" &&
            backdrop.texture.width == 3840 && backdrop.texture.height == 1240,
            "home does not display Valve's two-operator key art at source resolution");
        Require(!backdrop.raycastTarget, "CS2 backdrop blocks menu pointer input");
        float textureAspect = backdrop.texture.width / (float)backdrop.texture.height;
        AspectRatioFitter fitter = backdrop.GetComponent<AspectRatioFitter>();
        Require(fitter != null && fitter.isActiveAndEnabled &&
            fitter.aspectMode == AspectRatioFitter.AspectMode.EnvelopeParent &&
            Mathf.Abs(fitter.aspectRatio - textureAspect) < 0.001f,
            "CS2 backdrop is not configured to fill its parent at its native aspect ratio");
        Require(Mathf.Approximately(backdrop.uvRect.width, 1f) &&
            Mathf.Approximately(backdrop.uvRect.height, 1f),
            "EnvelopeParent backdrop applies additional UV scaling");
        Canvas canvas = backdrop.canvas.rootCanvas;
        Camera camera = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
        Vector3[] corners = new Vector3[4];
        backdrop.rectTransform.GetWorldCorners(corners);
        Vector2 minimum = new Vector2(float.PositiveInfinity, float.PositiveInfinity);
        Vector2 maximum = new Vector2(float.NegativeInfinity, float.NegativeInfinity);
        foreach (Vector3 corner in corners)
        {
            Vector2 pixel = RectTransformUtility.WorldToScreenPoint(camera, corner);
            minimum = Vector2.Min(minimum, pixel);
            maximum = Vector2.Max(maximum, pixel);
        }
        Require(minimum.x <= 1f && minimum.y <= 1f && maximum.x >= Screen.width - 1f &&
            maximum.y >= Screen.height - 1f, "CS2 backdrop leaves an uncovered screen edge: " +
            minimum + " to " + maximum + " on " + Screen.width + "x" + Screen.height);
        Vector2 size = maximum - minimum;
        Require(size.y > 0f && Mathf.Abs(size.x / size.y - textureAspect) <= textureAspect * 0.001f,
            "CS2 backdrop is stretched: screen rect=" + size + ", texture aspect=" + textureAspect);
        Vector3 scale = backdrop.rectTransform.localScale;
        Require(scale.x >= 1.04f && scale.x <= 1.07f && Mathf.Approximately(scale.x, scale.y),
            "background motion lost its uniform overscan");
    }

    private IEnumerator ProbeHomeEffects(Cs2MainMenu menu)
    {
        Cs2MenuAtmosphere[] atmospheres = menu.HomeView.GetComponentsInChildren<Cs2MenuAtmosphere>(true);
        Require(atmospheres.Length == 1 && atmospheres[0].IsAnimating,
            "home does not have one active atmosphere");
        Cs2MenuAtmosphere atmosphere = atmospheres[0];
        Require(atmosphere.AlignBackgroundRight, "two-operator art is not cropped from the right");
        Require(atmosphere.Dust != null && atmosphere.DustCount > 0 && atmosphere.DustCount <= 48 &&
            !atmosphere.Dust.raycastTarget, "home dust is missing, excessive or blocks input");
        float elapsed = atmosphere.Elapsed;
        float dustElapsed = atmosphere.Dust.Elapsed;
        float previousTimeScale = Time.timeScale;
        Time.timeScale = 0f;
        yield return new WaitForSecondsRealtime(.35f);
        Time.timeScale = previousTimeScale;
        Require(atmosphere.Elapsed > elapsed + .02f && atmosphere.Dust.Elapsed > dustElapsed,
            "home atmosphere did not advance on unscaled time");
        CheckBackdrop();

        Cs2MenuButtonFeedback[] feedback = menu.HomeView.GetComponentsInChildren<Cs2MenuButtonFeedback>();
        Require(feedback.Length == 5, "five home buttons do not have feedback components");
        foreach (Cs2MenuButtonFeedback effect in feedback)
            Require(effect.Audio != null && effect.PressSound != null && !effect.Audio.ignoreListenerVolume &&
                effect.FocusAccent != null && !effect.FocusAccent.raycastTarget,
                "button feedback lost its local sound, master volume control or nonblocking focus accent");
        Button host = ButtonNamed("Btn_Host");
        Cs2MenuButtonFeedback hostFeedback = host.GetComponent<Cs2MenuButtonFeedback>();
        EventSystem.current.SetSelectedGameObject(ButtonNamed("Btn_Play").gameObject);
        PointerEventData pointer = new PointerEventData(EventSystem.current) { button = PointerEventData.InputButton.Left };
        hostFeedback.OnPointerEnter(pointer);
        yield return new WaitForSecondsRealtime(.25f);
        Require(hostFeedback.IsHighlighted && hostFeedback.HighlightAmount > .7f,
            "pointer hover did not animate menu feedback");
        hostFeedback.OnPointerDown(pointer);
        Require(hostFeedback.PressAmount > .9f, "pointer press did not trigger feedback");
        hostFeedback.OnPointerUp(pointer);
        hostFeedback.OnPointerExit(pointer);
        EventSystem.current.SetSelectedGameObject(host.gameObject);
        yield return new WaitForSecondsRealtime(.25f);
        Require(hostFeedback.IsHighlighted && hostFeedback.HighlightAmount > .7f,
            "keyboard selection did not keep focus feedback visible");
        EventSystem.current.SetSelectedGameObject(ButtonNamed("Btn_Play").gameObject);
        yield return SettleUi();
        CheckBackdrop();
    }

    private IEnumerator ProbeHiddenEffects(Cs2MainMenu menu)
    {
        Cs2MenuAtmosphere atmosphere = menu.HomeView.GetComponentInChildren<Cs2MenuAtmosphere>(true);
        Require(atmosphere != null && !atmosphere.IsAnimating && !menu.HomeView.activeInHierarchy,
            "home atmosphere remains active behind another menu page");
        float elapsed = atmosphere.Elapsed;
        float dustElapsed = atmosphere.Dust.Elapsed;
        yield return new WaitForSecondsRealtime(.3f);
        Require(Mathf.Approximately(elapsed, atmosphere.Elapsed) &&
            Mathf.Approximately(dustElapsed, atmosphere.Dust.Elapsed), "hidden home effects continued updating");
    }

    private IEnumerator CheckHostOptions(Cs2MainMenu menu)
    {
        yield return SetHostOptions(menu, Cs2LanHostOptions.MaxPlayers, false);
        Require(!ButtonNamed("More players").interactable && ButtonNamed("Fewer players").interactable,
            "maximum player limit does not disable only the increment control");
        yield return SetHostOptions(menu, Cs2LanHostOptions.MinPlayers, true);
        Require(!ButtonNamed("Fewer players").interactable && ButtonNamed("More players").interactable,
            "minimum player limit does not disable only the decrement control");
        yield return Click("Friendly fire");
        Require(!menu.Lobby.FriendlyFire, "friendly fire could not be toggled back off");
        Field(menu, "Server name").text = "CS2 probe setup";
    }

    private IEnumerator SetHostOptions(Cs2MainMenu menu, int playerLimit, bool friendlyFire)
    {
        for (int attempt = 0; attempt < Cs2LanHostOptions.MaxPlayers && menu.Lobby.PlayerLimit != playerLimit; attempt++)
            yield return Click(menu.Lobby.PlayerLimit < playerLimit ? "More players" : "Fewer players");
        Require(menu.Lobby.PlayerLimit == playerLimit, "host player limit controls did not reach " + playerLimit);
        if (menu.Lobby.FriendlyFire != friendlyFire) yield return Click("Friendly fire");
        Require(menu.Lobby.FriendlyFire == friendlyFire, "host friendly fire control did not reach the requested state");
    }

    private IEnumerator DiscoverProbeServer(Cs2MainMenu menu, string name, int port)
    {
        Cs2LanDiscovery discovery = Cs2LanDiscovery.EnsureInstance();
        probeAdvertising = true;
        discovery.Advertise(name, "fy_2000", port, 1, 2, true);
        yield return Click("Btn_Join");
        Require(menu.CurrentView == Cs2MainMenu.View.Join && menu.Lobby.IsBrowsing,
            "JOIN button did not open the LAN server browser");
        Require(!ButtonNamed("Submit").interactable, "browser allows joining before selecting a server");
        yield return WaitUntil(() => ProbeServerIndex(discovery, name, port) >= 0,
            15f, "the probe's own loopback advertisement was not discovered: " + name);
        yield return SettleUi();
        int matchingServers = 0;
        foreach (Cs2LanServer found in discovery.Servers)
            if (found.Name == name && found.Port == port) matchingServers++;
        Require(matchingServers == 1, "one host appeared more than once through its network adapters");
        int index = ProbeServerIndex(discovery, name, port);
        Button row = ButtonNamed("LAN server row " + index);
        ScrollRect scroll = row.GetComponentInParent<ScrollRect>();
        if (scroll != null)
            scroll.content.anchoredPosition = new Vector2(scroll.content.anchoredPosition.x,
                Mathf.Clamp(index * 66f, 0f, Mathf.Max(0f, scroll.content.rect.height - scroll.viewport.rect.height)));
        yield return SettleUi();
        // Rows can reorder as other LAN hosts answer. Resolve our identity again
        // on the exact frame of selection, and never join an unrelated LAN host.
        index = ProbeServerIndex(discovery, name, port);
        Require(index >= 0, "probe advertisement expired before selection");
        row = ButtonNamed("LAN server row " + index);
        Text serverText = row.transform.Find("Server").GetComponent<Text>();
        Require(serverText.text == name, "browser row no longer represents the probe server");
        VerifyButtonPointer(row);
        EventSystem.current.SetSelectedGameObject(row.gameObject);
        row.onClick.Invoke();
        Cs2LanServer selected = menu.Lobby.SelectedServer;
        Require(selected != null && selected.Name == name && selected.Port == port &&
            selected.Address == "127.0.0.1" && selected.IsCompatible && !selected.IsFull,
            "browser did not select exactly the probe's available loopback server");
        Require(ButtonNamed("Submit").interactable, "selected probe server cannot be joined");
    }

    private IEnumerator ProbeFailedJoinFocus(Cs2MainMenu menu)
    {
        string name = "CS2 probe refusal " + Guid.NewGuid().ToString("N").Substring(0, 8);
        yield return DiscoverProbeServer(menu, name, FreePort());
        EventSystem.current.SetSelectedGameObject(ButtonNamed("Submit").gameObject);
        yield return Click("Submit");
        yield return WaitUntil(() => !menu.IsConnecting && Cs2LanSession.Instance != null &&
            !Cs2LanSession.Instance.IsLanActive, 15f, "refused join did not finish with an inactive session");
        yield return SettleUi();
        Require(menu.CurrentView == Cs2MainMenu.View.Join && !Cs2LanTransport.Instance.IsConnected,
            "refused join left the browser or kept an active transport");
        Button refresh = ButtonNamed("Refresh servers");
        Require(refresh.IsActive() && refresh.IsInteractable() &&
            EventSystem.current.currentSelectedGameObject == refresh.gameObject,
            "failed join did not restore keyboard focus to the usable Refresh button");
        Require(!string.IsNullOrWhiteSpace(menu.Lobby.Status), "failed join lost its status message");
        yield return Click("Back");
        yield return SettleUi();
        CheckHome();
        StopProbeAdvertising();
    }

    private IEnumerator ProbeSelectedServerUpdates(Cs2MainMenu menu)
    {
        string name = "CS2 probe metadata " + Guid.NewGuid().ToString("N").Substring(0, 8);
        int port = FreePort();
        yield return DiscoverProbeServer(menu, name, port);
        Cs2LanDiscovery discovery = Cs2LanDiscovery.Instance;
        discovery.Advertise(name, "fy_2000", port, 2, 2, true);
        yield return WaitUntil(() => menu.Lobby.SelectedServer != null && menu.Lobby.SelectedServer.IsFull,
            15f, "selected server did not receive its full advertisement");
        yield return SettleUi();
        Require(!ButtonNamed("Submit").interactable &&
            menu.Lobby.Status.IndexOf("full", StringComparison.OrdinalIgnoreCase) >= 0,
            "selected full server did not disable Join and replace its join hint");
        discovery.Advertise(name, "fy_2000", port, 1, 2, true);
        yield return WaitUntil(() => menu.Lobby.SelectedServer != null && !menu.Lobby.SelectedServer.IsFull,
            15f, "selected server did not receive its available advertisement");
        yield return SettleUi();
        Require(ButtonNamed("Submit").interactable && menu.Lobby.Status.Contains(name) &&
            menu.Lobby.Status.IndexOf("full", StringComparison.OrdinalIgnoreCase) < 0,
            "selected available server retained a disabled Join button or stale full hint");
        StopProbeAdvertising();
        yield return Click("Refresh servers");
        yield return SettleUi();
        Require(menu.Lobby.SelectedServer == null && !ButtonNamed("Submit").interactable &&
            !menu.Lobby.Status.Contains(name), "refresh retained the missing server selection or its old hint");
        Require(EventSystem.current.currentSelectedGameObject == ButtonNamed("Refresh servers").gameObject,
            "removing the selected server did not restore usable browser focus");
        yield return Click("Back");
        yield return SettleUi();
        CheckHome();
    }

    private static int ProbeServerIndex(Cs2LanDiscovery discovery, string name, int port)
    {
        for (int i = 0; i < discovery.Servers.Count; i++)
        {
            Cs2LanServer server = discovery.Servers[i];
            if (server.Name == name && server.Port == port && server.Address == "127.0.0.1") return i;
        }
        return -1;
    }

    private void StopProbeAdvertising()
    {
        if (probeAdvertising && Cs2LanDiscovery.Instance != null) Cs2LanDiscovery.Instance.StopAdvertising();
        probeAdvertising = false;
    }

    private IEnumerator ProbeOccupiedPortHost()
    {
        Cs2MainMenu menu = CheckHome();
        probeListener = new TcpListener(IPAddress.Any, 27015);
        probeListener.ExclusiveAddressUse = true;
        probeListener.Start();
        yield return Click("Btn_Host");
        yield return SettleUi();
        SelectMap(menu, "fy_2000");
        yield return SettleUi();
        Field(menu, "Server name").text = "CS2 probe occupied port";
        yield return Click("Submit");
        yield return WaitForMap();
        yield return WaitUntil(() => Cs2LanSession.Instance != null &&
            Cs2LanSession.Instance.Status.StartsWith("Could not start LAN host:", StringComparison.Ordinal),
            10f, "occupied host port did not report its bind failure");
        Cs2GameUi ui = FindObjectOfType<Cs2GameUi>();
        Require(!Cs2LanSession.Instance.IsLanActive && !Cs2LanTransport.Instance.IsHost,
            "failed host startup retained an active host");
        Require(Cs2LanSession.Instance.Status.Contains("try again"),
            "occupied port failure did not explain how to recover");
        Require(ui != null && ui.LanMenu.IsOpen && ui.IsGameplayInputBlocked &&
            Cursor.visible && Cursor.lockState == CursorLockMode.None,
            "host startup failure did not expose its LAN error menu with an unlocked cursor");
        yield return Capture("05-host-port-error");
        yield return Click("Back");
        yield return SettleUi();
        Require(ui.PauseMenu.IsOpen && !ui.LanMenu.IsOpen && Cursor.visible,
            "LAN error menu back button was not usable");
        yield return ReturnViaPause();
        yield return WaitForHome();
        CheckHome();
        CloseProbeSockets();
        Debug.Log("CS2 MainMenu probe CHECK: occupied-port error, usable cursor and return passed.");
    }

    private IEnumerator ProbeWelcomeJoin()
    {
        Cs2MainMenu menu = CheckHome();
        probeListener = new TcpListener(IPAddress.Loopback, 0);
        probeListener.Start();
        int port = ((IPEndPoint)probeListener.LocalEndpoint).Port;
        string serverName = "CS2 probe welcome " + Guid.NewGuid().ToString("N").Substring(0, 8);
        yield return DiscoverProbeServer(menu, serverName, port);
        yield return Click("Submit");
        yield return WaitUntil(() => probeListener.Pending(), 10f, "menu client did not reach loopback host");
        probePeer = probeListener.AcceptTcpClient();
        probePeer.NoDelay = true;
        probePeer.GetStream().WriteTimeout = 1000;
        WriteWelcome(probePeer.GetStream(), "fy_2000", serverName);
        yield return WaitForMap();
        Require(Cs2LanSession.Instance != null && Cs2LanSession.Instance.IsClient &&
            !Cs2LanSession.Instance.IsHost && Cs2LanTransport.Instance.IsConnected,
            "successful menu join lost its connection while loading the host map");
        Cs2LanHostOptions joinedOptions = Cs2LanSession.Instance.HostOptions;
        Require(joinedOptions.ServerName == serverName && joinedOptions.PlayerLimit == 2 && joinedOptions.FriendlyFire,
            "version 2 Welcome did not deliver the server's rules");
        Require(Cs2LocalMatch.Instance.IsLanClient && !Cs2LocalMatch.Instance.IsLanHost &&
            Cs2LocalMatch.Instance.BotCount == 0 && FindObjectsOfType<Cs2Bot>(true).Length == 0,
            "joined map started offline bots instead of client mode");

        byte[] ready = null;
        yield return ReadPacket(packet => ready = packet);
        CheckReady(ready, "fy_2000");
        Require(Cs2LanSession.Instance.Status.Contains("Connected to LAN host on fy_2000"),
            "successful join did not publish connected status");
        yield return new WaitForSecondsRealtime(0.25f);
        Require(Cs2LocalMatch.Instance.IsLanClient && Cs2LocalMatch.Instance.BotCount == 0,
            "offline initialization ran after the client's Ready packet");
        yield return ReturnViaPause();
        yield return WaitForHome();
        CheckHome();
        Require(!Cs2LanTransport.Instance.IsConnected && !Cs2LanTransport.Instance.IsClient,
            "return from a joined map did not disconnect the transport");
        CloseProbeSockets();
        Debug.Log("CS2 MainMenu probe CHECK: menu join, Welcome/Ready exchange and client cleanup passed.");
    }

    private static void WriteWelcome(NetworkStream destination, string map, string serverName)
    {
        // The real protocol uses a big-endian frame length, then BinaryWriter
        // little-endian fields and ushort-prefixed UTF-8 strings inside it.
        byte[] packet;
        using (MemoryStream payload = new MemoryStream())
        using (BinaryWriter writer = new BinaryWriter(payload, Encoding.UTF8))
        {
            writer.Write((byte)1); // PacketType.Welcome
            writer.Write(Cs2LanSession.ProtocolVersion);
            writer.Write(1);       // Assigned client peer id
            byte[] mapBytes = Encoding.UTF8.GetBytes(map);
            writer.Write((ushort)mapBytes.Length);
            writer.Write(mapBytes);
            byte[] serverNameBytes = Encoding.UTF8.GetBytes(serverName);
            writer.Write((ushort)serverNameBytes.Length);
            writer.Write(serverNameBytes);
            writer.Write((byte)2); // Player limit includes the host.
            writer.Write(true);    // Friendly fire.
            writer.Flush();
            packet = payload.ToArray();
        }
        byte[] frame = new byte[packet.Length + 4];
        frame[0] = (byte)(packet.Length >> 24);
        frame[1] = (byte)(packet.Length >> 16);
        frame[2] = (byte)(packet.Length >> 8);
        frame[3] = (byte)packet.Length;
        Buffer.BlockCopy(packet, 0, frame, 4, packet.Length);
        destination.Write(frame, 0, frame.Length);
    }

    private IEnumerator ReadPacket(Action<byte[]> received)
    {
        byte[] header = new byte[4];
        yield return ReadAvailable(header);
        int length = BigEndian(header, 0);
        Require(length > 0 && length <= Cs2LanTransport.MaxPacketBytes,
            "client sent an invalid framed packet length");
        byte[] payload = new byte[length];
        yield return ReadAvailable(payload);
        received(payload);
    }

    private IEnumerator ReadAvailable(byte[] destination)
    {
        int offset = 0;
        float deadline = Time.realtimeSinceStartup + 15f;
        while (offset < destination.Length)
        {
            if (Time.realtimeSinceStartup >= deadline)
                throw new TimeoutException("client did not send its complete Ready packet");
            int available = probePeer.Available;
            if (available == 0)
            {
                if (probePeer.Client.Poll(0, SelectMode.SelectRead))
                    throw new EndOfStreamException("client disconnected before its Ready packet");
                yield return null;
                continue;
            }
            // Read only bytes already in the socket buffer, never block the
            // Unity thread waiting for the networking worker or next frame.
            int read = probePeer.GetStream().Read(destination, offset,
                Math.Min(available, destination.Length - offset));
            if (read == 0) throw new EndOfStreamException("client closed the Ready stream");
            offset += read;
        }
    }

    private void CheckReady(byte[] packet, string expectedMap)
    {
        Require(packet != null, "client sent no Ready payload");
        using (MemoryStream payload = new MemoryStream(packet, false))
        using (BinaryReader reader = new BinaryReader(payload, new UTF8Encoding(false, true)))
        {
            Require(reader.ReadByte() == 2 && reader.ReadByte() == Cs2LanSession.ProtocolVersion,
                "first client packet was not Ready with the current protocol version");
            int count = reader.ReadUInt16();
            Require(count <= 40 && count == payload.Length - payload.Position,
                "Ready map string length was invalid or packet had trailing bytes");
            string map = new UTF8Encoding(false, true).GetString(reader.ReadBytes(count));
            Require(map == expectedMap && payload.Position == payload.Length,
                "Ready acknowledged the wrong map");
        }
    }

    private void CloseProbeSockets()
    {
        StopProbeAdvertising();
        if (probePeer != null) probePeer.Close();
        if (probeListener != null) probeListener.Stop();
        probePeer = null;
        probeListener = null;
    }

    private Cs2MainMenu CheckHome()
    {
        Cs2MainMenu[] menus = FindObjectsOfType<Cs2MainMenu>(true);
        Require(SceneManager.GetActiveScene().name == Cs2SceneFlow.MainMenuScene &&
            menus.Length == 1 && menus[0].isActiveAndEnabled,
            "home does not have exactly one active menu controller");
        Cs2MainMenu menu = menus[0];
        Require(menu.CurrentView == Cs2MainMenu.View.Home && !menu.IsBusy &&
            menu.HomeView != null && menu.HomeView.activeInHierarchy, "home menu is not ready");
        Require(FindObjectsOfType<FirstPersonViewer>(true).Length == 0 &&
            FindObjectsOfType<Cs2LocalMatch>(true).Length == 0 &&
            FindObjectsOfType<Cs2Bot>(true).Length == 0 && Cs2LocalMatch.Instance == null,
            "home retained gameplay players, match or bots");
        Require(FindObjectsOfType<EventSystem>(true).Length == 1 &&
            EventSystem.current != null && EventSystem.current.isActiveAndEnabled,
            "home requires exactly one active EventSystem");
        Require(EventSystem.current.currentSelectedGameObject == ButtonNamed("Btn_Play").gameObject,
            "home did not select PLAY for keyboard navigation");
        Require(Cursor.lockState == CursorLockMode.None && Cursor.visible && Mathf.Approximately(Time.timeScale, 1f),
            "home did not restore cursor and time scale");
        Require(Cs2LanSession.Instance == null ||
            (!Cs2LanSession.Instance.IsLanActive && Cs2LanSession.Instance.Endpoint == string.Empty),
            "home retained an active LAN session");
        return menu;
    }

    private IEnumerator WaitForHome()
    {
        yield return WaitUntil(() => SceneManager.GetActiveScene().name == Cs2SceneFlow.MainMenuScene &&
            !Cs2SceneFlow.IsLoading && FindObjectOfType<Cs2MainMenu>() != null,
            180f, "main menu did not finish loading");
        yield return null;
        yield return null;
    }

    private IEnumerator WaitForMap()
    {
        yield return WaitUntil(() => SceneManager.GetActiveScene().name == "fy_2000" &&
            !Cs2SceneFlow.IsLoading && Cs2LocalMatch.Instance != null &&
            FindObjectOfType<Cs2GameUi>() != null, 180f, "fy_2000 did not finish loading and bind gameplay");
        yield return null;
        Require(FindObjectsOfType<FirstPersonViewer>(true).Length == 1 &&
            FindObjectsOfType<Cs2LocalMatch>(true).Length == 1 &&
            FindObjectsOfType<Cs2GameUi>(true).Length == 1,
            "map did not create exactly one player, local match and game UI");
        Require(FindObjectOfType<Cs2MainMenu>() == null, "main menu controller survived gameplay scene load");
    }

    private IEnumerator ReturnViaPause()
    {
        Cs2GameUi ui = FindObjectOfType<Cs2GameUi>();
        Require(ui != null, "cannot return without gameplay UI");
        ui.OpenPauseMenu();
        yield return SettleUi();
        Require(ui.PauseMenu.IsOpen && ui.IsGameplayInputBlocked && Cursor.visible,
            "pause did not expose menu controls");
        Time.timeScale = 0.5f;
        yield return Click("MAIN MENU");
        Require(Cs2SceneFlow.IsLoading, "pause MAIN MENU button did not start scene return");
    }

    private void CheckInputValidation()
    {
        foreach (string invalid in new[] { null, "", "0", "65536", "-1", "+80", "80.0", "27015x" })
            Require(!Cs2MainMenu.TryParsePort(invalid, out _), "accepted invalid port: " + invalid);
        foreach (string valid in new[] { "1", "27015", "65535" })
            Require(Cs2MainMenu.TryParsePort(valid, out _), "rejected valid port: " + valid);
        foreach (string invalid in new[] { null, "", "127.1", "256.0.0.1", "1.2.3.-4",
            "0x7f.0.0.1", "1.2.3.4.5", "1 .2.3.4", "1.2.3.a" })
            Require(!Cs2MainMenu.TryParseIpv4(invalid, out _), "accepted invalid IPv4: " + invalid);
        Require(Cs2MainMenu.TryParseIpv4("192.168.001.010", out string normalized) &&
            normalized == "192.168.1.10", "IPv4 normalization did not preserve decimal octets");
    }

    private static void SelectMap(Cs2MainMenu menu, string scene)
    {
        MethodInfo select = typeof(Cs2MainMenu).GetMethod("SelectMap", BindingFlags.Instance | BindingFlags.NonPublic);
        if (select == null) throw new MissingMethodException("Cs2MainMenu.SelectMap");
        select.Invoke(menu, new object[] { scene });
    }

    private static InputField Field(Cs2MainMenu menu, string name)
    {
        foreach (InputField field in menu.GetComponentsInChildren<InputField>(true))
            if (field.name == name && field.gameObject.activeInHierarchy) return field;
        throw new InvalidOperationException("Active input field missing: " + name);
    }

    private static Button ButtonNamed(string name)
    {
        Button found = null;
        foreach (Button button in FindObjectsOfType<Button>())
        {
            if (button.name != name || !button.isActiveAndEnabled) continue;
            if (found != null) throw new InvalidOperationException("Duplicate active button: " + name);
            found = button;
        }
        if (found == null) throw new InvalidOperationException("Active button missing: " + name);
        return found;
    }

    private IEnumerator Click(string name)
    {
        yield return SettleUi();
        Button button = ButtonNamed(name);
        VerifyButtonPointer(button);
        button.onClick.Invoke();
    }

    private void VerifyButtonPointer(Button button)
    {
        string name = button.name;
        Require(button.interactable, "button is disabled: " + name);
        Canvas.ForceUpdateCanvases();
        RectTransform rect = button.GetComponent<RectTransform>();
        Canvas canvas = button.GetComponentInParent<Canvas>();
        Canvas root = canvas != null ? canvas.rootCanvas : null;
        Camera camera = root != null && root.renderMode != RenderMode.ScreenSpaceOverlay
            ? root.worldCamera : null;
        Vector2 center = RectTransformUtility.WorldToScreenPoint(camera, rect.TransformPoint(rect.rect.center));
        List<RaycastResult> hits = new List<RaycastResult>();
        Require(EventSystem.current != null, "cannot raycast button without EventSystem: " + name);
        EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = center }, hits);
        Require(hits.Count > 0 && hits[0].gameObject.GetComponentInParent<Button>() == button,
            "button center is covered or not raycastable: " + name + " (top=" +
            (hits.Count > 0 ? hits[0].gameObject.name : "none") + "; " +
            RaycastDiagnostic(button, root, center) + ")");
    }

    private static string RaycastDiagnostic(Button button, Canvas canvas, Vector2 center)
    {
        Graphic graphic = button.targetGraphic;
        GraphicRaycaster raycaster = canvas != null ? canvas.GetComponent<GraphicRaycaster>() : null;
        return "center=" + center + " screen=" + Screen.width + "x" + Screen.height +
            " canvas=" + (canvas == null ? "missing" : canvas.name +
                ", active=" + canvas.isActiveAndEnabled + ", mode=" + canvas.renderMode) +
            " raycaster=" + (raycaster != null && raycaster.isActiveAndEnabled) +
            " graphic=" + (graphic == null ? "missing" : graphic.name +
                ", active=" + graphic.isActiveAndEnabled + ", depth=" + graphic.depth +
                ", raycastTarget=" + graphic.raycastTarget + ", forward=" + graphic.transform.forward);
    }

    private static int FreePort()
    {
        TcpListener reservation = new TcpListener(IPAddress.Loopback, 0);
        try
        {
            reservation.Start();
            return ((IPEndPoint)reservation.LocalEndpoint).Port;
        }
        finally { reservation.Stop(); }
    }

    private static IEnumerator WaitUntil(Func<bool> ready, float seconds, string failure)
    {
        float deadline = Time.realtimeSinceStartup + seconds;
        while (!ready())
        {
            if (Time.realtimeSinceStartup >= deadline) throw new TimeoutException(failure);
            yield return null;
        }
    }

    private IEnumerator Capture(string name, int width = 1920, int height = 1080, float pause = 0.75f)
    {
        yield return SettleUi();
        if (pause > 0f) yield return new WaitForSecondsRealtime(pause);
        Canvas.ForceUpdateCanvases();
        Require(Screen.width == width && Screen.height == height,
            "Game view is " + Screen.width + "x" + Screen.height + "; expected " + width + "x" + height);
        string path = Path.Combine(captureDirectory, name + ".png");
        // Keep compatibility with the project's explicit assembly references.
        Type captureType = Type.GetType("UnityEngine.ScreenCapture, UnityEngine.ScreenCaptureModule", true);
        MethodInfo capture = captureType.GetMethod("CaptureScreenshot", new[] { typeof(string) });
        if (capture == null) throw new MissingMethodException("ScreenCapture.CaptureScreenshot");
        capture.Invoke(null, new object[] { path });
        yield return WaitUntil(() => CompletePng(path), 20f, "screenshot was not written: " + path);
        byte[] png = File.ReadAllBytes(path);
        Require(BigEndian(png, 16) == width && BigEndian(png, 20) == height,
            "screenshot resolution is not " + width + "x" + height + ": " + path);
        Debug.Log("CS2 MainMenu probe CAPTURE: " + path);
    }

    private static IEnumerator SettleUi()
    {
        Canvas.ForceUpdateCanvases();
        yield return null;
        yield return null;
        Canvas.ForceUpdateCanvases();
    }

    private static bool CompletePng(string path)
    {
        try
        {
            if (!File.Exists(path)) return false;
            byte[] bytes = File.ReadAllBytes(path);
            int end = bytes.Length - 8;
            return bytes.Length > 32 && bytes[0] == 137 && bytes[1] == 80 &&
                bytes[end] == 73 && bytes[end + 1] == 69 && bytes[end + 2] == 78 && bytes[end + 3] == 68;
        }
        catch (IOException) { return false; }
    }

    private static int BigEndian(byte[] bytes, int index) =>
        (bytes[index] << 24) | (bytes[index + 1] << 16) | (bytes[index + 2] << 8) | bytes[index + 3];

    private void Require(bool success, string message)
    {
        if (!success) throw new InvalidOperationException(message);
        assertions++;
    }

    private void Finish(int code, string details)
    {
        if (finished) return;
        finished = true;
        SessionState.SetBool(ArmKey, false);
        CloseProbeSockets();
        string result = "CS2 MainMenu probe " + (code == 0 ? "PASS: " : "FAIL: ") + details;
        try { File.WriteAllText(Path.Combine(captureDirectory, "result.txt"), result + Environment.NewLine); }
        catch (IOException) { }
        if (code == 0) Debug.Log(result);
        else Debug.LogError(result);
        if (SessionState.GetBool(ExitKey, false)) EditorApplication.Exit(code);
        else if (EditorApplication.isPlaying) EditorApplication.ExitPlaymode();
    }
}
#endif
