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

        [Test]
        public void M2_ProgressiveRingShrink_CreepsFromOuterEdgeToCenter_AndDamagesOuterBeforeCenter()
        {
            V4OpenWorldSession session = new V4OpenWorldSession(db, V4RunMode.Full50Min, 77);
            session.InitializeDefaultLoadout();

            // 推进到 Day 1 NightBoss -> 击败夜审官 -> 进入渐进缩圈阶段（30s）
            session.AdvancePhaseForTesting();
            Assert.AreEqual(V4DayPhase.NightBoss, session.Phase);
            session.NotifyNightBossDefeated();
            Assert.AreEqual(V4DayPhase.RingShrink, session.Phase);
            Assert.Greater(session.GetCurrentPoisonDpsPerSecond(), 0f, "Day 1 首次渐进缩圈期间推进波必须已具备 Stage 1 扣血");

            // 找到一个正在渐进缩圈的预警区
            V4RegionRuntimeState warned = null;
            for (int i = 0; i < session.RingPlanner.Regions.Count; i++)
            {
                if (session.RingPlanner.Regions[i].IsWarnedForNextShrink)
                {
                    warned = session.RingPlanner.Regions[i];
                    break;
                }
            }
            Assert.IsNotNull(warned, "进入 RingShrink 时必须存在预警淘汰区");
            Assert.AreEqual(0f, warned.ShrinkProgress, 0.001f);

            // 计算该区域某方向的 Voronoi 边界半径，取 80% 外围点与 0% 中心点
            float boundaryR = session.RingPlanner.ComputeVoronoiBoundaryRadius(warned, 1f, 0f);
            Vec3 centerPos = new Vec3(warned.Def.CenterX, 0f, warned.Def.CenterZ);
            Vec3 outerPos = new Vec3(warned.Def.CenterX + boundaryR * 0.80f, 0f, warned.Def.CenterZ);

            // 缩圈刚开始（0%）：中心与外围都尚未被毒圈吞没
            Assert.IsFalse(session.RingPlanner.IsPositionInPoison(centerPos), "缩圈 0% 时中心区应安全");
            Assert.IsFalse(session.RingPlanner.IsPositionInPoison(outerPos), "缩圈 0% 时内侧 80% 位置应仍安全");

            // 推进到缩圈 50%：外围 (80% R > 50% 安全半径) 已进蚀环，中心区 (0% R < 50% 安全半径) 仍安全
            float halfDur = session.GetShrinkTransitionSeconds() * 0.5f;
            session.Tick(halfDur, false);
            Assert.AreEqual(V4DayPhase.RingShrink, session.Phase);
            Assert.AreEqual(0.5f, warned.ShrinkProgress, 0.02f);
            Assert.IsTrue(session.RingPlanner.IsPositionInPoison(outerPos), "缩圈 50% 时外围必须先被蚀环吞没");
            Assert.IsFalse(session.RingPlanner.IsPositionInPoison(centerPos), "缩圈 50% 时中心必须仍然安全，体现外围向中心渐进");

            // 推进到缩圈完成（100%）：该区域完全淘汰，中心也进入蚀环
            session.Tick(halfDur + 0.5f, false);
            Assert.IsTrue(warned.IsEliminated);
            Assert.AreEqual(1f, warned.ShrinkProgress, 0.001f);
            Assert.IsTrue(session.RingPlanner.IsPositionInPoison(centerPos), "缩圈 100% 后中心区进入蚀环");
        }
    }
}
