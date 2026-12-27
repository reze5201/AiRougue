using System;
using System.Collections.Generic;
using AiRougue.Core.Combat;
using AiRougue.Core.V4.Data;

namespace AiRougue.Core.V4.OpenWorld
{
    public enum V4RunMode
    {
        Mvp15Min = 0,
        Full50Min = 1
    }

    public enum V4DayPhase
    {
        Day = 0,
        NightBoss = 1,
        RingShrink = 2,
        FinalBoss = 3,
        Victory = 4,
        Defeat = 5
    }

    public enum V4PoiKind
    {
        Shop = 0,
        EliteCamp = 1,
        LawAltar = 2,
        NightBossSpawn = 3,
        FinalBossSpawn = 4
    }

    public sealed class V4PointOfInterest
    {
        public string PoiId;
        public string RegionId;
        public V4PoiKind Kind;
        public string Label;
        public Vec3 Position;
        public bool IsCompleted;
        public int RemainingCleanserStock;
        public string DropHint;
    }

    public sealed class V4RegionRuntimeState
    {
        public V4RegionDef Def;
        public bool IsEliminated;
        public bool IsWarnedForNextShrink;
        /// <summary>
        /// 渐进缩圈进度（0 = 未缩，0~1 = 正在从本区外围向中心推进蚀环，1 = 彻底褪稿淘汰）。
        /// </summary>
        public float ShrinkProgress;
        public int ShopCleanserStock;
        public bool AltarCompleted;
    }

    public enum V4LootKind
    {
        Gold = 0,
        SingleAffix = 1,
        BoundPhrase = 2,
        Law = 3,
        Cleanser = 4,
        PureCleanser = 5
    }

    public sealed class V4LootDrop
    {
        public V4LootKind Kind;
        public string ItemId;
        public int GoldAmount;
        public string OriginTrace;
    }

    public sealed class V4FinalBossDef
    {
        public string BossId;
        public string DisplayName;
        public V4Element Element;
        public float MaxHp;
        public float BaseDamage;
        public string MechanicHint;
    }

    /// <summary>
    /// V4 生态区定向掉率与经济定价服务（严格遵守 §3.4 / §3.5 规则）：
    /// - 普通怪：75% 普通/精良单字，25% 2词绑定词组，绝不掉落法则；
    /// - 生态精英：必掉精良/稀有绑定词组，25% 概率额外掉稀有法则，15% 概率掉清洗液；
    /// - 法则祭坛：3 选 1 稀有/传说自定义法则；
    /// - 夜 Boss：必掉 1 瓶高纯清洗液 + 稀有/传说自定义法则 3 选 1。
    /// </summary>
    public sealed class V4DropTableService
    {
        private readonly V4ConfigDatabase db;

        public V4DropTableService(V4ConfigDatabase database)
        {
            db = database;
        }

        public static int GetShopCleanserPrice(int dayNumber)
        {
            if (dayNumber <= 1) return 120;
            if (dayNumber == 2) return 220;
            return 360;
        }

        public List<V4LootDrop> RollNormalEnemyLoot(V4RegionDef region, Random rng)
        {
            List<V4LootDrop> drops = new List<V4LootDrop>(2);
            drops.Add(new V4LootDrop
            {
                Kind = V4LootKind.Gold,
                GoldAmount = 14 + rng.Next(0, 12),
                OriginTrace = region.Name + "普通怪"
            });

            // 42% 概率额外掉落词条或 2 词绑定词组（其中 75% 单字，25% 绑定词组，绝不掉法则）
            if (rng.NextDouble() < 0.42)
            {
                if (rng.NextDouble() < 0.75)
                {
                    V4AffixDef affix = PickNormalAffix(region, rng);
                    if (affix != null)
                    {
                        drops.Add(new V4LootDrop
                        {
                            Kind = V4LootKind.SingleAffix,
                            ItemId = affix.Id,
                            OriginTrace = region.Name + "普通怪掉落"
                        });
                    }
                }
                else
                {
                    V4BoundPhraseDef phrase = PickTwoSlotPhrase(region, rng);
                    if (phrase != null)
                    {
                        drops.Add(new V4LootDrop
                        {
                            Kind = V4LootKind.BoundPhrase,
                            ItemId = phrase.Id,
                            OriginTrace = region.Name + "普通怪掉落"
                        });
                    }
                }
            }

            return drops;
        }

        public List<V4LootDrop> RollEliteLoot(V4RegionDef region, Random rng)
        {
            List<V4LootDrop> drops = new List<V4LootDrop>(4);
            drops.Add(new V4LootDrop
            {
                Kind = V4LootKind.Gold,
                GoldAmount = 55 + rng.Next(0, 25),
                OriginTrace = region.Name + "精英"
            });

            // 必掉 1 个区域绑定词组
            V4BoundPhraseDef phrase = PickRegionPhrase(region, rng);
            if (phrase != null)
            {
                drops.Add(new V4LootDrop
                {
                    Kind = V4LootKind.BoundPhrase,
                    ItemId = phrase.Id,
                    OriginTrace = region.Name + "精英掉落"
                });
            }

            // 25% 概率额外掉落稀有法则
            if (rng.NextDouble() < 0.25)
            {
                V4LawDef law = PickLaw(false, rng);
                if (law != null)
                {
                    drops.Add(new V4LootDrop
                    {
                        Kind = V4LootKind.Law,
                        ItemId = law.Id,
                        OriginTrace = region.Name + "精英掉落"
                    });
                }
            }

            // 15% 概率掉落清洗液
            if (rng.NextDouble() < 0.15)
            {
                drops.Add(new V4LootDrop
                {
                    Kind = V4LootKind.Cleanser,
                    ItemId = "cleanser",
                    OriginTrace = region.Name + "精英掉落"
                });
            }

            return drops;
        }

