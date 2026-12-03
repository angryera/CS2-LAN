using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// Checks generated settings controls in Edit mode. A Dropdown clones its
/// template when opened, so the clone is inspected rather than only the
/// collapsed caption seen in the screenshot.
/// </summary>
public static class SettingsUiControlsVerification
{
    private const BindingFlags PrivateInstance = BindingFlags.Instance |
        BindingFlags.NonPublic;

    public static void Verify()
    {
        // EventSystem.OnEnable does not register newly created systems while
        // running a batch Edit-mode method. Register this one in the same
        // private list that EventSystem.current reads, then restore the list.
        FieldInfo systemsField = typeof(EventSystem).GetField("m_EventSystems",
            BindingFlags.Static | BindingFlags.NonPublic);
        IList systems = systemsField != null
            ? systemsField.GetValue(null) as IList : null;
        if (systems == null)
            throw new InvalidOperationException(
                "Cannot register an Edit-mode EventSystem for UI focus checks.");
        List<object> previousSystems = new List<object>(systems.Count);
        for (int i = 0; i < systems.Count; i++)
            previousSystems.Add(systems[i]);

        GameObject eventHost = null;
        GameObject host = null;
        try
        {
            eventHost = new GameObject("Settings UI verification event system",
                typeof(EventSystem), typeof(StandaloneInputModule));
            EventSystem testEvents = eventHost.GetComponent<EventSystem>();
            int existingIndex = systems.IndexOf(testEvents);
            if (existingIndex >= 0) systems.RemoveAt(existingIndex);
            systems.Insert(0, testEvents);

            host = new GameObject("Settings UI controls verification host");
            Cs2SettingsMenu menu = host.AddComponent<Cs2SettingsMenu>();
            Type menuType = typeof(Cs2SettingsMenu);
            Font font = Resources.GetBuiltinResource<Font>("Arial.ttf");
            menuType.GetField("regularFont", PrivateInstance).SetValue(menu, font);
            menuType.GetField("boldFont", PrivateInstance).SetValue(menu, font);
            if (menuType.GetField("canvasObject", PrivateInstance).GetValue(menu) == null)
                Method(menuType, "BuildCanvas").Invoke(menu, null);
            menu.SetOpen(true);
            Image[] tabs = Field<Image[]>(menu, "tabBackgrounds");
            if (EventSystem.current == null || tabs.Length == 0 ||
                EventSystem.current.currentSelectedGameObject != tabs[0].gameObject)
                throw new InvalidOperationException(
                    "Opening settings does not focus the current category.");

            GameObject[] pages = Field<GameObject[]>(menu, "pages");
            if (pages == null || pages.Length != 6)
                throw new InvalidOperationException("Expected six settings pages.");
            CrosshairSettingsPanel crosshair = pages[5]
                .GetComponent<CrosshairSettingsPanel>();
            if (crosshair == null)
                throw new InvalidOperationException("Crosshair page is missing.");

            VerifyDropdown(Field<Dropdown>(crosshair, "modeDropdown"), "Behavior mode");
            VerifyDropdown(Field<Dropdown>(crosshair, "backgroundDropdown"),
                "Preview background");
            VerifyDropdown(Field<Dropdown>(crosshair, "scenarioDropdown"),
                "Preview simulation");
            VerifyDropdown(Field<Dropdown>(crosshair, "presetDropdown"),
                "Crosshair preset");
            VerifyDropdown(Field<Dropdown>(menu, "resolutionDropdown"), "Resolution");
            VerifyDropdown(Field<Dropdown>(menu, "displayModeDropdown"), "Display mode");
            VerifyDropdown(Field<Dropdown>(menu, "frameRateDropdown"),
                "Frame rate limit");
            VerifyDropdown(Field<Dropdown>(menu, "qualityDropdown"), "Quality preset");

            VerifySliders(menu, pages);
            VerifyToggleStates(crosshair, pages[5]);
            VerifyKeyboardFocus(menu, crosshair, pages);
            VerifyKeyboardScroll(menu, pages[5]);

            Debug.Log("Settings UI controls verification passed: readable dropdown " +
                "clones, slider extrema, crosshair toggle states, keyboard focus, " +
                "and keyboard scrolling.");
        }
        finally
        {
            if (host != null) UnityEngine.Object.DestroyImmediate(host);
            systems.Clear();
            for (int i = 0; i < previousSystems.Count; i++)
                systems.Add(previousSystems[i]);
            if (eventHost != null) UnityEngine.Object.DestroyImmediate(eventHost);
        }
    }

