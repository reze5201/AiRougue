using System;
using System.Collections.Generic;
using System.IO;
using AiRougue.Core.Buff.Assembly;
using AiRougue.Core.Buff.Element;
using AiRougue.Core.Buff.Engine;
using AiRougue.Core.Buff.Pool;
using AiRougue.Core.Combat;
using AiRougue.Core.Data;
using AiRougue.Core.Stats;
using NUnit.Framework;
using UnityEngine;

namespace AiRougue.Tests.EditMode
{
    [TestFixture]
    public class BuffCoreP2Tests
    {
        private GameConfigDatabase db;

        [SetUp]
        public void SetUp()
        {
            db = ConfigLoader.LoadFromDirectory(FindConfigDirectory());
        }

        // ==================== StatSheet ====================

        [Test]
        public void StatSheet_MultiplierCapAndHardCaps()
        {
            StatSheet sheet = new StatSheet();

            sheet.AddMultiplicative(StatType.AttackDamage, 5f);
            Assert.AreEqual(StatSheet.MaxMultiplicativeBonusSum, sheet.GetMultiplicativeBonusSum(StatType.AttackDamage), 0.0001f);
            Assert.AreEqual(30f, sheet.GetFinal(StatType.AttackDamage), 0.0001f); // 10 * (1 + 2.0)
            Assert.IsTrue(sheet.IsAtCap(StatType.AttackDamage));

            sheet.AddAdditive(StatType.CritChance, 5f);
            Assert.AreEqual(StatSheet.MaxCritChance, sheet.GetFinal(StatType.CritChance), 0.0001f);
            Assert.IsTrue(sheet.IsAtCap(StatType.CritChance));

            sheet.AddAdditive(StatType.Dodge, 5f);
            Assert.AreEqual(StatSheet.MaxDodge, sheet.GetFinal(StatType.Dodge), 0.0001f);
            Assert.IsTrue(sheet.IsAtCap(StatType.Dodge));

            sheet.AddAdditive(StatType.DamageReduction, 5f);
            Assert.AreEqual(StatSheet.MaxDamageReduction, sheet.GetFinal(StatType.DamageReduction), 0.0001f);
            Assert.IsTrue(sheet.IsAtCap(StatType.DamageReduction));

            sheet.AddAdditive(StatType.LifeSteal, 5f);
            Assert.AreEqual(StatSheet.MaxLifeSteal, sheet.GetFinal(StatType.LifeSteal), 0.0001f);
            Assert.IsTrue(sheet.IsAtCap(StatType.LifeSteal));

            sheet.AddAdditive(StatType.Luck, 50f);
            Assert.AreEqual(StatSheet.MaxLuck, sheet.GetFinal(StatType.Luck), 0.0001f);
            Assert.IsTrue(sheet.IsAtCap(StatType.Luck));

            sheet.AddCooldownReduction(0.95f);
            sheet.AddCooldownReduction(0.95f);
            Assert.AreEqual(StatSheet.MinCooldownFactor, sheet.GetFinal(StatType.Cooldown), 0.0001f);
            Assert.AreEqual(0.2f, StatSheet.MinCooldownFactor, 0.0001f);
        }

        [Test]
        public void StatSheet_FamiliarInheritanceDefaultsCapsAndExclusions()
        {
            StatSheet sheet = new StatSheet();

            Assert.AreEqual(StatSheet.DefaultInheritCoeff, sheet.GetFinal(StatType.FamiliarStatInherit), 0.0001f);
            Assert.AreEqual(0.5f, sheet.GetFinal(StatType.FamiliarStatInherit), 0.0001f);
            Assert.AreEqual(10f, sheet.GetFinal(StatType.AttackDamage), 0.0001f);
            Assert.AreEqual(5f, sheet.GetFamiliarFinal(StatType.AttackDamage), 0.0001f);

            sheet.AddAdditive(StatType.FamiliarStatInherit, 0.30f);
            Assert.AreEqual(0.80f, sheet.GetFinal(StatType.FamiliarStatInherit), 0.0001f);
            Assert.AreEqual(8f, sheet.GetFamiliarFinal(StatType.AttackDamage), 0.0001f);

            sheet.AddAdditive(StatType.FamiliarStatInherit, 0.50f);
            Assert.AreEqual(StatSheet.MaxInheritCoeff, sheet.GetFinal(StatType.FamiliarStatInherit), 0.0001f);
            Assert.AreEqual(1.0f, sheet.GetFinal(StatType.FamiliarStatInherit), 0.0001f);
            Assert.AreEqual(10f, sheet.GetFamiliarFinal(StatType.AttackDamage), 0.0001f);

            sheet.AddMultiplicative(StatType.FamiliarDamage, 0.20f);
            Assert.AreEqual(12f, sheet.GetFamiliarFinal(StatType.AttackDamage), 0.0001f);

            Assert.IsFalse(StatSheet.IsInheritedByFamiliar(StatType.MaxHp));
            Assert.IsFalse(StatSheet.IsInheritedByFamiliar(StatType.DamageReduction));
            Assert.IsFalse(StatSheet.IsInheritedByFamiliar(StatType.LifeSteal));
            Assert.AreEqual(30f, sheet.GetFamiliarFinal(StatType.MaxHp), 0.0001f); // 跟班自身生命
            Assert.AreEqual(0f, sheet.GetFamiliarFinal(StatType.DamageReduction), 0.0001f);
            Assert.AreEqual(0f, sheet.GetFamiliarFinal(StatType.LifeSteal), 0.0001f);
        }

