using Unity.Profiling;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// CS2-style presentation HUD for the map viewer. Match data that the viewer
/// does not simulate is deliberately shown as unavailable rather than invented.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(FirstPersonViewer))]
public sealed class Cs2Hud : MonoBehaviour
{
    private const float SourceUnitsPerMetre = 1f / 0.0254f;
    private const float RadarDiameter = 250f;
    private const float RadarZoom = 2.05f;
    private const int MaxKillCards = 5;
    private const int ExtraKillCardIndex = MaxKillCards;
    private const int KillFlagCount = MaxKillCards + 1;
    private const float KillCardDrawSeconds = 0.7f;
    private const float KillCardFanSpread = 2.3f;
    private const float HudPrimaryOpacity = 0.78f;
    private const float HudSecondaryOpacity = 0.7f;
    private const string PerformancePanelKey = "Cs2Viewer.ShowPerformancePanel";
    private const double PerformanceSampleSeconds = 0.5d;
    private static readonly Color32 White = new Color32(243, 241, 230, 255);
    private static readonly Color32 Muted = new Color32(184, 192, 194, 210);
    private static readonly Color32 CtBlue = new Color32(149, 194, 232, 255);
    private static readonly Color32 TGold = new Color32(237, 194, 98, 255);
    private static readonly FirstPersonViewmodel.WeaponSlot[] WeaponSlots =
    {
        FirstPersonViewmodel.WeaponSlot.Primary,
        FirstPersonViewmodel.WeaponSlot.Secondary,
        FirstPersonViewmodel.WeaponSlot.Melee
    };

    private FirstPersonViewer viewer;
    private FirstPersonViewmodel viewmodel;
    private Cs2WeaponInventory weaponInventory;
    private GameObject canvasObject;
    private Font regularFont;
    private Font boldFont;
    private RectTransform radarRotation;
    private RectTransform radarMapRect;
    private RectTransform bombMarkerA;
    private RectTransform bombMarkerB;
    private readonly RectTransform[] teammateMarkers = new RectTransform[9];
    private readonly Image[] teammateMarkerDots = new Image[9];
    private RawImage radarMapImage;
    private Texture2D upperMap;
    private Texture2D lowerMap;
    private GameObject controlsPanel;
    private GameObject performancePanel;
    private Text performanceFpsText;
    private Text performanceFrameTimeText;
    private Text performanceMainThreadText;
    private Text performanceBatchesText;
    private Text performanceSetPassesText;
    private Text performanceTrianglesText;
    private Text performanceMemoryText;
    private bool showPerformancePanel;
    private bool performanceRecordersStarted;
    private double performanceSampleStartedAt;
    private int performanceSampleFrames;
    private ProfilerRecorder mainThreadRecorder;
    private ProfilerRecorder batchesRecorder;
    private ProfilerRecorder setPassesRecorder;
    private ProfilerRecorder trianglesRecorder;
    private GameObject weaponLoadoutPanel;
    private bool showWeaponLoadout = true;
    private Text controlsModeText;
    private Text activeWeaponText;
    private Text ammoText;
    private Text ammoReserveText;
    private Image ammoClipBar;
    private Image ammoClipBarBackground;
    private RawImage ammoReserveIcon;
    private string activeReserveIconName;
    private Text moneyText;
    private RawImage buyZoneIcon;
    private Text healthText;
    private Text armorValueText;
    private Text roundClockText;
    private Text ctScoreText;
    private Text tScoreText;
    private Text roundStateText;
    private Text matchLabelText;
    private Image leftTacticalBaseline;
    private Image rightTacticalBaseline;
    private readonly RectTransform[] killCardRects = new RectTransform[KillFlagCount];
    private readonly CanvasGroup[] killCardGroups = new CanvasGroup[KillFlagCount];
    private readonly Image[] killCardSpotlights = new Image[KillFlagCount];
    private readonly Image[] killCardFills = new Image[KillFlagCount];
    private readonly RawImage[] killCardArts = new RawImage[KillFlagCount];
    private readonly RawImage[] killCardFlashes = new RawImage[KillFlagCount];
    private readonly RawImage[] killCardPips = new RawImage[MaxKillCards];
    private readonly RawImage[] killCardPatterns = new RawImage[KillFlagCount];
    private readonly float[] killCardDrawTimes = new float[KillFlagCount];
    private Image killCardBeam;
    private Image killCardBeamBorder;
    private Image killCardLineGlow;
    private Text extraKillCountText;
    private Material killFlagAdditiveMaterial;
    private Material killFlagFlashMaterial;
    private Material sceneBackdropMaterial;
    private int displayedRoundKills;
    private int trackedKillRound = int.MinValue;
    private bool trackedClientKills;
    private bool currentTeamIsCounterTerrorist;
    private readonly GameObject[,] teamSlotRoots = new GameObject[2, 5];
    private readonly Image[,] teamSlotBackgrounds = new Image[2, 5];
    private readonly Image[,] teamSlotAccents = new Image[2, 5];
    private readonly Text[,] teamSlotNumbers = new Text[2, 5];
    private readonly Cs2Damageable[,] visibleTeamMembers = new Cs2Damageable[2, 5];
    private Image healthBar;
    private RawImage teamEmblemImage;
    private Image teamMedallionBorder;
    private RawImage armorImage;
    private Texture2D armorTexture;
    private Texture2D helmetTexture;
    private Cs2Damageable vitals;
    private Cs2LocalMatch localMatch;
    private readonly Image[] weaponSlotBackgrounds = new Image[3];
    private readonly Image[] weaponSlotEdges = new Image[3];
    private readonly Text[] weaponSlotLabels = new Text[3];
    private readonly RawImage[] weaponSlotIcons = new RawImage[3];
    private readonly string[] weaponSlotIds = new string[3];
    private readonly RawImage[] utilityIcons = new RawImage[4];
    private readonly RawImage[] utilityPips = new RawImage[4];
    private RawImage equipmentIcon;
    private bool weaponSlotsInitialized;
    private Sprite circleSprite;
    private Sprite circleBorderSprite;
    private Sprite bottomGradientSprite;
    private Sprite killCardSpotlightSprite;
    private Sprite killCardBeamSprite;
    private Sprite killCardBeamBorderSprite;
    private Sprite killCardLineGlowSprite;
    private Sprite tacticalBaselineSprite;
    private string mapName;
    private float overviewX;
    private float overviewY;
    private float overviewScale;

    public int DisplayedRoundKills => displayedRoundKills;
    public bool UsesSceneBackdrop
    {
        get
        {
            if (!isActiveAndEnabled || sceneBackdropMaterial == null ||
                canvasObject == null || !canvasObject.activeInHierarchy)
                return false;
            Cs2GameUi gameUi = GetComponent<Cs2GameUi>();
            return gameUi == null || !gameUi.IsGameplayInputBlocked;
        }
    }

    private void Awake()
    {
        viewer = GetComponent<FirstPersonViewer>();
        viewmodel = GetComponent<FirstPersonViewmodel>();
        weaponInventory = GetComponent<Cs2WeaponInventory>();
        localMatch = GetComponent<Cs2LocalMatch>();
        if (localMatch != null) localMatch.LocalEnemyKilled += OnLocalEnemyKilled;
        regularFont = Resources.Load<Font>("Hud/Fonts/Barlow-Regular");
        boldFont = Resources.Load<Font>("Hud/Fonts/Barlow-Semibold");
        if (regularFont == null) regularFont = Resources.GetBuiltinResource<Font>("Arial.ttf");
        if (boldFont == null) boldFont = regularFont;
        showPerformancePanel = PlayerPrefs.GetInt(PerformancePanelKey, 0) != 0;

        circleSprite = MakeCircleSprite(false);
        circleBorderSprite = MakeCircleSprite(true);
        bottomGradientSprite = MakeBottomGradientSprite();
        killCardSpotlightSprite = MakeKillCardSpotlightSprite();
        killCardBeamSprite = MakeKillCardBeamSprite(false);
        killCardBeamBorderSprite = MakeKillCardBeamSprite(true);
        killCardLineGlowSprite = MakeKillCardLineGlowSprite();
        tacticalBaselineSprite = MakeTacticalBaselineSprite();
        Shader sceneBackdropShader = Resources.Load<Shader>(
            "Hud/Shaders/Cs2HudWorldBlur");
        if (sceneBackdropShader != null && sceneBackdropShader.isSupported)
            sceneBackdropMaterial = new Material(sceneBackdropShader)
            {
                hideFlags = HideFlags.HideAndDontSave
            };
        ConfigureMap();
        BuildCanvas();
    }

    private void ConfigureMap()
    {
        mapName = SceneManager.GetActiveScene().name;
        switch (mapName)
        {
            case "de_dust2":
                overviewX = -2476f; overviewY = 3239f; overviewScale = 4.4f;
                break;
            case "de_inferno":
                overviewX = -2087f; overviewY = 3870f; overviewScale = 4.9f;
                break;
            case "de_nuke":
                overviewX = -3453f; overviewY = 2887f; overviewScale = 7f;
                lowerMap = Resources.Load<Texture2D>("Hud/Maps/de_nuke_lower");
                break;
            case "fy_2000":
                // The compact arena fits in a 44 m square overview. Source X
                // follows Unity Z and Source Y follows negative Unity X.
                overviewX = -22f * SourceUnitsPerMetre;
                overviewY = 22f * SourceUnitsPerMetre;
                overviewScale = 44f * SourceUnitsPerMetre / 1024f;
                break;
            default:
                overviewX = overviewY = 0f; overviewScale = 4.4f;
                break;
        }
        upperMap = Resources.Load<Texture2D>("Hud/Maps/" + mapName);
    }

    private void BuildCanvas()
    {
        canvasObject = new GameObject("CS2 HUD", typeof(RectTransform), typeof(Canvas),
            typeof(CanvasScaler), typeof(GraphicRaycaster));
        canvasObject.transform.SetParent(transform, false);
        Canvas canvas = canvasObject.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 100;
        CanvasScaler scaler = canvasObject.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 0.5f;
        canvasObject.GetComponent<GraphicRaycaster>().enabled = false;

        RectTransform root = canvasObject.GetComponent<RectTransform>();
        BuildBottomGradient(root);
        BuildRadar(root);
        BuildTeamCounter(root);
        // Panorama paints the kill flags behind the bottom-center team emblem.
        BuildKillCards(root);
        BuildBottomHud(root);
        BuildWeaponSelection(root);
        BuildCrosshair(root);
        BuildControls(root);
        BuildPerformancePanel(root);
    }

    private void BuildBottomGradient(RectTransform root)
    {
        // Panorama's broad fade anchors the text to bright maps while leaving
        // the aiming area clear; the local backplates sample the scene below it.
        Image gradient = NewImage("HUD bottom gradient", root, bottomGradientSprite,
            Color.white, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
            Vector2.zero, new Vector2(0f, 600f));
        RectTransform rect = gradient.rectTransform;
        rect.anchorMin = new Vector2(0f, 0f);
        rect.anchorMax = new Vector2(1f, 0f);
    }

