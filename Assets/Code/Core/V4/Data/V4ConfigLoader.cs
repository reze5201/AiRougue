using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using AiRougue.Core.Data;

namespace AiRougue.Core.V4.Data
{
    /// <summary>
    /// V4 JSON 静态配置加载与跨表引用校验器（纯 C#，零 UnityEngine 依赖）。
    /// </summary>
    public static class V4ConfigLoader
    {
        public const string CarriersFile = "carriers.json";
        public const string AffixesFile = "affixes_v4.json";
        public const string BoundPhrasesFile = "bound_phrases.json";
        public const string LawsFile = "laws.json";
        public const string RegionsFile = "regions.json";

        public static V4ConfigDatabase LoadFromDirectory(string v4ConfigDir)
        {
            if (string.IsNullOrEmpty(v4ConfigDir) || !Directory.Exists(v4ConfigDir))
            {
                throw new DirectoryNotFoundException("V4 配置目录不存在: " + v4ConfigDir);
            }

            string carriersJson = File.ReadAllText(Path.Combine(v4ConfigDir, CarriersFile), Encoding.UTF8);
            string affixesJson = File.ReadAllText(Path.Combine(v4ConfigDir, AffixesFile), Encoding.UTF8);
            string phrasesJson = File.ReadAllText(Path.Combine(v4ConfigDir, BoundPhrasesFile), Encoding.UTF8);
            string lawsJson = File.ReadAllText(Path.Combine(v4ConfigDir, LawsFile), Encoding.UTF8);
            string regionsJson = File.ReadAllText(Path.Combine(v4ConfigDir, RegionsFile), Encoding.UTF8);
            return LoadFromJson(carriersJson, affixesJson, phrasesJson, lawsJson, regionsJson);
        }

        public static V4ConfigDatabase LoadFromJson(
            string carriersJson,
            string affixesJson,
            string phrasesJson,
            string lawsJson,
            string regionsJson)
        {
            List<V4CarrierDef> carriers = ParseCarriers(ExtractRootArray(carriersJson, "carriers", CarriersFile));
            List<V4AffixDef> affixes = ParseAffixes(ExtractRootArray(affixesJson, "affixes", AffixesFile));
            List<V4BoundPhraseDef> phrases = ParseBoundPhrases(ExtractRootArray(phrasesJson, "boundPhrases", BoundPhrasesFile));
            List<V4LawDef> laws = ParseLaws(ExtractRootArray(lawsJson, "laws", LawsFile));
            List<V4RegionDef> regions = ParseRegions(ExtractRootArray(regionsJson, "regions", RegionsFile));

            V4ConfigDatabase db = new V4ConfigDatabase(carriers, affixes, phrases, laws, regions);
            ValidateCrossReferences(db);
            return db;
        }

        private static void ValidateCrossReferences(V4ConfigDatabase db)
        {
            for (int i = 0; i < db.BoundPhraseList.Count; i++)
            {
                V4BoundPhraseDef phrase = db.BoundPhraseList[i];
                if (phrase.AffixIds == null || phrase.AffixIds.Count < 2)
                {
                    throw new FormatException("绑定词组 \"" + phrase.Id + "\" 至少包含 2 个词条");
                }

                if (phrase.BagSlots != phrase.AffixIds.Count)
                {
                    throw new FormatException("绑定词组 \"" + phrase.Id + "\" 的 bagSlots 必须与 affixIds 数量一致");
                }

                for (int j = 0; j < phrase.AffixIds.Count; j++)
                {
                    V4AffixDef ignored;
                    if (!db.TryGetAffix(phrase.AffixIds[j], out ignored))
                    {
                        throw new FormatException("绑定词组 \"" + phrase.Id + "\" 引用了不存在的词条: " + phrase.AffixIds[j]);
                    }
                }

                if (!string.IsNullOrEmpty(phrase.SourceRegionId))
                {
                    V4RegionDef regionIgnored;
                    if (!db.TryGetRegion(phrase.SourceRegionId, out regionIgnored))
                    {
                        throw new FormatException("绑定词组 \"" + phrase.Id + "\" 引用了不存在的生态区: " + phrase.SourceRegionId);
                    }
                }
            }

            for (int i = 0; i < db.RegionList.Count; i++)
            {
                V4RegionDef region = db.RegionList[i];
                for (int j = 0; j < region.Neighbors.Count; j++)
                {
                    V4RegionDef neighborIgnored;
                    if (!db.TryGetRegion(region.Neighbors[j], out neighborIgnored))
                    {
                        throw new FormatException("生态区 \"" + region.Id + "\" 引用了不存在的邻区: " + region.Neighbors[j]);
                    }
                }

                for (int j = 0; j < region.PreferredPhraseIds.Count; j++)
                {
                    V4BoundPhraseDef pIgnored;
                    if (!db.TryGetBoundPhrase(region.PreferredPhraseIds[j], out pIgnored))
                    {
                        throw new FormatException("生态区 \"" + region.Id + "\" 引用了不存在的绑定词组: " + region.PreferredPhraseIds[j]);
                    }
                }

                for (int j = 0; j < region.PreferredAffixIds.Count; j++)
                {
                    V4AffixDef aIgnored;
                    if (!db.TryGetAffix(region.PreferredAffixIds[j], out aIgnored))
                    {
                        throw new FormatException("生态区 \"" + region.Id + "\" 引用了不存在的词条: " + region.PreferredAffixIds[j]);
                    }
                }
            }
        }

