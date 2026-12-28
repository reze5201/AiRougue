using System;
using System.Collections.Generic;
using System.IO;
using AiRougue.Core.Combat;
using AiRougue.Core.V4.Data;
using AiRougue.Core.V4.Engine;
using AiRougue.Core.V4.Expansion;
using AiRougue.Core.V4.OpenWorld;
using AiRougue.Core.V4.Story;
using AiRougue.Runtime.Assets;
using AiRougue.Runtime.CameraRig;
using AiRougue.Runtime.Combat.Visual;
using AiRougue.Runtime.V4.Combat;
using AiRougue.Runtime.V4.World;
using UnityEngine;

namespace AiRougue.Runtime.V4.App
{
    public sealed class V4PendingLawOffer
    {
        public string Title;
        public string SourceLabel;
        public readonly List<V4LawDef> Choices = new List<V4LawDef>(3);
    }

    public sealed class V4ActiveShopModal
    {
        public string RegionId;
        public string RegionName;
        public readonly List<V4AffixDef> Affixes = new List<V4AffixDef>(4);
        public V4CarrierDef BlueprintOffer;
        public int BlueprintPrice;
        public bool BlueprintSold;
        public V4RelicDef RelicOffer;
        public bool RelicSold;
        public V4WeaponModDef WeaponModOffer;
        public bool WeaponModSold;
    }

    public sealed class V4PendingBoonOffer
    {
        public int NewLevel;
        public readonly List<V4LevelBoonDef> Choices = new List<V4LevelBoonDef>(3);
    }

    public struct V4PersonaCutInRequest
    {
        public string Kicker;
        public string Title;
        public string Subtitle;
        public string Stamp;
        public string Watermark;
        public string Variant; // "crimson" | "azure" | "gold"
    }

    /// <summary>
    /// V4 大平原生存主控器：
    /// 串联 V4OpenWorldSession、V4SentenceEngine、V4PlayerController、V4CombatPoolManager、
    /// V4PlainsWorldBuilder 与 4 个拆分 UI，严格执行“打开 UI 自动暂停昼夜与毒圈时间”。
    /// </summary>
    public sealed class V4PlainsRunManager : MonoBehaviour
    {
        [SerializeField] private V4RunMode runMode = V4RunMode.Full50Min;
        [SerializeField] private AssetCatalog assetCatalog;
        [SerializeField] private TopDownCameraFollow cameraFollow;
        [SerializeField] private V4PlayerController player;
        [SerializeField] private V4CombatPoolManager combatPool;

        private V4ConfigDatabase configDb;
        private V4OpenWorldSession session;
        private V4UnfinishedPageMeta meta;
        private readonly V4PlainsWorldBuilder worldBuilder = new V4PlainsWorldBuilder();
        private readonly Stack<List<V4ExecutionCommand>> commandBufferPool = new Stack<List<V4ExecutionCommand>>(8);
        private int executeCommandsDepth;
        private const int MaxExecuteCommandsDepth = 8;
        private readonly Queue<DeferredSummonRequest> deferredSummonQueue = new Queue<DeferredSummonRequest>(V4SafetyGuard.MaxSummonQueueBacklog);
        private readonly List<PendingQuakeWave> pendingQuakes = new List<PendingQuakeWave>(8);
        private readonly Queue<int> pendingBoonLevels = new Queue<int>(4);
        private System.Random lootRng;

        private V4EnemyActor activeBossActor;
        private V4PointOfInterest activeAltarChallengePoi;
        private string activeAltarCampId;
        private int altarChallengeRemaining;
        private float poisonTickTimer;
        private float streamCheckTimer;
        private int lastKnownPlayerLevel = 1;
        private bool pendingAutoCheckpointAfterLawOffer;

        private struct PendingQuakeWave
        {
            public float Delay;
            public Vector3 Center;
            public float Radius;
            public float Damage;
            public V4Element Element;
            public bool TriggerHit;
            public float LeechRatio;
        }

        private struct DeferredSummonRequest
        {
            public string CarrierInstanceId;
            public Vector3 Position;
            public float Lifetime;
            public float Damage;
        }

        // UI 模态开关（任一打开时 Time.timeScale = 0 并冻结昼夜倒计时）
        public bool IsStartMenuOpen { get; private set; }
        public bool IsWorkshopOpen { get; private set; }
        public bool IsWorldMapOpen { get; private set; }
        public bool IsCodexOpen { get; private set; }
        public V4ActiveShopModal ActiveShop { get; private set; }
        public V4PendingLawOffer PendingLawOffer { get; private set; }
        public V4PendingBoonOffer PendingBoonOffer { get; private set; }
        public V4StoryScriptDef ActiveStoryScript { get; private set; }
        public bool ActiveStoryReturnsToTitle { get; private set; }
        public string NearbyInteractPrompt { get; private set; }
        public string ToastMessage { get { return toastTimer > 0f ? toastText : null; } }
        public string LoadError { get; private set; }
        public int AltarChallengeRemaining { get { return altarChallengeRemaining; } }
        public V4RunMode ConfiguredRunMode { get { return runMode; } }

        public V4ConfigDatabase ConfigDb { get { return configDb; } }
        public V4OpenWorldSession Session { get { return session; } }
        public V4UnfinishedPageMeta Meta { get { if (meta == null) LoadMeta(); return meta; } }
        public V4PlayerController Player { get { return player; } }
        public V4CombatPoolManager CombatPool { get { return combatPool; } }
        public V4EnemyActor ActiveBossActor { get { return activeBossActor; } }
        public bool IsInLornTrial { get { return activeBossActor != null && activeBossActor.IsAlive && activeBossActor.IsHeroLorn; } }

        // Persona 动效 UI 事件总线
        public event Action<V4PersonaCutInRequest> OnCutInRequested;
        public event Action<string> OnNaviSpeech;
        public event Action<int, bool, bool, string> OnComboHit; // (combo, isCrit, isWeak, label)
        public event Action OnPlayerHurtVisual;
        public event Action<string> OnTransitionRequested;
        public event Action OnBuildStateChanged;

        public bool IsPausedForUi
        {
            get
            {
                return IsStartMenuOpen
                    || IsWorkshopOpen
                    || IsWorldMapOpen
                    || IsCodexOpen
                    || ActiveShop != null
                    || PendingLawOffer != null
                    || PendingBoonOffer != null
                    || ActiveStoryScript != null
                    || (session != null && (session.Phase == V4DayPhase.Victory || session.Phase == V4DayPhase.Defeat));
            }
        }

        private string toastText;
        private float toastTimer;

        private void Awake()
        {
            ResolveReferences();
            LoadConfigOnly();
            LoadMeta();
            IsStartMenuOpen = true;
        }

        private void Start()
        {
            ResolveReferences();
            LoadConfigOnly();
            LoadMeta();
            IsStartMenuOpen = true;
            RefreshTimeScale();
            Debug.Log("[AiRougue V4] 已进入《未竟之页》开局舞台（模式=" + runMode + "），等待选择职业与锁定武器。");
        }

        private void LoadConfigOnly()
        {
            if (configDb != null) return;
            string v4Dir = Path.Combine(Application.streamingAssetsPath, "Config", "V4");
            try
            {
                configDb = V4ConfigLoader.LoadFromDirectory(v4Dir);
            }
            catch (Exception ex)
            {
                LoadError = "V4 配置加载失败: " + ex.Message;
                Debug.LogError(LoadError);
            }
        }

        private void LoadMeta()
        {
            string path = GetMetaSavePath();
            if (File.Exists(path))
            {
                try
                {
                    meta = V4UnfinishedPageMeta.FromJson(File.ReadAllText(path, System.Text.Encoding.UTF8));
                    return;
                }
                catch { }
            }
            meta = new V4UnfinishedPageMeta();
        }

        public void SaveMeta()
        {
            if (meta == null) return;
            try
            {
                File.WriteAllText(GetMetaSavePath(), meta.ToJson(), System.Text.Encoding.UTF8);
            }
            catch { }
        }

        public void ResetMetaForTesting()
        {
            meta = new V4UnfinishedPageMeta();
            SaveMeta();
            NotifyBuildChanged();
        }

        private static string GetMetaSavePath()
        {
            return Path.Combine(Application.persistentDataPath, "v4_unfinished_page_meta.json");
        }

        public void ReturnToTitle()
        {
            if (OnTransitionRequested != null) OnTransitionRequested("合上此页");
            CloseAllModals();
            ActiveStoryScript = null;
            IsStartMenuOpen = true;
            activeBossActor = null;
            pendingAutoCheckpointAfterLawOffer = false;
            deferredSummonQueue.Clear();
            pendingQuakes.Clear();
            pendingBoonLevels.Clear();
            if (combatPool != null) combatPool.ClearAllActive();
            RefreshTimeScale();
            NotifyBuildChanged();
        }

        public void StartNewRun(V4RunMode mode, string starterWeaponId = "carrier_twin_daggers", string archetypeId = "apprentice", bool directLornReplay = false)
        {
            runMode = mode;
            ResolveReferences();
            LoadConfigOnly();
            if (meta == null) LoadMeta();
            if (configDb == null) return;

            if (OnTransitionRequested != null) OnTransitionRequested(directLornReplay ? "终页试炼" : "翻开此页");

            IsStartMenuOpen = false;
            CloseAllModals();
            ActiveStoryScript = null;
            activeBossActor = null;
            activeAltarChallengePoi = null;
            activeAltarCampId = null;
            altarChallengeRemaining = 0;
            lastKnownPlayerLevel = 1;
            pendingAutoCheckpointAfterLawOffer = false;
            deferredSummonQueue.Clear();
            pendingQuakes.Clear();
            pendingBoonLevels.Clear();
            if (combatPool != null) combatPool.ClearAllActive();

            int seed = Environment.TickCount;
            lootRng = new System.Random(seed + 13);
            session = new V4OpenWorldSession(configDb, mode, seed);
            session.InitializeDefaultLoadout();

            // 锁定选定专属武器（局内不可更换）与职业初始包
            V4CarrierInstance defaultWeapon = FindEquippedWeapon();
            if (defaultWeapon != null && !string.IsNullOrEmpty(starterWeaponId) && defaultWeapon.Def.Id != starterWeaponId)
            {
                string swapErr;
                session.Engine.TryReplaceCarrierBlueprint(defaultWeapon.InstanceId, starterWeaponId, out swapErr);
            }
            session.BuildState.LockedWeaponCarrierId = string.IsNullOrEmpty(starterWeaponId) ? "carrier_twin_daggers" : starterWeaponId;
            session.BuildState.IsWeaponLocked = true;
            session.BuildState.ApplyArchetypeStarter(archetypeId, session.Engine, session.PlayerState, lootRng);
            session.Engine.SetOathSealRelicActive(session.BuildState.HasRelic("R_OATH_SEAL"));
            if (directLornReplay)
            {
                session.Engine.Leveling.SetLevelForTest(10);
                lastKnownPlayerLevel = 10;
                session.PlayerState.MaxHp = 260f;
                session.PlayerState.CurrentHp = 260f;
                session.PlayerState.Gold = 300;
                List<V4WeaponModDef> mods = V4ExpansionCatalog.GetWeaponModsForCarrier(session.BuildState.LockedWeaponCarrierId);
                for (int i = 0; i < mods.Count; i++)
                {
                    session.BuildState.UnlockedWeaponMods.Add(mods[i].Id);
                    if (i == 0) session.BuildState.ActiveWeaponModId = mods[i].Id;
                }
            }

            session.OnPhaseChanged += HandlePhaseChanged;
            session.OnShrinkWarningIssued += HandleShrinkWarning;
            session.OnRegionsEliminated += HandleRegionsEliminated;

            worldBuilder.BuildWorld(session, assetCatalog, seed);
            worldBuilder.SyncPoisonOverlays(session);
            worldBuilder.SyncAtmosphere(session.Phase, directLornReplay);

            V4CarrierInstance starterWeapon = FindEquippedWeapon();
            if (player != null)
            {
                player.OnDisplacementStep -= HandlePlayerDisplacement;
                player.OnPrimaryAttack -= HandlePlayerPrimaryAttack;
                player.OnActiveSkillPressed -= HandlePlayerActiveSkill;
                player.OnShieldAbsorbed -= HandlePlayerShieldAbsorbed;

                player.Initialize(session.PlayerState, session.Engine.SafetyGuard, starterWeapon, assetCatalog, cameraFollow);
                // 参照原版《未竟之页》：开局出生在中央起笔台安全区前方，六大扇区环绕展开
                player.TeleportTo(new Vector3(0f, 0f, -4.5f));

                player.OnDisplacementStep += HandlePlayerDisplacement;
                player.OnPrimaryAttack += HandlePlayerPrimaryAttack;
                player.OnActiveSkillPressed += HandlePlayerActiveSkill;
                player.OnShieldAbsorbed += HandlePlayerShieldAbsorbed;
            }

            if (combatPool != null)
            {
                combatPool.OnEnemyDied -= HandleEnemyDied;
                combatPool.OnAnyEnemyDamaged -= HandleAnyEnemyDamaged;
                combatPool.OnProjectileShieldGranted -= HandleProjectileShieldGranted;
                combatPool.OnVampLeechTriggered -= HandleVampLeech;
                combatPool.OnSummonDied -= HandleSummonDied;
                combatPool.OnSummonDamaged -= HandleSummonDamaged;
                combatPool.OnElementReactionTriggered -= HandleElementReactionTriggered;
                combatPool.OnPrimaryWeaponProjectileHit -= HandlePrimaryWeaponProjectileHit;
                combatPool.OnPlayerDamagedByEnemy -= HandlePlayerDamagedByEnemy;
                combatPool.OnPlayerHitByBossShatter -= HandlePlayerHitByBossShatter;

                combatPool.Initialize(player, assetCatalog);
                combatPool.SetWorldBounds(session.RingPlanner, directLornReplay);
                combatPool.OnEnemyDied += HandleEnemyDied;
                combatPool.OnAnyEnemyDamaged += HandleAnyEnemyDamaged;
                combatPool.OnProjectileShieldGranted += HandleProjectileShieldGranted;
                combatPool.OnVampLeechTriggered += HandleVampLeech;
                combatPool.OnSummonDied += HandleSummonDied;
                combatPool.OnSummonDamaged += HandleSummonDamaged;
                combatPool.OnElementReactionTriggered += HandleElementReactionTriggered;
                combatPool.OnPrimaryWeaponProjectileHit += HandlePrimaryWeaponProjectileHit;
                combatPool.OnPlayerDamagedByEnemy += HandlePlayerDamagedByEnemy;
                combatPool.OnPlayerHitByBossShatter += HandlePlayerHitByBossShatter;
            }

            if (directLornReplay)
            {
                SpawnHeroLornBoss();
            }
            else
            {
                SayNavi("余白快看，活字散了一地！按 [Tab] 造句工坊、[M] 六境图志、[J] 校勘记！");
            }

            RefreshBuildTitlesAndNotify();
            ShowToast("《未竟之页》已开卷！按 [Tab] 造句工坊 / [M] 六境图志 / [J] 校勘记", 4.0f);
            RefreshTimeScale();
        }

