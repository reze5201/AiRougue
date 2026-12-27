using System;
using System.Collections.Generic;
using AiRougue.Core.V4.Data;
using AiRougue.Core.V4.Engine;

namespace AiRougue.Core.V4.Expansion
{
    /// <summary>
    /// 单局扩充构筑状态（纯 C#，零 Unity 依赖）：
    /// 管理职业、局内锁定专属武器、已解锁/当前装备的器铭普攻改写、文房秘宝、连击计数、奇句天成赐名与升级祝福。
    /// </summary>
    public sealed class V4RunBuildState
    {
        public string SelectedArchetypeId = "apprentice";
        public string LockedWeaponCarrierId = "carrier_twin_daggers";
        public bool IsWeaponLocked = true;

        public readonly HashSet<string> OwnedRelics = new HashSet<string>(StringComparer.Ordinal);
        public readonly HashSet<string> UnlockedWeaponMods = new HashSet<string>(StringComparer.Ordinal);
        public string ActiveWeaponModId;

        public readonly HashSet<string> UnlockedBuildTitles = new HashSet<string>(StringComparer.Ordinal);
        public readonly List<V4BuildTitleDef> ActiveBuildTitles = new List<V4BuildTitleDef>(6);

        // 动态战斗状态（供乘区与秘宝联动）
        public int ComboCount;
        public float ComboTimer;
        public float ComboMaxDuration = 3.2f;
        public float StandStillTimer;
        public float CastFlowUntil;
        public float SwapSpeedUntil;
        public float MirrorWardUntil;
        public int MirrorWardCharges;
        public float MirrorCharmCooldown;
        public float SelfRootUntil;
        public float AttackSpeedBonus;
        public float MoveSpeedBonus;
        public float CritChanceBonus;
        public float CritDamageBonus;
        public float CastShieldBonus;
        public float MaxShieldBonus;
        public float DamageReductionBonus;
        public float StaminaRegenBonus;
        public int AttackComboStep;
        public int StaffElementCycleIndex;
        public int LeechSecondBucket;
        public float LeechAmountThisSecond;

        public bool HasRelic(string relicId)
        {
            return OwnedRelics.Contains(relicId);
        }

        public bool GrantRelic(string relicId, V4PlayerRuntimeState playerState)
        {
            if (string.IsNullOrEmpty(relicId) || V4ExpansionCatalog.GetRelic(relicId) == null) return false;
            bool added = OwnedRelics.Add(relicId);
            if (added && playerState != null && relicId == "R_OATH_SEAL")
            {
                playerState.HasOathSealRelic = true;
            }
            return added;
        }

        public V4RelicDef RollUnownedRelic(Random rng)
        {
            List<V4RelicDef> pool = new List<V4RelicDef>(V4ExpansionCatalog.Relics.Length);
            for (int i = 0; i < V4ExpansionCatalog.Relics.Length; i++)
            {
                if (!OwnedRelics.Contains(V4ExpansionCatalog.Relics[i].Id))
                {
                    pool.Add(V4ExpansionCatalog.Relics[i]);
                }
            }
            if (pool.Count == 0) return null;
            return pool[rng != null ? rng.Next(pool.Count) : 0];
        }

        public bool GrantWeaponMod(string modId)
        {
            V4WeaponModDef def = V4ExpansionCatalog.GetWeaponMod(modId);
            if (def == null) return false;
            bool added = UnlockedWeaponMods.Add(modId);
            ActiveWeaponModId = modId;
            return added;
        }

        public bool EquipWeaponMod(string modId)
        {
            if (string.IsNullOrEmpty(modId))
            {
                ActiveWeaponModId = null;
                return true;
            }
            if (!UnlockedWeaponMods.Contains(modId)) return false;
            ActiveWeaponModId = modId;
            return true;
        }

        public V4WeaponModDef RollUnownedWeaponMod(Random rng)
        {
            List<V4WeaponModDef> all = V4ExpansionCatalog.GetWeaponModsForCarrier(LockedWeaponCarrierId);
            List<V4WeaponModDef> pool = new List<V4WeaponModDef>(all.Count);
            for (int i = 0; i < all.Count; i++)
            {
                if (!UnlockedWeaponMods.Contains(all[i].Id))
                {
                    pool.Add(all[i]);
                }
            }
            if (pool.Count == 0) return null;
            return pool[rng != null ? rng.Next(pool.Count) : 0];
        }

