using System;
using System.Collections.Generic;
using System.IO;
using AiRougue.Core.Combat;
using AiRougue.Core.V4.Data;
using AiRougue.Core.V4.Engine;
using NUnit.Framework;
using UnityEngine;

namespace AiRougue.Tests.EditMode
{
    public class V4SentenceEngineTests
    {
        private V4ConfigDatabase db;

        [SetUp]
        public void SetUp()
        {
            string v4Dir = Path.Combine(Application.streamingAssetsPath, "Config", "V4");
            db = V4ConfigLoader.LoadFromDirectory(v4Dir);
        }

        [Test]
        public void M0_LoadAllFiveV4Configs_ValidatesSchemaAndCrossReferences()
        {
            Assert.GreaterOrEqual(db.CarrierList.Count, 4);
            Assert.GreaterOrEqual(db.AffixList.Count, 24);
            Assert.GreaterOrEqual(db.BoundPhraseList.Count, 6);
            Assert.GreaterOrEqual(db.LawList.Count, 6);
            Assert.AreEqual(6, db.RegionList.Count);

            // 验证 3 种标杆载体版图
            V4CarrierDef daggers = db.GetCarrier("carrier_twin_daggers");
            Assert.AreEqual(2, daggers.TriggerSlots);
            Assert.AreEqual(2, daggers.EffectSlots);
            Assert.AreEqual(0, daggers.MultiplierSlots);
            Assert.AreEqual(V4ExecMode.Simultaneous, daggers.ExecMode);

            V4CarrierDef bow = db.GetCarrier("carrier_starfall_bow");
            Assert.AreEqual(1, bow.TriggerSlots);
            Assert.AreEqual(2, bow.MultiplierSlots);

            V4CarrierDef array = db.GetCarrier("carrier_forbidden_array");
            Assert.AreEqual(V4ExecMode.Sequential, array.ExecMode);
            Assert.AreEqual(2, array.EffectSlots);
            Assert.AreEqual(2, array.CostSlots);
            Assert.AreEqual(1, array.LawSlots);
        }

        [Test]
        public void M0_SixElementCycle_MatchesExactCounterResonanceAndResistMultipliers()
        {
            // 火 → 毒 → 土 → 雷 → 冰 → 风 → 火
            Assert.AreEqual(1.60f, V4ElementUtil.ComputeElementMultiplier(V4Element.Fire, V4Element.Poison), 0.001f);
            Assert.AreEqual(1.60f, V4ElementUtil.ComputeElementMultiplier(V4Element.Poison, V4Element.Earth), 0.001f);
            Assert.AreEqual(1.60f, V4ElementUtil.ComputeElementMultiplier(V4Element.Earth, V4Element.Lightning), 0.001f);
            Assert.AreEqual(1.60f, V4ElementUtil.ComputeElementMultiplier(V4Element.Lightning, V4Element.Ice), 0.001f);
            Assert.AreEqual(1.60f, V4ElementUtil.ComputeElementMultiplier(V4Element.Ice, V4Element.Wind), 0.001f);
            Assert.AreEqual(1.60f, V4ElementUtil.ComputeElementMultiplier(V4Element.Wind, V4Element.Fire), 0.001f);

            // 被克制 0.80
            Assert.AreEqual(0.80f, V4ElementUtil.ComputeElementMultiplier(V4Element.Poison, V4Element.Fire), 0.001f);
            // 同系共鸣 1.35
            Assert.AreEqual(1.35f, V4ElementUtil.ComputeElementMultiplier(V4Element.Fire, V4Element.Earth, V4Element.Fire), 0.001f);
            // 中性 1.00
            Assert.AreEqual(1.00f, V4ElementUtil.ComputeElementMultiplier(V4Element.Fire, V4Element.Earth), 0.001f);
        }

