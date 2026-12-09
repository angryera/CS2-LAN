using UnityEngine;

/// <summary>
/// Blends sampled glTF viewmodel clips without a Mecanim controller. The
/// imported clips use transform curves, so their displayed pose can be saved
/// before a new action and blended toward that action's sampled pose.
/// </summary>
internal sealed class Cs2ViewmodelPoseBlend
{
    public enum Easing { Linear, InOutQuad, SmoothStep }

    private struct Pose
    {
        public Vector3 Position;
        public Quaternion Rotation;
        public Vector3 Scale;
    }

    private readonly GameObject model;
    private readonly Transform[] bones;
    private readonly Pose[] restPose;
    private readonly Pose[] previousPose;
    private float blendTime;
    private float blendDuration;
    private Easing blendEasing;

    public bool IsBlending => blendDuration > 0f;
    public float BlendDuration => blendDuration;

    public Cs2ViewmodelPoseBlend(GameObject model)
    {
        this.model = model;
        bones = model.GetComponentsInChildren<Transform>(true);
        restPose = new Pose[bones.Length];
        previousPose = new Pose[bones.Length];
        for (int i = 0; i < bones.Length; i++)
            restPose[i] = Read(bones[i]);
    }

    public void Begin(float duration, Easing easing = Easing.Linear)
    {
        blendDuration = Mathf.Max(0f, duration);
        blendTime = 0f;
        blendEasing = easing;
        if (blendDuration <= 0f) return;
        for (int i = 0; i < bones.Length; i++)
            previousPose[i] = Read(bones[i]);
    }

    public void Cut()
    {
        blendTime = 0f;
        blendDuration = 0f;
    }

    public void Sample(AnimationClip clip, float sampleTime, float deltaTime,
        Transform rotatedBone = null, Quaternion additionalRotation = default(Quaternion))
    {
        // Clips need a stable base pose: several action clips omit curves for
        // bones they do not move. Otherwise a prior action can leak into idle.
        for (int i = 0; i < bones.Length; i++)
            Write(bones[i], restPose[i]);
        clip.SampleAnimation(model, sampleTime);
        if (rotatedBone != null)
            rotatedBone.localRotation = additionalRotation * rotatedBone.localRotation;

        if (blendDuration <= 0f) return;
        blendTime += Mathf.Max(0f, deltaTime);
        float fraction = Mathf.Clamp01(blendTime / blendDuration);
        float eased = blendEasing == Easing.InOutQuad
            ? (fraction < 0.5f
                ? 2f * fraction * fraction
                : 1f - 2f * (1f - fraction) * (1f - fraction))
            : blendEasing == Easing.SmoothStep
                ? fraction * fraction * (3f - 2f * fraction)
                : fraction;
        for (int i = 0; i < bones.Length; i++)
        {
            Pose target = Read(bones[i]);
            Pose start = previousPose[i];
            bones[i].localPosition = Vector3.LerpUnclamped(start.Position, target.Position, eased);
            bones[i].localRotation = Quaternion.SlerpUnclamped(start.Rotation, target.Rotation, eased);
            bones[i].localScale = Vector3.LerpUnclamped(start.Scale, target.Scale, eased);
        }
        if (fraction >= 1f) Cut();
    }

    private static Pose Read(Transform bone)
    {
        return new Pose
        {
            Position = bone.localPosition,
            Rotation = bone.localRotation,
            Scale = bone.localScale
        };
    }

    private static void Write(Transform bone, Pose pose)
    {
        bone.localPosition = pose.Position;
        bone.localRotation = pose.Rotation;
        bone.localScale = pose.Scale;
    }
}
