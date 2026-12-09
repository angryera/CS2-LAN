using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using Newtonsoft.Json.Linq;

/// <summary>
/// Applies the glTF color-space roles to the external CS2 viewmodel images.
/// These PNGs are loaded by glTFast from Unity's AssetDatabase, so the Unity
/// texture importer settings must agree with the roles in the adjacent glTF.
/// </summary>
public sealed class ViewmodelTextureImporter : AssetPostprocessor
{
    private const string ViewmodelRoot = "Assets/Resources/Viewmodels/";

    [Flags]
    private enum TextureRole
    {
        None = 0,
        Color = 1,
        LinearData = 2,
        Normal = 4,
    }

    private sealed class RoleCache
    {
        public string GltfPath;
        public DateTime LastWriteTime;
        public Dictionary<string, TextureRole> Roles;
    }

    private static readonly Dictionary<string, RoleCache> Cache =
        new Dictionary<string, RoleCache>(StringComparer.OrdinalIgnoreCase);

    private void OnPreprocessTexture()
    {
        if (!assetPath.StartsWith(ViewmodelRoot, StringComparison.OrdinalIgnoreCase) ||
            !assetPath.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
            return;

        TextureRole role = GetRole(assetPath);
        if (role == TextureRole.None) return;

        TextureImporter importer = (TextureImporter)assetImporter;
        if ((role & TextureRole.Normal) != 0)
        {
            // Unity's normal-map importer packs the texture as expected by
            // glTFast's built-in shader and disables sRGB sampling.
            importer.textureType = TextureImporterType.NormalMap;
            importer.sRGBTexture = false;
        }
        else
        {
            importer.textureType = TextureImporterType.Default;
            // Occlusion and metallic/roughness values are linear data. sRGB
            // decoding would make roughness far too low in the Linear project.
            importer.sRGBTexture = (role & TextureRole.LinearData) == 0;
        }
    }

    private static TextureRole GetRole(string assetPath)
    {
        string projectRoot = Directory.GetParent(Application.dataPath).FullName;
        string physicalPath = Path.GetFullPath(Path.Combine(projectRoot, assetPath));
        string directory = Path.GetDirectoryName(physicalPath);
        string[] gltfPaths = Directory.GetFiles(directory, "*.gltf");
        TextureRole role = TextureRole.None;
        foreach (string gltfPath in gltfPaths)
        {
            DateTime lastWrite = File.GetLastWriteTimeUtc(gltfPath);
            RoleCache cached;
            if (!Cache.TryGetValue(gltfPath, out cached) ||
                cached.LastWriteTime != lastWrite)
            {
                cached = new RoleCache
                {
                    GltfPath = gltfPath,
                    LastWriteTime = lastWrite,
                    Roles = ReadRoles(gltfPath),
                };
                Cache[gltfPath] = cached;
            }
            TextureRole gltfRole;
            if (cached.Roles.TryGetValue(physicalPath, out gltfRole))
                role |= gltfRole;
        }
        return role;
    }

    private static Dictionary<string, TextureRole> ReadRoles(string gltfPath)
    {
        var roles = new Dictionary<string, TextureRole>(StringComparer.OrdinalIgnoreCase);
        JObject gltf = JObject.Parse(File.ReadAllText(gltfPath));
        JArray materials = gltf["materials"] as JArray;
        JArray textures = gltf["textures"] as JArray;
        JArray images = gltf["images"] as JArray;
        if (materials == null || textures == null || images == null)
            return roles;

        foreach (JToken material in materials)
        {
            if (material == null) continue;
            JToken pbr = material["pbrMetallicRoughness"];
            Mark(pbr?["baseColorTexture"], TextureRole.Color);
            Mark(pbr?["metallicRoughnessTexture"], TextureRole.LinearData);
            Mark(material["normalTexture"], TextureRole.Normal);
            Mark(material["occlusionTexture"], TextureRole.LinearData);
            Mark(material["emissiveTexture"], TextureRole.Color);
        }
        return roles;

        void Mark(JToken reference, TextureRole role)
        {
            int? textureIndex = reference?["index"]?.Value<int>();
            if (!textureIndex.HasValue || textureIndex.Value < 0 ||
                textureIndex.Value >= textures.Count)
                return;
            int? imageIndex = textures[textureIndex.Value]?["source"]?.Value<int>();
            if (!imageIndex.HasValue || imageIndex.Value < 0 || imageIndex.Value >= images.Count)
                return;
            string uri = images[imageIndex.Value]?["uri"]?.Value<string>();
            if (string.IsNullOrEmpty(uri) || uri.StartsWith("data:", StringComparison.Ordinal))
                return;
            string imagePath = Path.GetFullPath(Path.Combine(
                Path.GetDirectoryName(gltfPath), Uri.UnescapeDataString(uri.Replace('/', Path.DirectorySeparatorChar))));
            TextureRole previous;
            roles.TryGetValue(imagePath, out previous);
            roles[imagePath] = previous | role;
        }
    }

    [MenuItem("Tools/CS2 Viewer/Reimport Viewmodel Textures")]
    public static void ReimportAllViewmodelTextures()
    {
        int count = 0;
        foreach (string path in GetAllViewmodelPngPaths())
        {
            if (GetRole(path) == TextureRole.None)
                continue;
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            count++;
        }
        Debug.Log("CS2 Viewer: Reimported " + count + " viewmodel textures with glTF color-space roles.");
    }

    [MenuItem("Tools/CS2 Viewer/Repair Viewmodel Texture Roles")]
    public static void RepairIncorrectViewmodelTextures()
    {
        int checkedCount = 0;
        int repairedCount = 0;
        foreach (string path in GetAllViewmodelPngPaths())
        {
            TextureRole role = GetRole(path);
            if (role == TextureRole.None) continue;
            TextureImporter importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer == null) throw new InvalidOperationException("Missing texture importer: " + path);
            checkedCount++;
            if (HasCorrectSettings(importer, role)) continue;
            AssetDatabase.ImportAsset(path,
                ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
            importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer == null || !HasCorrectSettings(importer, role))
                throw new InvalidOperationException("Could not repair viewmodel texture role: " + path);
            repairedCount++;
            Debug.Log("CS2 Viewer: Repaired " + path + " as " + role);
        }
        Debug.Log("CS2 Viewer: Checked " + checkedCount +
            " viewmodel textures; repaired " + repairedCount + " incorrect import roles.");
    }

    private static bool HasCorrectSettings(TextureImporter importer, TextureRole role)
    {
        if ((role & TextureRole.Normal) != 0)
            return importer.textureType == TextureImporterType.NormalMap &&
                !importer.sRGBTexture;
        return importer.textureType == TextureImporterType.Default &&
            importer.sRGBTexture == ((role & TextureRole.LinearData) == 0);
    }

    private static IEnumerable<string> GetAllViewmodelPngPaths()
    {
        string root = Path.Combine(Application.dataPath, "Resources", "Viewmodels");
        foreach (string file in Directory.GetFiles(root, "*.png", SearchOption.AllDirectories))
            yield return "Assets" + file.Substring(Application.dataPath.Length).Replace('\\', '/');
    }
}
