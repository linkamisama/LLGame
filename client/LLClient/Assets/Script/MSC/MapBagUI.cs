using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 背包 / 装备面板（I 键开关）。
/// 左边列「身上装备」，右边列「背包道具」；点背包里的装备就能换上，数值立刻重算。
///
/// 装备数据来自 ItemCatalog（ItemStats.json），图标来自 Resources/MSC/ItemIcon/&lt;id&gt;.png
/// （export_item_icon.py 导出的）。
/// </summary>
public class MapBagUI : MonoBehaviour
{
    private const int EquipRows = 11;
    private const int BagRows = 12;
    private const float RowHeight = 26f;
    private const float PanelWidth = 520f;
    private const float PanelHeight = 400f;

    private static readonly int[] Slots =
    {
        MapleCharacterRenderer.SlotWeapon, MapleCharacterRenderer.SlotCap,
        MapleCharacterRenderer.SlotCoat, MapleCharacterRenderer.SlotLongcoat,
        MapleCharacterRenderer.SlotPants, MapleCharacterRenderer.SlotShoes,
        MapleCharacterRenderer.SlotGlove, MapleCharacterRenderer.SlotShield,
        MapleCharacterRenderer.SlotCape, MapleCharacterRenderer.SlotAccessory,
        MapleCharacterRenderer.SlotRing,
    };

    private static readonly string[] SlotNames =
    { "武器", "帽子", "上衣", "套服", "裤子", "鞋", "手套", "盾", "披风", "饰品", "戒指" };

    private GameObject panel;
    private Text[] equipTexts;
    private Text[] bagTexts;
    private Image[] bagIcons;
    private Button[] bagButtons;

    private PlayerStats stats;
    private MapleCharacterLook look;
    private System.Action<int> onEquip;
    private readonly List<int> bagOrder = new List<int>();

    public bool IsOpen => panel != null && panel.activeSelf;

    public void Build(RectTransform canvas, Font font, PlayerStats playerStats, MapleCharacterLook characterLook,
        System.Action<int> onEquipItem, System.Action openCloset)
    {
        stats = playerStats;
        look = characterLook;
        onEquip = onEquipItem;

        panel = new GameObject("BagPanel", typeof(RectTransform), typeof(Image));
        panel.transform.SetParent(canvas, false);
        var rt = panel.GetComponent<RectTransform>();
        rt.anchorMin = rt.anchorMax = new Vector2(1f, 1f);
        rt.pivot = new Vector2(1f, 1f);
        rt.anchoredPosition = new Vector2(-14f, -96f);
        rt.sizeDelta = new Vector2(PanelWidth, PanelHeight);
        panel.GetComponent<Image>().color = new Color(0.02f, 0.03f, 0.05f, 0.86f);

        MakeText(panel.transform, "Title", font, 17, TextAnchor.MiddleLeft,
            new Vector2(16f, -28f), new Vector2(PanelWidth - 32f, 24f)).text = "装备 / 背包（I 关闭）";

        var closet = MapCashShop.Box(panel.transform, "Wardrobe", PanelWidth - 132, 20, 112, 32,
            new Color32(59, 88, 117, 255));
        var buttonCloset = closet.gameObject.AddComponent<Button>();
        buttonCloset.targetGraphic = closet.GetComponent<Image>();
        buttonCloset.onClick.AddListener(() => openCloset());
        MakeText(closet, "Label", font, 15, TextAnchor.MiddleCenter,
            Vector2.zero, closet.sizeDelta).text = "时装衣柜";

        float colLeft = 12f;
        float colRight = PanelWidth * 0.5f + 6f;
        float colWidth = PanelWidth * 0.5f - 18f;
        float top = -60f;

        MakeText(panel.transform, "EquipTitle", font, 15, TextAnchor.MiddleLeft,
            new Vector2(colLeft, top), new Vector2(colWidth, 20f)).text = "身上装备";
        MakeText(panel.transform, "BagTitle", font, 15, TextAnchor.MiddleLeft,
            new Vector2(colRight, top), new Vector2(colWidth, 20f)).text = "背包";

        equipTexts = new Text[EquipRows];
        for (int i = 0; i < EquipRows; i++)
        {
            equipTexts[i] = MakeText(panel.transform, "Equip" + i, font, 14, TextAnchor.MiddleLeft,
                new Vector2(colLeft, top - 24f - i * RowHeight), new Vector2(colWidth, RowHeight));
        }

        bagTexts = new Text[BagRows];
        bagIcons = new Image[BagRows];
        bagButtons = new Button[BagRows];
        for (int i = 0; i < BagRows; i++)
        {
            float y = top - 24f - i * RowHeight;
            // 行底（可点）
            var row = new GameObject("BagRow" + i, typeof(RectTransform), typeof(Image), typeof(Button));
            row.transform.SetParent(panel.transform, false);
            var rowRt = row.GetComponent<RectTransform>();
            rowRt.anchorMin = rowRt.anchorMax = new Vector2(0f, 1f);
            rowRt.pivot = new Vector2(0f, 1f);
            rowRt.anchoredPosition = new Vector2(colRight, y);
            rowRt.sizeDelta = new Vector2(colWidth, RowHeight);
            var rowImg = row.GetComponent<Image>();
            rowImg.color = new Color(1f, 1f, 1f, 0.04f);
            var button = row.GetComponent<Button>();
            button.targetGraphic = rowImg;
            int captured = i;
            button.onClick.AddListener(() => OnBagRowClicked(captured));
            bagButtons[i] = button;

            var iconGo = new GameObject("Icon", typeof(RectTransform), typeof(Image));
            iconGo.transform.SetParent(row.transform, false);
            var iconRt = iconGo.GetComponent<RectTransform>();
            iconRt.anchorMin = iconRt.anchorMax = new Vector2(0f, 0.5f);
            iconRt.pivot = new Vector2(0f, 0.5f);
            iconRt.anchoredPosition = new Vector2(3f, 0f);
            iconRt.sizeDelta = new Vector2(20f, 20f);
            var icon = iconGo.GetComponent<Image>();
            icon.raycastTarget = false;
            icon.enabled = false;
            bagIcons[i] = icon;

            var textGo = new GameObject("Text", typeof(RectTransform), typeof(Text));
            textGo.transform.SetParent(row.transform, false);
            var textRt = textGo.GetComponent<RectTransform>();
            textRt.anchorMin = Vector2.zero;
            textRt.anchorMax = Vector2.one;
            textRt.offsetMin = new Vector2(26f, 0f);
            textRt.offsetMax = new Vector2(-4f, 0f);
            var text = textGo.GetComponent<Text>();
            text.font = font;
            text.fontSize = 14;
            text.alignment = TextAnchor.MiddleLeft;
            text.color = new Color(0.9f, 0.94f, 1f);
            text.raycastTarget = false;
            text.horizontalOverflow = HorizontalWrapMode.Overflow;
            bagTexts[i] = text;
        }

        panel.SetActive(false);
    }

