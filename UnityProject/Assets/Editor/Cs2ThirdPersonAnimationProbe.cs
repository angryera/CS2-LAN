using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Verifies the imported official world clips against both playable agent rigs.
/// Run with -executeMethod Cs2ThirdPersonAnimationProbe.Verify in batch mode.
/// </summary>
public static class Cs2ThirdPersonAnimationProbe
{
    private static readonly string[] Agents = { "Leet", "SAS" };
    private static readonly string[] RequiredClips =
    {
        "idle_rifle", "walk_n_rifle", "walk_e_rifle", "walk_s_rifle",
        "walk_w_rifle", "run_n_rifle", "run_e_rifle", "run_s_rifle",
        "run_w_rifle", "idle_crouch_rifle", "crouch_n_rifle",
        "crouch_e_rifle", "crouch_s_rifle", "crouch_w_rifle",
        "fire_rifle", "reload_ak", "idle_knife", "walk_n_knife",
        "run_n_knife", "crouch_n_knife", "frontswing_knife",
        "idle_grenade", "pullpin_grenade", "throw_overhand_grenade",
        "throw_underhand_grenade"
    };
    private static readonly string[] RequiredBones =
    {
        "root_motion", "pelvis", "spine_2", "head_0", "hand_L",
        "hand_R", "ankle_L", "ankle_R", "wpn"
    };

    [MenuItem("Tools/CS2 Viewer/Verify Third-Person Animations")]
    public static void Verify()
    {
        try
        {
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            int verifiedClips = 0;
            foreach (string agent in Agents)
                verifiedClips += VerifyAgent(agent);
            Debug.Log("CS2 Viewer: third-person animation probe passed for Leet and SAS (" +
                verifiedClips + " resolved official clip bindings).");
            if (Application.isBatchMode) EditorApplication.Exit(0);
        }
        catch (Exception error)
        {
            Debug.LogException(error);
            if (Application.isBatchMode) EditorApplication.Exit(1);
            else throw;
        }
    }

    [MenuItem("Tools/CS2 Viewer/Open Third-Person Animation Preview")]
    public static void OpenPreview()
    {
        Cs2ThirdPersonAnimationPreviewWindow.Open();
    }

    private static int VerifyAgent(string agent)
    {
        string resource = "Agents/Animated/" + agent + "/animated";
        GameObject source = Resources.Load<GameObject>(resource);
        Require(source != null, "Missing animated " + agent + " agent at " + resource);
        AnimationClip[] clips = Resources.LoadAll<AnimationClip>(resource);
        Dictionary<string, AnimationClip> byName = ClipDictionary(clips);
        foreach (string name in RequiredClips)
            Require(byName.ContainsKey(name), agent + " is missing official world clip " + name);
        VerifyDuration(agent, byName["idle_rifle"], 0.73f);
        VerifyDuration(agent, byName["walk_n_rifle"], 1f);
        VerifyDuration(agent, byName["crouch_n_rifle"], 0.8f);
        VerifyDuration(agent, byName["fire_rifle"], 0.4f);
        VerifyDuration(agent, byName["reload_ak"], 2.4333f);

        GameObject instance = UnityEngine.Object.Instantiate(source);
        instance.name = agent + " animation verification";
        try
        {
            Require(instance.GetComponentsInChildren<SkinnedMeshRenderer>(true).Length >= 2,
                agent + " is missing its skinned body or gloves");
            HashSet<string> paths = new HashSet<string>(StringComparer.Ordinal)
            {
                string.Empty
            };
            CollectPaths(instance.transform, string.Empty, paths);
            foreach (string bone in RequiredBones)
                Require(FindBone(instance.transform, bone) != null,
                    agent + " is missing skeleton bone " + bone);

            int checkedCount = 0;
            foreach (KeyValuePair<string, AnimationClip> entry in byName)
            {
                AnimationClip clip = entry.Value;
                Require(!clip.empty && clip.length > 0f &&
                    !float.IsNaN(clip.length) && !float.IsInfinity(clip.length),
                    agent + " clip is empty or has invalid duration: " + entry.Key);
                EditorCurveBinding[] bindings = AnimationUtility.GetCurveBindings(clip);
                Require(bindings.Length > 0, agent + " clip has no transform bindings: " + entry.Key);
                foreach (EditorCurveBinding binding in bindings)
                    Require(paths.Contains(binding.path), agent + " clip " + entry.Key +
                        " targets a missing hierarchy path: " + binding.path);
                checkedCount++;
            }

            Transform pelvis = FindBone(instance.transform, "pelvis");
            Transform ankle = FindBone(instance.transform, "ankle_L");
            Transform hand = FindBone(instance.transform, "hand_L");
            Transform gripHand = FindBone(instance.transform, "hand_R");
            Transform weaponSocket = FindBone(instance.transform, "wpn");
            GameObject heldWeapon = AttachAk(instance.transform);
            Transform weaponMount = FindBone(heldWeapon.transform, "weapon");
            VerifyController(agent, instance, pelvis, ankle, hand,
                gripHand, weaponSocket, byName["pullpin_grenade"]);
            byName["idle_rifle"].SampleAnimation(instance, 0f);
            float standingPelvisHeight = pelvis.position.y;
            Vector3 standingAnkle = ankle.position;
            Vector3 standingHand = hand.position;
            Require(Finite(weaponSocket.position) && Finite(standingAnkle),
                agent + " idle pose contains a nonfinite attachment or ankle transform");
            Require(Vector3.Distance(weaponSocket.position, weaponMount.position) < 0.001f &&
                Quaternion.Angle(weaponSocket.rotation, weaponMount.rotation) < 0.1f,
                agent + " AK mount does not align with the animated wpn socket");

            AnimationClip walk = byName["walk_n_rifle"];
            float ankleTravel = SampleTravel(instance, walk, ankle);
            Require(ankleTravel > 0.01f,
                agent + " imported walk clip has no visible ankle motion (" + ankleTravel + " m)");
            string[] directions = { "e", "s", "w" };
            foreach (string direction in directions)
            {
                float difference = DirectionalPoseDifference(instance, walk,
                    byName["walk_" + direction + "_rifle"], ankle, hand);
                Require(difference > 0.005f, agent + " walk_" + direction +
                    "_rifle matches forward walk pose (" + difference + " m)");
            }
            byName["idle_crouch_rifle"].SampleAnimation(instance, 0f);
            float crouchDrop = standingPelvisHeight - pelvis.position.y;
            Require(crouchDrop > 0.02f,
                agent + " imported crouch pose does not lower the pelvis (" + crouchDrop + " m)");
            float crouchAnkleTravel = SampleTravel(instance,
                byName["crouch_n_rifle"], ankle);
            Require(crouchAnkleTravel > 0.005f,
                agent + " imported crouch locomotion has no visible ankle motion (" +
                crouchAnkleTravel + " m)");
            float reloadHandTravel = SampleTravel(instance, byName["reload_ak"], hand);
            Require(reloadHandTravel > 0.02f,
                agent + " imported AK reload has no visible support-hand motion (" +
                reloadHandTravel + " m)");

            Debug.Log("CS2 Viewer: " + agent + " checked " + checkedCount +
                " clips; walk ankle travel=" + ankleTravel.ToString("F3") +
                " m, crouch pelvis drop=" + crouchDrop.ToString("F3") +
                " m, crouch ankle travel=" + crouchAnkleTravel.ToString("F3") +
                " m, AK reload hand travel=" + reloadHandTravel.ToString("F3") +
                " m, walk clip rate=" + walk.frameRate.ToString("F1") +
                " fps, idle support hand=" + standingHand.ToString("F3") + ".");
            return checkedCount;
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(instance);
        }
    }