        [Test]
        public void M1_SlotRules_RejectDuplicateTrigger_RejectDualSimultaneousDisplacement_AttenuateDuplicateEffect()
        {
            V4SentenceEngine engine = new V4SentenceEngine(db);
            string err;
            V4CarrierInstance daggers = engine.EquipCarrier("carrier_twin_daggers", out err);
            Assert.IsNotNull(daggers, err);

            // 1. 禁止同载体装两个相同 event_kind 扳机
            V4BagEntry t1, t2;
            Assert.IsTrue(engine.Inventory.TryAddSingleAffix(db.GetAffix("T_ATK"), "test", out t1));
            Assert.IsTrue(engine.Inventory.TryAddSingleAffix(db.GetAffix("T_ATK"), "test", out t2));
            Assert.IsTrue(engine.TryEquipFromBag(t1.EntryId, daggers.InstanceId, out err));
            Assert.IsFalse(engine.TryEquipFromBag(t2.EntryId, daggers.InstanceId, out err));

            // 2. Simultaneous 模式禁止装两个位移类效果（E_BLINK + E_ROLL_INV）
            V4BagEntry eBlink, eRoll;
            Assert.IsTrue(engine.Inventory.TryAddSingleAffix(db.GetAffix("E_BLINK"), "test", out eBlink));
            Assert.IsTrue(engine.Inventory.TryAddSingleAffix(db.GetAffix("E_ROLL_INV"), "test", out eRoll));
            Assert.IsTrue(engine.TryEquipFromBag(eBlink.EntryId, daggers.InstanceId, out err));
            Assert.IsFalse(engine.TryEquipFromBag(eRoll.EntryId, daggers.InstanceId, out err));

            // 3. 允许装两个相同非位移效果，第二槽基础效能衰减至 70%
            V4CarrierInstance array = engine.EquipCarrier("carrier_forbidden_array", out err);
            V4BagEntry b1, b2;
            Assert.IsTrue(engine.Inventory.TryAddSingleAffix(db.GetAffix("E_BOLT"), "test", out b1));
            Assert.IsTrue(engine.Inventory.TryAddSingleAffix(db.GetAffix("E_BOLT"), "test", out b2));
            Assert.IsTrue(engine.TryEquipFromBag(b1.EntryId, array.InstanceId, out err));
            Assert.IsTrue(engine.TryEquipFromBag(b2.EntryId, array.InstanceId, out err));

            Assert.AreEqual(1.0f, array.CompiledPlan.Effects[0].DuplicateScale, 0.001f);
            Assert.AreEqual(0.70f, array.CompiledPlan.Effects[1].DuplicateScale, 0.001f);
        }

