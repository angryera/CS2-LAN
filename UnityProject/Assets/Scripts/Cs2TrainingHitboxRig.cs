using System.Collections.Generic;
using UnityEngine;

/// <summary>Simple hit groups that track the visible SAS skeleton each frame.</summary>
public sealed class Cs2TrainingHitboxRig
{
    private struct Segment
    {
        public Transform Start;
        public Transform End;
        public Transform Shape;
        public CapsuleCollider Collider;
        public float Radius;
    }

    private struct Joint
    {
        public Transform Bone;
        public Transform Shape;
    }

    private readonly List<Segment> segments = new List<Segment>(12);
    private readonly List<Joint> joints = new List<Joint>(6);
    private readonly Transform owner;
    public Collider BodyCollider { get; private set; }
    public Collider HeadCollider { get; private set; }
    public int ColliderCount => segments.Count + joints.Count;

    public Cs2TrainingHitboxRig(Transform target, Transform model)
    {
        owner = target;
        Dictionary<string, Transform> bones = new Dictionary<string, Transform>();
        foreach (Transform bone in model.GetComponentsInChildren<Transform>(true))
            if (!bones.ContainsKey(bone.name)) bones.Add(bone.name, bone);

        // Radii approximate the SAS PHYS body proportions in this project.
        // Gameplay uses a single body group plus a separate head group.
        BodyCollider = AddSegment(bones, "Body", "spine_1", "neck_0", 0.18f);
        AddSegment(bones, "Pelvis", "pelvis", "spine_1", 0.17f);
        AddSegment(bones, "Upper arm L", "arm_upper_L", "arm_lower_L", 0.095f);
        AddSegment(bones, "Lower arm L", "arm_lower_L", "hand_L", 0.075f);
        AddSegment(bones, "Upper arm R", "arm_upper_R", "arm_lower_R", 0.095f);
        AddSegment(bones, "Lower arm R", "arm_lower_R", "hand_R", 0.075f);
        AddSegment(bones, "Upper leg L", "leg_upper_L", "leg_lower_L", 0.12f);
        AddSegment(bones, "Lower leg L", "leg_lower_L", "ankle_L", 0.09f);
        AddSegment(bones, "Upper leg R", "leg_upper_R", "leg_lower_R", 0.12f);
        AddSegment(bones, "Lower leg R", "leg_lower_R", "ankle_R", 0.09f);
        AddJoint(bones, "Hand L", "hand_L", 0.065f);
        AddJoint(bones, "Hand R", "hand_R", 0.065f);
        AddSegment(bones, "Foot L", "ankle_L", "ball_L", 0.075f);
        AddSegment(bones, "Foot R", "ankle_R", "ball_R", 0.075f);
        HeadCollider = AddJoint(bones, "Head", "head_0", 0.135f);
        UpdatePose();
    }

    public void UpdatePose()
    {
        for (int i = 0; i < segments.Count; i++)
        {
            Segment part = segments[i];
            Vector3 from = part.Start.position;
            Vector3 to = part.End.position;
            Vector3 axis = to - from;
            part.Shape.SetPositionAndRotation((from + to) * 0.5f,
                axis.sqrMagnitude > 0.000001f
                    ? Quaternion.FromToRotation(Vector3.up, axis)
                    : owner.rotation);
            part.Collider.height = Mathf.Max(part.Radius * 2f,
                axis.magnitude + part.Radius * 2f);
        }
        for (int i = 0; i < joints.Count; i++)
        {
            Joint part = joints[i];
            part.Shape.position = part.Bone.position;
        }
    }

    private Collider AddSegment(Dictionary<string, Transform> bones,
        string name, string start, string end, float radius)
    {
        GameObject shape = new GameObject(name);
        shape.transform.SetParent(owner, false);
        CapsuleCollider collider = shape.AddComponent<CapsuleCollider>();
        collider.radius = radius;
        collider.direction = 1;
        segments.Add(new Segment
        {
            Start = NeedBone(bones, start), End = NeedBone(bones, end),
            Shape = shape.transform, Collider = collider, Radius = radius
        });
        return collider;
    }

    private Collider AddJoint(Dictionary<string, Transform> bones,
        string name, string boneName, float radius)
    {
        GameObject shape = new GameObject(name);
        shape.transform.SetParent(owner, false);
        SphereCollider collider = shape.AddComponent<SphereCollider>();
        collider.radius = radius;
        joints.Add(new Joint { Bone = NeedBone(bones, boneName),
            Shape = shape.transform });
        return collider;
    }

    private static Transform NeedBone(Dictionary<string, Transform> bones, string name)
    {
        Transform result;
        if (bones.TryGetValue(name, out result)) return result;
        throw new System.InvalidOperationException("Training agent bone missing: " + name);
    }
}
