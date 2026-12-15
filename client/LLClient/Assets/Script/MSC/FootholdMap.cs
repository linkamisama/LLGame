using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Foothold（原版的可站立线）碰撞表。
/// WZ 里 y 向下，这里统一换算成 Unity 的 y 向上（unityY = -wzY）。
///
/// 用法：角色脚底从 fromY 下落到 toY 时用 <see cref="FindLanding"/> 找落点；
/// 站在线上移动时用 <see cref="TryStep"/> 沿 next / prev 走到相邻线段。
/// </summary>
public class FootholdMap
{
    public struct Segment
    {
        public int id;
        public int prev;
        public int next;
        public int group;
        /// <summary>WZ 的 layer（0~7），角色深度 = 29992 + (layer*3000 - group)*10。</summary>
        public int layer;
        public float x1, y1, x2, y2;
        public float minX, maxX;

        public bool Vertical => Mathf.Abs(x2 - x1) < 0.001f;
        public float Width => Mathf.Abs(x2 - x1);

        public float YAt(float x)
        {
            if (Vertical || Mathf.Abs(x2 - x1) < 0.001f) return Mathf.Max(y1, y2);
            float t = Mathf.Clamp01((x - x1) / (x2 - x1));
            return y1 + (y2 - y1) * t;
        }

        public bool Contains(float x, float tolerance = 1.5f)
        {
            return x >= minX - tolerance && x <= maxX + tolerance;
        }
    }

    public Segment[] Segments { get; private set; }

    private readonly Dictionary<int, int> indexById = new Dictionary<int, int>();

    public FootholdMap(MapFootholdInfo[] raw)
    {
        var list = new List<Segment>();
        if (raw != null)
        {
            foreach (var f in raw)
            {
                if (f == null) continue;
                var s = new Segment
                {
                    id = f.id,
                    prev = f.prev,
                    next = f.next,
                    group = f.group,
                    layer = f.layer,
                    x1 = f.x1,
                    y1 = -f.y1,
                    x2 = f.x2,
                    y2 = -f.y2,
                };
                s.minX = Mathf.Min(s.x1, s.x2);
                s.maxX = Mathf.Max(s.x1, s.x2);
                list.Add(s);
            }
        }
        Segments = list.ToArray();
        for (int i = 0; i < Segments.Length; i++)
        {
            if (!indexById.ContainsKey(Segments[i].id))
                indexById.Add(Segments[i].id, i);
        }
    }

    public bool TryGet(int id, out Segment segment)
    {
        int i;
        if (indexById.TryGetValue(id, out i))
        {
            segment = Segments[i];
            return true;
        }
        segment = default(Segment);
        return false;
    }

    /// <summary>下落时找落点：在 [toY, fromY] 这段高度里被穿过的最高那条线。</summary>
    public bool FindLanding(float x, float fromY, float toY, out Segment hit)
    {
        hit = default(Segment);
        bool found = false;
        float best = float.NegativeInfinity;
        for (int i = 0; i < Segments.Length; i++)
        {
            var s = Segments[i];
            if (s.Vertical) continue;
            if (!s.Contains(x)) continue;
            float y = s.YAt(x);
            if (y > fromY + 0.5f || y < toY - 0.5f) continue;
            if (y > best)
            {
                best = y;
                hit = s;
                found = true;
            }
        }
        return found;
    }

    /// <summary>
    /// 找脚下最近的一条线（出生/换图落地用）：只接受脚底下方 maxDrop 以内、
    /// 或者刚好在脚边（+6px）的线。这样传送门稍微悬空一点也只会往下落到地面，
    /// 不会被吸到头顶的平台上（原版落地就是往下站）。
    /// </summary>
    public bool FindBelow(float x, float feetY, float maxDrop, out Segment hit)
    {
        hit = default(Segment);
        bool found = false;
        float best = float.NegativeInfinity;
        for (int i = 0; i < Segments.Length; i++)
        {
            var s = Segments[i];
            if (s.Vertical || !s.Contains(x)) continue;
            float y = s.YAt(x);
            if (y > feetY + 6f) continue;            // 在脚上面：不要
            if (y < feetY - maxDrop) continue;       // 太深：不要
            if (y > best)            {
                best = y;
                hit = s;
                found = true;
            }
        }
        return found;
    }

