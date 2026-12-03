using System;
using UnityEditor;
using UnityEngine;

/// <summary>Imports the official Dust2 irradiance atlas without UV wrapping.</summary>
public sealed class MapLightmapImporter : AssetPostprocessor
{
    private void OnPreprocessTexture()
    {
        if (!assetPath.Equals("Assets/Lightmaps/de_dust2_irradiance.exr",
                StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var importer = (TextureImporter)assetImporter;
        importer.textureType = TextureImporterType.Lightmap;
        importer.maxTextureSize = 8192;
        importer.mipmapEnabled = false;
        importer.textureCompression = TextureImporterCompression.CompressedHQ;
        importer.wrapMode = TextureWrapMode.Clamp;
        importer.sRGBTexture = true;
    }
}
