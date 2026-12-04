using UnityEditor;
using UnityEngine;

/// <summary>
/// 批量导入的贴图规则。鱼图、钓鱼序列帧都是脚本生成的文件，逐张手改导入设置不现实，
/// 这里统一在导入前设成 Sprite，避免出现"纹理而不是精灵"导致取不到图。
/// </summary>
public class FishTextureImporter : AssetPostprocessor
{
    void OnPreprocessTexture()
    {
        string path = assetPath.Replace('\\', '/');

        if (path.Contains("/Resources/Kuromi/Fishing/"))
        {
            TextureImporter seq = (TextureImporter)assetImporter;
            seq.textureType = TextureImporterType.Sprite;
            seq.spriteImportMode = SpriteImportMode.Single;
            seq.spritePixelsPerUnit = 100f;
            seq.alphaIsTransparency = true;
            seq.mipmapEnabled = false;
            seq.wrapMode = TextureWrapMode.Clamp;
            seq.filterMode = FilterMode.Bilinear;
            seq.maxTextureSize = 512;
            seq.textureCompression = TextureImporterCompression.CompressedHQ;
            seq.npotScale = TextureImporterNPOTScale.None;
            return;
        }

        if (!path.Contains("/Resources/FishUI/")) return;

        TextureImporter ti = (TextureImporter)assetImporter;
        ti.textureType = TextureImporterType.Sprite;
        ti.spriteImportMode = SpriteImportMode.Single;
        ti.spritePixelsPerUnit = 100f;
        ti.alphaIsTransparency = true;
        ti.mipmapEnabled = false;
        ti.wrapMode = TextureWrapMode.Clamp;
        ti.filterMode = FilterMode.Bilinear;
        ti.maxTextureSize = 256;
        ti.textureCompression = TextureImporterCompression.CompressedHQ;
    }
}
