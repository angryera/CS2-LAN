using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// Data supplied by a match system when one is available. A negative number
/// means that the corresponding match statistic is unknown or unavailable.
/// </summary>
public sealed class Cs2ScoreboardData
{
    public string Mode = "FREE ROAM";
    public string Map = "";
    public string ElapsedTime = "";
    public string CounterTerroristName = "COUNTER-TERRORISTS";
    public string TerroristName = "TERRORISTS";
    public int CounterTerroristScore = -1;
    public int TerroristScore = -1;
    public readonly List<Cs2ScoreboardPlayer> Players = new List<Cs2ScoreboardPlayer>();

    public static Cs2ScoreboardData CreateViewerData()
    {
        Cs2ScoreboardData data = new Cs2ScoreboardData();
        data.Map = SceneManager.GetActiveScene().name;
        data.Players.Add(new Cs2ScoreboardPlayer
        {
            Name = "LOCAL PLAYER",
            Team = Cs2ScoreboardTeam.Spectator,
            IsLocalPlayer = true
        });
        return data;
    }
}

public enum Cs2ScoreboardTeam
{
    CounterTerrorists,
    Terrorists,
    Spectator
}

public sealed class Cs2ScoreboardPlayer
{
    public string Name = "";
    public Cs2ScoreboardTeam Team = Cs2ScoreboardTeam.Spectator;
    public bool IsLocalPlayer;
    public bool IsAlive = true;
    public Texture2D Avatar;
    public int Ping = -1;
    public int Money = -1;
    public int Kills = -1;
    public int Deaths = -1;
    public int Assists = -1;
    public int HeadshotPercent = -1;
    public int Damage = -1;
}

/// <summary>
/// Panorama-inspired scoreboard view. Input is owned by the game UI controller;
/// this component only presents the supplied data.
/// </summary>
[DisallowMultipleComponent]
public sealed class Cs2Scoreboard : MonoBehaviour
{
    private const float PanelWidth = 1036f;
    private const float TableWidth = 988f;
    private const float TableX = 24f;
    private const float HeaderHeight = 82f;
    private const float TeamHeaderHeight = 52f;
    private const float LabelHeight = 24f;
    private const float RowHeight = 31f;
    private const float TeamMinHeight = 62f;
    private const float TeamMaxHeight = 310f;
    private const float TeamSpacerHeight = 14f;
    private const float FooterHeight = 42f;

    private static readonly Color PanelColor = new Color(0.025f, 0.033f, 0.036f, 0.96f);
    private static readonly Color HeaderColor = new Color(0.70f, 0.74f, 0.73f, 1f);
    private static readonly Color White = new Color(0.95f, 0.95f, 0.91f, 1f);
    private static readonly Color Muted = new Color(0.53f, 0.57f, 0.57f, 1f);
    private static readonly Color CtColor = new Color(0.59f, 0.78f, 0.98f, 1f);
    private static readonly Color TColor = new Color(0.93f, 0.76f, 0.38f, 1f);

    private GameObject canvasObject;
    private RectTransform panel;
    private RectTransform ctTable;
    private RectTransform tTable;
    private RectTransform spectatorTable;
    private RectTransform ctLabels;
    private RectTransform tLabels;
    private RectTransform ctInfo;
    private RectTransform tInfo;
    private RectTransform spectatorHeader;
    private RectTransform footer;
    private Text modeMapText;
    private Text elapsedText;
    private Text closeHintText;
    private Text ctScoreText;
    private Text tScoreText;
    private Text ctNameText;
    private Text tNameText;
    private Text ctCountText;
    private Text tCountText;
    private Font regularFont;
    private Font boldFont;
    private Sprite roundedSprite;
    private Texture2D roundedTexture;
    private readonly List<GameObject> rowObjects = new List<GameObject>();
    private Cs2ScoreboardData data;

    public bool IsOpen { get; private set; }

    private void Awake()
    {
        regularFont = Resources.Load<Font>("Hud/Fonts/Barlow-Regular");
        boldFont = Resources.Load<Font>("Hud/Fonts/Barlow-Semibold");
        if (regularFont == null) regularFont = Resources.GetBuiltinResource<Font>("Arial.ttf");
        if (boldFont == null) boldFont = regularFont;

        roundedSprite = CreateRoundedSprite(out roundedTexture);
        BuildCanvas();
        SetData(Cs2ScoreboardData.CreateViewerData());
        SetOpen(false);
    }

