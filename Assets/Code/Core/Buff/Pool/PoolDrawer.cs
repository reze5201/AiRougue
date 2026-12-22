using System;
using System.Collections.Generic;
using AiRougue.Core.Buff.Assembly;
using AiRougue.Core.Buff.Element;
using AiRougue.Core.Combat;
using AiRougue.Core.Data;
using AiRougue.Core.Stats;

namespace AiRougue.Core.Buff.Pool
{
    public sealed class PoolDrawResult
    {
        public string SelectedPool;
        public int DrawIndex;
        public readonly List<ItemDef> Choices = new List<ItemDef>(3);
    }

    public sealed class PoolPlayerSnapshot
    {
        public IReadOnlyList<string> CharacterTags;
        public PartAssembly Assembly;
        public ElementChainEngine ElementChain;
        public StatSheet Stats;
        public Dictionary<string, int> DrawnCounts;
        public HashSet<string> ExhaustedItemIds;
        public Dictionary<string, int> TagCounts;
        public bool HasFamiliarSource;
        public int ActiveItemCount;
        public int CostItemCount;
        public string CurrentFormId;
        public bool HasChainLock;
        public bool HasInstantResolve;
    }

    /// <summary>
    /// 9 分池抽取器与前置解锁判定器（严格实现方案.txt §8.4 - §8.6 + 商店高一阶重铸三选一）。
    /// </summary>
    public sealed class PoolDrawer
    {
        public const int FormPoolLimit = 2;
        public const float MinWeightThreshold = 0.05f;

        public static readonly Dictionary<string, float> DefaultPoolWeights = new Dictionary<string, float>(StringComparer.Ordinal)
        {
            { "part", 0.30f },
            { "modifier", 0.09f },
            { "element", 0.13f },
            { "stat", 0.10f },
            { "familiar", 0.10f },
            { "form", 0.10f },
            { "active", 0.06f },
            { "meta", 0.07f },
            { "set", 0.05f }
        };

        private static readonly HashSet<string> ChainChaseEffects = new HashSet<string>(StringComparer.Ordinal)
        {
            "E_explode",
            "E_bounce",
            "E_split"
        };

        private readonly GameConfigDatabase configDb;
        private readonly Random rng;
        private readonly Dictionary<string, List<ItemDef>> poolMembership = new Dictionary<string, List<ItemDef>>(StringComparer.Ordinal);

        public int DrawIndex { get; private set; }
        public int FormPoolDrawsUsed { get; private set; }

        public PoolDrawer(GameConfigDatabase configDb, int seed = 12345)
        {
            if (configDb == null)
            {
                throw new ArgumentNullException("configDb");
            }

            this.configDb = configDb;
            this.rng = new Random(seed);
            BuildPoolMembership();
        }

        public PoolDrawResult DrawThree(PoolPlayerSnapshot snapshot, string forcedPool = null)
        {
            DrawIndex++;
            PoolDrawResult result = new PoolDrawResult
            {
                DrawIndex = DrawIndex
            };

            string chosenPool = forcedPool;
            if (string.IsNullOrEmpty(chosenPool))
            {
                if (DrawIndex == 1)
                {
                    chosenPool = "part";
                }
                else if ((DrawIndex == 10 || DrawIndex == 20) && HasEligibleItems("meta", snapshot, DrawIndex))
                {
                    chosenPool = "meta";
                }
                else
                {
                    chosenPool = SelectPoolWeighted(snapshot, DrawIndex);
                }
            }

            if (string.IsNullOrEmpty(chosenPool))
            {
                // 全部池均为空时的保底：全库扫描可抽条目
                chosenPool = "fallback";
                FillChoicesFromList(configDb.ItemList, snapshot, DrawIndex, result.Choices, false);
            }
            else
            {
                if (chosenPool == "form")
                {
                    FormPoolDrawsUsed++;
                }

                List<ItemDef> poolItems;
                if (poolMembership.TryGetValue(chosenPool, out poolItems))
                {
                    bool guaranteeEffect = DrawIndex == 1 && chosenPool == "part";
                    FillChoicesFromList(poolItems, snapshot, DrawIndex, result.Choices, guaranteeEffect);
                }
            }

            result.SelectedPool = chosenPool;
            return result;
        }

