using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

/// <summary>
/// Runs the existing world-camera grade and menu blur inside URP. OnRenderImage
/// is not called by this pipeline, and the grade stays on the last camera so
/// the viewmodel is included once.
/// </summary>
public sealed class Cs2UrpImageFeature : ScriptableRendererFeature
{
    private ImagePass pass;

    public override void Create()
    {
        pass = new ImagePass();
        pass.renderPassEvent = RenderPassEvent.AfterRenderingPostProcessing;
    }

    public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
    {
        if (renderingData.cameraData.cameraType != CameraType.Game &&
            renderingData.cameraData.cameraType != CameraType.VR)
            return;
        Camera camera = renderingData.cameraData.camera;
        if (camera == null || pass == null) return;
        Cs2PostProcessing post = camera.GetComponent<Cs2PostProcessing>();
        Cs2MenuBlur blur = camera.GetComponent<Cs2MenuBlur>();
        bool grade = post != null && post.PrepareGradeMaterial() != null;
        bool doBlur = blur != null && blur.ShouldBlurImage;
        if (!grade && !doBlur) return;
        pass.ConfigureInput(ScriptableRenderPassInput.Color);
        renderer.EnqueuePass(pass);
    }

    private sealed class ImagePass : ScriptableRenderPass
    {
        public ImagePass()
        {
            profilingSampler = new ProfilingSampler("CS2 Image");
        }

        public override void Execute(ScriptableRenderContext context, ref RenderingData renderingData)
        {
            Camera camera = renderingData.cameraData.camera;
            if (camera == null) return;
            Cs2PostProcessing post = camera.GetComponent<Cs2PostProcessing>();
            Cs2MenuBlur blur = camera.GetComponent<Cs2MenuBlur>();
            Material grade = post != null ? post.PrepareGradeMaterial() : null;
            bool doBlur = blur != null && blur.ShouldBlurImage;
            if (grade == null && !doBlur) return;

            CommandBuffer cmd = CommandBufferPool.Get("CS2 Image");
            if (grade != null)
                Blit(cmd, ref renderingData, grade, 0);
            if (doBlur)
            {
                RenderTargetIdentifier color = renderingData.cameraData.renderer.cameraColorTarget;
                blur.BlitBlur(cmd, color, color, renderingData.cameraData.cameraTargetDescriptor);
            }
            context.ExecuteCommandBuffer(cmd);
            CommandBufferPool.Release(cmd);
        }
    }
}
