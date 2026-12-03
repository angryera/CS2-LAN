#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

/// <summary>
/// Play-mode check for magenta materials on Dust II and the starting viewmodel.
/// </summary>
public sealed class Cs2UrpPlayProbeRunner : MonoBehaviour
{
    private const string ArmKey = "Cs2.UrpPlayProbe.Armed";

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Install()
    {
        if (!SessionState.GetBool(ArmKey, false)) return;
        if (FindObjectOfType<Cs2UrpPlayProbeRunner>() != null) return;
        new GameObject("URP play probe").AddComponent<Cs2UrpPlayProbeRunner>();
    }

    private void Start()
    {
        StartCoroutine(Run());
    }

    private IEnumerator Run()
    {
        float deadline = Time.realtimeSinceStartup + 90f;
        while (Time.realtimeSinceStartup < deadline && !HasViewmodel())
            yield return null;
        yield return new WaitForEndOfFrame();

        var report = new StringBuilder();
        int badMaterials = AuditMaterials(report);
        int overlayRenderers = 0;
        int overlayDifference = 0;
        int overlayMagenta = 0;
        bool overlayDrew = ProbeOverlay(report, out overlayRenderers, out overlayDifference, out overlayMagenta);
        int mapMagenta = -1;
        int viewmodelColored = -1;
        int viewmodelMagenta = -1;
        Camera world = Camera.main;
        if (world != null)
            mapMagenta = RenderAndCount(world, "urp-dust2-view.png", report, false);
        Camera viewmodel = ViewmodelCamera();
        if (viewmodel != null)
        {
            UniversalAdditionalCameraData data = viewmodel.GetUniversalAdditionalCameraData();
            CameraRenderType previous = data.renderType;
            data.renderType = CameraRenderType.Base;
            RenderTexture previousTarget = viewmodel.targetTexture;
            CameraClearFlags previousClear = viewmodel.clearFlags;
            Color previousBackground = viewmodel.backgroundColor;
            viewmodel.clearFlags = CameraClearFlags.SolidColor;
            viewmodel.backgroundColor = new Color(0.2f, 0.2f, 0.2f, 1f);
            viewmodelMagenta = RenderAndCount(viewmodel, "urp-viewmodel.png", report, true,
                out viewmodelColored);
            data.renderType = previous;
            viewmodel.targetTexture = previousTarget;
            viewmodel.clearFlags = previousClear;
            viewmodel.backgroundColor = previousBackground;
        }

        int projectors = FindObjectsOfType<DecalProjector>(true).Length;
        report.Append("overlayRenderers=").Append(overlayRenderers);
        report.Append(" overlayDifference=").Append(overlayDifference);
        report.Append(" overlayMagenta=").Append(overlayMagenta);
        report.Append(" overlayDrew=").Append(overlayDrew);
        report.Append(" mapMagenta=").Append(mapMagenta);
        report.Append(" viewmodelColored=").Append(viewmodelColored);
        report.Append(" viewmodelMagenta=").Append(viewmodelMagenta);
        report.Append(" decalProjectors=").Append(projectors);
        report.Append(" badMaterials=").Append(badMaterials);
        string text = report.ToString();
        string path = Path.Combine(Directory.GetParent(Application.dataPath).FullName, "Logs", "urp-play-report.txt");
        File.WriteAllText(path, text);
        Debug.Log("CS2 Viewer: URP play probe\n" + text);

        bool pass = badMaterials == 0 && mapMagenta >= 0 && mapMagenta < 64 &&
            viewmodelColored > 30 && viewmodelMagenta == 0 && overlayDrew;
        Finish(pass ? 0 : 2);
        yield break;
    }

    private static bool HasViewmodel()
    {
        return GameObject.Find("First Person Viewmodel Camera") != null &&
            GameObject.Find("Animated Hands and Weapon") != null;
    }

    private static Camera ViewmodelCamera()
    {
        GameObject cameraObject = GameObject.Find("First Person Viewmodel Camera");
        return cameraObject != null ? cameraObject.GetComponent<Camera>() : null;
    }

