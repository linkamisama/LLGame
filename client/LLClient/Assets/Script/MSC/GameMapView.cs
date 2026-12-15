using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 横版地图的可视部分（SpriteRenderer 版）：Back / Tile / Obj 铺成世界空间 Sprite，
/// 镜头用真正的正交相机跟随（不再靠移动 uGUI 根节点）。
///
/// 坐标系：JSON 是 WZ 坐标（y 向下、单位 = 地图像素），世界坐标 = (x/100, -y/100)，
/// 也就是 100 像素 = 1 世界单位，和纸娃娃图集的 PPU 一致。
///
/// 绘制顺序按原版「layer 决定前后」的规则，压进 Unity 的 16 位 sortingOrder
/// （**必须落在 -32768~32767**，超出会回绕，表现为一片东西消失/乱盖）：
///   back(front=0)   -2000 + i*10
///   obj(L)           L*4000 + z*2                （0 ~ 400）
///   tile(L)          L*4000 + 1000 - zM*2        （760 ~ 1000）
///   怪物/角色/NPC     L*4000 + 2000 - group       （1800 ~ 2000；怪物 -1，NPC +3）
///   drop            L*4000 + 2000 - group + 7
///   back(front=1)   30500 + i*10
///   伤害数字          31500
///
/// 同一 layer 内的顺序：obj → tile → 角色，所以角色踩在自己这层地面上、
/// 站在同层房子/草的前面；下一层的 obj/tile 才会盖住角色（和原版一致）。
/// </summary>
public class GameMapView : MonoBehaviour
{
    public const float PixelsPerUnit = 100f;
    private const int LayerSpan = 4000;

    /// <summary>同一 layer 内角色的基准 depth（再减 foothold 的 group）。</summary>
    public const int ActorOrderBase = 2000;
    /// <summary>伤害数字 / 升级字（最高一层）。</summary>
    public const int EffectOrder = 31500;
    private const int TileBand = 1000;
    private const int ObjBand = 0;
    private const int BackOrderBase = -2000;
    private const int FrontBackOrder = 30500;

    private Canvas playerCanvas;
    private int playerOrder = int.MinValue;

    public MapData Map { get; private set; }
    public FootholdMap Footholds { get; private set; }

    /// <summary>这次地图铺了多少个 Sprite（0 = 没铺出来，通常是贴图没导进来）。</summary>
    public int SpriteCount { get; private set; }

    public float CameraWzX { get; private set; }
    public float CameraWzY { get; private set; }
    public float Zoom = 1f;

    /// <summary>单张地图最多铺多少个 Sprite（防止平铺背景把内存撑爆）。</summary>
    public int MaxSprites = 8000;

    private readonly List<SpriteRenderer> parallaxSprites = new List<SpriteRenderer>();
    private readonly List<Vector3> parallaxBase = new List<Vector3>();
    private readonly List<Vector2> parallaxRate = new List<Vector2>();

    private Transform staticsRoot;
    private Transform actorsRoot;
    private bool limitLogged;

    private readonly List<MapActor> actors = new List<MapActor>();
    private readonly List<MapActor> npcs = new List<MapActor>();
    private readonly List<MesosDrop> drops = new List<MesosDrop>();
    private readonly List<ItemDrop> itemDrops = new List<ItemDrop>();
    private MapDamagePopup popups;

    /// <summary>地图里的 NPC / 怪物（战斗命中判定用）。</summary>
    public IReadOnlyList<MapActor> Actors => actors;

    /// <summary>怪被打死时触发（加经验用）。</summary>
    public System.Action<MapActor> onActorKilled;

    /// <summary>飘数字（伤害 / 金币 / 升级）。</summary>
    public void ShowText(Vector3 worldPos, string text, Color color)
    {
        if (popups == null) popups = MapDamagePopup.Create(transform);
        popups.Show(worldPos, text, color);
    }

    /// <summary>捡脚下的金币，返回捡到的总额（onCollected 会逐枚回调）。</summary>
    public int CollectMesos(Vector3 playerWorld, System.Action<int> onCollected)
    {
        return MesosDrop.CollectAll(drops, playerWorld, onCollected);
    }

    /// <summary>捡脚下的道具。</summary>
    public void CollectItems(Vector3 playerWorld, System.Action<ItemDrop> onCollected)
    {
        ItemDrop.CollectAll(itemDrops, playerWorld, onCollected);
    }

