using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

/// <summary>
/// Builds a deliberately small, self-contained $2000$ style arena. The player
/// hierarchy comes from the existing Dust2 viewer scene; no Dust2 world mesh,
/// lightmap, prop set, or sky panorama is copied into the new scene.
/// </summary>
public static class Fy2000SceneBuilder
{
    private const string SourceScene = "Assets/Scenes/de_dust2.unity";
    private const string TargetScene = "Assets/Scenes/fy_2000.unity";
    private const string MaterialFolder = "Assets/Materials/fy_2000";
    private const string MeshFolder = "Assets/Meshes/fy_2000";
    private const string RadarPath = "Assets/Resources/Hud/Maps/fy_2000.png";
    private const float ArenaHalfWidth = 19.5f;
    private const float ArenaHalfLength = 22f;

    private struct RadarBlock
    {
        public Vector3 Center;
        public Vector3 Size;
        public Color32 Color;
    }

    private static readonly List<RadarBlock> RadarBlocks = new List<RadarBlock>();
    private static Transform visualRoot;
    private static Transform collisionRoot;
    private static Material sand;
    private static Material plaster;
    private static Material stone;
    private static int visualMeshIndex;

    [MenuItem("Tools/CS2 Viewer/Build $2000$ Test Map")]
    public static void Build()
    {
        EnsureMaterials();
        EnsureMeshFolder();
        Scene scene = EditorSceneManager.OpenScene(SourceScene, OpenSceneMode.Single);
        SceneManager.SetActiveScene(scene);

        foreach (GameObject root in scene.GetRootGameObjects())
        {
            if (root.name == "Map (de_dust2)" ||
                root.name == "Map Collision (de_dust2)")
                UnityEngine.Object.DestroyImmediate(root);
        }

        GameObject player = GameObject.Find("Player");
        if (player == null || player.GetComponent<FirstPersonViewer>() == null)
            throw new InvalidOperationException("Dust2 viewer Player was not found.");
        player.transform.SetPositionAndRotation(
            new Vector3(-12.5f, 0.08f, 16.5f), Quaternion.Euler(0f, 165f, 0f));
        Camera camera = player.GetComponentInChildren<Camera>(true);
        if (camera == null) throw new InvalidOperationException("Viewer camera was not found.");
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = new Color(0.56f, 0.72f, 0.83f);
        camera.farClipPlane = 90f;

        GameObject map = new GameObject("Map (fy_2000)");
        visualRoot = map.transform;
        GameObject collision = new GameObject("Map Collision (fy_2000)");
        collisionRoot = collision.transform;
        RadarBlocks.Clear();
        visualMeshIndex = 0;
        BuildArena();
        ConfigureLighting();
        LightmapSettings.lightmaps = Array.Empty<LightmapData>();

        if (!EditorSceneManager.SaveScene(scene, TargetScene))
            throw new InvalidOperationException("Could not save " + TargetScene);
        BuildRadar();
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log("CS2 Viewer: built lightweight $2000$ scene at " + TargetScene);
    }

    public static void BuildAndCapture()
    {
        Build();
        CapturePreview();
    }

