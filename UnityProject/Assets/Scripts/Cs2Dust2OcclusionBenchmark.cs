using System;
using System.Collections;
using System.IO;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

/// <summary>
/// Opt-in standalone benchmark. Launch the viewer with
/// -dust2OcclusionBenchmark to compare the same fixed Dust2 views with the
/// camera's baked occlusion enabled and disabled.
/// </summary>
public sealed class Cs2Dust2OcclusionBenchmark : MonoBehaviour
{
    private const string Argument = "-dust2OcclusionBenchmark";
    private const int WarmupFrames = 40;
    private const int SampleFrames = 80;

    private struct Viewpoint
    {
        public string Name;
        public Vector3 Position;
        public float Yaw;

        public Viewpoint(string name, Vector3 position, float yaw)
        {
            Name = name;
            Position = position;
            Yaw = yaw;
        }
    }

    private struct Sample
    {
        public double Batches;
        public double Triangles;
        public double SetPasses;
        public double MainThreadMs;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void StartIfRequested()
    {
        if (SceneManager.GetActiveScene().name != "de_dust2" ||
            Array.IndexOf(Environment.GetCommandLineArgs(), Argument) < 0)
            return;

        GameObject runner = new GameObject("Dust2 Occlusion Benchmark");
        runner.AddComponent<Cs2Dust2OcclusionBenchmark>();
    }

