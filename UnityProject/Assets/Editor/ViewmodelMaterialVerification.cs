using System;
using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>Checks the imported materials used by both teams' animated viewmodels.</summary>
public static class ViewmodelMaterialVerification
{
    [MenuItem("Tools/CS2 Viewer/Verify Viewmodel Materials")]
    public static void Run()
    {
        try
        {
            string root = Path.Combine(Application.dataPath, "Resources", "Viewmodels");
            int models = 0;
            int renderers = 0;
            int materials = 0;
            int colorTextures = 0;
            int normalTextures = 0;
            int materialTextures = 0;
            foreach (string file in Directory.GetFiles(root, "animated.gltf",
                SearchOption.AllDirectories))
            {
                string path = "Assets" + file.Substring(Application.dataPath.Length)
                    .Replace('\\', '/');
                GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                Require(prefab != null, path + " has no imported prefab");
                models++;
                foreach (Renderer renderer in prefab.GetComponentsInChildren<Renderer>(true))
                {
                    renderers++;
                    Require(renderer.sharedMaterials.Length > 0,
                        path + " has an untextured renderer " + renderer.name);
                    foreach (Material material in renderer.sharedMaterials)
                    {
                        Require(material != null && material.shader != null,
                            path + " has a missing material on " + renderer.name);
                        Require(material.shader.isSupported &&
                            material.shader.name.StartsWith("Shader Graphs/glTF-",
                                StringComparison.Ordinal),
                            path + " uses unsupported shader " + material.shader.name);
                        materials++;
                        if (material.HasProperty("baseColorTexture") &&
                            material.GetTexture("baseColorTexture") != null)
                            colorTextures++;
                        if (material.HasProperty("normalTexture") &&
                            material.GetTexture("normalTexture") != null)
                            normalTextures++;
                        if (material.HasProperty("metallicRoughnessTexture") &&
                            material.GetTexture("metallicRoughnessTexture") != null)
                            materialTextures++;
                    }
                }
            }
            Require(models >= 84 && renderers >= models * 2 &&
                colorTextures == materials && normalTextures >= 300 &&
                materialTextures >= 300,
                "No complete animated viewmodels were checked");
            Debug.Log("CS2 Viewer: Viewmodel material verification passed: " +
                models + " models, " + renderers + " renderers, " +
                materials + " material slots, " + colorTextures + " color, " +
                normalTextures + " normal, " + materialTextures +
                " metallic-roughness textures.");
            if (Application.isBatchMode) EditorApplication.Exit(0);
        }
        catch (Exception error)
        {
            Debug.LogError("CS2 Viewer: Viewmodel material verification failed: " + error);
            if (Application.isBatchMode) EditorApplication.Exit(1);
            else throw;
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