    private static void VerifyDropdown(Dropdown dropdown, string name)
    {
        if (dropdown == null || dropdown.template == null)
            throw new InvalidOperationException(name + " dropdown or template is missing.");
        GameObject clone = UnityEngine.Object.Instantiate(dropdown.template.gameObject);
        try
        {
            Image template = clone.GetComponent<Image>();
            Image viewport = ImageAt(clone.transform, "Viewport");
            Image item = ImageAt(clone.transform,
                "Viewport/Content/Item/Item Background");
            Text label = TextAt(clone.transform,
                "Viewport/Content/Item/Item Label");
            Toggle option = clone.transform.Find("Viewport/Content/Item")
                ?.GetComponent<Toggle>();
            if (template == null || viewport == null || item == null ||
                label == null || option == null)
                throw new InvalidOperationException(name + " option list is incomplete.");

            DarkOpaque(template.color, name + " template");
            DarkOpaque(viewport.color, name + " viewport");
            DarkOpaque(item.color, name + " option background");
            if (label.color.a < 0.95f || Contrast(label.color, item.color) < 4.5f ||
                Contrast(label.color, viewport.color) < 4.5f)
                throw new InvalidOperationException(name +
                    " option text is not readable against its list background.");
            if (option.targetGraphic != item)
                throw new InvalidOperationException(name +
                    " option highlight does not target the option row.");

            ColorBlock states = option.colors;
            Color highlighted = Multiply(item.color, states.highlightedColor);
            Color selected = Multiply(item.color, states.selectedColor);
            if (Contrast(label.color, highlighted) < 4.5f ||
                Contrast(label.color, selected) < 4.5f)
                throw new InvalidOperationException(name +
                    " loses option text contrast on hover or selection.");
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(clone);
        }
    }

    private static void VerifySliders(Cs2SettingsMenu menu, GameObject[] pages)
    {
        MethodInfo setPage = Method(typeof(Cs2SettingsMenu), "SetPage");
        int count = 0;
        int[] sliderPages = { 0, 1, 2, 4, 5 };
        for (int p = 0; p < sliderPages.Length; p++)
        {
            int page = sliderPages[p];
            setPage.Invoke(menu, new object[] { page });
            Canvas.ForceUpdateCanvases();
            Slider[] sliders = pages[page].GetComponentsInChildren<Slider>(false);
            for (int i = 0; i < sliders.Length; i++)
            {
                Slider slider = sliders[i];
                if (slider.fillRect == null || slider.handleRect == null)
                    throw new InvalidOperationException(slider.name +
                        " has no fill or handle.");
                float original = slider.value;
                try
                {
                    slider.SetValueWithoutNotify(slider.maxValue);
                    Canvas.ForceUpdateCanvases();
                    float maxWidth = slider.fillRect.rect.width;
                    float trackWidth = ((RectTransform)slider.transform).rect.width;
                    CheckHandle(slider);

                    slider.SetValueWithoutNotify(slider.minValue);
                    Canvas.ForceUpdateCanvases();
                    float minWidth = slider.fillRect.rect.width;
                    CheckHandle(slider);

                    if (trackWidth <= 1f || minWidth > 2f ||
                        maxWidth < trackWidth * 0.88f ||
                        maxWidth > trackWidth + 2f)
                        throw new InvalidOperationException(slider.name +
                            " fill does not follow its min/max values (min " +
                            minWidth.ToString("0.0") + ", max " +
                            maxWidth.ToString("0.0") + ", track " +
                            trackWidth.ToString("0.0") + ").");
                }
                finally
                {
                    slider.SetValueWithoutNotify(original);
                }
                count++;
            }
        }
        if (count < 25)
            throw new InvalidOperationException("Expected settings sliders are missing.");
    }

    private static void CheckHandle(Slider slider)
    {
        RectTransform root = (RectTransform)slider.transform;
        RectTransform position = slider.handleRect;
        RectTransform handle = position.Find("Handle") as RectTransform;
        if (handle == null || handle.rect.width <= 1f || handle.rect.height <= 1f)
            throw new InvalidOperationException(slider.name +
                " has an invisible or inverted handle.");

        Vector3[] corners = new Vector3[4];
        handle.GetWorldCorners(corners);
        float minY = float.MaxValue;
        float maxY = float.MinValue;
        for (int i = 0; i < corners.Length; i++)
        {
            float y = root.InverseTransformPoint(corners[i]).y;
            minY = Mathf.Min(minY, y);
            maxY = Mathf.Max(maxY, y);
        }
        if (minY < root.rect.yMin - 0.5f ||
            maxY > root.rect.yMax + 0.5f)
            throw new InvalidOperationException(slider.name +
                " visual thumb extends beyond its slider row.");

        float centerX = root.InverseTransformPoint(
            handle.TransformPoint(handle.rect.center)).x;
        if (centerX < root.rect.xMin - 2f || centerX > root.rect.xMax + 2f)
            throw new InvalidOperationException(slider.name +
                " visual thumb center leaves the track at an endpoint.");
    }

