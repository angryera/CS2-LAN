using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Focused Edit mode checks for the project crosshair. Run with
/// -executeMethod CrosshairVerification.Verify in a batch Unity editor.
/// </summary>
public static class CrosshairVerification
{
    [MenuItem("Tools/CS2 Viewer/Verify Crosshair")]
    public static void Verify()
    {
        string testPrefix = "Cs2Viewer.CrosshairVerification." + Guid.NewGuid().ToString("N");
        try
        {
            VerifySettings();
            CrosshairPresetStore.UseStoragePrefixForTests(testPrefix);
            VerifyCorruptRecovery(testPrefix);
            VerifyShareCode();
            VerifyPresets(testPrefix);
            VerifyAccuracyParity();
            VerifyRenderer();
            Debug.Log("CS2 Viewer: crosshair verification passed (settings, recovery, share code, presets, shot accuracy, geometry).");
        }
        catch (Exception error)
        {
            Debug.LogException(error);
            if (Application.isBatchMode) EditorApplication.Exit(1);
            else throw;
        }
        finally
        {
            PlayerPrefs.DeleteKey(testPrefix + ".Active");
            PlayerPrefs.DeleteKey(testPrefix + ".Presets");
            CrosshairPresetStore.UseStoragePrefixForTests(null);
        }
    }

    private static void VerifySettings()
    {
        CrosshairSettings defaults = CrosshairSettings.Defaults();
        string error;
        Require(defaults.IsValid(out error), "Default settings are invalid: " + error);

        CrosshairSettings invalid = defaults.Clone();
        invalid.SchemaVersion = -1;
        invalid.Mode = (CrosshairMode)99;
        invalid.Length = float.NaN;
        invalid.Thickness = -20f;
        invalid.Gap = -100f;
        invalid.DotSize = float.PositiveInfinity;
        invalid.OutlineThickness = 100f;
        invalid.Color = new Color(float.NaN, -5f, 5f, 0.2f);
        invalid.OutlineColor = new Color(3f, float.PositiveInfinity, -4f, 0.1f);
        invalid.Opacity = 2f;
        invalid.DynamicResponseSpeed = float.NegativeInfinity;
        invalid.DynamicExpansionScale = -5f;
        invalid.DynamicMaxExpansion = 300f;
        invalid.HybridOuterLength = 0f;
        invalid.HybridOuterThickness = float.NaN;
        Require(!invalid.IsValid(out error), "Invalid settings passed strict validation.");
        invalid.Normalize();
        Require(invalid.IsValid(out error), "Normalization left invalid settings: " + error);
        Require(invalid.SchemaVersion == CrosshairSettings.CurrentSchemaVersion &&
                invalid.Mode == CrosshairMode.Static, "Version or mode did not recover.");
        Near(invalid.Length, defaults.Length, "Nonfinite length did not use default.");
        Near(invalid.Thickness, CrosshairSettings.MinThickness, "Thickness was not clamped.");
        Near(invalid.Gap, CrosshairSettings.MinGap, "Signed gap was not clamped.");
        Near(invalid.DotSize, defaults.DotSize, "Nonfinite dot size did not use default.");
        Near(invalid.Opacity, 1f, "Opacity was not clamped.");
        Near(invalid.Color.a, 1f, "Appearance color alpha was not normalized.");

        CrosshairSettings overlapping = defaults.Clone();
        overlapping.Gap = -4f;
        Require(overlapping.IsValid(out error), "A supported negative gap was rejected: " + error);
        overlapping.Normalize();
        Near(overlapping.Gap, -4f, "A supported negative gap was changed.");
    }

