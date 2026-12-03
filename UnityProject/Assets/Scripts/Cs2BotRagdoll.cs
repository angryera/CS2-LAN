using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Turns an imported CS2 agent's current skinned pose into a physical corpse.
/// Physics bodies live on the existing skin bones, so the mesh follows the
/// joints as they settle against the map collision, including ramps and stairs.
/// </summary>
public static class Cs2BotRagdoll
{
    // The bones and relative body masses below are shared by the official
    // Leet/SAS PHYS blocks. Collision shapes and CharacterJoint frames remain
    // Unity approximations until the Source constraint frames are converted.
    private struct Part
    {
        public string Bone;
        public string Parent;
        public string Start;
        public string End;
        public float Radius;
        public float Mass;
        public float Twist;
        public float Swing;
        public bool Sphere;

        public Part(string bone, string parent, string start, string end,
            float radius, float mass, float twist, float swing, bool sphere = false)
        {
            Bone = bone;
            Parent = parent;
            Start = start;
            End = end;
            Radius = radius;
            Mass = mass;
            Twist = twist;
            Swing = swing;
            Sphere = sphere;
        }
    }

    private static readonly Part[] Parts =
    {
        new Part("pelvis", null, "pelvis", "spine_1", 0.17f, 50f, 0f, 0f),
        new Part("spine_2", "pelvis", "spine_1", "neck_0", 0.17f, 50f, 18f, 22f),
        new Part("head_0", "spine_2", "head_0", "head_0", 0.13f, 12f, 32f, 35f, true),
        new Part("arm_upper_L", "spine_2", "arm_upper_L", "arm_lower_L", 0.095f, 7f, 45f, 65f),
        new Part("arm_lower_L", "arm_upper_L", "arm_lower_L", "hand_L", 0.075f, 7f, 12f, 70f),
        new Part("hand_L", "arm_lower_L", "hand_L", "hand_L", 0.065f, 3f, 25f, 35f, true),
        new Part("arm_upper_R", "spine_2", "arm_upper_R", "arm_lower_R", 0.095f, 7f, 45f, 65f),
        new Part("arm_lower_R", "arm_upper_R", "arm_lower_R", "hand_R", 0.075f, 7f, 12f, 70f),
        new Part("hand_R", "arm_lower_R", "hand_R", "hand_R", 0.065f, 3f, 25f, 35f, true),
        new Part("leg_upper_L", "pelvis", "leg_upper_L", "leg_lower_L", 0.12f, 35f, 35f, 55f),
        new Part("leg_lower_L", "leg_upper_L", "leg_lower_L", "ankle_L", 0.09f, 25f, 10f, 70f),
        new Part("ankle_L", "leg_lower_L", "ankle_L", "ball_L", 0.075f, 3f, 22f, 35f),
        new Part("leg_upper_R", "pelvis", "leg_upper_R", "leg_lower_R", 0.12f, 35f, 35f, 55f),
        new Part("leg_lower_R", "leg_upper_R", "leg_lower_R", "ankle_R", 0.09f, 25f, 10f, 70f),
        new Part("ankle_R", "leg_lower_R", "ankle_R", "ball_R", 0.075f, 3f, 22f, 35f)
    };

    private static PhysicMaterial groundGrip;