    private void BuildRadar(RectTransform root)
    {
        Text location = NewText("Map location", root, MapDisplayName(), 18, boldFont, White,
            TextAnchor.MiddleLeft, new Vector2(0f, 1f), new Vector2(0f, 1f),
            new Vector2(31f, -290f), new Vector2(290f, 28f));
        location.horizontalOverflow = HorizontalWrapMode.Overflow;

        RectTransform radar = NewRect("Radar", root, new Vector2(0f, 1f),
            new Vector2(0f, 1f), new Vector2(25f, -28f),
            new Vector2(RadarDiameter, RadarDiameter));
        Image maskImage = radar.gameObject.AddComponent<Image>();
        maskImage.sprite = circleSprite;
        maskImage.color = new Color(0.025f, 0.035f, 0.04f, 0.84f);
        maskImage.raycastTarget = false;
        Mask mask = radar.gameObject.AddComponent<Mask>();
        mask.showMaskGraphic = true;

        radarRotation = NewRect("Rotating map", radar, new Vector2(0.5f, 0.5f),
            new Vector2(0.5f, 0.5f), Vector2.zero,
            new Vector2(RadarDiameter, RadarDiameter));
        radarMapRect = NewRect("Official overview", radarRotation, new Vector2(0.5f, 0.5f),
            new Vector2(0.5f, 0.5f), Vector2.zero,
            new Vector2(RadarDiameter * RadarZoom, RadarDiameter * RadarZoom));
        radarMapImage = radarMapRect.gameObject.AddComponent<RawImage>();
        radarMapImage.texture = upperMap;
        radarMapImage.color = upperMap == null ? new Color(1f, 1f, 1f, 0f) : Color.white;
        radarMapImage.raycastTarget = false;

        if (upperMap == null)
        {
            // A scene remains usable while its optional official overview is absent.
            NewImage("Fallback north-south", radarRotation, null,
                new Color(1f, 1f, 1f, 0.12f), new Vector2(0.5f, 0.5f),
                new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(1f, 220f));
            NewImage("Fallback east-west", radarRotation, null,
                new Color(1f, 1f, 1f, 0.12f), new Vector2(0.5f, 0.5f),
                new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(220f, 1f));
        }

        if (upperMap != null && mapName != "fy_2000")
        {
            Vector2 a, b;
            switch (mapName)
            {
                case "de_dust2": a = new Vector2(0.80f, 0.16f); b = new Vector2(0.21f, 0.12f); break;
                case "de_inferno": a = new Vector2(0.81f, 0.69f); b = new Vector2(0.49f, 0.22f); break;
                case "de_nuke": a = new Vector2(0.58f, 0.48f); b = new Vector2(0.58f, 0.58f); break;
                default: a = b = new Vector2(0.5f, 0.5f); break;
            }
            bombMarkerA = AddBombMarker(radarMapRect, "icon-bomb-zone-a", a);
            bombMarkerB = AddBombMarker(radarMapRect, "icon-bomb-zone-b", b);
        }

        for (int i = 0; i < teammateMarkers.Length; i++)
        {
            RectTransform marker = NewRect("Teammate radar mark " + i, radarMapRect,
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                Vector2.zero, new Vector2(16f, 16f));
            NewImage("Marker outline", marker, circleSprite, Color.black,
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                Vector2.zero, new Vector2(16f, 16f));
            teammateMarkerDots[i] = NewImage("Marker center", marker, circleSprite, CtBlue,
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                Vector2.zero, new Vector2(11f, 11f));
            teammateMarkers[i] = marker;
            marker.gameObject.SetActive(false);
        }

        NewImage("Radar border", root, circleBorderSprite, new Color(1f, 1f, 1f, 0.55f),
            new Vector2(0f, 1f), new Vector2(0f, 1f),
            new Vector2(25f, -28f), new Vector2(RadarDiameter, RadarDiameter));
        NewImage("Player arrow", root, MakePlayerArrowSprite(), White,
            new Vector2(0f, 1f), new Vector2(0.5f, 0.5f),
            new Vector2(150f, -153f), new Vector2(24f, 28f));
    }

    private RectTransform AddBombMarker(RectTransform parent, string name, Vector2 normalizedPosition)
    {
        Texture2D texture = Resources.Load<Texture2D>("Hud/Icons/" + name);
        if (texture == null) return null;
        RectTransform marker = NewRect(name, parent, new Vector2(0.5f, 0.5f),
            new Vector2(0.5f, 0.5f),
            new Vector2((normalizedPosition.x - 0.5f) * RadarDiameter * RadarZoom,
                (0.5f - normalizedPosition.y) * RadarDiameter * RadarZoom),
            new Vector2(13f, 20f));
        RawImage image = marker.gameObject.AddComponent<RawImage>();
        image.texture = texture;
        image.color = new Color(1f, 1f, 1f, 0.95f);
        image.raycastTarget = false;
        return marker;
    }

    private void BuildTeamCounter(RectTransform root)
    {
        const float slotWidth = 44f;
        const float slotGap = 3f;
        for (int i = 0; i < 5; i++)
        {
            BuildTeamSlot(root, true, i,
                -42f - slotWidth * 0.5f - (4 - i) * (slotWidth + slotGap));
            BuildTeamSlot(root, false, i,
                42f + slotWidth * 0.5f + i * (slotWidth + slotGap));
        }

        Image scoreBackground = NewImage("Score and time background", root, null,
            new Color(0.035f, 0.046f, 0.052f, 0.82f), new Vector2(0.5f, 1f),
            new Vector2(0.5f, 0.5f), new Vector2(0f, -43f), new Vector2(84f, 82f));
        ApplySceneBackdrop(scoreBackground, 0.91f);
        roundClockText = NewText("No round timer", root, "--:--", 28, boldFont, White,
            TextAnchor.MiddleCenter, new Vector2(0.5f, 1f), new Vector2(0.5f, 0.5f),
            new Vector2(0f, -21f), new Vector2(82f, 35f));
        ctScoreText = NewText("Counter-Terrorist score", root, "–", 26, boldFont, CtBlue,
            TextAnchor.MiddleCenter, new Vector2(0.5f, 1f), new Vector2(0.5f, 0.5f),
            new Vector2(-21f, -57f), new Vector2(42f, 30f));
        tScoreText = NewText("Terrorist score", root, "–", 26, boldFont, TGold,
            TextAnchor.MiddleCenter, new Vector2(0.5f, 1f), new Vector2(0.5f, 0.5f),
            new Vector2(21f, -57f), new Vector2(42f, 30f));
        roundStateText = NewText("Round state and alive players", root, "FREE ROAM", 13, boldFont, White,
            TextAnchor.MiddleCenter, new Vector2(0.5f, 1f), new Vector2(0.5f, 0.5f),
            new Vector2(0f, -98f), new Vector2(190f, 20f));
    }

    private void BuildTeamSlot(RectTransform root, bool ct, int index, float x)
    {
        int team = ct ? 0 : 1;
        Color accent = ct ? CtBlue : TGold;
        RectTransform slot = NewRect((ct ? "CT" : "T") + " player " + index,
            root, new Vector2(0.5f, 1f), new Vector2(0.5f, 0.5f),
            new Vector2(x, -27f), new Vector2(44f, 46f));
        teamSlotRoots[team, index] = slot.gameObject;
        teamSlotBackgrounds[team, index] = NewImage("Player tile", slot, null,
            new Color(0.055f, 0.068f, 0.075f, 0.76f), new Vector2(0.5f, 0.5f),
            new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(44f, 46f));
        ApplySceneBackdrop(teamSlotBackgrounds[team, index], 0.88f);
        teamSlotAccents[team, index] = NewImage("Team accent", slot, null,
            new Color(accent.r, accent.g, accent.b, 0.9f),
            new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
            Vector2.zero, new Vector2(44f, 3f));
        teamSlotNumbers[team, index] = NewText("Player identifier", slot, "", 16,
            boldFont, White, TextAnchor.MiddleCenter, new Vector2(0.5f, 0.5f),
            new Vector2(0.5f, 0.5f), new Vector2(0f, 1f), new Vector2(42f, 40f));
        slot.gameObject.SetActive(false);
    }

    private void BuildBottomHud(RectTransform root)
    {
        // The CS2 combat HUD keeps the aiming area open: cash at the left edge,
        // vitals and ammo around the center mark, and inventory at the right.
        Color baseline = new Color(TGold.r / 255f, TGold.g / 255f,
            TGold.b / 255f, 0.36f);
        leftTacticalBaseline = NewImage("Left tactical baseline", root, tacticalBaselineSprite, baseline,
            new Vector2(0.5f, 0f), new Vector2(0.5f, 0.5f),
            new Vector2(-151f, 21f), new Vector2(235f, 1f));
        rightTacticalBaseline = NewImage("Right tactical baseline", root, tacticalBaselineSprite, baseline,
            new Vector2(0.5f, 0f), new Vector2(0.5f, 0.5f),
            new Vector2(151f, 21f), new Vector2(235f, 1f));
        rightTacticalBaseline.rectTransform.localScale = new Vector3(-1f, 1f, 1f);
        // Valve's center HUD puts the armor/helmet icon and armor count before
        // the large health number. The health bar sits directly below it.
        Texture2D armor = Resources.Load<Texture2D>("Hud/Icons/armor");
        if (armor != null)
        {
            armorTexture = armor;
            armorImage = NewRawImage("Armor shield", root, armor,
                TeamHudWash(0.25f),
                new Vector2(0.5f, 0f), new Vector2(0.5f, 0.5f),
                new Vector2(-419f, 47f), new Vector2(31f, 31f));
        }
        armorValueText = NewText("Armor value", root, "", 27, boldFont,
            TeamHudWash(HudSecondaryOpacity),
            TextAnchor.MiddleLeft, new Vector2(0.5f, 0f), new Vector2(0f, 0.5f),
            new Vector2(-389f, 47f), new Vector2(50f, 36f));
        healthText = NewText("Viewer health", root, "100", 42, boldFont,
            TeamHudWash(HudPrimaryOpacity),
            TextAnchor.MiddleCenter, new Vector2(0.5f, 0f), new Vector2(0.5f, 0.5f),
            new Vector2(-306f, 47f), new Vector2(85f, 53f));
        NewImage("Health bar edge", root, null, new Color(0f, 0f, 0f, 0.76f),
            new Vector2(0.5f, 0f), new Vector2(0.5f, 0.5f),
            new Vector2(-306f, 21f), new Vector2(67f, 6f));
        healthBar = NewImage("Health bar", root, null, TeamHudWash(0.84f),
            new Vector2(0.5f, 0f), new Vector2(0.5f, 0.5f),
            new Vector2(-306f, 21f), new Vector2(65f, 4f));
        Image medallion = NewImage("Team medallion", root, circleSprite,
            new Color(0.03f, 0.04f, 0.04f, 0.88f), new Vector2(0.5f, 0f),
            new Vector2(0.5f, 0.5f), new Vector2(0f, 49f), new Vector2(64f, 64f));
        ApplySceneBackdrop(medallion, 0.94f);
        teamMedallionBorder = NewImage("Team medallion border", root,
            circleBorderSprite, White,
            new Vector2(0.5f, 0f), new Vector2(0.5f, 0.5f),
            new Vector2(0f, 49f), new Vector2(64f, 64f));
        Texture2D tLogo = Resources.Load<Texture2D>("Hud/Icons/t_logo");
        if (tLogo != null)
            teamEmblemImage = NewRawImage("Team emblem", root, tLogo, Color.white,
                new Vector2(0.5f, 0f), new Vector2(0.5f, 0.5f),
                new Vector2(0f, 49f), new Vector2(42f, 42f));

        activeWeaponText = NewText("Equipped weapon", root, "", 16, boldFont, White,
            TextAnchor.MiddleCenter, new Vector2(0.5f, 0f), new Vector2(0.5f, 0.5f),
            new Vector2(322f, 80f), new Vector2(220f, 24f));
        ammoText = NewText("Weapon ammunition", root, "", 42, boldFont,
            TeamHudWash(HudPrimaryOpacity),
            TextAnchor.MiddleRight, new Vector2(0.5f, 0f), new Vector2(0.5f, 0.5f),
            new Vector2(282f, 43f), new Vector2(78f, 55f));
        ammoClipBarBackground = NewImage("Ammo clip bar background", root, null,
            new Color(0f, 0f, 0f, 0.72f),
            new Vector2(0.5f, 0f), new Vector2(0.5f, 0.5f),
            new Vector2(282f, 19f), new Vector2(72f, 6f));
        ammoClipBar = NewImage("Ammo clip bar", root, null, TeamHudWash(0.84f),
            new Vector2(0.5f, 0f), new Vector2(0f, 0.5f),
            new Vector2(247f, 19f), new Vector2(70f, 4f));
        ammoReserveText = NewText("Reserve ammunition", root, "", 32, boldFont,
            TeamHudWash(HudSecondaryOpacity),
            TextAnchor.MiddleLeft, new Vector2(0.5f, 0f), new Vector2(0f, 0.5f),
            new Vector2(340f, 41f), new Vector2(65f, 43f));
        Texture2D magazineIcon = Resources.Load<Texture2D>("Hud/Icons/ammo_reserve_magazine");
        if (magazineIcon != null)
            ammoReserveIcon = NewRawImage("Reserve magazine icon", root,
                magazineIcon, TeamHudWash(HudSecondaryOpacity),
                new Vector2(0.5f, 0f),
                new Vector2(0.5f, 0.5f), new Vector2(414f, 41f),
                new Vector2(26f, 26f));

        moneyText = NewText("Buy balance", root, "$ —", 35, boldFont,
            TeamHudWash(HudPrimaryOpacity),
            TextAnchor.MiddleLeft, new Vector2(0f, 0f), new Vector2(0f, 0f),
            new Vector2(50f, 24f), new Vector2(190f, 44f));
        Texture2D buyzone = Resources.Load<Texture2D>("Hud/Icons/buyzone");
        if (buyzone != null)
        {
            buyZoneIcon = NewRawImage("Official buy zone icon", root,
                buyzone, new Color(0.56f, 0.94f, 0.44f, 0.82f),
                new Vector2(0f, 0f), new Vector2(0.5f, 0.5f),
                new Vector2(196f, 45f), new Vector2(27f, 27f));
            buyZoneIcon.gameObject.SetActive(false);
        }
        matchLabelText = NewText("No match label", root, "NO MATCH", 12, regularFont, Muted,
            TextAnchor.MiddleLeft, new Vector2(0f, 0f), new Vector2(0f, 0f),
            new Vector2(52f, 4f), new Vector2(160f, 18f));
    }

