using System;
using System.Collections.Generic;

namespace AiRougue.Core.Buff.Element
{
    public sealed class ElementReactionStepResult
    {
        public ElementReactionDef Reaction;
        public float FinalMultiplier;
        public float AoeRadius;
        public bool UtilizedBonusTriggered;
    }

    public sealed class ElementChainResolveResult
    {
        public readonly List<ElementReactionStepResult> Steps = new List<ElementReactionStepResult>();
        public string TerminalStateName;
        public bool TriggeredElementStorm;
        public float TotalMultiplierSum;
    }

    /// <summary>
    /// 元素链管理器与结算引擎（严格实现方案.txt §10.5：相邻对全判定、链长衰减、时序状态池、顺序/集合终态）。
    /// </summary>
    public sealed class ElementChainEngine
    {
        public const int DefaultMaxLength = 5;
        public const int ExtendedMaxLength = 7;
        public const float DefaultDecayCoeff = 0.15f;
        public const float ExtendedDecayCoeff = 0.09f;

        private readonly List<ElementType> chain = new List<ElementType>(ExtendedMaxLength);
        private readonly HashSet<string> ownedModifierIds = new HashSet<string>(StringComparer.Ordinal);

        public bool ChainExtend { get; set; }
        public bool SetElementActive { get; set; }
        public bool ChainLock { get; set; }
        public bool ChainReverse { get; set; }
        public bool StackShare { get; set; }
        public bool TagFusion { get; set; }
        public bool ResMeltActive { get; set; }
        public bool ResBurnActive { get; set; }
        public bool ResShockActive { get; set; }
        public bool SetPoisonActive { get; set; }
        public bool SetShockActive { get; set; }
        public float DurationMultiplier { get; set; }

        public ElementChainEngine()
        {
            DurationMultiplier = 1.0f;
        }

        public IReadOnlyList<ElementType> Chain
        {
            get { return chain; }
        }

        public int MaxLength
        {
            get
            {
                // §11.2 冲突：chain_lock 生效时暂停 set_element
                bool extended = ChainExtend || (SetElementActive && !ChainLock);
                return extended ? ExtendedMaxLength : DefaultMaxLength;
            }
        }

        public float DecayCoeff
        {
            get { return ChainExtend ? ExtendedDecayCoeff : DefaultDecayCoeff; }
        }

        public void SetPairedModifierOwned(string modifierId, bool owned)
        {
            if (string.IsNullOrEmpty(modifierId))
            {
                return;
            }

            if (owned)
            {
                ownedModifierIds.Add(modifierId);
            }
            else
            {
                ownedModifierIds.Remove(modifierId);
            }
        }

        public bool AppendElement(ElementType element)
        {
            if (ChainLock)
            {
                return false;
            }

            if (StackShare)
            {
                for (int i = chain.Count - 1; i >= 0; i--)
                {
                    if (chain[i] == element)
                    {
                        chain.RemoveAt(i);
                    }
                }
            }

            chain.Add(element);
            TrimToMaxLength();
            return true;
        }

        public void ApplyStackShareNow()
        {
            StackShare = true;
            HashSet<ElementType> seen = new HashSet<ElementType>();
            for (int i = chain.Count - 1; i >= 0; i--)
            {
                if (!seen.Add(chain[i]))
                {
                    chain.RemoveAt(i);
                }
            }
        }

        public void TrimToMaxLength()
        {
            int max = MaxLength;
            while (chain.Count > max)
            {
                chain.RemoveAt(0); // FIFO 挤出最早元素
            }
        }

        public bool ContainsElement(ElementType element)
        {
            for (int i = 0; i < chain.Count; i++)
            {
                if (chain[i] == element)
                {
                    return true;
                }
            }

            return false;
        }

        public bool HasDotElement()
        {
            return ContainsElement(ElementType.Fire)
                || ContainsElement(ElementType.Poison)
                || ContainsElement(ElementType.Bleed);
        }

        public ElementType? GetTailElement()
        {
            return chain.Count > 0 ? (ElementType?)chain[chain.Count - 1] : null;
        }

        public HashSet<string> GetChainElementTags()
        {
            HashSet<string> tags = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < chain.Count; i++)
            {
                tags.Add(ElementTypeUtil.ToTag(chain[i]));
            }

            return tags;
        }

        public static float ComputeChainStrength(int chainLength, float decayCoeff)
        {
            if (chainLength <= 2)
            {
                return 1.0f;
            }

            return 1.0f / (1.0f + decayCoeff * (chainLength - 2));
        }

