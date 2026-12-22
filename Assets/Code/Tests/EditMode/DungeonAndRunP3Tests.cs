using System;
using System.Collections.Generic;
using System.IO;
using AiRougue.Core.Buff.Engine;
using AiRougue.Core.Data;
using AiRougue.Core.Dungeon;
using AiRougue.Core.Run;
using AiRougue.Core.Stats;
using NUnit.Framework;
using UnityEngine;

namespace AiRougue.Tests.EditMode
{
    [TestFixture]
    public class DungeonAndRunP3Tests
    {
        private GameConfigDatabase db;

        [SetUp]
        public void SetUp()
        {
            db = ConfigLoader.LoadFromDirectory(FindConfigDirectory());
        }

        // ==================== DungeonGenerator / FloorMap ====================

        [Test]
        public void DungeonGenerator_AllFloorsAndSeeds_GenerateConnectedMapsWithExactSpecialRooms()
        {
            DungeonGenerator generator = new DungeonGenerator();

            for (int floorIndex = 1; floorIndex <= 6; floorIndex++)
            {
                FloorDef floorDef;
                Assert.IsTrue(db.TryGetFloor(floorIndex, out floorDef), "缺少层配置: " + floorIndex);

                for (int seedOffset = 0; seedOffset < 10; seedOffset++)
                {
                    int seed = floorIndex * 1000 + seedOffset * 37 + 11;
                    string context = string.Format("floor={0} seed={1}", floorIndex, seed);
                    FloorMap map = generator.Generate(floorDef, seed);
                    Assert.IsNotNull(map, context);
                    Assert.IsNotNull(map.StartRoom, context + " StartRoom 为空");
                    Assert.IsNotNull(map.BossRoom, context + " BossRoom 为空");
                    Assert.AreEqual(RoomType.Start, map.StartRoom.Type, context);
                    Assert.AreEqual(RoomType.Boss, map.BossRoom.Type, context);
                    Assert.AreNotSame(map.StartRoom, map.BossRoom, context);
                    Assert.IsTrue(map.StartRoom.Visited, context + " 起点应初始已访问");
                    Assert.IsTrue(map.StartRoom.Revealed, context + " 起点应初始已揭露");

                    int minRooms = Math.Max(floorDef.MinRooms, 2 + Math.Max(0, floorDef.BuffRoomCount)
                        + Math.Max(0, floorDef.ShopRoomCount) + Math.Max(1, floorDef.CombatRoomCount));
                    Assert.GreaterOrEqual(map.Rooms.Count, minRooms, context + " 房间数低于保底");
                    Assert.LessOrEqual(map.Rooms.Count, floorDef.MaxRooms, context + " 房间数超过上限");

                    HashSet<int> roomIds = new HashSet<int>();
                    HashSet<GridCoord> roomCoords = new HashSet<GridCoord>();
                    int shopCount = 0;
                    int buffCount = 0;
                    int bossCount = 0;
                    int startCount = 0;

                    for (int i = 0; i < map.Rooms.Count; i++)
                    {
                        RoomNode room = map.Rooms[i];
                        Assert.IsNotNull(room, context);
                        Assert.IsTrue(roomIds.Add(room.RoomId), context + " 重复 RoomId: " + room.RoomId);
                        Assert.IsTrue(roomCoords.Add(room.Coord), context + " 重复坐标: " + room.Coord);

                        switch (room.Type)
                        {
                            case RoomType.Start: startCount++; break;
                            case RoomType.Shop: shopCount++; break;
                            case RoomType.BuffReward: buffCount++; break;
                            case RoomType.Boss: bossCount++; break;
                        }

                        for (int c = 0; c < room.Connections.Count; c++)
                        {
                            CardinalDirection dir = room.Connections[c];
                            RoomNode neighbor;
                            Assert.IsTrue(map.TryGetRoom(room.Coord.Step(dir), out neighbor),
                                context + " 连边指向不存在的房间: " + room.Coord + " " + dir);
                            Assert.IsTrue(neighbor.HasConnection(GridCoord.Opposite(dir)),
                                context + " 连边不是双向的: " + room.Coord + " <-> " + neighbor.Coord);
                        }
                    }

                    Assert.AreEqual(1, startCount, context);
                    Assert.AreEqual(1, bossCount, context);
                    Assert.AreEqual(floorDef.ShopRoomCount, shopCount, context + " 商店房数量不符");
                    Assert.AreEqual(floorDef.BuffRoomCount, buffCount, context + " Buff 房数量不符");

                    HashSet<int> reached = new HashSet<int>();
                    Queue<RoomNode> queue = new Queue<RoomNode>();
                    reached.Add(map.StartRoom.RoomId);
                    queue.Enqueue(map.StartRoom);
                    while (queue.Count > 0)
                    {
                        RoomNode current = queue.Dequeue();
                        for (int c = 0; c < current.Connections.Count; c++)
                        {
                            RoomNode next;
                            if (!map.TryGetRoom(current.Coord.Step(current.Connections[c]), out next))
                            {
                                continue;
                            }

                            if (reached.Add(next.RoomId))
                            {
                                queue.Enqueue(next);
                            }
                        }
                    }

                    Assert.AreEqual(map.Rooms.Count, reached.Count,
                        context + " 存在从起点不可达的房间（地图未 100% 连通）");
                }
            }
        }

