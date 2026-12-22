using System.Collections.Generic;

namespace AiRougue.Core.Buff.Element
{
    public sealed class ElementBaseDef
    {
        public ElementType Element;
        public StatusType AppliedStatus;
        public float BaseDamageCoeff;
        public float DurationSeconds;
        public bool IsDot;
    }

    public sealed class ElementReactionDef
    {
        public string Id;
        public string Name;
        public ElementType First;
        public ElementType Second;
        public float BaseMultiplier;
        public StatusType AppliedStatus;
        public float AppliedDuration;
        public StatusType UtilizedStatus;
        public float UtilizedBonus;
        public string IntermediateTag;
        public string PairedModifierId;
        public float AoeRadius;
    }

    public sealed class OrderedTerminalDef
    {
        public string Name;
        public ElementType E1;
        public ElementType E2;
        public ElementType E3;
        public string TargetReactionTag; // 匹配中间态 tag，例如 "melt", "rot_ice", "explosive"
        public float DamageMultiplier;
        public float RadiusMultiplier;
    }

    /// <summary>
    /// 方案.txt §10.2 - §10.5 完整静态规则表（8 元素、28 个无序反应、15 条顺序终态）。
    /// </summary>
    public static class ElementReactionTable
    {
        private static readonly Dictionary<ElementType, ElementBaseDef> BaseDefs = new Dictionary<ElementType, ElementBaseDef>();
        private static readonly Dictionary<int, ElementReactionDef> ReactionsByPair = new Dictionary<int, ElementReactionDef>();
        private static readonly List<OrderedTerminalDef> OrderedTerminals = new List<OrderedTerminalDef>();

        static ElementReactionTable()
        {
            RegisterBaseDefs();
            RegisterReactions();
            RegisterOrderedTerminals();
        }

        public static ElementBaseDef GetBaseDef(ElementType element)
        {
            ElementBaseDef def;
            return BaseDefs.TryGetValue(element, out def) ? def : BaseDefs[ElementType.Fire];
        }

        public static bool TryLookupReaction(ElementType a, ElementType b, out ElementReactionDef reaction)
        {
            if (a == b)
            {
                reaction = null;
                return false;
            }

            return ReactionsByPair.TryGetValue(MakeUnorderedPairKey(a, b), out reaction);
        }

        public static OrderedTerminalDef TryMatchOrderedTerminal(IList<ElementType> orderedChain)
        {
            if (orderedChain == null || orderedChain.Count != 3)
            {
                return null;
            }

            ElementType e1 = orderedChain[0];
            ElementType e2 = orderedChain[1];
            ElementType e3 = orderedChain[2];

            for (int i = 0; i < OrderedTerminals.Count; i++)
            {
                OrderedTerminalDef def = OrderedTerminals[i];
                if (def.E1 == e1 && def.E2 == e2 && def.E3 == e3)
                {
                    return def;
                }
            }

            return null;
        }

        private static int MakeUnorderedPairKey(ElementType a, ElementType b)
        {
            int ia = (int)a;
            int ib = (int)b;
            return ia < ib ? (ia * 16 + ib) : (ib * 16 + ia);
        }

        private static void RegisterBaseDefs()
        {
            AddBase(ElementType.Fire, StatusType.Burn, 0.15f, 3.0f, true);
            AddBase(ElementType.Ice, StatusType.Slow, 0.08f, 2.0f, false);
            AddBase(ElementType.Poison, StatusType.Toxin, 0.12f, 4.0f, true);
            AddBase(ElementType.Shock, StatusType.Shock, 0.20f, 1.5f, false);
            AddBase(ElementType.Bleed, StatusType.Bleed, 0.10f, 3.0f, true);
            AddBase(ElementType.ArmorBreak, StatusType.ArmorBreak, 0.10f, 4.0f, false);
            AddBase(ElementType.Weak, StatusType.Weak, 0.10f, 4.0f, false);
            AddBase(ElementType.Mark, StatusType.Mark, 0.0f, 4.0f, false);
        }

        private static void AddBase(ElementType el, StatusType status, float coeff, float duration, bool isDot)
        {
            BaseDefs[el] = new ElementBaseDef
            {
                Element = el,
                AppliedStatus = status,
                BaseDamageCoeff = coeff,
                DurationSeconds = duration,
                IsDot = isDot
            };
        }