    public void Toggle()
    {
        if (panel == null) return;
        if (panel.activeSelf) { panel.SetActive(false); return; }
        Refresh();
        panel.SetActive(true);
    }

    public void Close()
    {
        if (panel != null) panel.SetActive(false);
    }

    /// <summary>刷新两栏内容。</summary>
    public void Refresh()
    {
        if (panel == null) return;

        // 左：身上装备
        for (int i = 0; i < EquipRows && i < Slots.Length; i++)
        {
            int id = look != null ? look.GetSlot(Slots[i]) : 0;
            string line = SlotNames[i] + "  ";
            if (id <= 0)
            {
                line += "—";
            }
            else
            {
                ItemCatalog.ItemInfo info;
                if (ItemCatalog.TryGet(id, out info) && info != null)
                {
                    line += info.name;
                    if (info.pad > 0) line += "  PAD " + info.pad;
                    if (info.mad > 0) line += "  MAD " + info.mad;
                    if (info.pdd > 0) line += "  PDD " + info.pdd;
                    if (info.str > 0) line += "  STR+" + info.str;
                    if (info.dex > 0) line += "  DEX+" + info.dex;
                    if (info.intStat > 0) line += "  INT+" + info.intStat;
                    if (info.luk > 0) line += "  LUK+" + info.luk;
                    if (info.spd > 0) line += "  速+" + info.spd;
                    if (info.jmp > 0) line += "  跳+" + info.jmp;
                }
                else
                {
                    line += id.ToString();
                }
            }
            equipTexts[i].text = line;
        }

        // 右：背包装备（只列能穿的，杂项道具只显示数量不占行）
        bagOrder.Clear();
        if (stats != null)
        {
            foreach (var pair in stats.Items)
            {
                ItemCatalog.ItemInfo info;
                if (!ItemCatalog.TryGet(pair.Key, out info) || info == null) continue;
                if (!IsEquipSlot(info.slot)) continue;
                if (!ItemCatalog.HasArt(pair.Key)) continue;
                bagOrder.Add(pair.Key);
                if (bagOrder.Count >= BagRows) break;
            }
        }

        for (int i = 0; i < BagRows; i++)
        {
            bool has = i < bagOrder.Count;
            bagButtons[i].gameObject.SetActive(has);
            if (!has) continue;
            int id = bagOrder[i];
            ItemCatalog.ItemInfo info;
            ItemCatalog.TryGet(id, out info);
            int count = stats != null ? stats.CountOf(id) : 0;
            string name = info != null && !string.IsNullOrEmpty(info.name) ? info.name : id.ToString();
            bagTexts[i].text = name + "  x" + count + (info != null && info.reqLevel > 0 ? "  (Lv." + info.reqLevel + ")" : "");
            var icon = LoadIcon(id);
            bagIcons[i].enabled = icon != null;
            bagIcons[i].sprite = icon;
        }
    }

    private static bool IsEquipSlot(string slot)
    {
        if (string.IsNullOrEmpty(slot)) return false;
        return slot != "Etc" && slot != "Consume" && slot != "Install" && slot != "Cash";
    }

    private void OnBagRowClicked(int row)
    {
        if (row < 0 || row >= bagOrder.Count) return;
        if (onEquip != null) onEquip(bagOrder[row]);
    }

    private static readonly Dictionary<int, Sprite> iconCache = new Dictionary<int, Sprite>();

    private static Sprite LoadIcon(int itemId)
    {
        Sprite sprite;
        if (iconCache.TryGetValue(itemId, out sprite)) return sprite;
        sprite = Resources.Load<Sprite>("MSC/ItemIcon/" + itemId);
        iconCache[itemId] = sprite;
        return sprite;
    }

    private static Text MakeText(Transform parent, string name, Font font, int size, TextAnchor anchor,
        Vector2 anchoredPos, Vector2 size2)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Text));
        go.transform.SetParent(parent, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
        rt.pivot = new Vector2(0f, 1f);
        rt.anchoredPosition = anchoredPos;
        rt.sizeDelta = size2;
        var text = go.GetComponent<Text>();
        text.font = font;
        text.fontSize = size;
        text.alignment = anchor;
        text.color = new Color(0.9f, 0.94f, 1f);
        text.raycastTarget = false;
        text.horizontalOverflow = HorizontalWrapMode.Overflow;
        return text;
    }
}
