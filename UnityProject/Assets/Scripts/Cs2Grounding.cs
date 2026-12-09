using UnityEngine;

public static class Cs2Grounding
{
    private const float GroundSnapMargin = 0.025f;
    private const float GroundProbeHeight = 0.05f;

    public static bool TrySnapToGround(CharacterController controller,
        float horizontalDistance)
    {
        return TrySnapToGround(controller, horizontalDistance, Vector3.zero);
    }

    public static bool TrySnapToGround(CharacterController controller,
        float horizontalDistance, Vector3 horizontalDirection)
    {
        if (controller == null || !controller.enabled) return false;

        float slopeRadians = Mathf.Clamp(controller.slopeLimit, 0f, 89f) *
            Mathf.Deg2Rad;
        float minimumWalkableNormalY = Mathf.Cos(slopeRadians);
        float baseDrop = Mathf.Max(0f, horizontalDistance) *
            Mathf.Tan(slopeRadians) + controller.skinWidth + GroundSnapMargin;
        // A capsule touching a slope at its rounded foot can have its bottom
        // center above the surface. Search that clearance, but allow it only
        // when the hit normal confirms a walkable slope.
        float maxDrop = Mathf.Min(controller.stepOffset, baseDrop +
            controller.radius * (1f / minimumWalkableNormalY - 1f));
        Vector3 origin = controller.transform.position +
            Vector3.up * GroundProbeHeight;
        float candidate;
        if (TryGroundProbe(controller, origin, maxDrop, baseDrop,
                minimumWalkableNormalY, out candidate))
            return MoveDownToGround(controller, candidate);

        horizontalDirection.y = 0f;
        if (horizontalDirection.sqrMagnitude <= 0.000001f) return false;
        Vector3 offset = horizontalDirection.normalized *
            (controller.radius * 0.5f);
        float deepestDrop = -1f;
        if (TryGroundProbe(controller, origin + offset, maxDrop,
                baseDrop, minimumWalkableNormalY, out candidate))
            deepestDrop = candidate;
        if (TryGroundProbe(controller, origin - offset, maxDrop,
                baseDrop, minimumWalkableNormalY, out candidate))
            deepestDrop = Mathf.Max(deepestDrop, candidate);

        // A ray on the uphill side may hit before the rounded capsule foot
        // reaches ground at its center. Move far enough for either offset to
        // make contact; the controller stops at the first collision.
        return deepestDrop >= 0f && MoveDownToGround(controller, deepestDrop);
    }

    private static bool MoveDownToGround(CharacterController controller,
        float drop)
    {
        return (controller.Move(Vector3.down * (drop + GroundSnapMargin)) &
            CollisionFlags.Below) != 0;
    }

    private static bool TryGroundProbe(CharacterController controller,
        Vector3 origin, float maxDrop, float baseDrop,
        float minimumWalkableNormalY, out float drop)
    {
        drop = 0f;
        RaycastHit hit;
        if (!Physics.Raycast(origin, Vector3.down, out hit,
                GroundProbeHeight + maxDrop, Physics.DefaultRaycastLayers,
                QueryTriggerInteraction.Ignore) ||
            hit.collider == controller ||
            hit.transform.IsChildOf(controller.transform) ||
            hit.normal.y < minimumWalkableNormalY)
            return false;

        float allowedDrop = Mathf.Min(controller.stepOffset, baseDrop +
            controller.radius * (1f / hit.normal.y - 1f));
        float candidate = Mathf.Max(0f, hit.distance - GroundProbeHeight);
        if (candidate > allowedDrop) return false;
        drop = candidate;
        return true;
    }
}
