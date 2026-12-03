using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Presents a flying grenade using its bundled CS2 weapon model. The projectile
/// simulation owns the parent transform and collision; this is visual only.
/// </summary>
public sealed class Cs2GrenadeWorldModel : MonoBehaviour
{
    private static readonly HashSet<string> MissingModels = new HashSet<string>();
    private static readonly Dictionary<Mesh, Mesh> BottleOnlyMeshes =
        new Dictionary<Mesh, Mesh>();
    private static readonly Vector3 TumbleAxis = new Vector3(1f, 0.38f, 0.24f).normalized;

    private float tumbleDegreesPerSecond;

    /// <summary>
    /// Creates a centered, collider-free model below a projectile. Returns null
    /// if the official weapon prefab is unavailable, so the caller can fall back.
    /// </summary>
    public static GameObject Create(string weaponId, Transform projectileRoot)
    {
        if (projectileRoot == null) return null;

        Cs2WeaponCatalog.WeaponInfo weapon;
        if (!Cs2WeaponCatalog.TryGet(weaponId, out weapon) ||
            weapon.Slot != FirstPersonViewmodel.WeaponSlot.Grenade)
            return null;

        string path = "Viewmodels/" + weapon.ResourceKey + "/weapon/weapon";
        GameObject prefab = Resources.Load<GameObject>(path);
        if (prefab == null)
        {
            WarnOnce(weaponId, "Missing CS2 grenade model: " + path);
            return null;
        }

        GameObject body = new GameObject("Grenade body");
        body.transform.SetParent(projectileRoot, false);
        GameObject model = Instantiate(prefab, body.transform, false);
        model.name = weapon.DisplayName + " model";

        foreach (Collider collider in model.GetComponentsInChildren<Collider>(true))
            collider.enabled = false;
        foreach (Animator animator in model.GetComponentsInChildren<Animator>(true))
            animator.enabled = false;
        foreach (Animation animation in model.GetComponentsInChildren<Animation>(true))
            animation.enabled = false;

        if (weaponId == "weapon_molotov") RemoveMolotovLighter(model);

        Bounds bounds = new Bounds();
        bool foundRenderer = false;
        foreach (Renderer renderer in model.GetComponentsInChildren<Renderer>(true))
        {
            renderer.gameObject.layer = projectileRoot.gameObject.layer;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            renderer.receiveShadows = true;
            if (!renderer.enabled || !renderer.gameObject.activeInHierarchy) continue;
            if (!foundRenderer)
            {
                bounds = renderer.bounds;
                foundRenderer = true;
            }
            else bounds.Encapsulate(renderer.bounds);
        }
        if (!foundRenderer || bounds.size.sqrMagnitude < 0.000001f)
        {
            WarnOnce(weaponId, "CS2 grenade model has no visible geometry: " + path);
            body.SetActive(false);
            if (Application.isPlaying) Destroy(body);
            else DestroyImmediate(body);
            return null;
        }

        // The exported weapon origins are attachment points. Put the visible
        // mesh around the projectile's collision centre without rescaling it.
        model.transform.position += body.transform.position - bounds.center;
        Cs2GrenadeWorldModel tumble = body.AddComponent<Cs2GrenadeWorldModel>();
        tumble.tumbleDegreesPerSecond = weaponId == "weapon_molotov" ? 400f : 560f;
        body.transform.localRotation = Quaternion.Euler(18f, 28f, 12f);
        return body;
    }

    private void Update()
    {
        transform.Rotate(TumbleAxis, tumbleDegreesPerSecond * Time.deltaTime,
            Space.Self);
    }

    private static void WarnOnce(string weaponId, string message)
    {
        if (MissingModels.Add(weaponId)) Debug.LogWarning(message);
    }

