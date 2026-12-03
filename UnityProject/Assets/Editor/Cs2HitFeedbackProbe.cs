using System;
using System.Collections;
using System.Reflection;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Edit Mode contract probe for resolved hit metadata and cosmetic prediction.
/// Run with -executeMethod Cs2HitFeedbackProbe.RunBatch.
/// </summary>
public static class Cs2HitFeedbackProbe
{
    private const BindingFlags PrivateStatic = BindingFlags.NonPublic | BindingFlags.Static;
    private const BindingFlags PrivateInstance = BindingFlags.NonPublic | BindingFlags.Instance;

    [MenuItem("Tools/CS2 Viewer/Probe Hit Feedback")]
    public static void RunBatch()
    {
        try
        {
            VerifyDamageResults();
            VerifyPredictionReconciliation();
            VerifyOfficialHeadshotIcon();
            VerifyHelmetBloodSprite();
            Debug.Log("CS2 Viewer: hit feedback probe passed: damage classification, " +
                "metadata, prediction, impact and shot rejection, confirmation, round reset, " +
                "the official headshot icon, and helmet spark/blood emission.");
            if (Application.isBatchMode) EditorApplication.Exit(0);
        }
        catch (Exception exception)
        {
            Debug.LogError("CS2 Viewer: hit feedback probe failed: " + exception);
            if (Application.isBatchMode) EditorApplication.Exit(1);
            else throw;
        }
    }

