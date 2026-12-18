using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Product = CashShopData.Product;

internal sealed class MapCashShop
{
    private const int Width = 872, Height = 500, PageSize = 9;
    private static readonly Color Ink = new Color32(38, 58, 86, 255);
    private static readonly Color Panel = new Color32(75, 130, 185, 255);
    private static readonly Color Blue = new Color32(65, 113, 165, 255);
    private static readonly Color Gold = new Color32(255, 215, 72, 255);
    private static readonly Color Mint = new Color32(194, 232, 254, 255);
    private static readonly Color Paper = new Color32(249, 249, 246, 255);
    private static readonly Color Orange = new Color32(237, 129, 48, 255);
    private static Sprite panelEdge, buttonEdge, iconWell;

    // CashShop_CN 图集以左下角为原点。只取对话框和按钮的边框，避开烘焙文字。
    private static void LoadSkin()
    {
        if (panelEdge != null) return;
        var texture = Resources.Load<Texture2D>("MSC/UI/CashShop_CN");
        if (texture == null) return;
        texture.filterMode = FilterMode.Point;
        Sprite Slice(int x, int y, int w, int h, int border)
        {
            return Sprite.Create(texture, new Rect(x, y, w, h), Vector2.one * 0.5f,
                100f, 0, SpriteMeshType.FullRect, Vector4.one * border);
        }
        panelEdge = Slice(3, 1210, 260, 82, 10);
        buttonEdge = Slice(0, 1299, 39, 18, 3);
        iconWell = Slice(18, 844, 37, 37, 4);
    }

    private static void Frame(RectTransform parent, Sprite sprite)
    {
        if (sprite == null) return;
        var edge = Rect(parent, "Border", 0, 0, 0, 0);
        edge.anchorMin = Vector2.zero;
        edge.anchorMax = Vector2.one;
        var image = edge.gameObject.AddComponent<Image>();
        image.raycastTarget = false;
        image.sprite = sprite;
        image.type = Image.Type.Sliced;
        image.fillCenter = false;
    }
    private static readonly string[] Tabs = { "全部", "帽子", "套服", "上衣", "裤子", "鞋子",
                                             "披风", "饰品", "手套", "盾牌", "武器", "发型", "脸型", "衣柜" };
    private static readonly string[] Slots = { "", "Cap", "Longcoat", "Coat", "Pants", "Shoes",
                                              "Cape", "Accessory", "Glove", "Shield", "Weapon", "Hair", "Face" };
    private static readonly int Closet = Tabs.Length - 1;
    private InputField search;

    private sealed class Card
    {
        public Image background;
        public RawImage icon;
        public Text title, price, buyLabel;
        public Product item;
    }

    private readonly RectTransform canvas;
    private readonly Font font;
    private readonly Action close;
    private readonly Action changed;
    private readonly List<Product> items = new List<Product>();
    private readonly Card[] cards = new Card[PageSize];
    private readonly Button[] tabs = new Button[Tabs.Length];
    private RectTransform overlay, window;
    private Text caption, price, notice, pageText, actionText, outfitText, empty;
    private Button back, next, action;
    private CashShopData data;
    private CashShopStage stage;
    private MapleCharacterLook preview;
    private CashWardrobe wardrobe;
    private Product selected;
    private int tab, page;

    internal bool IsOpen => overlay != null && overlay.gameObject.activeSelf;

    internal MapCashShop(RectTransform canvas, Font font, Action open, Action close, Action changed)
    {
        this.canvas = canvas;
        this.font = font;
        this.close = close;
        this.changed = changed;
        Button entry = MakeButton(canvas, "商城  B", 0, 0, 120, 35, Gold, open);
        var rt = entry.GetComponent<RectTransform>();
        rt.pivot = rt.anchorMin = rt.anchorMax = Vector2.one;
        rt.anchoredPosition = new Vector2(-14, -55);
    }

    public bool Open(MapleCharacterLook look, bool closet)
    {
        data = CashShopData.Load();
        if (data == null || look == null) return false;
        if (overlay == null) Build();
        overlay.SetAsLastSibling();
        overlay.gameObject.SetActive(true);
        ClearFocus();
        Fit();
        if (look.wardrobe == null) look.wardrobe = new CashWardrobe();
        wardrobe = look.wardrobe;
        preview = look.CopyForPreview();
        selected = null;
        stage.Show(preview);
        search.SetTextWithoutNotify("");
        SetTab(closet ? Closet : 0);
        notice.text = "试穿不会改变当前装扮，已购时装可在背包的衣柜中查看";
        return true;
    }

