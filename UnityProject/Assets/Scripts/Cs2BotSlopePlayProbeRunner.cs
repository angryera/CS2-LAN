#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Kills an actual Cs2Bot on a flat floor and on ramps of both signs, then
/// measures its posed skin vertices against the collider's top plane. The
/// captures make a visual comparison independent of map lighting and spawns.
/// </summary>
public sealed class Cs2BotSlopePlayProbeRunner : MonoBehaviour
{
    private const string ArmKey = "Cs2.BotSlopePlayProbe.Armed";
    private const int CaptureWidth = 960;
    private const int CaptureHeight = 720;
    private Camera captureCamera;
    private RenderTexture captureTexture;
    private int renderedFrames;

    private struct SurfaceStats
    {
        public int VertexCount;
        public int ContactCount;
        public int PenetrationCount;
        public int OutsideCount;
        public float Min;
        public float P01;
        public float P05;
        public float Median;
        public float MinAbs;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Install()
    {
        if (!SessionState.GetBool(ArmKey, false) ||
            FindObjectOfType<Cs2BotSlopePlayProbeRunner>() != null) return;
        new GameObject("Bot corpse slope play probe")
            .AddComponent<Cs2BotSlopePlayProbeRunner>();
    }

    private void OnEnable()
    {
        RenderPipelineManager.endCameraRendering += OnCameraRendered;
    }

    private void OnDisable()
    {
        RenderPipelineManager.endCameraRendering -= OnCameraRendered;
    }

    private void OnCameraRendered(ScriptableRenderContext context, Camera camera)
    {
        if (camera == captureCamera) renderedFrames++;
    }

    private void Start()
    {
        StartCoroutine(Run());
    }

