using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Blurs the world camera behind interactive menus. Attach to the world
/// camera, not the viewmodel camera. Screen Space Overlay canvases stay sharp.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(Camera))]
public sealed class Cs2MenuBlur : MonoBehaviour
{
    private const string ShaderResourcePath = "Shaders/CS2MenuBlur";
    private static readonly int BlurOffsetId = Shader.PropertyToID("_BlurOffset");
    private static readonly int BrightnessId = Shader.PropertyToID("_Brightness");

    [SerializeField, Range(1, 3)] private int downsample = 2;
    [SerializeField, Range(1, 3)] private int blurPasses = 2;
    [SerializeField, Range(0.5f, 2f)] private float blurRadius = 1.25f;
    [SerializeField, Range(0.5f, 1f)] private float brightness = 0.85f;

    private Material blurMaterial;
    private bool blurred;
    private bool warnedMissingShader;

    public bool IsBlurred => blurred;

    public bool ShouldBlurImage => blurred && isActiveAndEnabled;

    /// <summary>
    /// Disabling the component avoids an extra full-screen copy during play.
    /// </summary>
    public void SetBlurred(bool value)
    {
        if (blurred == value && enabled == value) return;
        blurred = value;
        enabled = value;
    }

    private void Awake()
    {
        enabled = blurred;
    }

    private void OnRenderImage(RenderTexture source, RenderTexture destination)
    {
        if (!blurred || !EnsureMaterial())
        {
            Graphics.Blit(source, destination);
            return;
        }

        RenderTextureDescriptor descriptor = source.descriptor;
        int scale = Mathf.Max(1, downsample);
        descriptor.width = Mathf.Max(1, source.width / scale);
        descriptor.height = Mathf.Max(1, source.height / scale);
        descriptor.depthBufferBits = 0;
        descriptor.msaaSamples = 1;
        descriptor.useMipMap = false;
        descriptor.autoGenerateMips = false;

        RenderTexture horizontal = null;
        RenderTexture vertical = null;
        try
        {
            // GetTemporary uses Unity's render-target pool. Both targets are
            // returned every frame and no managed arrays are allocated here.
            horizontal = RenderTexture.GetTemporary(descriptor);
            vertical = RenderTexture.GetTemporary(descriptor);
            horizontal.filterMode = FilterMode.Bilinear;
            vertical.filterMode = FilterMode.Bilinear;

            Graphics.Blit(source, horizontal);
            for (int pass = 0; pass < blurPasses; pass++)
            {
                blurMaterial.SetVector(BlurOffsetId,
                    new Vector4(blurRadius / descriptor.width, 0f, 0f, 0f));
                Graphics.Blit(horizontal, vertical, blurMaterial, 0);

                blurMaterial.SetVector(BlurOffsetId,
                    new Vector4(0f, blurRadius / descriptor.height, 0f, 0f));
                Graphics.Blit(vertical, horizontal, blurMaterial, 0);
            }

            blurMaterial.SetFloat(BrightnessId, brightness);
            Graphics.Blit(horizontal, destination, blurMaterial, 1);
        }
        finally
        {
            if (vertical != null) RenderTexture.ReleaseTemporary(vertical);
            if (horizontal != null) RenderTexture.ReleaseTemporary(horizontal);
        }
    }

    /// <summary>
    /// Same downsample blur as OnRenderImage, recorded for the URP image pass.
    /// </summary>
    public bool BlitBlur(CommandBuffer command, RenderTargetIdentifier source,
        RenderTargetIdentifier destination, RenderTextureDescriptor sourceDescriptor)
    {
        if (!ShouldBlurImage || command == null || !EnsureMaterial()) return false;

        RenderTextureDescriptor descriptor = sourceDescriptor;
        int scale = Mathf.Max(1, downsample);
        descriptor.width = Mathf.Max(1, sourceDescriptor.width / scale);
        descriptor.height = Mathf.Max(1, sourceDescriptor.height / scale);
        descriptor.depthBufferBits = 0;
        descriptor.msaaSamples = 1;
        descriptor.useMipMap = false;
        descriptor.autoGenerateMips = false;

        int horizontalId = Shader.PropertyToID("_Cs2MenuBlurHorizontal");
        int verticalId = Shader.PropertyToID("_Cs2MenuBlurVertical");
        command.GetTemporaryRT(horizontalId, descriptor, FilterMode.Bilinear);
        command.GetTemporaryRT(verticalId, descriptor, FilterMode.Bilinear);
        command.Blit(source, horizontalId);
        for (int pass = 0; pass < blurPasses; pass++)
        {
            blurMaterial.SetVector(BlurOffsetId,
                new Vector4(blurRadius / descriptor.width, 0f, 0f, 0f));
            command.Blit(horizontalId, verticalId, blurMaterial, 0);

            blurMaterial.SetVector(BlurOffsetId,
                new Vector4(0f, blurRadius / descriptor.height, 0f, 0f));
            command.Blit(verticalId, horizontalId, blurMaterial, 0);
        }

        blurMaterial.SetFloat(BrightnessId, brightness);
        command.Blit(horizontalId, destination, blurMaterial, 1);
        command.ReleaseTemporaryRT(verticalId);
        command.ReleaseTemporaryRT(horizontalId);
        return true;
    }

    private bool EnsureMaterial()
    {
        if (blurMaterial != null) return true;

        Shader shader = Resources.Load<Shader>(ShaderResourcePath);
        if (shader == null || !shader.isSupported)
        {
            if (!warnedMissingShader)
            {
                Debug.LogWarning("CS2 menu blur shader is missing or unsupported.", this);
                warnedMissingShader = true;
            }
            return false;
        }

        blurMaterial = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
        return true;
    }

    private void OnDestroy()
    {
        if (blurMaterial == null) return;
        if (Application.isPlaying) Destroy(blurMaterial);
        else DestroyImmediate(blurMaterial);
    }
}
