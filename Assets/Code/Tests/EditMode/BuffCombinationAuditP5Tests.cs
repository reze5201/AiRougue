using System;
using System.Collections.Generic;
using System.IO;
using AiRougue.Core.Buff.Assembly;
using AiRougue.Core.Buff.Element;
using AiRougue.Core.Buff.Engine;
using AiRougue.Core.Buff.Pool;
using AiRougue.Core.Buff.Synergy;
using AiRougue.Core.Combat;
using AiRougue.Core.Data;
using AiRougue.Core.Run;
using AiRougue.Core.Stats;
using NUnit.Framework;
using UnityEngine;

namespace AiRougue.Tests.EditMode
{
    /// <summary>
    /// P5 重点验收测试：端到端核查全部 140 件 Buff、9 个修饰器、跨触发器 E_trigger、
    /// 套装/状态增伤/冻结/元素风暴、代价与元效果联动，以及 3 职业 30 局蒙特卡洛构筑回归。
    /// </summary>
    [TestFixture]
    public class BuffCombinationAuditP5Tests
    {
        private GameConfigDatabase db;

        [SetUp]
        public void SetUp()
        {
            db = ConfigLoader.LoadFromDirectory(FindConfigDirectory());
        }

        // ==================== 1. 140 件全量无异常获取核查 ====================

        [TestCase("char_melee")]
        [TestCase("char_archer")]
        [TestCase("char_mage")]
        public void Audit_AcquireAll140Items_NeverThrowsAndCombosRespondToEvents(string characterId)
        {
            MockCombatWorldQuery query = new MockCombatWorldQuery(1);
            query.AddEnemy(2, new Vec3(1f, 0f, 0f), 500f);
            query.AddEnemy(3, new Vec3(2f, 0f, 1f), 500f);
            BuffEngine engine = CreateEngine(characterId, query, 2026);

            for (int i = 0; i < db.ItemList.Count; i++)
            {
                ItemDef item = db.ItemList[i];
                Assert.DoesNotThrow(delegate
                {
                    engine.AcquireItem(item, new ItemAcquireOptions
                    {
                        ChosenElement = (ElementType)(i % 8),
                        SpawnMicro = (i % 2 == 0)
                    });
                }, "获取条目时发生异常: " + item.Id);
            }

            Assert.AreEqual(140, engine.OwnedRecords.Count);
            Assert.LessOrEqual(engine.Synergies.ActiveResonances.Count, SynergySystem.ResonanceLimit);
            Assert.AreEqual(10, engine.Synergies.ActiveSynergies.Count, "持有全部效果原子后应激活全部 10 条以撒协同");

            List<CombatCommand> cmds = new List<CombatCommand>();
            Assert.DoesNotThrow(delegate
            {
                engine.ProcessEvent(new GameEvent { Kind = GameEventKind.OnRoomEnter, SourceActorId = 1, RoomId = 1, Position = Vec3.Zero }, cmds);
                engine.ProcessEvent(new GameEvent { Kind = GameEventKind.OnHit, SourceActorId = 1, TargetActorId = 2, ProjectileId = 10, Position = new Vec3(1f, 0f, 0f), Damage = 25f, IsCrit = true }, cmds);
                engine.ProcessEvent(new GameEvent { Kind = GameEventKind.OnCrit, SourceActorId = 1, TargetActorId = 2, ProjectileId = 10, Position = new Vec3(1f, 0f, 0f), Damage = 25f, IsCrit = true }, cmds);
                engine.ProcessEvent(new GameEvent { Kind = GameEventKind.OnHurt, SourceActorId = 2, TargetActorId = 1, Position = Vec3.Zero, Damage = 10f }, cmds);
                engine.Tick(1.1f, cmds);
            });

            Assert.Greater(cmds.Count, 5, "全量构筑在触发事件后应产出丰富的真实战斗指令");
        }

        // ==================== 2. E_trigger 跨触发器联动与重铸自愈 ====================