    [MenuItem("Tools/CS2 Viewer/Capture $2000$ Preview")]
    public static void CapturePreview()
    {
        EditorSceneManager.OpenScene(TargetScene, OpenSceneMode.Single);
        Camera camera = Camera.main;
        if (camera == null)
            throw new InvalidOperationException("$2000$ scene has no Main Camera.");
        RenderPipelineAsset previousPipeline = QualitySettings.renderPipeline;
        RenderPipelineAsset profile = Resources.Load<RenderPipelineAsset>(
            "MapRenderProfiles/fy_2000");
        if (profile != null) QualitySettings.renderPipeline = profile;
        const int width = 1280;
        const int height = 720;
        RenderTexture target = RenderTexture.GetTemporary(width, height, 24,
            RenderTextureFormat.ARGB32, RenderTextureReadWrite.Default);
        RenderTexture resolved = RenderTexture.GetTemporary(width, height, 0,
            RenderTextureFormat.ARGB32);
        RenderTexture previousActive = RenderTexture.active;
        RenderTexture previousTarget = camera.targetTexture;
        Vector3 previousPosition = camera.transform.position;
        Quaternion previousRotation = camera.transform.rotation;
        Texture2D pixels = new Texture2D(width, height, TextureFormat.RGB24, false);
        try
        {
            camera.targetTexture = target;
            string workspace = Directory.GetParent(Application.dataPath).Parent.FullName;
            for (int view = 0; view < 3; view++)
            {
                string suffix = "";
                if (view == 1)
                {
                    camera.transform.SetPositionAndRotation(
                        new Vector3(12.5f, 1.78f, -16.5f), Quaternion.Euler(0f, -15f, 0f));
                    suffix = "-east";
                }
                else if (view == 2)
                {
                    camera.transform.SetPositionAndRotation(
                        new Vector3(0f, 1.78f, 0f), Quaternion.Euler(0f, 0f, 0f));
                    suffix = "-center";
                }
                // The first Camera.Render after a view or URP asset switch can
                // contain stale color data in batch mode.
                camera.Render();
                camera.Render();
                Graphics.Blit(target, resolved);
                RenderTexture.active = resolved;
                pixels.ReadPixels(new Rect(0f, 0f, width, height), 0, 0);
                pixels.Apply();
                string output = Path.Combine(workspace, ".local",
                    "fy_2000-preview" + suffix + ".png");
                Directory.CreateDirectory(Path.GetDirectoryName(output));
                File.WriteAllBytes(output, pixels.EncodeToPNG());
                Debug.Log("CS2 Viewer: captured $2000$ preview at " + output);
            }
        }
        finally
        {
            camera.transform.SetPositionAndRotation(previousPosition, previousRotation);
            camera.targetTexture = previousTarget;
            RenderTexture.active = previousActive;
            RenderTexture.ReleaseTemporary(resolved);
            RenderTexture.ReleaseTemporary(target);
            UnityEngine.Object.DestroyImmediate(pixels);
            QualitySettings.renderPipeline = previousPipeline;
        }
    }

    private static void BuildArena()
    {
        // A compact copy of the four-block footprint measured from the
        // GoldSrc $2000$.bsp. All dimensions below are Unity metres.
        Box("Ground / sand", Vector3.down * 0.3f,
            new Vector3(39f, 0.6f, 44f), sand, Cs2BulletMaterial.Dirt, "sand");
        const float ceiling = 7.163f;
        Box("West perimeter wall", new Vector3(-17.856f, ceiling * 0.5f, 0f),
            new Vector3(3.302f, ceiling, 44f), plaster,
            Cs2BulletMaterial.Concrete, "concrete", true);
        Box("East perimeter wall", new Vector3(17.856f, ceiling * 0.5f, 0f),
            new Vector3(3.302f, ceiling, 44f), plaster,
            Cs2BulletMaterial.Concrete, "concrete", true);
        Box("CT end wall", new Vector3(0f, ceiling * 0.5f, -21.92f),
            new Vector3(39f, ceiling, 0.16f), plaster,
            Cs2BulletMaterial.Concrete, "concrete", true);
        Box("T end wall", new Vector3(0f, ceiling * 0.5f, 21.92f),
            new Vector3(39f, ceiling, 0.16f), plaster,
            Cs2BulletMaterial.Concrete, "concrete", true);

        // Four textured, full-height cubes retain the recognizable $2000$ plan.
        foreach (float side in new[] { -1f, 1f })
            Box("Long stone block",
                new Vector3(0f, ceiling * 0.5f, side * 8.128f),
                new Vector3(19.508f, ceiling, 4.876f), stone,
                Cs2BulletMaterial.Concrete, "concrete", true);
        Box("Center left stone block",
            new Vector3(-6.046f, ceiling * 0.5f, 0f),
            new Vector3(7.417f, ceiling, 4.876f), stone,
            Cs2BulletMaterial.Concrete, "concrete", true);
        Box("Center right stone block",
            new Vector3(6.147f, ceiling * 0.5f, 0f),
            new Vector3(7.214f, ceiling, 4.876f), stone,
            Cs2BulletMaterial.Concrete, "concrete", true);

        // Stone ribs project 1.57 m from the side perimeter into the lanes.
        foreach (float x in new[] { -17.069f, 17.069f })
        foreach (float z in new[] { -13.31f, -4.039f, 4.064f, 13.31f })
            Box("Side stone cover", new Vector3(x, 1.475f, z),
                new Vector3(4.876f, 2.95f, 1.65f), stone,
                Cs2BulletMaterial.Concrete, "concrete", true);

        // Raised rear shelves and their four corner ramps are present in the
        // original map. Regular team spawn points remain on the flat floor.
        RearPassage(1f);
        RearPassage(-1f);

        RoofWithSkylights(ceiling);
    }