        private void Update()
        {
            if (toastTimer > 0f) toastTimer = Mathf.Max(0f, toastTimer - Time.unscaledDeltaTime);
            if (session == null)
            {
                if (IsCodexOpen && (Input.GetKeyDown(KeyCode.Escape) || Input.GetKeyDown(KeyCode.J)))
                {
                    IsCodexOpen = false;
                    RefreshTimeScale();
                }
                return;
            }

            HandleGlobalHotkeys();

            if (IsPausedForUi)
            {
                session.Tick(Time.unscaledDeltaTime, true);
                return;
            }

            // 排队中的升级赐福在法则/剧情窗口关闭后顺延弹出，绝不吞掉升级奖励
            if (TryPopPendingBoonOffer())
            {
                return;
            }

            float dt = Time.deltaTime;
            session.Engine.BeginFrame(Time.frameCount);
            session.Tick(dt, false);
            // 每帧同步外框活波、起笔台金墨滴、由外向内渐进褪稿前沿与漂浮白纸蝴蝶
            worldBuilder.SyncPoisonOverlays(session);
            session.BuildState.TickTimers(dt, Time.time, session.PlayerState);
            session.PlayerState.MaxShield = session.BuildState.ComputeEffectiveMaxShield(session.PlayerState);
            bool isStanding = player != null && player.IsStandingStill;
            session.PlayerState.DynamicDamageBonus = Mathf.Max(0f,
                session.BuildState.ComputeEffectiveDmgBonus(session.PlayerState, session.Engine.Carriers, isStanding)
                - session.PlayerState.LocalAdditiveBonus);
            UpdatePendingQuakes(dt);

            if (player != null)
            {
                player.ExternalMoveSpeedMultiplier = session.BuildState.ComputeEffectiveMoveSpeedMult(Time.time);
                player.ExternalAttackSpeedMultiplier = session.BuildState.ComputeEffectiveAttackSpeedMult();
                player.ExternalStaminaRegenMultiplier = session.BuildState.ComputeEffectiveStaminaRegenMult();

                // 平衡后的 T_MOVE 停步渐退 + T_STAND 驻笔凝势
                if (player.IsStandingStill)
                {
                    session.Engine.DecayMovementAccumulators(dt, 2.4f);
                    bool inCombat = (activeBossActor != null && activeBossActor.IsAlive)
                        || (combatPool != null && combatPool.HasEnemyNear(player.transform.position, 15f));
                    if (inCombat)
                    {
                        session.BuildState.StandStillTimer += dt;
                        if (session.BuildState.StandStillTimer >= 0.45f)
                        {
                            DispatchEventAndExecute(new V4CombatEvent
                            {
                                Kind = V4TriggerEventKind.OnStandStill,
                                Timestamp = Time.time,
                                SourceActorId = session.PlayerState.PlayerActorId,
                                TargetActorId = session.PlayerState.PlayerActorId,
                                SubjectTeam = V4ActorTeam.Player,
                                OriginPosition = session.PlayerState.Position,
                                TargetPosition = session.PlayerState.Position,
                                Value = session.BuildState.StandStillTimer,
                                HitTargetCount = 1,
                                ChainDepth = 0
                            });
                        }
                    }
                    else
                    {
                        session.BuildState.StandStillTimer = 0f;
                    }
                }
                else
                {
                    session.BuildState.StandStillTimer = 0f;
                }
            }

            // 消费上一帧因单帧 4 个上限被延后的随从生成队列
            DrainDeferredSummonQueue();

            // 夜 Boss 超时未击杀触发狂暴（§6.3）
            if (session.Phase == V4DayPhase.NightBoss && session.PhaseTimeRemaining <= 0f
                && activeBossActor != null && activeBossActor.IsAlive && !activeBossActor.IsEnraged)
            {
                activeBossActor.TriggerEnrage();
                ShowToast("警告：暗夜超时！夜 Boss 已进入【狂暴】状态（移速/攻速/伤害大幅提升）！", 4.0f);
            }

            // 生态区环境机关（迷雾沼泽减速泥潭 + 焦土火山间歇地火）
            if (player != null)
            {
                bool hitVolcano;
                worldBuilder.UpdateBiomeHazards(player.transform.position, Time.time, player, out hitVolcano);
                if (hitVolcano)
                {
                    HandlePlayerDamagedByEnemy(14f, 0, false);
                    ShowToast("被焦土火山间歇地火灼伤！", 1.5f);
                }
            }

            // 营地流式刷新（每 0.25s 检查一次）
            streamCheckTimer -= dt;
            if (streamCheckTimer <= 0f && player != null && combatPool != null)
            {
                streamCheckTimer = 0.25f;
                worldBuilder.UpdateCampStreaming(player.transform.position, Time.time, session, combatPool);
            }

            UpdatePoisonDamage(dt);
            UpdateNearbyInteraction();
        }

        private void HandleGlobalHotkeys()
        {
            if (ActiveStoryScript != null || PendingBoonOffer != null || PendingLawOffer != null) return;

            if (Input.GetKeyDown(KeyCode.Tab) && ActiveShop == null)
            {
                ToggleWorkshop();
            }
            else if (Input.GetKeyDown(KeyCode.M) && ActiveShop == null)
            {
                ToggleWorldMap();
            }
            else if (Input.GetKeyDown(KeyCode.J) && ActiveShop == null)
            {
                ToggleCodex();
            }
            else if (Input.GetKeyDown(KeyCode.Escape))
            {
                CloseAllModals();
                RefreshTimeScale();
            }
            else if (Input.GetKeyDown(KeyCode.F8))
            {
                GrantDebugBuildKit();
            }
            else if (Input.GetKeyDown(KeyCode.F9))
            {
                session.AdvancePhaseForTesting();
                ShowToast("已快进阶段 -> Day " + session.CurrentDay + " " + session.Phase, 2.5f);
            }
        }

        public void ToggleWorkshop()
        {
            IsWorkshopOpen = !IsWorkshopOpen;
            if (IsWorkshopOpen) { IsWorldMapOpen = false; IsCodexOpen = false; }
            RefreshTimeScale();
        }

        public void ToggleWorldMap()
        {
            IsWorldMapOpen = !IsWorldMapOpen;
            if (IsWorldMapOpen) { IsWorkshopOpen = false; IsCodexOpen = false; }
            RefreshTimeScale();
        }

        public void ToggleCodex()
        {
            IsCodexOpen = !IsCodexOpen;
            if (IsCodexOpen) { IsWorkshopOpen = false; IsWorldMapOpen = false; }
            RefreshTimeScale();
        }

        public void OpenCodexFromTitle()
        {
            IsCodexOpen = true;
            RefreshTimeScale();
        }

        public void SummonNightEarly()
        {
            if (session != null && session.Phase == V4DayPhase.Day)
            {
                session.AdvancePhaseForTesting();
                ShowToast("已提前召唤本夜夜审官！", 2.2f);
            }
        }

        public void YieldLornTrial()
        {
            if (IsInLornTrial)
            {
                FinishLornTrial(false);
            }
        }

        public void CloseStoryModal()
        {
            bool backToTitle = ActiveStoryReturnsToTitle;
            ActiveStoryScript = null;
            ActiveStoryReturnsToTitle = false;
            if (backToTitle)
            {
                ReturnToTitle();
            }
            else
            {
                RefreshTimeScale();
            }
        }

        public void PickLevelBoon(V4LevelBoonDef boon)
        {
            if (boon == null || session == null || PendingBoonOffer == null) return;
            V4RelicDef gainedRelic;
            V4WeaponModDef gainedMod;
            string msg = session.BuildState.ApplyLevelBoon(boon.Id, session.PlayerState, lootRng, out gainedRelic, out gainedMod);
            PendingBoonOffer = null;
            if (gainedRelic != null)
            {
                if (gainedRelic.Id == "R_OATH_SEAL") session.Engine.SetOathSealRelicActive(true);
                EmitRelicCutIn(gainedRelic, "阅历赐宝");
            }
            if (gainedMod != null) EmitWeaponModCutIn(gainedMod, "阅历顿悟");
            ShowToast(msg, 2.8f);
            RefreshBuildTitlesAndNotify();
            TryPopPendingBoonOffer();
            RefreshTimeScale();
        }

        public int GetShopRefreshPrice()
        {
            if (session != null && session.BuildState.SelectedArchetypeId == "ink_merchant") return 20;
            return 40;
        }

        public bool TryRefreshShop()
        {
            if (ActiveShop == null || session == null) return false;
            int price = GetShopRefreshPrice();
            if (session.PlayerState.Gold < price)
            {
                ShowToast("墨金不足（刷新需要 " + price + " 金）！", 1.8f);
                return false;
            }
            session.PlayerState.Gold -= price;
            OpenShop(ActiveShop.RegionId);
            ShowToast("书车货架已刷新！", 1.8f);
            NotifyBuildChanged();
            return true;
        }

        public bool TryBuyShopRelic()
        {
            if (ActiveShop == null || ActiveShop.RelicOffer == null || ActiveShop.RelicSold || session == null) return false;
            if (session.PlayerState.Gold < ActiveShop.RelicOffer.Price)
            {
                ShowToast("墨金不足！", 1.8f);
                return false;
            }
            session.PlayerState.Gold -= ActiveShop.RelicOffer.Price;
            ActiveShop.RelicSold = true;
            session.BuildState.GrantRelic(ActiveShop.RelicOffer.Id, session.PlayerState);
            if (ActiveShop.RelicOffer.Id == "R_OATH_SEAL") session.Engine.SetOathSealRelicActive(true);
            EmitRelicCutIn(ActiveShop.RelicOffer, ActiveShop.RegionName + "书车");
            NotifyBuildChanged();
            return true;
        }

        public bool TryBuyShopWeaponMod()
        {
            if (ActiveShop == null || ActiveShop.WeaponModOffer == null || ActiveShop.WeaponModSold || session == null) return false;
            if (session.PlayerState.Gold < ActiveShop.WeaponModOffer.Price)
            {
                ShowToast("墨金不足！", 1.8f);
                return false;
            }
            session.PlayerState.Gold -= ActiveShop.WeaponModOffer.Price;
            ActiveShop.WeaponModSold = true;
            session.BuildState.GrantWeaponMod(ActiveShop.WeaponModOffer.Id);
            EmitWeaponModCutIn(ActiveShop.WeaponModOffer, ActiveShop.RegionName + "书车");
            NotifyBuildChanged();
            return true;
        }

        public void EquipWeaponMod(string modId)
        {
            if (session == null) return;
            if (session.BuildState.EquipWeaponMod(modId))
            {
                V4WeaponModDef def = string.IsNullOrEmpty(modId) ? null : V4ExpansionCatalog.GetWeaponMod(modId);
                ShowToast(def != null ? ("已切换器铭普攻形态：" + def.Name) : "已切回原式普攻", 2.0f);
                NotifyBuildChanged();
            }
        }

        public void UnlockAllWeaponModsForTesting()
        {
            if (session == null) return;
            List<V4WeaponModDef> mods = V4ExpansionCatalog.GetWeaponModsForCarrier(session.BuildState.LockedWeaponCarrierId);
            for (int i = 0; i < mods.Count; i++) session.BuildState.UnlockedWeaponMods.Add(mods[i].Id);
            if (mods.Count > 0) session.BuildState.ActiveWeaponModId = mods[0].Id;
            if (mods.Count > 0) EmitWeaponModCutIn(mods[0], "校勘书签");
            ShowToast("已解锁当前锁定武器全部 3 种器铭改写！按 Tab 自由切换", 3.0f);
            NotifyBuildChanged();
        }

        public void UnlockLornTrialForTesting()
        {
            if (Meta.ClearCount < 2) Meta.ClearCount = 2;
            Meta.Truth2Seen = true;
            Meta.AncientWordMask = 0x3F;
            Meta.SentenceAssembled = true;
            SaveMeta();
            ShowToast("已点亮全部 6 枚古字并解锁「终页试炼·勇者洛恩」！可在标题页直接挑战或进入终局决战", 3.2f);
            NotifyBuildChanged();
        }

        public void OnCleanserConsumed()
        {
            if (session == null) return;
            session.BuildState.OnCleanserUsed(session.PlayerState);
            NotifyBuildChanged();
        }

        public void RefreshBuildTitlesAndNotify()
        {
            if (session == null) return;
            List<V4BuildTitleDef> newly = session.BuildState.RefreshBuildTitles(session.Engine.Carriers);
            for (int i = 0; i < newly.Count; i++)
            {
                EmitCutIn("SHOWTIME // 奇句天成", newly[i].Title, newly[i].Tag, "奇", "句", "gold");
                SayNavi("奇句天成——" + newly[i].Title + "（" + newly[i].Tag + "）！");
            }
            NotifyBuildChanged();
        }

        public void NotifyBuildChanged()
        {
            if (session != null) worldBuilder.SyncShopAndAltarVisuals(session);
            if (OnBuildStateChanged != null) OnBuildStateChanged();
        }

        private void EmitCutIn(string kicker, string title, string sub, string stamp, string mark, string variant)
        {
            if (OnCutInRequested != null)
            {
                OnCutInRequested(new V4PersonaCutInRequest
                {
                    Kicker = kicker, Title = title, Subtitle = sub, Stamp = stamp, Watermark = mark, Variant = variant
                });
            }
        }

        private void EmitRelicCutIn(V4RelicDef rel, string src)
        {
            EmitCutIn("CURIO // 文房秘宝 (" + src + ")", rel.Icon + " " + rel.Name, rel.Description, "宝", "墨", "azure");
            SayNavi("获得秘宝「" + rel.Name + "」：" + rel.Description);
        }

        private void EmitWeaponModCutIn(V4WeaponModDef mod, string src)
        {
            EmitCutIn("WEAPON EVOLUTION // 器铭觉醒 (" + src + ")", mod.Icon + " " + mod.Name, mod.Tag, "铭", "锋", "gold");
            SayNavi("武器器铭觉醒「" + mod.Name + "」：" + mod.Description);
        }

        public void SayNavi(string line)
        {
            if (OnNaviSpeech != null && !string.IsNullOrEmpty(line)) OnNaviSpeech(line);
        }

        public void CloseShop()
        {
            ActiveShop = null;
            RefreshTimeScale();
        }

        public void PickLawChoice(V4LawDef law)
        {
            if (law == null || session == null || PendingLawOffer == null) return;
            V4BagEntry added;
            if (session.Engine.Inventory.TryAddLaw(law, PendingLawOffer.SourceLabel, out added))
            {
                ShowToast("获得自定义法则：" + law.Name + "（按 Tab 装入禁忌灵阵）", 3.0f);
                PendingLawOffer = null;
                if (pendingAutoCheckpointAfterLawOffer)
                {
                    pendingAutoCheckpointAfterLawOffer = false;
                    SaveAutoCheckpoint();
                }
                NotifyBuildChanged();
                TryPopPendingBoonOffer();
                RefreshTimeScale();
            }
            else
            {
                ShowToast("背包已满(12/12)！请按 Tab 拆解 1 个词条后再领取", 2.5f);
            }
        }

        public void CloseLawOfferWithoutPicking()
        {
            PendingLawOffer = null;
            if (pendingAutoCheckpointAfterLawOffer)
            {
                pendingAutoCheckpointAfterLawOffer = false;
                SaveAutoCheckpoint();
            }
            TryPopPendingBoonOffer();
            RefreshTimeScale();
        }

