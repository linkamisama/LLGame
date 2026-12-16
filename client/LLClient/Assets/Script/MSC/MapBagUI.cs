using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using static MapCashShop;
using static MapleCharacterRenderer;

/// <summary>地图道具窗。格子是固定的，翻页和拾取时只更新内容。</summary>
public sealed class MapBagUI : MonoBehaviour
{
    private sealed class Cell
    {
        public int slot, id;
        public Image fill;
        public RawImage icon;
        public Text empty, count;
        public bool Worn => slot >= SlotCoat;
    }

    private static readonly string[] SlotNames =
        { "", "", "上衣", "裤子", "鞋子", "武器", "帽子", "披风", "手套", "盾牌", "套服", "饰品", "戒指" };
    private static readonly Color Ink = new Color32(41, 62, 86, 255);
    private static readonly Color Blue = new Color32(53, 112, 167, 255);
    private static readonly Color Gold = new Color32(255, 214, 104, 255);
    private static readonly Color Paper = new Color32(235, 240, 246, 255);
    private static readonly Color Sand = new Color32(225, 219, 206, 255);
    private const int Capacity = 24;
    private readonly List<Cell> cells = new List<Cell>();
    private readonly List<int> items = new List<int>();
    private readonly RawImage[] tabs = new RawImage[5];
    private readonly Texture2D[,] tabArt = new Texture2D[5, 2];
    private Font font;
    private PlayerStats stats;
    private MapInventory inventory;
    private RectTransform window, equipment, bag, actionButton;
    private Text amount, pages, totals, nameLabel, attributes, hint, actionLabel;
    private MapleCharacterAnimator preview;
    private RawImage ghost, largeIcon;
    private Action changed;
    private int tab, page, selected, dragId;
    private bool worn, draggingWorn;
    public bool IsOpen => window != null && window.gameObject.activeSelf;

    internal void Build(RectTransform hud, Font font, PlayerStats stats, MapInventory inventory,
        Action toggle, Action changed, Action closet)
    {
        this.font = font;
        this.stats = stats;
        this.inventory = inventory;
        this.changed = changed;
        var entry = ButtonAt(hud, "背包 I", 0, 0, 64, 35, toggle, 14);
        entry.anchorMin = entry.anchorMax = entry.pivot = Vector2.one;
        entry.anchoredPosition = new Vector2(-142, -55);
        window = Rect(hud, "Inventory", 0, 0, 537, 289);
        window.anchorMin = window.anchorMax = window.pivot = Vector2.one * 0.5f;
        window.anchoredPosition = Vector2.zero;
        window.localScale = Vector3.one * 1.4f;
        equipment = Panel(0);
        bag = Panel(181);
        BuildEquipment(closet);
        BuildBag();
        BuildDetails();
        ghost = Icon(window, 0, 0, 32);
        ghost.rectTransform.anchorMin = ghost.rectTransform.anchorMax = Vector2.one * 0.5f;
        Close();
    }

    internal void Bind(MapInventory source)
    {
        inventory = source;
        selected = 0;
        Refresh();
    }

    private RectTransform Panel(int x)
    {
        var panel = Rect(window, "ItemWindow", x, 0, 175, 289);
        panel.gameObject.AddComponent<RawImage>().texture = Art("Window");
        ButtonAt(panel, "×", 154, 5, 14, 14, Close, 12);
        return panel;
    }

    private static Texture2D Art(string suffix)
    {
        var texture = Resources.Load<Texture2D>("MSC/UI/Bag" + suffix);
        if (texture != null) texture.filterMode = FilterMode.Point;
        return texture;
    }