    internal static Dictionary<string, AnimationClip> ClipDictionary(AnimationClip[] clips)
    {
        Dictionary<string, AnimationClip> result =
            new Dictionary<string, AnimationClip>(StringComparer.OrdinalIgnoreCase);
        foreach (AnimationClip clip in clips)
        {
            if (clip == null || clip.empty) continue;
            string name = clip.name;
            int separator = Mathf.Max(name.LastIndexOf('/'), name.LastIndexOf('\\'));
            if (separator >= 0) name = name.Substring(separator + 1);
            Require(!result.ContainsKey(name), "Duplicate imported world clip: " + name);
            result.Add(name, clip);
        }
        return result;
    }

    internal static Transform FindBone(Transform root, string name)
    {
        if (root.name == name) return root;
        foreach (Transform child in root)
        {
            Transform found = FindBone(child, name);
            if (found != null) return found;
        }
        return null;
    }

    internal static GameObject AttachAk(Transform model)
    {
        return AttachWeapon(model, "weapon_ak47");
    }

    internal static GameObject AttachWeapon(Transform model, string weaponId)
    {
        Transform socket = FindBone(model, "wpn");
        Require(socket != null, "Agent has no official wpn socket");
        Cs2WeaponCatalog.WeaponInfo weapon;
        Require(Cs2WeaponCatalog.TryGet(weaponId, out weapon),
            "Weapon is missing from the catalog: " + weaponId);
        string path = "Viewmodels/" + weapon.ResourceKey + "/weapon/weapon";
        GameObject prefab = Resources.Load<GameObject>(path);
        Require(prefab != null, "Missing third-person weapon model: " + path);
        GameObject held = UnityEngine.Object.Instantiate(prefab, model, false);
        held.name = weapon.DisplayName + " (world attachment)";
        Transform mount = FindBone(held.transform, "weapon");
        Require(mount != null, weapon.DisplayName + " has no official weapon mount");
        Vector3 rootToMount = held.transform.InverseTransformPoint(mount.position);
        Quaternion rootToMountRotation =
            Quaternion.Inverse(held.transform.rotation) * mount.rotation;
        held.transform.SetParent(socket, false);
        held.transform.localRotation = Quaternion.Inverse(rootToMountRotation);
        held.transform.localPosition = -(held.transform.localRotation * rootToMount);
        held.transform.localScale = Vector3.one;
        foreach (Animator animator in held.GetComponentsInChildren<Animator>(true))
            animator.enabled = false;
        return held;
    }

    private static float SampleTravel(GameObject instance, AnimationClip clip,
        Transform bone)
    {
        clip.SampleAnimation(instance, 0f);
        Vector3 start = bone.position;
        float travel = 0f;
        for (int sample = 1; sample <= 8; sample++)
        {
            clip.SampleAnimation(instance, clip.length * sample / 9f);
            Require(Finite(bone.position), clip.name + " has a nonfinite bone pose");
            travel = Mathf.Max(travel, Vector3.Distance(start, bone.position));
        }
        return travel;
    }

