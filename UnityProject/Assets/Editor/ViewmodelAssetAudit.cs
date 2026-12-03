using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

public static class ViewmodelAssetAudit
{
    [Serializable]
    private sealed class AnimatedClipManifest
    {
        public int actionCount;
        public string[] actionNames;
    }

    [MenuItem("Tools/CS2 Viewer/Audit Animated Prototypes")]
    public static void AuditAnimatedPrototypes()
    {
        foreach (string key in new[] { "knife", "awp" })
        {
            string path = "Viewmodels/" + key + "/animated/animated";
            GameObject prefab = Resources.Load<GameObject>(path);
            if (prefab == null)
                throw new InvalidOperationException("Missing animated viewmodel prefab: " + path);
            SkinnedMeshRenderer[] skins = prefab.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            if (skins.Length < 2)
                throw new InvalidOperationException("Animated viewmodel has fewer than two skins: " + path);
            AnimationClip[] clips = Resources.LoadAll<AnimationClip>(path);
            if (clips.Length < 5)
                throw new InvalidOperationException("Animated viewmodel has fewer than five clips: " +
                    path + " (found " + clips.Length + ")");
            foreach (AnimationClip clip in clips)
                Debug.Log("CS2 Viewer: " + path + " clip '" + clip.name +
                    "', length=" + clip.length + ", empty=" + clip.empty +
                    ", legacy=" + clip.legacy);
            Debug.Log("CS2 Viewer: " + path + " imported with " + skins.Length +
                " skinned renderers and " + clips.Length + " action clips.");
        }
    }

    [MenuItem("Tools/CS2 Viewer/Audit CT AK Viewmodel")]
    public static void AuditCtAk()
    {
        const string path = "Viewmodels/ct/ak47/animated/animated";
        GameObject prefab = Resources.Load<GameObject>(path);
        if (prefab == null)
            throw new InvalidOperationException("Missing CT animated viewmodel: " + path);
        SkinnedMeshRenderer[] skins = prefab.GetComponentsInChildren<SkinnedMeshRenderer>(true);
        if (skins.Length < 3)
            throw new InvalidOperationException("CT viewmodel lacks skinned gloves, sleeves, or weapon");
        bool hardknuckle = false;
        bool sleeve = false;
        foreach (SkinnedMeshRenderer skin in skins)
        foreach (Material material in skin.sharedMaterials)
        {
            if (material == null) continue;
            hardknuckle |= material.name.Contains("glove_hardknuckle_black");
            sleeve |= material.name.Contains("sleeve_ctm_sas");
        }
        if (!hardknuckle || !sleeve)
            throw new InvalidOperationException("CT hardknuckle gloves or SAS sleeves are missing");
        AnimationClip[] clips = Resources.LoadAll<AnimationClip>(path);
        if (clips.Length != 12)
            throw new InvalidOperationException("Expected 12 CT AK action clips, found " + clips.Length);
        const string shared = "Assets/Resources/Viewmodels/ct/shared/arms/";
        TextureImporter color = AssetImporter.GetAtPath(shared + "arms_image_3.png") as TextureImporter;
        TextureImporter normal = AssetImporter.GetAtPath(shared + "arms_image_4.png") as TextureImporter;
        TextureImporter orm = AssetImporter.GetAtPath(shared + "arms_image_5.png") as TextureImporter;
        if (color == null || !color.sRGBTexture ||
            normal == null || normal.textureType != TextureImporterType.NormalMap ||
            orm == null || orm.sRGBTexture)
            throw new InvalidOperationException("CT glove texture color-space roles are incorrect");
        Debug.Log("CS2 Viewer: CT AK imported with " + skins.Length +
            " skinned renderers, " + clips.Length + " clips, SAS sleeves, hardknuckle gloves, and correct texture roles.");
    }