        /// <summary>
        /// 商店高一阶重铸：按目标稀有度抽取 3 张不同的已解锁条目（不消耗常规抽次）。
        /// </summary>
        public List<ItemDef> DrawThreeByRarity(Rarity targetRarity, PoolPlayerSnapshot snapshot)
        {
            List<ItemDef> choices = new List<ItemDef>(3);
            int evalDrawIdx = Math.Max(1, DrawIndex);

            IReadOnlyList<ItemDef> exactPool = configDb.GetItemsByRarity(targetRarity);
            FillChoicesFromList(exactPool, snapshot, evalDrawIdx, choices, false);

            // 若目标稀有度不足 3 张，按相近稀有度补足（高优先，再向下）
            if (choices.Count < 3)
            {
                Rarity[] fallbackOrder = BuildRarityFallbackOrder(targetRarity);
                for (int i = 0; i < fallbackOrder.Length && choices.Count < 3; i++)
                {
                    IReadOnlyList<ItemDef> extra = configDb.GetItemsByRarity(fallbackOrder[i]);
                    FillAdditionalUniqueChoices(extra, snapshot, evalDrawIdx, choices);
                }
            }

            return choices;
        }

        public bool IsItemUnlocked(ItemDef item, PoolPlayerSnapshot snapshot)
        {
            if (item == null || snapshot == null)
            {
                return false;
            }

            if (snapshot.ExhaustedItemIds != null && snapshot.ExhaustedItemIds.Contains(item.Id))
            {
                return false;
            }

            // §13 元效果互斥
            if (snapshot.HasChainLock && (item.Id == "chain_extend" || item.Id == "chain_reverse"))
            {
                return false;
            }

            if (snapshot.HasInstantResolve && item.Id == "tick_rate_up")
            {
                return false;
            }

            // v2.9 连锁效果上限 2 份
            if (ChainChaseEffects.Contains(item.Id) && GetDrawnCount(snapshot, item.Id) >= 2)
            {
                return false;
            }

            // 部件前置：效果可绑定、修饰器可挂
            if (item.Subkind == "effect")
            {
                if (item.Id == "E_trigger" && (snapshot.Assembly == null || snapshot.Assembly.Combos.Count < 1))
                {
                    return false;
                }

                return snapshot.Assembly != null && snapshot.Assembly.CanBindEffectDef(item);
            }

            if (item.Subkind == "modifier")
            {
                return snapshot.Assembly != null && snapshot.Assembly.CanMountModifierDef(item);
            }

            int chainLen = snapshot.ElementChain != null ? snapshot.ElementChain.Chain.Count : 0;

            switch (item.Id)
            {
                case "T_summon":
                case "T_familiar_death":
                    return snapshot.HasFamiliarSource;

                case "T_active_use":
                case "active_slot_up":
                    return snapshot.ActiveItemCount >= 1;

                case "T_element_combo":
                case "chain_reverse":
                case "chain_lock":
                case "stack_share":
                    return chainLen >= 2;

                case "chain_extend":
                    return chainLen >= 3;

                case "familiar_element_copy":
                case "reverse_inherit":
                    return snapshot.HasFamiliarSource && chainLen >= 1;

                case "familiar_element_echo":
                    return snapshot.HasFamiliarSource && chainLen >= 2;

                case "familiar_trigger_copy":
                    return snapshot.HasFamiliarSource
                        && snapshot.Assembly != null
                        && snapshot.Assembly.HasComboListeningEvent(GameEventKind.OnHit);

                case "element_damage_up":
                case "time_dilation":
                    return chainLen >= 1 || GetTagCount(snapshot, "element") >= 1;

                case "dot_damage_up":
                case "tick_rate_up":
                case "instant_resolve":
                    return snapshot.ElementChain != null && snapshot.ElementChain.HasDotElement();

                case "cost_exempt":
                case "active_cost_remove":
                    return snapshot.CostItemCount >= 1;

                case "thorns_damage_up":
                    return snapshot.Assembly != null && snapshot.Assembly.HasTriggerDef("T_hurt");

                case "stat_convert":
                    return snapshot.Stats != null && snapshot.Stats.GetMultiplicativeBonusSum(StatType.MoveSpeed) > 0f;

                case "rule_reverse":
                    return snapshot.Assembly != null && snapshot.Assembly.HasComboListeningEvent(GameEventKind.OnHit);

                case "element_overload":
                    return chainLen >= 2 || GetTagCount(snapshot, "element") >= 2;
            }

            if (item.Id.StartsWith("familiar_", StringComparison.Ordinal) && item.Id != "familiar_count_up")
            {
                return snapshot.HasFamiliarSource;
            }

            if (item.Id.StartsWith("set_", StringComparison.Ordinal))
            {
                return IsSetUnlocked(item.Id, snapshot);
            }

            return true;
        }

