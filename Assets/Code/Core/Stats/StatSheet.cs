using System;
using System.Collections.Generic;
using AiRougue.Core.Data;

namespace AiRougue.Core.Stats
{
    /// <summary>
    /// 纯 C# 属性面板：实现方案.txt §1.4 属性公式与召唤物继承、§1.5 叠加语义与全部硬上限。
    /// </summary>
    public sealed class StatSheet
    {
        public const float MaxMultiplicativeBonusSum = 2.0f; // 倍率上限 3.0
        public const float MinCooldownFactor = 0.20f;
        public const float MinSpeedRatio = 0.20f;
        public const float MaxCritChance = 1.0f;
        public const float MaxDodge = 0.75f;
        public const float MaxDamageReduction = 0.80f;
        public const float MaxArmorPen = 1.0f;
        public const float MaxExecuteThreshold = 0.75f;
        public const float MaxLifeSteal = 0.30f;
        public const float MaxLuck = 20.0f;
        public const float DefaultInheritCoeff = 0.50f;
        public const float MaxInheritCoeff = 1.0f;

        private readonly Dictionary<StatType, float> baseValues = new Dictionary<StatType, float>();
        private readonly Dictionary<StatType, float> metaBonuses = new Dictionary<StatType, float>();
        private readonly Dictionary<StatType, float> additiveBonuses = new Dictionary<StatType, float>();
        private readonly Dictionary<StatType, float> multiplicativeBonuses = new Dictionary<StatType, float>();
        private readonly List<float> cooldownReductions = new List<float>();

        private float penaltyMultiplier = 1.0f; // cost_exempt 生效时为 0.5
        private bool statConvertActive;         // stat_convert (#151)

        public StatSheet()
        {
            InitializeDefaults();
        }

        public void InitializeDefaults()
        {
            baseValues.Clear();
            baseValues[StatType.MaxHp] = 100f;
            baseValues[StatType.ShieldMax] = 0f;
            baseValues[StatType.MoveSpeed] = 5f;
            baseValues[StatType.AttackDamage] = 10f;
            baseValues[StatType.AttackSpeed] = 1f;
            baseValues[StatType.Range] = 5f;
            baseValues[StatType.ProjectileSpeed] = 14f;
            baseValues[StatType.AoeRadius] = 1f;
            baseValues[StatType.CritChance] = 0.05f;
            baseValues[StatType.CritDamage] = 1.5f;
            baseValues[StatType.Dodge] = 0f;
            baseValues[StatType.DamageReduction] = 0f;
            baseValues[StatType.ArmorPen] = 0f;
            baseValues[StatType.ExecuteThreshold] = 0f;
            baseValues[StatType.LifeSteal] = 0f;
            baseValues[StatType.Luck] = 0f;
            baseValues[StatType.Regen] = 0f;
            baseValues[StatType.EnergyRegen] = 1f;
            baseValues[StatType.MaxEnergy] = 100f;
            baseValues[StatType.ElementDamage] = 1f;
            baseValues[StatType.ElementPower] = 1f;
            baseValues[StatType.DotDamage] = 1f;
            baseValues[StatType.TickRate] = 1f;
            baseValues[StatType.Cooldown] = 1f;
            baseValues[StatType.ThornsDamage] = 1f;
            baseValues[StatType.ProjectileCount] = 1f;

            baseValues[StatType.FamiliarDamage] = 1f;
            baseValues[StatType.FamiliarAttackSpeed] = 1f;
            baseValues[StatType.FamiliarMoveSpeed] = 1f;
            baseValues[StatType.FamiliarRange] = 1f;
            baseValues[StatType.FamiliarHealth] = 30f;
            baseValues[StatType.FamiliarSize] = 1f;
            baseValues[StatType.FamiliarCrit] = 0f;
            baseValues[StatType.FamiliarDuration] = 1f;
            baseValues[StatType.FamiliarStatInherit] = DefaultInheritCoeff;
            baseValues[StatType.FamiliarElementInherit] = DefaultInheritCoeff;
            baseValues[StatType.FamiliarSpawnRate] = 1f;
            baseValues[StatType.FamiliarMaxCount] = 0f;
        }

        public void ApplyCharacterBase(BaseStatsDef stats)
        {
            if (stats == null)
            {
                return;
            }

            baseValues[StatType.MaxHp] = stats.MaxHp;
            baseValues[StatType.MoveSpeed] = stats.MoveSpeed;
            baseValues[StatType.AttackDamage] = stats.AttackDamage;
            baseValues[StatType.AttackSpeed] = stats.AttackSpeed;
            baseValues[StatType.CritChance] = stats.CritChance;
            baseValues[StatType.CritDamage] = stats.CritMultiplier;
            baseValues[StatType.Range] = stats.Range;
            baseValues[StatType.ProjectileSpeed] = stats.ProjectileSpeed;
        }

        public void SetMetaBonus(StatType stat, float bonus)
        {
            metaBonuses[stat] = bonus;
        }

        public void SetCostExempt(bool enabled)
        {
            penaltyMultiplier = enabled ? 0.5f : 1.0f;
        }

