using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Checks the complete world-weapon presentation chain, including the
/// independent Source 2 weapon pivot and the moving hand skeleton. Run with
/// -executeMethod Cs2WorldWeaponAlignmentProbe.Verify in batch mode.
/// </summary>
public static class Cs2WorldWeaponAlignmentProbe
{
    private static readonly string[] Agents = { "Leet", "SAS" };
    private static readonly string[] Weapons =
        { "weapon_ak47", "weapon_glock", "weapon_hegrenade" };
    private static readonly string[] EquipTimingWeapons =
        { "weapon_m4a1", "weapon_ak47" };
    private static readonly string[] FireMotionWeapons =
        { "weapon_m4a1", "weapon_ak47", "weapon_glock" };
    private static readonly string[] WeaponsWithoutCrouchHold =
        { "weapon_m4a1", "weapon_awp", "weapon_deagle" };
    private static readonly float[] EquipTimingSeconds =
        { 0.056f, 0.15f, 0.25f };
    private const float MaximumGripError = 0.04f;
    private const float MaximumGripAngleError = 12f;
    private const float MaximumMarkerGap = 0.16f;

    private struct HandSocketPose
    {
        public Vector3 Position;
        public Quaternion Rotation;
    }

    [MenuItem("Tools/CS2 Viewer/Verify World Weapon Alignment")]
    public static void Verify()
    {
        try
        {
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            List<string> failures = new List<string>();
            int checkedPoses = 0;
            foreach (string agent in Agents)
            {
                foreach (string weapon in Weapons)
                {
                    checkedPoses += VerifyWeapon(agent, weapon, failures);
                    // Cs2Bot.Awake is not invoked by AddComponent in edit
                    // mode. The play probe covers its LateUpdate path.
                    if (Application.isPlaying)
                        checkedPoses += VerifyBotAttachmentPath(agent,
                            weapon, failures);
                }
                foreach (string weapon in EquipTimingWeapons)
                    checkedPoses += VerifyEquipTiming(agent, weapon,
                        failures);
                foreach (string weapon in FireMotionWeapons)
                    checkedPoses += VerifyFireMotion(agent, weapon,
                        failures);
                foreach (string weapon in WeaponsWithoutCrouchHold)
                    checkedPoses += VerifyCrouchedWeaponHold(agent, weapon,
                        failures);
            }

            if (failures.Count > 0)
                throw new InvalidOperationException(
                    "World weapon alignment failed " + failures.Count +
                    " of " + checkedPoses + " poses:\n" +
                    string.Join("\n", failures.ToArray()));
            Debug.Log("CS2 Viewer: world weapon alignment passed " +
                checkedPoses + " poses on Leet and SAS with AK-47, Glock-18, " +
                "HE grenade, M4/AWP/Deagle crouch holds, M4/AK equip timing, " +
                "and firearm recoil.");
            if (Application.isBatchMode) EditorApplication.Exit(0);
        }
        catch (Exception error)
        {
            Debug.LogException(error);
            if (Application.isBatchMode) EditorApplication.Exit(1);
            else throw;
        }
    }

