using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using AiRougue.Core.Buff.Active;
using AiRougue.Core.Buff.Engine;
using AiRougue.Core.Buff.Synergy;
using AiRougue.Core.Combat;
using AiRougue.Core.Data;
using AiRougue.Core.Meta;
using AiRougue.Core.Run;
using AiRougue.Core.Stats;
using NUnit.Framework;
using UnityEngine;

namespace AiRougue.Tests.EditMode
{
    [TestFixture]
    public class BuffFullP4Tests
    {
        private static readonly string[] AllPoolNames = new string[]
        {
            "part", "modifier", "element", "stat", "familiar", "form", "active", "meta", "set"
        };

        private GameConfigDatabase db;

        [SetUp]
        public void SetUp()
        {
            db = ConfigLoader.LoadFromDirectory(FindConfigDirectory());
        }

        // ==================== 全量 140 件配置 ====================

        [Test]
        public void Config_Loads140Items_AndAllNinePoolsNonEmpty()
        {
            Assert.AreEqual(140, db.Items.Count);
            Assert.AreEqual(140, db.ItemList.Count);

            HashSet<string> ids = new HashSet<string>(StringComparer.Ordinal);
            Dictionary<string, int> poolCounts = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < db.ItemList.Count; i++)
            {
                ItemDef item = db.ItemList[i];
                Assert.IsNotNull(item);
                Assert.IsTrue(ids.Add(item.Id), "存在重复条目 ID: " + item.Id);
                Assert.IsFalse(string.IsNullOrEmpty(item.Kind));
                Assert.IsFalse(string.IsNullOrEmpty(item.Subkind));
                Assert.IsFalse(string.IsNullOrEmpty(item.Pool));
                Assert.IsFalse(string.IsNullOrEmpty(item.Name));
                Assert.IsFalse(string.IsNullOrEmpty(item.Description));
                Assert.IsTrue((int)item.Rarity >= 1 && (int)item.Rarity <= 4);
                Assert.IsNotNull(item.Tags);
                Assert.IsNotNull(item.AppTags);
                Assert.IsNotNull(item.Selector);
                Assert.IsNotNull(item.IconId);
                Assert.IsNotNull(item.Params);

                int count;
                poolCounts.TryGetValue(item.Pool, out count);
                poolCounts[item.Pool] = count + 1;
            }

            for (int i = 0; i < AllPoolNames.Length; i++)
            {
                string poolName = AllPoolNames[i];
                Assert.IsTrue(poolCounts.ContainsKey(poolName), "池子为空: " + poolName);
                Assert.Greater(poolCounts[poolName], 0, "池子为空: " + poolName);
            }

            ItemDef activeHeal;
            Assert.IsTrue(db.TryGetItem("active_heal", out activeHeal));
            Assert.AreEqual("active", activeHeal.Pool);
            CollectionAssert.Contains(activeHeal.Tags, "active");

            ItemDef formOrbital;
            Assert.IsTrue(db.TryGetItem("form_orbital", out formOrbital));
            Assert.AreEqual("form", formOrbital.Pool);
            Assert.IsTrue(formOrbital.Params.ContainsKey("formTags"));
            CollectionAssert.AreEqual(new[] { "orbit", "aoe" }, JsonReader.GetStringList(formOrbital.Params, "formTags"));

            ItemDef setActive;
            Assert.IsTrue(db.TryGetItem("set_active", out setActive));
            Assert.AreEqual("set", setActive.Pool);
            Assert.AreEqual(Rarity.Rare, setActive.Rarity);

            ItemDef overload;
            Assert.IsTrue(db.TryGetItem("element_overload", out overload));
            Assert.AreEqual("meta", overload.Pool);
            Assert.AreEqual(Rarity.Epic, overload.Rarity);
        }

        // ==================== 10 条以撒式两两专属协同 ====================

