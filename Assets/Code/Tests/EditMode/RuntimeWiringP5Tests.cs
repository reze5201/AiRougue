using System.Collections.Generic;
using System.Reflection;
using AiRougue.Core.Dungeon;
using AiRougue.Runtime.Assets;
using AiRougue.Runtime.Combat.Player;
using AiRougue.Runtime.Dungeon;
using NUnit.Framework;
using UnityEngine;

namespace AiRougue.Tests.EditMode
{
    /// <summary>
    /// P5 Runtime 接线测试：验证攻击行为注册表（3 职业 + 10 形态）、
    /// AssetCatalog 主题/通用 Prefab 映射约定、楼层坐标间距与美术清单 ID。
    /// </summary>
    [TestFixture]
    public class RuntimeWiringP5Tests
    {
        private AssetCatalog _catalog;
        private List<Object> _objectsToDestroy;

        [SetUp]
        public void SetUp()
        {
            _catalog = ScriptableObject.CreateInstance<AssetCatalog>();
            _objectsToDestroy = new List<Object>();
        }

        [TearDown]
        public void TearDown()
        {
            if (_catalog != null)
            {
                Object.DestroyImmediate(_catalog);
                _catalog = null;
            }

            if (_objectsToDestroy != null)
            {
                for (int i = _objectsToDestroy.Count - 1; i >= 0; i--)
                {
                    if (_objectsToDestroy[i] != null)
                    {
                        Object.DestroyImmediate(_objectsToDestroy[i]);
                    }
                }

                _objectsToDestroy.Clear();
            }

            PlaceholderVisualFactory.ClearCache();
        }

        // ==================== 1. 攻击行为注册表 ====================

        [Test]
        public void AttackBehaviorRegistry_CreateDefault_Contains3CharactersAndAll10Forms()
        {
            AttackBehaviorRegistry registry = AttackBehaviorRegistry.CreateDefault();
            Assert.IsNotNull(registry);

            string[] expectedIds = new string[]
            {
                // 3 职业普攻
                "melee_slash",
                "archer_shot",
                "mage_orb",
                // 全部 10 种攻击形态 form_*
                "form_melee_throw",
                "form_boomerang",
                "form_spell_sword",
                "form_beam",
                "form_laser",
                "form_missile",
                "form_shotgun",
                "form_chain_lightning",
                "form_summon_attack",
                "form_orbital"
            };

            Assert.AreEqual(13, expectedIds.Length, "期望 3 职业 + 10 形态共 13 个行为");

            HashSet<IAttackBehavior> seen = new HashSet<IAttackBehavior>();
            for (int i = 0; i < expectedIds.Length; i++)
            {
                string id = expectedIds[i];
                IAttackBehavior behavior;
                Assert.IsTrue(registry.TryGet(id, out behavior), "默认注册表缺少行为: " + id);
                Assert.IsNotNull(behavior, "行为实例为空: " + id);
                Assert.AreEqual(id, behavior.BehaviorId, "BehaviorId 与注册键不一致: " + id);
                Assert.IsTrue(seen.Add(behavior), "行为实例重复注册: " + id);
            }

            Assert.AreEqual(13, seen.Count);

            IAttackBehavior missing;
            Assert.IsFalse(registry.TryGet("form_not_exists", out missing));
            Assert.IsNull(missing);
            Assert.IsFalse(registry.TryGet("   ", out missing));
            Assert.IsNull(missing);

            // 注册表查找会 Trim 首尾空白
            IAttackBehavior trimmed;
            Assert.IsTrue(registry.TryGet("  form_orbital  ", out trimmed));
            Assert.AreEqual("form_orbital", trimmed.BehaviorId);
        }

        // ==================== 2. AssetCatalog Prefab 映射 ====================

