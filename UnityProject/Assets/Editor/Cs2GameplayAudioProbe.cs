using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>Checks that every exported gameplay cue imports as a usable AudioClip.</summary>
public static class Cs2GameplayAudioProbe
{
    private const string ManifestPath =
        "Assets/Resources/Sounds/gameplay-source-manifest.json";
    private const string ReloadManifestPath =
        "Assets/Resources/Sounds/reload-event-manifest.json";
    private const string ResourcesPrefix = "Assets/Resources/";

    [Serializable]
    private sealed class SoundManifest
    {
        public SoundEntry[] files;
    }

    [Serializable]
    private sealed class SoundEntry
    {
        public string source;
        public string unityPath;
        public string sha256;
    }

    [MenuItem("Tools/CS2 Viewer/Probe Gameplay Audio")]
    public static void RunBatch()
    {
        try
        {
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            TextAsset json = AssetDatabase.LoadAssetAtPath<TextAsset>(ManifestPath);
            Require(json != null, "gameplay audio manifest is missing");
            SoundManifest manifest = JsonUtility.FromJson<SoundManifest>(json.text);
            Require(manifest != null && manifest.files != null &&
                manifest.files.Length > 0, "gameplay audio manifest is empty");

            HashSet<string> paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < manifest.files.Length; i++)
            {
                SoundEntry entry = manifest.files[i];
                Require(entry != null && !string.IsNullOrEmpty(entry.source) &&
                    !string.IsNullOrEmpty(entry.sha256) &&
                    !string.IsNullOrEmpty(entry.unityPath),
                    "incomplete gameplay audio manifest entry " + i);
                string path = entry.unityPath;
                Require(path.StartsWith(ResourcesPrefix, StringComparison.Ordinal) &&
                    (path.EndsWith(".wav", StringComparison.OrdinalIgnoreCase) ||
                     path.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase)),
                    "invalid gameplay audio asset path: " + path);
                Require(paths.Add(path), "duplicate gameplay audio asset path: " + path);
                string resource = path.Substring(ResourcesPrefix.Length);
                resource = resource.Substring(0, resource.LastIndexOf('.'));
                AudioClip clip = Resources.Load<AudioClip>(resource);
                Require(clip != null && clip.samples > 0 &&
                    clip.frequency > 0 && clip.length > 0f,
                    "could not load gameplay cue: " + resource);
            }

            string[] required =
            {
                "Sounds/Movement/concrete_step", "Sounds/Movement/jump",
                "Sounds/Movement/land", "Sounds/Weapons/common_draw",
                "Sounds/Grenades/flash_explode",
                "Sounds/Grenades/flash_ring",
                "Sounds/Grenades/he_explode",
                "Sounds/Grenades/molotov_pin",
                "Sounds/Rounds/buy_start", "Sounds/Rounds/live_start"
            };
            foreach (string resource in required)
                Require(Resources.Load<AudioClip>(resource) != null,
                    "required gameplay cue is missing: " + resource);

            int reloadEventCount = ProbeReloadEvents();

            Debug.Log("CS2 Viewer: gameplay audio probe passed: " +
                manifest.files.Length + " source cues imported, " +
                reloadEventCount + " timed reload events verified.");
            if (Application.isBatchMode) EditorApplication.Exit(0);
        }
        catch (Exception exception)
        {
            Debug.LogError("CS2 Viewer: gameplay audio probe failed: " + exception);
            if (Application.isBatchMode) EditorApplication.Exit(1);
            else throw;
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static int ProbeReloadEvents()
    {
        TextAsset json = AssetDatabase.LoadAssetAtPath<TextAsset>(ReloadManifestPath);
        Require(json != null, "reload event manifest is missing");
        Cs2GameplayAudio.ReloadEventManifest manifest =
            JsonUtility.FromJson<Cs2GameplayAudio.ReloadEventManifest>(json.text);
        Require(manifest != null && manifest.weapons != null &&
            manifest.weapons.Length > 0, "reload event manifest is empty");

        HashSet<string> weapons = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        HashSet<string> normalReloads = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int eventCount = 0;
        foreach (Cs2GameplayAudio.ReloadWeapon weapon in manifest.weapons)
        {
            Require(weapon != null && !string.IsNullOrEmpty(weapon.weaponId) &&
                weapons.Add(weapon.weaponId), "duplicate or invalid reload weapon");
            Require(weapon.actions != null && weapon.actions.Length > 0,
                "reload weapon has no actions: " + weapon.weaponId);
            HashSet<string> actions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (Cs2GameplayAudio.ReloadAction action in weapon.actions)
            {
                Require(action != null && !string.IsNullOrEmpty(action.action) &&
                    actions.Add(action.action), "duplicate or invalid reload action: " +
                    weapon.weaponId);
                Require(action.events != null && action.events.Length > 0,
                    "reload action has no events: " + weapon.weaponId + " " + action.action);
                float previousTime = -1f;
                foreach (Cs2GameplayAudio.ReloadEvent cue in action.events)
                {
                    Require(cue != null && !string.IsNullOrEmpty(cue.path),
                        "reload event path is missing: " + weapon.weaponId);
                    Require(cue.time >= previousTime && cue.time >= 0f && cue.time <= 1f,
                        "reload events are unsorted or outside [0,1]: " +
                        weapon.weaponId + " " + action.action);
                    Require(cue.volume > 0f && cue.pitch > 0f,
                        "reload event has invalid volume or pitch: " + cue.path);
                    Require(cue.delaySeconds >= 0f,
                        "reload event has a negative delay: " + cue.path);
                    Require(cue.volumeRandomMin <= cue.volumeRandomMax &&
                        cue.pitchRandomMin <= cue.pitchRandomMax &&
                        cue.volume + cue.volumeRandomMin > 0f &&
                        cue.pitch + cue.pitchRandomMin > 0f,
                        "reload event has invalid random range: " + cue.path);
                    Require(cue.positionOffset == null ||
                        cue.positionOffset.Length == 3,
                        "reload event position offset must have 3 values: " + cue.path);
                    Require(Resources.Load<AudioClip>(cue.path) != null,
                        "reload event clip is missing: " + cue.path);
                    if (cue.variants != null)
                        foreach (string variant in cue.variants)
                            Require(!string.IsNullOrEmpty(variant) &&
                                Resources.Load<AudioClip>(variant) != null,
                                "reload event variant is missing: " + variant);
                    previousTime = cue.time;
                    eventCount++;
                }
                if (string.Equals(action.action, "reload", StringComparison.OrdinalIgnoreCase))
                    normalReloads.Add(weapon.weaponId);
            }
        }

        foreach (Cs2WeaponCatalog.WeaponInfo weapon in Cs2WeaponCatalog.AllWeapons)
            if (weapon.ReloadSeconds > 0f && weapon.MagazineSize > 0 &&
                weapon.ReserveAmmo > 0 && !weapon.IsConsumable)
                Require(normalReloads.Contains(weapon.Id),
                    "playable weapon lacks a normal reload timeline: " + weapon.Id);
        return eventCount;
    }
}
