#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

/// <summary>
/// Checks that the $2000$ profile and live physical models produce visible
/// dynamic shadows. Captures the same frame with their casters on and off.
/// </summary>
[DefaultExecutionOrder(1000)]
public sealed class Fy2000ShadowPlayProbeRunner : MonoBehaviour
{
    private const string ArmKey = "Cs2.Fy2000ShadowPlayProbe.Armed";
    private const int CaptureWidth = 960;
    private const int CaptureHeight = 540;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Install()
    {
        bool armed = SessionState.GetBool(ArmKey, false);
        if (!armed ||
            FindObjectOfType<Fy2000ShadowPlayProbeRunner>() != null) return;
        new GameObject("$2000$ shadow play probe")
            .AddComponent<Fy2000ShadowPlayProbeRunner>();
    }

    private void Awake()
    {
        if (Cs2LocalMatch.Instance != null)
            Cs2LocalMatch.Instance.ConfigureBots(0, 1);
    }

    private void Start()
    {
        StartCoroutine(Run());
    }

    private IEnumerator Run()
    {
        if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
        {
            Fail("graphics device is Null; run without -nographics");
            yield break;
        }

        Cs2LocalMatch match = null;
        Cs2BotNavigation navigation = null;
        float deadline = Time.realtimeSinceStartup + 45f;
        while (Time.realtimeSinceStartup < deadline)
        {
            if (match == null) match = Cs2LocalMatch.Instance;
            if (navigation == null) navigation = FindObjectOfType<Cs2BotNavigation>();
            if (navigation != null && navigation.HasFailed) break;
            if (match != null && navigation != null && navigation.IsReady &&
                match.IsRunning && match.BotCount == 1 && match.GetBot(0) != null)
                break;
            yield return null;
        }
        if (match == null || navigation == null || !navigation.IsReady ||
            !match.IsRunning || match.BotCount != 1)
        {
            Fail("single-bot $2000$ round did not start; navigation=" +
                (navigation == null ? "missing" : navigation.HasFailed ?
                    navigation.FailureReason : "building") + " bots=" +
                (match == null ? -1 : match.BotCount));
            yield break;
        }

        FirstPersonViewer viewer = match.GetComponent<FirstPersonViewer>();
        Cs2Bot bot = match.GetBot(0);
        Camera camera = viewer != null ? viewer.ViewCamera : null;
        UniversalRenderPipelineAsset pipeline =
            QualitySettings.renderPipeline as UniversalRenderPipelineAsset;
        Light sun = RenderSettings.sun;
        if (camera == null || pipeline == null || pipeline.name != "fy_2000" ||
            !pipeline.supportsMainLightShadows || !pipeline.supportsSoftShadows ||
            pipeline.mainLightShadowmapResolution < 2048 ||
            pipeline.shadowCascadeCount != 2 || pipeline.shadowDistance < 60f ||
            sun == null || sun.shadows != LightShadows.Soft)
        {
            Fail("active camera, $2000$ shadow profile, or arena sun is invalid; " +
                "pipeline=" + (pipeline == null ? "null" : pipeline.name) +
                " camera=" + (camera == null ? "null" : camera.name));
            yield break;
        }

        Vector3 forward = camera.transform.forward;
        forward.y = 0f;
        forward.Normalize();
        Vector3 desired = viewer.transform.position + forward * 4f;
        if (!navigation.TrySample(desired, 1.5f, out Vector3 floor))
        {
            Fail("bot has no navigation floor four metres ahead of the camera");
            yield break;
        }
        bot.Spawn(floor + Vector3.up * 0.08f,
            Quaternion.LookRotation(-forward, Vector3.up), bot.Body.Team);
        viewer.SetAimDirection(bot.Body.AimPoint - camera.transform.position);
        Physics.SyncTransforms();
        viewer.SetUiInputBlocked(true);
        bot.SetCombatActive(false);
        bot.SetPresentedWeapon("weapon_ak47");
        bot.RefreshWorldPoseForImmediateEffect();

        Vector3 side = camera.transform.right;
        side.y = 0f;
        side.Normalize();
        GameObject utilityRoot = new GameObject("$2000$ shadow utility root");
        utilityRoot.transform.position = bot.transform.position +
            side * 0.65f + Vector3.up * 0.45f;
        GameObject utility = Cs2GrenadeWorldModel.Create("weapon_hegrenade",
            utilityRoot.transform);
        Cs2DroppedEquipment.SpawnMany(bot.transform.position - side * 0.65f,
            new[] { "weapon_ak47" });
        Cs2DroppedEquipment[] drops = FindObjectsOfType<Cs2DroppedEquipment>();
        Cs2DroppedEquipment drop = drops.Length > 0 ? drops[drops.Length - 1] : null;
        Transform held = FindNamedChild(bot.ModelTransform, "Held weapon");
        if (utility == null || drop == null || held == null)
        {
            Fail("physical utility, dropped weapon, or held weapon was not created");
            yield break;
        }

        var actorCasters = new List<Renderer>();
        var heldCasters = new List<Renderer>();
        var utilityCasters = new List<Renderer>();
        var dropCasters = new List<Renderer>();
        string actorError = AddCasters(bot.ModelTransform,
            renderer => !renderer.transform.IsChildOf(held), camera, actorCasters,
            "bot actor");
        string heldError = AddCasters(held, null, camera, heldCasters, "held weapon");
        string utilityError = AddCasters(utility.transform, null, camera,
            utilityCasters, "grenade utility");
        string dropError = AddCasters(drop.transform, null, camera, dropCasters,
            "dropped weapon");
        string error = actorError ?? heldError ?? utilityError ?? dropError;
        if (error != null)
        {
            Fail(error);
            yield break;
        }
        var casters = new List<Renderer>(actorCasters);
        casters.AddRange(heldCasters);
        casters.AddRange(utilityCasters);
        casters.AddRange(dropCasters);

        // Keep every caster in the same pose for both captures. The only
        // changed input is the shadow-casting flag on these physical models.
        bot.enabled = false;
        Cs2GrenadeWorldModel tumble = utility.GetComponent<Cs2GrenadeWorldModel>();
        if (tumble != null) tumble.enabled = false;
        Rigidbody body = drop.GetComponent<Rigidbody>();
        if (body != null) body.isKinematic = true;
        // Batchmode does not pump WaitForEndOfFrame, so let one normal update settle the props.
        yield return null;

        string folder = Path.Combine(Directory.GetParent(Application.dataPath)
            .Parent.FullName, ".local");
        Directory.CreateDirectory(folder);
        Color32[] withShadows = Capture(camera,
            Path.Combine(folder, "fy2000-physical-shadows-on.png"));
        if (withShadows == null)
        {
            Fail("camera capture failed");
            yield break;
        }
        int actorPixels = CountGroupShadowPixels(camera, withShadows,
            actorCasters, folder, "actor");
        int heldPixels = CountGroupShadowPixels(camera, withShadows,
            heldCasters, folder, "held-weapon");
        int utilityPixels = CountGroupShadowPixels(camera, withShadows,
            utilityCasters, folder, "grenade");
        int dropPixels = CountGroupShadowPixels(camera, withShadows,
            dropCasters, folder, "dropped-weapon");
        SetCasting(casters, ShadowCastingMode.Off);
        Color32[] withoutShadows = Capture(camera,
            Path.Combine(folder, "fy2000-physical-shadows-off.png"));
        SetCasting(casters, ShadowCastingMode.On);
        if (withoutShadows == null || actorPixels < 0 || heldPixels < 0 ||
            utilityPixels < 0 || dropPixels < 0)
        {
            Fail("camera capture failed");
            yield break;
        }

        int changed = CountChanged(withShadows, withoutShadows);
        string report = "profile=" + pipeline.name +
            " atlas=" + pipeline.mainLightShadowmapResolution +
            " cascades=" + pipeline.shadowCascadeCount +
            " distance=" + pipeline.shadowDistance.ToString("0.0") +
            " sun=" + sun.shadows +
            " physicalCasters=" + casters.Count +
            " shadowPixels=" + changed +
            " actorPixels=" + actorPixels +
            " heldWeaponPixels=" + heldPixels +
            " grenadePixels=" + utilityPixels +
            " droppedWeaponPixels=" + dropPixels;
        File.WriteAllText(Path.Combine(folder, "fy2000-shadow-report.txt"), report);
        Debug.Log("CS2 Viewer: $2000$ shadow play probe: " + report);
        if (changed < 24 || actorPixels == 0 || heldPixels == 0 ||
            utilityPixels == 0 || dropPixels == 0)
        {
            Fail("one or more physical models did not visibly change the world camera: " +
                report);
            yield break;
        }
        Finish(0);
    }

