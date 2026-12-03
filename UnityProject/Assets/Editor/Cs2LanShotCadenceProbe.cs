using System;
using System.Reflection;
using UnityEditor;
using UnityEngine;

/// <summary>Checks that transport batching preserves legal LAN fire cadence.</summary>
public static class Cs2LanShotCadenceProbe
{
    private const BindingFlags PrivateStatic = BindingFlags.NonPublic |
        BindingFlags.Static;
    private const float AkLikeMinimumInterval = 0.085f;
    private static int assertions;

    [MenuItem("Tools/CS2/Validate LAN Shot Cadence")]
    public static void RunBatch()
    {
        assertions = 0;
        MethodInfo advance = typeof(Cs2LocalMatch).GetMethod(
            "TryAdvanceLanShotClock", PrivateStatic);
        Require(advance != null, "LAN shot clock helper is missing");

        const float hostTime = 10f;
        float first;
        Require(Advance(advance, hostTime, 4f,
            float.NegativeInfinity, float.NegativeInfinity,
            AkLikeMinimumInterval, out first),
            "first legal shot was rejected");
        Require(first >= hostTime - 0.2501f && first <= hostTime,
            "first accepted time exceeded the bounded queue window");

        float second;
        Require(Advance(advance, hostTime, 4.1f, first, 4f,
            AkLikeMinimumInterval, out second),
            "second legal shot delivered in the same host frame was rejected");
        Require(second - first >= AkLikeMinimumInterval - 0.0001f &&
            second <= hostTime, "batched shots did not preserve fire cadence");

        float ignored;
        Require(!Advance(advance, hostTime, 4.12f, second, 4.1f,
            AkLikeMinimumInterval, out ignored),
            "client timestamp faster than weapon cadence was accepted");
        Require(!Advance(advance, hostTime, 4.05f, second, 4.1f,
            AkLikeMinimumInterval, out ignored),
            "out-of-order client timestamp was accepted");

        float third;
        Require(Advance(advance, hostTime, 4.2f, second, 4.1f,
            AkLikeMinimumInterval, out third),
            "third legal shot within the queue window was rejected");
        Require(!Advance(advance, hostTime, 4.3f, third, 4.2f,
            AkLikeMinimumInterval, out ignored),
            "more than 250 ms of shot cadence debt was accepted in one frame");
        Require(Advance(advance, hostTime + 0.12f, 4.3f, third, 4.2f,
            AkLikeMinimumInterval, out ignored),
            "a delayed legal shot did not recover when host time advanced");

        float[] badHostTimes = { float.NaN, float.PositiveInfinity,
            float.NegativeInfinity };
        foreach (float bad in badHostTimes)
            Require(!Advance(advance, bad, 4.3f, third, 4.2f,
                AkLikeMinimumInterval, out ignored),
                "nonfinite host timestamp was accepted: " + bad);
        float[] badClientTimes = { float.NaN, float.PositiveInfinity,
            float.NegativeInfinity, -1f, 1000001f };
        foreach (float bad in badClientTimes)
            Require(!Advance(advance, hostTime, bad, third, 4.2f,
                AkLikeMinimumInterval, out ignored),
                "invalid client timestamp was accepted: " + bad);
        Require(!Advance(advance, hostTime, 4.3f, third, 4.2f,
            0f, out ignored), "zero minimum interval was accepted");

        Debug.Log("CS2 LAN shot cadence probe PASS: " + assertions +
            " assertions; batched legal shots, client pacing, bounded queue " +
            "debt, clock recovery, and timestamp validation.");
    }

    private static bool Advance(MethodInfo method, float hostTime,
        float clientTime, float lastHostShotTime, float lastClientShotTime,
        float minimumInterval, out float acceptedTime)
    {
        object[] args = { hostTime, clientTime, lastHostShotTime,
            lastClientShotTime, minimumInterval, 0f };
        bool accepted = (bool)method.Invoke(null, args);
        acceptedTime = (float)args[5];
        return accepted;
    }

    private static void Require(bool condition, string message)
    {
        assertions++;
        if (!condition) throw new Exception(message);
    }
}
