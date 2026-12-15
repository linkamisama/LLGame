using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Entry = MapSkillBook.Entry;
using static MapCashShop;

internal sealed class MapSkillUI
{
    private readonly PlayerSkills skills;
    private readonly SkillEffectPlayer fx;
    private readonly Font font;
    private readonly RectTransform canvas;
    private readonly RectTransform window, book, detail, jobs;
    private readonly RectTransform[] slots = new RectTransform[6];
    private readonly Image[] slotFills = new Image[6];
    private readonly RawImage[] icons = new RawImage[6], shade = new RawImage[6];
    private readonly Text[] seconds = new Text[6];
    private readonly Texture2D[] masks = new Texture2D[16];
    private readonly int[] ids = new int[6];
    private readonly List<Entry> list = new List<Entry>();
    private Entry selected;
    private Entry dragging;
    private RectTransform dragGhost;
    private RawImage dragIcon;
    private int hoverSlot = -1;
    private int page;
    private bool mine;
    private MapleCharacterAnimator preview;
    private SkillEffectPlayer previewFx;
    private RectTransform mark;
    private Text binding;
    private Button cast;
    private static readonly Color Ink = new Color32(31, 60, 82, 255);
    private static readonly Color Blue = new Color32(38, 121, 171, 255);
    private static readonly Color Paper = new Color32(238, 246, 250, 255);
    private static readonly Color Gold = new Color32(255, 211, 92, 255);
    private static readonly Color SlotColor = new Color32(65, 101, 131, 255);
    private static readonly Color SlotHover = new Color32(87, 151, 108, 255);

    public MapSkillUI(RectTransform hud, Font uiFont, PlayerSkills player, SkillEffectPlayer effects, Action toggle)
    {
        skills = player;
        fx = effects;
        font = uiFont;
        canvas = hud;
        var bar = Box(hud, "SkillBar", -368, -62, 356, 52, new Color32(19, 44, 68, 232));
        bar.anchorMin = bar.anchorMax = Vector2.right;
        var open = Art(bar, "SkillButton", 5, 5, 81, 25);
        Click(open, toggle);
        Label(bar, "[ K ]", 6, 30, 79, 18, 13, Gold);
        for (int i = 0; i < masks.Length; i++) masks[i] = Resources.Load<Texture2D>("MSC/UI/SkillCool" + i);
        for (int i = 0; i < 6; i++)
        {
            int slot = i;
            var tile = Box(bar, "Slot", 90 + 44*i, 4, 42, 44, SlotColor);
            slots[i] = tile;
            slotFills[i] = tile.GetComponent<Image>();
            Click(tile.GetComponent<Image>(), () => skills.TryCast(skills.Bar[slot]));
            icons[i] = Icon(tile, 5, 4, 0);
            shade[i] = Icon(tile, 5, 4, 0);
            seconds[i] = Label(tile, "", 1, 3, 40, 32, 14, Color.white);
            Label(tile, (i + 1).ToString(), 0, 28, 14, 16, 12, Gold).gameObject.AddComponent<Outline>();
        }

        window = Rect(hud, "Skills", 0, 0, 572, 405);
        window.anchorMin = window.anchorMax = window.pivot = Vector2.one * 0.5f;
        window.anchoredPosition = Vector2.zero;
        book = Art(window, "SkillBook", 0, 0, 175, 289).rectTransform;
        book.localScale = Vector3.one * 1.4f;
        detail = Box(window, "Description", 251, 0, 321, 405, Ink);
        jobs = Box(window, "Jobs", 0, 0, 572, 405, Ink);
        ButtonAt(jobs, "返回", 494, 6, 68, 25, () => jobs.gameObject.SetActive(false));
        Label(jobs, "选择职业查看技能和动作", 10, 4, 300, 28, 15, Color.white, true);
        int index = 0;
        foreach (int job in MapSkillBook.Entries.Select(s => s.job).Distinct().Where(MapSkillBook.IsPlayerJob))
        {
            int id = job;
            ButtonAt(jobs, JobName(job), 6 + index%7 * 80, 38 + index/7 * 33, 77, 29,
                () => Browse(id), 12);
            index++;
        }
        dragGhost = Box(canvas, "SkillDragGhost", 0, 0, 44, 44, new Color(0.08f, 0.18f, 0.28f, 0.92f));
        dragGhost.anchorMin = dragGhost.anchorMax = dragGhost.pivot = Vector2.one * 0.5f;
        dragGhost.GetComponent<Image>().raycastTarget = false;
        dragIcon = Icon(dragGhost, 6, 6, 0);
        dragIcon.raycastTarget = false;
        dragGhost.gameObject.SetActive(false);
        Close();
    }

