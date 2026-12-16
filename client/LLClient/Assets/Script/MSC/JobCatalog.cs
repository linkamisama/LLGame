using System.Collections.Generic;

/// <summary>
/// 职业分组与代表武器映射（冒险岛职业树）。
/// 职业编号 = 技能 ID / 10000，见 SkillCatalog.JobOf。
/// 武器 itemId 的类别以 GlobalMarketDataItemDetailCategory_Weapon.json 为准：
///   130xxxx 单手剑 / 131xxxx 单手斧 / 132xxxx 单手锤 / 133xxxx 短刀
///   137xxxx 短杖 / 138xxxx 长杖
///   140xxxx 双手剑 / 141xxxx 双手斧 / 142xxxx 双手锤 / 143xxxx 矛 / 144xxxx 长枪
///   145xxxx 弓 / 146xxxx 弩 / 147xxxx 拳套 / 148xxxx 指虎 / 149xxxx 火枪
/// 已由 export_character_actions.py 导出帧数据。
/// </summary>
public static class JobCatalog
{
    public static readonly int[] FirstJobs = { 100, 200, 300, 400, 500, 1100, 1200, 1300, 1400, 1500, 2100, 2200 };

    public static int Family(int job)
    {
        if (job >= 2200 && job <= 2218) return 2;
        if (job >= 2100 && job <= 2112) return 1;
        return job % 1000 / 100;
    }

    // 对应 ItemStats 中已导出、有角色动作且等级要求不超过 10 的武器。
    public static int InitialWeapon(int job)
    {
        if (job == 2100) return 1442077;
        if (job == 1400) return 1472000;
        switch (Family(job))
        {
            case 2: return 1372005;
            case 3: return 1452002;
            case 4: return 1332007;
            case 5: return 1482000;
            default: return WeaponSword;
        }
    }

    public enum Group
    {
        All = 0,
        Beginner = 1,
        Warrior = 2,
        Mage = 3,
        Archer = 4,
        Thief = 5,
        Pirate = 6,
        Hero = 7,
    }

    /// <summary>下拉可选的大类（不含 Beginner，新手技能并入 All 或各自职业）。</summary>
    public static readonly Group[] SelectableGroups =
    {
        Group.All, Group.Warrior, Group.Mage, Group.Archer, Group.Thief, Group.Pirate, Group.Hero
    };

    // 代表武器（itemId）——名称严格对应原版武器分类。
    public const int WeaponSword = 1302000;         // 单手剑
    public const int WeaponDagger = 1332000;        // 短刀
    public const int WeaponWand = 1372000;          // 短杖
    public const int WeaponStaff = 1382000;         // 长杖
    public const int WeaponTwoHandSword = 1402000;  // 双手剑
    public const int WeaponSpear = 1432000;         // 矛
    public const int WeaponPolearm = 1442000;       // 长枪
    public const int WeaponBow = 1452000;           // 弓
    public const int WeaponCrossbow = 1462000;      // 弩
    public const int WeaponClaw = 1472000;          // 拳套
    public const int WeaponKnuckle = 1482000;       // 指虎
    public const int WeaponGun = 1492000;           // 火枪

    private static readonly Dictionary<int, string> WeaponNames = new Dictionary<int, string>
    {
        { WeaponSword, "单手剑" }, { WeaponDagger, "短刀" }, { WeaponWand, "短杖" },
        { WeaponStaff, "长杖" }, { WeaponTwoHandSword, "双手剑" }, { WeaponSpear, "矛" },
        { WeaponPolearm, "长枪" }, { WeaponBow, "弓" }, { WeaponCrossbow, "弩" },
        { WeaponClaw, "拳套" }, { WeaponKnuckle, "指虎" }, { WeaponGun, "火枪" },
    };

    /// <summary>大类名称。</summary>
    public static string GroupName(Group g)
    {
        switch (g)
        {
            case Group.All: return "全部职业";
            case Group.Beginner: return "新手";
            case Group.Warrior: return "战士系";
            case Group.Mage: return "魔法师系";
            case Group.Archer: return "弓箭手系";
            case Group.Thief: return "飞侠系";
            case Group.Pirate: return "海盗系";
            case Group.Hero: return "英雄职业";
            default: return "全部职业";
        }
    }

