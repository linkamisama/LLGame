using UnityEngine;

/// <summary>桌宠和世界共用一个地图实例、角色以及在线连接。</summary>
public partial class GameClient
{
    [Header("进入游戏")]
    [Tooltip("没有存档位置时使用的出生地图")]
    public int entryMapId = 100000000;

    [Range(0.5f, 2f)]
    public float entryMapZoom = 1f;

    /// <summary>登录、创角和世界模式共用的初始客户区尺寸。用户调整后保持原尺寸。</summary>
    public int mapWindowWidth = 600;
    public int mapWindowHeight = 400;

    private void ApplyStartupResolution()
    {
#if !UNITY_EDITOR && UNITY_STANDALONE_WIN
        if (Screen.fullScreenMode != FullScreenMode.Windowed ||
            Screen.width != mapWindowWidth || Screen.height != mapWindowHeight)
            Screen.SetResolution(mapWindowWidth, mapWindowHeight, FullScreenMode.Windowed);
#endif
    }

    private GameMapBootstrap mapMode;
    private Vector2? loginPosition;
    internal string MapName => playerName;
    internal string MapInventoryKey => "MSC.Bag.v1." + host + "." +
        (string.IsNullOrEmpty(playerUid) || playerUid == "0" || playerUid == "?"
            ? "account." + pendingAuthAccount : "uid." + playerUid);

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
        ApplyMapWindow(false);
        if (IsUpdatePanelOpen()) mapMode.SetUpdateBlocked(true);
        Append("[系统] 进入地图 " + entryMapId);
        if (saveLoop == null) saveLoop = StartCoroutine(SaveLoop());
    }

    internal void ApplyMapWindow(bool pet)
    {
#if !UNITY_EDITOR && UNITY_STANDALONE_WIN
        var window = FindObjectOfType<TransparentWindow>();
        if (window != null)
            window.SetMapMode(pet, mapWindowWidth, mapWindowHeight);
#endif
        if (pet) OnEnterPetMode?.Invoke();
    }

    /// <summary>换装/角色数据更新后刷新地图里的角色。</summary>
    private void RefreshMapLook()
    {
        if (mapMode != null && mapMode.gameObject.activeSelf)
            mapMode.RefreshLook(currentCharLook);
    }

    // ---------------------------------------------------------------- 进度回写

    internal bool CanUseGm => loggedIn && isGmAccount;
    private bool gmPending;
    private float gmDeadline;

    internal string RequestGm(string action)
    {
        if (!CanUseGm || !running || stream == null || !InMapMode) return "未连接或没有 GM 权限";
        if (gmPending) return "上一条操作正在等待服务器确认";
        // TCP 保序，先提交地图里尚未定时保存的正常进度。
        FlushProgressSave(true);
        gmPending = true;
        gmDeadline = Time.realtimeSinceStartup + 10f;
        Send(Cmd.C2S_GM_ACTION, action);
        return "等待服务器确认…";
    }

    private void OnGmResult(string body)
    {
        if (!loggedIn || mapMode == null || string.IsNullOrEmpty(body)) return;
        var f = body.Split('|');
        if (f.Length < 3 || f[1] != playerUid) return;
        if (f[0] == "OK" && f[2] == "sync")
        {
            if (f.Length == 4) mapMode.ApplyServerEquipment(f[3], false);
            return;
        }
        if (!CanUseGm) return;
        gmPending = false;
        if (f[0] == "ERR") { mapMode.GmStatus("服务器拒绝操作：" + f[2]); return; }
        if (f[0] != "OK") return;
        lastProgress = null;
        mapMode.ApplyGmResult(f);
    }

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
        if (gmPending || !loggedIn || !running || !InMapMode || !mapMode.TryGetPosition(out var point)) return;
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