    public void Refresh()
    {
        for (int i = 0; i < 6; i++)
        {
            var skill = skills.Bar[i];
            int id = skill?.id ?? 0;
            if (ids[i] != id) { fx.SetIcon(icons[i], id); ids[i] = id; }
            float left = skills.Cooldown(skill);
            shade[i].enabled = left > 0;
            if (left > 0)
            {
                float fraction = left * 1000f / Mathf.Max(1, skill.cooltimeMs);
                shade[i].texture = masks[Mathf.Clamp((int)((1 - fraction) * 16), 0, 15)];
            }
            seconds[i].text = left > 0 ? Mathf.CeilToInt(left).ToString() : "";
        }
        if (window.gameObject.activeSelf && cast != null)
            cast.interactable = skills.CanUse(selected) && !skills.Casting && skills.Cooldown(selected) <= 0;
    }

    public void Toggle()
    {
        if (window.gameObject.activeSelf) { Close(); return; }
        window.SetAsLastSibling();
        window.gameObject.SetActive(true);
        Browse(-1);
    }

    public void Reload()
    {
        if (!window.gameObject.activeSelf) return;
        CancelDrag();
        Browse(-1);
    }

    public void Close()
    {
        CancelDrag();
        window.gameObject.SetActive(false);
        if (previewFx != null) previewFx.Stop();
    }

    internal static string JobName(int id)
    {
        if (id == 0) return "新手";
        if (id == 1000) return "初心者";
        if (id == 2000) return "战神新手";
        if (id == 2001) return "龙神新手";
        if (id >= 2100) return (id >= 2200 ? "龙神" : "战神") + " " + id;
        if (id >= 1100 && id <= 1511)
            return new[] { "魂骑士", "炎术士", "风灵使者", "夜行者", "奇袭者" }[id / 100 - 11] + " " + id;
        return JobCatalog.JobName(id);
    }
    private static string Name(Entry s) => string.IsNullOrEmpty(s.name) ? "技能 " + s.id : s.name;
    private static string Kind(Entry s) => !s.Active ? (s.id % 10000 < 1000 ? "被动" : "特殊") :
        s.Offensive ? "攻击" : "辅助";

    private void Browse(int job)
    {
        jobs.gameObject.SetActive(false);
        mine = job < 0;
        list.Clear();
        if (mine) list.AddRange(MapSkillBook.ForJob(skills.Job, int.MaxValue, true).Select(skills.Preferred));
        else list.AddRange(MapSkillBook.Entries.Where(s => s.job == job));
        if (list.Count == 0) return;
        var first = list.Find(s => s.Active) ?? list[0];
        page = list.IndexOf(first) / 4;
        Select(first);
    }

    private void Turn(int direction)
    {
        page = (page + direction + Pages) % Pages;
        Select(list[page * 4]);
    }

    private int Pages => (list.Count + 3) / 4;

    private void Select(Entry skill)
    {
        selected = skill;
        Clear(book);
        Clear(detail);
        ButtonAt(book, "我的技能", 4, 24, 70, 17, () => Browse(-1), 10);
        ButtonAt(book, "职业图鉴", 76, 24, 70, 17, () => jobs.gameObject.SetActive(true), 10);
        ButtonAt(book, "×", 151, 3, 19, 16, Close, 12);
        Label(book, JobName(skill.job), 47, 58, 116, 24, 12, Color.white);
        for (int i = 0; i < 4 && page * 4 + i < list.Count; i++)
        {
            Entry s = list[page * 4 + i];
            var row = Box(book, "Skill", 5, 93 + 41*i, 164, 39, s == skill ? new Color32(190, 228, 251, 255) : Paper);
            Click(row.GetComponent<Image>(), () => Select(s));
            if (s.Active && skills.CanUse(s)) DragSource(row, s);
            Icon(row, 3, 3, s.id);
            Label(row, Name(s), 39, 2, 124, 17, 11, Ink, true);
            Label(row, Kind(s) + "    Lv." + s.level, 39, 19, 124, 17, 10, Blue, true);
        }
        Label(book, "－", 61, 264, 52, 16, 11, Ink);
        ButtonAt(book, "<", 116, 265, 15, 16, () => Turn(-1), 11);
        Label(book, (page + 1) + "/" + Pages, 131, 265, 24, 16, 9, Ink);
        ButtonAt(book, ">", 155, 265, 15, 16, () => Turn(1), 11);
        Describe();
    }

