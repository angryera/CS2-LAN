using UnityEngine;

/// <summary>
/// Advances a multiplayer avatar's visible body toward its world-space aim.
/// The remaining yaw is presented by the upper body animation.
/// </summary>
public static class Cs2WorldFacing
{
    private const float IdleTorsoAllowance = 18f;
    private const float MovingTorsoAllowance = 8f;
    private const float FullMovementSpeed = 2f;
    private const float SoftTurnRange = 8f;
    private const float TurnResponsiveness = 16f;
    private const float MinimumTurnSpeed = 420f;
    private const float MaximumTurnSpeed = 1080f;

    public static float Step(float bodyYawDegrees, float aimYawDegrees,
        float horizontalSpeedMetersPerSecond, float deltaTime)
    {
        if (deltaTime <= 0f || float.IsNaN(deltaTime) ||
            float.IsInfinity(deltaTime)) return bodyYawDegrees;

        float yawError = Mathf.DeltaAngle(bodyYawDegrees, aimYawDegrees);
        float absoluteError = Mathf.Abs(yawError);
        float movement = Mathf.Clamp01(
            Mathf.Max(0f, horizontalSpeedMetersPerSecond) / FullMovementSpeed);
        float torsoAllowance = Mathf.Lerp(IdleTorsoAllowance,
            MovingTorsoAllowance, movement);

        // The body gradually joins a turn outside the comfortable torso range.
        // A soft onset prevents a visible start/stop at the allowance edge.
        float excess = Mathf.Max(0f, absoluteError - torsoAllowance);
        float onset = Mathf.Clamp01(excess / SoftTurnRange);
        onset = onset * onset * (3f - 2f * onset);
        float desiredStep = excess * onset *
            (1f - Mathf.Exp(-TurnResponsiveness * deltaTime));

        float largeTurn = Mathf.Clamp01(
            (absoluteError - torsoAllowance) / 120f);
        largeTurn = largeTurn * largeTurn * (3f - 2f * largeTurn);
        float maximumStep = Mathf.Lerp(MinimumTurnSpeed,
            MaximumTurnSpeed, largeTurn) * deltaTime;
        float step = Mathf.Min(desiredStep, maximumStep);
        return Mathf.Repeat(bodyYawDegrees + Mathf.Sign(yawError) * step, 360f);
    }
}
