using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Fills glTF material slots that are empty even though the image file is on disk.
/// Does not invent textures for slots the source file never referenced.
/// </summary>
public static class TextureSlotRepair
{
    public static void CheckViewmodels()
    {
        string tablePath = Path.Combine(Directory.GetParent(Application.dataPath).FullName, "Logs", "expected-textures.tsv");
        var byAsset = new Dictionary<string, Dictionary<string, List<SlotExpect>>>(StringComparer.OrdinalIgnoreCase);
        foreach (string line in File.ReadAllLines(tablePath))
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            string[] parts = line.Split('\t');
            if (parts.Length != 4 || parts[0].IndexOf("/Viewmodels/", StringComparison.OrdinalIgnoreCase) < 0)
                continue;
            Dictionary<string, List<SlotExpect>> materials;
            if (!byAsset.TryGetValue(parts[0], out materials))
            {
                materials = new Dictionary<string, List<SlotExpect>>(StringComparer.Ordinal);
                byAsset.Add(parts[0], materials);
            }
            List<SlotExpect> slots;
            if (!materials.TryGetValue(parts[1], out slots))
            {
                slots = new List<SlotExpect>();
                materials.Add(parts[1], slots);
            }
            slots.Add(new SlotExpect { Slot = parts[2], TexturePath = parts[3] });
        }

