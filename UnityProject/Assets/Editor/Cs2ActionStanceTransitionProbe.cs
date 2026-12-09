using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Measures the pose discontinuity when crouch is requested during an action.
/// Run with -executeMethod Cs2ActionStanceTransitionProbe.Verify.
/// </summary>
public static class Cs2ActionStanceTransitionProbe
{
    private const float FrameSeconds = 1f / 60f;
    private static readonly float[] Phases = { 0.15f, 0.30f, 0.45f,
        0.60f, 0.75f, 0.85f };

    private struct ActionCase
    {
        public string Label;
        public string Weapon;
        public Cs2WorldAction Action;
        public string StandingClip;
        public string CrouchedClip;

        public ActionCase(string label, string weapon, Cs2WorldAction action,
            string standingClip, string crouchedClip)
        {
            Label = label;
            Weapon = weapon;
            Action = action;
            StandingClip = standingClip;
            CrouchedClip = crouchedClip;
        }
    }

    private struct Pose
    {
        public Vector3 Left;
        public Vector3 Right;
        public Vector3 Socket;
        public Vector3 Pivot;
        public Vector3 Pelvis;
        public Vector3 LeftAnkle;
        public Quaternion LeftRotation;
        public Quaternion RightRotation;
        public Quaternion SocketRotation;
    }

    private struct Delta
    {
        public float Left;
        public float Right;
        public float Socket;
        public float Pivot;
        public float Pelvis;
        public float LeftAnkle;
        public float LeftAngle;
        public float RightAngle;
        public float SocketAngle;

        public float UpperMaximum => Mathf.Max(Mathf.Max(Left, Right),
            Mathf.Max(Socket, Pivot));
    }

    private static readonly ActionCase[] Cases =
    {
        new ActionCase("AK reload", "weapon_ak47", Cs2WorldAction.Reload,
            "reload_ak47", "reload_crouch_ak"),
        new ActionCase("grenade prime", "weapon_hegrenade",
            Cs2WorldAction.GrenadePrime, "pullpin_grenade",
            "pullpin_crouch_grenade"),
        new ActionCase("grenade overhand", "weapon_hegrenade",
            Cs2WorldAction.GrenadeThrow, "throw_overhand_grenade",
            "crouch_throw_far_grenade"),
        new ActionCase("grenade underhand", "weapon_hegrenade",
            Cs2WorldAction.GrenadeThrowUnderhand,
            "throw_underhand_grenade", "crouch_throw_near_grenade"),
        new ActionCase("knife light", "weapon_knife",
            Cs2WorldAction.KnifeAttack, "frontswing_knife",
            "frontswing_crouching_knife"),
        new ActionCase("knife heavy", "weapon_knife",
            Cs2WorldAction.KnifeHeavyAttack, "frontstab_knife",
            "frontstab_crouching_knife")
    };

    [MenuItem("Tools/CS2 Viewer/Measure Action Crouch Transitions")]
    public static void Verify()
    {
        try
        {
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            MeasureAgent("Leet");
            MeasureAgent("SAS");
            Debug.Log("CS2 Viewer: action crouch transition measurements complete.");
            if (Application.isBatchMode) EditorApplication.Exit(0);
        }
        catch (Exception error)
        {
            Debug.LogException(error);
            if (Application.isBatchMode) EditorApplication.Exit(1);
            else throw;
        }
    }