        [Test]
        public void Audit_ETrigger_FiresCrossTriggerComboAndRetargetsAfterReforge()
        {
            MockCombatWorldQuery query = new MockCombatWorldQuery(1);
            query.AddEnemy(2, Vec3.Zero, 200f);
            BuffEngine engine = CreateEngine("char_archer", query);

            // Combo A: T_kill + E_explode（本来只在击杀时触发）
            engine.AcquireItem(GetItem("T_kill"));
            OwnedItemRecord explodeRec = engine.AcquireItem(GetItem("E_explode"));
            ComboInstance explodeCombo = engine.Assembly.Combos[0];
            Assert.AreEqual("T_kill", explodeCombo.Trigger.DefId);

            // Combo B: T_hit + E_trigger(指向 Combo A)
            engine.AcquireItem(GetItem("T_hit"));
            engine.AcquireItem(GetItem("E_trigger"), new ItemAcquireOptions { TargetComboId = explodeCombo.ComboId });

            // 仅触发 OnHit（未击杀）：E_trigger 应跨触发器强制结算 Combo A 的 E_explode！
            List<CombatCommand> cmds = new List<CombatCommand>();
            engine.ProcessEvent(CreateHit(2, 15f), cmds);
            Assert.IsTrue(HasCommand(cmds, CombatCommandKind.SpawnAoeExplosion, "E_explode"),
                "T_hit + E_trigger 必须能跨触发器激发 T_kill + E_explode");

            // 添加 Combo C 后消耗掉 Combo A（模拟商店重铸）：E_trigger 应自动改指 Combo C 不悬空
            engine.AcquireItem(GetItem("E_shield"));
            ComboInstance shieldCombo = FindComboByEffect(engine.Assembly, "E_shield");
            Assert.IsNotNull(shieldCombo);

            Assert.IsTrue(engine.ConsumeOwnedRecord(explodeRec.RecordId));
            ComboInstance triggerCombo = FindComboByEffect(engine.Assembly, "E_trigger");
            Assert.IsNotNull(triggerCombo);
            Assert.AreEqual(shieldCombo.ComboId, triggerCombo.Effect.TargetComboId, "原目标被重铸消耗后，E_trigger 应自动改指存活组合");
        }

        // ==================== 3. 全部 9 个修饰器实效校验 ====================

        [Test]
        public void Audit_AllNineModifiers_ProduceMeasurableCombatChanges()
        {
            MockCombatWorldQuery query = new MockCombatWorldQuery(1);
            query.AddEnemy(2, Vec3.Zero, 300f);
            BuffEngine engine = CreateEngine("char_archer", query);

            // 1) M_range + M_damage_up + M_cooldown_down + M_extra_target + M_double_trigger
            engine.AcquireItem(GetItem("T_hit"));
            engine.AcquireItem(GetItem("E_explode"));
            ComboInstance explodeCombo = engine.Assembly.Combos[0];
            float baseIcd = explodeCombo.ComputeIcd(false, false, 1f);

            List<CombatCommand> beforeMods = new List<CombatCommand>();
            engine.ProcessEvent(CreateHit(2, 10f), beforeMods);
            CombatCommand baseExp = FindCommand(beforeMods, CombatCommandKind.SpawnAoeExplosion, "E_explode");

            engine.AcquireItem(GetItem("M_range"));
            engine.AcquireItem(GetItem("M_damage_up"));
            engine.AcquireItem(GetItem("M_cooldown_down"));
            Assert.AreEqual(3, explodeCombo.Modifiers.Count);
            Assert.AreEqual(baseIcd * 0.9f, explodeCombo.ComputeIcd(false, false, 1f), 0.0001f);

            engine.Tick(0.5f, new List<CombatCommand>());
            List<CombatCommand> afterMods = new List<CombatCommand>();
            engine.ProcessEvent(CreateHit(2, 10f), afterMods);
            CombatCommand modExp = FindCommand(afterMods, CombatCommandKind.SpawnAoeExplosion, "E_explode");

            Assert.AreEqual(baseExp.Radius * 1.2f, modExp.Radius, 0.001f, "M_range 必须放大爆炸半径 ×1.2");
            Assert.AreEqual(baseExp.Value * 1.15f, modExp.Value, 0.001f, "M_damage_up 必须放大爆炸伤害 ×1.15");

            // 2) M_extra_target + M_chance_up + M_double_trigger 挂到第二个组合
            engine.AcquireItem(GetItem("E_damage"));
            ComboInstance dmgCombo = FindComboByEffect(engine.Assembly, "E_damage");
            engine.AcquireItem(GetItem("M_extra_target"));
            engine.AcquireItem(GetItem("M_chance_up"));
            engine.AcquireItem(GetItem("M_double_trigger"));
            Assert.AreEqual(6, dmgCombo.MaxTargets);
            Assert.AreEqual(0.10f, dmgCombo.ComputeExtraResolveChance(false), 0.0001f);
            Assert.IsTrue(dmgCombo.HasDelayedEcho);

            // 3) M_duration_up + M_value_up 挂到 E_apply_state
            engine.AcquireItem(GetItem("E_apply_state"), new ItemAcquireOptions { ChosenElement = ElementType.Fire });
            ComboInstance elCombo = FindComboByEffect(engine.Assembly, "E_apply_state");
            engine.AcquireItem(GetItem("M_duration_up"));
            engine.AcquireItem(GetItem("M_value_up"));
            Assert.AreEqual(1.30f, elCombo.DurationMultiplier, 0.0001f);
            Assert.AreEqual(0.10f, elCombo.ElementValueBonus, 0.0001f);

            // 4) M_chain_depth 挂到带 [chain] 的 E_bounce
            engine.AcquireItem(GetItem("E_bounce"));
            ComboInstance bounceCombo = FindComboByEffect(engine.Assembly, "E_bounce");
            engine.AcquireItem(GetItem("M_chain_depth"));
            Assert.AreEqual(1, bounceCombo.ChainDepthBonus);
        }

