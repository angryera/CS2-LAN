using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using GLTFast;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

/// <summary>
/// Creates the URP 12 asset, points Graphics and Quality at it, converts materials
/// this project owns, and reimports glTF assets so glTFast builds URP shaders.
/// </summary>
public sealed class UrpImportGuard : AssetPostprocessor
{
    private void OnPreprocessAsset()
    {
        if (assetPath == null) return;
        if (!assetPath.EndsWith(".gltf", StringComparison.OrdinalIgnoreCase) &&
            !assetPath.EndsWith(".glb", StringComparison.OrdinalIgnoreCase))
            return;
        UrpMigration.EnsurePipelineAssigned();
    }
}

public static class UrpMigration
{
    public const string PipelinePath = "Assets/Settings/CS2UniversalRenderPipeline.asset";
    public const string RendererPath = "Assets/Settings/CS2UniversalRenderer.asset";
    private const string ProbePart = "Assets/Maps/de_dust2/parts/de_dust2_part_001.gltf";

    private static bool assigning;

    public static void Setup()
    {
        bool asyncShaders = EditorSettings.asyncShaderCompilation;
        SessionState.SetBool("Cs2.Urp.AsyncShaders", asyncShaders);
        EditorSettings.asyncShaderCompilation = false;
        try
        {
            EnsurePipelineAssigned();
            AssignQuality((UniversalRenderPipelineAsset)GraphicsSettings.renderPipelineAsset);
            ResetGltfPipelineCache();
            GLTFast.RenderPipeline detected = RenderPipelineUtils.RenderPipeline;
            if (detected != GLTFast.RenderPipeline.Universal)
                throw new InvalidOperationException("glTFast still sees " + detected + " after the pipeline assignment.");

            ConvertOwnedMaterials();
            int reimported = ReimportLegacyGltf();
            Cs2UrpPlayProbe.StampMaterialUpgrade();
            AssetDatabase.SaveAssets();
            string report = WriteReport(detected, reimported);
            Debug.Log("CS2 Viewer: " + report);
            Cs2UrpPlayProbe.Run();
        }
        catch (Exception exception)
        {
            Debug.LogError("CS2 Viewer: URP migration failed.\n" + exception);
            EditorSettings.asyncShaderCompilation = asyncShaders;
            EditorApplication.Exit(1);
        }
    }

    public static void EnsurePipelineAssigned()
    {
        if (assigning) return;
        UniversalRenderPipelineAsset current = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
        if (current == null)
            current = GraphicsSettings.renderPipelineAsset as UniversalRenderPipelineAsset;
        if (current != null &&
            AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(PipelinePath) == current &&
            RendererData(current) != null)
        {
            EnsureFeatures(current);
            return;
        }

        assigning = true;
        try
        {
            if (!AssetDatabase.IsValidFolder("Assets/Settings"))
                AssetDatabase.CreateFolder("Assets", "Settings");

            UniversalRendererData renderer = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(RendererPath);
            if (renderer == null)
            {
                MethodInfo create = typeof(UniversalRenderPipelineAsset).GetMethod(
                    "CreateRendererAsset",
                    BindingFlags.NonPublic | BindingFlags.Static,
                    null,
                    new[] { typeof(string), typeof(RendererType), typeof(bool), typeof(string) },
                    null);
                if (create == null)
                    throw new MissingMethodException("UniversalRenderPipelineAsset.CreateRendererAsset");
                renderer = (UniversalRendererData)create.Invoke(null, new object[]
                {
                    RendererPath,
                    RendererType.UniversalRenderer,
                    false,
                    "Renderer"
                });
            }

            UniversalRenderPipelineAsset pipeline = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(PipelinePath);
            if (pipeline == null)
            {
                pipeline = UniversalRenderPipelineAsset.Create(renderer);
                AssetDatabase.CreateAsset(pipeline, PipelinePath);
            }
            else
            {
                // An interrupted asset write can leave the pipeline pointing at a
                // renderer that Unity can no longer deserialize. Keep the pipeline
                // GUID and rebind its recovered renderer before importing glTF.
                SerializedObject serialized = new SerializedObject(pipeline);
                SerializedProperty renderers = serialized.FindProperty("m_RendererDataList");
                if (renderers == null)
                    throw new InvalidOperationException("URP asset has no renderer data list.");
                if (renderers.arraySize == 0) renderers.arraySize = 1;
                renderers.GetArrayElementAtIndex(0).objectReferenceValue = renderer;
                SerializedProperty defaultIndex = serialized.FindProperty("m_DefaultRendererIndex");
                if (defaultIndex != null) defaultIndex.intValue = 0;
                serialized.ApplyModifiedPropertiesWithoutUndo();
            }

            pipeline.supportsCameraDepthTexture = true;
            pipeline.supportsCameraOpaqueTexture = true;
            pipeline.supportsHDR = true;
            pipeline.msaaSampleCount = 4;
            pipeline.shadowDistance = 150f;
            pipeline.shadowCascadeCount = 4;
            EditorUtility.SetDirty(pipeline);

            EnsureFeatures(pipeline);
            GraphicsSettings.renderPipelineAsset = pipeline;
            QualitySettings.renderPipeline = pipeline;
            AssetDatabase.SaveAssets();
            ResetGltfPipelineCache();
        }
        finally
        {
            assigning = false;
        }
    }

