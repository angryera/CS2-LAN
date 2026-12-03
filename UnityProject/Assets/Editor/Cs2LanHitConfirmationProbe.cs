using System;
using System.Collections;
using System.Reflection;
using UnityEditor;
using UnityEngine;

/// <summary>Checks that LAN shot confirmations present once and never own vitals.</summary>
public static class Cs2LanHitConfirmationProbe
{
    private const BindingFlags Instance = BindingFlags.Instance |
        BindingFlags.Public | BindingFlags.NonPublic;

    [MenuItem("Tools/CS2 Viewer/Probe LAN Hit Confirmation")]
    public static void RunBatch()
    {
        try
        {
            Verify();
            Debug.Log("CS2 Viewer: LAN hit confirmation probe passed: " +
                "cosmetic only, duplicate suppression, shotgun identity, round reset.");
            if (Application.isBatchMode) EditorApplication.Exit(0);
        }
        catch (Exception exception)
        {
            Debug.LogError("CS2 Viewer: LAN hit confirmation probe failed: " +
                exception);
            if (Application.isBatchMode) EditorApplication.Exit(1);
            else throw;
        }
    }

    private static void Verify()
    {
        GameObject owner = new GameObject("LAN hit feedback owner");
        GameObject attackerObject = new GameObject("LAN hit attacker");
        GameObject victimObject = new GameObject("LAN hit victim");
        owner.transform.position = new Vector3(10000f, 10000f, 10000f);
        victimObject.transform.position = owner.transform.position;
        try
        {
            Cs2Damageable attacker = attackerObject.AddComponent<Cs2Damageable>();
            Cs2Damageable victim = victimObject.AddComponent<Cs2Damageable>();
            victimObject.AddComponent<SphereCollider>();
            victim.ResetVitals(83, 47, true);
            Cs2HitFeedback feedback = owner.AddComponent<Cs2HitFeedback>();
            EnsureAwake(feedback);

            Cs2LanHitConfirmation hit = new Cs2LanHitConfirmation
            {
                InputSequence = 9001,
                PelletIndex = 0,
                ImpactIndex = 0,
                WeaponId = "weapon_ak47",
                Attacker = attacker,
                Victim = victim,
                Point = victim.transform.position + Vector3.up,
                Normal = Vector3.back,
                IncomingDirection = Vector3.forward,
                HealthDamage = 22,
                ArmorDamage = 8,
                Headshot = true,
                HelmetProtected = true,
                WasArmored = true
            };
            int before = PresentationGeneration(feedback);
            feedback.PresentLanConfirmed(hit);
            int first = PresentationGeneration(feedback);
            Require(first > before && ConfirmedCount(feedback) == 1,
                "first host hit did not present once");
            Require(victim.Health == 83 && victim.Armor == 47 &&
                victim.HasHelmet && victim.IsAlive,
                "cosmetic confirmation mutated client vitals");

            feedback.PresentLanConfirmed(hit);
            Require(PresentationGeneration(feedback) == first &&
                ConfirmedCount(feedback) == 1,
                "duplicate host packet replayed hit feedback");

            hit.PelletIndex = 1;
            feedback.PresentLanConfirmed(hit);
            Require(PresentationGeneration(feedback) > first &&
                ConfirmedCount(feedback) == 2,
                "second shotgun pellet collided with first impact");
            hit.PelletIndex = 0;
            hit.ImpactIndex = 1;
            feedback.PresentLanConfirmed(hit);
            Require(ConfirmedCount(feedback) == 3,
                "second penetration impact collided with first impact");

            hit.InputSequence = 0;
            feedback.PresentLanConfirmed(hit);
            hit.InputSequence = 9002;
            hit.Victim = null;
            feedback.PresentLanConfirmed(hit);
            Require(ConfirmedCount(feedback) == 3,
                "invalid confirmation entered presentation history");
            Require(victim.Health == 83 && victim.Armor == 47,
                "multiple cosmetic confirmations mutated client vitals");

            feedback.ResetForRound();
            Require(ConfirmedCount(feedback) == 0,
                "round reset retained LAN confirmation history");
            hit = new Cs2LanHitConfirmation
            {
                InputSequence = 9001,
                Victim = victim,
                Attacker = attacker,
                Point = victim.transform.position,
                Normal = Vector3.back,
                HealthDamage = 1,
                WeaponId = "weapon_glock"
            };
            feedback.PresentLanConfirmed(hit);
            Require(ConfirmedCount(feedback) == 1 &&
                victim.Health == 83 && victim.Armor == 47,
                "new round could not present the same sequence without damage");
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(owner);
            UnityEngine.Object.DestroyImmediate(victimObject);
            UnityEngine.Object.DestroyImmediate(attackerObject);
        }
    }

    private static void EnsureAwake(Cs2HitFeedback feedback)
    {
        if (Field(feedback, "visuals") != null) return;
        MethodInfo awake = typeof(Cs2HitFeedback).GetMethod("Awake", Instance);
        Require(awake != null, "feedback initializer was not found");
        awake.Invoke(feedback, null);
    }

    private static int ConfirmedCount(Cs2HitFeedback feedback)
    {
        object set = Field(feedback, "confirmed");
        PropertyInfo count = set.GetType().GetProperty("Count", Instance);
        Require(count != null, "confirmed history count was not found");
        return (int)count.GetValue(set, null);
    }

    private static int PresentationGeneration(Cs2HitFeedback feedback)
    {
        return SumGeneration(Field(feedback, "visuals"), "bursts") +
            SumGeneration(Field(feedback, "audioPlayer"), "voices");
    }

    private static int SumGeneration(object presenter, string listName)
    {
        Require(presenter != null, "feedback presenter was not initialized");
        int total = 0;
        foreach (object item in (IEnumerable)Field(presenter, listName))
            total += (int)Field(item, "Generation");
        return total;
    }

    private static object Field(object owner, string name)
    {
        FieldInfo field = owner.GetType().GetField(name, Instance);
        Require(field != null, "field was not found: " + name);
        return field.GetValue(owner);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
