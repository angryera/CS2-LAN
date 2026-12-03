using System;
using System.Reflection;
using UnityEngine;
using UnityEngine.UI;

/// <summary>Checks the generated settings pages and their principal controls.</summary>
public static class SettingsMenuVerification
{
    private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;

    public static void Verify()
    {
        GameObject host = new GameObject("Settings verification host");
        try
        {
            Cs2SettingsMenu menu = host.AddComponent<Cs2SettingsMenu>();
            Type type = typeof(Cs2SettingsMenu);
            Font font = Resources.GetBuiltinResource<Font>("Arial.ttf");
            type.GetField("regularFont", PrivateInstance).SetValue(menu, font);
            type.GetField("boldFont", PrivateInstance).SetValue(menu, font);

            if (type.GetField("canvasObject", PrivateInstance).GetValue(menu) == null)
                type.GetMethod("BuildCanvas", PrivateInstance).Invoke(menu, null);
            menu.SetOpen(true);

            Dropdown mode = (Dropdown)type.GetField("displayModeDropdown", PrivateInstance)
                .GetValue(menu);
            string[] expected =
            {
                "Borderless (desktop size)",
                "Exclusive (changes monitor)",
                "Windowed"
            };
            if (mode.options.Count != expected.Length)
                throw new InvalidOperationException("Display mode has " +
                    mode.options.Count + " choices; expected " + expected.Length + ".");
            for (int i = 0; i < expected.Length; i++)
            {
                if (mode.options[i].text != expected[i])
                    throw new InvalidOperationException("Display mode " + i +
                        " is '" + mode.options[i].text + "'.");
            }

            Dropdown resolution = (Dropdown)type.GetField("resolutionDropdown", PrivateInstance)
                .GetValue(menu);
            if (resolution.options.Count == 0 ||
                resolution.options.Exists(option => option.text.StartsWith("Option ")))
                throw new InvalidOperationException("Resolution list has placeholder choices.");

            VerifyExpandedMenu(menu, type);

            Debug.Log("Settings menu verification passed: six navigable pages, " +
                "audio, display, graphics, and crosshair controls.");
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(host);
        }
    }

