using System;
using System.Collections;
using System.Reflection;
using UnityEditor;
using UnityEngine;

/// <summary>Exercises feedback pools with sixty rapid confirmed body impacts.</summary>
public static class Cs2HitFeedbackSustainedProbe
{
    private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
    private const BindingFlags AnyInstance = BindingFlags.Instance |
        BindingFlags.Public | BindingFlags.NonPublic;

    [MenuItem("Tools/CS2 Viewer/Probe Sustained Hit Feedback")]
    public static void RunBatch()
    {
        try
        {
            VerifySustainedFeedback();
            Debug.Log("CS2 Viewer: sustained hit feedback probe passed: sixty " +
                "confirmed body impacts, bounded visual/audio pools, and round reset.");
            if (Application.isBatchMode) EditorApplication.Exit(0);
        }
        catch (Exception exception)
        {
            Debug.LogError("CS2 Viewer: sustained hit feedback probe failed: " + exception);
            if (Application.isBatchMode) EditorApplication.Exit(1);
            else throw;
        }
    }

    private static void VerifySustainedFeedback()
    {
        GameObject owner = new GameObject("CS2 sustained feedback owner");
        GameObject attackerObject = new GameObject("CS2 sustained feedback attacker");
        GameObject victimObject = new GameObject("CS2 sustained feedback victim");
        owner.transform.position = new Vector3(10000f, 10000f, 10000f);
        victimObject.transform.position = owner.transform.position;
        try
        {
            Cs2Damageable attacker = attackerObject.AddComponent<Cs2Damageable>();
            Cs2Damageable victim = victimObject.AddComponent<Cs2Damageable>();
            Collider collider = victimObject.AddComponent<SphereCollider>();
            Cs2HitFeedback feedback = owner.AddComponent<Cs2HitFeedback>();
            EnsureAwake(feedback);

            // Load official media before measuring the rapid sequence.
            victim.ResetVitals(100, 0, false);
            ConfirmBodyHit(feedback, attacker, victim, collider, 900);
            feedback.ResetForRound();
            victim.ResetVitals(100, 0, false);

            object visuals = Field(feedback, "visuals");
            object audio = Field(feedback, "audioPlayer");
            Require(visuals != null && audio != null,
                "feedback presenters were not initialized");
            for (int i = 0; i < 60; i++)
                ConfirmBodyHit(feedback, attacker, victim, collider, 1000 + i);

            IList bursts = ListField(visuals, "bursts");
            IList voices = ListField(audio, "voices");
            Require(victim.Health == 40 && victim.IsAlive,
                "sixty confirmed hits did not remove exactly sixty health");
            Require(bursts.Count > 0 && bursts.Count <= 48,
                "visual burst pool exceeded 48 slots: " + bursts.Count);
            Require(voices.Count > 0 && voices.Count <= 32,
                "audio voice pool exceeded 32 slots: " + voices.Count);
            Require(HasActiveBurst(bursts),
                "rapid confirmed hits did not leave any active visual burst");

            feedback.ResetForRound();
            Require(feedback.PendingPredictionCount == 0,
                "round reset retained a pending prediction");
            for (int i = 0; i < bursts.Count; i++)
            {
                object burst = bursts[i];
                ParticleSystem system = (ParticleSystem)Field(burst, "System");
                Require(system != null && !system.isPlaying &&
                    system.particleCount == 0 &&
                    (float)Field(burst, "AvailableAt") == 0f,
                    "round reset retained an active visual burst");
            }
            for (int i = 0; i < voices.Count; i++)
            {
                object voice = voices[i];
                AudioSource source = (AudioSource)Field(voice, "Source");
                AudioSource booster = (AudioSource)Field(voice, "Booster");
                Require(source != null && !source.isPlaying &&
                    (booster == null || !booster.isPlaying) &&
                    (float)Field(voice, "AvailableAt") == 0f &&
                    Field(voice, "EventName") == null,
                    "round reset retained an active audio voice");
            }
            IList decals = ListField(visuals, "decals");
            for (int i = 0; i < decals.Count; i++)
            {
                GameObject decal = (GameObject)Field(decals[i], "Object");
                Require(decal == null || !decal.activeSelf,
                    "round reset retained an active blood decal");
            }
            Require(victim.Health == 40,
                "cosmetic round reset changed authoritative health");
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(owner);
            UnityEngine.Object.DestroyImmediate(victimObject);
            UnityEngine.Object.DestroyImmediate(attackerObject);
        }
    }

    private static void ConfirmBodyHit(Cs2HitFeedback feedback,
        Cs2Damageable attacker, Cs2Damageable victim, Collider collider,
        int shotId)
    {
        Vector3 point = victim.transform.position + Vector3.up * 0.1f;
        Cs2DamageResult damage = victim.ApplyHit(new Cs2Hit
        {
            Damage = 1,
            ArmorPenetration = 1f,
            Headshot = false,
            WeaponId = "weapon_glock",
            Attacker = attacker,
            Point = point,
            Normal = Vector3.back,
            HitDirection = Vector3.forward,
            ShotId = shotId,
            PelletIndex = 0,
            ImpactIndex = 0
        });
        Require(damage.Applied && !damage.Killed && damage.HealthDamage == 1,
            "body hit did not apply exactly one nonlethal health damage");
        feedback.PresentConfirmed(new Cs2ShotImpactReport
        {
            ShotId = shotId,
            PelletIndex = 0,
            ImpactIndex = 0,
            Victim = victim,
            Collider = collider,
            Material = Cs2BulletMaterial.Flesh,
            Point = point,
            Normal = Vector3.back,
            IncomingDirection = Vector3.forward,
            HealthDamage = damage.HealthDamage,
            Headshot = false,
            Damage = damage
        });
    }

    private static bool HasActiveBurst(IList bursts)
    {
        for (int i = 0; i < bursts.Count; i++)
        {
            object burst = bursts[i];
            if ((int)Field(burst, "Generation") > 0 &&
                (float)Field(burst, "AvailableAt") > Time.unscaledTime)
                return true;
        }
        return false;
    }

    private static void EnsureAwake(Cs2HitFeedback feedback)
    {
        if (Field(feedback, "visuals") != null) return;
        MethodInfo awake = typeof(Cs2HitFeedback).GetMethod("Awake", PrivateInstance);
        Require(awake != null, "feedback initializer was not found");
        awake.Invoke(feedback, null);
    }

    private static object Field(object owner, string name)
    {
        FieldInfo field = owner.GetType().GetField(name, AnyInstance);
        Require(field != null, "feedback field was not found: " + name);
        return field.GetValue(owner);
    }

    private static IList ListField(object owner, string name)
    {
        IList list = Field(owner, name) as IList;
        Require(list != null, "feedback pool was not found: " + name);
        return list;
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
