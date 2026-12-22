using System;
using System.Collections.Generic;
using System.IO;
using AiRougue.Core.Data;
using NUnit.Framework;
using UnityEngine;

namespace AiRougue.Tests.EditMode
{
    [TestFixture]
    public class ConfigLoaderTests
    {
        [Test]
        public void SimpleJson_ParseObject_ReturnsDictionary()
        {
            object root = SimpleJson.Parse("{\"name\":\"hero\",\"hp\":100,\"ratio\":1.5,\"enabled\":true,\"nothing\":null}");
            Dictionary<string, object> obj = root as Dictionary<string, object>;
            Assert.IsNotNull(obj);
            Assert.AreEqual("hero", obj["name"]);
            Assert.AreEqual(100.0, obj["hp"]);
            Assert.AreEqual(1.5, obj["ratio"]);
            Assert.AreEqual(true, obj["enabled"]);
            Assert.IsTrue(obj.ContainsKey("nothing"));
            Assert.IsNull(obj["nothing"]);
        }

        [Test]
        public void SimpleJson_ParseArray_ReturnsList()
        {
            object root = SimpleJson.Parse("[1, \"two\", true, null, [3, 4], {\"k\":\"v\"}]");
            List<object> list = root as List<object>;
            Assert.IsNotNull(list);
            Assert.AreEqual(6, list.Count);
            Assert.AreEqual(1.0, list[0]);
            Assert.AreEqual("two", list[1]);
            Assert.AreEqual(true, list[2]);
            Assert.IsNull(list[3]);

            List<object> nestedArray = list[4] as List<object>;
            Assert.IsNotNull(nestedArray);
            Assert.AreEqual(2, nestedArray.Count);
            Assert.AreEqual(3.0, nestedArray[0]);
            Assert.AreEqual(4.0, nestedArray[1]);

            Dictionary<string, object> nestedObject = list[5] as Dictionary<string, object>;
            Assert.IsNotNull(nestedObject);
            Assert.AreEqual("v", nestedObject["k"]);
        }

        [Test]
        public void SimpleJson_ParseNested_ReturnsNestedStructures()
        {
            string json = "{\"hero\":{\"stats\":{\"hp\":120,\"tags\":[\"melee\",\"defense\"]}},\"floors\":[1,2,3]}";
            Dictionary<string, object> root = SimpleJson.Parse(json) as Dictionary<string, object>;
            Assert.IsNotNull(root);
            Dictionary<string, object> hero = root["hero"] as Dictionary<string, object>;
            Assert.IsNotNull(hero);
            Dictionary<string, object> stats = hero["stats"] as Dictionary<string, object>;
            Assert.IsNotNull(stats);
            Assert.AreEqual(120.0, stats["hp"]);
            List<object> tags = stats["tags"] as List<object>;
            Assert.IsNotNull(tags);
            Assert.AreEqual(2, tags.Count);
            Assert.AreEqual("melee", tags[0]);
            Assert.AreEqual("defense", tags[1]);

            List<object> floors = root["floors"] as List<object>;
            Assert.IsNotNull(floors);
            Assert.AreEqual(3, floors.Count);
            Assert.AreEqual(2.0, floors[1]);
        }

        [Test]
        public void SimpleJson_ParseEscapesAndUnicode_ReturnsDecodedString()
        {
            string json = "{\"text\":\"line1\\nline2\\t\\\"quoted\\\"\\\\slash\\/\\b\\f\\r\",\"cn\":\"\\u4e2d\\u6587\",\"emoji\":\"\\uD83D\\uDE00\"}";
            Dictionary<string, object> obj = SimpleJson.Parse(json) as Dictionary<string, object>;
            Assert.IsNotNull(obj);
            Assert.AreEqual("line1\nline2\t\"quoted\"\\slash/\b\f\r", obj["text"]);
            Assert.AreEqual("中文", obj["cn"]);
            Assert.AreEqual("\U0001F600", obj["emoji"]);
        }