        public void SetStatConvert(bool enabled)
        {
            statConvertActive = enabled;
        }

        public void AddAdditive(StatType stat, float delta)
        {
            float current = GetRaw(additiveBonuses, stat);
            additiveBonuses[stat] = current + delta;
        }

        public void AddMultiplicative(StatType stat, float delta)
        {
            float current = GetRaw(multiplicativeBonuses, stat);
            multiplicativeBonuses[stat] = current + delta;
        }

        public void AddCooldownReduction(float reduction)
        {
            if (reduction > 0f)
            {
                cooldownReductions.Add(Math.Min(0.95f, reduction));
            }
        }

        public void RemoveCooldownReduction(float reduction)
        {
            for (int i = 0; i < cooldownReductions.Count; i++)
            {
                if (Math.Abs(cooldownReductions[i] - reduction) < 0.0001f)
                {
                    cooldownReductions.RemoveAt(i);
                    return;
                }
            }
        }

        /// <summary>
        /// 方案.txt #152 stat_randomize：随机交换两项属性的 buff 加区数值（不触碰基础属性）。
        /// </summary>
        public bool SwapTwoAdditiveBonuses(Random rng)
        {
            if (additiveBonuses.Count < 2 || rng == null)
            {
                return false;
            }

            List<StatType> keys = new List<StatType>(additiveBonuses.Count);
            foreach (KeyValuePair<StatType, float> kv in additiveBonuses)
            {
                if (Math.Abs(kv.Value) > 0.0001f)
                {
                    keys.Add(kv.Key);
                }
            }

            if (keys.Count < 2)
            {
                return false;
            }

            int idxA = rng.Next(keys.Count);
            int idxB = rng.Next(keys.Count - 1);
            if (idxB >= idxA) idxB++;

            StatType statA = keys[idxA];
            StatType statB = keys[idxB];
            float tmp = additiveBonuses[statA];
            additiveBonuses[statA] = additiveBonuses[statB];
            additiveBonuses[statB] = tmp;
            return true;
        }

        public float GetBaseWithMeta(StatType stat)
        {
            return GetRaw(baseValues, stat) + GetRaw(metaBonuses, stat);
        }

        public float GetAdditiveBonus(StatType stat)
        {
            float raw = GetRaw(additiveBonuses, stat);
            return raw < 0f ? raw * penaltyMultiplier : raw;
        }

        public float GetMultiplicativeBonusSum(StatType stat)
        {
            float raw = GetRaw(multiplicativeBonuses, stat);
            if (raw < 0f)
            {
                raw *= penaltyMultiplier;
            }

            return Math.Min(MaxMultiplicativeBonusSum, raw);
        }

        /// <summary>
        /// 获取角色最终属性值（含乘区上限 3.0、加区硬上限、减区下限 20% 与 stat_convert）。
        /// </summary>
        public float GetFinal(StatType stat)
        {
            float baseVal = GetBaseWithMeta(stat);

            if (stat == StatType.Cooldown)
            {
                float factor = 1f;
                for (int i = 0; i < cooldownReductions.Count; i++)
                {
                    factor *= (1f - cooldownReductions[i]);
                }

                float addMult = GetMultiplicativeBonusSum(StatType.Cooldown);
                factor *= Math.Max(0.2f, 1f + addMult);
                float clamped = Math.Max(MinCooldownFactor, factor);
                return baseVal * clamped;
            }

            float multSum = GetMultiplicativeBonusSum(stat);
            float addSum = GetAdditiveBonus(stat);

            if (stat == StatType.AttackSpeed && statConvertActive)
            {
                float preConvertMove = ComputeUncappedMoveSpeed();
                addSum += preConvertMove * 0.5f;
            }

            float finalVal;
            if (IsAdditivePercentDamageLike(stat))
            {
                // 伤害/攻速等加区百分比（例如 T_hit +3% 伤害加区）按基值倍率叠加到最终值
                finalVal = baseVal * Math.Max(0.01f, 1f + multSum + addSum);
            }
            else
            {
                finalVal = baseVal * (1f + multSum) + addSum;
            }

            if (stat == StatType.MoveSpeed && statConvertActive)
            {
                finalVal *= 0.5f;
            }

            return ApplyHardClamp(stat, baseVal, finalVal);
        }

        /// <summary>
        /// 获取召唤物最终战斗属性（对照方案.txt §1.4 继承清单与不继承清单）。
        /// </summary>
        public float GetFamiliarFinal(StatType stat)
        {
            if (!IsInheritedByFamiliar(stat))
            {
                if (stat == StatType.MaxHp)
                {
                    float baseHp = GetBaseWithMeta(StatType.FamiliarHealth);
                    return baseHp * (1f + GetMultiplicativeBonusSum(StatType.FamiliarHealth)) + GetAdditiveBonus(StatType.FamiliarHealth);
                }

                return 0f;
            }

            float inheritCoeff = GetFinal(StatType.FamiliarStatInherit);
            float playerFinal = GetFinal(stat);
            float inherited = playerFinal * inheritCoeff;

            StatType familiarMultStat;
            StatType familiarAddStat;
            GetFamiliarOverrideStats(stat, out familiarMultStat, out familiarAddStat);

            float famMult = familiarMultStat != stat ? GetMultiplicativeBonusSum(familiarMultStat) : 0f;
            float famAdd = familiarAddStat != stat ? GetAdditiveBonus(familiarAddStat) : 0f;

            float result = inherited * (1f + famMult) + famAdd;
            return ApplyHardClamp(stat, Math.Max(0.01f, inherited), result);
        }