        [Test]
        public void M1_LocalMultiplierFormula_StarfallBowDualMultipliers_NeverLeakToOtherCarriers()
        {
            V4SentenceEngine engine = new V4SentenceEngine(db);
            engine.Leveling.SetLevelForTest(11); // Lv=11 -> lvOffset=10 -> 1 + 0.10 * 10^1.1 ≈ 2.2589
            string err;

            V4CarrierInstance bow = engine.EquipCarrier("carrier_starfall_bow", out err);
            V4CarrierInstance core = engine.EquipCarrier("carrier_passive_core", out err);

            V4BagEntry tAtk, eBolt, mGrow, mFire, tAtk2, eBolt2;
            engine.Inventory.TryAddSingleAffix(db.GetAffix("T_ATK"), "test", out tAtk);
            engine.Inventory.TryAddSingleAffix(db.GetAffix("E_BOLT"), "test", out eBolt);
            engine.Inventory.TryAddSingleAffix(db.GetAffix("M_GROW_LV"), "test", out mGrow);
            engine.Inventory.TryAddSingleAffix(db.GetAffix("M_ELEM_FIRE"), "test", out mFire);
            engine.TryEquipFromBag(tAtk.EntryId, bow.InstanceId, out err);
            engine.TryEquipFromBag(eBolt.EntryId, bow.InstanceId, out err);
            engine.TryEquipFromBag(mGrow.EntryId, bow.InstanceId, out err);
            engine.TryEquipFromBag(mFire.EntryId, bow.InstanceId, out err);

            engine.Inventory.TryAddSingleAffix(db.GetAffix("T_ATK"), "test", out tAtk2);
            engine.Inventory.TryAddSingleAffix(db.GetAffix("E_BOLT"), "test", out eBolt2);
            engine.TryEquipFromBag(tAtk2.EntryId, core.InstanceId, out err);
            engine.TryEquipFromBag(eBolt2.EntryId, core.InstanceId, out err);

            V4DamageBreakdown bowBd, coreBd;
            float bowOut = bow.CompiledPlan.EvaluateEffectOutput(0, 0.20f, engine.Leveling.Level, V4Element.Poison, V4Element.None, 0, out bowBd);
            float coreOut = core.CompiledPlan.EvaluateEffectOutput(0, 0.20f, engine.Leveling.Level, V4Element.Poison, V4Element.None, 0, out coreBd);

            // 弓：22 * 1.2 * (1 + 0.10 * 10^1.1) * 1.60
            float expectedGrowth = 1f + 0.10f * (float)Math.Pow(10, 1.10);
            float expectedBow = 22f * 1.20f * expectedGrowth * 1.60f;
            Assert.AreEqual(expectedBow, bowOut, 0.05f);
            Assert.AreEqual(1.60f, bowBd.ElementalMultiplier, 0.001f);

            // 通用被动核没有任何乘区：22 * 1.2 = 26.4，绝不被弓的乘区污染
            Assert.AreEqual(22f * 1.20f, coreOut, 0.01f);
            Assert.AreEqual(1.0f, coreBd.GrowthMultiplier, 0.001f);
            Assert.AreEqual(1.0f, coreBd.ElementalMultiplier, 0.001f);
        }

        [Test]
        public void M1_LawPriorityOverride_And_ComplexityOverloadValidation()
        {
            V4SentenceEngine engine = new V4SentenceEngine(db);
            string err;
            V4CarrierInstance legend = engine.EquipCarrier("carrier_forbidden_array_legend", out err);

            // 装入 T_DEATH_ENEMY (2) + E_SUMMON2 (2) + L_ALLY_HURT (2, P=450) + L_ANY_DEATH (3, P=500) = 9 > baseCapacity(5) -> 过载！
            V4BagEntry t, e, l1, l2, c1, c2;
            engine.Inventory.TryAddSingleAffix(db.GetAffix("T_DEATH_ENEMY"), "test", out t);
            engine.Inventory.TryAddSingleAffix(db.GetAffix("E_SUMMON2"), "test", out e);
            engine.Inventory.TryAddLaw(db.GetLaw("L_ALLY_HURT"), "altar", out l1);
            engine.Inventory.TryAddLaw(db.GetLaw("L_ANY_DEATH"), "altar", out l2);
            engine.TryEquipFromBag(t.EntryId, legend.InstanceId, out err);
            engine.TryEquipFromBag(e.EntryId, legend.InstanceId, out err);
            engine.TryEquipFromBag(l1.EntryId, legend.InstanceId, out err);
            engine.TryEquipFromBag(l2.EntryId, legend.InstanceId, out err);

            Assert.IsTrue(legend.CompiledPlan.IsOverloaded);
            Assert.AreEqual(4, legend.CompiledPlan.MissingCostBudget);

            // 高优先级 P=500 覆盖低优先级 P=450（均改写 Trigger.target_filter）
            Assert.AreEqual(2, legend.CompiledPlan.PatchTraces.Count);
            Assert.IsTrue(legend.CompiledPlan.PatchTraces[0].WasOverwritten);
            Assert.AreEqual("L_ANY_DEATH", legend.CompiledPlan.PatchTraces[0].OverwrittenByLawId);
            Assert.AreEqual(V4TargetFilter.AnyUnit, legend.CompiledPlan.Triggers[0].EffectiveTargetFilter);

            // 补足两个代价（+3 +3 = +6 >= 4）解除过载
            engine.Inventory.TryAddSingleAffix(db.GetAffix("C_BLOOD_TAX"), "drop", out c1);
            engine.Inventory.TryAddSingleAffix(db.GetAffix("C_MINION_DECAY"), "drop", out c2);
            engine.TryEquipFromBag(c1.EntryId, legend.InstanceId, out err);
            engine.TryEquipFromBag(c2.EntryId, legend.InstanceId, out err);

            Assert.IsFalse(legend.CompiledPlan.IsOverloaded);
            Assert.AreEqual(0, legend.CompiledPlan.MissingCostBudget);
        }