        private static List<V4CarrierDef> ParseCarriers(List<object> array)
        {
            List<V4CarrierDef> result = new List<V4CarrierDef>(array.Count);
            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < array.Count; i++)
            {
                Dictionary<string, object> obj = RequireObject(array[i], CarriersFile);
                string id = RequireId(obj, seen, CarriersFile);
                V4CarrierDef def = new V4CarrierDef();
                def.Id = id;
                def.Name = JsonReader.GetString(obj, "name", true);
                def.CarrierType = ParseEnum<V4CarrierType>(JsonReader.GetString(obj, "carrierType", true), "carrierType");
                def.VisualId = JsonReader.GetString(obj, "visualId", false, string.Empty);
                def.Rarity = V4RarityUtil.Parse(JsonReader.GetString(obj, "rarity", false, "Common"));
                def.ExecMode = ParseEnum<V4ExecMode>(JsonReader.GetString(obj, "execMode", false, "Simultaneous"), "execMode");
                def.BaseCapacity = JsonReader.GetInt(obj, "baseCapacity", true);
                def.TriggerSlots = JsonReader.GetInt(obj, "triggerSlots", true);
                def.EffectSlots = JsonReader.GetInt(obj, "effectSlots", true);
                if (def.EffectSlots < 0 || def.EffectSlots > 2)
                {
                    throw new FormatException("载体 \"" + id + "\" 的 effectSlots 必须在 0~2 范围内");
                }

                def.MultiplierSlots = JsonReader.GetInt(obj, "multiplierSlots", true);
                def.CostSlots = JsonReader.GetInt(obj, "costSlots", true);
                def.LawSlots = JsonReader.GetInt(obj, "lawSlots", true);
                def.BaseAttackDamage = JsonReader.GetFloat(obj, "baseAttackDamage", false, 0f);
                def.BaseAttackSpeed = JsonReader.GetFloat(obj, "baseAttackSpeed", false, 0f);
                def.BaseAttackRange = JsonReader.GetFloat(obj, "baseAttackRange", false, 0f);
                def.Description = JsonReader.GetString(obj, "description", false, string.Empty);
                result.Add(def);
            }

            return result;
        }

