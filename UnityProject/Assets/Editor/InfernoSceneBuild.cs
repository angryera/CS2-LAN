using System;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>Refreshes Inferno without replacing the validated Dust2 and Nuke scenes.</summary>
public static class InfernoSceneBuild
{
    public static void RebuildInferno()
    {
        const string scenePath = "Assets/Scenes/de_inferno.unity";
        if (SceneManager.GetActiveScene().path == scenePath)
        {
            EditorSceneManager.OpenScene("Assets/Scenes/de_dust2.unity", OpenSceneMode.Single);
        }

        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(scenePath) != null &&
            !AssetDatabase.DeleteAsset(scenePath))
        {
            throw new InvalidOperationException("Could not remove the old Inferno scene.");
        }

        MapSceneBuilder.BuildMapScenes();
        Debug.Log("CS2 Viewer: Refreshed Inferno scene while preserving Dust2 and Nuke.");
    }
}
