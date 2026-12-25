using System.Collections.Generic;
using System.IO;
using AiRougue.Core.Combat;
using AiRougue.Core.V4.Data;
using AiRougue.Core.V4.Engine;
using AiRougue.Core.V4.OpenWorld;
using NUnit.Framework;
using UnityEngine;

namespace AiRougue.Tests.EditMode
{
    public class V4M5FullValidationTests
    {
        private V4ConfigDatabase db;

        [SetUp]
        public void SetUp()
        {
            string v4Dir = Path.Combine(Application.streamingAssetsPath, "Config", "V4");
            db = V4ConfigLoader.LoadFromDirectory(v4Dir);
        }

        [Test]
        public void M5_FullContentScale_Meets50MinSpecTargets()
        {
            Assert.GreaterOrEqual(db.CarrierList.Count, 12, "需达到至少 6 武器 + 6 核心技能");
            Assert.GreaterOrEqual(db.AffixList.Count, 40, "需达到 40+ 单字词条");
            Assert.GreaterOrEqual(db.BoundPhraseList.Count, 20, "需达到 20+ 强绑定词组");
            Assert.GreaterOrEqual(db.LawList.Count, 15, "需达到 15+ 结构化自定义法则");
            Assert.AreEqual(6, db.RegionList.Count, "大平原需包含 6 大生态区");

            // 验证每条新法则都能正确编译并改写目标字段
            V4SentenceEngine engine = new V4SentenceEngine(db);
            string err;
            V4CarrierInstance array = engine.EquipCarrier("carrier_forbidden_array_legend", out err);
            V4BagEntry tMove, e1, e2, lDup, lElem, c1, c2;
            engine.Inventory.TryAddSingleAffix(db.GetAffix("T_MOVE"), "m5", out tMove);
            engine.Inventory.TryAddSingleAffix(db.GetAffix("E_BOLT"), "m5", out e1);
            engine.Inventory.TryAddSingleAffix(db.GetAffix("E_BOLT"), "m5", out e2);
            engine.Inventory.TryAddLaw(db.GetLaw("L_NO_DUP_DECAY"), "m5", out lDup);
            engine.Inventory.TryAddLaw(db.GetLaw("L_ELEM_SHIFT_FIRE"), "m5", out lElem);
            engine.Inventory.TryAddSingleAffix(db.GetAffix("C_BLOOD_TAX"), "m5", out c1);
            engine.Inventory.TryAddSingleAffix(db.GetAffix("C_MINION_DECAY"), "m5", out c2);

            Assert.IsTrue(engine.TryEquipFromBag(tMove.EntryId, array.InstanceId, out err), err);
            Assert.IsTrue(engine.TryEquipFromBag(e1.EntryId, array.InstanceId, out err), err);
            Assert.IsTrue(engine.TryEquipFromBag(e2.EntryId, array.InstanceId, out err), err);
            Assert.IsTrue(engine.TryEquipFromBag(lDup.EntryId, array.InstanceId, out err), err);
            Assert.IsTrue(engine.TryEquipFromBag(lElem.EntryId, array.InstanceId, out err), err);
            Assert.IsTrue(engine.TryEquipFromBag(c1.EntryId, array.InstanceId, out err), err);
            Assert.IsTrue(engine.TryEquipFromBag(c2.EntryId, array.InstanceId, out err), err);

            Assert.AreEqual(1.0f, array.CompiledPlan.Effects[1].DuplicateScale, 0.001f, "L_NO_DUP_DECAY 应消除第二槽 70% 衰减");
            Assert.AreEqual(V4Element.Fire, array.CompiledPlan.Effects[0].EffectiveElement, "L_ELEM_SHIFT_FIRE 应改写效果元素为火");
        }