    private static float DirectionalPoseDifference(GameObject instance,
        AnimationClip forward, AnimationClip other, Transform ankle, Transform hand)
    {
        float difference = 0f;
        for (int sample = 1; sample <= 3; sample++)
        {
            float phase = sample / 4f;
            forward.SampleAnimation(instance, forward.length * phase);
            Vector3 forwardAnkle = ankle.position;
            Vector3 forwardHand = hand.position;
            other.SampleAnimation(instance, other.length * phase);
            difference = Mathf.Max(difference,
                Vector3.Distance(forwardAnkle, ankle.position) +
                Vector3.Distance(forwardHand, hand.position));
        }
        return difference;
    }

    private static void VerifyController(string agent, GameObject instance,
        Transform pelvis, Transform ankle, Transform hand,
        Transform gripHand, Transform weaponSocket,
        AnimationClip grenadePrimeClip)
    {
        string resource = "Agents/Animated/" + agent + "/animated";
        Dictionary<string, AnimationClip> clips = ClipDictionary(
            Resources.LoadAll<AnimationClip>(resource));
        Cs2WorldAnimation controller = new Cs2WorldAnimation(instance.transform, clips);
        controller.SetWeapon("weapon_ak47", false, 2.4f);

        controller.Reset();
        controller.Evaluate(Vector3.zero, 0f, 0f, false, false,
            Cs2WorldAction.None, 0f, 0.05f);
        float standingHeight = pelvis.position.y;
        Vector3 originalGripOffset =
            gripHand.InverseTransformPoint(weaponSocket.position);
        Vector3 originalGripHand = gripHand.position;
        controller.Evaluate(Vector3.zero, 30f, -25f, false, false,
            Cs2WorldAction.None, 0f, 0.05f);
        float aimedGripDrift = Vector3.Distance(originalGripOffset,
            gripHand.InverseTransformPoint(weaponSocket.position));
        Require(Vector3.Distance(originalGripHand, gripHand.position) > 0.02f &&
            aimedGripDrift < 0.04f,
            agent + " aim did not keep the AK socket with the right-hand grip " +
            "(local drift " + aimedGripDrift + " m)");
        controller.Reset();
        Vector3 originalRoot = instance.transform.position;
        for (int i = 0; i < 20; i++)
            controller.Evaluate(Vector3.forward * 1.8f, 0f, 0f,
                false, false, Cs2WorldAction.None, 0f, 0.05f);
        Vector3 forwardAnkle = ankle.position;
        Vector3 forwardHand = hand.position;
        Require(controller.Speed > 1.7f && controller.LocomotionPhase > 0f,
            agent + " world controller did not enter moving locomotion");
        Require(instance.transform.position == originalRoot,
            agent + " world controller moved the gameplay root");

        controller.Reset();
        for (int i = 0; i < 20; i++)
            controller.Evaluate(Vector3.right * 1.8f, 0f, 0f,
                false, false, Cs2WorldAction.None, 0f, 0.05f);
        float directionalDifference =
            Vector3.Distance(forwardAnkle, ankle.position) +
            Vector3.Distance(forwardHand, hand.position);
        Require(directionalDifference > 0.005f,
            agent + " world controller has identical forward and sideways poses");

        controller.Reset();
        for (int i = 0; i < 20; i++)
            controller.Evaluate(Vector3.zero, 0f, 0f, true, false,
                Cs2WorldAction.None, 0f, 0.05f);
        Require(controller.CrouchWeight > 0.95f &&
            standingHeight - pelvis.position.y > 0.02f,
            agent + " world controller does not reach the imported crouch pose");

        controller.Reset();
        for (int i = 0; i < 20; i++)
            controller.Evaluate(Vector3.forward * 1.8f, 0f, 0f,
                false, false, Cs2WorldAction.None, 0f, 0.05f);
        controller.Evaluate(Vector3.forward * 1.8f, 0f, 0f,
            false, false, Cs2WorldAction.None, 1f, 0.05f);
        Vector3 movingAnkle = ankle.position;
        Vector3 movingHand = hand.position;
        controller.Reset();
        for (int i = 0; i < 20; i++)
            controller.Evaluate(Vector3.forward * 1.8f, 0f, 0f,
                false, false, Cs2WorldAction.None, 0f, 0.05f);
        controller.Evaluate(Vector3.forward * 1.8f, 0f, 0f,
            false, false, Cs2WorldAction.Reload, 1f, 0.05f);
        float reloadHandDifference = Vector3.Distance(movingHand, hand.position);
        float reloadAnkleDifference = Vector3.Distance(movingAnkle, ankle.position);
        Require(controller.ActionWeight > 0.95f && reloadHandDifference > 0.02f,
            agent + " moving AK reload did not animate the support hand");
        Require(reloadAnkleDifference < 0.005f,
            agent + " moving AK reload replaced the locomotion legs (" +
            reloadAnkleDifference + " m)");

        for (int i = 0; i < 32; i++)
            controller.Evaluate(Vector3.forward * 1.8f, 0f, 0f,
                false, false, Cs2WorldAction.None, 0f, 0.05f);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 128; i++)
            controller.Evaluate(Vector3.forward * 1.8f, 0f, 0f,
                false, false, Cs2WorldAction.None, 0f, 0.05f);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Require(allocated <= 1024,
            agent + " world controller allocated " + allocated +
            " managed bytes during 128 steady animation evaluations");
        Debug.Log("CS2 Viewer: " + agent + " runtime pose: directional difference=" +
            directionalDifference.ToString("F3") + " m, moving reload hand=" +
            reloadHandDifference.ToString("F3") + " m, ankle drift=" +
            reloadAnkleDifference.ToString("F4") + " m, steady managed allocation=" +
            allocated + " bytes/128 frames, aim grip drift=" +
            aimedGripDrift.ToString("F4") + " m.");

