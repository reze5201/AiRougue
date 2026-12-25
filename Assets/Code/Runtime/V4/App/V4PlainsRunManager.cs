using System;
using System.Collections.Generic;
using System.IO;
using AiRougue.Core.Combat;
using AiRougue.Core.V4.Data;
using AiRougue.Core.V4.Engine;
using AiRougue.Core.V4.OpenWorld;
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
    }

    /// <summary>
    /// V4 大平原生存主控器：
    /// 串联 V4OpenWorldSession、V4SentenceEngine、V4PlayerController、V4CombatPoolManager、
    /// V4PlainsWorldBuilder 与 4 个拆分 UI，严格执行“打开 UI 自动暂停昼夜与毒圈时间”。
    /// </summary>
    public sealed class V4PlainsRunManager : MonoBehaviour
    {
        [SerializeField] private V4RunMode runMode = V4RunMode.Mvp15Min;
        [SerializeField] private AssetCatalog assetCatalog;
        [SerializeField] private TopDownCameraFollow cameraFollow;
        [SerializeField] private V4PlayerController player;
        [SerializeField] private V4CombatPoolManager combatPool;

        private V4ConfigDatabase configDb;
        private V4OpenWorldSession session;
        private readonly V4PlainsWorldBuilder worldBuilder = new V4PlainsWorldBuilder();
        private readonly List<V4ExecutionCommand> commandBuffer = new List<V4ExecutionCommand>(64);
        private readonly Queue<DeferredSummonRequest> deferredSummonQueue = new Queue<DeferredSummonRequest>(V4SafetyGuard.MaxSummonQueueBacklog);
        private System.Random lootRng;

        private V4EnemyActor activeBossActor;
        private V4PointOfInterest activeAltarChallengePoi;
        private string activeAltarCampId;
        private int altarChallengeRemaining;
        private float poisonTickTimer;
        private float streamCheckTimer;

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
        public V4ActiveShopModal ActiveShop { get; private set; }
        public V4PendingLawOffer PendingLawOffer { get; private set; }
        public string NearbyInteractPrompt { get; private set; }
        public string ToastMessage { get { return toastTimer > 0f ? toastText : null; } }
        public string LoadError { get; private set; }
        public int AltarChallengeRemaining { get { return altarChallengeRemaining; } }
        public V4RunMode ConfiguredRunMode { get { return runMode; } }

        public V4ConfigDatabase ConfigDb { get { return configDb; } }
        public V4OpenWorldSession Session { get { return session; } }
        public V4PlayerController Player { get { return player; } }
        public V4CombatPoolManager CombatPool { get { return combatPool; } }
        public V4EnemyActor ActiveBossActor { get { return activeBossActor; } }

        public bool IsPausedForUi
        {
            get
            {
                return IsStartMenuOpen
                    || IsWorkshopOpen
                    || IsWorldMapOpen
                    || ActiveShop != null
                    || PendingLawOffer != null
                    || (session != null && (session.Phase == V4DayPhase.Victory || session.Phase == V4DayPhase.Defeat));
            }
        }

        private string toastText;
        private float toastTimer;

        private void Awake()
        {
            ResolveReferences();
            LoadConfigOnly();
            IsStartMenuOpen = true;
        }

        private void Start()
        {
            ResolveReferences();
            LoadConfigOnly();
            IsStartMenuOpen = true;
            RefreshTimeScale();
            Debug.Log("[AiRougue V4] 已进入开局菜单（场景模式=" + runMode + "），等待选择模式与武器。");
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

        public void StartNewRun(V4RunMode mode, string starterWeaponId = "carrier_twin_daggers")
        {
            runMode = mode;
            ResolveReferences();
            LoadConfigOnly();
            if (configDb == null) return;

            IsStartMenuOpen = false;
            CloseAllModals();
            activeBossActor = null;
            activeAltarChallengePoi = null;
            activeAltarCampId = null;
            altarChallengeRemaining = 0;
            deferredSummonQueue.Clear();

            int seed = Environment.TickCount;
            lootRng = new System.Random(seed + 13);
            session = new V4OpenWorldSession(configDb, mode, seed);
            session.InitializeDefaultLoadout();

            // 若玩家在开局界面选了其他初始武器，直接切换武器图纸
            V4CarrierInstance defaultWeapon = FindEquippedWeapon();
            if (defaultWeapon != null && !string.IsNullOrEmpty(starterWeaponId) && defaultWeapon.Def.Id != starterWeaponId)
            {
                string swapErr;
                session.Engine.TryReplaceCarrierBlueprint(defaultWeapon.InstanceId, starterWeaponId, out swapErr);
            }

            session.OnPhaseChanged += HandlePhaseChanged;
            session.OnShrinkWarningIssued += HandleShrinkWarning;
            session.OnRegionsEliminated += HandleRegionsEliminated;

            worldBuilder.BuildWorld(session, assetCatalog, seed);
            worldBuilder.SyncPoisonOverlays(session);

            V4CarrierInstance starterWeapon = FindEquippedWeapon();
            if (player != null)
            {
                player.OnDisplacementStep -= HandlePlayerDisplacement;
                player.OnPrimaryAttack -= HandlePlayerPrimaryAttack;
                player.OnActiveSkillPressed -= HandlePlayerActiveSkill;

                player.Initialize(session.PlayerState, session.Engine.SafetyGuard, starterWeapon, assetCatalog, cameraFollow);
                V4RegionRuntimeState startReg = session.GetSafeSpawnRegion();
                if (startReg != null)
                {
                    player.TeleportTo(new Vector3(startReg.Def.CenterX, 0f, startReg.Def.CenterZ));
                }

                player.OnDisplacementStep += HandlePlayerDisplacement;
                player.OnPrimaryAttack += HandlePlayerPrimaryAttack;
                player.OnActiveSkillPressed += HandlePlayerActiveSkill;
            }

            if (combatPool != null)
            {
                combatPool.OnEnemyDied -= HandleEnemyDied;
                combatPool.OnSummonDied -= HandleSummonDied;
                combatPool.OnSummonDamaged -= HandleSummonDamaged;
                combatPool.OnElementReactionTriggered -= HandleElementReactionTriggered;
                combatPool.OnPrimaryWeaponProjectileHit -= HandlePrimaryWeaponProjectileHit;
                combatPool.OnPlayerDamagedByEnemy -= HandlePlayerDamagedByEnemy;
                combatPool.OnPlayerHitByBossShatter -= HandlePlayerHitByBossShatter;

                combatPool.Initialize(player, assetCatalog);
                combatPool.OnEnemyDied += HandleEnemyDied;
                combatPool.OnSummonDied += HandleSummonDied;
                combatPool.OnSummonDamaged += HandleSummonDamaged;
                combatPool.OnElementReactionTriggered += HandleElementReactionTriggered;
                combatPool.OnPrimaryWeaponProjectileHit += HandlePrimaryWeaponProjectileHit;
                combatPool.OnPlayerDamagedByEnemy += HandlePlayerDamagedByEnemy;
                combatPool.OnPlayerHitByBossShatter += HandlePlayerHitByBossShatter;
            }

            ShowToast("V4 大平原生存已开始！按 [Tab] 造句工坊 / [M] 大地图 / [F8] 测试补给包", 4.5f);
            RefreshTimeScale();
        }

        private void Update()
        {
            if (toastTimer > 0f) toastTimer = Mathf.Max(0f, toastTimer - Time.unscaledDeltaTime);
            if (session == null) return;

            HandleGlobalHotkeys();

            if (IsPausedForUi)
            {
                session.Tick(Time.unscaledDeltaTime, true);
                return;
            }

            float dt = Time.deltaTime;
            session.Engine.BeginFrame(Time.frameCount);
            session.Tick(dt, false);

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
            if (Input.GetKeyDown(KeyCode.Tab) && ActiveShop == null && PendingLawOffer == null)
            {
                IsWorkshopOpen = !IsWorkshopOpen;
                if (IsWorkshopOpen) IsWorldMapOpen = false;
                RefreshTimeScale();
            }
            else if (Input.GetKeyDown(KeyCode.M) && ActiveShop == null && PendingLawOffer == null)
            {
                IsWorldMapOpen = !IsWorldMapOpen;
                if (IsWorldMapOpen) IsWorkshopOpen = false;
                RefreshTimeScale();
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
            if (IsWorkshopOpen) IsWorldMapOpen = false;
            RefreshTimeScale();
        }

        public void ToggleWorldMap()
        {
            IsWorldMapOpen = !IsWorldMapOpen;
            if (IsWorldMapOpen) IsWorkshopOpen = false;
            RefreshTimeScale();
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
            V4CarrierInstance target = null;
            for (int i = 0; i < session.Engine.Carriers.Count; i++)
            {
                if (session.Engine.Carriers[i].Def.CarrierType == bp.CarrierType)
                {
                    target = session.Engine.Carriers[i];
                    break;
                }
            }

            if (target == null)
            {
                string err;
                session.Engine.EquipCarrier(bp.Id, out err);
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
            return true;
        }

        public void SwapWeaponCarrierForMvp(string newWeaponCarrierId)
        {
            if (session == null || configDb == null) return;
            V4CarrierInstance curWeapon = FindEquippedWeapon();
            if (curWeapon == null) return;
            string err;
            if (session.Engine.TryReplaceCarrierBlueprint(curWeapon.InstanceId, newWeaponCarrierId, out err))
            {
                if (player != null) player.SetWeaponCarrier(curWeapon);
                ShowToast("已切换武器载体为：" + curWeapon.Def.Name + "（超槽词条已退回背包）", 2.4f);
            }
            else
            {
                ShowToast(err, 2.2f);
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
            }
            catch (Exception ex)
            {
                Debug.LogWarning("V4 自动存档失败: " + ex.Message);
            }
        }

        public bool TryLoadAutoCheckpoint()
        {
            LoadConfigOnly();
            string path = GetAutoSavePath();
            if (!File.Exists(path) || configDb == null) return false;
            try
            {
                IsStartMenuOpen = false;
                string json = File.ReadAllText(path, System.Text.Encoding.UTF8);
                lootRng = new System.Random(Environment.TickCount + 19);
                session = V4RunSnapshotSerializer.DeserializeFromJson(json, configDb, Environment.TickCount);
                session.OnPhaseChanged += HandlePhaseChanged;
                session.OnShrinkWarningIssued += HandleShrinkWarning;
                session.OnRegionsEliminated += HandleRegionsEliminated;

                worldBuilder.BuildWorld(session, assetCatalog, Environment.TickCount);
                worldBuilder.SyncPoisonOverlays(session);
                if (player != null)
                {
                    player.OnDisplacementStep -= HandlePlayerDisplacement;
                    player.OnPrimaryAttack -= HandlePlayerPrimaryAttack;
                    player.OnActiveSkillPressed -= HandlePlayerActiveSkill;
                    player.Initialize(session.PlayerState, session.Engine.SafetyGuard, FindEquippedWeapon(), assetCatalog, cameraFollow);
                    player.TeleportTo(new Vector3(session.PlayerState.Position.X, 0f, session.PlayerState.Position.Z));
                    player.OnDisplacementStep += HandlePlayerDisplacement;
                    player.OnPrimaryAttack += HandlePlayerPrimaryAttack;
                    player.OnActiveSkillPressed += HandlePlayerActiveSkill;
                }

                if (combatPool != null)
                {
                    combatPool.OnEnemyDied -= HandleEnemyDied;
                    combatPool.OnSummonDied -= HandleSummonDied;
                    combatPool.OnSummonDamaged -= HandleSummonDamaged;
                    combatPool.OnElementReactionTriggered -= HandleElementReactionTriggered;
                    combatPool.OnPrimaryWeaponProjectileHit -= HandlePrimaryWeaponProjectileHit;
                    combatPool.OnPlayerDamagedByEnemy -= HandlePlayerDamagedByEnemy;
                    combatPool.OnPlayerHitByBossShatter -= HandlePlayerHitByBossShatter;
                    combatPool.Initialize(player, assetCatalog);
                    combatPool.OnEnemyDied += HandleEnemyDied;
                    combatPool.OnSummonDied += HandleSummonDied;
                    combatPool.OnSummonDamaged += HandleSummonDamaged;
                    combatPool.OnElementReactionTriggered += HandleElementReactionTriggered;
                    combatPool.OnPrimaryWeaponProjectileHit += HandlePrimaryWeaponProjectileHit;
                    combatPool.OnPlayerDamagedByEnemy += HandlePlayerDamagedByEnemy;
                    combatPool.OnPlayerHitByBossShatter += HandlePlayerHitByBossShatter;
                }

                CloseAllModals();
                RefreshTimeScale();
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
        }

        private void HandlePhaseChanged(V4DayPhase phase, int day)
        {
            worldBuilder.SyncPoisonOverlays(session);
            if (phase == V4DayPhase.NightBoss)
            {
                SpawnNightOrFinalBoss(false);
                ShowToast("夜幕降临！Night " + day + " Boss 出现，击败即刻天亮并必掉高纯清洗液！", 4.0f);
            }
            else if (phase == V4DayPhase.RingShrink)
            {
                ShowToast("毒圈开始收缩！预警区域即将化为剧毒区，请立即撤离至安全区！", 3.5f);
            }
            else if (phase == V4DayPhase.FinalBoss)
            {
                SpawnNightOrFinalBoss(true);
                string bName = session.SelectedFinalBoss != null ? session.SelectedFinalBoss.DisplayName : "终局领主";
                ShowToast("最终缩圈完成！" + bName + " 降临安全区中央！", 4.5f);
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
            ShowToast("缩圈预警：" + warnedRegionIds.Count + " 个生态区将在今晚结束后被毒雾吞噬（按 M 查看大地图）！", 4.0f);
        }

        private void HandleRegionsEliminated(List<string> eliminatedIds)
        {
            worldBuilder.SyncPoisonOverlays(session);
        }

        private void SpawnNightOrFinalBoss(bool isFinal)
        {
            if (combatPool == null || player == null) return;
            V4RegionRuntimeState safe = session.GetSafeSpawnRegion();
            Vector3 spawnPos = isFinal && safe != null
                ? new Vector3(safe.Def.CenterX, 0f, safe.Def.CenterZ + 8f)
                : player.transform.position + new Vector3(0f, 0f, 11f);

            if (isFinal && session.SelectedFinalBoss != null)
            {
                V4FinalBossDef def = session.SelectedFinalBoss;
                activeBossActor = combatPool.SpawnEnemy(
                    V4EnemyTier.FinalBoss,
                    safe != null ? safe.Def.Id : string.Empty,
                    string.Empty,
                    def.DisplayName,
                    "boss_floor_1",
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
                float scale = 1f + (session.CurrentDay - 1) * 0.55f;
                activeBossActor = combatPool.SpawnEnemy(
                    V4EnemyTier.NightBoss,
                    safe != null ? safe.Def.Id : string.Empty,
                    string.Empty,
                    "暗夜裁决者·Day " + session.CurrentDay,
                    "boss_floor_1",
                    V4Element.Fire,
                    480f * scale,
                    3.3f,
                    16f * scale,
                    2.6f,
                    1.35f,
                    false,
                    spawnPos);
            }
        }

        private void HandlePlayerDisplacement(float meters, bool isDisplacementSkill)
        {
            commandBuffer.Clear();
            session.Engine.RecordMovement(meters, isDisplacementSkill, Time.time, session.PlayerState, commandBuffer);
            ExecuteCommands(commandBuffer);
        }

        private void HandlePlayerPrimaryAttack(Vector3 origin, Vector3 aimDir, V4CarrierInstance weapon)
        {
            if (combatPool == null || weapon == null) return;
            bool isRangedWeapon = weapon.Def.BaseAttackRange >= 6.0f;
            float dmg = weapon.Def.BaseAttackDamage;
            bool isCrit = UnityEngine.Random.value < 0.22f;
            if (isCrit) dmg *= 1.65f;

            if (isRangedWeapon)
            {
                // 远程武器（星陨长弓/渊火法杖）：发射普攻子弹，待真实命中敌人时由 HandlePrimaryWeaponProjectileHit 派发 OnAttackHit
                combatPool.SpawnProjectile(
                    true,
                    origin,
                    aimDir,
                    18f,
                    weapon.Def.BaseAttackRange,
                    dmg,
                    0.42f,
                    0,
                    V4Element.Wind,
                    new Color(0.45f, 0.92f, 1f, 1f),
                    session.PlayerState.PlayerActorId,
                    true,
                    isCrit);
                return;
            }

            // 近战武器（双生短刃/裂地重锤/疾风战镰/虚空圣剑）：仅在前方 120° 真实砍中敌人时才派发 OnAttackHit/OnCrit
            AnimatedShaderVfx.SpawnSlashArc(origin, aimDir, weapon.Def.BaseAttackRange, new Color(1f, 0.78f, 0.35f, 1f), 0.15f);
            V4EnemyActor firstHit;
            int hitCount = combatPool.ApplyMeleeConeDamage(origin, aimDir, weapon.Def.BaseAttackRange, 60f, dmg, isCrit, out firstHit);
            if (hitCount > 0 && firstHit != null)
            {
                DispatchWeaponAttackHit(firstHit, hitCount, isCrit);
            }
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

            commandBuffer.Clear();
            session.Engine.ProcessEvent(atkEvt, session.PlayerState, commandBuffer);
            if (isCrit)
            {
                atkEvt.Kind = V4TriggerEventKind.OnCrit;
                session.Engine.ProcessEvent(atkEvt, session.PlayerState, commandBuffer);
            }
            ExecuteCommands(commandBuffer);
        }

        private void HandlePlayerActiveSkill()
        {
            commandBuffer.Clear();
            V4CombatEvent evt = new V4CombatEvent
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
            };
            session.Engine.ProcessEvent(evt, session.PlayerState, commandBuffer);
            ExecuteCommands(commandBuffer);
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
                        string altarTitle = activeAltarChallengePoi.Label + " 试炼通过 — 3 选 1 自定义法则";
                        string altarLabel = activeAltarChallengePoi.Label;
                        activeAltarChallengePoi = null;
                        activeAltarCampId = null;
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

            // 掉落物生成
            V4RegionRuntimeState region = session.RingPlanner.GetRegionState(enemy.RegionId) ?? session.GetSafeSpawnRegion();
            if (enemy.Tier == V4EnemyTier.Normal && region != null)
            {
                SpawnWorldDrops(session.DropTable.RollNormalEnemyLoot(region.Def, lootRng), enemy.transform.position);
            }
            else if (enemy.Tier == V4EnemyTier.Elite && region != null)
            {
                SpawnWorldDrops(session.DropTable.RollEliteLoot(region.Def, lootRng), enemy.transform.position);
                ShowToast("击败生态精英！掉落区域绑定词组（走近按 E 拾取）", 2.6f);
            }
            else if (enemy.Tier == V4EnemyTier.NightBoss)
            {
                activeBossActor = null;
                SpawnWorldDrops(session.DropTable.RollNightBossGuaranteedLoot(session.CurrentDay, lootRng), enemy.transform.position);
                OpenLawOffer("夜 Boss 传说恩赐（3 选 1 法则）", "Night " + session.CurrentDay + " Boss", true);
                session.NotifyNightBossDefeated();
                SaveAutoCheckpoint();
            }
            else if (enemy.Tier == V4EnemyTier.FinalBoss)
            {
                activeBossActor = null;
                session.NotifyFinalBossDefeated();
                ClearAutoCheckpoint();
            }

            if (canTriggerDeathEvent)
            {
                commandBuffer.Clear();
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
                session.Engine.ProcessEvent(killEvt, session.PlayerState, commandBuffer);

                killEvt.Kind = V4TriggerEventKind.OnUnitDeath;
                session.Engine.ProcessEvent(killEvt, session.PlayerState, commandBuffer);
                ExecuteCommands(commandBuffer);
            }
        }

        private void HandleSummonDied(V4SummonActor summon, bool emitDeathEvent)
        {
            if (summon == null || session == null) return;
            session.Engine.SafetyGuard.NotifySummonDespawned(summon.SourceCarrierId, 1);

            if (emitDeathEvent)
            {
                commandBuffer.Clear();
                V4CombatEvent deathEvt = new V4CombatEvent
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
                };
                session.Engine.ProcessEvent(deathEvt, session.PlayerState, commandBuffer);
                ExecuteCommands(commandBuffer);
            }
        }

        private void HandleSummonDamaged(V4SummonActor summon, float damage, int sourceActorId)
        {
            if (summon == null || session == null) return;
            commandBuffer.Clear();
            session.Engine.ProcessEvent(new V4CombatEvent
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
            }, session.PlayerState, commandBuffer);
            ExecuteCommands(commandBuffer);
        }

        private void HandleElementReactionTriggered(V4EnemyActor enemy, V4Element hitElement)
        {
            if (enemy == null || session == null) return;
            if (!session.Engine.SafetyGuard.TryAllowElementReaction(enemy.ActorId, Time.time)) return;

            AnimatedShaderVfx.SpawnShockwave(enemy.transform.position, 2.2f, GetElementColor(hitElement), 0.22f);
            commandBuffer.Clear();
            session.Engine.ProcessEvent(new V4CombatEvent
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
            }, session.PlayerState, commandBuffer);
            ExecuteCommands(commandBuffer);
        }

        private void HandlePlayerDamagedByEnemy(float rawDamage, int sourceActorId, bool isShatter)
        {
            if (player == null || session == null) return;
            bool dodgedByInvuln;
            float applied = player.ApplyIncomingEnemyDamage(rawDamage, Time.time, isShatter, out dodgedByInvuln);
            if (dodgedByInvuln)
            {
                // 无敌帧成功规避伤害 → 派发 OnDodge 触发 T_DODGE
                commandBuffer.Clear();
                session.Engine.ProcessEvent(new V4CombatEvent
                {
                    Kind = V4TriggerEventKind.OnDodge,
                    Timestamp = Time.time,
                    SourceActorId = sourceActorId,
                    TargetActorId = session.PlayerState.PlayerActorId,
                    SubjectTeam = V4ActorTeam.Player,
                    OriginPosition = session.PlayerState.Position,
                    TargetPosition = session.PlayerState.Position,
                    HitTargetCount = 1,
                    ChainDepth = 0
                }, session.PlayerState, commandBuffer);
                ExecuteCommands(commandBuffer);
                return;
            }

            if (applied > 0f)
            {
                CheckPlayerDeathOrRevive();
                if (player.IsAlive)
                {
                    commandBuffer.Clear();
                    session.Engine.ProcessEvent(new V4CombatEvent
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
                    }, session.PlayerState, commandBuffer);
                    ExecuteCommands(commandBuffer);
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
            if (combatPool == null || player == null) return;
            for (int i = 0; i < cmds.Count; i++)
            {
                V4ExecutionCommand c = cmds[i];
                Vector3 pos = new Vector3(c.Position.X, 0.55f, c.Position.Z);
                Vector3 aimDir = player.AimDirection;

                switch (c.Kind)
                {
                    case V4CommandKind.SpawnProjectile:
                    {
                        V4EnemyActor nearest = combatPool.FindNearestEnemy(player.transform.position, 14f);
                        Vector3 dir = nearest != null ? (nearest.transform.position - player.transform.position) : aimDir;
                        combatPool.SpawnProjectile(true, player.transform.position + Vector3.up * 0.55f, dir, 15f, 13f, c.PrimaryValue, 0.36f, 1, c.Element, GetElementColor(c.Element), session.PlayerState.PlayerActorId);
                        break;
                    }
                    case V4CommandKind.SpawnSplitVolley:
                    {
                        int count = Mathf.Clamp(Mathf.RoundToInt(c.SecondaryValue), 3, 7);
                        float baseYaw = Mathf.Atan2(aimDir.x, aimDir.z) * Mathf.Rad2Deg;
                        float step = 52f / Mathf.Max(1, count - 1);
                        for (int k = 0; k < count; k++)
                        {
                            float rad = (baseYaw - 26f + step * k) * Mathf.Deg2Rad;
                            Vector3 d = new Vector3(Mathf.Sin(rad), 0f, Mathf.Cos(rad));
                            combatPool.SpawnProjectile(true, player.transform.position + Vector3.up * 0.55f, d, 14f, 11f, c.PrimaryValue, 0.30f, 0, c.Element, GetElementColor(c.Element), session.PlayerState.PlayerActorId);
                        }
                        break;
                    }
                    case V4CommandKind.SpawnSummon:
                    {
                        int count = Mathf.RoundToInt(c.PrimaryValue);
                        for (int k = 0; k < count; k++)
                        {
                            Vector2 r = UnityEngine.Random.insideUnitCircle * 1.6f;
                            combatPool.SpawnSummon(c.CarrierInstanceId, new Vector3(c.Position.X + r.x, 0f, c.Position.Z + r.y), c.MinionLifetime, c.SecondaryValue);
                        }

                        // 单帧 4 个限流延后请求入队（上限积压 8 个，下一帧消费）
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
                        AnimatedShaderVfx.SpawnShockwave(new Vector3(c.Position.X, 0f, c.Position.Z), c.SecondaryValue, new Color(0.68f, 0.42f, 1f, 1f), 0.24f);
                        combatPool.ApplyAoeDamageToEnemies(new Vector3(c.Position.X, 0f, c.Position.Z), c.SecondaryValue, c.PrimaryValue, c.Element, 0f, false);
                        break;
                    case V4CommandKind.RollWithInvuln:
                        player.ExecuteRollDisplacement(new Vector3(c.Direction.X, 0f, c.Direction.Z), c.PrimaryValue, c.InvulnGranted);
                        break;
                    case V4CommandKind.BlinkDisplacement:
                        player.ExecuteBlinkDisplacement(new Vector3(c.Direction.X, 0f, c.Direction.Z), c.PrimaryValue);
                        break;
                    case V4CommandKind.AoeControlDamage:
                        AnimatedShaderVfx.SpawnShockwave(new Vector3(c.Position.X, 0f, c.Position.Z), 3.0f, GetElementColor(c.Element), 0.28f);
                        combatPool.ApplyAoeDamageToEnemies(new Vector3(c.Position.X, 0f, c.Position.Z), 3.0f, c.PrimaryValue, c.Element, c.SecondaryValue, true);
                        break;
                    case V4CommandKind.AoeNovaDamage:
                        AnimatedShaderVfx.SpawnShockwave(player.transform.position, c.SecondaryValue, GetElementColor(c.Element), 0.26f);
                        combatPool.ApplyAoeDamageToEnemies(player.transform.position, c.SecondaryValue, c.PrimaryValue, c.Element, 0f, true);
                        break;
                    case V4CommandKind.DetonateSummons:
                        combatPool.DetonateAllSummons(c.PrimaryValue, c.SecondaryValue, c.Element);
                        break;
                    case V4CommandKind.ApplySelfDebuff:
                        player.ApplySelfDebuff(c.DebuffCostType, c.PrimaryValue, c.SecondaryValue);
                        break;
                    case V4CommandKind.GrantShieldAndStamina:
                        AnimatedShaderVfx.SpawnShockwave(player.transform.position, 2.0f, new Color(0.42f, 0.86f, 1f, 1f), 0.24f);
                        break;
                    case V4CommandKind.LifestealSlash:
                        AnimatedShaderVfx.SpawnSlashArc(player.transform.position + Vector3.up * 0.5f, aimDir, 3.2f, new Color(1f, 0.28f, 0.22f, 1f), 0.18f);
                        combatPool.ApplyAoeDamageToEnemies(player.transform.position + aimDir * 1.6f, 2.8f, c.PrimaryValue, c.Element, 0f, true);
                        break;
                    case V4CommandKind.SacrificeOneSummon:
                        if (combatPool.ActiveSummons.Count > 0)
                        {
                            combatPool.ActiveSummons[0].Die(true);
                        }
                        break;
                }
            }
        }

        private void UpdatePoisonDamage(float dt)
        {
            if (player == null || !player.IsAlive || session.ShrinkStage <= 0) return;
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
                        commandBuffer.Clear();
                        session.Engine.ProcessEvent(new V4CombatEvent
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
                        }, session.PlayerState, commandBuffer);
                        ExecuteCommands(commandBuffer);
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
                    combatPool.SpawnSummon(req.CarrierInstanceId, req.Position + new Vector3(r.x, 0f, r.y), req.Lifetime, req.Damage);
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

            // 商店额外上架 1 张随机武器/核心载体图纸，让全部 12 载体均可在局内获取替换
            if (configDb.CarrierList.Count > 0)
            {
                V4CarrierDef bp = configDb.CarrierList[lootRng.Next(configDb.CarrierList.Count)];
                modal.BlueprintOffer = bp;
                modal.BlueprintPrice = 110 + (int)bp.Rarity * 35;
                modal.BlueprintSold = false;
            }

            ActiveShop = modal;
            IsWorkshopOpen = false;
            IsWorldMapOpen = false;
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
            if (session.TryConsumeReviveToken())
            {
                if (combatPool != null) combatPool.ClearEnemyProjectiles();
                if (player != null) player.TriggerReviveFlash();
                ShowToast("触发【不灭信物】！原地复活并恢复 60% 生命，清空周围弹幕！", 3.5f);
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

        private void CloseAllModals()
        {
            IsWorkshopOpen = false;
            IsWorldMapOpen = false;
            ActiveShop = null;
            PendingLawOffer = null;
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
