using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 地图初始化用的角色数值（由 GameClient 从账号角色数据填过来）。
/// 单独定义一个 DTO，地图这边就不用依赖 GameClient 的 CharacterStats。
/// </summary>
[System.Serializable]
public class MapInitialStats
{
    public int level = 1;
    public int exp;
    public int ap;
    public int job;
    public int mesos;
    public int hp = 50;
    public int maxHp = 50;
    public int mp = 10;
    public int maxMp = 10;
    public int str = 4;
    public int dex = 4;
    public int intStat = 4;
    public int luk = 4;
}

/// <summary>
/// 地图里的角色数值：等级 / 经验 / HP / MP / 力敏智运 / AP / 金币。
/// 等级与属性由 GameClient 保存到服务器，金币与道具由 MapInventory 在本机分角色保存。
///
/// 经验表用原版 1~30 级的经典数值，30 级以后按 1.12 倍递增近似。
/// </summary>
public class PlayerStats : MonoBehaviour
{
    public int level = 1;
    public int exp;
    public int ap;
    public int mesos;
    public int job;

    public int hp, maxHp = 50;
    public int mp, maxMp = 10;

    public int str = 4, dex = 4, intStat = 4, luk = 4;

    /// <summary>移动速度 / 跳跃力（百分比，原版默认 100；装备 incSpeed/incJump 会加在上面）。</summary>
    public int baseSpeed = 100;
    public int baseJump = 100;

    /// <summary>装备加成（inc* 累加）。</summary>
    public int EquipSpeed { get; private set; }
    public int EquipJump { get; private set; }

    // 技能 buff（加速/加跳）：不叠加，取更强的一次，到期自动失效
    private int buffSpeed;
    private int buffJump;
    private float buffUntil;

    public bool BuffActive => Time.time < buffUntil;
    public float BuffRemaining => Mathf.Max(0f, buffUntil - Time.time);

    /// <summary>装备 + buff 的速度加成。</summary>
    public int BonusSpeed => EquipSpeed + (BuffActive ? buffSpeed : 0);
    public int BonusJump => EquipJump + (BuffActive ? buffJump : 0);

    /// <summary>技能 buff：speed/jump 是百分比加成，seconds 是持续时间（秒）。</summary>
    public void ApplyBuff(int speedPct, int jumpPct, float seconds)
    {
        if (speedPct <= 0 && jumpPct <= 0) return;
        if (seconds <= 0f) return;                 // time=0 的是被动技能，不吃临时 buff
        buffSpeed = Mathf.Max(speedPct, BuffActive ? buffSpeed : 0);
        buffJump = Mathf.Max(jumpPct, BuffActive ? buffJump : 0);
        buffUntil = Mathf.Max(buffUntil, Time.time + seconds);
    }

    public void ClearBuff()
    {
        buffUntil = 0f;
        buffSpeed = buffJump = 0;
    }

    /// <summary>最终移动速度 / 跳跃力（百分比）。</summary>
    public int Speed => baseSpeed + BonusSpeed;
    public int JumpPower => baseJump + BonusJump;

    public float MoveSpeedFactor => Mathf.Clamp(Speed, 10, 200) / 100f;
    public float JumpPowerFactor => Mathf.Clamp(JumpPower, 10, 200) / 100f;

    /// <summary>原版 1~30 级每级所需经验。</summary>
    private static readonly int[] ExpTable =
    {
        15, 34, 57, 92, 135, 372, 560, 840, 1242, 1716,
        2360, 3216, 4200, 5460, 7050, 8840, 11040, 13740, 16680, 20280,
        24480, 29400, 35040, 41400, 48600, 56700, 65700, 75600, 86400, 98100,
    };

    /// <summary>装备加成（来自 ItemStats.json 的 inc* 字段）。</summary>
    public int BonusStr { get; private set; }
    public int BonusDex { get; private set; }
    public int BonusInt { get; private set; }
    public int BonusLuk { get; private set; }

    public int EffectiveStr => str + BonusStr;
    public int EffectiveDex => dex + BonusDex;
    public int EffectiveInt => intStat + BonusInt;
    public int EffectiveLuk => luk + BonusLuk;

    public float MpRegenTimer { get; private set; }
    /// <summary>最近一次升级的提示（HUD 用），过几秒自己清空。</summary>
    public string LastLevelUpMessage { get; private set; }
    private float levelUpMessageUntil;

    public bool IsFullMp => mp >= maxMp;

