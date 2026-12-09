using System;
using System.Collections;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>Checks that the range starts and its targets accept real weapon hits.</summary>
public static class Cs2TrainingRangePlayProbe
{
    internal const string ArmedKey = "Cs2.TrainingRangeProbe.Armed";

    [MenuItem("Tools/CS2 Viewer/Probe Training Range")]
    public static void Run()
    {
        try
        {
            EditorSceneManager.OpenScene("Assets/Scenes/training_range.unity");
            SessionState.SetBool(ArmedKey, true);
            EditorApplication.EnterPlaymode();
        }
        catch (Exception error)
        {
            SessionState.SetBool(ArmedKey, false);
            Debug.LogError("Training range probe could not start: " + error);
            if (Application.isBatchMode) EditorApplication.Exit(1);
            else throw;
        }
    }

    public static void RebuildAndRun()
    {
        Cs2TrainingRangeBuilder.Build();
        Run();
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Install()
    {
        if (!SessionState.GetBool(ArmedKey, false)) return;
        new GameObject("Training range probe").AddComponent<Cs2TrainingRangeProbeRunner>();
    }
}

public sealed class Cs2TrainingRangeProbeRunner : MonoBehaviour
{
    private IEnumerator Start()
    {
        float deadline = Time.realtimeSinceStartup + 10f;
        Cs2LocalMatch match = null;
        while (Time.realtimeSinceStartup < deadline)
        {
            match = FindObjectOfType<Cs2LocalMatch>();
            if (match != null && match.IsRunning && match.ShotsCount) break;
            yield return null;
        }
        int exitCode = 0;
        Cs2TrainingHealthVisual healthVisual = null;
        try
        {
            Require(match != null && match.IsRunning && match.ShotsCount,
                "training match never became ready");
            Require(match.BotCount == 0, "training started ordinary bot rounds");
            RequireArenaSurfaceMaterial("Sand floor", "Sand_floor");
            RequireArenaSurfaceMaterial("Left wall", "Plaster_wall");
            RequireArenaSurfaceMaterial("Right wall", "Plaster_wall");
            RequireArenaSurfaceMaterial("Rear wall", "Plaster_wall");
            RequireArenaSurfaceMaterial("Bullet backstop", "Stone_block");
            Cs2TrainingTarget[] targets = FindObjectsOfType<Cs2TrainingTarget>();
            Require(targets.Length == 8, "expected eight training targets");
            Physics.SyncTransforms();
            int moving = 0, popUp = 0;
            Cs2TrainingTarget near = null;
            foreach (Cs2TrainingTarget target in targets)
            {
                Require(target.Body != null && target.Body.IsAlive,
                    "target has no live damageable: " + target.name);
                Require(target.Body.HasHelmet && target.Body.Armor > 0,
                    "helmeted target has no helmet protection: " + target.name);
                Require(target.HitboxCount == 15 && target.HeadHitbox != null &&
                    target.BodyHitbox != null,
                    "target has no complete bone-following hitbox rig: " + target.name);
                Transform skull = null;
                foreach (Transform bone in target.transform.Find("Agent model")
                    .GetComponentsInChildren<Transform>())
                    if (bone.name == "head_0") { skull = bone; break; }
                float skullDistance = skull != null ? Vector3.Distance(
                    target.HeadHitbox.bounds.center, skull.position) : float.PositiveInfinity;
                Require(skullDistance < 0.02f,
                    "head hitbox does not follow the animated skull: " +
                    target.name + " offset=" + skullDistance.ToString("F3") + "m");
                Require(!string.IsNullOrEmpty(target.CurrentAnimation) &&
                    (target.MovementPattern == Cs2TrainingTarget.Pattern.Strafe
                        ? target.CurrentAnimation.StartsWith("walk_") ||
                          target.CurrentAnimation.StartsWith("run_")
                        : target.CurrentAnimation.StartsWith("idle_")),
                    "target has the wrong locomotion animation: " + target.name +
                    " clip=" + target.CurrentAnimation);
                if (target.MovementPattern == Cs2TrainingTarget.Pattern.Strafe) moving++;
                if (target.MovementPattern == Cs2TrainingTarget.Pattern.PopUp) popUp++;
                if (target.name == "FIXED NEAR") near = target;
            }
            Require(moving == 2 && popUp == 2,
                "moving or pop-up target count is wrong");
            Require(near != null, "near target is missing");
            Transform character = near.transform.Find("Agent model");
            Require(character != null, "near target character is missing");
            float footHeight = CharacterFootHeight(character);
            Require(Mathf.Abs(footHeight) < 0.02f,
                "character boots are not on the range floor: " +
                footHeight.ToString("F4") + " m");
            GameObject rangeLight = GameObject.Find("Range overhead light");
            Require(rangeLight != null &&
                rangeLight.GetComponent<Light>()?.shadows == LightShadows.Soft,
                "range has no ground shadows for the character targets");
            FirstPersonViewer viewer = match.GetComponent<FirstPersonViewer>();
            Require(viewer != null && viewer.ViewCamera != null,
                "player camera is missing");
            if (SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null)
                Capture(viewer.ViewCamera);
            int healthBefore = near.Body.Health;
            Vector3 eye = viewer.ViewCamera.transform.position;
            Vector3 direction = (near.Body.AimPoint - eye).normalized;
            bool damaged = false;
            for (int attempt = 0; attempt < 4 && near.Body.Health == healthBefore; attempt++)
            {
                damaged = match.FireHitscan(eye, direction, Vector3.up,
                    "weapon_ak47", false, match.PlayerBody);
            }
            Require(near.Body.Health < healthBefore,
                "AK shot did not damage the training target; accepted=" + damaged +
                " health=" + near.Body.Health + " from=" + healthBefore);
            Cs2TrainingMode training = match.GetComponent<Cs2TrainingMode>();
            Require(training != null, "training controls are missing");
            Require(GameObject.Find("Training damage HUD") == null,
                "old training damage panel is still present");
            healthVisual = near.GetComponent<Cs2TrainingHealthVisual>();
            Require(healthVisual != null && healthVisual.OverlayCount > 0,
                "training agent has no health shader overlay");
            float damageFraction = 1f -
                near.Body.Health / (float)Cs2Damageable.MaxHealth;
            Require(healthVisual.DisplayedDamageFraction < damageFraction - 0.01f,
                "body shader fill skipped its damage transition");
            if (SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null)
                Capture(viewer.ViewCamera, "training-health-preview.png");
            Collider head = near.HeadHitbox;
            Require(head != null && head.enabled,
                "character target head hitbox is missing");
            Cs2DamageResult headResult = default(Cs2DamageResult);
            Action<Cs2Damageable, Cs2DamageResult> watchHead =
                (victim, result) => headResult = result;
            near.Body.Damaged += watchHead;
            GameObject probeShooter = new GameObject("Grounded accuracy probe");
            Cs2Damageable probeAttacker = probeShooter.AddComponent<Cs2Damageable>();
            probeAttacker.Configure("Probe", Cs2MatchTeam.Terrorists, false);
            string aimedCollider = "none";
            try
            {
                Vector3 headDirection = (head.bounds.center - eye).normalized;
                RaycastHit aimedHit;
                Physics.SyncTransforms();
                Physics.Raycast(eye, headDirection, out aimedHit, 30f);
                aimedCollider = aimedHit.collider != null ? aimedHit.collider.name : "none";
                match.FireHitscan(eye, headDirection, Vector3.up,
                    "weapon_ak47", false, probeAttacker);
            }
            finally
            {
                near.Body.Damaged -= watchHead;
                Destroy(probeShooter);
            }
            Require(headResult.Applied && headResult.Headshot &&
                headResult.HelmetProtected,
                "AK shot did not register a protected helmet headshot: applied=" +
                headResult.Applied + " headshot=" + headResult.Headshot +
                " helmet=" + headResult.HelmetProtected +
                " health=" + near.Body.Health + " aim=" + aimedCollider +
                " shotDirection=" + match.LastShotDirection);
        }
        catch (Exception error)
        {
            exitCode = 1;
            Debug.LogError("CS2 Viewer: training range probe failed: " + error);
        }
        if (exitCode == 0)
        {
            yield return new WaitForSeconds(0.5f);
            try
            {
                float wanted = 1f - nearHealth(healthVisual) /
                    (float)Cs2Damageable.MaxHealth;
                Require(Mathf.Abs(healthVisual.DisplayedDamageFraction - wanted) < 0.03f,
                    "body shader fill did not settle to remaining HP");
                Debug.Log("CS2 Viewer: training range probe passed: eight animated " +
                    "targets, fifteen pose-following hitboxes each, body and helmeted " +
                    "head hits, transitioning body HP fill, and range materials.");
            }
            catch (Exception error)
            {
                exitCode = 1;
                Debug.LogError("CS2 Viewer: training range probe failed: " + error);
            }
        }
        SessionState.SetBool(Cs2TrainingRangePlayProbe.ArmedKey, false);
        if (Application.isBatchMode) EditorApplication.Exit(exitCode);
        else EditorApplication.ExitPlaymode();
    }

