using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// 横版地图（Back / Tile / Obj / Foothold / Portal / Ladder / Life）的运行时入口。
///
/// 结构：
///   GameMapMode
///   ├── MapWorld      GameMapView（SpriteRenderer 铺地图，换图时整体重建）
///   ├── PlayerRoot    PlayerWalker（世界坐标，脚底原点）
///   │   └── DollCanvas  世界空间 Canvas（纸娃娃是 uGUI Image），1 单位 = 100 地图像素
///   └── HudCanvas     Overlay Canvas（状态文字 / 回桌宠按钮 / 传送门提示）
///
/// 操作：←/A →/D 走，↑/W 上梯子·踩传送门，↓/S 下梯子，空格/Alt 跳，Q/E 缩放，R 回出生点。
/// </summary>
public class GameMapBootstrap : MonoBehaviour
{
    [Header("地图")]
    public int mapId = 100000000;
    public float zoom = 1f;

    [Header("角色")]
    public bool female;

    /// <summary>角色职业 / 等级（来自账号角色数据），技能栏按职业出。</summary>
    public int characterJob;
    public int characterLevel = 1;

    /// <summary>账号角色数值（等级/经验/HP/MP/属性/AP），地图里升级和消耗都在它上面算。</summary>
    public MapInitialStats initialStats;

    /// <summary>地图里的运行时数值（GameClient 定时回写服务端用）。</summary>
    public PlayerStats Stats
    {
        get { return stats; }
    }

    /// <summary>外部传入的纸娃娃外观（登录后的角色）。为 null 时用默认外观。</summary>
    [System.NonSerialized] public MapleCharacterLook externalLook;
    [System.NonSerialized] public Vector2? resumePosition;

    public bool TryGetPosition(out Vector2Int point)
    {
        point = default;
        if (view == null || view.Map == null || walker == null || view.SpriteCount == 0) return false;
        point = Vector2Int.RoundToInt(walker.Position);
        return true;
    }

    private MapModeMenu modeMenu;
    private MapPetWindow petMask;
    private bool petMode;

    private GameMapView view;
    private PlayerWalker walker;
    private PlayerCombat combat;
    private PlayerSkills skills;
    private PlayerStats stats;
    private SkillEffectPlayer effectPlayer;
    private MapCameraFollow follow;
    private MapleCharacterAnimator animator;
    private MapleCharacterRenderer dollRenderer;
    private MapleCharacterLook activeLook;
    private Camera cam;
    private RectTransform hudCanvas;
    private Text hud;
    private MapVitals vitals;
    private Text prompt;
    private MapSkillUI skillUI;
    private MapGmUI gmUI;

    private GameObject talkPanel;
    private Text talkName;
    private Text talkBody;

    private MapBagUI bag;
    private MapInventory inventory;
    private MapCashShop shop;
    [System.NonSerialized] public GameClient client;
    private MapOnline online;
    private bool chatting;

    public void OnMapPacket(ushort cmd, string body) => online?.Packet(cmd, body);
    public void MapMessage(string kind, string name, string text) => online?.Message(kind, name, text);

    public void Disconnected()
    {
        if (salon != null) CloseTalk();
        online?.Leave(false);
        online?.Message("系统", "", "连接已断开，请重新登录");
        online = null;
        if (chatting) EndChat();
        if (view != null)
            foreach (var mob in view.Actors) mob.Offline();
    }

    private void LateUpdate()
    {
        if (view == null || view.Map == null || walker == null || activeLook == null) return;
        if (shop != null && shop.IsOpen) return;
        online?.Tick(activeLook);
        walker.CheckOfflineContact();
        vitals?.Refresh(stats);
        skillUI?.Refresh();
    }

    private void EndChat()
    {
        online?.CancelInput();
        chatting = false;
        if (walker != null) walker.SetInputBlocked(talkingNpc != null || (shop != null && shop.IsOpen));
    }

    private MapActor talkingNpc;
    private MapHairSalon salon;
    private string[] talkLines;
    private int talkIndex;

    private static readonly Vector2 ReferenceViewport = new Vector2(960f, 540f);

    private void Start()
    {
        try
        {
            Build();
        }
        catch (System.Exception e)
        {
            Debug.LogException(e);
            ShowFatal("地图初始化异常：\n" + e.GetType().Name + ": " + e.Message +
                      "\n\n完整堆栈看 Console");
        }
    }

    /// <summary>换外观（角色数据晚到 / 换装后调用）。</summary>
    public void RefreshLook(MapleCharacterLook look)
    {
        externalLook = look;
        if (look != null) activeLook = look;
        if (stats != null && activeLook != null && client != null)
        {
            inventory = new MapInventory(stats, activeLook, client.MapInventoryKey);
            bag?.Bind(inventory);
        }
        if (animator != null && activeLook != null)
        {
            animator.Configure(activeLook);
            animator.Play("stand1", true);
        }
        if (combat != null && activeLook != null)
            combat.Configure(view, walker, animator, activeLook, stats);
        ConfigureSkills();
    }

