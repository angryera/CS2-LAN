#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEditor;
using UnityEngine;

/// <summary>Verifies separate shotgun pellets damage two live targets per shot.</summary>
public sealed class Cs2ShotgunSpreadPlayProbeRunner : MonoBehaviour
{
    private const string ArmKey = "Cs2.ShotgunSpreadPlayProbe.Armed";
    private const float PanelDistance = 1.8f;
    private const float PanelDepth = 0.08f;
    private const float PanelMargin = 0.025f;
    private static readonly string[] WeaponIds =
    {
        "weapon_mag7", "weapon_sawedoff", "weapon_nova", "weapon_xm1014"
    };
    private static readonly int[] ExpectedPellets = { 8, 8, 9, 6 };

    private readonly List<Cs2ShotImpactReport> impacts = new List<Cs2ShotImpactReport>();
    private Cs2LocalMatch match;
    private Cs2ShotReport report;
    private int reportCount;
    private GameObject leftPanel;
    private GameObject rightPanel;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Install()
    {
        if (!SessionState.GetBool(ArmKey, false)) return;
        if (FindObjectOfType<Cs2ShotgunSpreadPlayProbeRunner>() != null) return;
        new GameObject("Shotgun spread play probe")
            .AddComponent<Cs2ShotgunSpreadPlayProbeRunner>();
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
        Cs2Damageable player = match.PlayerBody;
        FirstPersonViewer viewer = match.GetComponent<FirstPersonViewer>();
        Camera camera = viewer != null ? viewer.ViewCamera : null;
        if (bot == null || bot.Body == null || player == null || camera == null)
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
            Fail("could not stage an open firing lane: " + stagingDiagnostic);
            yield break;
        }
        bot.SetCombatActive(false);
        Vector3 targetPoint = bot.Body.AimPoint;
        foreach (Collider collider in bot.GetComponentsInChildren<Collider>(true))
            collider.enabled = false;
        viewer.SetAimDirection(targetPoint - camera.transform.position);
        Physics.SyncTransforms();
        yield return new WaitForFixedUpdate();

        FieldInfo sprayField = typeof(Cs2LocalMatch).GetField("sprays",
            BindingFlags.Instance | BindingFlags.NonPublic);
        Cs2SprayBook sprayBook = sprayField != null
            ? sprayField.GetValue(match) as Cs2SprayBook : null;
        if (sprayBook == null)
        {
            Fail("match spray state was unavailable");
            yield break;
        }
        match.ShotResolved += OnShotResolved;
        match.ShotImpactResolved += OnImpactResolved;

        for (int weaponIndex = 0; weaponIndex < WeaponIds.Length; weaponIndex++)
        {
            string weaponId = WeaponIds[weaponIndex];
            int expected = ExpectedPellets[weaponIndex];
            if (!match.ShotsCount || !player.IsAlive)
            {
                Fail(weaponId + " round stopped before testing");
                yield break;
            }
            Cs2RecoilWeapon recoil;
            Cs2WeaponDamage.Profile profile = Cs2WeaponDamage.Get(weaponId, false);
            if (!Cs2WeaponRecoilTable.TryGet(weaponId, out recoil) ||
                recoil.Bullets != expected || profile.Pellets != expected)
            {
                Fail(weaponId + " pellet count disagrees across weapon tables");
                yield break;
            }

            Vector3 origin = camera.transform.position;
            viewer.SetAimDirection(targetPoint - origin);
            Vector3 aim;
            Vector3 up;
            viewer.ReadAim(out aim, out up);
            Cs2RecoilStance stance = new Cs2RecoilStance
            {
                Crouched = viewer.IsDucked,
                Airborne = viewer.IsAirborne,
                SpeedUnits = viewer.HorizontalSpeedUnits
            };
            Vector3[] directions = new Vector3[expected];
            Cs2SprayBook preview = new Cs2SprayBook();
            if (preview.Fill(player.GetInstanceID(), recoil, Time.time,
                stance, aim, up, directions) != expected)
            {
                Fail(weaponId + " did not generate its full pellet spread");
                yield break;
            }

            Cs2Damageable first;
            Cs2Damageable second;
            int[] expectedTargets;
            string setupError;
            if (!StagePanels(origin, aim, up, directions, player.Team,
                out first, out second, out expectedTargets, out setupError))
            {
                Fail(weaponId + " target staging failed: " + setupError);
                yield break;
            }

            sprayBook.Clear();
            impacts.Clear();
            reportCount = 0;
            int priorShotId = match.LastShotId;
            bool damaged = match.FireHitscan(origin, aim, up, weaponId, false, player);
            string error = Validate(weaponId, expected, directions, expectedTargets,
                first, second, priorShotId, damaged);
            if (error != null)
            {
                Fail(error);
                yield break;
            }
            Debug.Log("CS2 Viewer: " + weaponId + " spread probe: " + expected +
                " distinct pellets damaged two targets; target health " +
                first.Health + "/" + second.Health + ", shot damage " +
                report.HealthDamage + ".");
            ClearPanels();
            yield return null; // Let Unity destroy the previous target colliders.
        }

