using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 排行榜：金币榜（最有钱的玩家）与图鉴榜（解锁鱼种最多的玩家）。
///
/// 数据全在服务端档案里，客户端只发 114 查询、渲染 214 的结果：
///   OK|type|myRank|myValue|total|name:value;name:value;...
/// 两种榜共用同一块面板和一排行，切榜只换请求类型 + 重填文字，不重建节点。
/// </summary>
public partial class GameClient
{
    // 面板比图鉴窄一点：一行只有「名次 / 玩家 / 数值」三列，不需要那么宽
    const float RankPanelWidth = 420f;
    const float RankPanelHeight = 500f;
    const int RankRowCount = 12;          // 一屏 12 行（服务端给前 20，先显示前面这些）
    const float RankRowHeight = 24f;      // 22 行高 + 2 间距

    // 榜类型：0 = 金币榜，1 = 图鉴榜
    private const int RankModeCoins = 0;
    private const int RankModeDex = 1;

    private GameObject rankPanel;
    private RectTransform rankList;
    private Text rankTotalText;
    private Text rankValueHeadText;
    private Text rankMyText;
    private Text rankEmptyText;
    private Button rankCoinsTab;
    private Button rankDexTab;
    private readonly List<GameObject> rankRows = new List<GameObject>();
    private readonly List<Text> rankRowNo = new List<Text>();
    private readonly List<Text> rankRowName = new List<Text>();
    private readonly List<Text> rankRowValue = new List<Text>();
    private int rankMode = RankModeCoins;

    // ---------------------------------------------------------------- 打开 / 关闭

    /// <summary>右键菜单「排行榜…」。钓鱼中打开不收竿，宠物在下面继续演。</summary>
    private void OpenRankPanel()
    {
        HidePetMenu();
        HideBestiaryPanel();
        HideBackpackPanel();
        HideSettingsPanel();
        HideAboutPanel();
        HideRenamePanel();
        if (rankPanel == null) BuildRankPanel();
        if (rankPanel == null) return;

        rankPanel.SetActive(true);
        overlayOpenedFrame = Time.frameCount;
        overlayOpenedTime = Time.unscaledTime;
        UpdateRankTabs();
        SetWindowMode(true, true);
        RequestRank();      // 榜单一直在变，每次打开都重新拉一次
    }

    private void CloseRankPanel()
    {
        if (HideRankPanel()) SetWindowMode(true, true);
    }

    private bool HideRankPanel()
    {
        if (rankPanel == null || !rankPanel.activeSelf) return false;
        rankPanel.SetActive(false);
        return true;
    }

    // ---------------------------------------------------------------- 面板构建

    private void BuildRankPanel()
    {
        if (rankPanel != null || uiRoot == null) return;

        rankPanel = CreateOverlayPanel("RankPanel", RankPanelWidth, RankPanelHeight);
        Transform root = rankPanel.transform;

        Text title = CreateMenuText(root, "Title", "排行榜", 16, TextAnchor.MiddleLeft);
        SetRect(title.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f),
            new Vector2(16f, -36f), new Vector2(160f, -8f), new Vector2(0f, 1f));

        rankTotalText = CreateMenuText(root, "Total", "共 0 人", 12, TextAnchor.MiddleRight);
        rankTotalText.color = new Color(0.66f, 0.86f, 1f, 1f);
        SetRect(rankTotalText.rectTransform, new Vector2(1f, 1f), new Vector2(1f, 1f),
            new Vector2(-200f, -34f), new Vector2(-16f, -8f), new Vector2(1f, 1f));

        // 切榜按钮：选中的那个更亮，切换时只改颜色，不重建
        rankCoinsTab = MakePanelButton(root, "CoinsTab", "金币榜",
            new Vector2(16f, RankPanelHeight - 76f),
            new Vector2(136f, RankPanelHeight - 44f),
            new Color(0.20f, 0.24f, 0.32f, 1f), () => SetRankMode(RankModeCoins));

        rankDexTab = MakePanelButton(root, "DexTab", "图鉴榜",
            new Vector2(146f, RankPanelHeight - 76f),
            new Vector2(266f, RankPanelHeight - 44f),
            new Color(0.20f, 0.24f, 0.32f, 1f), () => SetRankMode(RankModeDex));