    private IEnumerator Run()
    {
        try
        {
            Directory.CreateDirectory(CaptureDirectory());
        }
        catch (Exception error)
        {
            Fail("cannot create capture directory: " + error.Message);
            yield break;
        }

        if (SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null)
        {
            GameObject cameraObject = new GameObject("Corpse slope capture camera");
            captureCamera = cameraObject.AddComponent<Camera>();
            captureCamera.orthographic = true;
            captureCamera.orthographicSize = 2.1f;
            captureCamera.clearFlags = CameraClearFlags.SolidColor;
            captureCamera.backgroundColor = new Color(0.10f, 0.14f, 0.19f);
            captureCamera.nearClipPlane = 0.05f;
            captureCamera.farClipPlane = 50f;
            captureCamera.transform.position = new Vector3(2f, 1.9f, -5.8f);
            captureCamera.transform.LookAt(new Vector3(0f, 0.55f, 0f));
            captureTexture = new RenderTexture(CaptureWidth, CaptureHeight, 24,
                RenderTextureFormat.ARGB32);
            captureTexture.Create();
            captureCamera.targetTexture = captureTexture;
        }

        GameObject lightObject = new GameObject("Corpse slope key light");
        Light light = lightObject.AddComponent<Light>();
        light.type = LightType.Directional;
        light.intensity = 1.3f;
        lightObject.transform.rotation = Quaternion.Euler(40f, -25f, 0f);
        RenderSettings.ambientLight = new Color(0.52f, 0.55f, 0.62f);

        float[] slopeAngles = { 0f, 30f, -30f };
        for (int i = 0; i < slopeAngles.Length; i++)
        {
            float angle = slopeAngles[i];
            GameObject ramp = GameObject.CreatePrimitive(PrimitiveType.Cube);
            ramp.name = "Probe ramp " + angle.ToString("+0;-0;0") + " degrees";
            ramp.transform.rotation = Quaternion.Euler(0f, 0f, angle);
            ramp.transform.localScale = new Vector3(12f, 0.22f, 6f);
            Vector3 normal = ramp.transform.up;
            ramp.transform.position = -normal * 0.11f;
            Renderer rampRenderer = ramp.GetComponent<Renderer>();
            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null) shader = Shader.Find("Standard");
            if (shader != null)
            {
                Material material = new Material(shader);
                material.color = new Color(0.58f, 0.59f, 0.57f);
                if (material.HasProperty("_BaseColor"))
                    material.SetColor("_BaseColor", material.color);
                rampRenderer.material = material;
            }

            Cs2Bot bot = Cs2Bot.Create("BOT SLOPE PROBE", Cs2MatchTeam.Terrorists,
                "weapon_ak47", null);
            bot.Spawn(Vector3.up * 0.035f, Quaternion.identity,
                Cs2MatchTeam.Terrorists);
            bot.SetCombatActive(false);
            Physics.SyncTransforms();
            yield return null;

            Cs2DamageResult death = bot.Body.ApplyHit(new Cs2Hit
            {
                Damage = 400,
                ArmorPenetration = 1f,
                WeaponId = "weapon_ak47",
                Point = bot.transform.position + Vector3.up * 1.1f
            });
            if (!death.Killed || bot.Body.IsAlive)
            {
                Fail("bot did not die on " + angle + " degree ramp");
                yield break;
            }
            Transform spine = bot.ModelTransform != null
                ? FindChild(bot.ModelTransform, "spine_2") : null;
            Rigidbody spineBody = spine != null ? spine.GetComponent<Rigidbody>() : null;
            if (spineBody == null ||
                spineBody.transform.GetComponent<CharacterJoint>() == null)
            {
                Fail("ragdoll activation did not create a spine_2 Rigidbody " +
                    "and joint on " + angle + " degree ramp");
                yield break;
            }

            float deathLength = 0f;
            foreach (AnimationClip clip in Resources.LoadAll<AnimationClip>(
                "Agents/Animated/Leet/animated"))
                if (clip.name == "death") deathLength = clip.length;
            float deadline = Time.realtimeSinceStartup + Mathf.Max(2.5f, deathLength + 0.5f);
            while (Time.realtimeSinceStartup < deadline) yield return null;
            Physics.SyncTransforms();

            if (!MeasureSurface(bot, ramp.transform, out SurfaceStats stats))
            {
                Fail("no posed body vertices could be measured on " + angle +
                    " degree ramp");
                yield break;
            }
            Debug.Log("CS2 Viewer: corpse slope " + angle.ToString("+0;-0;0") +
                "°; mesh vertices=" + stats.VertexCount +
                "; signed distance to ground (m): min=" + Format(stats.Min) +
                " p01=" + Format(stats.P01) +
                " p05=" + Format(stats.P05) +
                " median=" + Format(stats.Median) +
                " closest=" + Format(stats.MinAbs) +
                "; within 8cm=" + stats.ContactCount +
                "; deeper than 8cm=" + stats.PenetrationCount +
                "; outside ramp=" + stats.OutsideCount +
                "; root=" + bot.transform.position.ToString("F3") +
                "; body rigidbodies=" + bot.GetComponentsInChildren<Rigidbody>(true).Length);
            LogBoneDistances(bot, normal);

            string geometryError = ValidateCorpse(bot, stats);

            if (captureCamera != null)
            {
                Transform pelvis = FindChild(bot.transform, "pelvis");
                Vector3 focus = pelvis != null ? pelvis.position : bot.transform.position;
                captureCamera.transform.position = focus + new Vector3(1.5f, 3f, -5.8f);
                captureCamera.transform.LookAt(focus + Vector3.up * 0.2f);
                int before = renderedFrames;
                float frameDeadline = Time.realtimeSinceStartup + 8f;
                while (renderedFrames <= before && Time.realtimeSinceStartup < frameDeadline)
                    yield return null;
                if (renderedFrames <= before)
                {
                    Fail("capture camera did not render for " + angle + " degree ramp");
                    yield break;
                }
                yield return null;
                string filename = "corpse-" + angle.ToString("+0;-0;0") + ".png";
                string captureError = CaptureFrame(filename);
                if (captureError != null)
                {
                    Fail(captureError);
                    yield break;
                }
            }

            if (geometryError != null)
            {
                Fail(angle.ToString("+0;-0;0") + " degree corpse: " + geometryError);
                yield break;
            }

            bot.gameObject.SetActive(false);
            ramp.SetActive(false);
            Destroy(bot.gameObject);
            Destroy(ramp);
            yield return null;
        }

        Debug.Log("CS2 Viewer: bot corpse slope probe completed; captures in " +
            CaptureDirectory() + ".");
        Finish(0);
    }