        [TestCase("")]
        [TestCase("   ")]
        [TestCase("{")]
        [TestCase("[1, 2,]")]
        [TestCase("{\"a\":1,}")]
        [TestCase("{\"a\":}")]
        [TestCase("{\"a\":1} extra")]
        [TestCase("tru")]
        [TestCase("\"unterminated")]
        [TestCase("{\"a\":01}")]
        [TestCase("{\"a\":\"bad\\xescape\"}")]
        [TestCase("{\"a\":\"\\u12G4\"}")]
        public void SimpleJson_ParseInvalidJson_ThrowsFormatExceptionWithPosition(string json)
        {
            FormatException ex = Assert.Throws<FormatException>(delegate { SimpleJson.Parse(json); });
            Assert.IsNotNull(ex);
            StringAssert.Contains("行", ex.Message);
            StringAssert.Contains("列", ex.Message);
        }

        [Test]
        public void SimpleJson_ParseInvalidJson_ReportsCorrectLine()
        {
            string json = "{\n  \"a\": 1,\n}";
            FormatException ex = Assert.Throws<FormatException>(delegate { SimpleJson.Parse(json); });
            Assert.IsNotNull(ex);
            StringAssert.Contains("行 3", ex.Message);
        }

        [Test]
        public void SimpleJson_ParseNull_ThrowsArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(delegate { SimpleJson.Parse(null); });
        }

        [Test]
        public void JsonReader_ReadsTypedValuesAndDefaults()
        {
            string json = "{\"name\":\"test\",\"count\":3,\"speed\":2.5,\"enabled\":true,"
                + "\"tags\":[\"a\",\"b\"],\"nested\":{\"x\":1},\"arr\":[1,2],"
                + "\"weights\":{\"fire\":0.5,\"ice\":2}}";
            Dictionary<string, object> obj = SimpleJson.Parse(json) as Dictionary<string, object>;
            Assert.IsNotNull(obj);
            Assert.AreEqual("test", JsonReader.GetString(obj, "name"));
            Assert.AreEqual(3, JsonReader.GetInt(obj, "count"));
            Assert.AreEqual(2.5f, JsonReader.GetFloat(obj, "speed"), 0.0001f);
            Assert.IsTrue(JsonReader.GetBool(obj, "enabled"));
            CollectionAssert.AreEqual(new[] { "a", "b" }, JsonReader.GetStringList(obj, "tags"));
            Assert.AreEqual(1, JsonReader.GetInt(JsonReader.GetObject(obj, "nested"), "x"));
            Assert.AreEqual(2, JsonReader.GetArray(obj, "arr").Count);

            Dictionary<string, float> weights = JsonReader.GetFloatMap(obj, "weights");
            Assert.AreEqual(2, weights.Count);
            Assert.AreEqual(0.5f, weights["fire"], 0.0001f);
            Assert.AreEqual(2f, weights["ice"], 0.0001f);

            Assert.AreEqual("fallback", JsonReader.GetString(obj, "missing", false, "fallback"));
            Assert.AreEqual(7, JsonReader.GetInt(obj, "missing", false, 7));
            Assert.AreEqual(1.25f, JsonReader.GetFloat(obj, "missing", false, 1.25f), 0.0001f);
            Assert.IsFalse(JsonReader.GetBool(obj, "missing", false, false));
            Assert.IsNull(JsonReader.GetNullableFloat(obj, "missing"));
        }

        [Test]
        public void JsonReader_MissingRequiredField_ThrowsFormatException()
        {
            Dictionary<string, object> obj = new Dictionary<string, object>();
            Assert.Throws<FormatException>(delegate { JsonReader.GetString(obj, "id"); });
            Assert.Throws<FormatException>(delegate { JsonReader.GetInt(obj, "count"); });
            Assert.Throws<FormatException>(delegate { JsonReader.GetFloat(obj, "speed"); });
            Assert.Throws<FormatException>(delegate { JsonReader.GetBool(obj, "enabled"); });
            Assert.Throws<FormatException>(delegate { JsonReader.GetStringList(obj, "tags"); });
            Assert.Throws<FormatException>(delegate { JsonReader.GetObject(obj, "nested"); });
            Assert.Throws<FormatException>(delegate { JsonReader.GetArray(obj, "arr"); });
            Assert.Throws<FormatException>(delegate { JsonReader.GetFloatMap(obj, "weights"); });
        }

