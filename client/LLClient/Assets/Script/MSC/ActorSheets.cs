using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>NPC / 怪物 JSON 里的一帧（两种格式字段一致，Npc 没有 delayMs）。</summary>
[Serializable]
public class ActorFrameInfo
{
    public string path;
    public string page;
    public float x, y, w, h, px, py;
    public int delayMs;
}

/// <summary>NPC / 怪物图集描述（export_npc.py / export_mob.py 的产物）。</summary>
[Serializable]
public class ActorSheet
{
    public int mobId;
    public int npcId;
    public int defaultDelayMs;
    public int maxHp;
    public int contactAttack;
    public int level;
    public int exp;
    public ActorFrameInfo[] frames;
}

/// <summary>
/// NPC / 怪物图集加载与精灵缓存。
/// kind = "Npc" / "Mob"，资源路径 Resources/MSC/{kind}/{id}.json + {id}_{page}.png。
/// </summary>
public static class ActorSheets
{
    private static readonly Dictionary<string, ActorSheet> sheets = new Dictionary<string, ActorSheet>();
    private static readonly Dictionary<string, Texture2D> textures = new Dictionary<string, Texture2D>();
    private static readonly Dictionary<string, Sprite> sprites = new Dictionary<string, Sprite>();

    public static ActorSheet Load(string kind, string id)
    {
        if (string.IsNullOrEmpty(kind) || string.IsNullOrEmpty(id)) return null;
        string key = kind + "/" + id;
        ActorSheet sheet;
        if (sheets.TryGetValue(key, out sheet)) return sheet;

        var asset = Resources.Load<TextAsset>("MSC/" + kind + "/" + id);
        if (asset == null)
        {
            // 没导出的 NPC/怪物先跳过，不要每帧重试打日志
            sheets[key] = null;
            return null;
        }
        sheet = JsonUtility.FromJson<ActorSheet>(asset.text);
        sheets[key] = sheet;
        return sheet;
    }

    /// <summary>取某一帧的 Sprite（帧的 rect 是图集内左下原点坐标，pivot 用 px/py）。</summary>
    public static Sprite GetSprite(string kind, string id, ActorFrameInfo frame)
    {
        if (frame == null) return null;
        string key = kind + "/" + id + "/" + frame.path;
        Sprite sprite;
        if (sprites.TryGetValue(key, out sprite)) return sprite;

        string texKey = kind + "/" + id + "/" + frame.page;
        Texture2D tex;
        if (!textures.TryGetValue(texKey, out tex) || tex == null)
        {
            // page 形如 "0100100_0.png" → Resources/MSC/Mob/0100100_0
            string pageName = frame.page;
            int dot = pageName.LastIndexOf('.');
            if (dot > 0) pageName = pageName.Substring(0, dot);
            tex = Resources.Load<Texture2D>("MSC/" + kind + "/" + pageName);
            if (tex == null)
            {
                sprites[key] = null;
                return null;
            }
            tex.filterMode = FilterMode.Point;
            tex.wrapMode = TextureWrapMode.Clamp;
            textures[texKey] = tex;
        }

        // 防御：JSON 里如果有脏帧（宽高为 0 / 超出图集），Sprite.Create 会抛异常把整张地图搞崩
        if (frame.w <= 0f || frame.h <= 0f ||
            frame.x < 0f || frame.y < 0f ||
            frame.x + frame.w > tex.width + 0.5f || frame.y + frame.h > tex.height + 0.5f)
        {
            Debug.LogWarning(string.Format(
                "[ActorSheets] 帧越界，跳过：{0}/{1} {2} rect({3},{4},{5},{6}) tex {7}x{8}",
                kind, id, frame.path, frame.x, frame.y, frame.w, frame.h, tex.width, tex.height));
            sprites[key] = null;
            return null;
        }

        sprite = Sprite.Create(tex, new Rect(frame.x, frame.y, frame.w, frame.h),
            new Vector2(frame.px, frame.py), 100f);
        sprite.hideFlags = HideFlags.DontSave;
        sprites[key] = sprite;
        return sprite;
    }

    /// <summary>按动作名分组（"stand/0" → "stand"）。</summary>
    public static Dictionary<string, List<ActorFrameInfo>> Group(ActorSheet sheet)
    {
        var groups = new Dictionary<string, List<ActorFrameInfo>>();
        if (sheet == null || sheet.frames == null) return groups;
        foreach (var f in sheet.frames)
        {
            if (string.IsNullOrEmpty(f.path)) continue;
            int slash = f.path.IndexOf('/');
            string action = slash > 0 ? f.path.Substring(0, slash) : f.path;
            List<ActorFrameInfo> list;
            if (!groups.TryGetValue(action, out list))
            {
                list = new List<ActorFrameInfo>();
                groups[action] = list;
            }
            list.Add(f);
        }
        return groups;
    }
}
