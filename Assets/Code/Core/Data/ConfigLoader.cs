using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace AiRougue.Core.Data
{
    /// <summary>
    /// 从 JSON 文件或字符串加载并校验全部静态配置。
    /// </summary>
    public static class ConfigLoader
    {
        public const string CharactersFileName = "characters.json";
        public const string ItemsFileName = "items.json";
        public const string FloorsFileName = "floors.json";

        public static GameConfigDatabase LoadFromDirectory(string configDir)
        {
            if (string.IsNullOrEmpty(configDir))
            {
                throw new ArgumentException("配置目录不能为空", "configDir");
            }

            if (!Directory.Exists(configDir))
            {
                throw new DirectoryNotFoundException("配置目录不存在: " + configDir);
            }

            string charactersJson = File.ReadAllText(Path.Combine(configDir, CharactersFileName), Encoding.UTF8);
            string itemsJson = File.ReadAllText(Path.Combine(configDir, ItemsFileName), Encoding.UTF8);
            string floorsJson = File.ReadAllText(Path.Combine(configDir, FloorsFileName), Encoding.UTF8);
            return LoadFromJson(charactersJson, itemsJson, floorsJson);
        }

        public static GameConfigDatabase LoadFromJson(string charactersJson, string itemsJson, string floorsJson)
        {
            if (charactersJson == null)
            {
                throw new ArgumentNullException("charactersJson");
            }

            if (itemsJson == null)
            {
                throw new ArgumentNullException("itemsJson");
            }

            if (floorsJson == null)
            {
                throw new ArgumentNullException("floorsJson");
            }

            List<CharacterDef> characters = ParseCharacters(ExtractRootArray(charactersJson, "characters", CharactersFileName));
            List<ItemDef> items = ParseItems(ExtractRootArray(itemsJson, "items", ItemsFileName));
            List<FloorDef> floors = ParseFloors(ExtractRootArray(floorsJson, "floors", FloorsFileName));
            return new GameConfigDatabase(characters, items, floors);
        }

        private static List<object> ExtractRootArray(string json, string rootKey, string sourceName)
        {
            object root = SimpleJson.Parse(json);
            List<object> array = root as List<object>;
            if (array != null)
            {
                return array;
            }

            Dictionary<string, object> obj = root as Dictionary<string, object>;
            if (obj != null)
            {
                return JsonReader.GetArray(obj, rootKey, true);
            }

            throw new FormatException(sourceName + " 根节点必须是对象或数组");
        }

        private static Dictionary<string, object> RequireObject(object element, string arrayName)
        {
            Dictionary<string, object> obj = element as Dictionary<string, object>;
            if (obj == null)
            {
                throw new FormatException(arrayName + " 数组元素必须是对象");
            }

            return obj;
        }

        private static string RequireNonEmptyString(Dictionary<string, object> obj, string key, string context)
        {
            string value = JsonReader.GetString(obj, key, true);
            if (string.IsNullOrWhiteSpace(value))
            {
                throw new FormatException(context + " 字段 \"" + key + "\" 不能为空");
            }

            return value;
        }

        private static List<CharacterDef> ParseCharacters(List<object> array)
        {
            List<CharacterDef> result = new List<CharacterDef>(array.Count);
            HashSet<string> seenIds = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < array.Count; i++)
            {
                Dictionary<string, object> obj = RequireObject(array[i], "characters");
                string id = RequireNonEmptyString(obj, "id", "角色配置");
                string context = "角色 \"" + id + "\"";
                if (!seenIds.Add(id))
                {
                    throw new InvalidOperationException("重复的角色 ID: " + id);
                }

                CharacterDef character = new CharacterDef();
                character.Id = id;
                character.Name = RequireNonEmptyString(obj, "name", context);
                character.VisualId = RequireNonEmptyString(obj, "visualId", context);
                character.AttackBehaviorId = RequireNonEmptyString(obj, "attackBehaviorId", context);
                character.BaseAttackTags = JsonReader.GetStringList(obj, "baseAttackTags", true);
                character.CharacterTags = JsonReader.GetStringList(obj, "characterTags", true);
                character.BaseStats = ParseBaseStats(JsonReader.GetObject(obj, "baseStats", true), context);
                result.Add(character);
            }

            return result;
        }

        private static BaseStatsDef ParseBaseStats(Dictionary<string, object> obj, string context)
        {
            BaseStatsDef stats = new BaseStatsDef();
            stats.MaxHp = ReadStat(obj, "maxHp", context);
            stats.MoveSpeed = ReadStat(obj, "moveSpeed", context);
            stats.AttackDamage = ReadStat(obj, "attackDamage", context);
            stats.AttackSpeed = ReadStat(obj, "attackSpeed", context);
            stats.CritChance = ReadStat(obj, "critChance", context);
            stats.CritMultiplier = ReadStat(obj, "critMultiplier", context);
            stats.Range = ReadStat(obj, "range", context);
            stats.ProjectileSpeed = ReadStat(obj, "projectileSpeed", context);
            return stats;
        }

        private static float ReadStat(Dictionary<string, object> statsObj, string key, string context)
        {
            if (!statsObj.ContainsKey(key))
            {
                throw new FormatException(context + " 的 baseStats 缺少字段 \"" + key + "\"");
            }

            return JsonReader.GetFloat(statsObj, key, true);
        }

        private static List<ItemDef> ParseItems(List<object> array)
        {
            List<ItemDef> result = new List<ItemDef>(array.Count);
            HashSet<string> seenIds = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < array.Count; i++)
            {
                Dictionary<string, object> obj = RequireObject(array[i], "items");
                string id = RequireNonEmptyString(obj, "id", "条目配置");
                string context = "条目 \"" + id + "\"";
                if (!seenIds.Add(id))
                {
                    throw new InvalidOperationException("重复的条目 ID: " + id);
                }

                ItemDef item = new ItemDef();
                item.Id = id;
                item.Kind = RequireNonEmptyString(obj, "kind", context);
                if (item.Kind != "part" && item.Kind != "overall")
                {
                    throw new FormatException(context + " 的 kind 非法: " + item.Kind);
                }

                item.Subkind = RequireNonEmptyString(obj, "subkind", context);
                if (item.Subkind != "trigger" && item.Subkind != "effect"
                    && item.Subkind != "modifier" && item.Subkind != "overall")
                {
                    throw new FormatException(context + " 的 subkind 非法: " + item.Subkind);
                }

                item.Pool = RequireNonEmptyString(obj, "pool", context);
                item.Name = RequireNonEmptyString(obj, "name", context);

                int rarityValue = JsonReader.GetInt(obj, "rarity", true);
                if (rarityValue < (int)Rarity.Common || rarityValue > (int)Rarity.Epic)
                {
                    throw new FormatException(context + " 的 rarity 超出范围: " + rarityValue);
                }

                item.Rarity = (Rarity)rarityValue;
                item.Weight = JsonReader.GetFloat(obj, "weight", true);
                item.Decay = JsonReader.GetFloat(obj, "decay", true);
                item.Exhaust = JsonReader.GetBool(obj, "exhaust", true);
                item.Repeatable = JsonReader.GetBool(obj, "repeatable", true);
                item.Tags = JsonReader.GetStringList(obj, "tags", true);
                item.AppTags = JsonReader.GetStringList(obj, "appTags", true);
                item.Selector = JsonReader.GetString(obj, "selector", true);
                item.IcdMult = JsonReader.GetFloat(obj, "icdMult", true);
                item.BaseIcd = JsonReader.GetNullableFloat(obj, "baseIcd");
                item.IconId = JsonReader.GetString(obj, "iconId", true);
                item.Description = RequireNonEmptyString(obj, "description", context);
                item.Params = JsonReader.GetObject(obj, "params", true);
                result.Add(item);
            }

            return result;
        }

        private static List<FloorDef> ParseFloors(List<object> array)
        {
            List<FloorDef> result = new List<FloorDef>(array.Count);
            HashSet<int> seenIndices = new HashSet<int>();
            for (int i = 0; i < array.Count; i++)
            {
                Dictionary<string, object> obj = RequireObject(array[i], "floors");
                FloorDef floor = new FloorDef();
                floor.FloorIndex = JsonReader.GetInt(obj, "floorIndex", true);
                if (!seenIndices.Add(floor.FloorIndex))
                {
                    throw new InvalidOperationException("重复的层序号: " + floor.FloorIndex);
                }

                string context = "层 " + floor.FloorIndex;
                floor.Name = RequireNonEmptyString(obj, "name", context);
                floor.MinRooms = JsonReader.GetInt(obj, "minRooms", true);
                floor.MaxRooms = JsonReader.GetInt(obj, "maxRooms", true);
                floor.MinPathToBoss = JsonReader.GetInt(obj, "minPathToBoss", true);
                floor.CombatRoomCount = JsonReader.GetInt(obj, "combatRoomCount", true);
                floor.BuffRoomCount = JsonReader.GetInt(obj, "buffRoomCount", true);
                floor.ShopRoomCount = JsonReader.GetInt(obj, "shopRoomCount", true);
                floor.EnemyHpScale = JsonReader.GetFloat(obj, "enemyHpScale", true);
                floor.EnemyDamageScale = JsonReader.GetFloat(obj, "enemyDamageScale", true);
                floor.BossId = RequireNonEmptyString(obj, "bossId", context);

                if (floor.MinRooms < 0 || floor.MaxRooms < floor.MinRooms)
                {
                    throw new FormatException(context + " 的房间数范围非法");
                }

                result.Add(floor);
            }

            return result;
        }
    }
}
