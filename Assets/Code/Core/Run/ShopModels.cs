using System.Collections.Generic;
using AiRougue.Core.Data;
using AiRougue.Core.Stats;

namespace AiRougue.Core.Run
{
    public enum ShopOfferKind
    {
        BuffItem = 0,
        HealPotion = 1,
        StatBoost = 2
    }

    public sealed class ShopOffer
    {
        public string OfferId;
        public ShopOfferKind Kind;
        public string Title;
        public string Description;
        public int Price;
        public bool Purchased;

        // BuffItem 专用
        public ItemDef BuffItem;

        // HealPotion / StatBoost 专用
        public float HealPercent;
        public StatType StatType;
        public float StatDelta;
        public bool IsMultiplicative;
    }

    public sealed class ShopInventory
    {
        public int RoomId;
        public int ReforgeGoldCost;
        public readonly List<ShopOffer> Offers = new List<ShopOffer>();
    }

    public enum ReforgeError
    {
        None = 0,
        InsufficientGold = 1,
        NeedTwoDistinctItems = 2,
        ItemNotFound = 3,
        NoEligibleHigherRarityChoices = 4
    }

    public sealed class ReforgeResult
    {
        public bool Success;
        public ReforgeError Error;
        public Rarity TargetRarity;
        public int GoldSpent;
        public readonly List<ItemDef> Choices = new List<ItemDef>(3);
    }
}