        [Test]
        public void StatSheet_CostExemptHalvesNegativeValuesOnly()
        {
            StatSheet sheet = new StatSheet();
            sheet.AddAdditive(StatType.AttackDamage, 0.40f);
            sheet.AddAdditive(StatType.MaxHp, -20f);
            sheet.AddMultiplicative(StatType.MoveSpeed, -0.15f);

            Assert.AreEqual(0.40f, sheet.GetAdditiveBonus(StatType.AttackDamage), 0.0001f);
            Assert.AreEqual(-20f, sheet.GetAdditiveBonus(StatType.MaxHp), 0.0001f);
            Assert.AreEqual(-0.15f, sheet.GetMultiplicativeBonusSum(StatType.MoveSpeed), 0.0001f);

            float damageBefore = sheet.GetFinal(StatType.AttackDamage);
            float maxHpBefore = sheet.GetFinal(StatType.MaxHp);
            float moveBefore = sheet.GetFinal(StatType.MoveSpeed);

            sheet.SetCostExempt(true);

            Assert.AreEqual(0.40f, sheet.GetAdditiveBonus(StatType.AttackDamage), 0.0001f);
            Assert.AreEqual(damageBefore, sheet.GetFinal(StatType.AttackDamage), 0.0001f);
            Assert.AreEqual(-10f, sheet.GetAdditiveBonus(StatType.MaxHp), 0.0001f);
            Assert.AreEqual(-0.075f, sheet.GetMultiplicativeBonusSum(StatType.MoveSpeed), 0.0001f);
            Assert.Greater(sheet.GetFinal(StatType.MaxHp), maxHpBefore);
            Assert.Greater(sheet.GetFinal(StatType.MoveSpeed), moveBefore);
        }

        [Test]
        public void StatSheet_StatConvertMovesHalfMoveSpeedToAttackSpeedAdditive()
        {
            StatSheet sheet = new StatSheet();
            sheet.AddMultiplicative(StatType.MoveSpeed, 0.50f);
            sheet.SetStatConvert(true);

            // 移速 5 * 1.5 = 7.5，转化后自身 ×0.5 = 3.75；其 50%（3.75）进入攻速加区
            Assert.AreEqual(3.75f, sheet.GetFinal(StatType.MoveSpeed), 0.0001f);
            Assert.AreEqual(4.75f, sheet.GetFinal(StatType.AttackSpeed), 0.0001f);
        }

        // ==================== ElementChainEngine ====================

        [Test]
        public void ElementChainEngine_FireIcePoison_MatchesSpecExample()
        {
            ElementChainEngine engine = new ElementChainEngine();
            engine.AppendElement(ElementType.Fire);
            engine.AppendElement(ElementType.Ice);
            engine.AppendElement(ElementType.Poison);

            StatusPool pool = new StatusPool();
            ElementChainResolveResult result = engine.ResolveChain(pool, 1);

            Assert.AreEqual("冰火两重天", result.TerminalStateName);
            Assert.AreEqual(2, result.Steps.Count);
            Assert.AreEqual("melt", result.Steps[0].Reaction.Id);
            Assert.AreEqual(1.73913f, result.Steps[0].FinalMultiplier, 0.01f);
            Assert.IsFalse(result.Steps[0].UtilizedBonusTriggered);
            Assert.AreEqual("rot_ice", result.Steps[1].Reaction.Id);
            Assert.AreEqual(1.69565f, result.Steps[1].FinalMultiplier, 0.01f);
            Assert.IsTrue(result.Steps[1].UtilizedBonusTriggered);
            Assert.IsTrue(pool.HasStatus(StatusType.Vulnerable));
            Assert.IsTrue(pool.HasStatus(StatusType.Slow));
        }

        [Test]
        public void ElementChainEngine_PoisonIceFire_MatchesSpecExample()
        {
            ElementChainEngine engine = new ElementChainEngine();
            engine.AppendElement(ElementType.Poison);
            engine.AppendElement(ElementType.Ice);
            engine.AppendElement(ElementType.Fire);

            StatusPool pool = new StatusPool();
            ElementChainResolveResult result = engine.ResolveChain(pool, 1);

            Assert.AreEqual("毒冰封火", result.TerminalStateName);
            Assert.AreEqual(2, result.Steps.Count);
            Assert.AreEqual("rot_ice", result.Steps[0].Reaction.Id);
            Assert.AreEqual(0.86957f, result.Steps[0].FinalMultiplier, 0.01f);
            Assert.IsFalse(result.Steps[0].UtilizedBonusTriggered);
            Assert.AreEqual("melt", result.Steps[1].Reaction.Id);
            Assert.AreEqual(3.13043f, result.Steps[1].FinalMultiplier, 0.01f);
            Assert.IsTrue(result.Steps[1].UtilizedBonusTriggered);
            Assert.AreEqual(4.0f, result.TotalMultiplierSum, 0.01f);
            Assert.IsTrue(pool.HasStatus(StatusType.Slow));
            Assert.IsTrue(pool.HasStatus(StatusType.Vulnerable));
        }