    private static int VerifyWeapon(string agent, string weaponId,
        List<string> failures)
    {
        string resource = "Agents/Animated/" + agent + "/animated";
        GameObject prefab = Resources.Load<GameObject>(resource);
        Require(prefab != null, "Missing animated agent " + resource);
        Dictionary<string, AnimationClip> clips =
            Cs2ThirdPersonAnimationProbe.ClipDictionary(
                Resources.LoadAll<AnimationClip>(resource));
        GameObject avatar = new GameObject(agent + " " + weaponId + " alignment");
        try
        {
            GameObject instance = UnityEngine.Object.Instantiate(
                prefab, avatar.transform, false);
            instance.transform.localScale = Vector3.one * 0.92f;
            Transform model = instance.transform;
            Transform socket = Cs2ThirdPersonAnimationProbe.FindBone(model, "wpn");
            Transform grip = Cs2ThirdPersonAnimationProbe.FindBone(model, "hand_R");
            Require(socket != null && grip != null,
                agent + " has no wpn socket or right hand");

            // Runtime builds the controller before attaching the weapon. The
            // controller must sample only agent bones, never weapon children.
            Cs2WorldAnimation controller = new Cs2WorldAnimation(model, clips);
            Cs2WeaponCatalog.WeaponInfo definition;
            Require(Cs2WeaponCatalog.TryGet(weaponId, out definition),
                "Missing weapon catalog entry " + weaponId);
            bool pistol = definition.Slot ==
                FirstPersonViewmodel.WeaponSlot.Secondary;
            controller.SetWeapon(weaponId, pistol, definition.ReloadSeconds);
            GameObject held = Cs2ThirdPersonAnimationProbe.AttachWeapon(
                model, weaponId);
            Transform mount = Cs2ThirdPersonAnimationProbe.FindBone(
                held.transform, "weapon");
            Require(mount != null, weaponId + " has no weapon mount");
            Renderer[] renderers = held.GetComponentsInChildren<Renderer>(true);
            Require(renderers.Length > 0, weaponId + " has no visible renderer");

            int count = 0;
            count += CheckPose(agent, weaponId, "idle", controller, model,
                clips, grip, socket, mount, renderers, Vector3.zero, false,
                0f, 0f, Cs2WorldAction.None, 0, failures);
            count += CheckPose(agent, weaponId, "forward walk", controller,
                model, clips, grip, socket, mount, renderers,
                Vector3.forward * 1.8f, false, 0f, 0f,
                Cs2WorldAction.None, 20, failures);
            count += CheckPose(agent, weaponId, "side walk", controller,
                model, clips, grip, socket, mount, renderers,
                Vector3.right * 1.8f, false, 0f, 0f,
                Cs2WorldAction.None, 20, failures);
            count += CheckPose(agent, weaponId, "crouch idle", controller,
                model, clips, grip, socket, mount, renderers,
                Vector3.zero, true, 0f, 0f,
                Cs2WorldAction.None, 20, failures);
            count += CheckPose(agent, weaponId, "crouch walk", controller,
                model, clips, grip, socket, mount, renderers,
                Vector3.forward * 1.8f, true, 0f, 0f,
                Cs2WorldAction.None, 20, failures);
            count += CheckPose(agent, weaponId, "aim right/up", controller,
                model, clips, grip, socket, mount, renderers,
                Vector3.zero, false, 30f, -25f,
                Cs2WorldAction.None, 0, failures);
            count += CheckPose(agent, weaponId, "aim left/down", controller,
                model, clips, grip, socket, mount, renderers,
                Vector3.zero, false, -30f, 25f,
                Cs2WorldAction.None, 0, failures);

            if (definition.Slot == FirstPersonViewmodel.WeaponSlot.Grenade)
            {
                count += CheckPose(agent, weaponId, "prime", controller,
                    model, clips, grip, socket, mount, renderers,
                    Vector3.forward * 1.8f, false, 0f, 0f,
                    Cs2WorldAction.GrenadePrime, 20, failures);
                count += CheckPose(agent, weaponId, "throw", controller,
                    model, clips, grip, socket, mount, renderers,
                    Vector3.forward * 1.8f, false, 0f, 0f,
                    Cs2WorldAction.GrenadeThrow, 20, failures);
            }
            else
            {
                count += CheckPose(agent, weaponId, "fire", controller,
                    model, clips, grip, socket, mount, renderers,
                    Vector3.zero, false, 0f, 0f,
                    Cs2WorldAction.Fire, 0, failures);
                count += CheckPose(agent, weaponId, "crouch fire", controller,
                    model, clips, grip, socket, mount, renderers,
                    Vector3.zero, true, 0f, 0f,
                    Cs2WorldAction.Fire, 20, failures);
                count += CheckPose(agent, weaponId, "moving fire", controller,
                    model, clips, grip, socket, mount, renderers,
                    Vector3.forward * 1.8f, false, 0f, 0f,
                    Cs2WorldAction.Fire, 20, failures);
                count += CheckPose(agent, weaponId, "moving reload", controller,
                    model, clips, grip, socket, mount, renderers,
                    Vector3.forward * 1.8f, false, 0f, 0f,
                    Cs2WorldAction.Reload, 20, failures);
                count += CheckPose(agent, weaponId, "crouch reload", controller,
                    model, clips, grip, socket, mount, renderers,
                    Vector3.zero, true, 0f, 0f,
                    Cs2WorldAction.Reload, 20, failures);
                count += CheckPose(agent, weaponId, "equip", controller,
                    model, clips, grip, socket, mount, renderers,
                    Vector3.zero, false, 0f, 0f,
                    Cs2WorldAction.Equip, 0, failures);
                count += CheckPose(agent, weaponId, "moving equip", controller,
                    model, clips, grip, socket, mount, renderers,
                    Vector3.forward * 1.8f, false, 0f, 0f,
                    Cs2WorldAction.Equip, 20, failures);
            }
            count += CheckStanceTransition(agent, weaponId, controller,
                model, grip, socket, mount, Cs2WorldAction.None, failures);
            if (definition.Slot == FirstPersonViewmodel.WeaponSlot.Grenade)
                count += CheckStanceTransition(agent, weaponId, controller,
                    model, grip, socket, mount,
                    Cs2WorldAction.GrenadePrime, failures);
            else
            {
                count += CheckStanceTransition(agent, weaponId, controller,
                    model, grip, socket, mount,
                    Cs2WorldAction.Fire, failures);
                count += CheckStanceTransition(agent, weaponId, controller,
                    model, grip, socket, mount,
                    Cs2WorldAction.Reload, failures);
            }
            return count;
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(avatar);
        }
    }

