#if UNITY_EDITOR
using System.Collections;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Play-mode AK burst. Confirms later shots leave the first impact point.
/// </summary>
public sealed class Cs2RecoilPlayProbeRunner : MonoBehaviour
{
    private const string ArmKey = "Cs2.RecoilPlayProbe.Armed";

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Install()
    {
        if (!SessionState.GetBool(ArmKey, false)) return;
        if (FindObjectOfType<Cs2RecoilPlayProbeRunner>() != null) return;
        new GameObject("Recoil play probe").AddComponent<Cs2RecoilPlayProbeRunner>();
    }

    private void Start()
    {
        StartCoroutine(Run());
    }

    private IEnumerator Run()
    {
        string detail;
        if (!Cs2RecoilPattern.AkKickMatches(out detail) ||
            !Cs2RecoilPattern.ScopedRecoilMatches(out detail) ||
            !Cs2WeaponZoomTable.MatchesOfficial(out detail) ||
            !Cs2ScopeController.MatchesBehavior(out detail))
        {
            Fail(detail);
            yield break;
        }

        float deadline = Time.realtimeSinceStartup + 20f;
        while (Cs2LocalMatch.Instance == null && Time.realtimeSinceStartup < deadline)
            yield return null;
        Cs2LocalMatch match = Cs2LocalMatch.Instance;
        if (match == null)
        {
            Fail("local match was not created");
            yield break;
        }

        deadline = Time.realtimeSinceStartup + 120f;
        while (!match.ShotsCount && Time.realtimeSinceStartup < deadline)
            yield return null;
        if (!match.ShotsCount)
        {
            Fail("shots were not live. phase=" + match.Phase);
            yield break;
        }
        yield return new WaitForFixedUpdate();

        FirstPersonViewer viewer = match.GetComponent<FirstPersonViewer>();
        Cs2Damageable player = match.PlayerBody;
        Camera camera = viewer != null ? viewer.ViewCamera : null;
        if (player == null || camera == null)
        {
            Fail("player camera is missing");
            yield break;
        }

        Vector3 flat = Vector3.ProjectOnPlane(camera.transform.forward, Vector3.up);
        if (flat.sqrMagnitude < 0.01f) flat = Vector3.forward;
        Vector3 aim = (flat.normalized + Vector3.down * 0.65f).normalized;
        Vector3 origin = camera.transform.position;
        Vector3[] points = new Vector3[8];
        bool[] struck = new bool[8];
        string[] names = new string[8];
        Vector2 baseline = viewer.ApplyRecoilPunch();
        float basePitch = SignedAngle(camera.transform.localEulerAngles.x);
        float baseYaw = SignedAngle(camera.transform.localEulerAngles.y);
        float maxPitch = 0f;
        float maxYaw = 0f;
        for (int shot = 0; shot < points.Length; shot++)
        {
            match.FireHitscan(origin, aim, Vector3.up, "weapon_ak47", false, player);
            viewer.ApplyRecoilPunch();
            float pitchKick = SignedAngle(camera.transform.localEulerAngles.x) - basePitch;
            float yawKick = SignedAngle(camera.transform.localEulerAngles.y) - baseYaw;
            maxPitch = Mathf.Max(maxPitch, Mathf.Abs(pitchKick));
            maxYaw = Mathf.Max(maxYaw, Mathf.Abs(yawKick));
            Vector3 direction = match.LastShotDirection;
            points[shot] = origin + direction * 8f;
            RaycastHit[] hits = Physics.RaycastAll(origin, direction, 40f,
                Cs2LocalMatch.HitMask, QueryTriggerInteraction.Ignore);
            System.Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
            for (int i = 0; i < hits.Length; i++)
            {
                Collider collider = hits[i].collider;
                if (collider == null) continue;
                Transform hitTransform = collider.transform;
                if (hitTransform == player.transform || hitTransform.IsChildOf(player.transform))
                    continue;
                points[shot] = hits[i].point;
                struck[shot] = true;
                names[shot] = collider.name;
                break;
            }
            yield return new WaitForSeconds(0.1f);
        }

        yield return new WaitForSeconds(1f);
        viewer.ApplyRecoilPunch();
        float pitchLeft = SignedAngle(camera.transform.localEulerAngles.x) - basePitch;
        float yawLeft = SignedAngle(camera.transform.localEulerAngles.y) - baseYaw;

        float gap = Vector3.Distance(points[0], points[4]);
        float angle = Vector3.Angle(points[0] - origin, points[4] - origin);
        if (!struck[0] || !struck[4] || gap < 0.04f || angle < 0.4f ||
            maxPitch < 0.4f || maxYaw < 0.1f ||
            Mathf.Abs(pitchLeft) > 0.2f || Mathf.Abs(yawLeft) > 0.2f)
        {
            Fail("AK burst did not punch the camera. gap=" + gap.ToString("0.000") +
                " angle=" + angle.ToString("0.00") +
                " pitch=" + maxPitch.ToString("0.00") +
                " yaw=" + maxYaw.ToString("0.00") +
                " left=" + pitchLeft.ToString("0.00") + "," + yawLeft.ToString("0.00") +
                " base=" + baseline.ToString("0.00") +
                " hit0=" + struck[0] + ":" + names[0] +
                " hit4=" + struck[4] + ":" + names[4]);
            yield break;
        }

        Debug.Log("CS2 Viewer: AK recoil burst passed. Shot 5 landed " +
            gap.ToString("0.00") + " m and " + angle.ToString("0.00") +
            " deg from shot 1. Camera kicked " + maxPitch.ToString("0.00") +
            " pitch and " + maxYaw.ToString("0.00") +
            " yaw, then returned to " + pitchLeft.ToString("0.00") + ", " +
            yawLeft.ToString("0.00") + ".");
        Finish(0);
    }

    private static float SignedAngle(float degrees)
    {
        if (degrees > 180f) degrees -= 360f;
        return degrees;
    }

    private static void Fail(string message)
    {
        Debug.LogError("CS2 Viewer: recoil play probe failed: " + message);
        Finish(1);
    }

    private static void Finish(int exitCode)
    {
        SessionState.SetBool(ArmKey, false);
        if (Application.isBatchMode) EditorApplication.Exit(exitCode);
    }
}
#endif
