using System;
using System.Collections.Generic;
using AiRougue.Core.Buff.Engine;
using AiRougue.Core.Data;
using AiRougue.Core.Dungeon;
using AiRougue.Core.Meta;
using AiRougue.Core.Stats;

namespace AiRougue.Core.Run
{
    public enum RunStatus
    {
        NotStarted = 0,
        Playing = 1,
        Victory = 2,
        Defeat = 3
    }

    /// <summary>
    /// 单局游戏核心状态机（纯 C#）：管理 5-6 层推进、金币、当前地牢图、BuffEngine 与商店/重铸服务。
    /// </summary>
    public sealed class RunSession
    {
        private readonly GameConfigDatabase configDb;
        private readonly DungeonGenerator dungeonGenerator = new DungeonGenerator();
        private readonly ShopReforgeService reforgeService = new ShopReforgeService();
        private readonly Dictionary<int, ShopInventory> shopsByRoomId = new Dictionary<int, ShopInventory>();

        private int runSeed;
        private int gold;

        public RunSession(GameConfigDatabase configDb)
        {
            if (configDb == null)
            {
                throw new ArgumentNullException("configDb");
            }

            this.configDb = configDb;
            Status = RunStatus.NotStarted;
        }

        public GameConfigDatabase ConfigDb { get { return configDb; } }
        public RunStatus Status { get; private set; }
        public CharacterDef SelectedCharacter { get; private set; }
        public BuffEngine BuffEngine { get; private set; }
        public FloorMap CurrentFloorMap { get; private set; }
        public int CurrentFloorIndex { get; private set; }
        public int MaxFloorIndex { get { return configDb.FloorList.Count; } }
        public int Gold { get { return gold; } }
        public int TotalKills { get; private set; }
        public ShopReforgeService ReforgeService { get { return reforgeService; } }

        public void StartRun(
            string characterId,
            int seed,
            ICombatWorldQuery worldQuery = null,
            int startingGold = 40,
            MetaProgressionService metaService = null)
        {
            CharacterDef character;
            if (!configDb.TryGetCharacter(characterId, out character))
            {
                throw new InvalidOperationException("未知的角色 ID: " + characterId);
            }

            runSeed = seed;
            SelectedCharacter = character;
            int bonusGold = metaService != null ? metaService.GetBonusStartingGold() : 0;
            gold = Math.Max(0, startingGold + bonusGold);
            TotalKills = 0;
            CurrentFloorIndex = 1;
            Status = RunStatus.Playing;

            BuffEngine = new BuffEngine(configDb, character, worldQuery, seed);
            if (metaService != null)
            {
                metaService.ApplyMetaBonusesToStats(BuffEngine.Stats);
            }

            GenerateCurrentFloor();
        }

        public bool AdvanceToNextFloor()
        {
            if (Status != RunStatus.Playing)
            {
                return false;
            }

            if (CurrentFloorIndex >= MaxFloorIndex)
            {
                Status = RunStatus.Victory;
                return false;
            }

            CurrentFloorIndex++;
            GenerateCurrentFloor();
            return true;
        }

        public void MarkDefeat()
        {
            if (Status == RunStatus.Playing)
            {
                Status = RunStatus.Defeat;
            }
        }

        public void AddGold(int amount)
        {
            if (amount > 0)
            {
                gold += amount;
            }
        }

        public void RecordEnemyKill(int goldReward)
        {
            TotalKills++;
            AddGold(goldReward);
        }

