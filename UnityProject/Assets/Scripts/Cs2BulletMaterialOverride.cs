using UnityEngine;

/// <summary>
/// Optional per-collider override for imported meshes whose names do not describe
/// their surface accurately. The rule override is deliberately opt-in.
/// </summary>
[DisallowMultipleComponent]
public sealed class Cs2BulletMaterialOverride : MonoBehaviour
{
    public Cs2BulletMaterial Material = Cs2BulletMaterial.Unknown;
    public string SurfaceProperty;
    public bool IgnoreForBullets;
    public bool UseCustomPenetrationRule;
    public Cs2BulletPenetration.SurfaceRule CustomPenetrationRule;
}
