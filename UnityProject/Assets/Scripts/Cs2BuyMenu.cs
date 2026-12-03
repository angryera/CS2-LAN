using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// A request emitted by the buy menu. Match and weapon systems decide whether to
/// accept it, update money, and equip the item.
/// </summary>
public struct Cs2PurchaseRequest
{
    public string ItemId { get; private set; }
    public string DisplayName { get; private set; }
    public string Category { get; private set; }
    public int Price { get; private set; }

    public Cs2PurchaseRequest(string itemId, string displayName, string category, int price)
    {
        ItemId = itemId;
        DisplayName = displayName;
        Category = category;
        Price = price;
    }
}

/// <summary>
/// CS2 style buy menu. The menu owns its view only; callers own buy-zone rules,
/// round timing, inventory, money changes, and purchase acceptance.
/// </summary>
[DisallowMultipleComponent]
public sealed class Cs2BuyMenu : MonoBehaviour
{
    private const float ReferenceWidth = 1920f;
    private const float ReferenceHeight = 1080f;
    private const float GridWidth = 950f;
    private const int CardsPerCategory = 9;
    private const float CardHeight = 50f;
    private const float CardGap = 3f;

    private static readonly Color White = new Color(0.94f, 0.95f, 0.94f, 1f);
    private static readonly Color Dim = new Color(0.45f, 0.46f, 0.44f, 1f);
    private static readonly Color Muted = new Color(0.66f, 0.68f, 0.66f, 1f);
    private static readonly Color WarmGold = new Color(0.96f, 0.77f, 0.39f, 1f);
    private static readonly Color WarmGoldSoft = new Color(0.86f, 0.72f, 0.48f, 1f);
    private static readonly Color CtBlue = new Color(150f / 255f, 200f / 255f, 250f / 255f, 1f);
    private static readonly Color TGold = new Color(234f / 255f, 190f / 255f, 84f / 255f, 1f);

    private static readonly string[] CategoryNames =
        { "EQUIPMENT", "PISTOLS", "MID-TIER", "RIFLES", "GRENADES" };
    private static readonly float[] ColumnFractions = { 0.18f, 0.18f, 0.22f, 0.24f, 0.18f };

    // The viewer offers every modeled item in five categories. Categories with
    // more than nine available items have pages; unavailable models are hidden.
    private static readonly ItemSpec[][] BuyItems =
    {
        new[]
        {
            Item("item_kevlar", "Kevlar Vest", 650, "armor"),
            Item("item_assaultsuit", "Kevlar + Helmet", 1000, "armor_helmet"),
            Item("item_defuser", "Defuse Kit", 400, "defuser"),
            Item("weapon_taser", "Zeus x27", 200, "taser"),
        },
        new[]
        {
            Item("weapon_glock", "Glock-18", 200, "glock"),
            Item("weapon_usp_silencer", "USP-S", 200, "usp_silencer"),
            Item("weapon_elite", "Dual Berettas", 300, "elite"),
            Item("weapon_p250", "P250", 300, "p250"),
            Item("weapon_tec9", "Tec-9", 500, "tec9"),
            Item("weapon_fiveseven", "Five-SeveN", 500, "fiveseven"),
            Item("weapon_cz75a", "CZ75-Auto", 500, "cz75a"),
            Item("weapon_hkp2000", "P2000", 200, "hkp2000"),
            Item("weapon_revolver", "R8 Revolver", 600, "revolver"),
            Item("weapon_deagle", "Desert Eagle", 700, "deagle"),
        },
        new[]
        {
            Item("weapon_mac10", "MAC-10", 1050, "mac10"),
            Item("weapon_mp9", "MP9", 1250, "mp9"),
            Item("weapon_mp7", "MP7", 1400, "mp7"),
            Item("weapon_mp5sd", "MP5-SD", 1400, "mp5sd"),
            Item("weapon_ump45", "UMP-45", 1200, "ump45"),
            Item("weapon_p90", "P90", 2350, "p90"),
            Item("weapon_bizon", "PP-Bizon", 1300, "bizon"),
            Item("weapon_sawedoff", "Sawed-Off", 1100, "sawedoff"),
            Item("weapon_mag7", "MAG-7", 1300, "mag7"),
            Item("weapon_nova", "Nova", 1050, "nova"),
            Item("weapon_xm1014", "XM1014", 2000, "xm1014"),
            Item("weapon_m249", "M249", 5200, "m249"),
            Item("weapon_negev", "Negev", 1700, "negev"),
        },
        new[]
        {
            Item("weapon_galilar", "Galil AR", 1800, "galilar"),
            Item("weapon_famas", "FAMAS", 1950, "famas"),
            Item("weapon_ak47", "AK-47", 2700, "ak47"),
            Item("weapon_m4a1", "M4A4", 2900, "m4a1"),
            Item("weapon_m4a1_silencer", "M4A1-S", 2900, "m4a1_silencer"),
            Item("weapon_sg556", "SG 553", 3000, "sg556"),
            Item("weapon_aug", "AUG", 3300, "aug"),
            Item("weapon_ssg08", "SSG 08", 1700, "ssg08"),
            Item("weapon_awp", "AWP", 4750, "awp"),
            Item("weapon_g3sg1", "G3SG1", 5000, "g3sg1"),
            Item("weapon_scar20", "SCAR-20", 5000, "scar20"),
        },
        new[]
        {
            Item("weapon_flashbang", "Flashbang", 200, "flashbang"),
            Item("weapon_smokegrenade", "Smoke Grenade", 300, "smokegrenade"),
            Item("weapon_hegrenade", "HE Grenade", 300, "hegrenade"),
            Item("weapon_molotov", "Molotov", 400, "molotov"),
            Item("weapon_incgrenade", "Incendiary Grenade", 500, "incgrenade"),
            Item("weapon_decoy", "Decoy Grenade", 50, "decoy"),
        },
    };