    private static void AssignQuality(UniversalRenderPipelineAsset pipeline)
    {
        int previous = QualitySettings.GetQualityLevel();
        string[] names = QualitySettings.names;
        for (int i = 0; i < names.Length; i++)
        {
            QualitySettings.SetQualityLevel(i, false);
            QualitySettings.renderPipeline = pipeline;
        }
        QualitySettings.SetQualityLevel(previous, false);
    }

    private static void EnsureFeatures(UniversalRenderPipelineAsset pipeline)
    {
        UniversalRendererData renderer = RendererData(pipeline);
        if (renderer == null)
            throw new InvalidOperationException("URP asset has no Universal renderer.");

        bool hasDecal = false;
        bool hasImage = false;
        foreach (ScriptableRendererFeature feature in renderer.rendererFeatures)
        {
            if (feature == null) continue;
            if (feature.GetType().Name == "DecalRendererFeature") hasDecal = true;
            if (feature is Cs2UrpImageFeature) hasImage = true;
        }
        if (!hasDecal) AddFeature(renderer, CreateDecalFeature());
        if (!hasImage) AddFeature(renderer, ScriptableObject.CreateInstance<Cs2UrpImageFeature>());
        EditorUtility.SetDirty(renderer);
    }

    private static UniversalRendererData RendererData(UniversalRenderPipelineAsset pipeline)
    {
        UniversalRendererData direct = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(RendererPath);
        if (direct != null) return direct;
        SerializedObject so = new SerializedObject(pipeline);
        SerializedProperty list = so.FindProperty("m_RendererDataList");
        if (list == null || list.arraySize == 0) return null;
        return list.GetArrayElementAtIndex(0).objectReferenceValue as UniversalRendererData;
    }

    private static ScriptableRendererFeature CreateDecalFeature()
    {
        Type featureType = typeof(UniversalRenderPipelineAsset).Assembly.GetType(
            "UnityEngine.Rendering.Universal.DecalRendererFeature");
        if (featureType == null)
            throw new InvalidOperationException("URP 12 DecalRendererFeature was not found.");
        ScriptableRendererFeature feature = (ScriptableRendererFeature)ScriptableObject.CreateInstance(featureType);
        FieldInfo settingsField = featureType.GetField("m_Settings", BindingFlags.Instance | BindingFlags.NonPublic);
        object settings = settingsField.GetValue(feature);
        Type settingsType = settings.GetType();
        FieldInfo technique = settingsType.GetField("technique");
        technique.SetValue(settings, Enum.Parse(technique.FieldType, "ScreenSpace"));
        settingsType.GetField("maxDrawDistance").SetValue(settings, 1000f);
        FieldInfo screenField = settingsType.GetField("screenSpaceSettings");
        object screen = Activator.CreateInstance(screenField.FieldType);
        FieldInfo normalBlend = screenField.FieldType.GetField("normalBlend");
        normalBlend.SetValue(screen, Enum.Parse(normalBlend.FieldType, "Low"));
        screenField.FieldType.GetField("useGBuffer").SetValue(screen, false);
        screenField.SetValue(settings, screen);
        FieldInfo bufferField = settingsType.GetField("dBufferSettings");
        bufferField.SetValue(settings, Activator.CreateInstance(bufferField.FieldType));
        settingsField.SetValue(feature, settings);
        feature.Create();
        return feature;
    }