        [Test]
        public void Synergy_TauntBomb_EmitsExplosionAlongsideStun()
        {
            MockCombatWorldQuery query = new MockCombatWorldQuery(1);
            query.AddEnemy(2, Vec3.Zero, 100f);
            BuffEngine engine = CreateEngine("char_archer", query);

            engine.AcquireItem(GetItem("T_hurt"));
            engine.AcquireItem(GetItem("E_taunt"));
            engine.AcquireItem(GetItem("E_explode"));

            Assert.IsTrue(engine.Synergies.HasSynergy("syn_taunt_bomb"));

            List<CombatCommand> commands = new List<CombatCommand>();
            engine.ProcessEvent(CreateEvent(GameEventKind.OnHurt, 2), commands);

            Assert.AreEqual(1, CountCommands(commands, CombatCommandKind.ApplyStun));
            CombatCommand explosion;
            Assert.IsTrue(TryFindCommand(commands, CombatCommandKind.SpawnAoeExplosion, "syn_taunt_bomb", out explosion));
            Assert.AreEqual(3.2f, explosion.Radius, 0.0001f);
            Assert.Greater(explosion.Value, 0f);
        }

        [Test]
        public void Synergy_HolyBulwark_HealAddsShieldAndShieldHeals()
        {
            BuffEngine engine = CreateEngine("char_archer", new MockCombatWorldQuery(1));

            engine.AcquireItem(GetItem("T_hurt"));
            engine.AcquireItem(GetItem("E_heal"));
            engine.AcquireItem(GetItem("T_hit"));
            engine.AcquireItem(GetItem("E_shield"));

            Assert.IsTrue(engine.Synergies.HasSynergy("syn_holy_bulwark"));

            List<CombatCommand> hurtCommands = new List<CombatCommand>();
            engine.ProcessEvent(CreateEvent(GameEventKind.OnHurt, 1), hurtCommands);

            CombatCommand healShield;
            Assert.IsTrue(TryFindCommand(hurtCommands, CombatCommandKind.AddShield, "syn_holy_bulwark", out healShield));
            Assert.AreEqual(2f, healShield.Value, 0.0001f);

            List<CombatCommand> hitCommands = new List<CombatCommand>();
            engine.ProcessEvent(CreateHitEvent(2), hitCommands);

            CombatCommand shieldHeal;
            Assert.IsTrue(TryFindCommand(hitCommands, CombatCommandKind.Heal, "syn_holy_bulwark", out shieldHeal));
            Assert.Greater(shieldHeal.Value, 0f);
        }

        [Test]
        public void Synergy_Ironwall_BlockChargeGrantsTenBonusShield()
        {
            BuffEngine engine = CreateEngine("char_archer", new MockCombatWorldQuery(1));

            engine.AcquireItem(GetItem("T_hurt"));
            engine.AcquireItem(GetItem("E_block"));
            engine.AcquireItem(GetItem("E_shield"));

            Assert.IsTrue(engine.Synergies.HasSynergy("syn_ironwall"));

            List<CombatCommand> commands = new List<CombatCommand>();
            engine.ProcessEvent(CreateEvent(GameEventKind.OnHurt, 1), commands);
            Assert.IsTrue(engine.HasBlockCharge);

            float bonusShield;
            bool consumed = engine.TryConsumeBlockCharge(out bonusShield);
            Assert.IsTrue(consumed);
            Assert.AreEqual(10f, bonusShield, 0.0001f);
            Assert.IsFalse(engine.HasBlockCharge);
        }

