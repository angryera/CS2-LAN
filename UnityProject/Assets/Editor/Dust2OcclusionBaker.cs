using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

/// <summary>
/// Prepares the original Dust2 scene for baked occlusion culling. Only the
/// imported visual map participates; collision and gameplay objects do not.
/// </summary>
public static class Dust2OcclusionBaker
{
    private const string ScenePath = "Assets/Scenes/de_dust2.unity";
    private const string MapRootName = "Map (de_dust2)";
    private const string DataPath = "Assets/Scenes/de_dust2/OcclusionCullingData.asset";

    private static Scene bakingScene;

    [MenuItem("Tools/CS2 Viewer/Prepare Dust2 Occlusion")]
    public static void PrepareDust2Occlusion()
    {
        Scene scene = OpenDust2Scene();
        PrepareGeneratedScene(scene);
        EditorSceneManager.SaveScene(scene);
    }

    [MenuItem("Tools/CS2 Viewer/Bake Dust2 Occlusion")]
    public static void BakeDust2Occlusion()
    {
        if (StaticOcclusionCulling.isRunning)
            throw new InvalidOperationException("An occlusion bake is already running.");

        bakingScene = OpenDust2Scene();
        int occludees = PrepareScene(bakingScene, out int occluders);
        if (occludees == 0 || occluders == 0)
            throw new InvalidOperationException("Dust2 has no eligible occlusion geometry.");

        EditorSceneManager.SaveScene(bakingScene);
        Debug.Log("CS2 Viewer: Baking Dust2 occlusion with " + occludees +
                  " static occludees and " + occluders + " opaque occluders.");
        if (!StaticOcclusionCulling.Compute())
            throw new InvalidOperationException("Unity could not start the Dust2 occlusion bake.");

        // Compute is asynchronous in Unity 2021.3. Keep batch mode alive until
        // the bake finishes, then save the scene's generated data reference.
        EditorApplication.update += FinishBakeWhenReady;
    }

    [MenuItem("Tools/CS2 Viewer/Clear Dust2 Occlusion")]
    public static void ClearDust2Occlusion()
    {
        if (StaticOcclusionCulling.isRunning)
            throw new InvalidOperationException("An occlusion bake is still running.");

        Scene scene = OpenDust2Scene();
        StaticOcclusionCulling.Clear();
        GameObject mapRoot = null;
        Camera playerCamera = null;
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            if (root.name == MapRootName) mapRoot = root;
            if (root.name == "Player") playerCamera = root.GetComponentInChildren<Camera>(true);
        }
        if (mapRoot == null || playerCamera == null)
            throw new InvalidOperationException("Dust2 map or player camera was not found.");

