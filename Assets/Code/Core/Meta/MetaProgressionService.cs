using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using AiRougue.Core.Data;
using AiRougue.Core.Stats;

namespace AiRougue.Core.Meta
{
    public sealed class MetaUpgradeDef
    {
        public string Id;
        public string Name;
        public string Description;
        public string StatKey;       // 例如 "MaxHp", "AttackDamage", "CritChance", "MoveSpeed", "Luck", "StartingGold"
        public float ValuePerLevel;
        public int MaxLevel;
        public int BaseCost;
        public int CostStep;
    }

    public sealed class MetaSaveData
    {
        public int SoulShards;
        public int TotalRuns;
        public int TotalVictories;
        public int BestFloorReached;
        public readonly Dictionary<string, int> UpgradeLevels = new Dictionary<string, int>(StringComparer.Ordinal);

        public int GetLevel(string upgradeId)
        {
            int lvl;
            return !string.IsNullOrEmpty(upgradeId) && UpgradeLevels.TryGetValue(upgradeId, out lvl) ? lvl : 0;
        }
    }

    /// <summary>
    /// 纯 C# 局外成长与存档序列化服务（零 Unity 依赖，与本地文件 IO 解耦）。
    /// </summary>
    public sealed class MetaProgressionService
    {
        private readonly List<MetaUpgradeDef> upgradeDefs = new List<MetaUpgradeDef>();
        private readonly Dictionary<string, MetaUpgradeDef> upgradeById = new Dictionary<string, MetaUpgradeDef>(StringComparer.Ordinal);
        private MetaSaveData saveData = new MetaSaveData();

        public IReadOnlyList<MetaUpgradeDef> UpgradeDefs { get { return upgradeDefs; } }
        public MetaSaveData SaveData { get { return saveData; } }

        public void LoadUpgradeDefsFromJson(string json)
        {
            upgradeDefs.Clear();
            upgradeById.Clear();

            if (string.IsNullOrWhiteSpace(json))
            {
                LoadBuiltInDefaults();
                return;
            }

            object root = SimpleJson.Parse(json);
            List<object> list = root as List<object>;
            if (list == null)
            {
                Dictionary<string, object> obj = root as Dictionary<string, object>;
                if (obj != null)
                {
                    list = JsonReader.GetArray(obj, "upgrades", true);
                }
            }

            if (list == null)
            {
                LoadBuiltInDefaults();
                return;
            }

            for (int i = 0; i < list.Count; i++)
            {
                Dictionary<string, object> item = list[i] as Dictionary<string, object>;
                if (item == null) continue;

                MetaUpgradeDef def = new MetaUpgradeDef
                {
                    Id = JsonReader.GetString(item, "id", true),
                    Name = JsonReader.GetString(item, "name", true),
                    Description = JsonReader.GetString(item, "description", true),
                    StatKey = JsonReader.GetString(item, "statKey", true),
                    ValuePerLevel = JsonReader.GetFloat(item, "valuePerLevel", true),
                    MaxLevel = JsonReader.GetInt(item, "maxLevel", true),
                    BaseCost = JsonReader.GetInt(item, "baseCost", true),
                    CostStep = JsonReader.GetInt(item, "costStep", true)
                };
                upgradeDefs.Add(def);
                upgradeById[def.Id] = def;
            }
        }

        public void LoadBuiltInDefaults()
        {
            upgradeDefs.Clear();
            upgradeById.Clear();
            AddDefault("meta_hp", "强健体魄", "每级永久增加 +10 基础最大生命", "MaxHp", 10f, 5, 20, 15);
            AddDefault("meta_atk", "锋锐磨砺", "每级永久增加 +2 基础攻击力", "AttackDamage", 2f, 5, 25, 20);
            AddDefault("meta_crit", "洞察弱点", "每级永久增加 +3% 基础暴击率", "CritChance", 0.03f, 5, 30, 20);
            AddDefault("meta_speed", "迅捷步伐", "每级永久增加 +0.3 基础移速", "MoveSpeed", 0.3f, 5, 20, 15);
            AddDefault("meta_gold", "行囊扩充", "每级开局额外携带 +20 初始金币", "StartingGold", 20f, 5, 20, 20);
            AddDefault("meta_luck", "命运眷顾", "每级永久增加 +1 基础幸运", "Luck", 1f, 5, 35, 25);
        }

        public int GetUpgradeCost(string upgradeId)
        {
            MetaUpgradeDef def;
            if (!upgradeById.TryGetValue(upgradeId, out def))
            {
                return int.MaxValue;
            }

            int lvl = saveData.GetLevel(upgradeId);
            return def.BaseCost + lvl * def.CostStep;
        }