    [MenuItem("Tools/CS2 Viewer/Audit CT Viewmodels")]
    public static void AuditCtViewmodels()
    {
        TextAsset availability = Resources.Load<TextAsset>("Viewmodels/ct/available");
        if (availability == null)
            throw new InvalidOperationException("Missing CT viewmodel availability manifest");
        int models = 0;
        int actionClips = 0;
        foreach (string line in availability.text.Split(new[] { '\r', '\n' },
            StringSplitOptions.RemoveEmptyEntries))
        {
            string key = line.Trim();
            if (key.Length == 0) continue;
            string path = "Viewmodels/ct/" + key + "/animated/animated";
            GameObject prefab = Resources.Load<GameObject>(path);
            if (prefab == null)
                throw new InvalidOperationException("Missing CT animated viewmodel: " + path);
            SkinnedMeshRenderer[] skins = prefab.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            if (skins.Length < 3 || !HasBone(prefab.transform, "wpn"))
                throw new InvalidOperationException("CT viewmodel lacks skins or wpn socket: " + path);
            bool hardknuckle = false;
            bool sleeve = false;
            foreach (SkinnedMeshRenderer skin in skins)
            foreach (Material material in skin.sharedMaterials)
            {
                if (material == null) continue;
                hardknuckle |= material.name.Contains("glove_hardknuckle_black");
                sleeve |= material.name.Contains("sleeve_ctm_sas");
            }
            if (!hardknuckle || !sleeve)
                throw new InvalidOperationException("CT glove or sleeve material is missing: " + path);
            AnimationClip[] clips = Resources.LoadAll<AnimationClip>(path);
            TextAsset manifest = Resources.Load<TextAsset>(
                "Viewmodels/ct/" + key + "/animated/manifest");
            AnimatedClipManifest expected = manifest == null ? null :
                JsonUtility.FromJson<AnimatedClipManifest>(manifest.text);
            if (expected == null || expected.actionNames == null ||
                expected.actionCount != expected.actionNames.Length ||
                clips.Length != expected.actionCount)
                throw new InvalidOperationException("CT action clip count differs from manifest: " + path);
            var names = new HashSet<string>(expected.actionNames, StringComparer.Ordinal);
            foreach (AnimationClip clip in clips)
                if (!names.Remove(clip.name))
                    throw new InvalidOperationException("Unexpected CT action clip: " + clip.name);
            if (names.Count != 0)
                throw new InvalidOperationException("CT action clips are missing: " + path);
            models++;
            actionClips += clips.Length;
        }
        if (models == 0)
            throw new InvalidOperationException("CT viewmodel availability manifest is empty");
        Debug.Log("CS2 Viewer: Audited " + models + " CT viewmodels with " +
            actionClips + " action clips, SAS sleeves, hardknuckle gloves, and wpn sockets.");
    }