    public void Hide()
    {
        if (!IsOpen) return;
        overlay.gameObject.SetActive(false);
        ClearFocus();
    }

    private static void ClearFocus()
    {
        if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
    }

    private void Fit()
    {
        window.localScale = Vector3.one * Mathf.Min(1f, Mathf.Min(
            canvas.rect.width / (Width + 16), canvas.rect.height / (Height + 16)));
    }

    public void Tick()
    {
        if (Input.GetKeyDown(KeyCode.Escape) || (!search.isFocused && Input.GetKeyDown(KeyCode.B)))
        {
            close();
            return;
        }
        Fit();
        if (Input.mouseScrollDelta.y != 0) PageBy(Input.mouseScrollDelta.y < 0 ? 1 : -1);
        stage.Tick();
    }

    private void Build()
    {
        overlay = Box(canvas, "CashShop", 0, 0, 0, 0, new Color(0.02f, 0.06f, 0.12f, 0.78f));
        overlay.anchorMin = Vector2.zero;
        overlay.anchorMax = Vector2.one;
        LoadSkin();
        window = Box(overlay, "Window", 0, 0, Width, Height, new Color32(221, 224, 228, 255));
        window.anchorMin = window.anchorMax = window.pivot = Vector2.one * 0.5f;
        Frame(window, panelEdge);
        Frame(Box(window, "Header", 5, 3, Width - 10, 48, Panel), panelEdge);
        Label(window, "时装商城", 24, 3, 135, 46, 22, Gold);
        var box = Box(window, "Search", 345, 13, 350, 28, Paper);
        search = box.gameObject.AddComponent<InputField>();
        search.targetGraphic = box.GetComponent<Image>();
        search.textComponent = Label(box, "", 8, 0, 334, 28, 15, Ink);
        search.placeholder = Label(box, "搜索当前分类的名称或编号", 8, 0, 334, 28, 14, Blue);
        search.onValueChanged.AddListener(_ => SetTab(tab));
        MakeButton(window, "退出商城  Esc", 715, 13, 132, 27, Orange, close);
        Frame(Box(window, "StageFrame", 10, 52, 324, 238, Panel), panelEdge);
        Box(window, "Catalog", 339, 127, 521, 296, new Color32(157, 176, 196, 255));

        var scene = Box(window, "CashShopPreviewNew", 16, 58, 312, 226, new Color32(139, 210, 249, 255));
        stage = new CashShopStage(scene, data.stage);
        Box(scene, "Controls", 88, 0, 224, 29, new Color(0.05f, 0.15f, 0.24f, 0.68f));
        Label(scene, "← → 移动   空格跳跃   ↑ ↓ 爬梯", 88, 0, 224, 29, 13, Color.white, true);
        MakeButton(window, "转身", 16, 291, 96, 31, Blue, stage.Turn);
        MakeButton(window, "还原试穿", 118, 291, 102, 31, Blue, ResetPreview);
        MakeButton(window, "试脱全部", 226, 291, 102, 31, Blue, () =>
        {
            preview.wardrobe = new CashWardrobe();
            ResetSelection("已试脱全部，点应用搭配可恢复原装备外观");
        });

        Frame(Box(window, "Selection", 13, 327, 318, 63, Panel), panelEdge);
        caption = Label(window, "", 26, 330, 292, 31, 18, Paper, true);
        price = Label(window, "", 26, 358, 292, 22, 14, Gold, true);
        action = MakeButton(window, "", 16, 394, 312, 32, Orange, BuySelected);
        actionText = action.GetComponentInChildren<Text>();
        var outfit = MakeButton(window, "", 16, 433, 312, 32, Blue, BuyOutfit);
        outfitText = outfit.GetComponentInChildren<Text>();

        for (int i = 0; i < Tabs.Length; i++)
        {
            int index = i;
            int col = i % 7;
            const float w = 69;
            tabs[i] = MakeButton(window, Tabs[i], 344 + col * (w + 4), 58 + 34 * (i / 7), w, 30,
                Blue, () => SetTab(index));
        }
        for (int i = 0; i < PageSize; i++)
        {
            var card = cards[i] = new Card();
            var b = MakeButton(window, null, 343 + i % 3 * 172, 131 + i / 3 * 97, 169, 94,
                Paper, () => Select(card.item));
            card.background = b.image;
            var well = Box(b.transform, "ItemSlot", 8, 30, 56, 56, Color.white).GetComponent<Image>();
            well.sprite = iconWell;
            well.raycastTarget = false;
            card.icon = Rect(b.transform, "Icon", 0, 0, 40, 40).gameObject.AddComponent<RawImage>();
            card.icon.raycastTarget = false;
            card.title = Label(b.transform, "", 6, 3, 157, 24, 15, Ink, true);
            card.title.fontStyle = FontStyle.Bold;
            card.price = Label(b.transform, "", 66, 29, 98, 25, 14, Ink, true);
            var buy = MakeButton(b.transform, "购买", 75, 59, 80, 24, Orange, () =>
            {
                Select(card.item);
                BuySelected();
            });
            card.buyLabel = buy.GetComponentInChildren<Text>();
        }

        empty = Label(window, "衣柜还是空的，购买后在这里换装", 344, 230, 510, 60, 17, Paper, true);
        back = MakeButton(window, "上一页", 344, 433, 104, 32, Blue, () => PageBy(-1));
        next = MakeButton(window, "下一页", 751, 433, 104, 32, Blue, () => PageBy(1));
        pageText = Label(window, "", 450, 433, 299, 32, 15, Ink, true);
        Box(window, "Status", 10, 469, Width - 20, 23, Blue);
        notice = Label(window, "", 16, 469, Width - 32, 23, 14, Paper, true);
    }

