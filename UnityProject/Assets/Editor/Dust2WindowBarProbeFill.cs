using System;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

/// <summary>
/// Restores a little of the missing Source 2 probe light on the metal grilles
/// in front of the T-spawn apartment windows. The shutters behind these bars
/// have lightmap UVs, but the two bar meshes do not.
/// </summary>
public static class Dust2WindowBarProbeFill
{
    private const string ScenePath = "Assets/Scenes/de_dust2.unity";
    private const string SourceMaterialName = "dust_window_bars_metal_01";
    private const string FilledMaterialName = "Dust2WindowBarProbeFill";
    private const string FilledMaterialPath = "Assets/Materials/Dust2WindowBarProbeFill.mat";
    private static readonly string[] MeshNames =
    {
        "n0_lr0_agg_merge_dust_window_bars_metal_01_0_fragment2",
        "n0_lr0_agg_merge_dust_window_bars_metal_01_0_fragment3"
    };

    [MenuItem("Tools/CS2 Viewer/Apply Dust2 Window Bar Fill")]
    public static void ApplyToExistingScene()
    {
        Scene scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        GameObject mapRoot = null;
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            if (root.name == "Map (de_dust2)")
            {
                mapRoot = root;
                break;
            }
        }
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
                throw new InvalidOperationException("Could not save Dust2 window bar fill in " + ScenePath);
            }
        }
        AssetDatabase.SaveAssets();
        Debug.Log("CS2 Viewer: Applied Dust2 window bar fill to " + changed + " renderers.");
    }

    public static int ApplyToMap(GameObject mapRoot)
    {
        MeshRenderer[] targets = new MeshRenderer[MeshNames.Length];
        foreach (MeshRenderer renderer in mapRoot.GetComponentsInChildren<MeshRenderer>(true))
        {
            MeshFilter filter = renderer.GetComponent<MeshFilter>();
            if (filter == null || filter.sharedMesh == null) continue;
            for (int i = 0; i < MeshNames.Length; i++)
            {
                if (filter.sharedMesh.name != MeshNames[i]) continue;
                if (targets[i] != null)
                {
                    throw new InvalidOperationException("Dust2 window bar mesh appeared more than once: " + MeshNames[i]);
                }
                targets[i] = renderer;
            }
        }

        Material source = null;
        for (int i = 0; i < targets.Length; i++)
        {
            MeshRenderer target = targets[i];
            if (target == null)
            {
                throw new InvalidOperationException("Dust2 window bar mesh missing: " + MeshNames[i]);
            }
            Mesh mesh = target.GetComponent<MeshFilter>().sharedMesh;
            if (mesh.HasVertexAttribute(VertexAttribute.TexCoord1) || target.lightmapIndex >= 0)
            {
                throw new InvalidOperationException("Dust2 window bar now has lightmap data: " + MeshNames[i]);
            }
            Material[] materials = target.sharedMaterials;
            if (materials.Length != 1 || materials[0] == null)
            {
                throw new InvalidOperationException("Dust2 window bar material layout changed: " + MeshNames[i]);
            }
            Material material = materials[0];
            if (material.name != SourceMaterialName && material.name != FilledMaterialName)
            {
                throw new InvalidOperationException("Dust2 window bar material changed: " + material.name);
            }
            if (material.name == SourceMaterialName)
            {
                if (source != null && source != material)
                {
                    throw new InvalidOperationException("Dust2 window bars no longer share their source material.");
                }
                source = material;
            }
        }

        Material filled = AssetDatabase.LoadAssetAtPath<Material>(FilledMaterialPath);
        if (source == null && filled == null)
        {
            throw new InvalidOperationException("Dust2 window bar source material is missing.");
        }
        if (source == null) source = filled;
        if (!source.HasProperty("emissiveFactor") || !source.HasProperty("emissiveTexture") ||
            source.mainTexture == null)
        {
            throw new InvalidOperationException("Dust2 window bar lacks expected glTF shader properties.");
        }
        if (filled == null)
        {
            filled = new Material(source);
            AssetDatabase.CreateAsset(filled, FilledMaterialPath);
        }
        else if (filled != source)
        {
            filled.shader = source.shader;
            filled.CopyPropertiesFromMaterial(source);
        }
        filled.name = FilledMaterialName;
        filled.SetTexture("emissiveTexture", source.mainTexture);
        filled.SetColor("emissiveFactor", new Color(0.15f, 0.15f, 0.15f, 1f));
        filled.EnableKeyword("_EMISSION");
        filled.EnableKeyword("_EMISSIVE");
        EditorUtility.SetDirty(filled);

        int changed = 0;
        foreach (MeshRenderer target in targets)
        {
            if (target.sharedMaterial == filled) continue;
            target.sharedMaterial = filled;
            changed++;
        }
        return changed;
    }
}