    private static void VerifyToggleStates(CrosshairSettingsPanel panel,
        GameObject page)
    {
        string[] labels =
        {
            "CENTER DOT", "T SHAPE", "OUTLINE", "FOLLOW RECOIL",
            "WHILE RELOADING", "WHILE SPRINTING", "MELEE", "UTILITY",
            "HIDE WHEN SCOPED", "SHOTGUN SPREAD"
        };
        string[] fields =
        {
            "CenterDot", "TShape", "Outline", "FollowRecoil",
            "ShowWhenReloading", "ShowWhenSprinting", "ShowOnMelee",
            "ShowOnUtility", "HideWhenScoped", "ShotgunSpreadIndicator"
        };
        CrosshairSettings original = Field<CrosshairSettings>(panel,
            "currentSettings");
        CrosshairSettings off = original.Clone();
        CrosshairSettings on = original.Clone();
        for (int i = 0; i < fields.Length; i++)
        {
            FieldInfo field = typeof(CrosshairSettings).GetField(fields[i]);
            if (field == null) throw new InvalidOperationException(fields[i] + " is missing.");
            field.SetValue(off, false);
            field.SetValue(on, true);
        }

        MethodInfo refresh = Method(typeof(CrosshairSettingsPanel), "RefreshControls");
        FieldInfo current = typeof(CrosshairSettingsPanel).GetField(
            "currentSettings", PrivateInstance);
        try
        {
            current.SetValue(panel, off);
            refresh.Invoke(panel, null);
            Color[] offColors = new Color[labels.Length];
            for (int i = 0; i < labels.Length; i++)
            {
                Button button = ToggleButton(page, labels[i]);
                Text text = button.GetComponentInChildren<Text>();
                Image rail = ImageAt(button.transform, "State rail");
                if (text == null || text.text != "OFF" || rail == null || rail.enabled)
                    throw new InvalidOperationException(labels[i] +
                        " OFF state is not visible.");
                offColors[i] = button.image.color;
            }

            current.SetValue(panel, on);
            refresh.Invoke(panel, null);
            for (int i = 0; i < labels.Length; i++)
            {
                Button button = ToggleButton(page, labels[i]);
                Text text = button.GetComponentInChildren<Text>();
                Image rail = ImageAt(button.transform, "State rail");
                if (text == null || text.text != "ON" || rail == null ||
                    !rail.enabled || Distance(button.image.color, offColors[i]) < 0.05f)
                    throw new InvalidOperationException(labels[i] +
                        " ON state is not distinct from OFF.");
            }
        }
        finally
        {
            current.SetValue(panel, original);
            refresh.Invoke(panel, null);
        }
    }

    private static void VerifyKeyboardFocus(Cs2SettingsMenu menu,
        CrosshairSettingsPanel panel, GameObject[] pages)
    {
        EventSystem events = EventSystem.current;
        if (events == null)
            throw new InvalidOperationException("Keyboard focus needs an EventSystem.");

        MethodInfo setPage = Method(typeof(Cs2SettingsMenu), "SetPage");
        setPage.Invoke(menu, new object[] { 5 });
        GameObject selected = events.currentSelectedGameObject;
        if (selected == null || !selected.transform.IsChildOf(pages[5].transform))
            throw new InvalidOperationException(
                "Crosshair page does not receive keyboard focus.");

        Method(typeof(CrosshairSettingsPanel), "Confirm").Invoke(panel,
            new object[] { "Verify keyboard focus?", new Action(() => { }) });
        GameObject cancel = Field<Button>(panel, "confirmationCancelButton")
            .gameObject;
        if (events.currentSelectedGameObject != cancel)
            throw new InvalidOperationException(
                "Confirmation does not focus its cancel button.");
        Method(typeof(CrosshairSettingsPanel), "CloseConfirmation")
            .Invoke(panel, null);
        if (events.currentSelectedGameObject != selected)
            throw new InvalidOperationException(
                "Closing confirmation does not restore keyboard focus.");
    }

