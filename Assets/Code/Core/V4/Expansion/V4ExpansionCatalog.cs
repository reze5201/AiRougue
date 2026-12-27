using System;
using System.Collections.Generic;

namespace AiRougue.Core.V4.Expansion
{
    public sealed class V4ArchetypeDef
    {
        public string Id;
        public string Icon;
        public string Name;
        public string Description;
    }

    public sealed class V4WeaponModDef
    {
        public string Id;
        public string WeaponCarrierId;
        public string Icon;
        public string Name;
        public string Tag;
        public int Price;
        public string Description;
    }

    public sealed class V4RelicDef
    {
        public string Id;
        public string Icon;
        public string Name;
        public int Price;
        public string Description;
    }

    public sealed class V4LevelBoonDef
    {
        public string Id;
        public string Icon;
        public string Name;
        public string Description;
    }

    public sealed class V4BuildTitleDef
    {
        public string Id;
        public string Title;
        public string Tag;
        public string[] ReqAll;
        public string[] ReqAny;
        public string[] ReqAny2;
    }

    /// <summary>
    /// 《未竟之页》V4 玩法扩充静态图鉴（纯 C#，零 Unity 依赖）：
    /// 6 大开局职业 + 12 种专属武器器铭普攻改写 + 10 件文房秘宝 + 10 项升级祝福 + 16 枚奇句天成赐名印章。
    /// </summary>
    public static class V4ExpansionCatalog
    {
        public static readonly V4ArchetypeDef[] Archetypes =
        {
            new V4ArchetypeDef
            {
                Id = "apprentice", Icon = "[签]", Name = "装订学徒·余白",
                Description = "均衡王道：开局携「亡骸回响」+浣字露+疾风箭矢，全面适配任意锁定武器。"
            },
            new V4ArchetypeDef
            {
                Id = "bone_weaver", Icon = "[偶]", Name = "拾骨织偶师",
                Description = "召唤专精：开局自带「亡骸回响+速朽纸偶+众魂共振」，轻松冲击核裂变召唤。"
            },
            new V4ArchetypeDef
            {
                Id = "mad_editor", Icon = "[律]", Name = "狂笔批注师",
                Description = "法则狂人：开局自带 1 枚随机稀世法则 + 2 瓶浣字露，初始生命 -25% 换极致改写！"
            },
            new V4ArchetypeDef
            {
                Id = "ink_merchant", Icon = "[金]", Name = "行脚金墨商",
                Description = "资本构筑：开局 260 墨金 + 秘宝「金墨算盘」+「挥金如雨」，商店刷货半价！"
            },
            new V4ArchetypeDef
            {
                Id = "combo_virtuoso", Icon = "[连]", Name = "重笔游侠",
                Description = "连段爆发：开局携秘宝「双毫笔架」+「重笔追魂」+「墨轮锯页」，三段重击引爆追记！"
            },
            new V4ArchetypeDef
            {
                Id = "fortress_scribe", Icon = "[镇]", Name = "镇纸墨匠",
                Description = "阵地反击：开局携秘宝「铜铸镇纸」+「稳如泰山」+「回字墨镜」，站定炮台借力打力！"
            }
        };

        public static readonly string[] StarterWeaponIds =
        {
            "carrier_twin_daggers",
            "carrier_starfall_bow",
            "carrier_abyss_staff",
            "carrier_titan_hammer"
        };