    private static void AddFeature(ScriptableRendererData data, ScriptableObject feature)
    {
        feature.name = feature.GetType().Name;
        if (EditorUtility.IsPersistent(data))
            AssetDatabase.AddObjectToAsset(feature, data);
        string guid;
        long localId;
        AssetDatabase.TryGetGUIDAndLocalFileIdentifier(feature, out guid, out localId);
        SerializedObject so = new SerializedObject(data);
        SerializedProperty features = so.FindProperty("m_RendererFeatures");
        SerializedProperty map = so.FindProperty("m_RendererFeatureMap");
        features.arraySize++;
        features.GetArrayElementAtIndex(features.arraySize - 1).objectReferenceValue = feature;
        map.arraySize++;
        map.GetArrayElementAtIndex(map.arraySize - 1).longValue = localId;
        so.ApplyModifiedPropertiesWithoutUndo();
    }

    private static void ResetGltfPipelineCache()
    {
        FieldInfo pipeline = typeof(RenderPipelineUtils).GetField(
            "s_RenderPipeline", BindingFlags.Static | BindingFlags.NonPublic);
        if (pipeline != null)
            pipeline.SetValue(null, Enum.ToObject(pipeline.FieldType, 0));
        FieldInfo generator = typeof(GLTFast.Materials.MaterialGenerator).GetField(
            "s_DefaultMaterialGenerator", BindingFlags.Static | BindingFlags.NonPublic);
        if (generator != null) generator.SetValue(null, null);
        FieldInfo generated = typeof(GLTFast.Materials.MaterialGenerator).GetField(
            "s_DefaultMaterialGenerated", BindingFlags.Static | BindingFlags.NonPublic);
        if (generated != null) generated.SetValue(null, false);
    }

