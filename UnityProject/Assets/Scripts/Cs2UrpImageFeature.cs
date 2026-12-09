using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

/// <summary>
/// Runs the world-camera grade, menu blur, and gameplay HUD scene capture inside
/// URP. OnRenderImage is not called by this pipeline. The grade and HUD capture
/// stay on the last camera so the viewmodel is included once.
/// </summary>
public sealed class Cs2UrpImageFeature : ScriptableRendererFeature
{
    private ImagePass pass;

    public override void Create()
    {
        // URP may call Create again when the renderer asset is revalidated.
        // Release the prior capture targets before replacing the pass.
        pass?.Dispose();
        // The UI shader reads a global sampler. Give it a defined dark value
        // before the first gameplay capture without creating a material-local
        // texture property that would shadow the live global texture.
        Shader.SetGlobalTexture(Shader.PropertyToID("_Cs2HudBlurredScene"),
            Texture2D.blackTexture);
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
        bool captureHud = pass.ShouldCaptureHudScene(ref renderingData);
        if (!grade && !doBlur && !captureHud) return;
        pass.ConfigureInput(ScriptableRenderPassInput.Color);
        renderer.EnqueuePass(pass);
    }

    protected override void Dispose(bool disposing)
    {
        pass?.Dispose();
        pass = null;
    }

    private sealed class ImagePass : ScriptableRenderPass
    {
        private const string HudBlurShaderPath = "Shaders/CS2HudSceneBlur";
        private const int HudBlurDownsample = 4;
        private static readonly int HudBlurredSceneId =
            Shader.PropertyToID("_Cs2HudBlurredScene");

        private Camera cachedHudCamera;
        private Cs2Hud cachedHud;
        private FirstPersonViewer cachedViewer;
        private Material hudBlurMaterial;
        private RenderTexture hudBlurHorizontal;
        private RenderTexture hudBlurVertical;
        private bool warnedMissingHudBlurShader;

        public ImagePass()
        {
            profilingSampler = new ProfilingSampler("CS2 Image");
        }

        public bool ShouldCaptureHudScene(ref RenderingData renderingData)
        {
            CameraData data = renderingData.cameraData;
            Camera camera = data.camera;
            if (data.cameraType != CameraType.Game || !data.resolveFinalTarget ||
                camera == null)
                return false;

            if (cachedHudCamera != camera || cachedHud == null || cachedViewer == null)
            {
                cachedHudCamera = camera;
                cachedHud = camera.GetComponentInParent<Cs2Hud>();
                cachedViewer = cachedHud != null
                    ? cachedHud.GetComponent<FirstPersonViewer>() : null;
            }
            if (cachedHud == null || cachedViewer == null ||
                !cachedHud.UsesSceneBackdrop)
                return false;

            Camera worldCamera = cachedViewer.ViewCamera;
            return camera == worldCamera ||
                (data.renderType == CameraRenderType.Overlay &&
                 worldCamera != null && camera.transform.parent == worldCamera.transform);
        }

        public override void Execute(ScriptableRenderContext context, ref RenderingData renderingData)
        {
            Camera camera = renderingData.cameraData.camera;
            if (camera == null) return;
            Cs2PostProcessing post = camera.GetComponent<Cs2PostProcessing>();
            Cs2MenuBlur blur = camera.GetComponent<Cs2MenuBlur>();
            Material grade = post != null ? post.PrepareGradeMaterial() : null;
            bool doBlur = blur != null && blur.ShouldBlurImage;
            bool captureHud = ShouldCaptureHudScene(ref renderingData);
            if (grade == null && !doBlur && !captureHud) return;

            CommandBuffer cmd = CommandBufferPool.Get("CS2 Image");
            if (grade != null)
                Blit(cmd, ref renderingData, grade, 0);
            if (doBlur)
            {
                RenderTargetIdentifier color = renderingData.cameraData.renderer.cameraColorTarget;
                blur.BlitBlur(cmd, color, color, renderingData.cameraData.cameraTargetDescriptor);
            }
            if (captureHud)
            {
                // Read the current color target after the grade. On a camera
                // stack this is the viewmodel overlay's combined world image.
                RenderTargetIdentifier color = renderingData.cameraData.renderer.cameraColorTarget;
                CaptureHudScene(cmd, color, renderingData.cameraData.cameraTargetDescriptor);
            }
            context.ExecuteCommandBuffer(cmd);
            CommandBufferPool.Release(cmd);
        }