    public void SetOpen(bool open)
    {
        IsOpen = open;
        if (canvasObject != null) canvasObject.SetActive(open);
    }

    public void SetPauseContext(bool paused)
    {
        if (closeHintText == null) return;
        string hint = paused ? "ESC   RESUME GAME" : "RELEASE TAB   CLOSE SCOREBOARD";
        if (closeHintText.text != hint) closeHintText.text = hint;
    }

    public void SetData(Cs2ScoreboardData nextData)
    {
        data = nextData ?? Cs2ScoreboardData.CreateViewerData();
        if (panel == null) return;

        string map = string.IsNullOrEmpty(data.Map) ? SceneManager.GetActiveScene().name : data.Map;
        map = DisplayMapName(map);
        string mode = string.IsNullOrEmpty(data.Mode) ? "FREE ROAM" : data.Mode;
        modeMapText.text = mode.ToUpperInvariant() + "   /   " + map;
        bool hasElapsedTime = !string.IsNullOrEmpty(data.ElapsedTime);
        elapsedText.text = hasElapsedTime ? data.ElapsedTime : "—";
        elapsedText.color = hasElapsedTime ? HeaderColor : Muted;
        ctScoreText.text = ScoreText(data.CounterTerroristScore);
        tScoreText.text = ScoreText(data.TerroristScore);
        // Scores only exist once a match supplies them. Keep the placeholder
        // legible without suggesting either team has actually scored.
        ctScoreText.color = data.CounterTerroristScore < 0 ? Muted : CtColor;
        tScoreText.color = data.TerroristScore < 0 ? Muted : TColor;
        ctNameText.text = string.IsNullOrEmpty(data.CounterTerroristName)
            ? "COUNTER-TERRORISTS" : TeamName(data.CounterTerroristName);
        tNameText.text = string.IsNullOrEmpty(data.TerroristName)
            ? "TERRORISTS" : TeamName(data.TerroristName);

        List<Cs2ScoreboardPlayer> ctPlayers = new List<Cs2ScoreboardPlayer>();
        List<Cs2ScoreboardPlayer> tPlayers = new List<Cs2ScoreboardPlayer>();
        List<Cs2ScoreboardPlayer> spectators = new List<Cs2ScoreboardPlayer>();
        foreach (Cs2ScoreboardPlayer player in data.Players)
        {
            if (player == null) continue;
            switch (player.Team)
            {
                case Cs2ScoreboardTeam.CounterTerrorists: ctPlayers.Add(player); break;
                case Cs2ScoreboardTeam.Terrorists: tPlayers.Add(player); break;
                default: spectators.Add(player); break;
            }
        }
        ctCountText.text = CountText(ctPlayers.Count);
        tCountText.text = CountText(tPlayers.Count);

        float ctHeight = Mathf.Clamp(ctPlayers.Count * RowHeight, TeamMinHeight, TeamMaxHeight);
        float tHeight = Mathf.Clamp(tPlayers.Count * RowHeight, TeamMinHeight, TeamMaxHeight);
        float spectatorHeight = spectators.Count > 0 ? 28f + spectators.Count * RowHeight : 0f;
        float ctHeaderY = HeaderHeight;
        float ctLabelsY = ctHeaderY + TeamHeaderHeight;
        float ctY = ctLabelsY + LabelHeight;
        float tHeaderY = ctY + ctHeight + TeamSpacerHeight;
        float tLabelsY = tHeaderY + TeamHeaderHeight;
        float tY = tLabelsY + LabelHeight;
        float spectatorY = tY + tHeight + TeamSpacerHeight;
        float footerY = spectatorY + spectatorHeight;
        float panelHeight = footerY + FooterHeight + 18f;

        panel.sizeDelta = new Vector2(PanelWidth, panelHeight);
        SetTopLeft(ctInfo, TableX, ctHeaderY, TableWidth, TeamHeaderHeight);
        SetTopLeft(ctLabels, TableX, ctLabelsY, TableWidth, LabelHeight);
        SetTopLeft(ctTable, TableX, ctY, TableWidth, ctHeight);
        SetTopLeft(tInfo, TableX, tHeaderY, TableWidth, TeamHeaderHeight);
        SetTopLeft(tLabels, TableX, tLabelsY, TableWidth, LabelHeight);
        SetTopLeft(tTable, TableX, tY, TableWidth, tHeight);
        SetTopLeft(spectatorHeader, TableX, spectatorY, TableWidth, 28f);
        spectatorHeader.gameObject.SetActive(spectators.Count > 0);
        SetTopLeft(spectatorTable, TableX, spectatorY + 28f, TableWidth,
            Mathf.Max(0f, spectatorHeight - 28f));
        spectatorTable.gameObject.SetActive(spectators.Count > 0);
        SetTopLeft(footer, TableX, footerY, TableWidth, FooterHeight);

        ClearRows();
        BuildRows(ctTable, ctPlayers, CtColor, false);
        BuildRows(tTable, tPlayers, TColor, false);
        BuildRows(spectatorTable, spectators, White, true);
    }