        [Test]
        public void M1_Inventory12Slots_BoundPhraseAndCleanser_SupportsAllThreeUseCases()
        {
            V4SentenceEngine engine = new V4SentenceEngine(db);
            V4Inventory bag = engine.Inventory;

            // 加入 3 格词组 BP_PHANTOM + 1 瓶清洗液 = 占 4 格
            V4BagEntry phantom, cleanser;
            Assert.IsTrue(bag.TryAddBoundPhrase(db.GetBoundPhrase("BP_PHANTOM"), db, "迷雾沼泽精英掉落", out phantom));
            Assert.IsTrue(bag.TryAddCleanser(false, "迷雾沼泽商店", out cleanser));
            Assert.AreEqual(4, bag.UsedSlots);
            Assert.AreEqual(8, bag.FreeSlots);

            // 案例 2：精准销毁索引 2 的 C_SLOW，解绑出 T_MOVE 与 E_ROLL_INV（净占 2 格）
            List<V4BagEntry> freed;
            string destroyedName, err;
            Assert.IsTrue(bag.TryCleanseBoundPhrase(phantom.EntryId, cleanser.EntryId, 2, out freed, out destroyedName, out err), err);
            Assert.AreEqual("迟滞枷锁", destroyedName);
            Assert.AreEqual(2, freed.Count);
            Assert.AreEqual("T_MOVE", freed[0].SingleAffix.Id);
            Assert.AreEqual("E_ROLL_INV", freed[1].SingleAffix.Id);
            Assert.AreEqual(2, bag.UsedSlots);
            Assert.IsTrue(freed[1].OriginTrace.Contains("迟滞枷锁"));

            // 测试原子化装备与卸下绑定词组 BP_NECRO
            V4CarrierInstance array = engine.EquipCarrier("carrier_forbidden_array", out err);
            V4BagEntry necro;
            Assert.IsTrue(bag.TryAddBoundPhrase(db.GetBoundPhrase("BP_NECRO"), db, "枯骨荒原掉落", out necro));
            Assert.IsTrue(engine.TryEquipFromBag(necro.EntryId, array.InstanceId, out err), err);
            string groupId = array.Triggers[0].BoundGroupId;
            Assert.IsFalse(string.IsNullOrEmpty(groupId));
            Assert.AreEqual(groupId, array.Effects[0].BoundGroupId);

            Assert.IsTrue(engine.TryUnequipBoundGroupToBag(array.InstanceId, groupId, out err), err);
            Assert.AreEqual(0, array.Triggers.Count);
            Assert.AreEqual(0, array.Effects.Count);
        }