        [Test]
        public void DungeonGenerator_SameSeed_ProducesIdenticalTopology()
        {
            FloorDef floorDef;
            Assert.IsTrue(db.TryGetFloor(3, out floorDef));

            DungeonGenerator generatorA = new DungeonGenerator();
            DungeonGenerator generatorB = new DungeonGenerator();
            const int seed = 20261222;
            FloorMap mapA = generatorA.Generate(floorDef, seed);
            FloorMap mapB = generatorB.Generate(floorDef, seed);

            Assert.AreEqual(mapA.Rooms.Count, mapB.Rooms.Count);
            Assert.AreEqual(mapA.Seed, mapB.Seed);
            Assert.AreEqual(mapA.StartRoom.RoomId, mapB.StartRoom.RoomId);
            Assert.AreEqual(mapA.BossRoom.RoomId, mapB.BossRoom.RoomId);

            for (int i = 0; i < mapA.Rooms.Count; i++)
            {
                RoomNode a = mapA.Rooms[i];
                RoomNode b = mapB.Rooms[i];
                Assert.AreEqual(a.RoomId, b.RoomId);
                Assert.AreEqual(a.Coord, b.Coord);
                Assert.AreEqual(a.Type, b.Type);
                Assert.AreEqual(a.DistanceFromStart, b.DistanceFromStart);
                Assert.AreEqual(a.Visited, b.Visited);
                Assert.AreEqual(a.Revealed, b.Revealed);
                Assert.AreEqual(a.Cleared, b.Cleared);
                Assert.AreEqual(a.RewardClaimed, b.RewardClaimed);
                Assert.AreEqual(a.Connections.Count, b.Connections.Count);
                for (int c = 0; c < a.Connections.Count; c++)
                {
                    Assert.AreEqual(a.Connections[c], b.Connections[c]);
                }
            }
        }

        [Test]
        public void DungeonGenerator_NullFloorDef_ThrowsArgumentNullException()
        {
            DungeonGenerator generator = new DungeonGenerator();
            Assert.Throws<ArgumentNullException>(delegate { generator.Generate(null, 1); });
        }

