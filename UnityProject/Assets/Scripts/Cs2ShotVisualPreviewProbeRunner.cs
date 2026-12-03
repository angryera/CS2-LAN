#if UNITY_EDITOR
using System;
using System.Collections;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

/// <summary>Self-contained URP render preview of CS2 source shot textures.</summary>
public sealed class Cs2ShotVisualPreviewProbeRunner : MonoBehaviour
{
    private const string ArmKey = "Cs2.ShotVisualPreview.Armed";
    private const int SceneWidth = 1280;
    private const int SceneHeight = 720;
    private const int TileSize = 512;
    private readonly GameObject[] panels = new GameObject[8];
    private readonly Vector3[] hitPoints = new Vector3[8];
    private Camera previewCamera;
    private string outputDirectory;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Install()
    {
        if (!SessionState.GetBool(ArmKey, false)) return;
        new GameObject("Shot visual preview runner")
            .AddComponent<Cs2ShotVisualPreviewProbeRunner>();
    }

    private void Start()
    {
        StartCoroutine(CapturePreview());
    }

    private IEnumerator CapturePreview()
    {
        if (!TryStep(() =>
        {
            SetupScene();
            ValidateResources();
        })) yield break;

        // Let the first Play frame initialize URP, then place persistent marks.
        yield return null;
        for (int i = 0; i < panels.Length; i++)
            Cs2ShotEffects.PlayImpact(hitPoints[i], Vector3.back,
                Vector3.forward, panels[i].GetComponent<Collider>(), false);
        yield return new WaitForSecondsRealtime(0.4f);

        if (!TryStep(() =>
        {
            ValidateDecals();
            CaptureDecalAtlas();
            HideImpactPanels();
            FramePlayerCamera();
        })) yield break;

        // Put the muzzle where a first-person barrel actually appears. The
        // previous preview placed it several metres from the camera, making
        // a correctly sized flash look like a tiny orange speck.
        Vector3 muzzlePoint = new Vector3(0.25f, 1.32f, -2.05f);
        Vector3 targetPoint = new Vector3(0f, 1.58f, 7.5f);
        Vector3 direction = (targetPoint - muzzlePoint).normalized;
        GameObject muzzle = new GameObject("Preview weapon muzzle");
        muzzle.transform.position = muzzlePoint;
        muzzle.transform.rotation = Quaternion.LookRotation(direction);
        // Exercise the source parent choice four times. Each shot chooses
        // fire gas, a wispy flash, or an empty main group independently.
        // Space captures so particles from an earlier choice have expired.
        for (int i = 0; i < 4; i++)
        {
            if (i > 0) yield return new WaitForSecondsRealtime(0.72f);
            Cs2ShotEffects.PlayMuzzle(muzzle.transform, muzzlePoint, direction,
                "weapon_ak47", true);
            // Reused particle systems need a simulation frame before the
            // camera can render their new mesh in an offscreen batch probe.
            yield return null;
            int captureIndex = i;
            if (!TryStep(() =>
            {
                string name = "shot-muzzle-" + captureIndex + ".png";
                CaptureScene(name);
                if (captureIndex == 0)
                    File.Copy(Path.Combine(outputDirectory, name),
                        Path.Combine(outputDirectory, "shot-muzzle.png"), true);
                Debug.Log("CS2 Viewer: " + name + " main group: " +
                    DescribeMuzzleGroup() + ", " + DescribeMuzzleSparks(muzzlePoint));
            })) yield break;
            yield return new WaitForSecondsRealtime(0.09f);
            if (!TryStep(() =>
            {
                CaptureScene("shot-muzzle-" + captureIndex + "-late.png");
                Debug.Log("CS2 Viewer: muzzle spark +90 ms: " +
                    DescribeMuzzleSparks(muzzlePoint));
            })) yield break;
        }

        // Clear the last muzzle smoke so tracer captures show only the trail.
        yield return new WaitForSecondsRealtime(0.65f);

        Vector3 muzzleScreen = previewCamera.WorldToViewportPoint(muzzlePoint);
        Vector3 projectedMuzzle = previewCamera.ViewportToWorldPoint(
            new Vector3(muzzleScreen.x, muzzleScreen.y, 0.48f));
        yield return CaptureTravel("shot-tracer-player", projectedMuzzle,
            targetPoint, "weapon_ak47", false, true);
        if (!SessionState.GetBool(ArmKey, false)) yield break;

        FrameProfileCamera();
        yield return CaptureTravel("shot-tracer-profile",
            new Vector3(0f, 1.45f, -0.8f),
            new Vector3(0f, 1.45f, 6.5f), "weapon_m4a4", false);
        if (!SessionState.GetBool(ArmKey, false)) yield break;

        // Both rays converge on the camera. One is nearly axial; the other
        // starts to the side like an enemy firing from an adjacent angle.
        FramePlayerCamera();
        yield return CaptureTravel("shot-tracer-incoming-headon",
            new Vector3(0.22f, 1.58f, 6.5f),
            new Vector3(-0.06f, 1.55f, -2.7f), "weapon_ak47", true);
        if (!SessionState.GetBool(ArmKey, false)) yield break;
        yield return CaptureTravel("shot-tracer-incoming-oblique",
            new Vector3(1.8f, 1.58f, 6.5f),
            new Vector3(-0.06f, 1.55f, -2.7f), "weapon_ak47", true);
        if (!SessionState.GetBool(ArmKey, false)) yield break;

        Debug.Log("CS2 Viewer: sourced shot visual previews saved to " +
            outputDirectory);
        Finish(0);
    }

