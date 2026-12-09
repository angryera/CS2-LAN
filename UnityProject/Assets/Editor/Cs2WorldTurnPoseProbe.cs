using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Verifies loop turn footwork without applying a fixed-angle body rotation.
/// Run with -executeMethod Cs2WorldTurnPoseProbe.Verify in batch mode.
/// </summary>
public static class Cs2WorldTurnPoseProbe
{
    private static readonly string[] Agents = { "Leet", "SAS" };
    private static readonly string[] Weapons =
        { "weapon_ak47", "weapon_glock" };
    private static readonly float[] Turns =
        { 10f, -10f, 45f, -45f, 120f, -120f };

    [MenuItem("Tools/CS2 Viewer/Verify World Turn Pose")]
    public static void Verify()
    {
        try
        {
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            int checkedPoses = 0;
            foreach (string agent in Agents)
            {
                foreach (string weapon in Weapons)
                    checkedPoses += VerifyAgentWeapon(agent, weapon);
                checkedPoses += VerifyWeaponSwitchDuringTurn(agent);
            }
            Debug.Log("CS2 Viewer: world turn pose passed " + checkedPoses +
                " stationary yaw samples, turn allocation checks, and " +
                "AK/M4/Glock switch continuity on Leet/SAS.");
            if (Application.isBatchMode) EditorApplication.Exit(0);
        }
        catch (Exception error)
        {
            Debug.LogException(error);
            if (Application.isBatchMode) EditorApplication.Exit(1);
            else throw;
        }
    }

    private static int VerifyAgentWeapon(string agent, string weaponId)
    {
        string resource = "Agents/Animated/" + agent + "/animated";
        GameObject prefab = Resources.Load<GameObject>(resource);
        Require(prefab != null, "Missing animated agent " + resource);
        Dictionary<string, AnimationClip> clips =
            Cs2ThirdPersonAnimationProbe.ClipDictionary(
                Resources.LoadAll<AnimationClip>(resource));
        GameObject avatar = new GameObject(agent + " turn probe");
        try
        {
            GameObject instance = UnityEngine.Object.Instantiate(
                prefab, avatar.transform, false);
            Transform model = instance.transform;
            Transform pelvis = Cs2ThirdPersonAnimationProbe.FindBone(
                model, "pelvis");
            Transform leftAnkle = Cs2ThirdPersonAnimationProbe.FindBone(
                model, "ankle_L");
            Transform rightAnkle = Cs2ThirdPersonAnimationProbe.FindBone(
                model, "ankle_R");
            Require(pelvis != null && leftAnkle != null && rightAnkle != null,
                agent + " is missing pelvis or ankles");
            Cs2WorldAnimation controller = new Cs2WorldAnimation(model, clips);
            bool pistol = weaponId == "weapon_glock";
            controller.SetWeapon(weaponId, pistol, 2f);

            int count = 0;
            for (int stanceIndex = 0; stanceIndex < 2; stanceIndex++)
            {
                bool crouched = stanceIndex == 1;
                foreach (float targetYaw in Turns)
                    count += VerifyTurn(agent, weaponId, avatar.transform,
                        model, pelvis, leftAnkle, rightAnkle, controller,
                        crouched, targetYaw,
                        Mathf.Max(5, Mathf.CeilToInt(Mathf.Abs(targetYaw) / 12f)),
                        1f / 30f);
                // The body-facing solver permits a 1080-degree/second flick.
                // Ten 18-degree steps cover a quick 180 without teleporting.
                count += VerifyTurn(agent, weaponId, avatar.transform,
                    model, pelvis, leftAnkle, rightAnkle, controller,
                    crouched, 180f, 10, 1f / 60f);
                VerifyTurnAllocations(agent, weaponId, avatar.transform,
                    model, controller, crouched);
            }
            return count;
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(avatar);
        }
    }

