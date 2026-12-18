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
        public string rankAction;
        public bool IsBurster => rankAction == "burster1" || rankAction == "burster2";
        public int cooltimeMs, mobCount, attackCount, speed, jump, time;
        public int[] box;
    }

    [Serializable]
    public class Requirement
    {
        public int id, level;
    }

    [Serializable]
    public class Entry : Rank
    {
        public int id, job, frames, fx, ball, hit;
        public string name;
        public Rank[] ranks;
        public Requirement[] requirements;
        public bool Active => fx > 0 && (id % 10000 >= 1000 || job >= 2100 && job <= 2112);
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
            copy.rankAction = r.rankAction;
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

    // 技能只沿本分支回溯，止于一转。龙神 2210 的前置是 2200。
    public static List<Entry> ForJob(int job)
    {
        EnsureLoaded();
        var result = new List<Entry>();
        for (int current = job; IsPlayerJob(current); current = ParentJob(current))
            result.AddRange(all.FindAll(e => e.job == current && !IsComboVariant(e.id)));
        return result;
    }

    // 全力挥击、战神之舞的双重/三重重击是隐藏动作，不能单独加点。
    private static bool IsComboVariant(int id) =>
        id == 21110007 || id == 21110008 || id == 21120009 || id == 21120010;

    public static int ParentJob(int job)
    {
        if (job % 100 == 0) return -1;
        return job % 10 == 0 ? job - job % 100 : job - 1;
    }

    public static bool IsPlayerJob(int job)
    {
        EnsureLoaded();
        return job >= 100 && job <= 2218 && job != 800 && job != 900 &&
            job % 1000 != 0 && job != 2001 && all.Exists(e => e.job == job);
    }

    public static IEnumerable<Entry> Entries
    {
        get { EnsureLoaded(); return all; }
    }
}