        [Test]
        public void Synergy_Cluster_ProjectileHitEmitsExplosion()
        {
            MockCombatWorldQuery query = new MockCombatWorldQuery(1);
            query.AddEnemy(2, Vec3.Zero, 100f);
            BuffEngine engine = CreateEngine("char_archer", query);

            engine.AcquireItem(GetItem("E_split"));
            engine.AcquireItem(GetItem("E_explode"));
            Assert.IsTrue(engine.Synergies.HasSynergy("syn_cluster"));

            GameEvent hit = new GameEvent
            {
                Kind = GameEventKind.OnHit,
                SourceActorId = 1,
                TargetActorId = 2,
                ProjectileId = 7,
                Position = Vec3.Zero,
                Damage = 20f
            };
            List<CombatCommand> commands = new List<CombatCommand>();
            engine.ProcessEvent(hit, commands);

            CombatCommand explosion;
            Assert.IsTrue(TryFindCommand(commands, CombatCommandKind.SpawnAoeExplosion, "syn_cluster", out explosion));
            Assert.AreEqual(1.8f, explosion.Radius, 0.0001f);
            Assert.AreEqual(7f, explosion.Value, 0.0001f);
        }

        [Test]
        public void Synergy_ProjectileModifiers_ReflectAllFourSynergies()
        {
            BuffEngine plainEngine = CreateEngine("char_archer", new MockCombatWorldQuery(1));
            ProjectileModifierSnapshot plain = plainEngine.GetProjectileModifiers();
            Assert.AreEqual(0, plain.ExtraPierce);
            Assert.AreEqual(0, plain.ExtraBounce);
            Assert.IsFalse(plain.SplitNoDamagePenalty);
            Assert.IsFalse(plain.BounceBombActive);

            BuffEngine engine = CreateEngine("char_archer", new MockCombatWorldQuery(1));
            engine.AcquireItem(GetItem("E_pierce"));
            engine.AcquireItem(GetItem("E_split"));
            engine.AcquireItem(GetItem("E_return"));
            engine.AcquireItem(GetItem("E_bounce"));
            engine.AcquireItem(GetItem("E_explode"));

            Assert.IsTrue(engine.Synergies.HasSynergy("syn_split_pierce"));
            Assert.IsTrue(engine.Synergies.HasSynergy("syn_pierce_return"));
            Assert.IsTrue(engine.Synergies.HasSynergy("syn_boomerang"));
            Assert.IsTrue(engine.Synergies.HasSynergy("syn_bounce_bomb"));

            ProjectileModifierSnapshot modifiers = engine.GetProjectileModifiers();
            Assert.AreEqual(3, modifiers.ExtraPierce);
            Assert.AreEqual(1, modifiers.ExtraBounce);
            Assert.IsTrue(modifiers.SplitNoDamagePenalty);
            Assert.IsTrue(modifiers.BounceBombActive);
        }

        [Test]
        public void Synergy_BombFamiliar_FamiliarHitEmitsExplosion()
        {
            BuffEngine engine = CreateEngine("char_archer", new MockCombatWorldQuery(1));
            engine.AcquireItem(GetItem("E_spawn"));
            engine.AcquireItem(GetItem("E_explode"));
            Assert.IsTrue(engine.Synergies.HasSynergy("syn_bomb_familiar"));

            GameEvent familiarHit = new GameEvent
            {
                Kind = GameEventKind.OnHit,
                SourceActorId = 1,
                TargetActorId = 2,
                Position = Vec3.Zero,
                Damage = 20f,
                Tag = "familiar_hit"
            };
            List<CombatCommand> commands = new List<CombatCommand>();
            engine.ProcessEvent(familiarHit, commands);

            CombatCommand explosion;
            Assert.IsTrue(TryFindCommand(commands, CombatCommandKind.SpawnAoeExplosion, "syn_bomb_familiar", out explosion));
            Assert.AreEqual(1.8f, explosion.Radius, 0.0001f);
            Assert.AreEqual(10f, explosion.Value, 0.0001f);
            Assert.AreEqual(1, CountCommands(commands, CombatCommandKind.SpawnAoeExplosion));
        }

        // ==================== 双生共鸣上限与实战效果 ====================

