#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEditor;
using UnityEngine;

/// <summary>Checks that a lethal first pellet does not truncate a shotgun report.</summary>
public sealed class Cs2ShotgunPelletPlayProbeRunner : MonoBehaviour
{
    private const string ArmKey = "Cs2.ShotgunPelletPlayProbe.Armed";
    private const string WeaponId = "weapon_mag7";
    private readonly List<Cs2ShotImpactReport> impacts = new List<Cs2ShotImpactReport>();
    private Cs2LocalMatch match;
    private Cs2Damageable target;
    private Cs2ShotReport report;
    private Cs2DamageResult death;
    private int reportCount;
    private int deathCount;
    private bool sawLaterImpactAfterDeath;
    private GameObject catchCollider;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Install()
    {
        if (!SessionState.GetBool(ArmKey, false)) return;
        if (FindObjectOfType<Cs2ShotgunPelletPlayProbeRunner>() != null) return;
        new GameObject("Shotgun pellet play probe")
            .AddComponent<Cs2ShotgunPelletPlayProbeRunner>();
    }

    private void Awake()
    {
        if (Cs2LocalMatch.Instance != null)
            Cs2LocalMatch.Instance.ConfigureBots(0, 1);
    }

    private void Start()
    {
        StartCoroutine(Run());
    }