        [Test]
        public void ElementChainEngine_ChainExtendRaisesMaxLengthAndLowersDecay()
        {
            ElementChainEngine engine = new ElementChainEngine();
            Assert.AreEqual(5, engine.MaxLength);
            Assert.AreEqual(0.15f, engine.DecayCoeff, 0.0001f);
            Assert.AreEqual(0.5714f, ElementChainEngine.ComputeChainStrength(7, 0.15f), 0.001f);

            engine.ChainExtend = true;
            Assert.AreEqual(ElementChainEngine.ExtendedMaxLength, engine.MaxLength);
            Assert.AreEqual(7, engine.MaxLength);
            Assert.AreEqual(0.09f, engine.DecayCoeff, 0.0001f);
            Assert.AreEqual(0.68966f, ElementChainEngine.ComputeChainStrength(7, 0.09f), 0.001f);
            Assert.AreEqual(0.91743f, ElementChainEngine.ComputeChainStrength(3, 0.09f), 0.001f);

            for (int i = 0; i < 8; i++)
            {
                engine.AppendElement(i % 2 == 0 ? ElementType.Fire : ElementType.Ice);
            }

            Assert.AreEqual(7, engine.Chain.Count);
            Assert.AreEqual(ElementType.Ice, engine.Chain[0]); // FIFO 挤出最早的 Fire
        }

        [Test]
        public void ElementChainEngine_ChainLockBlocksAppendAndPausesSetElement()
        {
            ElementChainEngine engine = new ElementChainEngine();
            engine.AppendElement(ElementType.Fire);
            engine.AppendElement(ElementType.Ice);
            int before = engine.Chain.Count;

            engine.ChainLock = true;
            Assert.IsFalse(engine.AppendElement(ElementType.Poison));
            Assert.AreEqual(before, engine.Chain.Count);

            engine.SetElementActive = true;
            Assert.AreEqual(ElementChainEngine.DefaultMaxLength, engine.MaxLength); // chain_lock 暂停 set_element 的链长扩展
        }

        [Test]
        public void ElementChainEngine_ChainReverseResolvesFromTail()
        {
            ElementChainEngine engine = new ElementChainEngine();
            engine.AppendElement(ElementType.Fire);
            engine.AppendElement(ElementType.Ice);
            engine.AppendElement(ElementType.Poison);
            engine.ChainReverse = true;

            ElementChainResolveResult result = engine.ResolveChain(new StatusPool(), 1);

            Assert.AreEqual("毒冰封火", result.TerminalStateName);
            Assert.AreEqual(2, result.Steps.Count);
            Assert.AreEqual("rot_ice", result.Steps[0].Reaction.Id);
            Assert.AreEqual(0.86957f, result.Steps[0].FinalMultiplier, 0.01f);
            Assert.AreEqual("melt", result.Steps[1].Reaction.Id);
            Assert.AreEqual(3.13043f, result.Steps[1].FinalMultiplier, 0.01f);
        }

        [Test]
        public void ElementChainEngine_StackShareDeduplicatesKeepingLatestPosition()
        {
            ElementChainEngine engine = new ElementChainEngine();
            engine.AppendElement(ElementType.Fire);
            engine.AppendElement(ElementType.Ice);
            engine.AppendElement(ElementType.Fire);
            Assert.AreEqual(3, engine.Chain.Count);

            engine.ApplyStackShareNow();
            Assert.IsTrue(engine.StackShare);
            Assert.AreEqual(2, engine.Chain.Count);
            Assert.AreEqual(ElementType.Ice, engine.Chain[0]);
            Assert.AreEqual(ElementType.Fire, engine.Chain[1]);

            engine.AppendElement(ElementType.Ice);
            Assert.AreEqual(2, engine.Chain.Count);
            Assert.AreEqual(ElementType.Fire, engine.Chain[0]);
            Assert.AreEqual(ElementType.Ice, engine.Chain[1]);
        }

        [Test]
        public void ElementChainEngine_MeltModDoublesMeltDamage()
        {
            ElementChainEngine plain = new ElementChainEngine();
            plain.AppendElement(ElementType.Fire);
            plain.AppendElement(ElementType.Ice);
            ElementChainResolveResult plainResult = plain.ResolveChain(new StatusPool(), 1);
            Assert.AreEqual("melt", plainResult.Steps[0].Reaction.Id);
            Assert.AreEqual(2.0f, plainResult.Steps[0].FinalMultiplier, 0.0001f);

            ElementChainEngine modded = new ElementChainEngine();
            modded.SetPairedModifierOwned("melt_mod", true);
            modded.AppendElement(ElementType.Fire);
            modded.AppendElement(ElementType.Ice);
            ElementChainResolveResult moddedResult = modded.ResolveChain(new StatusPool(), 1);
            Assert.AreEqual("melt", moddedResult.Steps[0].Reaction.Id);
            Assert.AreEqual(4.0f, moddedResult.Steps[0].FinalMultiplier, 0.0001f);
        }

        // ==================== PartAssembly ====================

        [Test]
        public void PartAssembly_ImplicitHitTriggerIsFallbackBinding()
        {
            PartAssembly assembly = new PartAssembly(new[] { "melee" });
            EffectInstance effect = assembly.AddEffect(GetItem("E_explode"));

            Assert.AreEqual(1, assembly.Combos.Count);
            Assert.AreSame(assembly.ImplicitHitTrigger, assembly.Combos[0].Trigger);
            Assert.AreEqual("T_hit_0", assembly.Combos[0].Trigger.InstanceId);
            Assert.AreEqual(effect.InstanceId, assembly.Combos[0].Effect.InstanceId);
            Assert.IsTrue(assembly.ImplicitHitTrigger.IsImplicit);
        }

