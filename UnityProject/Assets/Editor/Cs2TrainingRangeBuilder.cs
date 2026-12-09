using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

/// <summary>Builds the training scene with shared arena and character assets.</summary>
public static class Cs2TrainingRangeBuilder
{
    private const string ScenePath = "Assets/Scenes/training_range.unity";
    private const string MaterialFolder = "Assets/Materials/TrainingRange";
    private const string TiledMeshFolder = "Assets/Meshes/TrainingRange";
    private static Material sand, plaster, stone, cover, gold, stripe;

    [MenuItem("Tools/CS2 Viewer/Build Training Range")]
    public static void Build()
    {
        EnsureRenderProfile();
        if (!AssetDatabase.IsValidFolder(MaterialFolder))
            AssetDatabase.CreateFolder("Assets/Materials", "TrainingRange");
        sand = ArenaMaterial("Sand_floor");
        plaster = ArenaMaterial("Plaster_wall");
        stone = ArenaMaterial("Stone_block");
        cover = Material("Cover", new Color32(87, 101, 105, 255));
        gold = Material("Gold", new Color32(244, 188, 74, 255));
        stripe = Material("Stripe", new Color32(210, 214, 194, 255));

        string previousPath = SceneManager.GetActiveScene().path;
        Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,
            NewSceneMode.Single);
        SceneManager.SetActiveScene(scene);
        try
        {
            BuildEnvironment();
            BuildTargets();
            BuildPlayer();
            BuildLighting();
            if (!EditorSceneManager.SaveScene(scene, ScenePath))
                throw new InvalidOperationException("Could not save " + ScenePath);
            RegisterScene();
            AssetDatabase.SaveAssets();
            Debug.Log("CS2 Viewer: built " + ScenePath);
        }
        finally
        {
            if (!string.IsNullOrEmpty(previousPath) && previousPath != ScenePath)
                EditorSceneManager.OpenScene(previousPath, OpenSceneMode.Single);
        }
    }

    private static void EnsureRenderProfile()
    {
        const string source = "Assets/Resources/MapRenderProfiles/fy_2000.asset";
        const string destination =
            "Assets/Resources/MapRenderProfiles/training_range.asset";
        RenderPipelineAsset profile =
            AssetDatabase.LoadAssetAtPath<RenderPipelineAsset>(destination);
        if (profile == null)
        {
            if (!AssetDatabase.CopyAsset(source, destination))
                throw new InvalidOperationException("Could not create training render profile");
            profile = AssetDatabase.LoadAssetAtPath<RenderPipelineAsset>(destination);
        }
        profile.name = "training_range";
        SerializedObject serialized = new SerializedObject(profile);
        SerializedProperty batcher = serialized.FindProperty("m_UseSRPBatcher");
        if (batcher != null)
        {
            batcher.boolValue = false;
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }
        EditorUtility.SetDirty(profile);
    }

    private static Material Material(string name, Color color)
    {
        string path = MaterialFolder + "/" + name + ".mat";
        Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null)
            throw new InvalidOperationException("URP Lit shader missing");
        string texturePath = MaterialFolder + "/" + name + ".png";
        Texture2D pixels = new Texture2D(2, 2, TextureFormat.RGBA32, false);
        try
        {
            Color[] colors = { color, color, color, color };
            pixels.SetPixels(colors);
            pixels.Apply();
            File.WriteAllBytes(Path.Combine(Application.dataPath, "Materials",
                "TrainingRange", name + ".png"), pixels.EncodeToPNG());
        }
        finally { UnityEngine.Object.DestroyImmediate(pixels); }
        AssetDatabase.ImportAsset(texturePath,
            ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
        Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>(texturePath);
        if (texture == null)
            throw new InvalidOperationException("Could not import " + texturePath);
        if (material == null)
        {
            material = new Material(shader) { name = "Training " + name };
            AssetDatabase.CreateAsset(material, path);
        }
        material.shader = shader;
        material.SetTexture("_BaseMap", texture);
        material.SetColor("_BaseColor", Color.white);
        material.SetFloat("_Metallic", 0f);
        material.SetFloat("_Smoothness", 0.08f);
        EditorUtility.SetDirty(material);
        return material;
    }

    private static Material ArenaMaterial(string name)
    {
        string path = "Assets/Materials/fy_2000/" + name + ".mat";
        Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material == null)
            throw new InvalidOperationException("Missing $2000$ arena material: " + path);
        return material;
    }

    private static void BuildEnvironment()
    {
        GameObject range = new GameObject("Training Range");
        GameObject ground = Box("Sand floor", range.transform,
            new Vector3(0f, -0.25f, 24f),
            new Vector3(48f, 0.5f, 62f), sand);
        Cs2BulletMaterialOverride groundSurface =
            ground.AddComponent<Cs2BulletMaterialOverride>();
        groundSurface.Material = Cs2BulletMaterial.Dirt;
        groundSurface.SurfaceProperty = "sand";
        Box("Left wall", range.transform, new Vector3(-24f, 2.7f, 24f),
            new Vector3(0.5f, 5.4f, 62f), plaster);
        Box("Right wall", range.transform, new Vector3(24f, 2.7f, 24f),
            new Vector3(0.5f, 5.4f, 62f), plaster);
        Box("Rear wall", range.transform, new Vector3(0f, 2.7f, -7f),
            new Vector3(48f, 5.4f, 0.5f), plaster);
        Box("Bullet backstop", range.transform, new Vector3(0f, 3.3f, 55f),
            new Vector3(48f, 6.6f, 1.2f), stone);
        Box("Firing line", range.transform, new Vector3(0f, 0.015f, 0f),
            new Vector3(43f, 0.025f, 0.13f), gold, false);
        for (int x = -20; x <= 20; x += 10)
            Box("Lane divider " + x, range.transform, new Vector3(x, 0.012f, 27f),
                new Vector3(0.08f, 0.02f, 54f), stripe, false);
        for (int z = 10; z <= 50; z += 10)
        {
            Box(z + " metre marker", range.transform, new Vector3(0f, 0.012f, z),
                new Vector3(43f, 0.02f, 0.07f), stripe, false);
        }

        Box("Left low cover", range.transform, new Vector3(-10f, 0.6f, 26f),
            new Vector3(3.7f, 1.2f, 1.2f), cover);
        Box("Right low cover", range.transform, new Vector3(10f, 0.6f, 19f),
            new Vector3(3.7f, 1.2f, 1.2f), cover);
        Box("Far crate", range.transform, new Vector3(18f, 0.85f, 37f),
            new Vector3(2.8f, 1.7f, 2.8f), cover);
        Box("Center barrier", range.transform, new Vector3(-17f, 0.55f, 36f),
            new Vector3(2.8f, 1.1f, 1.4f), cover);
        Box("Left cover stripe", range.transform, new Vector3(-10f, 1.22f, 25.38f),
            new Vector3(3.7f, 0.08f, 0.04f), gold, false);
        Box("Right cover stripe", range.transform, new Vector3(10f, 1.22f, 18.38f),
            new Vector3(3.7f, 0.08f, 0.04f), gold, false);
        Label(range.transform, "TRAINING RANGE", new Vector3(0f, 3.8f, 54.25f),
            0.6f, new Color32(244, 188, 74, 255), Quaternion.identity);
    }

    private static void BuildTargets()
    {
        Target("FIXED NEAR", new Vector3(0f, 0f, 8f),
            Cs2TrainingTarget.Pattern.Fixed, 0f, 0f);
        Target("FIXED MID", new Vector3(-6f, 0f, 20f),
            Cs2TrainingTarget.Pattern.Fixed, 0f, 0f);
        Target("FIXED FAR", new Vector3(6f, 0f, 30f),
            Cs2TrainingTarget.Pattern.Fixed, 0f, 0f);
        Target("FIXED LONG", new Vector3(16f, 0f, 45f),
            Cs2TrainingTarget.Pattern.Fixed, 0f, 0f);
        Target("MOVING LEFT", new Vector3(-13f, 0f, 19f),
            Cs2TrainingTarget.Pattern.Strafe, 2.5f, 1.8f);
        Target("MOVING CENTER", new Vector3(0f, 0f, 35f),
            Cs2TrainingTarget.Pattern.Strafe, 3.5f, 2.4f);
        Target("POP-UP LEFT", new Vector3(-10f, 0f, 30f),
            Cs2TrainingTarget.Pattern.PopUp, 0f, 0f);
        Target("POP-UP RIGHT", new Vector3(10f, 0f, 23f),
            Cs2TrainingTarget.Pattern.PopUp, 0f, 0f);
    }

    private static void Target(string name, Vector3 position,
        Cs2TrainingTarget.Pattern pattern, float travel, float speed)
    {
        GameObject root = new GameObject(name);
        root.transform.position = position;
        root.transform.rotation = Quaternion.Euler(0f, 180f, 0f);

        // The runtime hitbox rig follows the animated agent bones.
        Cs2TrainingCharacterBuilder.AddPlayerCharacter(root.transform);
        root.AddComponent<Cs2Damageable>();
        root.AddComponent<Cs2TrainingTarget>().Configure(pattern, travel, speed);
    }

    private static void BuildPlayer()
    {
        GameObject player = new GameObject("Player");
        player.transform.position = new Vector3(0f, 0.05f, -3f);
        CharacterController controller = player.AddComponent<CharacterController>();
        controller.height = 72f * FirstPersonViewer.MetersPerSourceUnit;
        controller.radius = 16f * FirstPersonViewer.MetersPerSourceUnit;
        controller.center = Vector3.up * controller.height * 0.5f;
        controller.stepOffset = 18f * FirstPersonViewer.MetersPerSourceUnit;
        controller.slopeLimit = Mathf.Acos(0.7f) * Mathf.Rad2Deg;

        GameObject eye = new GameObject("Main Camera");
        eye.tag = "MainCamera";
        eye.transform.SetParent(player.transform, false);
        eye.transform.localPosition = Vector3.up * (64f * FirstPersonViewer.MetersPerSourceUnit);
        Camera camera = eye.AddComponent<Camera>();
        camera.fieldOfView = FirstPersonViewer.Cs2VerticalFieldOfView;
        camera.nearClipPlane = 0.02f;
        camera.farClipPlane = 200f;
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = new Color(0.56f, 0.72f, 0.83f);
        camera.allowMSAA = true;
        eye.AddComponent<AudioListener>();
        eye.AddComponent<Cs2PostProcessing>();
        player.AddComponent<FirstPersonViewer>();
        player.AddComponent<FirstPersonViewmodel>();
        player.AddComponent<Cs2Hud>();
        player.AddComponent<Cs2TrainingMode>();
    }

    private static void BuildLighting()
    {
        GameObject lightObject = new GameObject("Range overhead light");
        lightObject.transform.rotation = Quaternion.Euler(50f, -35f, 0f);
        Light light = lightObject.AddComponent<Light>();
        light.type = LightType.Directional;
        light.color = new Color(1f, 0.91f, 0.78f);
        light.intensity = 1.35f;
        light.bounceIntensity = 1.65f;
        light.shadows = LightShadows.Soft;
        light.shadowStrength = 0.8f;
        light.shadowBias = 0.025f;
        light.shadowNormalBias = 0.08f;
        RenderSettings.skybox = null;
        RenderSettings.fog = false;
        RenderSettings.ambientMode = AmbientMode.Trilight;
        RenderSettings.ambientSkyColor = new Color(0.69f, 0.73f, 0.77f);
        RenderSettings.ambientEquatorColor = new Color(0.52f, 0.53f, 0.53f);
        RenderSettings.ambientGroundColor = new Color(0.32f, 0.31f, 0.29f);
        RenderSettings.ambientIntensity = 1f;
        RenderSettings.sun = light;
        DynamicGI.UpdateEnvironment();
    }

    private static GameObject Box(string name, Transform parent, Vector3 position,
        Vector3 scale, Material material, bool solid = true)
    {
        GameObject box = GameObject.CreatePrimitive(PrimitiveType.Cube);
        box.name = name;
        box.transform.SetParent(parent, false);
        box.transform.localPosition = position;
        box.transform.localScale = scale;
        box.GetComponent<Renderer>().sharedMaterial = material;
        if (material == sand || material == plaster || material == stone)
            AssignTiledSurfaceMesh(box, position, scale, material);
        if (!solid) UnityEngine.Object.DestroyImmediate(box.GetComponent<Collider>());
        return box;
    }

    private static void AssignTiledSurfaceMesh(GameObject box, Vector3 center,
        Vector3 size, Material material)
    {
        if (!AssetDatabase.IsValidFolder("Assets/Meshes"))
            AssetDatabase.CreateFolder("Assets", "Meshes");
        if (!AssetDatabase.IsValidFolder(TiledMeshFolder))
            AssetDatabase.CreateFolder("Assets/Meshes", "TrainingRange");

        MeshFilter filter = box.GetComponent<MeshFilter>();
        Mesh primitive = filter.sharedMesh;
        Vector3[] vertices = primitive.vertices;
        Vector3[] normals = primitive.normals;
        if (vertices.Length != 24 || normals.Length != 24)
            throw new InvalidOperationException("Expected Unity cube mesh for " + box.name);

        float metresPerTile = material == stone ? 2.7f : 3f;
        Vector2[] uv = new Vector2[vertices.Length];
        for (int i = 0; i < vertices.Length; i++)
        {
            Vector3 point = Vector3.Scale(vertices[i], size) + center;
            Vector3 normal = normals[i];
            if (Mathf.Abs(normal.x) > 0.9f)
                uv[i] = new Vector2(point.z, point.y) / metresPerTile;
            else if (Mathf.Abs(normal.y) > 0.9f)
                uv[i] = new Vector2(point.x, point.z) / metresPerTile;
            else
                uv[i] = new Vector2(point.x, point.y) / metresPerTile;
        }

        string path = TiledMeshFolder + "/" + box.name.Replace(' ', '_') + ".asset";
        Mesh mesh = AssetDatabase.LoadAssetAtPath<Mesh>(path);
        if (mesh == null)
        {
            mesh = UnityEngine.Object.Instantiate(primitive);
            mesh.name = "Training " + box.name + " tiled mesh";
            mesh.uv = uv;
            AssetDatabase.CreateAsset(mesh, path);
        }
        else
        {
            mesh.uv = uv;
            EditorUtility.SetDirty(mesh);
        }
        filter.sharedMesh = mesh;
    }

    private static void Label(Transform parent, string value, Vector3 position,
        float size, Color color, Quaternion rotation)
    {
        GameObject label = new GameObject(value);
        label.transform.SetParent(parent, false);
        label.transform.localPosition = position;
        label.transform.localRotation = rotation;
        TextMesh mesh = label.AddComponent<TextMesh>();
        mesh.text = value;
        mesh.fontSize = 48;
        mesh.characterSize = size;
        mesh.anchor = TextAnchor.MiddleCenter;
        mesh.alignment = TextAlignment.Center;
        mesh.color = color;
    }

    private static void RegisterScene()
    {
        EditorBuildSettingsScene[] scenes = EditorBuildSettings.scenes;
        for (int i = 0; i < scenes.Length; i++)
            if (scenes[i].path == ScenePath) return;
        Array.Resize(ref scenes, scenes.Length + 1);
        scenes[scenes.Length - 1] = new EditorBuildSettingsScene(ScenePath, true);
        EditorBuildSettings.scenes = scenes;
    }
}
