using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 技能 → 纸娃娃动作。数据直接来自原版 Skill.wz 的 action 节点
/// （由 D:\LLClient\.tmp\export_skill_actions.py 解码 WZJS 生成）。
/// 没有 action 节点的技能在原版走武器普攻，这里回退到 swingO1。
/// </summary>
public static class SkillActions
{
    private static Dictionary<int, string[]> map;
    private static bool loaded;

    /// <summary>返回技能配置的全部 action（部分技能按武器有 2 个），没有则返回 null。</summary>
    public static string[] ActionsForSkill(int skillId)
    {
        EnsureLoaded();
        string[] actions;
        return map.TryGetValue(skillId, out actions) ? actions : null;
    }

    /// <summary>展示器只播第一个 action；缺省为原版武器普攻 swingO1。</summary>
    public static string ActionForSkill(int skillId)
    {
        string[] actions = ActionsForSkill(skillId);
        return actions != null && actions.Length > 0 ? actions[0] : "swingO1";
    }

    // 武器大类 → 普攻动作候选（按优先级），实际取该武器图集里存在的第一个。
    private static readonly string[] AttackOneHand =
    { "swingO1", "swingO2", "swingO3", "stabO1", "stabO2", "swingT2", "stabT2" };
    private static readonly string[] AttackTwoHand =
    { "swingT1", "swingT2", "swingT3", "stabT1", "stabT2", "swingO1" };
    private static readonly string[] AttackPolearm =
    { "swingP1", "swingP2", "stabT1", "stabT2", "swingT2", "swingT1" };
    private static readonly string[] AttackShoot =
    { "shoot1", "shoot2", "shootF", "swingO1", "swingT1" };

    private static string[] AttackCandidates(int weaponId)
    {
        int cat = weaponId / 10000;
        if (cat == 145 || cat == 146 || cat == 149) return AttackShoot;        // 弓/弩/火枪
        if (cat == 143 || cat == 144) return AttackPolearm;                    // 矛/长枪
        if (cat == 140 || cat == 141 || cat == 142) return AttackTwoHand;      // 双手剑/斧/锤
        return AttackOneHand;                                                   // 单手剑/短刀/杖/拳套/指虎
    }

    /// <summary>按武器挑一个真正有图的普攻动作（地图里打怪用）。</summary>
    public static string DefaultAttackAction(int weaponId)
    {
        var book = CharacterActionBook.Instance;
        string[] candidates = AttackCandidates(weaponId);
        for (int i = 0; i < candidates.Length; i++)
            if (book.Get(weaponId, candidates[i], 0) != null) return candidates[i];
        // 武器图集没有攻击帧（例如没导出）→ 用身体自带的挥砍帧兜底
        int[] bodies = { 2000, 12000 };
        for (int b = 0; b < bodies.Length; b++)
            for (int i = 0; i < candidates.Length; i++)
                if (book.Get(bodies[b], candidates[i], 0) != null) return candidates[i];
        return "stand1";
    }

    /// <summary>同一个武器的下一套普攻（有的话用来做交替连击）。没有返回 null。</summary>
    public static string AlternateAttackAction(int weaponId, string first)
    {
        var book = CharacterActionBook.Instance;
        string[] candidates = AttackCandidates(weaponId);
        bool seenFirst = false;
        for (int i = 0; i < candidates.Length; i++)
        {
            if (candidates[i] == first) { seenFirst = true; continue; }
            if (!seenFirst) continue;
            if (book.Get(weaponId, candidates[i], 0) != null) return candidates[i];
        }
        return null;
    }

    // 同一套时序用于地图战斗和面板试放。命中由动画帧推进，低帧率跨帧也只触发一次。
    public static System.Collections.IEnumerator Perform(MapSkillBook.Entry skill, int weapon, int characterLevel,
        MapleCharacterAnimator animator, SkillEffectPlayer fx, System.Action<int, int> onStrike)
    {
        // 龙骑士枪/矛连击的 action 位于 level/<技能等级>/action，优先于公共动作和武器普攻。
        string[] choices = !string.IsNullOrEmpty(skill.rankAction)
            ? new[] { skill.rankAction } : ActionsForSkill(skill.id);
        if (choices == null || choices.Length == 0)
            choices = new[] { Fallback(skill, weapon) };

        bool combo = choices.Length > 1 && fx.HitStageCount(skill.id) == choices.Length
            && skill.attackCount >= choices.Length;
        int type = weapon / 10000;
        int variant = choices.Length > 1 && (type >= 140 && type <= 144) ? 1 : 0;
        int stages = combo ? choices.Length : 1;
        int hits = Mathf.Clamp(skill.attackCount, 1, 20);
        for (int i = 0; i < stages; i++)
        {
            int index = combo ? i : variant;
            string action = choices[index];
            var book = CharacterActionBook.Instance;
            if (book.FrameCount(action) <= 0) action = Fallback(skill, weapon);
            animator.playRate = skill.Offensive && skill.magic == 0 ? AttackRate(weapon) : 1f;
            animator.Play(action, false);
            fx.CastLayer(skill, characterLevel, index, animator.playRate);
            int strike = book.StrikeFrame(action);
            int lines = hits / stages + (i < hits % stages ? 1 : 0);
            // burster 的两帧负延时是起手，之后每一帧各刺一次。跨帧时补齐，不重复结算。
            int strikes = skill.IsBurster ? lines : 1;
            for (int n = 0; n < strikes; n++)
            {
                while (animator.playing && animator.currentAction == action && animator.Frame < strike + n)
                    yield return null;
                if (animator.currentAction != action) yield break;
                onStrike(combo ? i : 0, skill.IsBurster ? 1 : lines);
            }
            while (animator.playing && animator.currentAction == action) yield return null;
            if (animator.currentAction != action) yield break;
        }
        animator.playRate = 1f;
    }

    public static float AttackRate(int weapon)
    {
        if (!ItemCatalog.TryGet(weapon, out var item) || item.attackSpeed <= 0) return 1f;
        return 16f / (10f + Mathf.Clamp(item.attackSpeed, 2, 9));
    }

    private static string Fallback(MapSkillBook.Entry skill, int weapon)
    {
        if (!skill.Offensive) return skill.restore > 0 ? "heal" : "alert2";
        if (skill.magic != 0 || skill.job / 100 == 2) return "magic1";
        if (skill.id % 10000 == 1000 && skill.ball != 0) return "swingOF";
        switch (weapon / 10000)
        {
            case 145: return "shoot1";
            case 146: return "shoot2";
            case 147: return "swingOF";
            case 149: return "shootF";
            default: return DefaultAttackAction(weapon);
        }
    }

    private static void EnsureLoaded()
    {
        if (loaded) return;
        loaded = true;
        map = new Dictionary<int, string[]>();

        var ta = Resources.Load<TextAsset>("MSC/SkillActions");
        if (ta == null)
        {
            Debug.LogWarning("[SkillActions] 缺少 Resources/MSC/SkillActions.json");
            return;
        }

        var root = MiniJson.Parse(ta.text) as Dictionary<string, object>;
        if (root == null) return;
        object skillsRaw;
        if (!root.TryGetValue("skills", out skillsRaw)) return;
        var skills = skillsRaw as Dictionary<string, object>;
        if (skills == null) return;

        foreach (var kv in skills)
        {
            int id;
            if (!int.TryParse(kv.Key, out id)) continue;
            var list = kv.Value as List<object>;
            if (list == null) continue;
            var actions = new string[list.Count];
            for (int i = 0; i < list.Count; i++)
                actions[i] = list[i] as string;
            map[id] = actions;
        }
    }
}
