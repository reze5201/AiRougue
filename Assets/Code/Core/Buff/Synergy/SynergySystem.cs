using System;
using System.Collections.Generic;
using AiRougue.Core.Buff.Assembly;
using AiRougue.Core.Buff.Element;
using AiRougue.Core.Combat;

namespace AiRougue.Core.Buff.Synergy
{
    public sealed class ResonanceDef
    {
        public string Id;
        public string Name;
        public string Description;
    }

    public sealed class SynergyDef
    {
        public string Id;
        public string Name;
        public string ReqA;
        public string ReqB;
        public string Description;
    }

    /// <summary>
    /// 方案.txt §8.7 双生共鸣（10 条，每局上限 2 且随机挑选）与 §8.8 以撒式两两专属协同（10 条，无上限）。
    /// </summary>
    public sealed class SynergySystem
    {
        public const int ResonanceLimit = 2;

        private static readonly List<ResonanceDef> AllResonances = new List<ResonanceDef>
        {
            new ResonanceDef { Id = "res_melt", Name = "冰火共鸣", Description = "融化反应伤害 +30%" },
            new ResonanceDef { Id = "res_burn", Name = "爆燃共鸣", Description = "爆燃反应伤害 +30%" },
            new ResonanceDef { Id = "res_shock", Name = "导电共鸣", Description = "导电反应伤害 +40%" },
            new ResonanceDef { Id = "res_crit", Name = "暴击弹幕", Description = "暴击伤害 +15%，暴击时额外发射 2 发追踪子弹(60%伤害)" },
            new ResonanceDef { Id = "res_crit_element", Name = "元素暴击", Description = "暴击时追加一次 70% 强度元素链结算" },
            new ResonanceDef { Id = "res_thorns", Name = "荆棘壁垒", Description = "受击时对周围敌人造成 1.5× 攻击力爆炸反伤" },
            new ResonanceDef { Id = "res_barrage", Name = "弹幕炼金", Description = "投射物命中时附加链末端元素(80%强度)" },
            new ResonanceDef { Id = "res_familiar", Name = "跟班齐射", Description = "跟班每次发射 2 发，命中附加链末端元素(80%强度)" },
            new ResonanceDef { Id = "res_overcharge", Name = "超频", Description = "所有组合 ICD -20%" },
            new ResonanceDef { Id = "res_guardian", Name = "元素护壁", Description = "使用主动时对全屏敌人结算 70% 强度元素链" }
        };

        private static readonly List<SynergyDef> AllSynergies = new List<SynergyDef>
        {
            new SynergyDef { Id = "syn_split_pierce", Name = "裂片风暴", ReqA = "E_pierce", ReqB = "E_split", Description = "分裂弹不再减伤，所有投射物额外 +1 穿透" },
            new SynergyDef { Id = "syn_cluster", Name = "集束炸弹", ReqA = "E_explode", ReqB = "E_split", Description = "投射物命中时额外爆炸（半径 1.8m，35% 伤害）" },
            new SynergyDef { Id = "syn_boomerang", Name = "回旋飞盘", ReqA = "E_return", ReqB = "E_bounce", Description = "回旋弹 +1 弹跳，伤害 +15%" },
            new SynergyDef { Id = "syn_bomb_familiar", Name = "自爆跟班", ReqA = "E_spawn", ReqB = "E_explode", Description = "跟班/微型体命中时爆炸（半径 1.8m，50% 伤害）" },
            new SynergyDef { Id = "syn_taunt_bomb", Name = "嘲讽炸弹", ReqA = "E_taunt", ReqB = "E_explode", Description = "嘲讽触发时在中心爆炸（半径 3.2m，80% 攻击力）" },
            new SynergyDef { Id = "syn_holy_bulwark", Name = "神圣壁垒", ReqA = "E_shield", ReqB = "E_heal", Description = "获盾时回复 1.5% 生命；治疗时额外 +2 护盾" },
            new SynergyDef { Id = "syn_ironwall", Name = "铁壁", ReqA = "E_block", ReqB = "E_shield", Description = "格挡成功后额外获得 10 点护盾" },
            new SynergyDef { Id = "syn_elemental_burst", Name = "元素爆裂", ReqA = "E_apply_state", ReqB = "E_explode", Description = "爆炸命中时对存活敌人附加链末端元素(60%强度)" },
            new SynergyDef { Id = "syn_pierce_return", Name = "穿心回旋", ReqA = "E_pierce", ReqB = "E_return", Description = "投射物额外 +2 穿透，伤害 +20%" },
            new SynergyDef { Id = "syn_bounce_bomb", Name = "弹跳炸弹", ReqA = "E_bounce", ReqB = "E_explode", Description = "投射物每次弹跳时爆炸（半径 1.6m，40% 伤害）" }
        };

        private static readonly string[] ProjectilePassiveIds = new[] { "E_pierce", "E_bounce", "E_split", "E_return" };

        private readonly HashSet<string> activeResonanceIds = new HashSet<string>(StringComparer.Ordinal);
        private readonly List<ResonanceDef> activeResonances = new List<ResonanceDef>(ResonanceLimit);
        private readonly HashSet<string> activeSynergyIds = new HashSet<string>(StringComparer.Ordinal);
        private readonly List<SynergyDef> activeSynergies = new List<SynergyDef>(10);