    private void Build()
    {
        if (GameObject.Find("MapCanvas") != null)
        {
            Debug.LogWarning("[GameMap] 场景里已经有 MapCanvas，跳过重复构建");
            return;
        }

        cam = EnsureCamera();
        EnsureEventSystem();
        var font = LoadFont();

        BuildWorld();
        BuildPlayer();
        BuildHud(font);

        Debug.Log("[GameMap] 开始加载地图 " + mapId);
        if (resumePosition.HasValue)
        {
            var point = resumePosition.Value;
            resumePosition = null;
            var saved = Resources.Load<TextAsset>("MSC/Map/" + mapId) != null ? MapData.Load(mapId) : null;
            var bounds = saved?.Data.bounds;
            if (bounds != null && point.x >= bounds.left && point.x <= bounds.right &&
                point.y >= bounds.top && point.y <= bounds.bottom)
            {
                LoadMap(mapId, null, saved, point);
                return;
            }
            mapId = 100000000;
        }
        LoadMap(mapId, null);
    }

    // ------------------------------------------------------------------
    // 世界 / 角色 / UI
    // ------------------------------------------------------------------
    private void BuildWorld()
    {
        var go = new GameObject("MapWorld");
        go.transform.SetParent(transform, false);
        view = go.AddComponent<GameMapView>();
        view.Zoom = zoom;
        view.onActorKilled = OnActorKilled;
    }

    private void BuildPlayer()
    {
        // 纸娃娃的每个部位都是 uGUI Image，必须挂在 Canvas 下；
        // 用一个 1:100 的世界空间 Canvas，让 Canvas 像素 = 地图像素。
        var root = new GameObject("PlayerRoot");
        root.transform.SetParent(transform, false);

        var canvasGo = new GameObject("DollCanvas", typeof(RectTransform), typeof(Canvas));
        canvasGo.transform.SetParent(root.transform, false);
        var canvas = canvasGo.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.sortingOrder = GameMapView.ActorOrderBase;
        var rt = canvasGo.GetComponent<RectTransform>();
        rt.sizeDelta = new Vector2(120f, 120f);
        rt.localScale = new Vector3(1f / GameMapView.PixelsPerUnit, 1f / GameMapView.PixelsPerUnit, 1f);
        rt.localPosition = Vector3.zero;

        var renderer = canvasGo.AddComponent<MapleCharacterRenderer>();
        dollRenderer = renderer;
        animator = canvasGo.AddComponent<MapleCharacterAnimator>();
        activeLook = externalLook != null ? externalLook : BuildDefaultLook();
        // 技能特效和纸娃娃共用这张 1:100 的世界空间 Canvas：
        // WZ 的 origin（脚下）/ 手部锚点都是画布像素，直接对得上。
        effectPlayer = canvasGo.AddComponent<SkillEffectPlayer>();
        effectPlayer.anchorOffset = Vector2.zero;
        effectPlayer.scale = 1f;

        walker = root.AddComponent<PlayerWalker>();
        combat = root.AddComponent<PlayerCombat>();
        skills = root.AddComponent<PlayerSkills>();
        skills.Announce = text => client?.Send(GameClient.Cmd.C2S_CHAT, text);
        stats = root.AddComponent<PlayerStats>();
        stats.Configure(initialStats);
        inventory = new MapInventory(stats, activeLook, client?.MapInventoryKey);
        animator.Configure(activeLook);
        view.BindPlayerCanvas(canvas);

        follow = gameObject.AddComponent<MapCameraFollow>();
        follow.view = view;
        follow.target = walker;
        follow.cam = cam;
    }

    private MapleCharacterLook BuildDefaultLook()
    {
        var look = new MapleCharacterLook();
        look.SetDefault(female);
        return look;
    }

    private void ConfigureSkills()
    {
        if (skills == null || activeLook == null) return;
        skills.Configure(view, walker, animator, effectPlayer, activeLook, stats, characterJob, client?.MapInventoryKey ?? "offline");
    }

    private void ToggleSkills()
    {
        if (talkingNpc != null || chatting || (shop != null && shop.IsOpen)) return;
        gmUI?.Close();
        bag?.Close();
        skillUI?.Toggle();
    }

    internal void GmStatus(string message) => gmUI?.ShowResult(message);

    internal void ApplyServerEquipment(string ids, bool show)
    {
        if (inventory == null) return;
        int added = inventory.MergeServerEquipment(ids);
        bag?.Refresh();
        if (!show) return;
        bag?.ShowEquipmentTab();
        GmStatus("服务器已确认，背包新增 " + added + " 件装备");
    }

    internal void ApplyGmResult(string[] f)
    {
        if (stats == null || gmUI == null) return;
        if (f[2] == "equip" && f.Length == 4)
        {
            ApplyServerEquipment(f[3], true);
            return;
        }
        if (f[2] == "job" && f.Length == 4 && int.TryParse(f[3], out int job))
        {
            stats.job = job;
            OnProgressChanged(true);
            GmStatus("已切换职业：" + MapSkillUI.JobName(job) + "，按 K 分配技能点");
            return;
        }
        if (f[2] != "max" || f.Length != 15) { GmStatus("服务器返回格式错误"); return; }
        var values = new int[12];
        for (int i = 0; i < values.Length; i++)
            if (!int.TryParse(f[i + 3], out values[i])) { GmStatus("服务器属性格式错误"); return; }
        bool changedJob = stats.job != values[11];
        stats.level = values[0]; stats.exp = values[1];
        stats.hp = values[2]; stats.maxHp = values[3];
        stats.mp = values[4]; stats.maxMp = values[5];
        stats.str = values[6]; stats.dex = values[7]; stats.intStat = values[8];
        stats.luk = values[9]; stats.ap = values[10]; stats.job = values[11];
        OnProgressChanged(changedJob);
        GmStatus("已满级 Lv." + stats.level + "，HP/MP 已回满");
    }