        int examined = 0;
        int set = 0;
        int empty = 0;
        var report = new StringBuilder();
        foreach (KeyValuePair<string, Dictionary<string, List<SlotExpect>>> asset in byAsset)
        {
            Debug.Log("CS2 Viewer: viewmodel check " + asset.Key);
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(asset.Key);
            var found = new Dictionary<string, Material>(StringComparer.Ordinal);
            if (prefab != null)
            {
                foreach (Renderer renderer in prefab.GetComponentsInChildren<Renderer>(true))
                {
                    Material[] materials = renderer.sharedMaterials;
                    for (int i = 0; i < materials.Length; i++)
                    {
                        if (materials[i] != null && !found.ContainsKey(materials[i].name))
                            found.Add(materials[i].name, materials[i]);
                    }
                }
            }
            foreach (KeyValuePair<string, List<SlotExpect>> entry in asset.Value)
            {
                Material material;
                found.TryGetValue(entry.Key, out material);
                foreach (SlotExpect expect in entry.Value)
                {
                    examined++;
                    if (material != null && material.HasProperty(expect.Slot) && material.GetTexture(expect.Slot) != null)
                        set++;
                    else
                    {
                        empty++;
                        if (report.Length < 4000)
                            report.Append(asset.Key).Append(" ").Append(entry.Key).Append(" ").Append(expect.Slot).Append(" empty\n");
                    }
                }
            }
            EditorUtility.UnloadUnusedAssetsImmediate();
        }
        string text = "viewmodelSlots=" + examined + " set=" + set + " empty=" + empty + "\n" + report;
        File.WriteAllText(Path.Combine(Directory.GetParent(Application.dataPath).FullName, "Logs", "viewmodel-texture-report.txt"), text);
        Debug.Log("CS2 Viewer: " + text);
        EditorApplication.Exit(empty == 0 ? 0 : 2);
    }

    public static void RepairAndRender()
    {
        try
        {
            string report = Repair();
            Debug.Log("CS2 Viewer: texture slots\n" + report);
            Cs2UrpPlayProbe.AuditEditMode();
        }
        catch (Exception exception)
        {
            Debug.LogError("CS2 Viewer: texture slot repair failed.\n" + exception);
            EditorApplication.Exit(1);
        }
    }

    public static string Repair()
    {
        AssetDatabase.Refresh();
        string tablePath = Path.Combine(Directory.GetParent(Application.dataPath).FullName, "Logs", "expected-textures.tsv");
        if (!File.Exists(tablePath))
            throw new FileNotFoundException("Expected texture table is missing.", tablePath);

        var byAsset = new Dictionary<string, Dictionary<string, List<SlotExpect>>>(StringComparer.OrdinalIgnoreCase);
        foreach (string line in File.ReadAllLines(tablePath))
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            string[] parts = line.Split('\t');
            if (parts.Length != 4) continue;
            Dictionary<string, List<SlotExpect>> materials;
            if (!byAsset.TryGetValue(parts[0], out materials))
            {
                materials = new Dictionary<string, List<SlotExpect>>(StringComparer.Ordinal);
                byAsset.Add(parts[0], materials);
            }
            List<SlotExpect> slots;
            if (!materials.TryGetValue(parts[1], out slots))
            {
                slots = new List<SlotExpect>();
                materials.Add(parts[1], slots);
            }
            slots.Add(new SlotExpect { Slot = parts[2], TexturePath = parts[3] });
        }

        int examined = 0;
        int alreadySet = 0;
        int fixedSlots = 0;
        int missingFiles = 0;
        var missing = new List<string>();
        var fixes = new List<string>();
        var reimport = new List<string>();

        foreach (KeyValuePair<string, Dictionary<string, List<SlotExpect>>> asset in byAsset)
        {
            if (SkipAsset(asset.Key))
                continue;
            Debug.Log("CS2 Viewer: texture check " + asset.Key);
            var materials = new Dictionary<string, Material>(StringComparer.Ordinal);
            foreach (UnityEngine.Object obj in AssetDatabase.LoadAllAssetsAtPath(asset.Key))
            {
                Material material = obj as Material;
                if (material != null && !materials.ContainsKey(material.name))
                    materials.Add(material.name, material);
            }
            foreach (KeyValuePair<string, List<SlotExpect>> entry in asset.Value)
            {
                Material material;
                materials.TryGetValue(entry.Key, out material);
                foreach (SlotExpect expect in entry.Value)
                {
                    examined++;
                    bool fileMissing = expect.TexturePath.StartsWith("MISSING:", StringComparison.Ordinal);
                    if (fileMissing)
                    {
                        missingFiles++;
                        if (missing.Count < 80)
                            missing.Add(entry.Key + " " + expect.Slot + " " + expect.TexturePath.Substring(8));
                        continue;
                    }
                    if (material == null)
                    {
                        if (missing.Count < 80)
                            missing.Add("no Unity material " + entry.Key + " in " + asset.Key);
                        continue;
                    }
                    if (!material.HasProperty(expect.Slot))
                        continue;
                    if (material.GetTexture(expect.Slot) != null)
                    {
                        alreadySet++;
                        continue;
                    }
                    Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>(expect.TexturePath);
                    if (texture == null)
                    {
                        missingFiles++;
                        if (missing.Count < 80)
                            missing.Add(expect.TexturePath + " (file listed but Unity has no texture)");
                        continue;
                    }
                    material.SetTexture(expect.Slot, texture);
                    EditorUtility.SetDirty(material);
                    fixedSlots++;
                    if (fixes.Count < 40)
                        fixes.Add(entry.Key + " " + expect.Slot + " <- " + expect.TexturePath);
                    if (!reimport.Contains(asset.Key))
                        reimport.Add(asset.Key);
                }
            }
            materials.Clear();
            EditorUtility.UnloadUnusedAssetsImmediate();
        }

        if (fixedSlots > 0)
        {
            AssetDatabase.StartAssetEditing();
            try
            {
                for (int i = 0; i < reimport.Count; i++)
                    AssetDatabase.ImportAsset(reimport[i], ImportAssetOptions.ForceUpdate);
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
            }
        }

        int stillEmpty = CountStillEmpty(byAsset);
        var report = new StringBuilder();
        report.Append("examinedSlots=").Append(examined);
        report.Append(" alreadySet=").Append(alreadySet);
        report.Append(" assignedBeforeReimport=").Append(fixedSlots);
        report.Append(" reimported=").Append(reimport.Count);
        report.Append(" stillEmptyAfterReimport=").Append(stillEmpty);
        report.Append(" missingFiles=").Append(missingFiles);
        report.Append("\nfixes:\n");
        for (int i = 0; i < fixes.Count; i++)
            report.Append("  ").Append(fixes[i]).Append('\n');
        report.Append("missing:\n");
        for (int i = 0; i < missing.Count; i++)
            report.Append("  ").Append(missing[i]).Append('\n');
        string text = report.ToString();
        string output = Path.Combine(Directory.GetParent(Application.dataPath).FullName, "Logs", "texture-slot-report.txt");
        File.WriteAllText(output, text);
        return text;
    }

    private static int CountStillEmpty(Dictionary<string, Dictionary<string, List<SlotExpect>>> byAsset)
    {
        int empty = 0;
        foreach (KeyValuePair<string, Dictionary<string, List<SlotExpect>>> asset in byAsset)
        {
            if (SkipAsset(asset.Key))
                continue;
            var materials = new Dictionary<string, Material>(StringComparer.Ordinal);
            foreach (UnityEngine.Object obj in AssetDatabase.LoadAllAssetsAtPath(asset.Key))
            {
                Material material = obj as Material;
                if (material != null && !materials.ContainsKey(material.name))
                    materials.Add(material.name, material);
            }
            foreach (KeyValuePair<string, List<SlotExpect>> entry in asset.Value)
            {
                Material material;
                if (!materials.TryGetValue(entry.Key, out material) || material == null)
                    continue;
                foreach (SlotExpect expect in entry.Value)
                {
                    if (expect.TexturePath.StartsWith("MISSING:", StringComparison.Ordinal))
                        continue;
                    if (material.HasProperty(expect.Slot) && material.GetTexture(expect.Slot) == null)
                        empty++;
                }
            }
        }
        return empty;
    }

    private static bool SkipAsset(string assetPath)
    {
        return assetPath.IndexOf("/collision/", StringComparison.OrdinalIgnoreCase) >= 0 ||
            assetPath.IndexOf("/Viewmodels/", StringComparison.OrdinalIgnoreCase) >= 0 ||
            assetPath.IndexOf("/Agents/", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private struct SlotExpect
    {
        public string Slot;
        public string TexturePath;
    }
}
