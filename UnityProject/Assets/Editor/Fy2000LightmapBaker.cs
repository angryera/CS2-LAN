using System;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

/// <summary>
/// Bakes the small $2000$ arena with the CPU lightmapper. The result is stored
/// in the scene's lighting data, so static shadows and bounce cost no runtime
/// shadow-map rendering. Run after Fy2000SceneBuilder.Build; rebuilding the
/// scene clears its lightmaps and requires another bake.
/// </summary>
public static class Fy2000LightmapBaker
{
    private const string ScenePath = "Assets/Scenes/fy_2000.unity";
    private const string LightingFolder = "Assets/Lighting";
    private const string SettingsPath = LightingFolder + "/fy_2000.lighting";

    [MenuItem("Tools/CS2 Viewer/Bake $2000$ Lighting")]
    public static void Bake()
    {
        Scene scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        SceneManager.SetActiveScene(scene);

        GameObject map = GameObject.Find("Map (fy_2000)");
        if (map == null || map.scene != scene)
            throw new InvalidOperationException("$2000$ arena visuals are missing from " + ScenePath);

        MeshRenderer[] renderers = map.GetComponentsInChildren<MeshRenderer>(true);
        if (renderers.Length < 30)
            throw new InvalidOperationException("Expected the complete $2000$ arena before baking; found " +
                                                renderers.Length + " renderers.");

        int prepared = 0;
        int reactiveModels = 0;
        foreach (MeshRenderer renderer in renderers)
        {
            MeshFilter filter = renderer.GetComponent<MeshFilter>();
            if (filter == null || filter.sharedMesh == null)
                throw new InvalidOperationException("Arena renderer has no mesh: " + renderer.name);
            Material material = renderer.sharedMaterial;
            if (material == null || material.shader == null ||
                material.shader.name == "Universal Render Pipeline/Unlit")
                throw new InvalidOperationException("Arena material must use a light-reactive shader before baking: " +
                                                    renderer.name);

            StaticEditorFlags flags = GameObjectUtility.GetStaticEditorFlags(renderer.gameObject);
            if ((flags & StaticEditorFlags.ContributeGI) != 0)
            {
                // Tiled cubes have a separate UV2 atlas for baked lighting.
                Mesh mesh = filter.sharedMesh;
                Vector2[] uv2 = mesh.uv2;
                if (uv2 == null || uv2.Length != mesh.vertexCount)
                    throw new InvalidOperationException("Arena mesh needs lightmap UV2: " + renderer.name);
                renderer.receiveGI = ReceiveGI.Lightmaps;
                renderer.scaleInLightmap = 1f;
                prepared++;
            }
            else
            {
                // Any non-static visuals use ambient and the live sun.
                renderer.receiveGI = ReceiveGI.LightProbes;
                renderer.lightProbeUsage = LightProbeUsage.BlendProbes;
                reactiveModels++;
            }
        }

        Light sun = RenderSettings.sun;
        if (sun == null || sun.gameObject.scene != scene || sun.type != LightType.Directional)
            throw new InvalidOperationException("$2000$ scene needs its arena directional sun before baking.");
        sun.lightmapBakeType = LightmapBakeType.Mixed;
        sun.shadows = LightShadows.Soft;

        LightingSettings settings = EnsureLightingSettings();
        settings.autoGenerate = false;
        settings.bakedGI = true;
        settings.realtimeGI = false;
        settings.lightmapper = LightingSettings.Lightmapper.ProgressiveCPU;
        settings.directionalityMode = LightmapsMode.NonDirectional;
        settings.mixedBakeMode = MixedLightingMode.Subtractive;
        settings.lightmapResolution = 8f;
        settings.lightmapMaxSize = 1024;
        settings.lightmapPadding = 2;
        settings.indirectScale = 1.4f;
        settings.directSampleCount = 32;
        settings.indirectSampleCount = 64;
        settings.environmentSampleCount = 32;
        settings.maxBounces = 2;
        settings.ao = true;
        settings.aoMaxDistance = 0.6f;
        settings.aoExponentDirect = 0.2f;
        settings.aoExponentIndirect = 0.5f;
        settings.prioritizeView = false;
        EditorUtility.SetDirty(settings);
        Lightmapping.lightingSettings = settings;

        AssetDatabase.SaveAssets();
        if (!EditorSceneManager.SaveScene(scene, ScenePath))
            throw new InvalidOperationException("Could not save prepared $2000$ scene.");

        Debug.Log("CS2 Viewer: starting $2000$ CPU lightmap bake for " + prepared +
                  " static renderers and " + reactiveModels +
                  " non-static renderers (8 texels/m, 1024 px atlas, non-directional).");
        if (!Lightmapping.Bake())
            throw new InvalidOperationException("$2000$ lightmap bake did not start or complete; inspect Editor log.");

        LightmapData[] maps = LightmapSettings.lightmaps;
        if (maps == null || maps.Length == 0)
            throw new InvalidOperationException("$2000$ bake completed without any lightmap textures.");
        if (LightmapSettings.lightmapsMode != LightmapsMode.NonDirectional)
            throw new InvalidOperationException("$2000$ bake produced directional lightmaps unexpectedly.");
        for (int i = 0; i < maps.Length; i++)
        {
            if (maps[i] == null || maps[i].lightmapColor == null)
                throw new InvalidOperationException("$2000$ lightmap " + i + " has no color texture.");
        }

        int mapped = 0;
        foreach (MeshRenderer renderer in renderers)
        {
            if ((GameObjectUtility.GetStaticEditorFlags(renderer.gameObject) &
                 StaticEditorFlags.ContributeGI) != 0 &&
                renderer.lightmapIndex >= 0 && renderer.lightmapIndex < maps.Length)
                mapped++;
        }
        if (mapped != prepared)
            throw new InvalidOperationException("$2000$ bake mapped " + mapped + "/" + prepared +
                                                " arena renderers. Inspect UV2 and lighting warnings.");

        if (!EditorSceneManager.SaveScene(scene, ScenePath))
            throw new InvalidOperationException("Could not save baked $2000$ scene.");
        AssetDatabase.SaveAssets();
        Debug.Log("CS2 Viewer: $2000$ lighting baked successfully: " + mapped +
                  " renderers, " + maps.Length + " non-directional lightmap atlas(es).");
    }

    private static LightingSettings EnsureLightingSettings()
    {
        EnsureFolder(LightingFolder, "Assets", "Lighting");
        LightingSettings settings = AssetDatabase.LoadAssetAtPath<LightingSettings>(SettingsPath);
        if (settings != null) return settings;
        settings = new LightingSettings();
        AssetDatabase.CreateAsset(settings, SettingsPath);
        return settings;
    }

    private static void EnsureFolder(string path, string parent, string name)
    {
        if (!AssetDatabase.IsValidFolder(path))
            AssetDatabase.CreateFolder(parent, name);
    }
}