        public ShopInventory GetOrCreateShopInventory(int roomId)
        {
            ShopInventory existing;
            if (shopsByRoomId.TryGetValue(roomId, out existing))
            {
                return existing;
            }

            ShopInventory inv = new ShopInventory
            {
                RoomId = roomId,
                ReforgeGoldCost = reforgeService.ComputeReforgeCost(Rarity.Common, Rarity.Common, CurrentFloorIndex)
            };

            // 1. 生成 2 个局内 Buff 商品（从当前可解锁池抽取）
            if (BuffEngine != null)
            {
                Rarity baseRarity = CurrentFloorIndex >= 4 ? Rarity.Rare : (CurrentFloorIndex >= 2 ? Rarity.Uncommon : Rarity.Common);
                List<ItemDef> buffCandidates = BuffEngine.DrawShopReforgeChoices(baseRarity);
                int buffCount = Math.Min(2, buffCandidates.Count);
                for (int i = 0; i < buffCount; i++)
                {
                    ItemDef item = buffCandidates[i];
                    inv.Offers.Add(new ShopOffer
                    {
                        OfferId = "shop_buff_" + roomId + "_" + i,
                        Kind = ShopOfferKind.BuffItem,
                        Title = item.Name,
                        Description = item.Description,
                        Price = GetBuffPrice(item.Rarity, CurrentFloorIndex),
                        BuffItem = item
                    });
                }
            }

            // 2. 1 个回复药水 + 2 个局内基础能力提升道具
            inv.Offers.Add(new ShopOffer
            {
                OfferId = "shop_heal_" + roomId,
                Kind = ShopOfferKind.HealPotion,
                Title = "回复药剂",
                Description = "立即回复 40% 最大生命",
                Price = 20 + (CurrentFloorIndex - 1) * 5,
                HealPercent = 0.40f
            });

            inv.Offers.Add(new ShopOffer
            {
                OfferId = "shop_atk_" + roomId,
                Kind = ShopOfferKind.StatBoost,
                Title = "锋刃磨石",
                Description = "局内攻击伤害 +12%（乘法）",
                Price = 30 + (CurrentFloorIndex - 1) * 8,
                StatType = StatType.AttackDamage,
                StatDelta = 0.12f,
                IsMultiplicative = true
            });

            inv.Offers.Add(new ShopOffer
            {
                OfferId = "shop_hp_" + roomId,
                Kind = ShopOfferKind.StatBoost,
                Title = "活力护符",
                Description = "局内最大生命 +25",
                Price = 28 + (CurrentFloorIndex - 1) * 8,
                StatType = StatType.MaxHp,
                StatDelta = 25f,
                IsMultiplicative = false
            });

            shopsByRoomId[roomId] = inv;
            return inv;
        }

        public bool TryPurchaseOffer(ShopInventory inventory, string offerId, ItemAcquireOptions buffOptions, out ShopOffer purchasedOffer)
        {
            purchasedOffer = null;
            if (inventory == null || Status != RunStatus.Playing)
            {
                return false;
            }

            for (int i = 0; i < inventory.Offers.Count; i++)
            {
                ShopOffer offer = inventory.Offers[i];
                if (offer.OfferId != offerId)
                {
                    continue;
                }

                if (offer.Purchased || gold < offer.Price)
                {
                    return false;
                }

                gold -= offer.Price;
                offer.Purchased = true;
                purchasedOffer = offer;

                if (offer.Kind == ShopOfferKind.BuffItem && offer.BuffItem != null && BuffEngine != null)
                {
                    BuffEngine.AcquireItem(offer.BuffItem, buffOptions);
                }
                else if (offer.Kind == ShopOfferKind.StatBoost && BuffEngine != null)
                {
                    if (offer.IsMultiplicative)
                    {
                        BuffEngine.Stats.AddMultiplicative(offer.StatType, offer.StatDelta);
                    }
                    else
                    {
                        BuffEngine.Stats.AddAdditive(offer.StatType, offer.StatDelta);
                    }
                }

                return true;
            }

            return false;
        }

        public ReforgeResult TryReforge(string recordIdA, string recordIdB)
        {
            if (Status != RunStatus.Playing || BuffEngine == null)
            {
                return new ReforgeResult { Success = false, Error = ReforgeError.ItemNotFound };
            }

            return reforgeService.TryReforge(BuffEngine, ref gold, recordIdA, recordIdB, CurrentFloorIndex);
        }

        private void GenerateCurrentFloor()
        {
            shopsByRoomId.Clear();
            FloorDef floorDef;
            if (!configDb.TryGetFloor(CurrentFloorIndex, out floorDef))
            {
                floorDef = configDb.FloorList[Math.Min(CurrentFloorIndex - 1, configDb.FloorList.Count - 1)];
            }

            int floorSeed = runSeed ^ (CurrentFloorIndex * 7919);
            CurrentFloorMap = dungeonGenerator.Generate(floorDef, floorSeed);
        }

        private static int GetBuffPrice(Rarity rarity, int floorIndex)
        {
            int basePrice;
            switch (rarity)
            {
                case Rarity.Common: basePrice = 30; break;
                case Rarity.Uncommon: basePrice = 45; break;
                case Rarity.Rare: basePrice = 65; break;
                default: basePrice = 90; break;
            }

            return basePrice + Math.Max(0, floorIndex - 1) * 8;
        }
    }
}