        public float ComputeItemWeight(ItemDef item, PoolPlayerSnapshot snapshot, int drawIndex)
        {
            if (!IsItemUnlocked(item, snapshot) || item.Weight <= 0f)
            {
                return 0f;
            }

            int drawnCount = GetDrawnCount(snapshot, item.Id);
            float w = item.Weight;
            if (item.Decay < 1f && drawnCount > 0)
            {
                w *= (float)Math.Pow(item.Decay, drawnCount);
            }

            // v2.9 追投：连锁效果已持有 1 份时第二份权重 ×1.8（先于阈值判定）
            if (ChainChaseEffects.Contains(item.Id) && drawnCount == 1)
            {
                w *= 1.8f;
            }

            // 主跟班为 0 时 familiar_count_up 权重 ×0.5（§9.2）
            if (item.Id == "familiar_count_up" && !snapshot.HasFamiliarSource)
            {
                w *= 0.5f;
            }

            if (w < MinWeightThreshold)
            {
                return 0f;
            }

            if (TagMatcher.Intersects(item.Tags, snapshot.CharacterTags))
            {
                w *= 1.5f;
            }

            if (snapshot.ElementChain != null)
            {
                HashSet<string> chainTags = snapshot.ElementChain.GetChainElementTags();
                if (TagMatcher.Intersects(item.Tags, chainTags))
                {
                    w *= 1.2f;
                }
            }

            if (item.Kind == "part")
            {
                // 解锁后的部件均视为可拼（trigger 恒可拼，effect/modifier 已通过解锁校验）
                w *= (drawIndex <= 10 ? 2.0f : 1.5f);
            }

            if (item.Weight <= 0.5f && snapshot.Stats != null)
            {
                float luck = snapshot.Stats.GetFinal(StatType.Luck);
                w *= (1.0f + 0.1f * luck);
            }

            return w;
        }

        private string SelectPoolWeighted(PoolPlayerSnapshot snapshot, int drawIndex)
        {
            List<string> candidates = new List<string>(DefaultPoolWeights.Count);
            List<float> weights = new List<float>(DefaultPoolWeights.Count);
            float totalWeight = 0f;

            foreach (KeyValuePair<string, float> kv in DefaultPoolWeights)
            {
                string poolKey = kv.Key;
                if (poolKey == "form" && FormPoolDrawsUsed >= FormPoolLimit)
                {
                    continue;
                }

                if (!HasEligibleItems(poolKey, snapshot, drawIndex))
                {
                    continue;
                }

                candidates.Add(poolKey);
                weights.Add(kv.Value);
                totalWeight += kv.Value;
            }

            if (candidates.Count == 0 || totalWeight <= 0f)
            {
                return null;
            }

            double roll = rng.NextDouble() * totalWeight;
            float acc = 0f;
            for (int i = 0; i < candidates.Count; i++)
            {
                acc += weights[i];
                if (roll <= acc)
                {
                    return candidates[i];
                }
            }

            return candidates[candidates.Count - 1];
        }