    private static Transform FindNamedChild(Transform root, string name)
    {
        if (root == null) return null;
        foreach (Transform child in root.GetComponentsInChildren<Transform>(true))
            if (child.name == name) return child;
        return null;
    }

    private static string AddCasters(Transform root,
        System.Predicate<Renderer> include, Camera camera,
        List<Renderer> destination, string label)
    {
        int count = 0;
        foreach (Renderer renderer in root.GetComponentsInChildren<Renderer>(true))
        {
            if (include != null && !include(renderer)) continue;
            if (!renderer.enabled || !renderer.gameObject.activeInHierarchy) continue;
            count++;
            if (renderer.shadowCastingMode != ShadowCastingMode.On ||
                !renderer.receiveShadows ||
                (camera.cullingMask & (1 << renderer.gameObject.layer)) == 0)
                return label + " renderer lacks visible cast/receive shadows: " +
                    renderer.name;
            destination.Add(renderer);
        }
        return count == 0 ? label + " has no active renderers" : null;
    }

    private static Color32[] Capture(Camera camera, string path)
    {
        RenderTexture target = RenderTexture.GetTemporary(CaptureWidth,
            CaptureHeight, 24, RenderTextureFormat.ARGB32);
        RenderTexture previousTarget = camera.targetTexture;
        RenderTexture previousActive = RenderTexture.active;
        Texture2D image = null;
        try
        {
            camera.targetTexture = target;
            camera.Render();
            camera.Render();
            RenderTexture.active = target;
            image = new Texture2D(CaptureWidth, CaptureHeight,
                TextureFormat.RGB24, false);
            image.ReadPixels(new Rect(0f, 0f, CaptureWidth, CaptureHeight), 0, 0);
            image.Apply();
            File.WriteAllBytes(path, image.EncodeToPNG());
            return image.GetPixels32();
        }
        catch (System.Exception exception)
        {
            Debug.LogError("CS2 Viewer: $2000$ shadow capture failed: " + exception);
            return null;
        }
        finally
        {
            camera.targetTexture = previousTarget;
            RenderTexture.active = previousActive;
            RenderTexture.ReleaseTemporary(target);
            if (image != null) Destroy(image);
        }
    }