        // ==================== 4. 元素终态风暴、冻结与套装增伤/范围 ====================

        [Test]
        public void Audit_FourElementStorm_And_IceFreezeShatter_And_SetAmplifiers()
        {
            // 1) 四元素终态「元素风暴」触发全屏爆发
            MockCombatWorldQuery q1 = new MockCombatWorldQuery(1);
            q1.AddEnemy(2, Vec3.Zero, 500f);
            BuffEngine stormEngine = CreateEngine("char_mage", q1);
            stormEngine.AcquireItem(GetItem("fire_attach"));
            stormEngine.AcquireItem(GetItem("ice_attach"));
            stormEngine.AcquireItem(GetItem("poison_attach"));
            stormEngine.AcquireItem(GetItem("shock_attach"));

            List<CombatCommand> stormCmds = new List<CombatCommand>();
            stormEngine.ProcessEvent(CreateHit(2, 15f), stormCmds);
            Assert.IsTrue(HasCommand(stormCmds, CombatCommandKind.SpawnAoeExplosion, "terminal_element_storm"),
                "火+冰+毒+电 必须真正触发元素风暴全屏 AOE");

            // 2) 冰+标记 施加冻结并下发 ApplyStun，且 set_ice 对冻结目标额外增伤 50%
            MockCombatWorldQuery q2 = new MockCombatWorldQuery(1);
            q2.AddEnemy(2, Vec3.Zero, 500f);
            BuffEngine iceEngine = CreateEngine("char_mage", q2);
            iceEngine.AcquireItem(GetItem("ice_attach"));
            iceEngine.AcquireItem(GetItem("mark_attach"));
            iceEngine.AcquireItem(GetItem("set_ice"));

            List<CombatCommand> firstHit = new List<CombatCommand>();
            iceEngine.ProcessEvent(CreateHit(2, 20f), firstHit);
            CombatCommand freezeStun = FindCommand(firstHit, CombatCommandKind.ApplyStun, "freeze");
            Assert.AreEqual(1.5f, freezeStun.Duration, 0.001f, "set_ice 应使冻结时长 +50%（1.0s → 1.5s）");
            Assert.IsTrue(iceEngine.HasActorStatus(2, StatusType.Freeze));

            List<CombatCommand> shatterHit = new List<CombatCommand>();
            iceEngine.ProcessEvent(CreateHit(2, 20f), shatterHit);
            CombatCommand shatterAmp = FindCommand(shatterHit, CombatCommandKind.DealDamage, "status_debuff_amp");
            Assert.AreEqual(10f, shatterAmp.Value, 0.001f, "set_ice 对冻结目标应追加 +50% 碎冰伤害");

            // 3) 毒套 set_poison 放大毒爆范围 +50% 且毒素持续不衰减
            MockCombatWorldQuery q3 = new MockCombatWorldQuery(1);
            q3.AddEnemy(2, Vec3.Zero, 500f);
            BuffEngine poisonEngine = CreateEngine("char_mage", q3);
            poisonEngine.AcquireItem(GetItem("poison_attach"));
            poisonEngine.AcquireItem(GetItem("mark_attach"));
            poisonEngine.AcquireItem(GetItem("set_poison"));

            List<CombatCommand> poisonHit = new List<CombatCommand>();
            poisonEngine.ProcessEvent(CreateHit(2, 15f), poisonHit);
            CombatCommand poisonMarkExp = FindCommand(poisonHit, CombatCommandKind.SpawnAoeExplosion, "reaction_poison_mark");
            Assert.AreEqual(3.0f, poisonMarkExp.Radius, 0.01f, "set_poison 应使毒标毒爆半径 2.0m × 1.5 = 3.0m");

            // 推进 10 秒，Toxin 不应衰减消失
            poisonEngine.Tick(10f, new List<CombatCommand>());
            Assert.IsTrue(poisonEngine.HasActorStatus(2, StatusType.Toxin), "set_poison 应保证毒素状态持续不衰减");
        }

