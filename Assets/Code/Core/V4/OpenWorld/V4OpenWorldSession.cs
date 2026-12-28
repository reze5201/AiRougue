using System;
using System.Collections.Generic;
using AiRougue.Core.Combat;
using AiRougue.Core.V4.Data;
using AiRougue.Core.V4.Engine;
using AiRougue.Core.V4.Expansion;

namespace AiRougue.Core.V4.OpenWorld
{
    /// <summary>
    /// V4 大平原生存单局总状态机（纯 C#，零 Unity 依赖）：
    /// 支持 15 分钟 3 区 MVP 与 50 分钟 6 区完整版无缝切换，管理三天昼夜倒计时、
    /// BFS 连通毒圈预警与收缩、大地图标点（商店/精英/祭坛/Boss）、单局 1 次不灭信物复活与随机终局 Boss。
    /// </summary>
    public sealed class V4OpenWorldSession
    {
        private static readonly V4FinalBossDef[] FinalBossPool =
        {
            new V4FinalBossDef
            {
                BossId = "final_boss_ash_crown",
                DisplayName = "焚稿相·烬冠王",
                Element = V4Element.Fire,
                MaxHp = 1260f,
                BaseDamage = 29f,
                MechanicHint = "“不完美的草稿，不如烧掉重写。”——破妄重击 + 熔金余烬"
            },
            new V4FinalBossDef
            {
                BossId = "final_boss_thousand_eyes",
                DisplayName = "校世相·千目王",
                Element = V4Element.Lightning,
                MaxHp = 1120f,
                BaseDamage = 25f,
                MechanicHint = "“每一句都必须正确。”——破妄重击 + 青金审视雷环"
            },
            new V4FinalBossDef
            {
                BossId = "final_boss_faceless_dragon",
                DisplayName = "留白相·无面王",
                Element = V4Element.Ice,
                MaxHp = 1180f,
                BaseDamage = 26f,
                MechanicHint = "“只要什么都不写，就不会再有人受伤。”——白页墨龙 + 霜墨弹幕"
            }
        };

        private readonly V4ConfigDatabase db;
        private readonly V4SentenceEngine engine;
        private readonly V4PoisonRingPlanner ringPlanner;
        private readonly V4DropTableService dropTable;
        private readonly V4PlayerRuntimeState playerState;
        private readonly V4RunBuildState buildState;
        private readonly Random rng;
        private readonly List<V4PointOfInterest> pois = new List<V4PointOfInterest>(24);

        public V4RunMode Mode { get; private set; }
        public int MaxDays { get; private set; }
        public int CurrentDay { get; private set; }
        public V4DayPhase Phase { get; private set; }
        public float PhaseTimeRemaining { get; private set; }
        public float TotalElapsedSeconds { get; private set; }
        public int ShrinkStage { get; private set; }
        public bool ShrinkWarningIssuedForCurrentDay { get; private set; }
        public bool HasReviveToken { get; private set; }
        public int TotalKills { get; private set; }
        public V4FinalBossDef SelectedFinalBoss { get; private set; }

        public V4SentenceEngine Engine { get { return engine; } }
        public V4PoisonRingPlanner RingPlanner { get { return ringPlanner; } }
        public V4DropTableService DropTable { get { return dropTable; } }
        public V4PlayerRuntimeState PlayerState { get { return playerState; } }
        public V4RunBuildState BuildState { get { return buildState; } }
        public IReadOnlyList<V4PointOfInterest> Pois { get { return pois; } }

        public event Action<V4DayPhase, int> OnPhaseChanged;
        public event Action<List<string>> OnShrinkWarningIssued;
        public event Action<List<string>> OnRegionsEliminated;

        public V4OpenWorldSession(V4ConfigDatabase configDb, V4RunMode runMode, int seed)
        {
            db = configDb;
            Mode = runMode;
            MaxDays = runMode == V4RunMode.Mvp15Min ? 2 : 3;
            rng = new Random(seed);
            engine = new V4SentenceEngine(db, V4Inventory.DefaultMaxSlots);
            ringPlanner = new V4PoisonRingPlanner(db.RegionList, runMode == V4RunMode.Mvp15Min);
            dropTable = new V4DropTableService(db);
            playerState = new V4PlayerRuntimeState
            {
                MaxHp = 150f,
                CurrentHp = 150f,
                MaxStamina = 100f,
                CurrentStamina = 100f,
                MaxMana = 100f,
                CurrentMana = 100f,
                Gold = 90
            };
            buildState = new V4RunBuildState();

            HasReviveToken = true;
            CurrentDay = 1;
            ShrinkStage = 0;
            BuildRegionPois();
            EnterDayPhase(1);
        }

