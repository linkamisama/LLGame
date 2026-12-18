using System;
using UnityEngine;
using UnityEngine.UI;
using static MapCashShop;

// 射手村美发店。预览使用独立的纸娃娃，只有服务端确认才改角色和衣柜。
internal sealed class MapHairSalon : IDisposable
{
    public const int MapId = 100000104;
    private const string Stylist = "1012103", Colorist = "1012104";
    public static bool Serves(string npc) => npc == Stylist || npc == Colorist;

    // 发型号去掉颜色位，与 GameLogic::handle_salon 一致。
    private static readonly int[] Male = { 3000, 3002, 3003, 3004, 3005, 3006, 3011, 3012, 3013, 3016, 3019, 3020 };
    private static readonly int[] Female = { 3100, 3101, 3102, 3103, 3104, 3105, 3106, 3107, 3109, 3113, 3115, 3118 };
    private static readonly Color Ink = new Color32(57, 54, 76, 255);
    private static readonly Color Blue = new Color32(48, 109, 146, 255);
    private readonly RectTransform overlay, panel;
    private readonly Font font;
    private readonly Text choice, hint;
    private readonly Button apply;
    private readonly Action<int> request;
    private readonly Action close;
    private readonly MapleCharacterLook preview;
    private readonly MapleCharacterRenderer before, mirror;
    private readonly int[] styles;
    private readonly bool dye;
    private readonly int original;
    private int index;
    private float deadline;
    private int Count => dye ? 8 : styles.Length;

    public MapHairSalon(RectTransform hud, Font font, string npc, string name,
        MapleCharacterLook look, Action<int> request, Action close)
    {
        this.font = font;
        this.request = request;
        this.close = close;
        original = look.hairId;
        dye = npc == Colorist;
        styles = look.female ? Female : Male;
        index = dye ? original % 10 : Array.IndexOf(styles, original / 10);

        overlay = Box(hud, "Salon", 0, 0, 0, 0, new Color32(18, 14, 32, 115));
        overlay.anchorMin = Vector2.zero;
        overlay.anchorMax = Vector2.one;
        panel = Box(overlay, "SalonDialog", 0, 0, 504, 342, new Color32(255, 247, 226, 255));
        panel.anchorMin = panel.anchorMax = panel.pivot = Vector2.one * 0.5f;
        Box(panel, "Title", 0, 0, 504, 36, new Color32(98, 61, 81, 255));
        MapChat.Label(panel, name + (dye ? "  ·  染发" : "  ·  美发"), font,
            0, 0, 504, 36, 19, Color.white).fontStyle = FontStyle.Bold;
        MapChat.Label(panel, dye ? "想试试新颜色吗？我会保留你现在的发型。" :
            "想换个发型吗？我会保留你现在的发色。", font, 0, 39, 504, 32, 16, Ink);

        preview = look.CopyForPreview();
        // 只在镜子里摘下帽子、收起武器，避免遮住头发。
        preview.capId = preview.weaponId = 0;
        preview.wardrobe.HideSalonAccessories();
        before = Mirror(72, "现在");
        before.Apply(preview);
        preview.wardrobe.RevealHair();
        mirror = Mirror(258, "预览");
        AddButton("＜", 16, 137, 46, Blue, () => Step(-1));
        AddButton("＞", 442, 137, 46, Blue, () => Step(1));
        choice = MapChat.Label(panel, "", font, 0, 237, 504, 26, 17, Ink);
        choice.fontStyle = FontStyle.Bold;
        hint = MapChat.Label(panel, "", font, 0, 264, 504, 24, 14, Ink);
        AddButton("取消  Esc", 103, 294, 128, Blue, () => { if (deadline == 0) close(); });
        apply = AddButton(dye ? "确认染发" : "确认换发", 245, 294, 156,
            new Color32(187, 76, 47, 255), Confirm);
        Step(1);
    }

    private MapleCharacterRenderer Mirror(float x, string title)
    {
        var frame = Box(panel, title, x, 76, 174, 158, new Color32(209, 233, 239, 255));
        frame.gameObject.AddComponent<RectMask2D>();
        var actor = MapCashShop.Rect(frame, "Doll", 87, 150, 0, 0);
        actor.localScale = Vector3.one * 1.65f;
        MapChat.Label(frame, title, font, 0, 1, 174, 24, 14, Ink);
        return actor.gameObject.AddComponent<MapleCharacterRenderer>();
    }

    private Button AddButton(string title, float x, float y, float width, Color color, Action click)
    {
        var rect = Box(panel, title, x, y, width, 34, color);
        var button = rect.gameObject.AddComponent<Button>();
        button.targetGraphic = rect.GetComponent<Image>();
        button.navigation = new Navigation { mode = Navigation.Mode.None };
        button.onClick.AddListener(() => click());
        MapChat.Label(rect, title, font, 0, 0, width, 34, 16, Color.white);
        return button;
    }

    private void Step(int delta)
    {
        if (deadline != 0) return;
        index = (index + delta + Count) % Count;
        int id = dye ? original / 10 * 10 + index : styles[index] * 10 + original % 10;
        preview.hairId = id;
        mirror.Apply(preview);
        var item = CashShopData.Load()?.Find(id);
        choice.text = (item?.name ?? ("发型 " + id)) + "     " + (index + 1) + " / " + Count;
        apply.interactable = id != original;
        hint.text = id == original ? "这是你现在的基础发型。" :
            "← → 试选    Enter 免费确认    确认后会卸下点装发型";
    }

    private void Confirm()
    {
        if (deadline != 0 || !apply.interactable) return;
        deadline = Time.unscaledTime + 10f;
        apply.interactable = false;
        hint.text = "正在保存新造型…";
        request(preview.hairId);
    }

    public void Error(string message)
    {
        deadline = 0;
        apply.interactable = preview.hairId != original;
        hint.text = message;
    }

    public void Tick()
    {
        panel.localScale = Vector3.one * Mathf.Min(1f, Mathf.Min(
            overlay.rect.width / 520f, overlay.rect.height / 358f));
        if (deadline != 0)
        {
            if (Time.unscaledTime >= deadline) Error("未收到保存结果，请检查连接或重新登录。");
            return;
        }
        if (Input.GetKeyDown(KeyCode.Escape)) close();
        else if (Input.GetKeyDown(KeyCode.LeftArrow)) Step(-1);
        else if (Input.GetKeyDown(KeyCode.RightArrow)) Step(1);
        else if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter)) Confirm();
    }

    public void Dispose()
    {
        // 部件使用运行时创建的 Sprite，随镜子一起释放。
        before.ClearPieces();
        mirror.ClearPieces();
        overlay.gameObject.SetActive(false);
        UnityEngine.Object.Destroy(overlay.gameObject);
    }
}