    [MenuItem("Tools/CS2 Viewer/Audit First Person Assets")]
    public static void Audit()
    {
        var checkedPaths = new HashSet<string>();
        var checkedAnimated = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int importedClipCount = 0;
        TextAsset availability = Resources.Load<TextAsset>("Viewmodels/available");
        if (availability == null)
            throw new InvalidOperationException("Missing viewmodel availability manifest.");
        var availableKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string line in availability.text.Split(new[] { '\r', '\n' },
            StringSplitOptions.RemoveEmptyEntries))
        {
            string key = line.Trim();
            if (key.Length > 0 && !key.StartsWith("#", StringComparison.Ordinal))
                availableKeys.Add(key);
        }
        foreach (Cs2WeaponCatalog.WeaponInfo weapon in Cs2WeaponCatalog.AllWeapons)
        {
            if (!availableKeys.Contains(weapon.ResourceKey))
                throw new InvalidOperationException("Viewmodel is absent from availability manifest: " +
                    weapon.ResourceKey);
            TextAsset clipManifest = Resources.Load<TextAsset>(
                "Viewmodels/" + weapon.ResourceKey + "/clips/manifest");
            if (clipManifest == null || !clipManifest.text.Contains("\"actions\""))
                throw new InvalidOperationException("Missing source action manifest: " +
                    weapon.ResourceKey);
            if (checkedAnimated.Add(weapon.ResourceKey))
            {
                string animatedPath = "Viewmodels/" + weapon.ResourceKey +
                    "/animated/animated";
                GameObject animated = Resources.Load<GameObject>(animatedPath);
                if (animated == null ||
                    animated.GetComponentsInChildren<SkinnedMeshRenderer>(true).Length < 2)
                    throw new InvalidOperationException("Missing skinned hands and weapon: " +
                        animatedPath);
                AnimationClip[] clips = Resources.LoadAll<AnimationClip>(animatedPath);
                TextAsset animatedManifest = Resources.Load<TextAsset>(
                    "Viewmodels/" + weapon.ResourceKey + "/animated/manifest");
                if (animatedManifest == null)
                    throw new InvalidOperationException("Missing animated clip manifest: " + animatedPath);
                AnimatedClipManifest expected = JsonUtility.FromJson<AnimatedClipManifest>(
                    animatedManifest.text);
                if (expected == null || expected.actionNames == null ||
                    expected.actionCount != expected.actionNames.Length ||
                    expected.actionCount != clips.Length)
                    throw new InvalidOperationException("Animated clip count differs from manifest: " +
                        animatedPath + " (found " + clips.Length + ")");
                var missingActions = new HashSet<string>(expected.actionNames,
                    StringComparer.Ordinal);
                bool hasIdle = false;
                foreach (AnimationClip clip in clips)
                {
                    if (!missingActions.Remove(clip.name))
                        throw new InvalidOperationException("Unexpected or duplicate animated clip '" +
                            clip.name + "' in " + animatedPath);
                    if (clip.name == "idle" && !clip.empty) hasIdle = true;
                }
                if (missingActions.Count != 0)
                    throw new InvalidOperationException("Animated viewmodel is missing " +
                        missingActions.Count + " manifest action(s): " + animatedPath);
                if (!hasIdle)
                    throw new InvalidOperationException("Animated viewmodel lacks an idle clip: " +
                        animatedPath);
                Debug.Log("CS2 Viewer: " + animatedPath + " imported with " +
                    clips.Length + " official action clips.");
                importedClipCount += clips.Length;
            }
            foreach (string part in new[] { "arms/arms", "weapon/weapon" })
            {
                string path = "Viewmodels/" + weapon.ResourceKey + "/" + part;
                if (!checkedPaths.Add(path)) continue;
                string assetPath = "Assets/Resources/" + path + ".gltf";
                GameObject prefab = Resources.Load<GameObject>(path);
                if (prefab == null)
                {
                    foreach (UnityEngine.Object asset in AssetDatabase.LoadAllAssetsAtPath(assetPath))
                        Debug.Log("CS2 Viewer: " + assetPath + " contains " + asset.name + " (" + asset.GetType().Name + ")");
                    throw new InvalidOperationException("Missing imported viewmodel prefab: " + path);
                }

                Renderer[] renderers = prefab.GetComponentsInChildren<Renderer>(true);
                if (renderers.Length == 0)
                    throw new InvalidOperationException("Viewmodel has no renderers: " + path);
                int meshCount = 0;
                foreach (Renderer renderer in renderers)
                {
                    if (renderer is MeshRenderer || renderer is SkinnedMeshRenderer)
                        meshCount++;
                }
                if (meshCount == 0)
                    throw new InvalidOperationException("Viewmodel has no mesh renderer: " + path);
                string attachment = part == "arms/arms" ? "wpn" : "weapon";
                if (!HasBone(prefab.transform, attachment))
                    throw new InvalidOperationException("Viewmodel lacks " + attachment +
                        " attachment bone: " + path);
                Debug.Log("CS2 Viewer: " + path + " imported with " + meshCount + " mesh renderer(s).");
            }
        }
        Debug.Log("CS2 Viewer: Audited " + checkedPaths.Count +
            " posed arm and weapon prefabs and " + checkedAnimated.Count +
            " animated first-person models with " + importedClipCount +
            " imported action clips.");
        ViewmodelAnimationAudit.AuditBindings();
    }

    private static bool HasBone(Transform root, string name)
    {
        if (root.name == name) return true;
        for (int i = 0; i < root.childCount; i++)
            if (HasBone(root.GetChild(i), name)) return true;
        return false;
    }
}

