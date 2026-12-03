using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Procedural, screen-space crosshair geometry. All dimensions are in the HUD's
/// 1920 x 1080 CanvasScaler reference units, snapped to physical pixels. Gap
/// is measured from center to the fill's inner edge; outline grows outwards.
/// This component owns visuals only and never reads or changes gameplay state.
/// </summary>
[DisallowMultipleComponent]
public sealed class CrosshairRenderer : MonoBehaviour
{
    private sealed class Part
    {
        public RectTransform Border;
        public RectTransform Fill;
        public Image BorderImage;
        public Image FillImage;
    }

    // Left, right, top, bottom. The order is shared by all three groups.
    private readonly Part[] inner = new Part[4];
    private readonly Part[] hybrid = new Part[4];
    private readonly Part[] shotgun = new Part[4];
    private Part dot;
    private RectTransform geometry;
    private Canvas canvas;

    public void Initialize(RectTransform host)
    {
        if (geometry != null || host == null) return;
        canvas = host.GetComponentInParent<Canvas>();
        GameObject root = new GameObject("Crosshair geometry", typeof(RectTransform));
        geometry = root.GetComponent<RectTransform>();
        geometry.SetParent(host, false);
        geometry.anchorMin = geometry.anchorMax = new Vector2(0.5f, 0.5f);
        geometry.pivot = new Vector2(0.5f, 0.5f);
        geometry.anchoredPosition = Vector2.zero;
        geometry.sizeDelta = Vector2.zero;

        BuildGroup(inner, "Inner");
        dot = BuildPart("Center dot");
        BuildGroup(hybrid, "Hybrid");
        BuildGroup(shotgun, "Shotgun");
        // Draw arm fills above arm outlines. When a signed gap makes arms
        // overlap, a later arm's outline must not stripe an earlier arm's fill.
        RaiseFills(inner);
        RaiseFills(hybrid);
        RaiseFills(shotgun);
        // The optional center dot is a distinct marker; keep its own outline
        // visible even when negative-gap arms cross beneath it.
        dot.Border.SetAsLastSibling();
        dot.Fill.SetAsLastSibling();
    }

    public void Apply(CrosshairSettings settings, float expansionUiUnits,
        Vector2 centerOffsetUiUnits, bool visible = true,
        float shotgunExpansionUiUnits = 0f)
    {
        if (geometry == null || settings == null) return;
        if (geometry.gameObject.activeSelf != visible) geometry.gameObject.SetActive(visible);
        if (!visible) return;

        float scale = canvas != null && canvas.rootCanvas != null
            ? Mathf.Max(canvas.rootCanvas.scaleFactor, 0.01f) : 1f;
        Vector2 snappedOffset = new Vector2(Snap(centerOffsetUiUnits.x, scale),
            Snap(centerOffsetUiUnits.y, scale));
        if (geometry.anchoredPosition != snappedOffset)
            geometry.anchoredPosition = snappedOffset;

        float length = VisibleSize(settings.Length, scale);
        float thickness = VisibleSize(settings.Thickness, scale);
        float gap = Snap(settings.Gap, scale);
        float outline = settings.Outline && settings.OutlineThickness > 0f
            ? VisibleSize(settings.OutlineThickness, scale) : 0f;
        float expansion = Mathf.Max(0f, expansionUiUnits);
        Color fill = settings.Color;
        fill.a = Mathf.Clamp01(fill.a * settings.Opacity);
        Color border = settings.OutlineColor;
        border.a = outline > 0f ? Mathf.Clamp01(border.a * settings.Opacity) : 0f;

        float innerGap = settings.Mode == CrosshairMode.Dynamic
            ? gap + expansion : gap;
        LayoutGroup(inner, innerGap, length, thickness, outline,
            fill, border, settings.TShape, true, scale);
        SetPart(dot, Vector2.zero,
            new Vector2(VisibleSize(settings.DotSize, scale),
                VisibleSize(settings.DotSize, scale)),
            outline, fill, border, settings.CenterDot, scale);

        bool showHybrid = settings.Mode == CrosshairMode.Hybrid;
        float hybridGap = gap + length + 4f + expansion;
        LayoutGroup(hybrid, hybridGap,
            VisibleSize(settings.HybridOuterLength, scale),
            VisibleSize(settings.HybridOuterThickness, scale),
            outline, fill, border, settings.TShape, showHybrid, scale);

        bool showShotgun = settings.ShotgunSpreadIndicator &&
            shotgunExpansionUiUnits > 0f;
        float shotgunGap = gap + length + 8f +
            Mathf.Max(0f, shotgunExpansionUiUnits);
        LayoutGroup(shotgun, shotgunGap,
            VisibleSize(settings.HybridOuterLength, scale),
            VisibleSize(settings.HybridOuterThickness, scale),
            outline, fill, border, settings.TShape, showShotgun, scale);
    }