    private static void VerifyDamageResults()
    {
        GameObject attackerObject = new GameObject("CS2 hit probe attacker");
        GameObject victimObject = new GameObject("CS2 hit probe victim");
        try
        {
            Cs2Damageable attacker = attackerObject.AddComponent<Cs2Damageable>();
            Cs2Damageable victim = victimObject.AddComponent<Cs2Damageable>();
            int damagedEvents = 0;
            int deathEvents = 0;
            victim.Damaged += (body, result) =>
            {
                Require(body == victim && result.Victim == victim,
                    "Damaged event lost the victim");
                damagedEvents++;
            };
            victim.Died += (body, result) =>
            {
                Require(body == victim && result.Killed,
                    "Died event did not carry a lethal result");
                deathEvents++;
            };

            victim.ResetVitals(100, 0, false);
            Cs2DamageResult bodyHit = victim.ApplyHit(Hit(attacker, 101, 0, 0,
                20, false, 0.5f));
            Require(bodyHit.Applied && !bodyHit.Headshot && !bodyHit.WasArmored &&
                !bodyHit.HelmetProtected && !bodyHit.Killed &&
                bodyHit.HealthDamage == 20 && bodyHit.ArmorDamage == 0 &&
                bodyHit.HealthRemaining == 80 && bodyHit.ArmorRemaining == 0,
                "unarmored body result is incorrect");
            Require(Classification(bodyHit) == "Body", "body classification is incorrect");
            Require(EventName(bodyHit) == "Player.DamageBody.Onlooker",
                "body sound event is incorrect");
            Require(EventName(bodyHit, 0) == "Player.DamageBody.AttackerFeedback" &&
                EventName(bodyHit, 1) == "Player.DamageBody.Victim",
                "attacker or victim body sound event is incorrect");
            Require(bodyHit.Attacker == attacker && bodyHit.Victim == victim &&
                bodyHit.WeaponId == "weapon_ak47" && bodyHit.ShotId == 101 &&
                bodyHit.PelletIndex == 0 && bodyHit.ImpactIndex == 0 &&
                bodyHit.PenetratedSurface && bodyHit.ThroughSmoke &&
                bodyHit.Point == new Vector3(10000f, 10000f, 10000f) &&
                bodyHit.Normal == Vector3.up && bodyHit.HitDirection == Vector3.forward,
                "shot identity or impact metadata was lost");

            victim.ResetVitals(100, 100, true);
            Cs2DamageResult armoredBody = victim.ApplyHit(Hit(attacker, 102, 0, 0,
                20, false, 0.5f));
            Require(armoredBody.Applied && armoredBody.WasArmored &&
                !armoredBody.HelmetProtected && !armoredBody.Headshot &&
                armoredBody.HealthDamage == 10 && armoredBody.ArmorDamage == 5 &&
                armoredBody.HealthRemaining == 90 && armoredBody.ArmorRemaining == 95,
                "armored torso result is incorrect");
            Require(Classification(armoredBody) == "ArmoredBody",
                "armored torso classification is incorrect");
            Require(EventName(armoredBody) == "Player.DamageBodyArmor.Onlooker",
                "armored torso sound event is incorrect");

            victim.ResetVitals(100, 100, false);
            Cs2DamageResult bareHead = victim.ApplyHit(Hit(attacker, 103, 0, 0,
                20, true, 0.5f));
            Require(bareHead.Applied && bareHead.Headshot && !bareHead.WasArmored &&
                !bareHead.HelmetProtected && bareHead.HealthDamage == 20 &&
                bareHead.ArmorDamage == 0 && bareHead.HealthRemaining == 80 &&
                bareHead.ArmorRemaining == 100,
                "unprotected head result is incorrect");
            Require(Classification(bareHead) == "Head", "head classification is incorrect");
            Require(EventName(bareHead) == "Player.DamageHeadShot.Onlooker",
                "head sound event is incorrect");

            victim.ResetVitals(100, 100, true);
            Cs2DamageResult helmetHead = victim.ApplyHit(Hit(attacker, 104, 0, 0,
                20, true, 0.5f));
            Require(helmetHead.Applied && helmetHead.Headshot && helmetHead.WasArmored &&
                helmetHead.HelmetProtected && helmetHead.HealthDamage == 10 &&
                helmetHead.ArmorDamage == 5 && helmetHead.HealthRemaining == 90 &&
                helmetHead.ArmorRemaining == 95,
                "helmet head result is incorrect");
            Require(Classification(helmetHead) == "HelmetHead",
                "helmet classification is incorrect");
            Require(EventName(helmetHead) == "Player.DamageHeadShotArmor.Onlooker",
                "helmet sound event is incorrect");
            Require(EventName(helmetHead, 0) ==
                "Player.DamageHeadShotArmor.AttackerFeedback" &&
                EventName(helmetHead, 1) == "Player.DamageHeadShotArmor.Victim",
                "attacker or victim helmet sound event is incorrect");

            victim.ResetVitals(8, 0, false);
            Cs2DamageResult lethalBody = victim.ApplyHit(Hit(attacker, 105, 0, 0,
                20, false, 1f));
            Require(lethalBody.Applied && lethalBody.Killed && !lethalBody.Headshot &&
                lethalBody.HealthDamage == 8 && lethalBody.HealthRemaining == 0 &&
                Classification(lethalBody) == "Body" &&
                EventName(lethalBody) == "Player.DeathBody.Onlooker",
                "lethal body result or event is incorrect");
            Cs2DamageResult afterDeath = victim.ApplyHit(Hit(attacker, 106, 0, 0,
                20, false, 1f));
            Require(!afterDeath.Applied && afterDeath.HealthDamage == 0 &&
                damagedEvents == 5 && deathEvents == 1,
                "a hit on an already dead victim applied damage or repeated death");

            victim.ResetVitals(8, 0, false);
            Cs2DamageResult lethalHead = victim.ApplyHit(Hit(attacker, 107, 0, 0,
                20, true, 1f));
            Require(lethalHead.Applied && lethalHead.Killed && lethalHead.Headshot &&
                lethalHead.HealthDamage == 8 && lethalHead.HealthRemaining == 0 &&
                Classification(lethalHead) == "Head" &&
                EventName(lethalHead) == "Player.DeathHeadShot.Onlooker" &&
                damagedEvents == 6 && deathEvents == 2,
                "lethal head result or event is incorrect");

            victim.ResetVitals(8, 100, true);
            Cs2DamageResult lethalArmoredBody = victim.ApplyHit(Hit(attacker,
                108, 0, 0, 20, false, 1f));
            Require(lethalArmoredBody.Applied && lethalArmoredBody.Killed &&
                lethalArmoredBody.WasArmored && !lethalArmoredBody.HelmetProtected &&
                Classification(lethalArmoredBody) == "ArmoredBody" &&
                EventName(lethalArmoredBody) == "Player.DeathBodyArmor.Onlooker" &&
                damagedEvents == 7 && deathEvents == 3,
                "lethal armored torso result or event is incorrect");

            victim.ResetVitals(8, 100, true);
            Cs2DamageResult lethalHelmetHead = victim.ApplyHit(Hit(attacker,
                109, 0, 0, 20, true, 1f));
            Require(lethalHelmetHead.Applied && lethalHelmetHead.Killed &&
                lethalHelmetHead.Headshot && lethalHelmetHead.HelmetProtected &&
                Classification(lethalHelmetHead) == "HelmetHead" &&
                EventName(lethalHelmetHead) == "Player.DeathHeadShotArmor.Onlooker" &&
                damagedEvents == 8 && deathEvents == 4,
                "lethal helmet result or event is incorrect");
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(victimObject);
            UnityEngine.Object.DestroyImmediate(attackerObject);
        }
    }