        [Test]
        public void JsonReader_TypeMismatch_ThrowsFormatException()
        {
            string json = "{\"text\":\"abc\",\"number\":1.5,\"list\":[1],\"badMap\":{\"x\":\"notNumber\"}}";
            Dictionary<string, object> obj = SimpleJson.Parse(json) as Dictionary<string, object>;
            Assert.IsNotNull(obj);
            Assert.Throws<FormatException>(delegate { JsonReader.GetInt(obj, "number"); });
            Assert.Throws<FormatException>(delegate { JsonReader.GetString(obj, "number"); });
            Assert.Throws<FormatException>(delegate { JsonReader.GetStringList(obj, "list"); });
            Assert.Throws<FormatException>(delegate { JsonReader.GetBool(obj, "text"); });
            Assert.Throws<FormatException>(delegate { JsonReader.GetFloatMap(obj, "badMap"); });
            Assert.Throws<FormatException>(delegate { JsonReader.GetObject(obj, "list"); });
        }

        [Test]
        public void RarityUtil_ClampNext_CommonAndRare_ReturnsEpic()
        {
            Assert.AreEqual(Rarity.Epic, RarityUtil.ClampNext(Rarity.Common, Rarity.Rare));
            Assert.AreEqual(Rarity.Epic, RarityUtil.ClampNext(Rarity.Rare, Rarity.Common));
        }

        [Test]
        public void RarityUtil_ClampNext_EpicAndEpic_ReturnsEpic()
        {
            Assert.AreEqual(Rarity.Epic, RarityUtil.ClampNext(Rarity.Epic, Rarity.Epic));
        }

        [Test]
        public void RarityUtil_ClampNext_Boundaries()
        {
            Assert.AreEqual(Rarity.Uncommon, RarityUtil.ClampNext(Rarity.Common, Rarity.Common));
            Assert.AreEqual(Rarity.Rare, RarityUtil.ClampNext(Rarity.Common, Rarity.Uncommon));
            Assert.AreEqual(Rarity.Rare, RarityUtil.ClampNext(Rarity.Uncommon, Rarity.Uncommon));
            Assert.AreEqual(Rarity.Epic, RarityUtil.ClampNext(Rarity.Uncommon, Rarity.Rare));
            Assert.AreEqual(Rarity.Epic, RarityUtil.ClampNext(Rarity.Rare, Rarity.Rare));
        }

        [Test]
        public void LoadFromDirectory_LoadsCharactersItemsAndFloors()
        {
            GameConfigDatabase db = ConfigLoader.LoadFromDirectory(FindConfigDirectory());
            Assert.IsNotNull(db);

            Assert.AreEqual(3, db.Characters.Count);
            Assert.AreEqual(140, db.Items.Count);
            Assert.AreEqual(6, db.Floors.Count);

            CharacterDef melee;
            Assert.IsTrue(db.TryGetCharacter("char_melee", out melee));
            Assert.AreEqual("char_melee", melee.Id);
            Assert.AreEqual("近战战士", melee.Name);
            Assert.AreEqual("char_melee", melee.VisualId);
            Assert.AreEqual("melee_slash", melee.AttackBehaviorId);
            CollectionAssert.AreEqual(new[] { "melee" }, melee.BaseAttackTags);
            CollectionAssert.AreEqual(new[] { "melee", "defense" }, melee.CharacterTags);
            Assert.IsNotNull(melee.BaseStats);
            Assert.Greater(melee.BaseStats.MaxHp, 0f);
            Assert.Greater(melee.BaseStats.MoveSpeed, 0f);
            Assert.Greater(melee.BaseStats.AttackDamage, 0f);

            CharacterDef archer;
            Assert.IsTrue(db.TryGetCharacter("char_archer", out archer));
            Assert.AreEqual("char_archer", archer.Id);
            Assert.AreEqual("游侠射手", archer.Name);
            Assert.AreEqual("char_archer", archer.VisualId);
            Assert.AreEqual("archer_shot", archer.AttackBehaviorId);
            CollectionAssert.AreEqual(new[] { "projectile" }, archer.BaseAttackTags);
            CollectionAssert.AreEqual(new[] { "projectile", "crit" }, archer.CharacterTags);
            Assert.IsNotNull(archer.BaseStats);
            Assert.Greater(archer.BaseStats.MaxHp, 0f);
            Assert.Greater(archer.BaseStats.ProjectileSpeed, 0f);

            CharacterDef mage;
            Assert.IsTrue(db.TryGetCharacter("char_mage", out mage));
            Assert.AreEqual("char_mage", mage.Id);
            Assert.AreEqual("奥术法师", mage.Name);
            Assert.AreEqual("char_mage", mage.VisualId);
            Assert.AreEqual("mage_orb", mage.AttackBehaviorId);
            CollectionAssert.AreEqual(new[] { "projectile", "element" }, mage.BaseAttackTags);
            CollectionAssert.AreEqual(new[] { "element", "aoe" }, mage.CharacterTags);
            Assert.IsNotNull(mage.BaseStats);
            Assert.Greater(mage.BaseStats.MaxHp, 0f);
            Assert.Greater(mage.BaseStats.Range, 0f);

            CharacterDef missingCharacter;
            Assert.IsFalse(db.TryGetCharacter("not_exists", out missingCharacter));

            VerifySampleItems(db);
            VerifyFloors(db);
        }

