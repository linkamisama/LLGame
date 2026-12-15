using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 读取 MSC SkillCatalog（来自官方 String.wz/CN/Skill.json 的导出）。
/// 目前只有技能名称/描述/等级说明；数值配置（等级、耗蓝、伤害、冷却、动作）
/// 在 Skill.wz 的二进制数据里，尚未解析。
/// </summary>
public class SkillCatalog
{
    public class SkillInfo
    {
        public string name;
        public string desc;
        public string help;
        public readonly Dictionary<int, string> levelDesc = new Dictionary<int, string>();
    }

    private static SkillCatalog _instance;
    private readonly Dictionary<int, SkillInfo> _skills = new Dictionary<int, SkillInfo>();

    public static SkillCatalog Instance
    {
        get
        {
            if (_instance == null)
                _instance = Load();
            return _instance;
        }
    }

    public int Count => _skills.Count;

    public SkillInfo Get(int skillId)
    {
        SkillInfo info;
        return _skills.TryGetValue(skillId, out info) ? info : null;
    }

    public IEnumerable<int> AllIds => _skills.Keys;

    /// <summary>技能所属职业编号（技能 ID / 10000，如 1001004 → 100），无法判断时返回 -1。</summary>
    public static int JobOf(int skillId)
    {
        return skillId >= 1000000 ? skillId / 10000 : -1;
    }

    /// <summary>收集某职业（含该职业的所有子职业前缀）的技能 ID。</summary>
    public List<int> GetByJob(int job, bool includeSubJobs = true)
    {
        var list = new List<int>();
        foreach (var kv in _skills)
        {
            int j = JobOf(kv.Key);
            bool match = includeSubJobs
                ? j >= 0 && (j == job || (job >= 100 && j / 10 == job / 10 && j % 1000 / 100 == job % 1000 / 100))
                : j == job;
            if (match) list.Add(kv.Key);
        }
        list.Sort();
        return list;
    }

    private static SkillCatalog Load()
    {
        var cat = new SkillCatalog();
        var ta = Resources.Load<TextAsset>("MSC/SkillCatalog");
        if (ta == null)
        {
            Debug.LogWarning("[SkillCatalog] 缺少 Resources/MSC/SkillCatalog.json");
            return cat;
        }

        var root = MiniJson.Parse(ta.text) as Dictionary<string, object>;
        if (root == null) return cat;
        object skillsRaw;
        if (!root.TryGetValue("skills", out skillsRaw)) return cat;
        var skills = skillsRaw as Dictionary<string, object>;
        if (skills == null) return cat;

        foreach (var kv in skills)
        {
            int id;
            if (!int.TryParse(kv.Key, out id)) continue;
            var node = kv.Value as Dictionary<string, object>;
            if (node == null) continue;
            var info = new SkillInfo
            {
                name = Str(node, "Name"),
                desc = Str(node, "Desc"),
                help = Str(node, "H"),
            };
            object levelRaw;
            if (node.TryGetValue("LevelDesc", out levelRaw) && levelRaw is Dictionary<string, object> levels)
            {
                foreach (var lv in levels)
                {
                    int level;
                    if (int.TryParse(lv.Key, out level) && lv.Value is string text)
                        info.levelDesc[level] = text;
                }
            }
            cat._skills[id] = info;
        }
        return cat;
    }

    private static string Str(Dictionary<string, object> node, string key)
    {
        object v;
        return node.TryGetValue(key, out v) ? v as string ?? "" : "";
    }
}