    private void BuildKillCards(RectTransform root)
    {
        // CS2's Panorama kill flags are monochrome vectors washed by the active
        // HUD color. The extracted textures keep their common 48x126 canvas so
        // the numbered art, mask, and kill-type pip line up exactly. A brief
        // light pillar accompanies every new card, including the first kills.
        killCardLineGlow = NewImage("Kill card baseline glow", root,
            killCardLineGlowSprite, new Color(1f, 1f, 1f, 0f),
            new Vector2(0.5f, 0f), new Vector2(0.5f, 0.5f),
            new Vector2(0f, 21f), new Vector2(520f, 10f));
        killCardBeam = NewImage("Kill card light beam", root,
            killCardBeamSprite, new Color(1f, 1f, 1f, 0f),
            new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
            new Vector2(0f, 84f), new Vector2(110f, 450f));
        killCardBeamBorder = NewImage("Kill card light beam border", root,
            killCardBeamBorderSprite, new Color(1f, 1f, 1f, 0f),
            new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
            new Vector2(0f, 84f), new Vector2(110f, 450f));
        RectTransform deck = NewRect("Round kill cards", root,
            new Vector2(0.5f, 0f), new Vector2(0.5f, 0.5f),
            new Vector2(0f, 44f), new Vector2(340f, 152f));
        Shader additiveShader = Resources.Load<Shader>(
            "Hud/Shaders/Cs2HudKillFlagAdditive");
        if (additiveShader != null)
        {
            killFlagAdditiveMaterial = new Material(additiveShader);
            killFlagFlashMaterial = new Material(additiveShader);
            killFlagFlashMaterial.SetFloat("_Intensity", 3f);
            killCardLineGlow.material = killFlagFlashMaterial;
            killCardBeamBorder.material = killFlagAdditiveMaterial;
        }
        Sprite mask = Resources.Load<Sprite>("Hud/KillFlags/kill_mask");
        Texture2D dots = LoadKillFlagTexture("bluedots_large");
        Texture2D defaultPip = LoadKillFlagTexture("kill_pip_default");
        for (int i = 0; i < KillFlagCount; i++)
            BuildKillFlag(deck, i, mask, dots, defaultPip);
    }

    private void BuildKillFlag(RectTransform deck, int index, Sprite mask,
        Texture2D dots, Texture2D defaultPip)
    {
        bool extra = index == ExtraKillCardIndex;
        RectTransform flag = NewRect(extra ? "Enemy kill extra card"
            : "Enemy kill card " + (index + 1), deck,
            new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
            Vector2.zero, new Vector2(58f, 152f));
        killCardRects[index] = flag;
        CanvasGroup group = flag.gameObject.AddComponent<CanvasGroup>();
        group.interactable = false;
        group.blocksRaycasts = false;
        killCardGroups[index] = group;

        if (mask != null)
        {
            Image backdrop = NewImage("Official flag mask and backdrop", flag,
                mask, new Color(0.018f, 0.025f, 0.03f, 0.82f),
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                Vector2.zero, new Vector2(58f, 152f));
            ApplySceneBackdrop(backdrop, 0.93f);
            Mask clip = backdrop.gameObject.AddComponent<Mask>();
            clip.showMaskGraphic = true;
            if (dots != null)
                killCardPatterns[index] = NewRawImage(
                    "HUD washed dot pattern", backdrop.transform, dots,
                    new Color(1f, 1f, 1f, 0.2f),
                    new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                    Vector2.zero, new Vector2(58f, 152f));
            killCardFills[index] = NewImage("Flag confirmation fill", flag,
                mask, new Color(1f, 1f, 1f, 0f),
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                Vector2.zero, new Vector2(58f, 152f));
        }

        Texture2D art = LoadKillFlagTexture(extra ? "kill_extra"
            : "kill_" + (index + 1));
        killCardArts[index] = NewRawImage("Official kill flag art", flag, art,
            KillFlagTint(), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
            Vector2.zero, new Vector2(58f, 152f));
        killCardArts[index].material = killFlagAdditiveMaterial;
        if (!extra)
        {
            killCardPips[index] = NewRawImage("Official default kill pip", flag,
                defaultPip, KillFlagTint(),
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                Vector2.zero, new Vector2(58f, 152f));
            killCardPips[index].material = killFlagAdditiveMaterial;
        }
        else
        {
            extraKillCountText = NewText("Extra kill count", flag, "6", 18,
                boldFont, White, TextAnchor.MiddleCenter,
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new Vector2(0f, 44f), new Vector2(28f, 23f));
        }
        killCardFlashes[index] = NewRawImage("Flag white flash", flag, art,
            new Color(1f, 1f, 1f, 0f),
            new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
            Vector2.zero, new Vector2(58f, 152f));
        killCardFlashes[index].material = killFlagFlashMaterial;
        killCardSpotlights[index] = NewImage("Flag spotlight", flag,
            killCardSpotlightSprite, new Color(1f, 1f, 1f, 0f),
            new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
            new Vector2(0f, 48f), new Vector2(36f, 100f));
        flag.gameObject.SetActive(false);
    }

    private static Texture2D LoadKillFlagTexture(string stem)
    {
        Sprite sprite = Resources.Load<Sprite>("Hud/KillFlags/" + stem);
        return sprite != null ? sprite.texture
            : Resources.Load<Texture2D>("Hud/KillFlags/" + stem);
    }

    private Color KillFlagTint()
    {
        return TeamHudColor;
    }

    private Color TeamHudColor => currentTeamIsCounterTerrorist
        ? (Color)CtBlue : (Color)TGold;

    private Color TeamHudWash(float opacity)
    {
        Color color = TeamHudColor;
        color.a = opacity;
        return color;
    }

    public void SetTeam(bool isCounterTerrorist)
    {
        currentTeamIsCounterTerrorist = isCounterTerrorist;
        Texture2D logo = Resources.Load<Texture2D>(
            "Hud/Icons/" + (isCounterTerrorist ? "ct_logo" : "t_logo"));
        if (logo != null && teamEmblemImage != null) teamEmblemImage.texture = logo;
        if (teamMedallionBorder != null)
            teamMedallionBorder.color = White;
        if (healthText != null && (vitals == null || vitals.Health > 50))
        {
            healthText.color = TeamHudWash(HudPrimaryOpacity);
            if (healthBar != null) healthBar.color = TeamHudWash(0.84f);
        }
        if (ammoText != null && (viewmodel == null || viewmodel.MagazineAmmo > 5))
            ammoText.color = TeamHudWash(HudPrimaryOpacity);
        if (ammoClipBar != null && (viewmodel == null || viewmodel.MagazineAmmo > 5))
            ammoClipBar.color = TeamHudWash(0.84f);
        Color accent = TeamHudColor;
        accent.a = 0.36f;
        if (leftTacticalBaseline != null) leftTacticalBaseline.color = accent;
        if (rightTacticalBaseline != null) rightTacticalBaseline.color = accent;
        if (armorValueText != null) armorValueText.color = TeamHudWash(HudSecondaryOpacity);
        if (moneyText != null) moneyText.color = TeamHudWash(HudPrimaryOpacity);
        if (ammoReserveText != null) ammoReserveText.color = TeamHudWash(HudSecondaryOpacity);
        if (ammoReserveIcon != null) ammoReserveIcon.color = TeamHudWash(HudSecondaryOpacity);
        if (armorImage != null)
        {
            Color armorTint = TeamHudColor;
            armorTint.a = armorValueText != null && !string.IsNullOrEmpty(armorValueText.text)
                ? HudSecondaryOpacity : 0.25f;
            armorImage.color = armorTint;
        }
        if (killCardBeam != null) AnimateKillCards();
    }

    private void BuildWeaponSelection(RectTransform root)
    {
        RectTransform panel = NewRect("Weapon loadout", root,
            new Vector2(1f, 0f), new Vector2(1f, 0f),
            new Vector2(-26f, 20f), new Vector2(210f, 154f));
        weaponLoadoutPanel = panel.gameObject;
        BuildWeaponSlot(panel, 0, "1", 122f,
            Resources.Load<Texture2D>("Hud/Icons/ak47"));
        BuildWeaponSlot(panel, 1, "2", 92f,
            Resources.Load<Texture2D>("Hud/Icons/glock"));
        BuildWeaponSlot(panel, 2, "3", 62f,
            Resources.Load<Texture2D>("Hud/Icons/knife"));
        Texture2D pip = Resources.Load<Texture2D>("Hud/Icons/weapon_pip");
        for (int i = 0; i < utilityIcons.Length; i++)
        {
            float x = -24f - i * 42f;
            if (pip != null)
                utilityPips[i] = NewRawImage("Official grenade pip " + (i + 1),
                    panel, pip, TeamHudWash(0.18f),
                    new Vector2(1f, 0f), new Vector2(0.5f, 0.5f),
                    new Vector2(x, 27f), new Vector2(38f, 38f));
            utilityIcons[i] = NewRawImage("Grenade " + (i + 1), panel,
                null, TeamHudWash(0.7f),
                new Vector2(1f, 0f), new Vector2(0.5f, 0.5f),
                new Vector2(x, 27f), new Vector2(35f, 29f));
            utilityIcons[i].gameObject.SetActive(false);
        }
        equipmentIcon = NewRawImage("Equipment utility", panel, null,
            TeamHudWash(0.7f), new Vector2(1f, 0f),
            new Vector2(0.5f, 0.5f), new Vector2(-191f, 27f),
            new Vector2(30f, 28f));
        equipmentIcon.gameObject.SetActive(false);
    }

