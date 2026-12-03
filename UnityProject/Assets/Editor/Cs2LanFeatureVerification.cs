using System;
using UnityEditor;
using UnityEngine;

/// <summary>Run socket/rule checks followed by the rendered menu integration probe.</summary>
public static class Cs2LanFeatureVerification
{
    public static void Run()
    {
        try
        {
            Cs2LanDiscoveryVerification.Verify();
            Cs2LanHostRulesProbe.RunBatch();
            Cs2MainMenuPlayProbe.RebuildAndRun();
        }
        catch (Exception exception)
        {
            Debug.LogError("CS2 LAN feature verification FAIL: " + exception);
            if (Application.isBatchMode) EditorApplication.Exit(1);
            else throw;
        }
    }
}