        public bool TryBuyShopBlueprint()
        {
            if (ActiveShop == null || ActiveShop.BlueprintOffer == null || ActiveShop.BlueprintSold || session == null)
            {
                return false;
            }

            if (session.PlayerState.Gold < ActiveShop.BlueprintPrice)
            {
                ShowToast("金币不足（需要 " + ActiveShop.BlueprintPrice + " 金）", 2.0f);
                return false;
            }

            V4CarrierDef bp = ActiveShop.BlueprintOffer;
            if (bp.CarrierType == V4CarrierType.Weapon && session.BuildState.IsWeaponLocked)
            {
                ShowToast("本局专属武器已锁定，不可更换武器图纸！", 2.2f);
                return false;
            }

            int coreCount = 0;
            V4CarrierInstance target = null;
            for (int i = 0; i < session.Engine.Carriers.Count; i++)
            {
                if (session.Engine.Carriers[i].Def.CarrierType == V4CarrierType.CoreSkill) coreCount++;
                if (session.Engine.Carriers[i].Def.CarrierType == bp.CarrierType)
                {
                    target = session.Engine.Carriers[i];
                }
            }

            if (target == null || (bp.CarrierType == V4CarrierType.CoreSkill && coreCount < V4SentenceEngine.MaxCoreSkillCarriers))
            {
                string err;
                if (session.Engine.EquipCarrier(bp.Id, out err) == null)
                {
                    ShowToast(err, 2.2f);
                    return false;
                }
            }
            else
            {
                string err;
                if (!session.Engine.TryReplaceCarrierBlueprint(target.InstanceId, bp.Id, out err))
                {
                    ShowToast(err, 2.2f);
                    return false;
                }
            }

            session.PlayerState.Gold -= ActiveShop.BlueprintPrice;
            ActiveShop.BlueprintSold = true;
            if (bp.CarrierType == V4CarrierType.Weapon && player != null)
            {
                player.SetWeaponCarrier(FindEquippedWeapon());
            }

            ShowToast("已换装载体图纸：" + bp.Name + "（超出槽位词条已安全退回背包）", 2.8f);
            RefreshBuildTitlesAndNotify();
            return true;
        }

        public void SwapWeaponCarrierForMvp(string newWeaponCarrierId)
        {
            if (session != null && session.BuildState.IsWeaponLocked)
            {
                ShowToast("本局专属武器已锁定，进游戏后不可更换！可在工坊切换已解锁「器铭普攻形态」", 2.6f);
                return;
            }
        }

        public bool HasAutoCheckpoint()
        {
            return File.Exists(GetAutoSavePath());
        }

        public void SaveAutoCheckpoint()
        {
            if (session == null) return;
            try
            {
                string json = V4RunSnapshotSerializer.SerializeToJson(session);
                File.WriteAllText(GetAutoSavePath(), json, System.Text.Encoding.UTF8);
                ShowToast("已自动保存夜 Boss 局内存档点！", 2.4f);
                NotifyBuildChanged();
            }
            catch (Exception ex)
            {
                Debug.LogWarning("V4 自动存档失败: " + ex.Message);
            }
        }

        public bool TryLoadAutoCheckpoint()
        {
            ResolveReferences();
            LoadConfigOnly();
            if (meta == null) LoadMeta();
            string path = GetAutoSavePath();
            if (!File.Exists(path) || configDb == null) return false;
            try
            {
                IsStartMenuOpen = false;
                ActiveStoryScript = null;
                activeBossActor = null;
                activeAltarChallengePoi = null;
                activeAltarCampId = null;
                altarChallengeRemaining = 0;
                pendingAutoCheckpointAfterLawOffer = false;
                deferredSummonQueue.Clear();
                pendingQuakes.Clear();
                pendingBoonLevels.Clear();
                if (combatPool != null) combatPool.ClearAllActive();

                string json = File.ReadAllText(path, System.Text.Encoding.UTF8);
                lootRng = new System.Random(Environment.TickCount + 19);
                session = V4RunSnapshotSerializer.DeserializeFromJson(json, configDb, Environment.TickCount);
                session.OnPhaseChanged += HandlePhaseChanged;
                session.OnShrinkWarningIssued += HandleShrinkWarning;
                session.OnRegionsEliminated += HandleRegionsEliminated;

                worldBuilder.BuildWorld(session, assetCatalog, Environment.TickCount);
                worldBuilder.SyncPoisonOverlays(session);
                worldBuilder.SyncAtmosphere(session.Phase, false);
                lastKnownPlayerLevel = session.Engine.Leveling.Level;
                if (player != null)
                {
                    player.OnDisplacementStep -= HandlePlayerDisplacement;
                    player.OnPrimaryAttack -= HandlePlayerPrimaryAttack;
                    player.OnActiveSkillPressed -= HandlePlayerActiveSkill;
                    player.OnShieldAbsorbed -= HandlePlayerShieldAbsorbed;
                    player.Initialize(session.PlayerState, session.Engine.SafetyGuard, FindEquippedWeapon(), assetCatalog, cameraFollow);
                    player.TeleportTo(new Vector3(session.PlayerState.Position.X, 0f, session.PlayerState.Position.Z));
                    player.OnDisplacementStep += HandlePlayerDisplacement;
                    player.OnPrimaryAttack += HandlePlayerPrimaryAttack;
                    player.OnActiveSkillPressed += HandlePlayerActiveSkill;
                    player.OnShieldAbsorbed += HandlePlayerShieldAbsorbed;
                }

                if (combatPool != null)
                {
                    combatPool.OnEnemyDied -= HandleEnemyDied;
                    combatPool.OnAnyEnemyDamaged -= HandleAnyEnemyDamaged;
                    combatPool.OnProjectileShieldGranted -= HandleProjectileShieldGranted;
                    combatPool.OnVampLeechTriggered -= HandleVampLeech;
                    combatPool.OnSummonDied -= HandleSummonDied;
                    combatPool.OnSummonDamaged -= HandleSummonDamaged;
                    combatPool.OnElementReactionTriggered -= HandleElementReactionTriggered;
                    combatPool.OnPrimaryWeaponProjectileHit -= HandlePrimaryWeaponProjectileHit;
                    combatPool.OnPlayerDamagedByEnemy -= HandlePlayerDamagedByEnemy;
                    combatPool.OnPlayerHitByBossShatter -= HandlePlayerHitByBossShatter;
                    combatPool.Initialize(player, assetCatalog);
                    combatPool.SetWorldBounds(session.RingPlanner, false);
                    combatPool.OnEnemyDied += HandleEnemyDied;
                    combatPool.OnAnyEnemyDamaged += HandleAnyEnemyDamaged;
                    combatPool.OnProjectileShieldGranted += HandleProjectileShieldGranted;
                    combatPool.OnVampLeechTriggered += HandleVampLeech;
                    combatPool.OnSummonDied += HandleSummonDied;
                    combatPool.OnSummonDamaged += HandleSummonDamaged;
                    combatPool.OnElementReactionTriggered += HandleElementReactionTriggered;
                    combatPool.OnPrimaryWeaponProjectileHit += HandlePrimaryWeaponProjectileHit;
                    combatPool.OnPlayerDamagedByEnemy += HandlePlayerDamagedByEnemy;
                    combatPool.OnPlayerHitByBossShatter += HandlePlayerHitByBossShatter;
                }

                CloseAllModals();
                RefreshTimeScale();
                RefreshBuildTitlesAndNotify();
                ShowToast("已恢复 Day " + session.CurrentDay + " 局内存档！", 3.0f);
                return true;
            }
            catch (Exception ex)
            {
                ShowToast("读档失败: " + ex.Message, 2.5f);
                return false;
            }
        }

        public void ClearAutoCheckpoint()
        {
            string path = GetAutoSavePath();
            if (File.Exists(path)) File.Delete(path);
        }

        private static string GetAutoSavePath()
        {
            return Path.Combine(Application.persistentDataPath, "v4_run_autosave.json");
        }

        private void OnDisable()
        {
            Time.timeScale = 1f;
        }

        private void OnDestroy()
        {
            worldBuilder.DisposeRuntimeAssets();
        }

        public void ShowToast(string msg, float duration = 2.4f)
        {
            toastText = msg;
            toastTimer = duration;
        }

        public void GrantDebugBuildKit()
        {
            V4Inventory bag = session.Engine.Inventory;
            V4BagEntry ignored;
            bag.TryAddLaw(configDb.GetLaw("L_ANY_DEATH"), "F8测试补给", out ignored);
            bag.TryAddLaw(configDb.GetLaw("L_NO_ICD"), "F8测试补给", out ignored);
            bag.TryAddSingleAffix(configDb.GetAffix("C_MINION_DECAY"), "F8测试补给", out ignored);
            bag.TryAddSingleAffix(configDb.GetAffix("C_STAMINA_DRAIN"), "F8测试补给", out ignored);
            bag.TryAddBoundPhrase(configDb.GetBoundPhrase("BP_PHANTOM"), configDb, "F8测试补给", out ignored);
            bag.TryAddCleanser(false, "F8测试补给", out ignored);
            session.PlayerState.Gold += 250;
            ShowToast("已发放测试补给（含众生平等/破界零息/苦行幻步/清洗液/+250金），按 Tab 打开工坊拼装！", 3.5f);
            NotifyBuildChanged();
        }

        private void HandlePhaseChanged(V4DayPhase phase, int day)
        {
            worldBuilder.SyncPoisonOverlays(session);
            worldBuilder.SyncAtmosphere(phase, phase == V4DayPhase.FinalBoss && Meta.IsLornTrialUnlocked);
            if (phase == V4DayPhase.NightBoss)
            {
                string auditorName, auditorVisual, auditorLine;
                V4Element auditorElem;
                ResolveNightAuditor(day, out auditorName, out auditorVisual, out auditorElem, out auditorLine);
                SpawnNightOrFinalBoss(false);
                EmitCutIn("NIGHT AUDIT // 夜审降临", auditorName + " · 第" + day + "校夜", auditorLine, "审", "夜", "crimson");
                SayNavi("夜审官「" + auditorName + "」降临！击败它可提前迎来天亮并获高纯浣字露与器铭！");
                ShowToast("夜审降临！" + auditorName + " 现身——" + auditorLine, 4.0f);
            }
            else if (phase == V4DayPhase.RingShrink)
            {
                SayNavi("蚀环开始向内擦除！快往仍在书写的彩境撤离！");
                ShowToast("蚀环褪稿！预警生态区正在褪为白纸，请立即撤离至安全境！", 3.5f);
            }
            else if (phase == V4DayPhase.FinalBoss)
            {
                if (Meta.IsLornTrialUnlocked)
                {
                    SpawnHeroLornBoss();
                }
                else
                {
                    SpawnNightOrFinalBoss(true);
                    string bName = session.SelectedFinalBoss != null ? session.SelectedFinalBoss.DisplayName : "缄默王·终稿相";
                    string hint = session.SelectedFinalBoss != null ? session.SelectedFinalBoss.MechanicHint : "把这一稿写到尽头！";
                    EmitCutIn("FINAL DRAFT // 落款终战", bName, hint, "终", "末", "crimson");
                    ShowToast("落款处已定！" + bName + " 降临安全境中央！", 4.5f);
                }
            }
            else if (phase == V4DayPhase.Victory || phase == V4DayPhase.Defeat)
            {
                CloseAllModals();
                RefreshTimeScale();
            }
        }

        private void HandleShrinkWarning(List<string> warnedRegionIds)
        {
            worldBuilder.SyncPoisonOverlays(session);
            ShowToast("朱笔删线预警：" + warnedRegionIds.Count + " 处生态区将在今晚结束后褪为白纸（按 M 查看六境图志）！", 4.0f);
        }

        private void HandleRegionsEliminated(List<string> eliminatedIds)
        {
            worldBuilder.SyncPoisonOverlays(session);
        }

        private static void ResolveNightAuditor(int day, out string name, out string visualId, out V4Element elem, out string quote)
        {
            if (day <= 1)
            {
                name = "断句官·朱点";
                visualId = "boss_night_zhudian";
                elem = V4Element.Fire;
                quote = "“在此断句！未写完的句子，止步于此！”";
            }
            else if (day == 2)
            {
                name = "叠章官·折页";
                visualId = "boss_night_zheye";
                elem = V4Element.Wind;
                quote = "“把这一页折回去重读一遍——你确定吗？”";
            }
            else
            {
                name = "删改官·删";
                visualId = "boss_night_shan";
                elem = V4Element.Earth;
                quote = "“……多余。”";
            }
        }

        private void SpawnNightOrFinalBoss(bool isFinal)
        {
            if (combatPool == null || player == null) return;
            V4RegionRuntimeState safe = session.GetSafeSpawnRegion();
            Vec3 finalPt = safe != null ? session.RingPlanner.GetSectorPoint(safe, 52f) : new Vec3(0f, 0f, 20f);
            Vector3 nightCandidate = player.transform.position + new Vector3(0f, 0f, 12f);
            if (session.RingPlanner.IsInsideOriginDesk(new Vec3(nightCandidate.x, 0f, nightCandidate.z)))
            {
                Vec3 outPt = session.RingPlanner.ClampOutsideOriginDesk(new Vec3(nightCandidate.x, 0f, nightCandidate.z), 9.0f);
                nightCandidate = new Vector3(outPt.X, 0f, outPt.Z);
            }
            Vector3 spawnPos = isFinal && safe != null
                ? new Vector3(finalPt.X, 0f, finalPt.Z)
                : nightCandidate;

            if (isFinal && session.SelectedFinalBoss != null)
            {
                V4FinalBossDef def = session.SelectedFinalBoss;
                activeBossActor = combatPool.SpawnEnemy(
                    V4EnemyTier.FinalBoss,
                    safe != null ? safe.Def.Id : string.Empty,
                    string.Empty,
                    def.DisplayName,
                    "boss_final_silentking",
                    def.Element,
                    def.MaxHp,
                    3.4f,
                    def.BaseDamage,
                    3.0f,
                    1.3f,
                    false,
                    spawnPos);
            }
            else
            {
                string auditorName, auditorVisual, auditorQuote;
                V4Element auditorElem;
                ResolveNightAuditor(session.CurrentDay, out auditorName, out auditorVisual, out auditorElem, out auditorQuote);
                float scale = 1f + (session.CurrentDay - 1) * 0.55f;
                activeBossActor = combatPool.SpawnEnemy(
                    V4EnemyTier.NightBoss,
                    safe != null ? safe.Def.Id : string.Empty,
                    string.Empty,
                    auditorName,
                    auditorVisual,
                    auditorElem,
                    480f * scale,
                    3.3f,
                    16f * scale,
                    2.6f,
                    1.35f,
                    false,
                    spawnPos);
            }
        }

        private void SpawnHeroLornBoss()
        {
            if (combatPool == null || player == null) return;
            combatPool.SetWorldBounds(session != null ? session.RingPlanner : null, true);
            worldBuilder.SpawnLornTrialArena(player.transform.position);
            worldBuilder.SyncAtmosphere(V4DayPhase.FinalBoss, true);
            Vector3 spawnPos = player.transform.position + new Vector3(0f, 0f, 10f);
            V4LornTrialState lornState = new V4LornTrialState
            {
                AdaptiveSingleHitCap = 160f,
                ReflectCap = Mathf.Max(24f, session.PlayerState.MaxHp * 0.20f),
                PlayerSingleHitCap = Mathf.Max(42f, session.PlayerState.MaxHp * 0.35f)
            };
            activeBossActor = combatPool.SpawnEnemy(
                V4EnemyTier.FinalBoss,
                string.Empty,
                string.Empty,
                "终页试炼 · 勇者洛恩",
                "boss_hero_lorn",
                V4Element.None,
                1600f,
                3.8f,
                22f,
                3.2f,
                1.2f,
                false,
                spawnPos);
            activeBossActor.ConfigureAsHeroLorn(lornState);
            EmitCutIn("FINAL TRIAL // 终页试炼", "初代补笔勇者 · 洛恩", "“赢了很好，输了也算通关——放手来吧！”", "名", "洛", "gold");
            SayNavi("洛恩前辈来了！注意他的「破坏」与「收笔硬直」爆发窗口，举起回字镜时别打他！");
        }

