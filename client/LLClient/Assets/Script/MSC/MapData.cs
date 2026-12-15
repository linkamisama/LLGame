using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 横版地图数据（由 Assets/Editor/export_map.py 从 LLGame 的 Map/*.wzjson 导出）。
/// JSON 里保留 WZ 原始坐标（y 向下），Unity 侧统一换算成 y 向上：unityY = -wzY。
/// </summary>
[Serializable]
public class MapSpriteInfo
{
    public string file;
    public float w, h, px, py;
}

[Serializable]
public class MapBackInfo
{
    public int sp;
    public int front;   // 1 = 画在所有层前面
    public int type;    // 0 单张 / 1 横向平铺 / 2 纵向平铺 / 3 双向平铺 / 4+ 横向平铺（带视差）
    public int a;
    public float x, y, rx, ry, cx, cy;
}

[Serializable]
public class MapTileInfo
{
    public int sp;
    public int layer;
    public int zM;
    public float x, y;
}

[Serializable]
public class MapObjInfo
{
    public int sp;
    public int layer;
    public int z;
    public int zM;
    public float x, y;
}

[Serializable]
public class MapFootholdInfo
{
    public int id;
    public int prev;
    public int next;
    public int group;
    /// <summary>WZ 里的 layer（0~7）：决定角色/对象的前后关系。</summary>
    public int layer;
    public float x1, y1, x2, y2;
}

[Serializable]
public class MapPortalInfo
{
    public string pn;
    public int pt;
    public float x, y;
    /// <summary>目标地图 ID（0 = 脚本门 / 不可用）。</summary>
    public int tm;
    /// <summary>目标地图里的传送门名，空 = 目标图的出生点。</summary>
    public string tn;
    public string script;
    /// <summary>1 = 隐藏的传送门（只做落点，不显示）。</summary>
    public int h;
}

[Serializable]
public class MapLifeInfo
{
    public string type;   // "n" = NPC， "m" = 怪物
    public string id;
    public float x, y;
    public int f;
    /// <summary>怪物绑定的 foothold id；NPC 一般是 0。</summary>
    public int fh;
    public int hide;
    public float cy;
    public float rx0, rx1;
}

[Serializable]
public class MapLadderInfo
{
    public float x, y1, y2;
    /// <summary>1 = 梯子，0 = 绳子。</summary>
    public int l;
    public int uf;
}

[Serializable]
public class MapBoundsInfo
{
    public float left, right, top, bottom;
}

[Serializable]
public class MapInfoBlock
{
    public string bgm;
    public string mapMark;
    public int town;
    public int returnMap;
    public int swim;
    public int fly;
}

[Serializable]
public class MapSnapshot
{
    public int mapId;
    public string spriteDir;
    public MapInfoBlock info;
    public MapSpriteInfo[] sprites;
    public MapBackInfo[] backs;
    public MapTileInfo[] tiles;
    public MapObjInfo[] objs;
    public MapFootholdInfo[] footholds;
    public MapPortalInfo[] portals;
    public MapLifeInfo[] life;
    public MapLadderInfo[] ladders;
    public MapBoundsInfo bounds;
    public Vector2 spawn;
}

/// <summary>地图 JSON 读取 + 精灵缓存。</summary>
public class MapData
{
    public MapSnapshot Data { get; private set; }

    private readonly Dictionary<int, Sprite> sprites = new Dictionary<int, Sprite>();
    private readonly Dictionary<int, Texture2D> textures = new Dictionary<int, Texture2D>();

    public static MapData Load(int mapId)
    {
        var asset = Resources.Load<TextAsset>("MSC/Map/" + mapId);
        if (asset == null)
        {
            Debug.LogError("找不到地图数据 Resources/MSC/Map/" + mapId +
                           "（先跑 Assets/Editor/export_map.py）");
            return null;
        }
        var snapshot = JsonUtility.FromJson<MapSnapshot>(asset.text);
        if (snapshot == null || snapshot.sprites == null || snapshot.sprites.Length == 0)
        {
            Debug.LogError("地图 JSON 解析失败：" + mapId);
            return null;
        }
        return new MapData { Data = snapshot };
    }

    /// <summary>取第 sp 个精灵（整张 PNG 就是一个帧，Rect 用全图）。</summary>
    public Sprite GetSprite(int sp)
    {
        Sprite sprite;
        if (sprites.TryGetValue(sp, out sprite)) return sprite;
        if (sp < 0 || sp >= Data.sprites.Length)
        {
            sprites[sp] = null;
            return null;
        }

        var info = Data.sprites[sp];
        Texture2D tex;
        if (!textures.TryGetValue(sp, out tex) || tex == null)
        {
            tex = Resources.Load<Texture2D>(Data.spriteDir + "/" + info.file);
            if (tex == null)
            {
                Debug.LogWarning("缺少地图贴图 " + Data.spriteDir + "/" + info.file);
                sprites[sp] = null;
                return null;
            }
            tex.filterMode = FilterMode.Point;
            tex.wrapMode = TextureWrapMode.Clamp;
            textures[sp] = tex;

            // 导入设置如果缩过图（maxTextureSize 太小），Rect 会超出贴图导致雪花/不可见。
            if (tex.width != Mathf.RoundToInt(info.w) || tex.height != Mathf.RoundToInt(info.h))
            {
                Debug.LogWarning(string.Format(
                    "地图贴图尺寸与 JSON 不符：{0}/{1} 实际 {2}x{3}，期望 {4}x{5}（检查 MapTextureImporter 的 maxTextureSize）",
                    Data.spriteDir, info.file, tex.width, tex.height, info.w, info.h));
            }
            if (info.w <= 0f || info.h <= 0f)
            {
                Debug.LogWarning("地图精灵宽高为 0，跳过：" + Data.spriteDir + "/" + info.file);
                sprites[sp] = null;
                return null;
            }
        }

        // asset 的 px/py 就是 WZ origin 归一化（px = originX/w, py = 1 - originY/h），直接当 Sprite pivot 用。
        sprite = Sprite.Create(tex, new Rect(0f, 0f, info.w, info.h),
            new Vector2(info.px, info.py), 100f);
        sprite.hideFlags = HideFlags.DontSave;
        sprites[sp] = sprite;
        return sprite;
    }

    public bool TryGetSpriteInfo(int sp, out MapSpriteInfo info)
    {
        info = null;
        if (sp < 0 || sp >= Data.sprites.Length) return false;
        info = Data.sprites[sp];
        return true;
    }

    /// <summary>换图时释放本图缓存的 Sprite/Texture 引用（贴图本身由 Resources 管理）。</summary>
    public void Release()
    {
        foreach (var sprite in sprites.Values)
        {
            if (sprite != null) UnityEngine.Object.Destroy(sprite);
        }
        sprites.Clear();
        textures.Clear();
    }
}