    private static void VerifyPredictionReconciliation()
    {
        GameObject owner = new GameObject("CS2 hit probe feedback owner");
        GameObject attackerObject = new GameObject("CS2 hit probe prediction attacker");
        GameObject victimObject = new GameObject("CS2 hit probe prediction victim");
        GameObject otherObject = new GameObject("CS2 hit probe other victim");
        owner.transform.position = new Vector3(10000f, 10000f, 10000f);
        victimObject.transform.position = owner.transform.position;
        otherObject.transform.position = owner.transform.position;
        try
        {
            Cs2Damageable attacker = attackerObject.AddComponent<Cs2Damageable>();
            Cs2Damageable victim = victimObject.AddComponent<Cs2Damageable>();
            Cs2Damageable otherVictim = otherObject.AddComponent<Cs2Damageable>();
            victimObject.AddComponent<SphereCollider>();
            otherObject.AddComponent<SphereCollider>();
            Cs2HitFeedback feedback = owner.AddComponent<Cs2HitFeedback>();
            EnsureAwake(feedback);
            victim.ResetVitals(100, 0, false);

            Cs2ShotImpactReport first = PredictedImpact(attacker, victim, 201, 0, 0,
                false, false);
            Cs2ShotImpactReport unkeyed = first;
            unkeyed.ShotId = 0;
            feedback.PresentPredicted(unkeyed);
            Cs2ShotImpactReport exitImpact = first;
            exitImpact.Exit = true;
            feedback.PresentPredicted(exitImpact);
            feedback.PresentConfirmed(first); // A predicted result is not authoritative.
            Require(feedback.PendingPredictionCount == 0,
                "unkeyed, exit, or unapplied impact entered reconciliation");
            feedback.PresentPredicted(first);
            Require(feedback.PendingPredictionCount == 0,
                "body prediction played while its setting was disabled");
            feedback.PredictBodyEffects = true;
            feedback.PresentPredicted(first);
            feedback.PresentPredicted(first);
            Require(feedback.PendingPredictionCount == 1 && victim.Health == 100,
                "body prediction duplicated or changed authoritative health");
            int firstPresentation = PresentationGeneration(feedback);
            Require(firstPresentation > 0,
                "predicted body hit did not create a sourced visual or audio presentation");

            Cs2ShotImpactReport secondPellet = PredictedImpact(attacker, victim,
                201, 1, 0, false, false);
            feedback.PresentPredicted(secondPellet);
            Require(feedback.PendingPredictionCount == 2,
                "distinct shotgun pellet collided with the first prediction");
            Cs2ShotImpactReport secondImpact = PredictedImpact(attacker, victim,
                201, 0, 1, false, false);
            feedback.PresentPredicted(secondImpact);
            Require(feedback.PendingPredictionCount == 3,
                "distinct impact in the same pellet collided with the first prediction");
            Require(feedback.RejectPrediction(201, 0, 1, victim) &&
                feedback.PendingPredictionCount == 2,
                "impact index did not identify its prediction");
            Require(!feedback.RejectPrediction(201, 1, 0, otherVictim) &&
                feedback.RejectPrediction(201, 1, 0, victim) &&
                !feedback.RejectPrediction(201, 1, 0, victim) &&
                feedback.PendingPredictionCount == 1,
                "prediction rejection did not use the full impact identity");

            Cs2DamageResult confirmedDamage = victim.ApplyHit(Hit(attacker,
                201, 0, 0, 20, false, 1f));
            Cs2ShotImpactReport confirmed = ConfirmedImpact(first, confirmedDamage);
            int beforeConfirmation = PresentationGeneration(feedback);
            feedback.PresentConfirmed(confirmed);
            Require(feedback.PendingPredictionCount == 0 && victim.Health == 80,
                "matching confirmation did not consume prediction exactly once");
            Require(PresentationGeneration(feedback) == beforeConfirmation,
                "matching confirmation replayed the predicted visual or audio");
            feedback.PresentConfirmed(confirmed);
            feedback.PresentPredicted(first);
            Require(feedback.PendingPredictionCount == 0 &&
                PresentationGeneration(feedback) == beforeConfirmation,
                "duplicate or delayed prediction replayed a confirmed impact");

            Cs2ShotImpactReport predictedKill = PredictedImpact(attacker, victim,
                202, 0, 0, true, true);
            feedback.PredictKillRagdolls = false;
            feedback.PresentPredicted(predictedKill);
            Require(feedback.PendingPredictionCount == 0,
                "head prediction played while its setting was disabled");
            feedback.PredictKillRagdolls = true;
            int beforeRagdollOnly = PresentationGeneration(feedback);
            feedback.PresentPredicted(predictedKill);
            Require(feedback.PendingPredictionCount == 1 &&
                PresentationGeneration(feedback) == beforeRagdollOnly &&
                victim.Health == 80 && victim.IsAlive,
                "ragdoll-only prediction played impact effects or changed health");
            Require(feedback.RejectPrediction(202, 0, 0, victim) &&
                feedback.PendingPredictionCount == 0,
                "ragdoll-only prediction could not be rejected");
            feedback.PredictHeadEffects = true;
            feedback.PresentPredicted(predictedKill);
            Require(feedback.PendingPredictionCount == 1 && victim.Health == 80 &&
                victim.IsAlive &&
                PresentationGeneration(feedback) > beforeRagdollOnly,
                "predicted kill changed authoritative victim state");
            Cs2DamageResult correctedDamage = victim.ApplyHit(Hit(attacker,
                202, 0, 0, 10, false, 1f));
            int beforeCorrection = PresentationGeneration(feedback);
            feedback.PresentConfirmed(ConfirmedImpact(predictedKill, correctedDamage));
            Require(feedback.PendingPredictionCount == 0 && victim.Health == 70 &&
                victim.IsAlive &&
                PresentationGeneration(feedback) > beforeCorrection,
                "incorrect head or kill prediction was not reconciled");

            Cs2ShotImpactReport wrongVictim = PredictedImpact(attacker, victim,
                204, 0, 0, false, false);
            feedback.PresentPredicted(wrongVictim);
            Require(feedback.PendingPredictionCount == 1,
                "wrong-victim setup did not create a prediction");
            otherVictim.ResetVitals(100, 0, false);
            Cs2DamageResult otherDamage = otherVictim.ApplyHit(Hit(attacker,
                204, 0, 0, 20, false, 1f));
            Cs2ShotImpactReport actualOther = PredictedImpact(attacker,
                otherVictim, 204, 0, 0, false, false);
            int beforeVictimCorrection = PresentationGeneration(feedback);
            feedback.PresentConfirmed(ConfirmedImpact(actualOther, otherDamage));
            Require(feedback.PendingPredictionCount == 0 &&
                !feedback.RejectPrediction(204, 0, 0, victim) &&
                victim.Health == 70 && otherVictim.Health == 80 &&
                PresentationGeneration(feedback) > beforeVictimCorrection,
                "confirmation for another victim retained or replayed the stale prediction");

            Cs2ShotImpactReport movedImpact = PredictedImpact(attacker, victim,
                205, 0, 0, false, false);
            feedback.PresentPredicted(movedImpact);
            Require(feedback.PendingPredictionCount == 1,
                "moved-impact setup did not create a prediction");
            Cs2DamageResult movedDamage = victim.ApplyHit(Hit(attacker,
                205, 0, 0, 10, false, 1f));
            Cs2ShotImpactReport actualMoved = ConfirmedImpact(movedImpact,
                movedDamage);
            actualMoved.Point += Vector3.right * 0.25f;
            int beforeMovedCorrection = PresentationGeneration(feedback);
            feedback.PresentConfirmed(actualMoved);
            Require(feedback.PendingPredictionCount == 0 && victim.Health == 60 &&
                PresentationGeneration(feedback) > beforeMovedCorrection,
                "changed confirmed impact point reused the predicted presentation");

            Cs2ShotImpactReport predictedSurface = PredictedImpact(attacker,
                victim, 206, 0, 0, false, false);
            feedback.PresentPredicted(predictedSurface);
            Require(feedback.PendingPredictionCount == 1,
                "surface-confirmation setup did not create a prediction");
            Cs2ShotImpactReport actualSurface = predictedSurface;
            actualSurface.Victim = null;
            actualSurface.Collider = null;
            actualSurface.Damage = default(Cs2DamageResult);
            int beforeSurface = PresentationGeneration(feedback);
            feedback.PresentConfirmed(actualSurface);
            Require(feedback.PendingPredictionCount == 0 &&
                !feedback.RejectPrediction(206, 0, 0, victim) &&
                victim.Health == 60 &&
                PresentationGeneration(feedback) == beforeSurface,
                "surface confirmation did not reject the predicted player hit");

            // The authoritative shot can complete with no impact reports at all.
            Cs2ShotImpactReport missedBody = PredictedImpact(attacker, victim,
                207, 0, 0, false, false);
            Cs2ShotImpactReport missedKill = PredictedImpact(attacker, victim,
                207, 1, 0, true, true);
            Cs2ShotImpactReport nextShot = PredictedImpact(attacker, victim,
                208, 0, 0, false, false);
            feedback.PresentPredicted(missedBody);
            feedback.PresentPredicted(missedKill);
            feedback.PresentPredicted(nextShot);
            Require(feedback.PendingPredictionCount == 3 &&
                victim.Health == 60 && victim.IsAlive,
                "complete-miss setup did not retain both pellet predictions and a separate shot");
            feedback.RejectUnconfirmedShot(0);
            Require(feedback.PendingPredictionCount == 3,
                "unkeyed shot-wide rejection cleared predictions");
            feedback.RejectUnconfirmedShot(207);
            Require(feedback.PendingPredictionCount == 1 &&
                !feedback.RejectPrediction(207, 0, 0, victim) &&
                !feedback.RejectPrediction(207, 1, 0, victim) &&
                victim.Health == 60 && victim.IsAlive,
                "complete miss retained a body or predicted kill effect");
            Require(feedback.RejectPrediction(208, 0, 0, victim) &&
                feedback.PendingPredictionCount == 0,
                "shot-wide rejection affected another shot ID");

            Cs2ShotImpactReport roundPending = PredictedImpact(attacker, victim,
                203, 0, 0, false, false);
            feedback.PresentPredicted(roundPending);
            Require(feedback.PendingPredictionCount == 1,
                "round reset setup did not create a prediction");
            feedback.ResetForRound();
            Require(feedback.PendingPredictionCount == 0 &&
                !feedback.RejectPrediction(203, 0, 0, victim),
                "round reset retained a pending prediction");
            feedback.PresentPredicted(first);
            Require(feedback.PendingPredictionCount == 1,
                "round reset retained the duplicate-confirmation history");
            feedback.ResetForRound();
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(owner);
            UnityEngine.Object.DestroyImmediate(otherObject);
            UnityEngine.Object.DestroyImmediate(victimObject);
            UnityEngine.Object.DestroyImmediate(attackerObject);
        }
    }

