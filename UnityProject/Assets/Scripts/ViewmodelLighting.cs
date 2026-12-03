using UnityEngine;

/// <summary>
/// Camera-local lighting for first-person hands and weapons. World lights are
/// directional to the map, while this rig keeps the near-camera models legible
/// across all maps and viewing directions.
/// </summary>
public static class ViewmodelLighting
{
    public static void Create(Transform camera, int viewmodelMask)
    {
        // The map sun and ambient light also reach the viewmodel layer. Keep
        // this camera-local rig as a soft fill so outdoor skin and metal do not
        // become overexposed while the hands stay readable indoors.
        AddLight(camera, "Viewmodel Warm Key", viewmodelMask,
            new Vector3(0.4f, -0.7f, 0.65f),
            new Color(1f, 0.96f, 0.9f), 0.75f);
        AddLight(camera, "Viewmodel Cool Fill", viewmodelMask,
            new Vector3(-0.7f, -0.25f, 0.7f),
            new Color(0.74f, 0.84f, 1f), 0.35f);
        AddLight(camera, "Viewmodel Lower Bounce", viewmodelMask,
            new Vector3(0.05f, 0.7f, 0.7f),
            new Color(0.96f, 0.9f, 0.84f), 0.1f);
    }

    private static void AddLight(Transform camera, string name, int viewmodelMask,
        Vector3 direction, Color color, float intensity)
    {
        GameObject lightObject = new GameObject(name);
        lightObject.transform.SetParent(camera, false);
        lightObject.transform.localRotation = Quaternion.LookRotation(direction);
        Light light = lightObject.AddComponent<Light>();
        light.type = LightType.Directional;
        light.color = color;
        light.intensity = intensity;
        light.shadows = LightShadows.None;
        light.cullingMask = viewmodelMask;
        light.renderMode = LightRenderMode.ForcePixel;
    }
}
