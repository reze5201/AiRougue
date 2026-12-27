using System;
using System.Collections.Generic;
using AiRougue.Core.V4.Data;

namespace AiRougue.Core.V4.Engine
{
    public sealed class V4EquippedAffix
    {
        public string RuntimeId;
        public V4AffixDef Def;
        public string BoundGroupId;      // 非空表示属于未解绑的强绑定词组
        public string SourcePhraseId;    // 若来自绑定词组，记录原始词组 ID
        public string OriginTrace;       // 全链路溯源字符串
    }

    public sealed class V4EquippedLaw
    {
        public string RuntimeId;
        public V4LawDef Def;
        public string OriginTrace;
    }

    public sealed class V4PatchTrace
    {
        public string LawId;
        public string LawName;
        public int Priority;
        public string PatchTarget;
        public string BeforeValue;
        public string AfterValue;
        public bool WasOverwritten;
        public string OverwrittenByLawId;
    }

    public sealed class V4DamageBreakdown
    {
        public float BaseEffectValue;
        public float LocalAdditiveSum;
        public float GrowthMultiplier;
        public float ElementalMultiplier;
        public float ResonanceMultiplier;
        public float LawScaleFactor;
        public float FinalOutput;
    }

    /// <summary>
    /// 编译后的不可变载体执行计划（由 V4CarrierCompiler 生成）。
    /// </summary>
    public sealed class V4CompiledCarrierPlan
    {
        public string CarrierInstanceId;
        public V4CarrierDef CarrierDef;
        public bool IsOverloaded;
        public int TotalComplexity;
        public int AvailableCapacity;
        public int MissingCostBudget;
        public string ValidationError;

        // 经法则改写后的有效字段
        public V4ExecMode EffectiveExecMode;
        public int EffectiveEchoMaxTargets = 1;
        public V4HpLossSource EffectiveHpLossSource = V4HpLossSource.EnemyDamageOnly;
        public float LawEffectScaleFactor = 1.0f;
        public float TriggerEffectScaleFactor = 1.0f;
        public bool SlotAChainEligible;
        public bool ForceCostsPostPay;
        public bool ProjHoming;
        public bool ProjRing8;
        public bool RotatingElement;
        public bool OverclockCrit;
        public float VampLeechRatio;
        public bool HasIntactBoundPhrase;
        public string LinkedCarrierInstanceId;

        // 扳机编译快照
        public readonly List<CompiledTrigger> Triggers = new List<CompiledTrigger>(2);
        // 效果编译快照（最多 2 槽）
        public readonly List<CompiledEffect> Effects = new List<CompiledEffect>(2);
        // 乘区编译快照（严格局部绑定在本载体）
        public readonly List<V4AffixDef> Multipliers = new List<V4AffixDef>(2);
        // 代价编译快照
        public readonly List<V4AffixDef> Costs = new List<V4AffixDef>(2);
        // 法则补丁溯源表
        public readonly List<V4PatchTrace> PatchTraces = new List<V4PatchTrace>(4);

        public float TotalExtraIcdCostSeconds;
        public bool HasMinionDecayCost;
        public float MinionDecayDurationSeconds = 10f;
        public V4Element OverrideElement = V4Element.None;

        public sealed class CompiledTrigger
        {
            public V4AffixDef SourceDef;
            public V4TriggerEventKind EventKind;
            public V4TargetFilter EffectiveTargetFilter;
            public float EffectiveBaseIcd;
            public float EffectiveThreshold;
            public float EffectiveRangeMeters;
        }

        public sealed class CompiledEffect
        {
            public int SlotIndex;
            public V4AffixDef SourceDef;
            public float DuplicateScale; // 相同效果第 2 槽衰减至 0.70
            public V4Element EffectiveElement;
        }