    private static bool MeasureSurface(Cs2Bot bot, Transform ramp,
        out SurfaceStats stats)
    {
        stats = new SurfaceStats { MinAbs = float.MaxValue };
        List<float> distances = new List<float>(30000);
        Vector3 surfaceNormal = ramp.up;
        Vector3 surfacePoint = ramp.TransformPoint(Vector3.up * 0.5f);
        foreach (SkinnedMeshRenderer renderer in bot.GetComponentsInChildren<SkinnedMeshRenderer>())
        {
            if (!renderer.enabled || !renderer.gameObject.activeInHierarchy) continue;
            Mesh posed = new Mesh();
            renderer.BakeMesh(posed);
            Vector3[] vertices = posed.vertices;
            for (int i = 0; i < vertices.Length; i++)
            {
                Vector3 world = renderer.transform.TransformPoint(vertices[i]);
                Vector3 local = ramp.InverseTransformPoint(world);
                if (Mathf.Abs(local.x) > 0.5f || Mathf.Abs(local.z) > 0.5f)
                {
                    stats.OutsideCount++;
                    continue;
                }
                float distance = Vector3.Dot(world - surfacePoint, surfaceNormal);
                distances.Add(distance);
                stats.MinAbs = Mathf.Min(stats.MinAbs, Mathf.Abs(distance));
                if (Mathf.Abs(distance) <= 0.08f) stats.ContactCount++;
                if (distance < -0.08f) stats.PenetrationCount++;
            }
            Destroy(posed);
        }
        if (distances.Count == 0) return false;
        distances.Sort();
        stats.VertexCount = distances.Count;
        stats.Min = distances[0];
        stats.P01 = distances[Mathf.FloorToInt((distances.Count - 1) * 0.01f)];
        stats.P05 = distances[Mathf.FloorToInt((distances.Count - 1) * 0.05f)];
        stats.Median = distances[(distances.Count - 1) / 2];
        return true;
    }

    private static string ValidateCorpse(Cs2Bot bot, SurfaceStats stats)
    {
        int bodyCount = bot.GetComponentsInChildren<Rigidbody>(true).Length;
        if (bodyCount < 10)
            return "ragdoll has only " + bodyCount + " rigidbodies (expected at least 10)";
        if (stats.OutsideCount > (stats.VertexCount + stats.OutsideCount) * 0.05f)
            return "more than 5% of the corpse skin is outside the ramp footprint";
        if (stats.ContactCount < stats.VertexCount * 0.1f)
            return "fewer than 10% of corpse vertices are within 8 cm of ground";
        if (stats.PenetrationCount > stats.VertexCount * 0.01f || stats.Min < -0.12f)
            return "corpse skin penetrates deeper than 12 cm or over 1% of vertices " +
                "penetrate more than 8 cm";
        return null;
    }

    private static void LogBoneDistances(Cs2Bot bot, Vector3 surfaceNormal)
    {
        string[] names = { "pelvis", "head_0", "hand_L", "hand_R",
            "ankle_L", "ankle_R" };
        foreach (string name in names)
        {
            Transform bone = FindChild(bot.transform, name);
            if (bone == null) continue;
            Debug.Log("CS2 Viewer: corpse slope " + name + " distance=" +
                Format(Vector3.Dot(bone.position, surfaceNormal)) + "m position=" +
                bone.position.ToString("F3"));
        }
    }

    private static Transform FindChild(Transform root, string name)
    {
        if (root.name == name) return root;
        for (int i = 0; i < root.childCount; i++)
        {
            Transform match = FindChild(root.GetChild(i), name);
            if (match != null) return match;
        }
        return null;
    }

    private string CaptureFrame(string filename)
    {
        Texture2D image = null;
        RenderTexture previous = RenderTexture.active;
        try
        {
            RenderTexture.active = captureTexture;
            image = new Texture2D(CaptureWidth, CaptureHeight, TextureFormat.RGB24, false);
            image.ReadPixels(new Rect(0f, 0f, CaptureWidth, CaptureHeight), 0, 0, false);
            image.Apply(false, false);
            File.WriteAllBytes(Path.Combine(CaptureDirectory(), filename),
                image.EncodeToPNG());
            return null;
        }
        catch (Exception error)
        {
            return "capture " + filename + " failed: " + error.Message;
        }
        finally
        {
            RenderTexture.active = previous;
            if (image != null) Destroy(image);
        }
    }

    private static string Format(float value)
    {
        return value.ToString("+0.000;-0.000;0.000");
    }

    private static string CaptureDirectory()
    {
        return Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..",
            "Temp", "bot-slope-probe"));
    }

    private static void Fail(string reason)
    {
        Debug.LogError("CS2 Viewer: bot corpse slope probe failed: " + reason + ".");
        Finish(1);
    }

    private static void Finish(int exitCode)
    {
        SessionState.SetBool(ArmKey, false);
        if (Application.isBatchMode) EditorApplication.Exit(exitCode);
        else if (EditorApplication.isPlaying) EditorApplication.ExitPlaymode();
    }

    private void OnDestroy()
    {
        if (captureTexture != null)
        {
            captureTexture.Release();
            Destroy(captureTexture);
        }
    }
}
#endif
