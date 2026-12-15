using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 传送点特效（MapHelper/portal/game/pv）。
/// pt = 2 的普通传送门在原版里是一根从地面升起的光柱（8 帧循环），
/// 这里只负责播放，位置/排序由 GameMapView.BuildPortals 决定。
///
/// 资源：Resources/MSC/Portal/pv.json + pv_0..7.png（export_portal.py 导出）。
/// 帧的 pivot 每帧不同（WZ 按包围盒裁过），必须用各自的 pivot 才能对齐同一个地面点。
/// </summary>
[DisallowMultipleComponent]
public class PortalEffect : MonoBehaviour
{
    private class Frame
    {
        public Sprite sprite;
        public float delay;
    }

    private static readonly Dictionary<string, List<Frame>> cache =
        new Dictionary<string, List<Frame>>();

    private List<Frame> frames;
    private SpriteRenderer sr;
    private int index;
    private float timer;

    public static PortalEffect Create(Transform parent, string effect, float wzX, float wzY,
        int sortingOrder)
    {
        var go = new GameObject("Portal_" + effect);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = new Vector3(
            wzX / GameMapView.PixelsPerUnit, -wzY / GameMapView.PixelsPerUnit, 0f);

        var sr = go.AddComponent<SpriteRenderer>();
        sr.sortingOrder = sortingOrder;

        var fx = go.AddComponent<PortalEffect>();
        fx.sr = sr;
        fx.frames = Load(effect);
        if (fx.frames == null || fx.frames.Count == 0)
        {
            Destroy(go);
            return null;
        }
        fx.Show(0);
        return fx;
    }

    private static List<Frame> Load(string effect)
    {
        List<Frame> list;
        if (cache.TryGetValue(effect, out list)) return list;

        var ta = Resources.Load<TextAsset>("MSC/Portal/" + effect);
        if (ta == null) return null;
        var root = MiniJson.Parse(ta.text) as Dictionary<string, object>;
        if (root == null) return null;

        float fallback = 0.12f;
        if (root.TryGetValue("defaultDelayMs", out var dv))
        {
            long ms = dv is long l ? l : (dv is double dd ? (long)dd : 0);
            if (ms > 0) fallback = ms / 1000f;
        }
        if (!root.TryGetValue("frames", out var fr) || !(fr is List<object> raw)) return null;

        list = new List<Frame>();
        foreach (var item in raw)
        {
            if (!(item is Dictionary<string, object> node)) continue;
            string file = node.TryGetValue("file", out var fv) ? fv as string : null;
            if (string.IsNullOrEmpty(file)) continue;

            var tex = Resources.Load<Texture2D>("MSC/Portal/" + file);
            if (tex == null) continue;
            tex.filterMode = FilterMode.Point;

            float w = Num(node, "w");
            float h = Num(node, "h");
            float px = Num(node, "px", 0.5f);
            float py = Num(node, "py", 0.5f);
            float delay = fallback;
            if (node.TryGetValue("delayMs", out var dm))
            {
                long dms = dm is long l ? l : (dm is double dd ? (long)dd : 0);
                if (dms > 0) delay = dms / 1000f;
            }

            var sprite = Sprite.Create(tex, new Rect(0f, 0f, w, h),
                new Vector2(px, py), GameMapView.PixelsPerUnit);
            sprite.hideFlags = HideFlags.DontSave;
            list.Add(new Frame { sprite = sprite, delay = delay });
        }

        cache[effect] = list;
        return list;
    }

    private void Show(int i)
    {
        index = i;
        if (sr != null && frames != null && frames.Count > 0)
            sr.sprite = frames[i].sprite;
    }

    private void Update()
    {
        if (frames == null || frames.Count <= 1) return;
        timer += Time.deltaTime;
        float delay = frames[index].delay;
        while (timer >= delay)
        {
            timer -= delay;
            Show((index + 1) % frames.Count);
            delay = frames[index].delay;
        }
    }

    private static float Num(Dictionary<string, object> node, string key, float fallback = 0f)
    {
        if (!node.TryGetValue(key, out var v)) return fallback;
        if (v is double d) return (float)d;
        if (v is long l) return l;
        return fallback;
    }
}
