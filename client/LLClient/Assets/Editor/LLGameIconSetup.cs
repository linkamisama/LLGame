using UnityEditor;
using UnityEngine;

/// <summary>把库洛米头部图标写进 Windows 独立包的 Player 设置。</summary>
public static class LLGameIconSetup
{
    static readonly int[] Sizes = { 16, 32, 48, 64, 128, 256, 512, 1024 };

    public static bool Apply()
    {
        Texture2D[] icons = new Texture2D[Sizes.Length];
        for (int i = 0; i < Sizes.Length; i++)
        {
            string path = "Assets/Icons/AppIcon_" + Sizes[i] + ".png";
            Texture2D tex = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if (tex == null)
            {
                Debug.LogError("[LLGameIcon] 缺少图标: " + path);
                return false;
            }
            icons[i] = tex;
        }

#pragma warning disable CS0618
        PlayerSettings.SetIconsForTargetGroup(BuildTargetGroup.Standalone, icons);
#pragma warning restore CS0618
        AssetDatabase.SaveAssets();
        Debug.Log("[LLGameIcon] 已设置 " + icons.Length + " 个 Standalone 图标");
        return true;
    }
}