        public void ApplyArchetypeStarter(string archetypeId, V4SentenceEngine engine, V4PlayerRuntimeState playerState, Random rng)
        {
            SelectedArchetypeId = string.IsNullOrEmpty(archetypeId) ? "apprentice" : archetypeId;
            if (engine == null || playerState == null) return;
            V4ConfigDatabase db = engine.Database;
            V4BagEntry ignored;

            if (SelectedArchetypeId == "bone_weaver")
            {
                V4AffixDef decay = null;
                if (db.TryGetAffix("C_MINION_DECAY", out decay))
                {
                    engine.Inventory.TryAddSingleAffix(decay, "织偶师行囊", out ignored);
                }
                V4AffixDef res = null;
                if (db.TryGetAffix("M_SUMMON_RESONANCE", out res))
                {
                    engine.Inventory.TryAddSingleAffix(res, "织偶师行囊", out ignored);
                }
            }
            else if (SelectedArchetypeId == "mad_editor")
            {
                playerState.MaxHp = Math.Max(80f, (float)Math.Round(playerState.MaxHp * 0.75f));
                playerState.CurrentHp = playerState.MaxHp;
                engine.Inventory.TryAddCleanser(true, "批注师禁匣", out ignored);
                if (db.LawList.Count > 0)
                {
                    V4LawDef pick = db.LawList[rng != null ? rng.Next(db.LawList.Count) : 0];
                    engine.Inventory.TryAddLaw(pick, "批注师禁匣", out ignored);
                }
            }
            else if (SelectedArchetypeId == "ink_merchant")
            {
                playerState.Gold = Math.Max(260, playerState.Gold + 170);
                GrantRelic("R_GOLD_ABACUS", playerState);
                V4BoundPhraseDef bp;
                if (db.TryGetBoundPhrase("BP_GOLD_STORM", out bp))
                {
                    engine.Inventory.TryAddBoundPhrase(bp, db, "书商私藏", out ignored);
                }
            }
            else if (SelectedArchetypeId == "combo_virtuoso")
            {
                GrantRelic("R_DOUBLE_BRUSH", playerState);
                V4BoundPhraseDef bp;
                if (db.TryGetBoundPhrase("BP_FINISHER_MARK", out bp))
                {
                    engine.Inventory.TryAddBoundPhrase(bp, db, "游侠秘传", out ignored);
                }
                V4AffixDef saw;
                if (db.TryGetAffix("E_CHAIN_SAW", out saw))
                {
                    engine.Inventory.TryAddSingleAffix(saw, "游侠秘传", out ignored);
                }
            }
            else if (SelectedArchetypeId == "fortress_scribe")
            {
                GrantRelic("R_BRASS_WEIGHT", playerState);
                V4BoundPhraseDef bp;
                if (db.TryGetBoundPhrase("BP_SIEGE_TURRET", out bp))
                {
                    engine.Inventory.TryAddBoundPhrase(bp, db, "墨匠秘传", out ignored);
                }
                V4AffixDef ward;
                if (db.TryGetAffix("E_MIRROR_WARD", out ward))
                {
                    engine.Inventory.TryAddSingleAffix(ward, "墨匠秘传", out ignored);
                }
            }
        }

        public void RegisterCombatHit(V4PlayerRuntimeState playerState)
        {
            ComboCount++;
            ComboMaxDuration = HasRelic("R_COMBO_METRONOME") ? 4.48f : 3.2f;
            ComboTimer = ComboMaxDuration;
            if (playerState != null) playerState.ComboCount = ComboCount;
        }

        public void TickTimers(float dt, float now, V4PlayerRuntimeState playerState)
        {
            if (MirrorCharmCooldown > 0f) MirrorCharmCooldown = Math.Max(0f, MirrorCharmCooldown - dt);
            if (ComboTimer > 0f)
            {
                ComboTimer -= dt;
                if (ComboTimer <= 0f)
                {
                    ComboCount = 0;
                    ComboTimer = 0f;
                }
            }
            if (playerState != null)
            {
                playerState.ComboCount = ComboCount;
                playerState.CastFlowActive = now < CastFlowUntil;
                playerState.HasOathSealRelic = HasRelic("R_OATH_SEAL");
            }
        }

        public void OnCleanserUsed(V4PlayerRuntimeState playerState)
        {
            if (playerState != null && HasRelic("R_DEW_GOURD"))
            {
                playerState.MaxHp += 16f;
                playerState.CurrentHp = Math.Min(playerState.MaxHp, playerState.CurrentHp + 16f);
                playerState.LocalAdditiveBonus += 0.07f;
            }
        }