    private void SetupScene()
    {
        if (!(GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset))
            throw new InvalidOperationException("URP is not active for the preview.");
        previewCamera = Camera.main;
        if (previewCamera == null)
            throw new InvalidOperationException("SampleScene has no Main Camera.");
        previewCamera.enabled = false;
        previewCamera.clearFlags = CameraClearFlags.SolidColor;
        previewCamera.backgroundColor = new Color(0.26f, 0.28f, 0.3f);
        previewCamera.cullingMask = ~0;
        previewCamera.fieldOfView = 55f;
        previewCamera.nearClipPlane = 0.03f;
        previewCamera.farClipPlane = 30f;

        Light sun = FindObjectOfType<Light>();
        if (sun != null)
        {
            sun.intensity = 1.3f;
            sun.transform.rotation = Quaternion.Euler(45f, -30f, 0f);
        }
        Shader lit = Shader.Find("Universal Render Pipeline/Lit");
        if (lit == null)
            throw new InvalidOperationException("URP Lit shader is unavailable.");

        GameObject floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
        floor.name = "Preview floor";
        floor.transform.position = new Vector3(0f, -0.12f, 0f);
        floor.transform.localScale = new Vector3(20f, 0.2f, 20f);
        floor.GetComponent<Renderer>().sharedMaterial = Surface(lit,
            new Color(0.28f, 0.28f, 0.27f));

        GameObject backdrop = GameObject.CreatePrimitive(PrimitiveType.Cube);
        backdrop.name = "Preview dark backdrop";
        backdrop.transform.position = new Vector3(0f, 2.5f, 9.5f);
        backdrop.transform.localScale = new Vector3(20f, 7f, 0.2f);
        backdrop.GetComponent<Renderer>().sharedMaterial = Surface(lit,
            new Color(0.16f, 0.18f, 0.2f));

        Cs2BulletMaterial[] kinds =
        {
            Cs2BulletMaterial.Concrete, Cs2BulletMaterial.Metal,
            Cs2BulletMaterial.Wood, Cs2BulletMaterial.Dirt,
            Cs2BulletMaterial.Dirt, Cs2BulletMaterial.Glass, Cs2BulletMaterial.Concrete,
            Cs2BulletMaterial.Concrete
        };
        string[] names =
        {
            "Concrete", "Metal", "Wood", "Dirt", "Sand", "Glass", "Brick", "Plaster"
        };
        Color[] colors =
        {
            new Color(0.63f, 0.61f, 0.57f),
            new Color(0.18f, 0.24f, 0.28f),
            new Color(0.43f, 0.29f, 0.19f),
            new Color(0.38f, 0.32f, 0.22f),
            new Color(0.68f, 0.59f, 0.42f),
            new Color(0.40f, 0.57f, 0.6f),
            new Color(0.47f, 0.29f, 0.23f),
            new Color(0.79f, 0.76f, 0.69f)
        };
        for (int i = 0; i < panels.Length; i++)
        {
            float x = (i - (panels.Length - 1) * 0.5f) * 1.9f;
            GameObject panel = GameObject.CreatePrimitive(PrimitiveType.Cube);
            panel.name = "Preview " + names[i];
            panel.transform.position = new Vector3(x, 1.25f, 3f);
            panel.transform.localScale = new Vector3(1.7f, 2.4f, 0.2f);
            panel.GetComponent<Renderer>().sharedMaterial = Surface(lit, colors[i]);
            Cs2BulletMaterialOverride surface =
                panel.AddComponent<Cs2BulletMaterialOverride>();
            surface.Material = kinds[i];
            surface.SurfaceProperty = names[i].ToLowerInvariant();
            panels[i] = panel;
            hitPoints[i] = new Vector3(x, 1.25f, 2.9f);
        }
        Physics.SyncTransforms();
        outputDirectory = Path.GetFullPath(Path.Combine(Application.dataPath,
            "..", "..", "Temp", "shot-visual-preview"));
        Directory.CreateDirectory(outputDirectory);
    }