    private static void VerifyCorruptRecovery(string prefix)
    {
        PlayerPrefs.SetString(prefix + ".Active", "{not valid JSON");
        PlayerPrefs.SetString(prefix + ".Presets", "{not valid JSON");
        CrosshairPresetStore.UseStoragePrefixForTests(prefix);
        CrosshairSettings recovered = CrosshairPresetStore.Active;
        string error;
        Require(recovered != null && recovered.IsValid(out error),
            "Corrupt persisted active settings did not recover.");
        Require(SameSettings(recovered, CrosshairSettings.Defaults()),
            "Corrupt persisted active settings did not use safe defaults.");
        Require(CrosshairPresetStore.UserPresetNames.Count == 0,
            "Corrupt user preset data did not recover to an empty list.");

        // Version 1 had no hybrid mode. Missing later fields retain current
        // defaults while supported values migrate to the current schema.
        PlayerPrefs.SetString(prefix + ".Active",
            "{\"SchemaVersion\":1,\"Mode\":2,\"Length\":9}");
        CrosshairPresetStore.UseStoragePrefixForTests(prefix);
        CrosshairSettings migrated = CrosshairPresetStore.Active;
        Require(migrated.SchemaVersion == CrosshairSettings.CurrentSchemaVersion &&
                migrated.Mode == CrosshairMode.Static,
            "Version 1 settings did not migrate safely.");
        Near(migrated.Length, 9f, "Version 1 length was lost during migration.");
        Near(migrated.DotSize, CrosshairSettings.Defaults().DotSize,
            "Missing version 1 field did not use its current default.");

        PlayerPrefs.SetString(prefix + ".Presets",
            "{\"schemaVersion\":1,\"entries\":[{\"name\":\"Legacy v1\",\"settings\":{\"SchemaVersion\":1,\"Mode\":1,\"Length\":7,\"Thickness\":2,\"Gap\":-2,\"CenterDot\":true,\"DotSize\":3,\"Outline\":true,\"OutlineThickness\":1,\"Color\":{\"r\":0.2,\"g\":0.8,\"b\":0.4,\"a\":1},\"OutlineColor\":{\"r\":0,\"g\":0,\"b\":0,\"a\":1},\"Opacity\":0.9}}]}");
        CrosshairPresetStore.UseStoragePrefixForTests(prefix);
        CrosshairSettings legacyPreset;
        Require(CrosshairPresetStore.TryLoadPreset("Legacy v1", out legacyPreset),
            "A version 1 nested preset was lost during migration.");
        Require(legacyPreset.Mode == CrosshairMode.Dynamic && legacyPreset.CenterDot,
            "Version 1 preset behavior or dot changed during migration.");
        Near(legacyPreset.Length, 7f, "Version 1 preset length changed.");
        Near(legacyPreset.Gap, -2f, "Version 1 preset signed gap changed.");
        Near(legacyPreset.Color.g, 0.8f, "Version 1 preset color changed.");
        Require(legacyPreset.ShowWhenReloading && legacyPreset.ShowWhenSprinting &&
                legacyPreset.ShowOnMelee && legacyPreset.ShowOnUtility &&
                legacyPreset.HideWhenScoped,
            "Version 1 preset did not receive safe weapon visibility defaults.");
        Near(legacyPreset.DynamicResponseSpeed,
            CrosshairSettings.Defaults().DynamicResponseSpeed,
            "Missing version 1 preset response speed did not use current default.");

        // A partially written current-version entry should retain the fields
        // it contains while filling missing fields from current defaults.
        PlayerPrefs.SetString(prefix + ".Presets",
            "{\"schemaVersion\":2,\"entries\":[{\"name\":\"Truncated v2\",\"settings\":{\"SchemaVersion\":2,\"Mode\":1,\"Length\":13,\"Gap\":-4,\"ShowOnUtility\":false}}]}");
        CrosshairPresetStore.UseStoragePrefixForTests(prefix);
        CrosshairSettings truncated;
        Require(CrosshairPresetStore.TryLoadPreset("Truncated v2", out truncated),
            "A truncated version 2 nested preset was discarded.");
        Require(truncated.Mode == CrosshairMode.Dynamic &&
                !truncated.ShowOnUtility,
            "Truncated version 2 values were changed during recovery.");
        Near(truncated.Length, 13f,
            "Truncated version 2 length was changed.");
        Near(truncated.Gap, -4f,
            "Truncated version 2 signed gap was changed.");
        Require(truncated.ShowWhenReloading && truncated.ShowWhenSprinting &&
                truncated.ShowOnMelee && truncated.HideWhenScoped,
            "Truncated version 2 visibility policy did not receive defaults.");
        Near(truncated.DynamicResponseSpeed,
            CrosshairSettings.Defaults().DynamicResponseSpeed,
            "Truncated version 2 response speed did not receive its default.");

        PlayerPrefs.SetString(prefix + ".Active",
            "{\"SchemaVersion\":999,\"Length\":9}");
        CrosshairPresetStore.UseStoragePrefixForTests(prefix);
        Require(SameSettings(CrosshairPresetStore.Active, CrosshairSettings.Defaults()),
            "Unsupported future schema did not recover to defaults.");

        PlayerPrefs.DeleteKey(prefix + ".Active");
        PlayerPrefs.DeleteKey(prefix + ".Presets");
        CrosshairPresetStore.UseStoragePrefixForTests(prefix);
        CrosshairSettings persisted = CrosshairSettings.Defaults();
        persisted.Length = 8f;
        persisted.Gap = -2f;
        CrosshairPresetStore.SetActive(persisted);
        CrosshairPresetStore.UseStoragePrefixForTests(prefix);
        Require(SameSettings(persisted, CrosshairPresetStore.Active),
            "Active settings were lost after reloading the preference namespace.");

        string serializedBeforeSlider = PlayerPrefs.GetString(prefix + ".Active");
        CrosshairSettings deferred = CrosshairPresetStore.Active;
        deferred.Length = 14f;
        CrosshairPresetStore.SetActive(deferred, false);
        Require(SameSettings(deferred, CrosshairPresetStore.Active),
            "Deferred slider edit did not update live settings.");
        Require(PlayerPrefs.GetString(prefix + ".Active") == serializedBeforeSlider,
            "Deferred slider edit serialized before Save.");
        CrosshairPresetStore.Save();
        Require(PlayerPrefs.GetString(prefix + ".Active") != serializedBeforeSlider,
            "Save did not serialize deferred slider settings.");
        CrosshairPresetStore.UseStoragePrefixForTests(prefix);
        Require(SameSettings(deferred, CrosshairPresetStore.Active),
            "Saved deferred slider settings did not reload.");
    }