        [Test]
        public void AssetCatalog_PrefabSlots_ResolveManifestIdsAndUseExactKeyLookup()
        {
            string[] basePrefabIds = new string[]
            {
                "room_start",
                "room_combat",
                "room_buff",
                "room_shop",
                "room_boss",
                "corridor_ns",
                "corridor_ew",
                "door_barrier",
                "prop_buff_altar",
                "prop_shop_kiosk",
                "prop_portal",
                "prop_chest",
                "prop_boss_chest",
                "prop_potion"
            };

            for (int i = 0; i < basePrefabIds.Length; i++)
            {
                string id = basePrefabIds[i];
                GameObject prefab = CreatePrefabObject("Prefab_" + id);
                _catalog.SetPrefab(id, prefab);

                GameObject found;
                Assert.IsTrue(_catalog.TryGetPrefab(id, out found), "AssetCatalog 未映射 Prefab ID: " + id);
                Assert.AreSame(prefab, found, "Prefab 映射返回了错误对象: " + id);
            }

            // 按层覆写 ID 独立登记
            GameObject floorOverride = CreatePrefabObject("Prefab_floor_2_room_combat");
            _catalog.SetPrefab("floor_2_room_combat", floorOverride);

            GameObject hit;
            Assert.IsTrue(_catalog.TryGetPrefab("floor_2_room_combat", out hit));
            Assert.AreSame(floorOverride, hit);

            // 未配置的层主题 ID 不自动别名，由 FloorRuntimeBuilder 回退到基础 room_combat
            Assert.IsFalse(_catalog.TryGetPrefab("floor_3_room_combat", out hit));
            Assert.IsNull(hit);
            Assert.IsTrue(_catalog.TryGetPrefab("room_combat", out hit));

            // 清除按层覆写后精确 ID 失效，基础通用 ID 仍可用
            _catalog.SetPrefab("floor_2_room_combat", null);
            Assert.IsFalse(_catalog.TryGetPrefab("floor_2_room_combat", out hit));
            Assert.IsTrue(_catalog.TryGetPrefab("room_combat", out hit));

            // 宝箱与 Boss 药剂基础槽位
            GameObject chest;
            Assert.IsTrue(_catalog.TryGetPrefab("prop_chest", out chest), "缺少 prop_chest 映射");
            Assert.IsNotNull(chest);
            GameObject potion;
            Assert.IsTrue(_catalog.TryGetPrefab("prop_potion", out potion), "缺少 prop_potion 映射");
            Assert.IsNotNull(potion);
            GameObject bossChest;
            Assert.IsTrue(_catalog.TryGetPrefab("prop_boss_chest", out bossChest), "缺少 prop_boss_chest 映射");
            Assert.IsNotNull(bossChest);

            // NormalizeId 会 Trim 首尾空白，但 ID 大小写敏感
            Assert.IsTrue(_catalog.TryGetPrefab("  prop_potion  ", out hit));
            Assert.IsFalse(_catalog.TryGetPrefab("PROP_POTION", out hit));
        }

        // ==================== 3. FloorRuntimeBuilder 主题 Prefab 约定 ====================