    private static void RearPassage(float side)
    {
        Box("Raised rear shelf", new Vector3(0f, 1.6f, side * 21.16f),
            new Vector3(34.75f, 3.2f, 1.68f), stone,
            Cs2BulletMaterial.Concrete, "concrete", false, new Color32(135, 119, 94, 255));
        float angle = Mathf.Atan2(3.2f, 5.46f) * Mathf.Rad2Deg;
        for (int i = -1; i <= 1; i += 2)
            Ramp("Rear corner ramp", new Vector3(i * 14.64f, 1.58f, side * 19.49f),
                new Vector3(6.33f, 0.24f, 1.63f), i * angle,
                stone, Cs2BulletMaterial.Concrete, "concrete");
    }

    private static void RoofWithSkylights(float ceiling)
    {
        // Nine skylights measured from the BSP: two end rectangles, two long
        // side rectangles, four small squares, and one central rectangle.
        RoofBox(-19.5f, -16.205f, -22f, 22f, ceiling);
        RoofBox(-16.205f, -12.09f, -22f, -12.14f, ceiling);
        RoofBox(-16.205f, -12.09f, 12.14f, 22f, ceiling);
        RoofBox(-12.09f, -9.754f, -22f, 22f, ceiling);
        RoofBox(9.754f, 12.09f, -22f, 22f, ceiling);
        RoofBox(12.09f, 16.205f, -22f, -12.14f, ceiling);
        RoofBox(12.09f, 16.205f, 12.14f, 22f, ceiling);
        RoofBox(16.205f, 19.5f, -22f, 22f, ceiling);

        RoofBox(-9.754f, 9.754f, -22f, -17.86f, ceiling);
        RoofBox(-9.754f, 9.754f, 17.88f, 22f, ceiling);
        RoofBox(-9.754f, 9.754f, -12.14f, -4.6736f, ceiling);
        RoofBox(-9.754f, -6.5024f, -4.6736f, -3.4544f, ceiling);
        RoofBox(-5.2832f, 4.9784f, -4.6736f, -3.4544f, ceiling);
        RoofBox(6.1976f, 9.754f, -4.6736f, -3.4544f, ceiling);
        RoofBox(-9.754f, 9.754f, -3.4544f, -1.0668f, ceiling);
        RoofBox(-9.754f, -0.7366f, -1.0668f, 1.1684f, ceiling);
        RoofBox(0.7366f, 9.754f, -1.0668f, 1.1684f, ceiling);
        RoofBox(-9.754f, 9.754f, 1.1684f, 3.5052f, ceiling);
        RoofBox(-9.754f, -6.5024f, 3.5052f, 4.7244f, ceiling);
        RoofBox(-5.2832f, 4.9784f, 3.5052f, 4.7244f, ceiling);
        RoofBox(6.1976f, 9.754f, 3.5052f, 4.7244f, ceiling);
        RoofBox(-9.754f, 9.754f, 4.7244f, 12.14f, ceiling);
    }

    private static void RoofBox(float x0, float x1, float z0, float z1,
        float ceiling)
    {
        Box("Plaster ceiling", new Vector3((x0 + x1) * 0.5f,
                ceiling + 0.16f, (z0 + z1) * 0.5f),
            new Vector3(x1 - x0, 0.32f, z1 - z0), plaster,
            Cs2BulletMaterial.Concrete, "concrete");
    }

