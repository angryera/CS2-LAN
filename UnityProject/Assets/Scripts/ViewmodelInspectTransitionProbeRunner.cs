#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Invokes the same inspect, fire, reload, and idle handlers used by gameplay,
/// and checks the displayed hand pose on each interrupting key action.
/// </summary>
public sealed class ViewmodelInspectTransitionProbeRunner : MonoBehaviour
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private const string ArmKey = "Cs2.ViewmodelInspectTransitionProbe.Armed";

    private MethodInfo startInspect;
    private MethodInfo fire;
    private MethodInfo startReload;
    private MethodInfo playIdle;
    private FieldInfo drawTime;
    private FieldInfo inspectTime;
    private FieldInfo fireCooldown;
    private FieldInfo shotEvent;
    private FieldInfo activeWeapon;
    private FirstPersonViewmodel viewmodel;

    private struct HandPose
    {
        public Vector3 LeftPosition;
        public Quaternion LeftRotation;
        public Vector3 RightPosition;
        public Quaternion RightRotation;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Install()
    {
        if (!SessionState.GetBool(ArmKey, false)) return;
        new GameObject("Viewmodel inspect transition probe")
            .AddComponent<ViewmodelInspectTransitionProbeRunner>();
    }

    private void Start()
    {
        StartCoroutine(Run());
    }

    private IEnumerator Run()
    {
        float deadline = Time.realtimeSinceStartup + 30f;
        while (Time.realtimeSinceStartup < deadline)
        {
            Cs2LocalMatch match = Cs2LocalMatch.Instance;
            if (match != null) viewmodel = match.GetComponent<FirstPersonViewmodel>();
            if (viewmodel != null && Time.time > 0.5f) break;
            yield return null;
        }
        if (viewmodel == null || !Bind())
        {
            Fail("the player viewmodel or its action handlers were unavailable");
            yield break;
        }

        string detail;
        if (!EquipIdle("weapon_ak47", out detail))
        {
            Fail(detail);
            yield break;
        }
        yield return new WaitForSeconds(0.25f);

        if (!CheckInspect("inspect", 0.4f, "InOutQuad", out detail))
        {
            Fail(detail);
            yield break;
        }
        yield return new WaitForSeconds(0.1f);
        if (!CheckInspect("inspect", 0.3f, "InOutQuad", out detail))
        {
            Fail("repeat AK inspect: " + detail);
            yield break;
        }
        yield return null;
        if (!CheckInspect("inspect", 0.3f, "InOutQuad", out detail))
        {
            Fail("repeat during AK blend: " + detail);
            yield break;
        }

        inspectTime.SetValue(viewmodel, 0f);
        playIdle.Invoke(viewmodel, null);
        yield return new WaitForSeconds(0.25f);
        if (!CheckInspect("inspect_03", 0.4f, "InOutQuad", out detail) ||
            !CheckInspect("inspect_03", 0.3f, "InOutQuad", out detail))
        {
            Fail("AK variant restart: " + detail);
            yield break;
        }

        fireCooldown.SetValue(viewmodel, 0f);
        if (!FireWithoutEffects(out detail))
        {
            Fail("fire interrupted inspect with an exception: " + detail);
            yield break;
        }
        if (viewmodel.ActiveSkeletalAction != "fire" || viewmodel.IsInspecting)
        {
            Fail("fire failed to interrupt inspect");
            yield break;
        }
        if (!BlendIs(0f, "Linear", out detail))
        {
            Fail("fire failed to enter immediately from inspect: " + detail);
            yield break;
        }
        if (!ActionUsesImportedLength("fire", out detail))
        {
            Fail("automatic fire clip timing: " + detail);
            yield break;
        }
        yield return null;
        fireCooldown.SetValue(viewmodel, 0f);
        if (!FireWithoutEffects(out detail) ||
            viewmodel.ActiveSkeletalActionTime != 0f ||
            !ActionUsesImportedLength("fire", out detail))
        {
            Fail("automatic fire did not restart at source rate: " + detail);
            yield break;
        }
        if (!CheckInspect("inspect", 0.65f, "InOutQuad", out detail))
        {
            Fail("inspect from attack: " + detail);
            yield break;
        }
        startReload.Invoke(viewmodel, null);
        if (viewmodel.ActiveSkeletalAction != "reload" || viewmodel.IsInspecting)
        {
            Fail("reload failed to interrupt inspect");
            yield break;
        }
        if (!BlendIs(0.2f, "Linear", out detail))
        {
            Fail("reload used the wrong transition: " + detail);
            yield break;
        }
        inspectTime.SetValue(viewmodel, 0f);
        playIdle.Invoke(viewmodel, null);
        if (!BlendIs(0.2f, "Linear", out detail))
        {
            Fail("return to idle: " + detail);
            yield break;
        }

        foreach (string weaponId in new[] { "weapon_knife", "weapon_hegrenade" })
        {
            if (!EquipIdle(weaponId, out detail))
            {
                Fail(detail);
                yield break;
            }
            yield return new WaitForSeconds(0.25f);
            if (!CheckInspect("inspect", 0.4f, "Linear", out detail) ||
                !CheckInspect("inspect", 0.3f, "InOutQuad", out detail))
            {
                Fail(weaponId + " inspect transition: " + detail);
                yield break;
            }
        }

        if (!EquipIdle("weapon_glock", out detail))
        {
            Fail(detail);
            yield break;
        }
        yield return new WaitForSeconds(0.25f);
        fireCooldown.SetValue(viewmodel, 0f);
        if (!FireWithoutEffects(out detail) ||
            viewmodel.ActiveSkeletalAction != "fire" ||
            !ActionUsesImportedLength("fire", out detail))
        {
            Fail("single shot clip timing: " + detail);
            yield break;
        }
        float singleShotLength = viewmodel.ActiveSkeletalActionDuration;
        yield return new WaitForSeconds(singleShotLength + 0.05f);
        if (viewmodel.ActiveSkeletalAction != "idle")
        {
            Fail("single shot did not return to idle after the imported clip ended");
            yield break;
        }

        Debug.Log("CS2 Viewer: viewmodel inspect transition probe passed. " +
            "AK base and alternate variants restarted at frame zero from the displayed " +
            "hand pose; native-rate repeated fire, reload/idle interrupts, and knife/grenade easing matched " +
            "the sourced graph durations.");
        Finish(0);
    }

    private bool Bind()
    {
        Type type = typeof(FirstPersonViewmodel);
        startInspect = type.GetMethod("StartInspect", Private);
        fire = type.GetMethod("Fire", Private);
        startReload = type.GetMethod("StartReload", Private);
        playIdle = type.GetMethod("PlaySkeletalIdle", Private);
        drawTime = type.GetField("drawTime", Private);
        inspectTime = type.GetField("inspectTime", Private);
        fireCooldown = type.GetField("fireCooldown", Private);
        shotEvent = type.GetField("ShotFired", Private);
        activeWeapon = type.GetField("activeWeapon", Private);
        return startInspect != null && fire != null && startReload != null &&
            playIdle != null && drawTime != null && inspectTime != null &&
            fireCooldown != null && shotEvent != null && activeWeapon != null;
    }

    private bool EquipIdle(string weaponId, out string detail)
    {
        if (!viewmodel.EquipWeapon(weaponId))
        {
            detail = weaponId + " viewmodel was unavailable";
            return false;
        }
        object weapon = activeWeapon.GetValue(viewmodel);
        GameObject model = (GameObject)weapon.GetType().GetField("AnimatedModel",
            BindingFlags.Instance | BindingFlags.Public).GetValue(weapon);
        if (model == null)
        {
            detail = weaponId + " has no imported animated model";
            return false;
        }
        drawTime.SetValue(viewmodel, 0f);
        playIdle.Invoke(viewmodel, null);
        detail = null;
        return true;
    }

    private bool CheckInspect(string expectedAction, float expectedBlend,
                              string expectedEasing, out string detail)
    {
        HandPose before = CaptureHands();
        try { startInspect.Invoke(viewmodel, null); }
        catch (Exception error)
        {
            detail = error.GetBaseException().Message;
            return false;
        }
        HandPose after = CaptureHands();
        if (viewmodel.ActiveSkeletalAction != expectedAction ||
            viewmodel.ActiveSkeletalActionTime != 0f || !viewmodel.IsInspecting)
        {
            detail = "wrong action or action time after F: " +
                viewmodel.ActiveSkeletalAction + " at " +
                viewmodel.ActiveSkeletalActionTime;
            return false;
        }
        if (!ActionUsesImportedLength(expectedAction, out detail))
        {
            return false;
        }
        if (!SameHands(before, after))
        {
            detail = "hand pose jumped on F";
            return false;
        }
        return BlendIs(expectedBlend, expectedEasing, out detail);
    }

    private bool ActionUsesImportedLength(string action, out string detail)
    {
        object weapon = activeWeapon.GetValue(viewmodel);
        var clips = (Dictionary<string, AnimationClip>)weapon.GetType()
            .GetField("ActionClips", BindingFlags.Instance | BindingFlags.Public)
            .GetValue(weapon);
        AnimationClip clip;
        if (!clips.TryGetValue(action, out clip) ||
            Mathf.Abs(viewmodel.ActiveSkeletalActionDuration - clip.length) > 0.002f)
        {
            detail = action + " did not use its imported CS2 clip length";
            return false;
        }
        detail = null;
        return true;
    }

    private bool FireWithoutEffects(out string detail)
    {
        object oldEvent = shotEvent.GetValue(viewmodel);
        try
        {
            shotEvent.SetValue(viewmodel, new Action<Cs2WeaponShot>(_ => { }));
            fire.Invoke(viewmodel, new object[] { false });
            detail = null;
            return true;
        }
        catch (Exception error)
        {
            detail = error.GetBaseException().Message;
            return false;
        }
        finally { shotEvent.SetValue(viewmodel, oldEvent); }
    }

    private bool BlendIs(float expectedDuration, string expectedEasing,
                         out string detail)
    {
        object weapon = activeWeapon.GetValue(viewmodel);
        object blend = weapon.GetType().GetField("PoseBlend",
            BindingFlags.Instance | BindingFlags.Public).GetValue(weapon);
        Type type = blend.GetType();
        float duration = (float)type.GetProperty("BlendDuration").GetValue(blend, null);
        string easing = type.GetField("blendEasing", Private).GetValue(blend).ToString();
        detail = "duration " + duration + " easing " + easing;
        return Mathf.Abs(duration - expectedDuration) < 0.001f &&
            easing == expectedEasing;
    }

    private HandPose CaptureHands()
    {
        object weapon = activeWeapon.GetValue(viewmodel);
        GameObject model = (GameObject)weapon.GetType().GetField("AnimatedModel",
            BindingFlags.Instance | BindingFlags.Public).GetValue(weapon);
        Transform left = FindBone(model.transform, "hand_L");
        Transform right = FindBone(model.transform, "hand_R");
        return new HandPose
        {
            LeftPosition = left.localPosition,
            LeftRotation = left.localRotation,
            RightPosition = right.localPosition,
            RightRotation = right.localRotation
        };
    }

    private static bool SameHands(HandPose before, HandPose after)
    {
        return Vector3.Distance(before.LeftPosition, after.LeftPosition) < 0.00001f &&
            Vector3.Distance(before.RightPosition, after.RightPosition) < 0.00001f &&
            Quaternion.Angle(before.LeftRotation, after.LeftRotation) < 0.01f &&
            Quaternion.Angle(before.RightRotation, after.RightRotation) < 0.01f;
    }

    private static Transform FindBone(Transform parent, string name)
    {
        if (parent.name == name) return parent;
        foreach (Transform child in parent)
        {
            Transform found = FindBone(child, name);
            if (found != null) return found;
        }
        return null;
    }

    private static void Fail(string detail)
    {
        Debug.LogError("CS2 Viewer: viewmodel inspect transition probe failed: " + detail);
        Finish(1);
    }

    private static void Finish(int code)
    {
        SessionState.SetBool(ArmKey, false);
        if (Application.isBatchMode) EditorApplication.Exit(code);
        else EditorApplication.ExitPlaymode();
    }
}
#endif