    public void ShowDamage(Vector3 worldPos, int amount, bool incoming = false)
    {
        if (popups == null) popups = MapDamagePopup.Create(transform);
        popups.Number(worldPos, amount, incoming);
    }

    public void ShowHits(Vector3 point, int[] lines)
    {
        if (popups == null) popups = MapDamagePopup.Create(transform);
        popups.StartCoroutine(popups.ShowLines(point, lines));
    }

    public void ShowContact(MapleCharacterRenderer doll, int damage)
    {
        if (doll == null) return;
        ShowDamage(doll.transform.position + Vector3.up * 0.85f, damage, true);
        doll.FlashHit();
    }

    private void HandleActorKilled(MapActor actor)
    {
        if (actor == null) return;
        int level = Mathf.Max(1, actor.MobLevel);
        // 原版 drop depth：29999 + (layer*3000-group)*10，跟着怪物所在的 foothold 走
        int dropOrder = ActorOrderAt(actor.MapX, actor.MapY, 7);

        // 掉金币：按怪物等级估（原版掉落表在 Reward.wz，这次没导出）
        int amount = Mathf.Max(1, Mathf.RoundToInt(level * 2.2f + Random.Range(0, level + 2)));
        var drop = MesosDrop.Create(transform, actor.transform.position, amount, dropOrder);
        drops.Add(drop);

        // 掉道具：35% 概率，用 DropTable.json（按 WZ 名字匹配出来的真实掉落）
        if (Random.value < 0.35f)
        {
            var info = ItemCatalog.DropForMob(MobIdOf(actor), level);
            if (info != null)
            {
                var itemDrop = ItemDrop.Create(transform,
                    actor.transform.position + new Vector3(0.25f, 0.1f, 0f),
                    info.id, info.name, dropOrder);
                itemDrops.Add(itemDrop);
            }
        }

        // 6% 概率掉装备（给背包/换装用）
        if (Random.value < 0.06f)
        {
            var gear = ItemCatalog.DropEquipment(MobIdOf(actor), level);
            if (gear != null)
            {
                var gearDrop = ItemDrop.Create(transform,
                    actor.transform.position + new Vector3(-0.25f, 0.12f, 0f),
                    gear.id, gear.name, dropOrder);
                itemDrops.Add(gearDrop);
            }
        }

        if (onActorKilled != null) onActorKilled(actor);
    }

    /// <summary>怪物 id 转成整数（掉落表用怪物 id 做种子）。</summary>
    private static int MobIdOf(MapActor actor)
    {
        int id;
        return int.TryParse(actor.actorId, out id) ? id : 0;
    }

    /// <summary>找脚边最近的 NPC（对话用）。</summary>
    public MapActor FindNpcNear(float wzX, float wzY, float radius)
    {
        MapActor best = null;
        float bestDistance = radius;
        for (int i = 0; i < npcs.Count; i++)
        {
            var npc = npcs[i];
            if (npc == null) continue;
            float dx = npc.MapX - wzX;
            float dy = npc.MapY - wzY;
            float d = Mathf.Sqrt(dx * dx + dy * dy);
            if (d < bestDistance)
            {
                bestDistance = d;
                best = npc;
            }
        }
        return best;
    }

    // ------------------------------------------------------------------
    // 构建
    // ------------------------------------------------------------------
    public void Build(MapData data)
    {
        Map = data;
        Footholds = new FootholdMap(data.Data.footholds);

        staticsRoot = new GameObject("Statics").transform;
        staticsRoot.SetParent(transform, false);
        actorsRoot = new GameObject("Actors").transform;
        actorsRoot.SetParent(transform, false);

        BuildBacks(false);
        BuildTiles();
        BuildObjs(false);
        BuildObjs(true);
        BuildBacks(true);
        BuildLife();
        BuildPortals();
    }

    /// <summary>
    /// 传送点特效：原版只给普通传送门（pt=2）画 pv 光柱，出生点/脚本门不画。
    /// 排序压在角色下面（-100），这样人踩在传送点上时脚在光柱前面。
    /// </summary>
    private void BuildPortals()
    {
        if (Map.Data.portals == null) return;
        foreach (var p in Map.Data.portals)
        {
            if (p == null || p.pt != 2 || p.h == 1) continue;
            PortalEffect.Create(staticsRoot, "pv", p.x, p.y, ActorOrderAt(p.x, p.y, -100));
        }
    }

    /// <summary>把角色的世界空间 Canvas 交给地图，换 grounded foothold 时更新 depth。</summary>
    public void BindPlayerCanvas(Canvas canvas)
    {
        playerCanvas = canvas;
        playerOrder = int.MinValue;
    }

