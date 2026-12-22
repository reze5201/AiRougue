using System;
using System.Collections.Generic;
using AiRougue.Core.Buff.Element;
using AiRougue.Core.Combat;
using AiRougue.Core.Data;

namespace AiRougue.Core.Buff.Assembly
{
    /// <summary>
    /// 部件拼装管理器（对照方案.txt §8.1 - §8.3）：
    /// 隐式 T_hit_0、效果单绑定、v2.8 自动迁移、v2.9 连锁分绑、修饰器挂载（每组合≤3且不同型）、拖拽改绑与卸载。
    /// </summary>
    public sealed class PartAssembly
    {
        private static readonly HashSet<string> SparseNoAutoMigrateTriggers = new HashSet<string>(StringComparer.Ordinal)
        {
            "T_low_hp",
            "T_dodge",
            "T_familiar_death",
            "T_hurt"
        };

        private static readonly HashSet<string> ChainSpreadEffects = new HashSet<string>(StringComparer.Ordinal)
        {
            "E_explode",
            "E_bounce",
            "E_split"
        };

        private readonly TriggerInstance implicitHitTrigger;
        private readonly List<TriggerInstance> ownedTriggers = new List<TriggerInstance>();
        private readonly List<ComboInstance> combos = new List<ComboInstance>();
        private readonly List<EffectInstance> pendingEffects = new List<EffectInstance>();
        private readonly List<ModifierInstance> pendingModifiers = new List<ModifierInstance>();

        private int nextInstanceSeq = 1;
        private int nextOrder = 1;
        private List<string> currentAttackTags = new List<string>();

        public PartAssembly(IReadOnlyList<string> baseAttackTags)
        {
            if (baseAttackTags != null)
            {
                currentAttackTags.AddRange(baseAttackTags);
            }

            implicitHitTrigger = new TriggerInstance
            {
                InstanceId = "T_hit_0",
                Def = null,
                EventKind = GameEventKind.OnHit,
                ListensAllEvents = false,
                IsImplicit = true,
                AcquireOrder = 0,
                BaseIcd = 0.30f
            };
        }

        public TriggerInstance ImplicitHitTrigger { get { return implicitHitTrigger; } }
        public IReadOnlyList<TriggerInstance> OwnedTriggers { get { return ownedTriggers; } }
        public IReadOnlyList<ComboInstance> Combos { get { return combos; } }
        public IReadOnlyList<EffectInstance> PendingEffects { get { return pendingEffects; } }
        public IReadOnlyList<ModifierInstance> PendingModifiers { get { return pendingModifiers; } }
        public IReadOnlyList<string> CurrentAttackTags { get { return currentAttackTags; } }

        public void SetCurrentAttackTags(IReadOnlyList<string> attackTags)
        {
            currentAttackTags.Clear();
            if (attackTags != null)
            {
                currentAttackTags.AddRange(attackTags);
            }

            TryBindPendingEffects();
            TryMountPendingModifiers();
        }

        public TriggerInstance AddTrigger(ItemDef triggerDef, float currentTime)
        {
            if (triggerDef == null)
            {
                throw new ArgumentNullException("triggerDef");
            }

            GameEventKind eventKind = GameEventKind.OnHit;
            bool listensAll = triggerDef.Id == "T_low_hp";
            if (!listensAll && triggerDef.Params != null)
            {
                string eventName = JsonReader.GetString(triggerDef.Params, "event", false, "on_hit");
                SelectorRules.TryParseEventKind(eventName, out eventKind);
            }

            TriggerInstance instance = new TriggerInstance
            {
                InstanceId = triggerDef.Id + "#" + (nextInstanceSeq++),
                Def = triggerDef,
                EventKind = eventKind,
                ListensAllEvents = listensAll,
                IsImplicit = false,
                AcquireOrder = nextOrder++,
                BaseIcd = triggerDef.BaseIcd.HasValue ? triggerDef.BaseIcd.Value : 0.30f
            };

            ownedTriggers.Add(instance);

            // 先尝试绑定待绑定效果
            TryBindPendingEffects();

            // v2.8 自动迁移：非稀疏触发器从隐式 T_hit_0 迁走最早的一个可迁移组合
            if (!SparseNoAutoMigrateTriggers.Contains(triggerDef.Id))
            {
                TryAutoMigrateOneFromImplicit(instance, currentTime);
            }

            TryMountPendingModifiers();
            return instance;
        }