    private void BuildCanvas()
    {
        canvasObject = new GameObject("CS2 Scoreboard", typeof(RectTransform),
            typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        canvasObject.transform.SetParent(transform, false);
        Canvas canvas = canvasObject.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 205;
        CanvasScaler scaler = canvasObject.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 0.5f;
        canvasObject.GetComponent<GraphicRaycaster>().enabled = false;

        RectTransform shade = NewRect("Scoreboard screen shade", canvasObject.transform);
        shade.anchorMin = Vector2.zero;
        shade.anchorMax = Vector2.one;
        shade.offsetMin = shade.offsetMax = Vector2.zero;
        Image shadeImage = shade.gameObject.AddComponent<Image>();
        shadeImage.color = new Color(0.005f, 0.01f, 0.012f, 0.38f);
        shadeImage.raycastTarget = false;

        panel = NewRect("Scoreboard panel", canvasObject.transform);
        panel.anchorMin = panel.anchorMax = new Vector2(0.5f, 0.5f);
        panel.pivot = new Vector2(0.5f, 0.5f);
        panel.anchoredPosition = new Vector2(0f, -12f);
        panel.sizeDelta = new Vector2(PanelWidth, 500f);
        Image background = panel.gameObject.AddComponent<Image>();
        background.sprite = roundedSprite;
        background.type = Image.Type.Sliced;
        background.color = PanelColor;
        background.raycastTarget = false;

        AddColor(panel, "Header surface", 0f, 0f, PanelWidth, HeaderHeight,
            new Color(0.055f, 0.067f, 0.069f, 0.98f));
        AddColor(panel, "Header accent", 0f, 0f, PanelWidth, 3f,
            new Color(TColor.r, TColor.g, TColor.b, 0.9f));
        NewText("Scoreboard eyebrow", panel, "SCOREBOARD", 12, boldFont,
            TColor, TextAnchor.MiddleLeft, 26f, 14f, 240f, 18f);
        modeMapText = NewText("Mode and map", panel, "", 23, boldFont,
            White, TextAnchor.MiddleLeft, 26f, 33f, 750f, 35f);
        NewText("Elapsed label", panel, "MATCH TIME", 11, boldFont,
            Muted, TextAnchor.MiddleRight, 790f, 17f, 220f, 17f);
        elapsedText = NewText("Elapsed map time", panel, "", 22, boldFont,
            HeaderColor, TextAnchor.MiddleRight, 790f, 36f, 220f, 29f);

        BuildColumnLabels();
        ctTable = NewRect("Counter-Terrorist players", panel);
        tTable = NewRect("Terrorist players", panel);
        spectatorTable = NewRect("Spectator players", panel);
        ctInfo = BuildTeamInfo("Counter-Terrorist score", "ct_logo", CtColor,
            out ctScoreText, out ctNameText, out ctCountText);
        tInfo = BuildTeamInfo("Terrorist score", "t_logo", TColor,
            out tScoreText, out tNameText, out tCountText);
        spectatorHeader = NewRect("Spectator heading", panel);
        AddColor(spectatorHeader, "Spectator header surface", 0f, 0f,
            TableWidth, 28f, new Color(0.07f, 0.077f, 0.077f, 0.9f));
        NewText("Spectators", spectatorHeader, "SPECTATORS", 14, boldFont,
            HeaderColor, TextAnchor.MiddleLeft, 16f, 0f, 350f, 28f);
        footer = NewRect("Scoreboard footer", panel);
        AddColor(footer, "Footer rule", 0f, 10f, TableWidth, 1f,
            new Color(1f, 1f, 1f, 0.11f));
        closeHintText = NewText("Scoreboard close hint", footer,
            "RELEASE TAB   CLOSE SCOREBOARD", 12,
            boldFont, Muted, TextAnchor.MiddleRight,
            656f, 14f, 332f, 24f);
    }

    private void BuildColumnLabels()
    {
        ctLabels = NewRect("Counter-Terrorist column labels", panel);
        tLabels = NewRect("Terrorist column labels", panel);
        PopulateColumnLabels(ctLabels);
        PopulateColumnLabels(tLabels);
    }

    private void PopulateColumnLabels(RectTransform labels)
    {
        AddColor(labels, "Column heading surface", 0f, 0f, TableWidth,
            LabelHeight, new Color(0.10f, 0.115f, 0.117f, 0.96f));
        AddColumnLabel(labels, "PING", 10f, 52f);
        AddColumnLabel(labels, "PLAYER", 124f, 386f);
        AddColumnLabel(labels, "$", 522f, 88f);
        AddColumnLabel(labels, "K", 610f, 52f);
        AddColumnLabel(labels, "D", 662f, 52f);
        AddColumnLabel(labels, "A", 714f, 52f);
        AddColumnLabel(labels, "HS%", 766f, 80f);
        AddColumnLabel(labels, "DMG", 846f, 80f);
    }

    private void AddColumnLabel(RectTransform parent, string value, float x, float width)
    {
        NewText(value + " label", parent, value, 12, boldFont, HeaderColor,
            value == "PLAYER" ? TextAnchor.MiddleLeft : TextAnchor.MiddleCenter,
            x, 0f, width, LabelHeight);
    }

    private RectTransform BuildTeamInfo(string name, string logoName, Color color,
        out Text score, out Text teamName, out Text count)
    {
        RectTransform info = NewRect(name, panel);
        AddColor(info, "Team bar", 0f, 0f, TableWidth, TeamHeaderHeight,
            new Color(color.r * 0.15f, color.g * 0.15f, color.b * 0.15f, 0.98f));
        AddColor(info, "Team identity stripe", 0f, 0f, 4f, TeamHeaderHeight,
            color);
        Texture2D logo = Resources.Load<Texture2D>("Hud/Icons/" + logoName);
        if (logo != null)
        {
            RectTransform logoRect = NewRect("Team logo", info);
            SetTopLeft(logoRect, 14f, 7f, 38f, 38f);
            RawImage logoImage = logoRect.gameObject.AddComponent<RawImage>();
            logoImage.texture = logo;
            logoImage.color = color;
            logoImage.raycastTarget = false;
        }
        teamName = NewText("Team name", info, "", 22, boldFont, White,
            TextAnchor.MiddleLeft, 64f, 4f, 640f, 29f);
        teamName.resizeTextForBestFit = true;
        teamName.resizeTextMinSize = 16;
        teamName.resizeTextMaxSize = 22;
        count = NewText("Player count", info, "", 12, boldFont,
            color, TextAnchor.MiddleLeft, 65f, 30f, 420f, 18f);
        AddColor(info, "Score well", 890f, 0f, 98f, TeamHeaderHeight,
            new Color(0f, 0f, 0f, 0.16f));
        score = NewText("Score", info, "—", 37, boldFont, color,
            TextAnchor.MiddleCenter, 890f, 0f, 98f, TeamHeaderHeight);
        return info;
    }

    private void BuildRows(RectTransform table, List<Cs2ScoreboardPlayer> players,
        Color teamColor, bool spectator)
    {
        if (players.Count == 0 && !spectator)
        {
            RectTransform empty = NewRect("Empty team", table);
            SetTopLeft(empty, 0f, 0f, TableWidth, TeamMinHeight);
            rowObjects.Add(empty.gameObject);
            AddColor(empty, "Empty row surface", 0f, 0f, TableWidth,
                TeamMinHeight, new Color(1f, 1f, 1f, 0.025f));
            NewText("Empty team message", empty, "AWAITING PLAYERS", 14,
                regularFont, Muted, TextAnchor.MiddleCenter, 0f, 0f,
                TableWidth, TeamMinHeight);
            return;
        }

        for (int index = 0; index < players.Count; index++)
        {
            Cs2ScoreboardPlayer player = players[index];
            bool eliminated = !spectator && !player.IsAlive;
            RectTransform row = NewRect("Player row " + (index + 1), table);
            SetTopLeft(row, 0f, index * RowHeight, TableWidth, 29f);
            rowObjects.Add(row.gameObject);
            Color rowColor = index % 2 == 0
                ? new Color(0.075f, 0.085f, 0.086f, 0.94f)
                : new Color(0.055f, 0.064f, 0.066f, 0.94f);
            if (player.IsLocalPlayer)
                rowColor = new Color(teamColor.r * 0.25f, teamColor.g * 0.25f,
                    teamColor.b * 0.25f, 0.98f);
            if (eliminated)
                rowColor = new Color(rowColor.r * 0.65f, rowColor.g * 0.65f,
                    rowColor.b * 0.65f, rowColor.a);
            AddColor(row, "Player row surface", 0f, 0f, TableWidth, 29f, rowColor);
            if (player.IsLocalPlayer)
                AddColor(row, "Local player marker", 0f, 0f, 3f, 29f,
                    teamColor);

            if (player.Avatar != null)
            {
                RectTransform avatarRect = NewRect("Avatar", row);
                SetTopLeft(avatarRect, 78f, 2f, 25f, 25f);
                RawImage avatar = avatarRect.gameObject.AddComponent<RawImage>();
                avatar.texture = player.Avatar;
                avatar.color = eliminated
                    ? new Color(0.55f, 0.57f, 0.57f, 1f) : Color.white;
                avatar.raycastTarget = false;
            }
            else
            {
                AddColor(row, "Avatar placeholder", 78f, 2f, 25f, 25f,
                    new Color(teamColor.r * (eliminated ? 0.17f : 0.33f),
                        teamColor.g * (eliminated ? 0.17f : 0.33f),
                        teamColor.b * (eliminated ? 0.17f : 0.33f), 1f));
                string initial = string.IsNullOrEmpty(player.Name) ? "?"
                    : player.Name.Substring(0, 1).ToUpperInvariant();
                NewText("Avatar initial", row, initial, 13, boldFont,
                    eliminated ? Muted : White,
                    TextAnchor.MiddleCenter, 78f, 2f, 25f, 25f);
            }

            if (eliminated)
                NewText("Eliminated player marker", row, "×", 19, boldFont,
                    new Color(0.86f, 0.43f, 0.41f, 1f),
                    TextAnchor.MiddleCenter, 105f, 0f, 18f, 29f);

            Text playerName = NewText("Player name", row, player.Name ?? "", 17, boldFont,
                eliminated ? Muted : player.IsLocalPlayer ? White : HeaderColor,
                TextAnchor.MiddleLeft, 124f, 0f,
                player.IsLocalPlayer ? 320f : 380f, 29f);
            playerName.resizeTextForBestFit = true;
            playerName.resizeTextMinSize = 12;
            playerName.resizeTextMaxSize = 17;
            if (player.IsLocalPlayer)
                NewText("Local player tag", row, "YOU", 11, boldFont,
                    teamColor, TextAnchor.MiddleCenter, 457f, 0f, 42f, 29f);
            AddValue(row, "Ping", player.Ping, 10f, 52f, Muted);
            if (!spectator)
            {
                AddValue(row, "Money", player.Money, 522f, 88f, teamColor, "$", true);
                AddValue(row, "Kills", player.Kills, 610f, 52f, White);
                AddValue(row, "Deaths", player.Deaths, 662f, 52f, White);
                AddValue(row, "Assists", player.Assists, 714f, 52f, White);
                AddValue(row, "Headshot percentage", player.HeadshotPercent,
                    766f, 80f, HeaderColor, "%");
                AddValue(row, "Damage", player.Damage, 846f, 80f, HeaderColor);
            }
        }
    }

    private void AddValue(RectTransform row, string name, int value, float x,
        float width, Color color, string suffix = "", bool prefix = false)
    {
        if (value < 0) return;
        string text = prefix ? suffix + value : value + suffix;
        NewText(name, row, text, 16, regularFont, color,
            TextAnchor.MiddleCenter, x, 0f, width, 29f);
    }

    private static Image AddColor(RectTransform parent, string name, float x,
        float y, float width, float height, Color color)
    {
        RectTransform rect = NewRect(name, parent);
        SetTopLeft(rect, x, y, width, height);
        Image image = rect.gameObject.AddComponent<Image>();
        image.color = color;
        image.raycastTarget = false;
        return image;
    }

    private void ClearRows()
    {
        foreach (GameObject row in rowObjects)
        {
            if (row == null) continue;
            row.SetActive(false);
            Destroy(row);
        }
        rowObjects.Clear();
    }

    private static string ScoreText(int score)
    {
        return score < 0 ? "—" : score.ToString();
    }

    private static string CountText(int count)
    {
        return count + (count == 1 ? " PLAYER" : " PLAYERS");
    }

    private static string TeamName(string name)
    {
        return name.ToUpperInvariant();
    }

    private static string DisplayMapName(string map)
    {
        switch (map.ToLowerInvariant())
        {
            case "de_dust2": return "DUST II";
            case "de_inferno": return "INFERNO";
            case "de_nuke": return "NUKE";
            case "fy_2000": return "$2000$";
            default: return map.Replace('_', ' ').ToUpperInvariant();
        }
    }

    private static RectTransform NewRect(string name, Transform parent)
    {
        GameObject gameObject = new GameObject(name, typeof(RectTransform));
        RectTransform rect = gameObject.GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        rect.anchorMin = rect.anchorMax = new Vector2(0f, 1f);
        rect.pivot = new Vector2(0f, 1f);
        return rect;
    }

    private static Text NewText(string name, Transform parent, string value,
        int size, Font font, Color color, TextAnchor alignment, float x, float y,
        float width, float height)
    {
        RectTransform rect = NewRect(name, parent);
        SetTopLeft(rect, x, y, width, height);
        Text label = rect.gameObject.AddComponent<Text>();
        label.font = font;
        label.fontSize = size;
        label.color = color;
        label.alignment = alignment;
        label.text = value;
        label.raycastTarget = false;
        label.supportRichText = false;
        label.horizontalOverflow = HorizontalWrapMode.Wrap;
        label.verticalOverflow = VerticalWrapMode.Truncate;
        return label;
    }

    private static void SetTopLeft(RectTransform rect, float x, float y,
        float width, float height)
    {
        rect.anchorMin = rect.anchorMax = new Vector2(0f, 1f);
        rect.pivot = new Vector2(0f, 1f);
        rect.anchoredPosition = new Vector2(x, -y);
        rect.sizeDelta = new Vector2(width, height);
    }

    private static Sprite CreateRoundedSprite(out Texture2D texture)
    {
        const int size = 24;
        const float radius = 5f;
        texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
        texture.name = "Scoreboard rounded panel";
        texture.wrapMode = TextureWrapMode.Clamp;
        Color32[] pixels = new Color32[size * size];
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float cornerX = Mathf.Max(0f, Mathf.Abs(x + 0.5f - size * 0.5f) - (size * 0.5f - radius));
            float cornerY = Mathf.Max(0f, Mathf.Abs(y + 0.5f - size * 0.5f) - (size * 0.5f - radius));
            float alpha = Mathf.Clamp01(radius + 0.5f - Mathf.Sqrt(cornerX * cornerX + cornerY * cornerY));
            pixels[y * size + x] = new Color32(255, 255, 255, (byte)(255f * alpha));
        }
        texture.SetPixels32(pixels);
        texture.Apply();
        return Sprite.Create(texture, new Rect(0f, 0f, size, size),
            new Vector2(0.5f, 0.5f), 100f, 0u, SpriteMeshType.FullRect,
            new Vector4(6f, 6f, 6f, 6f));
    }

    private void OnDestroy()
    {
        if (canvasObject != null) Destroy(canvasObject);
        if (roundedSprite != null) Destroy(roundedSprite);
        if (roundedTexture != null) Destroy(roundedTexture);
    }
}