        [Test]
        public void Resonance_ResCrit_AddsCritDamageAndHomingBolts()
        {
            BuffEngine engine = CreateEngine("char_archer", new MockCombatWorldQuery(1));
            Assert.AreEqual(1.75f, engine.Stats.GetFinal(StatType.CritDamage), 0.0001f);

            engine.AcquireItem(GetItem("T_crit"));
            engine.AcquireItem(GetItem("E_damage"));

            Assert.IsTrue(engine.Synergies.HasResonance("res_crit"));
            Assert.AreEqual(1.90f, engine.Stats.GetFinal(StatType.CritDamage), 0.0001f);

            GameEvent crit = new GameEvent
            {
                Kind = GameEventKind.OnCrit,
                SourceActorId = 1,
                TargetActorId = 2,
                Position = Vec3.Zero,
                Damage = 10f,
                IsCrit = true
            };
            List<CombatCommand> commands = new List<CombatCommand>();
            engine.ProcessEvent(crit, commands);

            CombatCommand bolts;
            Assert.IsTrue(TryFindCommand(commands, CombatCommandKind.SpawnHomingBolts, "res_crit", out bolts));
            Assert.AreEqual(2f, bolts.Radius, 0.0001f);
            Assert.AreEqual(engine.Stats.GetFinal(StatType.AttackDamage) * 0.6f, bolts.Value, 0.0001f);
        }

        [Test]
        public void Resonance_ResThorns_OnHurtEmitsExplosion()
        {
            BuffEngine engine = CreateEngine("char_archer", new MockCombatWorldQuery(1));
            engine.AcquireItem(GetItem("T_hurt"));
            engine.AcquireItem(GetItem("E_shield"));

            Assert.IsTrue(engine.Synergies.HasResonance("res_thorns"));

            List<CombatCommand> commands = new List<CombatCommand>();
            engine.ProcessEvent(CreateEvent(GameEventKind.OnHurt, 1), commands);

            CombatCommand explosion;
            Assert.IsTrue(TryFindCommand(commands, CombatCommandKind.SpawnAoeExplosion, "res_thorns", out explosion));
            Assert.AreEqual(3.5f, explosion.Radius, 0.0001f);
            Assert.AreEqual(engine.Stats.GetFinal(StatType.AttackDamage) * 1.5f, explosion.Value, 0.0001f);
        }

        [Test]
        public void Resonance_ResOvercharge_ReducesIcdByTwentyPercent()
        {
            BuffEngine engine = CreateEngine("char_melee", new MockCombatWorldQuery(1));
            for (int i = 0; i < 7; i++)
            {
                engine.AcquireItem(GetItem("E_damage"));
            }

            Assert.IsFalse(engine.Synergies.HasResonance("res_overcharge"));
            Assert.AreEqual(7, engine.Assembly.Combos.Count);
            float icdBefore = engine.Assembly.Combos[0].ComputeIcd(false, false, 1f);
            Assert.AreEqual(0.30f, icdBefore, 0.0001f);

            engine.AcquireItem(GetItem("E_damage"));
            Assert.AreEqual(8, engine.Assembly.Combos.Count);
            Assert.IsTrue(engine.Synergies.HasResonance("res_overcharge"));

            float icdAfter = engine.Assembly.Combos[0].ComputeIcd(false, true, 1f);
            Assert.AreEqual(0.24f, icdAfter, 0.0001f);

            List<CombatCommand> firstHit = new List<CombatCommand>();
            engine.ProcessEvent(CreateHitEvent(2), firstHit);
            Assert.AreEqual(8, CountCommands(firstHit, CombatCommandKind.DealDamage));

            List<CombatCommand> tickCommands = new List<CombatCommand>();
            engine.Tick(0.25f, tickCommands);
            List<CombatCommand> secondHit = new List<CombatCommand>();
            engine.ProcessEvent(CreateHitEvent(2), secondHit);
            Assert.AreEqual(8, CountCommands(secondHit, CombatCommandKind.DealDamage));
        }