        [Test]
        public void FloorMap_MarkRoomVisited_MarksCurrentAndRevealsAdjacentRooms()
        {
            FloorDef floorDef = new FloorDef
            {
                FloorIndex = 1,
                Name = "测试层",
                MinRooms = 4,
                MaxRooms = 4,
                MinPathToBoss = 2,
                CombatRoomCount = 2,
                BuffRoomCount = 0,
                ShopRoomCount = 0,
                EnemyHpScale = 1f,
                EnemyDamageScale = 1f,
                BossId = "boss_test"
            };

            FloorMap map = new FloorMap(floorDef, 7);
            RoomNode start = new RoomNode
            {
                RoomId = 1,
                Coord = new GridCoord(0, 0),
                Type = RoomType.Start
            };
            RoomNode east1 = new RoomNode
            {
                RoomId = 2,
                Coord = new GridCoord(1, 0),
                Type = RoomType.Combat
            };
            RoomNode east2 = new RoomNode
            {
                RoomId = 3,
                Coord = new GridCoord(2, 0),
                Type = RoomType.Combat
            };
            RoomNode north1 = new RoomNode
            {
                RoomId = 4,
                Coord = new GridCoord(0, 1),
                Type = RoomType.Combat
            };

            start.AddConnection(CardinalDirection.East);
            east1.AddConnection(CardinalDirection.West);
            east1.AddConnection(CardinalDirection.East);
            east2.AddConnection(CardinalDirection.West);
            start.AddConnection(CardinalDirection.North);
            north1.AddConnection(CardinalDirection.South);

            map.AddRoom(start);
            map.AddRoom(east1);
            map.AddRoom(east2);
            map.AddRoom(north1);

            Assert.IsFalse(east1.Visited);
            Assert.IsFalse(east1.Revealed);
            Assert.IsFalse(east2.Revealed);
            Assert.IsFalse(north1.Revealed);

            map.MarkRoomVisited(east1.RoomId);

            Assert.IsTrue(east1.Visited);
            Assert.IsTrue(east1.Revealed);
            // 邻接房被揭露但不算已访问
            Assert.IsTrue(start.Revealed);
            Assert.IsFalse(start.Visited);
            Assert.IsTrue(east2.Revealed);
            Assert.IsFalse(east2.Visited);
            // 仅与起点相邻、与当前房不邻接的房间保持迷雾
            Assert.IsFalse(north1.Revealed);
            Assert.IsFalse(north1.Visited);

            // 不存在的 RoomId 不应修改地图状态
            map.MarkRoomVisited(9999);
            Assert.IsFalse(east2.Visited);
            Assert.IsFalse(north1.Revealed);

            // 再从起点进入：只揭露起点自身与它的直接邻接房，不越级揭露 east2
            FloorMap secondMap = new FloorMap(floorDef, 8);
            RoomNode s = new RoomNode { RoomId = 10, Coord = new GridCoord(0, 0), Type = RoomType.Start };
            RoomNode a = new RoomNode { RoomId = 11, Coord = new GridCoord(1, 0), Type = RoomType.Combat };
            RoomNode b = new RoomNode { RoomId = 12, Coord = new GridCoord(2, 0), Type = RoomType.Combat };
            RoomNode c = new RoomNode { RoomId = 13, Coord = new GridCoord(0, 1), Type = RoomType.Combat };
            s.AddConnection(CardinalDirection.East);
            s.AddConnection(CardinalDirection.North);
            a.AddConnection(CardinalDirection.West);
            a.AddConnection(CardinalDirection.East);
            b.AddConnection(CardinalDirection.West);
            c.AddConnection(CardinalDirection.South);
            secondMap.AddRoom(s);
            secondMap.AddRoom(a);
            secondMap.AddRoom(b);
            secondMap.AddRoom(c);

            secondMap.MarkRoomVisited(s.RoomId);
            Assert.IsTrue(s.Visited);
            Assert.IsTrue(s.Revealed);
            Assert.IsTrue(a.Revealed);
            Assert.IsFalse(a.Visited);
            Assert.IsTrue(c.Revealed);
            Assert.IsFalse(c.Visited);
            Assert.IsFalse(b.Revealed);
            Assert.IsFalse(b.Visited);

            secondMap.MarkRoomVisited(9999);
            Assert.IsTrue(c.Revealed);
            Assert.IsFalse(c.Visited);
            Assert.IsFalse(b.Revealed);
            Assert.IsFalse(b.Visited);
        }

        // ==================== ShopReforgeService ====================

