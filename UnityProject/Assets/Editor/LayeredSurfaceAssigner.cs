using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Points layered Source 2 wall materials at the second color and the blend mask.
/// glTFast only exported the first color, so these walls were a single plaster texture.
/// </summary>
public sealed class LayeredSurfaceAssigner : AssetPostprocessor
{
    private const string ManifestPath = "Assets/Maps/LayerTextures/layered_surfaces.json";
    private const string ShaderName = "CS2/LayeredSurface";
    private static int applyDepth;

    [Serializable]
    private sealed class Vec2
    {
        public float x;
        public float y;
    }

    [Serializable]
    private sealed class Vec4
    {
        public float x;
        public float y;
        public float z;
        public float w;
    }

    [Serializable]
    private sealed class SurfaceEntry
    {
        public string map;
        public string material;
        public string layer2;
        public string blend;
        public float fancy;
        public float softness;
        public float borderOffset;
        public float borderSoftness;
        public float borderStrength;
        public Vec4 borderTint;
        public Vec4 layer2Tint;
        public float hasOrm;
        public float hasNormal;
        public Vec2 layer2Scale;
        public Vec2 layer2Offset;
        public float layer2Rotation;
        public Vec2 layer2Center;
        public Vec2 blendScale;
        public Vec2 blendOffset;
        public float blendRotation;
        public Vec2 blendCenter;
    }

    [Serializable]
    private sealed class SurfaceManifest
    {
        public int version;
        public SurfaceEntry[] surfaces;
    }

    public static void ApplyAll()
    {
        Apply(null);
    }

    private static void OnPostprocessAllAssets(
        string[] importedAssets, string[] deletedAssets, string[] movedAssets, string[] movedFromAssetPaths)
    {
        if (applyDepth > 0 || importedAssets == null)
        {
            return;
        }

        bool relevant = false;
        foreach (string imported in importedAssets)
        {
            if (IsMapGltf(imported))
            {
                relevant = true;
                break;
            }
        }

        if (relevant)
        {
            ApplyPaths(importedAssets);
        }
    }

    private static void Apply(string onlyMap)
    {
        var paths = new List<string>();
        foreach (string map in new[] { "de_dust2", "de_inferno", "de_nuke" })
        {
            if (onlyMap != null && map != onlyMap)
            {
                continue;
            }

            string parts = Path.Combine(Directory.GetParent(Application.dataPath).FullName, "Assets", "Maps", map, "parts");
            if (!Directory.Exists(parts))
            {
                continue;
            }

            foreach (string file in Directory.GetFiles(parts, "*.gltf"))
            {
                paths.Add("Assets/Maps/" + map + "/parts/" + Path.GetFileName(file));
            }
        }

        ApplyPaths(paths);
    }

    private static void ApplyPaths(IEnumerable<string> assetPaths)
    {
        if (applyDepth > 0)
        {
            return;
        }

        SurfaceManifest manifest = LoadManifest();
        if (manifest == null)
        {
            return;
        }

        Shader shader = Shader.Find(ShaderName);
        if (shader == null)
        {
            Debug.LogError("CS2 Viewer: " + ShaderName + " is not imported.");
            return;
        }

        var lookup = new Dictionary<string, SurfaceEntry>(StringComparer.Ordinal);
        foreach (SurfaceEntry entry in manifest.surfaces)
        {
            if (entry == null || string.IsNullOrEmpty(entry.map) || string.IsNullOrEmpty(entry.material))
            {
                continue;
            }

            lookup[entry.map + "/" + entry.material] = entry;
        }

        applyDepth++;
        try
        {
            int applied = 0;
            foreach (string path in assetPaths)
            {
                if (!IsMapGltf(path))
                {
                    continue;
                }

                string map = MapName(path);
                foreach (UnityEngine.Object asset in AssetDatabase.LoadAllAssetsAtPath(path))
                {
                    Material material = asset as Material;
                    if (material == null || !lookup.TryGetValue(map + "/" + material.name, out SurfaceEntry entry))
                    {
                        continue;
                    }

                    if (Assign(material, shader, entry))
                    {
                        applied++;
                    }
                }
            }

            if (applied > 0)
            {
                AssetDatabase.SaveAssets();
            }

            Debug.Log("CS2 Viewer: layered surface materials assigned: " + applied);
        }
        finally
        {
            applyDepth--;
        }
    }

