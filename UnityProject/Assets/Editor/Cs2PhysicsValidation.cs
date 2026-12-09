using System;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>Small deterministic checks for the movement and grenade laws.</summary>
public static class Cs2PhysicsValidation
{
    private const BindingFlags PrivateStatic = BindingFlags.NonPublic | BindingFlags.Static;

    [MenuItem("Tools/CS2 Viewer/Validate Player Slopes")]
    public static void ValidatePlayerSlopes()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        GameObject ramp = GameObject.CreatePrimitive(PrimitiveType.Cube);
        ramp.name = "Player slope validation ramp";
        ramp.transform.localScale = new Vector3(4f, 0.2f, 8f);
        ramp.transform.rotation = Quaternion.Euler(30f, 0f, 0f);

        GameObject player = new GameObject("Player slope validation capsule");
        CharacterController controller = player.AddComponent<CharacterController>();
        controller.height = 72f * FirstPersonViewer.MetersPerSourceUnit;
        controller.radius = 16f * FirstPersonViewer.MetersPerSourceUnit;
        controller.center = Vector3.up * (controller.height * 0.5f);
        controller.slopeLimit = Mathf.Acos(0.7f) * Mathf.Rad2Deg;
        controller.stepOffset = 18f * FirstPersonViewer.MetersPerSourceUnit;
        Physics.SyncTransforms();

        RaycastHit start;
        if (!Physics.Raycast(new Vector3(0f, 3f, -1.5f), Vector3.down,
                out start, 6f, Physics.DefaultRaycastLayers,
                QueryTriggerInteraction.Ignore))
            throw new InvalidOperationException("Slope validation ramp was not found.");
        player.transform.position = start.point + Vector3.up * 0.5f;
        Physics.SyncTransforms();
        if ((controller.Move(Vector3.down * 0.7f) & CollisionFlags.Below) == 0)
            throw new InvalidOperationException("Player did not land on the validation ramp.");
        float startZ = player.transform.position.z;

        const float horizontalStep = 0.08f;
        int snappedSteps = 0;
        for (int i = 0; i < 24; i++)
        {
            CollisionFlags flags = controller.Move(Vector3.forward * horizontalStep +
                Vector3.down * (0.1f * FirstPersonViewer.MetersPerSourceUnit));
            bool grounded = (flags & CollisionFlags.Below) != 0;
            if (!grounded)
            {
                grounded = Cs2Grounding.TrySnapToGround(controller,
                    horizontalStep, Vector3.forward);
                if (grounded) snappedSteps++;
            }
            if (!grounded)
            {
                RaycastHit floor;
                bool found = Physics.Raycast(player.transform.position + Vector3.up * 0.05f,
                    Vector3.down, out floor, 1f, Physics.DefaultRaycastLayers,
                    QueryTriggerInteraction.Ignore);
                throw new InvalidOperationException("Player lost the downhill ramp at step " +
                    i + ": flags=" + flags + ", position=" + player.transform.position +
                    ", floor=" + found + ", distance=" + floor.distance +
                    ", normal=" + floor.normal + ".");
            }
        }
        if (snappedSteps == 0)
            throw new InvalidOperationException("The downhill ramp did not exercise ground snap.");
        if (player.transform.position.z < startZ + 1.7f)
            throw new InvalidOperationException("Player did not travel down the ramp.");

        for (int i = 0; i < 24; i++)
        {
            CollisionFlags flags = controller.Move(Vector3.back * horizontalStep +
                Vector3.down * (0.1f * FirstPersonViewer.MetersPerSourceUnit));
            if ((flags & CollisionFlags.Below) == 0 &&
                !Cs2Grounding.TrySnapToGround(controller,
                    horizontalStep, Vector3.back))
                throw new InvalidOperationException("Player lost the uphill ramp at step " + i + ".");
        }
        if (player.transform.position.z > startZ + 0.2f)
            throw new InvalidOperationException("Player did not travel back up the ramp.");

        UnityEngine.Object.DestroyImmediate(player);
        UnityEngine.Object.DestroyImmediate(ramp);
        ValidateGroundSnapFootprint();
        Debug.Log("CS2 Viewer: player slope validation passed; snapped " +
            snappedSteps + " downhill steps and climbed 24 uphill steps.");
    }

    private static void ValidateGroundSnapFootprint()
    {
        // A narrow seam can leave the pivot ray over empty space even though
        // the capsule still has walkable ground beneath its footprint.
        GameObject left = GameObject.CreatePrimitive(PrimitiveType.Cube);
        GameObject right = GameObject.CreatePrimitive(PrimitiveType.Cube);
        left.transform.position = new Vector3(-0.55f, -0.1f, 0f);
        right.transform.position = new Vector3(0.55f, -0.1f, 0f);
        left.transform.localScale = right.transform.localScale =
            new Vector3(1f, 0.2f, 2f);

        GameObject player = new GameObject("Ground snap footprint capsule");
        CharacterController controller = player.AddComponent<CharacterController>();
        controller.height = 72f * FirstPersonViewer.MetersPerSourceUnit;
        controller.radius = 16f * FirstPersonViewer.MetersPerSourceUnit;
        controller.center = Vector3.up * (controller.height * 0.5f);
        controller.slopeLimit = Mathf.Acos(0.7f) * Mathf.Rad2Deg;
        controller.stepOffset = 18f * FirstPersonViewer.MetersPerSourceUnit;
        player.transform.position = Vector3.up * 0.12f;
        Physics.SyncTransforms();

        RaycastHit centerHit;
        if (Physics.Raycast(player.transform.position + Vector3.up * 0.05f,
                Vector3.down, out centerHit, 0.5f,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            throw new InvalidOperationException("Ground snap seam did not leave the center ray clear.");
        if (!Cs2Grounding.TrySnapToGround(controller, 0.08f, Vector3.right))
            throw new InvalidOperationException("Ground snap missed walkable ground beside a narrow seam.");

        // The extra search depth for capsule clearance must not pull a player
        // down to a flat platform when the actual gap exceeds the step drop.
        player.transform.position = Vector3.up * 0.2f;
        Physics.SyncTransforms();
        if (Cs2Grounding.TrySnapToGround(controller, 0.02f, Vector3.right))
            throw new InvalidOperationException("Ground snap crossed an excessive flat-surface drop.");

        UnityEngine.Object.DestroyImmediate(player);
        UnityEngine.Object.DestroyImmediate(left);
        UnityEngine.Object.DestroyImmediate(right);
    }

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
