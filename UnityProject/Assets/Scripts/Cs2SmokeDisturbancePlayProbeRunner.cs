#if UNITY_EDITOR
using System;
using System.Collections;
using System.Reflection;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Creates a real smoke visual, then checks overlapping shot masks and refill.
/// The smoke's clock is advanced directly so the probe does not wait in real time.
/// </summary>
public sealed class Cs2SmokeDisturbancePlayProbeRunner : MonoBehaviour
{
    private const string ArmKey = "Cs2.SmokeDisturbanceProbe.Armed";
    private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Install()
    {
        if (!SessionState.GetBool(ArmKey, false)) return;
        if (FindObjectOfType<Cs2SmokeDisturbancePlayProbeRunner>() != null) return;
        new GameObject("Smoke disturbance play probe")
            .AddComponent<Cs2SmokeDisturbancePlayProbeRunner>();
    }

    private void Start()
    {
        string detail;
        if (!Validate(out detail))
        {
            Debug.LogError("CS2 Viewer: smoke disturbance probe failed: " + detail);
            Finish(1);
            return;
        }
        Debug.Log("CS2 Viewer: smoke disturbance probe passed. Two overlapping " +
            "shot masks appeared, weakened midway, and fully recovered.");
        Finish(0);
    }

    private static bool Validate(out string detail)
    {
        GameObject smokeRoot = null;
        float previousRadius = Cs2GrenadeProjectile.SmokeDisturbanceRadiusMeters;
        float previousRecovery = Cs2GrenadeProjectile.SmokeDisturbanceRecoverySeconds;
        try
        {
            Cs2GrenadeProjectile.SmokeDisturbanceRadiusMeters = 0.34f;
            Cs2GrenadeProjectile.SmokeDisturbanceRecoverySeconds = 0.8f;
            Vector3 centre = new Vector3(1000f, 1000f, 1000f);
            Cs2GrenadeProjectile.Spawn("weapon_smokegrenade", centre,
                Vector3.zero, null);
            Cs2GrenadeProjectile smoke = null;
            foreach (Cs2GrenadeProjectile candidate in
                UnityEngine.Object.FindObjectsOfType<Cs2GrenadeProjectile>())
            {
                if ((candidate.transform.position - centre).sqrMagnitude > 0.0001f)
                    continue;
                smoke = candidate;
                smokeRoot = candidate.gameObject;
                break;
            }
            if (smoke == null)
            {
                detail = "smoke projectile was not spawned";
                return false;
            }

            Type type = typeof(Cs2GrenadeProjectile);
            MethodInfo detonate = type.GetMethod("Detonate", PrivateInstance);
            MethodInfo update = type.GetMethod("UpdateEffect", PrivateInstance);
            FieldInfo age = type.GetField("effectSeconds", PrivateInstance);
            FieldInfo disturbances = type.GetField("smokeDisturbances", PrivateInstance);
            FieldInfo renderersField = type.GetField("effectRenderers", PrivateInstance);
            FieldInfo startsField = type.GetField("smokeShotStarts", PrivateInstance);
            if (detonate == null || update == null || age == null ||
                disturbances == null || renderersField == null || startsField == null)
            {
                detail = "smoke effect state could not be inspected";
                return false;
            }

            detonate.Invoke(smoke, null);
            Renderer[] renderers = renderersField.GetValue(smoke) as Renderer[];
            IList shots = disturbances.GetValue(smoke) as IList;
            if (renderers == null || renderers.Length == 0 || shots == null)
            {
                detail = "smoke visual or disturbance list was not created";
                return false;
            }
            foreach (Collider collider in smokeRoot.GetComponentsInChildren<Collider>())
            {
                if (!collider.enabled) continue;
                detail = "smoke visual unexpectedly has an active collider";
                return false;
            }

            Vector3 start = centre + new Vector3(-4f, 1f, 0f);
            Vector3 end = centre + new Vector3(4f, 1f, 0f);
            Cs2GrenadeProjectile.DisturbSmoke(start, end);
            Cs2GrenadeProjectile.DisturbSmoke(start + Vector3.forward * 0.1f,
                end + Vector3.forward * 0.1f);
            update.Invoke(smoke, null);
            if (shots.Count != 2 || !MaskCountIs(renderers, 2f))
            {
                detail = "overlapping shots did not create two renderer masks";
                return false;
            }

            age.SetValue(smoke, 0.4f);
            update.Invoke(smoke, null);
            if (!Cs2GrenadeProjectile.CrossesActiveSmoke(start, end) ||
                Cs2GrenadeProjectile.CrossesActiveSmoke(
                    start + Vector3.forward * 10f,
                    end + Vector3.forward * 10f))
            {
                detail = "active smoke crossing misclassified a hit segment";
                return false;
            }
            Vector4[] starts = startsField.GetValue(smoke) as Vector4[];
            if (shots.Count != 2 || starts == null ||
                starts[0].w < 0.45f || starts[0].w > 0.55f ||
                !MaskCountIs(renderers, 2f))
            {
                detail = "smoke masks did not weaken halfway through recovery";
                return false;
            }

            age.SetValue(smoke, 0.81f);
            update.Invoke(smoke, null);
            if (shots.Count != 0 || !MaskCountIs(renderers, 0f))
            {
                detail = "smoke masks did not expire after recovery";
                return false;
            }

            detail = null;
            return true;
        }
        catch (Exception error)
        {
            detail = error.GetBaseException().Message;
            return false;
        }
        finally
        {
            Cs2GrenadeProjectile.SmokeDisturbanceRadiusMeters = previousRadius;
            Cs2GrenadeProjectile.SmokeDisturbanceRecoverySeconds = previousRecovery;
            if (smokeRoot != null) UnityEngine.Object.Destroy(smokeRoot);
        }
    }

    private static bool MaskCountIs(Renderer[] renderers, float expected)
    {
        MaterialPropertyBlock block = new MaterialPropertyBlock();
        for (int i = 0; i < renderers.Length; i++)
        {
            if (renderers[i] == null) return false;
            renderers[i].GetPropertyBlock(block);
            if (Mathf.Abs(block.GetFloat("_SmokeShotCount") - expected) > 0.01f)
                return false;
        }
        return true;
    }

    private static void Finish(int exitCode)
    {
        SessionState.SetBool(ArmKey, false);
        if (Application.isBatchMode) EditorApplication.Exit(exitCode);
        else EditorApplication.ExitPlaymode();
    }
}
#endif
