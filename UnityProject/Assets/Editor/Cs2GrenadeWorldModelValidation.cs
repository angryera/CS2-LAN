using System;
using UnityEditor;
using UnityEngine;

/// <summary>Checks the six bundled CS2 grenade props as projectile visuals.</summary>
public static class Cs2GrenadeWorldModelValidation
{
    private static readonly string[] Grenades =
    {
        "weapon_hegrenade", "weapon_smokegrenade", "weapon_flashbang",
        "weapon_decoy", "weapon_molotov", "weapon_incgrenade"
    };

    [MenuItem("Tools/CS2 Viewer/Verify Grenade World Models")]
    public static void Verify()
    {
        try
        {
            foreach (string id in Grenades)
            {
                Cs2WeaponCatalog.WeaponInfo weapon;
                Require(Cs2WeaponCatalog.TryGet(id, out weapon), "Missing catalog entry: " + id);
                string path = "Viewmodels/" + weapon.ResourceKey + "/weapon/weapon";
                GameObject prefab = Resources.Load<GameObject>(path);
                Require(prefab != null, "Missing model prefab: " + path);

                GameObject root = new GameObject("Grenade model validation");
                try
                {
                    GameObject body = Cs2GrenadeWorldModel.Create(id, root.transform);
                    Require(body != null, "Could not create projectile body: " + id);
                    Renderer[] renderers = body.GetComponentsInChildren<Renderer>(true);
                    Require(renderers.Length > 0, "Projectile body has no renderer: " + id);
                    foreach (Renderer renderer in renderers)
                    {
                        Require(renderer.sharedMaterial != null,
                            "Projectile body has no material: " + id);
                        Require(renderer.bounds.size.sqrMagnitude > 0.000001f,
                            "Projectile body has empty bounds: " + id);
                    }
                    foreach (Collider collider in body.GetComponentsInChildren<Collider>(true))
                        Require(!collider.enabled, "Projectile body has an active collider: " + id);
                    if (id == "weapon_molotov")
                    {
                        bool bottleOnly = false;
                        foreach (MeshFilter filter in body.GetComponentsInChildren<MeshFilter>(true))
                            if (filter.sharedMesh != null &&
                                filter.sharedMesh.name.Contains("(thrown bottle only)"))
                                bottleOnly = true;
                        Require(bottleOnly, "Thrown Molotov still includes the detached lighter.");
                    }
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(root);
                }
            }
            Debug.Log("CS2 Viewer: all six official grenade world models load and render.");
            if (Application.isBatchMode) EditorApplication.Exit(0);
        }
        catch (Exception error)
        {
            Debug.LogException(error);
            if (Application.isBatchMode) EditorApplication.Exit(1);
            else throw;
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

}