        private static List<V4AffixDef> ParseAffixes(List<object> array)
        {
            List<V4AffixDef> result = new List<V4AffixDef>(array.Count);
            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < array.Count; i++)
            {
                Dictionary<string, object> obj = RequireObject(array[i], AffixesFile);
                string id = RequireId(obj, seen, AffixesFile);
                V4AffixDef def = new V4AffixDef();
                def.Id = id;
                def.Name = JsonReader.GetString(obj, "name", true);
                def.Category = ParseEnum<V4SlotCategory>(JsonReader.GetString(obj, "category", true), "category");
                def.Rarity = V4RarityUtil.Parse(JsonReader.GetString(obj, "rarity", true));
                def.ComplexityCost = JsonReader.GetInt(obj, "complexityCost", false, 1);
                def.Description = JsonReader.GetString(obj, "description", false, string.Empty);

                switch (def.Category)
                {
                    case V4SlotCategory.Trigger:
                        def.EventKind = ParseEnum<V4TriggerEventKind>(JsonReader.GetString(obj, "eventKind", true), "eventKind");
                        def.Threshold = JsonReader.GetFloat(obj, "threshold", false, 1f);
                        def.BaseIcd = JsonReader.GetFloat(obj, "baseIcd", true);
                        def.TriggerEffectScale = JsonReader.GetFloat(obj, "triggerEffectScale", false, 1.0f);
                        if (def.BaseIcd < 0.15f || def.BaseIcd > 8.0f)
                        {
                            throw new FormatException("扳机 \"" + id + "\" 的 baseIcd 必须在 [0.15, 8.0] 范围内");
                        }

                        def.TargetFilter = ParseEnum<V4TargetFilter>(JsonReader.GetString(obj, "targetFilter", false, "Enemy"), "targetFilter");
                        def.RangeMeters = JsonReader.GetFloat(obj, "rangeMeters", false, 8f);
                        break;

                    case V4SlotCategory.Effect:
                        def.EffectId = JsonReader.GetString(obj, "effectId", true);
                        def.BaseValue = JsonReader.GetFloat(obj, "baseValue", true);
                        def.SecondaryValue = JsonReader.GetFloat(obj, "secondaryValue", false, 0f);
                        def.ElementTag = V4ElementUtil.Parse(JsonReader.GetString(obj, "elementTag", false, "None"));
                        def.Tags = JsonReader.GetStringList(obj, "tags", false, new List<string>());
                        def.ChainEligible = JsonReader.GetBool(obj, "chainEligible", false, false);
                        break;

                    case V4SlotCategory.Multiplier:
                        def.MultType = ParseEnum<V4MultiplierType>(JsonReader.GetString(obj, "multType", true), "multType");
                        def.CurveAlpha = JsonReader.GetFloat(obj, "curveAlpha", true);
                        def.CurveBeta = JsonReader.GetFloat(obj, "curveBeta", false, 1f);
                        def.CapValue = JsonReader.GetFloat(obj, "capValue", true);
                        def.ElementTag = V4ElementUtil.Parse(JsonReader.GetString(obj, "elementTag", false, "None"));
                        def.AppliesTo = JsonReader.GetString(obj, "appliesTo", false, "Damage");
                        break;

                    case V4SlotCategory.Cost:
                        def.CostType = ParseEnum<V4CostType>(JsonReader.GetString(obj, "costType", true), "costType");
                        def.CostValue = JsonReader.GetFloat(obj, "costValue", true);
                        def.CostDuration = JsonReader.GetFloat(obj, "costDuration", false, 0f);
                        def.BudgetWeight = JsonReader.GetInt(obj, "budgetWeight", true);
                        def.Enforcement = ParseEnum<V4CostEnforcement>(JsonReader.GetString(obj, "enforcement", false, "PostPay"), "enforcement");
                        def.CanLethal = JsonReader.GetBool(obj, "canLethal", false, false);
                        break;

                    default:
                        throw new FormatException("affixes_v4.json 不允许包含 Law 类别（法则需配置在 laws.json）: " + id);
                }

                result.Add(def);
            }

