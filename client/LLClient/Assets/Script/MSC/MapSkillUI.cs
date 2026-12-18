using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Entry = MapSkillBook.Entry;
using static MapCashShop;

internal sealed class MapSkillUI
{
    private readonly PlayerSkills skills;
    private readonly Action<int> promote;
    private readonly SkillEffectPlayer fx;
    private readonly Font font;
    private readonly RectTransform canvas;
    private readonly RectTransform window, book, detail;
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

    private int displayedLevel;
    private int filter;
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

    public MapSkillUI(RectTransform hud, Font uiFont, PlayerSkills player, SkillEffectPlayer effects, Action toggle, Action<int> onPromote)
    {
        skills = player;
        promote = onPromote;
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
            Click(tile.GetComponent<Image>(), () => skills.UseSlot(slot));
            icons[i] = Icon(tile, 5, 4, 0);
            shade[i] = Icon(tile, 5, 4, 0);
            badges[i] = Label(tile,"",23,27,18,16,11,Gold);
            badges[i].gameObject.AddComponent<Outline>();
            seconds[i] = Label(tile, "", 1, 3, 40, 32, 14, Color.white);
            Label(tile, (i + 1).ToString(), 0, 28, 14, 16, 12, Gold).gameObject.AddComponent<Outline>();
        }

