namespace AiRougue.Core.Stats
{
    /// <summary>
    /// 角色与召唤物统一属性类型（对照方案.txt §1.4 - §1.5）。
    /// </summary>
    public enum StatType
    {
        // 基础战斗与生存属性
        MaxHp = 0,
        ShieldMax = 1,
        MoveSpeed = 2,
        AttackDamage = 3,
        AttackSpeed = 4,
        Range = 5,
        ProjectileSpeed = 6,
        AoeRadius = 7,

        // 暴击与防御/功能加区属性
        CritChance = 8,
        CritDamage = 9,
        Dodge = 10,
        DamageReduction = 11,
        ArmorPen = 12,
        ExecuteThreshold = 13,
        LifeSteal = 14,
        Luck = 15,
        Regen = 16,
        EnergyRegen = 17,
        MaxEnergy = 18,

        // 元素、DoT、冷却与特殊乘区
        ElementDamage = 19,
        ElementPower = 20,
        DotDamage = 21,
        TickRate = 22,
        Cooldown = 23,
        ThornsDamage = 24,
        ProjectileCount = 25,

        // 召唤物专属属性
        FamiliarDamage = 26,
        FamiliarAttackSpeed = 27,
        FamiliarMoveSpeed = 28,
        FamiliarRange = 29,
        FamiliarHealth = 30,
        FamiliarSize = 31,
        FamiliarCrit = 32,
        FamiliarDuration = 33,
        FamiliarStatInherit = 34,
        FamiliarElementInherit = 35,
        FamiliarSpawnRate = 36,
        FamiliarMaxCount = 37
    }
}
