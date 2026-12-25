using System;
using System.Collections.Generic;
using System.IO;
using AiRougue.Core.Combat;
using AiRougue.Core.V4.Data;
using AiRougue.Core.V4.OpenWorld;
using NUnit.Framework;
using UnityEngine;

namespace AiRougue.Tests.EditMode
{
    public class V4OpenWorldTests
    {
        private V4ConfigDatabase db;

        [SetUp]
        public void SetUp()
        {
            string v4Dir = Path.Combine(Application.streamingAssetsPath, "Config", "V4");
            db = V4ConfigLoader.LoadFromDirectory(v4Dir);
        }

        [Test]
        public void M2_BfsPoisonRing_AlwaysKeepsRemainingRegionsConnected_Across50Seeds()
        {
            // 测试 6 区完整版：6 -> 4 -> 2 -> 1，50 个随机种子下每一步剩余安全区均严格 BFS 单连通
            for (int seed = 1; seed <= 50; seed++)
            {
                System.Random rng = new System.Random(seed * 97);
                V4PoisonRingPlanner planner = new V4PoisonRingPlanner(db.RegionList, false);
                Assert.AreEqual(6, planner.AliveRegionCount);
                Assert.IsTrue(planner.AreAliveRegionsConnected());

                planner.PlanNextShrinkWarnings(2, rng);
                planner.CommitWarnedEliminations();
                Assert.AreEqual(4, planner.AliveRegionCount);
                Assert.IsTrue(planner.AreAliveRegionsConnected(), "6->4 缩圈后必须单连通, seed=" + seed);

                planner.PlanNextShrinkWarnings(2, rng);
                planner.CommitWarnedEliminations();
                Assert.AreEqual(2, planner.AliveRegionCount);
                Assert.IsTrue(planner.AreAliveRegionsConnected(), "4->2 缩圈后必须单连通, seed=" + seed);

                planner.PlanNextShrinkWarnings(1, rng);
                planner.CommitWarnedEliminations();
                Assert.AreEqual(1, planner.AliveRegionCount);
                Assert.IsTrue(planner.AreAliveRegionsConnected());
            }

            // 测试 3 区 MVP：3 -> 2 -> 1
            for (int seed = 1; seed <= 20; seed++)
            {
                System.Random rng = new System.Random(seed * 31);
                V4PoisonRingPlanner mvp = new V4PoisonRingPlanner(db.RegionList, true);
                Assert.AreEqual(3, mvp.AliveRegionCount);
                mvp.PlanNextShrinkWarnings(1, rng);
                mvp.CommitWarnedEliminations();
                Assert.AreEqual(2, mvp.AliveRegionCount);
                Assert.IsTrue(mvp.AreAliveRegionsConnected());

                mvp.PlanNextShrinkWarnings(1, rng);
                mvp.CommitWarnedEliminations();
                Assert.AreEqual(1, mvp.AliveRegionCount);
            }
        }

        [Test]
        public void M2_DayNightLifecycle_UiPauseFreezesClock_AndReachesRandomFinalBoss()
        {
            V4OpenWorldSession session = new V4OpenWorldSession(db, V4RunMode.Mvp15Min, 42);
            session.InitializeDefaultLoadout();

            Assert.AreEqual(V4DayPhase.Day, session.Phase);
            Assert.AreEqual(1, session.CurrentDay);
            float initialRemaining = session.PhaseTimeRemaining;

            // 打开 UI 暂停时，倒计时与总耗时严格冻结
            session.Tick(30f, true);
            Assert.AreEqual(initialRemaining, session.PhaseTimeRemaining, 0.001f);
            Assert.AreEqual(0f, session.TotalElapsedSeconds, 0.001f);

            // Day 1 -> Night Boss 1 -> Shrink 1 (3->2区) -> Day 2 -> Night Boss 2 -> Shrink 2 (2->1区) -> FinalBoss -> Victory
            session.Tick(245f, false);
            Assert.IsTrue(session.ShrinkWarningIssuedForCurrentDay);
            Assert.AreEqual(V4DayPhase.NightBoss, session.Phase);

            session.NotifyNightBossDefeated();
            Assert.AreEqual(V4DayPhase.RingShrink, session.Phase);

            session.Tick(15f, false);
            Assert.AreEqual(2, session.RingPlanner.AliveRegionCount);
            Assert.AreEqual(2, session.CurrentDay);
            Assert.AreEqual(V4DayPhase.Day, session.Phase);

            session.AdvancePhaseForTesting(); // Day2 -> NightBoss2
            session.NotifyNightBossDefeated(); // NightBoss2 -> RingShrink
            session.Tick(15f, false);          // RingShrink -> FinalBoss (1区)

            Assert.AreEqual(1, session.RingPlanner.AliveRegionCount);
            Assert.AreEqual(V4DayPhase.FinalBoss, session.Phase);
            Assert.IsNotNull(session.SelectedFinalBoss);

            session.NotifyFinalBossDefeated();
            Assert.AreEqual(V4DayPhase.Victory, session.Phase);
        }

        [Test]
        public void M2_DropTableAndEconomy_NormalNeverDropsLaws_NightBossGuaranteesPureCleanser()
        {
            V4DropTableService drops = new V4DropTableService(db);
            V4RegionDef bone = db.GetRegion("region_bone_wastes");
            System.Random rng = new System.Random(12345);

            for (int i = 0; i < 200; i++)
            {
                List<V4LootDrop> list = drops.RollNormalEnemyLoot(bone, rng);
                for (int j = 0; j < list.Count; j++)
                {
                    Assert.AreNotEqual(V4LootKind.Law, list[j].Kind, "普通怪绝不可掉落自定义法则");
                }
            }

            List<V4LootDrop> bossDrops = drops.RollNightBossGuaranteedLoot(1, rng);
            bool hasPureCleanser = false;
            for (int i = 0; i < bossDrops.Count; i++)
            {
                if (bossDrops[i].Kind == V4LootKind.PureCleanser) hasPureCleanser = true;
            }
            Assert.IsTrue(hasPureCleanser, "夜 Boss 击杀必掉高纯清洗液");

            Assert.AreEqual(120, V4DropTableService.GetShopCleanserPrice(1));
            Assert.AreEqual(220, V4DropTableService.GetShopCleanserPrice(2));
            Assert.AreEqual(360, V4DropTableService.GetShopCleanserPrice(3));
        }

        [Test]
        public void M2_PoisonEscalation_AndSingleUseReviveToken()
        {
            Assert.AreEqual(0f, V4PoisonRingPlanner.GetPoisonDpsPercent(0), 0.0001f);
            Assert.AreEqual(0.025f, V4PoisonRingPlanner.GetPoisonDpsPercent(1), 0.0001f);
            Assert.AreEqual(0.050f, V4PoisonRingPlanner.GetPoisonDpsPercent(2), 0.0001f);
            Assert.AreEqual(0.100f, V4PoisonRingPlanner.GetPoisonDpsPercent(3), 0.0001f);

            V4OpenWorldSession session = new V4OpenWorldSession(db, V4RunMode.Mvp15Min, 7);
            session.PlayerState.CurrentHp = 0f;
            Assert.IsTrue(session.TryConsumeReviveToken());
            Assert.AreEqual(session.PlayerState.MaxHp * 0.60f, session.PlayerState.CurrentHp, 0.01f);
            Assert.IsFalse(session.TryConsumeReviveToken(), "不灭信物每局仅能触发 1 次");
        }
    }
}