    private static int VerifyCrouchedWeaponHold(string agent,
        string weaponId, List<string> failures)
    {
        string resource = "Agents/Animated/" + agent + "/animated";
        GameObject prefab = Resources.Load<GameObject>(resource);
        Require(prefab != null, "Missing animated agent " + resource);
        Dictionary<string, AnimationClip> clips =
            Cs2ThirdPersonAnimationProbe.ClipDictionary(
                Resources.LoadAll<AnimationClip>(resource));
        GameObject avatar = new GameObject(agent + " " + weaponId +
            " crouch hold alignment");
        try
        {
            GameObject instance = UnityEngine.Object.Instantiate(
                prefab, avatar.transform, false);
            instance.transform.localScale = Vector3.one * 0.92f;
            Transform model = instance.transform;
            Transform socket = Cs2ThirdPersonAnimationProbe.FindBone(model,
                "wpn");
            Transform grip = Cs2ThirdPersonAnimationProbe.FindBone(model,
                "hand_R");
            Require(socket != null && grip != null,
                agent + " " + weaponId + " lacks a socket or right hand");
            Cs2WeaponCatalog.WeaponInfo definition;
            Require(Cs2WeaponCatalog.TryGet(weaponId, out definition),
                "Missing weapon catalog entry " + weaponId);
            string expectedHold = "idle_" + definition.ResourceKey;
            Require(clips.ContainsKey(expectedHold),
                agent + " " + weaponId + " lacks " + expectedHold);
            Cs2WorldAnimation controller = new Cs2WorldAnimation(model, clips);
            controller.SetWeapon(weaponId,
                definition.Slot == FirstPersonViewmodel.WeaponSlot.Secondary,
                definition.ReloadSeconds);
            GameObject held = Cs2ThirdPersonAnimationProbe.AttachWeapon(
                model, weaponId);
            Transform mount = Cs2ThirdPersonAnimationProbe.FindBone(
                held.transform, "weapon");
            Require(mount != null, weaponId + " has no weapon mount");
            Renderer[] renderers = held.GetComponentsInChildren<Renderer>(true);
            Require(renderers.Length > 0,
                weaponId + " has no visible renderer");

            int count = 0;
            Vector3[] velocities = { Vector3.zero, Vector3.forward * 1.8f };
            foreach (Vector3 velocity in velocities)
            {
                string label = velocity.sqrMagnitude > 0f
                    ? "crouch walk hold" : "crouch idle hold";
                count += CheckPose(agent, weaponId, label, controller,
                    model, clips, grip, socket, mount, renderers,
                    velocity, true, 0f, 0f, Cs2WorldAction.None, 20,
                    failures);
                Require(controller.WeaponPoseName == expectedHold &&
                    controller.WeaponHoldWeight > 0.95f,
                    agent + " " + weaponId + " " + label +
                    " lost its weapon-specific hold (source=" +
                    controller.WeaponPoseName + ", weight=" +
                    controller.WeaponHoldWeight.ToString("F3") + ")");
            }
            return count;
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(avatar);
        }
    }