        // ==================== 5. 元效果、代价豁免与协同深度联动 ====================

        [Test]
        public void Audit_RuleReverse_InstantResolve_StatRandomize_And_CostExempt()
        {
            // 1) rule_reverse 重定向 T_hit → OnHurt，不影响 T_crit
            MockCombatWorldQuery q = new MockCombatWorldQuery(1);
            q.AddEnemy(2, Vec3.Zero, 200f);
            BuffEngine engine = CreateEngine("char_archer", q);
            engine.AcquireItem(GetItem("T_hit"));
            engine.AcquireItem(GetItem("E_damage"));
            engine.AcquireItem(GetItem("T_crit"));
            engine.AcquireItem(GetItem("E_heal"));
            engine.AcquireItem(GetItem("rule_reverse"));

            List<CombatCommand> onHit = new List<CombatCommand>();
            engine.ProcessEvent(CreateHit(2, 10f), onHit);
            Assert.IsFalse(HasCommand(onHit, CombatCommandKind.DealDamage, "E_damage"), "rule_reverse 后 T_hit 不再监听 OnHit");

            List<CombatCommand> onHurt = new List<CombatCommand>();
            engine.ProcessEvent(new GameEvent { Kind = GameEventKind.OnHurt, SourceActorId = 2, TargetActorId = 1, Position = Vec3.Zero, Damage = 5f }, onHurt);
            Assert.IsTrue(HasCommand(onHurt, CombatCommandKind.DealDamage, "E_damage"), "rule_reverse 后 T_hit 应在 OnHurt 反击伤害来源");

            List<CombatCommand> onCrit = new List<CombatCommand>();
            engine.ProcessEvent(new GameEvent { Kind = GameEventKind.OnCrit, SourceActorId = 1, TargetActorId = 2, Position = Vec3.Zero, Damage = 10f, IsCrit = true }, onCrit);
            Assert.IsTrue(HasCommand(onCrit, CombatCommandKind.Heal, "E_heal"), "rule_reverse 不应影响 T_crit");

            // 2) instant_resolve 把燃烧 DoT 转为命中瞬间 0.6× 总伤
            BuffEngine instEngine = CreateEngine("char_mage", new MockCombatWorldQuery(1));
            instEngine.AcquireItem(GetItem("fire_attach"));
            instEngine.AcquireItem(GetItem("instant_resolve"));
            List<CombatCommand> instCmds = new List<CombatCommand>();
            instEngine.ProcessEvent(CreateHit(2, 10f), instCmds);
            Assert.IsTrue(HasCommand(instCmds, CombatCommandKind.DealDamage, "instant_dot_fire"));
            Assert.IsFalse(instEngine.HasActorStatus(2, StatusType.Burn), "instant_resolve 后不再挂持续燃烧状态");

            // 3) cost_enemy_speed + cost_exempt
            BuffEngine costEngine = CreateEngine("char_melee", new MockCombatWorldQuery(1));
            costEngine.AcquireItem(GetItem("cost_enemy_speed"));
            Assert.AreEqual(1.30f, costEngine.EnemySpeedMultiplier, 0.001f);
            costEngine.AcquireItem(GetItem("cost_exempt"));
            Assert.AreEqual(1.15f, costEngine.EnemySpeedMultiplier, 0.001f, "cost_exempt 应将挑衅敌人移速负面减半");

            // 4) stat_randomize 10 秒后交换两项加区 buff
            BuffEngine randEngine = CreateEngine("char_melee", new MockCombatWorldQuery(1), 777);
            randEngine.Stats.AddAdditive(StatType.Luck, 5f);
            randEngine.Stats.AddAdditive(StatType.MaxHp, 40f);
            randEngine.AcquireItem(GetItem("stat_randomize"));
            randEngine.Tick(10.1f, new List<CombatCommand>());
            Assert.AreEqual(40f, randEngine.Stats.GetAdditiveBonus(StatType.Luck), 0.001f);
            Assert.AreEqual(5f, randEngine.Stats.GetAdditiveBonus(StatType.MaxHp), 0.001f);
        }