    private void Describe()
    {
        Entry s = selected;
        bool canUse = skills.CanUse(s);
        Label(detail, Name(s), 12, 4, 206, 31, 17, Gold, true);
        Label(detail, "Lv." + s.level, 234, 4, 49, 31, 13, Color.white);
        if (s.ranks != null && s.ranks.Length > 1)
        {
            void ChangeLevel(int delta)
            {
                int index = list.IndexOf(s);
                list[index] = s.AtLevel(s.level + delta);
                Select(list[index]);
            }
            ButtonAt(detail, "-", 210, 7, 24, 24, () => ChangeLevel(-1)).interactable = s.level > 1;
            ButtonAt(detail, "+", 284, 7, 24, 24, () => ChangeLevel(1)).interactable = s.level < s.ranks[s.ranks.Length - 1].level;
        }
        var info = SkillCatalog.Instance.Get(s.id);
        string desc = (info?.desc ?? "").Replace("\\n", "\n").Replace("#c", "").Replace("#", "");
        var body = Box(detail, "SkillInfo", 7, 36, 307, 118, Paper);
        var text = Label(body, desc.Trim(), 9, 4, 289, 80, 13, Ink, true);
        text.alignment = TextAnchor.UpperLeft;
        text.resizeTextForBestFit = true;
        text.resizeTextMinSize = 10;
        text.resizeTextMaxSize = 13;
        string value = s.fixedDamage > 0 ? "固定伤害 " + s.fixedDamage :
            s.damage > 0 ? s.damage + "% × " + s.attackCount :
            s.restore > 0 ? "恢复 " + s.restore + " HP" :
            s.speed > 0 ? "速度 +" + s.speed + "%" : Kind(s);
        Label(body, "MP " + s.mpCon + "     " + value + (s.cooltimeMs > 0 ? "     冷却 " + s.cooltimeMs/1000 + " 秒" : ""),
            7, 85, 293, 26, 14, Blue);
        var stage = Box(detail, "Preview", 7, 159, 307, 128, new Color32(64, 95, 128, 255));
        stage.gameObject.AddComponent<RectMask2D>();
        Box(stage, "Floor", 0, 112, 307, 16, new Color32(44, 73, 99, 255));
        mark = Rect(stage, "Aim", 230, 80, 0, 0);
        if (s.id == 1121008 || s.id == 11111004)
        {
            ButtonAt(stage, "单手", 4, 4, 40, 21, () => PreviewWeapon(JobCatalog.WeaponSword), 11);
            ButtonAt(stage, "双手", 48, 4, 40, 21, () => PreviewWeapon(JobCatalog.WeaponTwoHandSword), 11);
        }
        if (s.Offensive) Label(mark, "◎", -16, -16, 32, 32, 25, Gold);
        var actor = Rect(stage, "Doll", s.Offensive ? 91 : 153, 112, 0, 0);
        actor.pivot = Vector2.one * 0.5f;
        var doll = actor.gameObject.AddComponent<MapleCharacterRenderer>();
        doll.SetFacing(false);
        preview = actor.gameObject.AddComponent<MapleCharacterAnimator>();
        previewFx = actor.gameObject.AddComponent<SkillEffectPlayer>();
        ButtonAt(detail, "试放", 8, 293, 88, 31, Preview).interactable = s.CanPreview;
        cast = ButtonAt(detail, canUse ? "施放" : "不可施放", 102, 293, 90, 31, () => skills.TryCast(s));
        cast.interactable = canUse;
        ButtonAt(detail, "关闭", 226, 293, 87, 31, Close);
        binding = Label(detail, canUse ? "拖到技能栏或点数字装配" : (s.CanPreview ? "仅供试放" : "仅供查看"), 8, 326, 305, 29, 13, Color.white);
        for (int i = 0; i < 6; i++)
        {
            int slot = i;
            ButtonAt(detail, (i+1).ToString(), 9 + 51*i, 357, 46, 37, () =>
            {
                skills.Assign(s, slot);
                binding.text = Name(s) + "  已绑定 " + (slot+1);
                Refresh();
            }).interactable = canUse;
        }
        Preview();
    }

    private void Preview() => PreviewWeapon(0);

    private void PreviewWeapon(int weapon)
    {
        var look = skills.PreviewLook;
        if (look == null) return;
        if (!mine && selected.job != 0)
        {
            int job = selected.job;
            if (job >= 1100 && job <= 1511) job -= 1000;
            look.weaponId = job >= 2200 ? JobCatalog.WeaponWand :
                job >= 2100 ? JobCatalog.WeaponPolearm : JobCatalog.WeaponForJob(job);
        }
        if (weapon > 0) look.weaponId = weapon;
        previewFx.Stop();
        preview.Configure(look);
        preview.playRate = 1f;
        preview.Play("stand1");
        if (selected.CanPreview) previewFx.StartCoroutine(Demonstrate(selected, look.weaponId));
    }