        private void CaptureHudScene(CommandBuffer cmd, RenderTargetIdentifier source,
            RenderTextureDescriptor sourceDescriptor)
        {
            if (!EnsureHudBlurMaterial() || !EnsureHudBlurTargets(sourceDescriptor))
                return;

            // Quarter-size capture and one separable blur keep the per-frame
            // cost small. These targets persist because overlay UI samples the
            // result after this render pass has finished.
            cmd.Blit(source, hudBlurHorizontal);
            cmd.Blit(hudBlurHorizontal, hudBlurVertical, hudBlurMaterial, 0);
            cmd.Blit(hudBlurVertical, hudBlurHorizontal, hudBlurMaterial, 1);
            cmd.SetGlobalTexture(HudBlurredSceneId, hudBlurHorizontal);
        }

        private bool EnsureHudBlurMaterial()
        {
            if (hudBlurMaterial != null) return true;
            Shader shader = Resources.Load<Shader>(HudBlurShaderPath);
            if (shader == null || !shader.isSupported)
            {
                if (!warnedMissingHudBlurShader)
                {
                    Debug.LogWarning("CS2 HUD scene blur shader is missing or unsupported.");
                    warnedMissingHudBlurShader = true;
                }
                return false;
            }
            hudBlurMaterial = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            return true;
        }

        private bool EnsureHudBlurTargets(RenderTextureDescriptor sourceDescriptor)
        {
            int width = Mathf.Max(1, sourceDescriptor.width / HudBlurDownsample);
            int height = Mathf.Max(1, sourceDescriptor.height / HudBlurDownsample);
            if (hudBlurHorizontal != null && hudBlurVertical != null &&
                hudBlurHorizontal.width == width && hudBlurHorizontal.height == height &&
                hudBlurHorizontal.IsCreated() && hudBlurVertical.IsCreated())
                return true;

            ReleaseHudBlurTargets();
            hudBlurHorizontal = CreateHudBlurTarget(width, height, "CS2 HUD Blur Horizontal");
            hudBlurVertical = CreateHudBlurTarget(width, height, "CS2 HUD Blur Vertical");
            return hudBlurHorizontal != null && hudBlurVertical != null &&
                hudBlurHorizontal.IsCreated() && hudBlurVertical.IsCreated();
        }

        private static RenderTexture CreateHudBlurTarget(int width, int height, string name)
        {
            RenderTexture target = new RenderTexture(width, height, 0,
                RenderTextureFormat.ARGB32, RenderTextureReadWrite.Default)
            {
                name = name,
                hideFlags = HideFlags.HideAndDontSave,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                useMipMap = false,
                autoGenerateMips = false
            };
            target.Create();
            return target;
        }

        private void ReleaseHudBlurTargets()
        {
            ReleaseTarget(ref hudBlurVertical);
            ReleaseTarget(ref hudBlurHorizontal);
        }

        private static void ReleaseTarget(ref RenderTexture target)
        {
            if (target == null) return;
            target.Release();
            if (Application.isPlaying) Object.Destroy(target);
            else Object.DestroyImmediate(target);
            target = null;
        }

        public void Dispose()
        {
            Shader.SetGlobalTexture(HudBlurredSceneId, Texture2D.blackTexture);
            ReleaseHudBlurTargets();
            if (hudBlurMaterial != null)
            {
                if (Application.isPlaying) Object.Destroy(hudBlurMaterial);
                else Object.DestroyImmediate(hudBlurMaterial);
                hudBlurMaterial = null;
            }
        }
    }
}
