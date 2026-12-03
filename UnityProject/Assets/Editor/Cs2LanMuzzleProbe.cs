using System;
using System.Reflection;
using UnityEditor;
using UnityEngine;

/// <summary>Checks that host visual blending cannot move the gameplay muzzle.</summary>
public static class Cs2LanMuzzleProbe
{
    private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;

    [MenuItem("Tools/CS2 Viewer/Verify LAN Physical Muzzle")]
    public static void Verify()
    {
        GameObject fixture = new GameObject("LAN muzzle probe");
        fixture.SetActive(false);
        try
        {
            Cs2LocalMatch match = fixture.AddComponent<Cs2LocalMatch>();
            GameObject actor = new GameObject("approved avatar");
            actor.transform.SetParent(fixture.transform, false);
            actor.transform.SetPositionAndRotation(new Vector3(3f, 0.4f, -7f),
                Quaternion.Euler(0f, 37f, 0f));
            Cs2Bot bot = actor.AddComponent<Cs2Bot>();
            Cs2Damageable body = actor.AddComponent<Cs2Damageable>();
            Transform model = new GameObject("animated model").transform;
            model.SetParent(actor.transform, false);
            model.localScale = Vector3.one * 0.92f;
            Transform muzzle = new GameObject("animated muzzle").transform;
            muzzle.SetParent(model, false);
            muzzle.localPosition = new Vector3(0.22f, 1.3f, 0.61f);
            Set(bot, "model", model);
            Set(bot, "muzzle", muzzle);

            Vector3 approved = muzzle.position;
            CheckShotMuzzles(match, body, bot, approved, approved);

            Vector3 firstVisualRoot = actor.transform.position - actor.transform.right * 0.45f;
            bot.SetLanHostVisualPosition(firstVisualRoot);
            CheckShotMuzzles(match, body, bot,
                approved - actor.transform.right * 0.45f, approved);

            Vector3 nextVisualRoot = actor.transform.position + actor.transform.forward * 0.31f;
            bot.SetLanHostVisualPosition(nextVisualRoot);
            CheckShotMuzzles(match, body, bot,
                approved + actor.transform.forward * 0.31f, approved);

            Debug.Log("CS2 LAN muzzle probe PASS: visible effects follow the blended " +
                "weapon; cover traces stay on the approved avatar pose across visual updates.");
            if (Application.isBatchMode) EditorApplication.Exit(0);
        }
        catch (Exception error)
        {
            Debug.LogException(error);
            if (Application.isBatchMode) EditorApplication.Exit(1);
            else throw;
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(fixture);
        }
    }

    private static void CheckShotMuzzles(Cs2LocalMatch match,
        Cs2Damageable body, Cs2Bot bot, Vector3 visualExpected,
        Vector3 physicalExpected)
    {
        MethodInfo method = typeof(Cs2LocalMatch).GetMethod("GetShotMuzzles",
            PrivateInstance);
        if (method == null) throw new InvalidOperationException("GetShotMuzzles is missing.");
        object[] arguments = { body.transform.position + Vector3.up * 1.58f,
            Vector3.forward, Vector3.up, body, null, Vector3.zero, Vector3.zero };
        method.Invoke(match, arguments);
        Transform effectMuzzle = arguments[4] as Transform;
        Vector3 visual = (Vector3)arguments[5];
        Vector3 physical = (Vector3)arguments[6];
        if (effectMuzzle != bot.MuzzleTransform ||
            Vector3.Distance(visual, visualExpected) > 0.0001f ||
            Vector3.Distance(physical, physicalExpected) > 0.0001f)
            throw new InvalidOperationException("LAN muzzle separation failed: visual=" +
                visual + " physical=" + physical + " expected visual=" +
                visualExpected + " physical=" + physicalExpected);
    }

    private static void Set(object target, string field, object value)
    {
        FieldInfo info = target.GetType().GetField(field, PrivateInstance);
        if (info == null) throw new InvalidOperationException("Missing field " + field);
        info.SetValue(target, value);
    }
}
