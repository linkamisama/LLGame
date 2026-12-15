using System.Collections.Generic;
using System.Collections;
using UnityEngine;

/// <summary>
/// 地图里的技能：键 1~6 释放当前职业的技能（技能表来自 MapSkillBook）。
///
/// 每一下 = 技能动作（SkillActions.ActionForSkill）+ 特效（SkillEffectPlayer，挂同一张
/// 1:100 世界空间 Canvas，WZ origin/手部锚点直接对得上角色）+ 命中结算。
///
/// 消耗/伤害按导出的技能数值来：mpCon 扣蓝、cooltime 冷却、damage% 进 MapleDamage 公式。
/// </summary>
public class PlayerSkills : MonoBehaviour
{
    [Header("技能范围（地图像素）")]
    public float Range = 170f;
    public float VerticalRange = 110f;

    /// <summary>没有 cooldown 的技能至少留这点收招时间。</summary>
    public float MinCooldown = 0.45f;

    private GameMapView view;
    private PlayerWalker walker;
    private MapleCharacterAnimator animator;
    private SkillEffectPlayer effects;
    private MapleCharacterLook look;
    private PlayerStats stats;

    private readonly List<MapSkillBook.Entry> bar = new List<MapSkillBook.Entry>();
    private readonly Dictionary<int, float> readyAt = new Dictionary<int, float>();
    private bool casting;
    private bool useSecondary;

    public IReadOnlyList<MapSkillBook.Entry> Bar => bar;
    public bool Casting => casting;

    public void Configure(GameMapView mapView, PlayerWalker playerWalker, MapleCharacterAnimator characterAnimator,
        SkillEffectPlayer effectPlayer, MapleCharacterLook characterLook, PlayerStats playerStats,
        int job, int characterLevel)
    {
        view = mapView;
        walker = playerWalker;
        animator = characterAnimator;
        effects = effectPlayer;
        look = characterLook;
        stats = playerStats;
        bar.Clear();
        bar.AddRange(MapSkillBook.ForJob(job, 6));
        readyAt.Clear();
        if (effects != null)
        {
            effects.level = 0;          // 0 = 该技能的最高等级特效
            effects.playExtras = true;
            effects.anchorOffset = Vector2.zero;   // 节点原点就是脚下 origin
            effects.scale = 1f;
        }
    }

    private void Update()
    {
        if (view == null || walker == null || bar.Count == 0) return;
        for (int i = 0; i < bar.Count && i < 6; i++)
        {
            if (!KeyPressed(i + 1)) continue;
            Cast(i);
            break;
        }
    }

    private static bool KeyPressed(int slot)
    {
        switch (slot)
        {
            case 1: return Input.GetKeyDown(KeyCode.Alpha1) || Input.GetKeyDown(KeyCode.Keypad1);
            case 2: return Input.GetKeyDown(KeyCode.Alpha2) || Input.GetKeyDown(KeyCode.Keypad2);
            case 3: return Input.GetKeyDown(KeyCode.Alpha3) || Input.GetKeyDown(KeyCode.Keypad3);
            case 4: return Input.GetKeyDown(KeyCode.Alpha4) || Input.GetKeyDown(KeyCode.Keypad4);
            case 5: return Input.GetKeyDown(KeyCode.Alpha5) || Input.GetKeyDown(KeyCode.Keypad5);
            case 6: return Input.GetKeyDown(KeyCode.Alpha6) || Input.GetKeyDown(KeyCode.Keypad6);
            default: return false;
        }
    }

    /// <summary>技能剩余冷却（秒）。HUD 用。</summary>
    public float CooldownLeft(int index)
    {
        if (index < 0 || index >= bar.Count) return 0f;
        float ready;
        if (!readyAt.TryGetValue(bar[index].id, out ready)) return 0f;
        return Mathf.Max(0f, ready - Time.time);
    }