    /// <summary>角色站到哪条 foothold，就按它的 layer/group 排到对应深度（原版行为）。</summary>
    public void SetPlayerSegment(FootholdMap.Segment seg)
    {
        if (playerCanvas == null) return;
        int order = ActorOrder(seg, 0);
        if (order == playerOrder) return;
        playerOrder = order;
        playerCanvas.sortingOrder = order;
    }

    /// <summary>原版角色 depth：layer*4000 + 2000 - group；bias：怪物 -1 / NPC +3 / drop +7。</summary>
    public static int ActorOrder(FootholdMap.Segment seg, int bias)
    {
        int layer = Mathf.Clamp(seg.layer, 0, 7);
        int group = Mathf.Clamp(seg.group, 0, 200);
        return layer * LayerSpan + ActorOrderBase - group + bias;
    }

    /// <summary>按 WZ 坐标找脚下的 foothold，算 actor 的 depth（NPC/掉落没有 fh 时用）。</summary>
    public int ActorOrderAt(float wzX, float wzY, int bias, int fallbackLayer = 0)
    {
        FootholdMap.Segment seg;
        if (Footholds != null && Footholds.FindNear(wzX, -wzY, 80f, 400f, out seg))
            return ActorOrder(seg, bias);
        return Mathf.Clamp(fallbackLayer, 0, 7) * LayerSpan + ActorOrderBase + bias;
    }

    /// <summary>拆掉当前地图（换图用）。</summary>
    public void Clear()
    {
        for (int i = transform.childCount - 1; i >= 0; i--)
        {
            var child = transform.GetChild(i).gameObject;
            child.SetActive(false);
            Destroy(child);
        }
        parallaxSprites.Clear();
        parallaxBase.Clear();
        parallaxRate.Clear();
        actors.Clear();
        npcs.Clear();
        drops.Clear();
        itemDrops.Clear();
        popups = null;
        SpriteCount = 0;
        limitLogged = false;
    }

    private void BuildTiles()
    {
        // 用下标排序：同 (layer,zM) 的地表块保持 WZ 里的原始顺序。
        // List.Sort 不稳定，直接排结构会把 618 块地面打乱，接缝处就会出现「后画的盖住先画的」。
        var order = new List<int>(Map.Data.tiles.Length);
        for (int i = 0; i < Map.Data.tiles.Length; i++) order.Add(i);
        order.Sort((ia, ib) =>
        {
            var a = Map.Data.tiles[ia];
            var b = Map.Data.tiles[ib];
            int c = a.layer.CompareTo(b.layer);
            if (c != 0) return c;
            c = a.zM.CompareTo(b.zM);
            if (c != 0) return c;
            return ia.CompareTo(ib);
        });
        foreach (var i in order)
        {
            var t = Map.Data.tiles[i];
            AddSprite(t.sp, t.x, t.y, TileOrder(t.layer, t.zM), 255f);
        }
    }

    private void BuildObjs(bool inFront)
    {
        // 同样的稳定性处理：同 (layer,z,zM) 的 obj 保持 WZ 原始顺序
        var order = new List<int>(Map.Data.objs.Length);
        for (int i = 0; i < Map.Data.objs.Length; i++)
        {
            // 原版 obj.z 是相对角色的深度：z ≤ 3 在角色后面（房屋），z > 3 在前面（前景树）
            if ((Map.Data.objs[i].z > 3) == inFront) order.Add(i);
        }
        order.Sort((ia, ib) =>
        {
            var a = Map.Data.objs[ia];
            var b = Map.Data.objs[ib];
            int c = a.layer.CompareTo(b.layer);
            if (c != 0) return c;
            c = a.z.CompareTo(b.z);
            if (c != 0) return c;
            c = a.zM.CompareTo(b.zM);
            if (c != 0) return c;
            return ia.CompareTo(ib);
        });
        foreach (var i in order)
        {
            var o = Map.Data.objs[i];
            // layer 决定和角色的前后：layer*3000 + z*10（z 只排同一 layer 内的对象）。
            int orderValue = ObjBand + Mathf.Clamp(Mathf.RoundToInt(o.layer), 0, 7) * LayerSpan +
                             Mathf.Clamp(Mathf.RoundToInt(o.z), 0, 200) * 2;
            AddSprite(o.sp, o.x, o.y, orderValue, 255f);
        }
    }

