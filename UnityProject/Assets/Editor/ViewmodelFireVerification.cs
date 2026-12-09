using System;
using UnityEditor;
using UnityEngine;

/// <summary>Checks the imported scope and revolver poses used during firing.</summary>
public static class ViewmodelFireVerification
{
    [MenuItem("Tools/CS2 Viewer/Verify Scoped Fire and Revolver")]
    public static void Verify()
    {
        CheckScopedRifle("aug");
        CheckScopedRifle("ct/aug");
        CheckScopedRifle("sg556");
        CheckScopedRifle("ct/sg556");
        CheckRevolver("revolver");
        CheckRevolver("ct/revolver");
        Debug.Log("CS2 Viewer: scoped fire and revolver animation assets verified for both teams.");
    }

    private static void CheckScopedRifle(string key)
    {
        string path = "Viewmodels/" + key + "/animated/animated";
        GameObject prefab = Resources.Load<GameObject>(path);
        AnimationClip[] clips = Resources.LoadAll<AnimationClip>(path);
        AnimationClip idle = Clip(clips, "idle", path);
        AnimationClip scoped = Clip(clips, "ironsight_fidget", path);
        AnimationClip fire = Clip(clips, "fire_ironsight", path);
        if (prefab == null || scoped.empty || fire.empty || fire.length < 0.1f)
            throw new Exception(path + " is missing a playable scoped pose or shot.");

        GameObject model = UnityEngine.Object.Instantiate(prefab);
        try
        {
            Transform weapon = Find(model.transform, "wpn");
            if (weapon == null) throw new Exception(path + " is missing the weapon bone.");
            idle.SampleAnimation(model, 0f);
            Vector3 hip = weapon.localPosition;
            scoped.SampleAnimation(model, 0f);
            if (Vector3.Distance(hip, weapon.localPosition) < 0.05f)
                throw new Exception(path + " scoped idle did not move the optic into aim.");
        }
        finally { UnityEngine.Object.DestroyImmediate(model); }
    }

    private static void CheckRevolver(string key)
    {
        string path = "Viewmodels/" + key + "/animated/animated";
        GameObject prefab = Resources.Load<GameObject>(path);
        AnimationClip[] clips = Resources.LoadAll<AnimationClip>(path);
        AnimationClip idle = Clip(clips, "idle", path);
        AnimationClip prepare = Clip(clips, "prepare_shoot_revolver_non_additive", path);
        Clip(clips, "fire", path);
        Clip(clips, "fire_alt1", path);
        Clip(clips, "dryfire", path);
        if (prefab == null || prepare.empty || prepare.length < 0.3f)
            throw new Exception(path + " is missing the full-body cocking clip.");

        GameObject model = UnityEngine.Object.Instantiate(prefab);
        try
        {
            Transform hammer = Find(model.transform, "hammer");
            Transform cylinder = Find(model.transform, "cylinder");
            if (hammer == null || cylinder == null)
                throw new Exception(path + " is missing revolver mechanism bones.");
            idle.SampleAnimation(model, 0f);
            Quaternion restingHammer = hammer.localRotation;
            Quaternion restingCylinder = cylinder.localRotation;
            prepare.SampleAnimation(model, 0.3f);
            if (Quaternion.Angle(restingHammer, hammer.localRotation) < 40f ||
                Quaternion.Angle(restingCylinder, cylinder.localRotation) < 40f)
                throw new Exception(path + " cocking clip did not move the hammer and cylinder.");
        }
        finally { UnityEngine.Object.DestroyImmediate(model); }
    }

    private static AnimationClip Clip(AnimationClip[] clips, string name, string path)
    {
        AnimationClip clip = Array.Find(clips, candidate => candidate.name == name);
        if (clip == null) throw new Exception(path + " missing " + name + ".");
        return clip;
    }

    private static Transform Find(Transform root, string name)
    {
        if (root.name == name) return root;
        foreach (Transform child in root)
        {
            Transform found = Find(child, name);
            if (found != null) return found;
        }
        return null;
    }
}