        public float ComputeEffectiveDmgBonus(V4PlayerRuntimeState playerState, IReadOnlyList<V4CarrierInstance> carriers, bool isStandingStill)
        {
            float bonus = playerState != null ? playerState.LocalAdditiveBonus : 0f;
            if (isStandingStill && HasRelic("R_BRASS_WEIGHT")) bonus += 0.22f;
            if (HasRelic("R_EMPTY_MARGIN") && carriers != null)
            {
                int emptySlots = 0;
                for (int i = 0; i < carriers.Count; i++)
                {
                    V4CarrierInstance c = carriers[i];
                    if (c == null || c.Def == null) continue;
                    emptySlots += Math.Max(0, c.Def.TriggerSlots - c.Triggers.Count);
                    emptySlots += Math.Max(0, c.Def.EffectSlots - c.Effects.Count);
                    emptySlots += Math.Max(0, c.Def.MultiplierSlots - c.Multipliers.Count);
                    emptySlots += Math.Max(0, c.Def.CostSlots - c.Costs.Count);
                    emptySlots += Math.Max(0, c.Def.LawSlots - c.Laws.Count);
                }
                bonus += emptySlots * 0.045f;
            }
            return bonus;
        }

        public float ComputeEffectiveCritChance(V4PlayerRuntimeState playerState, float extra = 0f)
        {
            float c = 0.22f + CritChanceBonus + extra;
            if (playerState != null && HasRelic("R_GOLD_ABACUS"))
            {
                c += (playerState.Gold / 100) * 0.05f;
            }
            return Math.Min(1.5f, c);
        }

        public float ComputeEffectiveMaxShield(V4PlayerRuntimeState playerState)
        {
            float ms = 100f + MaxShieldBonus;
            if (playerState != null && HasRelic("R_GOLD_ABACUS"))
            {
                ms += (playerState.Gold / 100) * 12f;
            }
            return ms;
        }

        public float ComputeEffectiveAttackSpeedMult()
        {
            float m = 1f + AttackSpeedBonus;
            if (HasRelic("R_COMBO_METRONOME") && ComboCount >= 12) m += 0.22f;
            return m;
        }

        public float ComputeEffectiveMoveSpeedMult(float now)
        {
            float m = 1f + MoveSpeedBonus;
            if (now < SwapSpeedUntil) m *= 1.32f;
            if (HasRelic("R_COMBO_METRONOME") && ComboCount >= 12) m *= 1.14f;
            return m;
        }

        public float ComputeEffectiveDamageReduction()
        {
            return Math.Max(0f, Math.Min(0.50f, DamageReductionBonus));
        }

        public float ComputeEffectiveStaminaRegenMult()
        {
            return 1f + Math.Max(0f, StaminaRegenBonus);
        }

        public List<V4LevelBoonDef> RollThreeLevelBoons(Random rng)
        {
            List<V4LevelBoonDef> copy = new List<V4LevelBoonDef>(V4ExpansionCatalog.LevelBoons);
            List<V4LevelBoonDef> picked = new List<V4LevelBoonDef>(3);
            for (int i = 0; i < 3 && copy.Count > 0; i++)
            {
                int idx = rng != null ? rng.Next(copy.Count) : 0;
                picked.Add(copy[idx]);
                copy.RemoveAt(idx);
            }
            return picked;
        }