    /// <summary>
    /// 在脚底附近找一条可以站住的线（出生/被击退后复位用）。
    /// 取**离脚底最近**的一条：原来取"最高的一条"，出生点正好在平台下方时会被抬到头顶的平台上。
    /// 距离相同优先取脚下的（出生要站在地面上）。
    /// </summary>
    public bool FindUnderFoot(float x, float feetY, float tolerance, out Segment hit)
    {
        hit = default(Segment);
        bool found = false;
        float bestDistance = float.MaxValue;
        float bestY = 0f;
        for (int i = 0; i < Segments.Length; i++)
        {
            var s = Segments[i];
            if (s.Vertical || !s.Contains(x)) continue;
            float y = s.YAt(x);
            if (y > feetY + tolerance || y < feetY - tolerance * 4f) continue;
            float distance = Mathf.Abs(y - feetY);
            if (distance < bestDistance - 0.01f ||
                (Mathf.Abs(distance - bestDistance) <= 0.01f && y < bestY))
            {
                bestDistance = distance;
                bestY = y;
                hit = s;
                found = true;
            }
        }
        return found;
    }

    /// <summary>
    /// 在 (x, y) 附近找一条可站立的线（梯子顶部/底部下车用）：
    /// x 需要落在线段范围内（允许 dxTol），高度差在 dyTol 以内，取最近的一条。
    /// </summary>
    public bool FindNear(float x, float y, float dxTol, float dyTol, out Segment hit)
    {
        hit = default(Segment);
        bool found = false;
        float best = float.MaxValue;
        for (int i = 0; i < Segments.Length; i++)
        {
            var s = Segments[i];
            if (s.Vertical) continue;
            if (x < s.minX - dxTol || x > s.maxX + dxTol) continue;
            float clampedX = Mathf.Clamp(x, s.minX, s.maxX);
            float sy = s.YAt(clampedX);
            float d = Mathf.Abs(sy - y);
            if (d > dyTol) continue;
            if (d < best)
            {
                best = d;
                hit = s;
                found = true;
            }
        }
        return found;
    }

    /// <summary>
    /// 沿 foothold 走一步：当前线放不下 x 时，用 next / prev 接到相邻线。
    /// 竖直段（台阶立面 / 平台侧墙）不站人，只是跨过去接到它的 next / prev。
    /// 走不通（到头了）返回 false，并把 x 夹在当前线段范围内。
    /// </summary>
    public bool TryStep(ref Segment current, float x, ref float clampedX)
    {
        if (current.Contains(x))
        {
            clampedX = x;
            return true;
        }

        bool forward = x > current.maxX;
        int guard = 0;
        var s = current;
        while (!s.Contains(x) && guard++ < 64)
        {
            int neighbourId = forward ? s.next : s.prev;
            Segment neighbour;
            if (neighbourId == 0 || !TryGet(neighbourId, out neighbour))
            {
                clampedX = forward ? current.maxX : current.minX;
                return false;
            }
            if (neighbour.Vertical)
            {
                // 台阶竖段：直接落到它另一头的横段上
                int beyondId = forward ? neighbour.next : neighbour.prev;
                Segment beyond;
                if (beyondId == 0 || !TryGet(beyondId, out beyond) || beyond.Vertical)
                {
                    clampedX = forward ? current.maxX : current.minX;
                    return false;
                }
                s = beyond;
            }
            else
            {
                s = neighbour;
            }
            forward = x > s.maxX;
        }

        if (s.Contains(x))
        {
            clampedX = x;
            current = s;
            return true;
        }

        clampedX = forward ? current.maxX : current.minX;
        return false;
    }

    /// <summary>
    /// 找脚下可以站住的线（原版就是每帧「看脚底下是哪条 foothold」）。
    /// 取离脚底最近的一条，距离相同优先当前那条，避免在接缝处来回抖。
    /// </summary>
    public bool FindGroundAt(float x, float feetY, float tolerance, int preferId, out Segment hit)
    {
        hit = default(Segment);
        bool found = false;
        float bestDistance = float.MaxValue;
        for (int i = 0; i < Segments.Length; i++)
        {
            var s = Segments[i];
            if (s.Vertical || !s.Contains(x)) continue;
            float y = s.YAt(x);
            float d = Mathf.Abs(y - feetY);
            if (d > tolerance) continue;
            bool better = d < bestDistance - 0.01f ||
                          (Mathf.Abs(d - bestDistance) <= 0.01f && s.id == preferId);
            if (better)
            {
                bestDistance = d;
                hit = s;
                found = true;
            }
        }
        return found;
    }

    /// <summary>
    /// 原版 MapleStory 里 foothold **不是碰撞体**：它只是"可以站的线"，
    /// 横向没有任何阻挡（人物穿插平台侧面是正常的，2D 分层游戏不靠物理碰撞）。
    /// 能挡人的只有地图边界和"脚下没线就往下掉"。
    /// 所以这里恒返回 false，保留方法只是为了让调用点语义清楚。
    /// </summary>
    public bool BlocksHorizontal(float fromX, float toX, float feetY, float height)
    {
        return false;
    }
}
