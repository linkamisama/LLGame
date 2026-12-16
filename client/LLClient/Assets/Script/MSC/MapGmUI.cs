using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using static MapCashShop;

/// <summary>
/// 地图里的 GM 工具面板：一键满级、切换职业并学习该职业全部主动技能。
/// </summary>
internal sealed class MapGmUI
{
    private readonly PlayerStats stats;
    private readonly Font font;
    private readonly RectTransform panel;
    private readonly Text summary;
    private readonly Text status;
    private readonly Dictionary<int, Image> jobFills = new Dictionary<int, Image>();
    private readonly Action<bool> changed;
    private static readonly Color Ink = new Color32(18, 38, 58, 245);
    private static readonly Color Blue = new Color32(38, 121, 171, 255);
    private static readonly Color Gold = new Color32(255, 211, 92, 255);
    private static readonly Color Chosen = new Color32(45, 153, 99, 255);

    public bool IsOpen => panel != null && panel.gameObject.activeSelf;

    public MapGmUI(RectTransform hud, Font uiFont, PlayerStats playerStats, Action<bool> onChanged, Func<string> grantEquipment)
    {
        stats = playerStats;
        font = uiFont;
        changed = onChanged;

        panel = Box(hud, "GmPanel", 0, 0, 660, 480, Ink);
        panel.anchorMin = panel.anchorMax = panel.pivot = Vector2.one * 0.5f;
        panel.anchoredPosition = Vector2.zero;

        Label(panel, "GM 工具", 16, 6, 130, 32, 21, Gold, true);
        summary = Label(panel, "", 150, 6, 390, 32, 14, Color.white, true);
        ButtonAt(panel, "关闭", 576, 8, 68, 28, Close, 13);
        ButtonAt(panel, "一键满级（Lv." + PlayerStats.MaxLevel + "）", 16, 48, 170, 32, MaxLevel, 13);
        ButtonAt(panel, "领取全部满级装备", 196, 48, 164, 32, () => status.text = grantEquipment(), 13);
        Label(panel, "选择职业后自动学习该职业全部主动技能", 372, 48, 272, 32,
            13, new Color32(176, 213, 236, 255), true);
        Label(panel, "选择职业", 16, 86, 120, 24, 15, Gold, true);
        status = Label(panel, "点击上方按钮一键满级，或在下方选择职业", 16, 442, 628, 30, 13,
            Color.white, true);

        int index = 0;
        foreach (int job in MapSkillBook.Entries.Select(s => s.job).Distinct().Where(MapSkillBook.IsPlayerJob))
        {
            int id = job;
            var button = ButtonAt(panel, MapSkillUI.JobName(job), 16 + index % 8 * 80, 114 + index / 8 * 32,
                76, 29, () => ChooseJob(id), 11);
            jobFills[job] = button.GetComponent<Image>();
            index++;
        }

        Refresh();
        Close();
    }

    public void Toggle()
    {
        if (IsOpen) { Close(); return; }
        Refresh();
        panel.SetAsLastSibling();
        panel.gameObject.SetActive(true);
    }

    public void Close()
    {
        if (panel != null) panel.gameObject.SetActive(false);
    }

    private void Refresh()
    {
        if (summary != null)
            summary.text = "当前 Lv." + stats.level + "    职业 " + MapSkillUI.JobName(stats.job) +
                           "（" + stats.job + "）";
        foreach (var pair in jobFills)
            pair.Value.color = pair.Key == stats.job ? Chosen : Blue;
    }

    private void MaxLevel()
    {
        stats.SetMaxLevel();
        changed?.Invoke(false);
        Refresh();
        status.text = "已一键满级：Lv." + stats.level + "，经验清零，HP/MP 已回满";
    }

    private void ChooseJob(int job)
    {
        if (!MapSkillBook.IsPlayerJob(job)) return;
        stats.job = job;
        changed?.Invoke(true);
        Refresh();
        status.text = "已切换职业：" + MapSkillUI.JobName(job) + "（" + job + "），已学习该职业全部主动技能";
    }

    private Button ButtonAt(Transform parent, string title, float x, float y, float w, float h,
        Action action, int size = 13)
    {
        var rt = Box(parent, title, x, y, w, h, Blue);
        Label(rt, title, 0, 0, w, h, size, Color.white);
        var button = rt.gameObject.AddComponent<Button>();
        button.targetGraphic = rt.GetComponent<Image>();
        button.onClick.AddListener(() => action());
        button.navigation = new Navigation { mode = Navigation.Mode.None };
        return button;
    }

    private Text Label(Transform parent, string value, float x, float y, float w, float h,
        int size, Color color, bool left = false)
    {
        var label = MapChat.Label(parent, value, font, x, y, w, h, size, color);
        if (left) label.alignment = TextAnchor.MiddleLeft;
        return label;
    }
}