        private static void VerifySampleItems(GameConfigDatabase db)
        {
            foreach (ItemDef item in db.Items.Values)
            {
                Assert.IsFalse(string.IsNullOrEmpty(item.Id));
                Assert.IsFalse(string.IsNullOrEmpty(item.Kind));
                Assert.IsFalse(string.IsNullOrEmpty(item.Subkind));
                Assert.IsFalse(string.IsNullOrEmpty(item.Pool));
                Assert.IsFalse(string.IsNullOrEmpty(item.Name));
                Assert.IsFalse(string.IsNullOrEmpty(item.Description));
                Assert.IsNotNull(item.Tags);
                Assert.IsNotNull(item.AppTags);
                Assert.IsNotNull(item.Selector);
                Assert.IsNotNull(item.IconId);
                Assert.IsNotNull(item.Params);
            }

            ItemDef tHit;
            Assert.IsTrue(db.TryGetItem("T_hit", out tHit));
            Assert.AreEqual("part", tHit.Kind);
            Assert.AreEqual("trigger", tHit.Subkind);
            Assert.AreEqual("part", tHit.Pool);
            Assert.AreEqual(Rarity.Common, tHit.Rarity);
            Assert.AreEqual(1.0f, tHit.Weight, 0.0001f);
            Assert.AreEqual(0.4f, tHit.Decay, 0.0001f);
            Assert.IsFalse(tHit.Exhaust);
            Assert.IsTrue(tHit.Repeatable);
            Assert.IsTrue(tHit.BaseIcd.HasValue);
            Assert.AreEqual(0.3f, tHit.BaseIcd.Value, 0.0001f);
            CollectionAssert.Contains(tHit.Tags, "onHit");
            Assert.IsTrue(tHit.Params.ContainsKey("event"));

            ItemDef eExplode;
            Assert.IsTrue(db.TryGetItem("E_explode", out eExplode));
            Assert.AreEqual("part", eExplode.Kind);
            Assert.AreEqual("effect", eExplode.Subkind);
            Assert.AreEqual("part", eExplode.Pool);
            Assert.AreEqual(Rarity.Uncommon, eExplode.Rarity);
            Assert.AreEqual(0.8f, eExplode.Weight, 0.0001f);
            Assert.AreEqual("S_nearby", eExplode.Selector);
            Assert.IsFalse(eExplode.Exhaust);
            Assert.IsTrue(eExplode.Repeatable);
            Assert.IsFalse(eExplode.BaseIcd.HasValue);
            Assert.AreEqual(2.0, eExplode.Params["radius"]);
            Assert.AreEqual(0.8, eExplode.Params["damageMult"]);

            ItemDef mRange;
            Assert.IsTrue(db.TryGetItem("M_range", out mRange));
            Assert.AreEqual("part", mRange.Kind);
            Assert.AreEqual("modifier", mRange.Subkind);
            Assert.AreEqual("modifier", mRange.Pool);
            Assert.AreEqual(Rarity.Uncommon, mRange.Rarity);
            Assert.AreEqual(0.8f, mRange.Weight, 0.0001f);
            CollectionAssert.Contains(mRange.Tags, "aoe");
            CollectionAssert.Contains(mRange.AppTags, "aoe");
            Assert.IsTrue(mRange.Params.ContainsKey("radiusMult"));

            ItemDef damageUp;
            Assert.IsTrue(db.TryGetItem("damage_up", out damageUp));
            Assert.AreEqual("overall", damageUp.Kind);
            Assert.AreEqual("overall", damageUp.Subkind);
            Assert.AreEqual("stat", damageUp.Pool);
            Assert.AreEqual(Rarity.Common, damageUp.Rarity);
            Assert.AreEqual(1.0f, damageUp.Weight, 0.0001f);
            Assert.IsFalse(damageUp.Exhaust);
            Assert.IsTrue(damageUp.Repeatable);

            ItemDef fireAttach;
            Assert.IsTrue(db.TryGetItem("fire_attach", out fireAttach));
            Assert.AreEqual("overall", fireAttach.Kind);
            Assert.AreEqual("overall", fireAttach.Subkind);
            Assert.AreEqual("element", fireAttach.Pool);
            Assert.AreEqual(Rarity.Uncommon, fireAttach.Rarity);
            Assert.AreEqual(1.0f, fireAttach.Decay, 0.0001f);
            Assert.IsTrue(fireAttach.Exhaust);
            Assert.IsFalse(fireAttach.Repeatable);
            CollectionAssert.Contains(fireAttach.Tags, "fire");

            ItemDef formMissile;
            Assert.IsTrue(db.TryGetItem("form_missile", out formMissile));
            Assert.AreEqual("overall", formMissile.Kind);
            Assert.AreEqual("overall", formMissile.Subkind);
            Assert.AreEqual("form", formMissile.Pool);
            Assert.AreEqual(Rarity.Rare, formMissile.Rarity);
            Assert.AreEqual(0.4f, formMissile.Weight, 0.0001f);
            Assert.IsTrue(formMissile.Exhaust);
            Assert.IsFalse(formMissile.Repeatable);
            CollectionAssert.Contains(formMissile.Tags, "projectile");
            CollectionAssert.Contains(formMissile.Tags, "homing");
            CollectionAssert.Contains(formMissile.Tags, "aoe");
            Assert.IsTrue(formMissile.Params.ContainsKey("formTags"));

            ItemDef missingItem;
            Assert.IsFalse(db.TryGetItem("not_exists", out missingItem));

            IReadOnlyList<ItemDef> commonItems = db.GetItemsByRarity(Rarity.Common);
            Assert.Greater(commonItems.Count, 0);
            List<string> commonIds = new List<string>();
            for (int i = 0; i < commonItems.Count; i++)
            {
                commonIds.Add(commonItems[i].Id);
            }

            CollectionAssert.Contains(commonIds, "T_hit");
            CollectionAssert.Contains(commonIds, "damage_up");

            IReadOnlyList<ItemDef> uncommonItems = db.GetItemsByRarity(Rarity.Uncommon);
            Assert.Greater(uncommonItems.Count, 0);
            List<string> uncommonIds = new List<string>();
            for (int i = 0; i < uncommonItems.Count; i++)
            {
                uncommonIds.Add(uncommonItems[i].Id);
            }

            CollectionAssert.Contains(uncommonIds, "E_explode");
            CollectionAssert.Contains(uncommonIds, "M_range");
            CollectionAssert.Contains(uncommonIds, "fire_attach");

            IReadOnlyList<ItemDef> rareItems = db.GetItemsByRarity(Rarity.Rare);
            Assert.Greater(rareItems.Count, 0);
            List<string> rareIds = new List<string>();
            for (int i = 0; i < rareItems.Count; i++)
            {
                rareIds.Add(rareItems[i].Id);
            }

            CollectionAssert.Contains(rareIds, "form_missile");

            IReadOnlyList<ItemDef> epicItems = db.GetItemsByRarity(Rarity.Epic);
            Assert.Greater(epicItems.Count, 0);
            List<string> epicIds = new List<string>();
            for (int i = 0; i < epicItems.Count; i++)
            {
                epicIds.Add(epicItems[i].Id);
            }

            CollectionAssert.Contains(epicIds, "recursion_deep");
            CollectionAssert.Contains(epicIds, "chain_extend");
        }

