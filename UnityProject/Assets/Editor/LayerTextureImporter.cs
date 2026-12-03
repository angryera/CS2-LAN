using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>Imports extracted Source 2 layer colors and blend masks with the right color space.</summary>
public sealed class LayerTextureImporter : AssetPostprocessor
{
    [Serializable]
    private sealed class ImageRole
    {
        public string uri;
        public string role;
    }

    [Serializable]
    private sealed class RoleManifest
    {
        public int version;
        public ImageRole[] images;
    }

    private void OnPreprocessTexture()
    {
        const string prefix = "Assets/Maps/LayerTextures/";
        if (!assetPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ||
            !assetPath.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        string manifestPath = Path.Combine(Directory.GetParent(Application.dataPath).FullName,
            "Assets", "Maps", "LayerTextures", "layer_texture_roles.json");
        if (!File.Exists(manifestPath))
        {
            return;
        }

        RoleManifest manifest = JsonUtility.FromJson<RoleManifest>(File.ReadAllText(manifestPath));
        if (manifest == null || manifest.version != 1 || manifest.images == null)
        {
            return;
        }

        string fileName = Path.GetFileName(assetPath);
        string role = null;
        foreach (ImageRole image in manifest.images)
        {
            if (image != null && string.Equals(image.uri, fileName, StringComparison.OrdinalIgnoreCase))
            {
                role = image.role;
                break;
            }
        }

        if (role == null)
        {
            return;
        }

        var importer = (TextureImporter)assetImporter;
        importer.textureType = TextureImporterType.Default;
        importer.sRGBTexture = role == "color";
        importer.mipmapEnabled = true;
        importer.wrapMode = TextureWrapMode.Repeat;
    }
}