    private static int CheckStanceTransition(string agent, string weaponId,
        Cs2WorldAnimation controller, Transform model, Transform grip,
        Transform socket, Transform mount, Cs2WorldAction action,
        List<string> failures)
    {
        Transform gripMarker = Cs2ThirdPersonAnimationProbe.FindBone(
            model, "ag1_hand_r");
        Require(gripMarker != null,
            agent + " " + weaponId + " transition has no grip marker");
        controller.Reset();
        Vector3 movement = Vector3.forward * 1.8f;
        for (int i = 0; i < 20; i++)
            controller.Evaluate(movement, 20f, -15f, false, false,
                Cs2WorldAction.None, 0f, 0.05f);

        float duration = controller.ActionDuration(action);
        float maxMarkerGap = 0f;
        float maxMountError = 0f;
        float maxMountAngle = 0f;
        int sourceSwitches = 0;
        string previousActionClip = null;
        for (int frame = 0; frame < 8; frame++)
        {
            bool crouched = frame < 4;
            float elapsed = 0f;
            if (action == Cs2WorldAction.GrenadePrime)
                elapsed = 0.09f + frame * 0.04f;
            else if (action == Cs2WorldAction.Reload)
                elapsed = duration * 0.45f;
            else if (action == Cs2WorldAction.Fire)
                elapsed = frame < 4
                    ? 0.012f + frame * 0.02f
                    : duration - (0.09f - (frame - 4) * 0.025f);
            controller.Evaluate(movement, 20f, -15f, crouched, false,
                action, elapsed, 0.05f);
            float markerGap = Vector3.Distance(gripMarker.position,
                grip.position);
            float mountError = Vector3.Distance(socket.position,
                mount.position);
            float mountAngle = Quaternion.Angle(socket.rotation,
                mount.rotation);
            maxMarkerGap = Mathf.Max(maxMarkerGap, markerGap);
            maxMountError = Mathf.Max(maxMountError, mountError);
            maxMountAngle = Mathf.Max(maxMountAngle, mountAngle);
            if (frame > 0 && previousActionClip != controller.ActionClipName)
                sourceSwitches++;
            previousActionClip = controller.ActionClipName;
            if (!Finite(gripMarker.position) ||
                markerGap > MaximumMarkerGap || mountError > 0.002f ||
                mountAngle > 0.2f)
                failures.Add(agent + " " + weaponId + " " + action +
                    " crouch transition frame " + frame +
                    " stance=" + controller.CrouchWeight.ToString("F2") +
                    " actionWeight=" +
                    controller.ActionWeight.ToString("F2") +
                    " clip=" + controller.ActionClipName +
                    " grip-marker gap=" + markerGap.ToString("F3") +
                    " m, mount=" + mountError.ToString("F5") + " m/" +
                    mountAngle.ToString("F2") + " deg");
        }
        Debug.Log("CS2 Viewer: " + agent + " " + weaponId + " " +
            action + " moving crouch/uncrouch transition: max grip-marker=" +
            maxMarkerGap.ToString("F3") + " m, max mount=" +
            maxMountError.ToString("F5") + " m/" +
            maxMountAngle.ToString("F2") + " deg, action clip switches=" +
            sourceSwitches + ".");
        return 8;
    }