        public static readonly V4WeaponModDef[] WeaponMods =
        {
            // 双生短刃
            new V4WeaponModDef
            {
                Id = "WM_BLADE_IAI", WeaponCarrierId = "carrier_twin_daggers", Icon = "⚡", Name = "居合·一闪",
                Tag = "突进必暴·触发闪避与重笔", Price = 110,
                Description = "普攻改写为向光标突进 4.5m 的直线贯穿居合斩，必定暴击并同时触发「身法闪避」与「收势重笔」！"
            },
            new V4WeaponModDef
            {
                Id = "WM_BLADE_WHIRL", WeaponCarrierId = "carrier_twin_daggers", Icon = "🌀", Name = "旋刃·墨风车",
                Tag = "360°高频旋风·狂叠连击", Price = 110,
                Description = "普攻改写为 0.16s 极速 360° 双刃旋风切割，移动割草狂叠连击数！"
            },
            new V4WeaponModDef
            {
                Id = "WM_BLADE_PHANTOM", WeaponCarrierId = "carrier_twin_daggers", Icon = "🌙", Name = "飞刃·双影",
                Tag = "中远程月牙剑气·吃弹幕律", Price = 110,
                Description = "近战短刃化作交叉疾飞的朱墨半月剑气（第三段齐射 4 道巨型月牙），继承寻踪/八方律印！"
            },

            // 星陨长弓
            new V4WeaponModDef
            {
                Id = "WM_BOW_LASER", WeaponCarrierId = "carrier_starfall_bow", Icon = "☀", Name = "贯日·星轨炮",
                Tag = "瞬发全屏贯穿射线·必暴", Price = 110,
                Description = "箭矢改写为瞬发贯穿 18m 的炽金星轨射线，秒穿直线全敌并必定会心！"
            },
            new V4WeaponModDef
            {
                Id = "WM_BOW_SHOTGUN", WeaponCarrierId = "carrier_starfall_bow", Icon = "💥", Name = "散星·五矢霰弓",
                Tag = "5~7矢扇形霰射·贴脸核爆", Price = 110,
                Description = "单箭改写为扇形 5 枚星矢齐射（第三射化作 7 枚金星重矢），爆发极高！"
            },
            new V4WeaponModDef
            {
                Id = "WM_BOW_RICOCHET", WeaponCarrierId = "carrier_starfall_bow", Icon = "✦", Name = "弹星·折光弦",
                Tag = "自动拐弯弹射4次·越弹越痛", Price = 110,
                Description = "箭矢命中后自动拐弯弹射向周围敌人（最多 4~5 次，每次弹射伤害 +18%！）"
            },

            // 渊火法杖 / 蘸墨长杖
            new V4WeaponModDef
            {
                Id = "WM_STAFF_NOVA", WeaponCarrierId = "carrier_abyss_staff", Icon = "◈", Name = "泼墨·六境星环",
                Tag = "光标瞬发法阵·六元素自轮转", Price = 110,
                Description = "普攻改为在光标处瞬发大范围彩墨法阵，每下自动按六元素轮转，单人无限打元素反应！"
            },
            new V4WeaponModDef
            {
                Id = "WM_STAFF_SWARM", WeaponCarrierId = "carrier_abyss_staff", Icon = "🦅", Name = "点睛·墨鸦群",
                Tag = "3只追踪墨鸦·附赠纸偶", Price = 110,
                Description = "挥杖放出 3 只自动锁敌俯冲爆炸的追踪墨鸦，每第 3 杖额外化出 1 只纸偶助战！"
            },
            new V4WeaponModDef
            {
                Id = "WM_STAFF_GRAVITY", WeaponCarrierId = "carrier_abyss_staff", Icon = "◎", Name = "砚渊·坍缩黑洞",
                Tag = "普攻自带引力黑洞聚怪", Price = 110,
                Description = "法球命中或抵达终点展开引力墨渊漩涡，自动把周围敌人吸拢并持续压碎！"
            },

            // 裂地重锤 / 句点重印
            new V4WeaponModDef
            {
                Id = "WM_HAMMER_METEOR", WeaponCarrierId = "carrier_titan_hammer", Icon = "☄", Name = "泰山·飞跃重压",
                Tag = "凌空跳砸·落地赐盾触发闪避", Price = 110,
                Description = "普攻改为向光标飞跃 5.2m 凌空重压（超大 360° 震地），每次落地立刻获 +14 护盾！"
            },
            new V4WeaponModDef
            {
                Id = "WM_HAMMER_QUAKE", WeaponCarrierId = "carrier_titan_hammer", Icon = "▲", Name = "震岳·三环余震",
                Tag = "三段递增扩散地震波·清屏", Price = 110,
                Description = "重锤落地后连续绽放 3 圈递增扩大的地震金环（3.5m→5.5m→7.5m），站桩清屏！"
            },
            new V4WeaponModDef
            {
                Id = "WM_HAMMER_BOOMERANG", WeaponCarrierId = "carrier_titan_hammer", Icon = "↺", Name = "投印·回旋铜玺",
                Tag = "巨锤掷出回旋双段暴击吸盾", Price = 110,
                Description = "将重锤掷出 9m 后自动折返回旋，去回双段高暴击重砸且命中回复护盾！"
            }
        };

