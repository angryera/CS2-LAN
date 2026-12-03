using System;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>Map-free checks for client-view-aligned host hitbox rewind.</summary>
public static class Cs2LanHitboxHistoryProbe
{
    private static int assertions;

    [MenuItem("Tools/CS2/Validate LAN Hitbox Rewind")]
    public static void Verify()
    {
        assertions = 0;
        CapsuleCollider shooterBody;
        SphereCollider shooterHead;
        CapsuleCollider targetBody;
        SphereCollider targetHead;
        Vector3 anchor = new Vector3(813f, 713f, 813f);
        Cs2Damageable shooter = CreateTarget("Shooter", anchor +
            Vector3.left * 2f, Cs2MatchTeam.CounterTerrorists,
            out shooterBody, out shooterHead);
        Cs2Damageable target = CreateTarget("Target", anchor,
            Cs2MatchTeam.Terrorists, out targetBody, out targetHead);
        try
        {
            Cs2LanHitboxHistory history = new Cs2LanHitboxHistory();
            history.BeginCapture(100u, 10f, 3);
            history.CaptureTarget(1, shooter);
            history.CaptureTarget(2, target);
            history.EndCapture();

            shooter.transform.position += Vector3.left;
            target.transform.position += Vector3.right * 2f;
            targetHead.transform.localPosition = Vector3.up * 1.4f;
            targetBody.height = 1f;
            history.BeginCapture(101u, 10.1f, 3);
            history.CaptureTarget(1, shooter);
            history.CaptureTarget(2, target);
            history.EndCapture();
            Physics.SyncTransforms();

            Require(!history.TryBeginRewind(1, 102u, 10.05f, 10.2f, 3),
                "accepted a future or uncaptured snapshot sequence");
            Require(!history.TryBeginRewind(1, 101u, 10.05f, 10.2f, 4),
                "accepted hitboxes from another round");
            Require(!history.TryBeginRewind(1, 101u, 9.99f, 10.2f, 3),
                "accepted a render time before captured history");
            Require(!history.TryBeginRewind(1, 101u, 10.11f, 10.2f, 3),
                "accepted a render time after the acknowledged snapshot");
            Require(!history.TryBeginRewind(1, 101u, 10.05f, 10.5f, 3),
                "accepted a stale shot outside the bounded rewind window");
            Require(targetHead.transform.position.x == anchor.x + 2f,
                "invalid request moved a target hitbox");

            Require(history.TryBeginRewind(1, 101u, 10.05f, 10.2f, 3),
                "valid client render time did not rewind");
            try
            {
                Require(target.transform.position.x == anchor.x + 2f,
                    "rewind moved the target root or movement controller");
                Require(Mathf.Abs(targetHead.transform.position.x -
                    (anchor.x + 1f)) < 0.001f,
                    "head collider did not interpolate between snapshots");
                Require(Mathf.Abs(targetHead.transform.position.y -
                    (anchor.y + 1.525f)) < 0.001f,
                    "crouch head height did not interpolate");
                Require(Mathf.Abs(targetBody.height - 1.21f) < 0.001f,
                    "crouch torso shape did not interpolate");
                Require(Mathf.Abs(shooterHead.transform.position.x -
                    (anchor.x - 3f)) < 0.001f,
                    "rewind moved the shooter's own hitboxes");
                Require(HitHead(anchor + Vector3.right +
                    Vector3.up * 1.525f) == targetHead,
                    "raycast missed the target at the rendered position");
                Require(HitHead(anchor + Vector3.right * 2f +
                    Vector3.up * 1.525f) != targetHead,
                    "target was still hittable only at its current position");
            }
            finally { history.EndRewind(); }

            Require(Mathf.Abs(targetHead.transform.position.x -
                (anchor.x + 2f)) < 0.001f &&
                Mathf.Abs(targetHead.transform.position.y -
                (anchor.y + 1.4f)) < 0.001f &&
                Mathf.Abs(targetBody.height - 1f) < 0.001f,
                "hitbox position or shape was not restored after the shot");
            Require(HitHead(anchor + Vector3.right * 2f +
                Vector3.up * 1.4f) == targetHead,
                "restored hitbox is not raycastable at current position");

            Require(history.TryBeginRewind(1, 101u, 10.05f, 10.2f, 3),
                "history could not rewind again after restoration");
            history.Clear();
            Require(Mathf.Abs(targetHead.transform.position.x -
                (anchor.x + 2f)) < 0.001f,
                "clearing history did not restore an active rewind");
            Require(!history.TryBeginRewind(1, 101u, 10.05f, 10.2f, 3),
                "cleared history accepted an old sequence");

            history.BeginCapture(200u, 20f, 3);
            history.CaptureTarget(1, shooter);
            history.CaptureTarget(2, target);
            history.EndCapture();
            target.transform.position += Vector3.right * 10f;
            history.BeginCapture(201u, 20.1f, 3);
            history.CaptureTarget(1, shooter);
            history.CaptureTarget(2, target);
            history.EndCapture();
            float afterTeleport = targetHead.transform.position.x;
            Require(!history.TryBeginRewind(1, 201u, 20.05f, 20.2f, 3),
                "rewind blended a target through a teleport");
            Require(Mathf.Abs(targetHead.transform.position.x - afterTeleport) <
                0.001f, "teleport rejection moved a hitbox");
            target.transform.position += Vector3.right * 10f;
            float newestPosition = targetHead.transform.position.x;
            Require(!history.TryBeginRewind(1, 201u, 20.1f, 20.2f, 3),
                "rewind used a snapshot before a newer teleport");
            Require(Mathf.Abs(targetHead.transform.position.x - newestPosition) <
                0.001f, "newer teleport rejection moved a hitbox");

            Debug.Log("CS2 LAN hitbox rewind probe PASS: " + assertions +
                " assertions; bounded snapshot alignment, interpolated head " +
                "and crouch body, teleport gaps, shooter isolation, and full restoration.");
        }
        finally
        {
            Object.DestroyImmediate(shooter.gameObject);
            Object.DestroyImmediate(target.gameObject);
        }
    }

    private static Cs2Damageable CreateTarget(string name, Vector3 position,
        Cs2MatchTeam team, out CapsuleCollider body,
        out SphereCollider head)
    {
        GameObject root = new GameObject(name);
        root.transform.position = position;
        Cs2Damageable damageable = root.AddComponent<Cs2Damageable>();
        damageable.Configure(name, team, false);
        damageable.ResetVitals(100, 0, false);
        GameObject torso = new GameObject("Body");
        torso.transform.SetParent(root.transform, false);
        torso.transform.localPosition = Vector3.up * 0.78f;
        body = torso.AddComponent<CapsuleCollider>();
        body.radius = 0.29f;
        body.height = 1.42f;
        GameObject skull = new GameObject("Head");
        skull.transform.SetParent(root.transform, false);
        skull.transform.localPosition = Vector3.up * 1.65f;
        head = skull.AddComponent<SphereCollider>();
        head.radius = 0.18f;
        return damageable;
    }

    private static Collider HitHead(Vector3 center)
    {
        Physics.SyncTransforms();
        RaycastHit hit;
        Physics.Raycast(center + Vector3.back * 2f,
            Vector3.forward, out hit, 4f, Cs2LocalMatch.HitMask,
            QueryTriggerInteraction.Ignore);
        return hit.collider;
    }

    private static void Require(bool condition, string message)
    {
        assertions++;
        if (!condition) throw new InvalidOperationException(message);
    }
}
