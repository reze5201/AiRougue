using System;
using System.Collections.Generic;
using System.IO;
using AiRougue.Core.Combat;
using AiRougue.Core.V4.Data;
using AiRougue.Core.V4.Engine;
using AiRougue.Core.V4.Expansion;
using AiRougue.Core.V4.OpenWorld;
using AiRougue.Core.V4.Story;
using NUnit.Framework;
using UnityEngine;

namespace AiRougue.Tests.EditMode
{
    /// <summary>
    /// 覆盖《未竟之页》扩充内容（T_MOVE 平衡、6 职业、4 锁定武器与 12 器铭、10 文房秘宝、
    /// 14 新词条 / 8 新绑定词组 / 5 新法则、10 升级赐福、16 奇句称号、三稿元存档、六枚古字与勇者洛恩公平试炼）。
    /// </summary>
    public class V4ExpansionAndStoryTests
    {
        private V4ConfigDatabase db;

        [SetUp]
        public void SetUp()
        {
            string v4Dir = Path.Combine(Application.streamingAssetsPath, "Config", "V4");
            db = V4ConfigLoader.LoadFromDirectory(v4Dir);
        }

        [Test]
        public void ExpansionConfigs_LoadAllNewAffixesPhrasesAndLaws()
        {
            Assert.GreaterOrEqual(db.AffixList.Count, 58, "应包含原版 + 14 个新扩充词条");
            Assert.GreaterOrEqual(db.BoundPhraseList.Count, 28, "应包含原版 + 8 个新绑定词组");
            Assert.GreaterOrEqual(db.LawList.Count, 21, "应包含原版 + 5 条新法则");

            // 验证踏步成势 T_MOVE 平衡参数
            V4AffixDef move = db.GetAffix("T_MOVE");
            Assert.IsNotNull(move);
            Assert.AreEqual(2, move.ComplexityCost);
            Assert.AreEqual(9.0f, move.Threshold, 0.01f);
            Assert.AreEqual(1.75f, move.BaseIcd, 0.01f);
            Assert.AreEqual(0.72f, move.TriggerEffectScale, 0.01f);
            Assert.AreEqual(3.8f, V4SafetyGuard.MinMoveTriggerDistanceMeters, 0.01f);

            // 验证新词条与新法则均可被查找
            Assert.IsNotNull(db.GetAffix("T_STAND"));
            Assert.IsNotNull(db.GetAffix("T_SHIELD_BREAK"));
            Assert.IsNotNull(db.GetAffix("T_COMBO_FINISHER"));
            Assert.IsNotNull(db.GetAffix("E_INK_CLONE"));
            Assert.IsNotNull(db.GetAffix("E_GOLD_RAIN"));
            Assert.IsNotNull(db.GetAffix("E_CHAIN_SAW"));
            Assert.IsNotNull(db.GetAffix("E_ECHO_MARK"));
            Assert.IsNotNull(db.GetAffix("E_MIRROR_WARD"));
            Assert.IsNotNull(db.GetAffix("M_GOLD_GREED"));
            Assert.IsNotNull(db.GetAffix("M_STATUS_HUNTER"));
            Assert.IsNotNull(db.GetAffix("M_CAST_FLOW"));
            Assert.IsNotNull(db.GetAffix("M_COMBO_RHYTHM"));
            Assert.IsNotNull(db.GetAffix("C_ROOT_CAST"));
            Assert.IsNotNull(db.GetAffix("C_AMMO_RELOAD"));
            Assert.IsNotNull(db.GetLaw("L_HOMING_SEEK"));
            Assert.IsNotNull(db.GetLaw("L_PROJ_NOVA"));
            Assert.IsNotNull(db.GetLaw("L_VAMP_ALL"));
            Assert.IsNotNull(db.GetLaw("L_ELEM_CHAOS"));
            Assert.IsNotNull(db.GetLaw("L_OVERCLOCK_CRIT"));
        }