    private static void MeasureAgent(string agent)
    {
        string resource = "Agents/Animated/" + agent + "/animated";
        GameObject source = Resources.Load<GameObject>(resource);
        if (source == null) throw new InvalidOperationException(
            "Missing animated agent: " + resource);
        Dictionary<string, AnimationClip> clips =
            Cs2ThirdPersonAnimationProbe.ClipDictionary(
                Resources.LoadAll<AnimationClip>(resource));
        GameObject model = UnityEngine.Object.Instantiate(source);
        try
        {
            foreach (Animator animator in model.GetComponentsInChildren<Animator>(true))
                animator.enabled = false;
            Transform left = Find(model, "hand_L");
            Transform right = Find(model, "hand_R");
            Transform socket = Find(model, "wpn");
            Transform pivot = Find(model, "wpnPivot");
            Transform pelvis = Find(model, "pelvis");
            Transform ankle = Find(model, "ankle_L");
            if (left == null || right == null || socket == null ||
                pivot == null || pelvis == null || ankle == null)
                throw new InvalidOperationException(agent + " lacks a measured bone");
            Cs2WorldAnimation controller = new Cs2WorldAnimation(model.transform, clips);
            foreach (ActionCase actionCase in Cases)
            {
                controller.SetWeapon(actionCase.Weapon, false, 2.4f);
                foreach (bool initiallyCrouched in new[] { false, true })
                {
                    string initialClip = initiallyCrouched
                        ? actionCase.CrouchedClip : actionCase.StandingClip;
                    string nextClip = initiallyCrouched
                        ? actionCase.StandingClip : actionCase.CrouchedClip;
                    AnimationClip sourceClip;
                    if (!clips.TryGetValue(initialClip, out sourceClip))
                        throw new InvalidOperationException(agent + " missing " +
                            initialClip);
                    float duration = actionCase.Action == Cs2WorldAction.Reload
                        ? 2.4f : sourceClip.length;
                    Delta largestInstant = new Delta();
                    Delta largestFrame = new Delta();
                    float framePhase = 0f;
                    foreach (float phase in Phases)
                    {
                        float elapsed = duration * phase;
                        Prepare(controller, initiallyCrouched);
                        Evaluate(controller, initiallyCrouched,
                            actionCase.Action, elapsed, 0f);
                        Require(controller.ActionClipName == initialClip,
                            agent + " " + actionCase.Label + " initial clip is " +
                            controller.ActionClipName + ", expected " + initialClip);
                        float initialDuration = controller.ActionDuration(actionCase.Action);
                        Pose before = Capture(model.transform, left, right,
                            socket, pivot, pelvis, ankle);
                        Evaluate(controller, !initiallyCrouched,
                            actionCase.Action, elapsed, 0f);
                        Require(controller.ActionClipName == initialClip,
                            agent + " " + actionCase.Label + " switched clip " +
                            "during the same action");
                        Require(controller.ActionDuration(actionCase.Action) ==
                            initialDuration,
                            agent + " " + actionCase.Label +
                            " changed action duration mid-action");
                        Delta instant = Difference(before, Capture(model.transform,
                            left, right, socket, pivot, pelvis, ankle));
                        Require(instant.UpperMaximum < 0.001f &&
                            instant.Pelvis < 0.001f &&
                            instant.LeftAnkle < 0.001f &&
                            instant.LeftAngle < 0.5f &&
                            instant.RightAngle < 0.5f &&
                            instant.SocketAngle < 0.5f,
                            agent + " " + actionCase.Label +
                            " has a same-time stance pose pop of " +
                            instant.UpperMaximum.ToString("F3") + " m");
                        if (instant.UpperMaximum > largestInstant.UpperMaximum)
                            largestInstant = instant;

                        // Compare the next real frame against a continuation
                        // of the same action with the original stance.
                        Prepare(controller, initiallyCrouched);
                        Evaluate(controller, initiallyCrouched,
                            actionCase.Action, elapsed, 0f);
                        Evaluate(controller, !initiallyCrouched,
                            actionCase.Action, elapsed + FrameSeconds,
                            FrameSeconds);
                        Pose transitioned = Capture(model.transform, left, right,
                            socket, pivot, pelvis, ankle);
                        Prepare(controller, initiallyCrouched);
                        Evaluate(controller, initiallyCrouched,
                            actionCase.Action, elapsed, 0f);
                        Evaluate(controller, initiallyCrouched,
                            actionCase.Action, elapsed + FrameSeconds,
                            FrameSeconds);
                        Pose continued = Capture(model.transform, left, right,
                            socket, pivot, pelvis, ankle);
                        Delta frame = Difference(continued, transitioned);
                        Require(frame.UpperMaximum < 0.10f,
                            agent + " " + actionCase.Label +
                            " has a 60 Hz stance pose pop of " +
                            frame.UpperMaximum.ToString("F3") + " m");
                        if (frame.UpperMaximum > largestFrame.UpperMaximum)
                        {
                            largestFrame = frame;
                            framePhase = phase;
                        }
                    }
                    // A new sequence of the same action must select the new
                    // stance. The runtime resets its playhead for that case.
                    Prepare(controller, initiallyCrouched);
                    Evaluate(controller, initiallyCrouched,
                        actionCase.Action, duration * 0.45f, 0f, 17);
                    controller.SnapMovementState(Vector3.zero,
                        !initiallyCrouched);
                    Evaluate(controller, !initiallyCrouched,
                        actionCase.Action, duration * 0.50f, 0f, 18);
                    Require(controller.ActionClipName == nextClip,
                        agent + " " + actionCase.Label +
                        " did not reselect on a new action sequence");
                    controller.SnapMovementState(Vector3.zero,
                        initiallyCrouched);
                    Evaluate(controller, initiallyCrouched,
                        actionCase.Action, 0.01f, 0f, 18);
                    Require(controller.ActionClipName == initialClip,
                        agent + " " + actionCase.Label +
                        " did not reselect when elapsed time reset");
                    Debug.Log(string.Format(
                        "CS2 Viewer: {0} {1} {2}: same-time max={3:F4} m; " +
                        "60 Hz stance versus continuation max={4:F4} m at {5:P0} " +
                        "(L={6:F4}, R={7:F4}, socket={8:F4}, pivot={9:F4}; " +
                        "pelvis={10:F4}, ankle={11:F4}).",
                        agent, actionCase.Label,
                        initiallyCrouched ? "crouch->stand" : "stand->crouch",
                        largestInstant.UpperMaximum, largestFrame.UpperMaximum,
                        framePhase, largestFrame.Left, largestFrame.Right,
                        largestFrame.Socket, largestFrame.Pivot,
                        largestFrame.Pelvis, largestFrame.LeftAnkle));
                }
            }
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(model);
        }
    }

