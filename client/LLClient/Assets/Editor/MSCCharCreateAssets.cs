using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 将 Resources/MSC/Character 下 PNG 设为 Sprite（轴心脚底 0.5,1）。
/// 资源文件可由 LLGame/Extracted 拷贝到 Resources/MSC。
/// </summary>
public static class MSCCharCreateAssets
{
    private const string ResRoot = "Assets/Resources/MSC";
    private const string NewCharUiPath = ResRoot + "/UI/NewChar";

    [MenuItem("LLGame/Import MSC CharCreate Assets")]
    public static void Import()
    {
        string jsonSrc = "d:/LLClient/LLGame/Extracted/Assets/WzAssets/Json/Etc/MakeCharInfo.json";
        string jsonDst = Path.Combine(Application.dataPath, "Resources/MSC/MakeCharInfo.json");
        Directory.CreateDirectory(Path.GetDirectoryName(jsonDst) ?? "");
        if (File.Exists(jsonSrc))
            File.Copy(jsonSrc, jsonDst, true);

        ConfigureSpritesUnder(ResRoot + "/Character");
        ConfigureUiSpritesUnder(NewCharUiPath);
        AssetDatabase.Refresh();
        Debug.Log("[MSCCharCreateAssets] 已处理创角 Sprite 导入设置");
    }

    /// <summary>创角界面框体/按钮贴图：保留双线性过滤，避免像素风边框出现锯齿。</summary>
    private static void ConfigureUiSpritesUnder(string assetsFolder)
    {
        if (!AssetDatabase.IsValidFolder(assetsFolder)) return;
        string[] guids = AssetDatabase.FindAssets("t:Texture2D", new[] { assetsFolder });
        foreach (string guid in guids)
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            var ti = AssetImporter.GetAtPath(path) as TextureImporter;
            if (ti == null) continue;
            ti.textureType = TextureImporterType.Sprite;
            ti.spriteImportMode = SpriteImportMode.Single;
            ti.alphaIsTransparency = true;
            ti.mipmapEnabled = false;
            ti.textureCompression = TextureImporterCompression.Uncompressed;
            ti.spritePivot = new Vector2(0.5f, 0.5f);
            ti.filterMode = FilterMode.Bilinear;
            ti.SaveAndReimport();
        }
    }

    private static void ConfigureSpritesUnder(string assetsFolder)
    {
        if (!AssetDatabase.IsValidFolder(assetsFolder)) return;
        string[] guids = AssetDatabase.FindAssets("t:Texture2D", new[] { assetsFolder });
        foreach (string guid in guids)
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            var ti = AssetImporter.GetAtPath(path) as TextureImporter;
            if (ti == null) continue;
            ti.textureType = TextureImporterType.Sprite;
            ti.spriteImportMode = SpriteImportMode.Single;
            ti.alphaIsTransparency = true;
            ti.mipmapEnabled = false;
            ti.textureCompression = TextureImporterCompression.Uncompressed;
            ti.spritePivot = new Vector2(0.5f, 1f);
            ti.isReadable = true;
            ti.filterMode = FilterMode.Point;
            ti.SaveAndReimport();
        }
    }
}