        public void InitializeDefaultLoadout()
        {
            string err;
            V4CarrierInstance daggers = engine.EquipCarrier("carrier_twin_daggers", out err);
            V4CarrierInstance array = engine.EquipCarrier("carrier_forbidden_array_legend", out err);
            V4CarrierInstance core = engine.EquipCarrier("carrier_passive_core", out err);

            // 武器初始自带 1 套纯近战造句：挥刃之时 + 嗜血弧斩（纯近战刀光；想近战附带射箭可在 Tab 背包里把「疾风箭矢」装上武器）
            V4BagEntry tAtk, eSlash;
            if (daggers != null
                && engine.Inventory.TryAddSingleAffix(db.GetAffix("T_ATK"), "初始武器配置", out tAtk)
                && engine.Inventory.TryAddSingleAffix(db.GetAffix("E_LIFESTEAL_SLASH"), "初始武器配置", out eSlash))
            {
                engine.TryEquipFromBag(tAtk.EntryId, daggers.InstanceId, out err);
                engine.TryEquipFromBag(eSlash.EntryId, daggers.InstanceId, out err);
            }

            // 背包赠予 1 瓶初始清洗液 + 1 个疾风箭矢单字 + 1 组枯骨荒原词组方便快速体验造句与清洗
            V4BagEntry ignored;
            engine.Inventory.TryAddCleanser(false, "开局行囊", out ignored);
            engine.Inventory.TryAddSingleAffix(db.GetAffix("E_BOLT"), "开局行囊", out ignored);
            engine.Inventory.TryAddBoundPhrase(db.GetBoundPhrase("BP_NECRO"), db, "开局行囊", out ignored);

            if (array != null && core != null)
            {
                engine.SetLinkedCarrier(array.InstanceId, core.InstanceId);
            }
        }

        public float GetDayDurationSeconds(int day)
        {
            if (Mode == V4RunMode.Mvp15Min)
            {
                return day == 1 ? 240f : 240f; // 4 分钟白天，整局约 15 分钟
            }

            if (day == 1) return 660f;  // 11 分钟
            if (day == 2) return 720f;  // 12 分钟
            return 570f;                // 9.5 分钟
        }

        public float GetWarningLeadSeconds()
        {
            return Mode == V4RunMode.Mvp15Min ? 45f : 120f;
        }

        public float GetNightDurationSeconds(int day)
        {
            if (Mode == V4RunMode.Mvp15Min) return 150f;
            return day == 2 ? 240f : 210f;
        }

        public float GetShrinkTransitionSeconds()
        {
            return Mode == V4RunMode.Mvp15Min ? 10f : 30f;
        }

        /// <summary>
        /// 推进昼夜与毒圈时间。打开工坊/背包/商店/大地图时传入 isUiPaused = true 自动冻结时钟。
        /// </summary>
        public void Tick(float deltaTime, bool isUiPaused)
        {
            if (isUiPaused || deltaTime <= 0f || Phase == V4DayPhase.Victory || Phase == V4DayPhase.Defeat)
            {
                return;
            }

            TotalElapsedSeconds += deltaTime;

            if (Phase == V4DayPhase.Day)
            {
                PhaseTimeRemaining -= deltaTime;

                if (!ShrinkWarningIssuedForCurrentDay && PhaseTimeRemaining <= GetWarningLeadSeconds())
                {
                    IssueShrinkWarningForCurrentDay();
                }

                if (PhaseTimeRemaining <= 0f)
                {
                    EnterNightBossPhase();
                }
            }
            else if (Phase == V4DayPhase.NightBoss)
            {
                PhaseTimeRemaining = Math.Max(0f, PhaseTimeRemaining - deltaTime);
            }
            else if (Phase == V4DayPhase.RingShrink)
            {
                PhaseTimeRemaining -= deltaTime;
                float dur = Math.Max(0.01f, GetShrinkTransitionSeconds());
                float progress = Math.Max(0f, Math.Min(1f, 1f - (PhaseTimeRemaining / dur)));
                ringPlanner.SetWarnedShrinkProgress(progress);
                if (PhaseTimeRemaining <= 0f)
                {
                    CommitShrinkAndAdvance();
                }
            }
            else if (Phase == V4DayPhase.FinalBoss)
            {
                PhaseTimeRemaining = Math.Max(0f, PhaseTimeRemaining - deltaTime);
            }
        }