    private static int VerifyTurn(string agent, string weaponId,
        Transform body, Transform model, Transform pelvis,
        Transform leftAnkle, Transform rightAnkle,
        Cs2WorldAnimation controller, bool crouched, float targetYaw,
        int turningFrames, float deltaTime)
    {
        body.rotation = Quaternion.identity;
        controller.Reset();
        controller.SnapMovementState(Vector3.zero, crouched);
        controller.Evaluate(Vector3.zero, 0f, 0f, crouched, false,
            Cs2WorldAction.None, 0f, 0f);
        Vector3 bodyPosition = body.position;
        Vector3 modelLocalPosition = model.localPosition;
        Quaternion modelAtIdle = model.rotation;
        Quaternion pelvisAtIdle = pelvis.rotation;
        Vector3 leftAtIdle = model.InverseTransformPoint(leftAnkle.position);
        Vector3 rightAtIdle = model.InverseTransformPoint(rightAnkle.position);
        float footTravel = 0f;
        string side = targetYaw > 0f ? "right" : "left";
        string family = weaponId == "weapon_glock" ? "pistol" : "rifle";
        string bank = Mathf.Abs(targetYaw) >= 110f ? "180" : "90";
        string turnName = "turn_" + side + "_loop_" + bank;
        string expectedBase = turnName + (crouched ? "_crouch_" : "_") + family;
        string expectedActive = turnName + "_" + family;

        // Complete the turn, then hold long enough to verify the loop pose
        // fades back to idle without a fixed-angle body overshoot.
        for (int frame = 1; frame <= 45; frame++)
        {
            float yaw = targetYaw * Mathf.Min(frame / (float)turningFrames, 1f);
            Quaternion requestedRotation = Quaternion.Euler(0f, yaw, 0f);
            body.rotation = requestedRotation;
            controller.Evaluate(Vector3.zero, yaw, 0f, crouched, false,
                Cs2WorldAction.None, 0f, deltaTime);
            float modelError = Quaternion.Angle(model.rotation,
                requestedRotation * modelAtIdle);
            float pelvisError = Quaternion.Angle(pelvis.rotation,
                requestedRotation * pelvisAtIdle);
            footTravel = Mathf.Max(footTravel,
                Vector3.Distance(leftAtIdle,
                    model.InverseTransformPoint(leftAnkle.position)),
                Vector3.Distance(rightAtIdle,
                    model.InverseTransformPoint(rightAnkle.position)));
            Require(body.position == bodyPosition &&
                model.localPosition == modelLocalPosition &&
                modelError < 2f && pelvisError < 20f &&
                !controller.BaseClipName.Contains("_45_"),
                agent + " " + weaponId + " yaw " + targetYaw.ToString("F0") +
                " frame " + frame + " moved the root or overshot by " +
                modelError.ToString("F2") + "/" +
                pelvisError.ToString("F2") + " degrees, base " +
                controller.BaseClipName);
            if (frame == turningFrames)
                Require(controller.TurnClipName == expectedActive &&
                    controller.BaseClipName == expectedBase,
                    agent + " " + weaponId + " yaw " +
                    targetYaw.ToString("F0") + " selected " +
                    controller.TurnClipName + "/" + controller.BaseClipName +
                    " instead of " + expectedActive + "/" + expectedBase);
        }
        if (Mathf.Abs(targetYaw) >= 45f)
            Require(footTravel > 0.008f,
                agent + " " + weaponId + " yaw " +
                targetYaw.ToString("F0") + " had no turn footwork (" +
                footTravel.ToString("F4") + " m)");
        Require(Quaternion.Angle(pelvis.rotation,
                body.rotation * pelvisAtIdle) < 2f,
            agent + " " + weaponId + " yaw " +
            targetYaw.ToString("F0") + " did not return to idle pelvis yaw");
        return 45;
    }

    private static void VerifyTurnAllocations(string agent, string weaponId,
        Transform body, Transform model, Cs2WorldAnimation controller,
        bool crouched)
    {
        body.rotation = Quaternion.identity;
        controller.Reset();
        controller.SnapMovementState(Vector3.zero, crouched);
        controller.Evaluate(Vector3.zero, 0f, 0f, crouched, false,
            Cs2WorldAction.None, 0f, 0f);
        Vector3 bodyPosition = body.position;
        Vector3 modelLocalPosition = model.localPosition;
        for (int frame = 1; frame <= 32; frame++)
        {
            float yaw = frame * 3f;
            body.rotation = Quaternion.Euler(0f, yaw, 0f);
            controller.Evaluate(Vector3.zero, yaw, 0f, crouched, false,
                Cs2WorldAction.None, 0f, 1f / 60f);
        }
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int frame = 33; frame <= 160; frame++)
        {
            float yaw = frame * 3f;
            body.rotation = Quaternion.Euler(0f, yaw, 0f);
            controller.Evaluate(Vector3.zero, yaw, 0f, crouched, false,
                Cs2WorldAction.None, 0f, 1f / 60f);
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Require(allocated <= 1024 && body.position == bodyPosition &&
            model.localPosition == modelLocalPosition,
            agent + " " + weaponId + " turn allocated " + allocated +
            " bytes or moved the gameplay root");
    }