        /// <summary>
        /// 按 V4 §2.2 显式公式计算单载体输出：
        /// E_carrier = (B_effect * (1 + sum(A_carrier))) * prod(M_i_carrier) * C_law
        /// </summary>
        public float EvaluateEffectOutput(
            int effectSlotIndex,
            float localAdditiveSum,
            int playerLevel,
            V4Element targetBiomeElement,
            V4Element targetPreStatusElement,
            int activeSummonsCount,
            out V4DamageBreakdown breakdown,
            int playerGold = 0,
            int comboCount = 0,
            bool castFlowActive = false,
            bool hasOathSealRelic = false)
        {
            breakdown = new V4DamageBreakdown
            {
                LocalAdditiveSum = localAdditiveSum,
                GrowthMultiplier = 1f,
                ElementalMultiplier = 1f,
                ResonanceMultiplier = 1f,
                LawScaleFactor = LawEffectScaleFactor * TriggerEffectScaleFactor
            };

            if (effectSlotIndex < 0 || effectSlotIndex >= Effects.Count)
            {
                return 0f;
            }

            CompiledEffect eff = Effects[effectSlotIndex];
            float baseVal = eff.SourceDef.BaseValue * eff.DuplicateScale;
            breakdown.BaseEffectValue = baseVal;

            float growthMult = 1f;
            float elemMult = 1f;
            float resonanceMult = 1f;
            V4Element atkElem = OverrideElement != V4Element.None ? OverrideElement : eff.EffectiveElement;

            for (int i = 0; i < Multipliers.Count; i++)
            {
                V4AffixDef m = Multipliers[i];
                switch (m.MultType)
                {
                    case V4MultiplierType.Growth:
                    {
                        int lvOffset = Math.Max(0, playerLevel - 1);
                        float raw = 1f + m.CurveAlpha * (float)Math.Pow(lvOffset, m.CurveBeta);
                        float cap = m.CapValue > 0f ? Math.Min(3.0f, m.CapValue) : 3.0f;
                        growthMult *= Math.Min(cap, raw);
                        break;
                    }
                    case V4MultiplierType.Elemental:
                    {
                        V4Element useElem = m.ElementTag != V4Element.None ? m.ElementTag : atkElem;
                        elemMult *= V4ElementUtil.ComputeElementMultiplier(useElem, targetBiomeElement, targetPreStatusElement);
                        break;
                    }
                    case V4MultiplierType.Resonance:
                    {
                        float raw = 1f + m.CurveAlpha * Math.Max(0, activeSummonsCount);
                        float cap = m.CapValue > 0f ? Math.Min(3.0f, m.CapValue) : 3.0f;
                        resonanceMult *= Math.Min(cap, raw);
                        break;
                    }
                    case V4MultiplierType.GoldGreed:
                    {
                        float raw = 1f + Math.Max(0, playerGold) * (m.CurveAlpha > 0f ? m.CurveAlpha : 0.0042f);
                        float cap = m.CapValue > 0f ? m.CapValue : 2.7f;
                        resonanceMult *= Math.Min(cap, raw);
                        break;
                    }
                    case V4MultiplierType.StatusHunter:
                    {
                        if (targetPreStatusElement != V4Element.None)
                        {
                            float step = 1f + (m.CurveAlpha > 0f ? m.CurveAlpha : 0.42f);
                            resonanceMult *= Math.Min(m.CapValue > 0f ? m.CapValue : 2.85f, step);
                        }
                        break;
                    }
                    case V4MultiplierType.CastFlow:
                    {
                        if (castFlowActive)
                        {
                            resonanceMult *= (m.CurveAlpha > 0f ? m.CurveAlpha : 1.65f);
                        }
                        break;
                    }
                    case V4MultiplierType.ComboRhythm:
                    {
                        float raw = 1f + Math.Max(0, comboCount) * (m.CurveAlpha > 0f ? m.CurveAlpha : 0.022f);
                        float cap = m.CapValue > 0f ? m.CapValue : 2.5f;
                        resonanceMult *= Math.Min(cap, raw);
                        break;
                    }
                }
            }

            if (hasOathSealRelic && HasIntactBoundPhrase)
            {
                resonanceMult *= 1.45f;
            }

            breakdown.GrowthMultiplier = growthMult;
            breakdown.ElementalMultiplier = elemMult;
            breakdown.ResonanceMultiplier = resonanceMult;

            float result = (baseVal * (1f + localAdditiveSum)) * (growthMult * elemMult * resonanceMult) * LawEffectScaleFactor * TriggerEffectScaleFactor;
            if (float.IsNaN(result) || float.IsInfinity(result) || result < 0f)
            {
                result = 0f;
            }

            breakdown.FinalOutput = result;
            return result;
        }
    }