    private IEnumerator Run()
    {
        float deadline = Time.realtimeSinceStartup + 125f;
        Cs2BotNavigation navigation = null;
        while (Time.realtimeSinceStartup < deadline)
        {
            if (match == null) match = Cs2LocalMatch.Instance;
            if (navigation == null) navigation = FindObjectOfType<Cs2BotNavigation>();
            if (navigation != null && navigation.HasFailed) break;
            if (match != null && navigation != null && navigation.IsReady &&
                match.IsRunning && match.ShotsCount && match.BotCount == 1 &&
                match.GetBot(0) != null) break;
            yield return null;
        }
        if (match == null || navigation == null || !navigation.IsReady ||
            !match.IsRunning || !match.ShotsCount || match.BotCount != 1)
        {
            Fail("match or single bot was not ready; navigation=" +
                (navigation == null ? "missing" : navigation.HasFailed
                    ? navigation.FailureReason : "building"));
            yield break;
        }

        Cs2Bot bot = match.GetBot(0);
        target = bot != null ? bot.Body : null;
        Cs2Damageable player = match.PlayerBody;
        FirstPersonViewer viewer = match.GetComponent<FirstPersonViewer>();
        Camera camera = viewer != null ? viewer.ViewCamera : null;
        if (target == null || player == null || camera == null)
        {
            Fail("player, bot, or view camera was missing");
            yield break;
        }
        bot.SetCombatActive(false);
        Vector3 playerFloor;
        if (!navigation.TrySample(viewer.transform.position, 3f, out playerFloor))
        {
            Fail("player spawn was not on the navigation surface");
            yield break;
        }
        string stagingDiagnostic;
        if (!Cs2CombatPlayProbeRunner.TryStageBotAhead(bot, viewer, player,
            navigation, playerFloor, out stagingDiagnostic))
        {
            Fail("could not stage a visible bot: " + stagingDiagnostic);
            yield break;
        }
        bot.SetCombatActive(false);
        yield return new WaitForFixedUpdate();

        Cs2HitFeedback feedback = match.GetComponent<Cs2HitFeedback>();
        Cs2WeaponInventory inventory = match.GetComponent<Cs2WeaponInventory>();
        Transform model = bot.ModelTransform;
        if (feedback == null || inventory == null || model == null)
        {
            Fail("hit feedback, inventory, or imported bot model was missing");
            yield break;
        }
        Renderer[] originalRenderers = model.GetComponentsInChildren<Renderer>(true);
        bool[] rendererStates = new bool[originalRenderers.Length];
        bool hadVisibleRenderer = false;
        for (int i = 0; i < originalRenderers.Length; i++)
        {
            rendererStates[i] = originalRenderers[i].enabled;
            hadVisibleRenderer |= rendererStates[i];
        }
        if (!hadVisibleRenderer)
        {
            Fail("imported bot model had no visible renderers to hide");
            yield break;
        }
        FieldInfo worldRootField = typeof(Cs2HitFeedback).GetField("worldRoot",
            BindingFlags.Instance | BindingFlags.NonPublic);
        FieldInfo killsField = typeof(Cs2LocalMatch).GetField("kills",
            BindingFlags.Instance | BindingFlags.NonPublic);
        GameObject worldRoot = worldRootField != null
            ? worldRootField.GetValue(feedback) as GameObject : null;
        if (worldRoot == null || killsField == null)
        {
            Fail("feedback preview root or kill counter was unavailable");
            yield break;
        }
        Transform head = target.transform.Find("Head");
        Collider headCollider = head != null ? head.GetComponent<Collider>() : null;
        if (headCollider == null)
        {
            Fail("imported bot head hitbox was missing");
            yield break;
        }
        int healthBeforePrediction = target.Health;
        int armorBeforePrediction = target.Armor;
        int moneyBeforePrediction = inventory.Money;
        int killsBeforePrediction = (int)killsField.GetValue(match);
        int ctScoreBeforePrediction = match.CounterTerroristScore;
        int tScoreBeforePrediction = match.TerroristScore;
        int shotIdBeforePrediction = match.LastShotId;
        const int predictedShotId = 2000000000;
        Vector3 predictedPoint = target.transform.position + Vector3.up * 1.65f;
        bool originalPredictHead = feedback.PredictHeadEffects;
        bool originalPredictRagdolls = feedback.PredictKillRagdolls;
        feedback.PredictHeadEffects = false;
        feedback.PredictKillRagdolls = true;
        feedback.PresentPredicted(new Cs2ShotImpactReport
        {
            ShotId = predictedShotId,
            PelletIndex = 0,
            ImpactIndex = 0,
            Victim = target,
            Collider = headCollider,
            Material = Cs2BulletMaterial.Flesh,
            Point = predictedPoint,
            Normal = -camera.transform.forward,
            IncomingDirection = camera.transform.forward,
            Headshot = true,
            Damage = new Cs2DamageResult
            {
                Attacker = player,
                Victim = target,
                WeaponId = WeaponId,
                ShotId = predictedShotId,
                PelletIndex = 0,
                ImpactIndex = 0,
                Headshot = true,
                Killed = true,
                Point = predictedPoint,
                Normal = -camera.transform.forward,
                HitDirection = camera.transform.forward
            }
        });
        Transform ragdollPreview = worldRoot.transform.Find("Predicted CS2 ragdoll preview");
        if (feedback.PendingPredictionCount != 1 || ragdollPreview == null ||
            ragdollPreview.GetComponentsInChildren<Rigidbody>(true).Length == 0 ||
            !RenderersHidden(originalRenderers, rendererStates) ||
            target.Health != healthBeforePrediction ||
            target.Armor != armorBeforePrediction ||
            inventory.Money != moneyBeforePrediction ||
            (int)killsField.GetValue(match) != killsBeforePrediction ||
            match.LastShotId != shotIdBeforePrediction)
        {
            Fail("predicted kill did not create a reversible ragdoll preview");
            yield break;
        }
        if (!feedback.RejectPrediction(predictedShotId, 0, 0, target) ||
            feedback.PendingPredictionCount != 0 ||
            !RenderersMatch(originalRenderers, rendererStates))
        {
            Fail("rejecting predicted kill did not restore imported bot renderers");
            yield break;
        }
        feedback.PredictHeadEffects = originalPredictHead;
        feedback.PredictKillRagdolls = originalPredictRagdolls;
        yield return null; // Destroy of the preview is deferred until the next frame.
        if (ragdollPreview != null ||
            worldRoot.transform.Find("Predicted CS2 ragdoll preview") != null ||
            !RenderersMatch(originalRenderers, rendererStates) ||
            target.Health != healthBeforePrediction ||
            target.Armor != armorBeforePrediction ||
            inventory.Money != moneyBeforePrediction ||
            (int)killsField.GetValue(match) != killsBeforePrediction ||
            match.CounterTerroristScore != ctScoreBeforePrediction ||
            match.TerroristScore != tScoreBeforePrediction ||
            match.LastShotId != shotIdBeforePrediction ||
            !target.IsAlive || !match.ShotsCount)
        {
            Fail("rejected kill preview persisted or changed health, rewards, or round state");
            yield break;
        }

        // Keep a stable, generous target collider after Bot.OnDied disables
        // its normal hitboxes. This isolates pellet enumeration from ragdoll motion.
        catchCollider = new GameObject("Shotgun probe target collider");
        catchCollider.layer = 0;
        catchCollider.transform.SetParent(target.transform, false);
        catchCollider.transform.localPosition = Vector3.up;
        SphereCollider sphere = catchCollider.AddComponent<SphereCollider>();
        sphere.radius = 0.9f;
        Physics.SyncTransforms();

        FieldInfo sprayField = typeof(Cs2LocalMatch).GetField("sprays",
            BindingFlags.Instance | BindingFlags.NonPublic);
        Cs2SprayBook sprayBook = sprayField != null
            ? sprayField.GetValue(match) as Cs2SprayBook : null;
        Cs2RecoilWeapon recoil;
        if (sprayBook == null || !Cs2WeaponRecoilTable.TryGet(WeaponId, out recoil))
        {
            Fail("shotgun recoil state was unavailable");
            yield break;
        }
        sprayBook.Clear();
        Vector3 origin = camera.transform.position;
        viewer.SetAimDirection(sphere.bounds.center - origin);
        Vector3 aim;
        Vector3 up;
        viewer.ReadAim(out aim, out up);
        Cs2RecoilStance stance = new Cs2RecoilStance
        {
            Crouched = viewer.IsDucked,
            Airborne = viewer.IsAirborne,
            SpeedUnits = viewer.HorizontalSpeedUnits
        };
        Vector3[] previewDirections = new Vector3[8];
        Cs2SprayBook preview = new Cs2SprayBook();
        if (preview.Fill(player.GetInstanceID(), recoil, Time.time, stance,
                aim, up, previewDirections) != 8)
        {
            Fail("shotgun spread preview did not produce eight pellets");
            yield break;
        }
        if (!FirstHitIsTarget(origin, previewDirections[0], target))
        {
            Fail("first shotgun pellet was not aimed at the staged target");
            yield break;
        }

        target.ResetVitals(1, 0, false);
        match.ShotResolved += OnShotResolved;
        match.ShotImpactResolved += OnImpactResolved;
        target.Died += OnTargetDied;
        int previousShotId = match.LastShotId;
        bool returnedDamage = match.FireHitscan(origin, aim, up,
            WeaponId, false, player);

        if (!returnedDamage || target.IsAlive || target.Health != 0 ||
            deathCount != 1 || !death.Applied || !death.Killed ||
            death.PelletIndex != 0 || death.HealthDamage != 1 ||
            death.Victim != target || death.Attacker != player ||
            death.WeaponId != WeaponId)
        {
            Fail("first shotgun pellet did not lethally damage the target");
            yield break;
        }
        if (reportCount != 1 || !report.Accepted || report.ShotId == 0 ||
            report.ShotId == previousShotId || report.ShotId != match.LastShotId ||
            report.Attacker != player || report.WeaponId != WeaponId ||
            report.PlannedPelletCount != 8 || report.PelletCount != 8 ||
            report.HealthDamage != 1 || death.ShotId != report.ShotId)
        {
            Fail("lethal shotgun report omitted planned pellets or damage; planned=" +
                report.PlannedPelletCount + " traced=" + report.PelletCount +
                " damage=" + report.HealthDamage);
            yield break;
        }
        HashSet<int> pelletIndices = new HashSet<int>();
        bool firstDamageImpact = false;
        for (int i = 0; i < impacts.Count; i++)
        {
            Cs2ShotImpactReport impact = impacts[i];
            if (impact.ShotId != report.ShotId || impact.PelletIndex < 0 ||
                impact.PelletIndex >= report.PlannedPelletCount)
            {
                Fail("shotgun impact lost its shot or pellet identity");
                yield break;
            }
            pelletIndices.Add(impact.PelletIndex);
            if (impact.PelletIndex == 0 && impact.Victim == target &&
                impact.HealthDamage == 1 && impact.Damage.Killed)
                firstDamageImpact = true;
        }
        if (!firstDamageImpact || pelletIndices.Count < 2 ||
            !sawLaterImpactAfterDeath)
        {
            Fail("shotgun did not emit distinct pellet impacts after the first kill; " +
                "distinct=" + pelletIndices.Count + " later=" +
                sawLaterImpactAfterDeath);
            yield break;
        }

        Debug.Log("CS2 Viewer: shotgun pellet play probe passed: first pellet " +
            "killed, all eight pellets were reported, and later pellet impacts " +
            "kept distinct indices; predicted kill ragdoll was reversible.");
        Finish(0);
    }