    private static int VerifyEquipTiming(string agent, string weaponId,
        List<string> failures)
    {
        string resource = "Agents/Animated/" + agent + "/animated";
        GameObject prefab = Resources.Load<GameObject>(resource);
        Require(prefab != null, "Missing animated agent " + resource);
        Dictionary<string, AnimationClip> clips =
            Cs2ThirdPersonAnimationProbe.ClipDictionary(
                Resources.LoadAll<AnimationClip>(resource));
        GameObject avatar = new GameObject(agent + " " + weaponId +
            " equip timing");
        try
        {
            GameObject instance = UnityEngine.Object.Instantiate(
                prefab, avatar.transform, false);
            instance.transform.localScale = Vector3.one * 0.92f;
            Transform model = instance.transform;
            Transform socket = Cs2ThirdPersonAnimationProbe.FindBone(
                model, "wpn");
            Transform hand = Cs2ThirdPersonAnimationProbe.FindBone(
                model, "hand_R");
            Require(socket != null && hand != null,
                agent + " equip timing has no socket or right hand");
            Cs2WorldAnimation controller = new Cs2WorldAnimation(model, clips);
            controller.SetWeapon("weapon_usp_silencer", true, 2f);
            controller.Reset();
            for (int i = 0; i < 12; i++)
                controller.Evaluate(Vector3.zero, 0f, 0f, false, false,
                    Cs2WorldAction.None, 0f, 0.05f);
            Cs2WeaponCatalog.WeaponInfo definition;
            Require(Cs2WeaponCatalog.TryGet(weaponId, out definition),
                "Missing weapon catalog entry " + weaponId);
            controller.SetWeapon(weaponId, false, definition.ReloadSeconds);
            GameObject held = Cs2ThirdPersonAnimationProbe.AttachWeapon(
                model, weaponId);
            Transform mount = Cs2ThirdPersonAnimationProbe.FindBone(
                held.transform, "weapon");
            Transform gripMarker = Cs2ThirdPersonAnimationProbe.FindBone(
                held.transform, "ag1_hand_r");
            Renderer[] renderers = held.GetComponentsInChildren<Renderer>(true);
            Require(mount != null && gripMarker != null &&
                renderers.Length > 0,
                agent + " " + weaponId +
                " equip timing has no mount, grip marker, or mesh");

            // Rotate the parent between evaluations so the base includes the
            // same 45-degree turn clip observed during the LAN M4 swap.
            avatar.transform.rotation = Quaternion.Euler(0f, 165f, 0f);
            float previous = 0f;
            foreach (float elapsed in EquipTimingSeconds)
            {
                controller.Evaluate(Vector3.zero, 165f, 0f, false, false,
                    Cs2WorldAction.Equip, elapsed, elapsed - previous);
                previous = elapsed;
                float markerGap = Vector3.Distance(gripMarker.position,
                    hand.position);
                float meshGap = DistanceToWeaponBounds(hand.position,
                    renderers);
                float mountGap = Vector3.Distance(mount.position,
                    socket.position);
                float mountAngle = Quaternion.Angle(mount.rotation,
                    socket.rotation);
                string result = agent + " " + weaponId + " draw at " +
                    elapsed.ToString("F3") + " s: grip-marker=" +
                    markerGap.ToString("F4") + " m, hand-to-mesh AABB=" +
                    meshGap.ToString("F4") + " m, mount=" +
                    mountGap.ToString("F5") + " m/" +
                    mountAngle.ToString("F2") + " deg, actionWeight=" +
                    controller.ActionWeight.ToString("F2") +
                    ", base=" + controller.BaseClipName +
                    ", action=" + controller.ActionClipName;
                Debug.Log("CS2 Viewer: " + result);
                // Draw may begin before the grip marker reaches the palm,
                // but the hand must remain close to the visible weapon mesh.
                if (!Finite(gripMarker.position) ||
                    mountGap > 0.002f || mountAngle > 0.2f ||
                    meshGap > 0.05f)
                    failures.Add(result);
            }
            return EquipTimingSeconds.Length;
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(avatar);
        }
    }