        [Test]
        public void Resonance_ActiveCountNeverExceedsTwo()
        {
            Assert.AreEqual(2, SynergySystem.ResonanceLimit);

            BuffEngine engine = CreateEngine("char_archer", new MockCombatWorldQuery(1));
            engine.AcquireItem(GetItem("T_crit"));
            engine.AcquireItem(GetItem("E_damage"));
            engine.AcquireItem(GetItem("T_hurt"));
            engine.AcquireItem(GetItem("E_shield"));

            Assert.IsTrue(engine.Synergies.HasResonance("res_crit"));
            Assert.IsTrue(engine.Synergies.HasResonance("res_thorns"));
            Assert.AreEqual(2, engine.Synergies.ActiveResonances.Count);

            for (int i = 0; i < 6; i++)
            {
                engine.AcquireItem(GetItem("E_damage"));
            }

            Assert.GreaterOrEqual(engine.Assembly.Combos.Count, 8);
            Assert.AreEqual(SynergySystem.ResonanceLimit, engine.Synergies.ActiveResonances.Count);
            Assert.IsFalse(engine.Synergies.HasResonance("res_overcharge"));
        }

        // ==================== 主动道具充能与执行 ====================

        [Test]
        public void ActiveItemManager_EquipConsumeAndCharge()
        {
            ActiveItemManager manager = new ActiveItemManager();
            Assert.AreEqual(ActiveItemManager.DefaultSlotLimit, manager.MaxSlots);

            ActiveSlot healSlot = manager.Equip(GetItem("active_heal"));
            Assert.IsNotNull(healSlot);
            Assert.AreEqual(4, healSlot.BaseMaxCharge);
            Assert.AreEqual(4, healSlot.CurrentCharge);
            Assert.IsTrue(healSlot.IsReady(false));
            Assert.AreEqual(3, healSlot.GetEffectiveMaxCharge(true));

            ItemDef used;
            Assert.IsTrue(manager.TryConsumeCharge(0, false, out used));
            Assert.AreEqual("active_heal", used.Id);
            Assert.AreEqual(0, healSlot.CurrentCharge);
            Assert.IsFalse(manager.TryConsumeCharge(0, false, out used));

            manager.ChargeOnRoomCleared(false, 1);
            Assert.AreEqual(1, healSlot.CurrentCharge);
            Assert.IsFalse(healSlot.IsReady(false));

            manager.ExpandSlotLimit();
            Assert.AreEqual(ActiveItemManager.ExpandedSlotLimit, manager.MaxSlots);
            manager.Equip(GetItem("active_time_stop"));
            manager.Equip(GetItem("active_summon_swarm"));
            Assert.AreEqual(3, manager.Slots.Count);
        }

        [Test]
        public void BuffEngine_ActiveItems_HealAndTimeStopEmitCommands()
        {
            BuffEngine engine = CreateEngine("char_mage", new MockCombatWorldQuery(1));
            engine.AcquireItem(GetItem("active_heal"));
            engine.AcquireItem(GetItem("active_time_stop"));
            Assert.AreEqual(2, engine.ActiveItems.Slots.Count);
            Assert.AreEqual(4, engine.ActiveItems.Slots[0].CurrentCharge);
            Assert.AreEqual(6, engine.ActiveItems.Slots[1].CurrentCharge);

            List<CombatCommand> healCommands = new List<CombatCommand>();
            Assert.IsTrue(engine.UseActiveSlot(0, Vec3.Zero, healCommands));
            CombatCommand heal;
            Assert.IsTrue(TryFindCommand(healCommands, CombatCommandKind.Heal, "active_heal", out heal));
            Assert.AreEqual(engine.Stats.GetFinal(StatType.MaxHp) * 0.5f, heal.Value, 0.0001f);
            Assert.AreEqual(0, engine.ActiveItems.Slots[0].CurrentCharge);

            List<CombatCommand> notReadyCommands = new List<CombatCommand>();
            Assert.IsFalse(engine.UseActiveSlot(0, Vec3.Zero, notReadyCommands));
            Assert.AreEqual(0, notReadyCommands.Count);

            List<CombatCommand> timeStopCommands = new List<CombatCommand>();
            Assert.IsTrue(engine.UseActiveSlot(1, Vec3.Zero, timeStopCommands));
            CombatCommand timeStop;
            Assert.IsTrue(TryFindCommand(timeStopCommands, CombatCommandKind.TimeStop, "active_time_stop", out timeStop));
            Assert.AreEqual(3f, timeStop.Duration, 0.0001f);
            Assert.AreEqual(0, engine.ActiveItems.Slots[1].CurrentCharge);
        }