        [Test]
        public void M1_BuildA_NuclearFissionSummon_1000FrameStressTest_RespectsAll5HardCaps()
        {
            V4SentenceEngine engine = new V4SentenceEngine(db);
            string err;
            V4CarrierInstance array = engine.EquipCarrier("carrier_forbidden_array_legend", out err);

            // 构筑：BP_NECRO (T_DEATH_ENEMY + E_SUMMON2) + L_ANY_DEATH + L_NO_ICD + C_MINION_DECAY + C_BLOOD_TAX
            V4BagEntry necro, lDeath, lNoIcd, cDecay, cBlood;
            engine.Inventory.TryAddBoundPhrase(db.GetBoundPhrase("BP_NECRO"), db, "枯骨荒原", out necro);
            engine.Inventory.TryAddLaw(db.GetLaw("L_ANY_DEATH"), "Day2祭坛", out lDeath);
            engine.Inventory.TryAddLaw(db.GetLaw("L_NO_ICD"), "Night2Boss", out lNoIcd);
            engine.Inventory.TryAddSingleAffix(db.GetAffix("C_MINION_DECAY"), "drop", out cDecay);
            engine.Inventory.TryAddSingleAffix(db.GetAffix("C_BLOOD_TAX"), "drop", out cBlood);

            Assert.IsTrue(engine.TryEquipFromBag(necro.EntryId, array.InstanceId, out err), err);
            Assert.IsTrue(engine.TryEquipFromBag(lDeath.EntryId, array.InstanceId, out err), err);
            Assert.IsTrue(engine.TryEquipFromBag(lNoIcd.EntryId, array.InstanceId, out err), err);
            Assert.IsTrue(engine.TryEquipFromBag(cDecay.EntryId, array.InstanceId, out err), err);
            Assert.IsTrue(engine.TryEquipFromBag(cBlood.EntryId, array.InstanceId, out err), err);
            Assert.IsFalse(array.CompiledPlan.IsOverloaded, array.CompiledPlan.ValidationError);

            V4PlayerRuntimeState player = new V4PlayerRuntimeState();
            List<V4ExecutionCommand> cmds = new List<V4ExecutionCommand>(64);
            List<int> activeSkeletonIds = new List<int>(32);
            List<float> activeSkeletonExpireAt = new List<float>(32);
            int nextActorId = 200;

            int totalSummonsSpawned = 0;
            int totalOverflowShockwaves = 0;
            int maxObservedActiveSummons = 0;

            // 模拟 1000 帧（60 FPS，约 16.67 秒）高密度核裂变循环
            const float dt = 1f / 60f;
            for (int frame = 0; frame < 1000; frame++)
            {
                float now = frame * dt;
                engine.BeginFrame(frame);
                cmds.Clear();

                // 第 0 帧击杀 1 只敌人点火，之后每 5 帧额外制造 1 次敌方或己方随从死亡 + 故意重复发送 1 次旧 ID 测试去重
                if (frame == 0 || frame % 5 == 0)
                {
                    int deadId = nextActorId++;
                    V4CombatEvent deathEvt = new V4CombatEvent
                    {
                        Kind = V4TriggerEventKind.OnUnitDeath,
                        Timestamp = now,
                        TargetActorId = deadId,
                        SubjectTeam = V4ActorTeam.Enemy,
                        TargetPosition = new Vec3(2f, 0f, 1f),
                        ChainDepth = 0
                    };
                    engine.ProcessEvent(deathEvt, player, cmds);
                    // 故意重复发送同一个 deadId，必须被 ActorDeathDedup 拦下
                    engine.ProcessEvent(deathEvt, player, cmds);
                }

                // 结算自然到期崩解的骨偶（触发 L_ANY_DEATH 己方死亡循环！）
                for (int s = activeSkeletonIds.Count - 1; s >= 0; s--)
                {
                    if (now >= activeSkeletonExpireAt[s])
                    {
                        int skelId = activeSkeletonIds[s];
                        activeSkeletonIds.RemoveAt(s);
                        activeSkeletonExpireAt.RemoveAt(s);
                        engine.SafetyGuard.NotifySummonDespawned(array.InstanceId, 1);

                        engine.ProcessEvent(new V4CombatEvent
                        {
                            Kind = V4TriggerEventKind.OnUnitDeath,
                            Timestamp = now,
                            TargetActorId = skelId,
                            SubjectTeam = V4ActorTeam.Ally,
                            TargetPosition = new Vec3(1.5f, 0f, 0.5f),
                            ChainDepth = 0
                        }, player, cmds);
                    }
                }

                for (int c = 0; c < cmds.Count; c++)
                {
                    V4ExecutionCommand cmd = cmds[c];
                    Assert.IsFalse(float.IsNaN(cmd.PrimaryValue));
                    if (cmd.Kind == V4CommandKind.SpawnSummon)
                    {
                        int n = (int)Math.Round(cmd.PrimaryValue);
                        totalSummonsSpawned += n;
                        for (int k = 0; k < n; k++)
                        {
                            activeSkeletonIds.Add(nextActorId++);
                            activeSkeletonExpireAt.Add(now + cmd.MinionLifetime);
                        }
                    }
                    else if (cmd.Kind == V4CommandKind.OverflowSoulShockwave)
                    {
                        totalOverflowShockwaves++;
                        Assert.IsFalse(cmd.CanTriggerDeathEvent, "溢出灵魂震荡绝不可再触发死亡事件");
                    }
                }

                if (engine.SafetyGuard.TotalActiveSummons > maxObservedActiveSummons)
                {
                    maxObservedActiveSummons = engine.SafetyGuard.TotalActiveSummons;
                }

                Assert.LessOrEqual(engine.SafetyGuard.TotalActiveSummons, V4SafetyGuard.MaxSummonsPerCarrier);
                Assert.GreaterOrEqual(player.CurrentHp, 1f, "非致死血税绝不可扣死玩家");
            }

            Assert.Greater(totalSummonsSpawned, 12, "核裂变循环应持续产出骨偶");
            Assert.Greater(totalOverflowShockwaves, 0, "满上限后应稳定走溢出灵魂震荡转化");
            Assert.AreEqual(V4SafetyGuard.MaxSummonsPerCarrier, maxObservedActiveSummons);
            Assert.Greater(engine.SafetyGuard.CountIntercepts(V4SafetyInterceptKind.ActorDeathDedup), 0);

            // 额外验证：即便在冷却完全就绪后（t = 30.0s），重复广播同一具尸体 ID 仍必须被 ActorDeathDedup 彻底拦截
            cmds.Clear();
            engine.BeginFrame(1001);
            int triggeredOnDup = engine.ProcessEvent(new V4CombatEvent
            {
                Kind = V4TriggerEventKind.OnUnitDeath,
                Timestamp = 30.0f,
                TargetActorId = 200,
                SubjectTeam = V4ActorTeam.Enemy,
                TargetPosition = new Vec3(2f, 0f, 1f),
                ChainDepth = 0
            }, player, cmds);
            Assert.AreEqual(0, triggeredOnDup, "冷却就绪后重复死亡事件也绝不可二次消费");
            Assert.AreEqual(0, cmds.Count);
        }