    private static Transform Find(GameObject root, string name)
    {
        return Cs2ThirdPersonAnimationProbe.FindBone(root.transform, name);
    }

    private static void Prepare(Cs2WorldAnimation controller, bool crouched)
    {
        controller.Reset();
        controller.SnapMovementState(Vector3.zero, crouched);
    }

    private static void Evaluate(Cs2WorldAnimation controller, bool crouched,
        Cs2WorldAction action, float elapsed, float deltaTime,
        uint sequence = 0)
    {
        controller.Evaluate(Vector3.zero, 0f, 0f, crouched, false,
            action, elapsed, deltaTime, sequence);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static Pose Capture(Transform model, Transform left,
        Transform right, Transform socket, Transform pivot,
        Transform pelvis, Transform ankle)
    {
        return new Pose
        {
            Left = model.InverseTransformPoint(left.position),
            Right = model.InverseTransformPoint(right.position),
            Socket = model.InverseTransformPoint(socket.position),
            Pivot = model.InverseTransformPoint(pivot.position),
            Pelvis = model.InverseTransformPoint(pelvis.position),
            LeftAnkle = model.InverseTransformPoint(ankle.position),
            LeftRotation = Quaternion.Inverse(model.rotation) * left.rotation,
            RightRotation = Quaternion.Inverse(model.rotation) * right.rotation,
            SocketRotation = Quaternion.Inverse(model.rotation) * socket.rotation
        };
    }

    private static Delta Difference(Pose a, Pose b)
    {
        return new Delta
        {
            Left = Vector3.Distance(a.Left, b.Left),
            Right = Vector3.Distance(a.Right, b.Right),
            Socket = Vector3.Distance(a.Socket, b.Socket),
            Pivot = Vector3.Distance(a.Pivot, b.Pivot),
            Pelvis = Vector3.Distance(a.Pelvis, b.Pelvis),
            LeftAnkle = Vector3.Distance(a.LeftAnkle, b.LeftAnkle),
            LeftAngle = Quaternion.Angle(a.LeftRotation, b.LeftRotation),
            RightAngle = Quaternion.Angle(a.RightRotation, b.RightRotation),
            SocketAngle = Quaternion.Angle(a.SocketRotation, b.SocketRotation)
        };
    }
}
