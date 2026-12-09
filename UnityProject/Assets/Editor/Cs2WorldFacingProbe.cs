using System;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Verifies multiplayer body facing at several update rates and across yaw wrap.
/// Run with -executeMethod Cs2WorldFacingProbe.Verify in batch mode.
/// </summary>
public static class Cs2WorldFacingProbe
{
    private static readonly int[] FrameRates = { 30, 60, 120 };
    private static readonly float[] Targets =
        { 10f, -10f, 30f, -30f, 90f, -90f, 170f, -170f };
    private static readonly float[] StartingYaws =
        { 350f, 10f, 179f, -179f };
    private static readonly float[] WrapTargets =
        { 30f, 350f, -170f, 170f };
    private static int assertions;

    [MenuItem("Tools/CS2 Viewer/Verify World Facing")]
    public static void Verify()
    {
        try
        {
            assertions = 0;
            foreach (float speed in new[] { 0f, 2.4f })
            {
                foreach (float target in Targets)
                    VerifyAtAllFrameRates(0f, target, speed);
                for (int i = 0; i < StartingYaws.Length; i++)
                    VerifyAtAllFrameRates(StartingYaws[i], WrapTargets[i], speed);
            }

            float smallTurn = Mathf.Abs(Mathf.DeltaAngle(0f,
                Cs2WorldFacing.Step(0f, 30f, 2.4f, 1f / 60f)));
            float largeTurn = Mathf.Abs(Mathf.DeltaAngle(0f,
                Cs2WorldFacing.Step(0f, 170f, 2.4f, 1f / 60f)));
            Require(largeTurn > smallTurn * 2f,
                "large angle errors did not receive a faster body turn");
            Require(Cs2WorldFacing.Step(32f, 90f, 2.4f, 0f) == 32f,
                "zero delta time changed body yaw");
            Debug.Log("CS2 Viewer: world facing passed " + assertions +
                " assertions at 30/60/120 Hz for idle, movement, signed turns, " +
                "and yaw wraparound.");
            if (Application.isBatchMode) EditorApplication.Exit(0);
        }
        catch (Exception error)
        {
            Debug.LogException(error);
            if (Application.isBatchMode) EditorApplication.Exit(1);
            else throw;
        }
    }

    private static void VerifyAtAllFrameRates(float start, float target,
        float speed)
    {
        float[,] checkpoints = new float[FrameRates.Length, 3];
        for (int rateIndex = 0; rateIndex < FrameRates.Length; rateIndex++)
        {
            int framesPerSecond = FrameRates[rateIndex];
            float deltaTime = 1f / framesPerSecond;
            float yaw = start;
            float initialError = Mathf.DeltaAngle(start, target);
            for (int frame = 1; frame <= framesPerSecond * 2; frame++)
            {
                float beforeError = Mathf.Abs(Mathf.DeltaAngle(yaw, target));
                float next = Cs2WorldFacing.Step(yaw, target, speed, deltaTime);
                float step = Mathf.DeltaAngle(yaw, next);
                float afterError = Mathf.Abs(Mathf.DeltaAngle(next, target));
                string scenario = "start=" + start + " target=" + target +
                    " speed=" + speed + " fps=" + framesPerSecond +
                    " frame=" + frame;
                Require(!float.IsNaN(next) && !float.IsInfinity(next),
                    scenario + " produced a nonfinite yaw");
                Require(Mathf.Abs(step) <= 1080f * deltaTime + 0.001f,
                    scenario + " exceeded the per-frame turn cap");
                Require(afterError <= beforeError + 0.001f,
                    scenario + " turned away from the target");
                Require(step * Mathf.Sign(initialError) >= -0.001f,
                    scenario + " turned in the wrong direction");
                yaw = next;
                if (frame == framesPerSecond / 2)
                    checkpoints[rateIndex, 0] = yaw;
                if (frame == framesPerSecond)
                    checkpoints[rateIndex, 1] = yaw;
                if (frame == framesPerSecond * 2)
                    checkpoints[rateIndex, 2] = yaw;
            }

            float torsoAllowance = speed > 0f ? 8f : 18f;
            float finalError = Mathf.Abs(Mathf.DeltaAngle(yaw, target));
            Require(finalError <= torsoAllowance + 1.5f,
                "body did not converge within its torso allowance: start=" +
                start + " target=" + target + " speed=" + speed +
                " fps=" + framesPerSecond + " error=" + finalError);
        }

        for (int checkpoint = 0; checkpoint < 3; checkpoint++)
            for (int rateIndex = 1; rateIndex < FrameRates.Length; rateIndex++)
                Require(Mathf.Abs(Mathf.DeltaAngle(checkpoints[0, checkpoint],
                    checkpoints[rateIndex, checkpoint])) < 0.75f,
                    "frame-rate dependent facing: start=" + start +
                    " target=" + target + " speed=" + speed +
                    " checkpoint=" + checkpoint + " fps=" +
                    FrameRates[rateIndex]);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
        assertions++;
    }
}