    private void BuildWeaponSlot(RectTransform parent, int index, string label, float bottom,
        Texture2D silhouette)
    {
        RectTransform row = NewRect(label + " weapon", parent,
            new Vector2(1f, 0f), new Vector2(1f, 0f),
            new Vector2(0f, bottom), new Vector2(185f, 28f));
        weaponSlotBackgrounds[index] = NewImage("Slot background", row, null,
            new Color(0.025f, 0.035f, 0.04f, 0.22f),
            new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
            Vector2.zero, new Vector2(185f, 28f));
        ApplySceneBackdrop(weaponSlotBackgrounds[index], 0.55f);
        weaponSlotEdges[index] = NewImage("Slot edge", row, null,
            new Color(1f, 1f, 1f, 0.2f),
            new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
            new Vector2(0f, 0f), new Vector2(2f, 28f));
        weaponSlotLabels[index] = NewText("Slot label", row, label, 14, boldFont, Muted,
            TextAnchor.MiddleLeft, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
            new Vector2(11f, 0f), new Vector2(32f, 26f));
        float iconWidth = silhouette != null
            ? Mathf.Min(112f, 24f * silhouette.width / silhouette.height) : 112f;
        weaponSlotIcons[index] = NewRawImage("Weapon silhouette", row, silhouette,
            new Color(1f, 1f, 1f, 0.78f),
            new Vector2(1f, 0.5f), new Vector2(1f, 0.5f),
            new Vector2(-11f, 0f), new Vector2(iconWidth, 24f));
        weaponSlotIcons[index].gameObject.SetActive(silhouette != null);
    }

    private void BuildCrosshair(RectTransform root)
    {
        RectTransform viewport = NewRect("Crosshair viewport", root,
            new Vector2(0f, 0f), new Vector2(0.5f, 0.5f),
            Vector2.zero, Vector2.zero);
        viewport.anchorMax = Vector2.one;
        viewport.offsetMin = viewport.offsetMax = Vector2.zero;
        // Keep extreme expansion inside this camera's portion of the screen.
        viewport.gameObject.AddComponent<RectMask2D>();
        CrosshairRenderer crosshairRenderer =
            viewport.gameObject.AddComponent<CrosshairRenderer>();
        crosshairRenderer.Initialize(viewport);
        CrosshairPresenter presenter = GetComponent<CrosshairPresenter>();
        if (presenter == null) presenter = gameObject.AddComponent<CrosshairPresenter>();
        presenter.Initialize(crosshairRenderer, viewport,
            canvasObject.GetComponent<Canvas>());
    }

    private void BuildControls(RectTransform root)
    {
        RectTransform panel = NewRect("Viewer controls", root, new Vector2(1f, 0f),
            new Vector2(1f, 0f), new Vector2(-25f, 260f), new Vector2(482f, 292f));
        controlsPanel = panel.gameObject;
        Image bg = panel.gameObject.AddComponent<Image>();
        bg.color = new Color(0.025f, 0.035f, 0.04f, 0.91f);
        bg.raycastTarget = false;
        NewImage("Gold rule", panel, null, TGold, new Vector2(0.5f, 1f),
            new Vector2(0.5f, 1f), Vector2.zero, new Vector2(482f, 3f));
        NewText("Controls heading", panel, "CONTROLS", 19, boldFont, White,
            TextAnchor.MiddleLeft, new Vector2(0f, 1f), new Vector2(0f, 1f),
            new Vector2(16f, -12f), new Vector2(280f, 28f));
        NewText("Controls shortcut", panel, "F1  CLOSE", 12, regularFont, Muted,
            TextAnchor.MiddleRight, new Vector2(1f, 1f), new Vector2(1f, 1f),
            new Vector2(-16f, -17f), new Vector2(120f, 18f));
        NewImage("Heading divider", panel, null, new Color(1f, 1f, 1f, 0.13f),
            new Vector2(0f, 1f), new Vector2(0f, 1f),
            new Vector2(16f, -44f), new Vector2(450f, 1f));
        NewText("Movement group", panel, "MOVEMENT & COMBAT", 12, boldFont, TGold,
            TextAnchor.MiddleLeft, new Vector2(0f, 1f), new Vector2(0f, 1f),
            new Vector2(16f, -49f), new Vector2(216f, 18f));
        NewText("Navigation group", panel, "WEAPONS & VIEWER", 12, boldFont, TGold,
            TextAnchor.MiddleLeft, new Vector2(0f, 1f), new Vector2(0f, 1f),
            new Vector2(250f, -49f), new Vector2(216f, 18f));

        string[] movementKeys = { "WASD", "MOUSE", "SHIFT", "CTRL", "SPACE", "LMB", "RMB", "R", "F" };
        string[] movementActions = { "Move", "Look", "Walk", "Duck / fly down", "Jump / fly up", "Fire / throw", "Aim / scope", "Reload", "Inspect" };
        string[] viewerKeys = { "1–5", "6–0", "WHEEL", "Q", "B", "M", "TAB", "H", "I" };
        string[] viewerActions = { "Weapon slots", "Grenades", "Cycle gear", "Previous gear", "Buy menu", "Choose team", "Scoreboard", "Switch hands", "Loadout" };
        for (int i = 0; i < movementKeys.Length; i++)
        {
            float rowTop = 69f + 21f * i;
            BuildControlRow(panel, movementKeys[i], movementActions[i], 16f, rowTop, i);
            BuildControlRow(panel, viewerKeys[i], viewerActions[i], 250f, rowTop, i);
        }
        NewImage("Controls footer divider", panel, null, new Color(1f, 1f, 1f, 0.13f),
            new Vector2(0f, 0f), new Vector2(0f, 0f),
            new Vector2(16f, 29f), new Vector2(450f, 1f));
        NewText("Viewer shortcuts", panel, "F2  FLY     F8  PERF     ESC  MENU", 12,
            regularFont, Muted, TextAnchor.MiddleLeft,
            new Vector2(0f, 0f), new Vector2(0f, 0f),
            new Vector2(16f, 7f), new Vector2(300f, 18f));
        controlsModeText = NewText("Flight state", panel, "", 12, boldFont, TGold,
            TextAnchor.MiddleRight, new Vector2(1f, 0f), new Vector2(1f, 0f),
            new Vector2(-16f, 7f), new Vector2(110f, 18f));
    }

    private void BuildControlRow(RectTransform panel, string key, string action,
        float x, float top, int index)
    {
        if (index % 2 == 0)
            NewImage(key + " row", panel, null, new Color(1f, 1f, 1f, 0.045f),
                new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(x, -top), new Vector2(216f, 20f));
        NewText(key + " key", panel, key, 13, boldFont, White,
            TextAnchor.MiddleLeft, new Vector2(0f, 1f), new Vector2(0f, 1f),
            new Vector2(x + 9f, -top), new Vector2(72f, 20f));
        Text actionText = NewText(key + " action", panel, action, 13, regularFont, Muted,
            TextAnchor.MiddleLeft, new Vector2(0f, 1f), new Vector2(0f, 1f),
            new Vector2(x + 80f, -top), new Vector2(131f, 20f));
        actionText.resizeTextForBestFit = true;
        actionText.resizeTextMinSize = 11;
        actionText.resizeTextMaxSize = 13;
    }

    private void BuildPerformancePanel(RectTransform root)
    {
        RectTransform panel = NewRect("Performance information", root,
            new Vector2(1f, 1f), new Vector2(1f, 1f),
            new Vector2(-25f, -24f), new Vector2(310f, 244f));
        performancePanel = panel.gameObject;
        Image background = panel.gameObject.AddComponent<Image>();
        background.color = new Color(0.025f, 0.035f, 0.04f, 0.91f);
        background.raycastTarget = false;
        NewImage("Gold rule", panel, null, TGold,
            new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
            Vector2.zero, new Vector2(310f, 3f));
        NewText("Performance heading", panel, "PERFORMANCE", 19, boldFont, White,
            TextAnchor.MiddleLeft, new Vector2(0f, 1f), new Vector2(0f, 1f),
            new Vector2(16f, -14f), new Vector2(200f, 24f));
        NewText("Performance shortcut", panel, "F8  HIDE", 12, regularFont, Muted,
            TextAnchor.MiddleRight, new Vector2(1f, 1f), new Vector2(1f, 1f),
            new Vector2(-16f, -16f), new Vector2(90f, 20f));

        performanceFpsText = BuildPerformanceRow(panel, "FPS", 48f);
        performanceFrameTimeText = BuildPerformanceRow(panel, "Frame time", 74f);
        performanceMainThreadText = BuildPerformanceRow(panel, "Main thread", 100f);
        performanceBatchesText = BuildPerformanceRow(panel, "Batches", 126f);
        performanceSetPassesText = BuildPerformanceRow(panel, "SetPass calls", 152f);
        performanceTrianglesText = BuildPerformanceRow(panel, "Triangles", 178f);
        performanceMemoryText = BuildPerformanceRow(panel, "Unity memory", 204f);
        performancePanel.SetActive(showPerformancePanel);
    }

    private Text BuildPerformanceRow(RectTransform panel, string label, float top)
    {
        if (((int)(top - 48f) / 26) % 2 == 0)
            NewImage(label + " row", panel, null, new Color(1f, 1f, 1f, 0.045f),
                new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(12f, -top), new Vector2(286f, 23f));
        NewText(label + " label", panel, label, 15, regularFont, Muted,
            TextAnchor.MiddleLeft, new Vector2(0f, 1f), new Vector2(0f, 1f),
            new Vector2(16f, -top), new Vector2(150f, 22f));
        return NewText(label + " value", panel, "—", 16, boldFont, White,
            TextAnchor.MiddleRight, new Vector2(1f, 1f), new Vector2(1f, 1f),
            new Vector2(-16f, -top), new Vector2(140f, 22f));
    }

    private void LateUpdate()
    {
        if (canvasObject == null) return;
        if (viewer != null && viewer.IsCursorLocked && !viewer.IsUiInputBlocked &&
            !viewer.IsCombatLocked && Input.GetKeyDown(KeyCode.I))
            showWeaponLoadout = !showWeaponLoadout;
        if (weaponLoadoutPanel != null &&
            weaponLoadoutPanel.activeSelf != showWeaponLoadout)
            weaponLoadoutPanel.SetActive(showWeaponLoadout);
        if (viewer != null && viewer.IsCursorLocked && !viewer.IsUiInputBlocked &&
            !viewer.IsCombatLocked && Input.GetKeyDown(KeyCode.F8))
        {
            showPerformancePanel = !showPerformancePanel;
            PlayerPrefs.SetInt(PerformancePanelKey, showPerformancePanel ? 1 : 0);
            performancePanel.SetActive(showPerformancePanel);
        }
        UpdateRadar();
        UpdateWeaponHud();
        UpdateBuyBalance();
        UpdateCombatHud();
        UpdateKillCards();
        bool showControls = viewer != null && viewer.IsControlsVisible;
        if (controlsPanel.activeSelf != showControls) controlsPanel.SetActive(showControls);
        if (showControls)
            controlsModeText.text = viewer.IsNoClip ? "NOCLIP  ON" : "NOCLIP  OFF";
        UpdatePerformancePanel();
    }

