using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Active crosshair and user presets saved with the project's PlayerPrefs
/// settings. Built-ins are generated in code and cannot be overwritten.
/// </summary>
public static class CrosshairPresetStore
{
    private const string DefaultStoragePrefix = "Cs2Viewer.Crosshair";
    private const int PresetSchemaVersion = 2;
    private const int MaxUserPresets = 24;
    private const int MaxNameLength = 32;
    private const int MaxSettingsJsonLength = 8192;
    private const int MaxPresetsJsonLength = 65536;

    [Serializable]
    private sealed class SchemaProbe
    {
        public int SchemaVersion;
    }

    [Serializable]
    private sealed class PresetDocument
    {
        public int schemaVersion = PresetSchemaVersion;
        public UserPresetEntry[] entries;
    }

    [Serializable]
    private sealed class UserPresetEntry
    {
        public string name;
        public CrosshairSettings settings;
    }

    private static readonly string[] BuiltInNameArray =
    {
        "Small static", "Classic green", "Center dot", "T-shaped", "Dynamic"
    };
    private static readonly IReadOnlyList<string> BuiltInNameView =
        Array.AsReadOnly(BuiltInNameArray);
    private static readonly List<UserPresetEntry> UserEntries =
        new List<UserPresetEntry>();
    private static readonly List<string> UserNames = new List<string>();
    private static readonly IReadOnlyList<string> UserNameView =
        UserNames.AsReadOnly();

    private static string storagePrefix = DefaultStoragePrefix;
    private static bool loaded;
    private static bool activeDirty;
    private static CrosshairSettings active;

    /// <summary>Receives a normalized copy whenever the active setting changes.</summary>
    public static event Action<CrosshairSettings> SettingsChanged;

    /// <summary>Returns a copy so callers cannot bypass validation by mutation.</summary>
    public static CrosshairSettings Active
    {
        get { EnsureLoaded(); return active.Clone(); }
    }

    /// <summary>Stable, allocation-free name view. Built-ins are read-only.</summary>
    public static IReadOnlyList<string> BuiltInNames { get { return BuiltInNameView; } }