        public static readonly V4RelicDef[] Relics =
        {
            new V4RelicDef { Id = "R_BRASS_WEIGHT", Icon = "🪨", Name = "铜铸镇纸", Price = 115, Description = "站定时全局伤害 +22%、减伤 18%（绝配：驻笔凝势 / 落笔生根）" },
            new V4RelicDef { Id = "R_DOUBLE_BRUSH", Icon = "🖌", Name = "双毫笔架", Price = 120, Description = "施放主动技能获 1.2s 移速 +32% 并令其余句器冷却 -0.6s" },
            new V4RelicDef { Id = "R_GOLD_ABACUS", Icon = "🧮", Name = "金墨算盘", Price = 125, Description = "每持有 100 墨金，暴击率 +5% 且护盾上限 +12" },
            new V4RelicDef { Id = "R_OATH_SEAL", Icon = "🕯", Name = "太古封蜡", Price = 145, Description = "原装未拆缚句的誓墨共鸣强化：额外 -1 负载且伤害提升至 ×1.45" },
            new V4RelicDef { Id = "R_CRIMSON_INKSTONE", Icon = "◆", Name = "朱砂砚台", Price = 120, Description = "每次触发六元素共鸣反应，立刻回复 10 气息与 8 护盾" },
            new V4RelicDef { Id = "R_PAPER_ORIGAMI", Icon = "✦", Name = "千纸鹤谱", Price = 125, Description = "纸偶/分身生命 +45%，消散或殉爆时射出 2 道追踪墨羽" },
            new V4RelicDef { Id = "R_DEW_GOURD", Icon = "💧", Name = "青瓷露壶", Price = 100, Description = "每使用 1 瓶浣字露解绑缚句，本局永久 +16 最大生命与 +7% 伤害" },
            new V4RelicDef { Id = "R_MIRROR_CHARM", Icon = "◈", Name = "回文铜镜", Price = 150, Description = "每 8s 自动格挡 1 次伤害化作 24 护盾并触发「身法闪避」" },
            new V4RelicDef { Id = "R_COMBO_METRONOME", Icon = "♪", Name = "拍板节拍器", Price = 120, Description = "连击 ≥12 HITS 时，攻速 +22%、移速 +14% 且连击持续时间 +40%" },
            new V4RelicDef { Id = "R_EMPTY_MARGIN", Icon = "▭", Name = "留白批注尺", Price = 105, Description = "已装备句器上每留 1 个空槽位，全局伤害 +4.5%（极简短句流）" }
        };