    private static Material Surface(Shader shader, Color color)
    {
        Material material = new Material(shader);
        material.SetColor("_BaseColor", color);
        material.color = color;
        return material;
    }

    private static void ValidateResources()
    {
        string[] textures =
        {
            "ShotEffects/Decals/concrete1", "ShotEffects/Decals/metal1",
            "ShotEffects/Decals/wood1", "ShotEffects/Decals/sand1",
            "ShotEffects/Decals/glass1",
            "ShotEffects/Muzzle/fire_gas", "ShotEffects/Muzzle/fire_gas_1",
            "ShotEffects/Tracers/spark", "ShotEffects/Tracers/sparks"
        };
        foreach (string path in textures)
            if (Resources.Load<Texture2D>(path) == null)
                throw new InvalidOperationException("Missing shot texture: " + path);
        if (Resources.Load<Shader>("Shaders/CS2ShotTextured") == null)
            throw new InvalidOperationException("Missing CS2/ShotTextured shader.");
    }

    private void ValidateDecals()
    {
        int sourced = 0;
        foreach (Renderer renderer in FindObjectsOfType<Renderer>())
            if (renderer.name == "Bullet impact mark" &&
                renderer.sharedMaterial != null &&
                renderer.sharedMaterial.shader != null &&
                renderer.sharedMaterial.shader.name == "CS2/ShotTextured" &&
                renderer.sharedMaterial.GetTexture("_MainTex") != null)
                sourced++;
        if (sourced < panels.Length)
            throw new InvalidOperationException("Expected " + panels.Length +
                " sourced impact decals; found " + sourced);
    }

    private void HideImpactPanels()
    {
        foreach (GameObject panel in panels) panel.SetActive(false);
    }

    private void FramePlayerCamera()
    {
        previewCamera.transform.position = new Vector3(0f, 1.58f, -3f);
        previewCamera.transform.rotation = Quaternion.identity;
    }

    private void FrameProfileCamera()
    {
        previewCamera.transform.position = new Vector3(-2.4f, 1.95f, -1.8f);
        previewCamera.transform.LookAt(new Vector3(0f, 1.45f, 2.7f));
    }

    private static LineRenderer FindSpawnedTracer(Vector3 start)
    {
        foreach (LineRenderer line in FindObjectsOfType<LineRenderer>())
            if (line.name == "Bullet tracer" && line.gameObject.activeSelf &&
                line.enabled && line.positionCount == 2 &&
                (line.GetPosition(0) - start).sqrMagnitude < 0.01f)
                return line;
        throw new InvalidOperationException("Sourced Bullet tracer was not spawned at " +
            start);
    }

    private static string DescribeMuzzleGroup()
    {
        foreach (ParticleSystemRenderer renderer in
            FindObjectsOfType<ParticleSystemRenderer>())
        {
            if (renderer.name != "Muzzle flash") continue;
            int particles = renderer.GetComponent<ParticleSystem>().particleCount;
            if (!renderer.enabled) return "empty (main particles " + particles + ")";
            Material material = renderer.sharedMaterial;
            string group = material != null &&
                material.name.IndexOf("wispy", StringComparison.OrdinalIgnoreCase) >= 0
                ? "wispy" : "fire gas";
            return group + " (main particles " + particles + ")";
        }
        return "unknown";
    }

    private static string DescribeMuzzleSparks(Vector3 muzzle)
    {
        foreach (ParticleSystem system in FindObjectsOfType<ParticleSystem>())
        {
            if (system.name != "Muzzle sparks" ||
                !system.gameObject.activeInHierarchy) continue;
            ParticleSystem.Particle[] particles = new ParticleSystem.Particle[12];
            int count = system.GetParticles(particles);
            if (count == 0) return "sparks 0 (playing " +
                system.isPlaying + ")";
            float distance = 0f;
            float speed = 0f;
            for (int i = 0; i < count; i++)
            {
                distance += Vector3.Distance(particles[i].position, muzzle);
                speed += particles[i].velocity.magnitude;
            }
            return "sparks " + count + ", mean distance " +
                (distance / count).ToString("F3") + " m, mean speed " +
                (speed / count).ToString("F2") + " m/s, playing " +
                system.isPlaying + ", paused " + system.isPaused;
        }
        return "spark layer absent";
    }