        Debug.Log("CS2 Viewer: shotgun spread play probe passed for MAG-7, " +
            "Sawed-Off, Nova, and XM1014; all pellets traced and damaged " +
            "two live targets with matching shot totals.");
        Finish(0);
    }

    private bool StagePanels(Vector3 origin, Vector3 aim, Vector3 up,
        Vector3[] directions, Cs2MatchTeam playerTeam,
        out Cs2Damageable first, out Cs2Damageable second,
        out int[] expectedTargets, out string error)
    {
        first = null;
        second = null;
        expectedTargets = new int[directions.Length];
        error = null;
        Vector3 right = Vector3.Cross(up, aim).normalized;
        Vector3 panelUp = Vector3.Cross(aim, right).normalized;
        if (right.sqrMagnitude < 0.9f || panelUp.sqrMagnitude < 0.9f)
        {
            error = "aim basis was degenerate";
            return false;
        }
        float[] x = new float[directions.Length];
        float[] y = new float[directions.Length];
        float minX = float.PositiveInfinity, maxX = float.NegativeInfinity;
        float minY = float.PositiveInfinity, maxY = float.NegativeInfinity;
        for (int i = 0; i < directions.Length; i++)
        {
            float cosine = Vector3.Dot(directions[i], aim);
            if (cosine < 0.7f)
            {
                error = "pellet direction diverged too far from aim";
                return false;
            }
            Vector3 atPlane = directions[i] * (PanelDistance / cosine);
            x[i] = Vector3.Dot(atPlane, right);
            y[i] = Vector3.Dot(atPlane, panelUp);
            minX = Mathf.Min(minX, x[i]); maxX = Mathf.Max(maxX, x[i]);
            minY = Mathf.Min(minY, y[i]); maxY = Mathf.Max(maxY, y[i]);
        }

        float[] sortedX = (float[])x.Clone();
        float[] sortedY = (float[])y.Clone();
        Array.Sort(sortedX);
        Array.Sort(sortedY);
        int splitAt = directions.Length / 2;
        float gapX = sortedX[splitAt] - sortedX[splitAt - 1];
        float gapY = sortedY[splitAt] - sortedY[splitAt - 1];
        bool splitX = gapX >= gapY;
        float gap = splitX ? gapX : gapY;
        if (gap < 0.0001f)
        {
            error = "pellets did not separate enough for two targets";
            return false;
        }
        float split = splitX ?
            (sortedX[splitAt - 1] + sortedX[splitAt]) * 0.5f :
            (sortedY[splitAt - 1] + sortedY[splitAt]) * 0.5f;

        Vector3 panelOrigin = origin + aim * PanelDistance;
        Quaternion orientation = Quaternion.LookRotation(aim, panelUp);
        Cs2MatchTeam targetTeam = playerTeam == Cs2MatchTeam.Terrorists
            ? Cs2MatchTeam.CounterTerrorists : Cs2MatchTeam.Terrorists;
        if (splitX)
        {
            first = NewPanel("Shotgun probe left target", panelOrigin,
                orientation, minX - PanelMargin, split,
                minY - PanelMargin, maxY + PanelMargin, targetTeam,
                out leftPanel);
            second = NewPanel("Shotgun probe right target", panelOrigin,
                orientation, split, maxX + PanelMargin,
                minY - PanelMargin, maxY + PanelMargin, targetTeam,
                out rightPanel);
        }
        else
        {
            first = NewPanel("Shotgun probe lower target", panelOrigin,
                orientation, minX - PanelMargin, maxX + PanelMargin,
                minY - PanelMargin, split, targetTeam, out leftPanel);
            second = NewPanel("Shotgun probe upper target", panelOrigin,
                orientation, minX - PanelMargin, maxX + PanelMargin,
                split, maxY + PanelMargin, targetTeam, out rightPanel);
        }
        Physics.SyncTransforms();
        for (int i = 0; i < directions.Length; i++)
        {
            expectedTargets[i] = (splitX ? x[i] : y[i]) < split ? 0 : 1;
            Cs2Damageable hit = FirstBlockingDamageable(origin, directions[i],
                PanelDistance + 0.25f);
            if (hit == (expectedTargets[i] == 0 ? first : second)) continue;
            error = "pellet " + i + " first hit " +
                (hit == null ? "world or nothing" : hit.DisplayName) +
                " instead of its staged panel";
            ClearPanels();
            return false;
        }
        return true;
    }

    private static Cs2Damageable NewPanel(string name, Vector3 position,
        Quaternion rotation, float xMin, float xMax, float yMin, float yMax,
        Cs2MatchTeam team, out GameObject root)
    {
        root = new GameObject(name);
        root.layer = 0;
        root.transform.SetPositionAndRotation(position, rotation);
        Cs2Damageable body = root.AddComponent<Cs2Damageable>();
        body.Configure(name, team, false);
        body.ResetVitals(100, 100, true);
        BoxCollider collider = root.AddComponent<BoxCollider>();
        collider.center = new Vector3((xMin + xMax) * 0.5f,
            (yMin + yMax) * 0.5f, PanelDepth * 0.5f);
        collider.size = new Vector3(xMax - xMin, yMax - yMin, PanelDepth);
        return body;
    }

    private static Cs2Damageable FirstBlockingDamageable(Vector3 origin,
        Vector3 direction, float range)
    {
        RaycastHit[] hits = Physics.RaycastAll(origin, direction, range,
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
        return struck;
    }

    private string Validate(string weaponId, int expected, Vector3[] directions,
        int[] expectedTargets, Cs2Damageable first, Cs2Damageable second,
        int priorShotId, bool damaged)
    {
        if (!damaged || reportCount != 1 || !report.Accepted ||
            report.ShotId == 0 || report.ShotId == priorShotId ||
            report.ShotId != match.LastShotId || report.WeaponId != weaponId ||
            report.Attacker != match.PlayerBody ||
            report.PlannedPelletCount != expected || report.PelletCount != expected)
            return weaponId + " did not resolve exactly " + expected + " pellets";
        if (Vector3.Angle(report.FirstPelletDirection, directions[0]) > 0.01f)
            return weaponId + " resolved spread differed from preview";

        bool[] seen = new bool[expected];
        int[] hits = new int[2];
        int[] health = new int[2];
        int[] armor = new int[2];
        for (int i = 0; i < impacts.Count; i++)
        {
            Cs2ShotImpactReport impact = impacts[i];
            if (impact.ShotId != report.ShotId)
                return weaponId + " impact had a different shot ID";
            if (impact.Exit || !impact.Damage.Applied) continue;
            int target = impact.Victim == first ? 0 : impact.Victim == second ? 1 : -1;
            if (target < 0)
                return weaponId + " damaged an unexpected target";
            int pellet = impact.PelletIndex;
            if (pellet < 0 || pellet >= expected || seen[pellet])
                return weaponId + " duplicated or lost a pellet identity";
            if (target != expectedTargets[pellet])
                return weaponId + " pellet " + pellet + " hit the wrong target";
            if (impact.HealthDamage <= 0 || impact.Damage.Killed)
                return weaponId + " pellet failed nonlethal damage";
            seen[pellet] = true;
            hits[target]++;
            health[target] += impact.HealthDamage;
            armor[target] += impact.ArmorDamage;
        }
        for (int i = 0; i < expected; i++)
            if (!seen[i]) return weaponId + " pellet " + i + " had no damage impact";
        if (hits[0] < 2 || hits[1] < 2 || !first.IsAlive || !second.IsAlive ||
            first.Health != 100 - health[0] || second.Health != 100 - health[1] ||
            first.Armor != 100 - armor[0] || second.Armor != 100 - armor[1] ||
            report.HealthDamage != health[0] + health[1] ||
            report.ArmorDamage != armor[0] + armor[1])
            return weaponId + " target health/armor disagreed with pellet and shot totals; " +
                "hits=" + hits[0] + "/" + hits[1] + " health=" +
                first.Health + "/" + second.Health + " report=" +
                report.HealthDamage + "/" + report.ArmorDamage;
        return null;
    }

    private void OnShotResolved(Cs2ShotReport shot)
    {
        report = shot;
        reportCount++;
    }

    private void OnImpactResolved(Cs2ShotImpactReport impact)
    {
        impacts.Add(impact);
    }

    private void ClearPanels()
    {
        if (leftPanel != null)
        {
            foreach (Collider collider in leftPanel.GetComponents<Collider>())
                collider.enabled = false;
            Destroy(leftPanel);
            leftPanel = null;
        }
        if (rightPanel != null)
        {
            foreach (Collider collider in rightPanel.GetComponents<Collider>())
                collider.enabled = false;
            Destroy(rightPanel);
            rightPanel = null;
        }
    }

    private void OnDestroy()
    {
        if (match != null)
        {
            match.ShotResolved -= OnShotResolved;
            match.ShotImpactResolved -= OnImpactResolved;
        }
        ClearPanels();
    }

    private static void Fail(string detail)
    {
        Debug.LogError("CS2 Viewer: shotgun spread play probe failed: " + detail);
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