    private static void VerifyShareCode()
    {
        CrosshairSettings original = CrosshairSettings.Defaults();
        original.Mode = CrosshairMode.Hybrid;
        original.Length = 7.5f;
        original.Thickness = 2.25f;
        original.Gap = -3.5f;
        original.CenterDot = true;
        original.DotSize = 3f;
        original.TShape = true;
        original.Outline = true;
        original.OutlineThickness = 1.5f;
        original.Color = new Color(0.27f, 0.61f, 0.83f, 1f);
        original.OutlineColor = new Color(0.06f, 0.09f, 0.12f, 1f);
        original.Opacity = 0.73f;
        original.FollowRecoil = true;
        original.DynamicResponseSpeed = 14f;
        original.DynamicExpansionScale = 1.3f;
        original.DynamicMaxExpansion = 72f;
        original.HybridOuterLength = 6f;
        original.HybridOuterThickness = 1.25f;
        original.ShotgunSpreadIndicator = true;
        original.ShowOnMelee = false;
        original.HideWhenScoped = false;

        string code = CrosshairShareCodec.Encode(original);
        Require(code.StartsWith(CrosshairShareCodec.Prefix, StringComparison.Ordinal),
            "Share code is missing its project prefix and version.");
        Require(code.Length <= CrosshairShareCodec.MaximumCodeLength,
            "Encoded share code exceeds the input limit.");
        CrosshairSettings decoded;
        string error;
        Require(CrosshairShareCodec.TryDecode(code, out decoded, out error),
            "Valid share code failed to decode: " + error);
        Require(decoded != null && decoded.IsValid(out error),
            "Decoded share code contains invalid values: " + error);
        Require(CrosshairShareCodec.Encode(decoded) == code,
            "Share code did not survive an encode/decode round trip.");

        CrosshairSettings activeBefore = CrosshairPresetStore.Active;
        string[] rejected =
        {
            null,
            string.Empty,
            "CS2VIEW-XH-999-AAAA",
            CrosshairShareCodec.Prefix + "!",
            new string('A', CrosshairShareCodec.MaximumCodeLength + 1)
        };
        foreach (string malformed in rejected)
            Require(!CrosshairShareCodec.TryDecode(malformed, out decoded, out error),
                "Malformed share code was accepted.");
        Require(SameSettings(activeBefore, CrosshairPresetStore.Active),
            "A rejected import changed active settings.");
    }