    private void UpdatePerformancePanel()
    {
        if (performancePanel == null || !performancePanel.activeSelf ||
            !canvasObject.activeSelf)
        {
            StopPerformanceRecorders();
            return;
        }

        if (!performanceRecordersStarted)
        {
            mainThreadRecorder = ProfilerRecorder.StartNew(
                ProfilerCategory.Internal, "Main Thread", 1);
            batchesRecorder = ProfilerRecorder.StartNew(
                ProfilerCategory.Render, "Batches Count", 1);
            setPassesRecorder = ProfilerRecorder.StartNew(
                ProfilerCategory.Render, "SetPass Calls Count", 1);
            trianglesRecorder = ProfilerRecorder.StartNew(
                ProfilerCategory.Render, "Triangles Count", 1);
            performanceRecordersStarted = true;
            performanceSampleStartedAt = Time.realtimeSinceStartupAsDouble;
            performanceSampleFrames = 0;
            performanceFpsText.text = "—";
            performanceFrameTimeText.text = "—";
            performanceMainThreadText.text = "—";
            performanceBatchesText.text = "—";
            performanceSetPassesText.text = "—";
            performanceTrianglesText.text = "—";
            performanceMemoryText.text = "—";
            return;
        }

        double now = Time.realtimeSinceStartupAsDouble;
        double elapsed = now - performanceSampleStartedAt;
        if (elapsed > 2d)
        {
            // Ignore the long gap after focus loss or an editor pause.
            performanceSampleStartedAt = now;
            performanceSampleFrames = 0;
            return;
        }

        performanceSampleFrames++;
        if (elapsed < PerformanceSampleSeconds) return;

        performanceFpsText.text = (performanceSampleFrames / elapsed).ToString("F0");
        performanceFrameTimeText.text =
            (elapsed * 1000d / performanceSampleFrames).ToString("F1") + " ms";
        performanceMainThreadText.text = mainThreadRecorder.Valid
            ? (mainThreadRecorder.LastValue * 1e-6d).ToString("F1") + " ms" : "N/A";
        performanceBatchesText.text = batchesRecorder.Valid
            ? batchesRecorder.LastValue.ToString("N0") : "N/A";
        performanceSetPassesText.text = setPassesRecorder.Valid
            ? setPassesRecorder.LastValue.ToString("N0") : "N/A";
        performanceTrianglesText.text = trianglesRecorder.Valid
            ? trianglesRecorder.LastValue.ToString("N0") : "N/A";
        performanceMemoryText.text =
            (Profiler.GetTotalAllocatedMemoryLong() / (1024d * 1024d)).ToString("F0") + " MB";
        performanceSampleStartedAt = now;
        performanceSampleFrames = 0;
    }

    private void StopPerformanceRecorders()
    {
        if (!performanceRecordersStarted) return;
        mainThreadRecorder.Dispose();
        batchesRecorder.Dispose();
        setPassesRecorder.Dispose();
        trianglesRecorder.Dispose();
        performanceRecordersStarted = false;
        performanceSampleFrames = 0;
    }

    private void UpdateWeaponHud()
    {
        // The player controller may install the viewmodel after the HUD canvas is built.
        if (viewmodel == null) viewmodel = GetComponent<FirstPersonViewmodel>();
        if (weaponInventory == null) weaponInventory = GetComponent<Cs2WeaponInventory>();
        RefreshWeaponSlotDisplay();
        RefreshUtilityDisplay();

        string weaponName = viewmodel != null ? viewmodel.ActiveWeaponName : "";
        bool hasWeapon = !string.IsNullOrEmpty(weaponName);
        string displayName = hasWeapon ? weaponName.ToUpperInvariant() : "NO WEAPON";
        if (activeWeaponText.text != displayName) activeWeaponText.text = displayName;

        bool usesAmmo = hasWeapon && viewmodel.UsesAmmo;
        if (ammoText.gameObject.activeSelf != usesAmmo) ammoText.gameObject.SetActive(usesAmmo);
        if (ammoReserveText.gameObject.activeSelf != usesAmmo)
            ammoReserveText.gameObject.SetActive(usesAmmo);
        if (ammoClipBarBackground.gameObject.activeSelf != usesAmmo)
            ammoClipBarBackground.gameObject.SetActive(usesAmmo);
        if (ammoClipBar.gameObject.activeSelf != usesAmmo)
            ammoClipBar.gameObject.SetActive(usesAmmo);
        if (ammoReserveIcon != null && ammoReserveIcon.gameObject.activeSelf != usesAmmo)
            ammoReserveIcon.gameObject.SetActive(usesAmmo);
        activeWeaponText.fontSize = usesAmmo ? 16 : 24;
        activeWeaponText.rectTransform.anchoredPosition = usesAmmo
            ? new Vector2(322f, 80f) : new Vector2(322f, 52f);
        if (usesAmmo)
        {
            string magazine = Mathf.Max(0, viewmodel.MagazineAmmo).ToString();
            string reserve = Mathf.Max(0, viewmodel.ReserveAmmo).ToString();
            if (ammoText.text != magazine) ammoText.text = magazine;
            if (ammoReserveText.text != reserve) ammoReserveText.text = reserve;
            Color magazineColor = viewmodel.MagazineAmmo <= 5
                ? new Color(0.93f, 0.32f, 0.26f, 0.9f)
                : TeamHudWash(HudPrimaryOpacity);
            if (ammoText.color != magazineColor) ammoText.color = magazineColor;
            Color clipColor = magazineColor;
            if (viewmodel.MagazineAmmo > 5) clipColor.a = 0.84f;
            if (ammoClipBar.color != clipColor) ammoClipBar.color = clipColor;
            float clipWidth = 70f * Mathf.Clamp01(
                (float)viewmodel.MagazineAmmo / Mathf.Max(1, viewmodel.MagazineCapacity));
            if (!Mathf.Approximately(ammoClipBar.rectTransform.sizeDelta.x, clipWidth))
                ammoClipBar.rectTransform.sizeDelta = new Vector2(clipWidth, 4f);
            ammoClipBar.enabled = clipWidth > 0.5f;
            if (ammoReserveIcon != null)
            {
                string reserveIconName = viewmodel.ActiveWeaponId == "weapon_ak47"
                    ? "ammo_reserve_banana_mag"
                    : viewmodel.ActiveWeaponId.Contains("nova") ||
                      viewmodel.ActiveWeaponId.Contains("xm1014") ||
                      viewmodel.ActiveWeaponId.Contains("mag7") ||
                      viewmodel.ActiveWeaponId.Contains("sawedoff")
                        ? "ammo_reserve_shotgun_shell" : "ammo_reserve_magazine";
                if (activeReserveIconName != reserveIconName)
                {
                    Texture2D icon = Resources.Load<Texture2D>(
                        "Hud/Icons/" + reserveIconName);
                    if (icon != null)
                    {
                        ammoReserveIcon.texture = icon;
                        activeReserveIconName = reserveIconName;
                    }
                }
            }
        }

        for (int i = 0; i < weaponSlotBackgrounds.Length; i++)
        {
            bool selected = viewmodel != null && viewmodel.ActiveSlot == WeaponSlots[i];
            weaponSlotBackgrounds[i].color = sceneBackdropMaterial != null
                ? selected
                    ? new Color(TeamHudColor.r * 0.3f,
                        TeamHudColor.g * 0.3f, TeamHudColor.b * 0.3f, 0.88f)
                    : new Color(0.025f, 0.035f, 0.04f, 0.28f)
                : selected
                    ? new Color(TeamHudColor.r * 0.3f,
                        TeamHudColor.g * 0.3f, TeamHudColor.b * 0.3f, 0.16f)
                    : new Color(0f, 0f, 0f, 0f);
            weaponSlotEdges[i].color = selected ? TeamHudWash(0.65f)
                : new Color(1f, 1f, 1f, 0f);
            weaponSlotLabels[i].color = selected ? TeamHudWash(HudPrimaryOpacity)
                : string.IsNullOrEmpty(weaponSlotIds[i])
                    ? new Color(0.48f, 0.51f, 0.52f, 0.68f) : (Color)Muted;
            if (weaponSlotIcons[i] != null)
                weaponSlotIcons[i].color = TeamHudWash(selected ? 0.9f : 0.65f);
        }
    }

    private void RefreshWeaponSlotDisplay()
    {
        for (int i = 0; i < WeaponSlots.Length; i++)
        {
            string id = weaponInventory != null ? weaponInventory.GetWeaponId(WeaponSlots[i]) : null;
            if (weaponSlotsInitialized && weaponSlotIds[i] == id) continue;
            weaponSlotIds[i] = id;

            Texture2D silhouette = null;
            if (!string.IsNullOrEmpty(id) && Cs2WeaponCatalog.TryGet(id, out var info))
            {
                silhouette = Resources.Load<Texture2D>("Hud/Icons/" + info.IconKey);
            }
            weaponSlotLabels[i].text = (i + 1).ToString();
            RawImage icon = weaponSlotIcons[i];
            icon.texture = silhouette;
            icon.gameObject.SetActive(silhouette != null);
            if (silhouette != null && silhouette.height > 0)
                icon.rectTransform.sizeDelta = new Vector2(
                    Mathf.Min(112f, 24f * silhouette.width / silhouette.height), 24f);
        }
        weaponSlotsInitialized = true;
    }

    private void RefreshUtilityDisplay()
    {
        int count = 0;
        if (weaponInventory != null)
        {
            foreach (string id in weaponInventory.Grenades)
            {
                if (count >= utilityIcons.Length) break;
                ShowUtilityIcon(utilityIcons[count++], id);
                if (id == "weapon_flashbang" && weaponInventory.FlashbangCount > 1 &&
                    count < utilityIcons.Length)
                    ShowUtilityIcon(utilityIcons[count++], id);
            }
        }
        for (int i = count; i < utilityIcons.Length; i++)
            utilityIcons[i].gameObject.SetActive(false);

        string equipment = weaponInventory != null
            ? weaponInventory.GetWeaponId(FirstPersonViewmodel.WeaponSlot.Equipment)
            : null;
        if (string.IsNullOrEmpty(equipment) && weaponInventory != null &&
            weaponInventory.HasDefuseKit)
            equipment = "item_defuser";
        ShowUtilityIcon(equipmentIcon, equipment);
    }

    private void ShowUtilityIcon(RawImage image, string id)
    {
        if (image == null) return;
        Texture2D texture = null;
        if (!string.IsNullOrEmpty(id))
        {
            if (Cs2WeaponCatalog.TryGet(id, out var info))
                texture = Resources.Load<Texture2D>("Hud/Icons/" + info.IconKey);
            else if (id == "item_defuser")
                texture = Resources.Load<Texture2D>("Hud/Icons/defuser");
        }
        image.gameObject.SetActive(texture != null);
        if (texture == null) return;
        image.texture = texture;
        image.color = TeamHudWash(viewmodel != null &&
            viewmodel.ActiveWeaponId == id ? 0.95f : 0.68f);
        image.rectTransform.sizeDelta = new Vector2(
            Mathf.Min(35f, 29f * texture.width / texture.height), 29f);
    }