    /// <summary>
    /// 地表 depth：layer*4000 + 1000 - zM*2。
    /// 同一 layer 里 tile 在 obj 之上、角色之下；zM 越大越靠后（原版是负权）。
    /// </summary>
    private static int TileOrder(int layer, int zM)
    {
        return Mathf.Clamp(layer, 0, 7) * LayerSpan + TileBand -
               Mathf.Clamp(zM, 0, 200) * 2;
    }

    private void BuildBacks(bool front)
    {
        var bounds = Map.Data.bounds;
        int index = 0;
        foreach (var b in Map.Data.backs)
        {
            index++;
            if ((b.front == 1) != front) continue;
            Sprite sprite;
            MapSpriteInfo info;
            if (!TrySprite(b.sp, out sprite, out info)) continue;

            int order = (front ? FrontBackOrder : BackOrderBase) + index * 10;
            // type: 0 单张 / 1 横向平铺 / 2 纵向平铺 / 3 双向平铺 / 4+ 横向平铺（带视差）
            bool tileX = b.type == 1 || b.type >= 4;
            bool tileY = b.type == 2 || b.type == 3;
            float w = Mathf.Max(1f, info.w);
            float h = Mathf.Max(1f, info.h);
            int fromX = 0, toX = 0, fromY = 0, toY = 0;
            if (tileX)
            {
                fromX = Mathf.FloorToInt((bounds.left - w - b.x) / w);
                toX = Mathf.CeilToInt((bounds.right + w - b.x) / w);
            }
            if (tileY)
            {
                fromY = Mathf.FloorToInt((bounds.top - h - b.y) / h);
                toY = Mathf.CeilToInt((bounds.bottom + h - b.y) / h);
            }

            for (int ix = fromX; ix <= toX; ix++)
            {
                for (int iy = fromY; iy <= toY; iy++)
                {
                    var sr = AddSprite(b.sp, b.x + ix * w, b.y + iy * h, order, b.a);
                    if (sr == null) return;
                    if (b.rx != 0f || b.ry != 0f)
                    {
                        parallaxSprites.Add(sr);
                        parallaxBase.Add(sr.transform.position);
                        parallaxRate.Add(new Vector2(b.rx / 100f, b.ry / 100f));
                    }
                }
            }
        }
    }

    /// <summary>地图里的 NPC / 怪物。</summary>
    private void BuildLife()
    {
        if (Map.Data.life == null) return;
        foreach (var life in Map.Data.life)
        {
            if (life == null || string.IsNullOrEmpty(life.id)) continue;
            if (life.hide == 1) continue;

            float wzY = life.y;
            float placeX = life.x;
            FootholdMap.Segment orderSeg = default(FootholdMap.Segment);
            bool hasOrderSeg = false;
            // 怪物落在自己绑定的 foothold 上（原版就是 fh 决定站在哪条线）
            if (life.type == "m" && life.fh != 0)
            {
                if (Footholds.TryGet(life.fh, out orderSeg))
                {
                    placeX = Mathf.Clamp(life.x, orderSeg.minX, orderSeg.maxX);
                    wzY = -orderSeg.YAt(placeX);
                    hasOrderSeg = true;
                }
            }
            // NPC 没有 fh：找脚下最近的 foothold 决定前后层级
            if (!hasOrderSeg)
                hasOrderSeg = Footholds.FindNear(placeX, -wzY, 80f, 400f, out orderSeg);

            string kind = life.type == "m" ? "Mob" : "Npc";
            // 原版 depth：怪物 29991、角色 29992、NPC 29995（同一 layer/group）
            int order = hasOrderSeg
                ? ActorOrder(orderSeg, kind == "Mob" ? -1 : 3)
                : ActorOrderBase + (kind == "Mob" ? -1 : 3);
            var actor = MapActor.Create(actorsRoot, kind, life.id, "stand", order, 1f);
            actor.transform.localPosition = new Vector3(placeX / PixelsPerUnit, -wzY / PixelsPerUnit, 0f);
            actor.SetHome();
            // WZ life/f：0 = 原图朝向（朝左），1 = 镜像（朝右）
            actor.SetFacing(life.f != 0);
            if (kind == "Mob")
            {
                actor.onKilled = HandleActorKilled;
                actors.Add(actor);
                if (life.rx1 > life.rx0 + 8f)
                    actor.EnablePatrol(Footholds, life.rx0, life.rx1, 55f);
            }
            else
            {
                npcs.Add(actor);
            }
        }
    }