        private void FinishLornTrial(bool playerWon)
        {
            if (session == null) return;
            activeBossActor = null;
            string scriptKey = Meta.RecordLornTrialFinished(playerWon);
            SaveMeta();
            ClearAutoCheckpoint();
            session.NotifyFinalBossDefeated();
            ActiveStoryScript = V4UnfinishedPageMeta.GetStoryScript(scriptKey);
            ActiveStoryReturnsToTitle = true;
            CloseAllModals();
            RefreshTimeScale();
        }

        private void HandlePlayerDisplacement(float meters, bool isDisplacementSkill)
        {
            if (!isDisplacementSkill)
            {
                bool inCombat = (activeBossActor != null && activeBossActor.IsAlive)
                    || (combatPool != null && combatPool.HasEnemyNear(player.transform.position, 15f));
                if (!inCombat) return;
            }
            if (executeCommandsDepth >= MaxExecuteCommandsDepth) return;
            List<V4ExecutionCommand> buf = RentCommandBuffer();
            try
            {
                session.Engine.RecordMovement(meters, isDisplacementSkill, Time.time, session.PlayerState, buf);
                ExecuteCommands(buf);
            }
            finally
            {
                ReturnCommandBuffer(buf);
            }
        }

        private void UpdatePendingQuakes(float dt)
        {
            if (pendingQuakes.Count == 0 || combatPool == null || session == null) return;
            for (int i = pendingQuakes.Count - 1; i >= 0; i--)
            {
                PendingQuakeWave q = pendingQuakes[i];
                q.Delay -= dt;
                if (q.Delay <= 0f)
                {
                    pendingQuakes.RemoveAt(i);
                    AnimatedShaderVfx.SpawnShockwave(q.Center, q.Radius, new Color(0.95f, 0.72f, 0.22f, 1f), 0.30f);
                    if (cameraFollow != null) cameraFollow.AddShake(0.16f, 0.12f);
                    int qHits = combatPool.ApplyAoeDamageToEnemies(q.Center, q.Radius, q.Damage, q.Element, 0f, true);
                    if (qHits > 0 && q.LeechRatio > 0f) HandleVampLeech(q.Damage * q.LeechRatio * qHits);
                    if (q.TriggerHit)
                    {
                        V4EnemyActor near = combatPool.FindNearestEnemy(q.Center, q.Radius + 1f);
                        if (near != null) DispatchWeaponAttackHit(near, 1, false);
                    }
                }
                else
                {
                    pendingQuakes[i] = q;
                }
            }
        }

        private void DispatchComboFinisher(Vector3 pos)
        {
            DispatchEventAndExecute(new V4CombatEvent
            {
                Kind = V4TriggerEventKind.OnComboFinisher,
                Timestamp = Time.time,
                SourceActorId = session.PlayerState.PlayerActorId,
                TargetActorId = session.PlayerState.PlayerActorId,
                SubjectTeam = V4ActorTeam.Player,
                OriginPosition = session.PlayerState.Position,
                TargetPosition = new Vec3(pos.x, 0f, pos.z),
                HitTargetCount = 1,
                ChainDepth = 0
            });
        }

        private void DispatchPlayerDodge()
        {
            DispatchEventAndExecute(new V4CombatEvent
            {
                Kind = V4TriggerEventKind.OnDodge,
                Timestamp = Time.time,
                SourceActorId = session.PlayerState.PlayerActorId,
                TargetActorId = session.PlayerState.PlayerActorId,
                SubjectTeam = V4ActorTeam.Player,
                OriginPosition = session.PlayerState.Position,
                TargetPosition = session.PlayerState.Position,
                HitTargetCount = 1,
                ChainDepth = 0
            });
        }

        private void HandlePlayerPrimaryAttack(Vector3 origin, Vector3 aimDir, V4CarrierInstance weapon)
        {
            if (combatPool == null || weapon == null || session == null) return;
            V4RunBuildState bs = session.BuildState;
            string modId = bs.ActiveWeaponModId;
            float dmgMult = 1f + bs.ComputeEffectiveDmgBonus(session.PlayerState, session.Engine.Carriers, player != null && player.IsStandingStill);
            float baseDmg = weapon.Def.BaseAttackDamage * dmgMult;
            bool weaponOverclock = weapon.CompiledPlan != null && weapon.CompiledPlan.OverclockCrit;
            float critChance = bs.ComputeEffectiveCritChance(session.PlayerState, weaponOverclock ? 0.35f : 0f);
            float critMult = 1.65f + bs.CritDamageBonus;
            if (weaponOverclock && critChance > 1.0f && UnityEngine.Random.value < (critChance - 1.0f))
            {
                critMult = Mathf.Max(critMult, 2.4f);
            }
            V4Element wElem = weapon.CompiledPlan != null && weapon.CompiledPlan.OverrideElement != V4Element.None
                ? weapon.CompiledPlan.OverrideElement
                : V4Element.None;
            bool inheritHoming = weapon.CompiledPlan != null && weapon.CompiledPlan.ProjHoming;
            float inheritLeech = weapon.CompiledPlan != null ? weapon.CompiledPlan.VampLeechRatio : 0f;

            // === 12 种专属武器器铭普攻形态改写 ===
            if (modId == "WM_BLADE_IAI")
            {
                player.OverrideAttackCooldown(0.46f / bs.ComputeEffectiveAttackSpeedMult());
                Vector3 start = player.transform.position;
                player.DashForward(aimDir, 4.5f);
                Vector3 end = player.transform.position;
                AnimatedShaderVfx.SpawnSlashArc((start + end) * 0.5f + Vector3.up * 0.5f, aimDir, 4.8f, new Color(0.95f, 0.18f, 0.24f, 1f), 0.22f);
                V4EnemyActor fh;
                int hits = combatPool.ApplyLineBeamDamage(start, end, 1.3f, baseDmg * 1.45f * critMult, wElem != V4Element.None ? wElem : V4Element.Wind, true, out fh);
                if (hits > 0 && fh != null)
                {
                    if (inheritLeech > 0f) HandleVampLeech(baseDmg * 1.45f * critMult * inheritLeech * hits);
                    DispatchWeaponAttackHit(fh, hits, true);
                }
                DispatchPlayerDodge();
                DispatchComboFinisher(end);
                return;
            }
            if (modId == "WM_BLADE_WHIRL")
            {
                player.OverrideAttackCooldown(0.16f / bs.ComputeEffectiveAttackSpeedMult());
                bs.AttackComboStep = (bs.AttackComboStep + 1) % 4;
                bool fin = bs.AttackComboStep == 0;
                AnimatedShaderVfx.SpawnShockwave(player.transform.position, 3.6f, fin ? new Color(1f, 0.82f, 0.25f, 1f) : new Color(0.95f, 0.20f, 0.25f, 1f), 0.16f);
                bool crit = UnityEngine.Random.value < critChance;
                float whirlDmg = baseDmg * 0.68f * (crit ? critMult : 1f);
                int hits = combatPool.ApplyAoeDamageToEnemies(player.transform.position, 3.6f, whirlDmg, wElem != V4Element.None ? wElem : V4Element.Wind, 0f, true);
                if (hits > 0)
                {
                    if (inheritLeech > 0f) HandleVampLeech(whirlDmg * inheritLeech * hits);
                    V4EnemyActor near = combatPool.FindNearestEnemy(player.transform.position, 4.2f);
                    if (near != null) DispatchWeaponAttackHit(near, hits, crit);
                }
                if (fin) DispatchComboFinisher(player.transform.position);
                return;
            }
            if (modId == "WM_BLADE_PHANTOM")
            {
                bs.AttackComboStep = (bs.AttackComboStep + 1) % 3;
                bool fin = bs.AttackComboStep == 0;
                int cnt = fin ? 4 : 2;
                float baseYaw = Mathf.Atan2(aimDir.x, aimDir.z) * Mathf.Rad2Deg;
                for (int i = 0; i < cnt; i++)
                {
                    float yaw = baseYaw + (i - (cnt - 1) * 0.5f) * 14f;
                    Vector3 d = new Vector3(Mathf.Sin(yaw * Mathf.Deg2Rad), 0f, Mathf.Cos(yaw * Mathf.Deg2Rad));
                    bool crit = UnityEngine.Random.value < critChance;
                    V4ProjectileActor pr = combatPool.SpawnProjectile(true, origin, d, 16f, 11.5f, baseDmg * (fin ? 1.15f : 0.85f) * (crit ? critMult : 1f), 0.55f, 3, wElem != V4Element.None ? wElem : V4Element.Wind, fin ? new Color(1f, 0.84f, 0.28f) : new Color(0.95f, 0.24f, 0.28f), session.PlayerState.PlayerActorId, true, crit);
                    if (pr != null) pr.ConfigureExtra(homing: inheritHoming, leech: inheritLeech);
                }
                if (fin) DispatchComboFinisher(origin);
                return;
            }
            if (modId == "WM_BOW_LASER")
            {
                player.OverrideAttackCooldown(0.56f / bs.ComputeEffectiveAttackSpeedMult());
                bs.AttackComboStep = (bs.AttackComboStep + 1) % 2;
                Vector3 start = player.transform.position;
                Vector3 end = start + aimDir * 18f;
                AnimatedShaderVfx.SpawnSlashArc(start + aimDir * 6f + Vector3.up * 0.5f, aimDir, 9f, new Color(1f, 0.85f, 0.30f, 1f), 0.26f);
                AnimatedShaderVfx.SpawnShockwave(end, 2.2f, new Color(1f, 0.85f, 0.30f, 1f), 0.24f);
                V4EnemyActor fh;
                int hits = combatPool.ApplyLineBeamDamage(start, end, 1.0f, baseDmg * 1.35f * critMult, wElem != V4Element.None ? wElem : V4Element.Lightning, true, out fh);
                if (hits > 0 && fh != null)
                {
                    if (inheritLeech > 0f) HandleVampLeech(baseDmg * 1.35f * critMult * inheritLeech * hits);
                    DispatchWeaponAttackHit(fh, hits, true);
                }
                if (bs.AttackComboStep == 0) DispatchComboFinisher(start);
                return;
            }
            if (modId == "WM_BOW_SHOTGUN")
            {
                bs.AttackComboStep = (bs.AttackComboStep + 1) % 3;
                bool fin = bs.AttackComboStep == 0;
                int cnt = fin ? 7 : 5;
                float baseYaw = Mathf.Atan2(aimDir.x, aimDir.z) * Mathf.Rad2Deg;
                for (int i = 0; i < cnt; i++)
                {
                    float yaw = baseYaw + (i - (cnt - 1) * 0.5f) * 8f;
                    Vector3 d = new Vector3(Mathf.Sin(yaw * Mathf.Deg2Rad), 0f, Mathf.Cos(yaw * Mathf.Deg2Rad));
                    bool crit = fin || UnityEngine.Random.value < critChance;
                    V4ProjectileActor pr = combatPool.SpawnProjectile(true, origin, d, 18f, 10f, baseDmg * 0.55f * (crit ? critMult : 1f), 0.38f, fin ? 1 : 0, wElem != V4Element.None ? wElem : V4Element.Wind, fin ? new Color(1f, 0.84f, 0.28f) : new Color(0.35f, 0.90f, 1f), session.PlayerState.PlayerActorId, true, crit);
                    if (pr != null) pr.ConfigureExtra(homing: inheritHoming, leech: inheritLeech);
                }
                if (fin) DispatchComboFinisher(origin);
                return;
            }
            if (modId == "WM_BOW_RICOCHET")
            {
                bs.AttackComboStep = (bs.AttackComboStep + 1) % 3;
                bool fin = bs.AttackComboStep == 0;
                bool crit = fin || UnityEngine.Random.value < critChance;
                V4ProjectileActor pr = combatPool.SpawnProjectile(true, origin, aimDir, 19f, 15f, baseDmg * (fin ? 1.25f : 1.0f) * (crit ? critMult : 1f), 0.45f, 0, wElem != V4Element.None ? wElem : V4Element.Wind, new Color(0.25f, 0.88f, 1f), session.PlayerState.PlayerActorId, true, crit);
                if (pr != null) pr.ConfigureExtra(homing: inheritHoming, ricochet: fin ? 5 : 4, ricochetScale: 1.18f, leech: inheritLeech);
                if (fin) DispatchComboFinisher(origin);
                return;
            }
            if (modId == "WM_STAFF_NOVA")
            {
                bs.AttackComboStep = (bs.AttackComboStep + 1) % 3;
                bool fin = bs.AttackComboStep == 0;
                V4Element[] cycle = { V4Element.Wind, V4Element.Fire, V4Element.Poison, V4Element.Earth, V4Element.Lightning, V4Element.Ice };
                V4Element el = cycle[bs.StaffElementCycleIndex % cycle.Length];
                bs.StaffElementCycleIndex++;
                Vector3 targetPt = player.AimWorldPoint;
                Vector3 offset = targetPt - player.transform.position; offset.y = 0f;
                if (offset.magnitude > 11f) targetPt = player.transform.position + offset.normalized * 11f;
                float r = fin ? 4.4f : 3.8f;
                AnimatedShaderVfx.SpawnShockwave(targetPt, r, GetElementColor(el), 0.30f);
                bool crit = UnityEngine.Random.value < critChance;
                float novaDmg = baseDmg * (fin ? 1.30f : 1.05f) * (crit ? critMult : 1f);
                int hits = combatPool.ApplyAoeDamageToEnemies(targetPt, r, novaDmg, el, 0f, true);
                if (hits > 0)
                {
                    if (inheritLeech > 0f) HandleVampLeech(novaDmg * inheritLeech * hits);
                    V4EnemyActor near = combatPool.FindNearestEnemy(targetPt, r + 1f);
                    if (near != null) DispatchWeaponAttackHit(near, hits, crit);
                }
                if (fin) DispatchComboFinisher(targetPt);
                return;
            }
            if (modId == "WM_STAFF_SWARM")
            {
                bs.AttackComboStep = (bs.AttackComboStep + 1) % 3;
                bool fin = bs.AttackComboStep == 0;
                float baseYaw = Mathf.Atan2(aimDir.x, aimDir.z) * Mathf.Rad2Deg;
                for (int k = -1; k <= 1; k++)
                {
                    float yaw = baseYaw + k * 20f;
                    Vector3 d = new Vector3(Mathf.Sin(yaw * Mathf.Deg2Rad), 0f, Mathf.Cos(yaw * Mathf.Deg2Rad));
                    bool crit = UnityEngine.Random.value < critChance;
                    V4ProjectileActor pr = combatPool.SpawnProjectile(true, origin, d, 13.5f, 14f, baseDmg * 0.65f * (crit ? critMult : 1f), 0.48f, 0, wElem != V4Element.None ? wElem : V4Element.Lightning, new Color(0.18f, 0.16f, 0.25f), session.PlayerState.PlayerActorId, true, crit);
                    if (pr != null) pr.ConfigureExtra(homing: true, splash: 1.8f, leech: inheritLeech);
                }
                if (fin)
                {
                    int allow, ov, def;
                    session.Engine.SafetyGuard.AllocateSummonQuota(weapon.InstanceId, 1, Time.time, out allow, out ov, out def);
                    if (allow > 0) combatPool.SpawnSummon(weapon.InstanceId, player.transform.position + aimDir * 1.2f, 8f, baseDmg * 0.8f, GetSummonMaxHp());
                    DispatchComboFinisher(origin);
                }
                return;
            }
            if (modId == "WM_STAFF_GRAVITY")
            {
                bs.AttackComboStep = (bs.AttackComboStep + 1) % 3;
                bool fin = bs.AttackComboStep == 0;
                bool crit = UnityEngine.Random.value < critChance;
                V4ProjectileActor pr = combatPool.SpawnProjectile(true, origin, aimDir, 10.5f, 9.5f, baseDmg * (crit ? critMult : 1f), 0.62f, 0, wElem != V4Element.None ? wElem : V4Element.Earth, new Color(0.32f, 0.22f, 0.55f), session.PlayerState.PlayerActorId, true, crit);
                if (pr != null) pr.ConfigureExtra(homing: inheritHoming, splash: 2.2f, gravityOnEnd: true, gravDmg: baseDmg * 0.55f, leech: inheritLeech);
                if (fin) DispatchComboFinisher(origin);
                return;
            }
            if (modId == "WM_HAMMER_METEOR")
            {
                player.OverrideAttackCooldown(0.56f / bs.ComputeEffectiveAttackSpeedMult());
                bs.AttackComboStep = (bs.AttackComboStep + 1) % 2;
                Vector3 toAim = player.AimWorldPoint - player.transform.position; toAim.y = 0f;
                float jump = Mathf.Clamp(toAim.magnitude, 2.0f, 5.2f);
                player.DashForward(aimDir, jump);
                session.PlayerState.CurrentShield = Mathf.Min(bs.ComputeEffectiveMaxShield(session.PlayerState), session.PlayerState.CurrentShield + 14f);
                AnimatedShaderVfx.SpawnShockwave(player.transform.position, 4.6f, new Color(1f, 0.45f, 0.16f, 1f), 0.34f);
                if (cameraFollow != null) cameraFollow.AddShake(0.20f, 0.14f);
                bool crit = UnityEngine.Random.value < (critChance + 0.18f);
                float meteorDmg = baseDmg * 1.25f * (crit ? critMult : 1f);
                int hits = combatPool.ApplyAoeDamageToEnemies(player.transform.position, 4.6f, meteorDmg, wElem != V4Element.None ? wElem : V4Element.Fire, 0f, true);
                if (hits > 0)
                {
                    if (inheritLeech > 0f) HandleVampLeech(meteorDmg * inheritLeech * hits);
                    V4EnemyActor near = combatPool.FindNearestEnemy(player.transform.position, 5f);
                    if (near != null) DispatchWeaponAttackHit(near, hits, crit);
                }
                DispatchPlayerDodge();
                if (bs.AttackComboStep == 0) DispatchComboFinisher(player.transform.position);
                return;
            }
            if (modId == "WM_HAMMER_QUAKE")
            {
                player.OverrideAttackCooldown(0.66f / bs.ComputeEffectiveAttackSpeedMult());
                Vector3 cPos = player.transform.position;
                V4Element el = wElem != V4Element.None ? wElem : V4Element.Earth;
                pendingQuakes.Add(new PendingQuakeWave { Delay = 0.00f, Center = cPos, Radius = 3.5f, Damage = baseDmg * 1.05f, Element = el, TriggerHit = true, LeechRatio = inheritLeech });
                pendingQuakes.Add(new PendingQuakeWave { Delay = 0.16f, Center = cPos, Radius = 5.5f, Damage = baseDmg * 0.88f, Element = el, TriggerHit = false, LeechRatio = inheritLeech });
                pendingQuakes.Add(new PendingQuakeWave { Delay = 0.32f, Center = cPos, Radius = 7.5f, Damage = baseDmg * 0.72f, Element = el, TriggerHit = false, LeechRatio = inheritLeech });
                DispatchComboFinisher(cPos);
                return;
            }
            if (modId == "WM_HAMMER_BOOMERANG")
            {
                player.OverrideAttackCooldown(0.54f / bs.ComputeEffectiveAttackSpeedMult());
                bs.AttackComboStep = (bs.AttackComboStep + 1) % 2;
                bool crit = UnityEngine.Random.value < (critChance + 0.15f);
                V4ProjectileActor pr = combatPool.SpawnProjectile(true, origin, aimDir, 15.5f, 16f, baseDmg * 1.15f * (crit ? critMult : 1f), 0.95f, 99, wElem != V4Element.None ? wElem : V4Element.Earth, new Color(0.92f, 0.68f, 0.18f), session.PlayerState.PlayerActorId, true, crit);
                if (pr != null) pr.ConfigureExtra(boomerang: true, owner: player.transform, shieldGain: 5f, leech: inheritLeech);
                if (bs.AttackComboStep == 0) DispatchComboFinisher(origin);
                return;
            }

            // === 默认原式普攻（附带 3 段收势重笔） ===
            bool isRangedWeapon = weapon.Def.BaseAttackRange >= 6.0f;
            bs.AttackComboStep = (bs.AttackComboStep + 1) % 3;
            bool isFinisher = bs.AttackComboStep == 0;
            bool isCrit = isFinisher || UnityEngine.Random.value < critChance;
            float dmg = baseDmg * (isFinisher ? 1.28f : 1.0f) * (isCrit ? critMult : 1.0f);

            if (isRangedWeapon)
            {
                V4ProjectileActor pr = combatPool.SpawnProjectile(
                    true, origin, aimDir, isFinisher ? 20f : 18f, weapon.Def.BaseAttackRange, dmg,
                    isFinisher ? 0.52f : 0.42f, isFinisher ? 3 : 0, wElem != V4Element.None ? wElem : V4Element.Wind,
                    isFinisher ? new Color(1f, 0.84f, 0.28f, 1f) : new Color(0.45f, 0.92f, 1f, 1f),
                    session.PlayerState.PlayerActorId, true, isCrit);
                if (pr != null && (inheritHoming || inheritLeech > 0f)) pr.ConfigureExtra(homing: inheritHoming, leech: inheritLeech);
                if (isFinisher) DispatchComboFinisher(origin);
                return;
            }

            AnimatedShaderVfx.SpawnSlashArc(origin, aimDir, weapon.Def.BaseAttackRange * (isFinisher ? 1.2f : 1f), isFinisher ? new Color(1f, 0.85f, 0.30f, 1f) : new Color(1f, 0.78f, 0.35f, 1f), 0.15f);
            V4EnemyActor firstHit;
            int hitCount = combatPool.ApplyMeleeConeDamage(origin, aimDir, weapon.Def.BaseAttackRange * (isFinisher ? 1.2f : 1f), 60f, dmg, isCrit, out firstHit);
            if (hitCount > 0 && firstHit != null)
            {
                if (inheritLeech > 0f) HandleVampLeech(dmg * inheritLeech * hitCount);
                DispatchWeaponAttackHit(firstHit, hitCount, isCrit);
            }
            if (isFinisher) DispatchComboFinisher(origin);
        }

