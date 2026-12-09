using System;
using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Scene navigation shared by the front end and LAN session. The runner lives
/// across scene changes so its loading state survives destruction of the menu.
/// </summary>
[DisallowMultipleComponent]
public sealed class Cs2SceneFlow : MonoBehaviour
{
    public const string MainMenuScene = "MainMenu";
    public const string TrainingScene = "training_range";

    private static Cs2SceneFlow instance;
    private Cs2LoadingScreen loadingScreen;
    private static string pendingHostScene;
    private static int pendingHostPort;
    private static Cs2LanHostOptions pendingHostOptions;

    public static bool IsLoading { get; private set; }
    public static string LoadingLabel { get; private set; } = string.Empty;
    public static float LoadingProgress { get; private set; }
    public static string LoadingScene { get; private set; } = string.Empty;
    public static event Action Changed;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        instance = null;
        pendingHostScene = null;
        pendingHostPort = 0;
        pendingHostOptions = null;
        IsLoading = false;
        LoadingLabel = string.Empty;
        LoadingProgress = 0f;
        LoadingScene = string.Empty;
        Changed = null;
    }

    /// <summary>Only the four supported gameplay maps can be launched.</summary>
    public static bool IsPlayableMap(string scene)
    {
        return (scene == "fy_2000" || scene == "de_dust2" ||
            scene == "de_inferno" || scene == "de_nuke") &&
            Application.CanStreamedLevelBeLoaded(scene);
    }

    public static bool Play(string scene)
    {
        if (IsLoading || (!IsPlayableMap(scene) &&
            !(scene == TrainingScene && Application.CanStreamedLevelBeLoaded(scene)))) return false;
        ClearPendingSession();
        LeaveCurrentSession();
        return BeginLoad(scene, "Loading " + MapLabel(scene) + "...");
    }

    /// <summary>Change maps while preserving a live LAN host or client session.</summary>
    public static bool ChangeSessionMap(string scene)
    {
        if (IsLoading || !IsPlayableMap(scene)) return false;
        return BeginLoad(scene, "Loading " + MapLabel(scene) + "...");
    }

    public static bool Host(string scene, int port)
    {
        return Host(scene, new Cs2LanHostOptions(), port);
    }

    public static bool Host(string scene, Cs2LanHostOptions options)
    {
        return Host(scene, options, Cs2LanTransport.DefaultPort);
    }

    public static bool Host(string scene, Cs2LanHostOptions options, int port)
    {
        if (IsLoading || !IsPlayableMap(scene) || !ValidPort(port)) return false;
        ClearPendingSession();
        LeaveCurrentSession();
        pendingHostScene = scene;
        pendingHostPort = port;
        pendingHostOptions = (options ?? new Cs2LanHostOptions()).ValidatedCopy();
        return BeginLoad(scene, "Creating LAN server on " + MapLabel(scene) + "...");
    }

    public static bool Join(string address, int port)
    {
        if (IsLoading || string.IsNullOrWhiteSpace(address) || !ValidPort(port))
            return false;
        ClearPendingSession();
        // The welcome packet supplies the map; stay on the menu while connecting
        // so connection failures remain visible and the player can retry.
        Cs2LanSession session = Cs2LanSession.EnsureInstance();
        session.Join(address.Trim(), port);
        return session.IsClient;
    }

    public static bool ReturnToMainMenu()
    {
        if (IsLoading || !Application.CanStreamedLevelBeLoaded(MainMenuScene))
            return false;
        ClearPendingSession();
        LeaveCurrentSession();
        RestoreMenuInput();
        if (SceneManager.GetActiveScene().name == MainMenuScene) return true;
        return BeginLoad(MainMenuScene, "Returning to main menu...");
    }

    /// <summary>
    /// Called by Cs2LanSession.BindScene after it binds the gameplay components.
    /// No request exists when playing a map directly in the Unity editor.
    /// </summary>
    internal static bool StartPendingHost(Cs2LanSession session)
    {
        if (session == null || string.IsNullOrEmpty(pendingHostScene) ||
            SceneManager.GetActiveScene().name != pendingHostScene) return false;
        int port = pendingHostPort;
        Cs2LanHostOptions options = pendingHostOptions;
        ClearPendingSession();
        session.Host(options, port);
        return true;
    }

    private static bool BeginLoad(string scene, string label)
    {
        if (IsLoading) return false;
        if (instance == null)
        {
            GameObject root = new GameObject("CS2 Scene Flow");
            instance = root.AddComponent<Cs2SceneFlow>();
        }
        IsLoading = true;
        LoadingProgress = 0f;
        LoadingScene = scene;
        LoadingLabel = label;
        RestoreMenuInput();
        instance.loadingScreen.Show(scene, label);
        Changed?.Invoke();
        instance.StartCoroutine(instance.Load(scene));
        return true;
    }

    private IEnumerator Load(string scene)
    {
        // Give the loading canvas a frame to render before scene import starts.
        yield return null;
        AsyncOperation operation;
        try
        {
            operation = SceneManager.LoadSceneAsync(scene, LoadSceneMode.Single);
        }
        catch (Exception exception)
        {
            FailLoad(scene, exception.Message);
            yield break;
        }
        if (operation == null)
        {
            FailLoad(scene, "Unity did not create a scene loading operation.");
            yield break;
        }
        operation.allowSceneActivation = false;
        float startedAt = Time.unscaledTime;
        // Keep the destination artwork visible briefly even on a warm load.
        while (operation.progress < 0.9f || Time.unscaledTime - startedAt < 0.65f)
        {
            LoadingProgress = Mathf.Min(0.98f, operation.progress / 0.9f);
            loadingScreen.SetProgress(LoadingProgress);
            Changed?.Invoke();
            yield return null;
        }
        operation.allowSceneActivation = true;
        while (!operation.isDone)
        {
            LoadingProgress = Mathf.Clamp01(operation.progress / 0.9f);
            loadingScreen.SetProgress(LoadingProgress);
            Changed?.Invoke();
            yield return null;
        }

        if (pendingHostScene == scene)
        {
            FailLoad(scene, "The map did not create its gameplay session.");
            yield break;
        }

        IsLoading = false;
        LoadingProgress = 1f;
        LoadingScene = string.Empty;
        LoadingLabel = string.Empty;
        if (scene == MainMenuScene) RestoreMenuInput();
        loadingScreen.Hide();
        Changed?.Invoke();
    }

    private static void FailLoad(string scene, string reason)
    {
        ClearPendingSession();
        IsLoading = false;
        LoadingProgress = 0f;
        LoadingScene = string.Empty;
        LoadingLabel = "Could not load " + scene + ": " + reason;
        Debug.LogError(LoadingLabel);
        if (instance != null && instance.loadingScreen != null) instance.loadingScreen.Hide();
        Changed?.Invoke();
    }

    private static void ClearPendingSession()
    {
        pendingHostScene = null;
        pendingHostPort = 0;
        pendingHostOptions = null;
    }

    private static void LeaveCurrentSession()
    {
        Cs2LanSession session = Cs2LanSession.Instance;
        if (session != null) session.LeaveScene();
    }

    private static bool ValidPort(int port) => port >= 1 && port <= 65535;

    private static string MapLabel(string scene)
    {
        if (scene == TrainingScene) return "Training Range";
        if (scene == "fy_2000") return "$2000$";
        if (scene == "de_dust2") return "Dust II";
        if (scene == "de_inferno") return "Inferno";
        if (scene == "de_nuke") return "Nuke";
        return scene;
    }

    private static void RestoreMenuInput()
    {
        Time.timeScale = 1f;
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
    }

    private void Awake()
    {
        if (instance != null && instance != this)
        {
            Destroy(gameObject);
            return;
        }
        instance = this;
        DontDestroyOnLoad(gameObject);
        loadingScreen = gameObject.AddComponent<Cs2LoadingScreen>();
    }

    private void OnDestroy()
    {
        if (instance != this) return;
        instance = null;
        IsLoading = false;
        LoadingScene = string.Empty;
        ClearPendingSession();
    }
}
