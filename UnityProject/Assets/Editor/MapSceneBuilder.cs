using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

/// <summary>
/// Builds walkable viewer scenes from glTF map assets imported by glTFast.
/// The generated scenes keep the map prefab linked to its source asset.
/// </summary>
public static class MapSceneBuilder
{
    private static readonly string[] MapNames = { "de_dust2", "de_inferno", "de_nuke" };
    private const string MapFolder = "Assets/Maps";
    private const string CollisionRootPrefix = "Map Collision (";
    private const string MaterialFolder = "Assets/Materials";
    private const string FallbackMaterialPath = MaterialFolder + "/MapFallback.mat";
    private const string OverlayMaterialFolder = MaterialFolder + "/MapOverlays";
    private const string MultiplyOverlayShaderPath = MaterialFolder + "/CS2StaticOverlayMultiply.shader";
    private const string AlphaOverlayShaderPath = MaterialFolder + "/CS2StaticOverlayAlpha.shader";
    private const string SkyFolder = "Assets/Skies";
    private const string Dust2IrradiancePath = "Assets/Lightmaps/de_dust2_irradiance.exr";
    private const string Dust2DirectionalPath = "Assets/Lightmaps/de_dust2/directional_irradiance.png";
    private const string Dust2ShadowPath = "Assets/Lightmaps/de_dust2/direct_light_shadows.png";
    private const string SceneFolder = "Assets/Scenes";
    private const float PlayerHeight = 72f * FirstPersonViewer.MetersPerSourceUnit;
    private const float PlayerRadius = 16f * FirstPersonViewer.MetersPerSourceUnit;

    [MenuItem("Tools/CS2 Viewer/Build Map Scenes")]
    public static void BuildMapScenes()
    {
        if (!AssetDatabase.IsValidFolder(SceneFolder))
        {
            AssetDatabase.CreateFolder("Assets", "Scenes");
        }

        Scene originalActiveScene = SceneManager.GetActiveScene();
        if (string.IsNullOrEmpty(originalActiveScene.path))
        {
            // Batch mode starts in an untitled scene, which Unity cannot keep
            // open while adding a second scene. Open a saved project scene first.
            string[] savedScenes = AssetDatabase.FindAssets("t:Scene", new[] { SceneFolder });
            if (savedScenes.Length == 0)
            {
                throw new InvalidOperationException("CS2 Viewer: A saved scene is required before building map scenes.");
            }
            string bootstrapPath = AssetDatabase.GUIDToAssetPath(savedScenes[0]);
            originalActiveScene = EditorSceneManager.OpenScene(bootstrapPath, OpenSceneMode.Single);
        }
        int created = 0;
        List<string> availableScenePaths = new List<string>();

        foreach (string mapName in MapNames)
        {
            List<string> sourcePaths = FindVisualMapPaths(mapName);
            string scenePath = SceneFolder + "/" + mapName + ".unity";

            if (sourcePaths.Count == 0)
            {
                Debug.LogWarning("CS2 Viewer: Missing imported visual map prefabs for " + mapName + " in " + MapFolder + "/" + mapName + ". Expected parts/*.gltf or " + mapName + ".gltf. No scene was built.");
                continue;
            }

            // Preserve spawn positions and other adjustments made to an existing scene.
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(scenePath) != null)
            {
                availableScenePaths.Add(scenePath);
                Debug.Log("CS2 Viewer: Keeping existing scene " + scenePath + ". Delete it to rebuild from scratch.");
                continue;
            }

            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            try
            {
                SceneManager.SetActiveScene(scene);
                GameObject map = new GameObject("Map (" + mapName + ")");
                SceneManager.MoveGameObjectToScene(map, scene);
                Material fallbackMaterial = GetFallbackMaterial();
                int fallbackCount = 0;
                int hiddenHelpers = 0;
                int multiplyOverlayCount = 0;
                foreach (string sourcePath in sourcePaths)
                {
                    // glTFast stores material texture references in the imported glTF.
                    // Import once more after Unity has indexed the external PNGs,
                    // including when a scene is rebuilt after a new map export.
                    AssetDatabase.ImportAsset(sourcePath,
                        ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
                    GameObject mapPrefab = LoadMapPrefab(sourcePath);
                    if (mapPrefab == null)
                    {
                        throw new InvalidOperationException("Could not load map prefab at " + sourcePath);
                    }

                    GameObject part = PrefabUtility.InstantiatePrefab(mapPrefab, scene) as GameObject;
                    if (part == null)
                    {
                        throw new InvalidOperationException("Could not instantiate " + sourcePath);
                    }
                    part.transform.SetParent(map.transform, true);
                    hiddenHelpers += HideNonvisualMeshes(part);
                    fallbackCount += ApplyFallbackMaterials(part, fallbackMaterial);
                    multiplyOverlayCount += ApplyMultiplyOverlays(part, sourcePath, mapName);
                }

                Debug.Log("CS2 Viewer: " + mapName + " replaced " + fallbackCount + " missing or default material slots.");
                Debug.Log("CS2 Viewer: " + mapName + " hid " + hiddenHelpers + " nonvisual helper meshes.");
                Debug.Log("CS2 Viewer: " + mapName + " assigned overlay shaders to " + multiplyOverlayCount + " material slots.");

                GameObject collisionRoot = CreateMapCollision(mapName, scene,
                    out int colliderCount, out Bounds mapBounds);
                if (colliderCount == 0)
                {
                    throw new InvalidOperationException(mapName + " has no usable physics geometry.");
                }
                Physics.SyncTransforms();
                bool authenticSpawn = TryFindAuthenticSpawn(mapName, collisionRoot, out Vector3 spawn, out float spawnYaw);
                if (!authenticSpawn && !TryFindSpawn(collisionRoot, mapBounds, out spawn))
                {
                    Debug.LogWarning("CS2 Viewer: No walkable surface was found for an automatic spawn in " + mapName + ". The Player starts above the map bounds; move it in the Inspector if needed.");
                }
                if (authenticSpawn)
                {
                    Debug.Log("CS2 Viewer: Starting at the official Terrorist spawn for " + mapName + ".");
                }

                bool hasOfficialSky = ConfigureOfficialSky(mapName);
                CreatePlayer(scene, spawn, spawnYaw, hasOfficialSky, mapName);
                CreateLighting(scene, map, mapName);
                if (mapName == "de_dust2")
                {
                    ApplyDust2Lightmap(map);
                    ApplyDust2Exposure(scene);
                    Dust2RoofTrimFill.ApplyToMap(map);
                    Dust2WoodProbeFill.ApplyToMap(map);
                    Dust2WindowBarProbeFill.ApplyToMap(map);
                    Dust2UnlightmappedProbeFill.ApplyToMap(map);
                }

                if (!EditorSceneManager.SaveScene(scene, scenePath))
                {
                    Debug.LogError("CS2 Viewer: Failed to save " + scenePath + ".");
                    continue;
                }

                created++;
                availableScenePaths.Add(scenePath);
                Debug.Log("CS2 Viewer: Created " + scenePath + " with " + colliderCount + " map colliders. Move the Player object in the Inspector to adjust the spawn.");
            }
            catch (Exception exception)
            {
                Debug.LogError("CS2 Viewer: Could not build " + mapName + ": " + exception);
            }
            finally
            {
                EditorSceneManager.CloseScene(scene, true);
                if (originalActiveScene.IsValid() && originalActiveScene.isLoaded)
                {
                    SceneManager.SetActiveScene(originalActiveScene);
                }
            }
        }

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        RegisterBuildScenes(availableScenePaths);
        Debug.Log("CS2 Viewer: Build finished. Created " + created + " scene(s); " + availableScenePaths.Count + " available map scene(s) registered in Build Settings.");
    }