            return result;
        }

        private static List<V4BoundPhraseDef> ParseBoundPhrases(List<object> array)
        {
            List<V4BoundPhraseDef> result = new List<V4BoundPhraseDef>(array.Count);
            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < array.Count; i++)
            {
                Dictionary<string, object> obj = RequireObject(array[i], BoundPhrasesFile);
                string id = RequireId(obj, seen, BoundPhrasesFile);
                V4BoundPhraseDef def = new V4BoundPhraseDef();
                def.Id = id;
                def.Name = JsonReader.GetString(obj, "name", true);
                def.Rarity = V4RarityUtil.Parse(JsonReader.GetString(obj, "rarity", true));
                def.BagSlots = JsonReader.GetInt(obj, "bagSlots", true);
                def.SourceRegionId = JsonReader.GetString(obj, "sourceRegionId", false, string.Empty);
                def.AffixIds = JsonReader.GetStringList(obj, "affixIds", true);
                def.Description = JsonReader.GetString(obj, "description", false, string.Empty);
                result.Add(def);
            }

            return result;
        }

        private static List<V4LawDef> ParseLaws(List<object> array)
        {
            List<V4LawDef> result = new List<V4LawDef>(array.Count);
            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < array.Count; i++)
            {
                Dictionary<string, object> obj = RequireObject(array[i], LawsFile);
                string id = RequireId(obj, seen, LawsFile);
                V4LawDef def = new V4LawDef();
                def.Id = id;
                def.Name = JsonReader.GetString(obj, "name", true);
                def.Rarity = V4RarityUtil.Parse(JsonReader.GetString(obj, "rarity", true));
                if (def.Rarity != V4Rarity.Rare && def.Rarity != V4Rarity.Epic && def.Rarity != V4Rarity.Legendary)
                {
                    throw new FormatException("法则 \"" + id + "\" 稀有度必须为稀有(Rare)及以上");
                }

                def.ComplexityCost = JsonReader.GetInt(obj, "complexityCost", false, 2);
                def.PatchTarget = JsonReader.GetString(obj, "patchTarget", true);
                def.FromPattern = JsonReader.GetString(obj, "fromPattern", true);
                def.ToValue = JsonReader.GetString(obj, "toValue", true);
                def.Scope = ParseEnum<V4LawScope>(JsonReader.GetString(obj, "scope", false, "ThisCarrier"), "scope");
                def.Priority = JsonReader.GetInt(obj, "priority", true);
                if (def.Priority < 100 || def.Priority > 900)
                {
                    throw new FormatException("法则 \"" + id + "\" 的 priority 必须在 [100, 900] 范围内");
                }

                def.HardCapId = JsonReader.GetString(obj, "hardCapId", true);
                def.EffectScaleFactor = JsonReader.GetFloat(obj, "effectScaleFactor", false, 1.0f);
                def.Description = JsonReader.GetString(obj, "description", false, string.Empty);
                result.Add(def);
            }

            return result;
        }

        private static List<V4RegionDef> ParseRegions(List<object> array)
        {
            List<V4RegionDef> result = new List<V4RegionDef>(array.Count);
            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < array.Count; i++)
            {
                Dictionary<string, object> obj = RequireObject(array[i], RegionsFile);
                string id = RequireId(obj, seen, RegionsFile);
                V4RegionDef def = new V4RegionDef();
                def.Id = id;
                def.Name = JsonReader.GetString(obj, "name", true);
                def.BiomeElement = V4ElementUtil.Parse(JsonReader.GetString(obj, "biomeElement", true));
                def.CenterX = JsonReader.GetFloat(obj, "centerX", true);
                def.CenterZ = JsonReader.GetFloat(obj, "centerZ", true);
                def.Radius = JsonReader.GetFloat(obj, "radius", false, 65f);
                def.MvpEnabled = JsonReader.GetBool(obj, "mvpEnabled", false, false);
                def.Neighbors = JsonReader.GetStringList(obj, "neighbors", true);
                def.PreferredPhraseIds = JsonReader.GetStringList(obj, "preferredPhraseIds", false, new List<string>());
                def.PreferredAffixIds = JsonReader.GetStringList(obj, "preferredAffixIds", false, new List<string>());
                def.ShopCleanserStock = JsonReader.GetInt(obj, "shopCleanserStock", false, 1);
                def.Description = JsonReader.GetString(obj, "description", false, string.Empty);
                result.Add(def);
            }

            return result;
        }

        private static List<object> ExtractRootArray(string json, string rootKey, string sourceName)
        {
            object root = SimpleJson.Parse(json);
            List<object> arr = root as List<object>;
            if (arr != null)
            {
                return arr;
            }

            Dictionary<string, object> obj = root as Dictionary<string, object>;
            if (obj != null)
            {
                return JsonReader.GetArray(obj, rootKey, true);
            }

            throw new FormatException(sourceName + " 根节点必须是对象或数组");
        }

        private static Dictionary<string, object> RequireObject(object element, string source)
        {
            Dictionary<string, object> obj = element as Dictionary<string, object>;
            if (obj == null)
            {
                throw new FormatException(source + " 元素必须是 JSON 对象");
            }

            return obj;
        }

        private static string RequireId(Dictionary<string, object> obj, HashSet<string> seen, string source)
        {
            string id = JsonReader.GetString(obj, "id", true);
            if (string.IsNullOrWhiteSpace(id))
            {
                throw new FormatException(source + " 中存在空 ID");
            }

            if (!seen.Add(id))
            {
                throw new InvalidOperationException(source + " 存在重复 ID: " + id);
            }

            return id;
        }

        private static TEnum ParseEnum<TEnum>(string text, string fieldName) where TEnum : struct
        {
            TEnum value;
            if (!Enum.TryParse<TEnum>(text, true, out value))
            {
                throw new FormatException("字段 \"" + fieldName + "\" 无法解析枚举值: " + text);
            }

            return value;
        }
    }
}
