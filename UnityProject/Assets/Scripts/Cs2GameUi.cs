using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;

/// <summary>
/// Scene-local menu input and integration point for the weapon and match systems.
/// Each menu renders itself, so it can be revised without touching the HUD.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(FirstPersonViewer))]
public sealed class Cs2GameUi : MonoBehaviour
{
    private FirstPersonViewer viewer;
    private Cs2BuyMenu buyMenu;
    private Cs2WeaponInventory inventory;
    private Cs2Scoreboard scoreboard;
    private Cs2PauseMenu pauseMenu;
    private Cs2SettingsMenu settingsMenu;
    private Cs2MapSelector mapSelector;
    private Cs2LanMenu lanMenu;
    private Cs2TeamSelect teamSelect;
    private Cs2MatchOverlays matchOverlays;
    private Cs2AgentPreview agentPreview;
    private Cs2ScoreboardData scoreboardData;
    private GameObject hudCanvas;
    private Camera viewmodelCamera;
    private Cs2MenuBlur menuBlur;
    private bool mapSelectorReturnsToPause;
    private bool teamSelectReturnsToPause;

    public event Action<Cs2PurchaseRequest> PurchaseRequested;
    public event Action<Cs2PurchaseRequest> TeammatePurchaseRequested;
    public event Action RebuyRequested;
    public event Action AutobuyRequested;
    public event Action RefundAllRequested;
    public event Action<string> RefundItemRequested;
    public event Action<bool> TeamSelected;
    public event Action SpectateRequested;
    public event Action AutoSelectRequested;