        private void HandlePrimaryWeaponProjectileHit(V4EnemyActor target, bool isCrit)
        {
            if (target == null || session == null) return;
            DispatchWeaponAttackHit(target, 1, isCrit);
        }

        private void DispatchWeaponAttackHit(V4EnemyActor target, int hitCount, bool isCrit)
        {
            Vector3 hitPos = target.transform.position;
            V4CombatEvent atkEvt = new V4CombatEvent
            {
                Kind = V4TriggerEventKind.OnAttackHit,
                Timestamp = Time.time,
                SourceActorId = session.PlayerState.PlayerActorId,
                TargetActorId = target.ActorId,
                SubjectTeam = V4ActorTeam.Enemy,
                OriginPosition = session.PlayerState.Position,
                TargetPosition = new Vec3(hitPos.x, 0f, hitPos.z),
                TargetBiomeElement = target.BiomeElement,
                TargetPreStatusElement = target.PreStatusElement,
                HitTargetCount = hitCount,
                ChainDepth = 0
            };

            if (executeCommandsDepth >= MaxExecuteCommandsDepth) return;
            List<V4ExecutionCommand> buf = RentCommandBuffer();
            try
            {
                session.Engine.ProcessEvent(atkEvt, session.PlayerState, buf);
                if (isCrit)
                {
                    atkEvt.Kind = V4TriggerEventKind.OnCrit;
                    session.Engine.ProcessEvent(atkEvt, session.PlayerState, buf);
                }
                ExecuteCommands(buf);
            }
            finally
            {
                ReturnCommandBuffer(buf);
            }
        }

        private void HandlePlayerActiveSkill()
        {
            if (session == null) return;
            session.BuildState.CastFlowUntil = Time.time + 3.5f;
            if (session.BuildState.CastShieldBonus > 0f)
            {
                session.PlayerState.CurrentShield = Mathf.Min(
                    session.BuildState.ComputeEffectiveMaxShield(session.PlayerState),
                    session.PlayerState.CurrentShield + session.BuildState.CastShieldBonus);
            }
            if (session.BuildState.HasRelic("R_DOUBLE_BRUSH"))
            {
                session.BuildState.SwapSpeedUntil = Time.time + 1.2f;
                session.Engine.ReduceAllTriggerCooldowns(0.6f);
            }
            DispatchEventAndExecute(new V4CombatEvent
            {
                Kind = V4TriggerEventKind.OnActiveSkill,
                Timestamp = Time.time,
                SourceActorId = session.PlayerState.PlayerActorId,
                TargetActorId = session.PlayerState.PlayerActorId,
                SubjectTeam = V4ActorTeam.Player,
                OriginPosition = session.PlayerState.Position,
                TargetPosition = session.PlayerState.Position,
                HitTargetCount = 1,
                ChainDepth = 0
            });
        }

        private void HandleAnyEnemyDamaged(V4EnemyActor enemy, float dmg, bool isCrit, bool isWeak)
        {
            if (session == null) return;
            session.BuildState.RegisterCombatHit(session.PlayerState);
            if (OnComboHit != null)
            {
                string lbl = isWeak ? "WEAK // 相克 ×1.6!" : (isCrit ? "CRITICAL // 会心!" : null);
                OnComboHit(session.BuildState.ComboCount, isCrit, isWeak, lbl);
            }
        }

        private void HandleProjectileShieldGranted(float amount)
        {
            if (session == null) return;
            session.PlayerState.CurrentShield = Mathf.Min(
                session.BuildState.ComputeEffectiveMaxShield(session.PlayerState),
                session.PlayerState.CurrentShield + amount);
        }

        private void HandlePlayerShieldAbsorbed(float absorbed)
        {
            if (session == null) return;
            DispatchEventAndExecute(new V4CombatEvent
            {
                Kind = V4TriggerEventKind.OnShieldAbsorb,
                Timestamp = Time.time,
                SourceActorId = session.PlayerState.PlayerActorId,
                TargetActorId = session.PlayerState.PlayerActorId,
                SubjectTeam = V4ActorTeam.Player,
                OriginPosition = session.PlayerState.Position,
                TargetPosition = session.PlayerState.Position,
                Value = absorbed,
                HitTargetCount = 1,
                ChainDepth = 0
            });
        }

        private void HandleEnemyDied(V4EnemyActor enemy, bool canTriggerDeathEvent)
        {
            if (enemy == null || session == null) return;
            if (!string.IsNullOrEmpty(enemy.CampId))
            {
                if (!string.IsNullOrEmpty(activeAltarCampId) && enemy.CampId == activeAltarCampId)
                {
                    altarChallengeRemaining = Mathf.Max(0, altarChallengeRemaining - 1);
                    if (altarChallengeRemaining == 0 && activeAltarChallengePoi != null)
                    {
                        activeAltarChallengePoi.IsCompleted = true;
                        V4RegionRuntimeState regAltar = session.RingPlanner.GetRegionState(activeAltarChallengePoi.RegionId);
                        if (regAltar != null) regAltar.AltarCompleted = true;
                        worldBuilder.SyncShopAndAltarVisuals(session);
                        string altarRegionId = activeAltarChallengePoi.RegionId;
                        string altarTitle = activeAltarChallengePoi.Label + " 试炼通过 — 3 选 1 自定义法则";
                        string altarLabel = activeAltarChallengePoi.Label;
                        activeAltarChallengePoi = null;
                        activeAltarCampId = null;

                        // 《未竟之页》：二稿之后通过元素祭坛自动取回该区古词并改写残忆！
                        V4AncientWordDef unlockedWord = Meta.TryUnlockWordForRegion(altarRegionId);
                        if (unlockedWord != null)
                        {
                            SaveMeta();
                            EmitCutIn("ANCIENT WORD " + Meta.UnlockedWordCount + "/6 // 古词归名",
                                "「" + unlockedWord.Word + "」", unlockedWord.AltarName, unlockedWord.Word.Substring(0, 1), unlockedWord.Word.Substring(0, 1), "gold");
                            SayNavi("古字浮雕亮了！取回「" + unlockedWord.Word + "」，终页残忆又改回一行！");
                        }

                        OpenLawOffer(altarTitle, altarLabel, session.CurrentDay >= 2);
                    }
                }
                else
                {
                    worldBuilder.NotifyCampEnemyKilled(enemy.CampId, Time.time);
                }
            }

            int xp = enemy.Tier == V4EnemyTier.Normal ? 14 : (enemy.Tier == V4EnemyTier.Elite ? 45 : 120);
            int gold = enemy.Tier == V4EnemyTier.Normal ? 12 : (enemy.Tier == V4EnemyTier.Elite ? 50 : 120);
            session.RecordKill(xp, gold);
            if (session.Engine.Leveling.Level > lastKnownPlayerLevel)
            {
                int newLv = session.Engine.Leveling.Level;
                for (int lv = lastKnownPlayerLevel + 1; lv <= newLv; lv++)
                {
                    pendingBoonLevels.Enqueue(lv);
                }
                lastKnownPlayerLevel = newLv;
                TryPopPendingBoonOffer();
            }

            // 掉落物生成
            V4RegionRuntimeState region = session.RingPlanner.GetRegionState(enemy.RegionId) ?? session.GetSafeSpawnRegion();
            if (enemy.Tier == V4EnemyTier.Normal && region != null)
            {
                SpawnWorldDrops(session.DropTable.RollNormalEnemyLoot(region.Def, lootRng), enemy.transform.position);
            }
            else if (enemy.Tier == V4EnemyTier.Elite && region != null)
            {
                SpawnWorldDrops(session.DropTable.RollEliteLoot(region.Def, lootRng), enemy.transform.position);
                if (lootRng.NextDouble() < 0.38)
                {
                    V4RelicDef rel = session.BuildState.RollUnownedRelic(lootRng);
                    if (rel != null && session.BuildState.GrantRelic(rel.Id, session.PlayerState))
                    {
                        if (rel.Id == "R_OATH_SEAL") session.Engine.SetOathSealRelicActive(true);
                        EmitRelicCutIn(rel, enemy.DisplayName);
                    }
                }
                if (lootRng.NextDouble() < 0.38)
                {
                    V4WeaponModDef wm = session.BuildState.RollUnownedWeaponMod(lootRng);
                    if (wm != null && session.BuildState.GrantWeaponMod(wm.Id)) EmitWeaponModCutIn(wm, enemy.DisplayName);
                }
                ShowToast("击败生态精英！掉落区域绑定词组（走近按 E 拾取）", 2.6f);
            }
            else if (enemy.Tier == V4EnemyTier.NightBoss)
            {
                activeBossActor = null;
                SpawnWorldDrops(session.DropTable.RollNightBossGuaranteedLoot(session.CurrentDay, lootRng), enemy.transform.position);
                V4RelicDef bRel = session.BuildState.RollUnownedRelic(lootRng);
                if (bRel != null && session.BuildState.GrantRelic(bRel.Id, session.PlayerState))
                {
                    if (bRel.Id == "R_OATH_SEAL") session.Engine.SetOathSealRelicActive(true);
                    EmitRelicCutIn(bRel, "夜审战利品");
                }
                V4WeaponModDef bMod = session.BuildState.RollUnownedWeaponMod(lootRng);
                if (bMod != null && session.BuildState.GrantWeaponMod(bMod.Id)) EmitWeaponModCutIn(bMod, "夜审领悟");
                OpenLawOffer("夜 Boss 传说恩赐（3 选 1 法则）", "Night " + session.CurrentDay + " Boss", true);
                session.NotifyNightBossDefeated();
                pendingAutoCheckpointAfterLawOffer = true;
            }
            else if (enemy.Tier == V4EnemyTier.FinalBoss)
            {
                bool wasLorn = enemy.IsHeroLorn;
                activeBossActor = null;
                if (wasLorn)
                {
                    FinishLornTrial(true);
                }
                else
                {
                    string scriptKey = Meta.RecordFinalDraftClear();
                    SaveMeta();
                    session.NotifyFinalBossDefeated();
                    ClearAutoCheckpoint();
                    ActiveStoryScript = V4UnfinishedPageMeta.GetStoryScript(scriptKey);
                    ActiveStoryReturnsToTitle = true;
                    RefreshTimeScale();
                }
            }

            if (canTriggerDeathEvent && executeCommandsDepth < MaxExecuteCommandsDepth)
            {
                List<V4ExecutionCommand> buf = RentCommandBuffer();
                try
                {
                    V4CombatEvent killEvt = new V4CombatEvent
                    {
                        Kind = V4TriggerEventKind.OnKill,
                        Timestamp = Time.time,
                        SourceActorId = session.PlayerState.PlayerActorId,
                        TargetActorId = enemy.ActorId,
                        SubjectTeam = V4ActorTeam.Enemy,
                        OriginPosition = session.PlayerState.Position,
                        TargetPosition = new Vec3(enemy.transform.position.x, 0f, enemy.transform.position.z),
                        TargetBiomeElement = enemy.BiomeElement,
                        TargetPreStatusElement = enemy.PreStatusElement,
                        HitTargetCount = 1,
                        ChainDepth = 0
                    };
                    session.Engine.ProcessEvent(killEvt, session.PlayerState, buf);

                    killEvt.Kind = V4TriggerEventKind.OnUnitDeath;
                    session.Engine.ProcessEvent(killEvt, session.PlayerState, buf);
                    ExecuteCommands(buf);
                }
                finally
                {
                    ReturnCommandBuffer(buf);
                }
            }
        }