    [SerializeField] private int money = 16000;
    [SerializeField] private float buyTime = 20f;
    [SerializeField] private bool isCounterTerrorist;

    private GameObject canvasObject;
    private Font regularFont;
    private Font boldFont;
    private Text moneyLabel;
    private Text timeLabel;
    private Text matchCtScoreLabel;
    private Text matchTScoreLabel;
    private Text matchClockLabel;
    private Text teamLabel;
    private Image teamMark;
    private RectTransform hoverPanel;
    private Text hoverName;
    private Text hoverCategory;
    private Text hoverPrice;
    private Sprite cardSprite;
    private readonly CardView[,] cardViews = new CardView[5, CardsPerCategory];
    private readonly Text[] categoryLabels = new Text[5];
    private readonly int[] categoryPages = new int[5];
    private readonly GameObject[] pageControls = new GameObject[5];
    private readonly Text[] pageLabels = new Text[5];
    private readonly Button[] previousPageButtons = new Button[5];
    private readonly Button[] nextPageButtons = new Button[5];
    private readonly Dictionary<string, Sprite> iconSprites = new Dictionary<string, Sprite>();
    private Text donationActionLabel;
    private bool isOpen;
    private bool donationKeyHeld;
    private int keyboardCategory = -1;
    private int hoveredColumn = -1;
    private int hoveredRow = -1;
    private Func<string, bool> itemAvailability;
    private Func<string, string> purchaseBlockReason;
    private Func<string, bool> refundEligibility;

    public event Action<Cs2PurchaseRequest> PurchaseRequested;
    public event Action<Cs2PurchaseRequest> TeammatePurchaseRequested;
    public event Action RebuyRequested;
    public event Action AutobuyRequested;
    public event Action RefundAllRequested;
    public event Action<string> RefundItemRequested;
    public event Action CloseRequested;
    public bool IsOpen { get { return isOpen; } }

    private sealed class ItemSpec
    {
        public readonly string Id;
        public readonly string Name;
        public readonly int Price;
        public readonly string Icon;

        public ItemSpec(string id, string name, int price, string icon)
        {
            Id = id;
            Name = name;
            Price = price;
            Icon = icon;
        }
    }

    private sealed class CardView
    {
        public GameObject Root;
        public Button Button;
        public Text Name;
        public Text Price;
        public Image Icon;
        public GameObject RefundRoot;
    }

    private static ItemSpec Item(string id, string name, int price, string icon)
    {
        return new ItemSpec(id, name, price, icon);
    }

    public static bool TryGetItemPrice(string itemId, out int price)
    {
        for (int category = 0; category < BuyItems.Length; category++)
        for (int index = 0; index < BuyItems[category].Length; index++)
        {
            ItemSpec item = BuyItems[category][index];
            if (item.Id != itemId) continue;
            price = item.Price;
            return true;
        }
        price = 0;
        return false;
    }

    private void Awake()
    {
        regularFont = Resources.Load<Font>("Hud/Fonts/Barlow-Regular");
        boldFont = Resources.Load<Font>("Hud/Fonts/Barlow-Semibold");
        if (regularFont == null) regularFont = Resources.GetBuiltinResource<Font>("Arial.ttf");
        if (boldFont == null) boldFont = regularFont;
        cardSprite = MakeCardSprite();
        BuildCanvas();
        Refresh();
        SetOpen(false);
    }

    public void SetOpen(bool open)
    {
        if (open && !isOpen)
            Array.Clear(categoryPages, 0, categoryPages.Length);
        isOpen = open;
        donationKeyHeld = false;
        keyboardCategory = -1;
        RefreshCategoryFocus();
        RefreshDonationAction();
        if (open)
        {
            Refresh();
            UpdateMatchStrip();
        }
        if (canvasObject != null) canvasObject.SetActive(open);
        if (!open && hoverPanel != null) hoverPanel.gameObject.SetActive(false);
    }

    public void SetItemAvailability(Func<string, bool> availability)
    {
        itemAvailability = availability;
        Refresh();
    }

    public void SetPurchaseBlockReason(Func<string, string> reason)
    {
        purchaseBlockReason = reason;
        Refresh();
    }

    public void SetRefundEligibility(Func<string, bool> eligibility)
    {
        refundEligibility = eligibility;
        Refresh();
    }