    private IEnumerator CaptureTravel(string filePrefix, Vector3 start,
        Vector3 end, string weaponId, bool incoming,
        bool firstPerson = false)
    {
        Vector3 delta = end - start;
        Vector3 direction = delta.normalized;
        Cs2ShotEffects.PlayTracerPath(start, direction,
            new[] { start }, new[] { end }, 1, weaponId, incoming,
            firstPerson);
        LineRenderer tracer = null;
        if (!TryStep(() => tracer = FindSpawnedTracer(start))) yield break;

        bool capturedFlight = false;
        bool capturedNear = false;
        int frames = 0;
        while (frames++ < 60 && tracer != null && tracer.gameObject.activeSelf)
        {
            yield return null; // Let the production Cs2ShotEffects.Update move it.
            if (tracer == null || !tracer.gameObject.activeSelf) break;
            float headDistance = Vector3.Dot(tracer.GetPosition(1) - start,
                direction);
            if (headDistance > 0.25f && !capturedFlight)
            {
                if (firstPerson) LogLocalTracerProjection(filePrefix, tracer);
                if (!TryStep(() => CaptureScene(filePrefix + "-flight.png")))
                    yield break;
                capturedFlight = true;
            }
            if (headDistance > delta.magnitude * 0.68f && !capturedNear)
            {
                if (firstPerson) LogLocalTracerProjection(filePrefix +
                    " near", tracer);
                if (!TryStep(() => CaptureScene(filePrefix + "-near.png")))
                    yield break;
                capturedNear = true;
            }
            if (capturedFlight && capturedNear) break;
        }

        if (!TryStep(() =>
        {
            if (!capturedFlight)
                throw new InvalidOperationException(filePrefix +
                    " expired before a moving tracer could be rendered.");
            if (!capturedNear)
                Debug.LogWarning("CS2 Viewer: " + filePrefix +
                    " completed before a near-flight screenshot was captured.");
        })) yield break;
        if (tracer != null) tracer.gameObject.SetActive(false);
    }

    private void LogLocalTracerProjection(string label, LineRenderer tracer)
    {
        Vector3 start = previewCamera.WorldToViewportPoint(tracer.GetPosition(0));
        Vector3 end = previewCamera.WorldToViewportPoint(tracer.GetPosition(1));
        Debug.Log("CS2 Viewer: " + label + " projected trail " + start +
            " to " + end);
    }

    private void CaptureDecalAtlas()
    {
        RenderTexture target = RenderTexture.GetTemporary(TileSize, TileSize, 24,
            RenderTextureFormat.ARGB32);
        Texture2D atlas = new Texture2D(TileSize * panels.Length, TileSize,
            TextureFormat.RGB24, false);
        RenderTexture previousActive = RenderTexture.active;
        RenderTexture previousTarget = previewCamera.targetTexture;
        try
        {
            previewCamera.targetTexture = target;
            RenderTexture.active = target;
            for (int i = 0; i < panels.Length; i++)
            {
                previewCamera.transform.position = hitPoints[i] + Vector3.back * 0.55f;
                previewCamera.transform.LookAt(hitPoints[i]);
                previewCamera.Render();
                atlas.ReadPixels(new Rect(0, 0, TileSize, TileSize),
                    i * TileSize, 0);
            }
            atlas.Apply();
            File.WriteAllBytes(Path.Combine(outputDirectory, "shot-decals.png"),
                atlas.EncodeToPNG());
        }
        finally
        {
            previewCamera.targetTexture = previousTarget;
            RenderTexture.active = previousActive;
            RenderTexture.ReleaseTemporary(target);
            Destroy(atlas);
        }
    }

    private void CaptureScene(string fileName)
    {
        RenderTexture target = RenderTexture.GetTemporary(SceneWidth, SceneHeight,
            24, RenderTextureFormat.ARGB32);
        Texture2D image = new Texture2D(SceneWidth, SceneHeight,
            TextureFormat.RGB24, false);
        RenderTexture previousActive = RenderTexture.active;
        RenderTexture previousTarget = previewCamera.targetTexture;
        try
        {
            previewCamera.targetTexture = target;
            previewCamera.Render();
            RenderTexture.active = target;
            image.ReadPixels(new Rect(0, 0, SceneWidth, SceneHeight), 0, 0);
            image.Apply();
            File.WriteAllBytes(Path.Combine(outputDirectory, fileName),
                image.EncodeToPNG());
        }
        finally
        {
            previewCamera.targetTexture = previousTarget;
            RenderTexture.active = previousActive;
            RenderTexture.ReleaseTemporary(target);
            Destroy(image);
        }
    }

    private static void Fail(Exception error)
    {
        Debug.LogError("CS2 Viewer: shot visual preview failed.\n" + error);
        Finish(1);
    }

    private static void Finish(int code)
    {
        SessionState.SetBool(ArmKey, false);
        EditorSettings.asyncShaderCompilation = SessionState.GetBool(
            "Cs2.ShotVisualPreview.AsyncShaders", true);
        if (Application.isBatchMode) EditorApplication.Exit(code);
        else if (EditorApplication.isPlaying) EditorApplication.ExitPlaymode();
    }

    private static bool TryStep(Action step)
    {
        try { step(); return true; }
        catch (Exception error) { Fail(error); return false; }
    }
}
#endif