    private static Cs2Hit Hit(Cs2Damageable attacker, int shotId, int pellet,
        int impact, int damage, bool headshot, float armorPenetration)
    {
        return new Cs2Hit
        {
            Damage = damage,
            ArmorPenetration = armorPenetration,
            Headshot = headshot,
            WeaponId = "weapon_ak47",
            Attacker = attacker,
            Point = new Vector3(10000f, 10000f, 10000f),
            Normal = Vector3.up,
            HitDirection = Vector3.forward,
            ShotId = shotId,
            PelletIndex = pellet,
            ImpactIndex = impact,
            PenetratedSurface = true,
            ThroughSmoke = true
        };
    }

    private static Cs2ShotImpactReport PredictedImpact(Cs2Damageable attacker,
        Cs2Damageable victim, int shotId, int pellet, int impact, bool head,
        bool killed)
    {
        return new Cs2ShotImpactReport
        {
            ShotId = shotId,
            PelletIndex = pellet,
            ImpactIndex = impact,
            Victim = victim,
            Collider = victim.GetComponent<Collider>(),
            Point = victim.transform.position + Vector3.up,
            Normal = Vector3.up,
            IncomingDirection = Vector3.forward,
            Headshot = head,
            Damage = new Cs2DamageResult
            {
                Attacker = attacker,
                Victim = victim,
                Headshot = head,
                Killed = killed,
                WeaponId = "weapon_ak47",
                ShotId = shotId,
                PelletIndex = pellet,
                ImpactIndex = impact,
                Point = victim.transform.position + Vector3.up,
                Normal = Vector3.up,
                HitDirection = Vector3.forward
            }
        };
    }