    private int Pages => Mathf.Max(1, (items.Count + PageSize - 1) / PageSize);

    private void SetTab(int index, int targetPage = 0)
    {
        tab = index;
        items.Clear();
        string query = search.text.Trim();
        foreach (var item in data.products)
        {
            if (tab == Closet ? !wardrobe.Owns(item.id) : tab != 0 && Slots[tab] != item.slot) continue;
            if (query.Length > 0 && item.name.IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0
                && !item.id.ToString().Contains(query)) continue;
            items.Add(item);
        }
        page = Mathf.Clamp(targetPage, 0, Pages - 1);
        for (int i = 0; i < tabs.Length; i++)
        {
            tabs[i].image.color = tab == i ? Gold : Blue;
            tabs[i].GetComponentInChildren<Text>().color = tab == i ? Ink : Paper;
        }
        Refresh();
    }

    private void PageBy(int step)
    {
        int target = Mathf.Clamp(page + step, 0, Pages - 1);
        if (page == target) return;
        page = target;
        Refresh();
    }

    private void Refresh()
    {
        back.interactable = page > 0;
        next.interactable = page + 1 < Pages;
        pageText.text = (page + 1) + " / " + Pages + "     共 " + items.Count + " 件";
        empty.gameObject.SetActive(items.Count == 0);
        for (int i = 0; i < PageSize; i++)
        {
            var card = cards[i];
            int index = page * PageSize + i;
            var item = index < items.Count ? items[index] : null;
            card.background.gameObject.SetActive(item != null);
            if (item == null) { card.item = null; continue; }
            if (item != card.item)
            {
                card.item = item;
                card.title.text = item.name;
                var atlas = item.Atlas;
                card.icon.texture = atlas;
                card.icon.enabled = atlas != null;
                if (atlas != null)
                {
                    atlas.filterMode = FilterMode.Point;
                    card.icon.uvRect = new Rect((float)item.x / atlas.width, (float)item.y / atlas.height,
                        (float)item.w / atlas.width, (float)item.h / atlas.height);
                    card.icon.rectTransform.sizeDelta = new Vector2(item.w, item.h) * (40f / Mathf.Max(item.w, item.h));
                    card.icon.rectTransform.pivot = Vector2.one * 0.5f;
                    card.icon.rectTransform.anchoredPosition = new Vector2(36, -56);
                }
            }
            card.background.color = item == selected ? Gold : preview.wardrobe.Wearing(item) ? Mint : Paper;
            card.buyLabel.text = wardrobe.Wearing(item) ? "脱下" : wardrobe.Owns(item.id) ? "穿上" : "购买";
            card.price.text = wardrobe.Wearing(item) ? "穿戴中" :
                wardrobe.Owns(item.id) ? "已拥有" : item.price + " 点券";
        }
        action.interactable = selected != null;
        actionText.text = selected == null ? "请选择商品" : wardrobe.Wearing(selected) ? "脱下此件" :
            wardrobe.Owns(selected.id) ? "穿上此件" : "购买并穿戴";
        int count = wardrobe.NewItems(preview.wardrobe);
        outfitText.text = count == 0 ? "应用搭配" : "购买整套并穿戴  ·  " + count + " 件新品";
        caption.text = selected == null ? "试衣间" : selected.name;
        price.text = selected == null ? "可跨分类搭配多件时装" :
            wardrobe.Owns(selected.id) ? "已收入衣柜" : selected.price + " 点券    ·    免扣费";
    }

