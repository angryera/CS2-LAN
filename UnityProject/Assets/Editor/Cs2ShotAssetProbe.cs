using System;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Verifies that the locally exported Source 2 shot assets are available by
/// the exact Resources paths used by Cs2ShotEffects at runtime.
/// Run with -executeMethod Cs2ShotAssetProbe.RunBatch.
/// </summary>
public static class Cs2ShotAssetProbe
{
    private const string ManifestPath = "Assets/Resources/Sounds/source-manifest.json";
    private const string ResourcesPrefix = "Assets/Resources/";

    private const string RifleFlashParticle = "particles/unified_weapon_fx/uweapon_muzflsh_ak47_primaryflash.vpcf_c";
    private const string RifleFlashAltParticle = "particles/unified_weapon_fx/uweapon_muzflsh_ak47_primaryflash_alt.vpcf_c";
    private const string RifleCompensatorParticle = "particles/unified_weapon_fx/uweapon_muzflsh_ak47_compensator_flash.vpcf_c";
    private const string RifleSmokeParticle = "particles/unified_weapon_fx/uweapon_muzflsh_gen_smoke.vpcf_c";
    private const string RifleTracerParticle = "particles/weapons/cs_weapon_fx/weapon_tracers_assrifle.vpcf_c";
    private const string SmgTracerParticle = "particles/weapons/cs_weapon_fx/weapon_tracers_smg.vpcf_c";
    private const string FireGasTexture = "materials/particle/fire_gas/fire_gas_batch_b_top.vtex_c";
    private const string WispyFlashTexture = "materials/particle/simulated/steam/wispy_steam_burst_b.vtex_c";
    private const string WispyBeamTexture = "materials/particle/simulated/steam/wispy_steam_set.vtex_c";
    private const string SmokeTexture = "materials/particle/smoke/smokeburst/smokeloop_i_0_sc_hardedge.vtex_c";
    private const string SparkTexture = "materials/effects/spark.vtex_c";
    private const string SparksTexture = "materials/particle/sparks/sparks.vtex_c";
    private const string SmgTracerTexture = "materials/particle/effects/bullet_tracer_seq.vtex_c";