        [Test]
        public void MovementTrigger_RespectsRebalancedThresholdScaleAndStationaryDecay()
        {
            V4SentenceEngine engine = new V4SentenceEngine(db);
            V4PlayerRuntimeState player = new V4PlayerRuntimeState { Position = new Vec3(0f, 0f, 0f) };
            string err;
            V4CarrierInstance staff = engine.EquipCarrier("carrier_abyss_staff", out err);
            Assert.IsNotNull(staff, err);

            V4BagEntry tMove, eBolt;
            Assert.IsTrue(engine.Inventory.TryAddSingleAffix(db.GetAffix("T_MOVE"), "test", out tMove));
            Assert.IsTrue(engine.Inventory.TryAddSingleAffix(db.GetAffix("E_BOLT"), "test", out eBolt));
            Assert.IsTrue(engine.TryEquipFromBag(tMove.EntryId, staff.InstanceId, out err), err);
            Assert.IsTrue(engine.TryEquipFromBag(eBolt.EntryId, staff.InstanceId, out err), err);

            Assert.AreEqual(0.72f, staff.CompiledPlan.TriggerEffectScaleFactor, 0.01f);

            List<V4ExecutionCommand> cmds = new List<V4ExecutionCommand>();
            // 移动 5m 不足以触发 9.0m 阈值
            engine.RecordMovement(5.0f, false, 1.0f, player, cmds);
            Assert.AreEqual(0, cmds.Count);

            // 站立衰减 2.5s 后清空大部分进度，再走 5m 仍不会立刻触发
            engine.DecayMovementAccumulators(2.5f);
            engine.RecordMovement(5.0f, false, 3.6f, player, cmds);
            Assert.AreEqual(0, cmds.Count);

            // 再补 4.5m 达到 >= 9.0m，成功触发一次弹幕
            engine.RecordMovement(4.5f, false, 4.0f, player, cmds);
            Assert.Greater(cmds.Count, 0);
        }

        [Test]
        public void ExpansionCatalog_Has6Archetypes12WeaponMods10Relics10BoonsAndBuildTitles()
        {
            Assert.AreEqual(6, V4ExpansionCatalog.Archetypes.Length);
            Assert.AreEqual(4, V4ExpansionCatalog.StarterWeaponIds.Length);
            Assert.AreEqual(12, V4ExpansionCatalog.WeaponMods.Length);
            Assert.AreEqual(10, V4ExpansionCatalog.Relics.Length);
            Assert.AreEqual(10, V4ExpansionCatalog.LevelBoons.Length);
            Assert.GreaterOrEqual(V4ExpansionCatalog.BuildTitles.Length, 16);

            // 验证 4 把锁定武器各有 3 种器铭改写
            for (int i = 0; i < V4ExpansionCatalog.StarterWeaponIds.Length; i++)
            {
                string wid = V4ExpansionCatalog.StarterWeaponIds[i];
                List<V4WeaponModDef> mods = V4ExpansionCatalog.GetWeaponModsForCarrier(wid);
                Assert.AreEqual(3, mods.Count, "武器 " + wid + " 应有 3 种器铭");
            }

            // 验证开局职业初始化与武器锁状态
            V4SentenceEngine engine = new V4SentenceEngine(db);
            V4PlayerRuntimeState player = new V4PlayerRuntimeState();
            string err;
            engine.EquipCarrier("carrier_twin_daggers", out err);

            V4RunBuildState build = new V4RunBuildState { LockedWeaponCarrierId = "carrier_twin_daggers", IsWeaponLocked = true };
            build.ApplyArchetypeStarter("ink_merchant", engine, player, new System.Random(42));
            Assert.IsTrue(build.HasRelic("R_GOLD_ABACUS"));
            Assert.GreaterOrEqual(player.Gold, 260);

            // 器铭解锁与切换
            Assert.IsTrue(build.GrantWeaponMod("WM_BLADE_IAI"));
            Assert.AreEqual("WM_BLADE_IAI", build.ActiveWeaponModId);
            Assert.IsTrue(build.EquipWeaponMod(string.Empty));
            Assert.IsNull(build.ActiveWeaponModId);
            Assert.IsFalse(build.EquipWeaponMod("WM_BOW_RICOCHET")); // 未解锁不可切换

            // 验证升级奖励全部仅加成基础数值，绝不赠送秘宝、器铭或技能触发类效果
            V4RunBuildState pureBuild = new V4RunBuildState();
            V4PlayerRuntimeState purePlayer = new V4PlayerRuntimeState();
            System.Random rng = new System.Random(101);
            for (int i = 0; i < V4ExpansionCatalog.LevelBoons.Length; i++)
            {
                V4RelicDef r;
                V4WeaponModDef wm;
                string msg = pureBuild.ApplyLevelBoon(V4ExpansionCatalog.LevelBoons[i].Id, purePlayer, rng, out r, out wm);
                Assert.IsFalse(string.IsNullOrEmpty(msg));
                Assert.IsNull(r, "升级不得赠送秘宝: " + V4ExpansionCatalog.LevelBoons[i].Id);
                Assert.IsNull(wm, "升级不得赠送武器器铭: " + V4ExpansionCatalog.LevelBoons[i].Id);
            }
            Assert.AreEqual(0, pureBuild.OwnedRelics.Count);
            Assert.AreEqual(0, pureBuild.UnlockedWeaponMods.Count);
            Assert.AreEqual(0f, pureBuild.CastShieldBonus, 0.0001f, "升级不得增加施法触发护盾");
            Assert.Greater(purePlayer.LocalAdditiveBonus, 0f);
            Assert.Greater(pureBuild.DamageReductionBonus, 0f);
            Assert.Greater(pureBuild.StaminaRegenBonus, 0f);
            Assert.Greater(pureBuild.AttackSpeedBonus, 0f);
            Assert.Greater(pureBuild.MoveSpeedBonus, 0f);
            Assert.Greater(pureBuild.MaxShieldBonus, 0f);
        }