    /// <summary>武器攻击力：优先用装备表里的 incPAD，查不到才按等级估。</summary>
    public int WeaponAttack
    {
        get { return (weaponAttack > 0 ? weaponAttack : 15 + level * 2) + bonusAttack; }
    }

    private int weaponAttack, bonusAttack;
    private int equippedWeaponId;

    /// <summary>按穿在身上的装备累加属性/武器攻击力（找不到就退回等级估算）。</summary>
    public void ApplyEquipment(MapleCharacterLook look)
    {
        BonusStr = BonusDex = BonusInt = BonusLuk = 0;
        EquipSpeed = EquipJump = 0;
        weaponAttack = bonusAttack = 0;
        equippedWeaponId = 0;
        if (look == null) return;

        int[] slots =
        {
            MapleCharacterRenderer.SlotWeapon, MapleCharacterRenderer.SlotCap,
            MapleCharacterRenderer.SlotCoat, MapleCharacterRenderer.SlotLongcoat,
            MapleCharacterRenderer.SlotPants, MapleCharacterRenderer.SlotShoes,
            MapleCharacterRenderer.SlotGlove, MapleCharacterRenderer.SlotShield,
            MapleCharacterRenderer.SlotCape, MapleCharacterRenderer.SlotAccessory,
            MapleCharacterRenderer.SlotRing,
        };

        for (int i = 0; i < slots.Length; i++)
        {
            int id = look.GetSlot(slots[i]);
            if (id <= 0) continue;
            ItemCatalog.ItemInfo info;
            if (!ItemCatalog.TryGet(id, out info)) continue;

            BonusStr += info.str;
            BonusDex += info.dex;
            BonusInt += info.intStat;
            BonusLuk += info.luk;
            EquipSpeed += info.spd;
            EquipJump += info.jmp;
            if (slots[i] == MapleCharacterRenderer.SlotWeapon)
            {
                equippedWeaponId = id;
                // 武器攻击力 = incPAD（魔法武器用 incMAD）
                weaponAttack = JobCatalog.Family(job) == 2 && info.mad > 0 ? info.mad : info.pad;
            }
            else bonusAttack += info.pad;
        }
    }

    public int EquippedWeaponId => equippedWeaponId;

    public void Configure(MapInitialStats source)
    {
        if (source != null)
        {
            level = Mathf.Max(1, source.level);
            exp = Mathf.Max(0, source.exp);
            job = source.job;
            ap = source.ap;
            mesos = Mathf.Max(0, source.mesos);
            str = source.str;
            dex = source.dex;
            intStat = source.intStat;
            luk = source.luk;
            maxHp = Mathf.Max(1, source.maxHp);
            hp = Mathf.Clamp(source.hp <= 0 ? maxHp : source.hp, 1, maxHp);
            maxMp = Mathf.Max(1, source.maxMp);
            mp = Mathf.Clamp(source.mp, 0, maxMp);
        }
        else
        {
            hp = maxHp;
            mp = maxMp;
        }
    }

    public int ExpToNext
    {
        get
        {
            if (level <= ExpTable.Length) return ExpTable[Mathf.Max(0, level - 1)];
            double grown = ExpTable[ExpTable.Length - 1] * System.Math.Pow(1.12, level - ExpTable.Length);
            return (int)System.Math.Min(int.MaxValue, System.Math.Round(grown));
        }
    }

    public const int MaxLevel = 200;

    /// <summary>GM：直接升到满级（沿用手动升级的成长），经验清零并回满 HP/MP。</summary>
    public void SetMaxLevel()
    {
        if (level > MaxLevel) level = MaxLevel;
        while (level < MaxLevel) LevelUp();
        exp = 0;
        hp = maxHp;
        mp = maxMp;
        LastLevelUpMessage = "GM 满级 Lv." + level;
        levelUpMessageUntil = Time.time + 3.5f;
    }

    /// <summary>加经验并结算升级，返回升了几级。</summary>
    public int AddExp(int amount)
    {
        if (amount <= 0 || level >= MaxLevel) return 0;
        long total = (long)exp + amount;
        int gained = 0;
        while (level < MaxLevel && total >= ExpToNext)
        {
            total -= ExpToNext;
            LevelUp();
            gained++;
        }
        exp = level == MaxLevel ? 0 : (int)total;
        return gained;
    }