    [MenuItem("Tools/CS2 Viewer/Rebuild Map Scenes")]
    public static void RebuildMapScenes()
    {
        foreach (string mapName in MapNames)
        {
            string scenePath = SceneFolder + "/" + mapName + ".unity";
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(scenePath) != null &&
                !AssetDatabase.DeleteAsset(scenePath))
            {
                throw new InvalidOperationException("Could not remove generated scene " + scenePath);
            }
        }
        BuildMapScenes();
    }

    [MenuItem("Tools/CS2 Viewer/Rebuild Dust2 Scene")]
    public static void RebuildDust2Scene()
    {
        const string scenePath = SceneFolder + "/de_dust2.unity";
        if (SceneManager.GetActiveScene().path == scenePath)
        {
            EditorSceneManager.OpenScene(SceneFolder + "/de_inferno.unity", OpenSceneMode.Single);
        }
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(scenePath) != null &&
            !AssetDatabase.DeleteAsset(scenePath))
        {
            throw new InvalidOperationException("Could not remove generated Dust2 scene " + scenePath);
        }
        BuildMapScenes();
    }

    [MenuItem("Tools/CS2 Viewer/Apply Static Overlays")]
    public static void ApplyStaticOverlaysToScenes()
    {
        Scene originalActiveScene = SceneManager.GetActiveScene();
        int updated = 0;
        try
        {
            foreach (string mapName in MapNames)
            {
                string scenePath = SceneFolder + "/" + mapName + ".unity";
                if (AssetDatabase.LoadAssetAtPath<SceneAsset>(scenePath) == null)
                {
                    continue;
                }
                Scene scene = SceneManager.GetSceneByPath(scenePath);
                bool openedHere = !scene.IsValid() || !scene.isLoaded;
                if (openedHere)
                {
                    scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Additive);
                }
                try
                {
                    GameObject mapRoot = null;
                    foreach (GameObject root in scene.GetRootGameObjects())
                    {
                        if (root.name == "Map (" + mapName + ")")
                        {
                            mapRoot = root;
                            break;
                        }
                    }
                    if (mapRoot == null)
                    {
                        throw new InvalidOperationException("Map root was not found in " + scenePath);
                    }
                    int count = ApplyMultiplyOverlays(mapRoot, FindVisualMapPaths(mapName), mapName);
                    if (count == 0)
                    {
                        continue;
                    }
                    EditorSceneManager.MarkSceneDirty(scene);
                    if (!EditorSceneManager.SaveScene(scene))
                    {
                        throw new InvalidOperationException("Could not save " + scenePath);
                    }
                    Debug.Log("CS2 Viewer: Updated " + count + " overlay material slots in " + scenePath + ".");
                    updated++;
                }
                finally
                {
                    if (openedHere)
                    {
                        EditorSceneManager.CloseScene(scene, true);
                    }
                }
            }
        }
        finally
        {
            if (originalActiveScene.IsValid() && originalActiveScene.isLoaded)
            {
                SceneManager.SetActiveScene(originalActiveScene);
            }
        }
        AssetDatabase.SaveAssets();
        Debug.Log("CS2 Viewer: Applied overlay shaders to " + updated + " existing map scene(s).");
    }

    [MenuItem("Tools/CS2 Viewer/Refresh Map Collision")]
    public static void RefreshMapCollision()
    {
        Scene originalActiveScene = SceneManager.GetActiveScene();
        int updated = 0;
        try
        {
            foreach (string mapName in MapNames)
            {
                string scenePath = SceneFolder + "/" + mapName + ".unity";
                if (AssetDatabase.LoadAssetAtPath<SceneAsset>(scenePath) == null)
                {
                    continue;
                }
                if (FindCollisionMapPaths(mapName).Count == 0)
                {
                    throw new InvalidOperationException("Missing official collision parts for " + mapName +
                        ". Run Tools/Export-CS2Maps.ps1 before refreshing scenes.");
                }

                Scene scene = SceneManager.GetSceneByPath(scenePath);
                bool openedHere = !scene.IsValid() || !scene.isLoaded;
                if (openedHere)
                {
                    scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Additive);
                }
                try
                {
                    GameObject oldCollisionRoot = FindSceneRoot(scene, CollisionRootPrefix + mapName + ")");
                    GameObject visualRoot = FindSceneRoot(scene, "Map (" + mapName + ")");
                    if (visualRoot == null)
                    {
                        throw new InvalidOperationException("Map root was not found in " + scenePath);
                    }

                    GameObject newCollisionRoot = CreateMapCollision(mapName, scene,
                        out int colliderCount, out _);
                    if (colliderCount == 0)
                    {
                        UnityEngine.Object.DestroyImmediate(newCollisionRoot);
                        throw new InvalidOperationException("No usable physics geometry for " + mapName);
                    }

                    foreach (MeshCollider collider in visualRoot.GetComponentsInChildren<MeshCollider>(true))
                    {
                        UnityEngine.Object.DestroyImmediate(collider);
                    }
                    if (oldCollisionRoot != null)
                    {
                        UnityEngine.Object.DestroyImmediate(oldCollisionRoot);
                    }
                    Physics.SyncTransforms();
                    EditorSceneManager.MarkSceneDirty(scene);
                    if (!EditorSceneManager.SaveScene(scene))
                    {
                        throw new InvalidOperationException("Could not save " + scenePath);
                    }
                    updated++;
                    Debug.Log("CS2 Viewer: Refreshed " + scenePath + " with " + colliderCount +
                        " official map colliders.");
                }
                finally
                {
                    if (openedHere)
                    {
                        EditorSceneManager.CloseScene(scene, true);
                    }
                }
            }
        }
        finally
        {
            if (originalActiveScene.IsValid() && originalActiveScene.isLoaded)
            {
                SceneManager.SetActiveScene(originalActiveScene);
            }
        }
        Debug.Log("CS2 Viewer: Refreshed collision in " + updated + " map scene(s).");
    }

    private static GameObject FindSceneRoot(Scene scene, string name)
    {
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            if (root.name == name)
            {
                return root;
            }
        }
        return null;
    }

    [MenuItem("Tools/CS2 Viewer/Apply Official Skies")]
    public static void ApplyOfficialSkies()
    {
        Scene originalActiveScene = SceneManager.GetActiveScene();
        int updated = 0;
        try
        {
            foreach (string mapName in MapNames)
            {
                string scenePath = SceneFolder + "/" + mapName + ".unity";
                if (AssetDatabase.LoadAssetAtPath<SceneAsset>(scenePath) == null)
                {
                    continue;
                }

                Scene scene = SceneManager.GetSceneByPath(scenePath);
                bool openedHere = !scene.IsValid() || !scene.isLoaded;
                if (openedHere)
                {
                    scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Additive);
                }
                try
                {
                    SceneManager.SetActiveScene(scene);
                    if (!ConfigureOfficialSky(mapName))
                    {
                        continue;
                    }
                    foreach (GameObject root in scene.GetRootGameObjects())
                    {
                        foreach (Camera camera in root.GetComponentsInChildren<Camera>(true))
                        {
                            if (camera.gameObject.CompareTag("MainCamera"))
                            {
                                camera.clearFlags = CameraClearFlags.Skybox;
                            }
                        }
                    }
                    EditorSceneManager.MarkSceneDirty(scene);
                    if (!EditorSceneManager.SaveScene(scene))
                    {
                        throw new InvalidOperationException("Could not save " + scenePath);
                    }
                    updated++;
                }
                finally
                {
                    if (openedHere)
                    {
                        EditorSceneManager.CloseScene(scene, true);
                    }
                }
            }
        }
        finally
        {
            if (originalActiveScene.IsValid() && originalActiveScene.isLoaded)
            {
                SceneManager.SetActiveScene(originalActiveScene);
            }
        }
        AssetDatabase.SaveAssets();
        Debug.Log("CS2 Viewer: Applied official skies to " + updated + " existing map scene(s).");
    }

    [MenuItem("Tools/CS2 Viewer/Apply Dust2 Lighting")]
    public static void ApplyDust2Lighting()
    {
        ApplyDust2LightingToScene(SceneFolder + "/de_dust2.unity");
    }

    private static void ApplyDust2LightingToScene(string scenePath)
    {
        Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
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
            throw new InvalidOperationException("Dust2 map root was not found in " + scenePath);
        }

        CreateLighting(scene, mapRoot, "de_dust2");
        ApplyDust2Lightmap(mapRoot);
        ApplyDust2Exposure(scene);
        Dust2RoofTrimFill.ApplyToMap(mapRoot);
        Dust2WoodProbeFill.ApplyToMap(mapRoot);
        Dust2WindowBarProbeFill.ApplyToMap(mapRoot);
        Dust2UnlightmappedProbeFill.ApplyToMap(mapRoot);
        EditorSceneManager.MarkSceneDirty(scene);
        if (!EditorSceneManager.SaveScene(scene))
        {
            throw new InvalidOperationException("Could not save Dust2 lighting in " + scenePath);
        }
        Debug.Log("CS2 Viewer: Updated Dust2 lighting in " + scenePath + ".");
    }

    private static void ApplyDust2Exposure(Scene scene)
    {
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            foreach (Cs2PostProcessing post in root.GetComponentsInChildren<Cs2PostProcessing>(true))
            {
                post.Exposure = 0.28f;
            }
        }
    }

    // Optional experiment; never called by the normal scene build. The glTF
    // export omits Source 2's baked local lighting, and these real-time spots
    // change the indoor view only slightly at conservative settings.
    public static void ApplyDust2LocalLights()
    {
        const string scenePath = SceneFolder + "/de_dust2.unity";
        Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
        CreateDust2LocalLights(scene);
        EditorSceneManager.MarkSceneDirty(scene);
        if (!EditorSceneManager.SaveScene(scene))
        {
            throw new InvalidOperationException("Could not save Dust2 local lights in " + scenePath);
        }
    }

    private static List<string> FindVisualMapPaths(string mapName)
    {
        List<string> paths = new List<string>();
        string partsFolder = MapFolder + "/" + mapName + "/parts";
        if (AssetDatabase.IsValidFolder(partsFolder))
        {
            foreach (string guid in AssetDatabase.FindAssets("", new[] { partsFolder }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (path.EndsWith(".gltf", StringComparison.OrdinalIgnoreCase) ||
                    path.EndsWith(".glb", StringComparison.OrdinalIgnoreCase))
                {
                    paths.Add(path);
                }
            }
            paths.Sort(StringComparer.OrdinalIgnoreCase);
        }
        if (paths.Count > 0)
        {
            return paths;
        }

        string folder = MapFolder + "/" + mapName + "/";
        string[] names = { mapName + ".gltf", mapName + "_d.gltf", mapName + ".glb", mapName + "_d.glb" };
        foreach (string name in names)
        {
            string path = folder + name;
            if (AssetDatabase.LoadMainAssetAtPath(path) != null)
            {
                paths.Add(path);
                break;
            }
        }

        return paths;
    }

    private static List<string> FindCollisionMapPaths(string mapName)
    {
        List<string> paths = new List<string>();
        string folder = MapFolder + "/" + mapName + "/collision";
        if (!AssetDatabase.IsValidFolder(folder))
        {
            return paths;
        }
        foreach (string guid in AssetDatabase.FindAssets("", new[] { folder }))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            if (path.EndsWith(".gltf", StringComparison.OrdinalIgnoreCase) ||
                path.EndsWith(".glb", StringComparison.OrdinalIgnoreCase))
            {
                paths.Add(path);
            }
        }
        paths.Sort(StringComparer.OrdinalIgnoreCase);
        return paths;
    }

    private static GameObject LoadMapPrefab(string path)
    {
        GameObject mainPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (mainPrefab != null)
        {
            return mainPrefab;
        }

        // A glTF can contain scenes without specifying a default scene. In that
        // case glTFast adds scene GameObjects as subassets but no GameObject main asset.
        foreach (UnityEngine.Object asset in AssetDatabase.LoadAllAssetsAtPath(path))
        {
            if (asset is GameObject scenePrefab)
            {
                return scenePrefab;
            }
        }

        return null;
    }

    private static Material GetFallbackMaterial()
    {
        Material material = AssetDatabase.LoadAssetAtPath<Material>(FallbackMaterialPath);
        if (material != null)
        {
            return material;
        }

        if (!AssetDatabase.IsValidFolder(MaterialFolder))
        {
            AssetDatabase.CreateFolder("Assets", "Materials");
        }
        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null) shader = Shader.Find("Standard");
        if (shader == null)
        {
            throw new InvalidOperationException("Neither the URP Lit shader nor Unity's Standard shader is available.");
        }
        material = new Material(shader)
        {
            name = "MapFallback",
            color = new Color(0.55f, 0.53f, 0.5f)
        };
        if (material.HasProperty("_BaseColor"))
            material.SetColor("_BaseColor", new Color(0.55f, 0.53f, 0.5f));
        material.SetFloat("_Metallic", 0f);
        if (material.HasProperty("_Smoothness"))
            material.SetFloat("_Smoothness", 0.15f);
        else
            material.SetFloat("_Glossiness", 0.15f);
        AssetDatabase.CreateAsset(material, FallbackMaterialPath);
        return material;
    }

    private static bool ConfigureOfficialSky(string mapName)
    {
        // Export-CS2Skies.ps1 places the enabled env_sky texture here. The
        // original solid camera background remains available without it.
        string skyName = mapName;
        string texturePath = SkyFolder + "/" + mapName + ".exr";
        Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>(texturePath);
        if (texture == null)
        {
            return false;
        }

        Shader shader = Shader.Find("Skybox/Panoramic");
        if (shader == null)
        {
            Debug.LogWarning("CS2 Viewer: Skybox/Panoramic is unavailable; using the solid background for " + mapName + ".");
            return false;
        }

        string materialPath = SkyFolder + "/" + skyName + "_sky.mat";
        Material material = AssetDatabase.LoadAssetAtPath<Material>(materialPath);
        if (material == null)
        {
            material = new Material(shader) { name = skyName + "_sky" };
            material.SetFloat("_Mapping", 1f); // Latitude-longitude panorama.
            material.SetFloat("_ImageType", 0f); // Full 360 degrees.
            // Source's yaw becomes negative in the Unity map conversion.
            // Inferno's enabled env_sky has a 245-degree source yaw.
            material.SetFloat("_Rotation", mapName == "de_inferno" ? 115f : 0f);
            // Inferno's enabled env_sky uses brightnessscale 0.5. These are
            // initial settings; the material remains editable in Unity.
            material.SetFloat("_Exposure", mapName == "de_inferno" ? 0.5f : 1f);
            AssetDatabase.CreateAsset(material, materialPath);
        }

        if (material.shader != shader)
        {
            material.shader = shader;
        }
        material.DisableKeyword("_MAPPING_6_FRAMES_LAYOUT");
        material.SetTexture("_MainTex", texture);
        if (skyName == "de_dust2")
        {
            // Align the blue daylight sector of Dust2's panorama with the
            // playable map and match the source sky's color in exterior views.
            material.SetFloat("_Rotation", 225f);
            material.SetFloat("_Exposure", 1f);
            material.SetColor("_Tint", new Color(0.4f, 0.47f, 0.5f, 0.5f));
        }
        EditorUtility.SetDirty(material);
        RenderSettings.skybox = material;
        Debug.Log("CS2 Viewer: Using official sky texture " + texturePath + " for " + mapName + ".");
        return true;
    }

    private static int HideNonvisualMeshes(GameObject part)
    {
        int count = 0;
        foreach (MeshRenderer renderer in part.GetComponentsInChildren<MeshRenderer>(true))
        {
            bool blocklight = renderer.name.IndexOf("blocklight", StringComparison.OrdinalIgnoreCase) >= 0;
            bool reflectivity = renderer.name.IndexOf("reflectivity_", StringComparison.OrdinalIgnoreCase) >= 0;
            if (!blocklight && !reflectivity)
            {
                continue;
            }
            renderer.enabled = false;
            count++;
        }
        return count;
    }

    private static int ApplyFallbackMaterials(GameObject part, Material fallbackMaterial)
    {
        int count = 0;
        foreach (Renderer renderer in part.GetComponentsInChildren<Renderer>(true))
        {
            if (!renderer.enabled)
            {
                continue;
            }
            Material[] materials = renderer.sharedMaterials;
            bool changed = false;
            for (int i = 0; i < materials.Length; i++)
            {
                Material current = materials[i];
                if (current == null || current.name == "glTF-Default-Material" ||
                    current.shader == null || current.shader.name == "Hidden/InternalErrorShader")
                {
                    materials[i] = fallbackMaterial;
                    changed = true;
                    count++;
                }
            }
            if (changed)
            {
                renderer.sharedMaterials = materials;
            }
        }
        return count;
    }

    [Serializable]
    private sealed class OverlayGltfDocument
    {
        public OverlayGltfMaterial[] materials;
    }

    [Serializable]
    private sealed class CollisionGltfDocument
    {
        public CollisionGltfNode[] nodes;
        public CollisionGltfScene[] scenes;
    }

    [Serializable]
    private sealed class CollisionGltfScene
    {
        public int[] nodes;
    }

    [Serializable]
    private sealed class CollisionGltfNode
    {
        public string name;
        public CollisionGltfExtras extras;
    }

    [Serializable]
    private sealed class CollisionGltfExtras
    {
        public string SurfaceProperty;
        public string[] InteractAs;
    }

    [Serializable]
    private sealed class OverlayGltfMaterial
    {
        public string name;
        public OverlayGltfExtras extras;
    }

    [Serializable]
    private sealed class OverlayGltfExtras
    {
        public OverlayVmat vmat;
    }

    [Serializable]
    private sealed class OverlayVmat
    {
        public string ShaderName;
        public OverlayIntParams IntParams;
    }

    [Serializable]
    private sealed class OverlayIntParams
    {
        public int F_BLEND_MODE;
        public int F_OVERLAY;
        public int F_DEPTHBIAS;
        public int F_DEPTH_BIAS;
    }

    private enum OverlayKind
    {
        Multiply,
        Alpha
    }

    private static int ApplyMultiplyOverlays(GameObject part, string sourcePath, string mapName)
    {
        return ApplyMultiplyOverlays(part, new[] { sourcePath }, mapName);
    }

    private static int ApplyMultiplyOverlays(GameObject part, IEnumerable<string> sourcePaths, string mapName)
    {
        // glTF keeps VMAT metadata but cannot express Source overlay blend modes
        // or the polygon-offset behavior F_OVERLAY cards need after the depth-bias
        // pull. Remap multiply and alpha overlay materials onto dedicated shaders.
        var multiplyNames = new HashSet<string>(StringComparer.Ordinal);
        var alphaNames = new HashSet<string>(StringComparer.Ordinal);
        foreach (string sourcePath in sourcePaths)
        {
            var document = JsonUtility.FromJson<OverlayGltfDocument>(File.ReadAllText(sourcePath));
            if (document == null || document.materials == null)
            {
                throw new InvalidOperationException("Could not read map material metadata from " + sourcePath);
            }
            foreach (OverlayGltfMaterial material in document.materials)
            {
                if (material == null || string.IsNullOrEmpty(material.name))
                {
                    continue;
                }
                OverlayVmat vmat = material.extras != null ? material.extras.vmat : null;
                if (vmat == null)
                {
                    continue;
                }
                OverlayIntParams ints = vmat.IntParams;
                bool isStaticOverlay = string.Equals(vmat.ShaderName, "csgo_static_overlay.vfx", StringComparison.Ordinal);
                if (isStaticOverlay && ints != null && ints.F_BLEND_MODE == 3)
                {
                    multiplyNames.Add(material.name);
                }
                else if ((isStaticOverlay && ints != null && (ints.F_BLEND_MODE == 1 || ints.F_BLEND_MODE == 2)) ||
                         (ints != null && (ints.F_OVERLAY == 1 || ints.F_DEPTHBIAS == 1 || ints.F_DEPTH_BIAS == 1)))
                {
                    alphaNames.Add(material.name);
                }
            }
        }

        foreach (string name in multiplyNames)
        {
            if (alphaNames.Contains(name))
            {
                throw new InvalidOperationException("Overlay material '" + name + "' is both multiply and alpha in " + mapName);
            }
        }

        int count = 0;
        count += AssignOverlayMaterials(part, mapName, multiplyNames, OverlayKind.Multiply, MultiplyOverlayShaderPath,
            " (multiply overlay)", (int)RenderQueue.Transparent + 1);
        count += AssignOverlayMaterials(part, mapName, alphaNames, OverlayKind.Alpha, AlphaOverlayShaderPath,
            " (alpha overlay)", (int)RenderQueue.Transparent);
        return count;
    }

    private static int AssignOverlayMaterials(
        GameObject part,
        string mapName,
        HashSet<string> names,
        OverlayKind kind,
        string shaderPath,
        string suffix,
        int renderQueue)
    {
        if (names.Count == 0)
        {
            return 0;
        }

        Shader shader = AssetDatabase.LoadAssetAtPath<Shader>(shaderPath);
        if (shader == null)
        {
            throw new InvalidOperationException("Missing overlay shader at " + shaderPath);
        }

        var replacements = new Dictionary<Material, Material>();
        int count = 0;
        int alreadyApplied = 0;
        foreach (Renderer renderer in part.GetComponentsInChildren<Renderer>(true))
        {
            if (!renderer.enabled)
            {
                continue;
            }

            Material[] materials = renderer.sharedMaterials;
            bool changed = false;
            for (int i = 0; i < materials.Length; i++)
            {
                Material original = materials[i];
                if (original == null)
                {
                    continue;
                }

                if (original.shader == shader && original.name.EndsWith(suffix, StringComparison.Ordinal))
                {
                    string baseName = original.name.Substring(0, original.name.Length - suffix.Length);
                    if (names.Contains(baseName))
                    {
                        alreadyApplied++;
                        continue;
                    }
                }

                if (!names.Contains(original.name))
                {
                    continue;
                }

                if (!replacements.TryGetValue(original, out Material replacement))
                {
                    replacement = GetOverlayMaterial(original, shader, mapName, suffix, renderQueue, kind);
                    replacements.Add(original, replacement);
                }

                materials[i] = replacement;
                changed = true;
                count++;
            }

            if (changed)
            {
                renderer.sharedMaterials = materials;
            }
        }

        if (count == 0 && alreadyApplied == 0)
        {
            throw new InvalidOperationException(
                kind + " overlay materials were not found in " + mapName + " scene geometry.");
        }

        return count;
    }

    private static Material GetOverlayMaterial(
        Material original,
        Shader shader,
        string mapName,
        string suffix,
        int renderQueue,
        OverlayKind kind)
    {
        if (!original.HasProperty("baseColorTexture") || !original.HasProperty("baseColorFactor") ||
            !AssetDatabase.TryGetGUIDAndLocalFileIdentifier(original, out string guid, out long localId))
        {
            throw new InvalidOperationException("Cannot convert imported overlay material " + original.name);
        }
        if (!AssetDatabase.IsValidFolder(OverlayMaterialFolder))
        {
            AssetDatabase.CreateFolder(MaterialFolder, "MapOverlays");
        }
        string mapFolder = OverlayMaterialFolder + "/" + mapName;
        if (!AssetDatabase.IsValidFolder(mapFolder))
        {
            AssetDatabase.CreateFolder(OverlayMaterialFolder, mapName);
        }
        string path = mapFolder + "/" + guid + "_" + localId + "_" + kind + ".mat";
        Material result = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (result == null)
        {
            result = new Material(shader);
            AssetDatabase.CreateAsset(result, path);
        }
        result.name = original.name + suffix;
        result.shader = shader;
        result.SetTexture("baseColorTexture", original.GetTexture("baseColorTexture"));
        result.SetColor("baseColorFactor", original.GetColor("baseColorFactor"));
        result.SetTextureScale("baseColorTexture", original.GetTextureScale("baseColorTexture"));
        result.SetTextureOffset("baseColorTexture", original.GetTextureOffset("baseColorTexture"));
        result.renderQueue = renderQueue;
        EditorUtility.SetDirty(result);
        return result;
    }

    private static void RegisterBuildScenes(List<string> availableScenePaths)
    {
        HashSet<string> mapPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        List<EditorBuildSettingsScene> orderedScenes = new List<EditorBuildSettingsScene>();

        // Regenerating maps must not replace the application's startup menu.
        string mainMenuPath = SceneFolder + "/MainMenu.unity";
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(mainMenuPath) != null)
        {
            orderedScenes.Add(new EditorBuildSettingsScene(mainMenuPath, true));
            mapPaths.Add(mainMenuPath);
        }

        foreach (string mapName in MapNames)
        {
            string path = SceneFolder + "/" + mapName + ".unity";
            mapPaths.Add(path);
            if (availableScenePaths.Contains(path))
            {
                orderedScenes.Add(new EditorBuildSettingsScene(path, true));
            }
        }

        foreach (EditorBuildSettingsScene existing in EditorBuildSettings.scenes)
        {
            if (!mapPaths.Contains(existing.path))
            {
                orderedScenes.Add(existing);
            }
        }

        EditorBuildSettings.scenes = orderedScenes.ToArray();
    }

    private static GameObject CreateMapCollision(string mapName, Scene scene,
        out int colliderCount, out Bounds bounds)
    {
        List<string> sourcePaths = FindCollisionMapPaths(mapName);
        if (sourcePaths.Count == 0)
        {
            throw new InvalidOperationException("Missing official collision parts for " + mapName +
                ". Run Tools/Export-CS2Maps.ps1 before building the scene.");
        }

        GameObject root = new GameObject(CollisionRootPrefix + mapName + ")");
        SceneManager.MoveGameObjectToScene(root, scene);
        bounds = new Bounds();
        bool hasBounds = false;
        colliderCount = 0;
        foreach (string sourcePath in sourcePaths)
        {
            AssetDatabase.ImportAsset(sourcePath,
                ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
            GameObject prefab = LoadMapPrefab(sourcePath);
            if (prefab == null)
            {
                throw new InvalidOperationException("Could not load collision prefab at " + sourcePath);
            }
            GameObject part = PrefabUtility.InstantiatePrefab(prefab, scene) as GameObject;
            if (part == null)
            {
                throw new InvalidOperationException("Could not instantiate collision prefab at " + sourcePath);
            }
            part.transform.SetParent(root.transform, true);
            foreach (Renderer renderer in part.GetComponentsInChildren<Renderer>(true))
            {
                renderer.enabled = false;
            }

            CollisionGltfDocument source = JsonUtility.FromJson<CollisionGltfDocument>(
                File.ReadAllText(sourcePath));
            MeshFilter[] filters = part.GetComponentsInChildren<MeshFilter>(true);
            ValidateCollisionNodeOrder(source, filters, sourcePath);
            int mappedMaterials = 0;
            for (int nodeIndex = 0; nodeIndex < filters.Length; nodeIndex++)
            {
                MeshFilter filter = filters[nodeIndex];
                CollisionGltfNode node = source.nodes[nodeIndex];
                CollisionGltfExtras extras = node.extras;
                Cs2BulletMaterial material = Cs2BulletMaterials.FromSurfaceProperty(
                    extras != null ? extras.SurfaceProperty : null);
                // Source marks sky brushes by InteractAs while their surface is "default".
                // Keep them silent and non-penetrable even with an explicit override.
                if (HasCollisionInteraction(extras, "sky"))
                {
                    material = Cs2BulletMaterial.Sky;
                }
                Cs2BulletMaterialOverride materialOverride =
                    filter.GetComponent<Cs2BulletMaterialOverride>();
                if (materialOverride == null)
                {
                    materialOverride = filter.gameObject.AddComponent<Cs2BulletMaterialOverride>();
                }
                materialOverride.Material = material;
                materialOverride.SurfaceProperty = extras != null
                    ? extras.SurfaceProperty : null;
                materialOverride.IgnoreForBullets =
                    HasCollisionInteraction(extras, "passbullets") ||
                    HasCollisionInteraction(extras, "playerclip") ||
                    HasCollisionInteraction(extras, "npcclip");
                if (material != Cs2BulletMaterial.Unknown)
                {
                    mappedMaterials++;
                }

                Mesh mesh = filter.sharedMesh;
                if (mesh == null || mesh.vertexCount < 3 || mesh.subMeshCount == 0 ||
                    mesh.GetIndexCount(0) < 3)
                {
                    continue;
                }
                // These static meshes come from the map's Source 2 physics data.
                MeshCollider collider = filter.gameObject.AddComponent<MeshCollider>();
                collider.sharedMesh = mesh;
                if (!hasBounds)
                {
                    bounds = collider.bounds;
                    hasBounds = true;
                }
                else
                {
                    bounds.Encapsulate(collider.bounds);
                }
                colliderCount++;
            }
            Debug.Log("CS2 Viewer: " + sourcePath + " assigned explicit surface metadata to " +
                filters.Length + " collision meshes (" + mappedMaterials + " recognized, " +
                (filters.Length - mappedMaterials) + " unknown).");
        }
        return root;
    }

    private static void ValidateCollisionNodeOrder(CollisionGltfDocument source,
        MeshFilter[] filters, string sourcePath)
    {
        if (source == null || source.nodes == null || source.scenes == null ||
            source.scenes.Length != 1 || source.scenes[0] == null ||
            source.scenes[0].nodes == null || source.nodes.Length != filters.Length ||
            source.scenes[0].nodes.Length != source.nodes.Length)
        {
            throw new InvalidOperationException("Collision glTF node and imported mesh counts differ: " +
                sourcePath + ". Surface properties cannot be assigned safely.");
        }

        for (int nodeIndex = 0; nodeIndex < filters.Length; nodeIndex++)
        {
            CollisionGltfNode node = source.nodes[nodeIndex];
            MeshFilter filter = filters[nodeIndex];
            string meshName = filter.sharedMesh != null ? filter.sharedMesh.name : null;
            if (source.scenes[0].nodes[nodeIndex] != nodeIndex || node == null ||
                filter.transform.GetSiblingIndex() != nodeIndex ||
                !string.Equals(meshName, node.name, StringComparison.Ordinal))
            {
                throw new InvalidOperationException("Collision glTF node order differs from imported " +
                    "mesh order at index " + nodeIndex + " in " + sourcePath +
                    ". Expected node and mesh name: " + (node != null ? node.name : "<null>") +
                    "; imported GameObject: " + filter.name + "; mesh: " +
                    (meshName ?? "<null>") + "; sibling: " +
                    filter.transform.GetSiblingIndex() +
                    ". Surface properties cannot be assigned safely.");
            }
        }
    }

    private static bool HasCollisionInteraction(CollisionGltfExtras extras, string token)
    {
        if (extras == null || extras.InteractAs == null)
        {
            return false;
        }
        foreach (string interaction in extras.InteractAs)
        {
            if (string.Equals(interaction, token, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    private static bool TryFindAuthenticSpawn(string mapName, GameObject mapRoot, out Vector3 spawn, out float yaw)
    {
        // Standard scenes use info_player_terrorist origins and yaw angles from
        // maps/<map>/entities/default_ents.vents_c in the official CS2 map VPK.
        Vector3 sourceOrigin;
        float sourceYaw;
        switch (mapName)
        {
            case "de_dust2":
                sourceOrigin = new Vector3(-822.365173f, -795.64209f, 150.709f);
                sourceYaw = 106.999992f;
                break;
            case "de_inferno":
                sourceOrigin = new Vector3(-1586.52f, 440.79f, -46f);
                sourceYaw = 337f;
                break;
            case "de_nuke":
                sourceOrigin = new Vector3(-1808f, -1025f, -400.634f);
                sourceYaw = 329f;
                break;
            default:
                spawn = default;
                yaw = 0f;
                return false;
        }

        // Source 2 Viewer converts Source (x,y,z) to glTF (y,z,x) in meters.
        // glTFast converts glTF's right-handed coordinates to Unity by flipping X.
        Vector3 expected = new Vector3(-sourceOrigin.y, sourceOrigin.z, sourceOrigin.x) * 0.0254f;
        yaw = -sourceYaw;
        spawn = default;

        // Find the visible floor close to the official point. Render mesh collision
        // may be slightly offset from Source's actual player collision surface.
        float[] offsets = { 0f, -0.4f, 0.4f };
        float bestScore = float.PositiveInfinity;
        Vector3 bestPoint = default;
        foreach (float xOffset in offsets)
        {
            foreach (float zOffset in offsets)
            {
                Vector3 origin = expected + new Vector3(xOffset, 0.75f, zOffset);
                RaycastHit[] hits = Physics.RaycastAll(origin, Vector3.down, 2.75f, ~0, QueryTriggerInteraction.Ignore);
                foreach (RaycastHit hit in hits)
                {
                    if (!hit.collider.transform.IsChildOf(mapRoot.transform) || hit.normal.y < 0.7f ||
                        !HasHeadClearance(mapRoot.transform, hit.point))
                    {
                        continue;
                    }

                    float score = Mathf.Abs(hit.point.y - expected.y) +
                                  new Vector2(xOffset, zOffset).magnitude;
                    if (score < bestScore)
                    {
                        bestScore = score;
                        bestPoint = hit.point;
                    }
                }
            }
        }

        if (float.IsPositiveInfinity(bestScore))
        {
            yaw = 0f;
            return false;
        }

        spawn = bestPoint + Vector3.up * 0.08f;
        return true;
    }

    private static bool TryFindSpawn(GameObject mapRoot, Bounds bounds, out Vector3 spawn)
    {
        spawn = default;
        List<Vector3> surfaces = new List<Vector3>();
        float rayStartY = bounds.max.y + Mathf.Max(2f, bounds.size.y * 0.05f);
        float rayLength = rayStartY - bounds.min.y + 2f;
        float[] offsets = { 0f, -0.1f, 0.1f, -0.2f, 0.2f, -0.3f, 0.3f, -0.4f, 0.4f };

        foreach (float xOffset in offsets)
        {
            foreach (float zOffset in offsets)
            {
                Vector3 origin = new Vector3(
                    bounds.center.x + xOffset * bounds.size.x,
                    rayStartY,
                    bounds.center.z + zOffset * bounds.size.z);
                RaycastHit[] hits = Physics.RaycastAll(origin, Vector3.down, rayLength, ~0, QueryTriggerInteraction.Ignore);
                foreach (RaycastHit hit in hits)
                {
                    if (!hit.collider.transform.IsChildOf(mapRoot.transform) || hit.normal.y < 0.7f ||
                        !HasHeadClearance(mapRoot.transform, hit.point))
                    {
                        continue;
                    }

                    surfaces.Add(hit.point);
                }
            }
        }

        if (surfaces.Count == 0)
        {
            // Still make the viewer scene when the imported meshes cannot be
            // raycast yet. The player can be positioned manually in the Inspector.
            spawn = new Vector3(bounds.center.x, bounds.max.y + PlayerHeight, bounds.center.z);
            return false;
        }

        // A lower percentile favors playable ground over roofs, while proximity to
        // the map center keeps the initial position practical for exploration.
        surfaces.Sort((a, b) => a.y.CompareTo(b.y));
        float targetY = surfaces[Mathf.FloorToInt((surfaces.Count - 1) * 0.3f)].y;
        float heightScale = Mathf.Max(1f, bounds.size.y * 0.1f);
        float horizontalScale = Mathf.Max(1f, Mathf.Max(bounds.size.x, bounds.size.z));
        float bestScore = float.PositiveInfinity;
        Vector3 bestPoint = surfaces[0];

        foreach (Vector3 point in surfaces)
        {
            Vector2 horizontalOffset = new Vector2(point.x - bounds.center.x, point.z - bounds.center.z);
            float score = Mathf.Abs(point.y - targetY) / heightScale +
                          horizontalOffset.magnitude / horizontalScale;
            if (score < bestScore)
            {
                bestScore = score;
                bestPoint = point;
            }
        }

        spawn = bestPoint + Vector3.up * 0.08f;
        return true;
    }

    private static bool HasHeadClearance(Transform mapRoot, Vector3 floorPoint)
    {
        Vector3 origin = floorPoint + Vector3.up * 0.2f;
        RaycastHit[] hits = Physics.RaycastAll(origin, Vector3.up, PlayerHeight - 0.15f, ~0, QueryTriggerInteraction.Ignore);
        foreach (RaycastHit hit in hits)
        {
            if (hit.collider.transform.IsChildOf(mapRoot))
            {
                return false;
            }
        }

        return true;
    }

    private static void CreatePlayer(Scene scene, Vector3 spawn, float yaw,
        bool hasOfficialSky, string mapName)
    {
        GameObject player = new GameObject("Player");
        SceneManager.MoveGameObjectToScene(player, scene);
        player.transform.position = spawn;
        player.transform.rotation = Quaternion.Euler(0f, yaw, 0f);

        CharacterController controller = player.AddComponent<CharacterController>();
        controller.height = PlayerHeight;
        controller.radius = PlayerRadius;
        controller.center = Vector3.up * (PlayerHeight * 0.5f);
        controller.stepOffset = 18f * FirstPersonViewer.MetersPerSourceUnit;
        controller.slopeLimit = Mathf.Acos(0.7f) * Mathf.Rad2Deg;

        GameObject cameraObject = new GameObject("Main Camera");
        cameraObject.tag = "MainCamera";
        cameraObject.transform.SetParent(player.transform, false);
        cameraObject.transform.localPosition = Vector3.up * (64f * 0.0254f);
        Camera camera = cameraObject.AddComponent<Camera>();
        camera.fieldOfView = FirstPersonViewer.Cs2VerticalFieldOfView;
        camera.nearClipPlane = 0.02f;
        camera.farClipPlane = 2000f;
        camera.clearFlags = hasOfficialSky ? CameraClearFlags.Skybox : CameraClearFlags.SolidColor;
        camera.backgroundColor = new Color(0.58f, 0.72f, 0.86f);
        camera.allowMSAA = true;
        cameraObject.AddComponent<AudioListener>();
        cameraObject.AddComponent<Cs2PostProcessing>();

        // Awake finds the child camera, so no serialized field editing is needed.
        player.AddComponent<FirstPersonViewer>();
        player.AddComponent<FirstPersonViewmodel>();
        player.AddComponent<Cs2Hud>();
    }

    private static void CreateLighting(Scene scene, GameObject mapRoot, string mapName)
    {
        // Source 2 Viewer exports light_environment as a glTF directional light.
        // glTFast imports its official orientation and color, but its physical
        // illuminance is much too bright for this unbaked Built-in RP viewer.
        // Keep one imported sun and use the existing visual baseline, scaled by
        // each map's light_environment brightness. Geometry-only exports need a
        // sun created from the same entity values.
        float pitch, yaw, brightness, skyIntensity;
        Color sunColor, skyColor;
        bool dust2Lighting = mapName == "de_dust2";
        switch (mapName)
        {
            case "de_dust2":
                pitch = 50f; yaw = 43f; brightness = 2.5f;
                sunColor = new Color32(255, 222, 189, 255);
                skyColor = new Color32(211, 226, 248, 255);
                skyIntensity = 0.960784f;
                break;
            case "de_inferno":
                pitch = 63f; yaw = 218f; brightness = 3f;
                sunColor = new Color32(255, 247, 235, 255);
                skyColor = new Color32(136, 199, 255, 255);
                skyIntensity = 0.875f;
                break;
            case "de_nuke":
                pitch = 60f; yaw = 26f; brightness = 2.4f;
                sunColor = new Color32(255, 252, 239, 255);
                skyColor = new Color32(67, 122, 182, 255);
                skyIntensity = 2.2f;
                break;
            default:
                pitch = 50f; yaw = 43f; brightness = 2.5f;
                sunColor = Color.white;
                skyColor = new Color(0.88f, 0.9f, 0.94f);
                skyIntensity = 1f;
                break;
        }

        Light sun = null;
        foreach (Light imported in mapRoot.GetComponentsInChildren<Light>(true))
        {
            if (imported.type != LightType.Directional)
            {
                continue;
            }
            if (sun == null)
            {
                sun = imported;
            }
            else
            {
                imported.enabled = false;
                Debug.LogWarning("CS2 Viewer: Disabled duplicate imported directional light in " + mapName + ".");
            }
        }

        if (sun == null)
        {
            GameObject lightObject = new GameObject("Sun");
            SceneManager.MoveGameObjectToScene(lightObject, scene);
            sun = lightObject.AddComponent<Light>();
            sun.type = LightType.Directional;
            float pitchRadians = pitch * Mathf.Deg2Rad;
            float yawRadians = yaw * Mathf.Deg2Rad;
            // Source forward (x,y,z) maps into Unity as (-y,z,x).
            Vector3 direction = new Vector3(
                -Mathf.Cos(pitchRadians) * Mathf.Sin(yawRadians),
                -Mathf.Sin(pitchRadians),
                Mathf.Cos(pitchRadians) * Mathf.Cos(yawRadians));
            lightObject.transform.rotation = Quaternion.LookRotation(direction, Vector3.up);
            Debug.Log("CS2 Viewer: Created fallback sun from " + mapName + " light_environment.");
        }

        sun.enabled = true;
        // Source 2's exported glTF stores this color in linear RGB. Use those
        // same channels for Dust2 instead of the unconverted 8-bit entity RGB.
        sun.color = dust2Lighting ? sunColor.linear : sunColor;
        // Dust2: a bit more direct sun punch to match CS2 sunlit plaster; other
        // maps keep the previous relative scale.
        sun.intensity = dust2Lighting ? 1.65f : 0.75f * brightness / 2.5f;
        sun.shadows = LightShadows.Soft;
        RenderSettings.sun = sun;

        if (dust2Lighting)
        {
            // Irradiance atlas = diffuse bounce. Realtime sun adds direct light
            // and shadows. Stronger trilight fill keeps balcony undersides and
            // shaded plaster readable like CS2 instead of crushed black.
            const float fill = 1.05f;
            RenderSettings.ambientMode = AmbientMode.Trilight;
            Color skyFill = skyColor.linear * (0.82f * fill);
            skyFill.a = 1f;
            RenderSettings.ambientSkyColor = skyFill;
            RenderSettings.ambientEquatorColor = new Color(0.55f, 0.50f, 0.44f) * fill;
            RenderSettings.ambientGroundColor = new Color(0.34f, 0.30f, 0.26f) * fill;
            RenderSettings.ambientIntensity = 1f;
            // Let baked bounce show through realtime shadows.
            sun.shadowStrength = 0.72f;
            Debug.Log("CS2 Viewer: Dust2-style sun at 1.65, ambient fill " + fill +
                ", shadow strength 0.72 for " + mapName + ".");
            return;
        }

        RenderSettings.ambientMode = AmbientMode.Flat;
        // Source's skycolor/skyintensity feed baked probe and lightmap data.
        // This viewer has no such bake, so tint the existing flat ambient light
        // toward the official sky hue without treating skyintensity as a direct
        // Unity ambient-light multiplier.
        float skyLuminance = 0.2126f * skyColor.r + 0.7152f * skyColor.g + 0.0722f * skyColor.b;
        Color skyHue = skyColor / Mathf.Max(0.01f, skyLuminance);
        // Inferno has many enclosed passages lit by Source 2's baked probes
        // and local lamps, neither of which is present in the visual glTF.
        // Give those passages enough fill light to remain navigable.
        Color ambientBase = mapName == "de_inferno"
            ? new Color(0.62f, 0.62f, 0.62f)
            : new Color(0.45f, 0.46f, 0.48f);
        RenderSettings.ambientLight = new Color(
            ambientBase.r * Mathf.Lerp(1f, skyHue.r, 0.2f),
            ambientBase.g * Mathf.Lerp(1f, skyHue.g, 0.2f),
            ambientBase.b * Mathf.Lerp(1f, skyHue.b, 0.2f));
        Debug.Log("CS2 Viewer: " + mapName + " sun brightness " + brightness +
                  ", sky intensity " + skyIntensity + " (baked ambient reference).");
    }

    private static void ApplyDust2Lightmap(GameObject mapRoot)
    {
        Texture2D atlas = AssetDatabase.LoadAssetAtPath<Texture2D>(Dust2IrradiancePath);
        if (atlas == null || atlas.width != 8192 || atlas.height != 8192 ||
            atlas.wrapMode != TextureWrapMode.Clamp)
        {
            throw new InvalidOperationException("Dust2 requires an 8192x8192 Clamp-wrapped irradiance atlas at " + Dust2IrradiancePath);
        }

        Dust2LightmapLoader loader = mapRoot.GetComponent<Dust2LightmapLoader>();
        if (loader == null)
        {
            loader = mapRoot.AddComponent<Dust2LightmapLoader>();
        }
        loader.Irradiance = atlas;
        loader.DirectionalIrradiance = AssetDatabase.LoadAssetAtPath<Texture2D>(Dust2DirectionalPath);
        loader.DirectLightShadows = AssetDatabase.LoadAssetAtPath<Texture2D>(Dust2ShadowPath);
        if (loader.DirectionalIrradiance == null)
        {
            Debug.LogWarning("CS2 Viewer: Dust2 directional_irradiance.png missing; using non-directional irradiance only.");
        }
        int assigned = loader.Apply();
        foreach (MeshRenderer renderer in mapRoot.GetComponentsInChildren<MeshRenderer>(true))
        {
            if (renderer.lightmapIndex != 0)
            {
                continue;
            }
            GameObjectUtility.SetStaticEditorFlags(renderer.gameObject,
                GameObjectUtility.GetStaticEditorFlags(renderer.gameObject) | StaticEditorFlags.ContributeGI);
            renderer.receiveGI = ReceiveGI.Lightmaps;
        }
        if (assigned < 2500 || assigned > 2600)
        {
            throw new InvalidOperationException("Dust2 lightmap UV layout changed: " + assigned +
                " renderers assigned; expected about 2564. Re-audit map export before saving.");
        }
        Debug.Log("CS2 Viewer: Assigned official Dust2 irradiance to " + assigned +
            " renderers with normalized UV2; atlas " + atlas.format + " " + atlas.width + "x" + atlas.height + ".");
    }

    private static void CreateDust2LocalLights(Scene scene)
    {
        // The shipped de_dust2 default_ents.vents has four light_barn fixtures.
        // Source 2 bakes these area lights and their bounce into lightmaps and
        // probes, which are not present in our glTF scene. Unity's Built-in RP
        // cannot render area lights in real time, so use short, shadowless spot
        // lights at the official origins and downward directions. Their Unity
        // intensities and cone angles are conservative visual approximations.
        GameObject existing = GameObject.Find("Dust2 Local Lights");
        if (existing != null && existing.scene == scene)
        {
            UnityEngine.Object.DestroyImmediate(existing);
        }
        GameObject root = new GameObject("Dust2 Local Lights");
        SceneManager.MoveGameObjectToScene(root, scene);
        CreateDust2BarnLight(root.transform, 5123, new Vector3(325.308746f, 2371.635986f, 31.464579f),
            new Color32(255, 190, 135, 255), 168.903f, 1.15f);
        CreateDust2BarnLight(root.transform, 5125, new Vector3(280.349609f, 2772.513184f, 23.790394f),
            new Color32(221, 230, 255, 255), 256f, 0.65f);
        CreateDust2BarnLight(root.transform, 5126, new Vector3(-1040f, 1424.563354f, 84.561882f),
            new Color32(255, 184, 123, 255), 204.848007f, 0.95f);
        CreateDust2BarnLight(root.transform, 5127, new Vector3(-691.999939f, 1424.563354f, 88.312721f),
            new Color32(255, 184, 123, 255), 204.848007f, 0.45f);
        Debug.Log("CS2 Viewer: Added four Dust2 local spot approximations at official light_barn origins.");
    }

    private static void CreateDust2BarnLight(Transform parent, int sourceId, Vector3 sourceOrigin,
        Color sourceColor, float sourceRangeInches, float intensity)
    {
        GameObject fixture = new GameObject("light_barn " + sourceId);
        fixture.transform.SetParent(parent, false);
        // Source 2 coordinates (x, y, z) become Unity (-y, z, x), in metres.
        fixture.transform.position = new Vector3(-sourceOrigin.y, sourceOrigin.z, sourceOrigin.x) * 0.0254f;
        // All four Dust2 light_barn entities have pitch 90, yaw 0: downwards.
        fixture.transform.rotation = Quaternion.LookRotation(Vector3.down, Vector3.forward);
        Light light = fixture.AddComponent<Light>();
        light.type = LightType.Spot;
        light.color = sourceColor.linear;
        light.intensity = intensity;
        light.range = sourceRangeInches * 0.0254f;
        light.spotAngle = 100f;
        light.shadows = LightShadows.None;
        light.bounceIntensity = 0f;
    }
}
