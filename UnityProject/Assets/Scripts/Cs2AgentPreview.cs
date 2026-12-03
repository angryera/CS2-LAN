using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

/// <summary>
/// Renders the exported CS2 agents into the buy and team-select menus. The
/// characters are static, posed meshes; gameplay character ownership stays
/// with the caller.
/// </summary>
[DisallowMultipleComponent]
public sealed class Cs2AgentPreview : MonoBehaviour
{
    private const int TerroristLayer = 28;
    private const int CounterTerroristLayer = 29;
    private static readonly Vector3 StagePosition = new Vector3(0f, -5000f, 0f);

    private Cs2BuyMenu buyMenu;
    private Cs2TeamSelect teamSelect;
    private GameObject stageRoot;
    private Camera terroristCamera;
    private Camera counterTerroristCamera;
    private RenderTexture terroristTexture;
    private RenderTexture counterTerroristTexture;
    private RawImage buyImage;
    private bool counterTerrorist;

    private void Awake()
    {
        stageRoot = new GameObject("CS2 Agent Preview Stage");
        stageRoot.transform.position = StagePosition;
        terroristTexture = CreateAgent("Agents/Leet/Leet", "Leet", 0f,
            TerroristLayer, out terroristCamera);
        counterTerroristTexture = CreateAgent("Agents/SAS/SAS", "SAS", 10f,
            CounterTerroristLayer, out counterTerroristCamera);
    }

    /// <summary>Attaches the previews to menu canvases built by the UI components.</summary>
    public void Bind(Cs2BuyMenu buy, Cs2TeamSelect teams)
    {
        buyMenu = buy;
        teamSelect = teams;
        BindBuyMenu();
        BindTeamSelect();
    }

    /// <summary>Switches the buy menu agent to the selected team.</summary>
    public void SetTeam(bool isCounterTerrorist)
    {
        counterTerrorist = isCounterTerrorist;
        if (buyImage != null)
            buyImage.texture = counterTerrorist ? counterTerroristTexture : terroristTexture;
    }

    private void LateUpdate()
    {
        bool showTeams = teamSelect != null && teamSelect.IsOpen;
        bool showBuy = buyMenu != null && buyMenu.IsOpen;
        if (terroristCamera != null)
            terroristCamera.enabled = showTeams || showBuy && !counterTerrorist;
        if (counterTerroristCamera != null)
            counterTerroristCamera.enabled = showTeams || showBuy && counterTerrorist;
    }

    private void OnDisable()
    {
        if (terroristCamera != null) terroristCamera.enabled = false;
        if (counterTerroristCamera != null) counterTerroristCamera.enabled = false;
    }

    private void OnDestroy()
    {
        if (stageRoot != null) Destroy(stageRoot);
        if (terroristTexture != null)
        {
            terroristTexture.Release();
            Destroy(terroristTexture);
        }
        if (counterTerroristTexture != null)
        {
            counterTerroristTexture.Release();
            Destroy(counterTerroristTexture);
        }
    }

    private RenderTexture CreateAgent(string resourcePath, string name, float x,
        int layer, out Camera previewCamera)
    {
        previewCamera = null;
        GameObject prefab = Resources.Load<GameObject>(resourcePath);
        if (prefab == null)
        {
            Debug.LogWarning("Missing CS2 agent preview asset: " + resourcePath, this);
            return null;
        }

        GameObject model = Instantiate(prefab, stageRoot.transform, false);
        model.name = name + " Agent";
        model.transform.localPosition = new Vector3(x, 0f, 0f);
        // glTFast converts the Source 2 mesh forward axis when importing it.
        // Face the agent toward the preview camera rather than showing its back.
        model.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
        SetPreviewLayer(model.transform, layer);
        foreach (Animator animator in model.GetComponentsInChildren<Animator>(true))
            animator.enabled = false;
        foreach (Animation animation in model.GetComponentsInChildren<Animation>(true))
            animation.enabled = false;

        RenderTexture texture = new RenderTexture(512, 768, 24,
            RenderTextureFormat.ARGB32, RenderTextureReadWrite.Default);
        texture.name = name + " Agent Preview";
        texture.antiAliasing = 4;
        texture.filterMode = FilterMode.Bilinear;
        texture.wrapMode = TextureWrapMode.Clamp;
        texture.Create();

        GameObject cameraObject = new GameObject(name + " Agent Camera");
        cameraObject.transform.SetParent(stageRoot.transform, false);
        cameraObject.transform.localPosition = new Vector3(x, 1.02f, -4.1f);
        cameraObject.transform.localRotation = Quaternion.LookRotation(
            new Vector3(0f, -0.02f, 4.1f), Vector3.up);
        previewCamera = cameraObject.AddComponent<Camera>();
        previewCamera.clearFlags = CameraClearFlags.SolidColor;
        previewCamera.backgroundColor = new Color(0f, 0f, 0f, 0f);
        previewCamera.cullingMask = 1 << layer;
        previewCamera.nearClipPlane = 0.1f;
        previewCamera.farClipPlane = 12f;
        previewCamera.fieldOfView = 29f;
        previewCamera.allowHDR = false;
        previewCamera.allowMSAA = true;
        previewCamera.useOcclusionCulling = false;
        previewCamera.targetTexture = texture;
        previewCamera.enabled = false;

        CreateLight(name + " Key Light", x, layer,
            new Vector3(0.35f, -0.8f, 0.8f),
            new Color(1f, 0.96f, 0.9f), 1.25f);
        CreateLight(name + " Fill Light", x, layer,
            new Vector3(-0.5f, -0.35f, 0.7f),
            new Color(0.63f, 0.77f, 1f), 0.6f);
        return texture;
    }