    private static Cs2ShotImpactReport ConfirmedImpact(Cs2ShotImpactReport predicted,
        Cs2DamageResult result)
    {
        predicted.Damage = result;
        predicted.Headshot = result.Headshot;
        predicted.HealthDamage = result.HealthDamage;
        predicted.ArmorDamage = result.ArmorDamage;
        return predicted;
    }

    private static void EnsureAwake(Cs2HitFeedback feedback)
    {
        FieldInfo field = typeof(Cs2HitFeedback).GetField("visuals", PrivateInstance);
        Require(field != null, "feedback visual state was not found");
        if (field.GetValue(feedback) != null) return;
        MethodInfo awake = typeof(Cs2HitFeedback).GetMethod("Awake", PrivateInstance);
        Require(awake != null, "feedback initializer was not found");
        awake.Invoke(feedback, null);
    }

    private static int PresentationGeneration(Cs2HitFeedback feedback)
    {
        FieldInfo visualField = typeof(Cs2HitFeedback).GetField("visuals", PrivateInstance);
        FieldInfo audioField = typeof(Cs2HitFeedback).GetField("audioPlayer", PrivateInstance);
        Require(visualField != null && audioField != null,
            "feedback presenters were not found");
        return GenerationSum(visualField.GetValue(feedback), "bursts") +
            GenerationSum(audioField.GetValue(feedback), "voices");
    }

