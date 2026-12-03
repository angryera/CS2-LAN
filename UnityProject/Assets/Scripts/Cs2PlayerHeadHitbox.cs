using UnityEngine;

/// <summary>
/// LAN damage hitboxes for the local player. The movement controller stays on
/// the raycast-excluded layer while body and head use the same shapes as a
/// remote Cs2Bot, so clients can score headshots against the host.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(CharacterController))]
public sealed class Cs2PlayerHeadHitbox : MonoBehaviour
{
    private const int HitboxLayer = 0;
    private const int ControllerRaycastExcludedLayer = 8;
    private const float StandingControllerHeight = 1.8288f;
    private const float BodyStandingCenter = 0.78f;
    private const float BodyStandingHeight = 1.42f;
    private const float BodyRadius = 0.29f;
    private const float HeadRadius = 0.18f;

    private CharacterController controller;
    private CapsuleCollider bodyCollider;
    private SphereCollider headCollider;
    private int originalLayer;
    private bool lanActive;

    public bool LanActive => lanActive;
    public CapsuleCollider BodyCollider => bodyCollider;
    public SphereCollider HeadCollider => headCollider;

    /// <summary>Enable only while this player is the LAN host. The component
    /// can be installed during match initialization without changing offline
    /// movement or raycasts.</summary>
    public void SetLanActive(bool active)
    {
        if (active)
        {
            if (lanActive)
            {
                // CharacterController re-enable drops ignored collider pairs.
                // A fresh round must restore these even when the hitboxes
                // themselves stayed active through the reset.
                if (controller != null && bodyCollider != null &&
                    headCollider != null && controller.enabled)
                {
                    Physics.IgnoreCollision(controller, bodyCollider, true);
                    Physics.IgnoreCollision(controller, headCollider, true);
                }
                Refresh();
                return;
            }
            EnsureHitboxes();
            if (controller == null || bodyCollider == null || headCollider == null)
                return;
            originalLayer = gameObject.layer;
            lanActive = true;
            gameObject.layer = ControllerRaycastExcludedLayer;
            bodyCollider.enabled = true;
            headCollider.enabled = true;
            Physics.IgnoreCollision(controller, bodyCollider, true);
            Physics.IgnoreCollision(controller, headCollider, true);
            Refresh();
        }
        else if (lanActive)
        {
            lanActive = false;
            if (bodyCollider != null) bodyCollider.enabled = false;
            if (headCollider != null) headCollider.enabled = false;
            gameObject.layer = originalLayer;
        }
    }

    /// <summary>Keep head and torso aligned when the viewer changes its
    /// CharacterController dimensions for crouching.</summary>
    public void Refresh()
    {
        if (!lanActive || controller == null || bodyCollider == null ||
            headCollider == null) return;
        // Team selection can restore the scene's original Player layer.
        // Keep the movement controller out of the gameplay bullet mask.
        if (gameObject.layer != ControllerRaycastExcludedLayer)
            gameObject.layer = ControllerRaycastExcludedLayer;
        float height = Mathf.Max(controller.height, 2f * HeadRadius);
        float bottom = controller.center.y - height * 0.5f;
        Vector3 center = controller.center;
        float bodyCenter = bottom + height *
            (BodyStandingCenter / StandingControllerHeight);
        bodyCollider.transform.localPosition = new Vector3(
            center.x, bodyCenter, center.z);
        bodyCollider.height = Mathf.Max(BodyRadius * 2f,
            height * (BodyStandingHeight / StandingControllerHeight));
        headCollider.transform.localPosition = new Vector3(
            center.x, bottom + height - HeadRadius, center.z);
    }

    private void Update() { Refresh(); }
    private void LateUpdate() { Refresh(); }

    private void EnsureHitboxes()
    {
        if (controller == null) controller = GetComponent<CharacterController>();
        if (bodyCollider == null)
        {
            GameObject body = new GameObject("Body");
            body.layer = HitboxLayer;
            body.transform.SetParent(transform, false);
            bodyCollider = body.AddComponent<CapsuleCollider>();
            bodyCollider.radius = BodyRadius;
            bodyCollider.height = BodyStandingHeight;
            bodyCollider.enabled = false;
        }
        if (headCollider == null)
        {
            GameObject head = new GameObject("Head");
            head.layer = HitboxLayer;
            head.transform.SetParent(transform, false);
            headCollider = head.AddComponent<SphereCollider>();
            headCollider.radius = HeadRadius;
            headCollider.enabled = false;
        }
    }

    private void OnDisable() { SetLanActive(false); }

    private void OnDestroy()
    {
        SetLanActive(false);
        if (bodyCollider != null) Destroy(bodyCollider.gameObject);
        if (headCollider != null) Destroy(headCollider.gameObject);
    }
}
