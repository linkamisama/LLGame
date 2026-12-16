using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 道具数值表（Resources/MSC/ItemStats.json，由 Assets/Editor/export_item.py 生成）。
/// 装备用来算武器攻击力/属性加成，杂项道具用来做掉落。
/// </summary>
public static class ItemCatalog
{
    [System.Serializable]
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
    [System.Serializable]
    private class Rewards
    {
        public int mob;
        public int[] materials, consumables, equipment;
    }

    [System.Serializable]
    private class DropTable
    {
        public float materialChance, consumableChance, equipmentChance;
        public Rewards[] drops;
        public ItemInfo[] extra;
    }

    private static DropTable table;
    private static readonly Dictionary<int, Rewards> rewards = new Dictionary<int, Rewards>();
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

    // 只在怪物图鉴列出的候选中抽取；图鉴首项为该怪物的代表材料。
    public static IEnumerable<int> RollDrops(int mobId)
    {
        EnsureLoaded();
        if (!rewards.TryGetValue(mobId, out var pool)) yield break;
        int material = Roll(pool.materials, table.materialChance, true);
        int consume = Roll(pool.consumables, table.consumableChance);
        int equip = Roll(pool.equipment, table.equipmentChance);
        if (material > 0) yield return material;
        if (consume > 0) yield return consume;
        if (equip > 0 && HasArt(equip)) yield return equip;
    }

    private static int Roll(int[] pool, float chance, bool preferFirst = false)
    {
        if (pool == null || pool.Length == 0 || Random.value >= chance) return 0;
        if (preferFirst && Random.value < 0.8f) return pool[0];
        return pool[Random.Range(0, pool.Length)];
    }

    private static void EnsureLoaded()
    {
        if (loaded) return;
        loaded = true;
        items = new Dictionary<int, ItemInfo>();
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
        }
        LoadDropTable();
    }

    /// <summary>这件装备有没有纸娃娃素材（缺帧或缺图集都会穿成隐形，这里一起挡掉）。</summary>
    public static bool HasArt(int itemId)
    {
        if (itemId <= 0) return false;
        var book = CharacterActionBook.Instance;
        if (book.Get(itemId, "stand1", 0) == null && book.Get(itemId, "stand2", 0) == null &&
            book.Get(itemId, "walk1", 0) == null && book.Get(itemId, "walk2", 0) == null)
        {
            // 拳套和指套有仅在攻击时显示的款式。
            int type = itemId / 10000;
            string attack = type == 147 ? "swingO1" : type == 148 ? "swingT2" : null;
            if (attack == null || book.Get(itemId, attack, 0) == null) return false;
        }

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

    private static void LoadDropTable()
    {
        var asset = Resources.Load<TextAsset>("MSC/DropTable");
        if (asset == null) return;
        table = JsonUtility.FromJson<DropTable>(asset.text);
        if (table?.drops == null) return;
        foreach (var pool in table.drops) rewards[pool.mob] = pool;
        if (table.extra != null)
            foreach (var info in table.extra) items[info.id] = info;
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
