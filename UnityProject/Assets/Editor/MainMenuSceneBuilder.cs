using System;
using System.Linq;
using SlimUI.ModernMenu;
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>Reproducible, project-specific adaptation of the imported SlimUI prefab.</summary>
public static class MainMenuSceneBuilder
{
    public const string ScenePath = "Assets/Scenes/MainMenu.unity";
    private const string SourcePrefab = "Assets/SlimUI/Modern Menu 1/Prefabs/Canvas Templates/Canvas_DefaultTemplate1.prefab";
    private const string BackgroundPath = "Assets/Art/Menu/cs2-key-art.jpg";
    private static readonly Color Gold = new Color32(244, 196, 99, 255);
    private static readonly Color White = new Color32(240, 243, 243, 255);
    private static readonly Color Muted = new Color32(158, 170, 173, 255);
    private static Font regular, bold;

    [MenuItem("Tools/CS2 Viewer/Rebuild Main Menu")]
    public static void Build()
    {
        if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        GameObject source = AssetDatabase.LoadAssetAtPath<GameObject>(SourcePrefab);
        if (source == null) throw new InvalidOperationException("Import SlimUI before rebuilding the main menu: " + SourcePrefab);
        regular = Resources.Load<Font>("Hud/Fonts/Barlow-Regular");
        bold = Resources.Load<Font>("Hud/Fonts/Barlow-Semibold");
        Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

        GameObject cameraObject = new GameObject("Menu Camera", typeof(Camera), typeof(AudioListener));
        Camera camera = cameraObject.GetComponent<Camera>();
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = new Color32(12, 20, 23, 255);
        camera.cullingMask = 0;
        camera.orthographic = true;
        cameraObject.tag = "MainCamera";
        new GameObject("Menu Event System", typeof(EventSystem), typeof(StandaloneInputModule));
        Cs2MainMenu controller = new GameObject("Main Menu Controller").AddComponent<Cs2MainMenu>();
        AudioSource menuAudio = controller.gameObject.AddComponent<AudioSource>();
        menuAudio.playOnAwake = false;
        menuAudio.spatialBlend = 0f;
        menuAudio.dopplerLevel = 0f;
        menuAudio.reverbZoneMix = 0f;
        AudioClip pressSound = AssetDatabase.LoadAssetAtPath<AudioClip>(
            "Assets/SlimUI/Modern Menu 1/Audio/Clicks/SFX_Click_Mechanical.mp3");

        // Start from the real template, retaining its navigation and sprite states.
        // The project supplies settings/session behavior and a responsive canvas.
        GameObject home = (GameObject)PrefabUtility.InstantiatePrefab(source);
        PrefabUtility.UnpackPrefabInstance(home, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
        home.name = "SlimUI CS2 Home";
        controller.HomeView = home;
        Transform main = home.transform.Find("Canv_Main");
        Transform navigation = main.Find("MAIN/VerticalLayout");
        navigation.SetParent(main, false);
        foreach (Transform child in home.transform.Cast<Transform>().ToArray())
            if (child != main) UnityEngine.Object.DestroyImmediate(child.gameObject);
        foreach (Transform child in main.Cast<Transform>().ToArray())
            if (child != navigation) UnityEngine.Object.DestroyImmediate(child.gameObject);
        // Template settings write unrelated demo PlayerPrefs and quality values;
        // none of those demo managers or post-processing components enter this scene.
        foreach (MonoBehaviour component in home.GetComponentsInChildren<MonoBehaviour>(true))
            if (component is UIMenuManager || component is UISettingsManager ||
                component is ThemedUI || component is EventTrigger)
                UnityEngine.Object.DestroyImmediate(component);
        foreach (Transform child in home.GetComponentsInChildren<Transform>(true))
            GameObjectUtility.RemoveMonoBehavioursWithMissingScript(child.gameObject);

        Canvas canvas = main.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 0;
        RectTransform root = (RectTransform)main;
        root.localPosition = Vector3.zero;
        root.localRotation = Quaternion.identity;
        root.localScale = Vector3.one;
        CanvasScaler scaler = main.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;

        BuildBackdrop(root);
        RectTransform list = (RectTransform)navigation;
        list.name = "Navigation";
        Place(list, -620, -14, 440, 418);
        VerticalLayoutGroup layout = list.GetComponent<VerticalLayoutGroup>();
        if (layout == null) layout = list.gameObject.AddComponent<VerticalLayoutGroup>();
        layout.padding = new RectOffset();
        layout.spacing = 13;
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = true;
        layout.childForceExpandHeight = false;
        layout.childAlignment = TextAnchor.UpperLeft;
        ContentSizeFitter fitter = list.GetComponent<ContentSizeFitter>();
        if (fitter != null) UnityEngine.Object.DestroyImmediate(fitter);

        Button play = navigation.Find("Btn_PlayCampaign").GetComponent<Button>();
        Button host = UnityEngine.Object.Instantiate(play, navigation);
        Button join = navigation.Find("Btn_Extras").GetComponent<Button>();
        Button options = navigation.Find("Btn_Settings").GetComponent<Button>();
        Button quit = navigation.Find("Btn_Exit").GetComponent<Button>();
        ConfigureButton(play, "Btn_Play", "PLAY", controller.OpenPlay, 0);
        ConfigureButton(host, "Btn_Host", "CREATE SERVER", controller.OpenHost, 1);
        ConfigureButton(join, "Btn_Join", "JOIN SERVER", controller.OpenJoin, 2);
        ConfigureButton(options, "Btn_Options", "OPTIONS", controller.OpenOptions, 3);
        ConfigureButton(quit, "Btn_Exit", "EXIT", controller.RequestQuit, 4);
        Button[] buttons = { play, host, join, options, quit };
        for (int i = 0; i < buttons.Length; i++)
        {
            buttons[i].navigation = new Navigation
            {
                mode = Navigation.Mode.Explicit,
                selectOnUp = buttons[(i + buttons.Length - 1) % buttons.Length],
                selectOnDown = buttons[(i + 1) % buttons.Length]
            };
            Cs2MenuButtonFeedback feedback = buttons[i].GetComponent<Cs2MenuButtonFeedback>();
            feedback.Audio = menuAudio;
            feedback.PressSound = pressSound;
        }
        Animator intro = list.GetComponent<Animator>();
        if (intro == null) intro = list.gameObject.AddComponent<Animator>();
        intro.runtimeAnimatorController = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(
            "Assets/SlimUI/Modern Menu 1/Animations/Panels/WindowPopUpBig.controller");
        intro.updateMode = AnimatorUpdateMode.UnscaledTime;
        navigation.SetAsLastSibling();

        EditorSceneManager.SaveScene(scene, ScenePath);
        string[] maps = { "fy_2000", "de_dust2", "de_inferno", "de_nuke" };
        EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) }
            .Concat(maps.Select(map => new EditorBuildSettingsScene("Assets/Scenes/" + map + ".unity", true))).ToArray();
        AssetDatabase.SaveAssets();
        Debug.Log("CS2 main menu built from SlimUI; MainMenu is first, followed by four playable maps.");
    }

    private static void ConfigureButton(Button button, string name, string label, UnityAction action, int order)
    {
        button.name = name;
        button.gameObject.SetActive(true);
        button.transform.SetSiblingIndex(order);
        button.transform.localScale = Vector3.one;
        button.transform.localRotation = Quaternion.identity;
        button.onClick = new Button.ButtonClickedEvent();
        UnityEventTools.AddPersistentListener(button.onClick, action);
        Image frame = button.GetComponent<Image>();
        frame.color = Gold;
        // Keep the imported frame and hover/press sprites, replacing only the
        // old world-space label with the same font used throughout the game.
        foreach (Transform child in button.transform.Cast<Transform>().ToArray())
            UnityEngine.Object.DestroyImmediate(child.gameObject);
        Text text = Label(button.transform, "Label", label, 27, bold, White, 0, 0, 390, 64);
        text.alignment = TextAnchor.MiddleLeft;
        Image focus = Box(button.transform, "Focus accent", new Color(Gold.r, Gold.g, Gold.b, 0f),
            0, 0, 3, 18);
        focus.rectTransform.anchorMin = focus.rectTransform.anchorMax = new Vector2(0, .5f);
        focus.rectTransform.anchoredPosition = new Vector2(12, 0);
        Cs2MenuButtonFeedback feedback = button.gameObject.AddComponent<Cs2MenuButtonFeedback>();
        feedback.Label = text;
        feedback.FocusAccent = focus;
        LayoutElement size = button.GetComponent<LayoutElement>();
        if (size == null) size = button.gameObject.AddComponent<LayoutElement>();
        size.minHeight = 70;
        size.preferredHeight = 70;
        size.flexibleHeight = 0;
    }

    private static void BuildBackdrop(RectTransform root)
    {
        TextureImporter importer = AssetImporter.GetAtPath(BackgroundPath) as TextureImporter;
        if (importer == null)
            throw new InvalidOperationException("The CS2 menu background is missing: " + BackgroundPath);
        importer.textureType = TextureImporterType.Default;
        importer.sRGBTexture = true;
        importer.alphaSource = TextureImporterAlphaSource.None;
        importer.mipmapEnabled = false;
        importer.isReadable = false;
        importer.wrapMode = TextureWrapMode.Clamp;
        importer.filterMode = FilterMode.Bilinear;
        importer.npotScale = TextureImporterNPOTScale.None;
        importer.maxTextureSize = 4096;
        importer.textureCompression = TextureImporterCompression.Uncompressed;
        importer.SaveAndReimport();
        Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>(BackgroundPath);
        if (texture == null)
            throw new InvalidOperationException("The CS2 menu background could not be loaded: " + BackgroundPath);

        // Valve's Steam library key art shows both armed operators. Aligning the
        // wide image to the right preserves the pair at 16:9 without distortion.
        GameObject mapObject = new GameObject("CS2 key art background", typeof(RectTransform), typeof(CanvasRenderer), typeof(RawImage));
        mapObject.transform.SetParent(root, false);
        RawImage map = mapObject.GetComponent<RawImage>();
        map.texture = texture;
        map.raycastTarget = false;
        Stretch(map.rectTransform);
        AspectRatioFitter fit = mapObject.AddComponent<AspectRatioFitter>();
        fit.aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent;
        fit.aspectRatio = (float)texture.width / texture.height;
        map.rectTransform.localScale = new Vector3(1.055f, 1.055f, 1f);
        map.transform.SetAsFirstSibling();

        GameObject dustObject = new GameObject("Menu atmosphere", typeof(RectTransform),
            typeof(CanvasRenderer), typeof(Cs2MenuDust));
        dustObject.transform.SetParent(root, false);
        Cs2MenuDust dust = dustObject.GetComponent<Cs2MenuDust>();
        dust.raycastTarget = false;
        Stretch(dust.rectTransform);
        Cs2MenuAtmosphere atmosphere = root.gameObject.AddComponent<Cs2MenuAtmosphere>();
        atmosphere.Background = map.rectTransform;
        atmosphere.Dust = dust;
        atmosphere.AlignBackgroundRight = true;

        Shade(root, "Navigation shade", new Color32(5, 13, 18, 246), new Color32(5, 13, 18, 24), false);
        Cs2MenuGradient footerShade = Shade(root, "Footer shade",
            new Color32(5, 13, 18, 216), new Color32(5, 13, 18, 0), true);
        footerShade.rectTransform.anchorMax = new Vector2(1, 0);
        footerShade.rectTransform.pivot = new Vector2(.5f, 0);
        footerShade.rectTransform.anchoredPosition = Vector2.zero;
        footerShade.rectTransform.sizeDelta = new Vector2(0, 300);

        Box(root, "Gold marker", Gold, -864, 345, 3, 110);
        Label(root, "Mode", "COUNTER-STRIKE 2", 17, bold, Gold, -600, 432, 480, 32);
        Label(root, "Title", "CS2 LAN", 106, bold, White, -600, 345, 480, 130);
        Label(root, "Subtitle", "LOCAL PLAY  /  LAN", 22, regular, White, -600, 264, 480, 42);
        Label(root, "Menu guidance", "Play with bots or start a match\non your local network.", 22, regular, Muted,
            -600, -315, 480, 80);
        Label(root, "Footer", "CS2 LAN", 15, regular, Muted, -600, -486, 480, 30);
        Text version = Label(root, "Build version", "BUILD " + Application.version + "  /  LOCAL & LAN", 15,
            regular, Muted, 385, -486, 900, 30);
        version.alignment = TextAnchor.MiddleRight;
    }

    private static Cs2MenuGradient Shade(RectTransform parent, string name, Color start, Color end, bool vertical)
    {
        GameObject go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Cs2MenuGradient));
        go.transform.SetParent(parent, false);
        Cs2MenuGradient shade = go.GetComponent<Cs2MenuGradient>();
        shade.StartColor = start;
        shade.EndColor = end;
        shade.Vertical = vertical;
        shade.raycastTarget = false;
        Stretch(shade.rectTransform);
        return shade;
    }

    private static Image Box(Transform parent, string name, Color color, float x, float y, float w, float h)
    {
        GameObject go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        go.transform.SetParent(parent, false);
        Image image = go.GetComponent<Image>();
        image.color = color;
        image.raycastTarget = false;
        Place(image.rectTransform, x, y, w, h);
        return image;
    }

    private static Text Label(Transform parent, string name, string value, int size, Font font, Color color,
        float x, float y, float w, float h)
    {
        GameObject go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Text));
        go.transform.SetParent(parent, false);
        Text text = go.GetComponent<Text>();
        text.text = value;
        text.font = font;
        text.fontSize = size;
        text.color = color;
        text.alignment = TextAnchor.MiddleLeft;
        text.raycastTarget = false;
        text.horizontalOverflow = HorizontalWrapMode.Wrap;
        text.verticalOverflow = VerticalWrapMode.Overflow;
        Place(text.rectTransform, x, y, w, h);
        return text;
    }

    private static void Place(RectTransform rect, float x, float y, float width, float height)
    {
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(.5f, .5f);
        rect.anchoredPosition3D = new Vector3(x, y, 0);
        rect.sizeDelta = new Vector2(width, height);
        rect.localScale = Vector3.one;
        rect.localRotation = Quaternion.identity;
    }

    private static void Stretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
    }
}