    private void UpdateBuyBalance()
    {
        if (weaponInventory == null) return;
        string balance = "$" + weaponInventory.Money.ToString("N0");
        if (moneyText != null && moneyText.text != balance) moneyText.text = balance;
        if (buyZoneIcon != null)
        {
            bool inZone = weaponInventory.BuyTimeRemaining > 0f &&
                (localMatch == null || !localMatch.IsRunning ||
                 Cs2BotSpawns.IsInBuyZone(SceneManager.GetActiveScene().name,
                     currentTeamIsCounterTerrorist
                         ? Cs2MatchTeam.CounterTerrorists : Cs2MatchTeam.Terrorists,
                     transform.position));
            if (buyZoneIcon.gameObject.activeSelf != inZone)
                buyZoneIcon.gameObject.SetActive(inZone);
            if (inZone && moneyText != null)
                buyZoneIcon.rectTransform.anchoredPosition = new Vector2(
                    59f + Mathf.Min(175f, moneyText.preferredWidth), 45f);
        }
        if (vitals == null && armorImage != null)
            armorImage.color = TeamHudWash(weaponInventory.HasKevlar
                ? HudSecondaryOpacity : 0.25f);
    }

    private void UpdateCombatHud()
    {
        if (vitals == null) vitals = GetComponent<Cs2Damageable>();
        if (localMatch == null)
        {
            // Cs2GameUi may add the match after this HUD's Awake.
            localMatch = GetComponent<Cs2LocalMatch>();
            if (localMatch != null)
                localMatch.LocalEnemyKilled += OnLocalEnemyKilled;
        }
        if (vitals != null)
            ShowVitals(vitals.Health, vitals.Armor, vitals.HasHelmet);
        if (localMatch == null) return;

        if (roundClockText != null && roundClockText.text != localMatch.ClockText)
            roundClockText.text = localMatch.ClockText;
        string ctScore = localMatch.CounterTerroristScore.ToString();
        string tScore = localMatch.TerroristScore.ToString();
        if (ctScoreText != null && ctScoreText.text != ctScore) ctScoreText.text = ctScore;
        if (tScoreText != null && tScoreText.text != tScore) tScoreText.text = tScore;
        UpdateTeamCounter();
        string modeLabel = localMatch.IsLanHost || localMatch.IsLanClient
            ? "LAN MATCH" : "LOCAL MATCH";
        if (matchLabelText != null && matchLabelText.text != modeLabel)
            matchLabelText.text = modeLabel;
    }

    private void UpdateKillCards()
    {
        if (localMatch == null || !localMatch.IsRunning ||
            localMatch.RoundNumber < 0 || localMatch.IsSpectating)
        {
            if (trackedKillRound != int.MinValue || displayedRoundKills != 0)
            {
                trackedKillRound = int.MinValue;
                SetRoundKillCount(0, false);
                ResetKillFlagPips();
            }
            AnimateKillCards();
            return;
        }

        int round = localMatch.RoundNumber;
        bool client = localMatch.IsLanClient;
        if (client)
        {
            Cs2LanSession session = Cs2LanSession.Instance;
            if (session == null ||
                !session.TryGetLocalRoundKillCount(out int roundKills))
            {
                AnimateKillCards();
                return;
            }
            if (round != trackedKillRound || !trackedClientKills)
            {
                trackedKillRound = round;
                trackedClientKills = true;
                SetRoundKillCount(0, false);
                ResetKillFlagPips();
            }
            SetRoundKillCount(roundKills, true);
        }
        else
        {
            if (round != trackedKillRound || trackedClientKills)
            {
                trackedKillRound = round;
                trackedClientKills = false;
                SetRoundKillCount(0, false);
                ResetKillFlagPips();
            }
            SetRoundKillCount(localMatch.RoundKills, true);
        }
        AnimateKillCards();
    }

    private void OnLocalEnemyKilled(Cs2KillPipType type)
    {
        if (localMatch == null || localMatch.IsLanClient) return;
        if (trackedKillRound != localMatch.RoundNumber || trackedClientKills)
        {
            trackedKillRound = localMatch.RoundNumber;
            trackedClientKills = false;
            SetRoundKillCount(0, false);
            ResetKillFlagPips();
        }
        int index = localMatch.RoundKills - 1;
        if (index < 0 || index >= MaxKillCards) return;
        string stem;
        switch (type)
        {
            case Cs2KillPipType.Headshot: stem = "kill_pip_headshot"; break;
            case Cs2KillPipType.Blast: stem = "kill_pip_blast"; break;
            case Cs2KillPipType.Burn: stem = "kill_pip_burn"; break;
            case Cs2KillPipType.Slash: stem = "kill_pip_slash"; break;
            case Cs2KillPipType.Shock: stem = "kill_pip_shock"; break;
            default: stem = "kill_pip_default"; break;
        }
        Texture2D pip = LoadKillFlagTexture(stem);
        if (pip != null) killCardPips[index].texture = pip;
    }

    private void ResetKillFlagPips()
    {
        Texture2D defaultPip = LoadKillFlagTexture("kill_pip_default");
        for (int i = 0; i < MaxKillCards; i++)
            if (killCardPips[i] != null) killCardPips[i].texture = defaultPip;
    }

    private void SetRoundKillCount(int count, bool animate)
    {
        count = Mathf.Max(0, count);
        if (count == displayedRoundKills) return;
        int previous = displayedRoundKills;
        displayedRoundKills = count;
        if (count < previous)
        {
            Texture2D defaultPip = LoadKillFlagTexture("kill_pip_default");
            for (int i = Mathf.Min(count, MaxKillCards); i < MaxKillCards; i++)
                killCardPips[i].texture = defaultPip;
        }
        if (extraKillCountText != null) extraKillCountText.text = count.ToString();
        int visible = count > MaxKillCards ? 0 : Mathf.Min(count, MaxKillCards);
        float now = Time.unscaledTime;
        for (int i = 0; i < KillFlagCount; i++)
        {
            bool shouldShow = i < visible ||
                i == ExtraKillCardIndex && count > MaxKillCards;
            GameObject card = killCardRects[i].gameObject;
            if (!shouldShow)
            {
                if (card.activeSelf) card.SetActive(false);
                continue;
            }
            if (card.activeSelf)
            {
                // CS2 replays the overflow flag flash for every kill after five.
                if (i == ExtraKillCardIndex && animate && count > previous)
                    killCardDrawTimes[i] = now;
                continue;
            }
            card.SetActive(true);
            killCardDrawTimes[i] = animate
                ? now + Mathf.Max(0, i - previous) * 0.075f : now - 1f;
        }
    }

    private void AnimateKillCards()
    {
        Color tint = KillFlagTint();
        float now = Time.unscaledTime;
        int visible = displayedRoundKills > MaxKillCards ? 0
            : Mathf.Min(displayedRoundKills, MaxKillCards);
        for (int i = 0; i < visible; i++)
        {
            float age = now - killCardDrawTimes[i];
            float x = KillFanX(visible, i) * KillCardFanSpread;
            float y = -2f * (visible - 1 - i);
            float angle = ((visible - 1) * 0.5f - i) * 12f;
            float transition = Mathf.Clamp01(age / 0.2f);
            transition = transition * transition * (3f - 2f * transition);
            Vector2 target = new Vector2(x, y);
            float slide = 1f - Mathf.Exp(-Time.unscaledDeltaTime * 20f);
            killCardRects[i].anchoredPosition = age < 0.2f
                ? Vector2.Lerp(new Vector2(0f, -42f), target, transition)
                : Vector2.Lerp(killCardRects[i].anchoredPosition, target, slide);
            float nextAngle = age < 0.2f ? Mathf.Lerp(0f, angle, transition)
                : Mathf.LerpAngle(killCardRects[i].localEulerAngles.z, angle, slide);
            killCardRects[i].localEulerAngles = new Vector3(0f, 0f, nextAngle);
            killCardGroups[i].alpha = age < 0f ? 0f : 1f;
            SetKillFlagVisuals(i, tint, age);
        }
        if (displayedRoundKills > MaxKillCards)
        {
            int index = ExtraKillCardIndex;
            killCardRects[index].anchoredPosition = Vector2.zero;
            killCardRects[index].localEulerAngles = Vector3.zero;
            killCardGroups[index].alpha = 1f;
            SetKillFlagVisuals(index, tint, now - killCardDrawTimes[index]);
        }
        AnimateKillCardBeam(now);
    }

    private void AnimateKillCardBeam(float now)
    {
        int newest = displayedRoundKills > MaxKillCards
            ? ExtraKillCardIndex : Mathf.Min(displayedRoundKills, MaxKillCards) - 1;
        float age = newest >= 0 ? now - killCardDrawTimes[newest] : KillCardDrawSeconds;
        float flash = age < 0f ? 0f
            : Mathf.Pow(1f - Mathf.Clamp01(age / KillCardDrawSeconds), 2f);
        Color accent = TeamHudColor;
        if (killCardBeam != null)
        {
            // A translucent team-colored pillar sits beneath a thin, lit rim.
            Color beam = accent;
            beam.a = flash * 0.72f;
            killCardBeam.color = beam;
            if (killCardBeamBorder != null)
            {
                Color border = accent;
                border.a = flash * 0.95f;
                killCardBeamBorder.color = border;
            }
            RectTransform card = newest >= 0 ? killCardRects[newest] : null;
            float x = card != null ? card.anchoredPosition.x : 0f;
            float y = card != null ? card.anchoredPosition.y : 0f;
            Quaternion angle = card != null ? card.localRotation : Quaternion.identity;
            killCardBeam.rectTransform.localRotation = angle;
            killCardBeam.rectTransform.anchoredPosition = new Vector2(x, 84f + y);
            if (killCardBeamBorder != null)
            {
                killCardBeamBorder.rectTransform.localRotation = angle;
                killCardBeamBorder.rectTransform.anchoredPosition = new Vector2(x, 84f + y);
            }
        }
        if (killCardLineGlow != null)
        {
            Color glow = accent;
            glow.a = flash * 0.42f;
            killCardLineGlow.color = glow;
        }
        if (teamMedallionBorder != null)
            teamMedallionBorder.color = Color.Lerp(Color.white, accent,
                flash * 0.5f);
    }

    private static float KillFanX(int count, int index)
    {
        switch (count)
        {
            case 2: return index == 0 ? -2f : 2f;
            case 3: return (index - 1) * 3f;
            case 4: return index == 0 ? -5f : index == 1 ? -2f
                : index == 2 ? 2f : 5f;
            case 5: return index == 0 ? -7f : index == 1 ? -3f
                : index == 2 ? 0f : index == 3 ? 3f : 7f;
            default: return 0f;
        }
    }

    private void SetKillFlagVisuals(int index, Color tint, float age)
    {
        killCardArts[index].color = tint;
        if (index < MaxKillCards) killCardPips[index].color = tint;
        if (killCardPatterns[index] != null)
        {
            Color pattern = tint;
            pattern.a = 0.2f;
            killCardPatterns[index].color = pattern;
        }
        float progress = Mathf.Clamp01(age / KillCardDrawSeconds);
        float flash = age < 0f ? 0f : progress <= 0.3f ? 1f
            : Mathf.Clamp01((1f - progress) / 0.7f);
        if (killCardFills[index] != null)
            killCardFills[index].color = new Color(1f, 1f, 1f, flash * 0.62f);
        killCardFlashes[index].color = new Color(1f, 1f, 1f, flash * 0.9f);
        killCardSpotlights[index].color = new Color(1f, 1f, 1f, flash * 0.2f);
    }