        public bool TryPurchaseUpgrade(string upgradeId)
        {
            MetaUpgradeDef def;
            if (!upgradeById.TryGetValue(upgradeId, out def))
            {
                return false;
            }

            int currentLevel = saveData.GetLevel(upgradeId);
            if (currentLevel >= def.MaxLevel)
            {
                return false;
            }

            int cost = GetUpgradeCost(upgradeId);
            if (saveData.SoulShards < cost)
            {
                return false;
            }

            saveData.SoulShards -= cost;
            saveData.UpgradeLevels[upgradeId] = currentLevel + 1;
            return true;
        }

        public int RecordRunCompleted(int floorReached, int totalKills, bool victory)
        {
            saveData.TotalRuns++;
            if (victory)
            {
                saveData.TotalVictories++;
            }

            if (floorReached > saveData.BestFloorReached)
            {
                saveData.BestFloorReached = floorReached;
            }

            int earned = Math.Max(5, floorReached * 15 + totalKills * 2 + (victory ? 80 : 0));
            saveData.SoulShards += earned;
            return earned;
        }

        public void ApplyMetaBonusesToStats(StatSheet stats)
        {
            if (stats == null)
            {
                return;
            }

            for (int i = 0; i < upgradeDefs.Count; i++)
            {
                MetaUpgradeDef def = upgradeDefs[i];
                int lvl = saveData.GetLevel(def.Id);
                if (lvl <= 0 || def.StatKey == "StartingGold")
                {
                    continue;
                }

                StatType statType;
                if (Enum.TryParse(def.StatKey, true, out statType))
                {
                    stats.SetMetaBonus(statType, def.ValuePerLevel * lvl);
                }
            }
        }

        public int GetBonusStartingGold()
        {
            int bonus = 0;
            for (int i = 0; i < upgradeDefs.Count; i++)
            {
                MetaUpgradeDef def = upgradeDefs[i];
                if (def.StatKey == "StartingGold")
                {
                    bonus += (int)Math.Round(def.ValuePerLevel * saveData.GetLevel(def.Id));
                }
            }

            return bonus;
        }

        public string SerializeSaveToJson()
        {
            StringBuilder sb = new StringBuilder(256);
            sb.Append("{\n");
            sb.Append("  \"soulShards\": ").Append(saveData.SoulShards.ToString(CultureInfo.InvariantCulture)).Append(",\n");
            sb.Append("  \"totalRuns\": ").Append(saveData.TotalRuns.ToString(CultureInfo.InvariantCulture)).Append(",\n");
            sb.Append("  \"totalVictories\": ").Append(saveData.TotalVictories.ToString(CultureInfo.InvariantCulture)).Append(",\n");
            sb.Append("  \"bestFloorReached\": ").Append(saveData.BestFloorReached.ToString(CultureInfo.InvariantCulture)).Append(",\n");
            sb.Append("  \"upgradeLevels\": {");

            int count = 0;
            foreach (KeyValuePair<string, int> kv in saveData.UpgradeLevels)
            {
                if (count > 0) sb.Append(",");
                sb.Append("\"").Append(EscapeJson(kv.Key)).Append("\":").Append(kv.Value.ToString(CultureInfo.InvariantCulture));
                count++;
            }

            sb.Append("}\n}");
            return sb.ToString();
        }

        public void LoadSaveFromJson(string json)
        {
            saveData = new MetaSaveData();
            if (string.IsNullOrWhiteSpace(json))
            {
                return;
            }

            Dictionary<string, object> root = SimpleJson.Parse(json) as Dictionary<string, object>;
            if (root == null)
            {
                return;
            }

            saveData.SoulShards = JsonReader.GetInt(root, "soulShards", false, 0);
            saveData.TotalRuns = JsonReader.GetInt(root, "totalRuns", false, 0);
            saveData.TotalVictories = JsonReader.GetInt(root, "totalVictories", false, 0);
            saveData.BestFloorReached = JsonReader.GetInt(root, "bestFloorReached", false, 0);

            Dictionary<string, object> levels = JsonReader.GetObject(root, "upgradeLevels", false);
            if (levels != null)
            {
                foreach (KeyValuePair<string, object> kv in levels)
                {
                    if (kv.Value is double)
                    {
                        saveData.UpgradeLevels[kv.Key] = (int)(double)kv.Value;
                    }
                    else if (kv.Value is int)
                    {
                        saveData.UpgradeLevels[kv.Key] = (int)kv.Value;
                    }
                }
            }
        }

        private void AddDefault(string id, string name, string desc, string statKey, float perLevel, int maxLvl, int baseCost, int costStep)
        {
            MetaUpgradeDef def = new MetaUpgradeDef
            {
                Id = id,
                Name = name,
                Description = desc,
                StatKey = statKey,
                ValuePerLevel = perLevel,
                MaxLevel = maxLvl,
                BaseCost = baseCost,
                CostStep = costStep
            };
            upgradeDefs.Add(def);
            upgradeById[id] = def;
        }

        private static string EscapeJson(string s)
        {
            return s == null ? string.Empty : s.Replace("\\", "\\\\").Replace("\"", "\\\"");
        }
    }
}