        VerifyEquipmentProfiles(agent, controller, pelvis, ankle, hand,
            gripHand, grenadePrimeClip);
        VerifyCrouchedActions(agent, controller);
        VerifyStationaryAirborne(agent, controller);
    }

    private static void VerifyEquipmentProfiles(string agent,
        Cs2WorldAnimation controller, Transform pelvis, Transform ankle,
        Transform supportHand, Transform gripHand,
        AnimationClip grenadePrimeClip)
    {
        controller.SetWeapon("weapon_knife", false, 0.1f);
        controller.Reset();
        controller.Evaluate(Vector3.zero, 0f, 0f, false, false,
            Cs2WorldAction.None, 0f, 0.05f);
        Require(controller.BaseClipName == "idle_knife",
            agent + " did not select the official knife idle profile");
        for (int i = 0; i < 20; i++)
            controller.Evaluate(Vector3.forward * 1.8f, 0f, 0f,
                false, false, Cs2WorldAction.None, 0f, 0.05f);
        Require(controller.BaseClipName == "walk_n_knife",
            agent + " did not select the official knife movement profile");
        Vector3 knifeAnkle = ankle.position;
        Vector3 knifeHand = gripHand.position;
        float knifeTime = controller.ActionDuration(Cs2WorldAction.KnifeAttack) * 0.45f;
        controller.Evaluate(Vector3.forward * 1.8f, 0f, 0f,
            false, false, Cs2WorldAction.KnifeAttack, knifeTime, 0f);
        Require(controller.ActionClipName == "frontswing_knife" &&
            controller.ActionWeight > 0.95f &&
            Vector3.Distance(knifeHand, gripHand.position) > 0.02f &&
            Vector3.Distance(knifeAnkle, ankle.position) < 0.005f,
            agent + " knife attack did not animate the grip hand over moving legs");

        controller.SetWeapon("weapon_hegrenade", false, 0.1f);
        controller.Reset();
        for (int i = 0; i < 20; i++)
            controller.Evaluate(Vector3.forward * 1.8f, 0f, 0f,
                false, false, Cs2WorldAction.None, 0f, 0.05f);
        Vector3 grenadeAnkle = ankle.position;
        Vector3 grenadeSupportHand = supportHand.position;
        Vector3 grenadeGripHand = gripHand.position;
        float primeTime = grenadePrimeClip.length * 0.45f;
        controller.Evaluate(Vector3.forward * 1.8f, 0f, 0f,
            false, false, Cs2WorldAction.GrenadePrime, primeTime, 0f);
        float primeHandTravel = Mathf.Max(
            Vector3.Distance(grenadeSupportHand, supportHand.position),
            Vector3.Distance(grenadeGripHand, gripHand.position));
        Require(controller.ActionClipName == "pullpin_grenade" &&
            controller.ActionWeight > 0.95f && primeHandTravel > 0.02f &&
            Vector3.Distance(grenadeAnkle, ankle.position) < 0.005f,
            agent + " grenade prime did not animate hands over moving legs");
        float heldPrimeTime = grenadePrimeClip.length + 1f;
        controller.Evaluate(Vector3.forward * 1.8f, 0f, 0f,
            false, false, Cs2WorldAction.GrenadePrime,
            heldPrimeTime, 0f);
        Vector3 heldPrimeHand = supportHand.position;
        controller.Evaluate(Vector3.forward * 1.8f, 0f, 0f,
            false, false, Cs2WorldAction.GrenadePrime,
            heldPrimeTime + 1f, 0f);
        Require(float.IsPositiveInfinity(controller.ActionDuration(
                Cs2WorldAction.GrenadePrime)) &&
            controller.ActionClipName == "pullpin_grenade" &&
            controller.ActionWeight > 0.95f &&
            Vector3.Distance(heldPrimeHand, supportHand.position) < 0.001f,
            agent + " grenade prime did not hold its final pose after the clip");
        float throwTime = controller.ActionDuration(
            Cs2WorldAction.GrenadeThrowUnderhand) * 0.45f;
        controller.Evaluate(Vector3.forward * 1.8f, 0f, 0f,
            false, false, Cs2WorldAction.GrenadeThrowUnderhand,
            throwTime, 0f);
        Require(controller.ActionClipName == "throw_underhand_grenade" &&
            controller.ActionWeight > 0.95f &&
            Vector3.Distance(grenadeAnkle, ankle.position) < 0.005f,
            agent + " grenade underhand action did not use its official clip " +
            "over moving legs");

        controller.SetWeapon("weapon_ak47", false, 2.4f);
        controller.Reset();
        controller.Evaluate(Vector3.zero, 0f, 0f,
            false, false, Cs2WorldAction.None, 0f, 0f);
        float standingPelvis = pelvis.position.y;
        controller.Reset();
        controller.SnapMovementState(Vector3.forward * 1.8f, true);
        controller.Evaluate(Vector3.forward * 1.8f, 0f, 0f,
            true, false, Cs2WorldAction.None, 0f, 0f);
        Require(Mathf.Abs(controller.Speed - 1.8f) < 0.001f &&
            controller.CrouchWeight > 0.99f &&
            standingPelvis - pelvis.position.y > 0.02f,
            agent + " corpse seed did not retain its crouched moving pose");
        Debug.Log("CS2 Viewer: " + agent +
            " knife and grenade profiles, held prime, and corpse pose seed passed; " +
            "prime hand travel=" + primeHandTravel.ToString("F3") + " m.");
    }

    private static void VerifyCrouchedActions(string agent,
        Cs2WorldAnimation controller)
    {
        VerifyCrouchedAction(agent, controller, "weapon_ak47", false,
            Cs2WorldAction.Equip, "draw_crouch_ak");
        VerifyCrouchedAction(agent, controller, "weapon_glock", true,
            Cs2WorldAction.Equip, "draw_crouch_glock");
        VerifyCrouchedAction(agent, controller, "weapon_knife", false,
            Cs2WorldAction.Equip, "draw_crouch_knife");
        VerifyCrouchedAction(agent, controller, "weapon_knife", false,
            Cs2WorldAction.KnifeAttack, "frontswing_crouching_knife");
        VerifyCrouchedAction(agent, controller, "weapon_knife", false,
            Cs2WorldAction.KnifeHeavyAttack, "frontstab_crouching_knife");
        VerifyCrouchedAction(agent, controller, "weapon_hegrenade", false,
            Cs2WorldAction.Equip, "draw_crouch_grenade");
        VerifyCrouchedAction(agent, controller, "weapon_hegrenade", false,
            Cs2WorldAction.GrenadePrime, "pullpin_crouch_grenade");
        VerifyCrouchedAction(agent, controller, "weapon_hegrenade", false,
            Cs2WorldAction.GrenadeThrow, "crouch_throw_far_grenade");
        VerifyCrouchedAction(agent, controller, "weapon_hegrenade", false,
            Cs2WorldAction.GrenadeThrowUnderhand,
            "crouch_throw_near_grenade");
        VerifyNewCrouchedThrowDuration(agent, controller);
    }

    private static void VerifyNewCrouchedThrowDuration(string agent,
        Cs2WorldAnimation controller)
    {
        const uint standingSequence = 41;
        const uint crouchedSequence = 42;
        const float standingDuration = 1.1000f;
        const float crouchedDuration = 1.1333f;
        controller.SetWeapon("weapon_hegrenade", false, 0.1f);
        controller.Reset();
        controller.Evaluate(Vector3.zero, 0f, 0f, false, false,
            Cs2WorldAction.GrenadeThrow, 0.2f, 0.05f, standingSequence);
        Require(controller.ActionClipName == "throw_overhand_grenade" &&
            Mathf.Abs(controller.ActionDuration(Cs2WorldAction.GrenadeThrow,
                standingSequence, false) - standingDuration) < 0.01f,
            agent + " did not lock the standing overhand throw duration");

        // The next LAN action may arrive together with a crouch packet. Its
        // duration must use that packet's stance before Evaluate updates the
        // controller's previously standing stance.
        float nextDuration = controller.ActionDuration(
            Cs2WorldAction.GrenadeThrow, crouchedSequence, true);
        Require(Mathf.Abs(nextDuration - crouchedDuration) < 0.01f,
            agent + " reused the standing throw duration for a new crouched " +
            "sequence (" + nextDuration.ToString("F4") + " s)");
        controller.Evaluate(Vector3.zero, 0f, 0f, true, false,
            Cs2WorldAction.GrenadeThrow, 0.2f, 0.05f, crouchedSequence);
        Require(controller.ActionClipName == "crouch_throw_far_grenade" &&
            Mathf.Abs(controller.ActionDuration(Cs2WorldAction.GrenadeThrow,
                crouchedSequence, true) - crouchedDuration) < 0.01f,
            agent + " did not lock the new crouched overhand throw");

        controller.Evaluate(Vector3.zero, 0f, 0f, false, false,
            Cs2WorldAction.GrenadeThrow, 0.4f, 0.05f, crouchedSequence);
        Require(controller.ActionClipName == "crouch_throw_far_grenade" &&
            Mathf.Abs(controller.ActionDuration(Cs2WorldAction.GrenadeThrow,
                crouchedSequence, false) - crouchedDuration) < 0.01f,
            agent + " changed a locked crouched throw after standing up");
    }

    private static void VerifyCrouchedAction(string agent,
        Cs2WorldAnimation controller, string weaponId, bool pistol,
        Cs2WorldAction action, string expectedClip)
    {
        controller.SetWeapon(weaponId, pistol, 2.4f);
        controller.Reset();
        controller.SnapMovementState(Vector3.zero, true);
        controller.Evaluate(Vector3.zero, 0f, 0f, true, false,
            action, 0.3f, 0f);
        Require(controller.ActionClipName == expectedClip &&
            controller.ActionWeight > 0.95f,
            agent + " crouched " + action + " with " + weaponId +
            " did not play " + expectedClip + " (selected " +
            controller.ActionClipName + ")");
    }

    private static void VerifyStationaryAirborne(string agent,
        Cs2WorldAnimation controller)
    {
        VerifyStationaryAirborneFamily(agent, controller,
            "weapon_ak47", false, "rifle");
        VerifyStationaryAirborneFamily(agent, controller,
            "weapon_glock", true, "pistol");
    }

    private static void VerifyStationaryAirborneFamily(string agent,
        Cs2WorldAnimation controller, string weaponId, bool pistol,
        string family)
    {
        controller.SetWeapon(weaponId, pistol, 2.4f);
        for (int stanceIndex = 0; stanceIndex < 2; stanceIndex++)
        {
            bool crouched = stanceIndex == 1;
            string suffix = crouched ? "crouch_stand_" : "stand_";
            controller.Reset();
            controller.SnapMovementState(Vector3.up * 2f, crouched);
            controller.Evaluate(Vector3.up * 2f, 0f, 0f, crouched, true,
                Cs2WorldAction.None, 0f, 0.05f);
            Require(controller.BaseClipName == "jump_" + suffix + family,
                agent + " stationary " + family + " takeoff did not play " +
                "jump_" + suffix + family);
            controller.Evaluate(Vector3.up * 2f, 0f, 0f, crouched, true,
                Cs2WorldAction.None, 0f, 0.4f);
            Require(controller.BaseClipName == "inair_" + suffix + family,
                agent + " stationary " + family + " in-air pose did not play " +
                "inair_" + suffix + family);
        }
    }

    private static void CollectPaths(Transform parent, string path,
        HashSet<string> paths)
    {
        foreach (Transform child in parent)
        {
            string childPath = path.Length == 0 ? child.name : path + "/" + child.name;
            paths.Add(childPath);
            CollectPaths(child, childPath, paths);
        }
    }

    private static bool Finite(Vector3 value)
    {
        return !float.IsNaN(value.x) && !float.IsNaN(value.y) &&
            !float.IsNaN(value.z) && !float.IsInfinity(value.x) &&
            !float.IsInfinity(value.y) && !float.IsInfinity(value.z);
    }

    private static void VerifyDuration(string agent, AnimationClip clip,
        float officialSeconds)
    {
        Require(Mathf.Abs(clip.length - officialSeconds) < 0.05f,
            agent + " " + clip.name + " duration " + clip.length.ToString("F3") +
            " s differs from the official VPK duration " +
            officialSeconds.ToString("F3") + " s");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}