    private void Update()
    {
        if (!isOpen) return;
        if (Input.GetMouseButtonDown(1))
        {
            CloseRequested?.Invoke();
            SetOpen(false);
            return;
        }
        bool held = Input.GetKey(KeyCode.LeftControl) ||
            Input.GetKey(KeyCode.RightControl);
        if (donationKeyHeld != held)
        {
            donationKeyHeld = held;
            Refresh();
        }
        UpdateMatchStrip();
        if (Input.GetKeyDown(KeyCode.Delete))
        {
            RefundAllRequested?.Invoke();
            return;
        }
        if (Input.GetKeyDown(KeyCode.Backspace))
        {
            keyboardCategory = -1;
            RefreshCategoryFocus();
            return;
        }

        if (keyboardCategory >= 0 &&
            (Input.GetKeyDown(KeyCode.LeftArrow) || Input.GetKeyDown(KeyCode.PageUp)))
        {
            ChangeCategoryPage(keyboardCategory, -1);
            return;
        }
        if (keyboardCategory >= 0 &&
            (Input.GetKeyDown(KeyCode.RightArrow) || Input.GetKeyDown(KeyCode.PageDown)))
        {
            ChangeCategoryPage(keyboardCategory, 1);
            return;
        }

        int keyCount = keyboardCategory < 0 ? 5 : CardsPerCategory;
        for (int index = 0; index < keyCount; index++)
        {
            if (!Input.GetKeyDown((KeyCode)((int)KeyCode.Alpha1 + index)) &&
                !Input.GetKeyDown((KeyCode)((int)KeyCode.Keypad1 + index))) continue;
            if (keyboardCategory < 0) keyboardCategory = index;
            else
            {
                SelectSlot(keyboardCategory, index);
                keyboardCategory = -1;
            }
            RefreshCategoryFocus();
            break;
        }
    }

    private void RefreshCategoryFocus()
    {
        for (int i = 0; i < categoryLabels.Length; i++)
        {
            if (categoryLabels[i] != null)
                categoryLabels[i].color = keyboardCategory == i ? WarmGold : WarmGoldSoft;
        }
    }

    public void SetMoney(int availableMoney)
    {
        money = Mathf.Max(0, availableMoney);
        Refresh();
    }

    public void SetBuyTime(float secondsRemaining)
    {
        buyTime = Mathf.Max(0f, secondsRemaining);
        Refresh();
    }

    public void SetTeam(bool counterTerrorist)
    {
        isCounterTerrorist = counterTerrorist;
        Refresh();
    }

    /// <summary>Requests the item at zero-based column and row indices.</summary>
    public bool SelectSlot(int column, int row)
    {
        if (!isOpen || column < 0 || column >= BuyItems.Length ||
            row < 0 || row >= CardsPerCategory) return false;
        ItemSpec item = VisibleItem(column, row);
        if (item == null) return false;
        if (!CanBuy(item)) return false;

        // Keep view state unchanged. A subscriber owns acceptance and money state.
        Cs2PurchaseRequest request = new Cs2PurchaseRequest(
            item.Id, item.Name, CategoryNames[column], item.Price);
        if (IsDonationPurchase(item)) TeammatePurchaseRequested?.Invoke(request);
        else PurchaseRequested?.Invoke(request);
        return true;
    }

    /// <summary>Refund a visible, unused purchase from its card action.</summary>
    public bool RefundSlot(int column, int row)
    {
        if (!isOpen || buyTime <= 0f || column < 0 || column >= BuyItems.Length ||
            row < 0 || row >= CardsPerCategory) return false;
        ItemSpec item = VisibleItem(column, row);
        if (item == null || refundEligibility == null ||
            !refundEligibility(item.Id)) return false;
        RefundItemRequested?.Invoke(item.Id);
        return true;
    }

    private ItemSpec VisibleItem(int column, int row)
    {
        int targetRow = categoryPages[column] * CardsPerCategory + row;
        int visibleRow = 0;
        foreach (ItemSpec item in BuyItems[column])
        {
            if (itemAvailability != null && !itemAvailability(item.Id)) continue;
            if (visibleRow++ == targetRow) return item;
        }
        return null;
    }

    private int PageCount(int column)
    {
        int available = 0;
        foreach (ItemSpec item in BuyItems[column])
            if (itemAvailability == null || itemAvailability(item.Id)) available++;
        return Mathf.Max(1, (available + CardsPerCategory - 1) / CardsPerCategory);
    }

    private void ChangeCategoryPage(int column, int offset)
    {
        int page = Mathf.Clamp(categoryPages[column] + offset, 0, PageCount(column) - 1);
        if (page == categoryPages[column]) return;
        categoryPages[column] = page;
        Refresh();
    }

    private bool CanBuy(ItemSpec item)
    {
        if (buyTime <= 0f || money < item.Price ||
            (itemAvailability != null && !itemAvailability(item.Id))) return false;
        // A donated weapon never enters the buyer's inventory. Only personal
        // ownership and carry limits can be ignored for a buy-and-throw.
        string reason = purchaseBlockReason != null ? purchaseBlockReason(item.Id) : null;
        return string.IsNullOrEmpty(reason) ||
            IsDonationPurchase(item) && IsPersonalInventoryBlock(reason);
    }

    private static bool IsPersonalInventoryBlock(string reason)
    {
        return reason == "ALREADY OWNED" || reason == "CARRY LIMIT REACHED";
    }