    public Cs2BuyMenu BuyMenu => buyMenu;
    public Cs2WeaponInventory Inventory => inventory;
    public Cs2Scoreboard Scoreboard => scoreboard;
    public Cs2PauseMenu PauseMenu => pauseMenu;
    public Cs2SettingsMenu SettingsMenu => settingsMenu;
    public Cs2MapSelector MapSelector => mapSelector;
    public Cs2LanMenu LanMenu => lanMenu;
    public Cs2TeamSelect TeamSelect => teamSelect;
    public Cs2MatchOverlays MatchOverlays => matchOverlays;
    public Cs2AgentPreview AgentPreview => agentPreview;
    public bool IsGameplayInputBlocked => buyMenu != null && buyMenu.IsOpen
        || pauseMenu != null && pauseMenu.IsOpen
        || settingsMenu != null && settingsMenu.IsOpen
        || teamSelect != null && teamSelect.IsOpen
        || mapSelector != null && mapSelector.IsOpen
        || lanMenu != null && lanMenu.IsOpen;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void AttachToPlayer()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
        EnsureAttached();
    }

    private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        EnsureAttached();
    }

    private static void EnsureAttached()
    {
        FirstPersonViewer player = FindObjectOfType<FirstPersonViewer>();
        if (player != null && player.GetComponent<Cs2GameUi>() == null)
        {
            player.gameObject.AddComponent<Cs2GameUi>();
        }
    }

    private void Awake()
    {
        viewer = GetComponent<FirstPersonViewer>();
        EnsureEventSystem();
        buyMenu = GetComponent<Cs2BuyMenu>();
        if (buyMenu == null) buyMenu = gameObject.AddComponent<Cs2BuyMenu>();
        inventory = GetComponent<Cs2WeaponInventory>();
        if (inventory == null) inventory = gameObject.AddComponent<Cs2WeaponInventory>();
        buyMenu.SetItemAvailability(inventory.IsItemAvailable);
        buyMenu.SetPurchaseBlockReason(inventory.GetPurchaseBlockReason);
        buyMenu.SetRefundEligibility(inventory.CanRefundItem);
        scoreboard = GetComponent<Cs2Scoreboard>();
        if (scoreboard == null) scoreboard = gameObject.AddComponent<Cs2Scoreboard>();
        scoreboardData = Cs2ScoreboardData.CreateViewerData();
        scoreboard.SetData(scoreboardData);
        pauseMenu = GetComponent<Cs2PauseMenu>();
        if (pauseMenu == null) pauseMenu = gameObject.AddComponent<Cs2PauseMenu>();
        settingsMenu = GetComponent<Cs2SettingsMenu>();
        if (settingsMenu == null) settingsMenu = gameObject.AddComponent<Cs2SettingsMenu>();
        mapSelector = GetComponent<Cs2MapSelector>();
        if (mapSelector == null) mapSelector = gameObject.AddComponent<Cs2MapSelector>();
        lanMenu = GetComponent<Cs2LanMenu>();
        if (lanMenu == null) lanMenu = gameObject.AddComponent<Cs2LanMenu>();
        teamSelect = GetComponent<Cs2TeamSelect>();
        if (teamSelect == null) teamSelect = gameObject.AddComponent<Cs2TeamSelect>();
        matchOverlays = GetComponent<Cs2MatchOverlays>();
        if (matchOverlays == null) matchOverlays = gameObject.AddComponent<Cs2MatchOverlays>();
        agentPreview = GetComponent<Cs2AgentPreview>();
        if (agentPreview == null) agentPreview = gameObject.AddComponent<Cs2AgentPreview>();
        agentPreview.Bind(buyMenu, teamSelect);
        Cs2LocalMatch match = GetComponent<Cs2LocalMatch>();
        if (match == null) match = gameObject.AddComponent<Cs2LocalMatch>();
        pauseMenu.SetBotCounts(match.TeammateBotCount, match.OpponentBotCount);

        buyMenu.PurchaseRequested += ForwardPurchase;
        buyMenu.TeammatePurchaseRequested += ForwardTeammatePurchase;
        buyMenu.RebuyRequested += ForwardRebuy;
        buyMenu.AutobuyRequested += ForwardAutobuy;
        buyMenu.RefundAllRequested += ForwardRefundAll;
        buyMenu.RefundItemRequested += ForwardRefundItem;
        pauseMenu.ResumeRequested += Resume;
        pauseMenu.MapSelectionRequested += OpenMapSelectorFromPause;
        pauseMenu.LanRequested += OpenLanMenu;
        pauseMenu.SettingsRequested += OpenSettingsMenu;
        pauseMenu.MainMenuRequested += ReturnToMainMenu;
        pauseMenu.BotCountsChanged += SetBotCounts;
        settingsMenu.BackRequested += OpenPauseMenu;
        mapSelector.CloseRequested += CloseMapSelector;
        mapSelector.MapSelected += LoadMap;
        lanMenu.BackRequested += CloseLanMenu;
        pauseMenu.QuitRequested += Quit;
        pauseMenu.SwitchTeamsRequested += OpenTeamSelectMenu;
        teamSelect.TeamSelected += SelectTeam;
        teamSelect.BackRequested += CloseTeamSelectMenu;
        teamSelect.SpectateRequested += Spectate;
        teamSelect.AutoSelectRequested += AutoSelect;
        buyMenu.SetOpen(false);
        scoreboard.SetOpen(false);
        pauseMenu.SetOpen(false);
        settingsMenu.SetOpen(false);
        mapSelector.SetOpen(false);
        lanMenu.SetOpen(false);
        teamSelect.SetOpen(false);
        Cs2LanSession.EnsureInstance().BindScene(this, match);
    }

    private void Update()
    {
        if (Input.GetKeyDown(KeyCode.Escape))
        {
            if (settingsMenu.IsOpen)
            {
                if (!settingsMenu.TryCancelModal()) OpenPauseMenu();
            }
            else if (mapSelector.IsOpen) CloseMapSelector();
            else if (lanMenu.IsOpen) CloseLanMenu();
            else if (teamSelect.IsOpen) CloseTeamSelectMenu();
            else if (buyMenu.IsOpen) buyMenu.SetOpen(false);
            else pauseMenu.SetOpen(!pauseMenu.IsOpen);
        }

        if (Input.GetKeyDown(KeyCode.M) && !buyMenu.IsOpen &&
            !mapSelector.IsOpen && !settingsMenu.IsOpen && !lanMenu.IsOpen)
        {
            if (teamSelect.IsOpen) CloseTeamSelectMenu();
            else OpenTeamSelectMenu();
        }

        if (Input.GetKeyDown(KeyCode.B) && !pauseMenu.IsOpen &&
            !teamSelect.IsOpen && !mapSelector.IsOpen && !settingsMenu.IsOpen &&
            !lanMenu.IsOpen)
        {
            Cs2Damageable localBody = GetComponent<Cs2Damageable>();
            if (localBody == null || localBody.IsAlive)
                buyMenu.SetOpen(!buyMenu.IsOpen);
        }

        // CS2's quick-buy keys work with the buy menu open or closed. The
        // inventory applies the same buy-time, cash, and item rules as clicks.
        if (!pauseMenu.IsOpen && !teamSelect.IsOpen && !mapSelector.IsOpen &&
            !settingsMenu.IsOpen && !lanMenu.IsOpen)
        {
            Cs2Damageable localBody = GetComponent<Cs2Damageable>();
            if (localBody == null || localBody.IsAlive)
            {
                if (Input.GetKeyDown(KeyCode.F3)) ForwardAutobuy();
                if (Input.GetKeyDown(KeyCode.F4)) ForwardRebuy();
                if (!buyMenu.IsOpen && Input.GetKeyDown(KeyCode.Delete)) ForwardRefundAll();
            }
        }

        bool showScoreboard = !buyMenu.IsOpen && !teamSelect.IsOpen &&
            !mapSelector.IsOpen && !settingsMenu.IsOpen && !lanMenu.IsOpen &&
            (pauseMenu.IsOpen || Input.GetKey(KeyCode.Tab));
        if (scoreboard.IsOpen != showScoreboard) scoreboard.SetOpen(showScoreboard);
        if (showScoreboard) scoreboard.SetPauseContext(pauseMenu.IsOpen);
        Cs2LanSession session = Cs2LanSession.Instance;
        pauseMenu.SetBotControlsVisible(session == null || !session.IsLanActive);
        viewer.SetUiInputBlocked(IsGameplayInputBlocked);
        UpdateGameplayVisuals();
    }

    public void SetMoney(int money) => inventory.SetMoney(money);
    public void SetBuyTime(float secondsRemaining) => inventory.SetBuyTime(secondsRemaining);
    public void SetTeam(bool isCounterTerrorist)
    {
        FirstPersonViewmodel viewmodel = GetComponent<FirstPersonViewmodel>();
        if (viewmodel != null) viewmodel.SetTeam(isCounterTerrorist);
        if (inventory != null) inventory.SetTeam(isCounterTerrorist);
        buyMenu.SetTeam(isCounterTerrorist);
        if (agentPreview != null) agentPreview.SetTeam(isCounterTerrorist);
        Cs2Hud hud = GetComponent<Cs2Hud>();
        if (hud != null) hud.SetTeam(isCounterTerrorist);
    }

    public void SetScoreboardData(Cs2ScoreboardData data)
    {
        scoreboardData = data ?? Cs2ScoreboardData.CreateViewerData();
        scoreboard.SetData(scoreboardData);
        UpdateTeamSelectCounts();
    }

    private void SetBotCounts(int teammates, int opponents)
    {
        if (Cs2LanSession.Instance != null && Cs2LanSession.Instance.IsLanActive) return;
        Cs2LocalMatch match = GetComponent<Cs2LocalMatch>();
        if (match != null) match.ConfigureBots(teammates, opponents);
    }

    public void OpenBuyMenu()
    {
        Cs2Damageable localBody = GetComponent<Cs2Damageable>();
        if (localBody != null && !localBody.IsAlive) return;
        settingsMenu.SetOpen(false);
        mapSelector.SetOpen(false);
        lanMenu.SetOpen(false);
        mapSelectorReturnsToPause = false;
        pauseMenu.SetOpen(false);
        scoreboard.SetOpen(false);
        teamSelect.SetOpen(false);
        buyMenu.SetOpen(true);
        viewer.SetUiInputBlocked(true);
    }

    public void OpenPauseMenu()
    {
        settingsMenu.SetOpen(false);
        mapSelector.SetOpen(false);
        lanMenu.SetOpen(false);
        mapSelectorReturnsToPause = false;
        buyMenu.SetOpen(false);
        teamSelect.SetOpen(false);
        scoreboard.SetOpen(true);
        pauseMenu.SetOpen(true);
        viewer.SetUiInputBlocked(true);
    }

    public void OpenTeamSelectMenu()
    {
        teamSelectReturnsToPause = pauseMenu.IsOpen;
        settingsMenu.SetOpen(false);
        mapSelector.SetOpen(false);
        lanMenu.SetOpen(false);
        mapSelectorReturnsToPause = false;
        buyMenu.SetOpen(false);
        pauseMenu.SetOpen(false);
        scoreboard.SetOpen(false);
        teamSelect.SetOpen(true);
        viewer.SetUiInputBlocked(true);
    }

    private void CloseTeamSelectMenu()
    {
        teamSelect.SetOpen(false);
        bool returnToPause = teamSelectReturnsToPause;
        teamSelectReturnsToPause = false;
        if (returnToPause) OpenPauseMenu();
        else viewer.SetUiInputBlocked(false);
    }

    private void Resume()
    {
        settingsMenu.SetOpen(false);
        pauseMenu.SetOpen(false);
        scoreboard.SetOpen(false);
        viewer.SetUiInputBlocked(false);
    }

    public void OpenMapSelector(bool returnToPause = false)
    {
        if (Cs2LanSession.Instance != null && Cs2LanSession.Instance.IsClient)
        {
            if (lanMenu != null) lanMenu.SetStatus("Only the LAN host can change maps.");
            OpenLanMenu();
            return;
        }
        settingsMenu.SetOpen(false);
        mapSelectorReturnsToPause = returnToPause;
        buyMenu.SetOpen(false);
        pauseMenu.SetOpen(false);
        teamSelect.SetOpen(false);
        lanMenu.SetOpen(false);
        scoreboard.SetOpen(false);
        Cs2LanSession session = Cs2LanSession.Instance;
        mapSelector.IncludeTraining = session == null || !session.IsLanActive;
        mapSelector.SetOpen(true);
        viewer.SetUiInputBlocked(true);
    }

    public void OpenSettingsMenu()
    {
        buyMenu.SetOpen(false);
        pauseMenu.SetOpen(false);
        teamSelect.SetOpen(false);
        mapSelector.SetOpen(false);
        lanMenu.SetOpen(false);
        mapSelectorReturnsToPause = false;
        scoreboard.SetOpen(false);
        settingsMenu.SetOpen(true);
        viewer.SetUiInputBlocked(true);
    }

    private void OpenMapSelectorFromPause()
    {
        OpenMapSelector(true);
    }

    private void CloseMapSelector()
    {
        mapSelector.SetOpen(false);
        bool returnToPause = mapSelectorReturnsToPause;
        mapSelectorReturnsToPause = false;
        if (returnToPause) OpenPauseMenu();
        else viewer.SetUiInputBlocked(false);
    }

    public void OpenLanMenu()
    {
        settingsMenu.SetOpen(false);
        mapSelector.SetOpen(false);
        buyMenu.SetOpen(false);
        teamSelect.SetOpen(false);
        pauseMenu.SetOpen(false);
        scoreboard.SetOpen(false);
        lanMenu.SetOpen(true);
        viewer.SetUiInputBlocked(true);
    }

    public void CloseLanMenu()
    {
        lanMenu.SetOpen(false);
        OpenPauseMenu();
    }

    private void LoadMap(string sceneName)
    {
        if (!Application.CanStreamedLevelBeLoaded(sceneName))
        {
            Debug.LogWarning("Map scene is not registered in Build Settings: " + sceneName);
            return;
        }
        if (SceneManager.GetActiveScene().name == sceneName)
        {
            CloseMapSelector();
            return;
        }
        Cs2LanSession session = Cs2LanSession.Instance;
        if (session != null && session.IsClient) return;
        if (session != null && session.IsHost &&
            sceneName == Cs2SceneFlow.TrainingScene) return;
        if (Cs2SceneFlow.IsLoading) return;
        if (session != null && session.IsHost)
        {
            session.HostMapChange(sceneName);
            Cs2SceneFlow.ChangeSessionMap(sceneName);
        }
        else Cs2SceneFlow.Play(sceneName);
    }

    private static void Quit()
    {
        Application.Quit();
    }

    private static void ReturnToMainMenu()
    {
        Cs2SceneFlow.ReturnToMainMenu();
    }

    private void ForwardPurchase(Cs2PurchaseRequest request)
    {
        PurchaseRequested?.Invoke(request);
    }

    private void ForwardTeammatePurchase(Cs2PurchaseRequest request) =>
        TeammatePurchaseRequested?.Invoke(request);

    private void ForwardRebuy() => RebuyRequested?.Invoke();
    private void ForwardAutobuy() => AutobuyRequested?.Invoke();
    private void ForwardRefundAll() => RefundAllRequested?.Invoke();
    private void ForwardRefundItem(string itemId) =>
        RefundItemRequested?.Invoke(itemId);

    private void UpdateGameplayVisuals()
    {
        if (hudCanvas == null)
        {
            Transform hud = transform.Find("CS2 HUD");
            if (hud != null) hudCanvas = hud.gameObject;
        }
        bool visible = !IsGameplayInputBlocked;
        bool hudVisible = visible && (viewer == null || !viewer.IsDeathViewActive);
        if (hudCanvas != null && hudCanvas.activeSelf != hudVisible)
            hudCanvas.SetActive(hudVisible);

        // The viewmodel's own OnDisable restores the world camera's culling
        // mask, so keep that component alive and toggle its dedicated camera.
        if (viewmodelCamera == null || menuBlur == null)
        {
            Camera[] cameras = GetComponentsInChildren<Camera>(true);
            foreach (Camera camera in cameras)
            {
                if (camera.name == "First Person Viewmodel Camera")
                {
                    viewmodelCamera = camera;
                }
                else if (menuBlur == null)
                {
                    menuBlur = camera.GetComponent<Cs2MenuBlur>();
                    if (menuBlur == null)
                        menuBlur = camera.gameObject.AddComponent<Cs2MenuBlur>();
                }
            }
        }
        if (viewmodelCamera != null && viewmodelCamera.enabled != visible)
            viewmodelCamera.enabled = visible;
        if (menuBlur != null && menuBlur.IsBlurred != !visible)
            menuBlur.SetBlurred(!visible);
    }

    private void SelectTeam(bool isCounterTerrorist)
    {
        teamSelect.SetOpen(false);
        teamSelectReturnsToPause = false;
        SetTeam(isCounterTerrorist);
        SetLocalPlayerTeam(isCounterTerrorist
            ? Cs2ScoreboardTeam.CounterTerrorists : Cs2ScoreboardTeam.Terrorists);
        TeamSelected?.Invoke(isCounterTerrorist);
        viewer.SetUiInputBlocked(false);
    }

    private void Spectate()
    {
        teamSelect.SetOpen(false);
        teamSelectReturnsToPause = false;
        SetLocalPlayerTeam(Cs2ScoreboardTeam.Spectator);
        SpectateRequested?.Invoke();
        viewer.SetUiInputBlocked(false);
    }

    private void SetLocalPlayerTeam(Cs2ScoreboardTeam team)
    {
        if (scoreboardData == null) scoreboardData = Cs2ScoreboardData.CreateViewerData();
        Cs2ScoreboardPlayer local = scoreboardData.Players.Find(
            player => player != null && player.IsLocalPlayer);
        if (local == null)
        {
            local = new Cs2ScoreboardPlayer { Name = "LOCAL PLAYER", IsLocalPlayer = true };
            scoreboardData.Players.Add(local);
        }
        local.Team = team;
        scoreboard.SetData(scoreboardData);
        UpdateTeamSelectCounts();
    }

    private void UpdateTeamSelectCounts()
    {
        if (teamSelect == null || scoreboardData == null) return;
        int terrorists = 0;
        int counterTerrorists = 0;
        foreach (Cs2ScoreboardPlayer player in scoreboardData.Players)
        {
            if (player == null) continue;
            if (player.Team == Cs2ScoreboardTeam.Terrorists) terrorists++;
            else if (player.Team == Cs2ScoreboardTeam.CounterTerrorists) counterTerrorists++;
        }
        teamSelect.SetTeamCounts(terrorists, counterTerrorists);
    }

    private void AutoSelect()
    {
        if (AutoSelectRequested != null) AutoSelectRequested.Invoke();
        else SelectTeam(true);
    }

    private void OnDestroy()
    {
        if (buyMenu != null)
        {
            buyMenu.PurchaseRequested -= ForwardPurchase;
            buyMenu.TeammatePurchaseRequested -= ForwardTeammatePurchase;
            buyMenu.RebuyRequested -= ForwardRebuy;
            buyMenu.AutobuyRequested -= ForwardAutobuy;
            buyMenu.RefundAllRequested -= ForwardRefundAll;
            buyMenu.RefundItemRequested -= ForwardRefundItem;
        }
        if (pauseMenu != null)
        {
            pauseMenu.ResumeRequested -= Resume;
            pauseMenu.MapSelectionRequested -= OpenMapSelectorFromPause;
            pauseMenu.SettingsRequested -= OpenSettingsMenu;
            pauseMenu.MainMenuRequested -= ReturnToMainMenu;
            pauseMenu.BotCountsChanged -= SetBotCounts;
            pauseMenu.QuitRequested -= Quit;
            pauseMenu.SwitchTeamsRequested -= OpenTeamSelectMenu;
        }
        if (settingsMenu != null) settingsMenu.BackRequested -= OpenPauseMenu;
        if (mapSelector != null)
        {
            mapSelector.CloseRequested -= CloseMapSelector;
            mapSelector.MapSelected -= LoadMap;
        }
        if (pauseMenu != null) pauseMenu.LanRequested -= OpenLanMenu;
        if (lanMenu != null) lanMenu.BackRequested -= CloseLanMenu;
        if (teamSelect != null)
        {
            teamSelect.TeamSelected -= SelectTeam;
            teamSelect.BackRequested -= CloseTeamSelectMenu;
            teamSelect.SpectateRequested -= Spectate;
            teamSelect.AutoSelectRequested -= AutoSelect;
        }
    }

    private void OnDisable()
    {
        if (settingsMenu != null) settingsMenu.SetOpen(false);
        if (mapSelector != null) mapSelector.SetOpen(false);
        if (lanMenu != null) lanMenu.SetOpen(false);
        if (hudCanvas != null) hudCanvas.SetActive(true);
        if (viewmodelCamera != null) viewmodelCamera.enabled = true;
        if (menuBlur != null) menuBlur.SetBlurred(false);
        if (viewer != null) viewer.SetUiInputBlocked(false);
    }

    private void EnsureEventSystem()
    {
        if (FindObjectOfType<EventSystem>() != null) return;
        GameObject system = new GameObject("UI Event System", typeof(EventSystem),
            typeof(StandaloneInputModule));
        system.transform.SetParent(transform, false);
    }
}
