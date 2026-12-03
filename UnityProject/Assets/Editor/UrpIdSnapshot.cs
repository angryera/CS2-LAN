using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Records glTF sub-asset file IDs before the URP import so a later reimport
/// can be checked against the scene's prefab modifications.
/// </summary>
public static class UrpIdSnapshot
{
    public static void Dump()
    {
        string assetPath = "Assets/Maps/de_dust2/parts/de_dust2_part_001.gltf";
        var text = new StringBuilder();
        int count = 0;
        foreach (Object asset in AssetDatabase.LoadAllAssetsAtPath(assetPath))
        {
            if (asset == null) continue;
            string guid;
            long localId;
            if (!AssetDatabase.TryGetGUIDAndLocalFileIdentifier(asset, out guid, out localId))
                continue;
            text.Append(asset.GetType().Name);
            text.Append('\t');
            text.Append(asset.name);
            text.Append('\t');
            text.Append(localId);
            text.Append('\n');
            count++;
        }

        string directory = Path.Combine(Directory.GetParent(Application.dataPath).FullName, "Logs");
        Directory.CreateDirectory(directory);
        string output = Path.Combine(directory, "urp-id-snapshot.txt");
        File.WriteAllText(output, text.ToString());
        Debug.Log("CS2 Viewer: snapshot " + count + " file ids from " + assetPath + " to " + output);
        EditorApplication.Exit(0);
    }
}