    private void ResetSelection(string message)
    {
        selected = null;
        notice.text = message;
        stage.Show(preview);
        Refresh();
    }

    private void ResetPreview()
    {
        preview.wardrobe = wardrobe.Preview();
        ResetSelection("试穿不会改变当前装扮，已购时装可在背包的衣柜中查看");
    }

    private void Select(Product item)
    {
        if (item == null) return;
        selected = item;
        preview.wardrobe.Wear(item);
        stage.Refresh(preview);
        notice.text = "正在试穿  ·  " + item.name;
        Refresh();
    }

    private void BuySelected()
    {
        if (selected == null) return;
        string message;
        if (wardrobe.Wearing(selected))
        {
            wardrobe.TakeOff(selected);
            preview.wardrobe.TakeOff(selected);
            message = "已脱下";
        }
        else
        {
            message = wardrobe.Owns(selected.id) ? "已穿上" : "购买成功，已收入衣柜并穿戴";
            wardrobe.BuyAndWear(selected);
            preview.wardrobe.Wear(selected);
        }
        stage.Refresh(preview);
        changed();
        notice.text = message + "  ·  " + selected.name;
        selected = null;
        RefreshOwned();
    }

    private void BuyOutfit()
    {
        int count = wardrobe.NewItems(preview.wardrobe);
        wardrobe.ApplyOutfit(preview.wardrobe);
        selected = null;
        changed();
        notice.text = count == 0 ? "已应用当前搭配" : "购买成功，已穿戴整套搭配，衣柜新增 " + count + " 件";
        RefreshOwned();
    }

    private void RefreshOwned()
    {
        if (tab == Closet) SetTab(Closet, page);
        else Refresh();
    }

    internal static RectTransform Rect(Transform parent, string name, float x, float y, float w, float h)
    {
        var rt = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
        rt.SetParent(parent, false);
        rt.anchorMin = rt.anchorMax = rt.pivot = Vector2.up;
        rt.anchoredPosition = new Vector2(x, -y);
        rt.sizeDelta = new Vector2(w, h);
        return rt;
    }

    internal static RectTransform Box(Transform parent, string name, float x, float y, float w, float h, Color color)
    {
        var rt = Rect(parent, name, x, y, w, h);
        rt.gameObject.AddComponent<Image>().color = color;
        return rt;
    }

    private Text Label(Transform parent, string value, float x, float y, float w, float h, int size, Color color, bool center = false)
    {
        var text = Rect(parent, "Label", x, y, w, h).gameObject.AddComponent<Text>();
        text.font = font;
        text.fontSize = size;
        text.color = color;
        text.alignment = center ? TextAnchor.MiddleCenter : TextAnchor.MiddleLeft;
        text.raycastTarget = false;
        text.resizeTextForBestFit = true;
        text.resizeTextMinSize = 10;
        text.resizeTextMaxSize = size;
        text.text = value;
        return text;
    }

    private Button MakeButton(Transform parent, string title, float x, float y, float w, float h, Color color, Action click)
    {
        var rt = Box(parent, title ?? "Product", x, y, w, h, color);
        var button = rt.gameObject.AddComponent<Button>();
        button.targetGraphic = rt.GetComponent<Image>();
        if (color == Orange) Frame(rt, buttonEdge);
        button.navigation = new Navigation { mode = Navigation.Mode.None };
        button.onClick.AddListener(() => { ClearFocus(); click(); });
        if (title != null)
        {
            var label = Label(rt, title, 2, 0, w - 4, h, 15, color == Gold || color == Mint ? Ink : Paper, true);
            if (color == Orange)
            {
                var shadow = label.gameObject.AddComponent<Shadow>();
                shadow.effectDistance = new Vector2(1, -1);
                shadow.effectColor = new Color32(126, 54, 10, 210);
            }
        }
        return button;
    }
}