        [Test]
        public void UnfinishedPageMeta_ThreeDraftProgressionSixAncientWordsAndJsonRoundtrip()
        {
            V4UnfinishedPageMeta meta = new V4UnfinishedPageMeta();
            Assert.AreEqual("第一稿", meta.GetDraftLabel());
            Assert.IsFalse(meta.IsLornTrialUnlocked);

            // 第一稿通关 -> 表结局
            Assert.AreEqual("draft1", meta.RecordFinalDraftClear());
            Assert.IsFalse(meta.Truth2Seen);
            Assert.IsNull(meta.TryUnlockWordForRegion("region_bone_wastes"), "一稿未见真相前不可点亮古字");

            // 第二稿通关 -> 真相结局，开启六枚古字
            Assert.AreEqual("draft2", meta.RecordFinalDraftClear());
            Assert.IsTrue(meta.Truth2Seen);

            for (int i = 0; i < V4UnfinishedPageMeta.AncientWords.Length; i++)
            {
                V4AncientWordDef w = meta.TryUnlockWordForRegion(V4UnfinishedPageMeta.AncientWords[i].RegionId);
                Assert.IsNotNull(w);
            }
            Assert.AreEqual(6, meta.UnlockedWordCount);
            Assert.IsTrue(meta.SentenceAssembled);
            Assert.IsTrue(meta.IsLornTrialUnlocked);

            // JSON 序列化往返
            string json = meta.ToJson();
            V4UnfinishedPageMeta restored = V4UnfinishedPageMeta.FromJson(json);
            Assert.AreEqual(meta.ClearCount, restored.ClearCount);
            Assert.AreEqual(meta.Truth2Seen, restored.Truth2Seen);
            Assert.AreEqual(meta.AncientWordMask, restored.AncientWordMask);
            Assert.AreEqual(meta.IsLornTrialUnlocked, restored.IsLornTrialUnlocked);

            // 洛恩试炼：无论输赢均计通关并进入真结局
            Assert.AreEqual("trueEndingLose", restored.RecordLornTrialFinished(false));
            Assert.IsTrue(restored.TrueEndingAchieved);
            Assert.AreEqual(1, restored.LornLosses);
            Assert.AreEqual("trueEndingWin", restored.RecordLornTrialFinished(true));
            Assert.AreEqual(1, restored.LornWins);
        }

