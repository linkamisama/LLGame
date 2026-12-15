using System.Collections;
using UnityEngine;

/// <summary>
/// 地图里的基础战斗：Ctrl / Z 出普攻（用当前武器真实的攻击动作），
/// 动画到命中点时打前方一个矩形范围内的怪物，怪物掉血、受击、死亡。
///
/// 伤害走 MapleDamage 公式（力量/敏捷/武器攻击力 + 85%~100% 熟练度浮动），
/// 技能倍率按 100%（普攻）。
/// </summary>
public class PlayerCombat : MonoBehaviour
{
    [Header("攻击范围（地图像素）")]
    public float Range = 95f;
    public float VerticalRange = 70f;

    /// <summary>两次攻击之间的间隔（秒），加上动作本身时长。</summary>
    public float Cooldown = 0.08f;

    private GameMapView view;
    private PlayerWalker walker;
    private MapleCharacterAnimator animator;
    private MapleCharacterLook look;
    private PlayerStats stats;

    private string primaryAction = "stand1";
    private string secondaryAction;
    private bool useSecondary;
    private bool attacking;

    public bool Attacking => attacking;

    public void Configure(GameMapView mapView, PlayerWalker playerWalker,
        MapleCharacterAnimator characterAnimator, MapleCharacterLook characterLook, PlayerStats playerStats)
    {
        StopAllCoroutines();
        attacking = false;
        view = mapView;
        walker = playerWalker;
        animator = characterAnimator;
        look = characterLook;
        stats = playerStats;
        primaryAction = SkillActions.DefaultAttackAction(look != null ? look.weaponId : 0);
        secondaryAction = SkillActions.AlternateAttackAction(look != null ? look.weaponId : 0, primaryAction);
    }

    private void Update()
    {
        if (view == null || walker == null || animator == null) return;
        if (Input.GetKeyDown(KeyCode.LeftControl) || Input.GetKeyDown(KeyCode.RightControl) ||
            Input.GetKeyDown(KeyCode.Z))
            TryAttack();
    }

    private void TryAttack()
    {
        if (attacking) return;
        if (walker.Climbing) return;
        if (walker.InputBlocked) return;          // 对话中
        if (walker.ActionLocked) return;          // 正在放技能 / 上一次出招
        if (primaryAction == "stand1") return;   // 这个武器没有可用攻击动作

        string action = primaryAction;
        if (secondaryAction != null && useSecondary) action = secondaryAction;
        useSecondary = !useSecondary;

        animator.playRate = SkillActions.AttackRate(look != null ? look.weaponId : 0);
        attacking = true;
        walker.LockAction(ActionDuration(action) / animator.playRate);
        animator.Play(action, false);
        StartCoroutine(SwingRoutine(action));
    }

    private IEnumerator SwingRoutine(string action)
    {
        int hitFrame = CharacterActionBook.Instance.StrikeFrame(action);
        while (animator.playing && animator.currentAction == action && animator.Frame < hitFrame)
            yield return null;
        if (animator.currentAction == action) HitOnce();
        while (animator.playing && animator.currentAction == action) yield return null;
        yield return new WaitForSeconds(Cooldown);
        attacking = false;
    }

    private void OnDisable()
    {
        StopAllCoroutines();
        attacking = false;
    }

    private void HitOnce()
    {
        if (view == null) return;
        int facing = walker.FacingRight ? 1 : -1;
        float px = walker.Position.x;
        float py = walker.Position.y;

        foreach (var actor in view.Actors)
        {
            if (actor == null || !actor.IsAlive || !actor.IsMob) continue;
            float dx = actor.MapX - px;
            if (Mathf.Abs(dx) > Range) continue;
            if (Mathf.Abs(actor.MapY - py) > VerticalRange) continue;
            // 只打身前：方向一致，或者贴脸（±10px 内两边都能打到）
            if (Mathf.Abs(dx) > 10f && Mathf.Sign(dx) != facing) continue;

            int damage = MapleDamage.Roll(stats, 100);
            actor.TakeHit(damage, facing);
            if (actor.reportHit == null) view.ShowDamage(actor.DamagePosition, damage);
        }
    }

    private float ActionDuration(string action)
    {
        var book = CharacterActionBook.Instance;
        int count = book.FrameCount(action);
        if (count <= 0) return 0.3f;
        float total = 0f;
        for (int i = 0; i < count; i++) total += book.Delay(action, i);
        return total;
    }
}