    /// <summary>
    /// 单个已装备的载体实例（1 把武器或 1 个核心技能/被动），保存五类栏位的词条并负责合法性校验。
    /// </summary>
    public sealed class V4CarrierInstance
    {
        public string InstanceId;
        public V4CarrierDef Def;
        public string LinkedCarrierInstanceId;

        public readonly List<V4EquippedAffix> Triggers = new List<V4EquippedAffix>(2);
        public readonly List<V4EquippedAffix> Effects = new List<V4EquippedAffix>(2);
        public readonly List<V4EquippedAffix> Multipliers = new List<V4EquippedAffix>(2);
        public readonly List<V4EquippedAffix> Costs = new List<V4EquippedAffix>(2);
        public readonly List<V4EquippedLaw> Laws = new List<V4EquippedLaw>(2);

        // 运行时每个扳机独立的 ICD 就绪时间
        public readonly Dictionary<string, float> TriggerReadyAt = new Dictionary<string, float>(4, StringComparer.Ordinal);
        public float MoveDistanceAccumulator;

        public V4CompiledCarrierPlan CompiledPlan { get; internal set; }

        public V4CarrierInstance(string instanceId, V4CarrierDef def)
        {
            InstanceId = instanceId;
            Def = def;
        }

        public bool CanEquipSingleAffix(V4AffixDef affix, out string reason)
        {
            reason = null;
            if (affix == null || Def == null)
            {
                reason = "词条或载体无效";
                return false;
            }

            switch (affix.Category)
            {
                case V4SlotCategory.Trigger:
                    if (Triggers.Count >= Def.TriggerSlots)
                    {
                        reason = "触发扳机槽位已满";
                        return false;
                    }

                    for (int i = 0; i < Triggers.Count; i++)
                    {
                        if (Triggers[i].Def.EventKind == affix.EventKind)
                        {
                            reason = "同载体禁止装入两个相同事件类型的扳机: " + affix.EventKind;
                            return false;
                        }
                    }

                    return true;

                case V4SlotCategory.Effect:
                    if (Effects.Count >= Def.EffectSlots)
                    {
                        reason = "触发效果槽位已满";
                        return false;
                    }

                    // Simultaneous 模式下两个位移类效果互斥
                    if (Def.ExecMode == V4ExecMode.Simultaneous && affix.HasTag("displacement"))
                    {
                        for (int i = 0; i < Effects.Count; i++)
                        {
                            if (Effects[i].Def.HasTag("displacement"))
                            {
                                reason = "Simultaneous 模式下禁止装入两个位移类效果";
                                return false;
                            }
                        }
                    }

                    return true;

                case V4SlotCategory.Multiplier:
                    if (Multipliers.Count >= Def.MultiplierSlots)
                    {
                        reason = "独立乘区槽位已满";
                        return false;
                    }

                    // 同源同类乘区禁止重复装入同一载体
                    for (int i = 0; i < Multipliers.Count; i++)
                    {
                        V4AffixDef existing = Multipliers[i].Def;
                        if (existing.Id == affix.Id)
                        {
                            reason = "禁止重复装入同一乘区词条: " + affix.Name;
                            return false;
                        }

                        if (existing.MultType == affix.MultType && existing.ElementTag == affix.ElementTag
                            && existing.MultType != V4MultiplierType.ThresholdReduction)
                        {
                            reason = "禁止同载体装入同类型同元素乘区";
                            return false;
                        }
                    }

                    return true;

                case V4SlotCategory.Cost:
                    if (Costs.Count >= Def.CostSlots)
                    {
                        reason = "限制与代价槽位已满";
                        return false;
                    }

                    return true;

                default:
                    reason = "法则需通过专用法则槽位装入";
                    return false;
            }
        }

        public bool CanEquipLaw(V4LawDef law, out string reason)
        {
            reason = null;
            if (law == null || Def == null)
            {
                reason = "法则或载体无效";
                return false;
            }

            if (Laws.Count >= Def.LawSlots)
            {
                reason = "该载体没有可用自定义法则槽位";
                return false;
            }

            for (int i = 0; i < Laws.Count; i++)
            {
                if (Laws[i].Def.Id == law.Id)
                {
                    reason = "不能在同载体重复装入同一法则";
                    return false;
                }
            }

            return true;
        }