        StaticEditorFlags occlusionFlags = StaticEditorFlags.OccludeeStatic |
                                          StaticEditorFlags.OccluderStatic;
        foreach (MeshRenderer renderer in mapRoot.GetComponentsInChildren<MeshRenderer>(true))
        {
            StaticEditorFlags flags = GameObjectUtility.GetStaticEditorFlags(renderer.gameObject);
            if ((flags & occlusionFlags) != 0)
                GameObjectUtility.SetStaticEditorFlags(renderer.gameObject, flags & ~occlusionFlags);
        }
        playerCamera.useOcclusionCulling = false;
        EditorUtility.SetDirty(playerCamera);
        if (!EditorSceneManager.SaveScene(scene))
            throw new IOException("Could not save Dust2 after clearing occlusion.");
        if (AssetDatabase.LoadMainAssetAtPath(DataPath) != null &&
            !AssetDatabase.DeleteAsset(DataPath))
            throw new IOException("Could not delete unused Dust2 occlusion data.");
        AssetDatabase.SaveAssets();
        Debug.Log("CS2 Viewer: Cleared Dust2 baked occlusion; camera culling is disabled.");
    }

    public static void PrepareGeneratedScene(Scene scene)
    {
        int occludees = PrepareScene(scene, out int occluders);
        Debug.Log("CS2 Viewer: Prepared Dust2 occlusion with " + occludees +
                  " static occludees and " + occluders + " opaque occluders.");
    }

    private static Scene OpenDust2Scene()
    {
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath) == null)
            throw new FileNotFoundException("Dust2 scene is missing", ScenePath);

        Scene scene = SceneManager.GetActiveScene();
        if (scene.path == ScenePath && SceneManager.sceneCount == 1)
            return scene;

        if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            throw new OperationCanceledException("Dust2 occlusion preparation was canceled.");

        return EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
    }

    private static int PrepareScene(Scene scene, out int occluders)
    {
        GameObject mapRoot = null;
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            if (root.name == MapRootName)
            {
                mapRoot = root;
                break;
            }
        }
        if (mapRoot == null)
            throw new InvalidOperationException("Could not find the Dust2 visual map root.");

        int occludees = 0;
        occluders = 0;
        foreach (MeshRenderer renderer in mapRoot.GetComponentsInChildren<MeshRenderer>(true))
        {
            if (!renderer.enabled || !renderer.gameObject.activeInHierarchy ||
                renderer.shadowCastingMode == ShadowCastingMode.ShadowsOnly)
                continue;

            StaticEditorFlags flags = GameObjectUtility.GetStaticEditorFlags(renderer.gameObject);
            flags |= StaticEditorFlags.OccludeeStatic;
            if (IsSolidOccluder(renderer))
            {
                flags |= StaticEditorFlags.OccluderStatic;
                occluders++;
            }
            else
            {
                // Repeated preparation must also remove stale occluder flags
                // from meshes that became transparent or changed shape.
                flags &= ~StaticEditorFlags.OccluderStatic;
            }
            GameObjectUtility.SetStaticEditorFlags(renderer.gameObject, flags);
            occludees++;
        }

        Camera playerCamera = null;
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            if (root.name == "Player")
            {
                playerCamera = root.GetComponentInChildren<Camera>(true);
                break;
            }
        }
        if (playerCamera == null)
            throw new InvalidOperationException("Could not find the Dust2 player camera.");
        playerCamera.useOcclusionCulling = true;
        EditorUtility.SetDirty(playerCamera);
        return occludees;
    }

    private static bool IsSolidOccluder(MeshRenderer renderer)
    {
        string name = renderer.name.ToLowerInvariant();
        if (name.Contains("overlay") || name.Contains("decal") ||
            name.Contains("glass") || name.Contains("window") ||
            name.Contains("fence") || name.Contains("wire") ||
            name.Contains("chainlink") || name.Contains("awning") ||
            name.Contains("foliage") || name.Contains("leaf") ||
            name.Contains("tree") || name.Contains("grate") ||
            name.Contains("rail") || name.Contains("fabric") ||
            name.Contains("curtain") || name.Contains("sign"))
            return false;

        Bounds bounds = renderer.bounds;
        Vector3 size = bounds.size;
        float horizontalSpan = Mathf.Max(size.x, size.z);
        // Large disconnected merge meshes make poor occluders. Walls and
        // buildings with a meaningful vertical silhouette are useful ones.
        if (size.y < 1.5f || horizontalSpan < 2f || horizontalSpan > 30f)
            return false;

        Material[] materials = renderer.sharedMaterials;
        if (materials.Length == 0)
            return false;
        foreach (Material material in materials)
        {
            if (material == null || material.renderQueue > (int)RenderQueue.Geometry ||
                (material.HasProperty("_Surface") && material.GetFloat("_Surface") > 0.5f) ||
                (material.HasProperty("_AlphaClip") && material.GetFloat("_AlphaClip") > 0.5f))
                return false;
        }
        return true;
    }

    private static void FinishBakeWhenReady()
    {
        if (StaticOcclusionCulling.isRunning)
            return;

        EditorApplication.update -= FinishBakeWhenReady;
        bool saved = bakingScene.IsValid() && bakingScene.isLoaded &&
                     EditorSceneManager.SaveScene(bakingScene);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        bool hasData = AssetDatabase.LoadMainAssetAtPath(DataPath) != null;
        if (saved && hasData)
        {
            Debug.Log("CS2 Viewer: Dust2 occlusion bake completed; data size " +
                      StaticOcclusionCulling.umbraDataSize + " bytes at " + DataPath + ".");
        }
        else
        {
            Debug.LogError("CS2 Viewer: Dust2 occlusion bake did not produce saved scene data.");
        }

        if (Application.isBatchMode)
            EditorApplication.Exit(saved && hasData ? 0 : 1);
    }
}
