using System;
using System.Collections.Generic;
using AiRougue.Core.Buff.Element;
using AiRougue.Core.Combat;
using AiRougue.Core.Data;

namespace AiRougue.Core.Buff.Assembly
{
    public sealed class TriggerInstance
    {
        public string InstanceId;
        public ItemDef Def;
        public GameEventKind EventKind;
        public bool ListensAllEvents; // T_low_hp 监听全部 10 种事件
        public bool IsImplicit;       // 隐式 T_hit_0
        public int AcquireOrder;
        public float BaseIcd;

        public string DefId
        {
            get { return Def != null ? Def.Id : "T_hit_0"; }
        }
    }

    public sealed class EffectInstance
    {
        public string InstanceId;
        public ItemDef Def;
        public int AcquireOrder;
        public ElementType ChosenElement = ElementType.Fire;
        public bool SpawnMicro;
        public string TargetComboId; // E_trigger 指定目标组合
        public List<string> RuntimeTags = new List<string>();
    }

    public sealed class ModifierInstance
    {
        public string InstanceId;
        public ItemDef Def;
        public int AcquireOrder;
    }

    /// <summary>
    /// 运行时组合实例（T 实例 + E 实例 + 最多 3 个不同型 M 实例）。
    /// </summary>
    public sealed class ComboInstance
    {
        public const int MaxModifiersPerCombo = 3;
        public const float MinIcdSeconds = 0.05f;
        public const int BaseMaxTargets = 5;
        public const int HardMaxTargets = 12;

        public string ComboId;
        public TriggerInstance Trigger;
        public EffectInstance Effect;
        public readonly List<ModifierInstance> Modifiers = new List<ModifierInstance>(MaxModifiersPerCombo);
        public bool Enabled = true;
        public float NextReadyAt;
        public int AcquireOrder;

        public bool HasModifierDef(string modifierDefId)
        {
            for (int i = 0; i < Modifiers.Count; i++)
            {
                if (Modifiers[i].Def != null && Modifiers[i].Def.Id == modifierDefId)
                {
                    return true;
                }
            }

            return false;
        }

        public int CountModifier(string modifierDefId)
        {
            int count = 0;
            for (int i = 0; i < Modifiers.Count; i++)
            {
                if (Modifiers[i].Def != null && Modifiers[i].Def.Id == modifierDefId)
                {
                    count++;
                }
            }

            return count;
        }

        public float ComputeIcd(bool timeDilation, bool overchargeResonance, float familiarSpawnRateMult)
        {
            if (Trigger == null || Effect == null || Effect.Def == null)
            {
                return MinIcdSeconds;
            }

            if (Trigger.BaseIcd <= 0f)
            {
                return 0f;
            }

            int cdMods = CountModifier("M_cooldown_down");
            float icd = Trigger.BaseIcd * Effect.Def.IcdMult * (float)Math.Pow(0.9, cdMods);
            if (Effect.Def.Id == "E_spawn")
            {
                icd *= familiarSpawnRateMult;
            }

            if (timeDilation)
            {
                icd *= 1.5f;
            }

            if (overchargeResonance)
            {
                icd *= 0.8f;
            }

            return Math.Max(MinIcdSeconds, icd);
        }

        public int MaxTargets
        {
            get { return Math.Min(HardMaxTargets, BaseMaxTargets + CountModifier("M_extra_target")); }
        }

        public float ComputeExtraResolveChance(bool setTriggerActive)
        {
            float chance = CountModifier("M_chance_up") * 0.10f + (setTriggerActive ? 0.20f : 0f);
            return Math.Min(1.0f, chance);
        }

        public int ChainDepthBonus
        {
            get { return CountModifier("M_chain_depth"); }
        }

        public float ComputeDamageMultiplier(bool setTriggerActive)
        {
            float mult = (float)Math.Pow(1.15, CountModifier("M_damage_up"));
            if (setTriggerActive)
            {
                mult *= 1.25f;
            }

            return mult;
        }

        public float RadiusMultiplier
        {
            get { return (float)Math.Pow(1.2, CountModifier("M_range")); }
        }

        public float DurationMultiplier
        {
            get { return 1.0f + 0.30f * CountModifier("M_duration_up"); }
        }

        public float ElementValueBonus
        {
            get { return 0.10f * CountModifier("M_value_up"); }
        }

        public bool HasDelayedEcho
        {
            get { return HasModifierDef("M_double_trigger"); }
        }
    }
}