    private static void Box(string name, Vector3 center, Vector3 size,
        Material material, Cs2BulletMaterial bulletMaterial, string surface,
        bool radar = false, Color32 radarColor = default(Color32))
    {
        GameObject visual = GameObject.CreatePrimitive(PrimitiveType.Cube);
        visual.name = name;
        visual.transform.SetParent(visualRoot, false);
        visual.transform.localPosition = center;
        visual.transform.localScale = size;
        UnityEngine.Object.DestroyImmediate(visual.GetComponent<Collider>());
        AssignTiledMesh(visual, center, size, material);
        visual.GetComponent<MeshRenderer>().sharedMaterial = material;
        GameObjectUtility.SetStaticEditorFlags(visual,
            StaticEditorFlags.BatchingStatic | StaticEditorFlags.OccludeeStatic |
            StaticEditorFlags.ContributeGI);

        GameObject physics = new GameObject(name + " collision");
        physics.transform.SetParent(collisionRoot, false);
        physics.transform.localPosition = center;
        BoxCollider box = physics.AddComponent<BoxCollider>();
        box.size = size;
        SetBulletSurface(physics, bulletMaterial, surface);
        if (radar)
            RadarBlocks.Add(new RadarBlock { Center = center, Size = size,
                Color = radarColor.a == 0 ? new Color32(93, 81, 66, 255) : radarColor });
    }

    private static void Ramp(string name, Vector3 center, Vector3 size, float angle,
        Material material, Cs2BulletMaterial bulletMaterial, string surface)
    {
        GameObject visual = GameObject.CreatePrimitive(PrimitiveType.Cube);
        visual.name = name;
        visual.transform.SetParent(visualRoot, false);
        visual.transform.localPosition = center;
        visual.transform.localRotation = Quaternion.Euler(0f, 0f, angle);
        visual.transform.localScale = size;
        UnityEngine.Object.DestroyImmediate(visual.GetComponent<Collider>());
        AssignTiledMesh(visual, center, size, material);
        visual.GetComponent<MeshRenderer>().sharedMaterial = material;
        GameObjectUtility.SetStaticEditorFlags(visual,
            StaticEditorFlags.BatchingStatic | StaticEditorFlags.OccludeeStatic |
            StaticEditorFlags.ContributeGI);

        GameObject physics = new GameObject(name + " collision");
        physics.transform.SetParent(collisionRoot, false);
        physics.transform.localPosition = center;
        physics.transform.localRotation = Quaternion.Euler(0f, 0f, angle);
        BoxCollider collider = physics.AddComponent<BoxCollider>();
        collider.size = size;
        SetBulletSurface(physics, bulletMaterial, surface);
    }

    private static void SetBulletSurface(GameObject physics,
        Cs2BulletMaterial material, string surface)
    {
        Cs2BulletMaterialOverride rule = physics.AddComponent<Cs2BulletMaterialOverride>();
        rule.Material = material;
        rule.SurfaceProperty = surface;
    }

    private static void EnsureMeshFolder()
    {
        if (!AssetDatabase.IsValidFolder("Assets/Meshes"))
            AssetDatabase.CreateFolder("Assets", "Meshes");
        if (!AssetDatabase.IsValidFolder(MeshFolder))
            AssetDatabase.CreateFolder("Assets/Meshes", "fy_2000");
    }

