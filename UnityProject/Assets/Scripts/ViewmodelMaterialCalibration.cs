using System;
using UnityEngine;

/// <summary>Balances Source 2 viewmodel PBR values for the viewer's lighting.</summary>
public static class ViewmodelMaterialCalibration
{
    // The exported hand ORM textures are fully rough. A small reduction restores
    // visible form to skin, gloves, and sleeves under the camera-local lights.
    private const float HandRoughnessFactor = 0.85f;

    // The viewer has no close-range reflection environment for gun metal. Cap
    // the strongest metallic response so silver guns retain their base color.
    private const float WeaponMetallicFactor = 0.75f;

    public static void Apply(GameObject model)
    {
        foreach (Renderer renderer in model.GetComponentsInChildren<Renderer>(true))
        {
            Material[] materials = renderer.sharedMaterials;
            for (int i = 0; i < materials.Length; i++)
            {
                Material material = materials[i];
                if (material == null || material.shader == null ||
                    !material.shader.name.StartsWith("Shader Graphs/glTF-",
                        StringComparison.Ordinal))
                    continue;

                bool weapon = material.name.StartsWith("weapon_",
                    StringComparison.OrdinalIgnoreCase);
                bool hand = material.name.StartsWith("bare_arm",
                    StringComparison.OrdinalIgnoreCase) ||
                    material.name.StartsWith("glove_",
                        StringComparison.OrdinalIgnoreCase) ||
                    material.name.StartsWith("sleeve_",
                        StringComparison.OrdinalIgnoreCase);
                if (!weapon && !hand) continue;

                var block = new MaterialPropertyBlock();
                renderer.GetPropertyBlock(block, i);
                if (weapon && material.HasProperty("metallicFactor"))
                    block.SetFloat("metallicFactor", Mathf.Min(
                        material.GetFloat("metallicFactor"), WeaponMetallicFactor));
                if (hand && material.HasProperty("roughnessFactor"))
                    block.SetFloat("roughnessFactor", Mathf.Min(
                        material.GetFloat("roughnessFactor"), HandRoughnessFactor));
                renderer.SetPropertyBlock(block, i);
            }
        }
    }
}
