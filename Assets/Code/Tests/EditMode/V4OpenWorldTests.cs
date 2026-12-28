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

            // 参照原版环形六扇区：中央起笔台 (r=0) 安全，扇区内侧点 (r=35m) 与外围点 (r=92m) 沿扇区中轴排布
            Vec3 originDesk = new Vec3(0f, 0f, 0f);
            Vec3 innerPos = session.RingPlanner.GetSectorPoint(warned, 35f);
            Vec3 outerPos = session.RingPlanner.GetSectorPoint(warned, 92f);

            // 缩圈刚开始（0%）：起笔台、内侧与外围都尚未被蚀环吞没
            Assert.IsFalse(session.RingPlanner.IsPositionInPoison(originDesk), "中央起笔台安全");
            Assert.IsFalse(session.RingPlanner.IsPositionInPoison(innerPos), "缩圈 0% 时内侧 35m 应安全");
            Assert.IsFalse(session.RingPlanner.IsPositionInPoison(outerPos), "缩圈 0% 时外围 92m 应仍安全");

            // 推进到缩圈 50%：safeR = 105 - 0.5*(105-15) = 60m -> 外围 92m 先被吞没，内侧 35m 仍安全
            float halfDur = session.GetShrinkTransitionSeconds() * 0.5f;
            session.Tick(halfDur, false);
            Assert.AreEqual(V4DayPhase.RingShrink, session.Phase);
            Assert.AreEqual(0.5f, warned.ShrinkProgress, 0.02f);
            Assert.AreEqual(60f, session.RingPlanner.GetBiomeSafeRadius(warned), 1.5f);
            Assert.IsTrue(session.RingPlanner.IsPositionInPoison(outerPos), "缩圈 50% 时外围 92m 必须先被蚀环吞没");
            Assert.IsFalse(session.RingPlanner.IsPositionInPoison(innerPos), "缩圈 50% 时内侧 35m 必须仍然安全，体现由外向内渐进");
            Assert.IsFalse(session.RingPlanner.IsPositionInPoison(originDesk), "缩圈期间中央起笔台保持安全");

            // 推进到缩圈完成（100%）：该扇区完全褪稿，内侧 35m 也进入蚀环，起笔台依然安全
            session.Tick(halfDur + 0.5f, false);
            Assert.IsTrue(warned.IsEliminated);
            Assert.AreEqual(1f, warned.ShrinkProgress, 0.001f);
            Assert.IsTrue(session.RingPlanner.IsPositionInPoison(innerPos), "缩圈 100% 后扇区内侧进入蚀环");
            Assert.IsFalse(session.RingPlanner.IsPositionInPoison(originDesk), "中央起笔台始终安全");
        }

        [Test]
        public void M2_SixRegionOrientation_CenterAbsoluteSafeZone_AndNoCrossRegionEnemyMovement()
        {
            V4PoisonRingPlanner planner = new V4PoisonRingPlanner(db.RegionList, false);
            Assert.AreEqual(6, planner.Regions.Count);

            // 验证六大方位：右上 / 正右 / 右下 / 左下 / 正左 / 左上
            Assert.AreEqual("region_bone_wastes", planner.GetRegionAtPosition(new Vec3(29f, 0f, 50f)).Def.Id);     // 右上
            Assert.AreEqual("region_mist_swamp", planner.GetRegionAtPosition(new Vec3(58f, 0f, 0f)).Def.Id);       // 正右
            Assert.AreEqual("region_wind_highland", planner.GetRegionAtPosition(new Vec3(29f, 0f, -50f)).Def.Id);  // 右下
            Assert.AreEqual("region_blight_woods", planner.GetRegionAtPosition(new Vec3(-29f, 0f, -50f)).Def.Id);  // 左下
            Assert.AreEqual("region_scorch_volcano", planner.GetRegionAtPosition(new Vec3(-58f, 0f, 0f)).Def.Id);  // 正左
            Assert.AreEqual("region_frost_tundra", planner.GetRegionAtPosition(new Vec3(-29f, 0f, 50f)).Def.Id);   // 左上

            // 验证中央绝对安全区：任何位置试图进入中央起笔台都会被推出 CenterSafeRadius 之外
            Vec3 pushed = planner.ClampOutsideOriginDesk(new Vec3(3f, 0f, 4f), 2.0f);
            Assert.IsFalse(planner.IsInsideOriginDesk(pushed));
            Assert.GreaterOrEqual(Mathf.Sqrt(pushed.X * pushed.X + pushed.Z * pushed.Z), V4PoisonRingPlanner.CenterSafeRadius + 1.9f);

            // 验证区域敌人绝不可跨区域或进入中央安全区：尝试把「正右·迷雾沼泽」敌人强拉到「正左·焦土火山」或中央
            Vec3 clampedCross = planner.ClampPositionToRegion(new Vec3(-60f, 0f, 10f), "region_mist_swamp", 1.6f, 2.5f);
            Assert.IsTrue(planner.IsPositionInsideRegion(clampedCross, "region_mist_swamp", 1.5f), "跨区拉扯后必须仍停留在迷雾沼泽内");
            Assert.IsFalse(planner.IsInsideOriginDesk(clampedCross));

            Vec3 clampedCenter = planner.ClampPositionToRegion(new Vec3(1f, 0f, 1f), "region_frost_tundra", 1.6f, 2.5f);
            Assert.IsTrue(planner.IsPositionInsideRegion(clampedCenter, "region_frost_tundra", 1.5f), "强拉进中央后必须停在极寒冰原外侧");
            Assert.IsFalse(planner.IsInsideOriginDesk(clampedCenter));
        }
    }
}