        public bool IsAtCap(StatType stat)
        {
            switch (stat)
            {
                case StatType.CritChance:
                    return GetFinal(stat) >= MaxCritChance - 0.0001f;
                case StatType.Dodge:
                    return GetFinal(stat) >= MaxDodge - 0.0001f;
                case StatType.DamageReduction:
                    return GetFinal(stat) >= MaxDamageReduction - 0.0001f;
                case StatType.ArmorPen:
                    return GetFinal(stat) >= MaxArmorPen - 0.0001f;
                case StatType.ExecuteThreshold:
                    return GetFinal(stat) >= MaxExecuteThreshold - 0.0001f;
                case StatType.LifeSteal:
                    return GetFinal(stat) >= MaxLifeSteal - 0.0001f;
                case StatType.Luck:
                    return GetFinal(stat) >= MaxLuck - 0.0001f;
                case StatType.FamiliarStatInherit:
                case StatType.FamiliarElementInherit:
                    return GetFinal(stat) >= MaxInheritCoeff - 0.0001f;
                default:
                    return GetRaw(multiplicativeBonuses, stat) >= MaxMultiplicativeBonusSum - 0.0001f;
            }
        }

        public static bool IsInheritedByFamiliar(StatType stat)
        {
            switch (stat)
            {
                case StatType.AttackDamage:
                case StatType.AttackSpeed:
                case StatType.Range:
                case StatType.ProjectileSpeed:
                case StatType.CritChance:
                case StatType.CritDamage:
                case StatType.AoeRadius:
                case StatType.ElementDamage:
                case StatType.DotDamage:
                case StatType.TickRate:
                case StatType.MoveSpeed:
                case StatType.Dodge:
                case StatType.ArmorPen:
                case StatType.Luck:
                    return true;
                default:
                    return false;
            }
        }

        private float ComputeUncappedMoveSpeed()
        {
            float baseMove = GetBaseWithMeta(StatType.MoveSpeed);
            return Math.Max(baseMove * MinSpeedRatio, baseMove * (1f + GetMultiplicativeBonusSum(StatType.MoveSpeed)) + GetAdditiveBonus(StatType.MoveSpeed));
        }

        private static bool IsAdditivePercentDamageLike(StatType stat)
        {
            return stat == StatType.AttackDamage
                || stat == StatType.AttackSpeed
                || stat == StatType.ElementPower;
        }

        private static float ApplyHardClamp(StatType stat, float baseVal, float value)
        {
            switch (stat)
            {
                case StatType.CritChance:
                    return Clamp(value, 0f, MaxCritChance);
                case StatType.Dodge:
                    return Clamp(value, 0f, MaxDodge);
                case StatType.DamageReduction:
                    return Clamp(value, 0f, MaxDamageReduction);
                case StatType.ArmorPen:
                    return Clamp(value, 0f, MaxArmorPen);
                case StatType.ExecuteThreshold:
                    return Clamp(value, 0f, MaxExecuteThreshold);
                case StatType.LifeSteal:
                    return Clamp(value, 0f, MaxLifeSteal);
                case StatType.Luck:
                    return Clamp(value, 0f, MaxLuck);
                case StatType.FamiliarStatInherit:
                case StatType.FamiliarElementInherit:
                    return Clamp(value, 0f, MaxInheritCoeff);
                case StatType.MoveSpeed:
                case StatType.AttackSpeed:
                    return Math.Max(baseVal * MinSpeedRatio, value);
                case StatType.MaxHp:
                    return Math.Max(1f, value);
                case StatType.ProjectileCount:
                    return Math.Max(1f, value);
                default:
                    return Math.Max(0f, value);
            }
        }

        private static void GetFamiliarOverrideStats(StatType stat, out StatType multStat, out StatType addStat)
        {
            multStat = stat;
            addStat = stat;
            switch (stat)
            {
                case StatType.AttackDamage:
                    multStat = StatType.FamiliarDamage;
                    break;
                case StatType.AttackSpeed:
                    multStat = StatType.FamiliarAttackSpeed;
                    break;
                case StatType.MoveSpeed:
                    multStat = StatType.FamiliarMoveSpeed;
                    break;
                case StatType.Range:
                    multStat = StatType.FamiliarRange;
                    break;
                case StatType.CritChance:
                    addStat = StatType.FamiliarCrit;
                    break;
            }
        }

        private static float GetRaw(Dictionary<StatType, float> map, StatType stat)
        {
            float val;
            return map.TryGetValue(stat, out val) ? val : 0f;
        }

        private static float Clamp(float value, float min, float max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }
    }
}