        public bool TryEquipSingleAffix(V4EquippedAffix affix, out string reason)
        {
            if (!CanEquipSingleAffix(affix != null ? affix.Def : null, out reason))
            {
                return false;
            }

            AddToCategoryList(affix);
            return true;
        }

        public bool TryEquipBoundPhrase(List<V4EquippedAffix> phraseAffixes, out string reason)
        {
            reason = null;
            if (phraseAffixes == null || phraseAffixes.Count < 2)
            {
                reason = "绑定词组数据无效";
                return false;
            }

            // 预校验：统计各类槽位增量与冲突，确保原子性（要么全装，要么全不装）
            int addT = 0, addE = 0, addM = 0, addC = 0;
            int dispCount = 0;
            for (int i = 0; i < Effects.Count; i++)
            {
                if (Effects[i].Def.HasTag("displacement")) dispCount++;
            }

            HashSet<V4TriggerEventKind> triggerKinds = new HashSet<V4TriggerEventKind>();
            for (int i = 0; i < Triggers.Count; i++) triggerKinds.Add(Triggers[i].Def.EventKind);

            List<V4AffixDef> combinedMultipliers = new List<V4AffixDef>(Multipliers.Count + phraseAffixes.Count);
            for (int i = 0; i < Multipliers.Count; i++) combinedMultipliers.Add(Multipliers[i].Def);

            for (int i = 0; i < phraseAffixes.Count; i++)
            {
                V4AffixDef d = phraseAffixes[i].Def;
                switch (d.Category)
                {
                    case V4SlotCategory.Trigger:
                        addT++;
                        if (!triggerKinds.Add(d.EventKind))
                        {
                            reason = "绑定词组包含与当前载体冲突的扳机类型";
                            return false;
                        }
                        break;
                    case V4SlotCategory.Effect:
                        addE++;
                        if (d.HasTag("displacement")) dispCount++;
                        break;
                    case V4SlotCategory.Multiplier:
                        for (int mi = 0; mi < combinedMultipliers.Count; mi++)
                        {
                            V4AffixDef ex = combinedMultipliers[mi];
                            if (ex.Id == d.Id)
                            {
                                reason = "绑定词组包含重复的乘区词条: " + d.Name;
                                return false;
                            }
                            if (ex.MultType == d.MultType && ex.ElementTag == d.ElementTag
                                && ex.MultType != V4MultiplierType.ThresholdReduction)
                            {
                                reason = "绑定词组包含同类型同元素乘区冲突";
                                return false;
                            }
                        }
                        combinedMultipliers.Add(d);
                        addM++;
                        break;
                    case V4SlotCategory.Cost:
                        addC++;
                        break;
                }
            }

            if (Triggers.Count + addT > Def.TriggerSlots
                || Effects.Count + addE > Def.EffectSlots
                || Multipliers.Count + addM > Def.MultiplierSlots
                || Costs.Count + addC > Def.CostSlots)
            {
                reason = "载体缺少绑定词组所需的对应栏位";
                return false;
            }

            if (Def.ExecMode == V4ExecMode.Simultaneous && dispCount > 1)
            {
                reason = "Simultaneous 模式载体无法容纳多个位移效果";
                return false;
            }

            for (int i = 0; i < phraseAffixes.Count; i++)
            {
                AddToCategoryList(phraseAffixes[i]);
            }

            return true;
        }

        public bool TryEquipLaw(V4EquippedLaw law, out string reason)
        {
            if (!CanEquipLaw(law != null ? law.Def : null, out reason))
            {
                return false;
            }

            Laws.Add(law);
            return true;
        }

        public List<V4EquippedAffix> RemoveBoundGroup(string boundGroupId)
        {
            List<V4EquippedAffix> removed = new List<V4EquippedAffix>(3);
            if (string.IsNullOrEmpty(boundGroupId))
            {
                return removed;
            }

            RemoveGroupFromList(Triggers, boundGroupId, removed);
            RemoveGroupFromList(Effects, boundGroupId, removed);
            RemoveGroupFromList(Multipliers, boundGroupId, removed);
            RemoveGroupFromList(Costs, boundGroupId, removed);
            return removed;
        }