    private void UpdateTeamCounter()
    {
        for (int team = 0; team < 2; team++)
        for (int slot = 0; slot < 5; slot++)
            visibleTeamMembers[team, slot] = null;

        int ctTotal = 0, tTotal = 0, ctAlive = 0, tAlive = 0;
        RecordTeamMember(localMatch.PlayerBody,
            ref ctTotal, ref tTotal, ref ctAlive, ref tAlive);
        for (int i = 0; i < localMatch.BotCount; i++)
        {
            Cs2Bot bot = localMatch.GetBot(i);
            if (bot != null && bot.gameObject.activeInHierarchy)
                RecordTeamMember(bot.Body,
                    ref ctTotal, ref tTotal, ref ctAlive, ref tAlive);
        }
        if (localMatch.IsLanHost)
        {
            for (int i = 0; i < localMatch.LanPlayerCount; i++)
            {
                Cs2LanPlayerState player = localMatch.GetLanPlayerState(i);
                RecordTeamMember(localMatch.GetLanPlayerBody(player.Id),
                    ref ctTotal, ref tTotal, ref ctAlive, ref tAlive);
            }
        }
        else if (localMatch.IsLanClient)
        {
            Cs2LanSession session = Cs2LanSession.Instance;
            if (session != null)
                for (int i = 0; i < session.RemoteAvatarCount; i++)
                    RecordTeamMember(session.GetRemoteAvatarBody(i),
                        ref ctTotal, ref tTotal, ref ctAlive, ref tAlive);
        }

        for (int team = 0; team < 2; team++)
        {
            int total = team == 0 ? ctTotal : tTotal;
            for (int slot = 0; slot < 5; slot++)
            {
                int visualSlot = team == 0 ? 4 - slot : slot;
                Cs2Damageable body = slot < total
                    ? visibleTeamMembers[team, slot] : null;
                GameObject tile = teamSlotRoots[team, visualSlot];
                bool visible = body != null;
                if (tile.activeSelf != visible) tile.SetActive(visible);
                if (!visible) continue;

                bool overflow = total > 5 && slot == 4;
                bool alive = body.IsAlive;
                bool local = body.IsLocalPlayer && !overflow;
                if (overflow)
                {
                    int aliveBeyondFour = team == 0 ? ctAlive : tAlive;
                    for (int first = 0; first < 4; first++)
                        if (visibleTeamMembers[team, first].IsAlive) aliveBeyondFour--;
                    alive = aliveBeyondFour > 0;
                }
                teamSlotBackgrounds[team, visualSlot].color = alive
                    ? local ? new Color(0.16f, 0.18f, 0.17f,
                            sceneBackdropMaterial != null ? 0.94f : 0.9f)
                        : new Color(0.055f, 0.068f, 0.075f,
                            sceneBackdropMaterial != null ? 0.88f : 0.76f)
                    : new Color(0.02f, 0.025f, 0.028f,
                        sceneBackdropMaterial != null ? 0.66f : 0.42f);
                Color accent = team == 0 ? (Color)CtBlue : (Color)TGold;
                accent.a = alive ? 0.9f : 0.25f;
                teamSlotAccents[team, visualSlot].color = accent;
                Text label = teamSlotNumbers[team, visualSlot];
                string identifier = overflow ? "+" + (total - 4)
                    : local ? "YOU" : (slot + 1).ToString();
                if (label.text != identifier) label.text = identifier;
                label.fontSize = local ? 11 : 16;
                label.color = alive ? (Color)White : new Color(0.62f, 0.64f, 0.64f, 0.55f);
            }
        }

        string aliveLabel = ctAlive + " VS " + tAlive;
        string status = !localMatch.IsRunning ? localMatch.PhaseLabel
            : localMatch.Phase == Cs2RoundPhase.Buy ? "BUY  |  " + aliveLabel
            : localMatch.Phase == Cs2RoundPhase.RoundOver ? "ROUND END  |  " + aliveLabel
            : aliveLabel;
        if (roundStateText.text != status) roundStateText.text = status;
    }

    private void RecordTeamMember(Cs2Damageable body, ref int ctTotal,
        ref int tTotal, ref int ctAlive, ref int tAlive)
    {
        if (body == null) return;
        if (body.Team == Cs2MatchTeam.CounterTerrorists)
        {
            if (ctTotal < 5) visibleTeamMembers[0, ctTotal] = body;
            ctTotal++;
            if (body.IsAlive) ctAlive++;
        }
        else if (body.Team == Cs2MatchTeam.Terrorists)
        {
            if (tTotal < 5) visibleTeamMembers[1, tTotal] = body;
            tTotal++;
            if (body.IsAlive) tAlive++;
        }
    }

    private void ShowVitals(int health, int armor, bool helmet)
    {
        health = Mathf.Clamp(health, 0, Cs2Damageable.MaxHealth);
        string healthLabel = health.ToString();
        if (healthText != null && healthText.text != healthLabel) healthText.text = healthLabel;
        if (healthText != null)
        {
            Color color = health > 50 ? TeamHudWash(HudPrimaryOpacity) : health > 20
                ? new Color(1f, 0.62f, 0.28f, 0.9f)
                : new Color(0.91f, 0.28f, 0.28f, 0.9f);
            if (healthText.color != color) healthText.color = color;
        }
        if (healthBar != null)
        {
            if (healthBar.rectTransform.pivot.x != 0f)
            {
                healthBar.rectTransform.pivot = new Vector2(0f, 0.5f);
                healthBar.rectTransform.anchoredPosition = new Vector2(-338.5f, 21f);
            }
            float width = 65f * health / Cs2Damageable.MaxHealth;
            Vector2 size = healthBar.rectTransform.sizeDelta;
            if (!Mathf.Approximately(size.x, width))
                healthBar.rectTransform.sizeDelta = new Vector2(width, 4f);
            Color barColor = healthText.color;
            if (health > 50) barColor.a = 0.84f;
            healthBar.color = barColor;
            healthBar.enabled = width > 0.5f;
        }
        if (armorValueText != null)
        {
            string armorLabel = armor > 0 ? armor.ToString() : "";
            if (armorValueText.text != armorLabel) armorValueText.text = armorLabel;
        }
        if (armorImage == null) return;
        if (armorTexture == null) armorTexture = Resources.Load<Texture2D>("Hud/Icons/armor");
        if (helmetTexture == null) helmetTexture = Resources.Load<Texture2D>("Hud/Icons/armor_helmet");
        Texture2D texture = helmet && armor > 0 ? helmetTexture : armorTexture;
        if (texture != null && armorImage.texture != texture) armorImage.texture = texture;
        Color armorColor = TeamHudColor;
        armorColor.a = armor > 0 ? HudSecondaryOpacity : 0.25f;
        if (armorImage.color != armorColor) armorImage.color = armorColor;
    }

    private void UpdateRadar()
    {
        if (radarMapRect == null) return;
        float sourceX = transform.position.z * SourceUnitsPerMetre;
        float sourceY = -transform.position.x * SourceUnitsPerMetre;
        float normalizedX = (sourceX - overviewX) / (overviewScale * 1024f);
        float normalizedY = (overviewY - sourceY) / (overviewScale * 1024f);
        float imageSize = RadarDiameter * RadarZoom;
        radarMapRect.anchoredPosition = new Vector2(
            (0.5f - normalizedX) * imageSize,
            (normalizedY - 0.5f) * imageSize);
        float rotation = 90f + transform.eulerAngles.y;
        radarRotation.localEulerAngles = new Vector3(0f, 0f, rotation);
        // Site positions remain attached to the rotating overview, while the
        // letter glyphs stay upright for legibility.
        if (bombMarkerA != null) bombMarkerA.localEulerAngles = new Vector3(0f, 0f, -rotation);
        if (bombMarkerB != null) bombMarkerB.localEulerAngles = new Vector3(0f, 0f, -rotation);

        if (lowerMap != null)
        {
            bool belowNukeFloor = transform.position.y * SourceUnitsPerMetre < -495f;
            Texture2D required = belowNukeFloor ? lowerMap : upperMap;
            if (radarMapImage.texture != required) radarMapImage.texture = required;
        }
        UpdateRadarTeammates(imageSize);
    }

    private void UpdateRadarTeammates(float imageSize)
    {
        int markerCount = 0;
        Cs2MatchTeam playerTeam = vitals != null ? vitals.Team : Cs2MatchTeam.Neutral;
        if ((upperMap != null || mapName == "fy_2000") &&
            localMatch != null && playerTeam != Cs2MatchTeam.Neutral)
        {
            Color markerColor = playerTeam == Cs2MatchTeam.CounterTerrorists
                ? (Color)CtBlue : (Color)TGold;
            for (int i = 0; i < localMatch.BotCount && markerCount < teammateMarkers.Length; i++)
            {
                Cs2Bot bot = localMatch.GetBot(i);
                Cs2Damageable body = bot != null && bot.gameObject.activeInHierarchy
                    ? bot.Body : null;
                if (body == null || !body.IsAlive || body.Team != playerTeam) continue;
                float sourceX = body.transform.position.z * SourceUnitsPerMetre;
                float sourceY = -body.transform.position.x * SourceUnitsPerMetre;
                float normalizedX = (sourceX - overviewX) / (overviewScale * 1024f);
                float normalizedY = (overviewY - sourceY) / (overviewScale * 1024f);
                RectTransform marker = teammateMarkers[markerCount];
                marker.anchoredPosition = new Vector2(
                    (normalizedX - 0.5f) * imageSize,
                    (0.5f - normalizedY) * imageSize);
                teammateMarkerDots[markerCount].color = markerColor;
                if (!marker.gameObject.activeSelf) marker.gameObject.SetActive(true);
                markerCount++;
            }
            int remoteCount = 0;
            Cs2LanSession session = Cs2LanSession.Instance;
            if (localMatch.IsLanHost) remoteCount = localMatch.LanPlayerCount;
            else if (localMatch.IsLanClient && session != null)
                remoteCount = session.RemoteAvatarCount;
            for (int i = 0; i < remoteCount && markerCount < teammateMarkers.Length; i++)
            {
                Cs2Damageable body;
                if (localMatch.IsLanHost)
                {
                    Cs2LanPlayerState player = localMatch.GetLanPlayerState(i);
                    body = localMatch.GetLanPlayerBody(player.Id);
                }
                else body = session.GetRemoteAvatarBody(i);
                if (body == null || !body.IsAlive || body.Team != playerTeam) continue;
                float sourceX = body.transform.position.z * SourceUnitsPerMetre;
                float sourceY = -body.transform.position.x * SourceUnitsPerMetre;
                float normalizedX = (sourceX - overviewX) / (overviewScale * 1024f);
                float normalizedY = (overviewY - sourceY) / (overviewScale * 1024f);
                RectTransform marker = teammateMarkers[markerCount];
                marker.anchoredPosition = new Vector2(
                    (normalizedX - 0.5f) * imageSize,
                    (0.5f - normalizedY) * imageSize);
                teammateMarkerDots[markerCount].color = markerColor;
                if (!marker.gameObject.activeSelf) marker.gameObject.SetActive(true);
                markerCount++;
            }
        }
        for (int i = markerCount; i < teammateMarkers.Length; i++)
            if (teammateMarkers[i].gameObject.activeSelf)
                teammateMarkers[i].gameObject.SetActive(false);
    }