        [Test]
        public void ShopReforge_CommonAndRare_ProducesEpicChoicesAndConsumesMaterials()
        {
            ItemDef commonItem = RequireItem("T_hit");
            ItemDef rareItem = RequireItem("form_missile");
            ItemDef keepItem = RequireItem("damage_up");
            Assert.AreEqual(Rarity.Common, commonItem.Rarity);
            Assert.AreEqual(Rarity.Rare, rareItem.Rarity);

            BuffEngine engine = CreateEngine("char_archer", 4242);
            OwnedItemRecord recA = engine.AcquireItem(commonItem);
            OwnedItemRecord recB = engine.AcquireItem(rareItem);
            OwnedItemRecord keep = engine.AcquireItem(keepItem);

            int floorIndex = 1;
            ShopReforgeService service = new ShopReforgeService();
            int expectedCost = service.ComputeReforgeCost(recA.Def.Rarity, recB.Def.Rarity, floorIndex);
            Assert.AreEqual(70, expectedCost);
            int gold = 200;

            ReforgeResult result = service.TryReforge(engine, ref gold, recA.RecordId, recB.RecordId, floorIndex);

            Assert.IsTrue(result.Success);
            Assert.AreEqual(ReforgeError.None, result.Error);
            Assert.AreEqual(Rarity.Epic, result.TargetRarity);
            Assert.AreEqual(expectedCost, result.GoldSpent);
            Assert.AreEqual(200 - expectedCost, gold);
            Assert.AreEqual(3, result.Choices.Count);
            Assert.IsFalse(result.Choices.Contains(null));

            HashSet<string> choiceIds = new HashSet<string>();
            for (int i = 0; i < result.Choices.Count; i++)
            {
                Assert.IsNotNull(result.Choices[i]);
                Assert.IsTrue(choiceIds.Add(result.Choices[i].Id), "重铸三选一出现重复条目: " + result.Choices[i].Id);
            }

            Assert.AreEqual(1, engine.OwnedRecords.Count);
            Assert.AreEqual(keep.RecordId, engine.OwnedRecords[0].RecordId);
            Assert.IsFalse(ContainsRecord(engine, recA.RecordId));
            Assert.IsFalse(ContainsRecord(engine, recB.RecordId));
        }

        [Test]
        public void ShopReforge_InsufficientGold_LeavesGoldAndRecordsUnchanged()
        {
            BuffEngine engine = CreateEngine("char_archer", 99);
            OwnedItemRecord recA = engine.AcquireItem(RequireItem("T_hit"));
            OwnedItemRecord recB = engine.AcquireItem(RequireItem("form_missile"));
            ShopReforgeService service = new ShopReforgeService();
            int cost = service.ComputeReforgeCost(recA.Def.Rarity, recB.Def.Rarity, 1);
            int gold = cost - 1;
            int beforeGold = gold;

            ReforgeResult result = service.TryReforge(engine, ref gold, recA.RecordId, recB.RecordId, 1);

            Assert.IsFalse(result.Success);
            Assert.AreEqual(ReforgeError.InsufficientGold, result.Error);
            Assert.AreEqual(beforeGold, gold, "金币不足时不应扣除金币");
            Assert.AreEqual(0, result.Choices.Count);
            Assert.AreEqual(2, engine.OwnedRecords.Count, "金币不足时不应删除原料");
            Assert.IsTrue(ContainsRecord(engine, recA.RecordId));
            Assert.IsTrue(ContainsRecord(engine, recB.RecordId));
        }

        [Test]
        public void ShopReforge_SameRecordTwice_ReturnsNeedTwoDistinctItems()
        {
            BuffEngine engine = CreateEngine("char_archer", 100);
            OwnedItemRecord recA = engine.AcquireItem(RequireItem("T_hit"));
            ShopReforgeService service = new ShopReforgeService();
            int gold = 999;

            ReforgeResult sameIdResult = service.TryReforge(engine, ref gold, recA.RecordId, recA.RecordId, 1);
            Assert.IsFalse(sameIdResult.Success);
            Assert.AreEqual(ReforgeError.NeedTwoDistinctItems, sameIdResult.Error);
            Assert.AreEqual(999, gold);
            Assert.AreEqual(1, engine.OwnedRecords.Count);

            ReforgeResult emptyIdResult = service.TryReforge(engine, ref gold, recA.RecordId, string.Empty, 1);
            Assert.IsFalse(emptyIdResult.Success);
            Assert.AreEqual(ReforgeError.NeedTwoDistinctItems, emptyIdResult.Error);
            Assert.AreEqual(999, gold);
            Assert.AreEqual(1, engine.OwnedRecords.Count);
        }

        [Test]
        public void ShopReforge_MissingRecord_ReturnsItemNotFound()
        {
            BuffEngine engine = CreateEngine("char_archer", 101);
            OwnedItemRecord recA = engine.AcquireItem(RequireItem("T_hit"));
            ShopReforgeService service = new ShopReforgeService();
            int gold = 999;

            ReforgeResult result = service.TryReforge(engine, ref gold, recA.RecordId, "rec#does_not_exist", 1);

            Assert.IsFalse(result.Success);
            Assert.AreEqual(ReforgeError.ItemNotFound, result.Error);
            Assert.AreEqual(999, gold);
            Assert.AreEqual(1, engine.OwnedRecords.Count);
            Assert.IsTrue(ContainsRecord(engine, recA.RecordId));
        }

