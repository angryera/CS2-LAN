using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>Screen-space labels projected from living world avatars.</summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(FirstPersonViewer))]
[DefaultExecutionOrder(200)]
public sealed class Cs2PlayerOverhead : MonoBehaviour
{
    private const float ScanInterval = 0.25f;
    private const float MaximumDistance = 100f;
    private static readonly Color CtColor = new Color32(156, 206, 244, 255);
    private static readonly Color TColor = new Color32(242, 206, 119, 255);

    private sealed class Label
    {
        public RectTransform Root;
        public CanvasGroup Group;
        public Text Name;
        public Text Health;
        public RectTransform Equipment;
        public RawImage Weapon;
        public readonly RawImage[] Grenades = new RawImage[4];
    }

    private readonly Dictionary<Cs2Bot, Label> labels = new Dictionary<Cs2Bot, Label>();
    private readonly HashSet<Cs2Bot> seen = new HashSet<Cs2Bot>();
    private readonly List<Cs2Bot> expired = new List<Cs2Bot>();
    private readonly Dictionary<string, Texture2D> iconCache =
        new Dictionary<string, Texture2D>();
    private FirstPersonViewer viewer;
    private Cs2LocalMatch match;
    private Cs2Scope scope;
    private Camera worldCamera;
    private Canvas canvas;
    private RectTransform canvasRect;
    private Font font;
    private float nextScan;

    private void Awake()
    {
        viewer = GetComponent<FirstPersonViewer>();
        match = GetComponent<Cs2LocalMatch>();
        scope = GetComponent<Cs2Scope>();
        worldCamera = viewer != null ? viewer.ViewCamera : null;
        font = Resources.Load<Font>("Hud/Fonts/Barlow-Semibold");
        if (font == null) font = Resources.GetBuiltinResource<Font>("Arial.ttf");
        GameObject root = new GameObject("Player overhead labels", typeof(RectTransform),
            typeof(Canvas), typeof(CanvasScaler));
        root.transform.SetParent(transform, false);
        canvas = root.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 95;
        CanvasScaler scaler = root.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 0.5f;
        canvasRect = root.GetComponent<RectTransform>();
    }

