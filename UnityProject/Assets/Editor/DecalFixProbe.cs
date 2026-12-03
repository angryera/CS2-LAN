using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>Renders the repaired Dust2 decals after the glTF import.</summary>
public static class DecalFixProbe
{
    public static void Render()
    {
        EditorSettings.asyncShaderCompilation = false;
        try
        {
            Cs2UrpPlayProbe.StampMaterialUpgrade();
            AssetDatabase.Refresh();
            LayeredSurfaceAssigner.ApplyAll();
            EditorSceneManager.OpenScene("Assets/Scenes/de_dust2.unity");
            int failures = 0;
            failures += Capture("mesh_overlay16", "decal-road-line.png");
            failures += Capture("mesh_overlay33", "decal-wall-panel.png");
            failures += Capture("hr_dust_plaster_18", "decal-plaster-wall.png");
            EditorSettings.asyncShaderCompilation = true;
            EditorApplication.Exit(failures > 0 ? 1 : 0);
        }
        catch (System.Exception exception)
        {
            Debug.LogError("CS2 Viewer: decal render failed.\n" + exception);
            EditorSettings.asyncShaderCompilation = true;
            EditorApplication.Exit(1);
        }
    }

    private static int Capture(string token, string fileName)
    {
        Renderer renderer = FindRenderer(token);
        if (renderer == null)
        {
            Debug.LogError("CS2 Viewer: no renderer named " + token);
            return 1;
        }

        MeshFilter filter = renderer.GetComponent<MeshFilter>();
        Mesh mesh = filter != null ? filter.sharedMesh : null;
        Material material = renderer.sharedMaterial;
        Debug.Log("CS2 Viewer: " + renderer.name +
            " shader=" + (material != null && material.shader != null ? material.shader.name : "none") +
            " colors=" + (mesh != null && mesh.HasVertexAttribute(VertexAttribute.Color)) +
            " bounds=" + renderer.bounds.center + " ext=" + renderer.bounds.extents);

        Bounds bounds = renderer.bounds;
        Vector3 extents = bounds.extents;
        Vector3 axis = Vector3.forward;
        float thin = extents.z;
        if (extents.x < thin)
        {
            thin = extents.x;
            axis = Vector3.right;
        }
        if (extents.y < thin)
        {
            axis = Vector3.up;
        }

        Vector3 side = Vector3.Cross(axis, Vector3.up);
        if (side.sqrMagnitude < 0.01f)
        {
            side = Vector3.Cross(axis, Vector3.right);
        }
        side.Normalize();

        GameObject host = new GameObject("Decal check " + token);
        Camera camera = host.AddComponent<Camera>();
        camera.clearFlags = CameraClearFlags.Skybox;
        camera.fieldOfView = 45f;
        camera.nearClipPlane = 0.03f;
        camera.farClipPlane = 400f;
        camera.transform.position = bounds.center + axis * 2.4f + side * 1.6f;
        camera.transform.LookAt(bounds.center, axis.y > 0.9f ? Vector3.forward : Vector3.up);

        RenderTexture target = new RenderTexture(960, 540, 24, RenderTextureFormat.ARGB32);
        target.Create();
        camera.targetTexture = target;
        camera.Render();
        RenderTexture.active = target;
        Texture2D image = new Texture2D(target.width, target.height, TextureFormat.RGB24, false);
        image.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
        image.Apply();
        int magenta = 0;
        foreach (Color pixel in image.GetPixels())
        {
            if (pixel.r > 0.85f && pixel.b > 0.85f && pixel.g < 0.25f)
            {
                magenta++;
            }
        }
        string path = Path.Combine(Directory.GetParent(Application.dataPath).FullName, "Logs", fileName);
        File.WriteAllBytes(path, image.EncodeToPNG());
        Debug.Log("CS2 Viewer: wrote " + path + " magenta=" + magenta);
        RenderTexture.active = null;
        camera.targetTexture = null;
        target.Release();
        Object.DestroyImmediate(image);
        Object.DestroyImmediate(target);
        Object.DestroyImmediate(host);
        return magenta > 50 ? 1 : 0;
    }

    private static Renderer FindRenderer(string token)
    {
        foreach (Renderer renderer in Object.FindObjectsOfType<Renderer>())
        {
            if (renderer.name.Contains(token))
            {
                return renderer;
            }
        }
        return null;
    }
}