        /// <summary>
        /// 对目标状态池完整结算当前元素链（支持 chain_reverse、顺序终态优先于集合终态、配对修饰器）。
        /// </summary>
        public ElementChainResolveResult ResolveChain(StatusPool targetStatusPool, int sourceActorId, float extraDurationMult = 1.0f)
        {
            ElementChainResolveResult result = new ElementChainResolveResult();
            int n = chain.Count;
            if (n < 2)
            {
                return result;
            }

            List<ElementType> effectiveOrder = new List<ElementType>(n);
            if (ChainReverse)
            {
                for (int i = n - 1; i >= 0; i--)
                {
                    effectiveOrder.Add(chain[i]);
                }
            }
            else
            {
                for (int i = 0; i < n; i++)
                {
                    effectiveOrder.Add(chain[i]);
                }
            }

            float strength = ComputeChainStrength(n, DecayCoeff);

            // 终态判定：顺序终态优先于集合终态
            OrderedTerminalDef orderedTerminal = ElementReactionTable.TryMatchOrderedTerminal(effectiveOrder);
            float setGlobalDamageMult = 1.0f;
            float setGlobalRadiusMult = 1.0f;
            string setTerminalName = null;
            bool elementStorm = false;

            if (orderedTerminal != null)
            {
                result.TerminalStateName = orderedTerminal.Name;
            }
            else
            {
                EvaluateSetTerminal(effectiveOrder, out setTerminalName, out setGlobalDamageMult, out setGlobalRadiusMult, out elementStorm);
                result.TerminalStateName = setTerminalName;
                result.TriggeredElementStorm = elementStorm;
            }

            float finalDurMult = Math.Max(0.1f, DurationMultiplier * extraDurationMult);

            for (int i = 0; i < n - 1; i++)
            {
                ElementType a = effectiveOrder[i];
                ElementType b = effectiveOrder[i + 1];
                ElementReactionDef reaction;
                if (!ElementReactionTable.TryLookupReaction(a, b, out reaction))
                {
                    continue;
                }

                bool utilized = targetStatusPool != null && targetStatusPool.HasStatus(reaction.UtilizedStatus);
                if (!utilized && TagFusion && targetStatusPool != null)
                {
                    // tag_fusion：相邻融合元素共享利用状态（任一基础状态存在即可视为利用）
                    StatusType altA = ElementReactionTable.GetBaseDef(a).AppliedStatus;
                    StatusType altB = ElementReactionTable.GetBaseDef(b).AppliedStatus;
                    utilized = targetStatusPool.HasStatus(altA) || targetStatusPool.HasStatus(altB);
                }

                float bonus = utilized ? reaction.UtilizedBonus : 0f;

                float terminalDmgMult = setGlobalDamageMult;
                float terminalRadMult = setGlobalRadiusMult;
                if (orderedTerminal != null && orderedTerminal.TargetReactionTag == reaction.IntermediateTag)
                {
                    terminalDmgMult = orderedTerminal.DamageMultiplier;
                    terminalRadMult = orderedTerminal.RadiusMultiplier;
                }

                // 配对修饰器加成（§9.5）+ 双生共鸣加成（§8.7）
                float pairedDmgMult = 1.0f;
                float pairedRadMult = 1.0f;
                if (!string.IsNullOrEmpty(reaction.PairedModifierId) && ownedModifierIds.Contains(reaction.PairedModifierId))
                {
                    if (reaction.PairedModifierId == "melt_mod")
                    {
                        pairedDmgMult *= 2.0f;
                    }
                    else if (reaction.PairedModifierId == "explosive_mod" || reaction.PairedModifierId == "conduct_mod")
                    {
                        pairedRadMult *= 1.5f;
                    }
                }

                if (ResMeltActive && reaction.Id == "melt")
                {
                    pairedDmgMult *= 1.30f;
                }
                else if (ResBurnActive && reaction.Id == "explosive")
                {
                    pairedDmgMult *= 1.30f;
                }
                else if (ResShockActive && reaction.Id == "conduct")
                {
                    pairedDmgMult *= 1.40f;
                }

                // 套装范围加成（§11.1：set_poison 毒爆范围 +50%，set_shock 导电范围 +50%）
                if (SetPoisonActive && (reaction.Id == "poison_mark" || reaction.Id == "explosive"))
                {
                    pairedRadMult *= 1.50f;
                }

                if (SetShockActive && reaction.Id == "conduct")
                {
                    pairedRadMult *= 1.50f;
                }

                float mult = reaction.BaseMultiplier * (1.0f + bonus) * strength * terminalDmgMult * pairedDmgMult;
                float aoeRadius = reaction.AoeRadius > 0f ? reaction.AoeRadius * terminalRadMult * pairedRadMult : 0f;

                if (targetStatusPool != null && reaction.AppliedStatus != StatusType.None)
                {
                    targetStatusPool.Apply(reaction.AppliedStatus, reaction.AppliedDuration * finalDurMult, sourceActorId);
                }

                result.Steps.Add(new ElementReactionStepResult
                {
                    Reaction = reaction,
                    FinalMultiplier = mult,
                    AoeRadius = aoeRadius,
                    UtilizedBonusTriggered = utilized
                });
                result.TotalMultiplierSum += mult;
            }

            return result;
        }

        private static void EvaluateSetTerminal(
            List<ElementType> elements,
            out string terminalName,
            out float dmgMult,
            out float radMult,
            out bool elementStorm)
        {
            terminalName = null;
            dmgMult = 1.0f;
            radMult = 1.0f;
            elementStorm = false;

            HashSet<ElementType> unique = new HashSet<ElementType>(elements);
            if (unique.Count < 3)
            {
                return;
            }

            bool hasFire = unique.Contains(ElementType.Fire);
            bool hasIce = unique.Contains(ElementType.Ice);
            bool hasPoison = unique.Contains(ElementType.Poison);
            bool hasShock = unique.Contains(ElementType.Shock);

            if (hasFire && hasIce && hasPoison && hasShock)
            {
                terminalName = "元素风暴";
                dmgMult = 1.2f;
                radMult = 1.3f;
                elementStorm = true;
            }
            else if (hasFire && hasIce && hasPoison)
            {
                terminalName = "三重灾变";
                dmgMult = 1.2f;
                radMult = 1.3f;
            }
            else if (hasFire && hasIce && hasShock)
            {
                terminalName = "雷暴融冰";
                radMult = 1.3f;
            }
            else if (hasFire && hasPoison && hasShock)
            {
                terminalName = "剧毒过载";
                radMult = 1.3f;
            }
            else if (hasIce && hasPoison && hasShock)
            {
                terminalName = "寒霜导电";
            }
            else
            {
                terminalName = "通用终态";
                dmgMult = 1.15f;
            }
        }
    }
}