        public EffectInstance AddEffect(
            ItemDef effectDef,
            ElementType chosenElement = ElementType.Fire,
            bool spawnMicro = false,
            string targetComboId = null)
        {
            if (effectDef == null)
            {
                throw new ArgumentNullException("effectDef");
            }

            EffectInstance effect = new EffectInstance
            {
                InstanceId = effectDef.Id + "#" + (nextInstanceSeq++),
                Def = effectDef,
                AcquireOrder = nextOrder++,
                ChosenElement = chosenElement,
                SpawnMicro = spawnMicro,
                TargetComboId = targetComboId
            };

            if (effectDef.Tags != null)
            {
                effect.RuntimeTags.AddRange(effectDef.Tags);
            }

            if (effectDef.Id == "E_apply_state")
            {
                string elTag = ElementTypeUtil.ToTag(chosenElement);
                if (!effect.RuntimeTags.Contains(elTag))
                {
                    effect.RuntimeTags.Add(elTag);
                }
            }

            // E_trigger 若未显式指定目标，默认指向最早的已有组合
            if (effectDef.Id == "E_trigger" && string.IsNullOrEmpty(effect.TargetComboId) && combos.Count > 0)
            {
                effect.TargetComboId = combos[0].ComboId;
            }

            TriggerInstance targetTrigger = FindBestTriggerForEffect(effectDef);
            if (targetTrigger != null)
            {
                CreateCombo(targetTrigger, effect);
                TryMountPendingModifiers();
            }
            else
            {
                pendingEffects.Add(effect);
            }

            return effect;
        }

        public ModifierInstance AddModifier(ItemDef modifierDef)
        {
            if (modifierDef == null)
            {
                throw new ArgumentNullException("modifierDef");
            }

            ModifierInstance mod = new ModifierInstance
            {
                InstanceId = modifierDef.Id + "#" + (nextInstanceSeq++),
                Def = modifierDef,
                AcquireOrder = nextOrder++
            };

            ComboInstance targetCombo = FindBestComboForModifier(modifierDef);
            if (targetCombo != null)
            {
                targetCombo.Modifiers.Add(mod);
            }
            else
            {
                pendingModifiers.Add(mod);
            }

            return mod;
        }

        public bool CanBindEffectDef(ItemDef effectDef)
        {
            return FindBestTriggerForEffect(effectDef) != null;
        }

        public bool CanMountModifierDef(ItemDef modifierDef)
        {
            return FindBestComboForModifier(modifierDef) != null;
        }

        public bool HasTriggerDef(string triggerDefId)
        {
            for (int i = 0; i < ownedTriggers.Count; i++)
            {
                if (ownedTriggers[i].DefId == triggerDefId)
                {
                    return true;
                }
            }

            return false;
        }

        public bool HasEffectDef(string effectDefId)
        {
            for (int i = 0; i < combos.Count; i++)
            {
                if (combos[i].Effect != null && combos[i].Effect.Def != null && combos[i].Effect.Def.Id == effectDefId)
                {
                    return true;
                }
            }

            for (int i = 0; i < pendingEffects.Count; i++)
            {
                if (pendingEffects[i].Def != null && pendingEffects[i].Def.Id == effectDefId)
                {
                    return true;
                }
            }

            return false;
        }