        [Test]
        public void BuffEngine_ActiveSlotUp_SummonSwarmAndRoomClearRecharge()
        {
            BuffEngine engine = CreateEngine("char_mage", new MockCombatWorldQuery(1));
            engine.AcquireItem(GetItem("active_slot_up"));
            Assert.AreEqual(ActiveItemManager.ExpandedSlotLimit, engine.ActiveItems.MaxSlots);

            engine.AcquireItem(GetItem("active_heal"));
            engine.AcquireItem(GetItem("active_time_stop"));
            engine.AcquireItem(GetItem("active_summon_swarm"));
            Assert.AreEqual(3, engine.ActiveItems.Slots.Count);

            ActiveSlot swarmSlot = engine.ActiveItems.Slots[2];
            Assert.AreEqual(5, swarmSlot.BaseMaxCharge);

            List<CombatCommand> commands = new List<CombatCommand>();
            Assert.IsTrue(engine.UseActiveSlot(2, Vec3.Zero, commands));
            Assert.AreEqual(5, CountCommands(commands, CombatCommandKind.SpawnFamiliar));
            for (int i = 0; i < commands.Count; i++)
            {
                if (commands[i].Kind != CombatCommandKind.SpawnFamiliar)
                {
                    continue;
                }

                Assert.AreEqual("main_temp", commands[i].StringParam);
                Assert.AreEqual(10f, commands[i].Duration, 0.0001f);
            }
            Assert.AreEqual(0, swarmSlot.CurrentCharge);

            engine.ChargeActivesOnRoomCleared();
            Assert.AreEqual(1, swarmSlot.CurrentCharge);
            Assert.IsFalse(engine.UseActiveSlot(2, Vec3.Zero, new List<CombatCommand>()));

            for (int i = 0; i < 4; i++)
            {
                engine.ChargeActivesOnRoomCleared();
            }
            Assert.AreEqual(5, swarmSlot.CurrentCharge);
            Assert.IsTrue(swarmSlot.IsReady(false));
            Assert.IsTrue(engine.UseActiveSlot(2, Vec3.Zero, new List<CombatCommand>()));
        }

        // ==================== 局外成长配置、存档与注入 ====================

        [Test]
        public void MetaProgression_LoadsSixUpgradesFromJsonFile()
        {
            string metaPath = Path.Combine(FindConfigDirectory(), "meta_upgrades.json");
            Assert.IsTrue(File.Exists(metaPath), "缺少 meta_upgrades.json");

            MetaProgressionService service = new MetaProgressionService();
            service.LoadUpgradeDefsFromJson(File.ReadAllText(metaPath, Encoding.UTF8));

            Assert.AreEqual(6, service.UpgradeDefs.Count);
            Assert.IsNotNull(FindUpgrade(service, "meta_hp"));
            Assert.IsNotNull(FindUpgrade(service, "meta_atk"));
            Assert.IsNotNull(FindUpgrade(service, "meta_crit"));
            Assert.IsNotNull(FindUpgrade(service, "meta_speed"));
            Assert.IsNotNull(FindUpgrade(service, "meta_gold"));
            Assert.IsNotNull(FindUpgrade(service, "meta_luck"));

            MetaUpgradeDef hp = FindUpgrade(service, "meta_hp");
            Assert.AreEqual("MaxHp", hp.StatKey);
            Assert.AreEqual(10f, hp.ValuePerLevel, 0.0001f);
            Assert.AreEqual(5, hp.MaxLevel);
            Assert.AreEqual(20, hp.BaseCost);
            Assert.AreEqual(15, hp.CostStep);
            Assert.AreEqual(20, service.GetUpgradeCost("meta_hp"));

            MetaUpgradeDef crit = FindUpgrade(service, "meta_crit");
            Assert.AreEqual("CritChance", crit.StatKey);
            Assert.AreEqual(0.03f, crit.ValuePerLevel, 0.0001f);

            MetaUpgradeDef gold = FindUpgrade(service, "meta_gold");
            Assert.AreEqual("StartingGold", gold.StatKey);
            Assert.AreEqual(20f, gold.ValuePerLevel, 0.0001f);

            MetaUpgradeDef luck = FindUpgrade(service, "meta_luck");
            Assert.AreEqual("Luck", luck.StatKey);
            Assert.AreEqual(1f, luck.ValuePerLevel, 0.0001f);
            Assert.AreEqual(35, luck.BaseCost);
            Assert.AreEqual(25, luck.CostStep);
        }

