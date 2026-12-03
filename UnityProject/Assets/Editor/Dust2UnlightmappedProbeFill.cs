using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

/// <summary>
/// Applies a texture-colored emissive fill to Dust2 meshes that have no lightmap
/// UVs. CS2 lights those with probe volumes; without UV2 the irradiance atlas
/// never reaches them, so wires/windows/leaves in part_006 read nearly black.
/// </summary>
public static class Dust2UnlightmappedProbeFill
{
    private const string ScenePath = "Assets/Scenes/de_dust2.unity";
    private const string MaterialFolder = "Assets/Materials/ProbeFill";
    private const string FilledPrefix = "Dust2ProbeFill_";
    private static readonly Color FillColor = new Color(0.18f, 0.17f, 0.15f, 1f);
    private static readonly HashSet<string> SkipMaterialNames = new HashSet<string>(StringComparer.Ordinal)
    {
        "Dust2WindowBarProbeFill",
        "Dust2BDoorWoodProbeFill",
        "Dust2KasbahRoofTrimFill_1000",
        "Dust2KasbahRoofTrimFill_859",
        "MapFallback"
    };

    [MenuItem("Tools/CS2 Viewer/Apply Dust2 Unlightmapped Probe Fill")]
    public static void ApplyToExistingScene()
    {
        Scene scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        GameObject mapRoot = FindDust2MapRoot(scene);
        if (mapRoot == null)
        {
            throw new InvalidOperationException("Dust2 map root was not found in " + ScenePath);
        }

        int changed = ApplyToMap(mapRoot);
        if (changed > 0)
        {
            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene))
            {
                throw new InvalidOperationException("Could not save Dust2 unlightmapped probe fill in " + ScenePath);
            }
        }

        AssetDatabase.SaveAssets();
        Debug.Log("CS2 Viewer: Applied Dust2 unlightmapped probe fill to " + changed + " material slots.");
    }

    public static int ApplyToMap(GameObject mapRoot)
    {
        if (mapRoot == null)
        {
            return 0;
        }

        EnsureMaterialFolder();
        var filledCache = new Dictionary<Material, Material>();
        int changed = 0;
        foreach (MeshRenderer renderer in mapRoot.GetComponentsInChildren<MeshRenderer>(true))
        {
            MeshFilter filter = renderer.GetComponent<MeshFilter>();
            Mesh mesh = filter != null ? filter.sharedMesh : null;
            if (mesh == null || mesh.vertexCount == 0)
            {
                continue;
            }

            if (mesh.HasVertexAttribute(VertexAttribute.TexCoord1) || renderer.lightmapIndex >= 0)
            {
                continue;
            }

            Material[] materials = renderer.sharedMaterials;
            if (materials == null || materials.Length == 0)
            {
                continue;
            }

            bool dirty = false;
            for (int i = 0; i < materials.Length; i++)
            {
                Material source = materials[i];
                if (source == null || !CanFill(source))
                {
                    continue;
                }

                if (!filledCache.TryGetValue(source, out Material filled))
                {
                    filled = GetOrCreateFilled(source);
                    filledCache[source] = filled;
                }

                if (materials[i] != filled)
                {
                    materials[i] = filled;
                    dirty = true;
                    changed++;
                }
            }

            if (dirty)
            {
                renderer.sharedMaterials = materials;
            }
        }

        Debug.Log("CS2 Viewer: Dust2 unlightmapped probe fill covered " + changed +
            " slots across " + filledCache.Count + " materials.");
        return changed;
    }

    private static GameObject FindDust2MapRoot(Scene scene)
    {
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            if (root.name == "Map (de_dust2)")
            {
                return root;
            }
        }

        return null;
    }

    private static void EnsureMaterialFolder()
    {
        if (!AssetDatabase.IsValidFolder("Assets/Materials"))
        {
            AssetDatabase.CreateFolder("Assets", "Materials");
        }

        if (!AssetDatabase.IsValidFolder(MaterialFolder))
        {
            AssetDatabase.CreateFolder("Assets/Materials", "ProbeFill");
        }
    }

    private static bool CanFill(Material source)
    {
        string name = source.name;
        if (name.StartsWith(FilledPrefix, StringComparison.Ordinal) || SkipMaterialNames.Contains(name))
        {
            return false;
        }

        if (!source.HasProperty("emissiveFactor") || !source.HasProperty("emissiveTexture"))
        {
            return false;
        }

        return GetAlbedoTexture(source) != null;
    }

    private static Texture GetAlbedoTexture(Material source)
    {
        if (source.mainTexture != null)
        {
            return source.mainTexture;
        }

        if (source.HasProperty("baseColorTexture"))
        {
            return source.GetTexture("baseColorTexture");
        }

        return null;
    }

    private static Material GetOrCreateFilled(Material source)
    {
        string safeName = SanitizeFileName(source.name);
        string path = MaterialFolder + "/" + FilledPrefix + safeName + ".mat";
        Material filled = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (filled == null)
        {
            filled = new Material(source);
            AssetDatabase.CreateAsset(filled, path);
        }
        else
        {
            filled.shader = source.shader;
            filled.CopyPropertiesFromMaterial(source);
        }

        Texture albedo = GetAlbedoTexture(source);
        filled.name = FilledPrefix + source.name;
        filled.SetTexture("emissiveTexture", albedo);
        filled.SetColor("emissiveFactor", FillColor);
        filled.EnableKeyword("_EMISSION");
        filled.EnableKeyword("_EMISSIVE");
        EditorUtility.SetDirty(filled);
        return filled;
    }

    private static string SanitizeFileName(string name)
    {
        char[] invalid = Path.GetInvalidFileNameChars();
        var chars = name.ToCharArray();
        for (int i = 0; i < chars.Length; i++)
        {
            if (Array.IndexOf(invalid, chars[i]) >= 0 || chars[i] == '/' || chars[i] == '\\')
            {
                chars[i] = '_';
            }
        }

        return new string(chars);
    }
}
