using UnityEngine;

internal static class MesosDrop
{
    private static readonly Sprite[][] animations = new Sprite[4][];

    public static Sprite[] Frames(int amount)
    {
        int kind = amount < 50 ? 0 : amount < 100 ? 1 : amount < 1000 ? 2 : 3;
        if (animations[kind] != null) return animations[kind];
        // Special/0900 的第三组只包含 0、2、3，导出时已按数字排序并压紧。
        var frames = new Sprite[kind == 2 ? 3 : 4];
        for (int i = 0; i < frames.Length; ++i)
            frames[i] = ItemDrop.LoadIcon("Coin" + kind + "_" + i);
        return animations[kind] = frames;
    }
}