        [Test]
        public void MetaProgression_RecordPurchaseAndSaveRoundTrip()
        {
            string metaPath = Path.Combine(FindConfigDirectory(), "meta_upgrades.json");
            string metaJson = File.ReadAllText(metaPath, Encoding.UTF8);

            MetaProgressionService service = new MetaProgressionService();
            service.LoadUpgradeDefsFromJson(metaJson);

            int earnedFirst = service.RecordRunCompleted(3, 10, false);
            Assert.AreEqual(65, earnedFirst);
            Assert.AreEqual(65, service.SaveData.SoulShards);
            Assert.AreEqual(1, service.SaveData.TotalRuns);
            Assert.AreEqual(0, service.SaveData.TotalVictories);
            Assert.AreEqual(3, service.SaveData.BestFloorReached);

            Assert.IsTrue(service.TryPurchaseUpgrade("meta_hp"));
            Assert.AreEqual(1, service.SaveData.GetLevel("meta_hp"));
            Assert.AreEqual(45, service.SaveData.SoulShards);
            Assert.AreEqual(35, service.GetUpgradeCost("meta_hp"));

            Assert.IsTrue(service.TryPurchaseUpgrade("meta_atk"));
            Assert.AreEqual(1, service.SaveData.GetLevel("meta_atk"));
            Assert.AreEqual(20, service.SaveData.SoulShards);

            Assert.IsFalse(service.TryPurchaseUpgrade("meta_luck"));
            Assert.AreEqual(0, service.SaveData.GetLevel("meta_luck"));
            Assert.IsFalse(service.TryPurchaseUpgrade("not_exists"));

            int earnedSecond = service.RecordRunCompleted(6, 50, true);
            Assert.AreEqual(270, earnedSecond);
            Assert.AreEqual(290, service.SaveData.SoulShards);
            Assert.AreEqual(2, service.SaveData.TotalRuns);
            Assert.AreEqual(1, service.SaveData.TotalVictories);
            Assert.AreEqual(6, service.SaveData.BestFloorReached);

            string savedJson = service.SerializeSaveToJson();
            Assert.IsFalse(string.IsNullOrEmpty(savedJson));

            MetaProgressionService roundTrip = new MetaProgressionService();
            roundTrip.LoadUpgradeDefsFromJson(metaJson);
            roundTrip.LoadSaveFromJson(savedJson);

            Assert.AreEqual(290, roundTrip.SaveData.SoulShards);
            Assert.AreEqual(2, roundTrip.SaveData.TotalRuns);
            Assert.AreEqual(1, roundTrip.SaveData.TotalVictories);
            Assert.AreEqual(6, roundTrip.SaveData.BestFloorReached);
            Assert.AreEqual(1, roundTrip.SaveData.GetLevel("meta_hp"));
            Assert.AreEqual(1, roundTrip.SaveData.GetLevel("meta_atk"));
            Assert.AreEqual(0, roundTrip.SaveData.GetLevel("meta_luck"));
            Assert.AreEqual(35, roundTrip.GetUpgradeCost("meta_hp"));
        }