        public static readonly V4LevelBoonDef[] LevelBoons =
        {
            new V4LevelBoonDef { Id = "stat_atk", Icon = "✒", Name = "攻击强化", Description = "基础攻击力 +15%" },
            new V4LevelBoonDef { Id = "stat_hp", Icon = "✚", Name = "生命强化", Description = "最大生命 +35，并立刻回复 40% 最大生命" },
            new V4LevelBoonDef { Id = "stat_speed", Icon = "»", Name = "移速强化", Description = "基础移速 +10%，耐力上限 +25 并回满" },
            new V4LevelBoonDef { Id = "stat_crit", Icon = "◎", Name = "暴击强化", Description = "基础暴击率 +8%，暴击伤害 +20%" },
            new V4LevelBoonDef { Id = "stat_aspeed", Icon = "⚡", Name = "攻速强化", Description = "基础攻速 +15%" },
            new V4LevelBoonDef { Id = "stat_shield", Icon = "▣", Name = "护盾强化", Description = "最大护盾 +45，并立刻补满护盾" },
            new V4LevelBoonDef { Id = "stat_armor", Icon = "⛨", Name = "防御强化", Description = "基础减伤 +8%（上限 50%），最大生命 +20" },
            new V4LevelBoonDef { Id = "stat_stamina", Icon = "◆", Name = "耐力强化", Description = "耐力上限 +35，耐力恢复速度 +25%" },
            new V4LevelBoonDef { Id = "stat_balanced", Icon = "★", Name = "均衡成长", Description = "最大生命 +22，基础攻击力 +8%，基础移速 +5%" },
            new V4LevelBoonDef { Id = "stat_berserk", Icon = "▼", Name = "极限攻势", Description = "基础攻击力 +24%，基础暴击率 +5%（最大生命 -15）" }
        };

        public static readonly V4BuildTitleDef[] BuildTitles =
        {
            new V4BuildTitleDef { Id = "nuclear_fission", Title = "《生生不息篇》", Tag = "核裂变召唤", ReqAll = new[] { "E_SUMMON2", "L_ANY_DEATH" } },
            new V4BuildTitleDef { Id = "six_elem_cycle", Title = "《六句轮回篇》", Tag = "无限元素反应", ReqAll = new[] { "L_ELEM_CHAOS" }, ReqAny = new[] { "T_ELEM_REACT", "E_CHAIN_LIGHTNING", "E_TENDRIL" } },
            new V4BuildTitleDef { Id = "ten_thousand_arrows", Title = "《万箭归宗篇》", Tag = "全屏分裂弹幕", ReqAny = new[] { "E_SPLIT_SHOT", "E_GOLD_RAIN" }, ReqAny2 = new[] { "L_PROJ_NOVA", "L_HOMING_SEEK" } },
            new V4BuildTitleDef { Id = "blood_feast", Title = "《血墨狂宴篇》", Tag = "卖血吸墨狂战", ReqAny = new[] { "C_BLOOD_TAX", "T_HPLOSS" }, ReqAny2 = new[] { "E_LIFESTEAL_SLASH", "L_VAMP_ALL" } },
            new V4BuildTitleDef { Id = "finisher_symphony", Title = "《重笔连环篇》", Tag = "重击追记连段", ReqAny = new[] { "T_COMBO_FINISHER", "M_CAST_FLOW" }, ReqAny2 = new[] { "E_ECHO_MARK", "E_CHAIN_SAW" } },
            new V4BuildTitleDef { Id = "gold_tycoon", Title = "《一字千金篇》", Tag = "资本墨金飞雨", ReqAny = new[] { "E_GOLD_RAIN", "M_GOLD_GREED" }, ReqAny2 = new[] { "E_GOLD_RAIN", "M_GOLD_GREED" } },
            new V4BuildTitleDef { Id = "iron_citadel", Title = "《稳如泰山篇》", Tag = "驻笔生根阵地", ReqAll = new[] { "T_STAND" }, ReqAny = new[] { "E_EARTH_QUAKE", "E_MIRROR_WARD", "C_ROOT_CAST" } },
            new V4BuildTitleDef { Id = "mirror_rebound", Title = "《以彼之道篇》", Tag = "镜返反震护盾", ReqAll = new[] { "E_MIRROR_WARD" }, ReqAny = new[] { "T_SHIELD_BREAK", "E_SHIELD_PULSE" } },
            new V4BuildTitleDef { Id = "saw_grinder", Title = "《锯页绞墨篇》", Tag = "锯轮高频绞杀", ReqAll = new[] { "E_CHAIN_SAW" }, ReqAny = new[] { "L_HOMING_SEEK", "M_COMBO_RHYTHM", "T_CRIT" } },
            new V4BuildTitleDef { Id = "decoy_trickster", Title = "《金蝉脱壳篇》", Tag = "分身嘲讽殉爆", ReqAll = new[] { "E_INK_CLONE" }, ReqAny = new[] { "E_MINION_BOOM", "L_ANY_DEATH", "T_DODGE" } },
            new V4BuildTitleDef { Id = "homing_barrage", Title = "《百步穿杨篇》", Tag = "寻踪全屏飞刃", ReqAll = new[] { "L_HOMING_SEEK" }, ReqAny = new[] { "E_SPLIT_SHOT", "E_GOLD_RAIN", "L_PROJ_NOVA" } },
            new V4BuildTitleDef { Id = "phantom_step", Title = "《踏雪无痕篇》", Tag = "幻影身法借势", ReqAny = new[] { "E_ROLL_INV", "E_BLINK" }, ReqAny2 = new[] { "T_DODGE", "M_SHORT_DIST" } },
            new V4BuildTitleDef { Id = "status_hunter", Title = "《落井下石篇》", Tag = "异常处决猎杀", ReqAll = new[] { "M_STATUS_HUNTER" }, ReqAny = new[] { "E_ECHO_MARK", "E_ICE_CAGE", "E_TENDRIL" } },
            new V4BuildTitleDef { Id = "overclock_crit", Title = "《朱笔破界篇》", Tag = "超频溢暴轰杀", ReqAll = new[] { "L_OVERCLOCK_CRIT" }, ReqAny = new[] { "T_CRIT", "M_COMBO_RHYTHM", "E_SPIKE_NOVA" } },
            new V4BuildTitleDef { Id = "vamp_lord", Title = "《嗜墨长生篇》", Tag = "全效汲血续航", ReqAll = new[] { "L_VAMP_ALL" }, ReqAny = new[] { "E_CHAIN_SAW", "E_SPIKE_NOVA", "E_GOLD_RAIN" } },
            new V4BuildTitleDef { Id = "reload_artillery", Title = "《弹尽再装篇》", Tag = "限弹重炮连发", ReqAll = new[] { "C_AMMO_RELOAD" }, ReqAny = new[] { "E_SPLIT_SHOT", "E_METEOR_DROP", "L_PROJ_NOVA" } }
        };