        [Test]
        public void Audit_ElementalBurstSynergy_And_ActiveGuardianResonance()
        {
            MockCombatWorldQuery query = new MockCombatWorldQuery(1);
            query.AddEnemy(2, Vec3.Zero, 300f);
            BuffEngine engine = CreateEngine("char_mage", query);

            // syn_elemental_burst（E_apply_state + E_explode）
            engine.AcquireItem(GetItem("T_hit"));
            engine.AcquireItem(GetItem("E_explode"));
            engine.AcquireItem(GetItem("E_apply_state"), new ItemAcquireOptions { ChosenElement = ElementType.Fire });
            Assert.IsTrue(engine.Synergies.HasSynergy("syn_elemental_burst"));

            // 再补 2 个不触发冰火/爆燃/导电共鸣的元素（流血+标记）+ 2 主动，确保精准触发 res_guardian（元素护壁）+ T_active_use 联动
            engine.AcquireItem(GetItem("bleed_attach"));
            engine.AcquireItem(GetItem("mark_attach"));
            engine.AcquireItem(GetItem("active_heal"));
            engine.AcquireItem(GetItem("active_nuke"));
            engine.AcquireItem(GetItem("T_active_use"));
            engine.AcquireItem(GetItem("E_shield"));

            Assert.IsTrue(engine.Synergies.HasResonance("res_guardian"));

            List<CombatCommand> activeCmds = new List<CombatCommand>();
            Assert.IsTrue(engine.UseActiveSlot(1, Vec3.Zero, activeCmds)); // active_nuke
            Assert.IsTrue(HasCommand(activeCmds, CombatCommandKind.DealDamage, "active_nuke"));
            Assert.IsTrue(HasCommand(activeCmds, CombatCommandKind.AddShield, "E_shield"), "使用主动应触发 T_active_use + E_shield");
            Assert.GreaterOrEqual(CountReactionCommands(activeCmds), 2, "active_nuke + res_guardian 应对敌人结算元素链反应");
        }

        // ==================== 6. 3 职业 × 10 局 = 30 局完整蒙特卡洛回归 ====================