        [Test]
        public void ShopReforge_NullEngine_ReturnsItemNotFound()
        {
            ShopReforgeService service = new ShopReforgeService();
            int gold = 500;

            ReforgeResult result = service.TryReforge(null, ref gold, "rec#1", "rec#2", 1);

            Assert.IsFalse(result.Success);
            Assert.AreEqual(ReforgeError.ItemNotFound, result.Error);
            Assert.AreEqual(500, gold);
        }

        [Test]
        public void ShopReforge_ComputeReforgeCost_MatchesRarityAndFloorFormula()
        {
            ShopReforgeService service = new ShopReforgeService();

            Assert.AreEqual(40, service.ComputeReforgeCost(Rarity.Common, Rarity.Common, 1));
            Assert.AreEqual(70, service.ComputeReforgeCost(Rarity.Common, Rarity.Rare, 1));
            Assert.AreEqual(80, service.ComputeReforgeCost(Rarity.Rare, Rarity.Uncommon, 3));
            Assert.AreEqual(110, service.ComputeReforgeCost(Rarity.Epic, Rarity.Epic, 6));
            // 第 1 层以下不额外加价
            Assert.AreEqual(40, service.ComputeReforgeCost(Rarity.Common, Rarity.Common, 0));
        }

        // ==================== RunSession ====================

        [Test]
        public void RunSession_StartBuyAndAdvanceThroughSixFloors_EndsInVictory()
        {
            RunSession session = new RunSession(db);
            session.StartRun("char_archer", 20261222, null, 400);

            Assert.AreEqual(RunStatus.Playing, session.Status);
            Assert.IsNotNull(session.SelectedCharacter);
            Assert.AreEqual("char_archer", session.SelectedCharacter.Id);
            Assert.AreEqual(1, session.CurrentFloorIndex);
            Assert.AreEqual(6, session.MaxFloorIndex);
            Assert.IsNotNull(session.CurrentFloorMap);
            Assert.AreEqual(1, session.CurrentFloorMap.FloorDef.FloorIndex);
            Assert.AreEqual(400, session.Gold);

            RoomNode shopRoom = null;
            for (int i = 0; i < session.CurrentFloorMap.Rooms.Count; i++)
            {
                if (session.CurrentFloorMap.Rooms[i].Type == RoomType.Shop)
                {
                    shopRoom = session.CurrentFloorMap.Rooms[i];
                    break;
                }
            }
            Assert.IsNotNull(shopRoom, "第 1 层应包含商店房");

            ShopInventory inventory = session.GetOrCreateShopInventory(shopRoom.RoomId);
            Assert.IsNotNull(inventory);
            Assert.GreaterOrEqual(inventory.Offers.Count, 3);

            ShopOffer healOffer = null;
            ShopOffer hpStatOffer = null;
            for (int i = 0; i < inventory.Offers.Count; i++)
            {
                ShopOffer offer = inventory.Offers[i];
                if (offer.Kind == ShopOfferKind.HealPotion && healOffer == null)
                {
                    healOffer = offer;
                }
                else if (offer.Kind == ShopOfferKind.StatBoost && offer.StatType == StatType.MaxHp && hpStatOffer == null)
                {
                    hpStatOffer = offer;
                }
            }
            Assert.IsNotNull(healOffer, "商店应包含回复药水");
            Assert.IsNotNull(hpStatOffer, "商店应包含最大生命属性加成商品");

            float maxHpBefore = session.BuffEngine.Stats.GetFinal(StatType.MaxHp);
            int goldBefore = session.Gold;
            ItemAcquireOptions options = new ItemAcquireOptions();
            ShopOffer purchased;

            Assert.IsTrue(session.TryPurchaseOffer(inventory, healOffer.OfferId, options, out purchased));
            Assert.AreSame(healOffer, purchased);
            Assert.IsTrue(healOffer.Purchased);
            Assert.AreEqual(goldBefore - healOffer.Price, session.Gold);

            Assert.IsTrue(session.TryPurchaseOffer(inventory, hpStatOffer.OfferId, options, out purchased));
            Assert.AreSame(hpStatOffer, purchased);
            Assert.IsTrue(hpStatOffer.Purchased);
            Assert.AreEqual(maxHpBefore + hpStatOffer.StatDelta, session.BuffEngine.Stats.GetFinal(StatType.MaxHp), 0.001f);
            Assert.AreEqual(goldBefore - healOffer.Price - hpStatOffer.Price, session.Gold);

            // 已购商品不能重复购买
            Assert.IsFalse(session.TryPurchaseOffer(inventory, healOffer.OfferId, options, out purchased));
            Assert.IsNull(purchased);

            for (int expectedFloor = 2; expectedFloor <= 6; expectedFloor++)
            {
                Assert.IsTrue(session.AdvanceToNextFloor(), "应能推进到第 " + expectedFloor + " 层");
                Assert.AreEqual(RunStatus.Playing, session.Status);
                Assert.AreEqual(expectedFloor, session.CurrentFloorIndex);
                Assert.IsNotNull(session.CurrentFloorMap);
                Assert.AreEqual(expectedFloor, session.CurrentFloorMap.FloorDef.FloorIndex);
                Assert.IsNotNull(session.CurrentFloorMap.StartRoom);
                Assert.IsNotNull(session.CurrentFloorMap.BossRoom);
            }

            Assert.AreEqual(6, session.CurrentFloorIndex);
            Assert.IsFalse(session.AdvanceToNextFloor(), "通过第 6 层后再推进应结算胜利");
            Assert.AreEqual(RunStatus.Victory, session.Status);
            Assert.IsFalse(session.AdvanceToNextFloor());
            Assert.AreEqual(RunStatus.Victory, session.Status);
            Assert.AreEqual(6, session.CurrentFloorIndex);
        }

