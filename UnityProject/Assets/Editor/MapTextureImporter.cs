using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>Applies glTF image roles to exported CS2 map textures.</summary>
public sealed class MapTextureImporter : AssetPostprocessor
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

    private sealed class CachedRoles
    {
        public DateTime modifiedUtc;
        public Dictionary<string, string> roles;
    }

    private static readonly Dictionary<string, CachedRoles> Cache =
        new Dictionary<string, CachedRoles>(StringComparer.OrdinalIgnoreCase);

    private void OnPreprocessTexture()
    {
        const string mapPrefix = "Assets/Maps/";
        if (!assetPath.StartsWith(mapPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        string remainder = assetPath.Substring(mapPrefix.Length);
        int separator = remainder.IndexOf('/');
        if (separator <= 0 || !remainder.Substring(separator + 1).StartsWith("parts/", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        string mapName = remainder.Substring(0, separator);
        string relativeImagePath = remainder.Substring(separator + 1 + "parts/".Length);
        string manifestAssetPath = mapPrefix + mapName + "/parts/" + mapName + "_texture_roles.json";
        string projectRoot = Directory.GetParent(Application.dataPath).FullName;
        string manifestPath = Path.Combine(projectRoot, manifestAssetPath.Replace('/', Path.DirectorySeparatorChar));
        if (!File.Exists(manifestPath))
        {
            // Source 2 Viewer occasionally exports <map>_d.gltf instead.
            manifestAssetPath = mapPrefix + mapName + "/parts/" + mapName + "_d_texture_roles.json";
            manifestPath = Path.Combine(projectRoot, manifestAssetPath.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(manifestPath))
            {
                return;
            }
        }

        DateTime modifiedUtc = File.GetLastWriteTimeUtc(manifestPath);
        if (!Cache.TryGetValue(manifestPath, out CachedRoles cached) || cached.modifiedUtc != modifiedUtc)
        {
            RoleManifest manifest = JsonUtility.FromJson<RoleManifest>(File.ReadAllText(manifestPath));
            if (manifest == null || manifest.version != 1 || manifest.images == null)
            {
                Debug.LogError("CS2 Viewer: Invalid texture-role manifest at " + manifestAssetPath);
                return;
            }
            var roles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (ImageRole image in manifest.images)
            {
                if (image != null && !string.IsNullOrEmpty(image.uri) && !string.IsNullOrEmpty(image.role))
                {
                    roles[image.uri.Replace('\\', '/')] = image.role;
                }
            }
            cached = new CachedRoles { modifiedUtc = modifiedUtc, roles = roles };
            Cache[manifestPath] = cached;
        }

        if (!cached.roles.TryGetValue(relativeImagePath, out string role))
        {
            return;
        }

        var importer = (TextureImporter)assetImporter;
        switch (role)
        {
            case "normal":
                importer.textureType = TextureImporterType.NormalMap;
                importer.sRGBTexture = false;
                break;
            case "data":
                importer.textureType = TextureImporterType.Default;
                importer.sRGBTexture = false;
                break;
            case "color":
                importer.textureType = TextureImporterType.Default;
                importer.sRGBTexture = true;
                break;
            default:
                Debug.LogError("CS2 Viewer: Unknown texture role '" + role + "' in " + manifestAssetPath);
                break;
        }
    }
}