        [Test]
        public void Regression_ThirtyFullRunsAcrossThreeClasses_ZeroCrashesAndConsistentPowerGrowth()
        {
            string[] classes = new[] { "char_melee", "char_archer", "char_mage" };
            int totalRuns = 0;
            int totalCombos = 0;
            int runsWithSynergyOrResonance = 0;
            float sumEarlyPower = 0f;
            float sumLatePower = 0f;

            for (int c = 0; c < classes.Length; c++)
            {
                for (int r = 0; r < 10; r++)
                {
                    int seed = 5000 + c * 100 + r;
                    System.Random picker = new System.Random(seed + 17);
                    MockCombatWorldQuery query = new MockCombatWorldQuery(1);
                    query.AddEnemy(2, new Vec3(1f, 0f, 0f), 1000f);
                    query.AddEnemy(3, new Vec3(2f, 0f, 1f), 1000f);

                    RunSession session = new RunSession(db);
                    session.StartRun(classes[c], seed, query, 120);
                    BuffEngine engine = session.BuffEngine;
                    HashSet<string> exhaustPicked = new HashSet<string>(StringComparer.Ordinal);

                    float earlyPower = MeasureBurstDamage(engine, 2);

                    for (int draw = 1; draw <= 30; draw++)
                    {
                        PoolDrawResult offer = engine.DrawThreeChoices();
                        Assert.IsNotNull(offer);
                        Assert.LessOrEqual(engine.PoolDrawer.FormPoolDrawsUsed, PoolDrawer.FormPoolLimit,
                            "形态池每局最多 2 次上限被突破");

                        if (offer.Choices.Count == 0)
                        {
                            continue;
                        }

                        // 验证 exhaust 条目绝不会重复出现
                        for (int k = 0; k < offer.Choices.Count; k++)
                        {
                            Assert.IsFalse(exhaustPicked.Contains(offer.Choices[k].Id),
                                "已 exhaust 条目重复进池: " + offer.Choices[k].Id);
                        }

                        ItemDef chosen = offer.Choices[picker.Next(offer.Choices.Count)];
                        if (chosen.Exhaust)
                        {
                            exhaustPicked.Add(chosen.Id);
                        }

                        engine.AcquireItem(chosen, new ItemAcquireOptions
                        {
                            ChosenElement = (ElementType)(draw % 8),
                            SpawnMicro = (draw % 2 == 0)
                        });

                        Assert.LessOrEqual(engine.Synergies.ActiveResonances.Count, SynergySystem.ResonanceLimit,
                            "双生共鸣上限 2 被突破");

                        // 第 15 抽时顺便回归一次商店高一阶重铸
                        if (draw == 15 && engine.OwnedRecords.Count >= 2)
                        {
                            session.AddGold(200);
                            ReforgeResult reforge = session.TryReforge(
                                engine.OwnedRecords[0].RecordId,
                                engine.OwnedRecords[1].RecordId);
                            if (reforge.Success && reforge.Choices.Count > 0)
                            {
                                engine.AcquireItem(reforge.Choices[0]);
                            }
                        }

                        // 模拟推进时间与进房/战斗，确保无异常死循环
                        List<CombatCommand> simCmds = new List<CombatCommand>();
                        engine.Tick(1.0f, simCmds);
                        if (draw % 5 == 0)
                        {
                            engine.ProcessEvent(new GameEvent { Kind = GameEventKind.OnRoomEnter, SourceActorId = 1, RoomId = draw, Position = Vec3.Zero }, simCmds);
                            engine.ProcessEvent(CreateHit(2, engine.Stats.GetFinal(StatType.AttackDamage)), simCmds);
                        }
                    }

                    float latePower = MeasureBurstDamage(engine, 2);
                    sumEarlyPower += earlyPower;
                    sumLatePower += latePower;
                    totalCombos += engine.Assembly.Combos.Count;
                    if (engine.Synergies.ActiveResonances.Count > 0 || engine.Synergies.ActiveSynergies.Count > 0)
                    {
                        runsWithSynergyOrResonance++;
                    }

                    totalRuns++;
                }
            }

            Assert.AreEqual(30, totalRuns);
            Assert.Greater(totalCombos / (float)totalRuns, 2.5f, "30 抽平均有效组合数应 ≥ 2.5");
            Assert.Greater(sumLatePower, sumEarlyPower * 1.5f, "30 抽末期输出应明显高于初期基础输出（构筑成长有效）");
            Assert.Greater(runsWithSynergyOrResonance, 0, "30 局模拟中应自然触发共鸣或协同");
        }