        private bool HasEligibleItems(string poolKey, PoolPlayerSnapshot snapshot, int drawIndex)
        {
            List<ItemDef> items;
            if (!poolMembership.TryGetValue(poolKey, out items) || items.Count == 0)
            {
                return false;
            }

            for (int i = 0; i < items.Count; i++)
            {
                if (ComputeItemWeight(items[i], snapshot, drawIndex) > 0f)
                {
                    return true;
                }
            }

            return false;
        }

        private void FillChoicesFromList(
            IReadOnlyList<ItemDef> source,
            PoolPlayerSnapshot snapshot,
            int drawIndex,
            List<ItemDef> output,
            bool guaranteeOneEffect)
        {
            List<ItemDef> eligible = new List<ItemDef>();
            List<float> weights = new List<float>();

            for (int i = 0; i < source.Count; i++)
            {
                ItemDef item = source[i];
                float w = ComputeItemWeight(item, snapshot, drawIndex);
                if (w > 0f)
                {
                    eligible.Add(item);
                    weights.Add(w);
                }
            }

            if (guaranteeOneEffect)
            {
                ItemDef guaranteed = PickWeightedFiltered(eligible, weights, "effect");
                if (guaranteed != null)
                {
                    output.Add(guaranteed);
                    int idx = eligible.IndexOf(guaranteed);
                    if (idx >= 0)
                    {
                        eligible.RemoveAt(idx);
                        weights.RemoveAt(idx);
                    }
                }
            }

            while (output.Count < 3 && eligible.Count > 0)
            {
                int pickedIdx = PickWeightedIndex(weights);
                output.Add(eligible[pickedIdx]);
                eligible.RemoveAt(pickedIdx);
                weights.RemoveAt(pickedIdx);
            }
        }

        private void FillAdditionalUniqueChoices(
            IReadOnlyList<ItemDef> source,
            PoolPlayerSnapshot snapshot,
            int drawIndex,
            List<ItemDef> output)
        {
            List<ItemDef> eligible = new List<ItemDef>();
            List<float> weights = new List<float>();

            for (int i = 0; i < source.Count; i++)
            {
                ItemDef item = source[i];
                if (ContainsItemId(output, item.Id))
                {
                    continue;
                }

                float w = ComputeItemWeight(item, snapshot, drawIndex);
                if (w > 0f)
                {
                    eligible.Add(item);
                    weights.Add(w);
                }
            }

            while (output.Count < 3 && eligible.Count > 0)
            {
                int pickedIdx = PickWeightedIndex(weights);
                output.Add(eligible[pickedIdx]);
                eligible.RemoveAt(pickedIdx);
                weights.RemoveAt(pickedIdx);
            }
        }

        private ItemDef PickWeightedFiltered(List<ItemDef> items, List<float> weights, string subkind)
        {
            float sum = 0f;
            for (int i = 0; i < items.Count; i++)
            {
                if (items[i].Subkind == subkind)
                {
                    sum += weights[i];
                }
            }

            if (sum <= 0f)
            {
                return null;
            }

            double roll = rng.NextDouble() * sum;
            float acc = 0f;
            ItemDef last = null;
            for (int i = 0; i < items.Count; i++)
            {
                if (items[i].Subkind != subkind)
                {
                    continue;
                }

                last = items[i];
                acc += weights[i];
                if (roll <= acc)
                {
                    return items[i];
                }
            }

            return last;
        }

        private int PickWeightedIndex(List<float> weights)
        {
            float sum = 0f;
            for (int i = 0; i < weights.Count; i++)
            {
                sum += weights[i];
            }

            double roll = rng.NextDouble() * sum;
            float acc = 0f;
            for (int i = 0; i < weights.Count; i++)
            {
                acc += weights[i];
                if (roll <= acc)
                {
                    return i;
                }
            }

            return weights.Count - 1;
        }