    private void CreateLight(string name, float x, int layer, Vector3 direction,
        Color color, float intensity)
    {
        GameObject lightObject = new GameObject(name);
        lightObject.transform.SetParent(stageRoot.transform, false);
        lightObject.transform.localPosition = new Vector3(x, 2f, -2f);
        lightObject.transform.localRotation = Quaternion.LookRotation(direction);
        Light light = lightObject.AddComponent<Light>();
        light.type = LightType.Directional;
        light.color = color;
        light.intensity = intensity;
        light.shadows = LightShadows.None;
        light.cullingMask = 1 << layer;
    }

    private static void SetPreviewLayer(Transform root, int layer)
    {
        root.gameObject.layer = layer;
        Renderer renderer = root.GetComponent<Renderer>();
        if (renderer != null)
        {
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
        }
        for (int i = 0; i < root.childCount; i++)
            SetPreviewLayer(root.GetChild(i), layer);
    }

    private void BindBuyMenu()
    {
        if (buyMenu == null) return;
        Transform canvas = buyMenu.transform.Find("CS2 Buy Menu");
        Transform contents = FindChild(canvas, "Buy menu contents");
        if (contents == null || terroristTexture == null || counterTerroristTexture == null)
            return;

        buyImage = NewImage("Agent preview", contents, terroristTexture);
        RectTransform rect = buyImage.rectTransform;
        rect.anchorMin = rect.anchorMax = new Vector2(0f, 1f);
        rect.pivot = new Vector2(0f, 1f);
        rect.anchoredPosition = new Vector2(962f, -38f);
        rect.sizeDelta = new Vector2(350f, 525f);

        Transform emblem = FindChild(contents, "Team emblem");
        Transform label = FindChild(contents, "Team");
        if (emblem != null)
        {
            rect.SetSiblingIndex(emblem.GetSiblingIndex());
            emblem.gameObject.SetActive(false);
        }
        if (label != null) label.gameObject.SetActive(false);
        SetTeam(counterTerrorist);
    }

    private void BindTeamSelect()
    {
        if (teamSelect == null) return;
        Transform canvas = teamSelect.transform.Find("CS2 Team Select");
        BindTeamPanel(FindChild(canvas, "Terrorist choice"), terroristTexture);
        BindTeamPanel(FindChild(canvas, "Counter-Terrorist choice"),
            counterTerroristTexture);
    }

    private static void BindTeamPanel(Transform panel, RenderTexture texture)
    {
        if (panel == null || texture == null) return;
        RawImage image = NewImage("Agent preview", panel, texture);
        RectTransform rect = image.rectTransform;
        rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0f);
        rect.pivot = new Vector2(0.5f, 0f);
        rect.anchoredPosition = new Vector2(0f, 0f);
        rect.sizeDelta = new Vector2(526f, 790f);
        rect.SetAsFirstSibling();
    }

    private static RawImage NewImage(string name, Transform parent, Texture texture)
    {
        GameObject objectWithImage = new GameObject(name, typeof(RectTransform),
            typeof(RawImage));
        objectWithImage.transform.SetParent(parent, false);
        RawImage image = objectWithImage.GetComponent<RawImage>();
        image.texture = texture;
        image.color = Color.white;
        image.raycastTarget = false;
        return image;
    }

    private static Transform FindChild(Transform root, string name)
    {
        if (root == null) return null;
        if (root.name == name) return root;
        for (int i = 0; i < root.childCount; i++)
        {
            Transform found = FindChild(root.GetChild(i), name);
            if (found != null) return found;
        }
        return null;
    }
}