        public event Action<ResonanceDef> OnResonanceActivated;
        public event Action<SynergyDef> OnSynergyActivated;

        public IReadOnlyList<ResonanceDef> ActiveResonances { get { return activeResonances; } }
        public IReadOnlyList<SynergyDef> ActiveSynergies { get { return activeSynergies; } }

        public bool HasResonance(string id) { return activeResonanceIds.Contains(id); }
        public bool HasSynergy(string id) { return activeSynergyIds.Contains(id); }

        /// <summary>
        /// 每次获得新条目后重评双生共鸣与两两协同；返回本轮新激活的条目数量。
        /// </summary>
        public int Evaluate(
            PartAssembly assembly,
            ElementChainEngine elementChain,
            Dictionary<string, int> tagCounts,
            int activeItemCount,
            Random rng)
        {
            int newlyUnlocked = 0;

            // 1. 评估 10 条以撒式两两专属协同（无上限，永久保留）
            for (int i = 0; i < AllSynergies.Count; i++)
            {
                SynergyDef syn = AllSynergies[i];
                if (activeSynergyIds.Contains(syn.Id))
                {
                    continue;
                }

                if (assembly.HasEffectDef(syn.ReqA) && assembly.HasEffectDef(syn.ReqB))
                {
                    activeSynergyIds.Add(syn.Id);
                    activeSynergies.Add(syn);
                    newlyUnlocked++;
                    if (OnSynergyActivated != null)
                    {
                        OnSynergyActivated(syn);
                    }
                }
            }

            // 2. 评估 10 条双生共鸣（上限 2，超名额时随机抽取，v2.9）
            int remainingSlots = ResonanceLimit - activeResonances.Count;
            if (remainingSlots <= 0)
            {
                return newlyUnlocked;
            }

            List<ResonanceDef> qualified = new List<ResonanceDef>();
            for (int i = 0; i < AllResonances.Count; i++)
            {
                ResonanceDef res = AllResonances[i];
                if (activeResonanceIds.Contains(res.Id))
                {
                    continue;
                }

                if (CheckResonanceCondition(res.Id, assembly, elementChain, tagCounts, activeItemCount))
                {
                    qualified.Add(res);
                }
            }

            while (remainingSlots > 0 && qualified.Count > 0)
            {
                int pickIdx = rng != null ? rng.Next(qualified.Count) : 0;
                ResonanceDef picked = qualified[pickIdx];
                qualified.RemoveAt(pickIdx);

                activeResonanceIds.Add(picked.Id);
                activeResonances.Add(picked);
                remainingSlots--;
                newlyUnlocked++;

                if (OnResonanceActivated != null)
                {
                    OnResonanceActivated(picked);
                }
            }

            return newlyUnlocked;
        }

        private static bool CheckResonanceCondition(
            string resId,
            PartAssembly assembly,
            ElementChainEngine chain,
            Dictionary<string, int> tagCounts,
            int activeItemCount)
        {
            int chainLen = chain != null ? chain.Chain.Count : 0;
            bool hasCritCombo = assembly != null && assembly.HasComboListeningEvent(GameEventKind.OnCrit);
            bool attackIsProjectile = assembly != null && ContainsString(assembly.CurrentAttackTags, "projectile");

            switch (resId)
            {
                case "res_melt":
                    return chainLen >= 3 && chain.ContainsElement(ElementType.Fire) && chain.ContainsElement(ElementType.Ice);
                case "res_burn":
                    return chainLen >= 3 && chain.ContainsElement(ElementType.Fire) && chain.ContainsElement(ElementType.Poison);
                case "res_shock":
                    return chainLen >= 3 && chain.ContainsElement(ElementType.Ice) && chain.ContainsElement(ElementType.Shock);
                case "res_crit":
                    return attackIsProjectile && hasCritCombo;
                case "res_crit_element":
                    return chainLen >= 3 && hasCritCombo;
                case "res_thorns":
                    return GetTagCount(tagCounts, "defense") >= 2 && assembly != null && assembly.HasTriggerDef("T_hurt");
                case "res_barrage":
                    return CountOwnedProjectilePassives(assembly) >= 2 && chainLen >= 1;
                case "res_familiar":
                    return GetTagCount(tagCounts, "familiar") >= 6 && chainLen >= 1;
                case "res_overcharge":
                    return assembly != null && assembly.Combos.Count >= 8;
                case "res_guardian":
                    return activeItemCount >= 2 && chainLen >= 3;
                default:
                    return false;
            }
        }

        private static int CountOwnedProjectilePassives(PartAssembly assembly)
        {
            if (assembly == null)
            {
                return 0;
            }

            int count = 0;
            for (int i = 0; i < ProjectilePassiveIds.Length; i++)
            {
                if (assembly.HasEffectDef(ProjectilePassiveIds[i]))
                {
                    count++;
                }
            }

            return count;
        }

        private static int GetTagCount(Dictionary<string, int> tagCounts, string tag)
        {
            int c;
            return tagCounts != null && tagCounts.TryGetValue(tag, out c) ? c : 0;
        }

        private static bool ContainsString(IReadOnlyList<string> list, string target)
        {
            if (list == null)
            {
                return false;
            }

            for (int i = 0; i < list.Count; i++)
            {
                if (string.Equals(list[i], target, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
