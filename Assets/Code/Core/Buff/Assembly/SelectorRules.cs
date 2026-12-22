using System;
using System.Collections.Generic;
using AiRougue.Core.Combat;

namespace AiRougue.Core.Buff.Assembly
{
    /// <summary>
    /// 方案.txt §4 目标选择器规则：合法事件矩阵与选择器标签。
    /// </summary>
    public static class SelectorRules
    {
        private static readonly string[] EmptyTags = new string[0];
        private static readonly string[] AoeTags = new[] { "aoe" };
        private static readonly string[] ChainTags = new[] { "chain" };
        private static readonly string[] FamiliarTags = new[] { "familiar" };
        private static readonly string[] ProjectileTags = new[] { "projectile" };
        private static readonly string[] BounceTags = new[] { "bounce" };

        public static string[] GetSelectorTags(string selectorId)
        {
            switch (selectorId)
            {
                case "S_nearby":
                case "S_all_screen":
                    return AoeTags;
                case "S_chain":
                    return ChainTags;
                case "S_familiars":
                case "S_micro":
                    return FamiliarTags;
                case "S_projectile":
                    return ProjectileTags;
                case "S_wall":
                    return BounceTags;
                default:
                    return EmptyTags;
            }
        }

        public static bool IsLegalForEvent(string selectorId, GameEventKind eventKind)
        {
            if (string.IsNullOrEmpty(selectorId))
            {
                return true;
            }

            switch (selectorId)
            {
                case "S_self":
                case "S_all_screen":
                case "S_familiars":
                case "S_micro":
                case "S_random_debuff":
                    return true;

                case "S_hit_target":
                    return eventKind == GameEventKind.OnHit
                        || eventKind == GameEventKind.OnCrit
                        || eventKind == GameEventKind.OnHurt
                        || eventKind == GameEventKind.OnDodge
                        || eventKind == GameEventKind.OnKill
                        || eventKind == GameEventKind.OnElementCombo;

                case "S_nearby":
                    return eventKind == GameEventKind.OnHit
                        || eventKind == GameEventKind.OnCrit
                        || eventKind == GameEventKind.OnKill
                        || eventKind == GameEventKind.OnHurt
                        || eventKind == GameEventKind.OnDodge
                        || eventKind == GameEventKind.OnRoomEnter
                        || eventKind == GameEventKind.OnSummon;

                case "S_chain":
                    return eventKind == GameEventKind.OnHit
                        || eventKind == GameEventKind.OnCrit
                        || eventKind == GameEventKind.OnElementCombo;

                case "S_death_pos":
                    return eventKind == GameEventKind.OnKill;

                case "S_projectile":
                    return eventKind == GameEventKind.OnHit
                        || eventKind == GameEventKind.OnCrit;

                case "S_wall":
                    return false;

                default:
                    return false;
            }
        }

        public static bool TryParseEventKind(string eventName, out GameEventKind kind)
        {
            switch (eventName)
            {
                case "on_hit": kind = GameEventKind.OnHit; return true;
                case "on_crit": kind = GameEventKind.OnCrit; return true;
                case "on_kill": kind = GameEventKind.OnKill; return true;
                case "on_hurt": kind = GameEventKind.OnHurt; return true;
                case "on_dodge": kind = GameEventKind.OnDodge; return true;
                case "on_familiar_death": kind = GameEventKind.OnFamiliarDeath; return true;
                case "on_room_enter": kind = GameEventKind.OnRoomEnter; return true;
                case "on_active_use": kind = GameEventKind.OnActiveUse; return true;
                case "on_element_combo": kind = GameEventKind.OnElementCombo; return true;
                case "on_summon": kind = GameEventKind.OnSummon; return true;
                default:
                    kind = GameEventKind.OnHit;
                    return false;
            }
        }

        public static bool IsHitCategoryEvent(GameEventKind eventKind)
        {
            return eventKind == GameEventKind.OnHit
                || eventKind == GameEventKind.OnCrit
                || eventKind == GameEventKind.OnKill
                || eventKind == GameEventKind.OnHurt
                || eventKind == GameEventKind.OnDodge;
        }
    }
}