    private static void AssignTiledMesh(GameObject visual, Vector3 center,
        Vector3 size, Material material)
    {
        MeshFilter filter = visual.GetComponent<MeshFilter>();
        Mesh primitive = filter.sharedMesh;
        if (primitive == null || primitive.vertexCount != 24 ||
            primitive.uv.Length != 24 || primitive.normals.Length != 24)
            throw new InvalidOperationException("Expected Unity's 24-vertex cube mesh for " + visual.name);

        float metresPerTile = material == stone ? 2.7f : 3f;
        Vector3[] positions = primitive.vertices;
        Vector3[] normals = primitive.normals;
        Vector2[] sourceUV = primitive.uv;
        Vector2[] tiledUV = new Vector2[24];
        Vector2[] lightmapUV = new Vector2[24];
        const float lightmapMargin = 0.16f;
        for (int index = 0; index < 24; index++)
        {
            Vector3 normal = normals[index];
            Vector3 scaled = Vector3.Scale(positions[index], size) + center;
            int face;
            if (Mathf.Abs(normal.x) > 0.9f)
            {
                tiledUV[index] = new Vector2(scaled.z, scaled.y) / metresPerTile;
                face = normal.x > 0f ? 0 : 1;
            }
            else if (Mathf.Abs(normal.y) > 0.9f)
            {
                tiledUV[index] = new Vector2(scaled.x, scaled.z) / metresPerTile;
                face = normal.y > 0f ? 2 : 3;
            }
            else if (Mathf.Abs(normal.z) > 0.9f)
            {
                tiledUV[index] = new Vector2(scaled.x, scaled.y) / metresPerTile;
                face = normal.z > 0f ? 4 : 5;
            }
            else
                throw new InvalidOperationException("Unexpected cube normal on " + visual.name);

            Vector2 uv = sourceUV[index];
            lightmapUV[index] = new Vector2(
                ((face % 3) + lightmapMargin +
                 (1f - 2f * lightmapMargin) * Mathf.Clamp01(uv.x)) / 3f,
                ((face / 3) + lightmapMargin +
                 (1f - 2f * lightmapMargin) * Mathf.Clamp01(uv.y)) / 2f);
        }

        int meshIndex = visualMeshIndex++;
        string path = MeshFolder + "/ArenaCube_" + meshIndex.ToString("D3") + ".asset";
        Mesh mesh = AssetDatabase.LoadAssetAtPath<Mesh>(path);
        if (mesh == null)
        {
            mesh = UnityEngine.Object.Instantiate(primitive);
            mesh.name = "FY 2000 tiled cube";
            mesh.uv = tiledUV;
            mesh.uv2 = lightmapUV;
            AssetDatabase.CreateAsset(mesh, path);
        }
        else
        {
            mesh.uv = tiledUV;
            mesh.uv2 = lightmapUV;
            EditorUtility.SetDirty(mesh);
        }
        filter.sharedMesh = mesh;
    }

    private static void ConfigureLighting()
    {
        RenderSettings.skybox = null;
        RenderSettings.fog = false;
        RenderSettings.ambientMode = AmbientMode.Trilight;
        RenderSettings.ambientSkyColor = new Color(0.69f, 0.73f, 0.77f);
        RenderSettings.ambientEquatorColor = new Color(0.52f, 0.53f, 0.53f);
        RenderSettings.ambientGroundColor = new Color(0.32f, 0.31f, 0.29f);
        RenderSettings.ambientIntensity = 1f;
        GameObject lightObject = new GameObject("Arena sun");
        lightObject.transform.rotation = Quaternion.Euler(50f, -35f, 0f);
        Light light = lightObject.AddComponent<Light>();
        light.type = LightType.Directional;
        light.color = new Color(1f, 0.91f, 0.78f);
        light.intensity = 1.35f;
        light.bounceIntensity = 1.65f;
        light.shadows = LightShadows.Soft;
        light.shadowStrength = 0.8f;
        light.shadowBias = 0.025f;
        light.shadowNormalBias = 0.16f;
        RenderSettings.sun = light;

        // Baked skylight fill keeps the covered center and rear lanes readable.
        // These lights have no runtime lighting or shadow-map cost.
        AddBakedSkylightFill("Center sky bounce", new Vector3(0f, 5.4f, 0f),
            11f, 3f);
        AddBakedSkylightFill("North center wall bounce", new Vector3(0f, 3f, 3f),
            8f, 4f);
        AddBakedSkylightFill("South center wall bounce", new Vector3(0f, 3f, -3f),
            8f, 4f);
        AddBakedSkylightFill("West lane sky bounce", new Vector3(-12.5f, 5.4f, 0f),
            11f, 1.5f);
        AddBakedSkylightFill("East lane sky bounce", new Vector3(12.5f, 5.4f, 0f),
            11f, 1.5f);
        AddBakedSkylightFill("North sky bounce", new Vector3(0f, 5.4f, 13f),
            10f, 1.2f);
        AddBakedSkylightFill("South sky bounce", new Vector3(0f, 5.4f, -13f),
            10f, 1.2f);
        DynamicGI.UpdateEnvironment();
    }