        [Test]
        public void HeroLornTrialState_AdaptiveCapMirrorReflectAndBreakWindowWorkFairly()
        {
            V4LornTrialState lorn = new V4LornTrialState
            {
                AdaptiveSingleHitCap = 120f,
                ReflectCap = 30f,
                PlayerSingleHitCap = 45f
            };

            // 1. 常态下自适应上限限制单次过量爆发并有界反弹
            float reflect;
            float dmg = lorn.FilterIncomingDamageToLorn(300f, 1.0f, out reflect);
            Assert.AreEqual(120f, dmg, 0.01f);
            Assert.AreEqual(30f, reflect, 0.01f);

            // 2. 镜返状态拦截伤害并按上限反伤
            lorn.State = V4LornPhaseState.Mirror;
            dmg = lorn.FilterIncomingDamageToLorn(200f, 2.0f, out reflect);
            Assert.AreEqual(0f, dmg, 0.01f);
            Assert.AreEqual(30f, reflect, 0.01f);

            // 3. 收笔硬直窗口：无自适应截断、无反伤，可全力输出
            lorn.State = V4LornPhaseState.Recover;
            dmg = lorn.FilterIncomingDamageToLorn(300f, 3.0f, out reflect);
            Assert.AreEqual(300f, dmg, 0.01f);
            Assert.AreEqual(0f, reflect, 0.01f);

            // 4. 破坏窗口（9s）：常态下也解除自适应
            lorn.State = V4LornPhaseState.Idle;
            lorn.BreakUntil = 15.0f;
            dmg = lorn.FilterIncomingDamageToLorn(300f, 10.0f, out reflect);
            Assert.AreEqual(300f, dmg, 0.01f);
            Assert.AreEqual(0f, reflect, 0.01f);
        }

        [Test]
        public void BuildTitles_AllReferencedAffixAndLawIds_ExistInConfigDatabase()
        {
            for (int i = 0; i < V4ExpansionCatalog.BuildTitles.Length; i++)
            {
                V4BuildTitleDef bt = V4ExpansionCatalog.BuildTitles[i];
                AssertAllIdsExist(bt.Id, bt.ReqAll);
                AssertAllIdsExist(bt.Id, bt.ReqAny);
                AssertAllIdsExist(bt.Id, bt.ReqAny2);
            }
        }

        private void AssertAllIdsExist(string titleId, string[] ids)
        {
            if (ids == null) return;
            for (int i = 0; i < ids.Length; i++)
            {
                V4AffixDef aff;
                V4LawDef law;
                bool exists = db.TryGetAffix(ids[i], out aff) || db.TryGetLaw(ids[i], out law);
                Assert.IsTrue(exists, "奇句称号 " + titleId + " 引用了不存在的词条/法则 ID: " + ids[i]);
            }
        }