        // 列表区：顶部 86 给标题和切榜，底部 96 给「我的排名」和关闭
        Image listBg = CreateImage(root, "ListBg", new Color(0.09f, 0.10f, 0.13f, 1f), false);
        SetRect(listBg.rectTransform, Vector2.zero, Vector2.one,
            new Vector2(12f, 96f), new Vector2(-12f, -86f), new Vector2(0.5f, 0.5f));
        rankList = listBg.rectTransform;

        // 表头三列，跟下面每一行的列位置对齐
        Text headRank = CreateMenuText(rankList, "HeadRank", "名次", 11, TextAnchor.MiddleLeft);
        headRank.color = new Color(0.58f, 0.62f, 0.70f, 1f);
        SetRect(headRank.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f),
            new Vector2(14f, -24f), new Vector2(64f, -2f), new Vector2(0f, 1f));

        Text headName = CreateMenuText(rankList, "HeadName", "玩家", 11, TextAnchor.MiddleLeft);
        headName.color = new Color(0.58f, 0.62f, 0.70f, 1f);
        SetRect(headName.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f),
            new Vector2(70f, -24f), new Vector2(240f, -2f), new Vector2(0f, 1f));

        rankValueHeadText = CreateMenuText(rankList, "HeadValue", "金币", 11, TextAnchor.MiddleRight);
        rankValueHeadText.color = new Color(0.58f, 0.62f, 0.70f, 1f);
        SetRect(rankValueHeadText.rectTransform, new Vector2(1f, 1f), new Vector2(1f, 1f),
            new Vector2(-130f, -24f), new Vector2(-14f, -2f), new Vector2(1f, 1f));

        BuildRankRows();

        // 空榜提示：一个人都没上榜时压在列表中间
        rankEmptyText = CreateMenuText(rankList, "Empty", "还没有人上榜，先去钓几条鱼吧", 12,
            TextAnchor.MiddleCenter);
        rankEmptyText.color = new Color(0.55f, 0.59f, 0.66f, 1f);
        SetRect(rankEmptyText.rectTransform, Vector2.zero, Vector2.one,
            new Vector2(12f, 12f), new Vector2(-12f, -12f), new Vector2(0.5f, 0.5f));
        rankEmptyText.gameObject.SetActive(false);

        // 底栏：我的排名 + 关闭
        rankMyText = CreateMenuText(root, "MyRank", "", 12, TextAnchor.MiddleLeft);
        rankMyText.color = new Color(1f, 0.87f, 0.52f, 1f);
        SetRect(rankMyText.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 0f),
            new Vector2(16f, 52f), new Vector2(-104f, 80f), new Vector2(0f, 0f));

        MakePanelButton(root, "CloseButton", "关闭",
            new Vector2(RankPanelWidth - 100f, 52f), new Vector2(RankPanelWidth - 16f, 84f),
            new Color(0.22f, 0.26f, 0.34f, 1f), CloseRankPanel);

        AssignMenuFont(rankPanel);
        rankPanel.SetActive(false);
    }

    /// <summary>预建 12 行；刷新时只改文字和显示与否。</summary>
    private void BuildRankRows()
    {
        rankRows.Clear();
        rankRowNo.Clear();
        rankRowName.Clear();
        rankRowValue.Clear();

        for (int i = 0; i < RankRowCount; i++)
        {
            GameObject row = new GameObject("Row", typeof(RectTransform), typeof(Image));
            row.transform.SetParent(rankList, false);
            RectTransform rt = row.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.sizeDelta = new Vector2(-12f, RankRowHeight - 2f);
            rt.anchoredPosition = new Vector2(0f, -(26f + i * RankRowHeight));

            Image bg = row.GetComponent<Image>();
            bg.color = new Color(0.135f, 0.15f, 0.185f, 1f);
            bg.raycastTarget = false;

            Text no = CreateMenuText(row.transform, "No", "", 12, TextAnchor.MiddleLeft);
            SetRect(no.rectTransform, new Vector2(0f, 0f), new Vector2(0f, 1f),
                new Vector2(12f, 0f), new Vector2(52f, 0f), new Vector2(0f, 0.5f));

            Text name = CreateMenuText(row.transform, "Name", "", 12, TextAnchor.MiddleLeft);
            SetRect(name.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 1f),
                new Vector2(56f, 0f), new Vector2(-130f, 0f), new Vector2(0f, 0.5f));

            Text value = CreateMenuText(row.transform, "Value", "", 12, TextAnchor.MiddleRight);
            value.color = new Color(1f, 0.83f, 0.42f, 1f);
            SetRect(value.rectTransform, new Vector2(1f, 0f), new Vector2(1f, 1f),
                new Vector2(-126f, 0f), new Vector2(-12f, 0f), new Vector2(1f, 0.5f));

            rankRows.Add(row);
            rankRowNo.Add(no);
            rankRowName.Add(name);
            rankRowValue.Add(value);
            row.SetActive(false);
        }
    }

    // ---------------------------------------------------------------- 数据

    private void SetRankMode(int mode)
    {
        if (rankMode == mode) return;
        rankMode = mode;
        UpdateRankTabs();
        RequestRank();
    }

    private void UpdateRankTabs()
    {
        Color active = new Color(0.30f, 0.52f, 0.82f, 1f);
        Color idle = new Color(0.20f, 0.24f, 0.32f, 1f);
        Image coinsBg = rankCoinsTab != null ? rankCoinsTab.GetComponent<Image>() : null;
        Image dexBg = rankDexTab != null ? rankDexTab.GetComponent<Image>() : null;
        if (coinsBg != null) coinsBg.color = rankMode == RankModeCoins ? active : idle;
        if (dexBg != null) dexBg.color = rankMode == RankModeDex ? active : idle;
    }

    private void RequestRank()
    {
        if (rankMyText != null) rankMyText.text = "加载中…";
        for (int i = 0; i < rankRows.Count; i++) rankRows[i].SetActive(false);
        if (rankEmptyText != null) rankEmptyText.gameObject.SetActive(false);
        Send(Cmd.C2S_RANK_QUERY, rankMode == RankModeDex ? "dex" : "coins");
    }

    /// <summary>214 回包："OK|type|myRank|myValue|total|name:value;name:value;..."</summary>
    private void OnRankData(string body)
    {
        if (!IsOk(body)) return;
        if (rankPanel == null || !rankPanel.activeSelf) return;

        string[] parts = body.Split('|');
        if (parts.Length < 5) return;

        string type = parts[1];
        int mode = type == "dex" ? RankModeDex : RankModeCoins;
        // 切榜切得快时旧回包可能后到，丢掉过期的
        if (mode != rankMode) return;

        int myRank, total;
        long myValue;
        int.TryParse(parts[2], out myRank);
        long.TryParse(parts[3], out myValue);
        int.TryParse(parts[4], out total);
        string list = parts.Length > 5 ? parts[5] : "";

        if (rankTotalText != null) rankTotalText.text = "共 " + total + " 人";
        if (rankValueHeadText != null) rankValueHeadText.text = mode == RankModeDex ? "解锁" : "金币";

        string[] items = list.Length == 0 ? new string[0] : list.Split(';');
        int shown = 0;
        for (int i = 0; i < rankRows.Count; i++)
        {
            if (i >= items.Length || items[i].Length == 0)
            {
                rankRows[i].SetActive(false);
                continue;
            }

            // 用户名只含字母数字下划线，所以最后一个冒号后面一定是数值
            int sep = items[i].LastIndexOf(':');
            if (sep <= 0 || sep + 1 >= items[i].Length)
            {
                rankRows[i].SetActive(false);
                continue;
            }

            string playerName = items[i].Substring(0, sep);
            long value = 0;
            long.TryParse(items[i].Substring(sep + 1), out value);

            rankRowNo[i].text = (i + 1).ToString();
            rankRowNo[i].color = RankNoColor(i);
            rankRowName[i].text = playerName;
            rankRowValue[i].text = RankValueText(mode, value);
            rankRows[i].SetActive(true);
            shown++;
        }

        if (rankEmptyText != null) rankEmptyText.gameObject.SetActive(shown == 0);

        if (rankMyText != null)
        {
            if (myRank > 0)
                rankMyText.text = "我的排名：第 " + myRank + " 名 / 共 " + total + " 人 · "
                    + RankValueText(mode, myValue);
            else
                rankMyText.text = "我的排名：未上榜（还没有可统计的记录）";
        }
    }

    /// <summary>前三名给金银铜，其余灰色，一眼看出榜首。</summary>
    private static Color RankNoColor(int index)
    {
        if (index == 0) return new Color(1f, 0.84f, 0.35f, 1f);
        if (index == 1) return new Color(0.85f, 0.88f, 0.94f, 1f);
        if (index == 2) return new Color(0.90f, 0.66f, 0.42f, 1f);
        return new Color(0.62f, 0.66f, 0.74f, 1f);
    }

    private static string RankValueText(int mode, long value)
    {
        if (mode == RankModeDex) return value + " 种";
        return value.ToString("N0") + " 金币";
    }
}