    private void OnProgressChanged(bool jobChanged)
    {
        if (stats == null) return;
        if (jobChanged)
        {
            characterJob = stats.job;
            stats.ApplyEquipment(activeLook);
            ConfigureSkills();
            skillUI?.Reload();
        }
        client?.SyncMapProgress();
        bag?.Refresh();
    }

    private void BuildHud(Font font)
    {
        var canvasGo = new GameObject("MapCanvas", typeof(RectTransform), typeof(Canvas),
            typeof(CanvasScaler), typeof(GraphicRaycaster));
        canvasGo.transform.SetParent(transform, false);
        var canvas = canvasGo.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 100;
        var scaler = canvasGo.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = ReferenceViewport;
        scaler.matchWidthOrHeight = 0.5f;
        hudCanvas = canvasGo.GetComponent<RectTransform>();

        vitals = new MapVitals(hudCanvas, font);
        var hudGo = new GameObject("Hud", typeof(RectTransform), typeof(Text));
        hudGo.transform.SetParent(hudCanvas, false);
        var hudRt = hudGo.GetComponent<RectTransform>();
        hudRt.anchorMin = new Vector2(0f, 1f);
        hudRt.anchorMax = new Vector2(0f, 1f);
        hudRt.pivot = new Vector2(0f, 1f);
        hudRt.anchoredPosition = new Vector2(14f, -92f);
        hudRt.sizeDelta = new Vector2(880f, 76f);
        hud = hudGo.GetComponent<Text>();
        hud.font = font;
        hud.fontSize = 14;
        hudGo.AddComponent<Shadow>().effectDistance = new Vector2(1, -1);
        hud.alignment = TextAnchor.UpperLeft;
        hud.color = new Color(1f, 1f, 1f, 0.92f);
        hud.raycastTarget = false;
        hud.horizontalOverflow = HorizontalWrapMode.Overflow;
        hud.verticalOverflow = VerticalWrapMode.Overflow;

        var promptGo = new GameObject("Prompt", typeof(RectTransform), typeof(Text));
        promptGo.transform.SetParent(hudCanvas, false);
        var promptRt = promptGo.GetComponent<RectTransform>();
        promptRt.anchorMin = new Vector2(0.5f, 0f);
        promptRt.anchorMax = new Vector2(0.5f, 0f);
        promptRt.pivot = new Vector2(0.5f, 0f);
        promptRt.anchoredPosition = new Vector2(0f, 70f);
        promptRt.sizeDelta = new Vector2(600f, 40f);
        prompt = promptGo.GetComponent<Text>();
        prompt.font = font;
        prompt.fontSize = 22;
        prompt.alignment = TextAnchor.MiddleCenter;
        prompt.color = new Color(1f, 0.95f, 0.55f, 0.95f);
        prompt.raycastTarget = false;

        skillUI = new MapSkillUI(hudCanvas, font, skills, effectPlayer, ToggleSkills, id =>
        {
            if (stats.level < 10 || MapSkillBook.IsPlayerJob(stats.job) ||
                System.Array.IndexOf(JobCatalog.FirstJobs, id) < 0) return;
            stats.job = id;
            OnProgressChanged(true);
        });
        if (client != null && client.CanUseGm)
        {
            gmUI = new MapGmUI(hudCanvas, font, stats, client.RequestGm);
            BuildGmButton(font);
        }
        client?.Send(GameClient.Cmd.C2S_GM_ACTION, "sync");

        if (client != null) online = new MapOnline(client, view, walker, animator, hudCanvas, font, cam);
        if (client != null)
        {
            modeMenu = new MapModeMenu(transform, cam, font, SwitchDisplayMode);
            BuildModeButton(font);
        }

        BuildTalkPanel(font);

        // 背包 / 装备（I 开关）
        bag = gameObject.AddComponent<MapBagUI>();
        bag.Build(hudCanvas, font, stats, inventory, ToggleBag, EquipmentChanged, () => OpenShop(true));
        shop = new MapCashShop(hudCanvas, font, () => OpenShop(false), CloseShop,
            () => animator.Configure(activeLook));
    }

    private void OpenShop(bool closet)
    {
        if (shop == null || shop.IsOpen || talkingNpc != null || view.Map == null) return;
        EndChat();
        gmUI?.Close();
        if (!shop.Open(activeLook, closet))
        {
            view.ShowText(PlayerWorld() + Vector3.up, "商城数据暂不可用", Color.yellow);
            return;
        }
        online?.Leave();
        skillUI?.Close();
        bag.Close();
        walker.ConsumeNpcRequest();
        walker.ConsumePortalRequest();
        walker.SetInputBlocked(true);
    }

    private void CloseShop()
    {
        if (shop == null || !shop.IsOpen) return;
        shop.Hide();
        if (walker != null) walker.SetInputBlocked(talkingNpc != null);
    }