        public List<V4LootDrop> RollNightBossGuaranteedLoot(int dayNumber, Random rng)
        {
            List<V4LootDrop> drops = new List<V4LootDrop>(2);
            drops.Add(new V4LootDrop
            {
                Kind = V4LootKind.Gold,
                GoldAmount = 100 + dayNumber * 45,
                OriginTrace = "Night " + dayNumber + " Boss"
            });
            drops.Add(new V4LootDrop
            {
                Kind = V4LootKind.PureCleanser,
                ItemId = "pure_cleanser",
                OriginTrace = "Night " + dayNumber + " Boss 必掉"
            });
            return drops;
        }

        public List<V4LawDef> RollLawChoices(int count, bool preferLegendary, Random rng)
        {
            List<V4LawDef> pool = new List<V4LawDef>(db.LawList.Count);
            for (int i = 0; i < db.LawList.Count; i++)
            {
                V4LawDef law = db.LawList[i];
                if (!preferLegendary || law.Rarity == V4Rarity.Legendary)
                {
                    pool.Add(law);
                }
            }

            if (pool.Count < count)
            {
                pool.Clear();
                pool.AddRange(db.LawList);
            }

            Shuffle(pool, rng);
            List<V4LawDef> picked = new List<V4LawDef>(count);
            for (int i = 0; i < Math.Min(count, pool.Count); i++)
            {
                picked.Add(pool[i]);
            }

            return picked;
        }

        public List<V4AffixDef> RollShopAffixes(V4RegionDef region, int count, Random rng)
        {
            List<V4AffixDef> pool = new List<V4AffixDef>(db.AffixList);
            Shuffle(pool, rng);
            List<V4AffixDef> picked = new List<V4AffixDef>(count);

            if (region != null && region.PreferredAffixIds.Count > 0)
            {
                string prefId = region.PreferredAffixIds[rng.Next(region.PreferredAffixIds.Count)];
                V4AffixDef pref;
                if (db.TryGetAffix(prefId, out pref))
                {
                    picked.Add(pref);
                }
            }

            for (int i = 0; i < pool.Count && picked.Count < count; i++)
            {
                if (!picked.Contains(pool[i]))
                {
                    picked.Add(pool[i]);
                }
            }

            return picked;
        }

        private V4AffixDef PickNormalAffix(V4RegionDef region, Random rng)
        {
            List<V4AffixDef> candidates = new List<V4AffixDef>(16);
            if (region != null && region.PreferredAffixIds.Count > 0 && rng.NextDouble() < 0.60)
            {
                for (int i = 0; i < region.PreferredAffixIds.Count; i++)
                {
                    V4AffixDef a;
                    if (db.TryGetAffix(region.PreferredAffixIds[i], out a)
                        && (a.Rarity == V4Rarity.Common || a.Rarity == V4Rarity.Uncommon))
                    {
                        candidates.Add(a);
                    }
                }
            }

            if (candidates.Count == 0)
            {
                for (int i = 0; i < db.AffixList.Count; i++)
                {
                    V4AffixDef a = db.AffixList[i];
                    if (a.Rarity == V4Rarity.Common || a.Rarity == V4Rarity.Uncommon)
                    {
                        candidates.Add(a);
                    }
                }
            }

            return candidates.Count > 0 ? candidates[rng.Next(candidates.Count)] : null;
        }

        private V4BoundPhraseDef PickTwoSlotPhrase(V4RegionDef region, Random rng)
        {
            List<V4BoundPhraseDef> twoSlot = new List<V4BoundPhraseDef>(4);
            if (region != null)
            {
                for (int i = 0; i < region.PreferredPhraseIds.Count; i++)
                {
                    V4BoundPhraseDef p;
                    if (db.TryGetBoundPhrase(region.PreferredPhraseIds[i], out p) && p.BagSlots == 2)
                    {
                        return p;
                    }
                }
            }

            for (int i = 0; i < db.BoundPhraseList.Count; i++)
            {
                if (db.BoundPhraseList[i].BagSlots == 2)
                {
                    twoSlot.Add(db.BoundPhraseList[i]);
                }
            }

            return twoSlot.Count > 0 ? twoSlot[rng.Next(twoSlot.Count)] : null;
        }

        private V4BoundPhraseDef PickRegionPhrase(V4RegionDef region, Random rng)
        {
            if (region != null && region.PreferredPhraseIds.Count > 0)
            {
                string id = region.PreferredPhraseIds[rng.Next(region.PreferredPhraseIds.Count)];
                V4BoundPhraseDef p;
                if (db.TryGetBoundPhrase(id, out p)) return p;
            }

            return db.BoundPhraseList.Count > 0 ? db.BoundPhraseList[rng.Next(db.BoundPhraseList.Count)] : null;
        }

        private V4LawDef PickLaw(bool allowLegendary, Random rng)
        {
            List<V4LawDef> list = new List<V4LawDef>(db.LawList.Count);
            for (int i = 0; i < db.LawList.Count; i++)
            {
                if (allowLegendary || db.LawList[i].Rarity == V4Rarity.Rare)
                {
                    list.Add(db.LawList[i]);
                }
            }

            if (list.Count == 0) list.AddRange(db.LawList);
            return list.Count > 0 ? list[rng.Next(list.Count)] : null;
        }

        private static void Shuffle<T>(List<T> list, Random rng)
        {
            for (int i = list.Count - 1; i > 0; i--)
            {
                int j = rng.Next(i + 1);
                T tmp = list[i];
                list[i] = list[j];
                list[j] = tmp;
            }
        }
    }
}
