using UnityEditor;
using UnityEngine;

/// <summary>Checks flash distance, facing and solid-cover exposure rules.</summary>
public static class Cs2GrenadeUtilityProbe
{
    [MenuItem("Tools/CS2 Viewer/Probe Grenade Utility Exposure")]
    public static void Run()
    {
        // Probe away from the map so the menu action leaves the user's scene
        // and any unsaved edits intact.
        Vector3 eye = new Vector3(3150f, 7312f, 9253f);
        Vector3 front = eye + Vector3.forward * 4f;
        float frontExposure = Cs2GrenadeUtilityEffects.FlashExposure(
            front, eye, Vector3.forward, null);
        float backExposure = Cs2GrenadeUtilityEffects.FlashExposure(
            eye - Vector3.forward * 4f, eye, Vector3.forward, null);
        float closeBackExposure = Cs2GrenadeUtilityEffects.FlashExposure(
            eye - Vector3.forward, eye, Vector3.forward, null);
        float farExposure = Cs2GrenadeUtilityEffects.FlashExposure(
            eye + Vector3.forward * 24f, eye, Vector3.forward, null);

        GameObject wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
        wall.transform.position = eye + Vector3.forward * 2f;
        wall.transform.localScale = new Vector3(2f, 2f, 0.2f);
        Physics.SyncTransforms();
        float blockedExposure = Cs2GrenadeUtilityEffects.FlashExposure(
            front, eye, Vector3.forward, null);
        Object.DestroyImmediate(wall);

        bool passed = frontExposure > 0.5f &&
            backExposure < frontExposure * 0.1f &&
            closeBackExposure > 0f && farExposure == 0f &&
            blockedExposure == 0f;
        if (passed)
            Debug.Log("CS2 Viewer: grenade flash exposure probe passed.");
        else
        {
            Debug.LogError("CS2 Viewer: grenade flash exposure probe failed. " +
                "front=" + frontExposure + " back=" + backExposure +
                " closeBack=" + closeBackExposure + " far=" + farExposure +
                " blocked=" + blockedExposure);
            if (Application.isBatchMode) EditorApplication.Exit(1);
        }
    }
}
