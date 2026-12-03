using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

public static class ViewmodelAnimationAudit
{
    public static void AuditBindings()
    {
        int reloadingWeapons = 0;
        int checkedClips = 0;
        int emptyReloads = 0;
        int reloadVariants = 0;
        foreach (Cs2WeaponCatalog.WeaponInfo weapon in Cs2WeaponCatalog.AllWeapons)
        {
            string key = weapon.ResourceKey;
            AuditModel("Viewmodels/" + key + "/animated/animated", weapon,
                ref reloadingWeapons, ref emptyReloads, ref reloadVariants,
                ref checkedClips);
            AuditModel("Viewmodels/ct/" + key + "/animated/animated", weapon,
                ref reloadingWeapons, ref emptyReloads, ref reloadVariants,
                ref checkedClips);
        }
        Debug.Log("CS2 Viewer: Verified bindings for " + checkedClips +
            " first-person clips across both teams, including moving reloads on " +
            reloadingWeapons + " guns, " + emptyReloads + " empty-magazine variants, and " +
            reloadVariants + " other reload variants.");
    }

    private static void AuditModel(string path, Cs2WeaponCatalog.WeaponInfo weapon,
        ref int reloadingWeapons, ref int emptyReloads, ref int reloadVariants,
        ref int checkedClips)
    {
        GameObject prefab = Resources.Load<GameObject>(path);
        if (prefab == null) throw new Exception("Missing " + path);
        AnimationClip[] clips = Resources.LoadAll<AnimationClip>(path);
        if (weapon.MagazineSize > 1 && Array.Find(clips, clip => clip.name == "reload") == null)
            throw new Exception("Missing reload animation for " + path);
        GameObject instance = UnityEngine.Object.Instantiate(prefab);
        try
        {
            var paths = new HashSet<string>(StringComparer.Ordinal) { string.Empty };
            CollectPaths(instance.transform, string.Empty, paths);
            foreach (AnimationClip clip in clips)
            {
                EditorCurveBinding[] bindings = AnimationUtility.GetCurveBindings(clip);
                int found = 0;
                var misses = new HashSet<string>();
                foreach (EditorCurveBinding binding in bindings)
                {
                    if (paths.Contains(binding.path)) found++;
                    else misses.Add(binding.path);
                }
                if (bindings.Length == 0 || found != bindings.Length)
                    throw new Exception("Animation bindings do not resolve: " + path + " " +
                        clip.name + " (" + found + "/" + bindings.Length + ") " +
                        string.Join(", ", new List<string>(misses).GetRange(0,
                            Mathf.Min(3, misses.Count))));
                checkedClips++;
                if (clip.name.IndexOf("reload", StringComparison.Ordinal) >= 0)
                {
                    Transform hand = Find(instance.transform, "hand_L");
                    if (hand == null) throw new Exception("Missing left hand: " + path);
                    clip.SampleAnimation(instance, 0f);
                    Vector3 start = hand.position;
                    float motion = 0f;
                    for (int frame = 1; frame < 4; frame++)
                    {
                        clip.SampleAnimation(instance, clip.length * frame / 4f);
                        motion = Mathf.Max(motion, Vector3.Distance(start, hand.position));
                    }
                    if (motion < 0.005f)
                        throw new Exception("Reload has no visible hand motion: " + path +
                            " (" + motion + "m)");
                    Debug.Log("CS2 Viewer: " + path + " " + clip.name + " has " + bindings.Length +
                        " resolved curves and " + motion + "m of left hand motion.");
                    if (clip.name == "reload") reloadingWeapons++;
                    else if (clip.name == "reload_empty" || clip.name == "empty_reload")
                        emptyReloads++;
                    else reloadVariants++;
                }
            }
        }
        finally { UnityEngine.Object.DestroyImmediate(instance); }
    }

    private static void CollectPaths(Transform parent, string path,
                                     HashSet<string> paths)
    {
        foreach (Transform child in parent)
        {
            string childPath = path.Length == 0 ? child.name : path + "/" + child.name;
            paths.Add(childPath);
            CollectPaths(child, childPath, paths);
        }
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

