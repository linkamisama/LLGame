using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 技能索引（Resources/MSC/SkillIndex.json，由 Assets/Editor/export_skill_index.py 生成）。
/// 地图里按角色职业出一排技能，键 1..6 释放。
/// 被动、特殊技能保留说明，技能栏只分配有可用特效的主动技能。
/// </summary>
public static class MapSkillBook
{
    [Serializable]
    public class Rank
    {
        public int level, mpCon, damage, fixedDamage, restore, magic;
        public int cooltimeMs, mobCount, attackCount, speed, jump, time;
        public int[] box;
    }

    [Serializable]
    public class Entry : Rank
    {
        public int id, job, frames, fx, ball, hit;
        public string name;
        public Rank[] ranks;
        public bool Active => fx > 0 && id % 10000 >= 1000;
        public bool Offensive => fixedDamage > 0 || damage > 0 || ball != 0 || hit != 0;
        public bool CanPreview => Active || SkillActions.ActionsForSkill(id)?.Length > 0;

        // 同一技能的不同施放等级共享基础信息，不修改公共索引和冷却键。
        public Entry AtLevel(int wanted)
        {
            if (wanted == level || ranks == null) return this;
            var r = Array.Find(ranks, x => x.level == wanted);
            if (r == null) return this;
            var copy = (Entry)MemberwiseClone();
            copy.level = r.level;
            copy.mpCon = r.mpCon;
            copy.damage = r.damage;
            copy.fixedDamage = r.fixedDamage;
            copy.restore = r.restore;
            copy.magic = r.magic;
            copy.cooltimeMs = r.cooltimeMs;
            copy.mobCount = r.mobCount;
            copy.attackCount = r.attackCount;
            copy.speed = r.speed;
            copy.jump = r.jump;
            copy.time = r.time;
            copy.box = r.box;
            return copy;
        }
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
    public static List<Entry> ForJob(int job, int count, bool includePassive = false)
    {
        EnsureLoaded();
        var result = new List<Entry>();
        var seen = new HashSet<int>();
        int current = job;
        while (current >= 0)
        {
            for (int i = 0; i < all.Count && result.Count < count; i++)
            {
                var e = all[i];
                if (e.job != current) continue;
                if (!includePassive && !e.Active) continue;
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
        if (job == 2200) return 2001;
        if (job == 2001 || job % 1000 == 0) return -1;
        if (job % 10 != 0) return job - 1;
        if ((job / 10) % 10 != 0) return job - (job % 100);
        return job / 1000 * 1000;
    }

    public static bool IsPlayerJob(int job)
    {
        EnsureLoaded();
        return job >= 0 && job <= 2218 && job != 800 && job != 900 && all.Exists(e => e.job == job);
    }

    public static IEnumerable<Entry> Entries
    {
        get { EnsureLoaded(); return all; }
    }
}