        [Test]
        public void OathSealRelic_NewLawsPropagation_AndDoubleBrushCooldownReduction_WorkCorrectly()
        {
            V4SentenceEngine engine = new V4SentenceEngine(db);
            V4PlayerRuntimeState player = new V4PlayerRuntimeState { Position = new Vec3(0f, 0f, 0f), MaxShield = 160f };
            string err;
            V4CarrierInstance array = engine.EquipCarrier("carrier_forbidden_array_legend", out err);
            Assert.IsNotNull(array, err);

            // 装备原装未拆缚句 BP_COMBO_RUSH (T_ATK + E_SPLIT_SHOT + M_COMBO_RHYTHM) + 2 条新法则 (L_ELEM_CHAOS + L_VAMP_ALL)
            V4BagEntry bp, lChaos, lVamp, cBlood;
            Assert.IsTrue(engine.Inventory.TryAddBoundPhrase(db.GetBoundPhrase("BP_COMBO_RUSH"), db, "test", out bp));
            Assert.IsTrue(engine.Inventory.TryAddLaw(db.GetLaw("L_ELEM_CHAOS"), "test", out lChaos));
            Assert.IsTrue(engine.Inventory.TryAddLaw(db.GetLaw("L_VAMP_ALL"), "test", out lVamp));
            Assert.IsTrue(engine.Inventory.TryAddSingleAffix(db.GetAffix("C_BLOOD_TAX"), "test", out cBlood));

            Assert.IsTrue(engine.TryEquipFromBag(bp.EntryId, array.InstanceId, out err), err);
            Assert.IsTrue(engine.TryEquipFromBag(lChaos.EntryId, array.InstanceId, out err), err);
            Assert.IsTrue(engine.TryEquipFromBag(lVamp.EntryId, array.InstanceId, out err), err);
            Assert.IsTrue(engine.TryEquipFromBag(cBlood.EntryId, array.InstanceId, out err), err);

            int complexityBefore = array.CompiledPlan.TotalComplexity;
            V4DamageBreakdown bdBefore, bdAfter;
            float dmgBefore = array.CompiledPlan.EvaluateEffectOutput(0, 0f, 1, V4Element.None, V4Element.None, 0, out bdBefore, 0, 0, false, false);

            // 启用秘宝「太古封蜡」：原装未拆缚句额外 -1 负载且输出 ×1.45
            player.HasOathSealRelic = true;
            engine.SetOathSealRelicActive(true);
            Assert.IsTrue(array.CompiledPlan.HasIntactBoundPhrase);
            Assert.AreEqual(complexityBefore - 1, array.CompiledPlan.TotalComplexity);
            float dmgAfter = array.CompiledPlan.EvaluateEffectOutput(0, 0f, 1, V4Element.None, V4Element.None, 0, out bdAfter, 0, 0, false, true);
            Assert.AreEqual(dmgBefore * 1.45f, dmgAfter, 0.05f);

            // 触发两次攻击：验证 L_ELEM_CHAOS 在老效果 E_SPLIT_SHOT 上轮转元素，且 L_VAMP_ALL 正确下发到命令
            List<V4ExecutionCommand> cmds1 = new List<V4ExecutionCommand>();
            List<V4ExecutionCommand> cmds2 = new List<V4ExecutionCommand>();
            engine.BeginFrame(1);
            engine.ProcessEvent(new V4CombatEvent { Kind = V4TriggerEventKind.OnAttackHit, Timestamp = 1.0f, TargetActorId = 10, SubjectTeam = V4ActorTeam.Enemy }, player, cmds1);

            // 秘宝「双毫笔架」缩减全部扳机冷却
            engine.ReduceAllTriggerCooldowns(0.6f);
            engine.BeginFrame(2);
            engine.ProcessEvent(new V4CombatEvent { Kind = V4TriggerEventKind.OnAttackHit, Timestamp = 1.05f, TargetActorId = 11, SubjectTeam = V4ActorTeam.Enemy }, player, cmds2);

            V4ExecutionCommand? split1 = null;
            V4ExecutionCommand? split2 = null;
            for (int i = 0; i < cmds1.Count; i++) if (cmds1[i].Kind == V4CommandKind.SpawnSplitVolley) split1 = cmds1[i];
            for (int i = 0; i < cmds2.Count; i++) if (cmds2[i].Kind == V4CommandKind.SpawnSplitVolley) split2 = cmds2[i];

            Assert.IsTrue(split1.HasValue && split2.HasValue, "双毫笔架减冷却后两次触发均应生成分裂弹幕");
            Assert.AreNotEqual(split1.Value.Element, split2.Value.Element, "L_ELEM_CHAOS 应在老效果 E_SPLIT_SHOT 上按六元素轮转");
            Assert.Greater(split1.Value.VampLeechRatio, 0.10f, "L_VAMP_ALL 应下发吸血比例至 E_SPLIT_SHOT");
        }