    // Compiled particle definitions in the local CS2 pak01_dir.vpk name these
    // textures. Export-CS2ShotAssets.ps1 selects the listed sprite-sheet frames.
    // Keeping that provenance beside the probe makes a missing import actionable.
    private static readonly ParticleTextureSource[] ParticleTextures =
    {
        new ParticleTextureSource("ShotEffects/Muzzle/fire_gas", FireGasTexture, "seq0 frame18", RifleFlashParticle),
        new ParticleTextureSource("ShotEffects/Muzzle/fire_gas_1", FireGasTexture, "seq1 frame18", RifleFlashParticle),
        new ParticleTextureSource("ShotEffects/Muzzle/fire_gas_2", FireGasTexture, "seq2 frame18", RifleFlashParticle),
        new ParticleTextureSource("ShotEffects/Muzzle/fire_gas_3", FireGasTexture, "seq3 frame18", RifleFlashParticle),
        new ParticleTextureSource("ShotEffects/Muzzle/fire_gas_s0_p0", FireGasTexture, "seq0 frame20", RifleFlashParticle),
        new ParticleTextureSource("ShotEffects/Muzzle/fire_gas_s0_p1", FireGasTexture, "seq0 frame24", RifleFlashParticle),
        new ParticleTextureSource("ShotEffects/Muzzle/fire_gas_s0_p2", FireGasTexture, "seq0 frame27", RifleFlashParticle),
        new ParticleTextureSource("ShotEffects/Muzzle/fire_gas_s1_p0", FireGasTexture, "seq1 frame20", RifleFlashParticle),
        new ParticleTextureSource("ShotEffects/Muzzle/fire_gas_s1_p1", FireGasTexture, "seq1 frame24", RifleFlashParticle),
        new ParticleTextureSource("ShotEffects/Muzzle/fire_gas_s1_p2", FireGasTexture, "seq1 frame27", RifleFlashParticle),
        new ParticleTextureSource("ShotEffects/Muzzle/fire_gas_s2_p0", FireGasTexture, "seq2 frame20", RifleFlashParticle),
        new ParticleTextureSource("ShotEffects/Muzzle/fire_gas_s2_p1", FireGasTexture, "seq2 frame24", RifleFlashParticle),
        new ParticleTextureSource("ShotEffects/Muzzle/fire_gas_s2_p2", FireGasTexture, "seq2 frame27", RifleFlashParticle),
        new ParticleTextureSource("ShotEffects/Muzzle/fire_gas_s3_p0", FireGasTexture, "seq3 frame20", RifleFlashParticle),
        new ParticleTextureSource("ShotEffects/Muzzle/fire_gas_s3_p1", FireGasTexture, "seq3 frame24", RifleFlashParticle),
        new ParticleTextureSource("ShotEffects/Muzzle/fire_gas_s3_p2", FireGasTexture, "seq3 frame27", RifleFlashParticle),
        new ParticleTextureSource("ShotEffects/Muzzle/wispy_flash", WispyFlashTexture, "seq0 frame3", RifleFlashAltParticle),
        new ParticleTextureSource("ShotEffects/Muzzle/wispy_flash_1", WispyFlashTexture, "seq1 frame3", RifleFlashAltParticle),
        new ParticleTextureSource("ShotEffects/Muzzle/wispy_flash_2", WispyFlashTexture, "seq2 frame3", RifleFlashAltParticle),
        new ParticleTextureSource("ShotEffects/Muzzle/wispy_flash_3", WispyFlashTexture, "seq3 frame3", RifleFlashAltParticle),
        new ParticleTextureSource("ShotEffects/Muzzle/wispy_beam", WispyBeamTexture, "seq0 frame3", RifleCompensatorParticle),
        new ParticleTextureSource("ShotEffects/Muzzle/smoke", SmokeTexture, "seq0 frame3", RifleSmokeParticle),
        new ParticleTextureSource("ShotEffects/Tracers/spark", SparkTexture, "single frame", RifleTracerParticle),
        new ParticleTextureSource("ShotEffects/Tracers/sparks", SparksTexture, "seq4", RifleTracerParticle),
        new ParticleTextureSource("ShotEffects/Tracers/smg_bullet_seq", SmgTracerTexture, "single export", SmgTracerParticle)
    };

    [Serializable]
    private sealed class SoundManifest
    {
        public SoundEntry[] files;
    }

    [Serializable]
    private sealed class SoundEntry
    {
        public string source;
        public string unityPath;
        public string sha256;
    }

    private sealed class ParticleTextureSource
    {
        public readonly string ResourcePath;
        public readonly string SourceTexture;
        public readonly string SourceFrame;
        public readonly string SourceParticle;

        public ParticleTextureSource(string resourcePath, string sourceTexture,
            string sourceFrame, string sourceParticle)
        {
            ResourcePath = resourcePath;
            SourceTexture = sourceTexture;
            SourceFrame = sourceFrame;
            SourceParticle = sourceParticle;
        }
    }

    [MenuItem("Tools/CS2 Viewer/Probe Shot Assets")]
    public static void RunBatch()
    {
        try
        {
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            int soundCount = VerifySounds();
            int textureCount = VerifyTextures();
            Shader shader = Resources.Load<Shader>("Shaders/CS2ShotTextured");
            Require(shader != null && shader.name == "CS2/ShotTextured",
                "CS2/ShotTextured shader was not imported into Resources");
            Require(Shader.Find("CS2/ShotTextured") != null,
                "CS2/ShotTextured shader was not registered");

            Debug.Log("CS2 Viewer: shot asset probe passed: " + soundCount +
                " source sounds, " + textureCount + " Source 2 textures, and CS2/ShotTextured shader.");
            if (Application.isBatchMode) EditorApplication.Exit(0);
        }
        catch (Exception exception)
        {
            Debug.LogError("CS2 Viewer: shot asset probe failed: " + exception);
            if (Application.isBatchMode) EditorApplication.Exit(1);
            else throw;
        }
    }