    private void OnDisable()
    {
        modeMenu?.Close();
        if (petMode) SwitchDisplayMode(false);
        bag?.Close();
        gmUI?.Close();
        skillUI?.Close();
        online?.Leave();
        if (chatting) EndChat();
        CloseShop();
    }

    /// <summary>底部对话框：NPC 名字 + 台词，↑/空格 继续，Esc 关掉。</summary>
    private void BuildTalkPanel(Font font)
    {
        talkPanel = new GameObject("TalkPanel", typeof(RectTransform), typeof(Image));
        talkPanel.transform.SetParent(hudCanvas, false);
        var panelRt = talkPanel.GetComponent<RectTransform>();
        panelRt.anchorMin = new Vector2(0.08f, 0f);
        panelRt.anchorMax = new Vector2(0.92f, 0f);
        panelRt.pivot = new Vector2(0.5f, 0f);
        panelRt.anchoredPosition = new Vector2(0f, 52f);
        panelRt.sizeDelta = new Vector2(0f, 132f);
        var bg = talkPanel.GetComponent<Image>();
        bg.color = new Color(0.02f, 0.03f, 0.05f, 0.82f);
        bg.raycastTarget = false;

        var nameGo = new GameObject("TalkName", typeof(RectTransform), typeof(Text));
        nameGo.transform.SetParent(talkPanel.transform, false);
        var nameRt = nameGo.GetComponent<RectTransform>();
        nameRt.anchorMin = new Vector2(0f, 1f);
        nameRt.anchorMax = new Vector2(1f, 1f);
        nameRt.pivot = new Vector2(0f, 1f);
        nameRt.offsetMin = new Vector2(16f, -34f);
        nameRt.offsetMax = new Vector2(-16f, -6f);
        talkName = nameGo.GetComponent<Text>();
        talkName.font = font;
        talkName.fontSize = 20;
        talkName.fontStyle = FontStyle.Bold;
        talkName.alignment = TextAnchor.MiddleLeft;
        talkName.color = new Color(1f, 0.85f, 0.35f);
        talkName.raycastTarget = false;

        var bodyGo = new GameObject("TalkBody", typeof(RectTransform), typeof(Text));
        bodyGo.transform.SetParent(talkPanel.transform, false);
        var bodyRt = bodyGo.GetComponent<RectTransform>();
        bodyRt.anchorMin = new Vector2(0f, 0f);
        bodyRt.anchorMax = new Vector2(1f, 1f);
        bodyRt.offsetMin = new Vector2(16f, 26f);
        bodyRt.offsetMax = new Vector2(-16f, -38f);
        talkBody = bodyGo.GetComponent<Text>();
        talkBody.font = font;
        talkBody.fontSize = 19;
        talkBody.alignment = TextAnchor.UpperLeft;
        talkBody.color = new Color(0.95f, 0.97f, 1f);
        talkBody.raycastTarget = false;
        talkBody.horizontalOverflow = HorizontalWrapMode.Wrap;
        talkBody.verticalOverflow = VerticalWrapMode.Overflow;

        var hintGo = new GameObject("TalkHint", typeof(RectTransform), typeof(Text));
        hintGo.transform.SetParent(talkPanel.transform, false);
        var hintRt = hintGo.GetComponent<RectTransform>();
        hintRt.anchorMin = new Vector2(1f, 0f);
        hintRt.anchorMax = new Vector2(1f, 0f);
        hintRt.pivot = new Vector2(1f, 0f);
        hintRt.anchoredPosition = new Vector2(-16f, 6f);
        hintRt.sizeDelta = new Vector2(360f, 24f);
        var hint = hintGo.GetComponent<Text>();
        hint.font = font;
        hint.fontSize = 15;
        hint.alignment = TextAnchor.MiddleRight;
        hint.color = new Color(0.7f, 0.75f, 0.85f);
        hint.text = "↑/空格 继续    Esc 关闭";
        hint.raycastTarget = false;

        talkPanel.SetActive(false);
    }

