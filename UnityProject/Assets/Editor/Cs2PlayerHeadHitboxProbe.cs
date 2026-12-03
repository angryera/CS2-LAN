using System;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>Map-free checks for host body and head raycast hitboxes.</summary>
public static class Cs2PlayerHeadHitboxProbe
{
    private static int assertions;

    [MenuItem("Tools/CS2/Validate LAN Player Head Hitbox")]
    public static void Verify()
    {
        assertions = 0;
        GameObject player = new GameObject("Player head hitbox probe");
        try
        {
            player.transform.position = new Vector3(777f, 777f, 777f);
            player.layer = 0;
            CharacterController controller = player.AddComponent<CharacterController>();
            controller.height = 1.8288f;
            controller.radius = 0.4064f;
            controller.center = Vector3.up * 0.9144f;
            Cs2Damageable damageable = player.AddComponent<Cs2Damageable>();
            Cs2PlayerHeadHitbox hitboxes = player.AddComponent<Cs2PlayerHeadHitbox>();

            Require(!hitboxes.LanActive && player.layer == 0,
                "install changed offline player raycasts");
            hitboxes.SetLanActive(true);
            Require(hitboxes.LanActive && player.layer == 8,
                "LAN controller was not excluded from bullet raycasts");
            Require(hitboxes.BodyCollider != null && hitboxes.HeadCollider != null &&
                hitboxes.BodyCollider.enabled && hitboxes.HeadCollider.enabled,
                "LAN body or head collider missing");
            Require(hitboxes.BodyCollider.gameObject.layer == 0 &&
                hitboxes.HeadCollider.gameObject.layer == 0,
                "LAN damage colliders are not in the bullet mask");
            Require(Physics.GetIgnoreCollision(controller, hitboxes.BodyCollider) &&
                Physics.GetIgnoreCollision(controller, hitboxes.HeadCollider),
                "hitboxes obstruct their own movement controller");
            Require(!hitboxes.BodyCollider.isTrigger && !hitboxes.HeadCollider.isTrigger &&
                hitboxes.BodyCollider.attachedRigidbody == null &&
                hitboxes.HeadCollider.attachedRigidbody == null,
                "hitboxes changed movement physics");
            Require(Mathf.Abs(hitboxes.HeadCollider.transform.localPosition.y - 1.6488f)
                < 0.002f, "standing head is not at bot head height");
            Require(Hit(player.transform.position, 1.6488f).collider ==
                hitboxes.HeadCollider, "standing head ray struck body/controller first");
            Require(Hit(player.transform.position, 0.78f).collider ==
                hitboxes.BodyCollider, "standing torso ray missed body hitbox");
            Require(hitboxes.HeadCollider.GetComponentInParent<Cs2Damageable>() ==
                damageable, "head collider does not resolve to local player health");

            controller.height = 1.3716f;
            controller.center = Vector3.up * 0.6858f;
            hitboxes.Refresh();
            Require(Mathf.Abs(hitboxes.HeadCollider.transform.localPosition.y -
                1.1916f) < 0.002f, "crouched head did not follow viewer collider");
            Require(Hit(player.transform.position, 1.1916f).collider ==
                hitboxes.HeadCollider, "crouched head ray struck body/controller first");

            controller.enabled = false;
            controller.enabled = true;
            hitboxes.SetLanActive(true);
            Require(Physics.GetIgnoreCollision(controller,
                    hitboxes.BodyCollider) &&
                Physics.GetIgnoreCollision(controller, hitboxes.HeadCollider),
                "round restart lost the controller/hitbox collision exclusion");

            hitboxes.SetLanActive(false);
            Require(!hitboxes.LanActive && player.layer == 0 &&
                !hitboxes.BodyCollider.enabled && !hitboxes.HeadCollider.enabled,
                "leaving LAN did not restore offline collision state");
            Debug.Log("CS2 player head hitbox probe PASS: " + assertions +
                " assertions; standing/crouched body/head hits, host damage routing, " +
                "movement isolation, LAN teardown.");
        }
        finally
        {
            Object.DestroyImmediate(player);
        }
    }

    private static RaycastHit Hit(Vector3 root, float height)
    {
        Physics.SyncTransforms();
        RaycastHit hit;
        Physics.Raycast(root + Vector3.back * 2f + Vector3.up * height,
            Vector3.forward, out hit, 4f, Cs2LocalMatch.HitMask,
            QueryTriggerInteraction.Ignore);
        return hit;
    }

    private static void Require(bool condition, string message)
    {
        assertions++;
        if (!condition) throw new InvalidOperationException(message);
    }
}