        public void NotifyNightBossDefeated()
        {
            if (Phase != V4DayPhase.NightBoss)
            {
                return;
            }

            if (!ShrinkWarningIssuedForCurrentDay)
            {
                IssueShrinkWarningForCurrentDay();
            }

            Phase = V4DayPhase.RingShrink;
            PhaseTimeRemaining = GetShrinkTransitionSeconds();
            ringPlanner.SetWarnedShrinkProgress(0f);
            if (OnPhaseChanged != null) OnPhaseChanged(Phase, CurrentDay);
        }

        public void NotifyFinalBossDefeated()
        {
            if (Phase != V4DayPhase.FinalBoss)
            {
                return;
            }

            Phase = V4DayPhase.Victory;
            if (OnPhaseChanged != null) OnPhaseChanged(Phase, CurrentDay);
        }

        public void RecordKill(int xpGain, int goldGain)
        {
            TotalKills++;
            playerState.Gold += Math.Max(0, goldGain);
            engine.Leveling.AddXp(Math.Max(0, xpGain));
        }

        public bool TryConsumeReviveToken()
        {
            if (!HasReviveToken)
            {
                return false;
            }

            HasReviveToken = false;
            playerState.CurrentHp = playerState.MaxHp * 0.60f;
            return true;
        }

        public void MarkDefeat()
        {
            Phase = V4DayPhase.Defeat;
            if (OnPhaseChanged != null) OnPhaseChanged(Phase, CurrentDay);
        }

        public bool TryBuyShopCleanser(string regionId, out string message)
        {
            message = null;
            V4RegionRuntimeState region = ringPlanner.GetRegionState(regionId);
            if (region == null || region.ShopCleanserStock <= 0)
            {
                message = "该区商店清洗液已售罄";
                return false;
            }

            int price = V4DropTableService.GetShopCleanserPrice(CurrentDay);
            if (playerState.Gold < price)
            {
                message = "金币不足（需要 " + price + " 金）";
                return false;
            }

            V4BagEntry added;
            if (!engine.Inventory.TryAddCleanser(false, region.Def.Name + "商店购买", out added))
            {
                message = "背包已满（12/12），请先拆解或清理";
                return false;
            }

            playerState.Gold -= price;
            region.ShopCleanserStock--;
            SyncShopPoiStock(regionId, region.ShopCleanserStock);
            message = "购入清洗液（-" + price + " 金）";
            return true;
        }

        public void RestoreSessionMeta(
            int currentDay,
            V4DayPhase phase,
            float phaseRemaining,
            float totalElapsed,
            int shrinkStage,
            bool warningIssued,
            bool hasReviveToken,
            int totalKills)
        {
            CurrentDay = Math.Max(1, currentDay);
            Phase = phase;
            PhaseTimeRemaining = Math.Max(0f, phaseRemaining);
            TotalElapsedSeconds = Math.Max(0f, totalElapsed);
            ShrinkStage = Math.Max(0, shrinkStage);
            ShrinkWarningIssuedForCurrentDay = warningIssued;
            HasReviveToken = hasReviveToken;
            TotalKills = Math.Max(0, totalKills);
        }

        public void RestoreRegionState(string regionId, bool isEliminated, bool isWarned, int cleanserStock, bool altarCompleted)
        {
            V4RegionRuntimeState r = ringPlanner.GetRegionState(regionId);
            if (r == null) return;
            r.IsEliminated = isEliminated;
            r.IsWarnedForNextShrink = isWarned;
            r.ShrinkProgress = isEliminated ? 1f : 0f;
            r.ShopCleanserStock = Math.Max(0, cleanserStock);
            r.AltarCompleted = altarCompleted;
            SyncShopPoiStock(regionId, r.ShopCleanserStock);
            for (int i = 0; i < pois.Count; i++)
            {
                if (pois[i].Kind == V4PoiKind.LawAltar && pois[i].RegionId == regionId)
                {
                    pois[i].IsCompleted = altarCompleted;
                }
            }
        }

        public void AdvancePhaseForTesting()
        {
            if (Phase == V4DayPhase.Day)
            {
                if (!ShrinkWarningIssuedForCurrentDay) IssueShrinkWarningForCurrentDay();
                EnterNightBossPhase();
            }
            else if (Phase == V4DayPhase.NightBoss)
            {
                NotifyNightBossDefeated();
            }
            else if (Phase == V4DayPhase.RingShrink)
            {
                CommitShrinkAndAdvance();
            }
        }

        public V4RegionRuntimeState GetSafeSpawnRegion()
        {
            return ringPlanner.GetFirstAliveRegion();
        }

        public float GetCurrentPoisonDpsPerSecond()
        {
            int effectiveStage = Phase == V4DayPhase.RingShrink ? Math.Max(1, ShrinkStage + 1) : ShrinkStage;
            return playerState.MaxHp * V4PoisonRingPlanner.GetPoisonDpsPercent(effectiveStage);
        }