        [Test]
        public void PartAssembly_TagWildcardMatchesProjectileOnlyForRangedAttackTags()
        {
            PartAssembly melee = new PartAssembly(new[] { "melee" });
            melee.AddEffect(GetItem("E_bounce"));
            Assert.AreEqual(0, melee.Combos.Count);
            Assert.AreEqual(1, melee.PendingEffects.Count);

            PartAssembly ranged = new PartAssembly(new[] { "projectile" });
            EffectInstance bound = ranged.AddEffect(GetItem("E_bounce"));
            Assert.AreEqual(1, ranged.Combos.Count);
            Assert.AreSame(ranged.ImplicitHitTrigger, ranged.Combos[0].Trigger);
            Assert.AreEqual(bound.InstanceId, ranged.Combos[0].Effect.InstanceId);
            Assert.AreEqual(0, ranged.PendingEffects.Count);
        }

        [Test]
        public void PartAssembly_RegularTriggerAutoMigratesFromImplicitHit()
        {
            PartAssembly assembly = new PartAssembly(new[] { "projectile" });
            assembly.AddEffect(GetItem("E_explode"));
            Assert.AreSame(assembly.ImplicitHitTrigger, assembly.Combos[0].Trigger);

            TriggerInstance kill = assembly.AddTrigger(GetItem("T_kill"), 2.5f);

            Assert.AreEqual(1, assembly.Combos.Count);
            Assert.AreSame(kill, assembly.Combos[0].Trigger);
            Assert.AreEqual(2.5f, assembly.Combos[0].NextReadyAt, 0.0001f);
        }

        [Test]
        public void PartAssembly_SparseTriggersDoNotAutoMigrateFromImplicitHit()
        {
            PartAssembly assembly = new PartAssembly(new[] { "melee" });
            assembly.AddEffect(GetItem("E_damage"));
            Assert.AreSame(assembly.ImplicitHitTrigger, assembly.Combos[0].Trigger);

            assembly.AddTrigger(GetItem("T_hurt"), 0f);
            Assert.AreSame(assembly.ImplicitHitTrigger, assembly.Combos[0].Trigger);

            assembly.AddTrigger(GetItem("T_low_hp"), 0f);
            Assert.AreSame(assembly.ImplicitHitTrigger, assembly.Combos[0].Trigger);
        }

        [Test]
        public void PartAssembly_ModifierLimitPerComboAndNoDuplicates()
        {
            PartAssembly assembly = new PartAssembly(new[] { "melee" });
            assembly.AddEffect(GetItem("E_explode"));

            ModifierInstance first = assembly.AddModifier(GetItem("M_damage_up"));
            Assert.AreEqual(1, assembly.Combos[0].Modifiers.Count);
            Assert.AreSame(first, assembly.Combos[0].Modifiers[0]);

            assembly.AddModifier(GetItem("M_damage_up"));
            Assert.AreEqual(1, assembly.Combos[0].Modifiers.Count);
            Assert.AreEqual(1, assembly.Combos[0].CountModifier("M_damage_up"));
            Assert.AreEqual(1, assembly.PendingModifiers.Count);

            assembly.AddModifier(GetItem("M_cooldown_down"));
            assembly.AddModifier(GetItem("M_extra_target"));
            Assert.AreEqual(ComboInstance.MaxModifiersPerCombo, assembly.Combos[0].Modifiers.Count);
            Assert.AreEqual(3, assembly.Combos[0].Modifiers.Count);

            assembly.AddModifier(GetItem("M_chance_up"));
            Assert.AreEqual(3, assembly.Combos[0].Modifiers.Count);
            Assert.AreEqual(2, assembly.PendingModifiers.Count);
        }

        [Test]
        public void PartAssembly_TryMoveModifierMovesBetweenCombosAndRejectsDuplicates()
        {
            PartAssembly assembly = new PartAssembly(new[] { "melee" });
            assembly.AddEffect(GetItem("E_explode"));
            assembly.AddEffect(GetItem("E_damage"));
            Assert.AreEqual(2, assembly.Combos.Count);

            string combo1Id = assembly.Combos[0].ComboId;
            string combo2Id = assembly.Combos[1].ComboId;

            ModifierInstance mod = assembly.AddModifier(GetItem("M_damage_up"));
            Assert.AreEqual(1, assembly.Combos[0].Modifiers.Count);

            Assert.IsTrue(assembly.TryMoveModifier(mod.InstanceId, combo2Id));
            Assert.AreEqual(0, assembly.Combos[0].Modifiers.Count);
            Assert.IsTrue(assembly.Combos[1].HasModifierDef("M_damage_up"));

            ModifierInstance second = assembly.AddModifier(GetItem("M_damage_up"));
            Assert.IsTrue(assembly.Combos[0].HasModifierDef("M_damage_up"));
            Assert.IsFalse(assembly.TryMoveModifier(second.InstanceId, combo2Id));
            Assert.IsTrue(assembly.Combos[0].HasModifierDef("M_damage_up"));
            Assert.IsTrue(assembly.Combos[0].ComboId == combo1Id);
        }