    private static int AuditMaterials(StringBuilder report)
    {
        var bad = new List<string>();
        Renderer[] renderers = FindObjectsOfType<Renderer>(true);
        for (int i = 0; i < renderers.Length; i++)
        {
            Renderer renderer = renderers[i];
            if (renderer == null || !renderer.enabled) continue;
            if (renderer.gameObject.name.StartsWith("Map Collision", System.StringComparison.Ordinal))
                continue;
            Material[] materials = renderer.sharedMaterials;
            for (int m = 0; m < materials.Length; m++)
            {
                Material material = materials[m];
                string shaderName = material == null || material.shader == null
                    ? "missing"
                    : material.shader.name;
                if (AllowedShader(shaderName)) continue;
                string entry = shaderName + " on " + renderer.name;
                if (!bad.Contains(entry) && bad.Count < 40) bad.Add(entry);
            }
        }
        report.Append("badMaterials:\n");
        for (int i = 0; i < bad.Count; i++)
            report.Append("  ").Append(bad[i]).Append('\n');
        return bad.Count;
    }

    private static bool AllowedShader(string shaderName)
    {
        if (string.IsNullOrEmpty(shaderName)) return false;
        if (shaderName == "Hidden/InternalErrorShader") return false;
        return shaderName.StartsWith("Shader Graphs/", System.StringComparison.Ordinal) ||
            shaderName.StartsWith("Universal Render Pipeline/", System.StringComparison.Ordinal) ||
            shaderName.StartsWith("CS2/", System.StringComparison.Ordinal) ||
            shaderName.StartsWith("Hidden/CS2/", System.StringComparison.Ordinal) ||
            shaderName.StartsWith("Skybox/", System.StringComparison.Ordinal) ||
            shaderName.StartsWith("UI/", System.StringComparison.Ordinal) ||
            shaderName.StartsWith("TextMeshPro/", System.StringComparison.Ordinal);
    }

    private static bool ProbeOverlay(StringBuilder report, out int renderers, out int bestDifference, out int magenta)
    {
        renderers = 0;
        bestDifference = 0;
        magenta = 0;
        var overlays = new List<Renderer>();
        foreach (Renderer renderer in FindObjectsOfType<Renderer>(true))
        {
            if (renderer == null || !renderer.enabled) continue;
            Material[] materials = renderer.sharedMaterials;
            for (int i = 0; i < materials.Length; i++)
            {
                if (materials[i] != null && materials[i].shader != null &&
                    materials[i].shader.name == "CS2/StaticOverlayMultiply")
                {
                    overlays.Add(renderer);
                    break;
                }
            }
        }
        renderers = overlays.Count;
        overlays.Sort((a, b) => b.bounds.size.sqrMagnitude.CompareTo(a.bounds.size.sqrMagnitude));
        int limit = Mathf.Min(2, overlays.Count);
        Vector3[] directions = { Vector3.forward, Vector3.back, Vector3.up };
        for (int i = 0; i < limit; i++)
        {
            Renderer overlay = overlays[i];
            Bounds bounds = overlay.bounds;
            if (bounds.size.sqrMagnitude < 0.0001f) continue;
            float distance = Mathf.Max(0.35f, bounds.extents.magnitude * 1.8f);
            for (int d = 0; d < directions.Length; d++)
            {
                GameObject host = new GameObject("URP overlay probe camera");
                Camera camera = host.AddComponent<Camera>();
                camera.enabled = false;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = new Color(0.15f, 0.16f, 0.17f, 1f);
                camera.nearClipPlane = 0.01f;
                camera.farClipPlane = distance * 8f + 20f;
                camera.fieldOfView = 35f;
                camera.transform.position = bounds.center + directions[d].normalized * distance;
                camera.transform.LookAt(bounds.center);
                bool wasEnabled = overlay.enabled;
                overlay.enabled = true;
                Color[] on = Capture(camera, 160, 120, "urp-overlay-on.png");
                overlay.enabled = false;
                Color[] off = Capture(camera, 160, 120, null);
                overlay.enabled = wasEnabled;
                Destroy(host);
                if (on == null || off == null || on.Length != off.Length) continue;
                int different = 0;
                int magentaPixels = 0;
                for (int p = 0; p < on.Length; p++)
                {
                    if (IsMagenta(on[p])) magentaPixels++;
                    if (ColorDelta(on[p], off[p]) > 0.0016f) different++;
                }
                if (different > bestDifference) bestDifference = different;
                if (magentaPixels > magenta) magenta = magentaPixels;
                report.Append("overlay ").Append(overlay.name).Append(" dir ").Append(d)
                    .Append(" different=").Append(different)
                    .Append(" magenta=").Append(magentaPixels).Append('\n');
                if (different > 12 && magentaPixels < on.Length / 10)
                    return true;
            }
        }
        return false;
    }

