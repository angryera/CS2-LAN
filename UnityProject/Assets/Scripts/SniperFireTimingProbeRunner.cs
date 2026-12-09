#if UNITY_EDITOR
using System;
using System.Collections;
using System.Reflection;
using UnityEditor;
using UnityEngine;

/// <summary>Exercises the real input resolver without depending on mouse events.</summary>
public sealed class SniperFireTimingProbeRunner : MonoBehaviour
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private const BindingFlags Public = BindingFlags.Instance | BindingFlags.Public;
    private const string ArmKey = "Cs2.SniperFireTimingProbe.Armed";

    private FirstPersonViewmodel viewmodel;
    private Cs2Scope scope;
    private MethodInfo handleCombatButtons;
    private FieldInfo drawTime;
    private FieldInfo fireCooldown;
    private FieldInfo sniperShotQueued;
    private FieldInfo activeWeapon;
    private FieldInfo shotEvent;
    private int shotCount;
    private bool scopedAtShot;
    private Cs2WeaponShot lastShot;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Install()
    {
        if (!SessionState.GetBool(ArmKey, false)) return;
        new GameObject("Sniper fire timing probe")
            .AddComponent<SniperFireTimingProbeRunner>();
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

        try
        {
            Require(viewmodel != null, "player viewmodel was unavailable");
            scope = viewmodel.GetComponent<Cs2Scope>();
            Require(scope != null, "player scope was unavailable");
            Bind();
            object originalShotEvent = shotEvent.GetValue(viewmodel);
            try
            {
                // The real match consumes shots through this event. Record the
                // shot at its firing instant without mutating match state.
                shotEvent.SetValue(viewmodel, new Action<Cs2WeaponShot>(OnShot));
                CheckSameFrameQuickscope();
                CheckFireDuringZoomTransition();
                CheckFireDuringRemainingDraw();
                CheckBufferedEarlyClick();
            }
            finally
            {
                shotEvent.SetValue(viewmodel, originalShotEvent);
            }
            Debug.Log("CS2 Viewer: sniper fire timing probe passed. " +
                "AWP same-frame zoom/fire and zoom-transition shots used scoped state; " +
                "SSG 08 fired at its ready point during draw; an early AWP tap " +
                "fired exactly once when cooldown ended.");
            Finish(0);
        }
        catch (Exception error)
        {
            Debug.LogError("CS2 Viewer: sniper fire timing probe failed: " +
                error.GetBaseException().Message);
            Finish(1);
        }
    }

    private void Bind()
    {
        Type type = typeof(FirstPersonViewmodel);
        handleCombatButtons = type.GetMethod("HandleCombatButtons", Private);
        drawTime = type.GetField("drawTime", Private);
        fireCooldown = type.GetField("fireCooldown", Private);
        sniperShotQueued = type.GetField("sniperShotQueued", Private);
        activeWeapon = type.GetField("activeWeapon", Private);
        shotEvent = type.GetField("ShotFired", Private);
        Require(handleCombatButtons != null && drawTime != null &&
            fireCooldown != null && sniperShotQueued != null &&
            activeWeapon != null && shotEvent != null,
            "sniper input handler or state fields were unavailable");
        Require(handleCombatButtons.GetParameters().Length == 4,
            "sniper input handler signature changed");
    }

    private void EquipReady(string id)
    {
        Require(viewmodel.EquipWeapon(id), id + " viewmodel was unavailable");
        scope.Cancel();
        scope.Tick(1f);
        Require(scope.WeaponId == id && !scope.IsZoomed,
            id + " scope did not reset on equip");
        drawTime.SetValue(viewmodel, 0f);
        fireCooldown.SetValue(viewmodel, 0f);
        sniperShotQueued.SetValue(viewmodel, false);
        shotCount = 0;
        scopedAtShot = false;
    }

    private int Magazine()
    {
        object weapon = activeWeapon.GetValue(viewmodel);
        Require(weapon != null, "active weapon was unavailable");
        FieldInfo field = weapon.GetType().GetField("Magazine", Public);
        Require(field != null, "magazine field was unavailable");
        return (int)field.GetValue(weapon);
    }

    private void Press(bool primaryDown, bool primaryHeld,
        bool secondaryDown, float cooldownAfterFrame)
    {
        handleCombatButtons.Invoke(viewmodel, new object[]
        {
            primaryDown, primaryHeld, secondaryDown, cooldownAfterFrame
        });
    }

    private void CheckSameFrameQuickscope()
    {
        EquipReady("weapon_awp");
        int magazine = Magazine();
        Press(true, true, true, 0f);
        Require(shotCount == 1 && lastShot.WeaponId == "weapon_awp" &&
            scopedAtShot && Magazine() == magazine - 1,
            "same-frame AWP RMB+LMB did not fire one scoped round");
        Require(!scope.IsZoomed, "AWP did not unzoom after its quickscope shot");
    }

    private void CheckFireDuringZoomTransition()
    {
        // The prior shot starts a real cooldown; clear it to isolate the
        // question of whether the camera transition itself delays firing.
        fireCooldown.SetValue(viewmodel, 0f);
        scope.Tick(1f);
        Require(scope.TryCycle(), "AWP could not begin a fresh zoom");
        scope.Tick(0.01f);
        Require(scope.IsZoomed && scope.CurrentSourceFov > 40.1f,
            "AWP zoom transition was already complete");
        int magazine = Magazine();
        shotCount = 0;
        scopedAtShot = false;
        Press(true, true, false, 0f);
        Require(shotCount == 1 && scopedAtShot && Magazine() == magazine - 1,
            "AWP shot was delayed or unscoped during zoom transition");
    }

    private void CheckFireDuringRemainingDraw()
    {
        EquipReady("weapon_ssg08");
        drawTime.SetValue(viewmodel, 0.2f);
        int magazine = Magazine();
        Press(true, true, true, 0f);
        Require(shotCount == 1 && lastShot.WeaponId == "weapon_ssg08" &&
            scopedAtShot && Magazine() == magazine - 1,
            "ready SSG 08 could not fire while its draw pose remained");
        Require((float)drawTime.GetValue(viewmodel) == 0f,
            "SSG 08 kept its draw pose after firing");
    }

    private void CheckBufferedEarlyClick()
    {
        EquipReady("weapon_awp");
        Require(scope.TryCycle(), "AWP could not zoom for buffer check");
        scope.Tick(1f);
        int magazine = Magazine();
        fireCooldown.SetValue(viewmodel, 0.08f);
        Press(true, false, false, 0.08f);
        Require(shotCount == 0 && Magazine() == magazine &&
            (bool)sniperShotQueued.GetValue(viewmodel),
            "early AWP click was not queued during cooldown");
        fireCooldown.SetValue(viewmodel, 0.04f);
        Press(false, false, false, 0.04f);
        Require(shotCount == 0 && Magazine() == magazine,
            "buffered AWP shot bypassed the remaining cooldown");
        fireCooldown.SetValue(viewmodel, 0f);
        Press(false, false, false, 0f);
        Require(shotCount == 1 && scopedAtShot && Magazine() == magazine - 1 &&
            !(bool)sniperShotQueued.GetValue(viewmodel),
            "buffered AWP click did not fire once on readiness");
        Press(false, false, false, 0f);
        Require(shotCount == 1 && Magazine() == magazine - 1,
            "buffered AWP click produced a duplicate shot");
    }

    private void OnShot(Cs2WeaponShot shot)
    {
        shotCount++;
        lastShot = shot;
        scopedAtShot = scope.IsZoomed;
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    private static void Finish(int code)
    {
        SessionState.SetBool(ArmKey, false);
        if (Application.isBatchMode) EditorApplication.Exit(code);
        else EditorApplication.ExitPlaymode();
    }
}
#endif
