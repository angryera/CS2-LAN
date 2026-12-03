using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Ensures a small network yaw update cannot play a fixed-angle turn pose.
/// Run with -executeMethod Cs2WorldTurnPoseProbe.Verify in batch mode.
/// </summary>
public static class Cs2WorldTurnPoseProbe
{
    private static readonly string[] Agents = { "Leet", "SAS" };
    private static readonly string[] Weapons =
        { "weapon_ak47", "weapon_glock" };
    private static readonly float[] Turns = { 10f, -10f, 45f };

    [MenuItem("Tools/CS2 Viewer/Verify World Turn Pose")]
    public static void Verify()
    {
        try
        {
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            int checkedPoses = 0;
            foreach (string agent in Agents)
                foreach (string weapon in Weapons)
                    checkedPoses += VerifyAgentWeapon(agent, weapon);
            Debug.Log("CS2 Viewer: world turn pose passed " + checkedPoses +
                " stationary yaw samples on Leet/SAS with AK/Glock.");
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
            Require(pelvis != null, agent + " is missing pelvis");
            Cs2WorldAnimation controller = new Cs2WorldAnimation(model, clips);
            bool pistol = weaponId == "weapon_glock";
            controller.SetWeapon(weaponId, pistol, 2f);

            int count = 0;
            foreach (float targetYaw in Turns)
            {
                avatar.transform.rotation = Quaternion.identity;
                controller.Reset();
                controller.Evaluate(Vector3.zero, 0f, 0f, false, false,
                    Cs2WorldAction.None, 0f, 0f);
                Quaternion modelAtIdle = model.rotation;
                Quaternion pelvisAtIdle = pelvis.rotation;

                // Reach the requested angle gradually, then hold past the
                // duration of the imported 45-degree turn animation. Its
                // old one-shot playback overshot here and snapped at the end.
                for (int frame = 1; frame <= 45; frame++)
                {
                    // 2 degrees per frame for a 10-degree update exceeds
                    // the old 1.5-degree one-shot trigger threshold.
                    float yaw = targetYaw * Mathf.Min(frame / 5f, 1f);
                    Quaternion requestedRotation =
                        Quaternion.Euler(0f, yaw, 0f);
                    avatar.transform.rotation = requestedRotation;
                    controller.Evaluate(Vector3.zero, yaw, 0f,
                        false, false, Cs2WorldAction.None, 0f, 1f / 30f);
                    float modelError = Quaternion.Angle(model.rotation,
                        requestedRotation * modelAtIdle);
                    float pelvisError = Quaternion.Angle(pelvis.rotation,
                        requestedRotation * pelvisAtIdle);
                    Require(modelError < 2f && pelvisError < 2f &&
                        !controller.BaseClipName.StartsWith("turn_",
                            StringComparison.Ordinal),
                        agent + " " + weaponId + " yaw " +
                        targetYaw.ToString("F0") + " frame " + frame +
                        " overshot by " + modelError.ToString("F2") +
                        "/" + pelvisError.ToString("F2") +
                        " degrees (model/pelvis), base " +
                        controller.BaseClipName);
                    count++;
                }
            }
            return count;
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(avatar);
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