    private bool IsDonationPurchase(ItemSpec item)
    {
        return (donationKeyHeld || Application.isPlaying &&
            (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl))) &&
            item.Id.StartsWith("weapon_", StringComparison.Ordinal);
    }

    private void BuildCanvas()
    {
        canvasObject = new GameObject("CS2 Buy Menu", typeof(RectTransform), typeof(Canvas),
            typeof(CanvasScaler), typeof(GraphicRaycaster));
        canvasObject.transform.SetParent(transform, false);
        Canvas canvas = canvasObject.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.overrideSorting = true;
        canvas.sortingOrder = 210;

        CanvasScaler scaler = canvasObject.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(ReferenceWidth, ReferenceHeight);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 0.5f;

        RectTransform root = canvasObject.GetComponent<RectTransform>();
        root.anchorMin = Vector2.zero;
        root.anchorMax = Vector2.one;
        root.offsetMin = Vector2.zero;
        root.offsetMax = Vector2.zero;

        RectTransform backdrop = NewRect("Full screen backdrop", root,
            Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, Vector2.zero);
        Image backdropImage = backdrop.gameObject.AddComponent<Image>();
        backdropImage.color = new Color(0.015f, 0.019f, 0.021f, 0.93f);
        backdropImage.raycastTarget = true;

        BuildMatchStrip(root);
        BuildMenuContents(root);
        BuildNavbar(root);
    }

    private void BuildMatchStrip(RectTransform root)
    {
        // The gameplay HUD is hidden behind the buy screen, so keep the round
        // state visible in the otherwise empty band above the purchase grid.
        RectTransform strip = AddPanel("Live match strip", root,
            new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
            new Vector2(0f, -24f), new Vector2(520f, 76f),
            new Color(0.045f, 0.053f, 0.057f, 0.97f));
        AddPanel("CT score background", strip, new Vector2(0f, 1f),
            new Vector2(0f, 1f), Vector2.zero, new Vector2(174f, 76f),
            new Color(0.095f, 0.145f, 0.185f, 0.78f));
        AddPanel("T score background", strip, new Vector2(0f, 1f),
            new Vector2(0f, 1f), new Vector2(346f, 0f), new Vector2(174f, 76f),
            new Color(0.185f, 0.135f, 0.065f, 0.78f));
        AddPanel("CT accent", strip, new Vector2(0f, 0f),
            new Vector2(0f, 0f), Vector2.zero, new Vector2(174f, 3f), CtBlue);
        AddPanel("T accent", strip, new Vector2(0f, 0f),
            new Vector2(0f, 0f), new Vector2(346f, 0f), new Vector2(174f, 3f), TGold);

        Image ctMark = AddImage("CT emblem", strip, GetIcon("ct_logo"), CtBlue,
            new Vector2(0f, 1f), new Vector2(0f, 1f),
            new Vector2(15f, -20f), new Vector2(32f, 32f));
        ctMark.preserveAspect = true;
        AddText("CT team", strip, "CT", 17, boldFont, CtBlue,
            TextAnchor.MiddleLeft, new Vector2(0f, 1f), new Vector2(0f, 1f),
            new Vector2(56f, -21f), new Vector2(50f, 30f));
        matchCtScoreLabel = AddText("CT score", strip, "0", 32, boldFont, White,
            TextAnchor.MiddleRight, new Vector2(0f, 1f), new Vector2(1f, 1f),
            new Vector2(159f, -16f), new Vector2(54f, 40f));

        AddText("Round caption", strip, "ROUND", 11, regularFont, Muted,
            TextAnchor.MiddleCenter, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
            new Vector2(0f, -9f), new Vector2(140f, 18f));
        matchClockLabel = AddText("Round clock", strip, "--:--", 30, boldFont, White,
            TextAnchor.MiddleCenter, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
            new Vector2(0f, -29f), new Vector2(154f, 39f));

        Image tMark = AddImage("T emblem", strip, GetIcon("t_logo"), TGold,
            new Vector2(0f, 1f), new Vector2(0f, 1f),
            new Vector2(361f, -20f), new Vector2(32f, 32f));
        tMark.preserveAspect = true;
        AddText("T team", strip, "T", 17, boldFont, TGold,
            TextAnchor.MiddleLeft, new Vector2(0f, 1f), new Vector2(0f, 1f),
            new Vector2(402f, -21f), new Vector2(30f, 30f));
        matchTScoreLabel = AddText("T score", strip, "0", 32, boldFont, White,
            TextAnchor.MiddleRight, new Vector2(0f, 1f), new Vector2(1f, 1f),
            new Vector2(505f, -16f), new Vector2(54f, 40f));
    }

    private void UpdateMatchStrip()
    {
        Cs2LocalMatch match = Cs2LocalMatch.Instance;
        string ctScore = match != null ? match.CounterTerroristScore.ToString() : "–";
        string tScore = match != null ? match.TerroristScore.ToString() : "–";
        string clock = match != null ? match.ClockText : "--:--";
        if (matchCtScoreLabel != null && matchCtScoreLabel.text != ctScore)
            matchCtScoreLabel.text = ctScore;
        if (matchTScoreLabel != null && matchTScoreLabel.text != tScore)
            matchTScoreLabel.text = tScore;
        if (matchClockLabel != null && matchClockLabel.text != clock)
            matchClockLabel.text = clock;
    }

    private void BuildMenuContents(RectTransform root)
    {
        RectTransform contents = NewRect("Buy menu contents", root,
            new Vector2(0f, 1f), new Vector2(0f, 1f),
            new Vector2(0f, 1f), new Vector2(275f, -180f), new Vector2(1330f, 620f));

        RectTransform info = AddPanel("Buy menu information", contents,
            new Vector2(0f, 1f), new Vector2(0f, 1f), Vector2.zero,
            new Vector2(GridWidth, 54f), new Color(0.075f, 0.082f, 0.084f, 0.97f));
        AddPanel("Warm header rule", info, new Vector2(0f, 1f), new Vector2(0f, 1f),
            Vector2.zero, new Vector2(GridWidth, 2f),
            new Color(WarmGold.r, WarmGold.g, WarmGold.b, 0.65f));
        AddText("Cash caption", info, "CASH", 13, regularFont, Muted,
            TextAnchor.MiddleLeft, new Vector2(0f, 1f), new Vector2(0f, 1f),
            new Vector2(16f, -6f), new Vector2(150f, 17f));
        moneyLabel = AddText("Money", info, "$16,000", 26, boldFont, WarmGold,
            TextAnchor.MiddleLeft, new Vector2(0f, 1f), new Vector2(0f, 1f),
            new Vector2(16f, -22f), new Vector2(220f, 30f));
        AddText("Buy time caption", info, "BUY TIME", 13, regularFont, Muted,
            TextAnchor.MiddleRight, new Vector2(1f, 1f), new Vector2(1f, 1f),
            new Vector2(-16f, -6f), new Vector2(180f, 17f));
        timeLabel = AddText("Buy time remaining", info, "00:20", 26,
            boldFont, WarmGold, TextAnchor.MiddleRight,
            new Vector2(1f, 1f), new Vector2(1f, 1f),
            new Vector2(-16f, -22f), new Vector2(180f, 30f));

        RectTransform body = AddPanel("Buy menu grid", contents,
            new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, -58f),
            new Vector2(GridWidth, 550f), new Color(0.038f, 0.045f, 0.048f, 0.97f));

        float x = 0f;
        for (int column = 0; column < 5; column++)
        {
            float width = GridWidth * ColumnFractions[column];
            RectTransform category = NewRect(CategoryNames[column], body,
                new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(0f, 1f), new Vector2(x, 0f), new Vector2(width, 550f));
            AddText("Category key", category, (column + 1).ToString(), 18,
                regularFont, Muted, TextAnchor.MiddleLeft,
                new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(8f, -9f), new Vector2(22f, 32f));
            Text categoryName = AddText("Category name", category,
                CategoryNames[column], 22, boldFont, WarmGoldSoft, TextAnchor.MiddleCenter,
                new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(33f, -8f), new Vector2(width - 38f, 34f));
            categoryName.resizeTextForBestFit = true;
            categoryName.resizeTextMinSize = 17;
            categoryName.resizeTextMaxSize = 22;
            categoryLabels[column] = categoryName;
            if (column > 0)
                AddPanel("Category divider", category,
                    new Vector2(0f, 1f), new Vector2(0f, 1f),
                    new Vector2(0f, -9f), new Vector2(1f, 523f),
                    new Color(1f, 1f, 1f, 0.08f));

            for (int row = 0; row < CardsPerCategory; row++)
            {
                BuildCard(category, column, row, width - 30f);
            }
            BuildPageControls(category, column, width);
            x += width;
        }

        // Panorama places a 3D team agent in this area. Until a character preview
        // is supplied, a subdued team mark keeps the right side visually grounded.
        teamMark = AddImage("Team emblem", contents, null,
            new Color(1f, 1f, 1f, 0.1f), new Vector2(0f, 1f),
            new Vector2(0.5f, 0.5f), new Vector2(1132f, -255f),
            new Vector2(220f, 220f));
        teamLabel = AddText("Team", contents, "TERRORISTS", 25, boldFont, TGold,
            TextAnchor.MiddleCenter, new Vector2(0f, 1f), new Vector2(0.5f, 0.5f),
            new Vector2(1132f, -385f), new Vector2(310f, 36f));

        hoverPanel = AddPanel("Item information", contents,
            new Vector2(0f, 1f), new Vector2(0f, 1f),
            new Vector2(984f, -475f), new Vector2(350f, 110f),
            new Color(0.075f, 0.082f, 0.084f, 0.95f));
        hoverName = AddText("Hovered item name", hoverPanel, "", 18, boldFont,
            WarmGold, TextAnchor.MiddleLeft, new Vector2(0f, 1f), new Vector2(0f, 1f),
            new Vector2(12f, -10f), new Vector2(326f, 25f));
        hoverCategory = AddText("Hovered item category", hoverPanel, "", 14,
            regularFont, Muted, TextAnchor.MiddleLeft,
            new Vector2(0f, 1f), new Vector2(0f, 1f),
            new Vector2(12f, -40f), new Vector2(326f, 22f));
        hoverPrice = AddText("Hovered item price", hoverPanel, "", 17, boldFont,
            WarmGold, TextAnchor.MiddleLeft, new Vector2(0f, 1f), new Vector2(0f, 1f),
            new Vector2(12f, -69f), new Vector2(326f, 26f));
        hoverPanel.gameObject.SetActive(false);
    }

    private void BuildCard(RectTransform category, int column, int row, float width)
    {
        RectTransform rect = NewRect("Buy card " + (column + 1) + ":" + (row + 1),
            category, new Vector2(0f, 1f), new Vector2(0f, 1f),
            new Vector2(0f, 1f),
            new Vector2(15f, -50f - row * (CardHeight + CardGap)),
            new Vector2(width, CardHeight));
        Image background = rect.gameObject.AddComponent<Image>();
        background.sprite = cardSprite;
        background.color = White;
        background.raycastTarget = true;

        Button button = rect.gameObject.AddComponent<Button>();
        button.targetGraphic = background;
        ColorBlock colors = button.colors;
        colors.normalColor = White;
        colors.highlightedColor = new Color(1.18f, 1.14f, 1.05f, 1f);
        colors.pressedColor = new Color(0.95f, 0.88f, 0.72f, 1f);
        colors.disabledColor = new Color(0.80f, 0.80f, 0.79f, 1f);
        colors.colorMultiplier = 1f;
        button.colors = colors;
        int selectedColumn = column;
        int selectedRow = row;
        button.onClick.AddListener(() => SelectSlot(selectedColumn, selectedRow));
        EventTrigger hover = rect.gameObject.AddComponent<EventTrigger>();
        EventTrigger.Entry enter = new EventTrigger.Entry();
        enter.eventID = EventTriggerType.PointerEnter;
        enter.callback.AddListener(_ => ShowItemInfo(selectedColumn, selectedRow));
        hover.triggers.Add(enter);
        EventTrigger.Entry leave = new EventTrigger.Entry();
        leave.eventID = EventTriggerType.PointerExit;
        leave.callback.AddListener(_ => HideItemInfo());
        hover.triggers.Add(leave);

        AddText("Card key", rect, (row + 1).ToString(), 12, regularFont,
            Muted, TextAnchor.UpperLeft,
            new Vector2(0f, 1f), new Vector2(0f, 1f),
            new Vector2(7f, -4f), new Vector2(22f, 17f));
        Text name = AddText("Item name", rect, "", 13, boldFont, WarmGoldSoft,
            TextAnchor.UpperRight, new Vector2(1f, 1f), new Vector2(1f, 1f),
            new Vector2(-7f, -4f), new Vector2(width - 34f, 17f));
        name.resizeTextForBestFit = true;
        name.resizeTextMinSize = 10;
        name.resizeTextMaxSize = 13;
        Image icon = AddImage("Item icon", rect, null, WarmGold,
            new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
            new Vector2(-width * 0.28f, -8f), new Vector2(width * 0.38f, 25f));
        icon.preserveAspect = true;
        Text price = AddText("Item price", rect, "", 13, boldFont, WarmGold,
            TextAnchor.LowerRight, new Vector2(1f, 0f), new Vector2(1f, 0f),
            new Vector2(-7f, 3f), new Vector2(75f, 17f));

        RectTransform refund = NewRect("Refund purchase", rect,
            new Vector2(0f, 0f), new Vector2(0f, 0f),
            new Vector2(0f, 0f), new Vector2(7f, 3f), new Vector2(51f, 18f));
        Image refundBackground = refund.gameObject.AddComponent<Image>();
        refundBackground.color = new Color(WarmGold.r, WarmGold.g, WarmGold.b, 0.2f);
        refundBackground.raycastTarget = true;
        Button refundButton = refund.gameObject.AddComponent<Button>();
        refundButton.targetGraphic = refundBackground;
        refundButton.onClick.AddListener(() => RefundSlot(selectedColumn, selectedRow));
        AddText("Refund label", refund, "REFUND", 10, boldFont, WarmGold,
            TextAnchor.MiddleCenter, new Vector2(0f, 0f), new Vector2(0f, 0f),
            Vector2.zero, new Vector2(51f, 18f));
        refund.gameObject.SetActive(false);

        cardViews[column, row] = new CardView
        {
            Root = rect.gameObject, Button = button, Name = name,
            Price = price, Icon = icon, RefundRoot = refund.gameObject
        };
    }

    private void BuildPageControls(RectTransform category, int column, float width)
    {
        RectTransform controls = NewRect("Page controls", category,
            new Vector2(0f, 1f), new Vector2(0f, 1f),
            new Vector2(0f, 1f), new Vector2(15f, -528f),
            new Vector2(width - 30f, 20f));
        pageControls[column] = controls.gameObject;

        Text previous = AddText("Previous page", controls, "<", 17, boldFont,
            WarmGoldSoft, TextAnchor.MiddleCenter,
            new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
            Vector2.zero, new Vector2(24f, 20f));
        previous.raycastTarget = true;
        Button previousButton = previous.gameObject.AddComponent<Button>();
        previousButton.targetGraphic = previous;
        previousButton.onClick.AddListener(() => ChangeCategoryPage(column, -1));
        previousPageButtons[column] = previousButton;

        pageLabels[column] = AddText("Page indicator", controls, "1/2", 12,
            regularFont, Muted, TextAnchor.MiddleCenter,
            new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
            Vector2.zero, new Vector2(60f, 20f));

        Text next = AddText("Next page", controls, ">", 17, boldFont,
            WarmGoldSoft, TextAnchor.MiddleCenter,
            new Vector2(1f, 0.5f), new Vector2(1f, 0.5f),
            Vector2.zero, new Vector2(24f, 20f));
        next.raycastTarget = true;
        Button nextButton = next.gameObject.AddComponent<Button>();
        nextButton.targetGraphic = next;
        nextButton.onClick.AddListener(() => ChangeCategoryPage(column, 1));
        nextPageButtons[column] = nextButton;
    }

    private void BuildNavbar(RectTransform root)
    {
        RectTransform bar = NewRect("Buy menu navigation", root,
            new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
            new Vector2(0.5f, 0f), new Vector2(0f, 0f), new Vector2(1280f, 72f));
        AddPanel("Top rule", bar, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
            Vector2.zero, new Vector2(1280f, 1f), new Color(1f, 1f, 1f, 0.12f));
        string[] actions =
            { "HOLD LEFT CONTROL\nBUY & THROW", "F4  RE-BUY PREVIOUS", "F3  AUTO BUY", "DEL  REFUND ALL", "ESC  BACK" };
        float[] widths = { 285f, 210f, 165f, 195f, 120f };
        float total = 0f;
        for (int i = 0; i < widths.Length; i++) total += widths[i];
        float x = -total * 0.5f;
        for (int i = 0; i < actions.Length; i++)
        {
            float width = widths[i];
            RectTransform action = NewRect(actions[i], bar,
                new Vector2(0.5f, 0.5f), new Vector2(0f, 0.5f),
                new Vector2(0f, 0.5f), new Vector2(x, 0f), new Vector2(width, 55f));
            Text label = AddText("Navigation label", action, actions[i],
                i == 0 ? 14 : 16,
                boldFont, Muted,
                TextAnchor.MiddleCenter, new Vector2(0.5f, 0.5f),
                new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(width, 44f));
            label.raycastTarget = i != 0;
            if (i == 0) donationActionLabel = label;
            if (i != 0)
            {
                Button footerButton = action.gameObject.AddComponent<Button>();
                footerButton.targetGraphic = label;
                int actionIndex = i;
                footerButton.onClick.AddListener(() => InvokeFooterAction(actionIndex));
            }
            x += width;
        }
    }

    private void InvokeFooterAction(int action)
    {
        switch (action)
        {
            case 1: RebuyRequested?.Invoke(); break;
            case 2: AutobuyRequested?.Invoke(); break;
            case 3: RefundAllRequested?.Invoke(); break;
            case 4:
                CloseRequested?.Invoke();
                SetOpen(false);
                break;
        }
    }

    private void ShowItemInfo(int column, int row)
    {
        ItemSpec item = VisibleItem(column, row);
        if (item == null || hoverPanel == null)
        {
            HideItemInfo();
            return;
        }
        hoveredColumn = column;
        hoveredRow = row;
        hoverName.text = item.Name.ToUpperInvariant();
        bool donation = IsDonationPurchase(item);
        hoverCategory.text = donation ? CategoryNames[column] + "  /  BUY + DROP" :
            CategoryNames[column];
        string reason = purchaseBlockReason != null ? purchaseBlockReason(item.Id) : null;
        if (donation && IsPersonalInventoryBlock(reason)) reason = null;
        if (string.IsNullOrEmpty(reason) && itemAvailability != null &&
            !itemAvailability(item.Id)) reason = "MODEL UNAVAILABLE";
        bool canRefund = buyTime > 0f && refundEligibility != null &&
            refundEligibility(item.Id);
        hoverPrice.text = canRefund
            ? "REFUND AVAILABLE  +$" + item.Price.ToString("N0")
            : string.IsNullOrEmpty(reason)
                ? "$" + item.Price.ToString("N0") : reason;
        hoverPrice.color = canRefund ? (isCounterTerrorist ? CtBlue : TGold) : WarmGold;
        hoverPanel.gameObject.SetActive(true);
    }

    private void HideItemInfo()
    {
        hoveredColumn = -1;
        hoveredRow = -1;
        if (hoverPanel != null) hoverPanel.gameObject.SetActive(false);
    }

    private void Refresh()
    {
        if (canvasObject == null) return;
        RefreshDonationAction();
        Color teamColor = isCounterTerrorist ? CtBlue : TGold;
        RefreshCategoryFocus();
        if (teamLabel != null)
        {
            teamLabel.text = isCounterTerrorist ? "COUNTER-TERRORISTS" : "TERRORISTS";
            teamLabel.color = teamColor;
        }
        if (teamMark != null)
        {
            teamMark.sprite = GetIcon(isCounterTerrorist ? "ct_logo" : "t_logo");
            teamMark.preserveAspect = true;
        }
        if (moneyLabel != null) moneyLabel.text = "$" + money.ToString("N0");
        if (timeLabel != null)
        {
            int seconds = Mathf.CeilToInt(buyTime);
            timeLabel.text = (seconds / 60).ToString("00") + ":" +
                (seconds % 60).ToString("00");
        }

        for (int column = 0; column < 5; column++)
        {
            int pageCount = PageCount(column);
            categoryPages[column] = Mathf.Clamp(categoryPages[column], 0, pageCount - 1);
            if (pageControls[column] != null)
            {
                pageControls[column].SetActive(pageCount > 1);
                pageLabels[column].text = (categoryPages[column] + 1) + "/" + pageCount;
                previousPageButtons[column].interactable = categoryPages[column] > 0;
                nextPageButtons[column].interactable = categoryPages[column] + 1 < pageCount;
            }
            for (int row = 0; row < CardsPerCategory; row++)
            {
                CardView card = cardViews[column, row];
                if (card == null) continue;
                ItemSpec item = VisibleItem(column, row);
                card.Root.SetActive(item != null);
                if (item == null) continue;
                bool canBuy = CanBuy(item);
                bool canRefund = buyTime > 0f && refundEligibility != null &&
                    refundEligibility(item.Id);
                card.Button.interactable = canBuy;
                card.RefundRoot.SetActive(canRefund);
                card.Name.text = item.Name.ToUpperInvariant();
                card.Name.color = canBuy ? WarmGoldSoft : Dim;
                card.Price.text = "$" + item.Price.ToString("N0");
                card.Price.color = canBuy ? WarmGold : Dim;
                card.Icon.sprite = GetIcon(item.Icon);
                card.Icon.enabled = card.Icon.sprite != null && !canRefund;
                card.Icon.color = canBuy ? WarmGold : Dim;
            }
        }
        if (hoveredColumn >= 0) ShowItemInfo(hoveredColumn, hoveredRow);
    }

    private void RefreshDonationAction()
    {
        if (donationActionLabel == null) return;
        bool active = donationKeyHeld;
        donationActionLabel.text = "HOLD LEFT CONTROL\nBUY & THROW";
        donationActionLabel.color = active ? (isCounterTerrorist ? CtBlue : TGold) : Muted;
    }

    private Sprite GetIcon(string name)
    {
        Sprite cached;
        if (iconSprites.TryGetValue(name, out cached)) return cached;
        Texture2D texture = Resources.Load<Texture2D>("Hud/Icons/" + name);
        Sprite sprite = texture != null
            ? Sprite.Create(texture, new Rect(0f, 0f, texture.width, texture.height),
                new Vector2(0.5f, 0.5f), 100f, 0u, SpriteMeshType.FullRect)
            : null;
        iconSprites.Add(name, sprite);
        return sprite;
    }

    private static RectTransform NewRect(string name, Transform parent, Vector2 anchorMin,
        Vector2 anchorMax, Vector2 pivot, Vector2 position, Vector2 size)
    {
        GameObject go = new GameObject(name, typeof(RectTransform));
        RectTransform rect = go.GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        rect.anchorMin = anchorMin;
        rect.anchorMax = anchorMax;
        rect.pivot = pivot;
        rect.anchoredPosition = position;
        rect.sizeDelta = size;
        return rect;
    }

    private static RectTransform AddPanel(string name, Transform parent, Vector2 anchor,
        Vector2 pivot, Vector2 position, Vector2 size, Color color)
    {
        RectTransform rect = NewRect(name, parent, anchor, anchor, pivot, position, size);
        Image image = rect.gameObject.AddComponent<Image>();
        image.color = color;
        image.raycastTarget = false;
        return rect;
    }

    private static Image AddImage(string name, Transform parent, Sprite sprite, Color color,
        Vector2 anchor, Vector2 pivot, Vector2 position, Vector2 size)
    {
        RectTransform rect = NewRect(name, parent, anchor, anchor, pivot, position, size);
        Image image = rect.gameObject.AddComponent<Image>();
        image.sprite = sprite;
        image.color = color;
        image.raycastTarget = false;
        return image;
    }

    private static Text AddText(string name, Transform parent, string value, int fontSize,
        Font font, Color color, TextAnchor alignment, Vector2 anchor, Vector2 pivot,
        Vector2 position, Vector2 size)
    {
        RectTransform rect = NewRect(name, parent, anchor, anchor, pivot, position, size);
        Text label = rect.gameObject.AddComponent<Text>();
        label.text = value;
        label.font = font;
        label.fontSize = fontSize;
        label.fontStyle = FontStyle.Normal;
        label.color = color;
        label.alignment = alignment;
        label.supportRichText = false;
        label.raycastTarget = false;
        return label;
    }

    private static Sprite MakeCardSprite()
    {
        const int width = 128;
        const int height = 64;
        Texture2D texture = new Texture2D(width, height, TextureFormat.RGBA32, false);
        texture.wrapMode = TextureWrapMode.Clamp;
        texture.filterMode = FilterMode.Bilinear;
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                bool edge = x == 0 || x == width - 1 || y == 0 || y == height - 1;
                float shade = Mathf.Lerp(0.115f, 0.145f, y / (height - 1f));
                if (y == height - 2) shade += 0.014f;
                texture.SetPixel(x, y, edge
                    ? new Color(0.24f, 0.25f, 0.25f, 0.98f)
                    : new Color(shade, shade * 1.04f, shade * 1.06f, 0.98f));
            }
        }
        texture.Apply(false, true);
        return Sprite.Create(texture, new Rect(0f, 0f, width, height), new Vector2(0.5f, 0.5f));
    }

    private void OnDestroy()
    {
        foreach (Sprite sprite in iconSprites.Values)
        {
            if (sprite != null) Destroy(sprite);
        }
        if (cardSprite != null)
        {
            Destroy(cardSprite.texture);
            Destroy(cardSprite);
        }
    }
}