        private void EnterDayPhase(int day)
        {
            CurrentDay = day;
            Phase = V4DayPhase.Day;
            PhaseTimeRemaining = GetDayDurationSeconds(day);
            ShrinkWarningIssuedForCurrentDay = false;
            if (OnPhaseChanged != null) OnPhaseChanged(Phase, CurrentDay);
        }

        private void EnterNightBossPhase()
        {
            Phase = V4DayPhase.NightBoss;
            PhaseTimeRemaining = GetNightDurationSeconds(CurrentDay);
            if (OnPhaseChanged != null) OnPhaseChanged(Phase, CurrentDay);
        }

        private void IssueShrinkWarningForCurrentDay()
        {
            ShrinkWarningIssuedForCurrentDay = true;
            int alive = ringPlanner.AliveRegionCount;
            int toEliminate;
            if (Mode == V4RunMode.Mvp15Min)
            {
                // 3 区 MVP：Day 1 淘汰 1 区（剩 2 区），Day 2 淘汰 1 区（剩 1 区决战）
                toEliminate = alive > 1 ? 1 : 0;
            }
            else
            {
                // 6 区 50 分钟完整版：Day 1 淘汰 2 区(剩4) → Day 2 淘汰 2 区(剩2) → Day 3 淘汰 1 区(剩1)
                toEliminate = CurrentDay < 3 ? 2 : 1;
            }

            List<string> warned = ringPlanner.PlanNextShrinkWarnings(toEliminate, rng);
            if (OnShrinkWarningIssued != null) OnShrinkWarningIssued(warned);
        }

        private void CommitShrinkAndAdvance()
        {
            ShrinkStage++;
            List<string> eliminated = ringPlanner.CommitWarnedEliminations();
            if (OnRegionsEliminated != null) OnRegionsEliminated(eliminated);

            if (ringPlanner.AliveRegionCount <= 1 || CurrentDay >= MaxDays)
            {
                SelectedFinalBoss = FinalBossPool[rng.Next(FinalBossPool.Length)];
                Phase = V4DayPhase.FinalBoss;
                PhaseTimeRemaining = Mode == V4RunMode.Mvp15Min ? 180f : 330f;
                if (OnPhaseChanged != null) OnPhaseChanged(Phase, CurrentDay);
            }
            else
            {
                EnterDayPhase(CurrentDay + 1);
            }
        }

        private void BuildRegionPois()
        {
            pois.Clear();
            IReadOnlyList<V4RegionRuntimeState> activeRegions = ringPlanner.Regions;
            for (int i = 0; i < activeRegions.Count; i++)
            {
                V4RegionRuntimeState regState = activeRegions[i];
                V4RegionDef r = regState.Def;

                // 严格参照《未竟之页》原版扇区纵深分布：
                // 书车商店 r=40m（近起笔台易跑图），精英营地 r=61m，元素祭坛 r=77.5m
                pois.Add(new V4PointOfInterest
                {
                    PoiId = "poi_shop_" + r.Id,
                    RegionId = r.Id,
                    Kind = V4PoiKind.Shop,
                    Label = r.Name + "·行脚书车",
                    Position = ringPlanner.GetSectorPoint(regState, 40f, -9.0f),
                    RemainingCleanserStock = regState.ShopCleanserStock,
                    DropHint = "浣字露 + 区域活字/秘宝"
                });

                pois.Add(new V4PointOfInterest
                {
                    PoiId = "poi_altar_" + r.Id,
                    RegionId = r.Id,
                    Kind = V4PoiKind.LawAltar,
                    Label = r.Name + "·元素祭坛",
                    Position = ringPlanner.GetSectorPoint(regState, 77.5f, -3.8f),
                    DropHint = "高危试炼 → 稀世法则 3 选 1 + 古词"
                });

                pois.Add(new V4PointOfInterest
                {
                    PoiId = "poi_elite_" + r.Id,
                    RegionId = r.Id,
                    Kind = V4PoiKind.EliteCamp,
                    Label = r.Name + "·精英营地",
                    Position = ringPlanner.GetSectorPoint(regState, 61f, 10.5f),
                    DropHint = "必掉 " + (r.PreferredPhraseIds.Count > 0 ? r.PreferredPhraseIds[0] : "区域缚句")
                });
            }
        }

        private void SyncShopPoiStock(string regionId, int stock)
        {
            for (int i = 0; i < pois.Count; i++)
            {
                if (pois[i].Kind == V4PoiKind.Shop && pois[i].RegionId == regionId)
                {
                    pois[i].RemainingCleanserStock = stock;
                }
            }
        }
    }
}
