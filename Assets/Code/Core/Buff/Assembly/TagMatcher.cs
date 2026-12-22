using System;
using System.Collections.Generic;
using AiRougue.Core.Combat;
using AiRougue.Core.Data;

namespace AiRougue.Core.Buff.Assembly
{
    /// <summary>
    /// 方案.txt §2.5 标签通配匹配器。
    /// </summary>
    public static class TagMatcher
    {
        public static HashSet<string> GetEffectiveTriggerTags(TriggerInstance trigger, IReadOnlyList<string> currentAttackTags)
        {
            HashSet<string> result = new HashSet<string>(StringComparer.Ordinal);
            if (trigger == null)
            {
                return result;
            }

            if (trigger.IsImplicit)
            {
                result.Add("onHit");
                AddAll(result, currentAttackTags);
                return result;
            }

            if (trigger.Def != null && trigger.Def.Tags != null)
            {
                AddAll(result, trigger.Def.Tags);
            }

            if (!trigger.ListensAllEvents && SelectorRules.IsHitCategoryEvent(trigger.EventKind))
            {
                AddAll(result, currentAttackTags);
            }

            return result;
        }

        public static bool MatchEffect(ItemDef effectDef, TriggerInstance trigger, IReadOnlyList<string> currentAttackTags)
        {
            if (effectDef == null || trigger == null)
            {
                return false;
            }

            if (effectDef.AppTags == null || effectDef.AppTags.Count == 0)
            {
                return true;
            }

            HashSet<string> effectiveTags = GetEffectiveTriggerTags(trigger, currentAttackTags);
            if (effectiveTags.Count == 0)
            {
                return true;
            }

            return Intersects(effectDef.AppTags, effectiveTags);
        }

        public static bool IsSelectorLegalForTrigger(string selectorId, TriggerInstance trigger)
        {
            if (trigger == null)
            {
                return false;
            }

            if (trigger.ListensAllEvents)
            {
                // T_low_hp 监听全部事件，只要不是恒空选择器（S_wall）即允许绑定，运行时再按实际事件校验
                return selectorId != "S_wall";
            }

            return SelectorRules.IsLegalForEvent(selectorId, trigger.EventKind);
        }

        public static bool MatchModifier(ItemDef modifierDef, ComboInstance combo, IReadOnlyList<string> currentAttackTags)
        {
            if (modifierDef == null || combo == null || combo.Trigger == null || combo.Effect == null)
            {
                return false;
            }

            if (modifierDef.AppTags == null || modifierDef.AppTags.Count == 0)
            {
                return true;
            }

            HashSet<string> targetTags = GetEffectiveTriggerTags(combo.Trigger, currentAttackTags);
            AddAll(targetTags, combo.Effect.RuntimeTags);
            if (combo.Effect.Def != null)
            {
                AddAll(targetTags, SelectorRules.GetSelectorTags(combo.Effect.Def.Selector));
            }

            return Intersects(modifierDef.AppTags, targetTags);
        }

        public static bool Intersects(IReadOnlyList<string> a, HashSet<string> b)
        {
            if (a == null || b == null || a.Count == 0 || b.Count == 0)
            {
                return false;
            }

            for (int i = 0; i < a.Count; i++)
            {
                if (b.Contains(a[i]))
                {
                    return true;
                }
            }

            return false;
        }

        public static bool Intersects(IReadOnlyList<string> a, IReadOnlyList<string> b)
        {
            if (a == null || b == null || a.Count == 0 || b.Count == 0)
            {
                return false;
            }

            for (int i = 0; i < a.Count; i++)
            {
                for (int j = 0; j < b.Count; j++)
                {
                    if (string.Equals(a[i], b[j], StringComparison.Ordinal))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private static void AddAll(HashSet<string> dest, IReadOnlyList<string> source)
        {
            if (source == null)
            {
                return;
            }

            for (int i = 0; i < source.Count; i++)
            {
                if (!string.IsNullOrEmpty(source[i]))
                {
                    dest.Add(source[i]);
                }
            }
        }
    }
}
