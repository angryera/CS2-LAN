#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Exercises the viewmodel's actual Fire method with a cooldown that is 350 ms
/// overdue, the state produced by a held trigger after a frame hitch.
/// </summary>
public sealed class Cs2FiringDeterminismPlayProbeRunner : MonoBehaviour
{
    private const string ArmKey = "Cs2.FiringDeterminismProbe.Armed";
    private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Install()
    {
        if (!SessionState.GetBool(ArmKey, false)) return;
        if (FindObjectOfType<Cs2FiringDeterminismPlayProbeRunner>() != null) return;
        new GameObject("Firing determinism play probe")
            .AddComponent<Cs2FiringDeterminismPlayProbeRunner>();
    }

    private void Start()
    {
        StartCoroutine(Run());
    }

    private IEnumerator Run()
    {
        float deadline = Time.realtimeSinceStartup + 30f;
        FirstPersonViewmodel viewmodel = null;
        while (Time.realtimeSinceStartup < deadline)
        {
            Cs2LocalMatch match = Cs2LocalMatch.Instance;
            if (match != null)
                viewmodel = match.GetComponent<FirstPersonViewmodel>();
            if (viewmodel != null && Time.time > 0.5f) break;
            yield return null;
        }
        if (viewmodel == null)
        {
            Fail("player viewmodel was not created");
            yield break;
        }
        if (!viewmodel.EquipWeapon("weapon_ak47"))
        {
            Fail("AK-47 viewmodel was unavailable");
            yield break;
        }
        viewmodel.ReplenishWeapon("weapon_ak47");

        Type type = typeof(FirstPersonViewmodel);
        MethodInfo fire = type.GetMethod("Fire", PrivateInstance);
        FieldInfo cooldown = type.GetField("fireCooldown", PrivateInstance);
        FieldInfo draw = type.GetField("drawTime", PrivateInstance);
        FieldInfo reload = type.GetField("reloadTime", PrivateInstance);
        FieldInfo utility = type.GetField("utilityUseTime", PrivateInstance);
        FieldInfo primed = type.GetField("grenadePrimed", PrivateInstance);
        FieldInfo shotEvent = type.GetField("ShotFired", PrivateInstance);
        if (fire == null || cooldown == null || draw == null || reload == null ||
            utility == null || primed == null || shotEvent == null)
        {
            Fail("viewmodel fire path could not be inspected");
            yield break;
        }

        Cs2WeaponCatalog.WeaponInfo weapon;
        if (!Cs2WeaponCatalog.TryGet("weapon_ak47", out weapon) || !weapon.Automatic)
        {
            Fail("AK-47 fire interval was unavailable");
            yield break;
        }

        // Replace the event delegate briefly so this cadence check does not
        // damage actors or change the round while testing the presentation path.
        object originalEvent = shotEvent.GetValue(viewmodel);
        List<Cs2WeaponShot> shots = new List<Cs2WeaponShot>();
        shotEvent.SetValue(viewmodel, new Action<Cs2WeaponShot>(shots.Add));
        int roundsBefore = viewmodel.MagazineAmmo;
        const float overdue = 0.35f;
        float now = Time.time;
        string fireError = null;
        try
        {
            draw.SetValue(viewmodel, 0f);
            reload.SetValue(viewmodel, 0f);
            utility.SetValue(viewmodel, 0f);
            primed.SetValue(viewmodel, false);
            cooldown.SetValue(viewmodel, -overdue);

            // The production Update loop has a 12-shot safety cap. Repeated
            // calls here traverse its real Fire/cooldown/event path in one frame.
            for (int i = 0; i < 12; i++)
                fire.Invoke(viewmodel, new object[] { false });
        }
        catch (Exception error)
        {
            fireError = error.GetBaseException().Message;
        }
        finally
        {
            shotEvent.SetValue(viewmodel, originalEvent);
        }
        if (fireError != null)
        {
            Fail("viewmodel Fire threw: " + fireError);
            yield break;
        }

        int expected = Mathf.FloorToInt(overdue / weapon.FireInterval) + 1;
        if (shots.Count != expected || viewmodel.MagazineAmmo != roundsBefore - expected)
        {
            Fail("350 ms hitch produced " + shots.Count + " shots and " +
                (roundsBefore - viewmodel.MagazineAmmo) + " spent rounds; expected " + expected);
            yield break;
        }
        for (int i = 0; i < shots.Count; i++)
        {
            float expectedTime = now - overdue + i * weapon.FireInterval;
            if (shots[i].WeaponId != "weapon_ak47" ||
                Mathf.Abs(shots[i].FireTime - expectedTime) > 0.002f ||
                (i > 0 && shots[i].InputSequence != shots[i - 1].InputSequence + 1))
            {
                Fail("hitch shot " + (i + 1) + " had wrong time, sequence, or weapon");
                yield break;
            }
        }

        Debug.Log("CS2 Viewer: firing determinism play probe passed. " +
            shots.Count + " AK shots retained " + weapon.FireInterval.ToString("0.000") +
            " s cadence through a 350 ms hitch, with matching ammo and sequences.");
        Finish(0);
    }

    private static void Fail(string detail)
    {
        Debug.LogError("CS2 Viewer: firing determinism play probe failed: " + detail);
        Finish(1);
    }

    private static void Finish(int exitCode)
    {
        SessionState.SetBool(ArmKey, false);
        if (Application.isBatchMode) EditorApplication.Exit(exitCode);
        else EditorApplication.ExitPlaymode();
    }
}
#endif