    private void BuildGroup(Part[] group, string prefix)
    {
        group[0] = BuildPart(prefix + " left");
        group[1] = BuildPart(prefix + " right");
        group[2] = BuildPart(prefix + " top");
        group[3] = BuildPart(prefix + " bottom");
    }

    private Part BuildPart(string name)
    {
        GameObject borderObject = new GameObject(name,
            typeof(RectTransform), typeof(Image));
        RectTransform borderRect = borderObject.GetComponent<RectTransform>();
        borderRect.SetParent(geometry, false);
        borderRect.anchorMin = borderRect.anchorMax = new Vector2(0.5f, 0.5f);
        borderRect.pivot = new Vector2(0.5f, 0.5f);
        Image borderImage = borderObject.GetComponent<Image>();
        borderImage.raycastTarget = false;

        GameObject fillObject = new GameObject(name + " fill",
            typeof(RectTransform), typeof(Image));
        RectTransform fillRect = fillObject.GetComponent<RectTransform>();
        fillRect.SetParent(geometry, false);
        fillRect.anchorMin = fillRect.anchorMax = new Vector2(0.5f, 0.5f);
        fillRect.pivot = new Vector2(0.5f, 0.5f);
        fillRect.anchoredPosition = Vector2.zero;
        Image fillImage = fillObject.GetComponent<Image>();
        fillImage.raycastTarget = false;
        return new Part
        {
            Border = borderRect,
            Fill = fillRect,
            BorderImage = borderImage,
            FillImage = fillImage
        };
    }

    private static void RaiseFills(Part[] group)
    {
        for (int i = 0; i < group.Length; i++)
            group[i].Fill.SetAsLastSibling();
    }

    private static void LayoutGroup(Part[] group, float gap, float length,
        float thickness, float outline, Color fill, Color border,
        bool tShape, bool visible, float scale)
    {
        float center = gap + length * 0.5f;
        Vector2 horizontal = new Vector2(length, thickness);
        Vector2 vertical = new Vector2(thickness, length);
        SetPart(group[0], new Vector2(-center, 0f), horizontal,
            outline, fill, border, visible, scale);
        SetPart(group[1], new Vector2(center, 0f), horizontal,
            outline, fill, border, visible, scale);
        SetPart(group[2], new Vector2(0f, center), vertical,
            outline, fill, border, visible && !tShape, scale);
        SetPart(group[3], new Vector2(0f, -center), vertical,
            outline, fill, border, visible, scale);
    }

    private static void SetPart(Part part, Vector2 position, Vector2 fillSize,
        float outline, Color fill, Color border, bool visible, float scale)
    {
        if (part.Border.gameObject.activeSelf != visible)
            part.Border.gameObject.SetActive(visible);
        if (part.Fill.gameObject.activeSelf != visible)
            part.Fill.gameObject.SetActive(visible);
        if (!visible) return;
        position.x = Snap(position.x, scale);
        position.y = Snap(position.y, scale);
        Vector2 borderSize = fillSize + Vector2.one * (2f * outline);
        if (part.Border.anchoredPosition != position)
            part.Border.anchoredPosition = position;
        if (part.Fill.anchoredPosition != position)
            part.Fill.anchoredPosition = position;
        if (part.Border.sizeDelta != borderSize)
            part.Border.sizeDelta = borderSize;
        if (part.Fill.sizeDelta != fillSize)
            part.Fill.sizeDelta = fillSize;
        if (part.BorderImage.color != border)
            part.BorderImage.color = border;
        if (part.FillImage.color != fill)
            part.FillImage.color = fill;
    }

    private static float Snap(float value, float scale)
    {
        return Mathf.Round(value * scale) / scale;
    }

    private static float VisibleSize(float value, float scale)
    {
        return Mathf.Max(1f / scale, Snap(Mathf.Max(0f, value), scale));
    }
}