    private void BuildEquipment(Action closet)
    {
        Box(equipment, "Title", 7, 5, 138, 13, Color.white);
        Label(equipment, "角色装备", 8, 4, 90, 15, 11, Ink).alignment = TextAnchor.MiddleLeft;
        Box(equipment, "Paper", 5, 25, 165, 233, Paper);
        Box(equipment, "Footer", 5, 264, 165, 19, Paper);
        var stage = Box(equipment, "Preview", 43, 31, 89, 140, new Color32(205, 223, 237, 255));
        stage.gameObject.AddComponent<RectMask2D>();
        Box(stage, "Ground", 0, 114, 89, 26, new Color32(185, 206, 224, 255));
        var actor = Rect(stage, "Doll", 45, 114, 0, 0);
        actor.pivot = Vector2.one * 0.5f;
        actor.gameObject.AddComponent<MapleCharacterRenderer>().SetFacing(false);
        preview = actor.gameObject.AddComponent<MapleCharacterAnimator>();
        Label(stage, "当前外观", 0, 116, 89, 20, 10, Ink);
        int[] left = { SlotCap, SlotCape, SlotGlove, SlotWeapon };
        int[] right = { SlotAccessory, SlotRing, SlotShield, SlotShoes };
        for (int i = 0; i < 4; i++)
        {
            AddCell(equipment, 8, 31 + i * 36, left[i]);
            AddCell(equipment, 135, 31 + i * 36, right[i]);
        }
        AddCell(equipment, 34, 176, SlotCoat);
        AddCell(equipment, 71, 176, SlotPants);
        AddCell(equipment, 108, 176, SlotLongcoat);
        totals = Label(equipment, "", 5, 210, 165, 46, 10, Ink);
        ButtonAt(equipment, "时装衣柜", 8, 264, 73, 19, closet);
        Label(equipment, "双击卸下", 85, 264, 80, 19, 10, Ink);
    }

    private void BuildBag()
    {
        for (int i = 0; i < tabs.Length; ++i)
        {
            int index = i;
            tabArt[i, 0] = Art("Disabled" + i);
            tabArt[i, 1] = Art("Enabled" + i);
            var rt = Rect(bag, "Tab", 8 + i * 32, 25, 29, 18);
            tabs[i] = rt.gameObject.AddComponent<RawImage>();
            Click(tabs[i], () => { tab = index; page = 0; ResetSelection(); });
        }
        for (int i = 0; i < Capacity; i++) AddCell(bag, 8 + 36 * (i % 4), 50 + 34 * (i / 4), -1);
        ButtonAt(bag, "▲", 151, 50, 19, 20, () => Turn(-1));
        pages = Label(bag, "", 149, 118, 24, 60, 10, Ink);
        ButtonAt(bag, "▼", 151, 232, 19, 20, () => Turn(1));
        amount = Label(bag, "", 26, 265, 114, 17, 11, Ink);
        amount.alignment = TextAnchor.MiddleRight;
        Listen(bag, EventTriggerType.Scroll, Scroll);
    }

    private void BuildDetails()
    {
        var info = Box(window, "ItemDetails", 362, 0, 175, 289, new Color32(22, 39, 59, 247));
        nameLabel = Label(info, "", 5, 4, 165, 33, 13, Gold);
        nameLabel.resizeTextForBestFit = true;
        nameLabel.resizeTextMinSize = 10;
        nameLabel.resizeTextMaxSize = 13;
        largeIcon = Icon(info, 63, 39, 49);
        attributes = Label(info, "", 11, 91, 153, 124, 11, Color.white);
        attributes.alignment = TextAnchor.UpperLeft;
        hint = Label(info, "", 6, 215, 163, 40, 10, Gold);
        actionButton = ButtonAt(info, "", 22, 258, 131, 23, UseSelected, 12);
        actionLabel = actionButton.GetComponentInChildren<Text>();
    }

    private void AddCell(Transform parent, int x, int y, int slot)
    {
        var rt = Box(parent, "Slot", x, y, 32, 32, Color.clear);
        var cell = new Cell
        {
            slot = slot, fill = rt.GetComponent<Image>(), icon = Icon(rt, 1, 1, 30),
            empty = Label(rt, slot < 0 ? "" : SlotNames[slot], 0, 0, 32, 32, 10, Ink),
            count = Label(rt, "", -3, 18, 35, 14, 10, Color.white)
        };
        cell.count.alignment = TextAnchor.MiddleRight;
        cell.count.gameObject.AddComponent<Outline>();
        cells.Add(cell);
        Listen(rt, EventTriggerType.PointerClick, e =>
        {
            if (cell.id <= 0 || e.dragging) return;
            Select(cell);
            if (e.button == PointerEventData.InputButton.Right || e.clickCount == 2) UseSelected();
        });
        Listen(rt, EventTriggerType.BeginDrag, e =>
        {
            if (cell.id <= 0 || MapInventory.SlotFor(cell.id) < 0) return;
            Select(cell);
            dragId = cell.id;
            draggingWorn = cell.Worn;
            SetIcon(ghost, dragId);
            MoveGhost(e);
        });
        Listen(rt, EventTriggerType.Drag, MoveGhost);
        Listen(rt, EventTriggerType.EndDrag, e =>
        {
            if (dragId == 0) return;
            var target = draggingWorn ? bag : equipment;
            bool valid = RectTransformUtility.RectangleContainsScreenPoint(target, e.position, e.pressEventCamera);
            CancelDrag();
            if (valid) UseSelected();
        });
        if (!cell.Worn) Listen(rt, EventTriggerType.Scroll, Scroll);
    }