    private void LateUpdate()
    {
        if (worldCamera == null && viewer != null)
            worldCamera = viewer.ViewCamera;
        if (worldCamera == null || match == null) return;
        if (scope == null) scope = GetComponent<Cs2Scope>();
        float currentFov = Mathf.Clamp(worldCamera.fieldOfView, 1f,
            FirstPersonViewer.Cs2VerticalFieldOfView);
        float apparentDistanceFactor = Mathf.Tan(currentFov * Mathf.Deg2Rad * 0.5f) /
            Mathf.Tan(FirstPersonViewer.Cs2VerticalFieldOfView * Mathf.Deg2Rad * 0.5f);
        bool sniperScope = scope != null && scope.OverlayVisible &&
            scope.Style == Cs2ScopeStyle.Sniper;
        if (Time.unscaledTime >= nextScan)
        {
            ScanAvatars();
            nextScan = Time.unscaledTime + ScanInterval;
        }

        Cs2MatchTeam localTeam = match.PlayerBody != null
            ? match.PlayerBody.Team : Cs2MatchTeam.Neutral;
        foreach (KeyValuePair<Cs2Bot, Label> entry in labels)
        {
            Cs2Bot bot = entry.Key;
            Label label = entry.Value;
            Cs2Damageable body = bot != null ? bot.Body : null;
            if (body == null || !body.IsAlive || !bot.gameObject.activeInHierarchy ||
                body.Team == Cs2MatchTeam.Neutral)
            {
                label.Root.gameObject.SetActive(false);
                continue;
            }

            bool ally = localTeam != Cs2MatchTeam.Neutral && body.Team == localTeam;
            Vector3 head = bot.OverheadAnchor - Vector3.up * 0.18f;
            float distance = Vector3.Distance(worldCamera.transform.position, head);
            Vector3 viewport = worldCamera.WorldToViewportPoint(bot.OverheadAnchor);
            bool inView = viewport.z > 0f && viewport.x > 0.015f &&
                viewport.x < 0.985f && viewport.y > 0.035f &&
                viewport.y < 0.96f && distance <= MaximumDistance;
            if (inView && sniperScope)
            {
                Rect view = worldCamera.pixelRect;
                Vector2 screenHead = worldCamera.WorldToScreenPoint(bot.OverheadAnchor);
                float radius = Mathf.Min(view.width, view.height * 6f / 7f) * 0.5f -
                    18f * canvas.scaleFactor;
                inView = (screenHead - view.center).sqrMagnitude <= radius * radius;
            }
            if (inView && !ally) inView = EnemyVisible(body, head, distance);
            label.Root.gameObject.SetActive(inView);
            if (!inView) continue;

            Vector2 point;
            Vector3 screen = worldCamera.WorldToScreenPoint(bot.OverheadAnchor);
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(
                canvasRect, screen, null, out point)) continue;
            label.Root.anchoredPosition = point + Vector2.up;
            float apparentDistance = distance * apparentDistanceFactor;
            float scale = Mathf.Clamp(Mathf.Sqrt(6f /
                Mathf.Max(1f, apparentDistance)),
                0.32f, 0.85f);
            label.Root.localScale = Vector3.one * scale;
            label.Group.alpha = Mathf.Lerp(1f, 0.58f,
                Mathf.InverseLerp(25f, MaximumDistance, apparentDistance));
            if (label.Name.text != body.DisplayName)
                label.Name.text = body.DisplayName;
            label.Name.color = body.Team == Cs2MatchTeam.CounterTerrorists
                ? CtColor : TColor;
            if (label.Equipment.gameObject.activeSelf != ally)
            {
                label.Equipment.gameObject.SetActive(ally);
                label.Health.gameObject.SetActive(ally);
                label.Name.rectTransform.anchoredPosition =
                    new Vector2(0f, ally ? 0f : -13f);
            }
            if (ally)
            {
                string health = Mathf.RoundToInt(100f * body.Health /
                    Cs2Damageable.MaxHealth) + "%";
                if (label.Health.text != health) label.Health.text = health;
                label.Health.color = label.Name.color;
                RefreshEquipment(label, bot);
            }
        }
    }

    private bool EnemyVisible(Cs2Damageable body, Vector3 head, float distance)
    {
        if (Cs2GrenadeProjectile.CrossesActiveSmoke(
            worldCamera.transform.position, head)) return false;
        Vector3 direction = (head - worldCamera.transform.position).normalized;
        RaycastHit hit;
        if (!Physics.Raycast(worldCamera.transform.position, direction, out hit,
            distance, Cs2LocalMatch.HitMask, QueryTriggerInteraction.Ignore))
            return true;
        return hit.collider.GetComponentInParent<Cs2Damageable>() == body;
    }

    private void ScanAvatars()
    {
        seen.Clear();
        foreach (Cs2Bot bot in FindObjectsOfType<Cs2Bot>())
        {
            if (bot == null) continue;
            seen.Add(bot);
            if (!labels.ContainsKey(bot)) labels.Add(bot, CreateLabel(bot));
        }
        expired.Clear();
        foreach (KeyValuePair<Cs2Bot, Label> entry in labels)
            if (entry.Key == null || !seen.Contains(entry.Key))
                expired.Add(entry.Key);
        foreach (Cs2Bot bot in expired)
        {
            Destroy(labels[bot].Root.gameObject);
            labels.Remove(bot);
        }
    }

    private Label CreateLabel(Cs2Bot bot)
    {
        GameObject root = new GameObject("Overhead " + bot.name,
            typeof(RectTransform), typeof(CanvasGroup));
        root.transform.SetParent(canvasRect, false);
        RectTransform rect = root.GetComponent<RectTransform>();
        rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = new Vector2(0.5f, 0f);
        rect.sizeDelta = new Vector2(200f, 44f);
        Label label = new Label { Root = rect, Group = root.GetComponent<CanvasGroup>() };
        label.Group.blocksRaycasts = false;
        label.Group.interactable = false;
        label.Name = MakeText("Player name", rect);
        label.Name.rectTransform.anchoredPosition = Vector2.zero;
        label.Name.rectTransform.sizeDelta = new Vector2(192f, 17f);
        label.Health = MakeText("Ally health", rect);
        label.Health.fontSize = 12;
        label.Health.resizeTextMinSize = 10;
        label.Health.resizeTextMaxSize = 12;
        label.Health.rectTransform.anchoredPosition = new Vector2(0f, -15.5f);
        label.Health.rectTransform.sizeDelta = new Vector2(192f, 13f);
        GameObject equipment = new GameObject("Ally equipment", typeof(RectTransform));
        equipment.transform.SetParent(rect, false);
        label.Equipment = equipment.GetComponent<RectTransform>();
        label.Equipment.anchorMin = label.Equipment.anchorMax =
            new Vector2(0.5f, 0.5f);
        label.Equipment.sizeDelta = new Vector2(180f, 16f);
        label.Equipment.anchoredPosition = new Vector2(0f, 14f);
        label.Weapon = MakeIcon("Equipped weapon", label.Equipment);
        for (int i = 0; i < label.Grenades.Length; i++)
            label.Grenades[i] = MakeIcon("Carried grenade " + (i + 1),
                label.Equipment);
        root.SetActive(false);
        return label;
    }

    private Text MakeText(string objectName, Transform parent)
    {
        GameObject item = new GameObject(objectName, typeof(RectTransform),
            typeof(Text), typeof(Shadow));
        item.transform.SetParent(parent, false);
        RectTransform rect = item.GetComponent<RectTransform>();
        rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
        Text text = item.GetComponent<Text>();
        text.font = font;
        text.fontSize = 16;
        text.alignment = TextAnchor.MiddleCenter;
        text.horizontalOverflow = HorizontalWrapMode.Overflow;
        text.verticalOverflow = VerticalWrapMode.Overflow;
        text.resizeTextForBestFit = true;
        text.resizeTextMinSize = 11;
        text.resizeTextMaxSize = 16;
        text.raycastTarget = false;
        text.supportRichText = false;
        Shadow shadow = item.GetComponent<Shadow>();
        shadow.effectColor = new Color(0f, 0f, 0f, 0.95f);
        shadow.effectDistance = new Vector2(1f, -1f);
        return text;
    }

    private static RawImage MakeIcon(string objectName, Transform parent)
    {
        GameObject item = new GameObject(objectName, typeof(RectTransform),
            typeof(RawImage), typeof(Shadow));
        item.transform.SetParent(parent, false);
        RectTransform rect = item.GetComponent<RectTransform>();
        rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
        RawImage icon = item.GetComponent<RawImage>();
        icon.color = new Color(0.89f, 0.96f, 1f, 0.94f);
        icon.raycastTarget = false;
        Shadow shadow = item.GetComponent<Shadow>();
        shadow.effectColor = new Color(0f, 0f, 0f, 0.8f);
        shadow.effectDistance = new Vector2(1f, -1f);
        return icon;
    }

    private void RefreshEquipment(Label label, Cs2Bot bot)
    {
        Texture2D weapon = Icon(bot.WeaponId);
        Color tint = bot.Body.Team == Cs2MatchTeam.CounterTerrorists
            ? CtColor : TColor;
        tint.a = 0.88f;
        byte bits = bot.OverheadGrenadeBits;
        int grenadeCount = Mathf.Min(label.Grenades.Length,
            Cs2GrenadeLoadout.Count(bits));
        bool hasWeapon = weapon != null;
        float rowWidth = (hasWeapon ? 46f : 0f) + grenadeCount * 18f;
        if (hasWeapon && grenadeCount > 0) rowWidth += 5f;
        float x = -rowWidth * 0.5f;
        label.Weapon.gameObject.SetActive(hasWeapon);
        if (hasWeapon)
        {
            label.Weapon.texture = weapon;
            label.Weapon.color = tint;
            label.Weapon.rectTransform.sizeDelta = new Vector2(42f, 15f);
            label.Weapon.rectTransform.anchoredPosition = new Vector2(x + 21f, 0f);
            x += 46f;
            if (grenadeCount > 0) x += 5f;
        }
        for (int i = 0; i < label.Grenades.Length; i++)
        {
            RawImage icon = label.Grenades[i];
            Texture2D texture = i < grenadeCount
                ? Icon(Cs2GrenadeLoadout.GetId(bits, i)) : null;
            icon.gameObject.SetActive(texture != null);
            if (texture == null) continue;
            icon.texture = texture;
            icon.color = tint;
            icon.rectTransform.sizeDelta = new Vector2(15f, 15f);
            icon.rectTransform.anchoredPosition = new Vector2(x + 7.5f, 0f);
            x += 18f;
        }
    }

    private Texture2D Icon(string weaponId)
    {
        if (string.IsNullOrEmpty(weaponId)) return null;
        Texture2D icon;
        if (iconCache.TryGetValue(weaponId, out icon)) return icon;
        Cs2WeaponCatalog.WeaponInfo info;
        icon = Cs2WeaponCatalog.TryGet(weaponId, out info)
            ? Resources.Load<Texture2D>("Hud/Icons/" + info.IconKey) : null;
        iconCache.Add(weaponId, icon);
        return icon;
    }

    private void OnDestroy()
    {
        labels.Clear();
        if (canvas != null) Destroy(canvas.gameObject);
    }
}
