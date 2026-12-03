using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>Render a small scene to verify bundled grenade shaders in batch mode.</summary>
public static class GrenadeEffectPreview
{
    private static readonly string[] GrenadeIds =
    {
        "weapon_hegrenade", "weapon_flashbang", "weapon_smokegrenade",
        "weapon_decoy", "weapon_molotov", "weapon_incgrenade"
    };

    [MenuItem("Tools/CS2 Viewer/Capture All Grenades")]
    public static void CaptureAll()
    {
        CaptureModels();
        Capture();
        CaptureEnvironment();
        CaptureTimeline();
    }

    [MenuItem("Tools/CS2 Viewer/Capture Grenade Models")]
    public static void CaptureModels()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

        GameObject cameraObject = new GameObject("Grenade model preview camera");
        cameraObject.tag = "MainCamera";
        Camera camera = cameraObject.AddComponent<Camera>();
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = new Color(0.25f, 0.32f, 0.39f);
        camera.fieldOfView = 36f;
        camera.nearClipPlane = 0.01f;

        GameObject lightObject = new GameObject("Grenade model preview light");
        Light light = lightObject.AddComponent<Light>();
        light.type = LightType.Directional;
        light.intensity = 1.5f;
        lightObject.transform.rotation = Quaternion.Euler(35f, -25f, 0f);

