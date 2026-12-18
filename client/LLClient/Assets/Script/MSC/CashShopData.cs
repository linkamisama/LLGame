using System;
using System.Collections.Generic;
using UnityEngine;

[Serializable]
public sealed class CashShopData
{
    [Serializable]
    public sealed class Stage
    {
        public float left, right, floor, spawn, ladder, top;
    }

    [Serializable]
    public sealed class Product
    {
        public int id, price, x, y, w, h, page;
        public string name, slot;
        public int Slot => GameMapBootstrap.SlotOf(slot);

        public Texture2D Atlas => Resources.Load<Texture2D>(MakeCharCatalog.SpriteResourcePath(slot, id) + (page == 0 ? "" : "_" + page));
    }

    public Stage stage;
    public Product[] products;
    private Dictionary<int, Product> byId;
    private static CashShopData instance;

    public static CashShopData Load()
    {
        if (instance != null) return instance;
        var asset = Resources.Load<TextAsset>("MSC/CashShop");
        if (asset == null) return null;
        var data = JsonUtility.FromJson<CashShopData>(asset.text);
        if (data == null || data.stage == null || data.products == null) return null;
        data.byId = new Dictionary<int, Product>();
        foreach (var item in data.products)
            if (item.Slot >= 0) data.byId[item.id] = item;
        instance = data;
        return data;
    }

    public Product Find(int id)
    {
        byId.TryGetValue(id, out var item);
        return item;
    }
}

// 点装只参与绘制。GetSlot 仍返回实际装备，战斗和角色协议不读取衣柜。
[Serializable]
public sealed class CashWardrobe
{
    [SerializeField] private List<int> owned = new List<int>();
    [SerializeField] private int[] worn = new int[MapleCharacterRenderer.SlotCount];
    [NonSerialized] private string saveKey;

    public static CashWardrobe Load(string account)
    {
        if (string.IsNullOrEmpty(account)) return new CashWardrobe();
        string key = "LLGame.Wardrobe." + account;
        var result = new CashWardrobe();
        string json = PlayerPrefs.GetString(key, "");
        if (!string.IsNullOrEmpty(json))
        {
            try
            {
                var saved = JsonUtility.FromJson<CashWardrobe>(json);
                var data = CashShopData.Load();
                if (data != null && saved != null && saved.owned != null && saved.worn != null)
                {
                    foreach (int id in saved.owned)
                        if (data.Find(id) != null && !result.Owns(id)) result.owned.Add(id);
                    foreach (int id in saved.worn)
                        if (result.Owns(id)) result.Wear(data.Find(id));
                }
            }
            catch (ArgumentException e) { Debug.LogWarning("无法读取本地衣柜：" + e.Message); }
        }
        result.saveKey = key;
        return result;
    }

    public bool Owns(int id) => owned.Contains(id);
    public bool Wearing(CashShopData.Product item) => worn[item.Slot] == item.id;

    public void HideSalonAccessories()
    {
        worn[MapleCharacterRenderer.SlotCap] = worn[MapleCharacterRenderer.SlotWeapon] = 0;
    }

    public CashWardrobe Preview()
    {
        return new CashWardrobe { worn = (int[])worn.Clone() };
    }

    public void Wear(CashShopData.Product item)
    {
        int slot = item.Slot;
        if (slot == MapleCharacterRenderer.SlotLongcoat)
            worn[MapleCharacterRenderer.SlotCoat] = worn[MapleCharacterRenderer.SlotPants] = 0;
        if (slot == MapleCharacterRenderer.SlotCoat || slot == MapleCharacterRenderer.SlotPants)
            worn[MapleCharacterRenderer.SlotLongcoat] = 0;
        worn[slot] = item.id;
    }

    public int VisibleSlot(MapleCharacterLook look, int slot)
    {
        if (worn[slot] != 0) return worn[slot];
        bool separates = worn[MapleCharacterRenderer.SlotCoat] != 0 || worn[MapleCharacterRenderer.SlotPants] != 0;
        if (slot == MapleCharacterRenderer.SlotLongcoat && separates) return 0;
        if ((slot == MapleCharacterRenderer.SlotCoat || slot == MapleCharacterRenderer.SlotPants) &&
            worn[MapleCharacterRenderer.SlotLongcoat] != 0) return 0;
        return look.GetSlot(slot);
    }

    public void BuyAndWear(CashShopData.Product item)
    {
        if (!Owns(item.id)) owned.Add(item.id);
        Wear(item);
        Save();
    }

    // 沙龙只移除正在显示的点装发型，保留所有权和其他点装。
    public void RevealHair()
    {
        if (worn[MapleCharacterRenderer.SlotHair] == 0) return;
        worn[MapleCharacterRenderer.SlotHair] = 0;
        Save();
    }

    public void TakeOff(CashShopData.Product item)
    {
        if (!Wearing(item)) return;
        worn[item.Slot] = 0;
        Save();
    }

    public void ApplyOutfit(CashWardrobe preview)
    {
        foreach (int id in preview.worn)
            if (id != 0 && !Owns(id)) owned.Add(id);
        Array.Copy(preview.worn, worn, worn.Length);
        Save();
    }

    public int NewItems(CashWardrobe preview)
    {
        int count = 0;
        foreach (int id in preview.worn)
            if (id != 0 && !Owns(id)) count++;
        return count;
    }

    private void Save()
    {
        if (string.IsNullOrEmpty(saveKey)) return;
        PlayerPrefs.SetString(saveKey, JsonUtility.ToJson(this));
        PlayerPrefs.Save();
    }
}
