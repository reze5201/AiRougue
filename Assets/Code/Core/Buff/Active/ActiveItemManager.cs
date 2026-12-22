using System;
using System.Collections.Generic;
using AiRougue.Core.Data;

namespace AiRougue.Core.Buff.Active
{
    public sealed class ActiveSlot
    {
        public ItemDef Def;
        public int BaseMaxCharge;
        public int CurrentCharge;

        public int GetEffectiveMaxCharge(bool setActiveBonus)
        {
            int max = BaseMaxCharge;
            if (setActiveBonus)
            {
                max = Math.Max(1, max - 1);
            }

            return Math.Max(1, max);
        }

        public bool IsReady(bool setActiveBonus)
        {
            return Def != null && CurrentCharge >= GetEffectiveMaxCharge(setActiveBonus);
        }
    }

    /// <summary>
    /// 方案.txt §9.3 主动道具槽位与充能管理器（默认 2 槽，active_slot_up 扩展到 3 槽，清房充能）。
    /// </summary>
    public sealed class ActiveItemManager
    {
        public const int DefaultSlotLimit = 2;
        public const int ExpandedSlotLimit = 3;

        private readonly List<ActiveSlot> slots = new List<ActiveSlot>(ExpandedSlotLimit);
        private int maxSlots = DefaultSlotLimit;

        public int MaxSlots { get { return maxSlots; } }
        public IReadOnlyList<ActiveSlot> Slots { get { return slots; } }

        public void ExpandSlotLimit()
        {
            maxSlots = ExpandedSlotLimit;
        }

        public ActiveSlot Equip(ItemDef activeDef, int replaceIndex = -1)
        {
            if (activeDef == null)
            {
                return null;
            }

            int maxCharge = GetBaseChargeForActive(activeDef.Id);
            ActiveSlot newSlot = new ActiveSlot
            {
                Def = activeDef,
                BaseMaxCharge = maxCharge,
                CurrentCharge = maxCharge // 获得时默认满充能，到手立即可爽用
            };

            if (slots.Count < maxSlots)
            {
                slots.Add(newSlot);
            }
            else
            {
                int idx = replaceIndex >= 0 && replaceIndex < slots.Count ? replaceIndex : 0;
                slots[idx] = newSlot;
            }

            return newSlot;
        }

        public void ChargeOnRoomCleared(bool setActiveBonus, int amount = 1)
        {
            if (amount <= 0)
            {
                return;
            }

            for (int i = 0; i < slots.Count; i++)
            {
                ActiveSlot slot = slots[i];
                int max = slot.GetEffectiveMaxCharge(setActiveBonus);
                slot.CurrentCharge = Math.Min(max, slot.CurrentCharge + amount);
            }
        }

        public bool TryConsumeCharge(int slotIndex, bool setActiveBonus, out ItemDef usedItem)
        {
            usedItem = null;
            if (slotIndex < 0 || slotIndex >= slots.Count)
            {
                return false;
            }

            ActiveSlot slot = slots[slotIndex];
            if (!slot.IsReady(setActiveBonus))
            {
                return false;
            }

            slot.CurrentCharge = 0;
            usedItem = slot.Def;
            return true;
        }

        public static int GetBaseChargeForActive(string itemId)
        {
            switch (itemId)
            {
                case "active_nuke": return 6;
                case "active_heal": return 4;
                case "active_shield": return 3;
                case "active_summon_swarm": return 5;
                case "active_element_burst": return 4;
                case "active_time_stop": return 6;
                case "active_teleport": return 2;
                case "active_reroll": return 3;
                case "active_duplicate": return 5;
                case "active_cost_remove": return 4;
                default: return 4;
            }
        }
    }
}