    private static void RemoveMolotovLighter(GameObject model)
    {
        // The source first-person model contains a detached lighter in its
        // offhand. It shares the bottle material, while the imported liquid
        // is in a second renderer. Use the liquid's bottle-only geometry to
        // identify which base-material triangles belong to the thrown bottle.
        MeshFilter[] filters = model.GetComponentsInChildren<MeshFilter>(true);
        Bounds liquidBounds = new Bounds();
        bool hasLiquid = false;
        foreach (MeshFilter filter in filters)
        {
            MeshRenderer renderer = filter.GetComponent<MeshRenderer>();
            Mesh mesh = filter.sharedMesh;
            if (renderer == null || mesh == null || !mesh.isReadable) continue;
            int liquid = FindMaterial(renderer.sharedMaterials,
                "weapon_molotov_liquid");
            if (liquid < 0 || liquid >= mesh.subMeshCount) continue;
            Vector3[] vertices = mesh.vertices;
            foreach (int index in mesh.GetTriangles(liquid))
            {
                Vector3 point = model.transform.InverseTransformPoint(
                    filter.transform.TransformPoint(vertices[index]));
                if (!hasLiquid)
                {
                    liquidBounds = new Bounds(point, Vector3.zero);
                    hasLiquid = true;
                }
                else liquidBounds.Encapsulate(point);
            }
        }
        if (!hasLiquid)
        {
            WarnOnce("weapon_molotov_liquid", "CS2 Molotov has no readable liquid geometry; lighter remains visible.");
            return;
        }
        liquidBounds.Expand(0.2f);

        foreach (MeshFilter filter in filters)
        {
            MeshRenderer renderer = filter.GetComponent<MeshRenderer>();
            Mesh source = filter.sharedMesh;
            if (renderer == null || source == null) continue;
            int bottle = FindMaterial(renderer.sharedMaterials, "weapon_molotov");
            int flame = FindMaterial(renderer.sharedMaterials,
                "weapon_molotov_flame");
            if (bottle < 0 && flame < 0) continue;
            filter.sharedMesh = BottleOnlyMesh(source, bottle, flame,
                liquidBounds, filter.transform, model.transform);
        }
    }

    private static Mesh BottleOnlyMesh(Mesh source, int bottle, int flame,
        Bounds liquidBounds, Transform meshTransform, Transform modelTransform)
    {
        Mesh cached;
        if (BottleOnlyMeshes.TryGetValue(source, out cached)) return cached;
        if (!source.isReadable)
        {
            WarnOnce("weapon_molotov_mesh", "CS2 Molotov mesh is not readable; lighter remains visible.");
            return source;
        }

        if (bottle >= source.subMeshCount || flame >= source.subMeshCount)
        {
            WarnOnce("weapon_molotov_submeshes", "CS2 Molotov submeshes differ from the bundled asset; lighter remains visible.");
            return source;
        }

        Vector3[] vertices = source.vertices;
        List<int> kept = null;
        if (bottle >= 0)
        {
            int[] bottleTriangles = source.GetTriangles(bottle);
            kept = new List<int>(bottleTriangles.Length);
            for (int i = 0; i < bottleTriangles.Length; i += 3)
            {
                Vector3 centre = (vertices[bottleTriangles[i]] +
                    vertices[bottleTriangles[i + 1]] +
                    vertices[bottleTriangles[i + 2]]) / 3f;
                centre = modelTransform.InverseTransformPoint(
                    meshTransform.TransformPoint(centre));
                if (!liquidBounds.Contains(centre)) continue;
                kept.Add(bottleTriangles[i]);
                kept.Add(bottleTriangles[i + 1]);
                kept.Add(bottleTriangles[i + 2]);
            }
            if (kept.Count == 0 || kept.Count == bottleTriangles.Length)
            {
                WarnOnce("weapon_molotov_geometry", "CS2 Molotov lighter could not be separated from the bottle.");
                return source;
            }
        }

        Mesh trimmed = Instantiate(source);
        trimmed.name = source.name + (bottle >= 0 ?
            " (thrown bottle only)" : " (thrown liquid only)");
        trimmed.hideFlags = HideFlags.HideAndDontSave;
        if (bottle >= 0) trimmed.SetTriangles(kept, bottle, false);
        if (flame >= 0) trimmed.SetTriangles(Array.Empty<int>(), flame, false);

        // RecalculateBounds includes unused lighter vertices. Compute the
        // bounds from the surviving triangles so the bottle is centered.
        Bounds visible = new Bounds();
        bool hasVisible = false;
        for (int submesh = 0; submesh < trimmed.subMeshCount; submesh++)
            foreach (int index in trimmed.GetTriangles(submesh))
            {
                if (!hasVisible)
                {
                    visible = new Bounds(vertices[index], Vector3.zero);
                    hasVisible = true;
                }
                else visible.Encapsulate(vertices[index]);
            }
        if (!hasVisible)
        {
            if (Application.isPlaying) Destroy(trimmed);
            else DestroyImmediate(trimmed);
            return source;
        }
        trimmed.bounds = visible;
        BottleOnlyMeshes.Add(source, trimmed);
        return trimmed;
    }

    private static int FindMaterial(Material[] materials, string name)
    {
        for (int i = 0; i < materials.Length; i++)
            if (materials[i] != null && materials[i].name == name) return i;
        return -1;
    }
}