        const int tileWidth = 640;
        const int tileHeight = 360;
        RenderTexture renderTexture = new RenderTexture(tileWidth, tileHeight, 24);
        Texture2D image = new Texture2D(tileWidth * 3, tileHeight * 2,
            TextureFormat.RGB24, false);
        camera.targetTexture = renderTexture;
        RenderTexture.active = renderTexture;
        for (int i = 0; i < GrenadeIds.Length; i++)
        {
            string id = GrenadeIds[i];
            Cs2GrenadeProjectile.Spawn(id, Vector3.zero, Vector3.zero, null);
            GameObject projectile = GameObject.Find("CS2 " + id + " projectile");
            if (projectile == null)
                throw new System.InvalidOperationException("No grenade projectile for " + id);
            Transform body = projectile.transform.Find("Grenade body");
            if (body == null)
                throw new System.InvalidOperationException("Official grenade model missing for " + id);

            Renderer[] renderers = body.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0)
                throw new System.InvalidOperationException("Grenade model has no renderer: " + id);
            Bounds bounds = renderers[0].bounds;
            for (int j = 1; j < renderers.Length; j++)
                bounds.Encapsulate(renderers[j].bounds);
            float distance = Mathf.Max(0.35f, bounds.extents.magnitude * 4.5f);
            camera.transform.position = bounds.center + new Vector3(
                distance * 0.15f, distance * 0.25f, -distance);
            camera.transform.LookAt(bounds.center);
            camera.Render();
            image.ReadPixels(new Rect(0f, 0f, tileWidth, tileHeight),
                (i % 3) * tileWidth, (1 - i / 3) * tileHeight, false);
            Object.DestroyImmediate(projectile);
        }
        SaveImage(image, renderTexture, camera, "grenade-models-preview.png");
    }

    [MenuItem("Tools/CS2 Viewer/Capture Grenade Effects")]
    public static void Capture()
    {
        CaptureEffects("grenade-effects-preview.png", false);
    }

    [MenuItem("Tools/CS2 Viewer/Capture Grenades on Map Surface")]
    public static void CaptureEnvironment()
    {
        CaptureEffects("grenade-environment-preview.png", true);
    }

    private static void CaptureEffects(string fileName, bool useMapSurface)
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

        GameObject floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
        floor.transform.position = Vector3.down * 0.1f;
        floor.transform.localScale = new Vector3(100f, 0.2f, 100f);
        if (useMapSurface) ApplyMapSurface(floor);

        GameObject cameraObject = new GameObject("Grenade preview camera");
        cameraObject.tag = "MainCamera";
        Camera camera = cameraObject.AddComponent<Camera>();
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = new Color(0.40f, 0.58f, 0.75f);
        camera.transform.position = new Vector3(0f, 3.2f, -6.5f);
        camera.transform.LookAt(new Vector3(0f, 1.1f, 0f));

        GameObject lightObject = new GameObject("Grenade preview light");
        Light light = lightObject.AddComponent<Light>();
        light.type = LightType.Directional;
        light.intensity = 1f;
        lightObject.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

        Physics.SyncTransforms();
        string[] ids =
        {
            "weapon_smokegrenade", "weapon_molotov", "weapon_hegrenade",
            "weapon_flashbang", "weapon_decoy", "weapon_incgrenade"
        };
        float[] ages = { 2.5f, 2.5f, 0.1f, 0.1f, 0.05f, 2.5f };
        Vector3[] positions = new Vector3[ids.Length];
        for (int i = 0; i < ids.Length; i++)
        {
            positions[i] = new Vector3((i % 3 - 1) * 15f,
                i == 2 || i == 3 ? 1.1f : 0.15f, (i / 3) * 15f);
        }

        const int tileWidth = 640;
        const int tileHeight = 360;
        RenderTexture renderTexture = new RenderTexture(tileWidth, tileHeight, 24);
        Texture2D image = new Texture2D(tileWidth * 3, tileHeight * 2,
            TextureFormat.RGB24, false);
        camera.targetTexture = renderTexture;
        RenderTexture.active = renderTexture;
        // URP's first explicit render can leave the target's floor pass incomplete.
        // Warm the camera before the first captured tile.
        camera.Render();
        for (int i = 0; i < ids.Length; i++)
        {
            camera.transform.position = positions[i] + new Vector3(0f, 2.8f, -6.5f);
            camera.transform.LookAt(positions[i] + Vector3.up * 0.95f);
            GameObject effect = ShowEffect(ids[i], positions[i], ages[i]);
            camera.Render();
            image.ReadPixels(new Rect(0f, 0f, tileWidth, tileHeight),
                (i % 3) * tileWidth, (1 - i / 3) * tileHeight, false);
            Object.DestroyImmediate(effect);
        }
        SaveImage(image, renderTexture, camera, fileName);
    }

    private static void ApplyMapSurface(GameObject floor)
    {
        Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>(
            "Assets/Maps/LayerTextures/hr_dust_sand_03_color_psd_63ce384b.png");
        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (texture == null || shader == null)
            throw new System.InvalidOperationException(
                "Dust2 sand preview surface is unavailable.");
        Material material = new Material(shader)
        {
            name = "Grenade preview Dust2 sand",
            hideFlags = HideFlags.HideAndDontSave
        };
        material.SetTexture("_BaseMap", texture);
        material.SetTextureScale("_BaseMap", Vector2.one * 12f);
        material.SetColor("_BaseColor", Color.white);
        floor.GetComponent<Renderer>().sharedMaterial = material;
    }

    [MenuItem("Tools/CS2 Viewer/Capture Grenade Effect Timeline")]
    public static void CaptureTimeline()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

        GameObject floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
        floor.transform.position = Vector3.down * 0.1f;
        floor.transform.localScale = new Vector3(100f, 0.2f, 100f);

        GameObject cameraObject = new GameObject("Grenade timeline camera");
        cameraObject.tag = "MainCamera";
        Camera camera = cameraObject.AddComponent<Camera>();
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = new Color(0.40f, 0.58f, 0.75f);

        GameObject lightObject = new GameObject("Grenade timeline light");
        Light light = lightObject.AddComponent<Light>();
        light.type = LightType.Directional;
        light.intensity = 1f;
        lightObject.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

        Physics.SyncTransforms();
        string[] ids =
        {
            "weapon_smokegrenade", "weapon_molotov", "weapon_hegrenade",
            "weapon_flashbang", "weapon_decoy", "weapon_incgrenade"
        };
        float[,] ages =
        {
            { 0.25f, 1.0f, 3.0f },
            { 0.15f, 1.4f, 4.5f },
            { 0.03f, 0.15f, 0.45f },
            { 0.02f, 0.10f, 0.25f },
            { 0.02f, 0.10f, 0.40f },
            { 0.15f, 1.4f, 4.5f }
        };

        const int tileWidth = 640;
        const int tileHeight = 360;
        RenderTexture renderTexture = new RenderTexture(tileWidth, tileHeight, 24);
        Texture2D image = new Texture2D(tileWidth * 3, tileHeight * ids.Length,
            TextureFormat.RGB24, false);
        camera.targetTexture = renderTexture;
        RenderTexture.active = renderTexture;
        camera.Render();
        for (int row = 0; row < ids.Length; row++)
        {
            Vector3 position = new Vector3((row % 3 - 1) * 15f,
                row == 2 || row == 3 ? 1.1f : 0.15f,
                (row / 3) * 15f);
            camera.transform.position = position + new Vector3(0f, 2.8f, -6.5f);
            camera.transform.LookAt(position + Vector3.up * 0.95f);
            for (int column = 0; column < 3; column++)
            {
                GameObject effect = ShowEffect(ids[row], position,
                    ages[row, column]);
                camera.Render();
                image.ReadPixels(new Rect(0f, 0f, tileWidth, tileHeight),
                    column * tileWidth,
                    (ids.Length - 1 - row) * tileHeight, false);
                Object.DestroyImmediate(effect);
            }
        }
        SaveImage(image, renderTexture, camera, "grenade-vfx-timeline.png");
    }

    private static void SaveImage(Texture2D image, RenderTexture renderTexture,
        Camera camera, string fileName)
    {
        image.Apply();
        string path = Path.GetFullPath(Path.Combine(Application.dataPath,
            "..", "..", fileName));
        File.WriteAllBytes(path, image.EncodeToPNG());
        camera.targetTexture = null;
        RenderTexture.active = null;
        Object.DestroyImmediate(image);
        Object.DestroyImmediate(renderTexture);
        Debug.Log("CS2 Viewer: grenade preview saved to " + path);
    }

    private static GameObject ShowEffect(string weaponId, Vector3 position, float age)
    {
        Cs2GrenadeProjectile.Spawn(weaponId, position, Vector3.zero, null);
        GameObject projectileObject = GameObject.Find("CS2 " + weaponId + " projectile");
        Cs2GrenadeProjectile projectile = projectileObject.GetComponent<Cs2GrenadeProjectile>();
        BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
        typeof(Cs2GrenadeProjectile).GetMethod("Detonate", flags).Invoke(projectile, null);
        typeof(Cs2GrenadeProjectile).GetField("effectSeconds", flags).SetValue(projectile, age);
        typeof(Cs2GrenadeProjectile).GetMethod("UpdateEffect", flags).Invoke(projectile, null);
        // Let each effect component pose its own short-lived visuals without
        // advancing editor time or applying gameplay damage.
        MonoBehaviour[] components = projectileObject.GetComponents<MonoBehaviour>();
        for (int i = 0; i < components.Length; i++)
        {
            MethodInfo preview = components[i].GetType().GetMethod(
                "PreviewAtAge", BindingFlags.Public | BindingFlags.Instance,
                null, new[] { typeof(float) }, null);
            if (preview != null) preview.Invoke(components[i], new object[] { age });
        }
        return projectileObject;
    }
}