        private static void RegisterReactions()
        {
            // 火系 7 条
            AddR("melt", "融化", ElementType.Fire, ElementType.Ice, 2.0f, StatusType.Vulnerable, 3f, StatusType.Slow, 0.20f, "melt", "melt_mod", 0f);
            AddR("explosive", "爆燃", ElementType.Fire, ElementType.Poison, 1.5f, StatusType.Burn, 3f, StatusType.Vulnerable, 0.25f, "explosive", "explosive_mod", 2.5f);
            AddR("overload", "过载", ElementType.Fire, ElementType.Shock, 1.4f, StatusType.Overload, 3f, StatusType.Burn, 0.25f, "overload", null, 2.2f);
            AddR("burn_bleed", "灼血", ElementType.Fire, ElementType.Bleed, 1.2f, StatusType.Scorch, 3f, StatusType.Bleed, 0.20f, "burn_bleed", null, 0f);
            AddR("melt_armor", "熔甲", ElementType.Fire, ElementType.ArmorBreak, 1.1f, StatusType.MeltArmor, 4f, StatusType.Burn, 0.20f, "melt_armor", null, 0f);
            AddR("burn_weak", "灼弱", ElementType.Fire, ElementType.Weak, 1.15f, StatusType.Scorch, 3f, StatusType.Weak, 0.20f, "burn_weak", null, 0f);
            AddR("burn_mark", "火标", ElementType.Fire, ElementType.Mark, 1.2f, StatusType.Burn, 3f, StatusType.Mark, 0.20f, "burn_mark", null, 1.8f);

            // 冰系 6 条
            AddR("rot_ice", "腐冰", ElementType.Ice, ElementType.Poison, 1.0f, StatusType.Slow, 3f, StatusType.Vulnerable, 0.30f, "rot_ice", null, 0f);
            AddR("conduct", "导电", ElementType.Ice, ElementType.Shock, 1.3f, StatusType.Conduct, 3f, StatusType.Slow, 0.20f, "conduct", "conduct_mod", 2.5f);
            AddR("freeze_bleed", "冻血", ElementType.Ice, ElementType.Bleed, 1.1f, StatusType.Slow, 2f, StatusType.Bleed, 0.25f, "freeze_bleed", null, 0f);
            AddR("brittle", "脆甲", ElementType.Ice, ElementType.ArmorBreak, 1.2f, StatusType.Slow, 2f, StatusType.ArmorBreak, 0.20f, "brittle", null, 0f);
            AddR("freeze_weak", "冻弱", ElementType.Ice, ElementType.Weak, 1.0f, StatusType.Slow, 2f, StatusType.Weak, 0.20f, "freeze_weak", null, 0f);
            AddR("freeze_mark", "冰标", ElementType.Ice, ElementType.Mark, 1.0f, StatusType.Freeze, 1f, StatusType.Mark, 0.20f, "freeze_mark", null, 0f);

            // 毒系 5 条
            AddR("shock_poison", "电毒", ElementType.Poison, ElementType.Shock, 1.2f, StatusType.ShockPoison, 3f, StatusType.Slow, 0.20f, "shock_poison", null, 0f);
            AddR("bleed_poison", "血毒", ElementType.Poison, ElementType.Bleed, 1.2f, StatusType.Toxin, 4f, StatusType.Bleed, 0.25f, "bleed_poison", null, 0f);
            AddR("corrode", "蚀甲", ElementType.Poison, ElementType.ArmorBreak, 1.1f, StatusType.Toxin, 4f, StatusType.ArmorBreak, 0.20f, "corrode", null, 0f);
            AddR("weak_poison", "弱毒", ElementType.Poison, ElementType.Weak, 1.1f, StatusType.Toxin, 4f, StatusType.Weak, 0.20f, "weak_poison", null, 0f);
            AddR("poison_mark", "毒标", ElementType.Poison, ElementType.Mark, 1.1f, StatusType.Toxin, 4f, StatusType.Mark, 0.20f, "poison_mark", null, 2.0f);

            // 电系 4 条
            AddR("bleed_shock", "血电", ElementType.Shock, ElementType.Bleed, 1.15f, StatusType.Shock, 1.5f, StatusType.Bleed, 0.20f, "bleed_shock", null, 0f);
            AddR("shock_armor", "电甲", ElementType.Shock, ElementType.ArmorBreak, 1.1f, StatusType.Shock, 2.25f, StatusType.ArmorBreak, 0.20f, "shock_armor", null, 0f);
            AddR("shock_weak", "电弱", ElementType.Shock, ElementType.Weak, 1.1f, StatusType.Shock, 1.5f, StatusType.Weak, 0.20f, "shock_weak", null, 0f);
            AddR("shock_mark", "电标", ElementType.Shock, ElementType.Mark, 1.15f, StatusType.Shock, 1.5f, StatusType.Mark, 0.20f, "shock_mark", null, 0f);

            // 血系 3 条
            AddR("bleed_armor", "血甲", ElementType.Bleed, ElementType.ArmorBreak, 1.2f, StatusType.Bleed, 3f, StatusType.ArmorBreak, 0.20f, "bleed_armor", null, 0f);
            AddR("bleed_weak", "血弱", ElementType.Bleed, ElementType.Weak, 1.05f, StatusType.Bleed, 4.5f, StatusType.Weak, 0.20f, "bleed_weak", null, 0f);
            AddR("bleed_mark", "血标", ElementType.Bleed, ElementType.Mark, 1.1f, StatusType.Bleed, 3f, StatusType.Mark, 0.20f, "bleed_mark", null, 0f);

            // 破甲/虚弱/标记 3 条
            AddR("armor_weak", "破弱", ElementType.ArmorBreak, ElementType.Weak, 1.0f, StatusType.ArmorBreak, 4f, StatusType.Weak, 0.20f, "armor_weak", null, 0f);
            AddR("armor_mark", "甲标", ElementType.ArmorBreak, ElementType.Mark, 1.0f, StatusType.ArmorBreak, 6f, StatusType.Mark, 0.20f, "armor_mark", null, 0f);
            AddR("weak_mark", "弱标", ElementType.Weak, ElementType.Mark, 1.0f, StatusType.Weak, 6f, StatusType.Mark, 0.20f, "weak_mark", null, 0f);
        }

