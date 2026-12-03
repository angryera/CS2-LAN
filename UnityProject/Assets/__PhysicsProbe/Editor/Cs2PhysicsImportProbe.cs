using System;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class Cs2PhysicsImportProbe
{
    public static void Run()
    {
        const string path = "Assets/__PhysicsProbe/world_physics_physics.gltf";
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (prefab == null)
        {
            foreach (UnityEngine.Object asset in AssetDatabase.LoadAllAssetsAtPath(path))
            {
                if (asset is GameObject candidate)
                {
                    prefab = candidate;
                    break;
                }
            }
        }
        if (prefab == null) throw new InvalidOperationException("Physics glTF GameObject not imported.");
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        GameObject instance = UnityEngine.Object.Instantiate(prefab);
        instance.name = "Dust2 physics probe";
        int filters = 0, cooked = 0, totalVertices = 0, failures = 0;
        foreach (MeshFilter filter in instance.GetComponentsInChildren<MeshFilter>(true))
        {
            Mesh mesh = filter.sharedMesh;
            if (mesh == null) continue;
            filters++;
            totalVertices += mesh.vertexCount;
            try
            {
                MeshCollider collider = filter.gameObject.AddComponent<MeshCollider>();
                collider.sharedMesh = mesh;
                if (collider.sharedMesh == null || collider.bounds.size.sqrMagnitude < 0.000001f)
                {
                    failures++;
                    Debug.LogWarning("PHYSICS_PROBE bad collider " + filter.name + " vertices=" + mesh.vertexCount);
                }
                else cooked++;
            }
            catch (Exception ex)
            {
                failures++;
                Debug.LogError("PHYSICS_PROBE exception " + filter.name + " " + ex);
            }
        }
        Physics.SyncTransforms();
        Debug.Log("PHYSICS_PROBE filters=" + filters + " cooked=" + cooked + " failures=" + failures + " vertices=" + totalVertices);
        if (filters != 39 || failures > 0)
            throw new InvalidOperationException("Physics glTF collider probe failed.");
    }
}