    /// <summary>Stable, allocation-free name view of user-created presets.</summary>
    public static IReadOnlyList<string> UserPresetNames
    {
        get { EnsureLoaded(); return UserNameView; }
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetRuntimeState()
    {
        storagePrefix = DefaultStoragePrefix;
        loaded = false;
        activeDirty = false;
        active = null;
        UserEntries.Clear();
        UserNames.Clear();
        SettingsChanged = null;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void LoadBeforeScene()
    {
        EnsureLoaded();
    }

    /// <summary>
    /// Normalize an edited configuration and notify views. A menu slider can
    /// defer JSON serialization until Save, while programmatic changes persist
    /// immediately by default.
    /// </summary>
    public static void SetActive(CrosshairSettings settings,
        bool persistImmediately = true)
    {
        EnsureLoaded();
        active = settings == null ? CrosshairSettings.Defaults() : settings.Clone();
        active.Normalize();
        activeDirty = true;
        if (persistImmediately) PersistActive();
        SettingsChanged?.Invoke(active.Clone());
    }

    public static void ResetActive()
    {
        SetActive(CrosshairSettings.Defaults());
    }

    /// <summary>Flush pending edits, such as when the settings menu closes.</summary>
    public static void Save()
    {
        if (activeDirty) PersistActive();
        PlayerPrefs.Save();
    }

    /// <summary>Load a copy for preview. This never changes the active setting.</summary>
    public static bool TryLoadPreset(string name, out CrosshairSettings settings)
    {
        EnsureLoaded();
        settings = null;
        if (!TryCleanName(name, out string clean)) return false;

        int builtIn = BuiltInIndex(clean);
        if (builtIn >= 0)
        {
            settings = MakeBuiltIn(builtIn);
            return true;
        }

        int user = UserIndex(clean);
        if (user < 0) return false;
        settings = UserEntries[user].settings.Clone();
        return true;
    }

    /// <summary>
    /// Save a user preset. An existing user name requires overwrite=true from
    /// an explicit UI action; built-in names are always protected.
    /// </summary>
    public static bool SaveUserPreset(string name, CrosshairSettings settings,
        bool overwrite = false)
    {
        EnsureLoaded();
        if (settings == null || !TryCleanName(name, out string clean) ||
            BuiltInIndex(clean) >= 0) return false;

        int index = UserIndex(clean);
        if (index >= 0 && !overwrite) return false;
        if (index < 0 && UserEntries.Count >= MaxUserPresets) return false;

        CrosshairSettings normalized = settings.Clone();
        normalized.Normalize();
        if (index >= 0)
        {
            UserEntries[index].name = clean;
            UserEntries[index].settings = normalized;
            UserNames[index] = clean;
        }
        else
        {
            UserEntries.Add(new UserPresetEntry { name = clean, settings = normalized });
            UserNames.Add(clean);
        }
        PersistPresets();
        Save();
        return true;
    }

    /// <summary>Deletion is user-preset-only and requires confirmed=true.</summary>
    public static bool DeleteUserPreset(string name, bool confirmed)
    {
        EnsureLoaded();
        if (!confirmed || !TryCleanName(name, out string clean)) return false;
        int index = UserIndex(clean);
        if (index < 0) return false;
        UserEntries.RemoveAt(index);
        UserNames.RemoveAt(index);
        PersistPresets();
        Save();
        return true;
    }

    /// <summary>Copy a built-in or user preset into a new user name.</summary>
    public static bool DuplicatePreset(string sourceName, string newName)
    {
        if (!TryLoadPreset(sourceName, out CrosshairSettings settings)) return false;
        return SaveUserPreset(newName, settings, false);
    }

#if UNITY_EDITOR
    /// <summary>
    /// Isolates Editor verification from real preferences. Pass null to restore
    /// the production namespace. No data is deleted by this method.
    /// </summary>
    public static void UseStoragePrefixForTests(string prefix)
    {
        storagePrefix = string.IsNullOrEmpty(prefix)
            ? DefaultStoragePrefix : prefix;
        loaded = false;
        activeDirty = false;
        active = null;
        UserEntries.Clear();
        UserNames.Clear();
    }
#endif

    private static string ActiveKey => storagePrefix + ".Active";
    private static string PresetsKey => storagePrefix + ".Presets";

    private static void EnsureLoaded()
    {
        if (loaded) return;
        loaded = true;
        active = ReadActive();
        activeDirty = false;
        ReadPresets();
    }

    private static void PersistActive()
    {
        PlayerPrefs.SetString(ActiveKey, JsonUtility.ToJson(active));
        activeDirty = false;
    }

    private static CrosshairSettings ReadActive()
    {
        if (!PlayerPrefs.HasKey(ActiveKey)) return CrosshairSettings.Defaults();
        string json = PlayerPrefs.GetString(ActiveKey, string.Empty);
        return TryDeserializeSettings(json, out CrosshairSettings settings)
            ? settings : CrosshairSettings.Defaults();
    }

    private static bool TryDeserializeSettings(string json,
        out CrosshairSettings settings)
    {
        settings = null;
        if (string.IsNullOrEmpty(json) || json.Length > MaxSettingsJsonLength ||
            json[0] != '{') return false;
        try
        {
            SchemaProbe probe = JsonUtility.FromJson<SchemaProbe>(json);
            if (probe == null || probe.SchemaVersion < 1 ||
                probe.SchemaVersion > CrosshairSettings.CurrentSchemaVersion)
                return false;

            // FromJsonOverwrite retains current defaults for fields omitted by
            // version 1. All saved numeric values then pass safe normalization.
            settings = CrosshairSettings.Defaults();
            JsonUtility.FromJsonOverwrite(json, settings);
            if (probe.SchemaVersion == 1 && settings.Mode == CrosshairMode.Hybrid)
                settings.Mode = CrosshairMode.Static;
            settings.Normalize();
            return true;
        }
        catch (Exception)
        {
            settings = null;
            return false;
        }
    }

    private static void ReadPresets()
    {
        UserEntries.Clear();
        UserNames.Clear();
        if (!PlayerPrefs.HasKey(PresetsKey)) return;
        string json = PlayerPrefs.GetString(PresetsKey, string.Empty);
        if (string.IsNullOrEmpty(json) || json.Length > MaxPresetsJsonLength ||
            json[0] != '{') return;

        try
        {
            PresetDocument document = JsonUtility.FromJson<PresetDocument>(json);
            if (document == null || document.schemaVersion < 1 ||
                document.schemaVersion > PresetSchemaVersion ||
                document.entries == null) return;
            if (!TryFindJsonMember(json, 0, json.Length, "entries",
                    out int arrayStart, out int arrayEnd) ||
                json[arrayStart] != '[') return;

            int entryCursor = arrayStart + 1;
            for (int i = 0; i < document.entries.Length &&
                UserEntries.Count < MaxUserPresets; i++)
            {
                if (!TryReadNextPresetSettingsJson(json, ref entryCursor,
                        arrayEnd, out string settingsJson)) break;
                UserPresetEntry entry = document.entries[i];
                if (entry == null || settingsJson == null ||
                    !TryCleanName(entry.name, out string clean) ||
                    BuiltInIndex(clean) >= 0 || UserIndex(clean) >= 0) continue;

                // FromJson creates nested settings with zero/false for omitted
                // fields. Read that entry's JSON into a defaults instance so a
                // partially written preset keeps its explicit values while its
                // missing fields recover to current defaults.
                if (!TryDeserializePresetSettings(settingsJson,
                        document.schemaVersion, out CrosshairSettings settings))
                    continue;
                entry.name = clean;
                entry.settings = settings;
                UserEntries.Add(entry);
                UserNames.Add(clean);
            }
        }
        catch (Exception)
        {
            UserEntries.Clear();
            UserNames.Clear();
        }
    }

    private static void PersistPresets()
    {
        PresetDocument document = new PresetDocument
        {
            schemaVersion = PresetSchemaVersion,
            entries = UserEntries.ToArray()
        };
        PlayerPrefs.SetString(PresetsKey, JsonUtility.ToJson(document));
    }

    private static bool TryDeserializePresetSettings(string json,
        int documentVersion, out CrosshairSettings settings)
    {
        settings = null;
        if (string.IsNullOrEmpty(json) || json.Length > MaxSettingsJsonLength)
            return false;

        try
        {
            SchemaProbe probe = JsonUtility.FromJson<SchemaProbe>(json);
            if (probe == null) return false;
            int version = probe.SchemaVersion;
            // The first preset document did not require a nested version.
            if (version == 0 && documentVersion == 1) version = 1;
            if (version < 1 || version > CrosshairSettings.CurrentSchemaVersion)
                return false;

            settings = CrosshairSettings.Defaults();
            JsonUtility.FromJsonOverwrite(json, settings);
            settings.SchemaVersion = version;
            if (version == 1) MigrateV1Preset(settings);
            settings.Normalize();
            return true;
        }
        catch (Exception)
        {
            settings = null;
            return false;
        }
    }

    private static bool TryReadNextPresetSettingsJson(string json,
        ref int cursor, int arrayEnd, out string settingsJson)
    {
        settingsJson = null;
        SkipJsonWhitespace(json, ref cursor, arrayEnd);
        if (cursor >= arrayEnd || json[cursor] == ']') return false;
        int entryStart = cursor;
        if (!TrySkipJsonValue(json, ref cursor, arrayEnd, 0)) return false;
        if (json[entryStart] == '{' &&
            TryFindJsonMember(json, entryStart, cursor, "settings",
                out int valueStart, out int valueEnd) &&
            json[valueStart] == '{')
        {
            settingsJson = json.Substring(valueStart, valueEnd - valueStart);
        }
        SkipJsonWhitespace(json, ref cursor, arrayEnd);
        if (cursor < arrayEnd && json[cursor] == ',')
            cursor++;
        else if (cursor >= arrayEnd || json[cursor] != ']') return false;
        return true;
    }

    private static bool TryFindJsonMember(string json, int objectStart,
        int objectEnd, string memberName, out int valueStart, out int valueEnd)
    {
        valueStart = valueEnd = 0;
        if (objectStart >= objectEnd || json[objectStart] != '{') return false;
        int cursor = objectStart + 1;
        while (cursor < objectEnd)
        {
            SkipJsonWhitespace(json, ref cursor, objectEnd);
            if (cursor >= objectEnd || json[cursor] == '}') return false;
            int keyStart = cursor;
            if (!TrySkipJsonString(json, ref cursor, objectEnd)) return false;
            int keyLength = cursor - keyStart - 2;
            bool matches = keyLength == memberName.Length &&
                string.CompareOrdinal(json, keyStart + 1, memberName, 0,
                    keyLength) == 0;
            SkipJsonWhitespace(json, ref cursor, objectEnd);
            if (cursor >= objectEnd || json[cursor++] != ':') return false;
            SkipJsonWhitespace(json, ref cursor, objectEnd);
            int start = cursor;
            if (!TrySkipJsonValue(json, ref cursor, objectEnd, 0)) return false;
            if (matches)
            {
                valueStart = start;
                valueEnd = cursor;
                return true;
            }
            SkipJsonWhitespace(json, ref cursor, objectEnd);
            if (cursor >= objectEnd || json[cursor] != ',') return false;
            cursor++;
        }
        return false;
    }

    private static bool TrySkipJsonValue(string json, ref int cursor, int limit,
        int depth)
    {
        if (cursor >= limit || depth > 32) return false;
        char opening = json[cursor];
        if (opening == '"') return TrySkipJsonString(json, ref cursor, limit);
        if (opening == '{' || opening == '[')
        {
            char closing = opening == '{' ? '}' : ']';
            cursor++;
            while (cursor < limit)
            {
                SkipJsonWhitespace(json, ref cursor, limit);
                if (cursor < limit && json[cursor] == closing)
                {
                    cursor++;
                    return true;
                }
                if (opening == '{')
                {
                    if (!TrySkipJsonString(json, ref cursor, limit)) return false;
                    SkipJsonWhitespace(json, ref cursor, limit);
                    if (cursor >= limit || json[cursor++] != ':') return false;
                    SkipJsonWhitespace(json, ref cursor, limit);
                }
                if (!TrySkipJsonValue(json, ref cursor, limit, depth + 1))
                    return false;
                SkipJsonWhitespace(json, ref cursor, limit);
                if (cursor < limit && json[cursor] == closing)
                {
                    cursor++;
                    return true;
                }
                if (cursor >= limit || json[cursor++] != ',') return false;
            }
            return false;
        }

        int primitiveStart = cursor;
        while (cursor < limit && json[cursor] != ',' && json[cursor] != '}' &&
            json[cursor] != ']' && !char.IsWhiteSpace(json[cursor])) cursor++;
        return cursor > primitiveStart;
    }

    private static bool TrySkipJsonString(string json, ref int cursor, int limit)
    {
        if (cursor >= limit || json[cursor++] != '"') return false;
        while (cursor < limit)
        {
            char current = json[cursor++];
            if (current == '"') return true;
            if (current == '\\')
            {
                if (cursor >= limit) return false;
                cursor++;
            }
        }
        return false;
    }

    private static void SkipJsonWhitespace(string json, ref int cursor, int limit)
    {
        while (cursor < limit && char.IsWhiteSpace(json[cursor])) cursor++;
    }

    private static void MigrateV1Preset(CrosshairSettings settings)
    {
        // V1 contained appearance and mode fields; V2 added weapon policies
        // and outer/dynamic controls. Preserve positive legacy dynamic values
        // while restoring defaults for fields that were absent in V1.
        CrosshairSettings defaults = CrosshairSettings.Defaults();
        if (settings.Mode == CrosshairMode.Hybrid)
            settings.Mode = CrosshairMode.Static;
        if (settings.DynamicResponseSpeed <= 0f)
            settings.DynamicResponseSpeed = defaults.DynamicResponseSpeed;
        if (settings.DynamicExpansionScale <= 0f)
            settings.DynamicExpansionScale = defaults.DynamicExpansionScale;
        if (settings.DynamicMaxExpansion <= 0f)
            settings.DynamicMaxExpansion = defaults.DynamicMaxExpansion;
        if (settings.HybridOuterLength <= 0f)
            settings.HybridOuterLength = defaults.HybridOuterLength;
        if (settings.HybridOuterThickness <= 0f)
            settings.HybridOuterThickness = defaults.HybridOuterThickness;
        settings.ShowWhenReloading = defaults.ShowWhenReloading;
        settings.ShowWhenSprinting = defaults.ShowWhenSprinting;
        settings.ShowOnMelee = defaults.ShowOnMelee;
        settings.ShowOnUtility = defaults.ShowOnUtility;
        settings.HideWhenScoped = defaults.HideWhenScoped;
    }

    private static bool TryCleanName(string source, out string clean)
    {
        clean = null;
        if (string.IsNullOrEmpty(source)) return false;
        string trimmed = source.Trim();
        if (trimmed.Length == 0 || trimmed.Length > MaxNameLength) return false;
        for (int i = 0; i < trimmed.Length; i++)
            if (char.IsControl(trimmed[i])) return false;
        clean = trimmed;
        return true;
    }

    private static int BuiltInIndex(string name)
    {
        for (int i = 0; i < BuiltInNameArray.Length; i++)
            if (string.Equals(BuiltInNameArray[i], name,
                StringComparison.OrdinalIgnoreCase)) return i;
        return -1;
    }

    private static int UserIndex(string name)
    {
        for (int i = 0; i < UserNames.Count; i++)
            if (string.Equals(UserNames[i], name,
                StringComparison.OrdinalIgnoreCase)) return i;
        return -1;
    }

    private static CrosshairSettings MakeBuiltIn(int index)
    {
        CrosshairSettings settings = CrosshairSettings.Defaults();
        switch (index)
        {
            case 0: // Small static
                settings.Length = 3f;
                settings.Thickness = 1f;
                settings.Gap = 3f;
                settings.OutlineThickness = 0.75f;
                settings.Color = new Color(0.89f, 0.94f, 1f, 1f);
                break;
            case 2: // Center dot
                settings.CenterDot = true;
                settings.DotSize = 2.5f;
                settings.Length = 3f;
                settings.Gap = 5f;
                settings.Color = new Color(1f, 0.82f, 0.35f, 1f);
                break;
            case 3: // T-shaped
                settings.TShape = true;
                settings.Length = 6f;
                settings.Gap = 4f;
                settings.Color = new Color(0.25f, 0.9f, 1f, 1f);
                break;
            case 4: // Dynamic
                settings.Mode = CrosshairMode.Dynamic;
                settings.Length = 4f;
                settings.Gap = 4f;
                settings.DynamicResponseSpeed = 13f;
                settings.DynamicExpansionScale = 1f;
                settings.DynamicMaxExpansion = 80f;
                break;
            // Index 1 is the default Classic green configuration.
        }
        settings.Normalize();
        return settings;
    }
}
