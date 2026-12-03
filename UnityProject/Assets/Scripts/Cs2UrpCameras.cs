using UnityEngine;
using UnityEngine.Rendering.Universal;

/// <summary>
/// Puts the viewmodel camera on the world camera's URP stack. A second base
/// camera would replace the map instead of drawing over it.
/// </summary>
public static class Cs2UrpCameras
{
    public static void UseAsOverlay(Camera baseCamera, Camera overlayCamera)
    {
        if (baseCamera == null || overlayCamera == null) return;

        UniversalAdditionalCameraData baseData = baseCamera.GetUniversalAdditionalCameraData();
        baseData.renderType = CameraRenderType.Base;
        UniversalAdditionalCameraData overlayData = overlayCamera.GetUniversalAdditionalCameraData();
        overlayData.renderType = CameraRenderType.Overlay;
        if (!baseData.cameraStack.Contains(overlayCamera))
            baseData.cameraStack.Add(overlayCamera);
    }
}