    private string MapDisplayName()
    {
        switch (mapName)
        {
            case "de_dust2": return "DUST II";
            case "de_inferno": return "INFERNO";
            case "de_nuke": return "NUKE";
            case "fy_2000": return "$2000$";
            default: return "MAP";
        }
    }

    private static RectTransform NewRect(string name, Transform parent, Vector2 anchor,
        Vector2 pivot, Vector2 position, Vector2 size)
    {
        GameObject go = new GameObject(name, typeof(RectTransform));
        RectTransform rect = go.GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        rect.anchorMin = rect.anchorMax = anchor;
        rect.pivot = pivot;
        rect.anchoredPosition = position;
        rect.sizeDelta = size;
        return rect;
    }

    private static Image NewImage(string name, Transform parent, Sprite sprite, Color color,
        Vector2 anchor, Vector2 pivot, Vector2 position, Vector2 size)
    {
        RectTransform rect = NewRect(name, parent, anchor, pivot, position, size);
        Image image = rect.gameObject.AddComponent<Image>();
        image.sprite = sprite;
        image.color = color;
        image.raycastTarget = false;
        return image;
    }

    private void ApplySceneBackdrop(Image image, float opacity)
    {
        if (image == null || sceneBackdropMaterial == null) return;
        image.material = sceneBackdropMaterial;
        Color tint = image.color;
        tint.a = opacity;
        image.color = tint;
    }

    private static RawImage NewRawImage(string name, Transform parent, Texture texture, Color color,
        Vector2 anchor, Vector2 pivot, Vector2 position, Vector2 size)
    {
        RectTransform rect = NewRect(name, parent, anchor, pivot, position, size);
        RawImage image = rect.gameObject.AddComponent<RawImage>();
        image.texture = texture;
        image.color = color;
        image.raycastTarget = false;
        return image;
    }

    private static Text NewText(string name, Transform parent, string value, int size,
        Font font, Color color, TextAnchor alignment, Vector2 anchor, Vector2 pivot,
        Vector2 position, Vector2 dimensions)
    {
        RectTransform rect = NewRect(name, parent, anchor, pivot, position, dimensions);
        Text label = rect.gameObject.AddComponent<Text>();
        label.font = font;
        label.fontSize = size;
        label.color = color;
        label.alignment = alignment;
        label.text = value;
        label.raycastTarget = false;
        label.supportRichText = false;
        label.horizontalOverflow = HorizontalWrapMode.Wrap;
        label.verticalOverflow = VerticalWrapMode.Overflow;
        Shadow shadow = rect.gameObject.AddComponent<Shadow>();
        shadow.effectColor = new Color(0f, 0f, 0f, 0.75f);
        shadow.effectDistance = new Vector2(1f, -1f);
        return label;
    }

    private static Sprite MakeCircleSprite(bool border)
    {
        const int size = 256;
        Texture2D texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
        texture.name = border ? "HUD circle border" : "HUD circle mask";
        Color32[] pixels = new Color32[size * size];
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float dx = x + 0.5f - size * 0.5f;
            float dy = y + 0.5f - size * 0.5f;
            float radius = Mathf.Sqrt(dx * dx + dy * dy);
            float alpha = border
                ? Mathf.Clamp01(radius - 123f) * Mathf.Clamp01(127f - radius)
                : Mathf.Clamp01(127.5f - radius);
            pixels[y * size + x] = new Color32(255, 255, 255, (byte)(alpha * 255f));
        }
        texture.SetPixels32(pixels);
        texture.Apply();
        return Sprite.Create(texture, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
    }

    private static Sprite MakeBottomGradientSprite()
    {
        const int height = 256;
        Texture2D texture = new Texture2D(2, height, TextureFormat.RGBA32, false);
        texture.name = "HUD bottom fade";
        texture.wrapMode = TextureWrapMode.Clamp;
        texture.filterMode = FilterMode.Bilinear;
        Color32[] pixels = new Color32[2 * height];
        for (int y = 0; y < height; y++)
        {
            float t = y / (height - 1f);
            byte alpha = (byte)(255f * 0.8f * Mathf.Clamp01(1f - 2f * t));
            pixels[y * 2] = pixels[y * 2 + 1] = new Color32(0, 0, 0, alpha);
        }
        texture.SetPixels32(pixels);
        texture.Apply();
        return Sprite.Create(texture, new Rect(0, 0, 2, height), new Vector2(0.5f, 0.5f));
    }

    private static Sprite MakeKillCardSpotlightSprite()
    {
        const int height = 128;
        Texture2D texture = new Texture2D(2, height, TextureFormat.RGBA32, false);
        texture.name = "HUD kill flag spotlight";
        texture.wrapMode = TextureWrapMode.Clamp;
        texture.filterMode = FilterMode.Bilinear;
        Color32[] pixels = new Color32[2 * height];
        for (int y = 0; y < height; y++)
        {
            byte alpha = (byte)(255f * (1f - y / (height - 1f)));
            pixels[y * 2] = pixels[y * 2 + 1] =
                new Color32(255, 255, 255, alpha);
        }
        texture.SetPixels32(pixels);
        texture.Apply();
        return Sprite.Create(texture, new Rect(0, 0, 2, height),
            new Vector2(0.5f, 0.5f));
    }

    private static Sprite MakeKillCardBeamSprite(bool borderOnly)
    {
        const int width = 256;
        const int height = 256;
        Texture2D texture = new Texture2D(width, height, TextureFormat.RGBA32, false);
        texture.name = borderOnly ? "HUD kill card lit beam border"
            : "HUD kill card translucent beam";
        texture.wrapMode = TextureWrapMode.Clamp;
        texture.filterMode = FilterMode.Bilinear;
        Color32[] pixels = new Color32[width * height];
        for (int y = 0; y < height; y++)
        {
            float rise = y / (height - 1f);
            // The lit edges stay parallel; the RectTransform sets the angle.
            // Both ends fade so the pillar neither cuts off at its tip nor
            // leaves a hard horizontal edge beside the card.
            const float center = 0.5f;
            const float halfWidth = 0.18f;
            float baseFade = Mathf.SmoothStep(0f, 1f,
                Mathf.Clamp01(rise / 0.07f));
            float tipFade = Mathf.SmoothStep(0f, 1f,
                Mathf.Clamp01((1f - rise) / 0.25f));
            float fade = baseFade * tipFade;
            for (int x = 0; x < width; x++)
            {
                float distance = Mathf.Abs((x + 0.5f) / width - center);
                float alpha;
                if (borderOnly)
                {
                    float rim = (distance - halfWidth) / 0.011f;
                    float halo = (distance - halfWidth) / 0.032f;
                    alpha = fade * Mathf.Clamp01(
                        0.82f * Mathf.Exp(-rim * rim) +
                        0.18f * Mathf.Exp(-halo * halo));
                }
                else
                {
                    float coverage = Mathf.Clamp01((halfWidth - distance) / 0.012f);
                    alpha = fade * 0.82f * coverage;
                }
                pixels[y * width + x] = new Color32(255, 255, 255,
                    (byte)(255f * alpha));
            }
        }
        texture.SetPixels32(pixels);
        texture.Apply();
        return Sprite.Create(texture, new Rect(0, 0, width, height),
            new Vector2(0.5f, 0f));
    }

    private static Sprite MakeKillCardLineGlowSprite()
    {
        const int width = 256;
        const int height = 8;
        Texture2D texture = new Texture2D(width, height, TextureFormat.RGBA32, false);
        texture.name = "HUD kill card baseline glow";
        texture.wrapMode = TextureWrapMode.Clamp;
        texture.filterMode = FilterMode.Bilinear;
        Color32[] pixels = new Color32[width * height];
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            float horizontal = ((x + 0.5f) / width - 0.5f) * 4f;
            float vertical = ((y + 0.5f) / height - 0.5f) * 2f;
            float alpha = Mathf.Exp(-horizontal * horizontal -
                vertical * vertical * 2f);
            pixels[y * width + x] = new Color32(255, 255, 255,
                (byte)(255f * alpha));
        }
        texture.SetPixels32(pixels);
        texture.Apply();
        return Sprite.Create(texture, new Rect(0, 0, width, height),
            new Vector2(0.5f, 0.5f));
    }

    private static Sprite MakeTacticalBaselineSprite()
    {
        const int width = 256;
        Texture2D texture = new Texture2D(width, 1, TextureFormat.RGBA32, false);
        texture.name = "CS2 fading HUD stroke";
        texture.wrapMode = TextureWrapMode.Clamp;
        texture.filterMode = FilterMode.Bilinear;
        Color32[] pixels = new Color32[width];
        for (int x = 0; x < width; x++)
            pixels[x] = new Color32(255, 255, 255,
                (byte)(255f * x / (width - 1)));
        texture.SetPixels32(pixels);
        texture.Apply();
        return Sprite.Create(texture, new Rect(0, 0, width, 1),
            new Vector2(0.5f, 0.5f));
    }

    private static Sprite MakePlayerArrowSprite()
    {
        const int size = 32;
        Texture2D texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
        Color32[] pixels = new Color32[size * size];
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float halfWidth = Mathf.Max(0f, (y - 5f) * 0.38f);
            bool inTriangle = y >= 5 && y <= 27 && Mathf.Abs(x - 15.5f) <= 10f - halfWidth;
            if (!inTriangle) continue;
            bool edge = y <= 6 || y >= 26 || Mathf.Abs(x - 15.5f) >= 9f - halfWidth;
            pixels[y * size + x] = edge
                ? new Color32(0, 0, 0, 255)
                : new Color32(255, 255, 255, 255);
        }
        texture.SetPixels32(pixels);
        texture.Apply();
        return Sprite.Create(texture, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
    }

    private void OnDestroy()
    {
        StopPerformanceRecorders();
        if (localMatch != null) localMatch.LocalEnemyKilled -= OnLocalEnemyKilled;
        if (circleSprite != null)
        {
            Destroy(circleSprite.texture);
            Destroy(circleSprite);
        }
        if (circleBorderSprite != null)
        {
            Destroy(circleBorderSprite.texture);
            Destroy(circleBorderSprite);
        }
        if (bottomGradientSprite != null)
        {
            Destroy(bottomGradientSprite.texture);
            Destroy(bottomGradientSprite);
        }
        if (killCardSpotlightSprite != null)
        {
            Destroy(killCardSpotlightSprite.texture);
            Destroy(killCardSpotlightSprite);
        }
        if (killCardBeamSprite != null)
        {
            Destroy(killCardBeamSprite.texture);
            Destroy(killCardBeamSprite);
        }
        if (killCardBeamBorderSprite != null)
        {
            Destroy(killCardBeamBorderSprite.texture);
            Destroy(killCardBeamBorderSprite);
        }
        if (killCardLineGlowSprite != null)
        {
            Destroy(killCardLineGlowSprite.texture);
            Destroy(killCardLineGlowSprite);
        }
        if (tacticalBaselineSprite != null)
        {
            Destroy(tacticalBaselineSprite.texture);
            Destroy(tacticalBaselineSprite);
        }
        if (killFlagAdditiveMaterial != null) Destroy(killFlagAdditiveMaterial);
        if (killFlagFlashMaterial != null) Destroy(killFlagFlashMaterial);
        if (sceneBackdropMaterial != null) Destroy(sceneBackdropMaterial);
        if (canvasObject != null) Destroy(canvasObject);
    }
}
