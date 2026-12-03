using System;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

/// <summary>
/// Restores a little of the missing Source 2 probe light on the B-door wood
/// overhang. This mesh has no lightmap UVs, while adjacent wood uses the atlas.
/// </summary>
public static class Dust2WoodProbeFill
{
    private const string ScenePath = "Assets/Scenes/de_dust2.unity";
    private const string MeshName = "n0_lr0_agg_merge_dust_kasbah_wood_planks_2_fragment14";
    private const string SourceMaterialName = "dust_kasbah_wood_planks";
    private const string FilledMaterialPath = "Assets/Materials/Dust2BDoorWoodProbeFill.mat";
    private const string FilledMaterialName = "Dust2BDoorWoodProbeFill";
    private static readonly Color FillColor = new Color(0.25f, 0.2175f, 0.1825f, 1f);

    [MenuItem("Tools/CS2 Viewer/Apply Dust2 B Door Wood Fill")]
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
                throw new InvalidOperationException("Could not save Dust2 wood fill in " + ScenePath);
            }
        }
        AssetDatabase.SaveAssets();
        Debug.Log("CS2 Viewer: Applied Dust2 B-door wood fill to " + changed + " renderers.");
    }

    public static int ApplyToMap(GameObject mapRoot)
    {
        MeshRenderer target = null;
        foreach (MeshRenderer renderer in mapRoot.GetComponentsInChildren<MeshRenderer>(true))
        {
            MeshFilter filter = renderer.GetComponent<MeshFilter>();
            if (filter == null || filter.sharedMesh == null || filter.sharedMesh.name != MeshName)
            {
                continue;
            }
            if (target != null)
            {
                throw new InvalidOperationException("Dust2 B-door overhang mesh appeared more than once.");
            }
            target = renderer;
        }
        if (target == null)
        {
            throw new InvalidOperationException("Dust2 B-door overhang mesh was not found; re-audit the map export.");
        }

        Mesh mesh = target.GetComponent<MeshFilter>().sharedMesh;
        if (mesh.HasVertexAttribute(VertexAttribute.TexCoord1) || target.lightmapIndex >= 0)
        {
            throw new InvalidOperationException("Dust2 B-door overhang now has lightmap data; remove the probe fill.");
        }

        Material[] materials = target.sharedMaterials;
        if (materials.Length != 1 || materials[0] == null)
        {
            throw new InvalidOperationException("Dust2 B-door overhang material layout changed.");
        }
        Material source = materials[0];
        if (source.name != SourceMaterialName && source.name != FilledMaterialName)
        {
            throw new InvalidOperationException("Dust2 B-door overhang material changed: " + source.name);
        }
        if (!source.HasProperty("emissiveFactor") || !source.HasProperty("emissiveTexture") ||
            source.mainTexture == null)
        {
            throw new InvalidOperationException("Dust2 B-door overhang lacks expected glTF shader properties.");
        }

        Material filled = AssetDatabase.LoadAssetAtPath<Material>(FilledMaterialPath);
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
        filled.SetColor("emissiveFactor", FillColor);
        filled.EnableKeyword("_EMISSION");
        filled.EnableKeyword("_EMISSIVE");
        EditorUtility.SetDirty(filled);

        if (source == filled)
        {
            return 0;
        }
        materials[0] = filled;
        target.sharedMaterials = materials;
        Debug.Log("CS2 Viewer: B-door overhang receives texture-colored probe fill; lightmap UV2 absent.");
        return 1;
    }
}
