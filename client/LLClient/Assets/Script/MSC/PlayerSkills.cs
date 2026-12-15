using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Entry = MapSkillBook.Entry;

public class PlayerSkills : MonoBehaviour
{
    private GameMapView view;
    private PlayerWalker walker;
    private MapleCharacterAnimator animator;
    private SkillEffectPlayer effects;
    private MapleCharacterLook look;
    private PlayerStats stats;
    private readonly Dictionary<int, float> readyAt = new Dictionary<int, float>();
    private readonly Entry[] bar = new Entry[6];
    private List<Entry> learned = new List<Entry>();
    private string prefKey;

    public IReadOnlyList<Entry> Bar => bar;
    public bool Casting { get; private set; }
    public int Job { get; private set; }
    public int Level => stats != null ? stats.level : 1;
    public MapleCharacterLook PreviewLook => look?.CopyForPreview();
    public bool CanUse(Entry skill) => skill != null && learned.Exists(e => e.id == skill.id);

    public Entry Preferred(Entry skill)
    {
        if (!CanUse(skill) || skill.ranks == null) return skill;
        int saved = PlayerPrefs.GetInt(prefKey + "rank." + skill.id, 0);
        if (saved > 0) return skill.AtLevel(saved);
        // 存档尚无已学技能等级。首次配置按最大蓝量可负担的最高档选取，之后以绑定为准。
        var affordable = System.Array.FindLast(skill.ranks, rank => rank.mpCon <= stats.maxMp);
        return skill.AtLevel(affordable?.level ?? skill.ranks[0].level);
    }
    public float Cooldown(Entry skill) => skill != null && readyAt.TryGetValue(skill.id, out float end)
        ? Mathf.Max(0f, end - Time.time) : 0f;

    public void Configure(GameMapView mapView, PlayerWalker playerWalker, MapleCharacterAnimator characterAnimator,
        SkillEffectPlayer effectPlayer, MapleCharacterLook characterLook, PlayerStats playerStats,
        int job, string characterName)
    {
        CancelCast();
        view = mapView;
        walker = playerWalker;
        animator = characterAnimator;
        effects = effectPlayer;
        look = characterLook;
        stats = playerStats;
        Job = job;
        string key = "LLClient.SkillBar." + characterName + "." + job + ".";
        if (key == prefKey) return;
        if (prefKey != null) readyAt.Clear();
        prefKey = key;
        learned = MapSkillBook.ForJob(job, int.MaxValue);
        System.Array.Clear(bar, 0, bar.Length);
        for (int i = 0; i < bar.Length; i++)
        {
            int id = PlayerPrefs.GetInt(prefKey + i, 0);
            var saved = learned.Find(e => e.id == id);
            if (saved != null && !System.Array.Exists(bar, e => e == saved)) bar[i] = saved;
        }
        for (int i = 0; i < bar.Length; i++)
            if (bar[i] == null) bar[i] = learned.Find(e => System.Array.IndexOf(bar, e) < 0);
        for (int i = 0; i < bar.Length; i++) bar[i] = Preferred(bar[i]);
    }

    public void Assign(Entry skill, int slot)
    {
        if (!CanUse(skill) || slot < 0 || slot >= bar.Length) return;
        PlayerPrefs.SetInt(prefKey + "rank." + skill.id, skill.level);
        int old = System.Array.FindIndex(bar, e => e != null && e.id == skill.id);
        if (old >= 0) bar[old] = bar[slot];
        bar[slot] = skill;
        for (int i = 0; i < bar.Length; i++) PlayerPrefs.SetInt(prefKey + i, bar[i]?.id ?? 0);
        PlayerPrefs.Save();
    }

    private void Update()
    {
        for (int i = 0; i < bar.Length; i++)
            if (Input.GetKeyDown(KeyCode.Alpha1 + i) || Input.GetKeyDown(KeyCode.Keypad1 + i))
            {
                TryCast(bar[i]);
                return;
            }
    }