    private static bool IsMapGltf(string path)
    {
        return path.EndsWith(".gltf", StringComparison.OrdinalIgnoreCase) &&
            path.IndexOf("/Maps/", StringComparison.OrdinalIgnoreCase) >= 0 &&
            path.IndexOf("/parts/", StringComparison.OrdinalIgnoreCase) >= 0 &&
            path.IndexOf("/collision/", StringComparison.OrdinalIgnoreCase) < 0;
    }

    private static string MapName(string path)
    {
        const string marker = "/Maps/";
        int start = path.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        int nameStart = start + marker.Length;
        int nameEnd = path.IndexOf('/', nameStart);
        return path.Substring(nameStart, nameEnd - nameStart);
    }

    private static bool Assign(Material material, Shader shader, SurfaceEntry entry)
    {
        Texture layer2 = AssetDatabase.LoadAssetAtPath<Texture>(entry.layer2);
        Texture blend = AssetDatabase.LoadAssetAtPath<Texture>(entry.blend);
        if (layer2 == null || blend == null)
        {
            Debug.LogWarning("CS2 Viewer: missing layer texture for " + entry.map + "/" + entry.material);
            return false;
        }

        Texture baseColor = material.HasProperty("baseColorTexture") ? material.GetTexture("baseColorTexture") : null;
        Texture normal = material.HasProperty("normalTexture") ? material.GetTexture("normalTexture") : null;
        Texture orm = material.HasProperty("metallicRoughnessTexture") ? material.GetTexture("metallicRoughnessTexture") : null;
        Color factor = material.HasProperty("baseColorFactor") ? material.GetColor("baseColorFactor") : Color.white;
        float normalScale = material.HasProperty("normalTexture_scale") ? material.GetFloat("normalTexture_scale") : 1f;

        material.shader = shader;
        if (baseColor != null) material.SetTexture("baseColorTexture", baseColor);
        material.SetColor("baseColorFactor", factor);
        if (normal != null) material.SetTexture("normalTexture", normal);
        material.SetFloat("normalTexture_scale", normalScale);
        if (orm != null) material.SetTexture("metallicRoughnessTexture", orm);
        material.SetTexture("layer2ColorTexture", layer2);
        material.SetTexture("blendModulationTexture", blend);
        material.SetFloat("_FancyBlending", entry.fancy);
        material.SetFloat("_BlendSoftness", entry.softness);
        material.SetFloat("_HasOrm", orm != null ? 1f : 0f);
        material.SetFloat("_LayerBorderOffset", entry.borderOffset);
        material.SetFloat("_LayerBorderSoftness", entry.borderSoftness);
        material.SetFloat("_LayerBorderStrength", entry.borderStrength);
        material.SetColor("_LayerBorderTint", ToColor(entry.borderTint));
        material.SetColor("_Layer2Tint", ToColor(entry.layer2Tint));
        material.SetVector("_Layer2Scale", ToVector(entry.layer2Scale));
        material.SetVector("_Layer2Offset", ToVector(entry.layer2Offset));
        material.SetFloat("_Layer2Rotation", entry.layer2Rotation);
        material.SetVector("_Layer2Center", ToVector(entry.layer2Center));
        material.SetVector("_BlendScale", ToVector(entry.blendScale));
        material.SetVector("_BlendOffset", ToVector(entry.blendOffset));
        material.SetFloat("_BlendRotation", entry.blendRotation);
        material.SetVector("_BlendCenter", ToVector(entry.blendCenter));
        if (normal != null && entry.hasNormal > 0.5f)
        {
            material.EnableKeyword("_NORMALMAP");
        }
        else
        {
            material.DisableKeyword("_NORMALMAP");
        }

        EditorUtility.SetDirty(material);
        return true;
    }

    private static SurfaceManifest LoadManifest()
    {
        string projectRoot = Directory.GetParent(Application.dataPath).FullName;
        string path = Path.Combine(projectRoot, ManifestPath.Replace('/', Path.DirectorySeparatorChar));
        if (!File.Exists(path))
        {
            return null;
        }

        SurfaceManifest manifest = JsonUtility.FromJson<SurfaceManifest>(File.ReadAllText(path));
        if (manifest == null || manifest.version != 1 || manifest.surfaces == null)
        {
            Debug.LogError("CS2 Viewer: invalid layered surface manifest.");
            return null;
        }

        return manifest;
    }

    private static Color ToColor(Vec4 value)
    {
        if (value == null) return Color.white;
        return new Color(value.x, value.y, value.z, value.w <= 0f ? 1f : value.w);
    }

    private static Vector4 ToVector(Vec2 value)
    {
        if (value == null) return new Vector4(1f, 1f, 0f, 0f);
        return new Vector4(value.x, value.y, 0f, 0f);
    }
}
