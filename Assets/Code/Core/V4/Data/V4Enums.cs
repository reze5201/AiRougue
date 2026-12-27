using System;

namespace AiRougue.Core.V4.Data
{
    /// <summary>
    /// V4 六元素循环克制体系：火 → 毒 → 土 → 雷 → 冰 → 风 → 火。
    /// </summary>
    public enum V4Element
    {
        None = 0,
        Fire = 1,
        Poison = 2,
        Earth = 3,
        Lightning = 4,
        Ice = 5,
        Wind = 6
    }

    public static class V4ElementUtil
    {
        public const float CounterMultiplier = 1.60f;
        public const float ResonanceMultiplier = 1.35f;
        public const float NeutralMultiplier = 1.00f;
        public const float ResistedMultiplier = 0.80f;

        /// <summary>
        /// 返回攻击元素是否克制目标元素（火→毒→土→雷→冰→风→火）。
        /// </summary>
        public static bool Counters(V4Element attacker, V4Element defender)
        {
            if (attacker == V4Element.None || defender == V4Element.None)
            {
                return false;
            }

            switch (attacker)
            {
                case V4Element.Fire: return defender == V4Element.Poison;
                case V4Element.Poison: return defender == V4Element.Earth;
                case V4Element.Earth: return defender == V4Element.Lightning;
                case V4Element.Lightning: return defender == V4Element.Ice;
                case V4Element.Ice: return defender == V4Element.Wind;
                case V4Element.Wind: return defender == V4Element.Fire;
                default: return false;
            }
        }

        /// <summary>
        /// 计算 V4 显式元素压制乘区 M_elem（克制 ×1.60 / 共鸣 ×1.35 / 中性 ×1.00 / 被克制 ×0.80）。
        /// </summary>
        public static float ComputeElementMultiplier(
            V4Element attackElement,
            V4Element targetBiomeOrArmorElement,
            V4Element targetPreStatusElement = V4Element.None)
        {
            if (attackElement == V4Element.None)
            {
                return NeutralMultiplier;
            }

            if (Counters(attackElement, targetBiomeOrArmorElement) || Counters(attackElement, targetPreStatusElement))
            {
                return CounterMultiplier;
            }

            if (targetPreStatusElement != V4Element.None && targetPreStatusElement == attackElement)
            {
                return ResonanceMultiplier;
            }

            if (Counters(targetBiomeOrArmorElement, attackElement))
            {
                return ResistedMultiplier;
            }

            return NeutralMultiplier;
        }

        public static V4Element Parse(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return V4Element.None;
            }

            V4Element parsed;
            if (Enum.TryParse<V4Element>(text.Trim(), true, out parsed))
            {
                return parsed;
            }

            throw new FormatException("未知的 V4 元素类型: " + text);
        }
    }

    public enum V4SlotCategory
    {
        Trigger = 0,
        Effect = 1,
        Multiplier = 2,
        Cost = 3,
        Law = 4
    }

    public enum V4CarrierType
    {
        Weapon = 0,
        CoreSkill = 1
    }

    public enum V4ExecMode
    {
        Simultaneous = 0,
        Sequential = 1
    }

    public enum V4TriggerEventKind
    {
        OnAttackHit = 0,
        OnMoveDistance = 1,
        OnHurt = 2,
        OnKill = 3,
        OnUnitDeath = 4,
        OnActiveSkill = 5,
        OnCrit = 6,
        OnElementReaction = 7,
        OnDodge = 8,
        OnHpLoss = 9,
        OnStandStill = 10,
        OnShieldAbsorb = 11,
        OnComboFinisher = 12
    }

    public enum V4TargetFilter
    {
        Enemy = 0,
        Ally = 1,
        Self = 2,
        AnyUnit = 3,
        AnyAlly = 4
    }

    public enum V4MultiplierType
    {
        Growth = 0,
        Elemental = 1,
        ThresholdReduction = 2,
        Resonance = 3,
        GoldGreed = 4,
        StatusHunter = 5,
        CastFlow = 6,
        ComboRhythm = 7
    }

    public enum V4CostType
    {
        HpPercent = 0,
        Stamina = 1,
        Mana = 2,
        Slow = 3,
        Fragile = 4,
        ExtraIcd = 5,
        MinionDecay = 6,
        SacrificeMinion = 7,
        ClearShield = 8,
        SelfRoot = 9,
        AmmoReload = 10
    }

    public enum V4CostEnforcement
    {
        PreCheck = 0,
        PostPay = 1
    }

    public enum V4LawScope
    {
        ThisCarrier = 0,
        LinkedCarriers = 1
    }

    public enum V4HpLossSource
    {
        EnemyDamageOnly = 0,
        AnyHpLoss = 1
    }

    public enum V4ActorTeam
    {
        Player = 0,
        Ally = 1,
        Enemy = 2
    }

    public enum V4Rarity
    {
        Common = 1,
        Uncommon = 2,
        Rare = 3,
        Epic = 4,
        Legendary = 5
    }

    public static class V4RarityUtil
    {
        public static V4Rarity Parse(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return V4Rarity.Common;
            }

            V4Rarity parsed;
            if (Enum.TryParse<V4Rarity>(text.Trim(), true, out parsed))
            {
                return parsed;
            }

            throw new FormatException("未知的 V4 稀有度: " + text);
        }

        public static int GetSalvageGold(V4Rarity rarity)
        {
            switch (rarity)
            {
                case V4Rarity.Common: return 15;
                case V4Rarity.Uncommon: return 35;
                case V4Rarity.Rare: return 80;
                case V4Rarity.Epic: return 120;
                case V4Rarity.Legendary: return 180;
                default: return 15;
            }
        }
    }
}
