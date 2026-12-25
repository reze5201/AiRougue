using System;
using System.Collections.Generic;
using AiRougue.Core.V4.Data;

namespace AiRougue.Core.V4.Engine
{
    public enum V4BagEntryKind
    {
        SingleAffix = 0,
        BoundPhrase = 1,
        Law = 2,
        Cleanser = 3,
        PureCleanser = 4
    }

    public sealed class V4BagEntry
    {
        public string EntryId;
        public V4BagEntryKind Kind;
        public int SlotSize;
        public V4Rarity Rarity;
        public string DisplayName;
        public string OriginTrace;

        public V4AffixDef SingleAffix;
        public V4BoundPhraseDef BoundPhraseDef;
        public List<V4AffixDef> BoundAffixes;
        public V4LawDef Law;
    }

    /// <summary>
    /// V4 12 格背包、强绑定词组、清洗液定向解绑与场上拆解回收金币系统。
    /// </summary>
    public sealed class V4Inventory
    {
        public const int DefaultMaxSlots = 12;

        private readonly List<V4BagEntry> entries = new List<V4BagEntry>(DefaultMaxSlots);
        private int maxSlots;
        private int nextEntrySeq = 1;

        public int MaxSlots { get { return maxSlots; } }
        public IReadOnlyList<V4BagEntry> Entries { get { return entries; } }

        public int UsedSlots
        {
            get
            {
                int sum = 0;
                for (int i = 0; i < entries.Count; i++)
                {
                    sum += Math.Max(1, entries[i].SlotSize);
                }
                return sum;
            }
        }

        public int FreeSlots { get { return Math.Max(0, maxSlots - UsedSlots); } }

        public V4Inventory(int capacity = DefaultMaxSlots)
        {
            maxSlots = Math.Max(4, capacity);
        }

        public bool TryAddSingleAffix(V4AffixDef affix, string originTrace, out V4BagEntry added)
        {
            added = null;
            if (affix == null || FreeSlots < 1)
            {
                return false;
            }

            added = new V4BagEntry
            {
                EntryId = AllocateId("affix"),
                Kind = V4BagEntryKind.SingleAffix,
                SlotSize = 1,
                Rarity = affix.Rarity,
                DisplayName = affix.Name,
                OriginTrace = originTrace ?? "掉落",
                SingleAffix = affix
            };
            entries.Add(added);
            return true;
        }

        public bool TryAddBoundPhrase(V4BoundPhraseDef phrase, V4ConfigDatabase db, string originTrace, out V4BagEntry added)
        {
            added = null;
            if (phrase == null || db == null || FreeSlots < phrase.BagSlots)
            {
                return false;
            }

            List<V4AffixDef> resolved = new List<V4AffixDef>(phrase.AffixIds.Count);
            for (int i = 0; i < phrase.AffixIds.Count; i++)
            {
                V4AffixDef a;
                if (!db.TryGetAffix(phrase.AffixIds[i], out a))
                {
                    return false;
                }
                resolved.Add(a);
            }

            added = new V4BagEntry
            {
                EntryId = AllocateId("phrase"),
                Kind = V4BagEntryKind.BoundPhrase,
                SlotSize = phrase.BagSlots,
                Rarity = phrase.Rarity,
                DisplayName = phrase.Name,
                OriginTrace = originTrace ?? ("绑定词组(" + phrase.Id + ")"),
                BoundPhraseDef = phrase,
                BoundAffixes = resolved
            };
            entries.Add(added);
            return true;
        }

        public bool TryAddExistingBoundGroup(V4BoundPhraseDef phraseDef, List<V4AffixDef> affixes, string originTrace, out V4BagEntry added)
        {
            added = null;
            if (affixes == null || affixes.Count < 2 || FreeSlots < affixes.Count)
            {
                return false;
            }

            added = new V4BagEntry
            {
                EntryId = AllocateId("phrase"),
                Kind = V4BagEntryKind.BoundPhrase,
                SlotSize = affixes.Count,
                Rarity = phraseDef != null ? phraseDef.Rarity : V4Rarity.Rare,
                DisplayName = phraseDef != null ? phraseDef.Name : "绑定词组",
                OriginTrace = originTrace ?? "卸下归还",
                BoundPhraseDef = phraseDef,
                BoundAffixes = new List<V4AffixDef>(affixes)
            };
            entries.Add(added);
            return true;
        }

        public bool TryAddLaw(V4LawDef law, string originTrace, out V4BagEntry added)
        {
            added = null;
            if (law == null || FreeSlots < 1)
            {
                return false;
            }

            added = new V4BagEntry
            {
                EntryId = AllocateId("law"),
                Kind = V4BagEntryKind.Law,
                SlotSize = 1,
                Rarity = law.Rarity,
                DisplayName = law.Name,
                OriginTrace = originTrace ?? "法则祭坛",
                Law = law
            };
            entries.Add(added);
            return true;
        }