    private static int RenderAndCount(Camera camera, string fileName, StringBuilder report, bool viewmodel)
    {
        int colored;
        return RenderAndCount(camera, fileName, report, viewmodel, out colored);
    }

    private static int RenderAndCount(Camera camera, string fileName, StringBuilder report, bool viewmodel,
        out int colored)
    {
        colored = 0;
        Color[] pixels = Capture(camera, viewmodel ? 512 : 640, viewmodel ? 512 : 360, fileName);
        if (pixels == null)
        {
            report.Append(fileName).Append(" capture failed\n");
            return -1;
        }
        int magenta = 0;
        Color background = viewmodel ? new Color(0.2f, 0.2f, 0.2f, 1f) : new Color(-1f, -1f, -1f, 1f);
        for (int i = 0; i < pixels.Length; i++)
        {
            if (IsMagenta(pixels[i])) magenta++;
            if (viewmodel && ColorDelta(pixels[i], background) > 0.01f && !IsMagenta(pixels[i]))
                colored++;
        }
        report.Append(fileName).Append(" magenta=").Append(magenta)
            .Append(" colored=").Append(colored).Append('\n');
        return magenta;
    }

    private static Color[] Capture(Camera camera, int width, int height, string fileName)
    {
        RenderTexture target = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);
        target.Create();
        RenderTexture previousTarget = camera.targetTexture;
        RenderTexture previousActive = RenderTexture.active;
        Texture2D image = null;
        try
        {
            camera.targetTexture = target;
            camera.Render();
            image = new Texture2D(width, height, TextureFormat.RGB24, false);
            RenderTexture.active = target;
            image.ReadPixels(new Rect(0, 0, width, height), 0, 0);
            image.Apply();
            if (!string.IsNullOrEmpty(fileName))
            {
                string path = Path.Combine(Directory.GetParent(Application.dataPath).FullName, "Logs", fileName);
                File.WriteAllBytes(path, image.EncodeToPNG());
            }
            return image.GetPixels();
        }
        catch (System.Exception exception)
        {
            Debug.LogError("CS2 Viewer: capture failed for " + camera.name + ": " + exception.Message);
            return null;
        }
        finally
        {
            camera.targetTexture = previousTarget;
            RenderTexture.active = previousActive;
            target.Release();
            Destroy(target);
            if (image != null) Destroy(image);
        }
    }

    private static float ColorDelta(Color a, Color b)
    {
        float dr = a.r - b.r;
        float dg = a.g - b.g;
        float db = a.b - b.b;
        return dr * dr + dg * dg + db * db;
    }

    private static bool IsMagenta(Color color)
    {
        return color.r > 0.85f && color.b > 0.85f && color.g < 0.25f;
    }

    public static int AuditInEditor()
    {
        var report = new StringBuilder();
        int badMaterials = AuditMaterials(report);
        badMaterials += AuditPrefab("Assets/Resources/Viewmodels/ak47/animated/animated.gltf", report);
        int overlayRenderers;
        int overlayDifference;
        int overlayMagenta;
        bool overlayDrew = ProbeOverlay(report, out overlayRenderers, out overlayDifference, out overlayMagenta);
        int mapMagenta = -1;
        Camera world = Camera.main;
        if (world != null)
            mapMagenta = RenderAndCount(world, "urp-dust2-view.png", report, false);
        int viewmodelColored;
        int viewmodelMagenta = RenderViewmodel(report, out viewmodelColored);
        int projectors = FindObjectsOfType<DecalProjector>(true).Length;
        report.Append("overlayRenderers=").Append(overlayRenderers);
        report.Append(" overlayDifference=").Append(overlayDifference);
        report.Append(" overlayDrew=").Append(overlayDrew);
        report.Append(" mapMagenta=").Append(mapMagenta);
        report.Append(" viewmodelColored=").Append(viewmodelColored);
        report.Append(" viewmodelMagenta=").Append(viewmodelMagenta);
        report.Append(" decalProjectors=").Append(projectors);
        report.Append(" badMaterials=").Append(badMaterials);
        string text = report.ToString();
        string path = Path.Combine(Directory.GetParent(Application.dataPath).FullName, "Logs", "urp-play-report.txt");
        File.WriteAllText(path, text);
        Debug.Log("CS2 Viewer: URP edit audit\n" + text);
        bool pass = badMaterials == 0 && mapMagenta >= 0 && mapMagenta < 64 &&
            viewmodelColored > 30 && viewmodelMagenta == 0 && overlayDrew;
        return pass ? 0 : 2;
    }

    private static int AuditPrefab(string assetPath, StringBuilder report)
    {
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(assetPath);
        if (prefab == null)
        {
            report.Append("missing prefab ").Append(assetPath).Append('\n');
            return 1;
        }
        int bad = 0;
        foreach (Renderer renderer in prefab.GetComponentsInChildren<Renderer>(true))
        {
            Material[] materials = renderer.sharedMaterials;
            for (int i = 0; i < materials.Length; i++)
            {
                string shaderName = materials[i] == null || materials[i].shader == null
                    ? "missing" : materials[i].shader.name;
                if (AllowedShader(shaderName)) continue;
                bad++;
                if (bad <= 20)
                    report.Append("prefab ").Append(shaderName).Append(" on ").Append(renderer.name).Append('\n');
            }
        }
        report.Append("prefabBad=").Append(bad).Append('\n');
        return bad;
    }

    private static int RenderViewmodel(StringBuilder report, out int colored)
    {
        colored = 0;
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(
            "Assets/Resources/Viewmodels/ak47/animated/animated.gltf");
        if (prefab == null) return -1;
        GameObject instance = PrefabUtility.InstantiatePrefab(prefab) as GameObject;
        if (instance == null) return -1;
        Renderer[] renderers = instance.GetComponentsInChildren<Renderer>(true);
        if (renderers.Length == 0)
        {
            DestroyImmediate(instance);
            return -1;
        }
        Bounds bounds = renderers[0].bounds;
        for (int i = 1; i < renderers.Length; i++)
            bounds.Encapsulate(renderers[i].bounds);
        GameObject host = new GameObject("URP viewmodel audit camera");
        Camera camera = host.AddComponent<Camera>();
        camera.enabled = false;
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = new Color(0.2f, 0.2f, 0.2f, 1f);
        camera.nearClipPlane = 0.01f;
        camera.farClipPlane = 20f;
        camera.fieldOfView = 40f;
        float distance = Mathf.Max(0.4f, bounds.extents.magnitude * 2.2f);
        camera.transform.position = bounds.center + Vector3.back * distance + Vector3.up * bounds.extents.y * 0.15f;
        camera.transform.LookAt(bounds.center);
        int magenta = RenderAndCount(camera, "urp-viewmodel.png", report, true, out colored);
        DestroyImmediate(host);
        DestroyImmediate(instance);
        return magenta;
    }

    private static void Finish(int exitCode)
    {
        SessionState.SetBool(ArmKey, false);
        EditorSettings.asyncShaderCompilation = SessionState.GetBool("Cs2.Urp.AsyncShaders", true);
        if (Application.isBatchMode) EditorApplication.Exit(exitCode);
    }
}
#endif
