using UnityEngine;

/// <summary>
/// A restrained final image pass for the Built-in Render Pipeline. Attach to
/// the world camera and, when present, the later viewmodel camera. The world
/// camera skips its pass while the viewmodel camera is enabled so the combined
/// image is processed once. Screen Space Overlay UI stays sharp.
/// </summary>
[ExecuteInEditMode]
[DisallowMultipleComponent]
[RequireComponent(typeof(Camera))]
public sealed class Cs2PostProcessing : MonoBehaviour
{
    private const string ShaderResourcePath = "Shaders/CS2PostProcessing";
    private static readonly int ExposureId = Shader.PropertyToID("_Exposure");
    private static readonly int ContrastId = Shader.PropertyToID("_Contrast");
    private static readonly int SaturationId = Shader.PropertyToID("_Saturation");
    private static readonly int SharpenId = Shader.PropertyToID("_Sharpen");
    private static readonly int EdgeAntiAliasingId = Shader.PropertyToID("_EdgeAntiAliasing");

    [Header("Color")]
    [SerializeField, Range(-2f, 2f)] private float exposure = 0f;
    [SerializeField, Range(0.5f, 1.5f)] private float contrast = 1.02f;
    [SerializeField, Range(0f, 2f)] private float saturation = 1.02f;

    [Header("Detail")]
    [SerializeField] private bool edgeAntiAliasing = true;
    [SerializeField, Range(0f, 1f)] private float edgeAntiAliasingStrength = 0.75f;
    [SerializeField, Range(0f, 0.5f)] private float sharpen = 0.08f;

    private Camera ownerCamera;
    private Camera finalCamera;
    private Material postMaterial;
    private bool warnedMissingShader;

    public float Exposure
    {
        get { return exposure; }
        set { exposure = Mathf.Clamp(value, -2f, 2f); }
    }

    /// <summary>Updates the final image pass without changing camera handoff.</summary>
    public void ApplyVisualSettings(float newExposure, float newContrast,
        float newSaturation, float newSharpen, bool newEdgeAntiAliasing)
    {
        exposure = Mathf.Clamp(newExposure, -2f, 2f);
        contrast = Mathf.Clamp(newContrast, 0.5f, 1.5f);
        saturation = Mathf.Clamp(newSaturation, 0f, 2f);
        sharpen = Mathf.Clamp(newSharpen, 0f, 0.5f);
        edgeAntiAliasing = newEdgeAntiAliasing;
    }

    /// <summary>Copies the visual settings, but not the camera handoff.</summary>
    public void CopySettingsFrom(Cs2PostProcessing source)
    {
        if (source == null || source == this) return;

        exposure = source.exposure;
        contrast = source.contrast;
        saturation = source.saturation;
        edgeAntiAliasing = source.edgeAntiAliasing;
        edgeAntiAliasingStrength = source.edgeAntiAliasingStrength;
        sharpen = source.sharpen;
    }

    /// <summary>
    /// Sets the camera that renders after this one. While it is active, this
    /// component passes the world image through for final processing there.
    /// Pass null on the final camera itself.
    /// </summary>
    public void SetFinalCamera(Camera camera)
    {
        if (ownerCamera == null) ownerCamera = GetComponent<Camera>();
        finalCamera = camera == ownerCamera ? null : camera;
    }

    private void OnEnable()
    {
        ownerCamera = GetComponent<Camera>();
        Cs2VisualSettings.ApplyToPost(this);
    }

    /// <summary>
    /// Builds the grade material for the URP image pass. Returns null on the
    /// world camera while the viewmodel camera is the one that should grade
    /// the combined picture.
    /// </summary>
    public Material PrepareGradeMaterial()
    {
        if ((finalCamera != null && finalCamera.isActiveAndEnabled) || !EnsureMaterial())
            return null;

        postMaterial.SetFloat(ExposureId, exposure);
        postMaterial.SetFloat(ContrastId, contrast);
        postMaterial.SetFloat(SaturationId, saturation);
        postMaterial.SetFloat(SharpenId, sharpen);
        postMaterial.SetFloat(EdgeAntiAliasingId,
            edgeAntiAliasing ? edgeAntiAliasingStrength : 0f);
        return postMaterial;
    }

    private void OnRenderImage(RenderTexture source, RenderTexture destination)
    {
        Material material = PrepareGradeMaterial();
        if (material == null)
        {
            Graphics.Blit(source, destination);
            return;
        }

        Graphics.Blit(source, destination, material, 0);
    }

    private bool EnsureMaterial()
    {
        if (postMaterial != null) return true;

        Shader shader = Resources.Load<Shader>(ShaderResourcePath);
        if (shader == null || !shader.isSupported)
        {
            if (!warnedMissingShader)
            {
                Debug.LogWarning("CS2 post-processing shader is missing or unsupported.", this);
                warnedMissingShader = true;
            }
            return false;
        }

        postMaterial = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
        return true;
    }

    private void OnDestroy()
    {
        if (postMaterial == null) return;
        if (Application.isPlaying) Destroy(postMaterial);
        else DestroyImmediate(postMaterial);
    }
}
