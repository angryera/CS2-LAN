using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Adds the missing probe-like fill to Dust2's unlightmapped roof straw.
/// The source mesh, color texture, alpha test, and normal map remain intact.
/// </summary>
public static class Dust2RoofTrimFill
{
    private const string SourceMaterialName = "dust_kasbah_rooftrim_01";
    private const string MaterialFolder = "Assets/Materials";
    private const string Dust2ScenePath = "Assets/Scenes/de_dust2.unity";
    private static readonly Color FillColor = new Color(0.25f, 0.2175f, 0.1825f, 1f);

    [MenuItem("Tools/CS2 Viewer/Apply Dust2 Roof Trim Fill")]
    public static void ApplyToExistingScene()
    {
        Scene scene = EditorSceneManager.OpenScene(Dust2ScenePath, OpenSceneMode.Single);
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
            throw new InvalidOperationException("Dust2 map root was not found in " + Dust2ScenePath);
        }

        int changed = ApplyToMap(mapRoot);
        if (changed > 0)
        {
            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene))
            {
                throw new InvalidOperationException("Could not save Dust2 roof trim fill in " + Dust2ScenePath);
            }
        }
        AssetDatabase.SaveAssets();
        Debug.Log("CS2 Viewer: Applied Dust2 roof trim fill to " + changed + " renderers.");
    }

    public static int ApplyToMap(GameObject mapRoot)
    {
        if (!AssetDatabase.IsValidFolder(MaterialFolder))
        {
            AssetDatabase.CreateFolder("Assets", "Materials");
        }

        var variants = new Dictionary<int, Material>();
        int changed = 0;
        foreach (MeshRenderer renderer in mapRoot.GetComponentsInChildren<MeshRenderer>(true))
        {
            Material[] materials = renderer.sharedMaterials;
            bool replace = false;
            for (int i = 0; i < materials.Length; i++)
            {
                Material source = materials[i];
                if (source == null || source.name != SourceMaterialName)
                {
                    continue;
                }
                if (!source.HasProperty("emissiveFactor") || !source.HasProperty("emissiveTexture") ||
                    !source.HasProperty("baseColorFactor") || source.mainTexture == null)
                {
                    throw new InvalidOperationException("Dust2 roof trim material is missing expected glTF shader properties.");
                }

                int tint = Mathf.RoundToInt(source.GetColor("baseColorFactor").r * 1000f);
                if (!variants.TryGetValue(tint, out Material filled))
                {
                    string path = MaterialFolder + "/Dust2KasbahRoofTrimFill_" + tint + ".mat";
                    filled = AssetDatabase.LoadAssetAtPath<Material>(path);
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
                    filled.name = "Dust2KasbahRoofTrimFill_" + tint;
                    filled.SetTexture("emissiveTexture", source.mainTexture);
                    filled.SetColor("emissiveFactor", FillColor);
                    filled.EnableKeyword("_EMISSION");
                    filled.EnableKeyword("_EMISSIVE");
                    EditorUtility.SetDirty(filled);
                    variants.Add(tint, filled);
                }
                materials[i] = filled;
                replace = true;
            }
            if (replace)
            {
                renderer.sharedMaterials = materials;
                changed++;
            }
        }
        Debug.Log("CS2 Viewer: Dust2 roof trim fill assigned to " + changed + " renderers across " +
                  variants.Count + " material variants.");
        return changed;
    }
}