        [Test]
        public void RunSession_RecordEnemyKill_IncrementsKillsAndGold()
        {
            RunSession session = new RunSession(db);
            session.StartRun("char_mage", 12345, null, 10);

            session.RecordEnemyKill(7);
            session.RecordEnemyKill(5);

            Assert.AreEqual(2, session.TotalKills);
            Assert.AreEqual(22, session.Gold);

            session.AddGold(0);
            session.AddGold(-5);
            Assert.AreEqual(22, session.Gold, "AddGold 只应接受正数");
        }

        [Test]
        public void RunSession_MarkDefeat_BlocksFloorAdvance()
        {
            RunSession session = new RunSession(db);
            session.StartRun("char_melee", 777, null, 40);
            Assert.AreEqual(RunStatus.Playing, session.Status);

            session.MarkDefeat();
            Assert.AreEqual(RunStatus.Defeat, session.Status);
            Assert.IsFalse(session.AdvanceToNextFloor());
            Assert.AreEqual(RunStatus.Defeat, session.Status);
            Assert.AreEqual(1, session.CurrentFloorIndex);

            RunSession fresh = new RunSession(db);
            Assert.AreEqual(RunStatus.NotStarted, fresh.Status);
            fresh.MarkDefeat();
            Assert.AreEqual(RunStatus.NotStarted, fresh.Status);
        }

        [Test]
        public void RunSession_StartRun_UnknownCharacter_Throws()
        {
            RunSession session = new RunSession(db);

            Assert.Throws<InvalidOperationException>(delegate
            {
                session.StartRun("char_not_exists", 1);
            });
            Assert.AreEqual(RunStatus.NotStarted, session.Status);
            Assert.IsNull(session.SelectedCharacter);
        }

        // ==================== Helpers ====================

        private ItemDef RequireItem(string itemId)
        {
            ItemDef item;
            Assert.IsTrue(db.TryGetItem(itemId, out item), "缺少条目配置: " + itemId);
            Assert.IsNotNull(item);
            return item;
        }

        private BuffEngine CreateEngine(string characterId, int seed)
        {
            CharacterDef character;
            Assert.IsTrue(db.TryGetCharacter(characterId, out character), "缺少角色配置: " + characterId);
            Assert.IsNotNull(character);
            return new BuffEngine(db, character, null, seed);
        }

        private static bool ContainsRecord(BuffEngine engine, string recordId)
        {
            IReadOnlyList<OwnedItemRecord> records = engine.OwnedRecords;
            for (int i = 0; i < records.Count; i++)
            {
                if (records[i] != null && records[i].RecordId == recordId)
                {
                    return true;
                }
            }

            return false;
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
    }
}
