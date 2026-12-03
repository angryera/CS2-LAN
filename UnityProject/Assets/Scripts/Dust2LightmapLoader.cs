using UnityEngine;
using UnityEngine.Rendering;

/// <summary>Restores Dust2's imported CS2 lightmap atlases when its scene loads.</summary>
[ExecuteAlways]
public sealed class Dust2LightmapLoader : MonoBehaviour
{
    [SerializeField] private Texture2D irradiance;
    [SerializeField] private Texture2D directionalIrradiance;
    [SerializeField] private Texture2D directLightShadows;

    public Texture2D Irradiance
    {
        get { return irradiance; }
        set { irradiance = value; }
    }

    public Texture2D DirectionalIrradiance
    {
        get { return directionalIrradiance; }
        set { directionalIrradiance = value; }
    }

    public Texture2D DirectLightShadows
    {
        get { return directLightShadows; }
        set { directLightShadows = value; }
    }

    private void OnEnable()
    {
        if (irradiance != null)
        {
            Apply();
        }
    }

    public int Apply()
    {
        if (irradiance == null)
        {
            return 0;
        }

        // Keep NonDirectional. CS2's directional_irradiance.png is not encoded
        // like Unity's lightmapDir; feeding it as CombinedDirectional crushed
        // bounce light and left overhangs / shaded walls nearly black.
        LightmapSettings.lightmapsMode = LightmapsMode.NonDirectional;
        LightmapSettings.lightmaps = new[]
        {
            new LightmapData
            {
                lightmapColor = irradiance,
                lightmapDir = null
            }
        };
        int assigned = 0;
        foreach (MeshRenderer renderer in GetComponentsInChildren<MeshRenderer>(true))
        {
            MeshFilter filter = renderer.GetComponent<MeshFilter>();
            Mesh mesh = filter == null ? null : filter.sharedMesh;
            if (mesh == null || mesh.vertexCount == 0 || renderer.sharedMaterial == null ||
                !mesh.HasVertexAttribute(VertexAttribute.TexCoord1))
            {
                continue;
            }

            renderer.lightmapIndex = 0;
            renderer.lightmapScaleOffset = new Vector4(1f, 1f, 0f, 0f);
            assigned++;
        }
        return assigned;
    }
}