    private static void VerifyPresets(string prefix)
    {
        string[] expectedBuiltIns =
        {
            "Small static", "Classic green", "Center dot", "T-shaped", "Dynamic"
        };
        IReadOnlyList<string> builtIns = CrosshairPresetStore.BuiltInNames;
        for (int i = 0; i < expectedBuiltIns.Length; i++)
            Require(Contains(builtIns, expectedBuiltIns[i]),
                "Missing starter preset: " + expectedBuiltIns[i]);

        CrosshairSettings builtIn;
        Require(CrosshairPresetStore.TryLoadPreset("Classic green", out builtIn) &&
                builtIn != null, "Built-in preset cannot be loaded.");
        CrosshairSettings original = builtIn.Clone();
        original.Length = 11f;
        original.Gap = -2f;
        Require(!CrosshairPresetStore.SaveUserPreset("Classic green", original, true),
            "A built-in preset was overwritten.");
        Require(CrosshairPresetStore.SaveUserPreset("Verification user", original),
            "New user preset could not be saved.");
        Require(!CrosshairPresetStore.SaveUserPreset("Verification user", builtIn),
            "Existing user preset was overwritten without explicit consent.");

        CrosshairSettings loaded;
        Require(CrosshairPresetStore.TryLoadPreset("Verification user", out loaded) &&
                SameSettings(original, loaded), "Saved user preset did not round trip.");
        Require(CrosshairPresetStore.DuplicatePreset("Verification user", "Verification copy"),
            "User preset could not be duplicated.");
        CrosshairPresetStore.UseStoragePrefixForTests(prefix);
        Require(CrosshairPresetStore.TryLoadPreset("Verification copy", out loaded) &&
                SameSettings(original, loaded),
            "Duplicated preset changed or was lost after reloading preferences.");
        Require(CrosshairPresetStore.SaveUserPreset("Verification user", builtIn, true),
            "Explicit overwrite of a user preset failed.");
        Require(CrosshairPresetStore.TryLoadPreset("Verification user", out loaded) &&
                SameSettings(builtIn, loaded), "Explicit overwrite did not replace settings.");
        Require(!CrosshairPresetStore.DeleteUserPreset("Verification user", false),
            "User preset was deleted without confirmation.");
        Require(CrosshairPresetStore.TryLoadPreset("Verification user", out loaded),
            "Denied delete removed a user preset.");
        Require(!CrosshairPresetStore.DeleteUserPreset("Classic green", true),
            "Built-in preset was deleted.");
        Require(CrosshairPresetStore.DeleteUserPreset("Verification user", true) &&
                CrosshairPresetStore.DeleteUserPreset("Verification copy", true),
            "Confirmed user preset deletion failed.");
        Require(CrosshairPresetStore.UserPresetNames.Count == 0,
            "Deleted user presets remained listed.");
        Require(CrosshairPresetStore.TryLoadPreset("Classic green", out loaded) &&
                SameSettings(builtIn, loaded), "Built-in preset changed during user operations.");
    }

