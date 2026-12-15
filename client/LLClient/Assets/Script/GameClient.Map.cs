using UnityEngine;

/// <summary>
/// 「初始玩家进游戏 → 进射手村地图」。
///
/// 登录/创角成功（ShowPet）之后，把当前的纸娃娃角色放进 entryMapId 这张图
/// （默认 100000000 射手村），出生点用地图数据里 pt=0 的传送门坐标。
/// 地图是运行时用 GameMapBootstrap 搭出来的独立 Canvas，宠物/聊天面板先隐藏；
/// 地图右上角的「回桌宠」按钮回到原来的桌宠态，桌宠双击照样能开聊天。
///
/// 不想在地图上花时间时，Inspector 里把 enterMapOnLogin 关掉即可退回旧流程。
/// </summary>
public partial class GameClient
{
    [Header("进游戏（横版地图）")]
    [Tooltip("登录/创角成功后直接进地图（射手村）。关掉则保持原来的「登录后先显示桌宠」。")]
    public bool enterMapOnLogin = true;

    [Tooltip("进游戏的地图 ID，默认 100000000 = 射手村。")]
    public int entryMapId = 100000000;

    [Range(0.5f, 2f)]
    public float entryMapZoom = 1f;

    /// <summary>进游戏时的窗口尺寸（Windows 独立包才会真的改窗口）。</summary>
    public int mapWindowWidth = 960;
    public int mapWindowHeight = 600;

    private GameMapBootstrap mapMode;
    private Vector2? loginPosition;
    internal string MapName => playerName;

    public bool InMapMode => mapMode != null && mapMode.gameObject.activeSelf;

    /// <summary>地图里的角色数值（给 GameClient 回写服务端用）。</summary>
    public PlayerStats MapStats => mapMode != null ? mapMode.Stats : null;

    // ---------------------------------------------------------------- 地图模式

    private void EnterMapMode()
    {
        if (mapMode == null)
        {
            var go = new GameObject("GameMapMode");
            // 挂到场景根节点：地图是世界坐标（不是 uGUI），不能继承 Canvas 的缩放
            go.transform.SetParent(null, false);
            mapMode = go.AddComponent<GameMapBootstrap>();
            mapMode.mapId = entryMapId;
            mapMode.zoom = entryMapZoom;
            mapMode.resumePosition = loginPosition;
            mapMode.client = this;
            mapMode.showExitButton = true;
            mapMode.onExitRequested = ExitMapMode;
        }
        else
        {
            mapMode.RefreshLook(currentCharLook);
        }

        // currentCharLook 在 ShowPet 之前已经由 ApplyProfileToCurrentLook 填好
        mapMode.externalLook = currentCharLook;
        mapMode.characterJob = currentJob;
        mapMode.characterLevel = currentLevel;
        RefreshMapStats();
        mapMode.initialStats = mapStats;
        mapMode.gameObject.SetActive(true);

        if (petPanel != null) petPanel.SetActive(false);
        if (chatPanel != null) chatPanel.SetActive(false);
        ApplyMapWindow();
        Append("[系统] 进入地图 " + entryMapId);
        if (saveLoop == null) saveLoop = StartCoroutine(SaveLoop());
    }

    private void ExitMapMode()
    {
        FlushProgressSave(true);
        if (mapMode != null) mapMode.gameObject.SetActive(false);
#if !UNITY_EDITOR && UNITY_STANDALONE_WIN
        TransparentWindow tw = FindObjectOfType<TransparentWindow>();
        if (tw != null) tw.clickThroughEmpty = true;
#endif
        if (petPanel != null && petPanel.activeSelf == false && loggedIn)
        {
            petPanel.SetActive(true);
            ApplyPetCharacter();
            SetWindowMode(true, false);
            OnEnterPetMode?.Invoke();
        }
        else if (petPanel == null && chatPanel != null)
        {
            // 老 prefab 没有桌宠节点：退回「登录后直接进聊天」的旧行为
            chatPanel.SetActive(true);
        }
    }