        public bool TryAddCleanser(bool pureCleanser, string originTrace, out V4BagEntry added)
        {
            added = null;
            if (FreeSlots < 1)
            {
                return false;
            }

            added = new V4BagEntry
            {
                EntryId = AllocateId(pureCleanser ? "pure_cleanser" : "cleanser"),
                Kind = pureCleanser ? V4BagEntryKind.PureCleanser : V4BagEntryKind.Cleanser,
                SlotSize = 1,
                Rarity = pureCleanser ? V4Rarity.Epic : V4Rarity.Rare,
                DisplayName = pureCleanser ? "高纯清洗液" : "清洗液",
                OriginTrace = originTrace ?? (pureCleanser ? "夜Boss掉落" : "生态商店购买")
            };
            entries.Add(added);
            return true;
        }

        public V4BagEntry FindEntry(string entryId)
        {
            for (int i = 0; i < entries.Count; i++)
            {
                if (string.Equals(entries[i].EntryId, entryId, StringComparison.Ordinal))
                {
                    return entries[i];
                }
            }
            return null;
        }

        public bool RemoveEntry(string entryId)
        {
            for (int i = 0; i < entries.Count; i++)
            {
                if (string.Equals(entries[i].EntryId, entryId, StringComparison.Ordinal))
                {
                    entries.RemoveAt(i);
                    return true;
                }
            }
            return false;
        }

        public void ClearAll()
        {
            entries.Clear();
        }

        /// <summary>
        /// 清洗液解绑核心逻辑：
        /// 选中 1 个绑定词组 + 消耗 1 瓶清洗液 → 永久销毁指定索引的 1 个词条，
        /// 其余 1~2 个词条解除绑定并成为自由单字词条（附带完整解绑溯源）。
        /// </summary>
        public bool TryCleanseBoundPhrase(
            string phraseEntryId,
            string cleanserEntryId,
            int removeAffixIndex,
            out List<V4BagEntry> unboundAffixes,
            out string destroyedAffixName,
            out string error)
        {
            unboundAffixes = new List<V4BagEntry>(2);
            destroyedAffixName = null;
            error = null;

            V4BagEntry phraseEntry = FindEntry(phraseEntryId);
            if (phraseEntry == null || phraseEntry.Kind != V4BagEntryKind.BoundPhrase || phraseEntry.BoundAffixes == null)
            {
                error = "未找到有效的绑定词组";
                return false;
            }

            V4BagEntry cleanserEntry = FindEntry(cleanserEntryId);
            if (cleanserEntry == null || (cleanserEntry.Kind != V4BagEntryKind.Cleanser && cleanserEntry.Kind != V4BagEntryKind.PureCleanser))
            {
                error = "未找到可用的清洗液";
                return false;
            }

            if (removeAffixIndex < 0 || removeAffixIndex >= phraseEntry.BoundAffixes.Count)
            {
                error = "指定的待销毁词条索引越界";
                return false;
            }

            V4AffixDef destroyed = phraseEntry.BoundAffixes[removeAffixIndex];
            destroyedAffixName = destroyed.Name;

            // 先移除原词组与清洗液（净释放 2 格以上空间）
            RemoveEntry(phraseEntryId);
            RemoveEntry(cleanserEntryId);

            string cleanseTag = " -> " + cleanserEntry.DisplayName + "销毁[" + destroyed.Name + "]解绑";
            for (int i = 0; i < phraseEntry.BoundAffixes.Count; i++)
            {
                if (i == removeAffixIndex)
                {
                    continue;
                }

                V4AffixDef kept = phraseEntry.BoundAffixes[i];
                V4BagEntry freed;
                TryAddSingleAffix(kept, phraseEntry.OriginTrace + cleanseTag, out freed);
                if (freed != null)
                {
                    unboundAffixes.Add(freed);
                }
            }

            return true;
        }

        /// <summary>
        /// 场上拆解背包词条/词组换取金币。
        /// </summary>
        public bool TrySalvageEntry(string entryId, out int goldEarned)
        {
            goldEarned = 0;
            V4BagEntry entry = FindEntry(entryId);
            if (entry == null || entry.Kind == V4BagEntryKind.Cleanser || entry.Kind == V4BagEntryKind.PureCleanser)
            {
                return false;
            }

            goldEarned = V4RarityUtil.GetSalvageGold(entry.Rarity);
            if (entry.Kind == V4BagEntryKind.BoundPhrase)
            {
                goldEarned = (int)Math.Round(goldEarned * 1.25f);
            }

            entries.Remove(entry);
            return true;
        }

        private string AllocateId(string prefix)
        {
            return prefix + "_" + (nextEntrySeq++);
        }
    }
}