        public bool HasComboListeningEvent(GameEventKind eventKind)
        {
            for (int i = 0; i < combos.Count; i++)
            {
                ComboInstance c = combos[i];
                if (c.Enabled && c.Trigger != null && (c.Trigger.ListensAllEvents || c.Trigger.EventKind == eventKind))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// 玩家手动拖拽改绑：将组合迁移到另一个兼容且选择器合法的触发器实例。
        /// </summary>
        public bool TryRebindCombo(string comboId, string newTriggerInstanceId, float currentTime)
        {
            ComboInstance combo = FindCombo(comboId);
            TriggerInstance newTrigger = FindTrigger(newTriggerInstanceId);
            if (combo == null || newTrigger == null || combo.Effect == null)
            {
                return false;
            }

            if (!TagMatcher.MatchEffect(combo.Effect.Def, newTrigger, currentAttackTags)
                || !TagMatcher.IsSelectorLegalForTrigger(combo.Effect.Def.Selector, newTrigger))
            {
                return false;
            }

            combo.Trigger = newTrigger;
            combo.NextReadyAt = currentTime;
            return true;
        }

        /// <summary>
        /// 玩家手动拖拽修饰器：将修饰器从源组合（或背包）移到目标组合。
        /// </summary>
        public bool TryMoveModifier(string modifierInstanceId, string targetComboId)
        {
            ComboInstance target = FindCombo(targetComboId);
            if (target == null || target.Modifiers.Count >= ComboInstance.MaxModifiersPerCombo)
            {
                return false;
            }

            ModifierInstance foundMod = null;
            ComboInstance sourceCombo = null;
            int pendingIdx = -1;

            for (int i = 0; i < combos.Count; i++)
            {
                List<ModifierInstance> mods = combos[i].Modifiers;
                for (int j = 0; j < mods.Count; j++)
                {
                    if (mods[j].InstanceId == modifierInstanceId)
                    {
                        foundMod = mods[j];
                        sourceCombo = combos[i];
                        break;
                    }
                }

                if (foundMod != null)
                {
                    break;
                }
            }

            if (foundMod == null)
            {
                for (int i = 0; i < pendingModifiers.Count; i++)
                {
                    if (pendingModifiers[i].InstanceId == modifierInstanceId)
                    {
                        foundMod = pendingModifiers[i];
                        pendingIdx = i;
                        break;
                    }
                }
            }

            if (foundMod == null || sourceCombo == target)
            {
                return false;
            }

            if (target.HasModifierDef(foundMod.Def.Id)
                || !TagMatcher.MatchModifier(foundMod.Def, target, currentAttackTags))
            {
                return false;
            }

            if (sourceCombo != null)
            {
                sourceCombo.Modifiers.Remove(foundMod);
            }
            else if (pendingIdx >= 0)
            {
                pendingModifiers.RemoveAt(pendingIdx);
            }

            target.Modifiers.Add(foundMod);
            return true;
        }

        /// <summary>
        /// 卸载指定部件实例（供 P3 商店重铸消耗不需要的部件使用）。
        /// </summary>
        public bool RemovePartInstance(string instanceId)
        {
            // 1. 尝试移除修饰器
            for (int i = 0; i < pendingModifiers.Count; i++)
            {
                if (pendingModifiers[i].InstanceId == instanceId)
                {
                    pendingModifiers.RemoveAt(i);
                    return true;
                }
            }

            for (int i = 0; i < combos.Count; i++)
            {
                List<ModifierInstance> mods = combos[i].Modifiers;
                for (int j = 0; j < mods.Count; j++)
                {
                    if (mods[j].InstanceId == instanceId)
                    {
                        mods.RemoveAt(j);
                        TryMountPendingModifiers();
                        return true;
                    }
                }
            }

            // 2. 尝试移除效果（连带把其上修饰器退回 pending 并重挂）
            for (int i = 0; i < pendingEffects.Count; i++)
            {
                if (pendingEffects[i].InstanceId == instanceId)
                {
                    pendingEffects.RemoveAt(i);
                    return true;
                }
            }

            for (int i = 0; i < combos.Count; i++)
            {
                if (combos[i].Effect != null && combos[i].Effect.InstanceId == instanceId)
                {
                    ComboInstance removed = combos[i];
                    combos.RemoveAt(i);
                    RepairDanglingTriggerTargets(removed.ComboId);
                    pendingModifiers.AddRange(removed.Modifiers);
                    TryMountPendingModifiers();
                    return true;
                }
            }

            // 3. 尝试移除触发器（将其上组合的效果重绑或退回 pending）
            for (int i = 0; i < ownedTriggers.Count; i++)
            {
                if (ownedTriggers[i].InstanceId == instanceId)
                {
                    TriggerInstance removedTrigger = ownedTriggers[i];
                    ownedTriggers.RemoveAt(i);

                    for (int c = combos.Count - 1; c >= 0; c--)
                    {
                        if (combos[c].Trigger == removedTrigger)
                        {
                            ComboInstance orphaned = combos[c];
                            TriggerInstance replacement = FindBestTriggerForEffect(orphaned.Effect.Def);
                            if (replacement != null)
                            {
                                orphaned.Trigger = replacement;
                            }
                            else
                            {
                                combos.RemoveAt(c);
                                pendingEffects.Add(orphaned.Effect);
                                pendingModifiers.AddRange(orphaned.Modifiers);
                            }
                        }
                    }

                    TryMountPendingModifiers();
                    return true;
                }
            }

            return false;
        }

        public ComboInstance FindCombo(string comboId)
        {
            for (int i = 0; i < combos.Count; i++)
            {
                if (combos[i].ComboId == comboId)
                {
                    return combos[i];
                }
            }

            return null;
        }

        public TriggerInstance FindTrigger(string instanceId)
        {
            if (instanceId == implicitHitTrigger.InstanceId)
            {
                return implicitHitTrigger;
            }

            for (int i = 0; i < ownedTriggers.Count; i++)
            {
                if (ownedTriggers[i].InstanceId == instanceId)
                {
                    return ownedTriggers[i];
                }
            }

            return null;
        }

        private TriggerInstance FindBestTriggerForEffect(ItemDef effectDef)
        {
            bool preferDistinctTrigger = ChainSpreadEffects.Contains(effectDef.Id);
            TriggerInstance best = null;
            int bestBoundCount = int.MaxValue;
            int bestOrder = int.MaxValue;
            bool bestAlreadyHasSameEffect = true;

            for (int i = 0; i < ownedTriggers.Count; i++)
            {
                TriggerInstance t = ownedTriggers[i];
                if (!TagMatcher.MatchEffect(effectDef, t, currentAttackTags)
                    || !TagMatcher.IsSelectorLegalForTrigger(effectDef.Selector, t))
                {
                    continue;
                }

                int boundCount = CountBoundCombos(t);
                bool hasSame = TriggerHasEffectDef(t, effectDef.Id);

                bool better = false;
                if (best == null)
                {
                    better = true;
                }
                else if (preferDistinctTrigger && hasSame != bestAlreadyHasSameEffect)
                {
                    better = !hasSame;
                }
                else if (boundCount < bestBoundCount)
                {
                    better = true;
                }
                else if (boundCount == bestBoundCount && t.AcquireOrder < bestOrder)
                {
                    better = true;
                }

                if (better)
                {
                    best = t;
                    bestBoundCount = boundCount;
                    bestOrder = t.AcquireOrder;
                    bestAlreadyHasSameEffect = hasSame;
                }
            }

            if (best != null)
            {
                return best;
            }

            if (TagMatcher.MatchEffect(effectDef, implicitHitTrigger, currentAttackTags)
                && TagMatcher.IsSelectorLegalForTrigger(effectDef.Selector, implicitHitTrigger))
            {
                return implicitHitTrigger;
            }

            return null;
        }

        private ComboInstance FindBestComboForModifier(ItemDef modifierDef)
        {
            ComboInstance best = null;
            int bestModCount = int.MaxValue;
            int bestOrder = int.MaxValue;

            for (int i = 0; i < combos.Count; i++)
            {
                ComboInstance c = combos[i];
                if (c.Modifiers.Count >= ComboInstance.MaxModifiersPerCombo
                    || c.HasModifierDef(modifierDef.Id)
                    || !TagMatcher.MatchModifier(modifierDef, c, currentAttackTags))
                {
                    continue;
                }

                if (best == null
                    || c.Modifiers.Count < bestModCount
                    || (c.Modifiers.Count == bestModCount && c.AcquireOrder < bestOrder))
                {
                    best = c;
                    bestModCount = c.Modifiers.Count;
                    bestOrder = c.AcquireOrder;
                }
            }

            return best;
        }

        private void CreateCombo(TriggerInstance trigger, EffectInstance effect)
        {
            combos.Add(new ComboInstance
            {
                ComboId = "combo#" + (nextInstanceSeq++),
                Trigger = trigger,
                Effect = effect,
                Enabled = true,
                NextReadyAt = 0f,
                AcquireOrder = nextOrder++
            });
        }

        private void TryBindPendingEffects()
        {
            for (int i = 0; i < pendingEffects.Count; )
            {
                EffectInstance eff = pendingEffects[i];
                TriggerInstance target = FindBestTriggerForEffect(eff.Def);
                if (target != null)
                {
                    pendingEffects.RemoveAt(i);
                    CreateCombo(target, eff);
                }
                else
                {
                    i++;
                }
            }
        }

        private void TryMountPendingModifiers()
        {
            for (int i = 0; i < pendingModifiers.Count; )
            {
                ModifierInstance mod = pendingModifiers[i];
                ComboInstance target = FindBestComboForModifier(mod.Def);
                if (target != null)
                {
                    pendingModifiers.RemoveAt(i);
                    target.Modifiers.Add(mod);
                }
                else
                {
                    i++;
                }
            }
        }

        private void TryAutoMigrateOneFromImplicit(TriggerInstance newTrigger, float currentTime)
        {
            ComboInstance earliest = null;
            for (int i = 0; i < combos.Count; i++)
            {
                ComboInstance c = combos[i];
                if (c.Trigger != implicitHitTrigger || c.Effect == null)
                {
                    continue;
                }

                if (!TagMatcher.MatchEffect(c.Effect.Def, newTrigger, currentAttackTags)
                    || !TagMatcher.IsSelectorLegalForTrigger(c.Effect.Def.Selector, newTrigger))
                {
                    continue;
                }

                if (earliest == null || c.AcquireOrder < earliest.AcquireOrder)
                {
                    earliest = c;
                }
            }

            if (earliest != null)
            {
                earliest.Trigger = newTrigger;
                earliest.NextReadyAt = currentTime;
            }
        }

        private int CountBoundCombos(TriggerInstance trigger)
        {
            int count = 0;
            for (int i = 0; i < combos.Count; i++)
            {
                if (combos[i].Trigger == trigger)
                {
                    count++;
                }
            }

            return count;
        }

        private bool TriggerHasEffectDef(TriggerInstance trigger, string effectDefId)
        {
            for (int i = 0; i < combos.Count; i++)
            {
                if (combos[i].Trigger == trigger && combos[i].Effect != null
                    && combos[i].Effect.Def != null && combos[i].Effect.Def.Id == effectDefId)
                {
                    return true;
                }
            }

            return false;
        }

        private void RepairDanglingTriggerTargets(string removedComboId)
        {
            for (int i = 0; i < combos.Count; i++)
            {
                ComboInstance c = combos[i];
                if (c.Effect == null || c.Effect.Def == null || c.Effect.Def.Id != "E_trigger")
                {
                    continue;
                }

                if (c.Effect.TargetComboId != removedComboId)
                {
                    continue;
                }

                string replacement = null;
                for (int j = 0; j < combos.Count; j++)
                {
                    if (combos[j].ComboId != c.ComboId)
                    {
                        replacement = combos[j].ComboId;
                        break;
                    }
                }

                c.Effect.TargetComboId = replacement;
            }
        }
    }
}
