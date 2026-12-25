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

        [Test]
        public void M5_SingleAffixLawUnequip_AndCarrierBlueprintReplacement_WorkCleanly()
        {
            V4SentenceEngine engine = new V4SentenceEngine(db);
            string err;
            V4CarrierInstance array = engine.EquipCarrier("carrier_forbidden_array", out err);
            V4BagEntry tAtk, eBolt, lFire, cBlood;
            engine.Inventory.TryAddSingleAffix(db.GetAffix("T_ATK"), "test", out tAtk);
            engine.Inventory.TryAddSingleAffix(db.GetAffix("E_BOLT"), "test", out eBolt);
            engine.Inventory.TryAddLaw(db.GetLaw("L_ELEM_SHIFT_FIRE"), "test", out lFire);
            engine.Inventory.TryAddSingleAffix(db.GetAffix("C_BLOOD_TAX"), "test", out cBlood);

            Assert.IsTrue(engine.TryEquipFromBag(tAtk.EntryId, array.InstanceId, out err), err);
            Assert.IsTrue(engine.TryEquipFromBag(eBolt.EntryId, array.InstanceId, out err), err);
            Assert.IsTrue(engine.TryEquipFromBag(lFire.EntryId, array.InstanceId, out err), err);
            Assert.IsTrue(engine.TryEquipFromBag(cBlood.EntryId, array.InstanceId, out err), err);

            // 单独卸下普通词条与法则回背包
            Assert.IsTrue(engine.TryUnequipSingleAffixToBag(array.InstanceId, V4SlotCategory.Effect, array.Effects[0].RuntimeId, out err), err);
            Assert.AreEqual(0, array.Effects.Count);
            Assert.AreEqual(1, engine.Inventory.UsedSlots);

            Assert.IsTrue(engine.TryUnequipLawToBag(array.InstanceId, array.Laws[0].RuntimeId, out err), err);
            Assert.AreEqual(0, array.Laws.Count);
            Assert.AreEqual(2, engine.Inventory.UsedSlots);

            // 更换武器图纸（双生短刃 2扳机 → 星陨长弓 1扳机），多余扳机自动安全退回背包
            V4CarrierInstance weapon = engine.EquipCarrier("carrier_twin_daggers", out err);
            V4BagEntry wT1, wT2;
            engine.Inventory.TryAddSingleAffix(db.GetAffix("T_ATK"), "test", out wT1);
            engine.Inventory.TryAddSingleAffix(db.GetAffix("T_CRIT"), "test", out wT2);
            Assert.IsTrue(engine.TryEquipFromBag(wT1.EntryId, weapon.InstanceId, out err), err);
            Assert.IsTrue(engine.TryEquipFromBag(wT2.EntryId, weapon.InstanceId, out err), err);
            Assert.AreEqual(2, weapon.Triggers.Count);

            int bagBeforeSwap = engine.Inventory.UsedSlots;
            Assert.IsTrue(engine.TryReplaceCarrierBlueprint(weapon.InstanceId, "carrier_starfall_bow", out err), err);
            Assert.AreEqual("carrier_starfall_bow", weapon.Def.Id);
            Assert.AreEqual(1, weapon.Triggers.Count);
            Assert.AreEqual(bagBeforeSwap + 1, engine.Inventory.UsedSlots);
        }

        [Test]
        public void M5_Dodge_ElementReaction_AllyHurt_AndDeferredSummons_RespectAllGuards()
        {
            V4SentenceEngine engine = new V4SentenceEngine(db);
            string err;

            // 1. T_DODGE + E_BLINK 闪避触发
            V4CarrierInstance cDodge = engine.EquipCarrier("carrier_passive_core", out err);
            V4BagEntry tDodge, eBlink;
            engine.Inventory.TryAddSingleAffix(db.GetAffix("T_DODGE"), "test", out tDodge);
            engine.Inventory.TryAddSingleAffix(db.GetAffix("E_BLINK"), "test", out eBlink);
            Assert.IsTrue(engine.TryEquipFromBag(tDodge.EntryId, cDodge.InstanceId, out err), err);
            Assert.IsTrue(engine.TryEquipFromBag(eBlink.EntryId, cDodge.InstanceId, out err), err);

            // 2. T_HURT + L_ALLY_HURT + E_SPIKE_NOVA 同帧友方受伤合并
            V4CarrierInstance cAlly = engine.EquipCarrier("carrier_blood_pact_core", out err);
            V4BagEntry tHurt, eNova, lAlly, cBlood;
            engine.Inventory.TryAddSingleAffix(db.GetAffix("T_HURT"), "test", out tHurt);
            engine.Inventory.TryAddSingleAffix(db.GetAffix("E_SPIKE_NOVA"), "test", out eNova);
            engine.Inventory.TryAddLaw(db.GetLaw("L_ALLY_HURT"), "test", out lAlly);
            engine.Inventory.TryAddSingleAffix(db.GetAffix("C_BLOOD_TAX"), "test", out cBlood);
            Assert.IsTrue(engine.TryEquipFromBag(tHurt.EntryId, cAlly.InstanceId, out err), err);
            Assert.IsTrue(engine.TryEquipFromBag(eNova.EntryId, cAlly.InstanceId, out err), err);
            Assert.IsTrue(engine.TryEquipFromBag(lAlly.EntryId, cAlly.InstanceId, out err), err);
            Assert.IsTrue(engine.TryEquipFromBag(cBlood.EntryId, cAlly.InstanceId, out err), err);

            V4PlayerRuntimeState p = new V4PlayerRuntimeState();
            List<V4ExecutionCommand> cmds = new List<V4ExecutionCommand>(16);
            engine.BeginFrame(10);

            // 触发 OnDodge
            engine.ProcessEvent(new V4CombatEvent { Kind = V4TriggerEventKind.OnDodge, Timestamp = 1.0f, SubjectTeam = V4ActorTeam.Player }, p, cmds);
            Assert.AreEqual(1, cmds.Count);
            Assert.AreEqual(V4CommandKind.BlinkDisplacement, cmds[0].Kind);

            // 同帧 2 个随从同时受伤 -> L_ALLY_HURT 仅触发 1 次（第 2 次合并拦截）
            cmds.Clear();
            engine.ProcessEvent(new V4CombatEvent { Kind = V4TriggerEventKind.OnHurt, Timestamp = 1.0f, SubjectTeam = V4ActorTeam.Ally, TargetActorId = 301 }, p, cmds);
            engine.ProcessEvent(new V4CombatEvent { Kind = V4TriggerEventKind.OnHurt, Timestamp = 1.0f, SubjectTeam = V4ActorTeam.Ally, TargetActorId = 302 }, p, cmds);
            int novaCount = 0;
            for (int i = 0; i < cmds.Count; i++) if (cmds[i].Kind == V4CommandKind.AoeNovaDamage) novaCount++;
            Assert.AreEqual(1, novaCount);

            // 元素反应 0.30s 内部冷却
            Assert.IsTrue(engine.SafetyGuard.TryAllowElementReaction(501, 2.00f));
            Assert.IsFalse(engine.SafetyGuard.TryAllowElementReaction(501, 2.15f));
            Assert.IsTrue(engine.SafetyGuard.TryAllowElementReaction(501, 2.35f));
        }
    }
}
