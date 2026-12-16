using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 道具数值表（Resources/MSC/ItemStats.json，由 Assets/Editor/export_item.py 生成）。
/// 装备用来算武器攻击力/属性加成，杂项道具用来做掉落。
/// </summary>
public static class ItemCatalog
{
    public class ItemInfo
    {
        public int id;
        public string name;
        public string slot;
        public int pad, mad, pdd, str, dex, intStat, luk;
        /// <summary>移动速度加成（incSpeed，百分比）</summary>
        public int spd;
        /// <summary>跳跃力加成（incJump，百分比）</summary>
        public int jmp;
        public int reqLevel, reqJob, price, attackSpeed;
    }

    private static Dictionary<int, ItemInfo> items;
    private static List<ItemInfo> etcItems;
    /// <summary>经典打怪掉落用的杂项道具（4000000~4000099：蜗牛壳/蘑菇盖/树枝…）。</summary>
    private static List<ItemInfo> monsterDrops;
    /// <summary>DropTable.json：怪物 id → 道具 id（用 WZ 名字匹配出来的）。</summary>
    private static Dictionary<int, int> dropTable;
    private static List<ItemInfo> equipDrops;
    private static bool loaded;

    public static bool TryGet(int id, out ItemInfo info)
    {
        EnsureLoaded();
        return items.TryGetValue(id, out info);
    }

    public static string NameOf(int id)
    {
        ItemInfo info;
        return TryGet(id, out info) && !string.IsNullOrEmpty(info.name) ? info.name : null;
    }

    /// <summary>
    /// 某只怪掉什么：用怪物 id 做种子，在「价格上限」允许的杂项道具里稳定挑一个
    /// （原版掉落表在 Reward.wz，这次导出没有，先这么代替，保证同类怪掉的东西一致）。
    /// </summary>
    /// <summary>
    /// 某只怪掉什么：优先用 DropTable.json（按 WZ 名字匹配出来的真实对应），
    /// 没有就退回「等级 → 价格上限」的规则。
    /// </summary>
    public static ItemInfo DropForMob(int mobId, int mobLevel)
    {
        EnsureLoaded();
        int itemId;
        if (dropTable.TryGetValue(mobId, out itemId) && itemId > 0)
        {
            ItemInfo info;
            if (items.TryGetValue(itemId, out info)) return info;
        }
        return EtcForMob(mobId, mobLevel);
    }

    /// <summary>按需求等级挑一件能掉落的装备（换装用）。</summary>
    public static ItemInfo DropEquipment(int mobId, int mobLevel)
    {
        EnsureLoaded();
        if (equipDrops.Count == 0) return null;
        int maxReq = Mathf.Max(1, mobLevel) + 3;
        int hi = equipDrops.Count;
        int lo = 0;
        while (lo < hi)
        {
            int mid = (lo + hi) / 2;
            if (equipDrops[mid].reqLevel <= maxReq) lo = mid + 1;
            else hi = mid;
        }
        if (lo == 0) return null;

        // 挑到没有纸娃娃素材的会穿上隐形，所以这里逐个试几个（HasArt 只在掉落时查，很便宜）
        uint seed = unchecked((uint)mobId * 2246822519u);
        for (int attempt = 0; attempt < 6; attempt++)
        {
            var info = equipDrops[(int)((seed + (uint)attempt * 7919u) % (uint)lo)];
            if (HasArt(info.id)) return info;
        }
        return null;
    }

    public static ItemInfo EtcForMob(int mobId, int mobLevel)
    {
        EnsureLoaded();
        var pool = monsterDrops != null && monsterDrops.Count > 0 ? monsterDrops : etcItems;
        if (pool.Count == 0) return null;

        // 等级越高能掉的越贵（价格当稀有度用）
        int maxPrice = 5 + Mathf.Max(1, mobLevel) * 4;
        int hi = pool.Count;
        int lo = 0;
        while (lo < hi)
        {
            int mid = (lo + hi) / 2;
            if (pool[mid].price <= maxPrice) lo = mid + 1;
            else hi = mid;
        }
        int count = Mathf.Max(1, lo);
        // 取「能掉的最贵那一半」：便宜货留给低级怪，高级怪掉贵一点的
        int start = count / 2;
        int span = Mathf.Max(1, count - start);
        uint seed = unchecked((uint)mobId * 2654435761u);
        return pool[start + (int)(seed % (uint)span)];
    }