        // ==================== Helpers ====================

        private float MeasureBurstDamage(BuffEngine engine, int targetId)
        {
            List<CombatCommand> cmds = new List<CombatCommand>();
            engine.Tick(2.0f, cmds);
            cmds.Clear();

            float baseAtk = engine.Stats.GetFinal(StatType.AttackDamage);
            engine.ProcessEvent(new GameEvent
            {
                Kind = GameEventKind.OnHit,
                SourceActorId = 1,
                TargetActorId = targetId,
                ProjectileId = 1,
                Position = new Vec3(1f, 0f, 0f),
                Damage = baseAtk,
                IsCrit = true
            }, cmds);
            engine.ProcessEvent(new GameEvent
            {
                Kind = GameEventKind.OnCrit,
                SourceActorId = 1,
                TargetActorId = targetId,
                ProjectileId = 1,
                Position = new Vec3(1f, 0f, 0f),
                Damage = baseAtk,
                IsCrit = true
            }, cmds);

            float total = baseAtk;
            for (int i = 0; i < cmds.Count; i++)
            {
                if (cmds[i].Kind == CombatCommandKind.DealDamage || cmds[i].Kind == CombatCommandKind.SpawnAoeExplosion)
                {
                    total += cmds[i].Value;
                }
            }

            return total;
        }

        private ItemDef GetItem(string id)
        {
            ItemDef item;
            Assert.IsTrue(db.TryGetItem(id, out item), "缺少条目: " + id);
            return item;
        }

        private BuffEngine CreateEngine(string charId, ICombatWorldQuery query, int seed = 12345)
        {
            CharacterDef c;
            Assert.IsTrue(db.TryGetCharacter(charId, out c));
            return new BuffEngine(db, c, query, seed);
        }

        private static GameEvent CreateHit(int targetId, float dmg)
        {
            return new GameEvent
            {
                Kind = GameEventKind.OnHit,
                SourceActorId = 1,
                TargetActorId = targetId,
                ProjectileId = 1,
                Position = Vec3.Zero,
                Damage = dmg
            };
        }

        private static bool HasCommand(List<CombatCommand> cmds, CombatCommandKind kind, string param)
        {
            for (int i = 0; i < cmds.Count; i++)
            {
                if (cmds[i].Kind == kind && cmds[i].StringParam == param)
                {
                    return true;
                }
            }

            return false;
        }

        private static CombatCommand FindCommand(List<CombatCommand> cmds, CombatCommandKind kind, string param)
        {
            for (int i = 0; i < cmds.Count; i++)
            {
                if (cmds[i].Kind == kind && cmds[i].StringParam == param)
                {
                    return cmds[i];
                }
            }

            Assert.Fail("未找到预期指令: " + kind + " (" + param + ")");
            return default(CombatCommand);
        }

        private static int CountReactionCommands(List<CombatCommand> cmds)
        {
            int count = 0;
            for (int i = 0; i < cmds.Count; i++)
            {
                if (!string.IsNullOrEmpty(cmds[i].StringParam) && cmds[i].StringParam.StartsWith("reaction_", StringComparison.Ordinal))
                {
                    count++;
                }
            }

            return count;
        }

        private static ComboInstance FindComboByEffect(PartAssembly assembly, string effectId)
        {
            for (int i = 0; i < assembly.Combos.Count; i++)
            {
                if (assembly.Combos[i].Effect != null && assembly.Combos[i].Effect.Def != null && assembly.Combos[i].Effect.Def.Id == effectId)
                {
                    return assembly.Combos[i];
                }
            }

            return null;
        }

        private static string FindConfigDirectory()
        {
            string projectRoot = Path.GetDirectoryName(Application.dataPath);
            if (!string.IsNullOrEmpty(projectRoot))
            {
                string candidate = Path.Combine(projectRoot, "Assets", "StreamingAssets", "Config");
                if (Directory.Exists(candidate))
                {
                    return candidate;
                }
            }

            Assert.Fail("未找到配置目录 Assets/StreamingAssets/Config");
            return null;
        }
    }
}