    private void BuildGmButton(Font font)
    {
        var go = new GameObject("GmButton", typeof(RectTransform), typeof(Image), typeof(Button));
        go.transform.SetParent(hudCanvas, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = rt.anchorMax = new Vector2(1f, 1f);
        rt.pivot = new Vector2(1f, 1f);
        rt.anchoredPosition = new Vector2(-142f, -10f);
        rt.sizeDelta = new Vector2(64f, 40f);

        var img = go.GetComponent<Image>();
        img.color = new Color(0.32f, 0.21f, 0.12f, 0.94f);
        var btn = go.GetComponent<Button>();
        btn.targetGraphic = img;
        btn.navigation = new Navigation { mode = Navigation.Mode.None };
        btn.onClick.AddListener(() =>
        {
            skillUI?.Close();
            bag?.Close();
            gmUI?.Toggle();
        });

        var textGo = new GameObject("Text", typeof(RectTransform), typeof(Text));
        textGo.transform.SetParent(go.transform, false);
        var tr = textGo.GetComponent<RectTransform>();
        tr.anchorMin = Vector2.zero;
        tr.anchorMax = Vector2.one;
        tr.offsetMin = Vector2.zero;
        tr.offsetMax = Vector2.zero;
        var text = textGo.GetComponent<Text>();
        text.font = font;
        text.fontSize = 19;
        text.alignment = TextAnchor.MiddleCenter;
        text.color = new Color(1f, 0.86f, 0.48f);
        text.text = "GM";
        text.raycastTarget = false;
    }

    private void BuildModeButton(Font font)
    {
        var go = new GameObject("DesktopModeButton", typeof(RectTransform), typeof(Image), typeof(Button));
        go.transform.SetParent(hudCanvas, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = rt.anchorMax = new Vector2(1f, 1f);
        rt.pivot = new Vector2(1f, 1f);
        rt.anchoredPosition = new Vector2(-14f, -10f);
        rt.sizeDelta = new Vector2(120f, 40f);

        var img = go.GetComponent<Image>();
        img.color = new Color(0.12f, 0.14f, 0.18f, 0.92f);
        var btn = go.GetComponent<Button>();
        btn.targetGraphic = img;
        btn.navigation = new Navigation { mode = Navigation.Mode.None };
        btn.onClick.AddListener(() => SwitchDisplayMode(true));

        var textGo = new GameObject("Text", typeof(RectTransform), typeof(Text));
        textGo.transform.SetParent(go.transform, false);
        var tr = textGo.GetComponent<RectTransform>();
        tr.anchorMin = Vector2.zero;
        tr.anchorMax = Vector2.one;
        tr.offsetMin = Vector2.zero;
        tr.offsetMax = Vector2.zero;
        var text = textGo.GetComponent<Text>();
        text.font = font;
        text.fontSize = 20;
        text.alignment = TextAnchor.MiddleCenter;
        text.color = Color.white;
        text.text = "桌宠模式";
        text.raycastTarget = false;
    }

    // ------------------------------------------------------------------
    // 出错时别只留一片黑：把原因写在屏幕中间
    // ------------------------------------------------------------------    /// <summary>F9：把关键状态打到 Console，黑屏时靠它定位。</summary>
    private void DumpDebugStatus()
    {
        var camInfo = cam != null
            ? string.Format("cam=({0:F2},{1:F2},{2:F2}) ortho={3} size={4:F2} clear={5} enabled={6} mask={7}",
                cam.transform.position.x, cam.transform.position.y, cam.transform.position.z,
                cam.orthographic, cam.orthographicSize, cam.clearFlags, cam.enabled, cam.cullingMask)
            : "cam=null";
        Debug.Log(string.Format(
            "[GameMap][F9] map={0} sprites={1} actors={2} player=({3:F0},{4:F0}) viewport={5}x{6} zoom={7:0.0}\n{8}",
            mapId, view != null ? view.SpriteCount : -1,
            view != null ? view.Actors.Count : -1,
            walker != null ? walker.Position.x : 0f, walker != null ? walker.Position.y : 0f,
            Screen.width, Screen.height, view != null ? view.Zoom : 0f, camInfo));
    }

    private Text fatalText;

    private void ShowFatal(string message)
    {
        Debug.LogError("[GameMap] " + message.Replace("\n", " "));
        if (hudCanvas == null) return;
        if (fatalText == null)
        {
            var go = new GameObject("FatalError", typeof(RectTransform), typeof(Text));
            go.transform.SetParent(hudCanvas, false);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = new Vector2(880f, 260f);
            fatalText = go.GetComponent<Text>();
            fatalText.font = LoadFont();
            fatalText.fontSize = 22;
            fatalText.alignment = TextAnchor.MiddleCenter;
            fatalText.color = new Color(1f, 0.45f, 0.45f, 1f);
            fatalText.raycastTarget = false;
            fatalText.horizontalOverflow = HorizontalWrapMode.Wrap;
            fatalText.verticalOverflow = VerticalWrapMode.Overflow;
        }
        fatalText.text = message;
    }

    // ------------------------------------------------------------------
    // 换图
    // ------------------------------------------------------------------
    /// <summary>加载一张地图并把角色放到 portalName 指定的传送门（null = 出生点）。</summary>
    public void LoadMap(int newMapId, string portalName)
    {
        LoadMap(newMapId, portalName, MapData.Load(newMapId), null);
    }

    private void LoadMap(int newMapId, string portalName, MapData data, Vector2? resume)
    {
        if (data == null)
        {
            ShowFatal("地图数据加载失败：Resources/MSC/Map/" + newMapId +
                      "\n先跑 Assets/Editor/export_map.py 导出这张图");
            return;
        }

        online?.Leave();
        if (chatting) EndChat();
        CloseShop();
        gmUI?.Close();
        bag?.Close();
        var previous = view.Map;
        mapId = newMapId;
        CloseTalk();
        view.Clear();
        view.Build(data);

        if (view.SpriteCount == 0)
        {
            ShowFatal("地图 " + newMapId + " 一个 Sprite 都没建出来\n" +
                      "可能原因：Resources/MSC/Map/" + newMapId + "/ 下的 PNG 没导入完，\n" +
                      "或者 ItemStats/贴图导入设置把图缩掉了（看 Console 的警告）");
            return;
        }

        Vector2 spawn = resume ?? data.Data.spawn;
        float spawnX = spawn.x;
        float spawnY = spawn.y;
        if (!string.IsNullOrEmpty(portalName))
        {
            var portal = view.FindPortal(portalName);
            if (portal != null)
            {
                spawnX = portal.x;
                spawnY = portal.y;
            }
        }

        walker.Configure(view, dollRenderer, animator, stats);
        walker.TeleportTo(spawnX, spawnY, resume.HasValue);
        if (combat != null) combat.Configure(view, walker, animator, activeLook, stats);
        skillUI?.Close();
        ConfigureSkills();
        if (follow != null) follow.Snap();

        // 换图后释放上一张图的 Sprite 缓存（贴图资源由 Resources 自己管）
        if (previous != null && !ReferenceEquals(previous, data)) previous.Release();

        Debug.Log(string.Format("[GameMap] {0} ({1}) back {2} / tile {3} / obj {4} / foothold {5} / portal {6} / life {7}",
            data.Data.mapId, data.Data.info != null ? data.Data.info.mapMark : "",
            data.Data.backs.Length, data.Data.tiles.Length, data.Data.objs.Length,
            data.Data.footholds.Length, data.Data.portals.Length, data.Data.life.Length));
    }

    // ------------------------------------------------------------------
    internal void SwitchDisplayMode(bool pet)
    {
        modeMenu?.Close();
        if (petMode == pet || (pet && (updateBlocked || talkingNpc != null || shop.IsOpen))) return;
        if (pet)
        {
            petMask = cam.GetComponent<MapPetWindow>() ?? cam.gameObject.AddComponent<MapPetWindow>();
            if (!petMask.Prepare())
            {
                petMask.enabled = false;
                view.ShowText(PlayerWorld() + Vector3.up, "当前设备无法显示桌宠遮罩", Color.yellow);
                return;
            }
            if (chatting) EndChat();
            bag?.Close();
            skillUI?.Close();
            gmUI?.Close();
        }
        petMode = pet;
        if (petMask != null) petMask.enabled = pet;
        follow.PetFocus = pet;
        follow.Snap();
        hudCanvas.gameObject.SetActive(!pet);
        if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
        client?.ApplyMapWindow(pet);
    }

    private bool updateBlocked, restorePetAfterUpdate;
    internal void SetUpdateBlocked(bool blocked)
    {
        if (blocked)
        {
            modeMenu?.Close();
            if (petMode)
            {
                restorePetAfterUpdate = true;
                SwitchDisplayMode(false);
            }
        }
        updateBlocked = blocked;
        if (!blocked && restorePetAfterUpdate)
        {
            restorePetAfterUpdate = false;
            SwitchDisplayMode(true);
        }
        if (walker != null) walker.SetInputBlocked(blocked || chatting || talkingNpc != null || (shop != null && shop.IsOpen));
    }

    private void Update()
    {
        if (view == null || walker == null) return;
        if (updateBlocked)
        {
            if (!walker.InputBlocked) walker.SetInputBlocked(true);
            return;
        }

        if (shop != null && shop.IsOpen)
        {
            shop.Tick();
            return;
        }
        if (talkingNpc != null)
        {
            if (salon != null) { salon.Tick(); return; }
            if (Input.GetKeyDown(KeyCode.Escape)) { CloseTalk(); return; }
            if (Input.GetKeyDown(KeyCode.UpArrow) || Input.GetKeyDown(KeyCode.W) ||
                Input.GetKeyDown(KeyCode.Space) || Input.GetKeyDown(KeyCode.Return) ||
                Input.GetKeyDown(KeyCode.KeypadEnter))
                AdvanceTalk();
            return;
        }

        modeMenu?.Tick(petMode, PlayerWorld());
        if (petMode)
        {
            // 只屏蔽不可见的对话面板，传送和世界模式走同一条路径。
            walker.ConsumeNpcRequest();
            if (TryEnterPortal()) return;
            CollectDrops();
            return;
        }
        if (skills.EditingName)
        {
            walker.SetInputBlocked(true);
            chatting = true;
            walker.ConsumeNpcRequest();
            walker.ConsumePortalRequest();
            return;
        }
        if (online != null && online.InputTick())
        {
            if (!chatting)
            {
                chatting = true;
                walker.SetInputBlocked(true);
                walker.ConsumeNpcRequest();
                walker.ConsumePortalRequest();
            }
            return;
        }
        if (chatting) EndChat();
        if (Input.GetKeyDown(KeyCode.B)) { OpenShop(false); return; }
        if (Input.GetKeyDown(KeyCode.Q)) view.SetZoom(view.Zoom - 0.1f);
        if (Input.GetKeyDown(KeyCode.E)) view.SetZoom(view.Zoom + 0.1f);
        if (Input.GetKeyDown(KeyCode.K)) ToggleSkills();
        if (Input.GetKeyDown(KeyCode.Escape))
        {
            if (gmUI != null && gmUI.IsOpen) gmUI.Close();
            else if (bag != null && bag.IsOpen) bag.Close();
            else skillUI?.Close();
        }
        if (Input.GetKeyDown(KeyCode.I)) ToggleBag();
        if (Input.GetKeyDown(KeyCode.F9)) DumpDebugStatus();

        // TransparentWindow 会把所有相机的背景刷成「透明黑」，地图模式下会看起来全黑，
        // 这里每帧把不透明的背景色按回来（回桌宠后本组件不再 Update，透明照旧）。
        if (cam != null && cam.backgroundColor.a < 0.98f)
            cam.backgroundColor = new Color(0.10f, 0.12f, 0.16f, 1f);

        // 视口按「高 540 地图像素」换算，窗口越大看到的范围越大，角色比例保持不变
        float aspect = Screen.height > 0 ? Screen.width / (float)Screen.height : 16f / 9f;
        if (follow != null)
            follow.ViewportSize = new Vector2(ReferenceViewport.y * aspect, ReferenceViewport.y);

        if (TryEnterPortal()) return;

        var npc = walker.ConsumeNpcRequest();
        if (npc != null)
        {
            OpenTalk(npc);
            return;
        }

        CollectDrops();
        UpdateHud();
    }

    // ------------------------------------------------------------------
    // 经验 / 金币
    // ------------------------------------------------------------------
    private bool TryEnterPortal()
    {
        var portal = walker.ConsumePortalRequest();
        if (!GameMapView.IsUsablePortal(portal)) return false;
        var data = MapData.Load(portal.tm);
        if (data == null)
        {
            view.ShowText(PlayerWorld() + Vector3.up * 0.65f, "地图未开放", Color.yellow);
            return true;
        }
        modeMenu?.Close();
        LoadMap(portal.tm, portal.tn, data, null);
        return true;
    }

    private Vector3 PlayerWorld()
    {
        return new Vector3(walker.Position.x / GameMapView.PixelsPerUnit,
            -walker.Position.y / GameMapView.PixelsPerUnit, 0f);
    }

    private float nextPickup;
    private bool canPickUp;

    private void CollectDrops()
    {
        canPickUp = false;
        if (stats == null || stats.hp <= 0 || walker.InputBlocked) return;
        var origin = PlayerWorld();
        bool collect = (petMode || Input.GetKey(KeyCode.Z)) && Time.time >= nextPickup;
        var drop = view.NearbyDrop(origin, collect);
        if (drop == null) return;
        canPickUp = true;
        if (!collect) return;
        nextPickup = Time.time + 0.16f;
        if (drop.Amount > 0)
        {
            stats.AddMesos(drop.Amount);
            bag?.RefreshMoney();
            view.ShowText(origin + Vector3.up * 1.2f, "+" + drop.Amount + " 金币", new Color(1f, 0.9f, 0.45f));
        }
        else
        {
            string label = ItemCatalog.NameOf(drop.ItemId) ?? "道具";
            stats.AddItem(drop.ItemId, label);
            bag?.Refresh();
            view.ShowText(origin + Vector3.up * 1.5f, "拾取：" + label, new Color(0.75f, 0.95f, 1f));
        }
        inventory.Save();
        PlayerPrefs.Save();
    }

    // ------------------------------------------------------------------
    // 装备
    // ------------------------------------------------------------------
    internal static int SlotOf(string catalogSlot)
    {
        if (string.IsNullOrEmpty(catalogSlot)) return -1;
        switch (catalogSlot)
        {
            case "Hair": return MapleCharacterRenderer.SlotHair;
            case "Face": return MapleCharacterRenderer.SlotFace;
            case "Weapon": return MapleCharacterRenderer.SlotWeapon;
            case "Cap": return MapleCharacterRenderer.SlotCap;
            case "Coat": return MapleCharacterRenderer.SlotCoat;
            case "Longcoat": return MapleCharacterRenderer.SlotLongcoat;
            case "Pants": return MapleCharacterRenderer.SlotPants;
            case "Shoes": return MapleCharacterRenderer.SlotShoes;
            case "Glove": return MapleCharacterRenderer.SlotGlove;
            case "Shield": return MapleCharacterRenderer.SlotShield;
            case "Cape": return MapleCharacterRenderer.SlotCape;
            case "Ring": return MapleCharacterRenderer.SlotRing;
            case "Accessory": return MapleCharacterRenderer.SlotAccessory;
            default: return -1;
        }
    }

    private void ToggleBag()
    {
        if (updateBlocked || talkingNpc != null || (shop != null && shop.IsOpen)) return;
        if (chatting) EndChat();
        gmUI?.Close();
        skillUI?.Close();
        bag?.Toggle();
    }

    private void EquipmentChanged()
    {
        animator.Configure(activeLook);
        combat.Configure(view, walker, animator, activeLook, stats);
        ConfigureSkills();
    }

    private void OnActorKilled(MapActor actor)    {
        if (actor == null || stats == null) return;
        int exp = actor.ExpReward;
        if (exp <= 0) return;
        int gained = stats.AddExp(exp);
        if (gained > 0)
        {
            view.ShowText(PlayerWorld() + Vector3.up * 1.5f, "升级！Lv." + stats.level,
                new Color(1f, 0.55f, 0.95f));
        }
        else
        {
            view.ShowText(actor.transform.position + Vector3.up * 1.0f, "+" + exp + " EXP",
                new Color(0.6f, 1f, 0.6f));
        }
    }

    // ------------------------------------------------------------------
    // NPC 对话
    // ------------------------------------------------------------------
    private void OpenTalk(MapActor npc)
    {
        bag?.Close();
        string name;
        IList<string> lines;
        if (!NpcTalkBook.TryGet(npc.NpcId, out name, out lines))
        {
            name = npc.NpcId;
            lines = null;
        }

        skillUI?.Close();
        talkingNpc = npc;
        walker.SetInputBlocked(true);
        if (prompt != null) prompt.text = "";
        if (mapId == MapHairSalon.MapId && MapHairSalon.Serves(npc.NpcId))
        {
            salon = new MapHairSalon(hudCanvas, talkName.font, npc.NpcId, name, activeLook,
                RequestHair, CloseTalk);
            return;
        }
        talkLines = lines != null && lines.Count > 0 ? new List<string>(lines).ToArray() : new[] { "（……）" };
        talkIndex = 0;
        talkName.text = name;
        talkBody.text = talkLines[0];
        talkPanel.SetActive(true);
    }

    private void RequestHair(int id)
    {
        // 独立地图预览没有账号，效果只保留在本次预览。
        if (client == null) SalonResult(true, id.ToString());
        else if (online == null) salon.Error("连接已断开，请重新登录。");
        else client.Send(GameClient.Cmd.C2S_SALON, id.ToString());
    }

    internal void SalonResult(bool ok, string value)
    {
        if (!ok || !int.TryParse(value, out int id))
        {
            salon?.Error(value == "location" ? "请靠近美发师后重试。" : "换发失败，请稍后再试。");
            return;
        }
        activeLook.hairId = id;
        activeLook.wardrobe?.RevealHair();
        animator.Configure(activeLook);
        if (salon != null) CloseTalk();
        view.ShowText(PlayerWorld() + Vector3.up * 0.85f, "新造型完成！", Color.yellow);
    }

    private void AdvanceTalk()
    {
        talkIndex++;
        if (talkIndex >= talkLines.Length) { CloseTalk(); return; }
        talkBody.text = talkLines[talkIndex];
    }

    private void CloseTalk()
    {
        salon?.Dispose();
        salon = null;
        talkingNpc = null;
        talkLines = null;
        talkIndex = 0;
        if (talkPanel != null) talkPanel.SetActive(false);
        if (walker != null) walker.SetInputBlocked(false);
    }

    private void UpdateHud()
    {
        if (hud == null || view.Map == null) return;
        var info = view.Map.Data.info;
        string location = mapId == MapHairSalon.MapId ? "射手村美发店" : info?.mapMark ?? "";
        hud.text = location + "  " + mapId + "   金币 " + stats.mesos + "   道具 " + stats.ItemTotal;
        if (stats.BuffActive) hud.text += "   加速 " + stats.BuffRemaining.ToString("0") + "s";
        if (!string.IsNullOrEmpty(stats.LastLevelUpMessage)) hud.text += "\n" + stats.LastLevelUpMessage;
        else if (!string.IsNullOrEmpty(stats.LastItemName)) hud.text += "\n拾取：" + stats.LastItemName;

        if (prompt != null)
        {
            if (canPickUp) prompt.text = "按住 Z 拾取";
            else if (walker.Climbing)
            {
                prompt.text = "↑ ↓ 攀爬    方向键 + 空格 跳离";
            }
            else if (walker.OnGround)
            {
                var portal = view.FindPortalNear(walker.Position.x, walker.Position.y, walker.PortalRadius);
                if (portal != null)
                {
                    prompt.text = "按 ↑ 进入 " + PortalLabel(portal);
                }
                else
                {
                    var npc = view.FindNpcNear(walker.Position.x, walker.Position.y, walker.NpcRadius);
                    if (npc != null)
                    {
                        string npcName = NpcTalkBook.NameOf(npc.NpcId);
                        prompt.text = "按 ↑ 和 " + (string.IsNullOrEmpty(npcName) ? "NPC" : npcName) + " 对话";
                    }
                    else
                    {
                        prompt.text = "";
                    }
                }
            }
            else
            {
                prompt.text = "";
            }
        }
    }

    private static string PortalLabel(MapPortalInfo portal)
    {
        if (portal.tm == MapHairSalon.MapId) return "射手村美发店";
        if (portal.tm == 100000100 && portal.tn == "in05") return "射手村集市";
        if (!string.IsNullOrEmpty(portal.tn)) return portal.tn;
        return "地图 " + portal.tm;
    }

    private static Camera EnsureCamera()
    {
        var cam = Camera.main;
        if (cam == null)
        {
            var go = new GameObject("Main Camera", typeof(Camera), typeof(AudioListener));
            go.tag = "MainCamera";
            cam = go.GetComponent<Camera>();
        }
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(0.06f, 0.07f, 0.09f, 1f);
        cam.orthographic = true;
        cam.transform.position = new Vector3(0f, 0f, -10f);
        return cam;
    }

    private static void EnsureEventSystem()
    {
        if (FindFirstObjectByType<EventSystem>() != null) return;
        var go = new GameObject("EventSystem");
        go.AddComponent<EventSystem>();
        go.AddComponent<StandaloneInputModule>();
    }

    private static Font LoadFont()
    {
        Font font = null;
        try { font = Font.CreateDynamicFontFromOSFont(new[] { "Microsoft YaHei", "SimHei", "Arial" }, 16); } catch { }
        if (font == null) font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        if (font == null) font = Resources.GetBuiltinResource<Font>("Arial.ttf");
        return font;
    }
}