/// <summary>
/// Interactive two-rig preview for both the official source clips and the
/// reconstructed controller combinations. It does not require a live match.
/// </summary>
public sealed class Cs2ThirdPersonAnimationPreviewWindow : EditorWindow
{
    private enum PreviewMode { Controller, SourceClip }

    private static readonly string[] Modes = { "Controller combinations", "Source clip" };
    private static readonly string[] Agents = { "Leet", "SAS" };
    private static readonly Cs2WeaponCatalog.WeaponInfo[] Weapons = BuildWeapons();
    private static readonly string[] WeaponLabels = BuildWeaponLabels();

    private readonly Dictionary<string, AnimationClip>[] clipSets =
        new Dictionary<string, AnimationClip>[2];
    private readonly GameObject[] stageRoots = new GameObject[2];
    private readonly GameObject[] instances = new GameObject[2];
    private readonly Cs2WorldAnimation[] controllers = new Cs2WorldAnimation[2];
    private string[] clipNames = new string[0];
    private PreviewMode mode;
    private int weaponIndex = FindWeapon("weapon_ak47");
    private int clipIndex;
    private float normalizedTime;
    private float speed;
    private float directionDegrees;
    private float bodyYaw;
    private float aimYaw;
    private float aimPitch;
    private bool crouched;
    private bool airborne;
    private float verticalSpeed;
    private Cs2WorldAction action;
    private float actionSeconds;
    private bool playing;
    private double lastUpdateTime;
    private Vector2 scroll;