    private static bool RenderersHidden(Renderer[] renderers, bool[] before)
    {
        for (int i = 0; i < renderers.Length; i++)
            if (renderers[i] == null || (before[i] && renderers[i].enabled))
                return false;
        return true;
    }

    private static bool RenderersMatch(Renderer[] renderers, bool[] before)
    {
        for (int i = 0; i < renderers.Length; i++)
            if (renderers[i] == null || renderers[i].enabled != before[i])
                return false;
        return true;
    }

    private static bool FirstHitIsTarget(Vector3 origin, Vector3 direction,
        Cs2Damageable expected)
    {
        RaycastHit[] hits = Physics.RaycastAll(origin, direction, 20f,
            Cs2LocalMatch.HitMask, QueryTriggerInteraction.Ignore);
        float nearest = float.PositiveInfinity;
        Cs2Damageable struck = null;
        for (int i = 0; i < hits.Length; i++)
        {
            Collider collider = hits[i].collider;
            if (!Cs2BulletMaterials.BlocksBullets(collider) ||
                collider.GetComponentInParent<FirstPersonViewer>() != null ||
                hits[i].distance >= nearest) continue;
            nearest = hits[i].distance;
            struck = collider.GetComponentInParent<Cs2Damageable>();
        }
        return nearest < float.PositiveInfinity && struck == expected;
    }

    private void OnShotResolved(Cs2ShotReport shot)
    {
        report = shot;
        reportCount++;
    }

    private void OnImpactResolved(Cs2ShotImpactReport impact)
    {
        impacts.Add(impact);
        if (deathCount > 0 && impact.PelletIndex > 0)
            sawLaterImpactAfterDeath = true;
    }

    private void OnTargetDied(Cs2Damageable victim, Cs2DamageResult result)
    {
        death = result;
        deathCount++;
    }

    private void OnDestroy()
    {
        if (match != null)
        {
            match.ShotResolved -= OnShotResolved;
            match.ShotImpactResolved -= OnImpactResolved;
        }
        if (target != null) target.Died -= OnTargetDied;
        if (catchCollider != null) Destroy(catchCollider);
    }

    private static void Fail(string message)
    {
        Debug.LogError("CS2 Viewer: shotgun pellet play probe failed: " + message);
        Finish(1);
    }

    private static void Finish(int exitCode)
    {
        SessionState.SetBool(ArmKey, false);
        if (Application.isBatchMode) EditorApplication.Exit(exitCode);
    }
}
#endif