    private static void VerifyAccuracyParity()
    {
        Cs2RecoilWeapon weapon;
        Require(Cs2WeaponRecoilTable.TryGet("weapon_ak47", out weapon),
            "AK accuracy profile is unavailable.");
        const int owner = 86341;
        Cs2SprayBook book = new Cs2SprayBook();
        Cs2RecoilStance stationary = default(Cs2RecoilStance);
        Vector3[] directions = new Vector3[1];
        int seed;
        Cs2ShotAccuracySnapshot shot;

        Cs2ShotAccuracySnapshot live = book.ReadLiveSnapshot(owner, weapon, stationary);
        Require(book.Fill(owner, weapon, 0f, stationary, Vector3.forward,
                Vector3.up, directions, out seed, out shot) == 1,
            "AK first shot did not resolve.");
        SameAccuracy(live, shot, "before the first shot");

        book.Advance(owner, 0.1f, stationary, null);
        Cs2ShotAccuracySnapshot recovered =
            book.ReadLiveSnapshot(owner, weapon, stationary);
        Require(recovered.FirePenalty > 0f && recovered.AimPunchDegrees.sqrMagnitude > 0f,
            "Post-shot live accuracy omitted firing penalty or aim punch.");
        Require(book.Fill(owner, weapon, 0.1f, stationary, Vector3.forward,
                Vector3.up, directions, out seed, out shot) == 1,
            "AK second shot did not resolve.");
        SameAccuracy(recovered, shot, "after firing and recovery");

        Cs2RecoilStance moving = new Cs2RecoilStance
        {
            SpeedUnits = weapon.MaxSpeed(weapon.Mode)
        };
        Cs2RecoilStance airborne = new Cs2RecoilStance { Airborne = true };
        Cs2ShotAccuracySnapshot idle = book.ReadLiveSnapshot(owner, weapon, stationary);
        Cs2ShotAccuracySnapshot run = book.ReadLiveSnapshot(owner, weapon, moving);
        Cs2ShotAccuracySnapshot jump = book.ReadLiveSnapshot(owner, weapon, airborne);
        Require(run.Inaccuracy > idle.Inaccuracy,
            "Moving did not increase the shot resolver's live inaccuracy.");
        Require(jump.Inaccuracy > idle.Inaccuracy,
            "Airborne stance did not increase the shot resolver's live inaccuracy.");
        Near(run.Spread, idle.Spread,
            "Movement changed the weapon's base spread instead of inaccuracy.");
    }

    private static void SameAccuracy(Cs2ShotAccuracySnapshot live,
        Cs2ShotAccuracySnapshot shot, string phase)
    {
        Near(live.Inaccuracy, shot.Inaccuracy,
            "Live and shot inaccuracy differ " + phase + ".");
        Near(live.Spread, shot.Spread,
            "Live and shot spread differ " + phase + ".");
        Near(live.AimPunchDegrees.x, shot.AimPunchDegrees.x,
            "Live and shot aim punch pitch differ " + phase + ".");
        Near(live.AimPunchDegrees.y, shot.AimPunchDegrees.y,
            "Live and shot aim punch yaw differ " + phase + ".");
    }