        private static void VerifyFloors(GameConfigDatabase db)
        {
            int previousMaxRooms = 0;
            int previousCombatRooms = 0;
            float previousHpScale = 0f;
            float previousDamageScale = 0f;

            for (int floorIndex = 1; floorIndex <= 6; floorIndex++)
            {
                FloorDef floor;
                Assert.IsTrue(db.TryGetFloor(floorIndex, out floor), "缺少层配置: " + floorIndex);
                Assert.AreEqual(floorIndex, floor.FloorIndex);
                Assert.IsFalse(string.IsNullOrEmpty(floor.Name));
                Assert.AreEqual("boss_floor_" + floorIndex, floor.BossId);
                Assert.Greater(floor.MinRooms, 0);
                Assert.GreaterOrEqual(floor.MaxRooms, floor.MinRooms);
                Assert.GreaterOrEqual(floor.MinRooms, floor.MinPathToBoss);
                Assert.Greater(floor.MinPathToBoss, 0);
                Assert.Greater(floor.CombatRoomCount, 0);
                Assert.GreaterOrEqual(floor.BuffRoomCount, 0);
                Assert.GreaterOrEqual(floor.ShopRoomCount, 0);
                Assert.Greater(floor.EnemyHpScale, previousHpScale);
                Assert.Greater(floor.EnemyDamageScale, previousDamageScale);
                Assert.Greater(floor.MaxRooms, previousMaxRooms);
                Assert.Greater(floor.CombatRoomCount, previousCombatRooms);

                previousHpScale = floor.EnemyHpScale;
                previousDamageScale = floor.EnemyDamageScale;
                previousMaxRooms = floor.MaxRooms;
                previousCombatRooms = floor.CombatRoomCount;
            }

            FloorDef missingFloor;
            Assert.IsFalse(db.TryGetFloor(0, out missingFloor));
            Assert.IsFalse(db.TryGetFloor(7, out missingFloor));
        }