    private void Cast(int index)
    {
        if (casting || index < 0 || index >= bar.Count) return;
        if (walker.Climbing) return;
        if (walker.InputBlocked) return;   // 对话中
        if (walker.ActionLocked) return;   // 普攻/上一次技能还没收招

        var entry = bar[index];

        float cd = CooldownLeft(index);
        if (cd > 0.01f)
        {
            view.ShowText(FeetWorld() + Vector3.up * 1.1f,
                "冷却 " + cd.ToString("0.0") + "s", new Color(1f, 0.75f, 0.4f));
            return;
        }

        if (stats != null && !stats.TrySpendMp(entry.mpCon))
        {
            view.ShowText(FeetWorld() + Vector3.up * 1.1f, "MP 不足", new Color(0.55f, 0.75f, 1f));
            return;
        }

        // 加速/加跳类 buff（疾风步、轻功、超人变形…）：time 是持续时间，0 表示被动技能不吃 buff
        if (stats != null && entry.time > 0 && (entry.speed > 0 || entry.jump > 0))
        {
            stats.ApplyBuff(entry.speed, entry.jump, entry.time);
            string label = entry.speed > 0 && entry.jump > 0
                ? string.Format("速度+{0}% 跳跃+{1}%（{2}s）", entry.speed, entry.jump, entry.time)
                : (entry.speed > 0
                    ? string.Format("速度+{0}%（{1}s）", entry.speed, entry.time)
                    : string.Format("跳跃+{0}%（{1}s）", entry.jump, entry.time));
            view.ShowText(FeetWorld() + Vector3.up * 1.5f, label, new Color(0.6f, 1f, 0.85f));
        }

        string action = ResolveAction(entry.id);
        float duration = ActionDuration(action);
        float cooldown = Mathf.Max(MinCooldown, entry.cooltimeMs / 1000f);
        readyAt[entry.id] = Time.time + duration + cooldown;

        casting = true;
        walker.LockAction(duration);
        if (action != "stand1") animator.Play(action, false);

        // 特效：有多套施法特效时按武器跟动作配对，多段命中按段播（沿用展示器那套规则）
        if (effects != null)
        {
            int variants = effects.EffectVariantCount(entry.id);
            int stages = effects.HitStageCount(entry.id);
            int variant = variants > 1 ? (useSecondary ? 1 : 0) : -1;
            useSecondary = !useSecondary;
            effects.target = FindTarget();
            effects.Play(entry.id, duration * 0.35f, variant, stages > 1 ? 0 : -1);
        }

        StartCoroutine(CastRoutine(entry, duration));
    }

    private IEnumerator CastRoutine(MapSkillBook.Entry entry, float duration)
    {
        yield return new WaitForSeconds(duration * 0.35f);
        HitOnce(entry);
        yield return new WaitForSeconds(duration * 0.65f);
        casting = false;
    }

    /// <summary>技能动作：技能自己配的 action，没有就用武器普攻。</summary>
    private string ResolveAction(int skillId)
    {
        string[] actions = SkillActions.ActionsForSkill(skillId);
        if (actions != null && actions.Length > 0) return actions[0];
        return SkillActions.DefaultAttackAction(look != null ? look.weaponId : 0);
    }

    private Vector3 FeetWorld()
    {
        return new Vector3(walker.Position.x / GameMapView.PixelsPerUnit,
            -walker.Position.y / GameMapView.PixelsPerUnit, 0f);
    }

    /// <summary>身前 300px 内最近的怪（特效的命中/弹道目标）。</summary>
    private Transform FindTarget()
    {
        int facing = walker.FacingRight ? 1 : -1;
        float px = walker.Position.x;
        float py = walker.Position.y;
        MapActor best = null;
        float bestDistance = float.MaxValue;
        foreach (var actor in view.Actors)
        {
            if (actor == null || !actor.IsAlive || !actor.IsMob) continue;
            float dx = actor.MapX - px;
            if (Mathf.Abs(dx) > 300f) continue;
            if (dx * facing < -10f) continue;
            if (Mathf.Abs(actor.MapY - py) > 200f) continue;
            float d = Mathf.Abs(dx);
            if (d < bestDistance) { bestDistance = d; best = actor; }
        }
        return best != null ? best.transform : null;
    }

    private void HitOnce(MapSkillBook.Entry entry)
    {
        if (view == null) return;
        int facing = walker.FacingRight ? 1 : -1;
        float px = walker.Position.x;
        float py = walker.Position.y;
        int percent = entry.damage > 0 ? entry.damage : 100;
        int strikes = Mathf.Clamp(entry.attackCount, 1, 20);
        var targets = new List<MapActor>();

        foreach (var actor in view.Actors)
        {
            if (actor == null || !actor.IsAlive || !actor.IsMob) continue;
            float dx = actor.MapX - px;
            if (Mathf.Abs(dx) > Range) continue;
            if (Mathf.Abs(actor.MapY - py) > VerticalRange) continue;
            if (Mathf.Abs(dx) > 20f && Mathf.Sign(dx) != facing) continue;

            targets.Add(actor);
        }
        targets.Sort((a,b) => Mathf.Abs(a.MapX - px).CompareTo(Mathf.Abs(b.MapX - px)));
        int limit = Mathf.Min(targets.Count, Mathf.Max(1, entry.mobCount));
        for (int i = 0; i < limit; i++)
        {
            var actor = targets[i];
            var lines = new int[strikes];
            int total = 0;
            for (int j = 0; j < strikes; j++)
            {
                lines[j] = MapleDamage.Roll(stats, percent);
                total += lines[j];
            }
            if (actor.reportHit != null)
            {
                foreach (int damage in lines) actor.reportHit(damage);
            }
            else
            {
                view.ShowHits(actor.DamagePosition, lines);
                actor.TakeHit(total, facing);
            }
        }
    }

    private float ActionDuration(string action)
    {
        var book = CharacterActionBook.Instance;
        int count = book.FrameCount(action);
        if (count <= 0) return 0.35f;
        float total = 0f;
        for (int i = 0; i < count; i++) total += book.Delay(action, i);
        return Mathf.Clamp(total, 0.12f, 1.5f);
    }
}
