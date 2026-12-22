using System;

namespace AiRougue.Core.Data
{
    public enum Rarity
    {
        Common = 1,
        Uncommon = 2,
        Rare = 3,
        Epic = 4
    }

    public static class RarityUtil
    {
        /// <summary>
        /// 商店高一阶重铸：取二者较高稀有度并提升一阶，封顶 Epic。
        /// </summary>
        public static Rarity ClampNext(Rarity a, Rarity b)
        {
            return (Rarity)Math.Min((int)Rarity.Epic, Math.Max((int)a, (int)b) + 1);
        }
    }
}