    private IEnumerator Start()
    {
        Application.runInBackground = true;
        QualitySettings.vSyncCount = 0;
        Application.targetFrameRate = -1;
        yield return new WaitForSecondsRealtime(3f);

        FirstPersonViewer viewer = FindObjectOfType<FirstPersonViewer>();
        Camera camera = viewer != null ? viewer.GetComponentInChildren<Camera>(true) : null;
        if (camera == null)
        {
            Debug.LogError("Dust2 occlusion benchmark: player camera was not found.");
            Application.Quit(1);
            yield break;
        }
        viewer.enabled = false;
        CharacterController controller = viewer.GetComponent<CharacterController>();
        if (controller != null) controller.enabled = false;
        Cs2LocalMatch match = viewer.GetComponent<Cs2LocalMatch>();
        if (match != null)
        {
            match.StopAllCoroutines();
            match.enabled = false;
        }
        foreach (Cs2Bot bot in FindObjectsOfType<Cs2Bot>())
        {
            bot.StopAllCoroutines();
            bot.enabled = false;
        }

        Viewpoint[] views =
        {
            new Viewpoint("T spawn toward Mid", viewer.transform.position, 107f),
            new Viewpoint("T spawn reverse", viewer.transform.position, 287f),
            new Viewpoint("Mid toward Short", SourceToUnity(-474f, 467f, -1.3f), 66f),
            new Viewpoint("Mid reverse", SourceToUnity(-474f, 467f, -1.3f), 246f),
            new Viewpoint("CT spawn toward Mid", SourceToUnity(382.134918f, 2102.437012f, -109f), 270f),
            new Viewpoint("CT spawn reverse", SourceToUnity(382.134918f, 2102.437012f, -109f), 90f)
        };

        using (ProfilerRecorder batches = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Batches Count", 1))
        using (ProfilerRecorder triangles = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Triangles Count", 1))
        using (ProfilerRecorder setPasses = ProfilerRecorder.StartNew(ProfilerCategory.Render, "SetPass Calls Count", 1))
        using (ProfilerRecorder mainThread = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "Main Thread", 1))
        {
            Debug.Log("Dust2 occlusion benchmark: counters valid batches=" + batches.Valid +
                      " triangles=" + triangles.Valid + " setPasses=" + setPasses.Valid +
                      " mainThread=" + mainThread.Valid + ".");
            if (!batches.Valid || !triangles.Valid || !setPasses.Valid)
            {
                Debug.LogError("Dust2 occlusion benchmark: rendering counters are unavailable.");
                Application.Quit(2);
                yield break;
            }
            int viewIndex = 0;
            foreach (Viewpoint view in views)
            {
                int currentIndex = viewIndex++;
                bool capture = currentIndex == 2 || currentIndex == 5;
                viewer.transform.SetPositionAndRotation(view.Position,
                    Quaternion.Euler(0f, view.Yaw, 0f));
                camera.transform.localRotation = Quaternion.identity;

                Sample without = default;
                Sample with = default;
                if ((currentIndex & 1) == 0)
                {
                    yield return Measure(camera, false, batches, triangles, setPasses,
                        mainThread, value => without = value);
                    if (capture) Capture(camera, currentIndex + "-occlusion-off");
                    yield return Measure(camera, true, batches, triangles, setPasses,
                        mainThread, value => with = value);
                    if (capture) Capture(camera, currentIndex + "-occlusion-on");
                }
                else
                {
                    yield return Measure(camera, true, batches, triangles, setPasses,
                        mainThread, value => with = value);
                    if (capture) Capture(camera, currentIndex + "-occlusion-on");
                    yield return Measure(camera, false, batches, triangles, setPasses,
                        mainThread, value => without = value);
                    if (capture) Capture(camera, currentIndex + "-occlusion-off");
                }

                if (Vector3.Distance(viewer.transform.position, view.Position) > 0.01f)
                    Debug.LogError("Dust2 benchmark: viewpoint moved during sampling: " + view.Name);

                Debug.Log("Dust2 occlusion benchmark: " + view.Name +
                          " | OFF batches=" + without.Batches.ToString("F1") +
                          " triangles=" + without.Triangles.ToString("F0") +
                          " setPass=" + without.SetPasses.ToString("F1") +
                          " mainMs=" + without.MainThreadMs.ToString("F2") +
                          " | ON batches=" + with.Batches.ToString("F1") +
                          " triangles=" + with.Triangles.ToString("F0") +
                          " setPass=" + with.SetPasses.ToString("F1") +
                          " mainMs=" + with.MainThreadMs.ToString("F2"));
            }

            UniversalRenderPipelineAsset pipeline =
                GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            if (pipeline != null)
            {
                float originalDistance = pipeline.shadowDistance;
                int originalCascades = pipeline.shadowCascadeCount;
                camera.useOcclusionCulling = false;
                Debug.Log("Dust2 shadow benchmark: original distance=" +
                          originalDistance + " cascades=" + originalCascades + ".");
                foreach (int index in new[] { 1, 3, 5 })
                {
                    Viewpoint view = views[index];
                    viewer.transform.SetPositionAndRotation(view.Position,
                        Quaternion.Euler(0f, view.Yaw, 0f));
                    camera.transform.localRotation = Quaternion.identity;
                    foreach (float distance in new[] { 150f, 100f, 80f })
                    {
                        viewer.transform.SetPositionAndRotation(view.Position,
                            Quaternion.Euler(0f, view.Yaw, 0f));
                        pipeline.shadowDistance = distance;
                        pipeline.shadowCascadeCount = distance == 150f ? 4 : 2;
                        Sample result = default;
                        yield return Measure(camera, false, batches, triangles,
                            setPasses, mainThread, value => result = value);
                        if (index == 3 && distance != 80f)
                            Capture(camera, "shadow-" + distance.ToString("F0"));
                        if (Vector3.Distance(viewer.transform.position, view.Position) > 0.01f)
                            Debug.LogError("Dust2 benchmark: viewpoint moved during shadow sampling: " + view.Name);
                        Debug.Log("Dust2 shadow benchmark: " + view.Name +
                                  " distance=" + distance + " cascades=" +
                                  pipeline.shadowCascadeCount +
                                  " batches=" + result.Batches.ToString("F1") +
                                  " triangles=" + result.Triangles.ToString("F0") +
                                  " setPass=" + result.SetPasses.ToString("F1") +
                                  " mainMs=" + result.MainThreadMs.ToString("F2"));
                    }
                }
                pipeline.shadowDistance = originalDistance;
                pipeline.shadowCascadeCount = originalCascades;
            }
        }

        Debug.Log("Dust2 occlusion benchmark: completed.");
        Application.Quit(0);
    }

    private static IEnumerator Measure(Camera camera, bool occlusion,
        ProfilerRecorder batches, ProfilerRecorder triangles,
        ProfilerRecorder setPasses, ProfilerRecorder mainThread,
        Action<Sample> result)
    {
        camera.useOcclusionCulling = occlusion;
        for (int i = 0; i < WarmupFrames; i++)
            yield return null;

        Sample sum = default;
        for (int i = 0; i < SampleFrames; i++)
        {
            yield return null;
            sum.Batches += batches.LastValue;
            sum.Triangles += triangles.LastValue;
            sum.SetPasses += setPasses.LastValue;
            if (mainThread.Valid)
                sum.MainThreadMs += mainThread.LastValue * 1e-6;
        }
        sum.Batches /= SampleFrames;
        sum.Triangles /= SampleFrames;
        sum.SetPasses /= SampleFrames;
        sum.MainThreadMs = mainThread.Valid ? sum.MainThreadMs / SampleFrames : double.NaN;
        result(sum);
    }

    private static Vector3 SourceToUnity(float x, float y, float z)
    {
        return new Vector3(-y, z, x) * FirstPersonViewer.MetersPerSourceUnit +
               Vector3.up * 0.08f;
    }

    private static void Capture(Camera camera, string name)
    {
        const int width = 960;
        const int height = 540;
        RenderTexture target = RenderTexture.GetTemporary(width, height, 24,
            RenderTextureFormat.ARGB32);
        RenderTexture previousActive = RenderTexture.active;
        RenderTexture previousTarget = camera.targetTexture;
        try
        {
            camera.targetTexture = target;
            camera.Render();
            RenderTexture.active = target;
            Texture2D image = new Texture2D(width, height, TextureFormat.RGB24, false);
            image.ReadPixels(new Rect(0, 0, width, height), 0, 0);
            image.Apply();
            string directory = Path.GetFullPath(Path.Combine(Application.dataPath,
                "..", "Dust2PerformanceCaptures"));
            Directory.CreateDirectory(directory);
            string path = Path.Combine(directory, name + ".png");
            File.WriteAllBytes(path, image.EncodeToPNG());
            Destroy(image);
            Debug.Log("Dust2 benchmark capture: " + path);
        }
        finally
        {
            camera.targetTexture = previousTarget;
            RenderTexture.active = previousActive;
            RenderTexture.ReleaseTemporary(target);
        }
    }
}