    public void TryCast(Entry skill)
    {
        if (!CanUse(skill) || Casting || walker == null || view == null || view.Map == null ||
            walker.InputBlocked || walker.ActionLocked || walker.Climbing || stats.hp <= 0) return;
        float remaining = Cooldown(skill);
        if (remaining > 0 || !stats.TrySpendMp(skill.mpCon))
        {
            view.ShowText(walker.transform.position + Vector3.up * 1.1f,
                remaining > 0 ? "冷却 " + remaining.ToString("0.0") + "s" : "MP 不足", Color.cyan);
            return;
        }
        if (skill.cooltimeMs > 0) readyAt[skill.id] = Time.time + skill.cooltimeMs * 0.001f;
        Casting = true;
        walker.LockAction(0.05f);
        StartCoroutine(Cast(skill, walker.FacingRight ? 1 : -1, Level));
    }

    private IEnumerator Cast(Entry skill, int facing, int level)
    {
        yield return SkillActions.Perform(skill, look.weaponId, level, animator, effects,
            (stage, lines) => Resolve(skill, facing, level, stage, lines));
        Casting = false;
    }

    private void Resolve(Entry skill, int facing, int level, int stage, int lines)
    {
        if (stage == 0 && skill.time > 0)
        {
            if (skill.speed > 0 || skill.jump > 0) stats.ApplyBuff(skill.speed, skill.jump, skill.time);
            if (skill.restore > 0) stats.RecoverOverTime(skill.restore, skill.time);
        }
        if (!skill.Offensive) return;
        Vector2 feet = walker.Position;
        var targets = new List<MapActor>();
        foreach (var mob in view.Actors)
        {
            if (mob == null || !mob.IsAlive || !mob.IsMob || !mob.isActiveAndEnabled) continue;
            float x = (feet.x - mob.MapX) * facing; // WZ 判定框默认朝左
            float y = mob.MapY - feet.y;
            float halfHeight = Mathf.Max(5, (mob.HitCenter.y - mob.transform.position.y) * GameMapView.PixelsPerUnit);
            var box = skill.box;
            if (box != null && box.Length == 4)
            {
                if (x < box[0] - 10 || x > box[2] + 10 || y < box[1] || y - 2 * halfHeight > box[3]) continue;
            }
            else if (x > 15 || x < (skill.ball != 0 || skill.magic != 0 ? -300 : -135) ||
                y < -95 || y - 2 * halfHeight > 20) continue;
            targets.Add(mob);
        }
        targets.Sort((a, b) => Mathf.Abs(a.MapX - feet.x).CompareTo(Mathf.Abs(b.MapX - feet.x)));
        if (targets.Count == 0 && skill.ball != 0) effects.Strike(skill, level, stage, null, null);
        for (int i = 0; i < Mathf.Min(targets.Count, Mathf.Max(1, skill.mobCount)); i++)
        {
            var mob = targets[i];
            effects.Strike(skill, level, stage,
                () => mob != null && mob.IsAlive && mob.isActiveAndEnabled ? mob.HitCenter : (Vector3?)null,
                () => Damage(mob, skill, lines, facing));
        }
    }

    private void Damage(MapActor mob, Entry skill, int count, int facing)
    {
        if (mob == null || !mob.IsAlive) return;
        int[] lines = new int[count];
        int total = 0;
        for (int i = 0; i < count; i++)
        {
            lines[i] = skill.fixedDamage > 0 ? skill.fixedDamage :
                MapleDamage.Roll(stats, skill.damage > 0 ? skill.damage : 100);
            total += lines[i];
        }
        if (mob.reportHit != null)
        {
            foreach (int damage in lines) mob.reportHit(damage);
        }
        else
        {
            view.ShowHits(mob.DamagePosition, lines);
            mob.TakeHit(total, facing);
        }
    }

    private void OnDisable() => CancelCast();

    private void CancelCast()
    {
        StopAllCoroutines();
        Casting = false;
        if (effects != null) effects.Stop();
        if (animator != null) animator.playRate = 1f;
    }
}