        [Test]
        public void FloorRuntimeBuilder_ThemedPrefabResolver_PrefersFloorOverrideThenGeneric()
        {
            MethodInfo resolveMethod = typeof(FloorRuntimeBuilder).GetMethod(
                "TryResolveThemedPrefab",
                BindingFlags.NonPublic | BindingFlags.Static);
            MethodInfo roomKeyMethod = typeof(FloorRuntimeBuilder).GetMethod(
                "GetRoomTypeKey",
                BindingFlags.NonPublic | BindingFlags.Static);

            Assert.IsNotNull(resolveMethod, "未找到 FloorRuntimeBuilder.TryResolveThemedPrefab");
            Assert.IsNotNull(roomKeyMethod, "未找到 FloorRuntimeBuilder.GetRoomTypeKey");

            // 房间类型键必须与清单中的 room_{key} 模板 ID 一致
            Assert.AreEqual("start", (string)roomKeyMethod.Invoke(null, new object[] { RoomType.Start }));
            Assert.AreEqual("combat", (string)roomKeyMethod.Invoke(null, new object[] { RoomType.Combat }));
            Assert.AreEqual("buff", (string)roomKeyMethod.Invoke(null, new object[] { RoomType.BuffReward }));
            Assert.AreEqual("shop", (string)roomKeyMethod.Invoke(null, new object[] { RoomType.Shop }));
            Assert.AreEqual("boss", (string)roomKeyMethod.Invoke(null, new object[] { RoomType.Boss }));

            string[] themedBaseIds = new string[]
            {
                "room_start",
                "room_combat",
                "room_buff",
                "room_shop",
                "room_boss",
                "corridor_ns",
                "corridor_ew",
                "door_barrier",
                "prop_buff_altar",
                "prop_shop_kiosk",
                "prop_portal"
            };

            for (int i = 0; i < themedBaseIds.Length; i++)
            {
                string baseId = themedBaseIds[i];
                GameObject genericPrefab = CreatePrefabObject("Generic_" + baseId);
                GameObject themedPrefab = CreatePrefabObject("Floor2_" + baseId);
                _catalog.SetPrefab(baseId, genericPrefab);
                _catalog.SetPrefab("floor_2_" + baseId, themedPrefab);

                // floor_2 优先命中按层主题 Prefab
                GameObject resolved = InvokeResolveThemedPrefab(resolveMethod, _catalog, 2, baseId);
                Assert.AreSame(themedPrefab, resolved, "floor_2_" + baseId + " 未优先命中按层主题 Prefab");

                // 其他楼层无覆写时回退基础通用 Prefab
                GameObject fallback = InvokeResolveThemedPrefab(resolveMethod, _catalog, 3, baseId);
                Assert.AreSame(genericPrefab, fallback, baseId + " 未正确回退到通用 Prefab");

                // 清除第 2 层覆写后回退通用 Prefab
                _catalog.SetPrefab("floor_2_" + baseId, null);
                GameObject afterClear = InvokeResolveThemedPrefab(resolveMethod, _catalog, 2, baseId);
                Assert.AreSame(genericPrefab, afterClear, "清除 floor_2_" + baseId + " 后未回退通用 Prefab");
            }

            // 清除通用 ID 后主题与通用都未配置时返回 null，由调用方生成灰盒
            _catalog.SetPrefab("room_boss", null);
            GameObject none = InvokeResolveThemedPrefab(resolveMethod, _catalog, 2, "room_boss");
            Assert.IsNull(none);

            // catalog 为 null 时安全返回 null
            GameObject nullCatalogResult = InvokeResolveThemedPrefab(resolveMethod, null, 2, "room_combat");
            Assert.IsNull(nullCatalogResult);
        }

        // ==================== 4. 美术清单 Sprite ID 回退 ====================

        [Test]
        public void AssetCatalog_ManifestSpriteIds_FallbackToStandingAndIconPlaceholders()
        {
            string[] visualIds = new string[]
            {
                "char_melee",
                "char_archer",
                "char_mage",
                "enemy_melee",
                "enemy_ranged",
                "boss_floor_1",
                "boss_floor_2",
                "boss_floor_3",
                "boss_floor_4",
                "boss_floor_5",
                "boss_floor_6",
                "familiar_main",
                "familiar_micro"
            };

            for (int i = 0; i < visualIds.Length; i++)
            {
                string id = visualIds[i];
                Assert.IsFalse(_catalog.HasVisualSprite(id), "空 Catalog 不应命中已配置图表: " + id);

                Sprite sprite = _catalog.GetVisualSprite(id);
                Assert.IsNotNull(sprite, "视觉 ID 未回退占位图: " + id);
                Assert.AreEqual(32f, sprite.pixelsPerUnit, 0.0001f, "占位图 PPU 应为 32: " + id);
                Assert.AreEqual(0f, sprite.bounds.min.y, 0.0001f, "站立纸片人 Pivot 应为底部 (0.5, 0): " + id);
            }

            string[] iconIds = new string[]
            {
                "icon_T_hit",
                "icon_form_orbital"
            };

            for (int i = 0; i < iconIds.Length; i++)
            {
                string id = iconIds[i];
                Sprite icon = _catalog.GetIconSprite(id);
                Assert.IsNotNull(icon, "图标 ID 未回退占位图: " + id);
                Assert.AreEqual(-0.5f, icon.bounds.min.y, 0.0001f, "图标 Pivot 应为中心 (0.5, 0.5): " + id);
            }

            // 配置真实 Sprite 后优先生效
            Sprite configured = CreateDummySprite("ConfiguredCharMelee");
            _catalog.SetVisualSprite("char_melee", configured);
            Assert.IsTrue(_catalog.HasVisualSprite("char_melee"));
            Assert.AreSame(configured, _catalog.GetVisualSprite("char_melee", false));
        }