    private static void ConvertOwnedMaterials()
    {
        Shader lit = Shader.Find("Universal Render Pipeline/Lit");
        Shader metallic = LoadGraph("glTF-pbrMetallicRoughness");
        Shader unlit = LoadGraph("glTF-unlit");
        Shader specular = LoadGraph("glTF-pbrSpecularGlossiness");
        if (lit == null || metallic == null)
            throw new InvalidOperationException("URP Lit or glTFast shader graph is not imported yet.");

        foreach (string guid in AssetDatabase.FindAssets("t:Material", new[] { "Assets" }))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            if (!path.EndsWith(".mat", StringComparison.OrdinalIgnoreCase)) continue;
            Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null || material.shader == null) continue;
            string name = material.shader.name;
            if (name == "Standard" || name == "Standard (Specular setup)")
            {
                Color color = material.HasProperty("_Color") ? material.GetColor("_Color") : Color.white;
                float metallicValue = material.HasProperty("_Metallic") ? material.GetFloat("_Metallic") : 0f;
                float gloss = material.HasProperty("_Glossiness") ? material.GetFloat("_Glossiness") : 0.5f;
                material.shader = lit;
                material.SetColor("_BaseColor", color);
                material.SetFloat("_Metallic", metallicValue);
                material.SetFloat("_Smoothness", gloss);
                EditorUtility.SetDirty(material);
            }
            else if (name == "glTF/PbrMetallicRoughness")
                AssignGltfGraph(material, metallic);
            else if (name == "glTF/Unlit")
                AssignGltfGraph(material, unlit);
            else if (name == "glTF/PbrSpecularGlossiness")
                AssignGltfGraph(material, specular);
        }
    }

    private static Shader LoadGraph(string fileName)
    {
        return AssetDatabase.LoadAssetAtPath<Shader>(
            "Packages/com.unity.cloud.gltfast/Runtime/Shader/" + fileName + ".shadergraph");
    }

    private static void AssignGltfGraph(Material material, Shader shader)
    {
        if (shader == null) return;
        Texture occlusion = material.HasProperty("occlusionTexture") ? material.GetTexture("occlusionTexture") : null;
        Texture emission = material.HasProperty("emissiveTexture") ? material.GetTexture("emissiveTexture") : null;
        Color emissive = material.HasProperty("emissiveFactor") ? material.GetColor("emissiveFactor") : Color.black;
        material.shader = shader;
        if (occlusion != null) material.EnableKeyword("_OCCLUSION");
        if (emission != null || emissive.maxColorComponent > 0.001f)
            material.EnableKeyword("_EMISSIVE");
        EditorUtility.SetDirty(material);
    }

    private static int ReimportLegacyGltf()
    {
        var pending = new List<string>();
        foreach (string file in Directory.GetFiles(Application.dataPath, "*.gltf", SearchOption.AllDirectories))
        {
            string assetPath = "Assets" + file.Substring(Application.dataPath.Length).Replace('\\', '/');
            if (assetPath.IndexOf("/collision/", StringComparison.OrdinalIgnoreCase) >= 0)
                continue;
            if (NeedsUrpShaders(assetPath)) pending.Add(assetPath);
        }

        int imported = 0;
        if (pending.Contains(ProbePart))
        {
            AssetDatabase.ImportAsset(ProbePart, ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
            pending.Remove(ProbePart);
            imported++;
        }
        RequireStableFileIds(ProbePart);

        const int batchSize = 8;
        for (int start = 0; start < pending.Count; start += batchSize)
        {
            int count = Math.Min(batchSize, pending.Count - start);
            AssetDatabase.StartAssetEditing();
            try
            {
                for (int i = 0; i < count; i++)
                    AssetDatabase.ImportAsset(pending[start + i], ImportAssetOptions.ForceUpdate);
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
            }
            imported += count;
            Debug.Log("CS2 Viewer: reimported glTF " + imported + " / " + (imported + pending.Count - start - count));
        }
        return imported;
    }

    private static bool NeedsUrpShaders(string assetPath)
    {
        foreach (UnityEngine.Object asset in AssetDatabase.LoadAllAssetsAtPath(assetPath))
        {
            Material material = asset as Material;
            if (material == null || material.shader == null) continue;
            string name = material.shader.name;
            if (name == "Hidden/InternalErrorShader" || name.StartsWith("glTF/", StringComparison.Ordinal) ||
                name == "Standard" || name == "Standard (Specular setup)")
                return true;
        }
        return false;
    }

    private static void RequireStableFileIds(string assetPath)
    {
        string snapshotPath = Path.Combine(Directory.GetParent(Application.dataPath).FullName, "Logs", "urp-id-snapshot.txt");
        if (!File.Exists(snapshotPath))
            throw new FileNotFoundException("Missing pre-URP file id snapshot.", snapshotPath);

        var expected = new Dictionary<long, string>();
        foreach (string line in File.ReadAllLines(snapshotPath))
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            string[] parts = line.Split('\t');
            if (parts.Length < 3) continue;
            long id;
            if (!long.TryParse(parts[2], out id)) continue;
            expected[id] = parts[0];
        }

        var found = new HashSet<long>();
        foreach (UnityEngine.Object asset in AssetDatabase.LoadAllAssetsAtPath(assetPath))
        {
            if (asset == null) continue;
            string guid;
            long localId;
            if (AssetDatabase.TryGetGUIDAndLocalFileIdentifier(asset, out guid, out localId))
                found.Add(localId);
        }

        int missing = 0;
        var sample = new StringBuilder();
        foreach (KeyValuePair<long, string> pair in expected)
        {
            if (found.Contains(pair.Key)) continue;
            missing++;
            if (sample.Length < 800)
                sample.AppendLine(pair.Value + " " + pair.Key);
        }
        Debug.Log("CS2 Viewer: Dust2 part 001 kept " + (expected.Count - missing) + " / " + expected.Count + " file ids.");
        if (missing > 0)
            throw new InvalidOperationException("glTF reimport dropped file ids the scenes point at.\n" + sample);
    }

    private static string WriteReport(GLTFast.RenderPipeline detected, int reimported)
    {
        UnityEditor.PackageManager.PackageInfo info = UnityEditor.PackageManager.PackageInfo.FindForAssembly(
            typeof(UniversalRenderPipelineAsset).Assembly);
        UniversalRenderPipelineAsset pipeline = GraphicsSettings.renderPipelineAsset as UniversalRenderPipelineAsset;
        UniversalRendererData renderer = pipeline != null ? RendererData(pipeline) : null;
        var features = new StringBuilder();
        if (renderer != null)
        {
            foreach (ScriptableRendererFeature feature in renderer.rendererFeatures)
                features.Append(feature == null ? "null" : feature.GetType().Name).Append(", ");
        }
        string text = "URP " + (info != null ? info.version : "missing") +
            " pipeline=" + (pipeline != null ? pipeline.name : "none") +
            " glTFast=" + detected +
            " colorSpace=" + PlayerSettings.colorSpace +
            " depth=" + (pipeline != null && pipeline.supportsCameraDepthTexture) +
            " opaque=" + (pipeline != null && pipeline.supportsCameraOpaqueTexture) +
            " msaa=" + (pipeline != null ? pipeline.msaaSampleCount : 0) +
            " features=" + features +
            " reimported=" + reimported;
        string path = Path.Combine(Directory.GetParent(Application.dataPath).FullName, "Logs", "urp-migration-report.txt");
        File.WriteAllText(path, text + Environment.NewLine);
        return text;
    }
}
