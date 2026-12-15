using UnityEditor;
using UnityEngine;

/// <summary>
/// Resources/MSC/Map 下的地图贴图是 export_map.py 从 WZ 图集裁出来的帧，
/// 必须按「无压缩 + 点采样 + 不生成 mipmap + 不缩放」导入，否则像素会糊、取图会错位。
/// </summary>
public class MapTextureImporter : AssetPostprocessor
{
    void OnPreprocessTexture()
    {
        string path = assetPath.Replace('\\', '/');
        if (!path.Contains("/Resources/MSC/Map/") &&
            !path.Contains("/Resources/MSC/ItemIcon/") &&
            !path.Contains("/Resources/MSC/Portal/")) return;

        TextureImporter ti = (TextureImporter)assetImporter;
        ti.textureType = TextureImporterType.Sprite;
        ti.spriteImportMode = SpriteImportMode.Single;
        ti.spritePixelsPerUnit = 100f;
        ti.alphaIsTransparency = true;
        ti.mipmapEnabled = false;
        ti.wrapMode = TextureWrapMode.Clamp;
        ti.filterMode = FilterMode.Point;
        ti.textureCompression = TextureImporterCompression.Uncompressed;
        ti.npotScale = TextureImporterNPOTScale.None;
        ti.maxTextureSize = 4096;
    }
}