        // ==================== 5. FloorRuntimeBuilder.GridToWorld 间距 ====================

        [Test]
        public void FloorRuntimeBuilder_GridToWorld_MatchesRoomAndCorridorSpacing()
        {
            Assert.AreEqual(16f, FloorRuntimeBuilder.RoomWidth, 0.0001f);
            Assert.AreEqual(14f, FloorRuntimeBuilder.RoomDepth, 0.0001f);
            Assert.AreEqual(24f, FloorRuntimeBuilder.GridSpacingX, 0.0001f);
            Assert.AreEqual(22f, FloorRuntimeBuilder.GridSpacingZ, 0.0001f);
            Assert.AreEqual(6f, FloorRuntimeBuilder.DoorWidth, 0.0001f);

            // 房间之间的走廊净长均为 8，对应 corridor_ew (8×6) 与 corridor_ns (6×8)
            Assert.AreEqual(8f, FloorRuntimeBuilder.GridSpacingX - FloorRuntimeBuilder.RoomWidth, 0.0001f);
            Assert.AreEqual(8f, FloorRuntimeBuilder.GridSpacingZ - FloorRuntimeBuilder.RoomDepth, 0.0001f);

            Vector3 origin = FloorRuntimeBuilder.GridToWorld(new GridCoord(0, 0));
            Assert.AreEqual(0f, origin.x, 0.0001f);
            Assert.AreEqual(0f, origin.y, 0.0001f);
            Assert.AreEqual(0f, origin.z, 0.0001f);

            Vector3 east = FloorRuntimeBuilder.GridToWorld(new GridCoord(1, 0));
            Assert.AreEqual(FloorRuntimeBuilder.GridSpacingX, east.x, 0.0001f);
            Assert.AreEqual(0f, east.y, 0.0001f);
            Assert.AreEqual(0f, east.z, 0.0001f);

            Vector3 north = FloorRuntimeBuilder.GridToWorld(new GridCoord(0, 1));
            Assert.AreEqual(0f, north.x, 0.0001f);
            Assert.AreEqual(0f, north.y, 0.0001f);
            Assert.AreEqual(FloorRuntimeBuilder.GridSpacingZ, north.z, 0.0001f);

            Vector3 far = FloorRuntimeBuilder.GridToWorld(new GridCoord(-2, 3));
            Assert.AreEqual(-48f, far.x, 0.0001f);
            Assert.AreEqual(0f, far.y, 0.0001f);
            Assert.AreEqual(66f, far.z, 0.0001f);

            // 相邻格中心差即网格间距，房间不重叠且走廊宽 6 对齐门口
            Vector3 deltaX = east - origin;
            Vector3 deltaZ = north - origin;
            Assert.AreEqual(FloorRuntimeBuilder.GridSpacingX, deltaX.magnitude, 0.0001f);
            Assert.AreEqual(FloorRuntimeBuilder.GridSpacingZ, deltaZ.magnitude, 0.0001f);
            Assert.Greater(FloorRuntimeBuilder.GridSpacingX, FloorRuntimeBuilder.RoomWidth);
            Assert.Greater(FloorRuntimeBuilder.GridSpacingZ, FloorRuntimeBuilder.RoomDepth);
            Assert.Greater(FloorRuntimeBuilder.DoorWidth, 0f);
        }

        private GameObject CreatePrefabObject(string name)
        {
            GameObject go = new GameObject(name);
            _objectsToDestroy.Add(go);
            return go;
        }

        private Sprite CreateDummySprite(string name)
        {
            Texture2D texture = new Texture2D(4, 4, TextureFormat.RGBA32, false);
            texture.name = name + "_Texture";
            _objectsToDestroy.Add(texture);

            Sprite sprite = Sprite.Create(texture, new Rect(0f, 0f, 4f, 4f), new Vector2(0.5f, 0.5f), 4f);
            sprite.name = name;
            _objectsToDestroy.Add(sprite);
            return sprite;
        }

        private static GameObject InvokeResolveThemedPrefab(
            MethodInfo resolveMethod,
            AssetCatalog catalog,
            int floorIndex,
            string baseId)
        {
            object result = resolveMethod.Invoke(null, new object[] { catalog, floorIndex, baseId });
            return result as GameObject;
        }
    }
}