    private static int CountGroupShadowPixels(Camera camera, Color32[] baseline,
        List<Renderer> group, string folder, string name)
    {
        SetCasting(group, ShadowCastingMode.Off);
        Color32[] withoutGroup = Capture(camera, Path.Combine(folder,
            "fy2000-" + name + "-shadow-off.png"));
        SetCasting(group, ShadowCastingMode.On);
        return withoutGroup == null ? -1 : CountChanged(baseline, withoutGroup);
    }

    private static void SetCasting(List<Renderer> renderers, ShadowCastingMode mode)
    {
        foreach (Renderer renderer in renderers)
            renderer.shadowCastingMode = mode;
    }

    private static int CountChanged(Color32[] first, Color32[] second)
    {
        if (first.Length != second.Length) return 0;
        int changed = 0;
        for (int i = 0; i < first.Length; i++)
            if (Mathf.Abs(first[i].r - second[i].r) > 4 ||
                Mathf.Abs(first[i].g - second[i].g) > 4 ||
                Mathf.Abs(first[i].b - second[i].b) > 4) changed++;
        return changed;
    }

    private static void Fail(string reason)
    {
        Debug.LogError("CS2 Viewer: $2000$ shadow play probe failed: " + reason);
        Finish(1);
    }

    private static void Finish(int exitCode)
    {
        SessionState.SetBool(ArmKey, false);
        if (Application.isBatchMode) EditorApplication.Exit(exitCode);
        else if (EditorApplication.isPlaying) EditorApplication.ExitPlaymode();
    }
}
#endif
