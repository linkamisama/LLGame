using UnityEngine;

/// <summary>
/// 伤害公式（原版 1 转版本的简化版）。
///
/// 原版：
///   战士/海盗 (STR*4 + DEX) * 武器攻击力 / 100 * 技能倍率
///   法师      (INT*4 + LUK) * 魔法力     / 100 * 技能倍率
///   弓手      (DEX*4 + STR) * 武器攻击力 / 100 * 技能倍率
///   飞侠      (LUK*4 + DEX) * 武器攻击力 / 100 * 技能倍率
///
/// 这里唯一缺的是「武器攻击力」——原版存在 Item.wz 的 incPAD 里，本项目还没导装备属性，
/// 所以用等级估算（见 PlayerStats.WeaponAttack）。熟练度按原版习惯取 85%~100% 的随机浮动。
/// </summary>
public static class MapleDamage
{
    /// <summary>一次攻击的伤害（已经做过熟练度浮动）。skillPercent = 技能伤害百分比，普攻传 100。</summary>
    public static int Roll(PlayerStats stats, int skillPercent)
    {
        if (stats == null) return 1;

        int cat = JobCatalog.Family(stats.job);
        float main, secondary;
        switch (cat)
        {
            case 2:  // 法师
                main = stats.EffectiveInt; secondary = stats.EffectiveLuk; break;
            case 3:  // 弓手
                main = stats.EffectiveDex; secondary = stats.EffectiveStr; break;
            case 4:  // 飞侠
                main = stats.EffectiveLuk; secondary = stats.EffectiveDex; break;
            default: // 战士 / 海盗 / 新手
                main = stats.EffectiveStr; secondary = stats.EffectiveDex; break;
        }

        float baseDamage = (main * 4f + secondary) * stats.WeaponAttack / 100f;
        float ratio = Mathf.Max(1, skillPercent) / 100f;
        float mastery = Random.Range(0.85f, 1f);   // 原版熟练度浮动
        int damage = Mathf.RoundToInt(baseDamage * ratio * mastery);
        return Mathf.Max(1, damage);
    }
}