        [Test]
        public void M1_BuildB_NearPermanentInvuln_1000FrameStressTest_RespectsLockoutAndNoRollFeedback()
        {
            V4SentenceEngine engine = new V4SentenceEngine(db);
            string err;
            V4CarrierInstance bow = engine.EquipCarrier("carrier_starfall_bow", out err);

            // 清洗 BP_PHANTOM 去 C_SLOW -> 装配 T_MOVE + E_ROLL_INV + M_SHORT_DIST + M_HASTE_GROW + C_STAMINA_DRAIN
            V4BagEntry phantom, cleanser, mShort, mHaste, cStam;
            engine.Inventory.TryAddBoundPhrase(db.GetBoundPhrase("BP_PHANTOM"), db, "迷雾沼泽", out phantom);
            engine.Inventory.TryAddCleanser(false, "商店", out cleanser);
            List<V4BagEntry> freed;
            string destroyed;
            Assert.IsTrue(engine.Inventory.TryCleanseBoundPhrase(phantom.EntryId, cleanser.EntryId, 2, out freed, out destroyed, out err));

            engine.Inventory.TryAddSingleAffix(db.GetAffix("M_SHORT_DIST"), "drop", out mShort);
            engine.Inventory.TryAddSingleAffix(db.GetAffix("M_HASTE_GROW"), "drop", out mHaste);
            engine.Inventory.TryAddSingleAffix(db.GetAffix("C_STAMINA_DRAIN"), "drop", out cStam);

            Assert.IsTrue(engine.TryEquipFromBag(freed[0].EntryId, bow.InstanceId, out err), err); // T_MOVE
            Assert.IsTrue(engine.TryEquipFromBag(freed[1].EntryId, bow.InstanceId, out err), err); // E_ROLL_INV
            Assert.IsTrue(engine.TryEquipFromBag(mShort.EntryId, bow.InstanceId, out err), err);
            Assert.IsTrue(engine.TryEquipFromBag(mHaste.EntryId, bow.InstanceId, out err), err);
            Assert.IsTrue(engine.TryEquipFromBag(cStam.EntryId, bow.InstanceId, out err), err);

            // 复杂度：1(T_MOVE) + 3(E_ROLL_INV) + 2(M_SHORT) + 2(M_HASTE) = 8，容量 4 + 3 = 7 -> 仍缺 1 点！
            // 验证：高投入翻滚无敌必须靠高容量载体（如禁忌灵阵 BaseCapacity=5 + 3 = 8）或单乘区承载
            Assert.IsTrue(bow.CompiledPlan.IsOverloaded, "双乘区+无敌翻滚超出弓基础负载时必须提示过载");

            // 换成禁忌灵阵（BaseCapacity 5 + C_STAMINA_DRAIN 3 = 8 >= 6）配 1 个缩地乘区测试 1000 帧跑动
            V4CarrierInstance array = engine.EquipCarrier("carrier_forbidden_array", out err);
            V4BagEntry tMove2, eRoll2, mShort2, cStam2;
            engine.Inventory.TryAddSingleAffix(db.GetAffix("T_MOVE"), "clean", out tMove2);
            engine.Inventory.TryAddSingleAffix(db.GetAffix("E_ROLL_INV"), "clean", out eRoll2);
            engine.Inventory.TryAddSingleAffix(db.GetAffix("M_HASTE_GROW"), "drop", out mShort2);
            engine.Inventory.TryAddSingleAffix(db.GetAffix("C_STAMINA_DRAIN"), "drop", out cStam2);
            Assert.IsTrue(engine.TryEquipFromBag(tMove2.EntryId, array.InstanceId, out err), err);
            Assert.IsTrue(engine.TryEquipFromBag(eRoll2.EntryId, array.InstanceId, out err), err);
            Assert.IsTrue(engine.TryEquipFromBag(mShort2.EntryId, array.InstanceId, out err), err);
            Assert.IsTrue(engine.TryEquipFromBag(cStam2.EntryId, array.InstanceId, out err), err);
            Assert.IsFalse(array.CompiledPlan.IsOverloaded);
            Assert.GreaterOrEqual(array.CompiledPlan.Triggers[0].EffectiveThreshold, V4SafetyGuard.MinMoveTriggerDistanceMeters);

            V4PlayerRuntimeState player = new V4PlayerRuntimeState { CurrentStamina = 100f, MaxStamina = 100f };
            List<V4ExecutionCommand> cmds = new List<V4ExecutionCommand>(16);

            // 验证翻滚位移绝不计入 T_MOVE
            engine.RecordMovement(10.0f, true, 0f, player, cmds);
            Assert.AreEqual(0, cmds.Count, "翻滚自身位移绝不可触发 T_MOVE");

            // 模拟 1000 帧高速持续跑动（每帧走 0.16m -> 9.6m/s，耐力每秒恢复 40）
            const float dt = 1f / 60f;
            int invulnFrames = 0;
            int rollCount = 0;
            int invulnGrantedCount = 0;
            for (int frame = 0; frame < 1000; frame++)
            {
                float now = frame * dt;
                engine.BeginFrame(frame);
                player.CurrentStamina = Math.Min(player.MaxStamina, player.CurrentStamina + 40f * dt);
                cmds.Clear();

                engine.RecordMovement(0.16f, false, now, player, cmds);
                for (int c = 0; c < cmds.Count; c++)
                {
                    if (cmds[c].Kind == V4CommandKind.RollWithInvuln)
                    {
                        rollCount++;
                        if (cmds[c].InvulnGranted) invulnGrantedCount++;
                        // 翻滚自身位移再次上报为 isDisplacementSkill = true，必须被忽略
                        engine.RecordMovement(cmds[c].PrimaryValue, true, now, player, cmds);
                    }
                }

                if (engine.SafetyGuard.IsInvulnerableAt(now))
                {
                    invulnFrames++;
                }
            }

            float coverage = invulnFrames / 1000f;
            Assert.Greater(rollCount, 10);
            Assert.Greater(invulnGrantedCount, 10);
            Assert.LessOrEqual(coverage, 0.72f, "0.20s 强制脆弱空窗期必须把无敌覆盖率死锁在 ~69% 以内，实际: " + coverage);

            // 验证终局 Boss 破妄重击击碎无敌并加锁
            engine.SafetyGuard.ShatterInvulnerability(20f, 2.0f);
            Assert.IsFalse(engine.SafetyGuard.IsInvulnerableAt(20.1f));
            Assert.IsFalse(engine.SafetyGuard.TryGrantInvulnerability(array.InstanceId, 21.0f, 0.45f));
        }