        public string ApplyLevelBoon(string boonId, V4PlayerRuntimeState p, Random rng, out V4RelicDef gainedRelic, out V4WeaponModDef gainedMod)
        {
            gainedRelic = null;
            gainedMod = null;
            if (p == null) return string.Empty;

            // 升级严格只强化角色基础数值，绝不赠送技能、秘宝或器铭形态
            switch (boonId)
            {
                case "stat_atk":
                case "ink_power":
                    p.LocalAdditiveBonus += 0.15f;
                    return "攻击强化：基础攻击力 +15%！";
                case "stat_hp":
                case "thick_page":
                    p.MaxHp += 35f;
                    p.CurrentHp = Math.Min(p.MaxHp, p.CurrentHp + p.MaxHp * 0.40f);
                    return "生命强化：最大生命 +35 并回复 40% 生命！";
                case "stat_speed":
                case "swift_step":
                    MoveSpeedBonus += 0.10f;
                    p.MaxStamina += 25f;
                    p.CurrentStamina = p.MaxStamina;
                    return "移速强化：基础移速 +10%、耐力上限 +25！";
                case "stat_crit":
                case "crimson_crit":
                    CritChanceBonus += 0.08f;
                    CritDamageBonus += 0.20f;
                    return "暴击强化：基础暴击率 +8%、暴击伤害 +20%！";
                case "stat_aspeed":
                case "swap_haste":
                    AttackSpeedBonus += 0.15f;
                    return "攻速强化：基础攻速 +15%！";
                case "stat_shield":
                    MaxShieldBonus += 45f;
                    p.MaxShield = ComputeEffectiveMaxShield(p);
                    p.CurrentShield = p.MaxShield;
                    return "护盾强化：最大护盾 +45 并补满护盾！";
                case "stat_armor":
                    DamageReductionBonus = Math.Min(0.50f, DamageReductionBonus + 0.08f);
                    p.MaxHp += 20f;
                    p.CurrentHp = Math.Min(p.MaxHp, p.CurrentHp + 20f);
                    return "防御强化：基础减伤 +8%、最大生命 +20！";
                case "stat_stamina":
                    p.MaxStamina += 35f;
                    p.CurrentStamina = p.MaxStamina;
                    StaminaRegenBonus += 0.25f;
                    return "耐力强化：耐力上限 +35、耐力恢复 +25%！";
                case "stat_balanced":
                    p.MaxHp += 22f;
                    p.CurrentHp = Math.Min(p.MaxHp, p.CurrentHp + 22f);
                    p.LocalAdditiveBonus += 0.08f;
                    MoveSpeedBonus += 0.05f;
                    return "均衡成长：最大生命 +22、攻击力 +8%、移速 +5%！";
                case "stat_berserk":
                case "blood_vow":
                    p.LocalAdditiveBonus += 0.24f;
                    CritChanceBonus += 0.05f;
                    p.MaxHp = Math.Max(80f, p.MaxHp - 15f);
                    p.CurrentHp = Math.Min(p.CurrentHp, p.MaxHp);
                    return "极限攻势：攻击力 +24%、暴击率 +5%（最大生命 -15）！";
                default:
                    p.MaxHp += 20f;
                    p.CurrentHp = Math.Min(p.MaxHp, p.CurrentHp + 20f);
                    return "基础成长：最大生命 +20！";
            }
        }

        public List<V4BuildTitleDef> RefreshBuildTitles(IReadOnlyList<V4CarrierInstance> carriers)
        {
            HashSet<string> ids = new HashSet<string>(StringComparer.Ordinal);
            if (carriers != null)
            {
                for (int i = 0; i < carriers.Count; i++)
                {
                    V4CarrierInstance c = carriers[i];
                    if (c == null || c.CompiledPlan == null || c.CompiledPlan.IsOverloaded) continue;
                    for (int t = 0; t < c.Triggers.Count; t++) ids.Add(c.Triggers[t].Def.Id);
                    for (int e = 0; e < c.Effects.Count; e++) ids.Add(c.Effects[e].Def.Id);
                    for (int m = 0; m < c.Multipliers.Count; m++) ids.Add(c.Multipliers[m].Def.Id);
                    for (int k = 0; k < c.Costs.Count; k++) ids.Add(c.Costs[k].Def.Id);
                    for (int l = 0; l < c.Laws.Count; l++) ids.Add(c.Laws[l].Def.Id);
                }
            }

            ActiveBuildTitles.Clear();
            List<V4BuildTitleDef> newlyUnlocked = new List<V4BuildTitleDef>(2);
            for (int i = 0; i < V4ExpansionCatalog.BuildTitles.Length; i++)
            {
                V4BuildTitleDef bt = V4ExpansionCatalog.BuildTitles[i];
                if (!MatchesTitle(bt, ids)) continue;
                ActiveBuildTitles.Add(bt);
                if (UnlockedBuildTitles.Add(bt.Id))
                {
                    newlyUnlocked.Add(bt);
                }
            }
            return newlyUnlocked;
        }

        private static bool MatchesTitle(V4BuildTitleDef bt, HashSet<string> ids)
        {
            if (bt.ReqAll != null)
            {
                for (int i = 0; i < bt.ReqAll.Length; i++)
                {
                    if (!ids.Contains(bt.ReqAll[i])) return false;
                }
            }
            if (bt.ReqAny != null && bt.ReqAny.Length > 0)
            {
                bool any = false;
                for (int i = 0; i < bt.ReqAny.Length; i++) if (ids.Contains(bt.ReqAny[i])) { any = true; break; }
                if (!any) return false;
            }
            if (bt.ReqAny2 != null && bt.ReqAny2.Length > 0)
            {
                bool any2 = false;
                for (int i = 0; i < bt.ReqAny2.Length; i++) if (ids.Contains(bt.ReqAny2[i])) { any2 = true; break; }
                if (!any2) return false;
            }
            return true;
        }
    }
}