    public static void Open()
    {
        Cs2ThirdPersonAnimationPreviewWindow window =
            GetWindow<Cs2ThirdPersonAnimationPreviewWindow>("CS2 World Animation");
        window.BuildStage();
        window.Show();
    }

    private static Cs2WeaponCatalog.WeaponInfo[] BuildWeapons()
    {
        List<Cs2WeaponCatalog.WeaponInfo> choices =
            new List<Cs2WeaponCatalog.WeaponInfo>(Cs2WeaponCatalog.AllWeapons);
        choices.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(
            a.DisplayName, b.DisplayName));
        return choices.ToArray();
    }

    private static string[] BuildWeaponLabels()
    {
        string[] labels = new string[Weapons.Length];
        for (int i = 0; i < labels.Length; i++)
            labels[i] = Weapons[i].DisplayName + " (" + Weapons[i].Slot + ")";
        return labels;
    }

    private static int FindWeapon(string id)
    {
        for (int i = 0; i < Weapons.Length; i++)
            if (Weapons[i].Id == id) return i;
        return 0;
    }

    private void BuildStage()
    {
        playing = false;
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        BuildRigs();
        List<string> shared = new List<string>(clipSets[0].Count);
        foreach (string name in clipSets[0].Keys)
            if (clipSets[1].ContainsKey(name)) shared.Add(name);
        shared.Sort(StringComparer.OrdinalIgnoreCase);
        clipNames = shared.ToArray();
        if (clipNames.Length == 0)
            throw new InvalidOperationException("Leet and SAS share no imported world clips");
        clipIndex = Mathf.Max(0, Array.IndexOf(clipNames, "idle_rifle"));
        normalizedTime = 0f;
        SampleCurrent(true);
        SceneView sceneView = SceneView.lastActiveSceneView;
        if (sceneView != null)
        {
            sceneView.LookAt(new Vector3(0f, 1f, 0f),
                Quaternion.Euler(12f, 180f, 0f), 5f);
            sceneView.Repaint();
        }
        Selection.activeGameObject = instances[0];
        lastUpdateTime = EditorApplication.timeSinceStartup;
    }

    private void BuildRigs()
    {
        Cs2WeaponCatalog.WeaponInfo weapon = Weapons[weaponIndex];
        for (int i = 0; i < Agents.Length; i++)
        {
            if (stageRoots[i] != null) DestroyImmediate(stageRoots[i]);
            string path = "Agents/Animated/" + Agents[i] + "/animated";
            GameObject prefab = Resources.Load<GameObject>(path);
            if (prefab == null) throw new InvalidOperationException("Missing " + path);
            stageRoots[i] = new GameObject(Agents[i] + " preview body frame");
            stageRoots[i].transform.position =
                new Vector3(i == 0 ? -1.2f : 1.2f, 0f, 0f);
            instances[i] = Instantiate(prefab, stageRoots[i].transform, false);
            instances[i].name = Agents[i] + " (official world rig)";
            instances[i].transform.localScale = Vector3.one * 0.92f;
            Cs2ThirdPersonAnimationProbe.AttachWeapon(
                instances[i].transform, weapon.Id);
            clipSets[i] = Cs2ThirdPersonAnimationProbe.ClipDictionary(
                Resources.LoadAll<AnimationClip>(path));
            foreach (Animator animator in
                instances[i].GetComponentsInChildren<Animator>(true))
                animator.enabled = false;
            controllers[i] = new Cs2WorldAnimation(
                instances[i].transform, clipSets[i]);
            controllers[i].SetWeapon(weapon.Id,
                weapon.Slot == FirstPersonViewmodel.WeaponSlot.Secondary,
                Mathf.Max(0.1f, weapon.ReloadSeconds));
        }
    }

    private void OnGUI()
    {
        if (clipNames.Length == 0 || instances[0] == null || instances[1] == null)
        {
            EditorGUILayout.HelpBox("Open the preview to stage Leet and SAS.",
                MessageType.Info);
            if (GUILayout.Button("Open preview")) BuildStage();
            return;
        }
        scroll = EditorGUILayout.BeginScrollView(scroll);
        PreviewMode nextMode = (PreviewMode)GUILayout.Toolbar((int)mode, Modes);
        if (nextMode != mode)
        {
            mode = nextMode;
            playing = false;
            SampleCurrent(true);
        }
        EditorGUILayout.Space();
        if (mode == PreviewMode.SourceClip) DrawSourceControls();
        else DrawControllerControls();
        EditorGUILayout.Space();
        playing = GUILayout.Toggle(playing, playing ? "Pause" : "Play", "Button");
        EditorGUILayout.LabelField("Leet and SAS", "Same inputs and timeline");
        EditorGUILayout.EndScrollView();
    }

    private void DrawSourceControls()
    {
        EditorGUI.BeginChangeCheck();
        clipIndex = EditorGUILayout.Popup("Official clip", clipIndex, clipNames);
        normalizedTime = EditorGUILayout.Slider(
            "Normalized time", normalizedTime, 0f, 1f);
        if (EditorGUI.EndChangeCheck()) SampleSource();
        EditorGUILayout.HelpBox(
            "This mode samples one imported Source 2 clip directly on both rigs.",
            MessageType.Info);
    }

    private void DrawControllerControls()
    {
        int selectedWeapon = EditorGUILayout.Popup(
            "Weapon profile", weaponIndex, WeaponLabels);
        if (selectedWeapon != weaponIndex)
        {
            weaponIndex = selectedWeapon;
            BuildRigs();
            actionSeconds = Mathf.Min(actionSeconds, PreviewActionDuration());
            SampleController(true);
        }

        EditorGUI.BeginChangeCheck();
        speed = EditorGUILayout.Slider("Speed (m/s)", speed, 0f, 4.5f);
        directionDegrees = EditorGUILayout.Slider(
            "Move direction (local)", directionDegrees, -180f, 180f);
        bodyYaw = EditorGUILayout.Slider("Body yaw", bodyYaw, -180f, 180f);
        aimYaw = EditorGUILayout.Slider("Aim yaw (world)", aimYaw, -180f, 180f);
        aimPitch = EditorGUILayout.Slider("Aim pitch", aimPitch, -85f, 85f);
        crouched = EditorGUILayout.Toggle("Crouched", crouched);
        airborne = EditorGUILayout.Toggle("Airborne", airborne);
        if (airborne)
            verticalSpeed = EditorGUILayout.Slider(
                "Vertical speed (m/s)", verticalSpeed, -4f, 4f);
        Cs2WorldAction selectedAction = (Cs2WorldAction)EditorGUILayout.EnumPopup(
            "Action", action);
        bool actionChanged = selectedAction != action;
        action = selectedAction;
        float duration = PreviewActionDuration();
        if (actionChanged)
            actionSeconds = duration > 0f
                ? Mathf.Min(duration * 0.45f, duration - 0.06f) : 0f;
        if (duration > 0f)
            actionSeconds = EditorGUILayout.Slider(
                "Action time (s)", actionSeconds, 0f, duration);
        else if (action != Cs2WorldAction.None)
            EditorGUILayout.HelpBox(
                "No imported action clip for this weapon profile.",
                MessageType.Warning);
        if (action == Cs2WorldAction.GrenadePrime && duration > 0f)
            EditorGUILayout.LabelField(
                "Prime holds the final source pose after its clip ends.");
        if (EditorGUI.EndChangeCheck()) SampleController(true);

        Cs2WorldAnimation controller = controllers[0];
        EditorGUILayout.Space();
        EditorGUILayout.LabelField("Resolved base clip",
            controller.BaseClipName ?? "(none)");
        EditorGUILayout.LabelField("Resolved action clip",
            controller.ActionClipName ?? "(none)");
        EditorGUILayout.LabelField("Action weight",
            controller.ActionWeight.ToString("F2"));
        EditorGUILayout.LabelField("Crouch weight",
            controller.CrouchWeight.ToString("F2"));
        EditorGUILayout.LabelField("Gait phase",
            controller.LocomotionPhase.ToString("F2"));
        if (!string.IsNullOrEmpty(controller.BaseSourcePath))
            EditorGUILayout.SelectableLabel(
                controller.BaseSourcePath, GUILayout.Height(32f));
        if (!string.IsNullOrEmpty(controller.ActionSourcePath))
            EditorGUILayout.SelectableLabel(
                controller.ActionSourcePath, GUILayout.Height(32f));
    }

    private float CurrentActionDuration()
    {
        return controllers[0] != null
            ? controllers[0].ActionDuration(action) : 0f;
    }

    private float PreviewActionDuration()
    {
        float duration = CurrentActionDuration();
        if (!float.IsPositiveInfinity(duration)) return duration;
        AnimationClip prime;
        return clipSets[0] != null &&
            clipSets[0].TryGetValue("pullpin_grenade", out prime)
                ? prime.length + 2f : 2f;
    }

    private void Update()
    {
        double now = EditorApplication.timeSinceStartup;
        double delta = now - lastUpdateTime;
        lastUpdateTime = now;
        if (!playing || clipNames.Length == 0 || instances[0] == null ||
            instances[1] == null) return;
        if (mode == PreviewMode.SourceClip)
        {
            AnimationClip clip = clipSets[0][clipNames[clipIndex]];
            normalizedTime = Mathf.Repeat(normalizedTime +
                (float)delta / Mathf.Max(clip.length, 0.01f), 1f);
            SampleSource();
        }
        else
        {
            float duration = PreviewActionDuration();
            if (duration > 0f)
                actionSeconds = action == Cs2WorldAction.GrenadePrime
                    ? Mathf.Min(actionSeconds + (float)delta, duration)
                    : Mathf.Repeat(actionSeconds + (float)delta, duration);
            EvaluateController(Mathf.Clamp((float)delta, 0f, 0.1f));
        }
        Repaint();
    }

    private void SampleCurrent(bool resetController)
    {
        if (mode == PreviewMode.SourceClip) SampleSource();
        else SampleController(resetController);
    }

    private void SampleSource()
    {
        string name = clipNames[clipIndex];
        for (int i = 0; i < instances.Length; i++)
        {
            stageRoots[i].transform.rotation = Quaternion.identity;
            controllers[i].Reset();
            AnimationClip clip = clipSets[i][name];
            clip.SampleAnimation(instances[i],
                Mathf.Min(clip.length, normalizedTime * clip.length));
        }
        SceneView.RepaintAll();
    }

    private void SampleController(bool reset)
    {
        if (reset)
        {
            for (int i = 0; i < controllers.Length; i++)
                controllers[i].Reset();
            // Settle speed and stance so a paused slider edit shows the
            // requested combination immediately.
            for (int step = 0; step < 8; step++)
                EvaluateController(0.05f);
        }
        else EvaluateController(0f);
        SceneView.RepaintAll();
    }

    private void EvaluateController(float deltaTime)
    {
        float radians = directionDegrees * Mathf.Deg2Rad;
        Vector3 localVelocity = new Vector3(
            Mathf.Sin(radians) * speed,
            airborne ? verticalSpeed : 0f,
            Mathf.Cos(radians) * speed);
        Quaternion rotation = Quaternion.Euler(0f, bodyYaw, 0f);
        Vector3 worldVelocity = rotation * localVelocity;
        for (int i = 0; i < controllers.Length; i++)
        {
            stageRoots[i].transform.rotation = rotation;
            controllers[i].Evaluate(worldVelocity, aimYaw, aimPitch,
                crouched, airborne, action, actionSeconds, deltaTime);
        }
        SceneView.RepaintAll();
    }
}