    private static void AddBakedSkylightFill(string name, Vector3 position,
        float range, float intensity)
    {
        GameObject source = new GameObject(name);
        source.transform.position = position;
        Light light = source.AddComponent<Light>();
        light.type = LightType.Point;
        light.color = new Color(0.78f, 0.87f, 1f);
        light.intensity = intensity;
        light.range = range;
        light.shadows = LightShadows.None;
        light.lightmapBakeType = LightmapBakeType.Baked;
    }

    private static void EnsureMaterials()
    {
        if (!AssetDatabase.IsValidFolder(MaterialFolder))
            AssetDatabase.CreateFolder("Assets/Materials", "fy_2000");
        sand = GetMaterial("Sand floor", "hr_dust_sand_02_color_psd_755e7eb9.png");
        plaster = GetMaterial("Plaster wall", "hr_dust_plaster_05_color_psd_c25bc3a3.png");
        stone = GetMaterial("Stone block", "hr_dust_ground_stone_01_color_psd_38d17003.png");
    }

    private static Material GetMaterial(string name, string textureFile)
    {
        string path = MaterialFolder + "/" + name.Replace(' ', '_') + ".mat";
        Material asset = AssetDatabase.LoadAssetAtPath<Material>(path);
        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null) throw new InvalidOperationException("URP Lit shader is unavailable.");
        if (asset == null)
        {
            asset = new Material(shader) { name = name };
            AssetDatabase.CreateAsset(asset, path);
        }
        string texturePath = "Assets/Maps/de_dust2/parts/" + textureFile;
        Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>(texturePath);
        if (texture == null) throw new FileNotFoundException("Dust2 texture missing", texturePath);
        asset.shader = shader;
        asset.SetTexture("_BaseMap", texture);
        asset.SetTextureScale("_BaseMap", Vector2.one);
        asset.SetColor("_BaseColor", Color.white);
        asset.SetFloat("_Metallic", 0f);
        asset.SetFloat("_Smoothness", 0.08f);
        asset.SetTexture("_EmissionMap", null);
        asset.SetColor("_EmissionColor", Color.black);
        asset.DisableKeyword("_EMISSION");
        asset.globalIlluminationFlags = MaterialGlobalIlluminationFlags.EmissiveIsBlack;
        asset.enableInstancing = true;
        EditorUtility.SetDirty(asset);
        return asset;
    }

    private static void BuildRadar()
    {
        const int pixels = 512;
        Texture2D image = new Texture2D(pixels, pixels, TextureFormat.RGBA32, false);
        Color32[] colors = new Color32[pixels * pixels];
        Color32 outside = new Color32(30, 36, 37, 255);
        Color32 floor = new Color32(177, 153, 115, 255);
        for (int py = 0; py < pixels; py++)
        for (int px = 0; px < pixels; px++)
        {
            float z = ((px + 0.5f) / pixels - 0.5f) * 44f;
            float x = (0.5f - (py + 0.5f) / pixels) * 44f;
            Color32 color = Mathf.Abs(x) < ArenaHalfWidth - 0.5f &&
                Mathf.Abs(z) < ArenaHalfLength - 0.5f ? floor : outside;
            for (int i = 0; i < RadarBlocks.Count; i++)
            {
                RadarBlock block = RadarBlocks[i];
                if (Mathf.Abs(x - block.Center.x) <= block.Size.x * 0.5f &&
                    Mathf.Abs(z - block.Center.z) <= block.Size.z * 0.5f)
                    color = block.Color;
            }
            colors[py * pixels + px] = color;
        }
        image.SetPixels32(colors);
        image.Apply(false, false);
        File.WriteAllBytes(Path.GetFullPath(RadarPath), image.EncodeToPNG());
        UnityEngine.Object.DestroyImmediate(image);
        AssetDatabase.ImportAsset(RadarPath, ImportAssetOptions.ForceSynchronousImport);
        TextureImporter importer = AssetImporter.GetAtPath(RadarPath) as TextureImporter;
        if (importer != null)
        {
            importer.textureCompression = TextureImporterCompression.Compressed;
            importer.maxTextureSize = pixels;
            importer.mipmapEnabled = false;
            importer.SaveAndReimport();
        }
    }
}