    private static void VerifyKeyboardScroll(Cs2SettingsMenu menu,
        GameObject crosshairPage)
    {
        Method(typeof(Cs2SettingsMenu), "SetPage").Invoke(menu,
            new object[] { 5 });
        Transform controls = crosshairPage.transform.Find("Crosshair controls");
        ScrollRect scroll = controls != null
            ? controls.GetComponent<ScrollRect>() : null;
        Cs2ScrollSelectionFollower follower = controls != null
            ? controls.GetComponent<Cs2ScrollSelectionFollower>() : null;
        Transform deep = controls != null
            ? controls.Find("Viewport/Content/SHOTGUN SPREAD button") : null;
        if (scroll == null || follower == null || deep == null ||
            deep.GetComponent<Button>() == null)
            throw new InvalidOperationException(
                "Crosshair keyboard scroll setup is missing.");

        EventSystem events = EventSystem.current;
        GameObject previousSelection = events.currentSelectedGameObject;
        float previousPosition = scroll.verticalNormalizedPosition;
        try
        {
            scroll.verticalNormalizedPosition = 1f;
            Canvas.ForceUpdateCanvases();
            RectTransform target = (RectTransform)deep;
            Rect visible = scroll.viewport.rect;
            Bounds before = RectTransformUtility.CalculateRelativeRectTransformBounds(
                scroll.viewport, target);
            if (before.min.y >= visible.yMin)
                throw new InvalidOperationException(
                    "Deep crosshair control is unexpectedly visible at scroll top.");

            events.SetSelectedGameObject(null);
            events.SetSelectedGameObject(deep.gameObject);
            Method(typeof(Cs2ScrollSelectionFollower), "LateUpdate")
                .Invoke(follower, null);
            Canvas.ForceUpdateCanvases();

            Bounds after = RectTransformUtility.CalculateRelativeRectTransformBounds(
                scroll.viewport, target);
            if (scroll.verticalNormalizedPosition >= 0.99f ||
                after.min.y < visible.yMin - 2f ||
                after.max.y > visible.yMax + 2f)
                throw new InvalidOperationException(
                    "Keyboard selection did not scroll the deep crosshair " +
                    "control into view.");
        }
        finally
        {
            events.SetSelectedGameObject(previousSelection);
            scroll.verticalNormalizedPosition = previousPosition;
        }
    }

    private static Button ToggleButton(GameObject page, string label)
    {
        Transform path = page.transform.Find("Crosshair controls/Viewport/Content/" +
            label + " button");
        Button button = path != null ? path.GetComponent<Button>() : null;
        if (button == null)
            throw new InvalidOperationException(label + " toggle button is missing.");
        return button;
    }

    private static Image ImageAt(Transform root, string path)
    {
        Transform child = root.Find(path);
        return child != null ? child.GetComponent<Image>() : null;
    }

    private static Text TextAt(Transform root, string path)
    {
        Transform child = root.Find(path);
        return child != null ? child.GetComponent<Text>() : null;
    }

    private static T Field<T>(object owner, string name) where T : class
    {
        FieldInfo field = owner.GetType().GetField(name, PrivateInstance);
        T result = field != null ? field.GetValue(owner) as T : null;
        if (result == null)
            throw new InvalidOperationException(owner.GetType().Name + "." + name +
                " is missing.");
        return result;
    }

    private static MethodInfo Method(Type owner, string name)
    {
        MethodInfo method = owner.GetMethod(name, PrivateInstance);
        if (method == null)
            throw new InvalidOperationException(owner.Name + "." + name +
                " is missing.");
        return method;
    }

    private static void DarkOpaque(Color color, string name)
    {
        if (color.a < 0.95f || Luminance(color) > 0.15f)
            throw new InvalidOperationException(name +
                " must be dark and opaque for readable option rows.");
    }

    private static float Contrast(Color a, Color b)
    {
        float x = Luminance(a);
        float y = Luminance(b);
        return (Mathf.Max(x, y) + 0.05f) / (Mathf.Min(x, y) + 0.05f);
    }

    private static float Luminance(Color color)
    {
        return 0.2126f * Linear(color.r) + 0.7152f * Linear(color.g) +
            0.0722f * Linear(color.b);
    }

    private static float Linear(float channel)
    {
        channel = Mathf.Clamp01(channel);
        return channel <= 0.04045f ? channel / 12.92f :
            Mathf.Pow((channel + 0.055f) / 1.055f, 2.4f);
    }

    private static Color Multiply(Color a, Color b)
    {
        return new Color(Mathf.Clamp01(a.r * b.r), Mathf.Clamp01(a.g * b.g),
            Mathf.Clamp01(a.b * b.b), Mathf.Clamp01(a.a * b.a));
    }

    private static float Distance(Color a, Color b)
    {
        return Mathf.Abs(a.r - b.r) + Mathf.Abs(a.g - b.g) +
            Mathf.Abs(a.b - b.b);
    }
}