    private SpriteRenderer AddSprite(int sp, float wzX, float wzY, int order, float alpha)
    {
        if (SpriteCount >= MaxSprites)
        {
            if (!limitLogged)
            {
                limitLogged = true;
                Debug.LogWarning("[GameMap] 已铺满 " + MaxSprites + " 个 Sprite，剩余元素跳过");
            }
            return null;
        }
        Sprite sprite;
        MapSpriteInfo info;
        if (!TrySprite(sp, out sprite, out info)) return null;

        SpriteCount++;
        var go = new GameObject("s");
        go.transform.SetParent(staticsRoot, false);
        go.transform.localPosition = new Vector3(wzX / PixelsPerUnit, -wzY / PixelsPerUnit, 0f);
        var sr = go.AddComponent<SpriteRenderer>();
        sr.sprite = sprite;
        sr.sortingOrder = order;
        if (alpha < 255f)
            sr.color = new Color(1f, 1f, 1f, Mathf.Clamp01(alpha / 255f));
        return sr;
    }

    private bool TrySprite(int sp, out Sprite sprite, out MapSpriteInfo info)
    {
        sprite = Map.GetSprite(sp);
        Map.TryGetSpriteInfo(sp, out info);
        return sprite != null && info != null;
    }

    // ------------------------------------------------------------------
    // 镜头 / 视差 / 查询
    // ------------------------------------------------------------------
    /// <summary>把镜头中心挪到 WZ 坐标 (wzX, wzY)（y 向下）。</summary>
    public void SetCamera(float wzX, float wzY)
    {
        CameraWzX = wzX;
        CameraWzY = wzY;

        float camX = wzX / PixelsPerUnit;
        float camY = -wzY / PixelsPerUnit;
        for (int i = 0; i < parallaxSprites.Count; i++)
        {
            var sr = parallaxSprites[i];
            if (sr == null) continue;
            var b = parallaxBase[i];
            var r = parallaxRate[i];
            sr.transform.position = new Vector3(b.x - camX * r.x, b.y + camY * r.y, b.z);
        }
    }

    public void SetZoom(float zoom)
    {
        Zoom = Mathf.Clamp(zoom, 0.4f, 3f);
    }

    /// <summary>找到脚边最近的传送门（用于「↑ 进入」提示）。</summary>
    public MapPortalInfo FindPortalNear(float wzX, float wzY, float radius)
    {
        if (Map.Data.portals == null) return null;
        MapPortalInfo best = null;
        float bestDistance = radius;
        foreach (var p in Map.Data.portals)
        {
            if (p == null) continue;
            if (!IsUsablePortal(p)) continue;      // 没有目标地图的（脚本门 / 出生点）不给用
            float dx = p.x - wzX;
            float dy = p.y - wzY;
            float d = Mathf.Sqrt(dx * dx + dy * dy);
            if (d < bestDistance)
            {
                bestDistance = d;
                best = p;
            }
        }
        return best;
    }

    /// <summary>能不能真的传送：必须有合法目标地图（999999999 是原版的「无目标」占位）。</summary>
    public static bool IsUsablePortal(MapPortalInfo portal)
    {
        return portal != null && portal.tm > 0 && portal.tm < 900000000;
    }

    public MapPortalInfo FindPortal(string name)
    {
        if (Map.Data.portals == null) return null;
        foreach (var p in Map.Data.portals)
        {
            if (p != null && p.pn == name) return p;
        }
        return null;
    }

    // WZ 坐标向下递增。uf 表示顶部能否通往平台，悬空绳索也允许跳起抓住。
    public bool TryFindLadder(float wzX, float feetWzY, float radiusX, bool up, bool grounded, out MapLadderInfo ladder)
    {
        ladder = null;
        if (Map.Data.ladders == null) return false;
        float bestX = radiusX;
        foreach (var l in Map.Data.ladders)
        {
            if (l == null) continue;
            float top = Mathf.Min(l.y1, l.y2);
            float bottom = Mathf.Max(l.y1, l.y2);
            float d = Mathf.Abs(l.x - wzX);
            if (d > bestX || bottom <= top) continue;
            if (up)
            {
                if (feetWzY <= top + 3f || feetWzY > bottom + (grounded ? 70f : 45f)) continue;
            }
            else
            {
                if (feetWzY < top - 12f || feetWzY >= bottom - 3f) continue;
                if (grounded && l.uf == 0 && feetWzY <= top + 3f) continue;
            }
            bestX = d;
            ladder = l;
        }
        return ladder != null;
    }
}