    private static int VerifyFireMotion(string agent, string weaponId,
        List<string> failures)
    {
        string resource = "Agents/Animated/" + agent + "/animated";
        GameObject prefab = Resources.Load<GameObject>(resource);
        Require(prefab != null, "Missing animated agent " + resource);
        Dictionary<string, AnimationClip> clips =
            Cs2ThirdPersonAnimationProbe.ClipDictionary(
                Resources.LoadAll<AnimationClip>(resource));
        GameObject avatar = new GameObject(agent + " " + weaponId +
            " fire motion");
        try
        {
            GameObject instance = UnityEngine.Object.Instantiate(
                prefab, avatar.transform, false);
            instance.transform.localScale = Vector3.one * 0.92f;
            Transform model = instance.transform;
            Transform socket = Cs2ThirdPersonAnimationProbe.FindBone(
                model, "wpn");
            Transform hand = Cs2ThirdPersonAnimationProbe.FindBone(
                model, "hand_R");
            Require(socket != null && hand != null,
                agent + " fire motion has no socket or right hand");
            Cs2WeaponCatalog.WeaponInfo definition;
            Require(Cs2WeaponCatalog.TryGet(weaponId, out definition),
                "Missing weapon catalog entry " + weaponId);
            Cs2WorldAnimation controller = new Cs2WorldAnimation(model, clips);
            controller.SetWeapon(weaponId,
                definition.Slot == FirstPersonViewmodel.WeaponSlot.Secondary,
                definition.ReloadSeconds);
            controller.Reset();
            GameObject held = Cs2ThirdPersonAnimationProbe.AttachWeapon(
                model, weaponId);
            Transform mount = Cs2ThirdPersonAnimationProbe.FindBone(
                held.transform, "weapon");
            Transform gripMarker = Cs2ThirdPersonAnimationProbe.FindBone(
                held.transform, "ag1_hand_r");
            Require(mount != null && gripMarker != null,
                agent + " " + weaponId +
                " fire motion has no mount or grip marker");
            for (int i = 0; i < 8; i++)
                controller.Evaluate(Vector3.zero, 0f, 0f, false, false,
                    Cs2WorldAction.None, 0f, 0.05f);
            Quaternion restingSocket = socket.rotation;
            Quaternion restingHand = hand.rotation;
            controller.Evaluate(Vector3.zero, 0f, 0f, false, false,
                Cs2WorldAction.Fire, 0.075f, 0.075f);
            float socketKick = Quaternion.Angle(restingSocket,
                socket.rotation);
            float handKick = Quaternion.Angle(restingHand, hand.rotation);
            float mountGap = Vector3.Distance(mount.position,
                socket.position);
            float markerGap = Vector3.Distance(gripMarker.position,
                hand.position);
            string result = agent + " " + weaponId +
                " fire at 0.075 s: socket kick=" +
                socketKick.ToString("F2") + " deg, hand kick=" +
                handKick.ToString("F2") + " deg, mount=" +
                mountGap.ToString("F5") + " m, grip-marker=" +
                markerGap.ToString("F3") + " m";
            Debug.Log("CS2 Viewer: " + result);
            if (socketKick < 4f || handKick < 4f ||
                mountGap > 0.002f || markerGap > MaximumMarkerGap)
                failures.Add(result);
            return 1;
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(avatar);
        }
    }