        [Test]
        public void LoadFromJson_DuplicateCharacterId_ThrowsInvalidOperationException()
        {
            string characters = "{\"characters\":[" + BuildCharacterJson("dup_char") + "," + BuildCharacterJson("dup_char") + "]}";
            string items = "{\"items\":[" + BuildItemJson("ok_item") + "]}";
            string floors = "{\"floors\":[" + BuildFloorJson(1, "boss_floor_1") + "]}";
            Assert.Throws<InvalidOperationException>(delegate
            {
                ConfigLoader.LoadFromJson(characters, items, floors);
            });
        }

        [Test]
        public void LoadFromJson_DuplicateItemId_ThrowsInvalidOperationException()
        {
            string characters = "{\"characters\":[" + BuildCharacterJson("ok_char") + "]}";
            string items = "{\"items\":[" + BuildItemJson("dup_item") + "," + BuildItemJson("dup_item") + "]}";
            string floors = "{\"floors\":[" + BuildFloorJson(1, "boss_floor_1") + "]}";
            Assert.Throws<InvalidOperationException>(delegate
            {
                ConfigLoader.LoadFromJson(characters, items, floors);
            });
        }

        [Test]
        public void LoadFromJson_DuplicateFloorIndex_ThrowsInvalidOperationException()
        {
            string characters = "{\"characters\":[" + BuildCharacterJson("ok_char") + "]}";
            string items = "{\"items\":[" + BuildItemJson("ok_item") + "]}";
            string floors = "{\"floors\":[" + BuildFloorJson(1, "boss_floor_1") + "," + BuildFloorJson(1, "boss_floor_1") + "]}";
            Assert.Throws<InvalidOperationException>(delegate
            {
                ConfigLoader.LoadFromJson(characters, items, floors);
            });
        }