        private void HandleSummonDied(V4SummonActor summon, bool emitDeathEvent)
        {
            if (summon == null || session == null) return;
            session.Engine.SafetyGuard.NotifySummonDespawned(summon.SourceCarrierId, 1);

            // 秘宝「千纸鹤谱」：纸偶/分身消散或殉爆时射出 2 道追踪墨羽
            if (combatPool != null && session.BuildState.HasRelic("R_PAPER_ORIGAMI"))
            {
                Vector3 origin = summon.transform.position + Vector3.up * 0.45f;
                V4EnemyActor nt = combatPool.FindNearestEnemy(origin, 14f);
                Vector3 baseDir = nt != null ? (nt.transform.position - origin) : (player != null ? player.AimDirection : Vector3.forward);
                baseDir.y = 0f;
                if (baseDir.sqrMagnitude < 0.001f) baseDir = Vector3.forward;
                float baseYaw = Mathf.Atan2(baseDir.x, baseDir.z) * Mathf.Rad2Deg;
                for (int f = 0; f < 2; f++)
                {
                    float rad = (baseYaw + (f == 0 ? -18f : 18f)) * Mathf.Deg2Rad;
                    V4ProjectileActor feather = combatPool.SpawnProjectile(true, origin, new Vector3(Mathf.Sin(rad), 0f, Mathf.Cos(rad)),
                        15f, 12f, 18f, 0.34f, 0, V4Element.Wind, new Color(0.95f, 0.92f, 0.80f, 1f), session.PlayerState.PlayerActorId);
                    if (feather != null) feather.ConfigureExtra(homing: true);
                }
            }

            if (emitDeathEvent)
            {
                DispatchEventAndExecute(new V4CombatEvent
                {
                    Kind = V4TriggerEventKind.OnUnitDeath,
                    Timestamp = Time.time,
                    SourceActorId = summon.ActorId,
                    TargetActorId = summon.ActorId,
                    SubjectTeam = V4ActorTeam.Ally,
                    OriginPosition = session.PlayerState.Position,
                    TargetPosition = new Vec3(summon.transform.position.x, 0f, summon.transform.position.z),
                    HitTargetCount = 1,
                    ChainDepth = 0
                });
            }
        }

        private void HandleSummonDamaged(V4SummonActor summon, float damage, int sourceActorId)
        {
            if (summon == null || session == null) return;
            DispatchEventAndExecute(new V4CombatEvent
            {
                Kind = V4TriggerEventKind.OnHurt,
                Timestamp = Time.time,
                SourceActorId = sourceActorId,
                TargetActorId = summon.ActorId,
                SubjectTeam = V4ActorTeam.Ally,
                OriginPosition = session.PlayerState.Position,
                TargetPosition = new Vec3(summon.transform.position.x, 0f, summon.transform.position.z),
                Value = damage,
                HitTargetCount = 1,
                ChainDepth = 0
            });
        }

        private void HandleElementReactionTriggered(V4EnemyActor enemy, V4Element hitElement)
        {
            if (enemy == null || session == null) return;
            if (!session.Engine.SafetyGuard.TryAllowElementReaction(enemy.ActorId, Time.time)) return;

            AnimatedShaderVfx.SpawnShockwave(enemy.transform.position, 2.2f, GetElementColor(hitElement), 0.22f);
            if (session.BuildState.HasRelic("R_CRIMSON_INKSTONE"))
            {
                session.PlayerState.CurrentStamina = Mathf.Min(session.PlayerState.MaxStamina, session.PlayerState.CurrentStamina + 10f);
                session.PlayerState.CurrentShield = Mathf.Min(session.BuildState.ComputeEffectiveMaxShield(session.PlayerState), session.PlayerState.CurrentShield + 8f);
            }
            DispatchEventAndExecute(new V4CombatEvent
            {
                Kind = V4TriggerEventKind.OnElementReaction,
                Timestamp = Time.time,
                SourceActorId = session.PlayerState.PlayerActorId,
                TargetActorId = enemy.ActorId,
                SubjectTeam = V4ActorTeam.Enemy,
                OriginPosition = session.PlayerState.Position,
                TargetPosition = new Vec3(enemy.transform.position.x, 0f, enemy.transform.position.z),
                TargetBiomeElement = enemy.BiomeElement,
                TargetPreStatusElement = hitElement,
                HitTargetCount = 1,
                ChainDepth = 0
            });
        }

        private void HandlePlayerDamagedByEnemy(float rawDamage, int sourceActorId, bool isShatter)
        {
            if (player == null || session == null) return;
            V4RunBuildState bs = session.BuildState;

            // 回字墨镜主动格挡反打 (E_MIRROR_WARD)
            if (!isShatter && Time.time < bs.MirrorWardUntil && bs.MirrorWardCharges > 0)
            {
                bs.MirrorWardCharges--;
                session.PlayerState.CurrentShield = Mathf.Min(bs.ComputeEffectiveMaxShield(session.PlayerState), session.PlayerState.CurrentShield + 18f);
                AnimatedShaderVfx.SpawnShockwave(player.transform.position, 2.8f, new Color(0.25f, 0.85f, 1f, 1f), 0.24f);
                V4EnemyActor nt = combatPool.FindNearestEnemy(player.transform.position, 16f);
                Vector3 baseDir = nt != null ? (nt.transform.position - player.transform.position) : player.AimDirection;
                float baseYaw = Mathf.Atan2(baseDir.x, baseDir.z) * Mathf.Rad2Deg;
                for (int k = -1; k <= 1; k++)
                {
                    float r = (baseYaw + k * 16f) * Mathf.Deg2Rad;
                    V4ProjectileActor pr = combatPool.SpawnProjectile(true, player.transform.position + Vector3.up * 0.55f, new Vector3(Mathf.Sin(r), 0f, Mathf.Cos(r)), 16f, 14f, Mathf.Max(26f, rawDamage * 1.8f), 0.45f, 0, V4Element.Ice, new Color(0.25f, 0.88f, 1f), session.PlayerState.PlayerActorId);
                    if (pr != null) pr.ConfigureExtra(homing: true);
                }
                DispatchPlayerDodge();
                return;
            }

            // 秘宝「回文铜镜」每 8s 自动格挡 1 次伤害转护盾
            if (!isShatter && bs.HasRelic("R_MIRROR_CHARM") && bs.MirrorCharmCooldown <= 0f)
            {
                bs.MirrorCharmCooldown = 8.0f;
                session.PlayerState.CurrentShield = Mathf.Min(bs.ComputeEffectiveMaxShield(session.PlayerState), session.PlayerState.CurrentShield + 24f);
                AnimatedShaderVfx.SpawnShockwave(player.transform.position, 2.4f, new Color(0.25f, 0.85f, 1f, 1f), 0.22f);
                DispatchPlayerDodge();
                return;
            }

            // 防御强化赐福减伤（上限 50%）
            float dmgRed = bs.ComputeEffectiveDamageReduction();
            if (dmgRed > 0f)
            {
                rawDamage *= (1f - dmgRed);
            }

            // 秘宝「铜铸镇纸」站定时 18% 减伤
            if (bs.HasRelic("R_BRASS_WEIGHT") && player.IsStandingStill)
            {
                rawDamage *= 0.82f;
            }

            // 洛恩试炼：点到为止单次伤害上限
            if (IsInLornTrial && activeBossActor.LornState != null)
            {
                rawDamage = Mathf.Min(rawDamage, activeBossActor.LornState.PlayerSingleHitCap);
            }

            bool dodgedByInvuln;
            float applied = player.ApplyIncomingEnemyDamage(rawDamage, Time.time, isShatter, out dodgedByInvuln);
            if (dodgedByInvuln)
            {
                DispatchPlayerDodge();
                return;
            }

            if (applied > 0f)
            {
                if (OnPlayerHurtVisual != null) OnPlayerHurtVisual();
                CheckPlayerDeathOrRevive();
                if (player.IsAlive && executeCommandsDepth < MaxExecuteCommandsDepth)
                {
                    List<V4ExecutionCommand> buf = RentCommandBuffer();
                    try
                    {
                        V4CombatEvent hurtEvt = new V4CombatEvent
                        {
                            Kind = V4TriggerEventKind.OnHurt,
                            Timestamp = Time.time,
                            SourceActorId = sourceActorId,
                            TargetActorId = session.PlayerState.PlayerActorId,
                            SubjectTeam = V4ActorTeam.Player,
                            OriginPosition = session.PlayerState.Position,
                            TargetPosition = session.PlayerState.Position,
                            Value = applied,
                            HitTargetCount = 1,
                            ChainDepth = 0
                        };
                        session.Engine.ProcessEvent(hurtEvt, session.PlayerState, buf);
                        hurtEvt.Kind = V4TriggerEventKind.OnHpLoss;
                        session.Engine.ProcessEvent(hurtEvt, session.PlayerState, buf);
                        ExecuteCommands(buf);
                    }
                    finally
                    {
                        ReturnCommandBuffer(buf);
                    }
                }
            }
        }

        private void HandlePlayerHitByBossShatter(float damage, int sourceActorId)
        {
            ShowToast("警告！命中终局 Boss 破妄重击：无敌被击碎（2s 内无法获无敌）！", 2.5f);
            HandlePlayerDamagedByEnemy(damage, sourceActorId, true);
        }