    private static void VerifyExpandedMenu(Cs2SettingsMenu menu, Type type)
    {
        string[] tabs =
        {
            "CONTROLS", "VIEWMODEL", "AUDIO", "DISPLAY", "GRAPHICS", "CROSSHAIR"
        };
        GameObject[] pages = Field<GameObject[]>(menu, type, "pages");
        Text[] tabLabels = Field<Text[]>(menu, type, "tabLabels");
        if (pages.Length != tabs.Length || tabLabels.Length != tabs.Length)
            throw new InvalidOperationException("Settings needs six tabs and pages.");

        MethodInfo setPage = type.GetMethod("SetPage", PrivateInstance);
        if (setPage == null)
            throw new InvalidOperationException("Settings page navigation is missing.");
        Button apply = Field<Button>(menu, type, "applyDisplayButton");
        Button resetAudio = Field<Button>(menu, type, "resetAudioButton");
        Button resetGraphics = Field<Button>(menu, type, "resetGraphicsButton");
        for (int i = 0; i < tabs.Length; i++)
        {
            if (pages[i] == null || pages[i].name != tabs[i] + " page" ||
                tabLabels[i] == null || tabLabels[i].text != tabs[i] ||
                tabLabels[i].transform.parent.GetComponent<Button>() == null)
                throw new InvalidOperationException("Settings tab " + tabs[i] +
                    " or its page is missing.");
            setPage.Invoke(menu, new object[] { i });
            for (int j = 0; j < pages.Length; j++)
                if (pages[j].activeSelf != (j == i))
                    throw new InvalidOperationException("Settings page navigation failed at " +
                        tabs[i] + ".");
            if (apply.gameObject.activeSelf != (i == 3) ||
                resetAudio.gameObject.activeSelf != (i == 2) ||
                resetGraphics.gameObject.activeSelf != (i == 4))
                throw new InvalidOperationException("Settings page actions are shown on the wrong tab.");
        }
        setPage.Invoke(menu, new object[] { 0 });

        Within(Field<Slider>(menu, type, "sensitivitySlider"), pages[0]);
        Within(Field<InputField>(menu, type, "sensitivityInput"), pages[0]);
        Slider[] viewmodel = Field<Slider[]>(menu, type, "viewmodelSliders");
        if (viewmodel.Length != 4)
            throw new InvalidOperationException("Viewmodel needs FOV and three offsets.");
        for (int i = 0; i < viewmodel.Length; i++) Within(viewmodel[i], pages[1]);

        string[] audioLabels =
        {
            "MASTER VOLUME", "WEAPONS", "FOOTSTEPS", "EFFECTS", "ROUND CUES"
        };
        Slider[] audio = Field<Slider[]>(menu, type, "audioSliders");
        Text[] audioValues = Field<Text[]>(menu, type, "audioValues");
        if (audio.Length != audioLabels.Length || audioValues.Length != audioLabels.Length)
            throw new InvalidOperationException("Audio needs five volume controls.");
        for (int i = 0; i < audioLabels.Length; i++)
        {
            Within(audio[i], pages[2]);
            Within(audioValues[i], pages[2]);
            Label(pages[2], "Audio " + i + " label", audioLabels[i]);
        }

        Within(Field<Button>(menu, type, "vsyncButton"), pages[3]);
        Dropdown frameRate = Field<Dropdown>(menu, type, "frameRateDropdown");
        Within(frameRate, pages[3]);
        Options(frameRate,
            new[] { "Unlimited", "60 FPS", "120 FPS", "144 FPS", "240 FPS" },
            "Frame rate limit");

        Dropdown quality = Field<Dropdown>(menu, type, "qualityDropdown");
        Within(quality, pages[4]);
        Options(quality, QualitySettings.names, "Quality preset");
        string[] graphicsLabels = { "EXPOSURE", "CONTRAST", "SATURATION", "SHARPNESS" };
        Slider[] graphics = Field<Slider[]>(menu, type, "graphicSliders");
        Text[] graphicValues = Field<Text[]>(menu, type, "graphicValues");
        if (graphics.Length != graphicsLabels.Length ||
            graphicValues.Length != graphicsLabels.Length)
            throw new InvalidOperationException("Graphics needs four image controls.");
        for (int i = 0; i < graphicsLabels.Length; i++)
        {
            Within(graphics[i], pages[4]);
            Within(graphicValues[i], pages[4]);
            Label(pages[4], "Graphics " + i + " label", graphicsLabels[i]);
        }
        Within(Field<Button>(menu, type, "edgeAaButton"), pages[4]);

        CrosshairSettingsPanel crosshairPanel = pages[5]
            .GetComponent<CrosshairSettingsPanel>();
        if (crosshairPanel == null ||
            pages[5].GetComponentInChildren<CrosshairRenderer>(true) == null)
            throw new InvalidOperationException(
                "Crosshair page or procedural preview is missing.");
        Dropdown preset = pages[5].transform.Find(
            "Presets and sharing/Viewport/Content/Crosshair preset")
            ?.GetComponent<Dropdown>();
        if (preset == null || preset.options.Count < 5)
            throw new InvalidOperationException("Crosshair starter presets are missing.");
    }

    private static T Field<T>(Cs2SettingsMenu menu, Type type, string name)
        where T : class
    {
        FieldInfo field = type.GetField(name, PrivateInstance);
        T value = field != null ? field.GetValue(menu) as T : null;
        if (value == null)
            throw new InvalidOperationException("Settings control " + name + " is missing.");
        return value;
    }

    private static void Within(Component control, GameObject page)
    {
        if (control == null || !control.transform.IsChildOf(page.transform))
            throw new InvalidOperationException("Settings control is missing from " +
                page.name + ".");
    }

    private static void Label(GameObject page, string objectName, string expected)
    {
        Transform transform = page.transform.Find(objectName);
        Text label = transform != null ? transform.GetComponent<Text>() : null;
        if (label == null || label.text != expected)
            throw new InvalidOperationException("Settings label " + expected + " is missing.");
    }

    private static void Options(Dropdown dropdown, string[] expected, string name)
    {
        if (dropdown.options.Count != expected.Length)
            throw new InvalidOperationException(name + " has " + dropdown.options.Count +
                " choices; expected " + expected.Length + ".");
        for (int i = 0; i < expected.Length; i++)
            if (dropdown.options[i].text != expected[i])
                throw new InvalidOperationException(name + " choice " + i +
                    " is '" + dropdown.options[i].text + "'.");
    }
}