    private static void VerifyOfficialHeadshotIcon()
    {
        const string path =
            "HitFeedback/panorama/images/hud/deathnotice/icon_headshot";
        Texture2D icon = Resources.Load<Texture2D>(path);
        Require(icon != null && icon.width > 0 && icon.height > 0,
            "official headshot kill-feed icon is missing: " + path);
    }

    private static void VerifyHelmetBloodSprite()
    {
        GameObject owner = new GameObject("CS2 helmet visual probe");
        Cs2HitVisuals visuals = new Cs2HitVisuals(owner.transform);
        try
        {
            Cs2ShotImpactReport impact = new Cs2ShotImpactReport
            {
                Point = new Vector3(10000f, 10000f, 10000f),
                Normal = Vector3.back,
                IncomingDirection = Vector3.forward,
                Damage = new Cs2DamageResult
                {
                    Headshot = true,
                    HelmetProtected = true
                }
            };
            visuals.Play(impact, true);
            ParticleSystem[] particles =
                owner.GetComponentsInChildren<ParticleSystem>();
            Require(particles.Length == 2 &&
                particles[0].particleCount > 0 &&
                particles[1].particleCount > 0,
                "helmet hit did not emit both sparks and blood");
        }
        finally
        {
            visuals.Dispose();
            UnityEngine.Object.DestroyImmediate(owner);
        }
    }

    private static int GenerationSum(object presenter, string listName)
    {
        Require(presenter != null, "feedback presenter was not initialized");
        FieldInfo listField = presenter.GetType().GetField(listName, PrivateInstance);
        Require(listField != null, "feedback presenter pool was not found: " + listName);
        int total = 0;
        foreach (object item in (IEnumerable)listField.GetValue(presenter))
        {
            FieldInfo generation = item.GetType().GetField("Generation",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            Require(generation != null, "feedback pool item has no generation counter");
            total += (int)generation.GetValue(item);
        }
        return total;
    }

    private static string Classification(Cs2DamageResult result)
    {
        MethodInfo classify = typeof(Cs2HitFeedback).GetMethod("Classify", PrivateStatic);
        Require(classify != null, "feedback classifier was not found");
        return classify.Invoke(null, new object[] { result }).ToString();
    }

    private static string EventName(Cs2DamageResult result, int role = 2)
    {
        MethodInfo select = typeof(Cs2HitFeedback).GetMethod("EventName", PrivateStatic);
        Require(select != null, "feedback sound selector was not found");
        object kind = typeof(Cs2HitFeedback).GetMethod("Classify", PrivateStatic)
            .Invoke(null, new object[] { result });
        return (string)select.Invoke(null, new object[] { kind, result.Killed, role });
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("Hit feedback probe: " + message);
    }
}