    private static int VerifyBotAttachmentPath(string agent, string weaponId,
        List<string> failures)
    {
        // Cs2Bot.Create/Spawn/PresentLanPose/RefreshWorldPoseForImmediateEffect
        // exercises the attachment and network presentation inputs used by
        // multiplayer. CheckPose above measures the controller combinations
        // directly; the separate play probe exercises automatic LateUpdate.
        Cs2MatchTeam team = agent == "Leet"
            ? Cs2MatchTeam.Terrorists : Cs2MatchTeam.CounterTerrorists;
        Cs2Bot bot = Cs2Bot.Create(agent + " attachment probe", team,
            weaponId, null);
        try
        {
            bot.Spawn(Vector3.zero, Quaternion.identity, team);
            Transform model = Cs2ThirdPersonAnimationProbe.FindBone(
                bot.transform, "Agent model");
            Require(model != null && bot.WorldAnimation != null,
                agent + " runtime bot has no animated model");
            Transform socket = Cs2ThirdPersonAnimationProbe.FindBone(
                model, "wpn");
            Transform grip = Cs2ThirdPersonAnimationProbe.FindBone(
                model, "hand_R");
            Transform held = Cs2ThirdPersonAnimationProbe.FindBone(
                model, "Held weapon");
            Require(socket != null && grip != null && held != null,
                agent + " runtime bot has no hand, socket, or held weapon");
            Transform mount = Cs2ThirdPersonAnimationProbe.FindBone(
                held, "weapon");
            Transform gripMarker = Cs2ThirdPersonAnimationProbe.FindBone(
                held, "ag1_hand_r");
            Require(mount != null,
                agent + " " + weaponId + " runtime bot has no weapon mount");
            Require(gripMarker != null, agent + " " + weaponId +
                " runtime bot has no grip marker");

            float sourceSpeed = 1.8f /
                FirstPersonViewer.MetersPerSourceUnit;
            bot.PresentLanPose(Vector3.forward * sourceSpeed,
                0f, 0f, false, false, 1f, false);
            bot.WorldAnimation.SnapMovementState(
                bot.PresentationVelocity, false);
            bot.RefreshWorldPoseForImmediateEffect();
            HandSocketPose actual = RelativePose(grip, socket);
            float mountError = Vector3.Distance(socket.position,
                mount.position);
            float mountAngle = Quaternion.Angle(socket.rotation,
                mount.rotation);
            float markerGap = Vector3.Distance(gripMarker.position,
                grip.position);
            string resource = "Agents/Animated/" + agent + "/animated";
            Dictionary<string, AnimationClip> clips =
                Cs2ThirdPersonAnimationProbe.ClipDictionary(
                    Resources.LoadAll<AnimationClip>(resource));
            string sourceName = bot.WorldAnimation.WeaponPoseName;
            Require(!string.IsNullOrEmpty(sourceName) &&
                clips.ContainsKey(sourceName),
                agent + " " + weaponId + " has no runtime hold clip");
            bot.WorldAnimation.Reset();
            clips[sourceName].SampleAnimation(model.gameObject, 0f);
            HandSocketPose expected = RelativePose(grip, socket);
            float gripError = Vector3.Distance(actual.Position,
                expected.Position);
            float angleError = Quaternion.Angle(actual.Rotation,
                expected.Rotation);
            string result = agent + " " + weaponId +
                " Cs2Bot LAN attachment: grip drift=" +
                gripError.ToString("F4") + " m, angle=" +
                angleError.ToString("F1") + " deg, mount=" +
                mountError.ToString("F5") + " m/" +
                mountAngle.ToString("F2") + " deg, grip-marker gap=" +
                markerGap.ToString("F3") + " m";
            Debug.Log("CS2 Viewer: " + result);
            if (!Finite(actual.Position) || !Finite(expected.Position) ||
                mountError > 0.002f || mountAngle > 0.2f ||
                gripError > MaximumGripError ||
                angleError > MaximumGripAngleError ||
                markerGap > MaximumMarkerGap)
                failures.Add(result);
            return 1;
        }
        finally
        {
            if (bot != null) UnityEngine.Object.DestroyImmediate(bot.gameObject);
        }
    }