    /// <summary>地图窗口：比桌宠大、带边框（可拖边缘改大小）。</summary>
    private void ApplyMapWindow()
    {
        // 不动 GameClient 自己的 canvasScaler：桌宠/聊天是按 360×400 排的，
        // 改了它回到桌宠时在编辑器里就错位了。地图有自己的 Canvas 与 CanvasScaler。
#if !UNITY_EDITOR && UNITY_STANDALONE_WIN
        TransparentWindow tw = FindObjectOfType<TransparentWindow>();
        if (tw != null)
        {
            // 地图要能点、能用键盘：关掉「空白处穿透到桌面」，否则整屏地图会被当成空白。
            tw.clickThroughEmpty = false;
            tw.SetFrameless(false);
            tw.Resize(mapWindowWidth, mapWindowHeight, false);
        }
#endif
    }

    /// <summary>换装/角色数据更新后刷新地图里的角色。</summary>
    private void RefreshMapLook()
    {
        if (mapMode != null && mapMode.gameObject.activeSelf)
            mapMode.RefreshLook(currentCharLook);
    }

    /// <summary>右键菜单「进入游戏」：收起菜单后再进地图（菜单会先缩回宠物窗口）。</summary>
    private void EnterGameFromMenu()
    {
        CancelPetRightClickMenu();
        if (petMenu != null) petMenu.SetActive(false);
        EnterMapMode();
    }

    // ---------------------------------------------------------------- 进度回写

    private Coroutine saveLoop;
    private string lastProgress;
    private bool legacySave;

    protected void OnApplicationQuit()
    {
        if (InMapMode) FlushProgressSave(true);
    }

    /// <summary>每 5 秒把地图里的等级/经验/属性同步到服务端（只在有变化时发）。</summary>
    private System.Collections.IEnumerator SaveLoop()
    {
        while (true)
        {
            yield return new WaitForSeconds(5f);
            FlushProgressSave(false);
        }
    }

    private void FlushProgressSave(bool force)
    {
        if (!loggedIn || !running || !InMapMode || !mapMode.TryGetPosition(out var point)) return;
        var stats = mapMode.Stats;
        if (stats == null) return;
        string body = string.Format(
            "{0}|{1}|{2}|{3}|{4}|{5}|{6}|{7}|{8}|{9}|{10}|{11}",
            stats.level, stats.exp, stats.hp, stats.maxHp, stats.mp, stats.maxMp,
            stats.str, stats.dex, stats.intStat, stats.luk, stats.ap, stats.job);
        if (!legacySave) body += "|" + mapMode.mapId + "|" + point.x + "|" + point.y;
        if (!force && body == lastProgress) return;
        lastProgress = body;
        Send(Cmd.C2S_SAVE_CHAR, body);
    }

    /// <summary>地图里的 GM 操作改了等级/职业后，同步回登录时的当前角色快照。</summary>
    internal void SyncMapProgress()
    {
        if (mapMode == null || mapMode.Stats == null) return;
        var stats = mapMode.Stats;
        currentJob = stats.job;
        currentLevel = stats.level;
        currentStats.level = stats.level;
        currentStats.exp = stats.exp;
        currentStats.hp = stats.hp;
        currentStats.maxHp = stats.maxHp;
        currentStats.mp = stats.mp;
        currentStats.maxMp = stats.maxMp;
        currentStats.str = stats.str;
        currentStats.dex = stats.dex;
        currentStats.intStat = stats.intStat;
        currentStats.luk = stats.luk;
        currentStats.ap = stats.ap;
        currentStats.job = stats.job;
        currentStats.EnsureValid();
        RefreshMapStats();
        mapMode.characterJob = currentJob;
        mapMode.characterLevel = currentLevel;
        mapMode.initialStats = mapStats;
    }

    private void OnSaveCharResponse(string body)
    {
        if (!string.IsNullOrEmpty(body) && body.StartsWith("ERR|", System.StringComparison.Ordinal))
        {
            lastProgress = null;
            if (body == "ERR|bad_body" && !legacySave)
            {
                legacySave = true;
                FlushProgressSave(true);
            }
            Debug.LogWarning("[GameClient] 角色进度回写失败：" + body);
        }
    }
}
