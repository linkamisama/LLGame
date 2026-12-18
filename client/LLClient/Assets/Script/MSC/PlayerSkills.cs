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
    private readonly List<Entry> available = new List<Entry>();
    private readonly Dictionary<int, int> invested = new Dictionary<int, int>();
    private string prefKey, pointsKey;

    public IReadOnlyList<Entry> Bar => bar;
    public IReadOnlyList<Entry> Available => available;
    public bool Casting { get; private set; }
    public int Job { get; private set; }
    public int Level => stats != null ? stats.level : 1;
    public MapleCharacterLook PreviewLook => look?.CopyForPreview();

    // 只持久化投入，升级、切图和重新登录均按当前等级结算，避免重复发点。
    public static int Earned(int level) => level < 10 ? 0 : 1 + 3 * (Mathf.Min(level, PlayerStats.MaxLevel) - 10);
    public int Remaining
    {
        get
        {
            int points = Earned(Level);
            foreach (var rank in invested.Values) points -= rank;
            return Mathf.Max(0, points);
        }
    }

    public int RankOf(int id) => invested.TryGetValue(id, out int rank) ? rank : 0;

    public string UpgradeBlock(Entry skill)
    {
        if (skill == null || !available.Contains(skill)) return "职业不符";
        if (RankOf(skill.id) >= skill.level) return "已满级";
        if (skill.requirements != null)
            foreach (var req in skill.requirements)
                if (RankOf(req.id) < req.level)
                    return "需要 " + (available.Find(e => e.id == req.id)?.name ?? req.id.ToString()) + " Lv." + req.level;
        return Remaining == 0 ? "技能点不足" : null;
    }

    public bool Upgrade(Entry skill)
    {
        if (UpgradeBlock(skill) != null) return false;
        int rank = RankOf(skill.id) + 1;
        invested[skill.id] = rank;
        PlayerPrefs.SetInt(pointsKey + skill.id, rank);
        if (skill.Active)
        {
            bool bound = false;
            for(int i=0;i<bar.Length;i++)
                if(bar[i]?.id==skill.id)
                {
                    bar[i]=skill.AtLevel(rank);
                    bound=true;
                }
            if(!bound && rank==1)
            {
                int empty=System.Array.IndexOf(bar,null);
                if(empty>=0)bar[empty]=skill.AtLevel(rank);
            }
        }
        SaveBar();
        return true;
    }

    private Entry Learned(Entry skill)
    {
        if (skill == null || RankOf(skill.id) == 0) return null;
        return available.Find(e => e.id == skill.id && e.Active)?.AtLevel(RankOf(skill.id));
    }

    public bool CanUse(Entry skill) => skill != null && skill.Active && RankOf(skill.id) > 0;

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
        pointsKey = "LLClient.SkillPoints.v1." + characterName + ".";
        available.Clear();
        available.AddRange(MapSkillBook.ForJob(job));
        invested.Clear();
        // 先恢复前置职业，再恢复本职业。旧快捷栏的预览等级不能当作加点记录。
        int budget = Earned(Level);
        for (int i = available.Count - 1; i >= 0; --i)
        {
            var skill = available[i];
            int rank = Mathf.Clamp(PlayerPrefs.GetInt(pointsKey + skill.id, 0), 0, Mathf.Min(budget, skill.level));
            if (rank == 0) continue;
            invested[skill.id] = rank;
            budget -= rank;
        }
        for (int group = 0; group < Combos.Length; group++)
        {
            string json = PlayerPrefs.GetString(prefKey + "combo." + group, "");
            Combo value = null;
            if (json.Length > 0)
                try { value = JsonUtility.FromJson<Combo>(json); }
                catch (System.ArgumentException) { }
            Combos[group] = value?.ids?.Length == 3 ? value : new Combo();
        }
        System.Array.Clear(bindings, 0, bindings.Length);
        System.Array.Clear(bar, 0, bar.Length);
        for (int i = 0; i < bar.Length; i++)
        {
            int id = PlayerPrefs.GetInt(prefKey + i, 0);
            if (id < 0 && id >= -Combos.Length)
            {
                bar[i] = First(-id - 1);
                if (bar[i] != null) bindings[i] = -id;
                continue;
            }
            var saved = Learned(available.Find(e => e.id == id));
            if (saved != null && RegularSlot(id)<0) bar[i] = saved;
        }
        foreach (var skill in available)
        {
            int slot = System.Array.IndexOf(bar, null);
            if (slot < 0) break;
            if (CanUse(skill) && !System.Array.Exists(bar, e => e?.id == skill.id)) bar[slot] = Learned(skill);
        }
    }

    private int RegularSlot(int id)
    {
        for(int i=0;i<bar.Length;i++)
            if(bindings[i]==0 && bar[i]?.id==id)return i;
        return -1;
    }

    public void Assign(Entry skill, int slot)
    {
        if (!CanUse(skill) || slot < 0 || slot >= bar.Length) return;
        skill = Learned(skill);
        int old = RegularSlot(skill.id);
        if (old >= 0 && bindings[old] == 0)
        {
            bar[old] = bar[slot];
            bindings[old] = bindings[slot];
        }
        bindings[slot] = 0;
        bar[slot] = skill;
        SaveBar();
    }

    private void SaveBar()
    {
        for (int i = 0; i < bar.Length; i++) PlayerPrefs.SetInt(prefKey + i, bindings[i] > 0 ? -bindings[i] : bar[i]?.id ?? 0);
        PlayerPrefs.Save();
    }

    [System.Serializable]
    public class Combo
    {
        public int[] ids = new int[3];
        public string name = "";
        public bool shout;
    }

    public readonly Combo[] Combos = new Combo[5];
    private readonly int[] bindings = new int[6]; // 0 为单技能，1~5 为组合栏
    public int Binding(int slot) => bindings[slot];
    public bool EditingName { get; set; }
    public System.Action<string> Announce;
    private bool chaining;

    public Entry ComboSkill(int group, int index)
    {
        int id = Combos[group].ids[index];
        return id == 0 ? null : available.Find(e => e.id == id && CanUse(e));
    }

    private Entry First(int group)
    {
        for (int i = 0; i < 3; ++i)
            if (ComboSkill(group, i) is Entry first) return Learned(first);
        return null;
    }

    public void SaveCombo(int group)
    {
        PlayerPrefs.SetString(prefKey + "combo." + group, JsonUtility.ToJson(Combos[group]));
        for (int i = 0; i < bindings.Length; ++i)
            if (bindings[i] == group + 1)
            {
                bar[i] = First(group);
                if (bar[i] == null) bindings[i] = 0;
            }
        SaveBar();
    }

    public void BindCombo(int group, int slot)
    {
        var first = First(group);
        if (first == null || slot < 0 || slot >= bar.Length) return;
        bar[slot] = first;
        bindings[slot] = group + 1;
        SaveBar();
    }

    public void UseSlot(int slot)
    {
        if (EditingName || chaining) return;
        if (bindings[slot] == 0) TryCast(bar[slot]);
        else PlayCombo(bindings[slot] - 1);
    }

    public void PlayCombo(int group)
    {
        if (EditingName || chaining || Casting || walker == null || walker.InputBlocked ||
            walker.ActionLocked || stats.hp <= 0 || First(group) == null) return;
        StartCoroutine(Sequence(group));
    }

    private IEnumerator Sequence(int group)
    {
        chaining = true;
        var combo = Combos[group];
        var sequence = (int[])combo.ids.Clone();
        bool started = false;
        foreach (int id in sequence)
        {
            if (id == 0) continue;
            if (walker.InputBlocked || walker.Climbing || stats.hp <= 0) break;
            TryCast(available.Find(e => e.id == id));
            if (!Casting) break;
            if (!started && combo.shout && !string.IsNullOrWhiteSpace(combo.name))
                Announce?.Invoke(combo.name);
            started = true;
            while (Casting || walker.ActionLocked) yield return null;
        }
        chaining = false;
    }

    private void Update()
    {
        for (int i = 0; i < bar.Length; i++)
            if (Input.GetKeyDown(KeyCode.Alpha1 + i) || Input.GetKeyDown(KeyCode.Keypad1 + i))
            {
                UseSlot(i);
                return;
            }
    }

    public void TryCast(Entry skill)
    {
        skill = Learned(skill);
        if (skill == null || EditingName || Casting || walker == null || view == null || view.Map == null ||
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
        chaining = false;
        Casting = false;
        if (effects != null) effects.Stop();
        if (animator != null) animator.playRate = 1f;
    }
}