        [Test]
        public void PartAssembly_TryRebindComboValidAndInvalidTargets()
        {
            PartAssembly validAssembly = new PartAssembly(new[] { "melee" });
            validAssembly.AddEffect(GetItem("E_damage"));
            TriggerInstance hurt = validAssembly.AddTrigger(GetItem("T_hurt"), 0f);
            ComboInstance validCombo = validAssembly.Combos[0];

            Assert.AreSame(validAssembly.ImplicitHitTrigger, validCombo.Trigger);
            Assert.IsTrue(validAssembly.TryRebindCombo(validCombo.ComboId, hurt.InstanceId, 4f));
            Assert.AreSame(hurt, validCombo.Trigger);
            Assert.AreEqual(4f, validCombo.NextReadyAt, 0.0001f);

            PartAssembly invalidAssembly = new PartAssembly(new[] { "projectile" });
            invalidAssembly.AddEffect(GetItem("E_pierce"));
            TriggerInstance invalidHurt = invalidAssembly.AddTrigger(GetItem("T_hurt"), 0f);
            ComboInstance invalidCombo = invalidAssembly.Combos[0];

            Assert.IsFalse(invalidAssembly.TryRebindCombo(invalidCombo.ComboId, invalidHurt.InstanceId, 4f));
            Assert.AreSame(invalidAssembly.ImplicitHitTrigger, invalidCombo.Trigger);
        }

        [Test]
        public void PartAssembly_RemovePartInstanceHandlesModifierEffectAndTrigger()
        {
            PartAssembly modifierAssembly = new PartAssembly(new[] { "melee" });
            modifierAssembly.AddEffect(GetItem("E_explode"));
            ModifierInstance mod = modifierAssembly.AddModifier(GetItem("M_damage_up"));
            Assert.AreEqual(1, modifierAssembly.Combos[0].Modifiers.Count);
            Assert.IsTrue(modifierAssembly.RemovePartInstance(mod.InstanceId));
            Assert.AreEqual(0, modifierAssembly.Combos[0].Modifiers.Count);
            Assert.IsFalse(modifierAssembly.RemovePartInstance("not_exists"));

            PartAssembly effectAssembly = new PartAssembly(new[] { "melee" });
            EffectInstance effect = effectAssembly.AddEffect(GetItem("E_explode"));
            effectAssembly.AddModifier(GetItem("M_damage_up"));
            Assert.IsTrue(effectAssembly.RemovePartInstance(effect.InstanceId));
            Assert.AreEqual(0, effectAssembly.Combos.Count);
            Assert.AreEqual(1, effectAssembly.PendingModifiers.Count);

            PartAssembly triggerAssembly = new PartAssembly(new[] { "melee" });
            TriggerInstance hurt = triggerAssembly.AddTrigger(GetItem("T_hurt"), 0f);
            triggerAssembly.AddEffect(GetItem("E_damage"));
            Assert.AreSame(hurt, triggerAssembly.Combos[0].Trigger);
            Assert.IsTrue(triggerAssembly.RemovePartInstance(hurt.InstanceId));
            Assert.AreEqual(0, triggerAssembly.OwnedTriggers.Count);
            Assert.AreEqual(1, triggerAssembly.Combos.Count);
            Assert.AreSame(triggerAssembly.ImplicitHitTrigger, triggerAssembly.Combos[0].Trigger);
        }

        // ==================== PoolDrawer ====================

        [Test]
        public void PoolDrawer_FirstDrawForcesPartPoolAndGuaranteesEffectAtom()
        {
            PoolDrawer drawer = new PoolDrawer(db, 12345);
            PartAssembly assembly = new PartAssembly(new[] { "melee" });
            PoolPlayerSnapshot snapshot = CreateSnapshot(assembly, new[] { "melee", "defense" });

            PoolDrawResult result = drawer.DrawThree(snapshot);

            Assert.AreEqual(1, result.DrawIndex);
            Assert.AreEqual("part", result.SelectedPool);
            Assert.AreEqual(3, result.Choices.Count);

            bool hasEffect = false;
            HashSet<string> ids = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < result.Choices.Count; i++)
            {
                ItemDef choice = result.Choices[i];
                Assert.IsTrue(ids.Add(choice.Id), "三选一不应重复条目: " + choice.Id);
                if (choice.Subkind == "effect")
                {
                    hasEffect = true;
                }
            }

            Assert.IsTrue(hasEffect, "第 1 次抽取必须包含至少 1 个效果原子");
        }

        [Test]
        public void PoolDrawer_ModifierLockedWithoutComboAndSetFireRequiresTwoFireTags()
        {
            PoolDrawer drawer = new PoolDrawer(db, 42);
            PartAssembly assembly = new PartAssembly(new[] { "melee" });
            PoolPlayerSnapshot snapshot = CreateSnapshot(assembly, new[] { "melee" });

            ItemDef damageModifier = GetItem("M_damage_up");
            Assert.IsFalse(drawer.IsItemUnlocked(damageModifier, snapshot));

            assembly.AddEffect(GetItem("E_explode"));
            Assert.IsTrue(drawer.IsItemUnlocked(damageModifier, snapshot));

            ItemDef setFire = GetItem("set_fire");
            snapshot.TagCounts["fire"] = 1;
            Assert.IsFalse(drawer.IsItemUnlocked(setFire, snapshot));
            snapshot.TagCounts["fire"] = 2;
            Assert.IsTrue(drawer.IsItemUnlocked(setFire, snapshot));
        }

