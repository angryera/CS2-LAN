using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Shared control colors and dropdown template styling for the runtime settings
/// pages. DefaultControls creates a white option list; every cloned option must
/// be styled on its template before the Dropdown opens.
/// </summary>
public static class Cs2SettingsUiStyle
{
    public static readonly Color Background = new Color32(16, 25, 28, 255);
    public static readonly Color Control = new Color32(25, 40, 45, 255);
    public static readonly Color Raised = new Color32(35, 54, 59, 255);
    public static readonly Color Accent = new Color32(233, 190, 92, 255);
    public static readonly Color Text = new Color32(240, 243, 243, 255);
    public static readonly Color Muted = new Color32(158, 170, 173, 255);

    public static ColorBlock SelectableColors()
    {
        return new ColorBlock
        {
            normalColor = Color.white,
            highlightedColor = new Color(1.17f, 1.17f, 1.17f, 1f),
            pressedColor = new Color(0.77f, 0.77f, 0.77f, 1f),
            selectedColor = new Color(1.09f, 1.09f, 1.09f, 1f),
            disabledColor = new Color(0.55f, 0.55f, 0.55f, 1f),
            colorMultiplier = 1f,
            fadeDuration = 0.08f
        };
    }

    public static void StyleDropdown(Dropdown dropdown, Font regular,
        Font bold, int fontSize)
    {
        if (dropdown == null) return;

        Image main = dropdown.GetComponent<Image>();
        if (main != null)
        {
            main.color = Control;
            dropdown.targetGraphic = main;
        }
        dropdown.colors = SelectableColors();

        Transform arrow = dropdown.transform.Find("Arrow");
        Image arrowImage = arrow != null ? arrow.GetComponent<Image>() : null;
        if (arrowImage != null) arrowImage.color = Accent;

        Text caption = dropdown.captionText;
        if (caption != null)
        {
            caption.font = bold;
            caption.fontSize = fontSize;
            caption.color = Text;
            caption.alignment = TextAnchor.MiddleLeft;
            caption.horizontalOverflow = HorizontalWrapMode.Wrap;
            caption.verticalOverflow = VerticalWrapMode.Truncate;
            caption.raycastTarget = false;
        }

        RectTransform template = dropdown.template;
        if (template == null) return;
        Image templateImage = template.GetComponent<Image>();
        if (templateImage != null) templateImage.color = Background;
        RefreshDropdownHeight(dropdown);

        ScrollRect scroll = template.GetComponent<ScrollRect>();
        if (scroll != null)
        {
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 34f;
        }

        Transform viewport = template.Find("Viewport");
        if (viewport != null)
        {
            Image viewportImage = viewport.GetComponent<Image>();
            if (viewportImage != null) viewportImage.color = Background;
        }

        Transform item = template.Find("Viewport/Content/Item");
        if (item != null)
        {
            RectTransform itemRect = item as RectTransform;
            if (itemRect != null)
                itemRect.sizeDelta = new Vector2(itemRect.sizeDelta.x, 38f);

            Transform itemBackground = item.Find("Item Background");
            Image itemImage = itemBackground != null
                ? itemBackground.GetComponent<Image>() : null;
            if (itemImage != null) itemImage.color = Control;

            Toggle toggle = item.GetComponent<Toggle>();
            if (toggle != null)
            {
                toggle.transition = Selectable.Transition.ColorTint;
                toggle.colors = SelectableColors();
                if (itemImage != null) toggle.targetGraphic = itemImage;
            }

            Transform label = item.Find("Item Label");
            Text itemText = label != null ? label.GetComponent<Text>() : null;
            if (itemText != null)
            {
                itemText.font = regular;
                itemText.fontSize = fontSize;
                itemText.color = Text;
                itemText.alignment = TextAnchor.MiddleLeft;
                itemText.horizontalOverflow = HorizontalWrapMode.Wrap;
                itemText.verticalOverflow = VerticalWrapMode.Truncate;
                itemText.raycastTarget = false;
                RectTransform labelRect = itemText.rectTransform;
                labelRect.offsetMin = new Vector2(15f, labelRect.offsetMin.y);
                labelRect.offsetMax = new Vector2(-9f, labelRect.offsetMax.y);
            }

            // Toggle.graphic appears only for the selected option. Reuse the
            // default checkmark as a slim amber rail at the row's left edge.
            Transform check = item.Find("Item Checkmark");
            Image checkImage = check != null ? check.GetComponent<Image>() : null;
            if (checkImage != null)
            {
                checkImage.sprite = null;
                checkImage.color = Accent;
                checkImage.raycastTarget = false;
                RectTransform checkRect = checkImage.rectTransform;
                checkRect.anchorMin = new Vector2(0f, 0f);
                checkRect.anchorMax = new Vector2(0f, 1f);
                checkRect.pivot = new Vector2(0f, 0.5f);
                checkRect.anchoredPosition = new Vector2(0f, 0f);
                checkRect.sizeDelta = new Vector2(3f, -6f);
                if (toggle != null) toggle.graphic = checkImage;
            }
        }

        Transform scrollbar = template.Find("Scrollbar");
        if (scrollbar != null)
        {
            Image track = scrollbar.GetComponent<Image>();
            if (track != null) track.color = Background;
            Transform handle = scrollbar.Find("Sliding Area/Handle");
            Image thumb = handle != null ? handle.GetComponent<Image>() : null;
            if (thumb != null) thumb.color = Accent;
        }
    }

    public static void RefreshDropdownHeight(Dropdown dropdown)
    {
        if (dropdown == null || dropdown.template == null) return;
        RectTransform template = dropdown.template;
        int visibleRows = Mathf.Clamp(dropdown.options.Count, 1, 5);
        template.sizeDelta = new Vector2(template.sizeDelta.x,
            visibleRows * 38f + 8f);
    }
}