        public static V4ArchetypeDef GetArchetype(string id)
        {
            for (int i = 0; i < Archetypes.Length; i++)
            {
                if (string.Equals(Archetypes[i].Id, id, StringComparison.Ordinal)) return Archetypes[i];
            }
            return Archetypes[0];
        }

        public static V4RelicDef GetRelic(string id)
        {
            for (int i = 0; i < Relics.Length; i++)
            {
                if (string.Equals(Relics[i].Id, id, StringComparison.Ordinal)) return Relics[i];
            }
            return null;
        }

        public static V4WeaponModDef GetWeaponMod(string id)
        {
            for (int i = 0; i < WeaponMods.Length; i++)
            {
                if (string.Equals(WeaponMods[i].Id, id, StringComparison.Ordinal)) return WeaponMods[i];
            }
            return null;
        }

        public static List<V4WeaponModDef> GetWeaponModsForCarrier(string weaponCarrierId)
        {
            string normalized = NormalizeWeaponIdForMods(weaponCarrierId);
            List<V4WeaponModDef> list = new List<V4WeaponModDef>(3);
            for (int i = 0; i < WeaponMods.Length; i++)
            {
                if (string.Equals(WeaponMods[i].WeaponCarrierId, normalized, StringComparison.Ordinal))
                {
                    list.Add(WeaponMods[i]);
                }
            }
            return list;
        }

        private static string NormalizeWeaponIdForMods(string weaponCarrierId)
        {
            if (weaponCarrierId == "carrier_gale_scythe" || weaponCarrierId == "carrier_void_blade")
            {
                return "carrier_twin_daggers";
            }
            return string.IsNullOrEmpty(weaponCarrierId) ? "carrier_twin_daggers" : weaponCarrierId;
        }
    }
}
