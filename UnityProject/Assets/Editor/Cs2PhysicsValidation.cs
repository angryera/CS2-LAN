using System;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>Small deterministic checks for the movement and grenade laws.</summary>
public static class Cs2PhysicsValidation
{
    private const BindingFlags PrivateStatic = BindingFlags.NonPublic | BindingFlags.Static;

    [MenuItem("Tools/CS2 Viewer/Validate Physics")]
    public static void Run()
    {
        Vector3 groundAfterFriction = CallMovement("ApplyFriction",
            new Vector3(80f, 0f, 0f), FirstPersonViewer.MovementTickSeconds);
        Check("ground stop-speed friction", groundAfterFriction.x, 73.5f);

        Vector3 groundAcceleration = CallMovement("Accelerate", Vector3.zero,
            Vector3.forward, 250f, 5.5f, FirstPersonViewer.MovementTickSeconds);
        Check("ground acceleration", groundAcceleration.z, 21.484375f);

        // The shipped weapons.vdata gives these caps. In particular, heavy
        // weapons must not inherit the 250 u/s knife fallback.
        Check("knife movement cap", CallWeaponSpeed("weapon_knife", false), 250f);
        Check("Negev movement cap", CallWeaponSpeed("weapon_negev", false), 150f);
        Check("MP5-SD movement cap", CallWeaponSpeed("weapon_mp5sd", false), 235f);
        Check("scoped AWP movement cap", CallWeaponSpeed("weapon_awp", true), 100f);
        Check("grenade movement cap", CallWeaponSpeed("weapon_hegrenade", false), 245f);

        // A perpendicular 250 u/s wish must add 30 u/s. Using the capped
        // wish speed in the acceleration term would add only 5.625 instead.
        Vector3 airAcceleration = CallMovement("AirAccelerate",
            Vector3.right * 250f, Vector3.forward, 250f,
            FirstPersonViewer.MovementTickSeconds);
        Check("air acceleration cap", airAcceleration.z, 30f);
        Check("air speed retention", airAcceleration.x, 250f);

        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        Cs2GrenadeProjectile.Spawn("weapon_smokegrenade", Vector3.zero,
            new Vector3(100f, 100f, 0f), null);
        Cs2GrenadeProjectile projectile = UnityEngine.Object.FindObjectOfType<Cs2GrenadeProjectile>();
        if (projectile == null) throw new InvalidOperationException("Grenade spawn failed.");
        MethodInfo tick = typeof(Cs2GrenadeProjectile).GetMethod("SimulateTick",
            BindingFlags.NonPublic | BindingFlags.Instance);
        if (tick == null) throw new InvalidOperationException("Grenade tick method missing.");
        tick.Invoke(projectile, null);
        Check("grenade horizontal flight", projectile.transform.position.x,
            100f * FirstPersonViewer.MovementTickSeconds * FirstPersonViewer.MetersPerSourceUnit);
        Check("grenade gravity integration", projectile.transform.position.y,
            (100f * FirstPersonViewer.MovementTickSeconds -
             0.5f * 320f * FirstPersonViewer.MovementTickSeconds *
             FirstPersonViewer.MovementTickSeconds) * FirstPersonViewer.MetersPerSourceUnit);
        UnityEngine.Object.DestroyImmediate(projectile.gameObject);

        GameObject floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
        floor.transform.position = Vector3.down * 0.5f;
        floor.transform.localScale = new Vector3(10f, 1f, 10f);
        Physics.SyncTransforms();
        Cs2GrenadeProjectile.Spawn("weapon_smokegrenade", Vector3.up * 0.15f,
            Vector3.down * 1000f, null);
        projectile = UnityEngine.Object.FindObjectOfType<Cs2GrenadeProjectile>();
        tick.Invoke(projectile, null);
        FieldInfo velocityField = typeof(Cs2GrenadeProjectile).GetField(
            "velocityUnitsPerSecond", BindingFlags.NonPublic | BindingFlags.Instance);
        if (velocityField == null) throw new InvalidOperationException("Grenade velocity field missing.");
        float bouncedSpeed = ((Vector3)velocityField.GetValue(projectile)).y;
        if (bouncedSpeed < 440f || bouncedSpeed > 455f ||
            projectile.transform.position.y < 0.05f)
            throw new InvalidOperationException("Grenade did not bounce off the floor as expected.");
        UnityEngine.Object.DestroyImmediate(projectile.gameObject);

        Shader effectShader = Resources.Load<Shader>("Shaders/CS2GrenadeTransparent");
        if (effectShader == null)
            throw new InvalidOperationException("Bundled grenade effect shader is unavailable.");
        Material shaderProbe = new Material(effectShader);
        bool hasEffectProperties = shaderProbe.HasProperty("_Color") &&
            shaderProbe.HasProperty("_Shape");
        UnityEngine.Object.DestroyImmediate(shaderProbe);
        if (!hasEffectProperties)
            throw new InvalidOperationException("Bundled grenade effect shader properties are unavailable.");

        Cs2GrenadeProjectile.Spawn("weapon_molotov", Vector3.up * 0.15f,
            Vector3.zero, null);
        projectile = UnityEngine.Object.FindObjectOfType<Cs2GrenadeProjectile>();
        MethodInfo detonate = typeof(Cs2GrenadeProjectile).GetMethod("Detonate",
            BindingFlags.NonPublic | BindingFlags.Instance);
        if (detonate == null) throw new InvalidOperationException("Grenade detonation method missing.");
        detonate.Invoke(projectile, null);
        FieldInfo firePositionsField = typeof(Cs2GrenadeProjectile).GetField("fireCellPositions",
            BindingFlags.NonPublic | BindingFlags.Instance);
        Vector3[] firePositions = (Vector3[])firePositionsField.GetValue(projectile);
        Cs2GrenadeBlastEffects fire =
            projectile.GetComponent<Cs2GrenadeBlastEffects>();
        bool hasFlame = false;
        if (fire != null)
            foreach (Renderer renderer in fire.GetComponentsInChildren<Renderer>(true))
                if (renderer.name.StartsWith("Inferno flame", StringComparison.Ordinal) &&
                    renderer.sharedMaterial != null)
                    hasFlame = true;
        if (fire == null || !hasFlame || firePositions == null ||
            Mathf.Abs(firePositions[0].y) > 0.001f)
            throw new InvalidOperationException("Grenade fire visual or ground placement is incorrect.");
        UnityEngine.Object.DestroyImmediate(projectile.gameObject);
        UnityEngine.Object.DestroyImmediate(floor);

        Debug.Log("CS2 Viewer: physics validation passed.");
    }

    private static Vector3 CallMovement(string name, params object[] args)
    {
        MethodInfo method = typeof(FirstPersonViewer).GetMethod(name, PrivateStatic);
        if (method == null) throw new InvalidOperationException(name + " method missing.");
        return (Vector3)method.Invoke(null, args);
    }

    private static float CallWeaponSpeed(string weapon, bool zoomed)
    {
        MethodInfo method = typeof(FirstPersonViewer).GetMethod("WeaponMaxSpeed", PrivateStatic);
        if (method == null) throw new InvalidOperationException("WeaponMaxSpeed method missing.");
        return (float)method.Invoke(null, new object[] { weapon, zoomed });
    }

    private static void Check(string name, float actual, float expected)
    {
        if (Mathf.Abs(actual - expected) > 0.00002f)
            throw new InvalidOperationException(name + ": expected " + expected + ", got " + actual);
    }
}