    private void MoveGhost(PointerEventData e)
    {
        if (dragId != 0 && RectTransformUtility.ScreenPointToLocalPointInRectangle(window, e.position,
                e.pressEventCamera, out var point)) ghost.rectTransform.anchoredPosition = point;
    }

    private void CancelDrag()
    {
        dragId = 0;
        ghost.enabled = false;
    }

    private void Scroll(PointerEventData e)
    {
        if (e.scrollDelta.y != 0) Turn(e.scrollDelta.y > 0 ? -1 : 1);
    }

    private void Turn(int delta)
    {
        int next = Mathf.Clamp(page + delta, 0, Mathf.Max(0, (items.Count - 1) / Capacity));
        if (page == next || dragId != 0) return;
        page = next;
        ResetSelection();
    }

    private void ResetSelection()
    {
        selected = 0;
        hint.text = "";
        Refresh();
    }

    public void Toggle()
    {
        if (IsOpen) { Close(); return; }
        window.SetAsLastSibling();
        window.gameObject.SetActive(true);
        ResetSelection();
    }

    public void Close()
    {
        CancelDrag();
        window.gameObject.SetActive(false);
    }

    private void Select(Cell cell)
    {
        selected = cell.id;
        worn = cell.Worn;
        hint.text = "";
        Highlight();
        Details();
    }

    private void UseSelected()
    {
        if (selected == 0) return;
        if (inventory.Change(selected, worn, out var message))
        {
            changed();
            worn = !worn;
            if (!worn)
            {
                tab = 0;
                RebuildList();
                page = Mathf.Max(0, items.IndexOf(selected) / Capacity);
            }
            Refresh();
        }
        hint.text = message;
    }

    private void RebuildList()
    {
        items.Clear();
        foreach (var pair in stats.Items)
            if (Mathf.Clamp(pair.Key / 1000000 - 1, 0, 4) == tab && pair.Value > 0) items.Add(pair.Key);
        items.Sort();
    }

    public void RefreshMoney()
    {
        if (IsOpen) amount.text = stats.mesos.ToString("N0");
    }

    public void ShowEquipmentTab()
    {
        tab = page = selected = 0;
        Refresh();
    }

    public void Refresh()
    {
        if (!IsOpen) return;
        RebuildList();
        int last = Mathf.Max(0, (items.Count - 1) / Capacity);
        page = Mathf.Clamp(page, 0, last);
        pages.text = (page + 1) + "\n/\n" + (last + 1);
        for (int i = 0; i < tabs.Length; i++) tabs[i].texture = tabArt[i, tab == i ? 1 : 0];
        int index = page * Capacity;
        foreach (var cell in cells)
        {
            int id = cell.Worn ? inventory.Look.GetSlot(cell.slot) : index < items.Count ? items[index++] : 0;
            cell.id = id;
            SetIcon(cell.icon, id);
            cell.empty.enabled = !cell.icon.enabled;
            cell.empty.text = id > 0 && !cell.icon.enabled ? "?" : cell.Worn ? SlotNames[cell.slot] : "";
            int count = cell.Worn || id <= 0 ? 0 : stats.CountOf(id);
            cell.count.text = count > 1 ? count.ToString() : "";
        }
        if (selected == 0 && items.Count > 0)
        {
            selected = items[page * Capacity];
            worn = false;
        }
        RefreshMoney();
        totals.text = $"Lv.{stats.level}    攻击 {stats.WeaponAttack}\n力量 {stats.EffectiveStr}    敏捷 {stats.EffectiveDex}\n智力 {stats.EffectiveInt}    运气 {stats.EffectiveLuk}";
        preview.Configure(inventory.Look.CopyForPreview());
        preview.Play("stand1");
        Highlight();
        Details();
    }

    private void Highlight()
    {
        foreach (var cell in cells)
            cell.fill.color = cell.id > 0 && cell.id == selected && cell.Worn == worn ?
                new Color32(255, 194, 66, 235) : cell.Worn ? Sand : Color.clear;
    }