        texture = Resources.Load<Texture2D>("MSC/UI/SkillWindow");
        var sheet = JsonUtility.FromJson<Sheet>(Resources.Load<TextAsset>("MSC/UI/SkillWindowData").text);
        foreach (var r in sheet.regions) atlas[r.key]=r;
        foreach (var tip in sheet.tips) hints[tip.id]=tip.levels;
        foreach (var title in sheet.titles) bookNames[title.id]=title.title;
        dragons=sheet.dragons;
        window = Rect(hud, "Skills", 0, 0, 175, 289);
        window.anchorMin = window.anchorMax = window.pivot = Vector2.one * 0.5f;
        window.anchoredPosition = Vector2.zero;
        book = Box(window,"SkillBook",0,0,175,289,Color.clear);
        Listen(book,EventTriggerType.Scroll,Wheel);
        detail = Box(window, "Description", 175, 0, 321, 405, Ink);
        macro = Box(window,"Macro",175,0,207,289,Color.clear);
        Listen(macro,EventTriggerType.Scroll,ComboWheel);
        tooltip = Box(window,"SkillHint",178,0,240,220,new Color32(23,35,51,247));
        tooltip.GetComponent<Image>().raycastTarget=false;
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
            badges[i].text = skills.Binding(i)>0 ? "M"+skills.Binding(i) : "";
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
        if (!window.gameObject.activeSelf) return;
        if (Extended) AnimateDragon();
        skills.EditingName = nameInput!=null && nameInput.isFocused && macro.gameObject.activeSelf;
        Fit();
        if (displayedLevel != skills.Level)
        {
            if (selected != null) Select(selected);
            else if (list.Count>0) DrawBook();
            else Browse(-1);
        }
        if (detail.gameObject.activeSelf && cast != null)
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
        HideSides();
        window.gameObject.SetActive(false);
        if (previewFx != null) previewFx.Stop();
    }

    internal static string JobName(int id)
    {
        if (id == 0 || id == 1000 || id == 2000 || id == 2001) return "未转职";
        if (id >= 2100) return (id >= 2200 ? "龙神" : "战神") + (id%100==0 ? "" : " " + id);
        if (id >= 1100 && id <= 1511)
            return new[] { "魂骑士", "炎术士", "风灵使者", "夜行者", "奇袭者" }[id / 100 - 11] + (id%100==0 ? "" : " " + id);
        return JobCatalog.JobName(id);
    }
    private static string Name(Entry s) => string.IsNullOrEmpty(s.name) ? "技能 " + s.id : s.name;
    private static string Kind(Entry s) => !s.Active ? (s.id % 10000 < 1000 ? "被动" : "特殊") :
        s.Offensive ? "攻击" : "辅助";

    private void Browse(int job)
    {
        if (job < 0)
        {
            HideSides();
            group=firstGroup=0;
            lastCombo=-1;
            jobs.Clear();
            for(int j=skills.Job;MapSkillBook.IsPlayerJob(j);j=MapSkillBook.ParentJob(j))jobs.Insert(0,j);
            job=skills.Job;
        }
        filter = job;
        firstRow=0;
        selected=null;
        if(previewFx!=null) previewFx.Stop();
        detail.gameObject.SetActive(false);
        list.Clear();
        foreach (var entry in skills.Available)
            if (entry.job == job) list.Add(entry);
        if (list.Count == 0)
        {
            selected = null;
            detail.gameObject.SetActive(true);
            detail.anchoredPosition=Vector2.zero;
            window.sizeDelta=new Vector2(321,405);
            Clear(book);
            Clear(detail);
            displayedLevel = skills.Level;
            Label(detail, skills.Level < 10 ? "达到 10 级后可选择一转职业" : "选择一转职业（确认后不能更改）",
                10, 20, 301, 36, 16, Gold);
            int index = 0;
            foreach (int id in JobCatalog.FirstJobs)
            {
                int jobId = id;
                ButtonAt(detail, JobName(id), 10 + index % 2 * 153, 68 + index / 2 * 43, 146, 34,
                    () => ConfirmJob(jobId), 13).interactable = skills.Level >= 10;
                index++;
            }
            ButtonAt(detail, "关闭", 115, 346, 90, 31, Close);
            return;
        }
        DrawBook();
    }

    private void ConfirmJob(int job)
    {
        Clear(detail);
        Label(detail, "确定转职为 " + JobName(job) + "？", 8, 118, 305, 40, 17, Gold);
        Label(detail, "转职后无法重新选择", 8, 163, 305, 31, 14, Color.white);
        ButtonAt(detail, "返回", 48, 219, 100, 35, () => Browse(-1));
        ButtonAt(detail, "确定转职", 173, 219, 100, 35, () => promote(job));
    }

    private void Select(Entry skill)
    {
        if (macro.gameObject.activeSelf) return;
        if (previewFx != null) previewFx.Stop();
        selected = skill;
        detail.gameObject.SetActive(true);
        Clear(detail);
        DrawBook();
        Describe();
    }

    private void Describe()
    {
        Entry entry = selected;
        int rank = skills.RankOf(entry.id);
        Entry s = entry.AtLevel(Mathf.Max(1, rank));
        bool canUse = skills.CanUse(s);
        Label(detail, Name(s), 10, 4, 158, 31, 15, Gold, true);
        Label(detail, "Lv." + rank + "/" + entry.level, 168, 4, 71, 31, 13, Color.white);
        string reason = skills.UpgradeBlock(entry);
        ButtonAt(detail, "加点 +1", 242, 6, 70, 25, () =>
        {
            Raise(entry);
        }, 13).interactable = reason == null;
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
        Label(body, (rank == 0 ? "预览 Lv.1   " : "") + "MP " + s.mpCon + "     " + value + (s.cooltimeMs > 0 ? "     冷却 " + s.cooltimeMs/1000 + " 秒" : ""),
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
        ButtonAt(detail, "收起", 226, 293, 87, 31, () => { HideSides(); DrawBook(); });
        string hint = reason ?? (canUse ? "拖动技能或点击数字绑定" : "点击加点学习技能");
        binding = Label(detail, "剩余 SP " + skills.Remaining + "    " + hint, 8, 326, 305, 29, 13, Color.white);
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
        if (weapon > 0) look.weaponId = weapon;
        previewFx.Stop();
        preview.Configure(look);
        preview.playRate = 1f;
        preview.Play("stand1");
        if (selected.CanPreview) previewFx.StartCoroutine(Demonstrate(selected.AtLevel(Mathf.Max(1, skills.RankOf(selected.id))), look.weaponId));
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

    [Serializable] private class Region { public string key; public int x,y,w,h; }
    [Serializable] private class Tip { public int id; public string[] levels; }
    [Serializable] private class Title { public int id; public string title; }
    [Serializable] private class DragonFrame { public int job,x,y,ms; public string key; }
    [Serializable] private class Sheet
    {
        public Region[] regions;
        public Tip[] tips;
        public Title[] titles;
        public DragonFrame[] dragons;
    }
    private readonly Dictionary<int,string> bookNames = new Dictionary<int,string>();
    private readonly List<DragonFrame> frames = new List<DragonFrame>();
    private DragonFrame[] dragons;
    private RawImage dragon;
    private float nextFrame, dragonScale, dragonX, dragonY;
    private int dragonIndex;
    private string BookName => bookNames.TryGetValue(filter,out var name) ? name : JobName(filter);

    private void DrawDragon()
    {
        frames.Clear();
        float left=0,right=0,top=0,bottom=0;
        foreach(var frame in dragons)
        {
            if(frame.job!=filter)continue;
            Region r=atlas[frame.key];
            if(frames.Count==0) { left=-frame.x; top=-frame.y; right=r.w-frame.x; bottom=r.h-frame.y; }
            left=Mathf.Min(left,-frame.x);
            top=Mathf.Min(top,-frame.y);
            right=Mathf.Max(right,r.w-frame.x);
            bottom=Mathf.Max(bottom,r.h-frame.y);
            frames.Add(frame);
        }
        if(frames.Count==0)return;
        dragonScale=Mathf.Min(1f,206f/(right-left),121f/(bottom-top));
        dragonX=142f-(left+right)*0.5f*dragonScale;
        dragonY=102f-(top+bottom)*0.5f*dragonScale;
        dragon=SpriteAt(book,frames[0].key,0,0);
        dragonIndex=0;
        nextFrame=0;
        AnimateDragon();
    }

    private void AnimateDragon()
    {
        if(dragon==null || frames.Count==0 || Time.unscaledTime<nextFrame)return;
        var f=frames[dragonIndex];
        var r=atlas[f.key];
        SetPicture(dragon,f.key);
        dragon.rectTransform.sizeDelta=new Vector2(r.w,r.h)*dragonScale;
        dragon.rectTransform.anchoredPosition=new Vector2(dragonX-f.x*dragonScale,f.y*dragonScale-dragonY);
        nextFrame=Time.unscaledTime+f.ms*0.001f;
        dragonIndex=(dragonIndex+1)%frames.Count;
    }

    private void DragonHint()
    {
        var bubble=Box(book,"DragonHint",57,40,174,36,new Color32(255,255,245,243));
        var next=list.Find(s=>skills.UpgradeBlock(s)==null);
        string hint=next!=null ? "可以学习 "+Name(next)+"，试试看吧！" : "现在是"+BookName+"，还剩 "+skills.Remaining+" 点技能点。";
        Label(bubble,hint,4,1,166,34,11,Ink);
        Click(bubble.GetComponent<Image>(),()=>UnityEngine.Object.Destroy(bubble.gameObject));
        UnityEngine.Object.Destroy(bubble.gameObject,3f);
    }
    private readonly Dictionary<string,Region> atlas = new Dictionary<string,Region>();
    private readonly Dictionary<int,string[]> hints = new Dictionary<int,string[]>();
    private readonly Texture2D texture;
    private readonly RectTransform macro, tooltip;
    private readonly List<int> jobs = new List<int>();
    private readonly RectTransform[] sockets = new RectTransform[15];
    private readonly Text[] badges = new Text[6];
    private int firstRow, group, firstGroup, comboDrag = -1;
    private InputField nameInput;
    private int lastCombo=-1;
    private float lastComboTime;
    private bool Extended => skills.Job >= 2200 && skills.Job <= 2218;
    private int Width => Extended ? 285 : 175;
    private int Height => Extended ? 306 : 289;
    private int Columns => Extended ? 2 : 1;
    private int MaxScroll => Mathf.Max(0, (list.Count - 4 + Columns - 1) / Columns);
    private float Scale => Mathf.Clamp(1f / canvas.GetComponent<Canvas>().scaleFactor, 1f, 1.6f);
    private bool SideOpen => detail.gameObject.activeSelf || macro.gameObject.activeSelf;

    private void Fit()
    {
        if(list.Count==0)
        {
            window.localScale=Vector3.one*Mathf.Min(Scale,canvas.rect.height/405f,canvas.rect.width/321f);
            window.anchoredPosition=Vector2.zero;
            return;
        }
        float scale = Scale;
        float side = detail.gameObject.activeSelf ? 321 : macro.gameObject.activeSelf ? (Extended ? 180 : 207) : 0;
        float height = detail.gameObject.activeSelf ? 405 : Height;
        scale = Mathf.Min(scale, canvas.rect.width / (Width + side), canvas.rect.height / height);
        window.localScale = Vector3.one * scale;
        Vector2 pos = window.anchoredPosition;
        float x = canvas.rect.width * 0.5f - Width * scale * 0.5f;
        float y = canvas.rect.height * 0.5f - Height * scale * 0.5f;
        window.anchoredPosition = new Vector2(Mathf.Clamp(pos.x, -x, x-side*scale),
            Mathf.Clamp(pos.y, -y+(height-Height)*scale, y));
    }

    private RawImage SpriteAt(Transform parent, string key, float x, float y, float w=0, float h=0)
    {
        Region r = atlas[key];
        var image = Rect(parent, key, x, y, w > 0 ? w : r.w, h > 0 ? h : r.h).gameObject.AddComponent<RawImage>();
        image.raycastTarget = false;
        SetPicture(image, key);
        return image;
    }

    private void SetPicture(RawImage image, string key)
    {
        Region r = atlas[key];
        image.texture = texture;
        image.uvRect = new UnityEngine.Rect((float)r.x/texture.width, (float)r.y/texture.height, (float)r.w/texture.width, (float)r.h/texture.height);
    }

    private static void Listen(RectTransform node, EventTriggerType type, Action<PointerEventData> fn)
    {
        var trigger = node.GetComponent<EventTrigger>() ?? node.gameObject.AddComponent<EventTrigger>();
        AddTrigger(trigger, type, fn);
    }

    private void SmallButton(Transform parent, string key, int x, int y, Action action, bool enabled=true)
    {
        bool arrow = key=="Prev" || key=="Next";
        var image = SpriteAt(parent,key+(enabled?"0":arrow?"2":"3"),x,y);
        image.raycastTarget = true;
        var rt = image.rectTransform;
        Listen(rt,EventTriggerType.Scroll,parent==macro?(Action<PointerEventData>)ComboWheel:Wheel);
        if (!enabled) return;
        Click(image,action).transition = Selectable.Transition.None;
        Listen(rt,EventTriggerType.PointerEnter,_=>SetPicture(image,key+"1"));
        Listen(rt,EventTriggerType.PointerExit,_=>SetPicture(image,key+"0"));
        Listen(rt,EventTriggerType.PointerDown,_=>SetPicture(image,key+(arrow?"1":"2")));
        Listen(rt,EventTriggerType.PointerUp,_=>SetPicture(image,key+"0"));
    }

    private void ScrollBar(RectTransform panel,int x,int y,int h,int value,int max,Action<int> change)
    {
        var track = SpriteAt(panel,"Scroll0",x,y,15,h);
        track.raycastTarget = true;
        int travel = h - 51;
        var thumb = SpriteAt(panel,"Scroll1",x,y+13+(max>0?value*travel/max:0));
        thumb.enabled = max > 0;
        int pending=value;
        void Move(PointerEventData e)
        {
            if(max==0 || !RectTransformUtility.ScreenPointToLocalPointInRectangle(track.rectTransform,e.position,e.pressEventCamera,out var p))return;
            pending=Mathf.Clamp(Mathf.RoundToInt((-p.y-25)*max/travel),0,max);
            thumb.rectTransform.anchoredPosition=new Vector2(x,-y-13-pending*travel/max);
        }
        Listen(track.rectTransform,EventTriggerType.PointerDown,Move);
        Listen(track.rectTransform,EventTriggerType.Drag,Move);
        Listen(track.rectTransform,EventTriggerType.PointerUp,e=>{Move(e);if(pending!=value)change(pending);});
        Listen(track.rectTransform,EventTriggerType.Scroll,panel==macro?(Action<PointerEventData>)ComboWheel:Wheel);
        SmallButton(panel,"Prev",x,y,()=>change(value-1),value>0);
        SmallButton(panel,"Next",x,y+h-13,()=>change(value+1),value<max);
    }

    private void Scroll(int offset)
    {
        int next = Mathf.Clamp(offset,0,MaxScroll);
        if (firstRow==next) return;
        firstRow=next;
        DrawBook();
    }

    private void DrawBook()
    {
        tooltip.gameObject.SetActive(false);
        displayedLevel = skills.Level;
        Clear(book);
        string prefix = Extended ? "Ex" : "";
        window.sizeDelta = book.sizeDelta = new Vector2(Width,Height);
        detail.anchoredPosition = macro.anchoredPosition = new Vector2(Width,0);
        if (Extended)
        {
            SpriteAt(book,"ExBg0",0,0);
            SpriteAt(book,"ExBg1",6,20);
            DrawDragon();
            SmallButton(book,"Talk",12,28,DragonHint);
            Label(book,BookName,69,25,148,17,12,Ink);
        }
        else
        {
            Art(book,"SkillBook",0,0,175,289).raycastTarget=false;
            int icon = atlas.ContainsKey("Job"+filter) ? filter : jobs[0];
            if (atlas.ContainsKey("Job"+icon)) SpriteAt(book,"Job"+icon,12,55,26,30);
            Label(book,BookName,49,65,110,14,12,Color.white,true);
        }
        SmallButton(book,"Close",Width-20,6,Close);
        var handle = Box(book,"DragBar",0,0,Width-22,21,Color.clear);
        Listen(handle,EventTriggerType.Drag,e=>{
            window.anchoredPosition+=e.delta/canvas.GetComponent<Canvas>().scaleFactor;
            Fit();
        });
        int count=Extended?11:5, width=Extended?25:34, edge=Extended?3:4;
        for(int i=0;i<count;i++)
        {
            int id=i>0 && i<=jobs.Count ? jobs[i-1] : -1;
            string key=prefix+(id==filter?"Select":"Normal");
            var tab=Box(book,"Tab"+i,(Extended?6:3)+i*width,Extended?199:23,width,19,Color.clear);
            SpriteAt(tab,key+"L",0,0);
            SpriteAt(tab,key+"C",edge,0,width-edge*2,19);
            SpriteAt(tab,key+"R",width-edge,0);
            Region number=atlas[key+i];
            var label=SpriteAt(tab,key+i,(width-number.w)/2,(19-number.h)/2);
            if(id<0) label.color=new Color(1,1,1,0.35f);
            else Click(tab.GetComponent<Image>(),()=>Browse(id));
        }
        int left=Extended?11:7, top=Extended?220:99, wide=Extended?123:141;
        for (int i=0;i<4;i++)
        {
            int index=firstRow*Columns+i;
            int x=left+(i%Columns)*125, y=top+i/Columns*40;
            if (i+Columns<4) SpriteAt(book,prefix+"Line0",x,y+37);
            if (index>=list.Count) continue;
            Entry s=list[index];
            int rank=skills.RankOf(s.id);
            var bg=SpriteAt(book,prefix+"Row"+(selected==s?"1":"0"),x,y);
            var row=bg.rectTransform;
            bg.raycastTarget=true;
            Listen(row,EventTriggerType.PointerClick,e=>{
                if(e.button==PointerEventData.InputButton.Right) Select(s);
                else if(e.clickCount==2 && skills.CanUse(s)) skills.TryCast(s);
                else SetPicture(bg,prefix+"Row1");
            });
            if (skills.CanUse(s)) DragSource(row,s);
            var pic=Icon(row,2,2,s.id);
            string state=rank==0?"iconDisabled":"icon";
            fx.SetIcon(pic,s.id,state);
            Listen(row,EventTriggerType.PointerEnter,_=>{
                fx.SetIcon(pic,s.id,"iconMouseOver");
                if(dragging==null && !SideOpen)ShowTip(s);
            });
            Listen(row,EventTriggerType.PointerExit,_=>{
                if(selected!=s)SetPicture(bg,prefix+"Row0");
                fx.SetIcon(pic,s.id,state);
                tooltip.gameObject.SetActive(false);
            });
            Listen(row,EventTriggerType.Scroll,Wheel);
            Label(row,Name(s),40,2,wide-42,14,12,Color.black,true);
            Label(row,rank.ToString(),40,20,60,14,12,Color.black,true);
            SmallButton(row,"Up",Extended?108:124,20,()=>Raise(s),skills.UpgradeBlock(s)==null);
        }
        ScrollBar(book,Extended?262:152,Extended?220:98,Extended?75:155,firstRow,MaxScroll,Scroll);
        Label(book,skills.Remaining.ToString(),Extended?82:81,Extended?174:267,30,14,12,Color.black);
        ButtonAt(book,macro.gameObject.activeSelf?"收起":"技能组合",Extended?224:119,Extended?171:264,49,18,ToggleMacro,11);
        Fit();
    }

    private void Wheel(PointerEventData e) => Scroll(firstRow-(int)Mathf.Sign(e.scrollDelta.y));

    private void Raise(Entry entry)
    {
        if (!skills.Upgrade(entry)) return;
        if (detail.gameObject.activeSelf && selected!=null) Select(selected);
        else DrawBook();
    }

    private void ShowTip(Entry s)
    {
        Clear(tooltip);
        int rank=skills.RankOf(s.id);
        string desc=(SkillCatalog.Instance.Get(s.id)?.desc??"").Replace("\\n","\n").Replace("#c","").Replace("#","");
        string Info(int n)
        {
            if(hints.TryGetValue(s.id,out var lines) && n<=lines.Length && !string.IsNullOrEmpty(lines[n-1]))
                return lines[n-1].Replace("\\n","\n");
            var a=s.AtLevel(n);
            return Kind(s)+"  MP "+a.mpCon+(a.damage>0?"  攻击力 "+a.damage+"%":"");
        }
        string body=desc;
        if(rank>0)body+="\n\n[当前等级 "+rank+"]\n"+Info(rank);
        if(rank<s.level)body+="\n\n[下一级 "+(rank+1)+"]\n"+Info(rank+1);
        string reason=skills.UpgradeBlock(s);
        if(reason!=null)body+="\n"+reason;
        body+=skills.CanUse(s)?"\n双击施放，右键试放，拖动绑定":"\n右键查看详情";
        Label(tooltip,Name(s),8,6,224,21,14,Gold);
        Icon(tooltip,10,33,s.id);
        var text=Label(tooltip,body,50,32,181,245,12,Color.white,true);
        text.alignment=TextAnchor.UpperLeft;
        text.horizontalOverflow=HorizontalWrapMode.Wrap;
        text.resizeTextForBestFit=true;
        text.resizeTextMinSize=9;
        text.resizeTextMaxSize=12;
        float height=Mathf.Clamp(text.preferredHeight+46,82,288);
        text.rectTransform.sizeDelta=new Vector2(181,height-40);
        tooltip.sizeDelta=new Vector2(240,height);
        tooltip.anchoredPosition=new Vector2(Width+3,0);
        float scale=window.localScale.x;
        float right=(canvas.rect.width/2-window.anchoredPosition.x)/scale-Width/2f;
        if(right<243)
        {
            float left=(canvas.rect.width/2+window.anchoredPosition.x)/scale-Width/2f;
            tooltip.anchoredPosition=left>right ? new Vector2(-Mathf.Min(243,left),0) :
                new Vector2(Width+right-240,0);
        }
        tooltip.gameObject.SetActive(true);
    }

    private void HideSides()
    {
        if(previewFx!=null) previewFx.Stop();
        skills.EditingName=false;
        detail.gameObject.SetActive(false);
        macro.gameObject.SetActive(false);
        tooltip.gameObject.SetActive(false);
        selected=null;
    }

    private void ToggleMacro()
    {
        bool open=!macro.gameObject.activeSelf;
        HideSides();
        macro.gameObject.SetActive(open);
        if(open) DrawCombos();
        DrawBook();
    }

    private void DrawCombos()
    {
        Clear(macro);
        System.Array.Clear(sockets,0,sockets.Length);
        macro.sizeDelta=new Vector2(Extended?180:207,Height);
        if(Extended)
        {
            SpriteAt(macro,"ExMacro0",0,0);
            SpriteAt(macro,"ExMacro1",5,22);
            SpriteAt(macro,"ExMacro2",8,27);
        }
        else
        {
            SpriteAt(macro,"Macro0",0,0);
            SpriteAt(macro,"Macro5",17,49);
            SpriteAt(macro,"Macro6",17,188);
            SpriteAt(macro,"Macro1",17,195);
            Label(macro,"拖入技能，双击组合施放",8,22,191,18,11,Ink);
            ScrollBar(macro,185,54,125,firstGroup,2,ScrollCombos);
        }
        SmallButton(macro,"Close",Extended?161:188,6,ToggleMacro);
        int start=Extended?0:firstGroup;
        for(int i=0;i<(Extended?5:3);i++)
        {
            int g=start+i;
            int x=Extended?10:17,y=Extended?30+i*41:53+i*45;
            if(group==g) SpriteAt(macro,Extended?"ExMacro3":"Macro2",x-2,y-2);
            if(!Extended)
            {
                SpriteAt(macro,"Macro3",x,y);
                SpriteAt(macro,"Macro4",x+126,y);
            }
            Entry first=null;
            for(int j=0;j<3;j++)
            {
                int slot=j;
                var node=Box(macro,"ComboSlot",x+3+j*(Extended?34:37),y+(Extended?0:3),32,32,Color.clear);
                sockets[g*3+j]=node;
                var entry=skills.ComboSkill(g,j);
                if(entry!=null)
                {
                    if(first==null)first=entry;
                    Icon(node,0,0,entry.id);
                }
                Listen(node,EventTriggerType.PointerClick,e=>{
                    if(e.button==PointerEventData.InputButton.Right)
                    {
                        skills.Combos[g].ids[slot]=0;
                        skills.SaveCombo(g);
                    }
                    group=g;
                    DrawCombos();
                });
                Listen(node,EventTriggerType.Scroll,ComboWheel);
            }
            var output=Box(macro,"ComboResult",x+(Extended?124:129),y+(Extended?0:3),32,32,Color.clear);
            if(first!=null)
            {
                Icon(output,0,0,first.id);
                Entry lead=first;
                Listen(output,EventTriggerType.BeginDrag,e=>{ BeginDrag(lead,e); comboDrag=g; });
                Listen(output,EventTriggerType.Drag,DragMove);
                Listen(output,EventTriggerType.EndDrag,e=>EndDrag(lead,e));
            }
            Listen(output,EventTriggerType.PointerClick,e=>{
                if (first!=null && e.button==PointerEventData.InputButton.Left &&
                    lastCombo==g && Time.unscaledTime-lastComboTime<0.4f)
                {
                    lastCombo=-1;
                    skills.PlayCombo(g);
                    return;
                }
                lastCombo=g;
                lastComboTime=Time.unscaledTime;
                if(group!=g){ group=g; DrawCombos(); }
            });
            Listen(output,EventTriggerType.Scroll,ComboWheel);
        }
        var combo=skills.Combos[group];
        for(int j=0;j<3;j++)
        {
            var entry=skills.ComboSkill(group,j);
            if(entry==null)continue;
            Icon(macro,Extended?13:22,Extended?241:200,entry.id);
            break;
        }
        var field=Box(macro,"ComboName",Extended?51:59,Extended?259:215,Extended?110:117,17,Color.white);
        nameInput=field.gameObject.AddComponent<InputField>();
        nameInput.targetGraphic=field.GetComponent<Image>();
        nameInput.textComponent=Label(field,"",2,0,field.sizeDelta.x-4,17,12,Ink,true);
        nameInput.textComponent.supportRichText=false;
        nameInput.textComponent.resizeTextForBestFit=false;
        nameInput.textComponent.horizontalOverflow=HorizontalWrapMode.Overflow;
        nameInput.characterLimit=12;
        nameInput.onValidateInput=(_,__,ch)=>ch=='|' || ch=='<' || ch=='>' ? '\0' : ch;
        nameInput.text=combo.name??"";
        nameInput.onEndEdit.AddListener(value=>{
            combo.name=value.Trim();
            skills.EditingName=false;
            int owner=System.Array.IndexOf(skills.Combos,combo);
            if(owner>=0) skills.SaveCombo(owner);
        });
        int cy=Extended?280:241;
        var checkbox=Box(macro,"Shout",Extended?9:16,cy,Extended?107:166,16,Color.clear);
        SpriteAt(checkbox,combo.shout?"Check1":"Check0",Extended?0:150,2);
        Label(checkbox,"施放时喊出名称",Extended?15:0,0,Extended?91:148,16,11,Ink);
        Click(checkbox.GetComponent<Image>(),()=>{
            combo.shout=!combo.shout;
            skills.SaveCombo(group);
            DrawCombos();
        });
        ButtonAt(macro,"保存",Extended?120:154,Extended?280:265,46,17,()=>{
            combo.name=nameInput.text.Trim();
            skills.SaveCombo(group);
            DrawCombos();
        },11);
    }

    private void ComboWheel(PointerEventData e)
    {
        if(!Extended)ScrollCombos(firstGroup-(int)Mathf.Sign(e.scrollDelta.y));
    }

    private void ScrollCombos(int n)
    {
        firstGroup=Mathf.Clamp(n,0,2);
        group=Mathf.Clamp(group,firstGroup,firstGroup+2);
        DrawCombos();
    }

    private bool DropCombo(Entry skill,PointerEventData e)
    {
        if(!macro.gameObject.activeSelf || comboDrag>=0 || !skills.CanUse(skill)) return false;
        for(int i=0;i<sockets.Length;i++)
        {
            if(sockets[i]==null || !RectTransformUtility.RectangleContainsScreenPoint(sockets[i],e.position,e.pressEventCamera))continue;
            group=i/3;
            skills.Combos[group].ids[i%3]=skill.id;
            skills.SaveCombo(group);
            DrawCombos();
            return true;
        }
        return false;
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
        var trigger = row.GetComponent<EventTrigger>() ?? row.gameObject.AddComponent<EventTrigger>();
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
        tooltip.gameObject.SetActive(false);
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
        if (DropCombo(skill,e)) { CancelDrag(); return; }
        if (slot >= 0 && skills.CanUse(skill))
        {
            if (comboDrag>=0) skills.BindCombo(comboDrag,slot);
            else skills.Assign(skill, slot);
            Refresh();
            if (binding != null && selected != null && selected.id == skill.id)
                binding.text = Name(skill) + "  已装配到技能栏 " + (slot + 1);
        }
        CancelDrag();
    }

    private void CancelDrag()
    {
        dragging = null;
        comboDrag = -1;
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
        label.resizeTextForBestFit=true;
        label.resizeTextMinSize=Mathf.Min(9,size);
        label.resizeTextMaxSize=size;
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
