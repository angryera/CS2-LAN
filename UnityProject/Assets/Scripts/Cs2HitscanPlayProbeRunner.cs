#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Dust II play-mode check of immediate hitscan results, wall penetration,
/// overlapping wall rejection, and the camera/muzzle cover safeguard.
/// </summary>
public sealed class Cs2HitscanPlayProbeRunner : MonoBehaviour
{
    private const string ArmKey = "Cs2.HitscanPlayProbe.Armed";
    private const string WeaponId = "weapon_m4a1_silencer";

    private readonly List<Cs2ShotImpactReport> impacts = new List<Cs2ShotImpactReport>();
    private readonly List<GameObject> temporaryWalls = new List<GameObject>();
    private Cs2LocalMatch match;
    private Cs2Damageable target;
    private Cs2Damageable player;
    private FirstPersonViewer viewer;
    private Camera camera;
    private Cs2SprayBook sprayBook;
    private Cs2ShotReport latestShot;
    private bool gotShot;

    private struct ShotObservation
    {
        public Cs2ShotReport Report;
        public int Damage;
        public bool ReturnedDamage;
        public Cs2ShotImpactReport BodyImpact;
        public bool HasBodyImpact;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Install()
    {
        if (!SessionState.GetBool(ArmKey, false)) return;
        if (FindObjectOfType<Cs2HitscanPlayProbeRunner>() != null) return;
        new GameObject("Hitscan penetration play probe").AddComponent<Cs2HitscanPlayProbeRunner>();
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
                    ? navigation.FailureReason : "building") +
                " phase=" + (match == null ? "missing" : match.Phase.ToString()));
            yield break;
        }

        Cs2Bot bot = match.GetBot(0);
        target = bot != null ? bot.Body : null;
        player = match.PlayerBody;
        viewer = match.GetComponent<FirstPersonViewer>();
        camera = viewer != null ? viewer.ViewCamera : null;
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
            Fail("could not stage an unobstructed bot: " + stagingDiagnostic);
            yield break;
        }
        bot.SetCombatActive(false);
        yield return new WaitForFixedUpdate();

        FieldInfo sprayField = typeof(Cs2LocalMatch).GetField("sprays",
            BindingFlags.Instance | BindingFlags.NonPublic);
        sprayBook = sprayField != null ? sprayField.GetValue(match) as Cs2SprayBook : null;
        if (sprayBook == null)
        {
            Fail("match recoil state was unavailable");
            yield break;
        }
        match.ShotResolved += OnShotResolved;
        match.ShotImpactResolved += OnImpactResolved;

        Vector3 origin;
        Vector3 aim;
        Vector3 up;
        Vector3 predicted;
        string error = PrepareShot(out origin, out aim, out up, out predicted);
        if (error != null) { Fail(error); yield break; }
        if (!FirstHitIsTarget(origin, predicted, target, out error))
        {
            Fail("baseline predicted ray was blocked: " + error);
            yield break;
        }
        ShotObservation baseline;
        error = Fire("unblocked", origin, aim, up, out baseline);
        if (error != null) { Fail(error); yield break; }
        if (baseline.Damage <= 0 || !baseline.ReturnedDamage || !baseline.HasBodyImpact ||
            baseline.BodyImpact.Material != Cs2BulletMaterial.Flesh ||
            baseline.BodyImpact.ShotId != baseline.Report.ShotId ||
            baseline.BodyImpact.HealthDamage != baseline.Damage)
        {
            Fail("accepted shot did not damage the bot and emit a matching impact immediately");
            yield break;
        }
        error = PrepareShot(out origin, out aim, out up, out predicted);
        if (error != null) { Fail(error); yield break; }
        float wallDistance = Mathf.Min(Vector3.Distance(origin, TargetPoint()) * 0.5f, 1.4f);
        Vector3 wallCenter = origin + aim * wallDistance;
        Quaternion wallRotation = Quaternion.LookRotation(aim, up);
        GameObject thinWall = AddWall("physics_group_wood_tile_hitscan_probe",
            wallCenter, wallRotation, 0.08f);
        ShotObservation thin;
        error = Fire("thin wood", origin, aim, up, out thin);
        if (error != null) { Fail(error); yield break; }
        Cs2ShotImpactReport woodEntry;
        Cs2ShotImpactReport woodExit;
        if (!TryFindImpact(thin.Report.ShotId, thinWall.GetComponent<Collider>(), false,
                out woodEntry) ||
            !TryFindImpact(thin.Report.ShotId, thinWall.GetComponent<Collider>(), true,
                out woodExit) ||
            woodEntry.Material != Cs2BulletMaterial.Wood ||
            woodExit.Material != Cs2BulletMaterial.Wood ||
            thin.Damage <= 0 || !thin.ReturnedDamage || !thin.HasBodyImpact)
        {
            Fail("thin wood did not emit entry/exit impacts and damage the target");
            yield break;
        }
        Cs2WeaponDamage.Profile profile = Cs2WeaponDamage.Get(WeaponId, false);
        float traveled = Vector3.Distance(origin, thin.BodyImpact.Point);
        int rawDamage = profile.DamageAt(traveled);
        if (thin.BodyImpact.Headshot)
            rawDamage = Mathf.RoundToInt(rawDamage * profile.HeadshotMultiplier);
        if (thin.Damage >= rawDamage ||
            (thin.BodyImpact.Headshot == baseline.BodyImpact.Headshot &&
             thin.Damage >= baseline.Damage))
        {
            Fail("thin wood did not reduce damage; baseline=" + baseline.Damage +
                " thin=" + thin.Damage + " raw=" + rawDamage);
            yield break;
        }
        FieldInfo segmentCountField = typeof(Cs2LocalMatch).GetField(
            "firstTracerSegmentCount", BindingFlags.Instance | BindingFlags.NonPublic);
        FieldInfo segmentStartField = typeof(Cs2LocalMatch).GetField(
            "firstTracerStarts", BindingFlags.Instance | BindingFlags.NonPublic);
        FieldInfo segmentEndField = typeof(Cs2LocalMatch).GetField(
            "firstTracerEnds", BindingFlags.Instance | BindingFlags.NonPublic);
        int segmentCount = segmentCountField != null
            ? (int)segmentCountField.GetValue(match) : 0;
        Vector3[] segmentStarts = segmentStartField != null
            ? segmentStartField.GetValue(match) as Vector3[] : null;
        Vector3[] segmentEnds = segmentEndField != null
            ? segmentEndField.GetValue(match) as Vector3[] : null;
        if (segmentCount != 2 || segmentStarts == null || segmentEnds == null ||
            Vector3.Distance(segmentEnds[0], woodEntry.Point) > 0.03f ||
            Vector3.Distance(segmentStarts[1], woodExit.Point) > 0.05f ||
            Vector3.Distance(segmentEnds[1], thin.BodyImpact.Point) > 0.03f)
        {
            Fail("thin wood did not preserve separate entry and exit tracer segments");
            yield break;
        }
        RemoveWall(thinWall);

        error = PrepareShot(out origin, out aim, out up, out predicted);
        if (error != null) { Fail(error); yield break; }
        wallDistance = Mathf.Min(Vector3.Distance(origin, TargetPoint()) * 0.5f, 1.4f);
        wallCenter = origin + aim * wallDistance;
        wallRotation = Quaternion.LookRotation(aim, up);
        GameObject thickWall = AddWall("physics_group_wood_tile_hitscan_probe",
            wallCenter, wallRotation, 0.8f);
        ShotObservation thick;
        error = Fire("thick wood", origin, aim, up, out thick);
        if (error != null) { Fail(error); yield break; }
        if (thick.Damage != 0 || thick.ReturnedDamage || thick.HasBodyImpact ||
            !TryFindImpact(thick.Report.ShotId, thickWall.GetComponent<Collider>(),
                false, out woodEntry) ||
            TryFindImpact(thick.Report.ShotId, thickWall.GetComponent<Collider>(),
                true, out woodExit))
        {
            Fail("thick wood failed to stop the shot");
            yield break;
        }
        RemoveWall(thickWall);

        // A second collider beginning inside the wood entry offset must not be
        // skipped when Unity's interior raycast starts inside it.
        error = PrepareShot(out origin, out aim, out up, out predicted);
        if (error != null) { Fail(error); yield break; }
        wallDistance = Mathf.Min(Vector3.Distance(origin, TargetPoint()) * 0.5f, 1.4f);
        wallCenter = origin + aim * wallDistance;
        wallRotation = Quaternion.LookRotation(aim, up);
        thinWall = AddWall("physics_group_wood_tile_hitscan_probe",
            wallCenter, wallRotation, 0.08f);
        GameObject overlap = AddWall("physics_group_concrete_tile_hitscan_probe",
            wallCenter + aim * 0.065f, wallRotation, 0.2f);
        ShotObservation layered;
        error = Fire("overlapping walls", origin, aim, up, out layered);
        if (error != null) { Fail(error); yield break; }
        if (layered.Damage != 0 || layered.HasBodyImpact || layered.ReturnedDamage ||
            !TryFindImpact(layered.Report.ShotId, thinWall.GetComponent<Collider>(),
                false, out woodEntry) ||
            TryFindImpact(layered.Report.ShotId, thinWall.GetComponent<Collider>(),
                true, out woodExit))
        {
            Fail("overlapping wall bypassed the entry guard");
            yield break;
        }
        RemoveWall(overlap);
        RemoveWall(thinWall);

        // The gameplay ray sees the target. A small concrete cover is placed
        // only on the offset path from physical muzzle to the eye-ray hit.
        error = PrepareShot(out origin, out aim, out up, out predicted);
        if (error != null) { Fail(error); yield break; }
        RaycastHit predictedHit;
        if (!FirstBlockingHit(origin, predicted, 20f, out predictedHit) ||
            predictedHit.collider.GetComponentInParent<Cs2Damageable>() != target)
        {
            Fail("muzzle-cover setup could not find the target on the eye ray");
            yield break;
        }
        Vector3 right = Vector3.Cross(up, aim).normalized;
        Vector3 physicalMuzzle = origin + aim * 0.19f + right * 0.11f - up * 0.08f;
        Vector3 muzzleLine = (predictedHit.point - physicalMuzzle).normalized;
        GameObject muzzleCover = AddWall("physics_group_concrete_tile_muzzle_probe",
            physicalMuzzle + muzzleLine * 0.24f,
            Quaternion.LookRotation(muzzleLine, up), 0.09f, 0.08f, 0.12f);
        Physics.SyncTransforms();
        if (!FirstHitIsTarget(origin, predicted, target, out error))
        {
            Fail("muzzle-only cover also blocked the eye ray: " + error);
            yield break;
        }
        RaycastHit muzzleHit;
        Vector3 toHit = predictedHit.point - physicalMuzzle;
        if (!FirstBlockingHit(physicalMuzzle, toHit.normalized,
                toHit.magnitude - 0.01f, out muzzleHit) ||
            muzzleHit.collider != muzzleCover.GetComponent<Collider>())
        {
            Fail("muzzle-cover setup did not block the muzzle ray");
            yield break;
        }
        ShotObservation covered;
        error = Fire("muzzle-only cover", origin, aim, up, out covered);
        if (error != null) { Fail(error); yield break; }
        if (covered.Damage != 0 || covered.ReturnedDamage || covered.HasBodyImpact ||
            !TryFindImpact(covered.Report.ShotId,
                muzzleCover.GetComponent<Collider>(), false, out woodEntry) ||
            !FirstHitIsTarget(origin, covered.Report.FirstPelletDirection,
                target, out error))
        {
            Fail("muzzle-only nearby cover did not prevent target damage: " + error);
            yield break;
        }
        RemoveWall(muzzleCover);

        // A rejected shot must not reserve an ID, emit a result, or damage a
        // target. ShotsCount has a private setter, so temporarily drive the
        // same guard used by the match's buy/round-over phases.
        PropertyInfo shotsCountProperty = typeof(Cs2LocalMatch).GetProperty("ShotsCount",
            BindingFlags.Instance | BindingFlags.Public);
        MethodInfo setShotsCount = shotsCountProperty != null
            ? shotsCountProperty.GetSetMethod(true) : null;
        if (setShotsCount == null)
        {
            Fail("could not access the match shot-acceptance guard");
            yield break;
        }
        int rejectedPreviousId = match.LastShotId;
        int rejectedPreviousHealth = target.Health;
        bool originalShotsCount = match.ShotsCount;
        impacts.Clear();
        gotShot = false;
        bool rejectedReturnedDamage;
        try
        {
            setShotsCount.Invoke(match, new object[] { false });
            rejectedReturnedDamage = match.FireHitscan(origin, aim, up,
                WeaponId, false, player);
        }
        finally
        {
            setShotsCount.Invoke(match, new object[] { originalShotsCount });
        }
        if (rejectedReturnedDamage || gotShot || impacts.Count != 0 ||
            match.LastShotId != rejectedPreviousId ||
            target.Health != rejectedPreviousHealth)
        {
            Fail("rejected shot changed health/ID or emitted a result/impact");
            yield break;
        }

        error = PrepareShot(out origin, out aim, out up, out predicted);
        if (error != null) { Fail(error); yield break; }
        target.ResetVitals(10, 0, false);
        ShotObservation lethal;
        error = Fire("lethal overkill", origin, aim, up, out lethal);
        if (error != null) { Fail(error); yield break; }
        if (lethal.Damage != 10 || lethal.Report.HealthDamage != 10 ||
            !lethal.HasBodyImpact || lethal.BodyImpact.HealthDamage != 10 ||
            target.IsAlive)
        {
            Fail("lethal shot did not report actual health removed");
            yield break;
        }

        Debug.Log("CS2 Viewer: hitscan penetration play probe passed: immediate " +
            "shot/impact IDs, reduced thin-wood damage, thick and overlapping " +
            "wall rejection, segmented tracers, muzzle-only cover, rejected-shot isolation, " +
            "and capped lethal damage.");
        Finish(0);
    }

    private Vector3 TargetPoint()
    {
        return target.transform.position + Vector3.up * 1.0f;
    }

    private string PrepareShot(out Vector3 origin, out Vector3 aim,
        out Vector3 up, out Vector3 predicted)
    {
        origin = Vector3.zero;
        aim = Vector3.forward;
        up = Vector3.up;
        predicted = Vector3.forward;
        if (!match.ShotsCount || !target.IsAlive || !player.IsAlive)
            return "match or combatants were no longer active";
        target.ResetVitals(100, 0, false);
        sprayBook.Clear();
        viewer.SetAimDirection(TargetPoint() - camera.transform.position);
        Physics.SyncTransforms();
        origin = camera.transform.position;
        viewer.ReadAim(out aim, out up);
        Cs2RecoilWeapon recoil;
        if (!Cs2WeaponRecoilTable.TryGet(WeaponId, out recoil))
            return "weapon recoil profile was missing";
        Cs2RecoilStance stance = new Cs2RecoilStance
        {
            Crouched = viewer.IsDucked,
            Airborne = viewer.IsAirborne,
            SpeedUnits = viewer.HorizontalSpeedUnits
        };
        Vector3[] directions = new Vector3[1];
        Cs2SprayBook preview = new Cs2SprayBook();
        if (preview.Fill(player.GetInstanceID(), recoil, Time.time, stance,
                aim, up, directions) != 1)
            return "first-shot spread preview failed";
        predicted = directions[0];
        return null;
    }

    private string Fire(string label, Vector3 origin, Vector3 aim,
        Vector3 up, out ShotObservation observation)
    {
        observation = default(ShotObservation);
        impacts.Clear();
        gotShot = false;
        int healthBefore = target.Health;
        int shotIdBefore = match.LastShotId;
        bool returnedDamage = match.FireHitscan(origin, aim, up,
            WeaponId, false, player);
        if (!gotShot || latestShot.ShotId == 0 ||
            latestShot.ShotId == shotIdBefore || latestShot.ShotId != match.LastShotId ||
            latestShot.Attacker != player || latestShot.WeaponId != WeaponId ||
            latestShot.PelletCount != 1)
            return label + " did not emit exactly one accepted shot with a new ID";
        observation.Report = latestShot;
        observation.Damage = healthBefore - target.Health;
        observation.ReturnedDamage = returnedDamage;
        if (observation.Damage != latestShot.HealthDamage)
            return label + " report damage disagreed with immediate health change";
        for (int i = 0; i < impacts.Count; i++)
        {
            if (impacts[i].ShotId != latestShot.ShotId)
                return label + " emitted an impact with the wrong shot ID";
            if (impacts[i].Victim != target || impacts[i].Exit) continue;
            observation.BodyImpact = impacts[i];
            observation.HasBodyImpact = true;
        }
        return null;
    }

    private bool TryFindImpact(int shotId, Collider collider,
        bool exit, out Cs2ShotImpactReport found)
    {
        for (int i = 0; i < impacts.Count; i++)
        {
            if (impacts[i].ShotId != shotId || impacts[i].Collider != collider ||
                impacts[i].Exit != exit) continue;
            found = impacts[i];
            return true;
        }
        found = default(Cs2ShotImpactReport);
        return false;
    }

    private static bool FirstHitIsTarget(Vector3 origin, Vector3 direction,
        Cs2Damageable expected, out string diagnostic)
    {
        RaycastHit first;
        if (!FirstBlockingHit(origin, direction, 20f, out first))
        {
            diagnostic = "no blocking hit";
            return false;
        }
        diagnostic = first.collider.name + "@" + first.distance.ToString("F2");
        return first.collider.GetComponentInParent<Cs2Damageable>() == expected;
    }

    private static bool FirstBlockingHit(Vector3 origin, Vector3 direction,
        float range, out RaycastHit first)
    {
        first = default(RaycastHit);
        float best = float.PositiveInfinity;
        RaycastHit[] hits = Physics.RaycastAll(origin, direction, range,
            Cs2LocalMatch.HitMask, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < hits.Length; i++)
        {
            Collider collider = hits[i].collider;
            if (!Cs2BulletMaterials.BlocksBullets(collider) ||
                collider.GetComponentInParent<FirstPersonViewer>() != null ||
                hits[i].distance >= best) continue;
            first = hits[i];
            best = hits[i].distance;
        }
        return first.collider != null;
    }

    private GameObject AddWall(string name, Vector3 position, Quaternion rotation,
        float depth, float width = 1.0f, float height = 1.0f)
    {
        GameObject wall = new GameObject(name);
        wall.transform.SetPositionAndRotation(position, rotation);
        BoxCollider collider = wall.AddComponent<BoxCollider>();
        collider.size = new Vector3(width, height, depth);
        temporaryWalls.Add(wall);
        Physics.SyncTransforms();
        return wall;
    }

    private void RemoveWall(GameObject wall)
    {
        if (wall == null) return;
        wall.SetActive(false);
        temporaryWalls.Remove(wall);
        Destroy(wall);
        Physics.SyncTransforms();
    }

    private void OnShotResolved(Cs2ShotReport report)
    {
        latestShot = report;
        gotShot = true;
    }

    private void OnImpactResolved(Cs2ShotImpactReport impact)
    {
        impacts.Add(impact);
    }

    private void OnDestroy()
    {
        if (match != null)
        {
            match.ShotResolved -= OnShotResolved;
            match.ShotImpactResolved -= OnImpactResolved;
        }
        for (int i = 0; i < temporaryWalls.Count; i++)
            if (temporaryWalls[i] != null) Destroy(temporaryWalls[i]);
    }

    private static void Fail(string message)
    {
        Debug.LogError("CS2 Viewer: hitscan penetration play probe failed: " + message);
        Finish(1);
    }

    private static void Finish(int exitCode)
    {
        SessionState.SetBool(ArmKey, false);
        if (Application.isBatchMode) EditorApplication.Exit(exitCode);
    }
}
#endif