    private void LevelUp()
    {
        level++;
        switch (JobCatalog.Family(job))
        {
            case 1: maxHp += Random.Range(24, 29); maxMp += Random.Range(4, 7); break;
            case 2: maxHp += Random.Range(10, 15); maxMp += Random.Range(22, 25); break;
            case 3:
            case 4: maxHp += Random.Range(20, 25); maxMp += Random.Range(14, 17); break;
            case 5: maxHp += Random.Range(22, 29); maxMp += Random.Range(18, 24); break;
            default: maxHp += Random.Range(12, 17); maxMp += Random.Range(10, 13); break;
        }
        maxMp += intStat / 10;
        ap += 5;
        hp = maxHp;
        mp = maxMp;

        // 简单自动加点：主属性吃满（战士/海盗力量、法师智力、弓手敏捷、飞侠运气）
        int main = MainStatIndex();
        for (int i = 0; i < 5; i++)
        {
            ap--;
            switch (main)
            {
                case 0: str++; break;
                case 1: intStat++; break;
                case 2: dex++; break;
                default: luk++; break;
            }
        }
        LastLevelUpMessage = "升级！Lv." + level;
        levelUpMessageUntil = Time.time + 3.5f;
    }

    /// <summary>0=力量 1=智力 2=敏捷 3=运气（按职业大类）。</summary>
    private int MainStatIndex()
    {
        int cat = JobCatalog.Family(job);
        if (cat == 2) return 1;                       // 法师 → 智力
        if (cat == 3) return 2;                       // 弓手 → 敏捷
        if (cat == 4) return 3;                       // 飞侠 → 运气
        return 0;                                     // 战士 / 海盗 / 新手 → 力量
    }

    public bool TrySpendMp(int cost)
    {
        if (cost <= 0) return true;
        if (mp < cost) return false;
        mp -= cost;
        return true;
    }

    public void AddMesos(int amount)
    {
        mesos = (int)System.Math.Max(0L, System.Math.Min(int.MaxValue, (long)mesos + amount));
    }

    private readonly System.Collections.Generic.Dictionary<int, int> inventory =
        new System.Collections.Generic.Dictionary<int, int>();

    internal void ClearInventory()
    {
        inventory.Clear();
        ItemTotal = 0;
        LastItemName = null;
    }

    public int ItemKinds => inventory.Count;
    public int ItemTotal { get; private set; }
    public string LastItemName { get; private set; }
    private float lastItemUntil;

    public void AddItem(int itemId, string itemName, int count = 1)
    {
        if (itemId > 0)
        {
            int have;
            inventory.TryGetValue(itemId, out have);
            inventory[itemId] = have + count;
        }
        ItemTotal += count;
        LastItemName = itemName;
        lastItemUntil = Time.time + 3.5f;
    }

    public bool RemoveItem(int itemId, int count = 1)
    {
        int have;
        if (!inventory.TryGetValue(itemId, out have) || have < count) return false;
        have -= count;
        if (have <= 0) inventory.Remove(itemId);
        else inventory[itemId] = have;
        ItemTotal = Mathf.Max(0, ItemTotal - count);
        return true;
    }

    /// <summary>背包内容（道具 id → 数量）。</summary>
    public IReadOnlyDictionary<int, int> Items
    {
        get { return inventory; }
    }

    public int CountOf(int itemId)
    {
        int have;
        return inventory.TryGetValue(itemId, out have) ? have : 0;
    }

    private float recoveryStart, recoveryDuration;
    private int recoveryTotal, recovered;

    public void RecoverOverTime(int amount, int seconds)
    {
        recoveryStart = Time.time;
        recoveryDuration = seconds;
        recoveryTotal = amount;
        recovered = 0;
    }

    private void Update()
    {
        if (recoveryTotal > recovered && recoveryDuration > 0)
        {
            int due = Mathf.FloorToInt(recoveryTotal * Mathf.Clamp01((Time.time - recoveryStart) / recoveryDuration));
            if (hp > 0) hp = Mathf.Min(maxHp, hp + due - recovered);
            recovered = due;
        }
        // 慢速回蓝：每 2 秒 1 点（原版站街也会回，不然技能放两次就空了）
        if (mp < maxMp)
        {
            MpRegenTimer += Time.deltaTime;
            if (MpRegenTimer >= 2f)
            {
                MpRegenTimer -= 2f;
                mp = Mathf.Min(maxMp, mp + 1);
            }
        }

        if (LastLevelUpMessage != null && Time.time > levelUpMessageUntil)
            LastLevelUpMessage = null;
        if (LastItemName != null && Time.time > lastItemUntil)
            LastItemName = null;
    }
}