        [Test]
        public void RunSnapshotSerializer_PreservesExpansionBuildStateRelicsWeaponModsAndBoons()
        {
            V4OpenWorldSession session = new V4OpenWorldSession(db, V4RunMode.Mvp15Min, 77);
            session.InitializeDefaultLoadout();
            session.BuildState.SelectedArchetypeId = "ink_merchant";
            session.BuildState.LockedWeaponCarrierId = "carrier_starfall_bow";
            session.BuildState.IsWeaponLocked = true;
            session.BuildState.GrantRelic("R_OATH_SEAL", session.PlayerState);
            session.BuildState.GrantRelic("R_GOLD_ABACUS", session.PlayerState);
            session.BuildState.GrantWeaponMod("WM_BOW_RICOCHET");
            session.BuildState.AttackSpeedBonus = 0.28f;
            session.BuildState.MoveSpeedBonus = 0.10f;
            session.BuildState.CritChanceBonus = 0.16f;
            session.BuildState.CritDamageBonus = 0.40f;
            session.BuildState.CastShieldBonus = 20f;
            session.BuildState.MaxShieldBonus = 35f;
            session.PlayerState.CurrentShield = 42f;
            session.PlayerState.LocalAdditiveBonus = 0.30f;

            string json = V4RunSnapshotSerializer.SerializeToJson(session);
            V4OpenWorldSession restored = V4RunSnapshotSerializer.DeserializeFromJson(json, db, 77);

            Assert.AreEqual("ink_merchant", restored.BuildState.SelectedArchetypeId);
            Assert.AreEqual("carrier_starfall_bow", restored.BuildState.LockedWeaponCarrierId);
            Assert.IsTrue(restored.BuildState.IsWeaponLocked);
            Assert.IsTrue(restored.BuildState.HasRelic("R_OATH_SEAL"));
            Assert.IsTrue(restored.BuildState.HasRelic("R_GOLD_ABACUS"));
            Assert.IsTrue(restored.PlayerState.HasOathSealRelic);
            Assert.IsTrue(restored.BuildState.UnlockedWeaponMods.Contains("WM_BOW_RICOCHET"));
            Assert.AreEqual("WM_BOW_RICOCHET", restored.BuildState.ActiveWeaponModId);
            Assert.AreEqual(0.28f, restored.BuildState.AttackSpeedBonus, 0.001f);
            Assert.AreEqual(0.10f, restored.BuildState.MoveSpeedBonus, 0.001f);
            Assert.AreEqual(0.16f, restored.BuildState.CritChanceBonus, 0.001f);
            Assert.AreEqual(0.40f, restored.BuildState.CritDamageBonus, 0.001f);
            Assert.AreEqual(20f, restored.BuildState.CastShieldBonus, 0.001f);
            Assert.AreEqual(35f, restored.BuildState.MaxShieldBonus, 0.001f);
            Assert.AreEqual(42f, restored.PlayerState.CurrentShield, 0.01f);
            Assert.AreEqual(0.30f, restored.PlayerState.LocalAdditiveBonus, 0.001f);
        }