    private void Details()
    {
        SetIcon(largeIcon, selected);
        nameLabel.text = selected == 0 ? "道具信息" : MapInventory.Name(selected);
        int slot = MapInventory.SlotFor(selected);
        actionButton.gameObject.SetActive(slot >= SlotCoat);
        actionLabel.text = worn ? "卸下装备" : "穿戴装备";
        if (selected == 0)
        {
            attributes.text = "此分类暂无道具\n\n打怪拾取或通过 GM 面板\n领取满级装备。";
            return;
        }
        if (!ItemCatalog.TryGet(selected, out var item) || slot < SlotCoat)
        {
            attributes.text = "持有数量  " + stats.CountOf(selected) + "\n单价  " + (item?.price ?? 0) + " 金币";
            return;
        }
        int current = inventory.Look.GetSlot(slot);
        string note = worn ? "穿戴中" : "背包中";
        string job = item.reqJob switch
        {
            1 => "战士", 2 => "魔法师", 4 => "弓箭手", 8 => "飞侠", 16 => "海盗", _ => "通用"
        };
        attributes.text = $"{SlotNames[slot]}  ·  {note}     需要 Lv.{item.reqLevel}\n" +
            $"装备类型  {job}    数量 {stats.CountOf(selected) + (worn ? 1 : 0)}\n" +
            $"物攻 {item.pad}    魔攻 {item.mad}    防御 {item.pdd}\n" +
            $"力量 {item.str}    敏捷 {item.dex}\n智力 {item.intStat}    运气 {item.luk}\n" +
            $"移速 {item.spd}    跳跃 {item.jmp}\n";
        if (!worn && current > 0) attributes.text += "当前装备 " + MapInventory.Name(current);
        else if (worn && (slot == SlotRing || slot == SlotAccessory) && !ItemCatalog.HasArt(selected))
            attributes.text += "该装备没有角色外观图层";
        else if (worn && inventory.Look.wardrobe != null && inventory.Look.wardrobe.VisibleSlot(inventory.Look, slot) != selected)
            attributes.text += "当前外观由时装覆盖";
        if (string.IsNullOrEmpty(hint.text)) hint.text = "双击、右键或在两个窗口间拖动";
    }

    private static RawImage Icon(Transform parent, int x, int y, int size)
    {
        var rt = Rect(parent, "Icon", x + size * 0.5f, y + size * 0.5f, size, size);
        rt.pivot = Vector2.one * 0.5f;
        var icon = rt.gameObject.AddComponent<RawImage>();
        icon.raycastTarget = false;
        icon.enabled = false;
        return icon;
    }

    private static void SetIcon(RawImage icon, int id)
    {
        var texture = id > 0 ? Resources.Load<Texture2D>("MSC/ItemIcon/" + id) : null;
        icon.texture = texture;
        icon.enabled = texture != null;
        if (texture == null) return;
        texture.filterMode = FilterMode.Point;
        float side = Mathf.Max(texture.width, texture.height);
        icon.uvRect = new Rect(0, 0, 1, 1);
        var rt = icon.rectTransform;
        rt.localScale = new Vector3(texture.width / side, texture.height / side, 1);
    }

    private static void Listen(RectTransform rt, EventTriggerType type, Action<PointerEventData> handler)
    {
        var trigger = rt.GetComponent<EventTrigger>() ?? rt.gameObject.AddComponent<EventTrigger>();
        var entry = new EventTrigger.Entry { eventID = type };
        entry.callback.AddListener(data => handler((PointerEventData)data));
        trigger.triggers.Add(entry);
    }

    private Text Label(Transform parent, string caption, int x, int y, int w, int h, int size, Color color)
        => MapChat.Label(parent, caption, font, x, y, w, h, size, color);

    private static void Click(Graphic image, Action action)
    {
        var button = image.gameObject.AddComponent<Button>();
        button.targetGraphic = image;
        button.navigation = new Navigation { mode = Navigation.Mode.None };
        button.onClick.AddListener(() => action());
    }

    private RectTransform ButtonAt(Transform parent, string caption, int x, int y, int w, int h, Action action, int size = 11)
    {
        var rt = Box(parent, "Button", x, y, w, h, Blue);
        Click(rt.GetComponent<Image>(), action);
        Label(rt, caption, 0, 0, w, h, size, Color.white);
        return rt;
    }
}