        [Test]
        public void LoadFromJson_MissingRequiredField_ThrowsFormatException()
        {
            string characters = "{\"characters\":[" + BuildCharacterJson("ok_char") + "]}";
            string items = "{\"items\":[{\"id\":\"broken_item\"}]}";
            string floors = "{\"floors\":[" + BuildFloorJson(1, "boss_floor_1") + "]}";
            Assert.Throws<FormatException>(delegate
            {
                ConfigLoader.LoadFromJson(characters, items, floors);
            });
        }

        [Test]
        public void LoadFromJson_TopLevelArrays_AreSupported()
        {
            string characters = "[" + BuildCharacterJson("solo_char") + "]";
            string items = "[" + BuildItemJson("solo_item") + "]";
            string floors = "[" + BuildFloorJson(1, "boss_floor_1") + "]";
            GameConfigDatabase db = ConfigLoader.LoadFromJson(characters, items, floors);
            Assert.AreEqual(1, db.Characters.Count);
            Assert.AreEqual(1, db.Items.Count);
            Assert.AreEqual(1, db.Floors.Count);
            CharacterDef character;
            Assert.IsTrue(db.TryGetCharacter("solo_char", out character));
            Assert.AreEqual("测试角色", character.Name);
        }

        private static string FindConfigDirectory()
        {
            string dataPath = Application.dataPath;
            string projectRoot = Path.GetDirectoryName(dataPath);
            if (!string.IsNullOrEmpty(projectRoot))
            {
                string candidate = Path.Combine(projectRoot, "Assets", "StreamingAssets", "Config");
                if (Directory.Exists(candidate))
                {
                    return candidate;
                }
            }

            string dir = Directory.GetCurrentDirectory();
            while (!string.IsNullOrEmpty(dir))
            {
                string candidate = Path.Combine(dir, "Assets", "StreamingAssets", "Config");
                if (Directory.Exists(candidate))
                {
                    return candidate;
                }

                DirectoryInfo parent = Directory.GetParent(dir);
                if (parent == null)
                {
                    break;
                }

                dir = parent.FullName;
            }

            Assert.Fail("未找到配置目录: Assets/StreamingAssets/Config");
            return null;
        }

        private static string BuildCharacterJson(string id)
        {
            return "{"
                + "\"id\":\"" + id + "\","
                + "\"name\":\"测试角色\","
                + "\"visualId\":\"test_visual\","
                + "\"attackBehaviorId\":\"test_behavior\","
                + "\"baseAttackTags\":[\"melee\"],"
                + "\"characterTags\":[\"melee\"],"
                + "\"baseStats\":{"
                + "\"maxHp\":100,"
                + "\"moveSpeed\":5,"
                + "\"attackDamage\":10,"
                + "\"attackSpeed\":1,"
                + "\"critChance\":0.05,"
                + "\"critMultiplier\":1.5,"
                + "\"range\":3,"
                + "\"projectileSpeed\":10"
                + "}"
                + "}";
        }

        private static string BuildItemJson(string id)
        {
            return "{"
                + "\"id\":\"" + id + "\","
                + "\"kind\":\"part\","
                + "\"subkind\":\"effect\","
                + "\"pool\":\"part\","
                + "\"name\":\"测试条目\","
                + "\"rarity\":1,"
                + "\"weight\":1.0,"
                + "\"decay\":0.4,"
                + "\"exhaust\":false,"
                + "\"repeatable\":true,"
                + "\"tags\":[],"
                + "\"appTags\":[],"
                + "\"selector\":\"S_self\","
                + "\"icdMult\":1.0,"
                + "\"baseIcd\":null,"
                + "\"iconId\":\"\","
                + "\"description\":\"测试描述\","
                + "\"params\":{}"
                + "}";
        }

        private static string BuildFloorJson(int floorIndex, string bossId)
        {
            return "{"
                + "\"floorIndex\":" + floorIndex + ","
                + "\"name\":\"测试层\","
                + "\"minRooms\":4,"
                + "\"maxRooms\":6,"
                + "\"minPathToBoss\":3,"
                + "\"combatRoomCount\":3,"
                + "\"buffRoomCount\":1,"
                + "\"shopRoomCount\":1,"
                + "\"enemyHpScale\":1.0,"
                + "\"enemyDamageScale\":1.0,"
                + "\"bossId\":\"" + bossId + "\""
                + "}";
        }
    }
}