        [Test]
        public void PoolDrawer_FormPoolLimitIsTwo()
        {
            Assert.AreEqual(2, PoolDrawer.FormPoolLimit);

            PoolDrawer drawer = new PoolDrawer(db, 99);
            PartAssembly assembly = new PartAssembly(new[] { "melee" });
            PoolPlayerSnapshot snapshot = CreateSnapshot(assembly, new[] { "melee" });

            PoolDrawResult form1 = drawer.DrawThree(snapshot, "form");
            PoolDrawResult form2 = drawer.DrawThree(snapshot, "form");
            Assert.AreEqual("form", form1.SelectedPool);
            Assert.AreEqual("form", form2.SelectedPool);
            Assert.AreEqual(PoolDrawer.FormPoolLimit, drawer.FormPoolDrawsUsed);

            for (int i = 0; i < 15; i++)
            {
                PoolDrawResult next = drawer.DrawThree(snapshot);
                Assert.AreNotEqual("form", next.SelectedPool, "形态池达到上限后不应再被选中");
            }

            Assert.AreEqual(PoolDrawer.FormPoolLimit, drawer.FormPoolDrawsUsed);
        }

        [Test]
        public void PoolDrawer_ShopReforgeDrawsThreeDistinctRareItems()
        {
            PoolDrawer drawer = new PoolDrawer(db, 7);
            PartAssembly assembly = new PartAssembly(new[] { "melee" });
            PoolPlayerSnapshot snapshot = CreateSnapshot(assembly, new[] { "melee" });

            List<ItemDef> choices = drawer.DrawThreeByRarity(Rarity.Rare, snapshot);

            Assert.AreEqual(3, choices.Count);
            HashSet<string> ids = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < choices.Count; i++)
            {
                Assert.AreEqual(Rarity.Rare, choices[i].Rarity);
                Assert.IsTrue(ids.Add(choices[i].Id));
            }