        [Test]
        public void RunSession_StartRunInjectsMetaBonusesAndGold()
        {
            string metaPath = Path.Combine(FindConfigDirectory(), "meta_upgrades.json");
            MetaProgressionService meta = new MetaProgressionService();
            meta.LoadUpgradeDefsFromJson(File.ReadAllText(metaPath, Encoding.UTF8));

            int earned = meta.RecordRunCompleted(6, 100, true);
            Assert.AreEqual(370, earned);
            Assert.IsTrue(meta.TryPurchaseUpgrade("meta_hp"));
            Assert.IsTrue(meta.TryPurchaseUpgrade("meta_atk"));
            Assert.IsTrue(meta.TryPurchaseUpgrade("meta_gold"));
            Assert.IsTrue(meta.TryPurchaseUpgrade("meta_gold"));
            Assert.AreEqual(2, meta.SaveData.GetLevel("meta_gold"));
            Assert.AreEqual(40, meta.GetBonusStartingGold());

            RunSession session = new RunSession(db);
            session.StartRun("char_melee", 424242, null, 50, meta);

            Assert.AreEqual(RunStatus.Playing, session.Status);
            Assert.AreEqual("char_melee", session.SelectedCharacter.Id);
            Assert.AreEqual(90, session.Gold);
            Assert.IsNotNull(session.BuffEngine);
            Assert.AreEqual(130f, session.BuffEngine.Stats.GetFinal(StatType.MaxHp), 0.0001f);
            Assert.AreEqual(20f, session.BuffEngine.Stats.GetFinal(StatType.AttackDamage), 0.0001f);
            Assert.AreEqual(0.05f, session.BuffEngine.Stats.GetFinal(StatType.CritChance), 0.0001f);
        }

        // ==================== Helpers ====================

        private ItemDef GetItem(string id)
        {
            ItemDef item;
            Assert.IsTrue(db.TryGetItem(id, out item), "缺少条目配置: " + id);
            return item;
        }

        private CharacterDef GetCharacter(string id)
        {
            CharacterDef character;
            Assert.IsTrue(db.TryGetCharacter(id, out character), "缺少角色配置: " + id);
            return character;
        }

        private BuffEngine CreateEngine(string characterId, ICombatWorldQuery query, int seed = 12345)
        {
            return new BuffEngine(db, GetCharacter(characterId), query, seed);
        }

        private static GameEvent CreateHitEvent(int targetActorId)
        {
            return CreateEvent(GameEventKind.OnHit, targetActorId);
        }

        private static GameEvent CreateEvent(GameEventKind kind, int targetActorId)
        {
            return new GameEvent
            {
                Kind = kind,
                SourceActorId = kind == GameEventKind.OnHurt ? 2 : 1,
                TargetActorId = targetActorId,
                Position = Vec3.Zero,
                Damage = 10f
            };
        }

        private static int CountCommands(List<CombatCommand> commands, CombatCommandKind kind)
        {
            int count = 0;
            for (int i = 0; i < commands.Count; i++)
            {
                if (commands[i].Kind == kind)
                {
                    count++;
                }
            }

            return count;
        }

        private static bool TryFindCommand(List<CombatCommand> commands, CombatCommandKind kind, string stringParam, out CombatCommand found)
        {
            for (int i = 0; i < commands.Count; i++)
            {
                if (commands[i].Kind == kind && commands[i].StringParam == stringParam)
                {
                    found = commands[i];
                    return true;
                }
            }

            found = new CombatCommand();
            return false;
        }

        private static MetaUpgradeDef FindUpgrade(MetaProgressionService service, string id)
        {
            for (int i = 0; i < service.UpgradeDefs.Count; i++)
            {
                MetaUpgradeDef def = service.UpgradeDefs[i];
                if (def != null && def.Id == id)
                {
                    return def;
                }
            }

            return null;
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