    private static void VerifyRenderer()
    {
        GameObject host = new GameObject("Crosshair verification host", typeof(RectTransform));
        try
        {
            RectTransform rect = host.GetComponent<RectTransform>();
            rect.sizeDelta = new Vector2(400f, 300f);
            CrosshairRenderer renderer = host.AddComponent<CrosshairRenderer>();
            renderer.Initialize(rect);
            CrosshairSettings settings = CrosshairSettings.Defaults();
            settings.Mode = CrosshairMode.Static;
            settings.Length = 8f;
            settings.Thickness = 2f;
            settings.Gap = -3f;
            settings.CenterDot = true;
            settings.DotSize = 3f;
            settings.TShape = true;
            settings.Outline = true;
            settings.OutlineThickness = 1f;
            renderer.Apply(settings, 0f, Vector2.zero);

            Transform geometry = RequireChild(rect, "Crosshair geometry");
            RectTransform left = RequireChild(geometry, "Inner left") as RectTransform;
            RectTransform right = RequireChild(geometry, "Inner right") as RectTransform;
            RectTransform top = RequireChild(geometry, "Inner top") as RectTransform;
            RectTransform bottom = RequireChild(geometry, "Inner bottom") as RectTransform;
            RectTransform dot = RequireChild(geometry, "Center dot") as RectTransform;
            Require(left != null && right != null && top != null && bottom != null &&
                    dot != null, "Renderer elements need RectTransforms.");
            Require(left.gameObject.activeSelf && right.gameObject.activeSelf &&
                    bottom.gameObject.activeSelf && dot.gameObject.activeSelf,
                "Visible static arms or dot are missing.");
            Require(!top.gameObject.activeSelf, "T shape did not remove the top arm.");
            Near(left.anchoredPosition.x, -right.anchoredPosition.x,
                "Left and right arms are not mirrored.", 1f);
            Near(left.sizeDelta.x, settings.Length + 2f * settings.OutlineThickness,
                "Outline did not expand arm length.", 1f);
            Near(left.sizeDelta.y, settings.Thickness + 2f * settings.OutlineThickness,
                "Outline did not expand arm thickness.", 1f);
            RectTransform fill = RequireChild(geometry, "Inner left fill") as RectTransform;
            RectTransform rightFill = RequireChild(geometry, "Inner right fill") as RectTransform;
            Require(fill != null, "Arm fill is missing.");
            Require(rightFill != null && fill.gameObject.activeSelf &&
                    rightFill.gameObject.activeSelf,
                "Signed-gap overlapping arm fills are missing.");
            Near(fill.sizeDelta.x, settings.Length,
                "Outline changed the configured arm length.", 1f);
            Near(fill.sizeDelta.y, settings.Thickness,
                "Outline changed the configured arm thickness.", 1f);
            Near(fill.anchoredPosition.x, left.anchoredPosition.x,
                "The left fill and outline became misaligned.", 1f);
            Require(fill.anchoredPosition.x + fill.sizeDelta.x * 0.5f >
                    rightFill.anchoredPosition.x - rightFill.sizeDelta.x * 0.5f &&
                    rightFill.anchoredPosition.x + rightFill.sizeDelta.x * 0.5f >
                    fill.anchoredPosition.x - fill.sizeDelta.x * 0.5f,
                "A negative gap did not make the left and right fills overlap.");
            int highestArmOutlineSibling = -1;
            int lowestArmFillSibling = int.MaxValue;
            int highestArmFillSibling = -1;
            for (int i = 0; i < geometry.childCount; i++)
            {
                Transform child = geometry.GetChild(i);
                if (child.name == "Center dot" || child.name == "Center dot fill")
                    continue;
                if (child.name.EndsWith(" fill", StringComparison.Ordinal))
                {
                    lowestArmFillSibling = Mathf.Min(lowestArmFillSibling, i);
                    highestArmFillSibling = Mathf.Max(highestArmFillSibling, i);
                }
                else
                    highestArmOutlineSibling = Mathf.Max(highestArmOutlineSibling, i);
            }
            Require(lowestArmFillSibling > highestArmOutlineSibling,
                "An outline can draw over a signed-gap arm fill.");
            RectTransform dotFill = RequireChild(geometry, "Center dot fill") as RectTransform;
            Require(dotFill != null && dot.GetSiblingIndex() > highestArmFillSibling &&
                    dotFill.GetSiblingIndex() > dot.GetSiblingIndex(),
                "Overlapping arms can cover the center dot outline or fill.");
            Near(dot.sizeDelta.x, settings.DotSize + 2f * settings.OutlineThickness,
                "Dot outline did not expand square size.", 1f);

            float restingLeft = left.anchoredPosition.x;
            renderer.Apply(settings, 18f, Vector2.zero);
            Near(left.anchoredPosition.x, restingLeft,
                "Static mode expanded with inaccuracy.", 1f);

            settings.Mode = CrosshairMode.Dynamic;
            renderer.Apply(settings, 18f, Vector2.zero);
            Near(left.anchoredPosition.x, restingLeft - 18f,
                "Dynamic mode did not expand its gap.", 1f);

            settings.Mode = CrosshairMode.Hybrid;
            renderer.Apply(settings, 18f, new Vector2(4f, -5f));
            RectTransform outer = RequireChild(geometry, "Hybrid left") as RectTransform;
            Require(outer != null && outer.gameObject.activeSelf,
                "Hybrid outer indicator was not shown.");
            Near(left.anchoredPosition.x, restingLeft,
                "Hybrid expansion moved the stable inner arms.", 1f);
            Near(geometry.GetComponent<RectTransform>().anchoredPosition.x, 4f,
                "Follow offset was not applied to the geometry root.", 1f);

            settings.ShotgunSpreadIndicator = true;
            renderer.Apply(settings, 0f, Vector2.zero, true, 14f);
            Transform shotgun = RequireChild(geometry, "Shotgun left");
            Require(shotgun.gameObject.activeSelf,
                "Requested shotgun spread indicator was not shown.");
            renderer.Apply(settings, 0f, Vector2.zero, true, 0f);
            Require(!shotgun.gameObject.activeSelf,
                "Shotgun indicator remained after its spread was cleared.");

            settings.CenterDot = false;
            settings.Outline = false;
            renderer.Apply(settings, 0f, Vector2.zero);
            Require(!dot.gameObject.activeSelf, "Center dot toggle did not hide the dot.");
            Near(left.sizeDelta.x, settings.Length,
                "Disabling outline left an enlarged arm.", 1f);
            renderer.Apply(settings, 0f, Vector2.zero, false);
            Require(!geometry.gameObject.activeSelf, "Visibility flag did not hide crosshair geometry.");

            // Measure only the renderer's unchanged hot path. The first calls
            // warm Unity UI internals and the delegate used as the byte counter.
            renderer.Apply(settings, 0f, Vector2.zero, true);
            System.Reflection.MethodInfo counterMethod = typeof(GC).GetMethod(
                "GetAllocatedBytesForCurrentThread",
                System.Reflection.BindingFlags.Public |
                System.Reflection.BindingFlags.Static);
            if (counterMethod != null)
            {
                Func<long> bytesAllocated = (Func<long>)Delegate.CreateDelegate(
                    typeof(Func<long>), counterMethod);
                for (int i = 0; i < 100; i++)
                    renderer.Apply(settings, 0f, Vector2.zero);
                bytesAllocated();
                long before = bytesAllocated();
                for (int i = 0; i < 1000; i++)
                    renderer.Apply(settings, 0f, Vector2.zero);
                long allocated = bytesAllocated() - before;
                Require(allocated <= 4096,
                    "Unchanged crosshair Apply allocated " + allocated +
                    " managed bytes across 1000 calls.");
            }
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(host);
        }
    }

    private static Transform RequireChild(Transform parent, string name)
    {
        Transform found = parent.Find(name);
        Require(found != null, "Missing crosshair element: " + name);
        return found;
    }

    private static bool Contains(IReadOnlyList<string> names, string name)
    {
        for (int i = 0; i < names.Count; i++)
            if (string.Equals(names[i], name, StringComparison.Ordinal)) return true;
        return false;
    }

    private static bool SameSettings(CrosshairSettings a, CrosshairSettings b)
    {
        return a != null && b != null &&
            CrosshairShareCodec.Encode(a) == CrosshairShareCodec.Encode(b);
    }

    private static void Near(float actual, float expected, string message, float tolerance = 0.0001f)
    {
        Require(Mathf.Abs(actual - expected) <= tolerance,
            message + " Expected " + expected + ", got " + actual + ".");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
