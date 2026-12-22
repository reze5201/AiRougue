using System;

namespace AiRougue.Core.Buff.Element
{
    /// <summary>
    /// 8 种基础元素（对照方案.txt §10.1 - §10.2）。
    /// </summary>
    public enum ElementType
    {
        Fire = 0,
        Ice = 1,
        Poison = 2,
        Shock = 3,
        Bleed = 4,
        ArmorBreak = 5,
        Weak = 6,
        Mark = 7
    }

    /// <summary>
    /// 15 种敌人状态池状态（对照方案.txt §10.3，不消耗、不叠层、重复施加刷新时长）。
    /// </summary>
    public enum StatusType
    {
        None = 0,
        Burn = 1,        // 燃烧
        Slow = 2,        // 减速
        Freeze = 3,      // 冻结
        Shock = 4,       // 感电
        Bleed = 5,       // 流血
        ArmorBreak = 6,  // 破甲
        Weak = 7,        // 虚弱
        Mark = 8,        // 标记
        Vulnerable = 9,  // 易伤
        Overload = 10,   // 过载
        Scorch = 11,     // 灼烧
        MeltArmor = 12,  // 熔甲
        Conduct = 13,    // 导电
        Toxin = 14,      // 毒素
        ShockPoison = 15 // 感电毒
    }

    public static class ElementTypeUtil
    {
        public static string ToTag(ElementType element)
        {
            switch (element)
            {
                case ElementType.Fire: return "fire";
                case ElementType.Ice: return "ice";
                case ElementType.Poison: return "poison";
                case ElementType.Shock: return "shock";
                case ElementType.Bleed: return "bleed";
                case ElementType.ArmorBreak: return "armor_break";
                case ElementType.Weak: return "weak";
                case ElementType.Mark: return "mark";
                default: return "fire";
            }
        }

        public static bool TryParse(string tag, out ElementType element)
        {
            if (string.IsNullOrEmpty(tag))
            {
                element = ElementType.Fire;
                return false;
            }

            switch (tag.Trim().ToLowerInvariant())
            {
                case "fire": element = ElementType.Fire; return true;
                case "ice": element = ElementType.Ice; return true;
                case "poison": element = ElementType.Poison; return true;
                case "shock": element = ElementType.Shock; return true;
                case "bleed": element = ElementType.Bleed; return true;
                case "armor_break": element = ElementType.ArmorBreak; return true;
                case "weak": element = ElementType.Weak; return true;
                case "mark": element = ElementType.Mark; return true;
                default:
                    element = ElementType.Fire;
                    return false;
            }
        }
    }
}
