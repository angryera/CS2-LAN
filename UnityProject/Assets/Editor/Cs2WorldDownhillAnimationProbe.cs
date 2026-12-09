using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Checks that brief downhill ground-contact gaps keep the walking pose,
/// while a real fall and an upward jump still enter their airborne clips.
/// Run with -executeMethod Cs2WorldDownhillAnimationProbe.Verify.
/// </summary>
public static class Cs2WorldDownhillAnimationProbe
{
    private const float FrameSeconds = 1f / 60f;
    private static readonly Vector3 WalkVelocity = Vector3.forward * 1.8f;
    private static readonly Vector3 DownhillVelocity =
        new Vector3(0f, -1.25f, 1.8f);
    private static readonly Vector3 JumpVelocity =
        new Vector3(0f, 4f, 1.8f);
    private static readonly string[] Agents = { "Leet", "SAS" };
    private static readonly string[] Weapons =
        { "weapon_ak47", "weapon_glock" };
    private static readonly string[] MeasuredBones =
        { "pelvis", "ankle_L", "ankle_R" };
    private static int assertions;

    [MenuItem("Tools/CS2 Viewer/Verify World Downhill Animation")]
    public static void Verify()
    {
        try
        {
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            assertions = 0;
            foreach (string agent in Agents)
                foreach (string weapon in Weapons)
                    VerifyAgentWeapon(agent, weapon);
            Debug.Log("CS2 Viewer: world downhill animation passed " +
                assertions + " assertions on Leet/SAS, AK/Glock, and both " +
                "stances; brief ground gaps kept walking, sustained falls " +
                "used in-air clips, and upward jumps used jump clips.");
            if (Application.isBatchMode) EditorApplication.Exit(0);
        }
        catch (Exception error)
        {
            Debug.LogException(error);
            if (Application.isBatchMode) EditorApplication.Exit(1);
            else throw;
        }
    }

    private static void VerifyAgentWeapon(string agent, string weapon)
    {
        string resource = "Agents/Animated/" + agent + "/animated";
        GameObject source = Resources.Load<GameObject>(resource);
        Require(source != null, "Missing animated agent " + resource);
        Dictionary<string, AnimationClip> clips =
            Cs2ThirdPersonAnimationProbe.ClipDictionary(
                Resources.LoadAll<AnimationClip>(resource));
        GameObject noisy = UnityEngine.Object.Instantiate(source);
        GameObject reference = UnityEngine.Object.Instantiate(source);
        noisy.name = agent + " downhill probe";
        reference.name = agent + " uninterrupted walk reference";
        try
        {
            DisableAnimators(noisy);
            DisableAnimators(reference);
            Transform[] noisyBones = FindMeasuredBones(noisy.transform);
            Transform[] referenceBones = FindMeasuredBones(reference.transform);
            Cs2WorldAnimation noisyPose =
                new Cs2WorldAnimation(noisy.transform, clips);
            Cs2WorldAnimation referencePose =
                new Cs2WorldAnimation(reference.transform, clips);
            bool pistol = weapon == "weapon_glock";
            noisyPose.SetWeapon(weapon, pistol, 2.4f);
            referencePose.SetWeapon(weapon, pistol, 2.4f);
            string family = pistol ? "pistol" : "rifle";

            foreach (bool crouched in new[] { false, true })
            {
                string label = agent + " " + weapon +
                    (crouched ? " crouched" : " standing");
                string walkingClip = (crouched ? "crouch_n_" :
                    "walk_n_") + family;
                for (int gapFrames = 1; gapFrames <= 3; gapFrames++)
                {
                    PrepareWalk(noisyPose, crouched, walkingClip, label);
                    PrepareWalk(referencePose, crouched, walkingClip,
                        label + " reference");
                    for (int frame = 1; frame <= gapFrames; frame++)
                    {
                        Evaluate(noisyPose, DownhillVelocity, crouched, true);
                        Evaluate(referencePose, WalkVelocity, crouched, false);
                        string scenario = label + " downhill gap " +
                            gapFrames + " frame " + frame;
                        Require(noisyPose.BaseClipName == walkingClip,
                            scenario + " selected " + noisyPose.BaseClipName +
                            " instead of " + walkingClip);
                        RequireMatchingPose(noisyBones, referenceBones,
                            scenario);
                    }
                    Evaluate(noisyPose, WalkVelocity, crouched, false);
                    Evaluate(referencePose, WalkVelocity, crouched, false);
                    Require(noisyPose.BaseClipName == walkingClip,
                        label + " entered " + noisyPose.BaseClipName +
                        " when downhill contact returned");
                    RequireMatchingPose(noisyBones, referenceBones,
                        label + " downhill recovery");
                }

                PrepareWalk(noisyPose, crouched, walkingClip, label);
                for (int frame = 0; frame < 18; frame++)
                    Evaluate(noisyPose, DownhillVelocity, crouched, true);
                Require(StartsWith(noisyPose.BaseClipName, "inair_"),
                    label + " sustained fall stayed in " +
                    noisyPose.BaseClipName);

                PrepareWalk(noisyPose, crouched, walkingClip, label);
                Evaluate(noisyPose, JumpVelocity, crouched, true);
                Require(StartsWith(noisyPose.BaseClipName, "jump_"),
                    label + " upward jump started in " +
                    noisyPose.BaseClipName);
            }
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(noisy);
            UnityEngine.Object.DestroyImmediate(reference);
        }
    }

    private static void PrepareWalk(Cs2WorldAnimation pose, bool crouched,
        string expectedClip, string label)
    {
        pose.Reset();
        pose.SnapMovementState(WalkVelocity, crouched);
        for (int frame = 0; frame < 20; frame++)
            Evaluate(pose, WalkVelocity, crouched, false);
        Require(pose.BaseClipName == expectedClip,
            label + " walking setup selected " + pose.BaseClipName +
            " instead of " + expectedClip);
    }

    private static void Evaluate(Cs2WorldAnimation pose, Vector3 velocity,
        bool crouched, bool airborne)
    {
        pose.Evaluate(velocity, 0f, 0f, crouched, airborne,
            Cs2WorldAction.None, 0f, FrameSeconds);
    }

    private static Transform[] FindMeasuredBones(Transform model)
    {
        Transform[] result = new Transform[MeasuredBones.Length];
        for (int i = 0; i < result.Length; i++)
        {
            result[i] = Cs2ThirdPersonAnimationProbe.FindBone(model,
                MeasuredBones[i]);
            Require(result[i] != null,
                model.name + " is missing " + MeasuredBones[i]);
        }
        return result;
    }

    private static void RequireMatchingPose(Transform[] actual,
        Transform[] expected, string scenario)
    {
        for (int i = 0; i < actual.Length; i++)
        {
            float positionError = Vector3.Distance(actual[i].localPosition,
                expected[i].localPosition);
            float rotationError = Quaternion.Angle(actual[i].localRotation,
                expected[i].localRotation);
            Require(positionError < 0.002f && rotationError < 0.5f,
                scenario + " changed " + MeasuredBones[i] +
                " by " + positionError.ToString("F4") + " m / " +
                rotationError.ToString("F2") + " degrees");
        }
    }

    private static void DisableAnimators(GameObject model)
    {
        foreach (Animator animator in model.GetComponentsInChildren<Animator>(true))
            animator.enabled = false;
    }

    private static bool StartsWith(string value, string prefix)
    {
        return value != null && value.StartsWith(prefix,
            StringComparison.Ordinal);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
        assertions++;
    }
}