    private static int CheckPose(string agent, string weaponId, string label,
        Cs2WorldAnimation controller, Transform model,
        Dictionary<string, AnimationClip> clips, Transform grip,
        Transform socket, Transform mount, Renderer[] renderers,
        Vector3 velocity, bool crouched, float aimYaw, float aimPitch,
        Cs2WorldAction action, int warmupFrames, List<string> failures)
    {
        controller.Reset();
        for (int i = 0; i < warmupFrames; i++)
            controller.Evaluate(velocity, 0f, 0f, crouched, false,
                Cs2WorldAction.None, 0f, 0.05f);
        float duration = controller.ActionDuration(action);
        float elapsed = action == Cs2WorldAction.GrenadePrime
            ? clips["pullpin_grenade"].length * 0.45f
            : duration * 0.45f;
        if (action == Cs2WorldAction.None) elapsed = 0f;
        controller.Evaluate(velocity, aimYaw, aimPitch, crouched, false,
            action, elapsed, warmupFrames == 0 ? 0.05f : 0f);

        string sourceName = action == Cs2WorldAction.None
            ? (crouched ? CrouchHoldClip(weaponId) : controller.WeaponPoseName)
            : controller.ActionClipName;
        Require(!string.IsNullOrEmpty(sourceName) && clips.ContainsKey(sourceName),
            agent + " " + weaponId + " " + label +
            " has no source clip");
        Transform gripMarker = Cs2ThirdPersonAnimationProbe.FindBone(
            model, "ag1_hand_r");
        Require(gripMarker != null, agent + " " + weaponId +
            " has no weapon grip marker ag1_hand_r");
        HandSocketPose actual = RelativePose(grip, socket);
        float markerGap = Vector3.Distance(gripMarker.position, grip.position);
        Vector3 actualGripWorld = grip.position;
        Vector3 actualSocketWorld = socket.position;
        Quaternion actualGripWorldRotation = grip.rotation;
        Quaternion actualSocketWorldRotation = socket.rotation;
        float mountError = Vector3.Distance(socket.position, mount.position);
        float mountAngle = Quaternion.Angle(socket.rotation, mount.rotation);
        float handToSocket = Vector3.Distance(grip.position, socket.position);
        float surfaceDistance = DistanceToWeaponBounds(
            grip.position, renderers);
        // These weapon-specific clips omit the pelvis channel. Sampling one
        // alone from bind pose puts the hand about two metres from the socket.
        // The valid reference is the same authored upper/action pose over a
        // stationary locomotion body with the same crouch and action clock.
        controller.Reset();
        for (int i = 0; i < warmupFrames; i++)
            controller.Evaluate(Vector3.zero, 0f, 0f, crouched, false,
                Cs2WorldAction.None, 0f, 0.05f);
        controller.Evaluate(Vector3.zero, 0f, 0f, crouched, false,
            action, elapsed, warmupFrames == 0 ? 0.05f : 0f);
        HandSocketPose expected = RelativePose(grip, socket);
        if (agent == "Leet" && weaponId == "weapon_ak47" &&
            label == "idle")
            Debug.Log("CS2 Viewer: AK idle transform detail: actual hand=" +
                actualGripWorld.ToString("F4") + " " +
                actualGripWorldRotation.ToString("F4") +
                ", actual socket=" + actualSocketWorld.ToString("F4") +
                " " + actualSocketWorldRotation.ToString("F4") +
                ", actual hand-local socket=" +
                actual.Position.ToString("F4") + " " +
                actual.Rotation.ToString("F4") +
                "; stationary reference hand=" + grip.position.ToString("F4") +
                " " + grip.rotation.ToString("F4") +
                ", stationary reference socket=" +
                socket.position.ToString("F4") +
                " " + socket.rotation.ToString("F4") +
                ", stationary hand-local socket=" +
                expected.Position.ToString("F4") + " " +
                expected.Rotation.ToString("F4"));
        float gripError = Vector3.Distance(actual.Position,
            expected.Position);
        float angleError = Quaternion.Angle(actual.Rotation,
            expected.Rotation);

        string result = agent + " " + weaponId + " " + label +
            " [" + sourceName + "]: grip drift=" +
            gripError.ToString("F4") + " m, angle=" +
            angleError.ToString("F1") + " deg, mount=" +
            mountError.ToString("F5") + " m/" +
            mountAngle.ToString("F2") + " deg, hand-to-socket=" +
            handToSocket.ToString("F3") + " m, grip-marker gap=" +
            markerGap.ToString("F3") + " m, hand-to-mesh AABB=" +
            surfaceDistance.ToString("F3") + " m";
        Debug.Log("CS2 Viewer: " + result);
        if (!Finite(actual.Position) || !Finite(expected.Position) ||
            mountError > 0.002f || mountAngle > 0.2f ||
            gripError > MaximumGripError ||
            angleError > MaximumGripAngleError ||
            (action != Cs2WorldAction.Equip &&
             action != Cs2WorldAction.GrenadeThrow &&
             action != Cs2WorldAction.GrenadeThrowUnderhand &&
             markerGap > MaximumMarkerGap))
            failures.Add(result);
        return 1;
    }

    private static string CrouchHoldClip(string weaponId)
    {
        if (weaponId == "weapon_ak47") return "idle_crouch_ak";
        if (weaponId == "weapon_glock") return "idle_crouch_glock";
        return "idle_crouch_rifle";
    }

    private static HandSocketPose RelativePose(Transform hand,
        Transform socket)
    {
        return new HandSocketPose
        {
            Position = hand.InverseTransformPoint(socket.position),
            Rotation = Quaternion.Inverse(hand.rotation) * socket.rotation
        };
    }

    private static float DistanceToWeaponBounds(Vector3 point,
        Renderer[] renderers)
    {
        float closest = float.PositiveInfinity;
        foreach (Renderer renderer in renderers)
        {
            if (!renderer.enabled) continue;
            closest = Mathf.Min(closest, Vector3.Distance(point,
                renderer.bounds.ClosestPoint(point)));
        }
        return closest;
    }

    private static bool Finite(Vector3 point)
    {
        return !float.IsNaN(point.x) && !float.IsNaN(point.y) &&
            !float.IsNaN(point.z) && !float.IsInfinity(point.x) &&
            !float.IsInfinity(point.y) && !float.IsInfinity(point.z);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