    private IEnumerator Demonstrate(Entry s, int weapon)
    {
        int level = skills.Level;
        yield return SkillActions.Perform(s, weapon, level, preview, previewFx, (stage, lines) =>
        {
            if (s.Offensive) previewFx.Strike(s, level, stage, () => mark.position, null);
        });
        preview.Play("stand1");
    }

    private static void Clear(RectTransform rt)
    {
        foreach (Transform child in rt)
        {
            child.gameObject.SetActive(false);
            UnityEngine.Object.Destroy(child.gameObject);
        }
    }

    private void DragSource(RectTransform row, Entry skill)
    {
        var trigger = row.gameObject.AddComponent<EventTrigger>();
        if (trigger.triggers == null) trigger.triggers = new List<EventTrigger.Entry>();
        AddTrigger(trigger, EventTriggerType.BeginDrag, e => BeginDrag(skill, e));
        AddTrigger(trigger, EventTriggerType.Drag, DragMove);
        AddTrigger(trigger, EventTriggerType.EndDrag, e => EndDrag(skill, e));
    }

    private static void AddTrigger(EventTrigger trigger, EventTriggerType type, Action<PointerEventData> action)
    {
        var entry = new EventTrigger.Entry { eventID = type };
        entry.callback.AddListener(data => action((PointerEventData)data));
        trigger.triggers.Add(entry);
    }

    private void BeginDrag(Entry skill, PointerEventData e)
    {
        if (!skills.CanUse(skill)) return;
        CancelDrag();
        dragging = skill;
        fx.SetIcon(dragIcon, skill.id);
        dragGhost.gameObject.SetActive(true);
        dragGhost.SetAsLastSibling();
        MoveGhost(e);
    }

    private void DragMove(PointerEventData e)
    {
        if (dragging == null) return;
        MoveGhost(e);
        HighlightSlot(SlotAt(e.position, e.pressEventCamera));
    }

    private void EndDrag(Entry skill, PointerEventData e)
    {
        if (dragging == null) return;
        int slot = SlotAt(e.position, e.pressEventCamera);
        if (slot >= 0 && skills.CanUse(skill))
        {
            skills.Assign(skill, slot);
            Refresh();
            if (binding != null && selected != null && selected.id == skill.id)
                binding.text = Name(skill) + "  已装配到技能栏 " + (slot + 1);
        }
        CancelDrag();
    }

    private void CancelDrag()
    {
        dragging = null;
        if (dragGhost != null) dragGhost.gameObject.SetActive(false);
        HighlightSlot(-1);
    }

    private void MoveGhost(PointerEventData e)
    {
        if (dragGhost == null || canvas == null) return;
        if (RectTransformUtility.ScreenPointToLocalPointInRectangle(canvas, e.position, e.pressEventCamera,
                out Vector2 local))
            dragGhost.anchoredPosition = local;
    }

    private int SlotAt(Vector2 screen, Camera eventCamera)
    {
        for (int i = 0; i < slots.Length; i++)
            if (slots[i] != null && RectTransformUtility.RectangleContainsScreenPoint(slots[i], screen, eventCamera))
                return i;
        return -1;
    }

    private void HighlightSlot(int slot)
    {
        if (slot == hoverSlot) return;
        hoverSlot = slot;
        for (int i = 0; i < slotFills.Length; i++)
            if (slotFills[i] != null) slotFills[i].color = i == slot ? SlotHover : SlotColor;
    }

    private static Button Click(Graphic graphic, Action action)
    {
        var button = graphic.gameObject.AddComponent<Button>();
        button.targetGraphic = graphic;
        button.onClick.AddListener(() => action());
        button.navigation = new Navigation { mode = Navigation.Mode.None };
        return button;
    }

    private Button ButtonAt(Transform parent, string title, float x, float y, float w, float h, Action action, int size = 14)
    {
        var rt = Box(parent, title, x, y, w, h, Blue);
        Label(rt, title, 0, 0, w, h, size, Color.white);
        return Click(rt.GetComponent<Image>(), action);
    }

    private Text Label(Transform parent, string value, float x, float y, float w, float h, int size, Color color, bool left = false)
    {
        var label = MapChat.Label(parent, value, font, x, y, w, h, size, color);
        if (left) label.alignment = TextAnchor.MiddleLeft;
        return label;
    }

    private RawImage Icon(Transform parent, float x, float y, int id)
    {
        var image = Rect(parent, "Icon", x, y, 32, 32).gameObject.AddComponent<RawImage>();
        fx.SetIcon(image, id);
        return image;
    }

    private static RawImage Art(Transform parent, string path, float x, float y, float w, float h)
    {
        var image = Rect(parent, path, x, y, w, h).gameObject.AddComponent<RawImage>();
        image.texture = Resources.Load<Texture2D>("MSC/UI/" + path);
        return image;
    }
}
