using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

/// <summary>Renders saved map scenes for local visual checks without taking desktop focus.</summary>
public static class MapPreviewCapture
{
    [MenuItem("Tools/CS2 Viewer/Capture Map Previews")]
    public static void CaptureAllMapPreviews()
    {
        foreach (string mapName in new[] { "fy_2000", "de_dust2", "de_inferno", "de_nuke" })
        {
            Capture(mapName);
        }
    }

    [MenuItem("Tools/CS2 Viewer/Capture $2000$ Baseline Preview")]
    public static void CaptureFy2000BaselinePreview()
    {
        Capture("fy_2000");
    }

    [MenuItem("Tools/CS2 Viewer/Capture Training Range Preview")]
    public static void CaptureTrainingRangePreview()
    {
        RenderPipelineAsset previous = QualitySettings.renderPipeline;
        RenderPipelineAsset profile = AssetDatabase.LoadAssetAtPath<RenderPipelineAsset>(
            "Assets/Resources/MapRenderProfiles/training_range.asset");
        try
        {
            if (profile != null) QualitySettings.renderPipeline = profile;
            Capture(Cs2SceneFlow.TrainingScene);
        }
        finally { QualitySettings.renderPipeline = previous; }
    }

    public static void RebuildAndCaptureTrainingRangePreview()
    {
        Cs2TrainingRangeBuilder.Build();
        CaptureTrainingRangePreview();
        CaptureTrainingRangeFeetPreview();
    }

    [MenuItem("Tools/CS2 Viewer/Capture Training Range Feet Preview")]
    public static void CaptureTrainingRangeFeetPreview()
    {
        RenderPipelineAsset previousPipeline = QualitySettings.renderPipeline;
        RenderPipelineAsset profile = AssetDatabase.LoadAssetAtPath<RenderPipelineAsset>(
            "Assets/Resources/MapRenderProfiles/training_range.asset");
        try
        {
            if (profile != null) QualitySettings.renderPipeline = profile;
            EditorSceneManager.OpenScene("Assets/Scenes/training_range.unity",
                OpenSceneMode.Single);
            Camera camera = Camera.main;
            if (camera == null)
                throw new InvalidOperationException("Training range has no MainCamera.");
            Vector3 previousPosition = camera.transform.position;
            Quaternion previousRotation = camera.transform.rotation;
            float previousFieldOfView = camera.fieldOfView;
            try
            {
                camera.transform.position = new Vector3(2.2f, 0.9f, 4.7f);
                camera.transform.rotation = Quaternion.LookRotation(
                    new Vector3(0f, 0.9f, 8f) - camera.transform.position);
                camera.fieldOfView = 48f;
                string workspace = Directory.GetParent(Application.dataPath).Parent.FullName;
                CaptureFrame(camera, Path.Combine(workspace, ".local",
                    "training-feet-preview.png"));
            }
            finally
            {
                camera.transform.SetPositionAndRotation(previousPosition,
                    previousRotation);
                camera.fieldOfView = previousFieldOfView;
            }
        }
        finally { QualitySettings.renderPipeline = previousPipeline; }
    }

    [MenuItem("Tools/CS2 Viewer/Capture Dust2 Lighting Preview")]
    public static void CaptureDust2LightingPreview()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/de_dust2.unity", OpenSceneMode.Single);
        Camera camera = Camera.main;
        if (camera == null || LightmapSettings.lightmaps.Length != 1 ||
            LightmapSettings.lightmaps[0].lightmapColor == null)
        {
            throw new InvalidOperationException("Dust2 scene is missing its camera or saved irradiance lightmap.");
        }
        camera.useOcclusionCulling = false;
        string root = Directory.GetParent(Application.dataPath).Parent.FullName;
        CaptureFrame(camera, Path.Combine(root, ".local", "de_dust2-lightmap-exterior.png"));
        camera.transform.SetPositionAndRotation(
            new Vector3(-36.18f, -1.27f, -26.42f), Quaternion.LookRotation(Vector3.forward, Vector3.up));
        camera.ResetWorldToCameraMatrix();
        camera.ResetCullingMatrix();
        CaptureFrame(camera, Path.Combine(root, ".local", "de_dust2-lightmap-tunnel.png"));
    }

    private static void Capture(string mapName)
    {
        EditorSceneManager.OpenScene("Assets/Scenes/" + mapName + ".unity", OpenSceneMode.Single);
        Camera camera = Camera.main;
        if (camera == null)
        {
            throw new InvalidOperationException(mapName + " has no MainCamera.");
        }

        string workspace = Directory.GetParent(Application.dataPath).Parent.FullName;
        CaptureFrame(camera, Path.Combine(workspace, ".local", mapName + "-preview.png"));
    }

    private static void CaptureFrame(Camera camera, string output)
    {
        const int width = 1280;
        const int height = 720;
        // Existing saved scenes predate the post-processing component. Apply
        // the same world-camera pass when capturing those scenes in the Editor.
        Cs2PostProcessing post = camera.GetComponent<Cs2PostProcessing>();
        bool temporaryPost = post == null;
        if (temporaryPost)
            post = camera.gameObject.AddComponent<Cs2PostProcessing>();

        int samples = Mathf.Max(1, QualitySettings.antiAliasing);
        RenderTexture target = RenderTexture.GetTemporary(width, height, 24,
            RenderTextureFormat.ARGB32, RenderTextureReadWrite.Default, samples);
        RenderTexture resolved = RenderTexture.GetTemporary(width, height, 0,
            RenderTextureFormat.ARGB32);
        RenderTexture previousActive = RenderTexture.active;
        RenderTexture previousTarget = camera.targetTexture;
        Texture2D pixels = new Texture2D(width, height, TextureFormat.RGB24, false);
        try
        {
            camera.targetTexture = target;
            camera.Render();
            Graphics.Blit(target, resolved);
            RenderTexture.active = resolved;
            pixels.ReadPixels(new Rect(0, 0, width, height), 0, 0);
            pixels.Apply();

            Directory.CreateDirectory(Path.GetDirectoryName(output));
            File.WriteAllBytes(output, pixels.EncodeToPNG());
            Debug.Log("CS2 Viewer: Captured preview at " + output);
        }
        finally
        {
            camera.targetTexture = previousTarget;
            RenderTexture.active = previousActive;
            RenderTexture.ReleaseTemporary(resolved);
            RenderTexture.ReleaseTemporary(target);
            UnityEngine.Object.DestroyImmediate(pixels);
            if (temporaryPost)
                UnityEngine.Object.DestroyImmediate(post);
        }
    }
}