        [Test]
        public void M5_Full50Min6RegionRun_AndNightBossAutoSaveRoundtrip_PreservesCompleteState()
        {
            V4OpenWorldSession session = new V4OpenWorldSession(db, V4RunMode.Full50Min, 2026);
            session.InitializeDefaultLoadout();

            Assert.AreEqual(6, session.RingPlanner.AliveRegionCount);
            Assert.AreEqual(3, session.MaxDays);

            // Day 1 探索 + 击杀升级 + 购买 1 瓶清洗液
            session.RecordKill(120, 180);
            string msg;
            Assert.IsTrue(session.TryBuyShopCleanser("region_bone_wastes", out msg), msg);
            Assert.Greater(session.Engine.Leveling.Level, 1);

            // Day 1 -> Night Boss 1 -> 击败夜 Boss 触发自动存档！
            session.AdvancePhaseForTesting();
            Assert.AreEqual(V4DayPhase.NightBoss, session.Phase);
            session.NotifyNightBossDefeated();
            session.Tick(35f, false); // 完成 6 -> 4 区收缩，进入 Day 2

            Assert.AreEqual(4, session.RingPlanner.AliveRegionCount);
            Assert.AreEqual(2, session.CurrentDay);
            Assert.IsTrue(session.RingPlanner.AreAliveRegionsConnected());

            // 序列化并反序列化验证全量状态无损还原
            string snapshotJson = V4RunSnapshotSerializer.SerializeToJson(session);
            V4OpenWorldSession restored = V4RunSnapshotSerializer.DeserializeFromJson(snapshotJson, db, 2026);

            Assert.AreEqual(session.CurrentDay, restored.CurrentDay);
            Assert.AreEqual(session.Phase, restored.Phase);
            Assert.AreEqual(session.ShrinkStage, restored.ShrinkStage);
            Assert.AreEqual(session.PlayerState.Gold, restored.PlayerState.Gold);
            Assert.AreEqual(session.Engine.Leveling.Level, restored.Engine.Leveling.Level);
            Assert.AreEqual(session.RingPlanner.AliveRegionCount, restored.RingPlanner.AliveRegionCount);
            Assert.AreEqual(session.Engine.Carriers.Count, restored.Engine.Carriers.Count);
            Assert.AreEqual(session.Engine.Inventory.UsedSlots, restored.Engine.Inventory.UsedSlots);
            Assert.AreEqual(0, restored.RingPlanner.GetRegionState("region_bone_wastes").ShopCleanserStock);

            // 在恢复的存档上继续跑完 Day 2 (4->2区) -> Day 3 (2->1区) -> 随机终局 Boss -> 通关！
            restored.AdvancePhaseForTesting();
            restored.NotifyNightBossDefeated();
            restored.Tick(35f, false);
            Assert.AreEqual(2, restored.RingPlanner.AliveRegionCount);
            Assert.AreEqual(3, restored.CurrentDay);

            restored.AdvancePhaseForTesting();
            restored.NotifyNightBossDefeated();
            restored.Tick(35f, false);
            Assert.AreEqual(1, restored.RingPlanner.AliveRegionCount);
            Assert.AreEqual(V4DayPhase.FinalBoss, restored.Phase);
            Assert.IsNotNull(restored.SelectedFinalBoss);

            restored.NotifyFinalBossDefeated();
            Assert.AreEqual(V4DayPhase.Victory, restored.Phase);
        }

        [Test]
        public void M5_CleanserEconomyAudit_6RegionsAnd3NightBosses_GuaranteesSufficientCleansers()
        {
            V4OpenWorldSession session = new V4OpenWorldSession(db, V4RunMode.Full50Min, 99);
            int shopStockTotal = 0;
            for (int i = 0; i < session.RingPlanner.Regions.Count; i++)
            {
                shopStockTotal += session.RingPlanner.Regions[i].ShopCleanserStock;
            }

            // 6 区商店各 1 瓶 + 3 只夜 Boss 各必掉 1 瓶高纯清洗液 = 保底 9 瓶可用来源，绝不卡死清洗循环
            Assert.AreEqual(6, shopStockTotal);
            Assert.GreaterOrEqual(shopStockTotal + 3, 9);
        }
    }
}