    private static int VerifyWeaponSwitchDuringTurn(string agent)
    {
        string resource = "Agents/Animated/" + agent + "/animated";
        GameObject prefab = Resources.Load<GameObject>(resource);
        Require(prefab != null, "Missing animated agent " + resource);
        Dictionary<string, AnimationClip> clips =
            Cs2ThirdPersonAnimationProbe.ClipDictionary(
                Resources.LoadAll<AnimationClip>(resource));
        GameObject avatar = new GameObject(agent + " turn weapon switch");
        try
        {
            GameObject instance = UnityEngine.Object.Instantiate(
                prefab, avatar.transform, false);
            Transform model = instance.transform;
            Transform leftAnkle = Cs2ThirdPersonAnimationProbe.FindBone(
                model, "ankle_L");
            Transform rightAnkle = Cs2ThirdPersonAnimationProbe.FindBone(
                model, "ankle_R");
            Require(leftAnkle != null && rightAnkle != null,
                agent + " switch probe is missing ankle bones");
            Cs2WorldAnimation controller = new Cs2WorldAnimation(model, clips);

            controller.SetWeapon("weapon_ak47", false, 2.4f);
            BeginRightTurn(avatar.transform, controller);
            Require(controller.TurnClipName == "turn_right_loop_90_rifle",
                agent + " had no rifle turn before an AK to M4 switch");
            Vector3 leftBefore = model.InverseTransformPoint(leftAnkle.position);
            Vector3 rightBefore = model.InverseTransformPoint(rightAnkle.position);
            controller.SetWeapon("weapon_m4a1", false, 2.5f);
            controller.Evaluate(Vector3.zero, 40f, 0f, false, false,
                Cs2WorldAction.None, 0f, 0f);
            float rifleFootStep = Mathf.Max(
                Vector3.Distance(leftBefore,
                    model.InverseTransformPoint(leftAnkle.position)),
                Vector3.Distance(rightBefore,
                    model.InverseTransformPoint(rightAnkle.position)));
            Require(controller.TurnClipName == "turn_right_loop_90_rifle" &&
                controller.BaseClipName == "turn_right_loop_90_rifle" &&
                rifleFootStep < 0.005f,
                agent + " AK to M4 switch dropped active turn footwork (step=" +
                rifleFootStep.ToString("F4") + " m)");

            controller.SetWeapon("weapon_glock", true, 2.4f);
            BeginRightTurn(avatar.transform, controller);
            Require(controller.TurnClipName == "turn_right_loop_90_pistol",
                agent + " had no pistol turn before a Glock to AK switch");
            leftBefore = model.InverseTransformPoint(leftAnkle.position);
            rightBefore = model.InverseTransformPoint(rightAnkle.position);
            controller.SetWeapon("weapon_ak47", false, 2.4f);
            controller.Evaluate(Vector3.zero, 40f, 0f, false, false,
                Cs2WorldAction.None, 0f, 0f);
            float immediateFootStep = Mathf.Max(
                Vector3.Distance(leftBefore,
                    model.InverseTransformPoint(leftAnkle.position)),
                Vector3.Distance(rightBefore,
                    model.InverseTransformPoint(rightAnkle.position)));
            Require(controller.TurnClipName == null &&
                controller.BaseClipName == "turn_right_loop_90_pistol" &&
                immediateFootStep < 0.005f,
                agent + " Glock to AK switch snapped turn feet (step=" +
                immediateFootStep.ToString("F4") + " m)");
            controller.Evaluate(Vector3.zero, 40f, 0f, false, false,
                Cs2WorldAction.None, 0f, 1f / 60f);
            float fadingFootStep = Mathf.Max(
                Vector3.Distance(leftBefore,
                    model.InverseTransformPoint(leftAnkle.position)),
                Vector3.Distance(rightBefore,
                    model.InverseTransformPoint(rightAnkle.position)));
            Require(fadingFootStep < 0.08f,
                agent + " Glock to AK turn fade jumped the feet (step=" +
                fadingFootStep.ToString("F4") + " m)");
            for (int frame = 0; frame < 10; frame++)
                controller.Evaluate(Vector3.zero, 40f, 0f, false, false,
                    Cs2WorldAction.None, 0f, 1f / 60f);
            Require(controller.TurnClipName == null &&
                controller.BaseClipName == "idle_rifle",
                agent + " old pistol turn did not fade to rifle idle");
            return 3;
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(avatar);
        }
    }

    private static void BeginRightTurn(Transform body,
        Cs2WorldAnimation controller)
    {
        body.rotation = Quaternion.identity;
        controller.Reset();
        controller.SnapMovementState(Vector3.zero, false);
        controller.Evaluate(Vector3.zero, 0f, 0f, false, false,
            Cs2WorldAction.None, 0f, 0f);
        for (int frame = 1; frame <= 10; frame++)
        {
            float yaw = frame * 4f;
            body.rotation = Quaternion.Euler(0f, yaw, 0f);
            controller.Evaluate(Vector3.zero, yaw, 0f, false, false,
                Cs2WorldAction.None, 0f, 1f / 60f);
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