    private static void EnsureLoaded()
    {
        if (loaded) return;
        loaded = true;
        items = new Dictionary<int, ItemInfo>();
        etcItems = new List<ItemInfo>();
        monsterDrops = new List<ItemInfo>();
        equipDrops = new List<ItemInfo>();
        dropTable = new Dictionary<int, int>();

        var asset = Resources.Load<TextAsset>("MSC/ItemStats");
        if (asset == null)
        {
            Debug.LogWarning("[ItemCatalog] 缺少 Resources/MSC/ItemStats.json（先跑 export_item.py）");
            return;
        }

        var root = MiniJson.Parse(asset.text) as Dictionary<string, object>;
        if (root == null) return;
        object itemsRaw;
        if (!root.TryGetValue("items", out itemsRaw)) return;
        var table = itemsRaw as Dictionary<string, object>;
        if (table == null) return;

        foreach (var pair in table)
        {
            int id;
            if (!int.TryParse(pair.Key, out id)) continue;
            var node = pair.Value as Dictionary<string, object>;
            if (node == null) continue;

            var info = new ItemInfo
            {
                id = id,
                name = Str(node, "n"),
                slot = Str(node, "s"),
                pad = Num(node, "pad"),
                mad = Num(node, "mad"),
                pdd = Num(node, "pdd"),
                str = Num(node, "str"),
                dex = Num(node, "dex"),
                intStat = Num(node, "intStat"),
                luk = Num(node, "luk"),
                reqLevel = Num(node, "rl"),
                reqJob = Num(node, "rqJob"),
                price = Num(node, "price"),
                attackSpeed = Num(node, "as"),
                spd = Num(node, "spd"),
                jmp = Num(node, "jmp"),
            };
            items[id] = info;
            if (info.slot == "Etc" && info.price > 0)
            {
                etcItems.Add(info);
                if (id >= 4000000 && id < 4000100) monsterDrops.Add(info);
            }
            else if (IsEquipSlot(info.slot) &&
                     (info.pad > 0 || info.pdd > 0 || info.mad > 0 ||
                      info.spd > 0 || info.jmp > 0 ||
                      info.str > 0 || info.dex > 0 || info.intStat > 0 || info.luk > 0))
            {
                equipDrops.Add(info);
            }
        }

        // 价格升序：掉落按「怪物等级 → 可掉价格」二分
        etcItems.Sort((a, b) => a.price.CompareTo(b.price));
        monsterDrops.Sort((a, b) => a.price.CompareTo(b.price));
        equipDrops.Sort((a, b) => a.reqLevel.CompareTo(b.reqLevel));

        LoadDropTable();
    }

    /// <summary>这件装备有没有纸娃娃素材（缺帧或缺图集都会穿成隐形，这里一起挡掉）。</summary>
    public static bool HasArt(int itemId)
    {
        if (itemId <= 0) return false;
        var book = CharacterActionBook.Instance;
        if (book.Get(itemId, "stand1", 0) == null && book.Get(itemId, "stand2", 0) == null &&
            book.Get(itemId, "walk1", 0) == null && book.Get(itemId, "walk2", 0) == null) return false;

        ItemInfo info;
        if (TryGet(itemId, out info) && !string.IsNullOrEmpty(info.slot))
        {
            string path = "MSC/Character/" + info.slot + "/" + itemId.ToString("D8");
            if (Resources.Load<Texture2D>(path) == null) return false;
        }
        return true;
    }

    // 武器和饰品按子类型分组，保留所有职业及并列最高等级的款式。
    private static (int type, int job, int gender) Group(ItemInfo info)
    {
        int type = info.id / 10000;
        int gender = type == 104 || type == 106 ? info.id / 1000 % 10 : 0;
        return (type, info.reqJob, gender);
    }

    internal static IEnumerable<ItemInfo> TopEquipment()
    {
        EnsureLoaded();
        var levels = new Dictionary<(int, int, int), int>();
        foreach (var item in items.Values)
        {
            if (!IsEquipSlot(item.slot) || item.reqLevel <= 0) continue;
            var key = Group(item);
            if (!levels.TryGetValue(key, out int level) || item.reqLevel > level)
                levels[key] = item.reqLevel;
        }
        foreach (var item in items.Values)
            if (IsEquipSlot(item.slot) && levels.TryGetValue(Group(item), out int level) && item.reqLevel == level)
                yield return item;
    }

    private static bool IsEquipSlot(string slot)
    {
        if (string.IsNullOrEmpty(slot)) return false;
        return slot == "Weapon" || slot == "Cap" || slot == "Coat" || slot == "Longcoat" ||
               slot == "Pants" || slot == "Shoes" || slot == "Glove" || slot == "Shield" ||
               slot == "Cape" || slot == "Ring" || slot == "Accessory";
    }

    /// <summary>DropTable.json：{"drops":{"<mobId>":{"item":id,...}}}，用 WZ 名字匹配出来的。</summary>
    private static void LoadDropTable()
    {
        var asset = Resources.Load<TextAsset>("MSC/DropTable");
        if (asset == null) return;
        var root = MiniJson.Parse(asset.text) as Dictionary<string, object>;
        if (root == null) return;
        object dropsRaw;
        if (!root.TryGetValue("drops", out dropsRaw)) return;
        var drops = dropsRaw as Dictionary<string, object>;
        if (drops == null) return;

        foreach (var pair in drops)
        {
            int mobId;
            if (!int.TryParse(pair.Key, out mobId)) continue;
            var node = pair.Value as Dictionary<string, object>;
            if (node == null) continue;
            object itemRaw;
            if (!node.TryGetValue("item", out itemRaw)) continue;
            int itemId = itemRaw is long l ? (int)l : (itemRaw is double d ? Mathf.RoundToInt((float)d) : 0);
            if (itemId > 0) dropTable[mobId] = itemId;
        }
    }

    private static string Str(Dictionary<string, object> node, string key)
    {
        object v;
        return node.TryGetValue(key, out v) ? v as string : null;
    }

    private static int Num(Dictionary<string, object> node, string key)
    {
        object v;
        if (!node.TryGetValue(key, out v)) return 0;
        if (v is long l) return (int)l;
        if (v is double d) return Mathf.RoundToInt((float)d);
        return 0;
    }
}