        private void ExecuteCommands(List<V4ExecutionCommand> cmds)
        {
            if (combatPool == null || player == null || cmds == null || cmds.Count == 0) return;
            if (executeCommandsDepth >= MaxExecuteCommandsDepth) return;
            executeCommandsDepth++;
            try
            {
                for (int i = 0; i < cmds.Count; i++)
                {
                    V4ExecutionCommand c = cmds[i];
                    Vector3 aimDir = player.AimDirection;

                    switch (c.Kind)
                    {
                        case V4CommandKind.SpawnProjectile:
                        {
                            bool cmdCrit;
                            float dmg = ApplyCommandCrit(c.PrimaryValue, c.OverclockCrit, out cmdCrit);
                            V4EnemyActor nearest = combatPool.FindNearestEnemy(player.transform.position, 14f);
                            Vector3 dir = nearest != null ? (nearest.transform.position - player.transform.position) : aimDir;
                            if (c.ProjRing8)
                            {
                                for (int k = 0; k < 8; k++)
                                {
                                    float rad = k * 45f * Mathf.Deg2Rad;
                                    V4ProjectileActor pr = combatPool.SpawnProjectile(true, player.transform.position + Vector3.up * 0.55f, new Vector3(Mathf.Sin(rad), 0f, Mathf.Cos(rad)), 15f, 13f, dmg, 0.36f, 1, c.Element, GetElementColor(c.Element), session.PlayerState.PlayerActorId, false, cmdCrit);
                                    if (pr != null) pr.ConfigureExtra(homing: c.ProjHoming, leech: c.VampLeechRatio);
                                }
                            }
                            else
                            {
                                V4ProjectileActor pr = combatPool.SpawnProjectile(true, player.transform.position + Vector3.up * 0.55f, dir, 15f, 13f, dmg, 0.36f, 1, c.Element, GetElementColor(c.Element), session.PlayerState.PlayerActorId, false, cmdCrit);
                                if (pr != null) pr.ConfigureExtra(homing: c.ProjHoming, leech: c.VampLeechRatio);
                            }
                            break;
                        }
                        case V4CommandKind.SpawnSplitVolley:
                        {
                            bool cmdCrit;
                            float dmg = ApplyCommandCrit(c.PrimaryValue, c.OverclockCrit, out cmdCrit);
                            int count = c.ProjRing8 ? 8 : Mathf.Clamp(Mathf.RoundToInt(c.SecondaryValue), 3, 7);
                            float baseYaw = Mathf.Atan2(aimDir.x, aimDir.z) * Mathf.Rad2Deg;
                            for (int k = 0; k < count; k++)
                            {
                                float rad = c.ProjRing8 ? (k * 45f * Mathf.Deg2Rad) : ((baseYaw - 26f + (52f / Mathf.Max(1, count - 1)) * k) * Mathf.Deg2Rad);
                                Vector3 d = new Vector3(Mathf.Sin(rad), 0f, Mathf.Cos(rad));
                                V4ProjectileActor pr = combatPool.SpawnProjectile(true, player.transform.position + Vector3.up * 0.55f, d, 14f, 11f, dmg, 0.30f, 0, c.Element, GetElementColor(c.Element), session.PlayerState.PlayerActorId, false, cmdCrit);
                                if (pr != null) pr.ConfigureExtra(homing: c.ProjHoming, leech: c.VampLeechRatio);
                            }
                            break;
                        }
                        case V4CommandKind.SpawnDecoyClone:
                        {
                            int allow, ov, def;
                            session.Engine.SafetyGuard.AllocateSummonQuota(c.CarrierInstanceId, 1, Time.time, out allow, out ov, out def);
                            if (allow > 0)
                            {
                                combatPool.SpawnSummon(c.CarrierInstanceId, player.transform.position, c.SecondaryValue, c.PrimaryValue, GetSummonMaxHp(), true, c.PrimaryValue, 3.6f, c.Element);
                            }
                            else if (ov > 0)
                            {
                                AnimatedShaderVfx.SpawnShockwave(player.transform.position, 3.0f, new Color(0.68f, 0.42f, 1f, 1f), 0.24f);
                                int ovHits = combatPool.ApplyAoeDamageToEnemies(player.transform.position, 3.0f, 14f * ov, c.Element, 0f, false);
                                if (ovHits > 0 && c.VampLeechRatio > 0f) HandleVampLeech(14f * ov * c.VampLeechRatio * ovHits);
                            }
                            break;
                        }
                        case V4CommandKind.SpawnGoldRain:
                        {
                            bool cmdCrit;
                            float dmg = ApplyCommandCrit(c.PrimaryValue, c.OverclockCrit, out cmdCrit);
                            int count = c.ProjRing8 ? 8 : Mathf.Clamp(Mathf.RoundToInt(c.SecondaryValue), 4, 8);
                            float baseYaw = Mathf.Atan2(aimDir.x, aimDir.z) * Mathf.Rad2Deg;
                            for (int k = 0; k < count; k++)
                            {
                                float rad = c.ProjRing8 ? (k * 45f * Mathf.Deg2Rad) : ((baseYaw - 24f + (48f / Mathf.Max(1, count - 1)) * k) * Mathf.Deg2Rad);
                                V4ProjectileActor pr = combatPool.SpawnProjectile(true, player.transform.position + Vector3.up * 0.55f, new Vector3(Mathf.Sin(rad), 0f, Mathf.Cos(rad)), 16.5f, 12f, dmg, 0.36f, 0, c.Element, new Color(1f, 0.84f, 0.28f), session.PlayerState.PlayerActorId, false, cmdCrit);
                                if (pr != null) pr.ConfigureExtra(homing: c.ProjHoming, leech: c.VampLeechRatio);
                            }
                            break;
                        }
                        case V4CommandKind.SpawnChainSaw:
                        {
                            bool cmdCrit;
                            float dmg = ApplyCommandCrit(c.PrimaryValue, c.OverclockCrit, out cmdCrit);
                            if (c.ProjRing8)
                            {
                                for (int k = 0; k < 8; k++)
                                {
                                    float rad = k * 45f * Mathf.Deg2Rad;
                                    V4ProjectileActor pr = combatPool.SpawnProjectile(true, player.transform.position + Vector3.up * 0.55f, new Vector3(Mathf.Sin(rad), 0f, Mathf.Cos(rad)), 6.8f, 15f, dmg, 0.88f, 99, c.Element, GetElementColor(c.Element), session.PlayerState.PlayerActorId, false, cmdCrit);
                                    if (pr != null) pr.ConfigureExtra(homing: c.ProjHoming, saw: true, leech: c.VampLeechRatio);
                                }
                            }
                            else
                            {
                                V4EnemyActor nt = combatPool.FindNearestEnemy(player.transform.position, 15f);
                                Vector3 d = nt != null ? (nt.transform.position - player.transform.position) : aimDir;
                                V4ProjectileActor pr = combatPool.SpawnProjectile(true, player.transform.position + Vector3.up * 0.55f, d, 6.8f, 15f, dmg, 0.88f, 99, c.Element, GetElementColor(c.Element), session.PlayerState.PlayerActorId, false, cmdCrit);
                                if (pr != null) pr.ConfigureExtra(homing: c.ProjHoming, saw: true, leech: c.VampLeechRatio);
                            }
                            break;
                        }
                        case V4CommandKind.ApplyEchoMark:
                        {
                            bool cmdCrit;
                            float dmg = ApplyCommandCrit(c.PrimaryValue, c.OverclockCrit, out cmdCrit);
                            Vector3 markOrigin = new Vector3(c.Position.X, 0f, c.Position.Z);
                            if (c.ProjRing8)
                            {
                                HashSet<int> marked = new HashSet<int>();
                                for (int m = 0; m < 5; m++)
                                {
                                    V4EnemyActor nt = combatPool.FindEnemyInRadius(markOrigin, 11f, marked);
                                    if (nt == null) break;
                                    marked.Add(nt.ActorId);
                                    nt.ApplyEchoMark(c.SecondaryValue, c.Element);
                                    nt.TakeDamage(dmg, c.Element, cmdCrit, true);
                                    if (c.VampLeechRatio > 0f) HandleVampLeech(dmg * c.VampLeechRatio);
                                }
                            }
                            else
                            {
                                V4EnemyActor nt = combatPool.FindNearestEnemy(markOrigin, 14f);
                                if (nt != null)
                                {
                                    nt.ApplyEchoMark(c.SecondaryValue, c.Element);
                                    nt.TakeDamage(dmg, c.Element, cmdCrit, true);
                                    if (c.VampLeechRatio > 0f) HandleVampLeech(dmg * c.VampLeechRatio);
                                }
                            }
                            break;
                        }
                        case V4CommandKind.ActivateMirrorWard:
                        {
                            session.BuildState.MirrorWardUntil = Mathf.Max(session.BuildState.MirrorWardUntil, Time.time + c.SecondaryValue);
                            session.BuildState.MirrorWardCharges = Mathf.Min(2, session.BuildState.MirrorWardCharges + 1);
                            session.PlayerState.CurrentShield = Mathf.Min(session.BuildState.ComputeEffectiveMaxShield(session.PlayerState), session.PlayerState.CurrentShield + 14f);
                            AnimatedShaderVfx.SpawnShockwave(player.transform.position, 2.4f, new Color(0.25f, 0.85f, 1f, 1f), 0.25f);
                            break;
                        }
                        case V4CommandKind.SpawnSummon:
                        {
                            int count = Mathf.RoundToInt(c.PrimaryValue);
                            float summonHp = GetSummonMaxHp();
                            for (int k = 0; k < count; k++)
                            {
                                Vector2 r = UnityEngine.Random.insideUnitCircle * 1.6f;
                                combatPool.SpawnSummon(c.CarrierInstanceId, new Vector3(c.Position.X + r.x, 0f, c.Position.Z + r.y), c.MinionLifetime, c.SecondaryValue, summonHp);
                            }

                            for (int d = 0; d < c.DeferredSummonCount && deferredSummonQueue.Count < V4SafetyGuard.MaxSummonQueueBacklog; d++)
                            {
                                deferredSummonQueue.Enqueue(new DeferredSummonRequest
                                {
                                    CarrierInstanceId = c.CarrierInstanceId,
                                    Position = new Vector3(c.Position.X, 0f, c.Position.Z),
                                    Lifetime = c.MinionLifetime,
                                    Damage = c.SecondaryValue
                                });
                            }
                            break;
                        }
                        case V4CommandKind.OverflowSoulShockwave:
                        {
                            bool cmdCrit;
                            float dmg = ApplyCommandCrit(c.PrimaryValue, c.OverclockCrit, out cmdCrit);
                            Vector3 ovCenter = new Vector3(c.Position.X, 0f, c.Position.Z);
                            AnimatedShaderVfx.SpawnShockwave(ovCenter, c.SecondaryValue, new Color(0.68f, 0.42f, 1f, 1f), 0.24f);
                            int ovHits = combatPool.ApplyAoeDamageToEnemies(ovCenter, c.SecondaryValue, dmg, c.Element, 0f, false);
                            if (ovHits > 0 && c.VampLeechRatio > 0f) HandleVampLeech(dmg * c.VampLeechRatio * ovHits);
                            break;
                        }
                        case V4CommandKind.RollWithInvuln:
                            player.ExecuteRollDisplacement(new Vector3(c.Direction.X, 0f, c.Direction.Z), c.PrimaryValue, c.InvulnGranted);
                            break;
                        case V4CommandKind.BlinkDisplacement:
                            player.ExecuteBlinkDisplacement(new Vector3(c.Direction.X, 0f, c.Direction.Z), c.PrimaryValue);
                            break;
                        case V4CommandKind.AoeControlDamage:
                        {
                            bool cmdCrit;
                            float dmg = ApplyCommandCrit(c.PrimaryValue, c.OverclockCrit, out cmdCrit);
                            Vector3 ctrlCenter = new Vector3(c.Position.X, 0f, c.Position.Z);
                            AnimatedShaderVfx.SpawnShockwave(ctrlCenter, 3.0f, GetElementColor(c.Element), 0.28f);
                            int ctrlHits = combatPool.ApplyAoeDamageToEnemies(ctrlCenter, 3.0f, dmg, c.Element, c.SecondaryValue, true);
                            if (ctrlHits > 0 && c.VampLeechRatio > 0f) HandleVampLeech(dmg * c.VampLeechRatio * ctrlHits);
                            break;
                        }
                        case V4CommandKind.AoeNovaDamage:
                        {
                            bool cmdCrit;
                            float dmg = ApplyCommandCrit(c.PrimaryValue, c.OverclockCrit, out cmdCrit);
                            Vector3 novaCenter = new Vector3(c.Position.X, 0f, c.Position.Z);
                            if (c.EffectId == "E_CHAIN_LIGHTNING")
                            {
                                int jumps = Mathf.Clamp(Mathf.RoundToInt(c.SecondaryValue), 2, 7);
                                HashSet<int> chained = new HashSet<int>();
                                Vector3 cursor = novaCenter;
                                int chainHits = 0;
                                for (int j = 0; j < jumps; j++)
                                {
                                    V4EnemyActor target = combatPool.FindEnemyInRadius(cursor, 7.5f, chained);
                                    if (target == null) break;
                                    chained.Add(target.ActorId);
                                    cursor = target.transform.position;
                                    AnimatedShaderVfx.SpawnShockwave(cursor, 2.0f, GetElementColor(c.Element), 0.22f);
                                    target.TakeDamage(dmg, c.Element, cmdCrit, true);
                                    chainHits++;
                                }
                                if (chainHits > 0 && c.VampLeechRatio > 0f) HandleVampLeech(dmg * c.VampLeechRatio * chainHits);
                            }
                            else
                            {
                                AnimatedShaderVfx.SpawnShockwave(novaCenter, c.SecondaryValue, GetElementColor(c.Element), 0.26f);
                                int novaHits = combatPool.ApplyAoeDamageToEnemies(novaCenter, c.SecondaryValue, dmg, c.Element, 0f, true);
                                if (novaHits > 0 && c.VampLeechRatio > 0f) HandleVampLeech(dmg * c.VampLeechRatio * novaHits);
                            }
                            break;
                        }
                        case V4CommandKind.DetonateSummons:
                        {
                            bool cmdCrit;
                            float dmg = ApplyCommandCrit(c.PrimaryValue, c.OverclockCrit, out cmdCrit);
                            int detCount = Mathf.Min(V4SafetyGuard.MaxDetonateSummonsPerCast, combatPool.ActiveSummons.Count);
                            combatPool.DetonateAllSummons(dmg, c.SecondaryValue, c.Element);
                            if (detCount > 0 && c.VampLeechRatio > 0f) HandleVampLeech(dmg * c.VampLeechRatio * detCount);
                            break;
                        }
                        case V4CommandKind.ApplySelfDebuff:
                            player.ApplySelfDebuff(c.DebuffCostType, c.PrimaryValue, c.SecondaryValue);
                            break;
                        case V4CommandKind.GrantShieldAndStamina:
                            AnimatedShaderVfx.SpawnShockwave(player.transform.position, 2.0f, new Color(0.42f, 0.86f, 1f, 1f), 0.24f);
                            break;
                        case V4CommandKind.LifestealSlash:
                        {
                            bool cmdCrit;
                            float dmg = ApplyCommandCrit(c.PrimaryValue, c.OverclockCrit, out cmdCrit);
                            AnimatedShaderVfx.SpawnSlashArc(player.transform.position + Vector3.up * 0.5f, aimDir, 3.2f, new Color(1f, 0.28f, 0.22f, 1f), 0.18f);
                            int slashHits = combatPool.ApplyAoeDamageToEnemies(player.transform.position + aimDir * 1.6f, 2.8f, dmg, c.Element, 0f, true);
                            if (slashHits > 0 && c.VampLeechRatio > 0f) HandleVampLeech(dmg * c.VampLeechRatio * slashHits);
                            break;
                        }
                        case V4CommandKind.SacrificeOneSummon:
                            if (combatPool.ActiveSummons.Count > 0)
                            {
                                combatPool.ActiveSummons[0].Die(true);
                            }
                            break;
                    }
                }
            }
            finally
            {
                executeCommandsDepth = Mathf.Max(0, executeCommandsDepth - 1);
            }
        }

        private List<V4ExecutionCommand> RentCommandBuffer()
        {
            List<V4ExecutionCommand> buf = commandBufferPool.Count > 0
                ? commandBufferPool.Pop()
                : new List<V4ExecutionCommand>(32);
            buf.Clear();
            return buf;
        }

        private void ReturnCommandBuffer(List<V4ExecutionCommand> buf)
        {
            if (buf == null) return;
            buf.Clear();
            commandBufferPool.Push(buf);
        }

        private void DispatchEventAndExecute(V4CombatEvent evt)
        {
            if (session == null || executeCommandsDepth >= MaxExecuteCommandsDepth) return;
            List<V4ExecutionCommand> buf = RentCommandBuffer();
            try
            {
                session.Engine.ProcessEvent(evt, session.PlayerState, buf);
                ExecuteCommands(buf);
            }
            finally
            {
                ReturnCommandBuffer(buf);
            }
        }

        private void UpdatePoisonDamage(float dt)
        {
            if (player == null || !player.IsAlive || (session.ShrinkStage <= 0 && session.Phase != V4DayPhase.RingShrink)) return;
            if (!session.RingPlanner.IsPositionInPoison(session.PlayerState.Position))
            {
                poisonTickTimer = 0f;
                return;
            }

            poisonTickTimer += dt;
            if (poisonTickTimer >= 0.5f)
            {
                poisonTickTimer -= 0.5f;
                float dmg = session.GetCurrentPoisonDpsPerSecond() * 0.5f;
                float applied = player.ApplyPoisonDamage(dmg);
                if (applied > 0f)
                {
                    CheckPlayerDeathOrRevive();
                    if (player.IsAlive)
                    {
                        DispatchEventAndExecute(new V4CombatEvent
                        {
                            Kind = V4TriggerEventKind.OnHpLoss,
                            Timestamp = Time.time,
                            SourceActorId = 0,
                            TargetActorId = session.PlayerState.PlayerActorId,
                            SubjectTeam = V4ActorTeam.Player,
                            OriginPosition = session.PlayerState.Position,
                            TargetPosition = session.PlayerState.Position,
                            Value = applied,
                            IsSelfInflictedOrDot = true,
                            ChainDepth = 0
                        });
                    }
                }
            }
        }

