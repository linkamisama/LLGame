using UnityEngine;
using UnityEngine.UI;

// 独立于聊天、背包和调试文字，每帧读取战斗实际使用的 PlayerStats。
internal sealed class MapVitals
{
    private sealed class Gauge
    {
        private readonly RectTransform fill;
        private readonly Text value;
        private int previous = -1, maximum = -1;

        public Gauge(RectTransform panel, Font font, string name, int y, Color color)
        {
            MapChat.Label(panel, name, font, 8, y, 36, 18, 12, Color.white).fontStyle = FontStyle.Bold;
            var track = MapCashShop.Box(panel, name, 47, y, 193, 18, new Color32(10, 21, 33, 255));
            fill = MapCashShop.Box(track, "Fill", 0, 0, 193, 18, color);
            var shine = MapCashShop.Box(fill, "Highlight", 0, 0, 0, 7, new Color(1, 1, 1, 0.19f));
            shine.anchorMax = Vector2.one;
            value = MapChat.Label(track, "", font, 0, 0, 193, 18, 13, Color.white);
            value.gameObject.AddComponent<Outline>().effectDistance = new Vector2(1, -1);
        }

        public void Set(int current, int max)
        {
            if (current == previous && max == maximum) return;
            previous = current;
            maximum = max;
            fill.sizeDelta = new Vector2(193f * Mathf.Clamp01((float)current / Mathf.Max(1, max)), 18);
            value.text = current + " / " + max;
        }
    }

    private readonly Gauge hp, mp, exp;
    private readonly Text level;
    private int lastLevel;

    public MapVitals(RectTransform hud, Font font)
    {
        var panel = MapCashShop.Box(hud, "Vitals", 12, 10, 300, 76, new Color32(20, 36, 54, 236));
        panel.gameObject.AddComponent<CanvasGroup>().blocksRaycasts = false;
        hp = new Gauge(panel, font, "HP", 7, new Color32(226, 57, 77, 255));
        mp = new Gauge(panel, font, "MP", 29, new Color32(39, 139, 231, 255));
        exp = new Gauge(panel, font, "EXP", 51, new Color32(77, 169, 84, 255));
        MapChat.Label(panel, "Lv.", font, 244, 12, 52, 20, 14, new Color32(255, 218, 105, 255));
        level = MapChat.Label(panel, "", font, 244, 30, 52, 32, 21, Color.white);
    }

    public void Refresh(PlayerStats stats)
    {
        hp.Set(stats.hp, stats.maxHp);
        mp.Set(stats.mp, stats.maxMp);
        exp.Set(stats.exp, stats.ExpToNext);
        if (lastLevel != stats.level) level.text = (lastLevel = stats.level).ToString();
    }
}