            Assert.AreEqual(0, drawer.DrawIndex);
        }

        // ==================== BuffEngine ====================

        [Test]
        public void BuffEngine_CritHitSharesContextAndTriggersEachComboOnce()
        {
            MockCombatWorldQuery query = new MockCombatWorldQuery(1);
            query.AddEnemy(2, Vec3.Zero, 100f);
            BuffEngine engine = CreateEngine("char_archer", query);

            engine.AcquireItem(GetItem("T_hit"));
            engine.AcquireItem(GetItem("T_crit"));
            engine.AcquireItem(GetItem("E_damage"));
            engine.AcquireItem(GetItem("E_heal"));

            Assert.AreEqual(2, engine.Assembly.Combos.Count);
            ComboInstance hitCombo = FindComboByEffect(engine.Assembly, "E_damage");
            ComboInstance critCombo = FindComboByEffect(engine.Assembly, "E_heal");
            Assert.IsNotNull(hitCombo);
            Assert.IsNotNull(critCombo);
            Assert.AreEqual("T_hit", hitCombo.Trigger.DefId);
            Assert.AreEqual("T_crit", critCombo.Trigger.DefId);

            List<CombatCommand> hitCommands = new List<CombatCommand>();
            engine.ProcessEvent(CreateHitEvent(2), hitCommands);
            Assert.AreEqual(1, CountCommands(hitCommands, CombatCommandKind.DealDamage));
            Assert.AreEqual(0, CountCommands(hitCommands, CombatCommandKind.Heal));

            List<CombatCommand> critCommands = new List<CombatCommand>();
            engine.ProcessEvent(CreateEvent(GameEventKind.OnCrit, 2), critCommands);
            Assert.AreEqual(0, CountCommands(critCommands, CombatCommandKind.DealDamage));
            Assert.AreEqual(1, CountCommands(critCommands, CombatCommandKind.Heal));

            int hitComboLogs = 0;
            int critComboLogs = 0;
            IReadOnlyList<BuffLogEntry> entries = engine.EventLog.Entries;
            Assert.AreEqual(2, entries.Count);
            for (int i = 0; i < entries.Count; i++)
            {
                if (entries[i].ComboId == hitCombo.ComboId)
                {
                    hitComboLogs++;
                }

                if (entries[i].ComboId == critCombo.ComboId)
                {
                    critComboLogs++;
                }
            }

            Assert.AreEqual(1, hitComboLogs);
            Assert.AreEqual(1, critComboLogs);
            Assert.AreEqual(entries[0].EventId, entries[1].EventId); // 同帧 OnHit + OnCrit 共用上下文
        }

        [Test]
        public void BuffEngine_ComboIcdThrottlesThenRecoversAfterTick()
        {
            BuffEngine engine = CreateEngine("char_archer", new MockCombatWorldQuery(1));
            engine.AcquireItem(GetItem("T_hit"));
            engine.AcquireItem(GetItem("E_damage"));

            List<CombatCommand> commands = new List<CombatCommand>();
            engine.ProcessEvent(CreateHitEvent(2), commands);
            Assert.AreEqual(1, CountCommands(commands, CombatCommandKind.DealDamage));

            commands.Clear();
            engine.ProcessEvent(CreateHitEvent(2), commands);
            Assert.AreEqual(0, commands.Count);

            engine.Tick(0.2f, commands);
            Assert.AreEqual(0, commands.Count);
            engine.ProcessEvent(CreateHitEvent(2), commands);
            Assert.AreEqual(0, commands.Count);

            engine.Tick(0.1f, commands);
            Assert.AreEqual(0, commands.Count);
            engine.ProcessEvent(CreateHitEvent(2), commands);
            Assert.AreEqual(1, CountCommands(commands, CombatCommandKind.DealDamage));
            Assert.AreEqual(2, engine.EventLog.Entries.Count);
        }

        [Test]
        public void BuffEngine_ExplodeChainBroadcastTruncatesAtDefaultMaxDepth()
        {
            MockCombatWorldQuery query = new MockCombatWorldQuery(1);
            query.AddEnemy(2, Vec3.Zero, 1000f);
            BuffEngine engine = CreateEngine("char_archer", query);

            engine.AcquireItem(CreateZeroIcdHitTriggerItem());
            engine.AcquireItem(GetItem("E_explode"));
            Assert.AreEqual(1, engine.Assembly.Combos.Count);
            Assert.AreEqual(0f, engine.Assembly.Combos[0].Trigger.BaseIcd, 0.0001f);

            List<CombatCommand> commands = new List<CombatCommand>();
            engine.ProcessEvent(CreateHitEvent(2), commands);

            Assert.AreEqual(3, CountCommands(commands, CombatCommandKind.SpawnAoeExplosion));
            IReadOnlyList<BuffLogEntry> entries = engine.EventLog.Entries;
            Assert.AreEqual(3, entries.Count);
            Assert.AreEqual(1, entries[0].Depth);
            Assert.AreEqual(2, entries[1].Depth);
            Assert.AreEqual(3, entries[2].Depth);
            for (int i = 0; i < entries.Count; i++)
            {
                Assert.LessOrEqual(entries[i].Depth, BuffEventContext.DefaultMaxDepth);
            }
        }

        [Test]
        public void BuffEngine_DoubleTriggerEmitsDelayedEchoAtSeventyPercentAfterOneSecond()
        {
            BuffEngine engine = CreateEngine("char_archer", new MockCombatWorldQuery(1));
            engine.AcquireItem(GetItem("T_hit"));
            engine.AcquireItem(GetItem("E_damage"));
            engine.AcquireItem(GetItem("M_double_trigger"));

            Assert.AreEqual(1, engine.Assembly.Combos[0].Modifiers.Count);
            Assert.IsTrue(engine.Assembly.Combos[0].HasDelayedEcho);

            List<CombatCommand> normal = new List<CombatCommand>();
            engine.ProcessEvent(CreateHitEvent(2), normal);
            Assert.AreEqual(1, normal.Count);
            Assert.AreEqual(CombatCommandKind.DealDamage, normal[0].Kind);
            Assert.AreEqual("E_damage", normal[0].StringParam);

            List<CombatCommand> beforeDelay = new List<CombatCommand>();
            engine.Tick(0.5f, beforeDelay);
            Assert.AreEqual(0, beforeDelay.Count);

            List<CombatCommand> echo = new List<CombatCommand>();
            engine.Tick(0.5f, echo);
            Assert.AreEqual(1, echo.Count);
            Assert.AreEqual(CombatCommandKind.DealDamage, echo[0].Kind);
            Assert.AreEqual("E_damage", echo[0].StringParam);
            Assert.AreEqual(normal[0].Value * 0.70f, echo[0].Value, 0.0001f);

            IReadOnlyList<BuffLogEntry> entries = engine.EventLog.Entries;
            Assert.AreEqual("delayed_echo", entries[entries.Count - 1].Note);
        }

        [Test]
        public void BuffEngine_ConsecutiveHitsTriggerAtFiveAndResetAfterTwoSeconds()
        {
            BuffEngine engine = CreateEngine("char_melee", new MockCombatWorldQuery(1));
            engine.AcquireItem(GetItem("T_consecutive"));
            engine.AcquireItem(GetItem("E_damage"));

            List<CombatCommand> commands = new List<CombatCommand>();
            for (int i = 1; i <= 4; i++)
            {
                commands.Clear();
                engine.ProcessEvent(CreateHitEvent(2), commands);
                Assert.AreEqual(0, commands.Count, "第 " + i + " 次命中不应触发 T_consecutive");
            }

            commands.Clear();
            engine.ProcessEvent(CreateHitEvent(2), commands);
            Assert.AreEqual(1, CountCommands(commands, CombatCommandKind.DealDamage));

            commands.Clear();
            engine.ProcessEvent(CreateHitEvent(2), commands);
            Assert.AreEqual(0, commands.Count); // 判定成功后计数器清零

            BuffEngine resetEngine = CreateEngine("char_melee", new MockCombatWorldQuery(1));
            resetEngine.AcquireItem(GetItem("T_consecutive"));
            resetEngine.AcquireItem(GetItem("E_damage"));

            for (int i = 0; i < 4; i++)
            {
                resetEngine.ProcessEvent(CreateHitEvent(2), commands);
            }

            resetEngine.Tick(2.1f, commands);

            commands.Clear();
            resetEngine.ProcessEvent(CreateHitEvent(2), commands);
            Assert.AreEqual(0, commands.Count, "超过 2 秒无命中后计数器应清零");

            for (int i = 0; i < 3; i++)
            {
                commands.Clear();
                resetEngine.ProcessEvent(CreateHitEvent(2), commands);
                Assert.AreEqual(0, commands.Count);
            }

            commands.Clear();
            resetEngine.ProcessEvent(CreateHitEvent(2), commands);
            Assert.AreEqual(1, CountCommands(commands, CombatCommandKind.DealDamage));
        }

        [Test]
        public void BuffEngine_LowHpTriggersOnlyBelowFortyPercent()
        {
            MockCombatWorldQuery query = new MockCombatWorldQuery(1);
            SetPlayerHp(query, 40f, 100f);
            BuffEngine engine = CreateEngine("char_archer", query);
            engine.AcquireItem(GetItem("T_low_hp"));
            engine.AcquireItem(GetItem("E_damage"));

            List<CombatCommand> commands = new List<CombatCommand>();
            engine.ProcessEvent(CreateHitEvent(2), commands);
            Assert.AreEqual(0, commands.Count); // 40% 不满足 < 40%

            SetPlayerHp(query, 39f, 100f);
            engine.ProcessEvent(CreateHitEvent(2), commands);
            Assert.AreEqual(1, CountCommands(commands, CombatCommandKind.DealDamage));
        }

        [Test]
        public void BuffEngine_RoomEnterPityTriggersConditionalCombosOnce()
        {
            MockCombatWorldQuery query = new MockCombatWorldQuery(1);
            query.AddEnemy(2, Vec3.Zero, 100f);
            BuffEngine engine = CreateEngine("char_archer", query);

            engine.AcquireItem(GetItem("T_crit"));
            engine.AcquireItem(GetItem("T_low_hp"));
            engine.AcquireItem(GetItem("E_damage"));
            engine.AcquireItem(GetItem("E_heal"));
            Assert.AreEqual(2, engine.Assembly.Combos.Count);

            GameEvent roomEnter = new GameEvent
            {
                Kind = GameEventKind.OnRoomEnter,
                SourceActorId = 1,
                TargetActorId = 2,
                Position = Vec3.Zero
            };

            List<CombatCommand> commands = new List<CombatCommand>();
            engine.ProcessEvent(roomEnter, commands);

            Assert.AreEqual(1, CountCommands(commands, CombatCommandKind.DealDamage));
            Assert.AreEqual(1, CountCommands(commands, CombatCommandKind.Heal));
            Assert.AreEqual(2, engine.EventLog.Entries.Count);

            List<CombatCommand> secondEnter = new List<CombatCommand>();
            engine.ProcessEvent(roomEnter, secondEnter);
            Assert.AreEqual(0, secondEnter.Count);
            Assert.AreEqual(2, engine.EventLog.Entries.Count);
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

        private static PoolPlayerSnapshot CreateSnapshot(PartAssembly assembly, string[] characterTags)
        {
            return new PoolPlayerSnapshot
            {
                CharacterTags = characterTags,
                Assembly = assembly,
                ElementChain = new ElementChainEngine(),
                Stats = new StatSheet(),
                DrawnCounts = new Dictionary<string, int>(StringComparer.Ordinal),
                ExhaustedItemIds = new HashSet<string>(StringComparer.Ordinal),
                TagCounts = new Dictionary<string, int>(StringComparer.Ordinal),
                HasFamiliarSource = false,
                ActiveItemCount = 0,
                CostItemCount = 0,
                CurrentFormId = null,
                HasChainLock = false,
                HasInstantResolve = false
            };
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
                SourceActorId = 1,
                TargetActorId = targetActorId,
                Position = Vec3.Zero,
                Damage = 10f
            };
        }

        private static ItemDef CreateZeroIcdHitTriggerItem()
        {
            ItemDef trigger = new ItemDef();
            trigger.Id = "T_test_zero_icd";
            trigger.Kind = "part";
            trigger.Subkind = "trigger";
            trigger.Pool = "part";
            trigger.Name = "零冷却命中";
            trigger.Rarity = Rarity.Common;
            trigger.Weight = 1f;
            trigger.Decay = 0.4f;
            trigger.Exhaust = false;
            trigger.Repeatable = true;
            trigger.Tags = new List<string> { "onHit" };
            trigger.AppTags = new List<string>();
            trigger.Selector = "";
            trigger.IcdMult = 1f;
            trigger.BaseIcd = 0f;
            trigger.IconId = "";
            trigger.Description = "测试用零冷却命中触发器";
            trigger.Params = new Dictionary<string, object>();
            trigger.Params["event"] = "on_hit";
            return trigger;
        }

        private static ComboInstance FindComboByEffect(PartAssembly assembly, string effectId)
        {
            for (int i = 0; i < assembly.Combos.Count; i++)
            {
                ComboInstance combo = assembly.Combos[i];
                if (combo.Effect != null && combo.Effect.Def != null && combo.Effect.Def.Id == effectId)
                {
                    return combo;
                }
            }

            return null;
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

        private static void SetPlayerHp(MockCombatWorldQuery query, float currentHp, float maxHp)
        {
            ActorSnapshot snapshot;
            if (!query.TryGetActorSnapshot(query.PlayerActorId, out snapshot))
            {
                snapshot = new ActorSnapshot
                {
                    ActorId = query.PlayerActorId,
                    IsAlive = true
                };
            }

            snapshot.CurrentHp = currentHp;
            snapshot.MaxHp = maxHp;
            snapshot.IsAlive = currentHp > 0f;
            query.Actors[query.PlayerActorId] = snapshot;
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
