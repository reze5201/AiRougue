using System;
using System.Collections.Generic;

namespace AiRougue.Core.V4.Data
{
    /// <summary>
    /// V4 全量静态配置只读数据库（载体、词条、绑定词组、自定义法则、大平原生态区）。
    /// </summary>
    public sealed class V4ConfigDatabase
    {
        private readonly List<V4CarrierDef> carrierList;
        private readonly List<V4AffixDef> affixList;
        private readonly List<V4BoundPhraseDef> phraseList;
        private readonly List<V4LawDef> lawList;
        private readonly List<V4RegionDef> regionList;

        private readonly Dictionary<string, V4CarrierDef> carrierById;
        private readonly Dictionary<string, V4AffixDef> affixById;
        private readonly Dictionary<string, V4BoundPhraseDef> phraseById;
        private readonly Dictionary<string, V4LawDef> lawById;
        private readonly Dictionary<string, V4RegionDef> regionById;

        public IReadOnlyList<V4CarrierDef> CarrierList { get { return carrierList; } }
        public IReadOnlyList<V4AffixDef> AffixList { get { return affixList; } }
        public IReadOnlyList<V4BoundPhraseDef> BoundPhraseList { get { return phraseList; } }
        public IReadOnlyList<V4LawDef> LawList { get { return lawList; } }
        public IReadOnlyList<V4RegionDef> RegionList { get { return regionList; } }

        public V4ConfigDatabase(
            List<V4CarrierDef> carriers,
            List<V4AffixDef> affixes,
            List<V4BoundPhraseDef> phrases,
            List<V4LawDef> laws,
            List<V4RegionDef> regions)
        {
            carrierList = carriers ?? new List<V4CarrierDef>();
            affixList = affixes ?? new List<V4AffixDef>();
            phraseList = phrases ?? new List<V4BoundPhraseDef>();
            lawList = laws ?? new List<V4LawDef>();
            regionList = regions ?? new List<V4RegionDef>();

            carrierById = new Dictionary<string, V4CarrierDef>(carrierList.Count, StringComparer.Ordinal);
            for (int i = 0; i < carrierList.Count; i++)
            {
                carrierById[carrierList[i].Id] = carrierList[i];
            }

            affixById = new Dictionary<string, V4AffixDef>(affixList.Count, StringComparer.Ordinal);
            for (int i = 0; i < affixList.Count; i++)
            {
                affixById[affixList[i].Id] = affixList[i];
            }

            phraseById = new Dictionary<string, V4BoundPhraseDef>(phraseList.Count, StringComparer.Ordinal);
            for (int i = 0; i < phraseList.Count; i++)
            {
                phraseById[phraseList[i].Id] = phraseList[i];
            }

            lawById = new Dictionary<string, V4LawDef>(lawList.Count, StringComparer.Ordinal);
            for (int i = 0; i < lawList.Count; i++)
            {
                lawById[lawList[i].Id] = lawList[i];
            }

            regionById = new Dictionary<string, V4RegionDef>(regionList.Count, StringComparer.Ordinal);
            for (int i = 0; i < regionList.Count; i++)
            {
                regionById[regionList[i].Id] = regionList[i];
            }
        }

        public bool TryGetCarrier(string id, out V4CarrierDef def)
        {
            if (string.IsNullOrEmpty(id)) { def = null; return false; }
            return carrierById.TryGetValue(id, out def);
        }

        public V4CarrierDef GetCarrier(string id)
        {
            V4CarrierDef def;
            if (!TryGetCarrier(id, out def)) throw new KeyNotFoundException("未找到 V4 载体: " + id);
            return def;
        }

        public bool TryGetAffix(string id, out V4AffixDef def)
        {
            if (string.IsNullOrEmpty(id)) { def = null; return false; }
            return affixById.TryGetValue(id, out def);
        }

        public V4AffixDef GetAffix(string id)
        {
            V4AffixDef def;
            if (!TryGetAffix(id, out def)) throw new KeyNotFoundException("未找到 V4 词条: " + id);
            return def;
        }

        public bool TryGetBoundPhrase(string id, out V4BoundPhraseDef def)
        {
            if (string.IsNullOrEmpty(id)) { def = null; return false; }
            return phraseById.TryGetValue(id, out def);
        }

        public V4BoundPhraseDef GetBoundPhrase(string id)
        {
            V4BoundPhraseDef def;
            if (!TryGetBoundPhrase(id, out def)) throw new KeyNotFoundException("未找到 V4 绑定词组: " + id);
            return def;
        }

        public bool TryGetLaw(string id, out V4LawDef def)
        {
            if (string.IsNullOrEmpty(id)) { def = null; return false; }
            return lawById.TryGetValue(id, out def);
        }

        public V4LawDef GetLaw(string id)
        {
            V4LawDef def;
            if (!TryGetLaw(id, out def)) throw new KeyNotFoundException("未找到 V4 自定义法则: " + id);
            return def;
        }

        public bool TryGetRegion(string id, out V4RegionDef def)
        {
            if (string.IsNullOrEmpty(id)) { def = null; return false; }
            return regionById.TryGetValue(id, out def);
        }

        public V4RegionDef GetRegion(string id)
        {
            V4RegionDef def;
            if (!TryGetRegion(id, out def)) throw new KeyNotFoundException("未找到 V4 生态区: " + id);
            return def;
        }
    }
}