    private static int VerifySounds()
    {
        TextAsset json = AssetDatabase.LoadAssetAtPath<TextAsset>(ManifestPath);
        Require(json != null, "source-manifest.json is missing or not imported");
        SoundManifest manifest = JsonUtility.FromJson<SoundManifest>(json.text);
        Require(manifest != null && manifest.files != null && manifest.files.Length > 0,
            "source-manifest.json contains no files");

        for (int i = 0; i < manifest.files.Length; i++)
        {
            SoundEntry entry = manifest.files[i];
            Require(entry != null && !string.IsNullOrEmpty(entry.source) &&
                !string.IsNullOrEmpty(entry.sha256), "incomplete sound manifest entry " + i);
            string path = entry.unityPath;
            Require(path != null && path.StartsWith(ResourcesPrefix, StringComparison.Ordinal) &&
                path.EndsWith(".wav", StringComparison.OrdinalIgnoreCase),
                "invalid sound manifest path at entry " + i + ": " + path);
            string resourcePath = path.Substring(ResourcesPrefix.Length, path.Length -
                ResourcesPrefix.Length - ".wav".Length);
            AudioClip clip = Resources.Load<AudioClip>(resourcePath);
            Require(clip != null && clip.samples > 0 && clip.frequency > 0 && clip.length > 0f,
                "audio could not be loaded from Resources/" + resourcePath);
        }
        return manifest.files.Length;
    }

    private static int VerifyTextures()
    {
        string[] decalGroups =
        {
            "concrete", "metal", "wood", "dirt", "sand", "glass", "brick", "plaster"
        };
        int[] decalCounts = { 5, 4, 4, 4, 4, 4, 3, 4 };
        int textureCount = 0;
        for (int group = 0; group < decalGroups.Length; group++)
        {
            for (int variant = 1; variant <= decalCounts[group]; variant++)
            {
                string resourcePath = "ShotEffects/Decals/" + decalGroups[group] + variant;
                Texture2D decal = Resources.Load<Texture2D>(resourcePath);
                Require(decal != null && decal.width > 0 && decal.height > 0,
                    "shot texture could not be loaded from Resources/" + resourcePath);
                Require(AssetDatabase.GetAssetPath(decal) == ResourcesPrefix + resourcePath + ".png",
                    "decal import path differs from Resources/" + resourcePath);
                textureCount++;
            }
        }
        string[] legacyPaths =
        {
            "ShotEffects/Muzzle/flash1",
            "ShotEffects/Muzzle/flash3",
            "ShotEffects/Tracers/bullet"
        };
        for (int i = 0; i < legacyPaths.Length; i++)
        {
            Texture2D texture = Resources.Load<Texture2D>(legacyPaths[i]);
            Require(texture != null && texture.width > 0 && texture.height > 0,
                "shot texture could not be loaded from Resources/" + legacyPaths[i]);
            textureCount++;
        }
        for (int i = 0; i < ParticleTextures.Length; i++)
        {
            ParticleTextureSource entry = ParticleTextures[i];
            Texture2D texture = Resources.Load<Texture2D>(entry.ResourcePath);
            string provenance = entry.SourceParticle + " -> " + entry.SourceTexture +
                " (" + entry.SourceFrame + ")";
            Require(texture != null && texture.width > 0 && texture.height > 0,
                "shot texture could not be loaded from Resources/" + entry.ResourcePath +
                "; CS2 source: " + provenance);
            Require(AssetDatabase.GetAssetPath(texture) == ResourcesPrefix + entry.ResourcePath + ".png",
                "shot texture import path differs from " + provenance + ": " +
                AssetDatabase.GetAssetPath(texture));
        }
        return textureCount + ParticleTextures.Length;
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
