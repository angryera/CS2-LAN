using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

public static class BuildViewer
{
    private const string MainMenuScenePath = "Assets/Scenes/MainMenu.unity";
    private static readonly string[] MapSceneNames =
    {
        "fy_2000", "de_dust2", "de_inferno", "de_nuke", "training_range"
    };

    [MenuItem("Tools/CS2 Viewer/Build Windows Viewer")]
    public static void BuildWindowsViewer()
    {
        if (!File.Exists(Path.Combine(Application.dataPath, "Scenes", "MainMenu.unity")))
        {
            throw new InvalidOperationException("Required main menu scene is missing: " + MainMenuScenePath +
                ". Run Tools > CS2 Viewer > Rebuild Main Menu before building.");
        }
        string[] scenes = new[] { MainMenuScenePath }
            .Concat(MapSceneNames.Select(name => "Assets/Scenes/" + name + ".unity"))
            .ToArray();
        foreach (string scenePath in scenes)
        {
            if (!EditorBuildSettings.scenes.Any(scene =>
                scene.enabled && string.Equals(scene.path, scenePath, StringComparison.Ordinal)))
            {
                string instruction = scenePath == MainMenuScenePath
                    ? ". Run Tools > CS2 Viewer > Rebuild Main Menu before building." : string.Empty;
                throw new InvalidOperationException("Required scene is not enabled in Build Settings: " + scenePath + instruction);
            }
        }

        string output = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "Build", "CS2.exe"));
        string[] args = Environment.GetCommandLineArgs();
        int outputIndex = Array.IndexOf(args, "-viewerBuildOutput");
        if (outputIndex >= 0)
        {
            if (outputIndex + 1 >= args.Length)
                throw new ArgumentException("-viewerBuildOutput requires a file path.");
            output = Path.GetFullPath(args[outputIndex + 1]);
        }
        Directory.CreateDirectory(Path.GetDirectoryName(output));

        // Blend weights live in TEXCOORD_2 (from Tools/Restore-CS2LayerBlendUVs.py).
        // Reimport after restore, then re-apply CS2/LayeredSurface for layer mixes.
        // Script-only rebuilds can reuse the already imported map parts.
        if (!args.Contains("-viewerSkipMapReimport")) ReimportMapParts();
        LayeredSurfaceAssigner.ApplyAll();

        BuildReport report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
        {
            scenes = scenes,
            locationPathName = output,
            target = BuildTarget.StandaloneWindows64,
            options = BuildOptions.None
        });
        if (report.summary.result != BuildResult.Succeeded)
        {
            throw new InvalidOperationException("Viewer build failed: " + report.summary.result + ". See the Unity Editor log.");
        }

        Debug.Log("CS2 Viewer: Built Windows viewer at " + output);
    }

    private static void ReimportMapParts()
    {
        int count = 0;
        foreach (string map in MapSceneNames)
        {
            string parts = Path.Combine(Application.dataPath, "Maps", map, "parts");
            if (!Directory.Exists(parts))
            {
                continue;
            }

            foreach (string file in Directory.GetFiles(parts, "*.gltf"))
            {
                string assetPath = "Assets/Maps/" + map + "/parts/" + Path.GetFileName(file);
                AssetDatabase.ImportAsset(assetPath,
                    ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
                count++;
            }
        }

        AssetDatabase.SaveAssets();
        Debug.Log("CS2 Viewer: reimported " + count + " map glTF parts before player build.");
    }
}