        private void AddToCategoryList(V4EquippedAffix item)
        {
            switch (item.Def.Category)
            {
                case V4SlotCategory.Trigger: Triggers.Add(item); break;
                case V4SlotCategory.Effect: Effects.Add(item); break;
                case V4SlotCategory.Multiplier: Multipliers.Add(item); break;
                case V4SlotCategory.Cost: Costs.Add(item); break;
            }
        }

        private static void RemoveGroupFromList(List<V4EquippedAffix> list, string groupId, List<V4EquippedAffix> outRemoved)
        {
            for (int i = list.Count - 1; i >= 0; i--)
            {
                if (string.Equals(list[i].BoundGroupId, groupId, StringComparison.Ordinal))
                {
                    outRemoved.Add(list[i]);
                    list.RemoveAt(i);
                }
            }
        }
    }

    /// <summary>
    /// V4 造句编译器：把载体的 5 类栏位编译为带 RulePatch 溯源、负载校验与局部乘区的执行计划。
    /// </summary>
    public static class V4CarrierCompiler
    {
        public static V4CompiledCarrierPlan Compile(V4CarrierInstance carrier, bool hasOathSealRelic = false)
        {
            V4CompiledCarrierPlan plan = new V4CompiledCarrierPlan();
            plan.CarrierInstanceId = carrier.InstanceId;
            plan.CarrierDef = carrier.Def;
            plan.EffectiveExecMode = carrier.Def.ExecMode;
            plan.LinkedCarrierInstanceId = carrier.LinkedCarrierInstanceId;
            plan.HasIntactBoundPhrase = DetectIntactBoundPhrase(carrier);

            int complexity = 0;
            int costBudget = 0;

            // 1. 统计代价与额外 ICD / 随从衰减
            for (int i = 0; i < carrier.Costs.Count; i++)
            {
                V4AffixDef c = carrier.Costs[i].Def;
                plan.Costs.Add(c);
                costBudget += Math.Max(0, c.BudgetWeight);
                if (c.CostType == V4CostType.ExtraIcd)
                {
                    plan.TotalExtraIcdCostSeconds += Math.Max(0f, c.CostValue);
                }
                else if (c.CostType == V4CostType.MinionDecay)
                {
                    plan.HasMinionDecayCost = true;
                    plan.MinionDecayDurationSeconds = c.CostDuration > 0f ? c.CostDuration : 3.0f;
                }
            }

            // 2. 收集乘区（并计算阈值/ICD 缩减乘积）
            float thresholdFactor = 1.0f;
            float icdFactor = 1.0f;
            for (int i = 0; i < carrier.Multipliers.Count; i++)
            {
                V4AffixDef m = carrier.Multipliers[i].Def;
                plan.Multipliers.Add(m);
                complexity += m.ComplexityCost;

                if (m.MultType == V4MultiplierType.Elemental && m.ElementTag != V4Element.None)
                {
                    plan.OverrideElement = m.ElementTag;
                }
                else if (m.MultType == V4MultiplierType.ThresholdReduction)
                {
                    float r = Math.Max(0.35f, Math.Min(0.95f, m.CurveAlpha));
                    if (string.Equals(m.AppliesTo, "Threshold", StringComparison.OrdinalIgnoreCase))
                    {
                        thresholdFactor *= r;
                    }
                    else if (string.Equals(m.AppliesTo, "CooldownAndThreshold", StringComparison.OrdinalIgnoreCase))
                    {
                        thresholdFactor *= r;
                        icdFactor *= r;
                    }
                    else if (string.Equals(m.AppliesTo, "Cooldown", StringComparison.OrdinalIgnoreCase))
                    {
                        icdFactor *= r;
                    }
                }
            }

            thresholdFactor = Math.Max(0.35f, thresholdFactor);
            icdFactor = Math.Max(0.35f, icdFactor);

            // 3. 编译基础扳机
            for (int i = 0; i < carrier.Triggers.Count; i++)
            {
                V4AffixDef t = carrier.Triggers[i].Def;
                complexity += t.ComplexityCost;
                if (t.TriggerEffectScale > 0f && Math.Abs(t.TriggerEffectScale - 1.0f) > 0.001f)
                {
                    plan.TriggerEffectScaleFactor *= t.TriggerEffectScale;
                }

                float effectiveThreshold = t.Threshold;
                if (t.EventKind == V4TriggerEventKind.OnMoveDistance)
                {
                    effectiveThreshold = Math.Max(V4SafetyGuard.MinMoveTriggerDistanceMeters, t.Threshold * thresholdFactor);
                }
                else if (t.EventKind == V4TriggerEventKind.OnStandStill)
                {
                    effectiveThreshold = Math.Max(0.45f, t.Threshold * thresholdFactor);
                }
                else if (t.Threshold > 1f)
                {
                    effectiveThreshold = Math.Max(1f, t.Threshold * thresholdFactor);
                }

                float effectiveIcd = Math.Max(V4SafetyGuard.GlobalIcdFloorSeconds, (t.BaseIcd + plan.TotalExtraIcdCostSeconds) * icdFactor);

                plan.Triggers.Add(new V4CompiledCarrierPlan.CompiledTrigger
                {
                    SourceDef = t,
                    EventKind = t.EventKind,
                    EffectiveTargetFilter = t.TargetFilter,
                    EffectiveBaseIcd = effectiveIcd,
                    EffectiveThreshold = effectiveThreshold,
                    EffectiveRangeMeters = t.RangeMeters
                });
            }

            // 4. 编译基础效果（相同效果第二槽衰减至 70%）
            for (int i = 0; i < carrier.Effects.Count; i++)
            {
                V4AffixDef e = carrier.Effects[i].Def;
                complexity += e.ComplexityCost;
                float dupScale = 1.0f;
                if (i == 1 && carrier.Effects.Count >= 2 && carrier.Effects[0].Def.EffectId == e.EffectId)
                {
                    dupScale = 0.70f;
                }

                if (i == 0 && e.ChainEligible)
                {
                    plan.SlotAChainEligible = true;
                }

                plan.Effects.Add(new V4CompiledCarrierPlan.CompiledEffect
                {
                    SlotIndex = i,
                    SourceDef = e,
                    DuplicateScale = dupScale,
                    EffectiveElement = plan.OverrideElement != V4Element.None ? plan.OverrideElement : e.ElementTag
                });
            }

            // 5. 按 priority 升序应用自定义法则补丁（高优先级覆盖低优先级并记录溯源）
            List<V4EquippedLaw> sortedLaws = new List<V4EquippedLaw>(carrier.Laws);
            sortedLaws.Sort((a, b) => a.Def.Priority.CompareTo(b.Def.Priority));

            Dictionary<string, V4PatchTrace> lastPatchByTarget = new Dictionary<string, V4PatchTrace>(StringComparer.Ordinal);
            for (int i = 0; i < sortedLaws.Count; i++)
            {
                V4LawDef law = sortedLaws[i].Def;
                complexity += law.ComplexityCost;
                plan.LawEffectScaleFactor *= (law.EffectScaleFactor > 0f ? law.EffectScaleFactor : 1.0f);

                V4PatchTrace trace = ApplyRulePatch(plan, law);
                if (trace != null)
                {
                    V4PatchTrace prev;
                    if (lastPatchByTarget.TryGetValue(law.PatchTarget, out prev))
                    {
                        prev.WasOverwritten = true;
                        prev.OverwrittenByLawId = law.Id;
                    }

                    lastPatchByTarget[law.PatchTarget] = trace;
                    plan.PatchTraces.Add(trace);
                }
            }

            // 6. 负载与代价校验（超过基础容量必须用代价词条补足；持有太古封蜡且保留原装缚句时额外 -1 负载）
            if (hasOathSealRelic && plan.HasIntactBoundPhrase && complexity > 0)
            {
                complexity = Math.Max(0, complexity - 1);
            }
            plan.TotalComplexity = complexity;
            plan.AvailableCapacity = carrier.Def.BaseCapacity + costBudget;
            if (plan.TotalComplexity > plan.AvailableCapacity)
            {
                plan.IsOverloaded = true;
                plan.MissingCostBudget = plan.TotalComplexity - plan.AvailableCapacity;
                plan.ValidationError = "载体过载：需要额外 " + plan.MissingCostBudget + " 点代价负载容量才能激活";
            }

            carrier.CompiledPlan = plan;
            return plan;
        }