    private static int nearHealth(Cs2TrainingHealthVisual visual)
    {
        return visual.GetComponent<Cs2Damageable>().Health;
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static void RequireArenaSurfaceMaterial(string objectName,
        string materialName)
    {
        GameObject surface = GameObject.Find(objectName);
        Material expected = AssetDatabase.LoadAssetAtPath<Material>(
            "Assets/Materials/fy_2000/" + materialName + ".mat");
        Require(surface != null && expected != null &&
            surface.GetComponent<Renderer>()?.sharedMaterial == expected,
            objectName + " does not use $2000$ " + materialName);
        Vector2[] uv = surface.GetComponent<MeshFilter>().sharedMesh.uv;
        float min = float.PositiveInfinity, max = float.NegativeInfinity;
        for (int i = 0; i < uv.Length; i++)
        {
            min = Mathf.Min(min, uv[i].x);
            max = Mathf.Max(max, uv[i].x);
        }
        Require(max - min > 1.5f,
            objectName + " texture is stretched instead of tiled");
    }

    private static float CharacterFootHeight(Transform character)
    {
        float lowest = float.PositiveInfinity;
        foreach (SkinnedMeshRenderer renderer in
            character.GetComponentsInChildren<SkinnedMeshRenderer>())
        {
            Mesh posed = new Mesh();
            try
            {
                renderer.BakeMesh(posed);
                Vector3[] vertices = posed.vertices;
                for (int i = 0; i < vertices.Length; i++)
                    lowest = Mathf.Min(lowest,
                        renderer.transform.TransformPoint(vertices[i]).y);
            }
            finally { Destroy(posed); }
        }
        Require(!float.IsInfinity(lowest), "character has no skinned mesh");
        return lowest;
    }

    private static void Capture(Camera camera,
        string filename = "training-play-preview.png")
    {
        RenderTexture target = new RenderTexture(1280, 720, 24,
            RenderTextureFormat.ARGB32);
        RenderTexture previous = RenderTexture.active;
        RenderTexture previousTarget = camera.targetTexture;
        Texture2D pixels = new Texture2D(1280, 720, TextureFormat.RGB24, false);
        try
        {
            camera.targetTexture = target;
            camera.Render();
            RenderTexture.active = target;
            pixels.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0);
            pixels.Apply();
            string path = Path.GetFullPath(Path.Combine(Application.dataPath,
                "..", "..", ".local", filename));
            File.WriteAllBytes(path, pixels.EncodeToPNG());
            Debug.Log("Training play preview: " + path);
        }
        finally
        {
            camera.targetTexture = previousTarget;
            RenderTexture.active = previous;
            target.Release();
            Destroy(target);
            Destroy(pixels);
        }
    }
}