        private void UpdateNearbyInteraction()
        {
            NearbyInteractPrompt = null;
            if (player == null || combatPool == null) return;
            Vector3 pPos = player.transform.position;

            // 1. 优先检测地上掉落物
            V4LootPickupActor nearestLoot = null;
            float bestSqr = 2.6f * 2.6f;
            for (int i = 0; i < combatPool.WorldLoot.Count; i++)
            {
                V4LootPickupActor loot = combatPool.WorldLoot[i];
                if (loot == null) continue;
                Vector3 d = loot.transform.position - pPos;
                float sqr = d.x * d.x + d.z * d.z;
                if (sqr < bestSqr)
                {
                    bestSqr = sqr;
                    nearestLoot = loot;
                }
            }

            if (nearestLoot != null)
            {
                NearbyInteractPrompt = "[E] 拾取 " + nearestLoot.DisplayLabel;
                if (Input.GetKeyDown(KeyCode.E))
                {
                    TryPickupLoot(nearestLoot);
                }
                return;
            }

            // 2. 检测商店与法则祭坛 POI
            IReadOnlyList<V4PointOfInterest> pois = session.Pois;
            for (int i = 0; i < pois.Count; i++)
            {
                V4PointOfInterest poi = pois[i];
                if (poi.Kind != V4PoiKind.Shop && poi.Kind != V4PoiKind.LawAltar) continue;
                if (poi.Kind == V4PoiKind.LawAltar && poi.IsCompleted) continue;

                float dx = pPos.x - poi.Position.X;
                float dz = pPos.z - poi.Position.Z;
                if (dx * dx + dz * dz <= 3.2f * 3.2f)
                {
                    NearbyInteractPrompt = poi.Kind == V4PoiKind.Shop
                        ? "[E] 打开 " + poi.Label
                        : "[E] 激活 " + poi.Label + "（获取稀有/传说自定义法则）";

                    if (Input.GetKeyDown(KeyCode.E))
                    {
                        if (poi.Kind == V4PoiKind.Shop) OpenShop(poi.RegionId);
                        else ActivateLawAltar(poi);
                    }
                    return;
                }
            }
        }

        private void TryPickupLoot(V4LootPickupActor pickup)
        {
            V4LootDrop d = pickup.Drop;
            if (d.Kind == V4LootKind.Gold)
            {
                session.PlayerState.Gold += d.GoldAmount;
                combatPool.RemoveLootPickup(pickup);
                ShowToast("拾取 +" + d.GoldAmount + " 金币", 1.5f);
                return;
            }

            bool ok = false;
            V4BagEntry added;
            if (d.Kind == V4LootKind.SingleAffix) ok = session.Engine.Inventory.TryAddSingleAffix(configDb.GetAffix(d.ItemId), d.OriginTrace, out added);
            else if (d.Kind == V4LootKind.BoundPhrase) ok = session.Engine.Inventory.TryAddBoundPhrase(configDb.GetBoundPhrase(d.ItemId), configDb, d.OriginTrace, out added);
            else if (d.Kind == V4LootKind.Law) ok = session.Engine.Inventory.TryAddLaw(configDb.GetLaw(d.ItemId), d.OriginTrace, out added);
            else if (d.Kind == V4LootKind.Cleanser) ok = session.Engine.Inventory.TryAddCleanser(false, d.OriginTrace, out added);
            else if (d.Kind == V4LootKind.PureCleanser) ok = session.Engine.Inventory.TryAddCleanser(true, d.OriginTrace, out added);

            if (ok)
            {
                combatPool.RemoveLootPickup(pickup);
                ShowToast("收入背包：" + pickup.DisplayLabel, 2.0f);
                NotifyBuildChanged();
            }
            else
            {
                ShowToast("背包已满(12/12)！按 Tab 拆解多余词条换金币后再拾取", 2.5f);
            }
        }

        private void DrainDeferredSummonQueue()
        {
            if (deferredSummonQueue.Count == 0 || combatPool == null || session == null) return;
            int attempts = Mathf.Min(V4SafetyGuard.MaxSummonSpawnsPerFrame, deferredSummonQueue.Count);
            for (int i = 0; i < attempts; i++)
            {
                DeferredSummonRequest req = deferredSummonQueue.Dequeue();
                int allowedNow, overflow, deferred;
                session.Engine.SafetyGuard.AllocateSummonQuota(req.CarrierInstanceId, 1, Time.time, out allowedNow, out overflow, out deferred);
                if (allowedNow > 0)
                {
                    Vector2 r = UnityEngine.Random.insideUnitCircle * 1.6f;
                    combatPool.SpawnSummon(req.CarrierInstanceId, req.Position + new Vector3(r.x, 0f, r.y), req.Lifetime, req.Damage, GetSummonMaxHp());
                }
            }
        }

        private void OpenShop(string regionId)
        {
            V4RegionRuntimeState reg = session.RingPlanner.GetRegionState(regionId);
            if (reg == null) return;
            V4ActiveShopModal modal = new V4ActiveShopModal
            {
                RegionId = regionId,
                RegionName = reg.Def.Name
            };
            modal.Affixes.AddRange(session.DropTable.RollShopAffixes(reg.Def, 3, lootRng));

            // 商店仅上架核心技能载体图纸（武器在开局锁定不可更换）+ 1 件未拥有秘宝 + 1 种本武器专属器铭！
            List<V4CarrierDef> coreBps = new List<V4CarrierDef>(6);
            for (int i = 0; i < configDb.CarrierList.Count; i++)
            {
                if (configDb.CarrierList[i].CarrierType == V4CarrierType.CoreSkill) coreBps.Add(configDb.CarrierList[i]);
            }
            if (coreBps.Count > 0)
            {
                V4CarrierDef bp = coreBps[lootRng.Next(coreBps.Count)];
                modal.BlueprintOffer = bp;
                modal.BlueprintPrice = 110 + (int)bp.Rarity * 35;
                modal.BlueprintSold = false;
            }
            modal.RelicOffer = session.BuildState.RollUnownedRelic(lootRng);
            modal.RelicSold = false;
            modal.WeaponModOffer = session.BuildState.RollUnownedWeaponMod(lootRng);
            modal.WeaponModSold = false;

            ActiveShop = modal;
            IsWorkshopOpen = false;
            IsWorldMapOpen = false;
            IsCodexOpen = false;
            RefreshTimeScale();
        }

        private void ActivateLawAltar(V4PointOfInterest poi)
        {
            if (activeAltarChallengePoi != null)
            {
                ShowToast("请先击败当前祭坛试炼守卫（剩余 " + altarChallengeRemaining + "）！", 2.2f);
                return;
            }

            if (combatPool == null) return;
            activeAltarChallengePoi = poi;
            activeAltarCampId = "altar_challenge_" + poi.PoiId;
            altarChallengeRemaining = 4;

            V4RegionRuntimeState reg = session.RingPlanner.GetRegionState(poi.RegionId);
            V4Element elem = reg != null ? reg.Def.BiomeElement : V4Element.Fire;
            float scale = 1f + (session.CurrentDay - 1) * 0.5f;
            Vector3 center = new Vector3(poi.Position.X, 0f, poi.Position.Z);

            // 高危试炼：1 只祭坛精英守卫 + 3 只护卫，清完自动弹出稀有/传说自定义法则 3 选 1
            combatPool.SpawnEnemy(V4EnemyTier.Elite, poi.RegionId, activeAltarCampId, "法则祭坛守卫", "boss_floor_1", elem,
                210f * scale, 3.4f, 14f * scale, 2.2f, 1.2f, false, center + new Vector3(0f, 0f, 3.5f));
            combatPool.SpawnEnemy(V4EnemyTier.Normal, poi.RegionId, activeAltarCampId, "祭坛侍从", "enemy_melee", elem,
                60f * scale, 3.6f, 9f * scale, 1.5f, 1.1f, false, center + new Vector3(-3.5f, 0f, 1.5f));
            combatPool.SpawnEnemy(V4EnemyTier.Normal, poi.RegionId, activeAltarCampId, "祭坛侍从", "enemy_ranged", elem,
                50f * scale, 2.9f, 8f * scale, 7.5f, 1.55f, true, center + new Vector3(3.5f, 0f, 1.5f));
            combatPool.SpawnEnemy(V4EnemyTier.Normal, poi.RegionId, activeAltarCampId, "祭坛侍从", "enemy_melee", elem,
                60f * scale, 3.6f, 9f * scale, 1.5f, 1.1f, false, center + new Vector3(0f, 0f, -3.5f));

            AnimatedShaderVfx.SpawnShockwave(center, 5.5f, new Color(1f, 0.78f, 0.20f, 1f), 0.35f);
            ShowToast("法则祭坛高危试炼启动！击败 4 名守卫即可开启稀有/传说自定义法则 3 选 1！", 3.5f);
        }

        private void OpenLawOffer(string title, string source, bool preferLegendary)
        {
            V4PendingLawOffer offer = new V4PendingLawOffer
            {
                Title = title,
                SourceLabel = source
            };
            offer.Choices.AddRange(session.DropTable.RollLawChoices(3, preferLegendary, lootRng));
            PendingLawOffer = offer;
            IsWorkshopOpen = false;
            IsWorldMapOpen = false;
            IsCodexOpen = false;
            ActiveShop = null;
            RefreshTimeScale();
        }

        private void SpawnWorldDrops(List<V4LootDrop> drops, Vector3 center)
        {
            if (combatPool == null || drops == null) return;
            for (int i = 0; i < drops.Count; i++)
            {
                V4LootDrop d = drops[i];
                if (d.Kind == V4LootKind.Gold)
                {
                    session.PlayerState.Gold += d.GoldAmount;
                    continue;
                }

                string label = d.ItemId;
                Color col = Color.white;
                if (d.Kind == V4LootKind.SingleAffix) { label = configDb.GetAffix(d.ItemId).Name; col = new Color(0.45f, 0.85f, 1f); }
                else if (d.Kind == V4LootKind.BoundPhrase) { label = "[绑定]" + configDb.GetBoundPhrase(d.ItemId).Name; col = new Color(1f, 0.65f, 0.18f); }
                else if (d.Kind == V4LootKind.Law) { label = "[法则]" + configDb.GetLaw(d.ItemId).Name; col = new Color(0.95f, 0.32f, 1f); }
                else if (d.Kind == V4LootKind.Cleanser) { label = "清洗液"; col = new Color(0.25f, 1f, 0.78f); }
                else if (d.Kind == V4LootKind.PureCleanser) { label = "高纯清洗液"; col = new Color(0.30f, 1f, 0.95f); }

                Vector2 scatter = UnityEngine.Random.insideUnitCircle * 1.4f;
                combatPool.SpawnLootPickup(d, label, col, center + new Vector3(scatter.x, 0f, scatter.y));
            }
        }

        private void CheckPlayerDeathOrRevive()
        {
            if (session.PlayerState.CurrentHp > 0f) return;
            // 终页试炼·勇者洛恩：输了也计通关并进入真结局！
            if (IsInLornTrial)
            {
                session.PlayerState.CurrentHp = 1f;
                FinishLornTrial(false);
                return;
            }
            if (session.TryConsumeReviveToken())
            {
                if (combatPool != null) combatPool.ClearEnemyProjectiles();
                if (player != null) player.TriggerReviveFlash();
                EmitCutIn("REWIND PAGE // 回页签发动", "翻回第一页！", "弹幕已清空 · 补笔再起", "回", "页", "azure");
                SayNavi("回页签亮啦！纸页翻回一格——余白，咱们的句子还没写完呢！");
                ShowToast("触发【回页签】！原地复活并恢复 60% 生命，清空周围弹幕！", 3.5f);
            }
            else
            {
                session.MarkDefeat();
            }
        }

        private V4CarrierInstance FindEquippedWeapon()
        {
            for (int i = 0; i < session.Engine.Carriers.Count; i++)
            {
                if (session.Engine.Carriers[i].Def.CarrierType == V4CarrierType.Weapon)
                {
                    return session.Engine.Carriers[i];
                }
            }
            return null;
        }

        private float GetSummonMaxHp()
        {
            return (session != null && session.BuildState.HasRelic("R_PAPER_ORIGAMI")) ? (22f * 1.45f) : 22f;
        }

        private float ApplyCommandCrit(float baseDamage, bool overclockCrit, out bool isCrit)
        {
            isCrit = false;
            if (!overclockCrit || session == null) return baseDamage;
            V4RunBuildState bs = session.BuildState;
            float critChance = bs.ComputeEffectiveCritChance(session.PlayerState, 0.35f);
            if (critChance > 1.0f && UnityEngine.Random.value < (critChance - 1.0f))
            {
                isCrit = true;
                return baseDamage * 2.4f;
            }
            if (UnityEngine.Random.value < critChance)
            {
                isCrit = true;
                return baseDamage * (1.65f + bs.CritDamageBonus);
            }
            return baseDamage;
        }

        private void HandleVampLeech(float rawAmount)
        {
            if (session == null || rawAmount <= 0f) return;
            V4RunBuildState bs = session.BuildState;
            int sec = Mathf.FloorToInt(Time.time);
            if (bs.LeechSecondBucket != sec)
            {
                bs.LeechSecondBucket = sec;
                bs.LeechAmountThisSecond = 0f;
            }
            float remainingCap = Mathf.Max(0f, 25f - bs.LeechAmountThisSecond);
            if (remainingCap <= 0.001f) return;

            float grant = Mathf.Min(rawAmount, remainingCap);
            bs.LeechAmountThisSecond += grant;

            V4PlayerRuntimeState p = session.PlayerState;
            float hpNeed = Mathf.Max(0f, p.MaxHp - p.CurrentHp);
            float toHp = Mathf.Min(hpNeed, grant * 0.6f);
            p.CurrentHp += toHp;
            float toShield = grant - toHp;
            if (toShield > 0f)
            {
                float maxSh = bs.ComputeEffectiveMaxShield(p);
                p.CurrentShield = Mathf.Min(maxSh, p.CurrentShield + toShield);
            }
        }

        private bool TryPopPendingBoonOffer()
        {
            if (pendingBoonLevels.Count == 0 || session == null) return false;
            if (PendingBoonOffer != null || PendingLawOffer != null || ActiveStoryScript != null || IsInLornTrial) return false;

            int lv = pendingBoonLevels.Dequeue();
            V4PendingBoonOffer offer = new V4PendingBoonOffer { NewLevel = lv };
            offer.Choices.AddRange(session.BuildState.RollThreeLevelBoons(lootRng));
            PendingBoonOffer = offer;
            RefreshTimeScale();
            return true;
        }

        private void CloseAllModals()
        {
            IsWorkshopOpen = false;
            IsWorldMapOpen = false;
            IsCodexOpen = false;
            ActiveShop = null;
            PendingLawOffer = null;
            PendingBoonOffer = null;
        }

        private void RefreshTimeScale()
        {
            Time.timeScale = IsPausedForUi ? 0f : 1f;
        }

        private void ResolveReferences()
        {
            if (player == null) player = FindObjectOfType<V4PlayerController>();
            if (combatPool == null) combatPool = FindObjectOfType<V4CombatPoolManager>();
            if (cameraFollow == null) cameraFollow = FindObjectOfType<TopDownCameraFollow>();
        }

        private static Color GetElementColor(V4Element elem)
        {
            switch (elem)
            {
                case V4Element.Fire: return new Color(1f, 0.42f, 0.14f, 1f);
                case V4Element.Poison: return new Color(0.35f, 0.95f, 0.35f, 1f);
                case V4Element.Earth: return new Color(0.85f, 0.68f, 0.38f, 1f);
                case V4Element.Lightning: return new Color(0.82f, 0.45f, 1f, 1f);
                case V4Element.Ice: return new Color(0.40f, 0.86f, 1f, 1f);
                case V4Element.Wind: return new Color(0.55f, 1f, 0.85f, 1f);
                default: return Color.white;
            }
        }
    }
}