        private static bool DetectIntactBoundPhrase(V4CarrierInstance carrier)
        {
            if (carrier == null) return false;
            Dictionary<string, int> groupCounts = null;
            CountBoundGroups(carrier.Triggers, ref groupCounts);
            CountBoundGroups(carrier.Effects, ref groupCounts);
            CountBoundGroups(carrier.Multipliers, ref groupCounts);
            CountBoundGroups(carrier.Costs, ref groupCounts);
            if (groupCounts == null) return false;
            foreach (KeyValuePair<string, int> kv in groupCounts)
            {
                if (kv.Value >= 2) return true;
            }
            return false;
        }

        private static void CountBoundGroups(List<V4EquippedAffix> list, ref Dictionary<string, int> counts)
        {
            for (int i = 0; i < list.Count; i++)
            {
                string grp = list[i].BoundGroupId;
                if (string.IsNullOrEmpty(grp)) continue;
                if (counts == null) counts = new Dictionary<string, int>(2, StringComparer.Ordinal);
                int cur;
                counts.TryGetValue(grp, out cur);
                counts[grp] = cur + 1;
            }
        }

        private static V4PatchTrace ApplyRulePatch(V4CompiledCarrierPlan plan, V4LawDef law)
        {
            string target = law.PatchTarget ?? string.Empty;
            string before = "(未匹配)";
            string after = law.ToValue;

            if (string.Equals(target, "Trigger.target_filter", StringComparison.OrdinalIgnoreCase))
            {
                V4TargetFilter toFilter;
                if (!Enum.TryParse<V4TargetFilter>(law.ToValue, true, out toFilter))
                {
                    return null;
                }

                for (int i = 0; i < plan.Triggers.Count; i++)
                {
                    V4CompiledCarrierPlan.CompiledTrigger tr = plan.Triggers[i];
                    if (string.Equals(law.FromPattern, "Any", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(tr.EffectiveTargetFilter.ToString(), law.FromPattern, StringComparison.OrdinalIgnoreCase))
                    {
                        before = tr.EffectiveTargetFilter.ToString();
                        tr.EffectiveTargetFilter = toFilter;
                        after = toFilter.ToString();
                    }
                }
            }
            else if (string.Equals(target, "Trigger.base_icd", StringComparison.OrdinalIgnoreCase))
            {
                float parsedIcd = 0f;
                float.TryParse(law.ToValue, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out parsedIcd);
                float clampedIcd = Math.Max(V4SafetyGuard.GlobalIcdFloorSeconds, parsedIcd);
                for (int i = 0; i < plan.Triggers.Count; i++)
                {
                    V4CompiledCarrierPlan.CompiledTrigger tr = plan.Triggers[i];
                    before = tr.EffectiveBaseIcd.ToString("F2") + "s";
                    tr.EffectiveBaseIcd = clampedIcd;
                    after = parsedIcd <= 0.001f
                        ? "0.00s (受 0.05s 全局下限约束)"
                        : clampedIcd.ToString("F2") + "s";
                }
            }
            else if (string.Equals(target, "Trigger.range_m", StringComparison.OrdinalIgnoreCase))
            {
                float parsedRange = 16f;
                float.TryParse(law.ToValue, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out parsedRange);
                float clampedRange = Math.Max(0f, Math.Min(16.0f, parsedRange));
                for (int i = 0; i < plan.Triggers.Count; i++)
                {
                    V4CompiledCarrierPlan.CompiledTrigger tr = plan.Triggers[i];
                    before = tr.EffectiveRangeMeters.ToString("F1") + "m";
                    tr.EffectiveRangeMeters = clampedRange;
                    after = clampedRange.ToString("F1") + "m";
                }
            }
            else if (string.Equals(target, "Trigger.threshold", StringComparison.OrdinalIgnoreCase))
            {
                float parsedThresh = 2.0f;
                float.TryParse(law.ToValue, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out parsedThresh);
                for (int i = 0; i < plan.Triggers.Count; i++)
                {
                    V4CompiledCarrierPlan.CompiledTrigger tr = plan.Triggers[i];
                    before = tr.EffectiveThreshold.ToString("F2");
                    float minFloor = tr.EventKind == V4TriggerEventKind.OnMoveDistance
                        ? V4SafetyGuard.MinMoveTriggerDistanceMeters
                        : 1.0f;
                    tr.EffectiveThreshold = Math.Max(minFloor, parsedThresh);
                    after = tr.EffectiveThreshold.ToString("F2");
                }
            }
            else if (string.Equals(target, "Effect[1].duplicate_scale", StringComparison.OrdinalIgnoreCase))
            {
                float parsedScale = 1.0f;
                float.TryParse(law.ToValue, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out parsedScale);
                if (plan.Effects.Count >= 2)
                {
                    before = plan.Effects[1].DuplicateScale.ToString("F2");
                    plan.Effects[1].DuplicateScale = Math.Max(0.5f, Math.Min(1.0f, parsedScale));
                    after = plan.Effects[1].DuplicateScale.ToString("F2");
                }
            }
            else if (string.Equals(target, "Cost.enforcement", StringComparison.OrdinalIgnoreCase))
            {
                before = "PreCheck";
                if (string.Equals(law.ToValue, "PostPay", StringComparison.OrdinalIgnoreCase))
                {
                    plan.ForceCostsPostPay = true;
                    after = "PostPay";
                }
            }
            else if (string.Equals(target, "Effect.element_tag", StringComparison.OrdinalIgnoreCase))
            {
                V4Element newElem = V4ElementUtil.Parse(law.ToValue);
                if (newElem != V4Element.None)
                {
                    before = plan.OverrideElement.ToString();
                    plan.OverrideElement = newElem;
                    for (int i = 0; i < plan.Effects.Count; i++)
                    {
                        plan.Effects[i].EffectiveElement = newElem;
                    }
                    after = newElem.ToString();
                }
            }
            else if (string.Equals(target, "Effect[0].chain_eligible", StringComparison.OrdinalIgnoreCase))
            {
                before = plan.SlotAChainEligible ? "true" : "false";
                plan.SlotAChainEligible = string.Equals(law.ToValue, "true", StringComparison.OrdinalIgnoreCase);
                after = plan.SlotAChainEligible ? "true" : "false";
            }
            else if (string.Equals(target, "Restriction.hp_loss_source", StringComparison.OrdinalIgnoreCase))
            {
                V4HpLossSource newSource;
                if (Enum.TryParse<V4HpLossSource>(law.ToValue, true, out newSource))
                {
                    before = plan.EffectiveHpLossSource.ToString();
                    plan.EffectiveHpLossSource = newSource;
                    after = newSource.ToString();
                }
            }
            else if (string.Equals(target, "Effect.exec_mode", StringComparison.OrdinalIgnoreCase))
            {
                before = plan.EffectiveExecMode.ToString();
                plan.EffectiveExecMode = V4ExecMode.Sequential;
                if (string.Equals(law.ToValue, "SequentialEcho5", StringComparison.OrdinalIgnoreCase))
                {
                    plan.EffectiveEchoMaxTargets = V4SafetyGuard.MaxEchoTargets;
                }

                after = "Sequential (Echo≤" + plan.EffectiveEchoMaxTargets + ")";
            }
            else if (string.Equals(target, "Effect.proj_guidance", StringComparison.OrdinalIgnoreCase))
            {
                before = "Linear";
                plan.ProjHoming = true;
                after = "Homing";
            }
            else if (string.Equals(target, "Effect.proj_pattern", StringComparison.OrdinalIgnoreCase))
            {
                before = "Aimed";
                plan.ProjRing8 = true;
                after = "Ring8";
            }
            else if (string.Equals(target, "Effect.leech_mode", StringComparison.OrdinalIgnoreCase))
            {
                before = "None";
                plan.VampLeechRatio = 0.14f;
                after = "Leech 14%";
            }
            else if (string.Equals(target, "Effect.element_cycle", StringComparison.OrdinalIgnoreCase))
            {
                before = "Fixed";
                plan.RotatingElement = true;
                after = "Rotating6";
            }
            else if (string.Equals(target, "Effect.crit_overflow", StringComparison.OrdinalIgnoreCase))
            {
                before = "Cap100%";
                plan.OverclockCrit = true;
                after = "SuperCrit 2.4x";
            }

            return new V4PatchTrace
            {
                LawId = law.Id,
                LawName = law.Name,
                Priority = law.Priority,
                PatchTarget = target,
                BeforeValue = before,
                AfterValue = after
            };
        }
    }
}