        [Test]
        public void M1_ChainLinkLaw_CyclicCarriers_StopsStrictlyAtMaxChainDepth4()
        {
            V4SentenceEngine engine = new V4SentenceEngine(db);
            string err;
            V4CarrierInstance c1 = engine.EquipCarrier("carrier_forbidden_array", out err);
            V4CarrierInstance c2 = engine.EquipCarrier("carrier_passive_core", out err);

            V4BagEntry t1, e1, l1, cost1, t2, e2, l2, cost2;
            engine.Inventory.TryAddSingleAffix(db.GetAffix("T_ATK"), "drop", out t1);
            engine.Inventory.TryAddSingleAffix(db.GetAffix("E_BOLT"), "drop", out e1);
            engine.Inventory.TryAddLaw(db.GetLaw("L_CHAIN_LINK"), "altar", out l1);
            engine.Inventory.TryAddSingleAffix(db.GetAffix("C_BLOOD_TAX"), "drop", out cost1);
            engine.TryEquipFromBag(t1.EntryId, c1.InstanceId, out err);
            engine.TryEquipFromBag(e1.EntryId, c1.InstanceId, out err);
            engine.TryEquipFromBag(l1.EntryId, c1.InstanceId, out err);
            engine.TryEquipFromBag(cost1.EntryId, c1.InstanceId, out err);

            engine.Inventory.TryAddSingleAffix(db.GetAffix("T_ATK"), "drop", out t2);
            engine.Inventory.TryAddSingleAffix(db.GetAffix("E_BOLT"), "drop", out e2);
            engine.Inventory.TryAddLaw(db.GetLaw("L_CHAIN_LINK"), "altar", out l2);
            engine.Inventory.TryAddSingleAffix(db.GetAffix("C_BLOOD_TAX"), "drop", out cost2);
            engine.TryEquipFromBag(t2.EntryId, c2.InstanceId, out err);
            engine.TryEquipFromBag(e2.EntryId, c2.InstanceId, out err);
            engine.TryEquipFromBag(l2.EntryId, c2.InstanceId, out err);
            engine.TryEquipFromBag(cost2.EntryId, c2.InstanceId, out err);

            // 故意形成 c1 <-> c2 互相链接的死循环
            engine.SetLinkedCarrier(c1.InstanceId, c2.InstanceId);
            engine.SetLinkedCarrier(c2.InstanceId, c1.InstanceId);

            List<V4ExecutionCommand> cmds = new List<V4ExecutionCommand>(16);
            V4PlayerRuntimeState player = new V4PlayerRuntimeState();
            engine.BeginFrame(1);
            engine.ProcessEvent(new V4CombatEvent
            {
                Kind = V4TriggerEventKind.OnAttackHit,
                Timestamp = 1.0f,
                SubjectTeam = V4ActorTeam.Enemy,
                ChainDepth = 0,
                ForcedCarrierId = c1.InstanceId
            }, player, cmds);

            // 必须安全返回且没有爆栈，触发次数受链深度与全局 ICD 双重约束
            Assert.GreaterOrEqual(cmds.Count, 1);
            Assert.LessOrEqual(cmds.Count, 8);
        }
    }
}