        private void BuildPoolMembership()
        {
            foreach (string key in DefaultPoolWeights.Keys)
            {
                poolMembership[key] = new List<ItemDef>();
            }

            for (int i = 0; i < configDb.ItemList.Count; i++)
            {
                ItemDef item = configDb.ItemList[i];
                AddToPool(item.Pool, item);

                // §8.6 池子重叠规则（形态件和套装件不重叠）
                if (item.Id == "E_spawn" || item.Id == "T_summon" || item.Id == "T_familiar_death")
                {
                    AddToPool("familiar", item);
                }
                else if (item.Id == "E_apply_state")
                {
                    AddToPool("element", item);
                }
                else if (item.Id == "active_summon_swarm")
                {
                    AddToPool("familiar", item);
                }
                else if (item.Id == "explosive_mod" || item.Id == "chain_mod"
                    || item.Id == "melt_mod" || item.Id == "conduct_mod"
                    || item.Id == "element_overload" || item.Id == "tag_fusion")
                {
                    AddToPool("element", item);
                    AddToPool("meta", item);
                }
            }
        }

        private void AddToPool(string poolKey, ItemDef item)
        {
            if (string.IsNullOrEmpty(poolKey) || item == null)
            {
                return;
            }

            List<ItemDef> list;
            if (!poolMembership.TryGetValue(poolKey, out list))
            {
                list = new List<ItemDef>();
                poolMembership[poolKey] = list;
            }

            if (!list.Contains(item))
            {
                list.Add(item);
            }
        }

        private static bool IsSetUnlocked(string setId, PoolPlayerSnapshot s)
        {
            // 对照方案.txt §11.1 完整门槛（v2.5）
            switch (setId)
            {
                case "set_fire": return GetTagCount(s, "fire") >= 2;
                case "set_ice": return GetTagCount(s, "ice") >= 2;
                case "set_poison": return GetTagCount(s, "poison") >= 2;
                case "set_shock": return GetTagCount(s, "shock") >= 2;
                case "set_projectile": return GetTagCount(s, "projectile") >= 3;
                case "set_familiar": return GetTagCount(s, "familiar") >= 5;
                case "set_familiar_swarm": return GetTagCount(s, "familiar") >= 4 && GetTagCount(s, "spawn") >= 4;
                case "set_trigger": return GetTagCount(s, "onHit") >= 3;
                case "set_element": return GetTagCount(s, "element") >= 3;
                case "set_defense": return GetTagCount(s, "defense") >= 2;
                case "set_active": return s.ActiveItemCount >= 1 && GetTagCount(s, "active") >= 3;
                default: return false;
            }
        }

        private static int GetDrawnCount(PoolPlayerSnapshot s, string itemId)
        {
            int count;
            return s.DrawnCounts != null && s.DrawnCounts.TryGetValue(itemId, out count) ? count : 0;
        }

        private static int GetTagCount(PoolPlayerSnapshot s, string tag)
        {
            int count;
            return s.TagCounts != null && s.TagCounts.TryGetValue(tag, out count) ? count : 0;
        }

        private static bool ContainsItemId(List<ItemDef> list, string id)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i].Id == id)
                {
                    return true;
                }
            }

            return false;
        }

        private static Rarity[] BuildRarityFallbackOrder(Rarity target)
        {
            switch (target)
            {
                case Rarity.Common:
                    return new[] { Rarity.Uncommon, Rarity.Rare, Rarity.Epic };
                case Rarity.Uncommon:
                    return new[] { Rarity.Rare, Rarity.Common, Rarity.Epic };
                case Rarity.Rare:
                    return new[] { Rarity.Epic, Rarity.Uncommon, Rarity.Common };
                default:
                    return new[] { Rarity.Rare, Rarity.Uncommon, Rarity.Common };
            }
        }
    }
}
