using System;
using System.Collections.Generic;
using AiRougue.Core.Buff.Engine;
using AiRougue.Core.Data;

namespace AiRougue.Core.Run
{
    /// <summary>
    /// 商店高一阶重铸（合成）服务：
    /// 消耗金币 + 2 个不需要的已拥有 Buff/部件 → 产出比原料最高稀有度高一等级的三选一。
    /// </summary>
    public sealed class ShopReforgeService
    {
        public int ComputeReforgeCost(Rarity rarityA, Rarity rarityB, int floorIndex)
        {
            int maxTier = Math.Max((int)rarityA, (int)rarityB);
            return 25 + maxTier * 15 + Math.Max(0, floorIndex - 1) * 5;
        }

        public ReforgeResult TryReforge(
            BuffEngine buffEngine,
            ref int playerGold,
            string recordIdA,
            string recordIdB,
            int floorIndex)
        {
            ReforgeResult result = new ReforgeResult();
            if (buffEngine == null)
            {
                result.Error = ReforgeError.ItemNotFound;
                return result;
            }

            if (string.IsNullOrEmpty(recordIdA)
                || string.IsNullOrEmpty(recordIdB)
                || string.Equals(recordIdA, recordIdB, StringComparison.Ordinal))
            {
                result.Error = ReforgeError.NeedTwoDistinctItems;
                return result;
            }

            OwnedItemRecord recA = FindRecord(buffEngine, recordIdA);
            OwnedItemRecord recB = FindRecord(buffEngine, recordIdB);
            if (recA == null || recB == null || recA.Def == null || recB.Def == null)
            {
                result.Error = ReforgeError.ItemNotFound;
                return result;
            }

            int cost = ComputeReforgeCost(recA.Def.Rarity, recB.Def.Rarity, floorIndex);
            if (playerGold < cost)
            {
                result.Error = ReforgeError.InsufficientGold;
                return result;
            }

            Rarity targetRarity = RarityUtil.ClampNext(recA.Def.Rarity, recB.Def.Rarity);

            // 先检查目标稀有度池是否有可选条目（避免白扣金币与原料）
            List<ItemDef> previewChoices = buffEngine.DrawShopReforgeChoices(targetRarity);
            if (previewChoices == null || previewChoices.Count == 0)
            {
                result.Error = ReforgeError.NoEligibleHigherRarityChoices;
                return result;
            }

            // 原子扣款并消耗两件原料
            playerGold -= cost;
            buffEngine.ConsumeOwnedRecord(recordIdA);
            buffEngine.ConsumeOwnedRecord(recordIdB);

            result.Success = true;
            result.Error = ReforgeError.None;
            result.TargetRarity = targetRarity;
            result.GoldSpent = cost;
            result.Choices.AddRange(previewChoices);
            return result;
        }

        private static OwnedItemRecord FindRecord(BuffEngine engine, string recordId)
        {
            IReadOnlyList<OwnedItemRecord> records = engine.OwnedRecords;
            for (int i = 0; i < records.Count; i++)
            {
                if (records[i].RecordId == recordId)
                {
                    return records[i];
                }
            }

            return null;
        }
    }
}