    /// <summary>按职业编号取所属大类。</summary>
    public static Group GroupOf(int job)
    {
        if (job < 100) return Group.Beginner;
        if (job < 200) return Group.Warrior;
        if (job < 300) return Group.Mage;
        if (job < 400) return Group.Archer;
        if (job < 500) return Group.Thief;
        if (job < 600) return Group.Pirate;
        return Group.Hero;
    }

    // 职业编号与原版职业树一致：
    //   110 剑客 / 111 勇士 / 112 英雄
    //   120 准骑士 / 121 白骑士 / 122 圣骑士
    //   130 枪战士 / 131 龙骑士 / 132 黑骑士
    private static readonly Dictionary<int, string> JobNames = new Dictionary<int, string>
    {
        {100,"战士"},{110,"剑客"},{111,"勇士"},{112,"英雄"},
        {120,"准骑士"},{121,"白骑士"},{122,"圣骑士"},
        {130,"枪战士"},{131,"龙骑士"},{132,"黑骑士"},
        {200,"魔法师"},{210,"火毒法师"},{211,"火毒巫师"},{212,"火毒大魔导"},
        {220,"冰雷法师"},{221,"冰雷巫师"},{222,"冰雷大魔导"},
        {230,"牧师"},{231,"祭司"},{232,"主教"},
        {300,"弓箭手"},{310,"猎人"},{311,"游侠"},{312,"神射手"},
        {320,"弩手"},{321,"狙击手"},{322,"神弩手"},
        {400,"飞侠"},{410,"刺客"},{411,"无影人"},{412,"隐士"},
        {420,"侠盗"},{421,"独行侠"},{422,"侠盗长者"},
        {430,"影舞者"},{431,"影舞者"},{432,"影舞者"},{433,"影舞者"},{434,"影舞者"},
        {500,"海盗"},{510,"格斗家"},{511,"武僧"},{512,"拳圣"},
        {520,"枪手"},{521,"神枪手"},{522,"船长"},
    };

    /// <summary>子职业中文名；未收录的返回「职业 + 编号」。</summary>
    public static string JobName(int job)
    {
        string name;
        return JobNames.TryGetValue(job, out name) ? name : "职业" + job;
    }

    /// <summary>某职业的代表武器 itemId（按原版武器类型）。</summary>
    public static int WeaponForJob(int job)
    {
        // 战士系：枪战士分支(130~132)用长枪，剑客/准骑士分支用单手剑
        if (job >= 130 && job <= 132) return WeaponPolearm;
        if (job >= 100 && job < 200) return WeaponSword;
        // 魔法师系：短杖
        if (job >= 200 && job < 300) return WeaponWand;
        // 弓箭手系：弩手分支用弩，其余用弓
        if (job >= 320 && job < 400) return WeaponCrossbow;
        if (job >= 300 && job < 400) return WeaponBow;
        // 飞侠系：刺客(410~412)用拳套，侠盗/影舞者用短刀
        if (job >= 410 && job <= 412) return WeaponClaw;
        if (job >= 400 && job < 500) return WeaponDagger;
        // 海盗系：枪手分支用火枪，格斗分支用指虎
        if (job >= 520 && job < 600) return WeaponGun;
        if (job >= 500 && job < 600) return WeaponKnuckle;
        // 英雄职业/其他：默认单手剑
        return WeaponSword;
    }

    /// <summary>武器中文名。</summary>
    public static string WeaponName(int weaponId)
    {
        string name;
        return WeaponNames.TryGetValue(weaponId, out name) ? name : weaponId.ToString();
    }

    /// <summary>某大类的代表职业编号（用于切换下拉时选一把代表武器）。</summary>
    public static int RepresentativeJob(Group g)
    {
        switch (g)
        {
            case Group.Warrior: return 110;
            case Group.Mage: return 210;
            case Group.Archer: return 310;
            case Group.Thief: return 410;
            case Group.Pirate: return 510;
            case Group.Hero: return 1000;
            default: return 100;
        }
    }
}
