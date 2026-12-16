using System;
using System.Collections.Generic;
using UnityEngine;
using static MapleCharacterRenderer;

/// <summary>地图背包。普通装备与点装分开，换装、拾取和 GM 发放共用同一份数量。</summary>
internal sealed class MapInventory
{
    [Serializable]
    private class Snapshot
    {
        public int[] worn;
        public int mesos;
        public List<int> ids = new List<int>();
        public List<int> counts = new List<int>();
    }

    private readonly PlayerStats stats;
    private readonly string key;
    public MapleCharacterLook Look { get; }

    public MapInventory(PlayerStats player, MapleCharacterLook look, string saveKey)
    {
        stats = player;
        key = saveKey;
        Look = look;
        Restore();
        stats.ApplyEquipment(Look);
    }

    private void Restore()
    {
        stats.ClearInventory();
        if (string.IsNullOrEmpty(key)) return;
        stats.mesos = 0;
        if (!PlayerPrefs.HasKey(key)) return;
        Snapshot data;
        try { data = JsonUtility.FromJson<Snapshot>(PlayerPrefs.GetString(key)); }
        catch (ArgumentException) { Debug.LogWarning("背包存档解析失败"); return; }
        if (data?.worn == null || data.worn.Length != SlotCount || data.ids == null ||
            data.counts == null || data.ids.Count != data.counts.Count) return;
        stats.mesos = Mathf.Max(0, data.mesos);
        for (int i = 0; i < data.ids.Count; ++i)
            if (data.ids[i] > 0 && data.counts[i] > 0)
                stats.AddItem(data.ids[i], ItemCatalog.NameOf(data.ids[i]), data.counts[i]);
        // 外观的脸和发型始终取角色资料，零表示这个部位已主动卸下。
        for (int slot = SlotCoat; slot < SlotCount; ++slot)
        {
            int id = data.worn[slot];
            if (id == 0 || SlotFor(id) == slot) Look.SetSlot(slot, id);
        }
    }

    public void Save()
    {
        if (string.IsNullOrEmpty(key)) return;
        var data = new Snapshot { worn = new int[SlotCount], mesos = stats.mesos };
        for (int slot = SlotCoat; slot < SlotCount; ++slot) data.worn[slot] = Look.GetSlot(slot);
        foreach (var pair in stats.Items)
        {
            data.ids.Add(pair.Key);
            data.counts.Add(pair.Value);
        }
        PlayerPrefs.SetString(key, JsonUtility.ToJson(data));
    }

    public static int SlotFor(int id)
    {
        return ItemCatalog.TryGet(id, out var info) ? GameMapBootstrap.SlotOf(info.slot) : -1;
    }

    public static string Name(int id)
    {
        string name = ItemCatalog.NameOf(id);
        if (!string.IsNullOrEmpty(name)) return name;
        return (SlotFor(id) == SlotRing ? "戒指 #" : "道具 #") + id;
    }

    public string GrantTopEquipment()
    {
        int added = 0, total = 0;
        foreach (var item in ItemCatalog.TopEquipment())
        {
            total++;
            if (stats.CountOf(item.id) > 0 || Look.GetSlot(GameMapBootstrap.SlotOf(item.slot)) == item.id) continue;
            stats.AddItem(item.id, Name(item.id));
            added++;
        }
        if (added > 0)
        {
            Save();
            PlayerPrefs.Save();
        }
        if (total == 0) return "满级装备表加载失败";
        return "已补齐 " + added + " 件，共 " + total + " 件满级装备。按 I 查看，等级不足可点一键满级";
    }

    private static bool UsesBothHands(int id)
    {
        int type = id / 10000;
        return type == 138 || type >= 140 && type <= 149;
    }

    private void ReturnToBag(int slot)
    {
        int old = Look.GetSlot(slot);
        if (old <= 0) return;
        Look.SetSlot(slot, 0);
        stats.AddItem(old, Name(old));
    }

    // 只有通过全部检查后才扣除物品，同步退回占用冲突部位的旧装备。
    public bool Change(int id, bool remove, out string message)
    {
        int slot = SlotFor(id);
        message = "这个道具不能穿戴";
        if (slot < SlotCoat || !ItemCatalog.TryGet(id, out var info)) return false;
        if (remove)
        {
            if (Look.GetSlot(slot) != id) return false;
            ReturnToBag(slot);
            message = "已卸下 " + Name(id);
        }
        else
        {
            if (Look.GetSlot(slot) == id) { message = "已穿戴同款装备"; return false; }
            if (info.reqLevel > stats.level) { message = "需要达到 " + info.reqLevel + " 级"; return false; }
            if (slot != SlotRing && slot != SlotAccessory && !ItemCatalog.HasArt(id))
            {
                message = "缺少角色外观素材";
                return false;
            }
            if (!stats.RemoveItem(id)) { message = "背包中没有这件装备"; return false; }
            ReturnToBag(slot);
            if (slot == SlotLongcoat) { ReturnToBag(SlotCoat); ReturnToBag(SlotPants); }
            if (slot == SlotCoat || slot == SlotPants) ReturnToBag(SlotLongcoat);
            if (slot == SlotWeapon && UsesBothHands(id)) ReturnToBag(SlotShield);
            if (slot == SlotShield && UsesBothHands(Look.weaponId)) ReturnToBag(SlotWeapon);
            Look.SetSlot(slot, id);
            message = "已穿戴 " + Name(id);
            if (Look.wardrobe != null && Look.wardrobe.VisibleSlot(Look, slot) != id)
                message += "（时装覆盖外观）";
        }
        stats.ApplyEquipment(Look);
        Save();
        PlayerPrefs.Save();
        return true;
    }
}
