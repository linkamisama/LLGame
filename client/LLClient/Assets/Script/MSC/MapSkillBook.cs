using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 技能索引（Resources/MSC/SkillIndex.json，由 Assets/Editor/export_skill_index.py 生成）。
/// 地图里按角色职业出一排技能，键 1..6 释放。
/// 只包含「已经导出过特效」的技能，所以点了一定有东西放。
/// </summary>
public static class MapSkillBook
{
    [Serializable]
    public class Entry
    {
        public int id;
        public int job;
        public string name;
        public int frames;
        /// <summary>能播的特效帧数（0 = 只有图标，按了看不到东西，技能栏里跳过）。</summary>
        public int fx;
        /// <summary>技能满级等级</summary>
        public int level;
        /// <summary>耗蓝</summary>
        public int mpCon;
        /// <summary>伤害百分比（0 = 没有伤害，按普攻算）</summary>
        public int damage;
        /// <summary>冷却（毫秒）</summary>
        public int cooltimeMs;
        public int mobCount;
        public int attackCount;
        /// <summary>buff：速度加成（%）</summary>
        public int speed;
        /// <summary>buff：跳跃力加成（%）</summary>
        public int jump;
        /// <summary>buff 持续时间（秒）；0 = 被动技能，不吃临时 buff</summary>
        public int time;
    }

    [Serializable]
    private class Root
    {
        public List<Entry> skills;
    }

    private static List<Entry> all;
    private static bool loaded;

    private static void EnsureLoaded()
    {
        if (loaded) return;
        loaded = true;
        all = new List<Entry>();

        var asset = Resources.Load<TextAsset>("MSC/SkillIndex");
        if (asset == null)
        {
            Debug.LogWarning("[MapSkillBook] 缺少 Resources/MSC/SkillIndex.json（先跑 export_skill_index.py）");
            return;
        }
        var root = JsonUtility.FromJson<Root>(asset.text);
        if (root != null && root.skills != null) all = root.skills;
    }

    /// <summary>
    /// 取出该职业可用的技能：先本职业，再按 111 → 110 → 100 → 0 往上补，
    /// 补够 count 个为止（新手 job=0 就只有基础技能）。
    /// </summary>
    public static List<Entry> ForJob(int job, int count)
    {
        EnsureLoaded();
        var result = new List<Entry>();
        var seen = new HashSet<int>();
        int current = job;
        int guard = 0;
        while (current >= 0 && guard++ < 8)
        {
            for (int i = 0; i < all.Count && result.Count < count; i++)
            {
                var e = all[i];
                if (e.job != current) continue;
                if (e.fx <= 0) continue;          // 只有图标的技能不放技能栏
                if (seen.Add(e.id)) result.Add(e);
            }
            if (result.Count >= count) break;
            current = ParentJob(current);
        }
        return result;
    }

    /// <summary>111 → 110 → 100 → 0（技能树是十进制分层）。</summary>
    public static int ParentJob(int job)
    {
        if (job <= 0) return -1;
        if (job % 10 != 0) return job - (job % 10);
        if ((job / 10) % 10 != 0) return job - (job % 100);
        return 0;
    }
}