        private static void AddR(
            string id, string name, ElementType a, ElementType b, float baseMult,
            StatusType appliedStatus, float appliedDur, StatusType utilizedStatus, float utilizedBonus,
            string intermediateTag, string pairedModId, float aoeRadius)
        {
            ReactionsByPair[MakeUnorderedPairKey(a, b)] = new ElementReactionDef
            {
                Id = id,
                Name = name,
                First = a,
                Second = b,
                BaseMultiplier = baseMult,
                AppliedStatus = appliedStatus,
                AppliedDuration = appliedDur,
                UtilizedStatus = utilizedStatus,
                UtilizedBonus = utilizedBonus,
                IntermediateTag = intermediateTag,
                PairedModifierId = pairedModId,
                AoeRadius = aoeRadius
            };
        }

        private static void RegisterOrderedTerminals()
        {
            AddOT("冰火两重天", ElementType.Fire, ElementType.Ice, ElementType.Poison, "rot_ice", 1.5f, 1.0f);
            AddOT("毒冰封火", ElementType.Poison, ElementType.Ice, ElementType.Fire, "melt", 1.5f, 1.0f);
            AddOT("爆燃寒霜", ElementType.Fire, ElementType.Poison, ElementType.Ice, "rot_ice", 1.0f, 1.5f);
            AddOT("冰融毒爆", ElementType.Ice, ElementType.Fire, ElementType.Poison, "explosive", 1.5f, 1.0f);
            AddOT("雷火融冰", ElementType.Shock, ElementType.Fire, ElementType.Ice, "melt", 1.5f, 1.0f);
            AddOT("冰导雷火", ElementType.Ice, ElementType.Shock, ElementType.Fire, "overload", 1.5f, 1.0f);
            AddOT("毒电爆燃", ElementType.Poison, ElementType.Shock, ElementType.Fire, "explosive", 1.5f, 1.0f);
            AddOT("火电毒爆", ElementType.Fire, ElementType.Shock, ElementType.Poison, "shock_poison", 1.5f, 1.0f);
            AddOT("血火毒爆", ElementType.Bleed, ElementType.Fire, ElementType.Poison, "explosive", 1.5f, 1.0f);
            AddOT("火血毒爆", ElementType.Fire, ElementType.Bleed, ElementType.Poison, "bleed_poison", 1.5f, 1.0f);
            AddOT("冰血电导", ElementType.Ice, ElementType.Bleed, ElementType.Shock, "bleed_shock", 1.5f, 1.0f);
            AddOT("电冰血冻", ElementType.Shock, ElementType.Ice, ElementType.Bleed, "freeze_bleed", 1.5f, 1.0f);
            AddOT("甲火毒爆", ElementType.ArmorBreak, ElementType.Fire, ElementType.Poison, "explosive", 1.5f, 1.0f);
            AddOT("火甲毒蚀", ElementType.Fire, ElementType.ArmorBreak, ElementType.Poison, "corrode", 1.5f, 1.0f);
            AddOT("弱冰电导", ElementType.Weak, ElementType.Ice, ElementType.Shock, "conduct", 1.0f, 1.5f);
        }

        private static void AddOT(string name, ElementType e1, ElementType e2, ElementType e3, string targetTag, float dmgMult, float radMult)
        {
            OrderedTerminals.Add(new OrderedTerminalDef
            {
                Name = name,
                E1 = e1,
                E2 = e2,
                E3 = e3,
                TargetReactionTag = targetTag,
                DamageMultiplier = dmgMult,
                RadiusMultiplier = radMult
            });
        }
    }
}
