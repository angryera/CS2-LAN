using System;
using UnityEditor;
using UnityEngine;

/// <summary>Small physics probe for the penetration contract without a map scene.</summary>
public static class Cs2BulletPenetrationProbe
{
    [MenuItem("Tools/CS2/Validate Bullet Penetration")]
    public static void RunBatch()
    {
        GameObject surface = new GameObject("physics_group_wood_tile_probe");
        GameObject overlap = null;
        surface.transform.position = new Vector3(10000f, 10000f, 10000f);
        BoxCollider box = surface.AddComponent<BoxCollider>();
        try
        {
            box.size = new Vector3(1f, 1f, 0.1f);
            Physics.SyncTransforms();
            Require(Cs2BulletMaterials.Classify(box) == Cs2BulletMaterial.Wood,
                "wood physics mesh name was not classified");
            Require(Cs2BulletMaterials.BlocksBullets(box), "wood collider did not block bullets");

            Vector3 direction = Vector3.forward;
            RaycastHit entry;
            Require(box.Raycast(new Ray(surface.transform.position - direction, direction),
                out entry, 2f), "entry ray missed test surface");
            Cs2BulletPenetration.WeaponSettings rifle =
                Cs2BulletPenetration.GetWeaponSettings("weapon_ak47");
            Cs2BulletPenetration.State state = Cs2BulletPenetration.Start(rifle);
            Cs2BulletPenetration.ExitResult exit;
            Require(Cs2BulletPenetration.TryPenetrate(entry, direction, 2f,
                Physics.DefaultRaycastLayers, rifle, ref state, out exit),
                "thin wood did not produce a valid exit");
            Require(exit.ThicknessMeters > 0.09f && exit.ThicknessMeters < 0.11f,
                "measured wood thickness was incorrect");
            Require(state.DamageScale < 1f && state.RemainingEnergy < rifle.PenetrationEnergy &&
                state.Penetrations == 1, "penetration did not consume its budget");
            Require(Vector3.Dot(exit.NextOrigin - exit.ExitPoint, direction) > 0f,
                "next origin was not beyond the exit");

            overlap = new GameObject("physics_group_concrete_tile_overlap");
            overlap.transform.position = surface.transform.position + direction * 0.055f;
            BoxCollider secondWall = overlap.AddComponent<BoxCollider>();
            secondWall.size = new Vector3(1f, 1f, 0.2f);
            Physics.SyncTransforms();
            Require(box.Raycast(new Ray(surface.transform.position - direction, direction),
                out entry, 2f), "entry ray missed overlapped test surface");
            state = Cs2BulletPenetration.Start(rifle);
            Require(!Cs2BulletPenetration.TryPenetrate(entry, direction, 2f,
                Physics.DefaultRaycastLayers, rifle, ref state, out exit),
                "overlapping second wall was bypassed");
            UnityEngine.Object.DestroyImmediate(overlap);
            overlap = null;

            box.size = new Vector3(1f, 1f, 0.8f);
            Physics.SyncTransforms();
            Require(box.Raycast(new Ray(surface.transform.position - direction, direction),
                out entry, 2f), "entry ray missed thick test surface");
            state = Cs2BulletPenetration.Start(rifle);
            Require(!Cs2BulletPenetration.TryPenetrate(entry, direction, 2f,
                Physics.DefaultRaycastLayers, rifle, ref state, out exit),
                "over-thick wood was penetrated");
            Require(state.Penetrations == 0 && state.DamageScale == 1f,
                "failed penetration changed state");

            surface.name = "physics_npcclip_playerclip_tile_probe";
            Require(!Cs2BulletMaterials.BlocksBullets(box),
                "invisible clip geometry blocked bullets");
            surface.name = "unlabeled_volume";
            Require(Cs2BulletMaterials.Classify(box) == Cs2BulletMaterial.Unknown,
                "unlabeled geometry was assigned a penetrable surface");
            surface.name = "physics_group_wood_tile_misleading_name";
            Cs2BulletMaterialOverride explicitDefault =
                surface.AddComponent<Cs2BulletMaterialOverride>();
            explicitDefault.Material = Cs2BulletMaterials.FromSurfaceProperty("default");
            Require(Cs2BulletMaterials.Classify(box) == Cs2BulletMaterial.Unknown,
                "explicit default surface fell back to a penetrable mesh name");
            Debug.Log("CS2 bullet penetration probe passed.");
        }
        finally
        {
            if (overlap != null) UnityEngine.Object.DestroyImmediate(overlap);
            UnityEngine.Object.DestroyImmediate(surface);
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("Bullet penetration probe: " + message);
    }
}