    /// <returns>False if the imported model lacks a required bone, leaving the
    /// caller free to use its nonphysical death animation.</returns>
    public static bool Activate(Transform model, Vector3 hitPoint,
        Vector3 impulseDirection, Vector3 sourceVelocity = default(Vector3))
    {
        if (model == null) return false;

        // Validate the whole skeleton before modifying it. A partial ragdoll
        // would leave some skin bones behind at their last animation pose.
        Dictionary<string, Transform> bones = new Dictionary<string, Transform>();
        foreach (Part part in Parts)
        {
            if (!RequireBone(model, bones, part.Bone) ||
                !RequireBone(model, bones, part.Start) ||
                !RequireBone(model, bones, part.End) ||
                (part.Parent != null && !RequireBone(model, bones, part.Parent)))
            {
                Debug.LogWarning("CS2 ragdoll: a required bone is missing from " +
                    model.name + "; using the death animation instead.", model);
                return false;
            }
        }
        if (bones["pelvis"].GetComponent<Rigidbody>() != null) return true;

        Dictionary<string, Rigidbody> bodies =
            new Dictionary<string, Rigidbody>(Parts.Length);
        List<Collider> colliders = new List<Collider>(Parts.Length);
        Vector3 inheritedVelocity = Vector3.ClampMagnitude(sourceVelocity, 7f);

        // Build every physical body first. Joint anchors can then be measured
        // from the exact animated pose at the moment the bot was hit.
        foreach (Part part in Parts)
        {
            Transform bone = bones[part.Bone];
            GameObject shape = new GameObject("Ragdoll Collider");
            // Layer 8 is excluded from player and bot weapon/sight raycasts,
            // while the physics layer matrix still lets it hit the map.
            shape.layer = 8;
            shape.transform.SetParent(bone, false);
            Collider collider = part.Sphere
                ? CreateSphere(shape, part.Radius)
                : CreateCapsule(shape, bone, bones[part.Start],
                    bones[part.End], part.Radius);
            collider.sharedMaterial = GroundGrip;
            colliders.Add(collider);

            Rigidbody body = bone.gameObject.AddComponent<Rigidbody>();
            body.mass = part.Mass;
            body.drag = 0.08f;
            body.angularDrag = 0.12f;
            body.interpolation = RigidbodyInterpolation.Interpolate;
            body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
            body.maxAngularVelocity = 12f;
            body.solverIterations = 12;
            body.solverVelocityIterations = 4;
            body.velocity = inheritedVelocity;
            bodies.Add(part.Bone, body);
        }

        foreach (Part part in Parts)
        {
            if (part.Parent == null) continue;
            Transform bone = bones[part.Bone];
            Rigidbody parent = bodies[part.Parent];
            CharacterJoint joint = bone.gameObject.AddComponent<CharacterJoint>();
            joint.connectedBody = parent;
            joint.autoConfigureConnectedAnchor = false;
            joint.anchor = Vector3.zero;
            joint.connectedAnchor = parent.transform.InverseTransformPoint(bone.position);
            joint.enableCollision = false;
            joint.enablePreprocessing = false;

            Vector3 segment = bones[part.End].position - bones[part.Start].position;
            Vector3 axis = segment.sqrMagnitude > 0.00001f
                ? bone.InverseTransformDirection(segment.normalized) : Vector3.right;
            axis.Normalize();
            Vector3 reference = Mathf.Abs(Vector3.Dot(axis, Vector3.up)) < 0.85f
                ? Vector3.up : Vector3.forward;
            joint.axis = axis;
            joint.swingAxis = Vector3.Cross(axis, reference).normalized;
            joint.lowTwistLimit = new SoftJointLimit { limit = -part.Twist };
            joint.highTwistLimit = new SoftJointLimit { limit = part.Twist };
            joint.swing1Limit = new SoftJointLimit { limit = part.Swing };
            joint.swing2Limit = new SoftJointLimit { limit = part.Swing };
        }

        // The initial CS2 pose has overlapping limbs. Ignore internal pairs
        // to prevent those overlaps from throwing the corpse into the air.
        for (int i = 0; i < colliders.Count; i++)
            for (int j = i + 1; j < colliders.Count; j++)
                Physics.IgnoreCollision(colliders[i], colliders[j]);

        Physics.SyncTransforms();
        Vector3 direction = impulseDirection.sqrMagnitude > 0.0001f
            ? impulseDirection.normalized : model.forward;
        if (direction.sqrMagnitude < 0.0001f) direction = Vector3.forward;
        Rigidbody struck = bodies["spine_2"];
        float closest = float.PositiveInfinity;
        foreach (Part part in Parts)
        {
            Rigidbody body = bodies[part.Bone];
            float distance = (body.worldCenterOfMass - hitPoint).sqrMagnitude;
            if (distance >= closest) continue;
            closest = distance;
            struck = body;
        }
        // A modest kick communicates shot direction; gravity and joints do
        // the actual fall and ground contact. Keep head hits under control.
        Vector3 point = closest < 2.25f ? hitPoint : struck.worldCenterOfMass;
        struck.AddForceAtPosition(direction * 6f, point, ForceMode.Impulse);
        return true;
    }

    private static bool RequireBone(Transform model,
        Dictionary<string, Transform> bones, string name)
    {
        if (bones.ContainsKey(name)) return true;
        Transform found = FindBone(model, name);
        if (found == null) return false;
        bones.Add(name, found);
        return true;
    }

    private static Transform FindBone(Transform root, string name)
    {
        if (root.name == name) return root;
        for (int i = 0; i < root.childCount; i++)
        {
            Transform found = FindBone(root.GetChild(i), name);
            if (found != null) return found;
        }
        return null;
    }

    private static Collider CreateSphere(GameObject shape, float radius)
    {
        SphereCollider collider = shape.AddComponent<SphereCollider>();
        collider.radius = radius;
        return collider;
    }

    private static Collider CreateCapsule(GameObject shape, Transform owner,
        Transform start, Transform end, float radius)
    {
        Vector3 a = owner.InverseTransformPoint(start.position);
        Vector3 b = owner.InverseTransformPoint(end.position);
        Vector3 segment = b - a;
        shape.transform.localPosition = (a + b) * 0.5f;
        if (segment.sqrMagnitude > 0.00001f)
            shape.transform.localRotation =
                Quaternion.FromToRotation(Vector3.up, segment.normalized);
        CapsuleCollider collider = shape.AddComponent<CapsuleCollider>();
        collider.direction = 1;
        collider.radius = radius;
        collider.height = Mathf.Max(segment.magnitude * 0.9f, radius * 2f);
        return collider;
    }

    private static PhysicMaterial GroundGrip
    {
        get
        {
            if (groundGrip != null) return groundGrip;
            groundGrip = new PhysicMaterial("CS2 Bot Ragdoll Grip")
            {
                dynamicFriction = 0.8f,
                staticFriction = 1f,
                bounciness = 0f,
                frictionCombine = PhysicMaterialCombine.Maximum,
                bounceCombine = PhysicMaterialCombine.Minimum
            };
            return groundGrip;
        }
    }
}