        [Test]
        public void CombinationAudit_BloodTaxFeedsHpLoss_StandThreshold_CrossTeamChainLink_AndAllLawsAndPhrasesCompile()
        {
            V4SentenceEngine engine = new V4SentenceEngine(db);
            V4PlayerRuntimeState player = new V4PlayerRuntimeState { MaxHp = 200f, CurrentHp = 200f, MaxShield = 120f };
            string err;

            // 1. 血税契约 (C_BLOOD_TAX) 反哺 失血脉冲 (T_HPLOSS) 与 L_HP_LOSS_WIDE
            V4CarrierInstance cWeapon = engine.EquipCarrier("carrier_twin_daggers", out err);
            V4CarrierInstance cHpLoss = engine.EquipCarrier("carrier_passive_core", out err);
            V4BagEntry tAtk, eBolt, cBlood, tHpLoss, eNova;
            engine.Inventory.TryAddSingleAffix(db.GetAffix("T_ATK"), "test", out tAtk);
            engine.Inventory.TryAddSingleAffix(db.GetAffix("E_BOLT"), "test", out eBolt);
            engine.Inventory.TryAddSingleAffix(db.GetAffix("C_BLOOD_TAX"), "test", out cBlood);
            engine.Inventory.TryAddSingleAffix(db.GetAffix("T_HPLOSS"), "test", out tHpLoss);
            engine.Inventory.TryAddSingleAffix(db.GetAffix("E_SPIKE_NOVA"), "test", out eNova);
            Assert.IsTrue(engine.TryEquipFromBag(tAtk.EntryId, cWeapon.InstanceId, out err), err);
            Assert.IsTrue(engine.TryEquipFromBag(eBolt.EntryId, cWeapon.InstanceId, out err), err);
            Assert.IsTrue(engine.TryEquipFromBag(cBlood.EntryId, cWeapon.InstanceId, out err), err);
            Assert.IsTrue(engine.TryEquipFromBag(tHpLoss.EntryId, cHpLoss.InstanceId, out err), err);
            Assert.IsTrue(engine.TryEquipFromBag(eNova.EntryId, cHpLoss.InstanceId, out err), err);

            List<V4ExecutionCommand> cmds = new List<V4ExecutionCommand>(16);
            engine.BeginFrame(1);
            engine.ProcessEvent(new V4CombatEvent
            {
                Kind = V4TriggerEventKind.OnAttackHit,
                Timestamp = 1.0f,
                TargetActorId = 50,
                SubjectTeam = V4ActorTeam.Enemy
            }, player, cmds);

            bool sawNovaFromBloodTax = false;
            for (int i = 0; i < cmds.Count; i++) if (cmds[i].Kind == V4CommandKind.AoeNovaDamage) sawNovaFromBloodTax = true;
            Assert.IsTrue(sawNovaFromBloodTax, "C_BLOOD_TAX 扣血必须正确反哺触发另一载体上的 T_HPLOSS 失血脉冲！");

            // 2. T_STAND 站定蓄势必须遵守 0.95s 阈值（0.50s 不应提前触发，1.00s 触发）
            V4CarrierInstance cStand = engine.EquipCarrier("carrier_forbidden_array", out err);
            V4BagEntry tStand, eQuake;
            engine.Inventory.TryAddSingleAffix(db.GetAffix("T_STAND"), "test", out tStand);
            engine.Inventory.TryAddSingleAffix(db.GetAffix("E_EARTH_QUAKE"), "test", out eQuake);
            Assert.IsTrue(engine.TryEquipFromBag(tStand.EntryId, cStand.InstanceId, out err), err);
            Assert.IsTrue(engine.TryEquipFromBag(eQuake.EntryId, cStand.InstanceId, out err), err);

            cmds.Clear();
            engine.BeginFrame(2);
            engine.ProcessEvent(new V4CombatEvent { Kind = V4TriggerEventKind.OnStandStill, Timestamp = 2.0f, SubjectTeam = V4ActorTeam.Player, Value = 0.50f }, player, cmds);
            Assert.AreEqual(0, cmds.Count, "T_STAND 站定 0.50s < 0.95s 绝不可提前触发");
            engine.ProcessEvent(new V4CombatEvent { Kind = V4TriggerEventKind.OnStandStill, Timestamp = 2.5f, SubjectTeam = V4ActorTeam.Player, Value = 1.00f }, player, cmds);
            Assert.Greater(cmds.Count, 0, "T_STAND 站定达到 1.00s >= 0.95s 应正常触发");

            // 3. L_CHAIN_LINK 跨阵营因果链（Enemy 扳机载体联动 Self 扳机载体，不应因 SubjectTeam 失配被吞）
            V4SentenceEngine chainEng = new V4SentenceEngine(db);
            V4CarrierInstance src = chainEng.EquipCarrier("carrier_forbidden_array_legend", out err);
            V4CarrierInstance dst = chainEng.EquipCarrier("carrier_passive_core", out err);
            V4BagEntry sT, sE, sLaw, sCost, dT, dE;
            chainEng.Inventory.TryAddSingleAffix(db.GetAffix("T_ATK"), "test", out sT);
            chainEng.Inventory.TryAddSingleAffix(db.GetAffix("E_BOLT"), "test", out sE);
            chainEng.Inventory.TryAddLaw(db.GetLaw("L_CHAIN_LINK"), "test", out sLaw);
            chainEng.Inventory.TryAddSingleAffix(db.GetAffix("C_BLOOD_TAX"), "test", out sCost);
            chainEng.Inventory.TryAddSingleAffix(db.GetAffix("T_ACTIVE"), "test", out dT);
            chainEng.Inventory.TryAddSingleAffix(db.GetAffix("E_GOLD_RAIN"), "test", out dE);
            Assert.IsTrue(chainEng.TryEquipFromBag(sT.EntryId, src.InstanceId, out err), err);
            Assert.IsTrue(chainEng.TryEquipFromBag(sE.EntryId, src.InstanceId, out err), err);
            Assert.IsTrue(chainEng.TryEquipFromBag(sLaw.EntryId, src.InstanceId, out err), err);
            Assert.IsTrue(chainEng.TryEquipFromBag(sCost.EntryId, src.InstanceId, out err), err);
            Assert.IsTrue(chainEng.TryEquipFromBag(dT.EntryId, dst.InstanceId, out err), err);
            Assert.IsTrue(chainEng.TryEquipFromBag(dE.EntryId, dst.InstanceId, out err), err);
            chainEng.SetLinkedCarrier(src.InstanceId, dst.InstanceId);

            cmds.Clear();
            chainEng.BeginFrame(1);
            chainEng.ProcessEvent(new V4CombatEvent { Kind = V4TriggerEventKind.OnAttackHit, Timestamp = 3.0f, TargetActorId = 99, SubjectTeam = V4ActorTeam.Enemy }, player, cmds);
            bool sawChainedGoldRain = false;
            for (int i = 0; i < cmds.Count; i++) if (cmds[i].Kind == V4CommandKind.SpawnGoldRain) sawChainedGoldRain = true;
            Assert.IsTrue(sawChainedGoldRain, "L_CHAIN_LINK 跨阵营联动（T_ATK[Enemy] → T_ACTIVE[Self]）必须正确触发目标载体效果！");

            // 4. 绑定词组乘区去重校验：已装 M_GOLD_GREED 后再装含 M_GOLD_GREED 的绑定词组 BP_GOLD_STORM 必须拦截
            V4SentenceEngine dupEng = new V4SentenceEngine(db);
            V4CarrierInstance dupCar = dupEng.EquipCarrier("carrier_starfall_bow", out err);
            V4BagEntry mGold, bpGold;
            dupEng.Inventory.TryAddSingleAffix(db.GetAffix("M_GOLD_GREED"), "test", out mGold);
            dupEng.Inventory.TryAddBoundPhrase(db.GetBoundPhrase("BP_GOLD_STORM"), db, "test", out bpGold);
            Assert.IsTrue(dupEng.TryEquipFromBag(mGold.EntryId, dupCar.InstanceId, out err), err);
            Assert.IsFalse(dupEng.TryEquipFromBag(bpGold.EntryId, dupCar.InstanceId, out err), "绑定词组内包含重复乘区时必须拒绝装配");

            // 5. 全量 21 条法则逐一编译无异常且产生有效补丁溯源
            for (int i = 0; i < db.LawList.Count; i++)
            {
                V4SentenceEngine lawEng = new V4SentenceEngine(db);
                V4CarrierInstance lc = lawEng.EquipCarrier("carrier_forbidden_array_legend", out err);
                V4BagEntry lt, le1, le2, ll, lc1, lc2;
                lawEng.Inventory.TryAddSingleAffix(db.GetAffix("T_ATK"), "test", out lt);
                lawEng.Inventory.TryAddSingleAffix(db.GetAffix("E_BOLT"), "test", out le1);
                lawEng.Inventory.TryAddSingleAffix(db.GetAffix("E_BOLT"), "test", out le2);
                lawEng.Inventory.TryAddLaw(db.LawList[i], "test", out ll);
                lawEng.Inventory.TryAddSingleAffix(db.GetAffix("C_BLOOD_TAX"), "test", out lc1);
                lawEng.Inventory.TryAddSingleAffix(db.GetAffix("C_MINION_DECAY"), "test", out lc2);
                Assert.IsTrue(lawEng.TryEquipFromBag(lt.EntryId, lc.InstanceId, out err), err);
                Assert.IsTrue(lawEng.TryEquipFromBag(le1.EntryId, lc.InstanceId, out err), err);
                Assert.IsTrue(lawEng.TryEquipFromBag(le2.EntryId, lc.InstanceId, out err), err);
                Assert.IsTrue(lawEng.TryEquipFromBag(ll.EntryId, lc.InstanceId, out err), err);
                Assert.IsTrue(lawEng.TryEquipFromBag(lc1.EntryId, lc.InstanceId, out err), err);
                Assert.IsTrue(lawEng.TryEquipFromBag(lc2.EntryId, lc.InstanceId, out err), err);
                Assert.AreEqual(1, lc.CompiledPlan.PatchTraces.Count, "法则 " + db.LawList[i].Id + " 必须产生有效 PatchTrace");
            }
        }
    }
}
