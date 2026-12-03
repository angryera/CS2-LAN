#if UNITY_EDITOR
using System;
using System.Collections;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Compares graphics-backed camera captures of each live bot model, an empty
/// frame, and the original static GLB. Collider-only bots cannot pass.
/// </summary>
[DefaultExecutionOrder(1000)]
public sealed class Cs2BotVisualPlayProbeRunner : MonoBehaviour
{
    private const string ArmKey = "Cs2.BotVisualPlayProbe.Armed";
    private const int CaptureSize = 512;
    private const int MinimumChangedPixels = 64;
    private Camera captureCamera;
    private Cs2Damageable captureBody;
    private int renderedFrames;
    private string resultError;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Install()
    {
        if (!SessionState.GetBool(ArmKey, false) ||
            FindObjectOfType<Cs2BotVisualPlayProbeRunner>() != null) return;
        new GameObject("Bot visual play probe").AddComponent<Cs2BotVisualPlayProbeRunner>();
    }

    private void Awake()
    {
        if (Cs2LocalMatch.Instance != null)
            Cs2LocalMatch.Instance.ConfigureBots(1, 1);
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

    private void LateUpdate()
    {
        if (captureCamera == null || captureBody == null) return;
        Vector3 toTorso = captureBody.transform.position + Vector3.up -
            captureCamera.transform.position;
        if (toTorso.sqrMagnitude > 0.01f)
            captureCamera.transform.rotation = Quaternion.LookRotation(toTorso, Vector3.up);
    }

    private void Start()
    {
        StartCoroutine(Run());
    }

    private IEnumerator Run()
    {
        if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
        {
            Fail("graphics device is Null; run with graphics enabled (omit -nographics)");
            yield break;
        }

        float deadline = Time.realtimeSinceStartup + 120f;
        Cs2LocalMatch match = null;
        Cs2BotNavigation navigation = null;
        bool configured = false;
        while (Time.realtimeSinceStartup < deadline)
        {
            if (match == null) match = Cs2LocalMatch.Instance;
            if (match != null && !configured)
            {
                match.ConfigureBots(1, 1);
                configured = true;
            }
            if (navigation == null) navigation = FindObjectOfType<Cs2BotNavigation>();
            if (navigation != null && navigation.HasFailed) break;
            if (match != null && navigation != null && navigation.IsReady &&
                match.IsRunning && match.BotCount == 2) break;
            yield return null;
        }
        if (match == null || navigation == null || !navigation.IsReady ||
            !match.IsRunning || match.BotCount != 2)
        {
            Fail("two-bot round did not start; nav=" + (navigation == null ? "missing" :
                navigation.HasFailed ? navigation.FailureReason : "building") +
                " bots=" + (match == null ? -1 : match.BotCount));
            yield break;
        }

        FirstPersonViewer viewer = match.GetComponent<FirstPersonViewer>();
        Cs2Damageable player = match.PlayerBody;
        if (viewer == null || viewer.ViewCamera == null || player == null ||
            !viewer.ViewCamera.isActiveAndEnabled)
        {
            Fail("player world camera or body is unavailable");
            yield break;
        }
        if (!navigation.TrySample(viewer.transform.position, 3f, out Vector3 playerFloor))
        {
            Fail("player spawn has no navigation floor");
            yield break;
        }
        viewer.SetUiInputBlocked(true);

        Cs2Bot terrorist = null;
        Cs2Bot counterTerrorist = null;
        for (int i = 0; i < match.BotCount; i++)
        {
            Cs2Bot bot = match.GetBot(i);
            if (bot == null || bot.Body == null) continue;
            if (bot.Body.Team == Cs2MatchTeam.Terrorists) terrorist = bot;
            if (bot.Body.Team == Cs2MatchTeam.CounterTerrorists) counterTerrorist = bot;
        }
        if (terrorist == null || counterTerrorist == null)
        {
            Fail("the round did not create one T and one CT bot");
            yield break;
        }

        Cs2Bot[] models = { terrorist, counterTerrorist };
        for (int i = 0; i < models.Length; i++)
        {
            Cs2Bot bot = models[i];
            models[1 - i].gameObject.SetActive(false);
            bot.gameObject.SetActive(true);
            if (!Cs2CombatPlayProbeRunner.TryStageBotAhead(bot, viewer, player,
                navigation, playerFloor, out string staging))
            {
                Fail(bot.Body.Team + " bot could not be staged in view: " + staging);
                yield break;
            }
            bot.SetCombatActive(false);
            yield return ProbeModel(bot, viewer.ViewCamera);
            if (resultError != null)
            {
                Fail(resultError);
                yield break;
            }
            if (!VerifyRapidWeaponSwitch(bot, out resultError))
            {
                Fail(resultError);
                yield break;
            }
            // Unity finishes deferred destruction at the end of the frame.
            // Check both immediately and after that cleanup has completed.
            yield return null;
            if (!VerifySingleHeldWeapon(bot, bot.WeaponId, out resultError))
            {
                Fail(resultError);
                yield break;
            }
            if (!VerifyLiveShotAheadOfSnapshots(bot, out resultError))
            {
                Fail(resultError);
                yield break;
            }
            // A stalled snapshot must not start a second recoil after the
            // immediate shot has already finished on this client.
            bot.PresentLanShot(4);
            bot.RefreshWorldPoseForImmediateEffect();
            yield return new WaitForSeconds(bot.WorldAnimation.ActionDuration(
                Cs2WorldAction.Fire) + 0.06f);
            if (bot.ActiveWorldAction != Cs2WorldAction.None)
            {
                Fail(bot.Body.Team + " live shot did not expire before delayed snapshot");
                yield break;
            }
            bot.PresentLanAction(Cs2WorldAction.Fire, 4, 0.05f);
            bot.RefreshWorldPoseForImmediateEffect();
            if (bot.ActiveWorldAction != Cs2WorldAction.None ||
                bot.WorldAnimation.ActionWeight > 0.001f)
            {
                Fail(bot.Body.Team + " delayed Fire snapshot replayed expired recoil");
                yield break;
            }
            Debug.Log("CS2 Viewer: " + bot.Body.Team +
                " expired live shot was not replayed by a delayed snapshot.");
            if (!VerifyGrenadeReleaseAndKnifeActions(bot, out resultError))
            {
                Fail(resultError);
                yield break;
            }
            if (!MeasureDualBerettasGripDrift(bot, out resultError))
            {
                Fail(resultError);
                yield break;
            }
            if (!VerifyLanCrouchHitboxes(bot, out resultError))
            {
                Fail(resultError);
                yield break;
            }
        }

        Debug.Log("CS2 Viewer: bot visual play probe passed for T and CT; captures in " +
            CaptureDirectory() + ".");
        Finish(0);
    }

    private IEnumerator ProbeModel(Cs2Bot bot, Camera camera)
    {
        resultError = null;
        string side = bot.Body.Team == Cs2MatchTeam.Terrorists ? "T" : "CT";
        string resource = side == "T" ? "Agents/Leet/Leet" : "Agents/SAS/SAS";
        GameObject sourcePrefab = Resources.Load<GameObject>(resource);
        if (sourcePrefab == null)
        {
            resultError = side + " static source GLB is missing from Resources: " + resource;
            yield break;
        }

        GameObject source = null;
        RenderTexture target = null;
        RenderTexture previousTarget = camera.targetTexture;
        Renderer[] currentRenderers = bot.GetComponentsInChildren<Renderer>(true);
        Renderer[] sourceRenderers = null;
        bool[] currentEnabled = new bool[currentRenderers.Length];
        captureCamera = camera;
        captureBody = bot.Body;
        try
        {
            if (currentRenderers.Length == 0)
            {
                resultError = side + " spawned bot has no model renderers";
                yield break;
            }
            for (int j = 0; j < currentRenderers.Length; j++)
                currentEnabled[j] = currentRenderers[j].enabled;
            if (!VerifyRiggedAnimation(bot, side, out resultError))
                yield break;
            if (!VerifyHeldWeapon(bot, camera, side, out resultError))
                yield break;

            source = Instantiate(sourcePrefab, bot.transform, false);
            source.name = "Static source GLB probe";
            source.transform.localPosition = Vector3.zero;
            source.transform.localRotation = Quaternion.identity;
            source.transform.localScale = Vector3.one * 0.92f;
            foreach (Collider collider in source.GetComponentsInChildren<Collider>(true))
                collider.enabled = false;
            sourceRenderers = source.GetComponentsInChildren<Renderer>(true);
            if (sourceRenderers.Length == 0)
            {
                resultError = side + " static source GLB has no renderers";
                yield break;
            }

            target = new RenderTexture(CaptureSize, CaptureSize, 24,
                RenderTextureFormat.ARGB32);
            target.name = "Bot visual probe " + side;
            if (!target.Create())
            {
                resultError = side + " render texture could not be created";
                yield break;
            }
            camera.targetTexture = target;
            Debug.Log("CS2 Viewer: " + side + " world camera cullingMask=0x" +
                camera.cullingMask.ToString("X8") + " near=" +
                camera.nearClipPlane.ToString("0.00") + " far=" +
                camera.farClipPlane.ToString("0.0") + " bot=" +
                bot.transform.position.ToString("0.00") + " camera=" +
                camera.transform.position.ToString("0.00"));
            LogRenderers(side + " spawned", currentRenderers, camera);
            LogRenderers(side + " static GLB", sourceRenderers, camera);
            if (!VerifyUprightBounds(currentRenderers, sourceRenderers,
                side, out resultError))
                yield break;
            LogAnimations(side, bot);
            SetRenderers(sourceRenderers, false);

            int before = renderedFrames;
            yield return WaitForCameraFrame(before);
            if (renderedFrames <= before)
            {
                resultError = side + " world camera never rendered to its texture; " +
                    "graphicsDevice=" + SystemInfo.graphicsDeviceType;
                yield break;
            }
            string captureError = CaptureFrame(target, side + "-spawned.png",
                out Color32[] spawnedPixels);
            if (captureError != null)
            {
                resultError = captureError;
                yield break;
            }

            float poseDeadline = Time.realtimeSinceStartup + 0.4f;
            while (Time.realtimeSinceStartup < poseDeadline) yield return null;
            before = renderedFrames;
            yield return WaitForCameraFrame(before);
            if (renderedFrames <= before)
            {
                resultError = side + " camera stopped rendering for later pose frame";
                yield break;
            }
            captureError = CaptureFrame(target, side + "-spawned-later.png",
                out Color32[] laterPixels);
            if (captureError != null)
            {
                resultError = captureError;
                yield break;
            }
            Debug.Log("CS2 Viewer: " + side + " spawned model changed " +
                CountChangedPixels(spawnedPixels, laterPixels) +
                " pixels over 0.4 s (pose or scene motion; no animation gate).");

            SetRenderers(currentRenderers, false);
            before = renderedFrames;
            yield return WaitForCameraFrame(before);
            if (renderedFrames <= before)
            {
                resultError = side + " camera stopped rendering for empty frame";
                yield break;
            }
            captureError = CaptureFrame(target, side + "-empty.png",
                out Color32[] emptyPixels);
            if (captureError != null)
            {
                resultError = captureError;
                yield break;
            }

            SetRenderers(sourceRenderers, true);
            before = renderedFrames;
            yield return WaitForCameraFrame(before);
            if (renderedFrames <= before)
            {
                resultError = side + " camera stopped rendering for static GLB frame";
                yield break;
            }
            captureError = CaptureFrame(target, side + "-static-glb.png",
                out Color32[] staticPixels);
            if (captureError != null)
            {
                resultError = captureError;
                yield break;
            }

            int spawnedDifference = CountChangedPixels(spawnedPixels, emptyPixels);
            int staticDifference = CountChangedPixels(staticPixels, emptyPixels);
            Debug.Log("CS2 Viewer: " + side + " visible pixel delta: spawned=" +
                spawnedDifference + " staticGLB=" + staticDifference +
                " (threshold=" + MinimumChangedPixels + ").");
            if (staticDifference < MinimumChangedPixels)
                resultError = side + " static GLB is not visible in the world camera (" +
                    staticDifference + " changed pixels)";
            else if (spawnedDifference < MinimumChangedPixels)
                resultError = side + " spawned bot model is not visible, while its static " +
                    "GLB is (spawned=" + spawnedDifference + ", static=" +
                    staticDifference + " changed pixels)";
        }
        finally
        {
            camera.targetTexture = previousTarget;
            captureCamera = null;
            captureBody = null;
            for (int j = 0; j < currentRenderers.Length; j++)
                if (currentRenderers[j] != null) currentRenderers[j].enabled = currentEnabled[j];
            if (source != null)
            {
                source.SetActive(false);
                Destroy(source);
            }
            if (target != null)
            {
                target.Release();
                Destroy(target);
            }
        }
    }

    private static bool VerifyRiggedAnimation(Cs2Bot bot, string side,
        out string failure)
    {
        failure = null;
        Transform model = bot.transform.Find("Agent model");
        if (model == null ||
            model.GetComponentsInChildren<SkinnedMeshRenderer>(true).Length < 2)
        {
            failure = side + " spawned bot does not use a skinned agent model";
            return false;
        }
        string resource = side == "T" ? "Agents/Animated/Leet/animated"
            : "Agents/Animated/SAS/animated";
        AnimationClip idle = null;
        AnimationClip walk = null;
        foreach (AnimationClip clip in Resources.LoadAll<AnimationClip>(resource))
        {
            if (clip.name == "idle_rifle") idle = clip;
            if (clip.name == "walk_rifle") walk = clip;
        }
        if (idle == null || walk == null || walk.length < 0.1f)
        {
            failure = side + " rigged agent has no usable idle/walk clips";
            return false;
        }
        Transform leg = null;
        foreach (Transform bone in model.GetComponentsInChildren<Transform>(true))
        {
            if (bone.name == "leg_upper_L")
            {
                leg = bone;
                break;
            }
        }
        if (leg == null)
        {
            failure = side + " rigged agent has no named leg_upper_L bone";
            return false;
        }
        idle.SampleAnimation(model.gameObject, 0f);
        Quaternion idleRotation = leg.localRotation;
        Vector3 idlePosition = leg.localPosition;
        bool moved = false;
        for (int i = 1; i <= 8; i++)
        {
            walk.SampleAnimation(model.gameObject, walk.length * i / 9f);
            if (Quaternion.Angle(idleRotation, leg.localRotation) > 1f ||
                Vector3.Distance(idlePosition, leg.localPosition) > 0.002f)
            {
                moved = true;
                break;
            }
        }
        idle.SampleAnimation(model.gameObject, 0f);
        if (!moved)
        {
            failure = side + " imported walk clip did not change leg_upper_L pose";
            return false;
        }
        Debug.Log("CS2 Viewer: " + side + " bot uses skinned renderers and " +
            "walk_rifle changes leg_upper_L pose.");
        return true;
    }

    private static bool VerifyUprightBounds(Renderer[] animated,
        Renderer[] staticModel, string side, out string failure)
    {
        failure = null;
        Bounds animatedBounds = animated[0].bounds;
        Bounds staticBounds = staticModel[0].bounds;
        for (int i = 1; i < animated.Length; i++)
            animatedBounds.Encapsulate(animated[i].bounds);
        for (int i = 1; i < staticModel.Length; i++)
            staticBounds.Encapsulate(staticModel[i].bounds);
        float heightRatio = animatedBounds.size.y / staticBounds.size.y;
        float verticalOffset = Mathf.Abs(animatedBounds.center.y - staticBounds.center.y);
        if (heightRatio < 0.72f || heightRatio > 1.4f ||
            verticalOffset > 0.5f ||
            animatedBounds.size.y < animatedBounds.size.x * 1.15f)
        {
            failure = side + " animated bot pose is not upright beside its static GLB: " +
                "animated=" + animatedBounds + " static=" + staticBounds +
                " heightRatio=" + heightRatio.ToString("0.00") +
                " centerYOffset=" + verticalOffset.ToString("0.00");
            return false;
        }
        Debug.Log("CS2 Viewer: " + side + " animated bot bounds are upright; " +
            "height ratio to static GLB=" + heightRatio.ToString("0.00") + ".");
        return true;
    }

    private static bool VerifyHeldWeapon(Cs2Bot bot, Camera camera,
        string side, out string failure)
    {
        failure = null;
        Transform model = bot.transform.Find("Agent model");
        Transform socket = null;
        Transform held = null;
        if (model != null)
        {
            foreach (Transform child in model.GetComponentsInChildren<Transform>(true))
            {
                if (child.name == "wpn") socket = child;
                if (child.name == "Held weapon") held = child;
            }
        }
        Cs2WeaponCatalog.WeaponInfo loadout;
        if (!Cs2WeaponCatalog.TryGet(bot.WeaponId, out loadout) ||
            Resources.Load<GameObject>("Viewmodels/" + loadout.ResourceKey +
                "/weapon/weapon") == null || socket == null || held == null ||
            held.parent != socket)
        {
            failure = side + " bot is missing the held model for " + bot.WeaponId +
                " on its animated wpn socket";
            return false;
        }
        Renderer[] renderers = held.GetComponentsInChildren<Renderer>(true);
        bool visible = false;
        Bounds bounds = new Bounds();
        int count = 0;
        Plane[] planes = GeometryUtility.CalculateFrustumPlanes(camera);
        foreach (Renderer renderer in renderers)
        {
            if (!renderer.gameObject.activeInHierarchy || !renderer.enabled ||
                renderer.gameObject.layer != 0) continue;
            if (count++ == 0) bounds = renderer.bounds;
            else bounds.Encapsulate(renderer.bounds);
            if (GeometryUtility.TestPlanesAABB(planes, renderer.bounds))
                visible = true;
        }
        Vector3 chest = bot.transform.position + Vector3.up * 1.3f;
        if (count == 0 || !visible || Vector3.Distance(bounds.center, chest) > 1.6f)
        {
            failure = side + " held weapon is not visible near the bot's hands: " +
                "renderers=" + count + " frustum=" + visible +
                " bounds=" + bounds + " chest=" + chest;
            return false;
        }
        Debug.Log("CS2 Viewer: " + side + " bot holds " + bot.WeaponId +
            " on animated wpn socket; renderer count=" + count +
            " bounds=" + bounds + ".");
        return true;
    }

    private static bool VerifyRapidWeaponSwitch(Cs2Bot bot, out string failure)
    {
        string initialWeapon = bot.WeaponId;
        string[] sequence =
            { "weapon_knife", "weapon_ak47", "weapon_glock",
              "weapon_elite", initialWeapon };
        for (int i = 0; i < sequence.Length; i++)
        {
            bot.SetPresentedWeapon(sequence[i]);
            if (!VerifySingleHeldWeapon(bot, sequence[i], out failure))
                return false;
        }
        Debug.Log("CS2 Viewer: " + bot.Body.Team +
            " rapid knife/AK/Glock/Elite switching kept exactly one held weapon.");
        failure = null;
        return true;
    }

    private static bool VerifyLiveShotAheadOfSnapshots(Cs2Bot bot,
        out string failure)
    {
        bot.SetPresentedWeapon("weapon_m4a1");
        bot.PresentLanPose(Vector3.zero, bot.transform.eulerAngles.y, 0f,
            false, false, Time.time, false);
        bot.PresentLanAction(Cs2WorldAction.Reload, 1, 0.05f);
        bot.PresentLanShot(2);
        bot.PresentLanBufferedWeapon("weapon_glock", 1);
        bot.PresentLanAction(Cs2WorldAction.Reload, 1, 0.1f);
        bot.RefreshWorldPoseForImmediateEffect();
        if (!VerifySingleHeldWeapon(bot, "weapon_m4a1", out failure) ||
            bot.WorldAnimation.ActionClipName != "shoot_m4a1" ||
            bot.WorldAnimation.ActionWeight < 0.5f)
        {
            if (failure == null)
                failure = "Shot FX sampled idle pose or an old reload snapshot";
            return false;
        }
        // A second live round must stay ahead of the first round's delayed
        // Fire snapshot, then hand off to its own matching action sequence.
        bot.PresentLanShot(3);
        bot.PresentLanBufferedWeapon("weapon_glock", 2);
        bot.PresentLanAction(Cs2WorldAction.Fire, 2, 0.09f);
        bot.RefreshWorldPoseForImmediateEffect();
        if (!VerifySingleHeldWeapon(bot, "weapon_m4a1", out failure) ||
            bot.WorldAnimation.ActionClipName != "shoot_m4a1")
        {
            if (failure == null)
                failure = "First Fire snapshot interrupted the next live shot";
            return false;
        }
        bot.PresentLanBufferedWeapon("weapon_m4a1", 3);
        bot.PresentLanAction(Cs2WorldAction.Fire, 3, 0.075f);
        bot.RefreshWorldPoseForImmediateEffect();
        if (bot.WorldAnimation.ActionClipName != "shoot_m4a1" ||
            bot.WorldAnimation.ActionWeight < 0.5f)
        {
            failure = "Matching Fire snapshot did not preserve the shot pose";
            return false;
        }
        Debug.Log("CS2 Viewer: " + bot.Body.Team +
            " live burst shots survived delayed reload/fire snapshots.");
        failure = null;
        return true;
    }

    private static bool VerifyGrenadeReleaseAndKnifeActions(Cs2Bot bot,
        out string failure)
    {
        bot.PresentLanGrenadeRelease("weapon_hegrenade", 5);
        bot.PresentLanBufferedWeapon("weapon_m4a1", 4);
        if (bot.WeaponId != "weapon_hegrenade" ||
            !HeldWeaponActive(bot, false))
        {
            failure = bot.Body.Team +
                " grenade release left the hand prop visible or restored an older weapon";
            return false;
        }
        bot.PresentLanBufferedWeapon("weapon_hegrenade", 5);
        bot.PresentLanAction(Cs2WorldAction.GrenadeThrow, 5, 0.1f);
        if (!HeldWeaponActive(bot, false))
        {
            failure = bot.Body.Team +
                " matching delayed grenade snapshot restored the thrown prop";
            return false;
        }
        // Two flashbangs can have the same weapon ID. The next draw still
        // needs to show the second grenade after the first projectile leaves.
        bot.PresentLanBufferedWeapon("weapon_hegrenade", 6);
        bot.PresentLanAction(Cs2WorldAction.Equip, 6, 0.05f);
        if (!HeldWeaponActive(bot, true))
        {
            failure = bot.Body.Team +
                " later same-ID grenade equip did not restore its hand prop";
            return false;
        }

        bot.SetPresentedWeapon("weapon_knife");
        bot.PresentLanAction(Cs2WorldAction.KnifeAttack, 7, 0.08f);
        bot.RefreshWorldPoseForImmediateEffect();
        if (bot.WorldAnimation.ActionClipName != "frontswing_knife")
        {
            failure = bot.Body.Team + " primary knife did not play frontswing";
            return false;
        }
        bot.PresentLanAction(Cs2WorldAction.KnifeHeavyAttack, 8, 0.08f);
        bot.RefreshWorldPoseForImmediateEffect();
        if (bot.WorldAnimation.ActionClipName != "frontstab_knife")
        {
            failure = bot.Body.Team + " heavy knife did not play frontstab";
            return false;
        }
        bot.PresentLanMeleeAttack(Cs2WorldAction.KnifeHeavyAttack, 9);
        bot.PresentLanAction(Cs2WorldAction.KnifeAttack, 8, 0.2f);
        bot.RefreshWorldPoseForImmediateEffect();
        if (bot.WorldAnimation.ActionClipName != "frontstab_knife" ||
            bot.WorldAnimation.ActionWeight < 0.5f)
        {
            failure = bot.Body.Team +
                " live heavy knife effect was replaced by an older light snapshot";
            return false;
        }
        bot.PresentLanAction(Cs2WorldAction.KnifeHeavyAttack, 9, 0.05f);
        bot.RefreshWorldPoseForImmediateEffect();
        if (bot.WorldAnimation.ActionClipName != "frontstab_knife")
        {
            failure = bot.Body.Team +
                " matching heavy knife snapshot did not retain its pose";
            return false;
        }
        Debug.Log("CS2 Viewer: " + bot.Body.Team +
            " grenade release and knife light/heavy actions passed.");
        failure = null;
        return true;
    }

    private static bool HeldWeaponActive(Cs2Bot bot, bool expected)
    {
        Transform model = bot.transform.Find("Agent model");
        if (model == null) return false;
        foreach (Transform bone in model.GetComponentsInChildren<Transform>(true))
            if (bone.name == "wpn")
                for (int i = 0; i < bone.childCount; i++)
                {
                    Transform child = bone.GetChild(i);
                    if (child.name == "Held weapon")
                        return child.gameObject.activeSelf == expected;
                }
        return false;
    }

    private static bool MeasureDualBerettasGripDrift(Cs2Bot bot,
        out string failure)
    {
        failure = null;
        bot.SetPresentedWeapon("weapon_elite");
        bot.PresentLanPose(Vector3.zero, bot.transform.eulerAngles.y, 0f,
            false, false, Time.time, false);
        bot.PresentLanAction(Cs2WorldAction.None, 20, 0f);
        bot.RefreshWorldPoseForImmediateEffect();
        Transform model = bot.transform.Find("Agent model");
        Transform held = model != null ? FindNamed(model, "Held weapon") : null;
        Transform leftHand = model != null ? FindNamed(model, "hand_L") : null;
        Transform rightHand = model != null ? FindNamed(model, "hand_R") : null;
        Transform leftGrip = held != null ? FindNamed(held, "Elite left grip") : null;
        Transform rightGrip = held != null ? FindNamed(held, "Elite right grip") : null;
        Transform rightPistol = held != null ? FindNamed(held, "Elite right pistol") : null;
        Transform muzzle = bot.MuzzleTransform;
        if (held == null || leftHand == null || rightHand == null ||
            leftGrip == null || rightGrip == null || rightPistol == null ||
            muzzle == null || !muzzle.IsChildOf(rightPistol))
        {
            failure = "Dual Berettas grip, hand, or pistol muzzle is missing";
            return false;
        }
        Vector3 leftAtIdle = leftHand.InverseTransformPoint(leftGrip.position);
        Vector3 rightAtIdle = rightHand.InverseTransformPoint(rightGrip.position);
        float leftDrift = 0f;
        float rightDrift = 0f;
        Cs2WorldAction[] actions =
            { Cs2WorldAction.Fire, Cs2WorldAction.Reload };
        float[] times = { 0.02f, 0.08f, 0.16f, 0.32f };
        for (int action = 0; action < actions.Length; action++)
        {
            for (int sample = 0; sample < times.Length; sample++)
            {
                bot.PresentLanAction(actions[action], (uint)(21 + action),
                    times[sample]);
                bot.RefreshWorldPoseForImmediateEffect();
                leftDrift = Mathf.Max(leftDrift, Vector3.Distance(leftAtIdle,
                    leftHand.InverseTransformPoint(leftGrip.position)));
                rightDrift = Mathf.Max(rightDrift, Vector3.Distance(rightAtIdle,
                    rightHand.InverseTransformPoint(rightGrip.position)));
            }
        }
        Debug.Log("CS2 Viewer: " + bot.Body.Team +
            " Dual Berettas grip drift across fire/reload: left=" +
            leftDrift.ToString("0.000") + "m right=" +
            rightDrift.ToString("0.000") + "m; idle grip distances left=" +
            leftAtIdle.magnitude.ToString("0.000") + "m right=" +
            rightAtIdle.magnitude.ToString("0.000") + "m.");
        if (leftAtIdle.magnitude > 0.03f ||
            rightAtIdle.magnitude > 0.03f ||
            leftDrift > 0.03f || rightDrift > 0.03f)
        {
            failure = bot.Body.Team + " Dual Berettas missed or drifted away " +
                "from an animated hand";
            return false;
        }
        return true;
    }

    private static bool VerifyLanCrouchHitboxes(Cs2Bot bot,
        out string failure)
    {
        failure = null;
        CapsuleCollider body = bot.transform.Find("Body")?.GetComponent<CapsuleCollider>();
        SphereCollider head = bot.transform.Find("Head")?.GetComponent<SphereCollider>();
        CharacterController movement = bot.GetComponent<CharacterController>();
        if (body == null || head == null || movement == null)
        {
            failure = bot.Body.Team + " LAN body/head hitboxes are missing";
            return false;
        }
        bot.PresentLanPose(Vector3.zero, bot.transform.eulerAngles.y, 0f,
            false, false, Time.time, false);
        float standingHead = head.transform.localPosition.y;
        float standingBodyHeight = body.height;
        bot.PresentLanPose(Vector3.zero, bot.transform.eulerAngles.y, 0f,
            true, false, Time.time, false);
        float expectedCrouchHeight = 54f * FirstPersonViewer.MetersPerSourceUnit;
        if (Mathf.Abs(movement.height - expectedCrouchHeight) > 0.01f ||
            Mathf.Abs(body.height - standingBodyHeight * 0.75f) > 0.01f ||
            Mathf.Abs(head.transform.localPosition.y -
                (expectedCrouchHeight - head.radius)) > 0.01f ||
            head.transform.localPosition.y >= standingHead - 0.25f)
        {
            failure = bot.Body.Team + " crouched model retained standing hitboxes";
            return false;
        }
        bot.PresentLanPose(Vector3.zero, bot.transform.eulerAngles.y, 0f,
            false, false, Time.time, false);
        if (Mathf.Abs(body.height - standingBodyHeight) > 0.01f ||
            Mathf.Abs(head.transform.localPosition.y - standingHead) > 0.01f)
        {
            failure = bot.Body.Team + " standing pose failed to restore hitboxes";
            return false;
        }
        Debug.Log("CS2 Viewer: " + bot.Body.Team +
            " LAN standing/crouch hitboxes follow the presented stance.");
        return true;
    }

    private static Transform FindNamed(Transform root, string name)
    {
        foreach (Transform candidate in root.GetComponentsInChildren<Transform>(true))
            if (candidate.name == name) return candidate;
        return null;
    }

    private static bool VerifySingleHeldWeapon(Cs2Bot bot, string expectedWeapon,
        out string failure)
    {
        failure = null;
        if (bot.WeaponId != expectedWeapon)
        {
            failure = "Weapon switch did not retain " + expectedWeapon +
                " as the active presentation";
            return false;
        }
        Transform model = bot.transform.Find("Agent model");
        Transform socket = null;
        if (model != null)
            foreach (Transform bone in model.GetComponentsInChildren<Transform>(true))
                if (bone.name == "wpn") { socket = bone; break; }
        if (socket == null)
        {
            failure = "Weapon switch has no animated wpn socket";
            return false;
        }
        int heldCount = 0;
        Transform activeHeld = null;
        for (int i = 0; i < socket.childCount; i++)
        {
            Transform child = socket.GetChild(i);
            if (child.name != "Held weapon") continue;
            heldCount++;
            if (child.gameObject.activeInHierarchy) activeHeld = child;
        }
        if (heldCount != 1 || activeHeld == null)
        {
            failure = expectedWeapon + " left " + heldCount +
                " held models on the hand socket";
            return false;
        }
        Cs2WeaponCatalog.WeaponInfo info;
        if (!Cs2WeaponCatalog.TryGet(expectedWeapon, out info) ||
            Resources.Load<GameObject>("Viewmodels/" + info.ResourceKey +
                "/weapon/weapon") == null)
        {
            failure = "Weapon switch lacks a model for " + expectedWeapon;
            return false;
        }
        return true;
    }

    private IEnumerator WaitForCameraFrame(int previousCount)
    {
        float deadline = Time.realtimeSinceStartup + 6f;
        while (renderedFrames <= previousCount && Time.realtimeSinceStartup < deadline)
            yield return null;
        // The render callback can precede SRP context submission; read back on
        // the next frame after its commands have reached the graphics device.
        if (renderedFrames > previousCount) yield return null;
    }

    private static string CaptureFrame(RenderTexture target, string filename,
        out Color32[] pixels)
    {
        pixels = null;
        Texture2D image = null;
        RenderTexture previous = RenderTexture.active;
        try
        {
            RenderTexture.active = target;
            image = new Texture2D(CaptureSize, CaptureSize, TextureFormat.RGB24, false);
            image.ReadPixels(new Rect(0, 0, CaptureSize, CaptureSize), 0, 0, false);
            image.Apply(false, false);
            pixels = image.GetPixels32();
            Directory.CreateDirectory(CaptureDirectory());
            File.WriteAllBytes(Path.Combine(CaptureDirectory(), filename), image.EncodeToPNG());
            return null;
        }
        catch (Exception error)
        {
            return "pixel capture failed for " + filename + ": " + error.Message;
        }
        finally
        {
            RenderTexture.active = previous;
            if (image != null) Destroy(image);
        }
    }

    private static string CaptureDirectory()
    {
        return Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "Temp",
            "bot-visual-probe"));
    }

    private static int CountChangedPixels(Color32[] a, Color32[] b)
    {
        if (a == null || b == null || a.Length != b.Length) return 0;
        int changed = 0;
        for (int i = 0; i < a.Length; i++)
        {
            int delta = Mathf.Abs(a[i].r - b[i].r) +
                Mathf.Abs(a[i].g - b[i].g) + Mathf.Abs(a[i].b - b[i].b);
            if (delta >= 24) changed++;
        }
        return changed;
    }

    private static void SetRenderers(Renderer[] renderers, bool enabled)
    {
        if (renderers == null) return;
        for (int i = 0; i < renderers.Length; i++)
            if (renderers[i] != null) renderers[i].enabled = enabled;
    }

    private static void LogRenderers(string label, Renderer[] renderers, Camera camera)
    {
        StringBuilder details = new StringBuilder("CS2 Viewer: ").Append(label)
            .Append(" renderer count=").Append(renderers.Length);
        Plane[] planes = GeometryUtility.CalculateFrustumPlanes(camera);
        for (int i = 0; i < renderers.Length; i++)
        {
            Renderer renderer = renderers[i];
            if (renderer == null) continue;
            Mesh mesh = renderer is SkinnedMeshRenderer skinned ? skinned.sharedMesh :
                renderer.GetComponent<MeshFilter>()?.sharedMesh;
            details.Append("\n  ").Append(renderer.name).Append(" ")
                .Append(renderer.GetType().Name).Append(" active=")
                .Append(renderer.gameObject.activeInHierarchy).Append(" enabled=")
                .Append(renderer.enabled).Append(" layer=").Append(renderer.gameObject.layer)
                .Append(" cameraLayer=")
                .Append((camera.cullingMask & (1 << renderer.gameObject.layer)) != 0)
                .Append(" frustum=")
                .Append(GeometryUtility.TestPlanesAABB(planes, renderer.bounds))
                .Append(" vertices=").Append(mesh == null ? 0 : mesh.vertexCount)
                .Append(" bounds=").Append(renderer.bounds.ToString("F2"));
            Material[] materials = renderer.sharedMaterials;
            for (int j = 0; j < materials.Length; j++)
            {
                Material material = materials[j];
                details.Append(" material[").Append(j).Append("]=")
                    .Append(material == null ? "null" : material.name)
                    .Append(" shader=")
                    .Append(material == null || material.shader == null ? "null" :
                        material.shader.name)
                    .Append(" supported=")
                    .Append(material != null && material.shader != null &&
                        material.shader.isSupported);
            }
        }
        Debug.Log(details.ToString());
    }

    private static void LogAnimations(string side, Cs2Bot bot)
    {
        Animator[] animators = bot.GetComponentsInChildren<Animator>(true);
        Animation[] legacy = bot.GetComponentsInChildren<Animation>(true);
        int enabled = 0;
        for (int i = 0; i < animators.Length; i++)
            if (animators[i].isActiveAndEnabled) enabled++;
        for (int i = 0; i < legacy.Length; i++)
            if (legacy[i].isActiveAndEnabled) enabled++;
        Debug.Log("CS2 Viewer: " + side + " animation components: Animator=" +
            animators.Length + " Animation=" + legacy.Length + " enabled=" + enabled +
            (animators.Length + legacy.Length == 0 ?
                " (current model has no Unity animation components)" : ""));
    }

    private static void Fail(string reason)
    {
        Debug.LogError("CS2 Viewer: bot visual play probe failed: " + reason + ".");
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
