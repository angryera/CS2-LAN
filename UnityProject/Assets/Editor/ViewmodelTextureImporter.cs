using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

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

    [Serializable]
    private sealed class GltfDocument
    {
        public GltfImage[] images;
        public GltfTexture[] textures;
        public GltfMaterial[] materials;
    }

    [Serializable]
    private sealed class GltfImage { public string uri; }

    [Serializable]
    private sealed class GltfTexture { public int source; }

    [Serializable]
    private sealed class GltfTextureInfo { public int index; }

    [Serializable]
    private sealed class GltfPbr
    {
        public GltfTextureInfo baseColorTexture;
        public GltfTextureInfo metallicRoughnessTexture;
    }

    [Serializable]
    private sealed class GltfMaterial
    {
        public GltfPbr pbrMetallicRoughness;
        public GltfTextureInfo normalTexture;
        public GltfTextureInfo occlusionTexture;
        public GltfTextureInfo emissiveTexture;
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
        GltfDocument gltf = JsonUtility.FromJson<GltfDocument>(File.ReadAllText(gltfPath));
        if (gltf == null || gltf.materials == null ||
            gltf.textures == null || gltf.images == null)
            return roles;

        foreach (GltfMaterial material in gltf.materials)
        {
            if (material == null) continue;
            if (material.pbrMetallicRoughness != null)
            {
                Mark(material.pbrMetallicRoughness.baseColorTexture, TextureRole.Color);
                Mark(material.pbrMetallicRoughness.metallicRoughnessTexture,
                    TextureRole.LinearData);
            }
            Mark(material.normalTexture, TextureRole.Normal);
            Mark(material.occlusionTexture, TextureRole.LinearData);
            Mark(material.emissiveTexture, TextureRole.Color);
        }
        return roles;

        void Mark(GltfTextureInfo reference, TextureRole role)
        {
            if (reference == null || reference.index < 0 ||
                reference.index >= gltf.textures.Length)
                return;
            int imageIndex = gltf.textures[reference.index].source;
            if (imageIndex < 0 || imageIndex >= gltf.images.Length)
                return;
            string uri = gltf.images[imageIndex].uri;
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
        foreach (string guid in AssetDatabase.FindAssets("t:Texture2D", new[] { ViewmodelRoot.TrimEnd('/') }))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            if (!path.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ||
                GetRole(path) == TextureRole.None)
                continue;
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            count++;
        }
        Debug.Log("CS2 Viewer: Reimported " + count + " viewmodel textures with glTF color-space roles.");
    }
}
