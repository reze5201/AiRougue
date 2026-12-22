using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using AiRougue.Core.Buff.Element;
using AiRougue.Core.Buff.Engine;
using AiRougue.Core.Buff.Pool;
using AiRougue.Core.Buff.Synergy;
using AiRougue.Core.Data;
using AiRougue.Core.Dungeon;
using AiRougue.Core.Meta;
using AiRougue.Core.Run;
using AiRougue.Core.Stats;
using AiRougue.Runtime.Assets;
using AiRougue.Runtime.CameraRig;
using AiRougue.Runtime.Combat.Bridge;
using AiRougue.Runtime.Combat.Enemy;
using AiRougue.Runtime.Combat.Familiar;
using AiRougue.Runtime.Combat.Player;
using AiRougue.Runtime.Combat.Projectile;
using AiRougue.Runtime.Dungeon;
using UnityEngine;

namespace AiRougue.Runtime.App
{
    public sealed class PendingBuffOffer
    {
        public string Title;
        public string SourceLabel;
        public bool CanSkip;
        public readonly List<ItemDef> Choices = new List<ItemDef>(3);
    }

    /// <summary>
    /// P3 单局地牢总控器：串联选角、5-6 层元气骑士式地牢生成、商店与高一阶重铸、Buff 组合改绑与胜负结算。
    /// </summary>
    public class DungeonRunManager : MonoBehaviour
    {
        [SerializeField] private CombatBridge combatBridge;
        [SerializeField] private ProjectilePool projectilePool;
        [SerializeField] private PlayerController player;
        [SerializeField] private TopDownCameraFollow cameraFollow;
        [SerializeField] private AssetCatalog assetCatalog;

        private GameConfigDatabase configDb;
        private RunSession session;
        private readonly MetaProgressionService metaService = new MetaProgressionService();
        private readonly FloorRuntimeBuilder floorBuilder = new FloorRuntimeBuilder();
        private readonly List<DungeonRoomController> roomControllers = new List<DungeonRoomController>(16);
        private FamiliarManager familiarManager;

        private GameObject currentFloorRoot;
        private DungeonRoomController currentRoomController;
        private PendingBuffOffer pendingOffer;
        private ShopInventory activeShop;
        private bool isAssemblyPanelOpen;
        private bool isMinimapVisible = true;
        private string nearbyInteractPrompt;
        private string toastMessage;
        private float toastTimer;
        private string loadError;
        private int lastEarnedSoulShards;

        public GameConfigDatabase ConfigDb { get { return configDb; } }
        public RunSession Session { get { return session; } }
        public MetaProgressionService MetaService { get { return metaService; } }
        public FamiliarManager FamiliarManager { get { return familiarManager; } }
        public int LastEarnedSoulShards { get { return lastEarnedSoulShards; } }
        public PlayerController Player { get { return player; } }
        public DungeonRoomController CurrentRoomController { get { return currentRoomController; } }
        public RoomNode CurrentRoom { get { return currentRoomController != null ? currentRoomController.RoomNode : null; } }
        public BossController ActiveBoss { get { return currentRoomController != null ? currentRoomController.ActiveBoss : null; } }
        public PendingBuffOffer PendingOffer { get { return pendingOffer; } }
        public ShopInventory ActiveShop { get { return activeShop; } }
        public bool IsAssemblyPanelOpen { get { return isAssemblyPanelOpen; } }
        public bool IsMinimapVisible { get { return isMinimapVisible; } }
        public string NearbyInteractPrompt { get { return nearbyInteractPrompt; } }
        public string ToastMessage { get { return toastTimer > 0f ? toastMessage : null; } }
        public string LoadError { get { return loadError; } }
        public bool IsPausedForUi { get { return pendingOffer != null || activeShop != null || isAssemblyPanelOpen || (session != null && session.Status != RunStatus.Playing); } }

        private void Awake()
        {
            ResolveReferences();
            EnsureFamiliarManager();
            LoadConfig();
            LoadMetaData();
        }

        private void OnEnable()
        {
            if (combatBridge != null)
            {
                combatBridge.OnActorKilled += HandleAnyActorKilled;
                combatBridge.OnAoeExplosionVisual += SpawnExplosionVisual;
                combatBridge.OnGrantPlayerInvulnerability += HandleGrantInvulnerability;
                combatBridge.OnTeleportRandomRoomRequested += HandleTeleportRandomRoom;
                combatBridge.OnRerollDrawRequested += HandleRerollDrawRequested;
            }
        }

        private void OnDisable()
        {
            Time.timeScale = 1f;
            if (combatBridge != null)
            {
                combatBridge.OnActorKilled -= HandleAnyActorKilled;
                combatBridge.OnAoeExplosionVisual -= SpawnExplosionVisual;
                combatBridge.OnGrantPlayerInvulnerability -= HandleGrantInvulnerability;
                combatBridge.OnTeleportRandomRoomRequested -= HandleTeleportRandomRoom;
                combatBridge.OnRerollDrawRequested -= HandleRerollDrawRequested;
            }
        }

        private void Update()
        {
            if (toastTimer > 0f)
            {
                toastTimer = Mathf.Max(0f, toastTimer - Time.unscaledDeltaTime);
            }

            if (session == null || session.Status != RunStatus.Playing)
            {
                return;
            }

            // 检测玩家阵亡
            if (player != null && !player.IsAlive)
            {
                session.MarkDefeat();
                SettleMetaRewards(false);
                CloseAllModals();
                RefreshTimeScale();
                return;
            }

            // Q / F / Space 触发主动道具槽位 0 / 1 / 2
            if (!IsPausedForUi && player != null && combatBridge != null)
            {
                if (Input.GetKeyDown(KeyCode.Q))
                {
                    TryUseActiveSlot(0);
                }
                else if (Input.GetKeyDown(KeyCode.F))
                {
                    TryUseActiveSlot(1);
                }
                else if (Input.GetKeyDown(KeyCode.Space))
                {
                    TryUseActiveSlot(2);
                }
            }

            // Tab 开关 Buff 组合改绑面板
            if (Input.GetKeyDown(KeyCode.Tab) && pendingOffer == null && activeShop == null)
            {
                ToggleAssemblyPanel();
                return;
            }

            // M 开关小地图
            if (Input.GetKeyDown(KeyCode.M))
            {
                isMinimapVisible = !isMinimapVisible;
            }

            // Esc 关闭商店或组合面板
            if (Input.GetKeyDown(KeyCode.Escape))
            {
                if (activeShop != null)
                {
                    CloseShop();
                }
                else if (isAssemblyPanelOpen)
                {
                    isAssemblyPanelOpen = false;
                    RefreshTimeScale();
                }
            }

            if (IsPausedForUi)
            {
                nearbyInteractPrompt = null;
                return;
            }

            UpdateInteraction();
        }

        public void StartNewRun(string characterId)
        {
            if (configDb == null)
            {
                return;
            }

            ResolveReferences();
            EnsureFamiliarManager();
            CloseAllModals();
            lastEarnedSoulShards = 0;

            if (familiarManager != null)
            {
                familiarManager.ClearAll();
            }

            session = new RunSession(configDb);
            int seed = Environment.TickCount;
            session.StartRun(characterId, seed, combatBridge, 50, metaService);

            session.BuffEngine.OnResonanceActivated += HandleResonanceBanner;
            session.BuffEngine.OnSynergyActivated += HandleSynergyBanner;
            session.BuffEngine.OnPermanentFamiliarGained += HandlePermanentFamiliarGained;

            if (player != null)
            {
                player.Initialize(combatBridge, projectilePool, configDb, assetCatalog, cameraFollow, characterId);
                player.SetBuffEngine(session.BuffEngine);
                player.SyncMaxHpFromStats(true);
            }

            if (familiarManager != null)
            {
                familiarManager.Initialize(combatBridge, projectilePool, player, assetCatalog);
            }

            if (combatBridge != null)
            {
                combatBridge.SetRuntimeExecutors(projectilePool, familiarManager);
                combatBridge.SetBuffEngine(session.BuffEngine);
            }

            RebuildFloorScene();
            RefreshTimeScale();

            // 开局立刻给一次初始部件池三选一（方案.txt §8.6）
            OpenStandardBuffDraw("初始启程奖励");
        }

        public bool TryUseActiveSlot(int slotIndex)
        {
            if (combatBridge == null || player == null)
            {
                return false;
            }

            bool ok = combatBridge.ExecuteActiveSlot(slotIndex, player.Position);
            if (!ok)
            {
                ShowToast("该主动道具未就绪或槽位为空", 1.2f);
            }

            return ok;
        }

        public bool TryPurchaseMetaUpgrade(string upgradeId)
        {
            bool ok = metaService.TryPurchaseUpgrade(upgradeId);
            if (ok)
            {
                SaveMetaData();
                ShowToast("局外强化升级成功！", 1.5f);
            }
            else
            {
                ShowToast("灵魂碎片不足或已满级", 1.5f);
            }

            return ok;
        }

        public void RestartToCharacterSelect()
        {
            ClearCurrentFloor();
            CloseAllModals();
            if (configDb != null)
            {
                session = new RunSession(configDb);
            }

            RefreshTimeScale();
        }

        public void OpenStandardBuffDraw(string title = "选择一项强化")
        {
            if (session == null || session.BuffEngine == null)
            {
                return;
            }

            PoolDrawResult draw = session.BuffEngine.DrawThreeChoices();
            if (draw == null || draw.Choices.Count == 0)
            {
                ShowToast("当前没有更多可抽取的 Buff");
                return;
            }

            PendingBuffOffer offer = new PendingBuffOffer
            {
                Title = string.Format("{0}（第 {1} 抽）", title, draw.DrawIndex),
                SourceLabel = "来源池: " + draw.SelectedPool,
                CanSkip = true
            };
            offer.Choices.AddRange(draw.Choices);
            pendingOffer = offer;
            activeShop = null;
            isAssemblyPanelOpen = false;
            RefreshTimeScale();
        }

        public void SelectBuffChoice(ItemDef item, ElementType chosenElement = ElementType.Fire, bool spawnMicro = false)
        {
            if (item == null || session == null || session.BuffEngine == null)
            {
                return;
            }

            session.BuffEngine.AcquireItem(item, new ItemAcquireOptions
            {
                ChosenElement = chosenElement,
                SpawnMicro = spawnMicro
            });

            if (player != null)
            {
                player.SyncMaxHpFromStats(false);
            }

            ShowToast("获得: " + item.Name);
            pendingOffer = null;
            RefreshTimeScale();
        }

        public void SkipBuffChoice()
        {
            if (pendingOffer != null && pendingOffer.CanSkip)
            {
                pendingOffer = null;
                RefreshTimeScale();
            }
        }

        public void CloseShop()
        {
            activeShop = null;
            RefreshTimeScale();
        }

        public bool TryBuyShopOffer(string offerId, ElementType chosenElement = ElementType.Fire)
        {
            if (session == null || activeShop == null)
            {
                return false;
            }

            ShopOffer bought;
            bool ok = session.TryPurchaseOffer(activeShop, offerId, new ItemAcquireOptions { ChosenElement = chosenElement }, out bought);
            if (!ok)
            {
                ShowToast("金币不足或商品已售罄");
                return false;
            }

            if (bought != null && player != null)
            {
                if (bought.Kind == ShopOfferKind.HealPotion)
                {
                    player.Heal(player.MaxHp * bought.HealPercent);
                }
                else
                {
                    player.SyncMaxHpFromStats(false);
                }

                ShowToast("购买成功: " + bought.Title);
            }

            return true;
        }

        public ReforgeResult TryShopReforge(string recordIdA, string recordIdB)
        {
            if (session == null)
            {
                return new ReforgeResult { Success = false, Error = ReforgeError.ItemNotFound };
            }

            ReforgeResult res = session.TryReforge(recordIdA, recordIdB);
            if (!res.Success)
            {
                ShowToast("重铸失败: " + FormatReforgeError(res.Error));
                return res;
            }

            // 重铸成功：关闭商店并立刻弹出更高稀有度三选一
            PendingBuffOffer offer = new PendingBuffOffer
            {
                Title = "高阶重铸成果（目标稀有度: " + res.TargetRarity + "）",
                SourceLabel = "商店重铸消耗 " + res.GoldSpent + " 金币",
                CanSkip = false
            };
            offer.Choices.AddRange(res.Choices);
            activeShop = null;
            pendingOffer = offer;
            RefreshTimeScale();
            return res;
        }

        public void ToggleAssemblyPanel()
        {
            if (session == null || session.Status != RunStatus.Playing)
            {
                return;
            }

            isAssemblyPanelOpen = !isAssemblyPanelOpen;
            RefreshTimeScale();
        }

        public bool TryRebindCombo(string comboId, string newTriggerInstanceId)
        {
            if (session == null || session.BuffEngine == null)
            {
                return false;
            }

            bool ok = session.BuffEngine.Assembly.TryRebindCombo(comboId, newTriggerInstanceId, session.BuffEngine.CurrentTime);
            ShowToast(ok ? "已改绑组合触发器" : "无法改绑：标签或选择器不兼容");
            return ok;
        }

        public bool TryMoveModifier(string modifierInstanceId, string targetComboId)
        {
            if (session == null || session.BuffEngine == null)
            {
                return false;
            }

            bool ok = session.BuffEngine.Assembly.TryMoveModifier(modifierInstanceId, targetComboId);
            ShowToast(ok ? "已迁移修饰器" : "无法迁移：目标槽满、重复或标签不兼容");
            return ok;
        }

        public void AdvanceFloor()
        {
            if (session == null)
            {
                return;
            }

            bool hasNext = session.AdvanceToNextFloor();
            if (!hasNext)
            {
                // 已通关第 6 层 -> Victory
                SettleMetaRewards(true);
                CloseAllModals();
                RefreshTimeScale();
                return;
            }

            RebuildFloorScene();
            ShowToast("进入第 " + session.CurrentFloorIndex + " 层：" + session.CurrentFloorMap.FloorDef.Name);
        }

        public void ShowToast(string message, float duration = 2.2f)
        {
            toastMessage = message;
            toastTimer = duration;
        }

        private void RebuildFloorScene()
        {
            ClearCurrentFloor();

            currentFloorRoot = floorBuilder.BuildFloor(
                session.CurrentFloorMap,
                combatBridge,
                projectilePool,
                player,
                assetCatalog,
                roomControllers);

            for (int i = 0; i < roomControllers.Count; i++)
            {
                DungeonRoomController ctrl = roomControllers[i];
                ctrl.OnPlayerEnteredRoom += HandleEnteredRoom;
                ctrl.OnRoomCleared += HandleRoomCleared;
                ctrl.OnChestInteracted += HandleChestInteracted;
                ctrl.OnPotionInteracted += HandlePotionInteracted;
                ctrl.OnBuffAltarInteracted += HandleBuffAltarInteracted;
                ctrl.OnShopInteracted += HandleShopInteracted;
                ctrl.OnPortalInteracted += HandlePortalInteracted;

                if (ctrl.RoomNode == session.CurrentFloorMap.StartRoom)
                {
                    currentRoomController = ctrl;
                }
            }

            // 把玩家传送回起始房中心
            if (player != null && session.CurrentFloorMap.StartRoom != null)
            {
                Vector3 startPos = FloorRuntimeBuilder.GridToWorld(session.CurrentFloorMap.StartRoom.Coord);
                CharacterController cc = player.GetComponent<CharacterController>();
                if (cc != null) cc.enabled = false;
                player.transform.position = startPos;
                if (cc != null) cc.enabled = true;

                if (cameraFollow != null)
                {
                    cameraFollow.SetTarget(player.transform);
                }
            }
        }

        private void ClearCurrentFloor()
        {
            for (int i = 0; i < roomControllers.Count; i++)
            {
                DungeonRoomController ctrl = roomControllers[i];
                if (ctrl != null)
                {
                    ctrl.OnPlayerEnteredRoom -= HandleEnteredRoom;
                    ctrl.OnRoomCleared -= HandleRoomCleared;
                    ctrl.OnChestInteracted -= HandleChestInteracted;
                    ctrl.OnPotionInteracted -= HandlePotionInteracted;
                    ctrl.OnBuffAltarInteracted -= HandleBuffAltarInteracted;
                    ctrl.OnShopInteracted -= HandleShopInteracted;
                    ctrl.OnPortalInteracted -= HandlePortalInteracted;
                }
            }

            roomControllers.Clear();
            currentRoomController = null;

            if (currentFloorRoot != null)
            {
                Destroy(currentFloorRoot);
                currentFloorRoot = null;
            }
        }

        private void UpdateInteraction()
        {
            nearbyInteractPrompt = null;
            if (currentRoomController == null || player == null)
            {
                return;
            }

            nearbyInteractPrompt = currentRoomController.GetNearbyInteractPrompt(player.Position);
            if (!string.IsNullOrEmpty(nearbyInteractPrompt) && Input.GetKeyDown(KeyCode.E))
            {
                currentRoomController.TryInteract(player.Position);
            }
        }

        private void HandleEnteredRoom(DungeonRoomController ctrl)
        {
            currentRoomController = ctrl;
            if (session != null && session.CurrentFloorMap != null && ctrl.RoomNode != null)
            {
                session.CurrentFloorMap.MarkRoomVisited(ctrl.RoomNode.RoomId);
            }
        }

        private void HandleRoomCleared(DungeonRoomController ctrl)
        {
            if (session == null || ctrl.RoomNode == null)
            {
                return;
            }

            // 清房为主动道具充能
            if (session.BuffEngine != null)
            {
                session.BuffEngine.ChargeActivesOnRoomCleared();
            }

            if (ctrl.RoomNode.Type == RoomType.Boss)
            {
                int bonus = 60 + session.CurrentFloorIndex * 20;
                session.AddGold(bonus);
                ShowToast("Boss 已击败！掉落 Boss 宝箱、随机药剂与下一层传送门（+" + bonus + " 金币）", 3.2f);
            }
            else if (ctrl.RoomNode.Type == RoomType.Combat)
            {
                int bonus = 15 + session.CurrentFloorIndex * 5;
                session.AddGold(bonus);
                ShowToast("房间已清空！中央生成了宝箱（+" + bonus + " 金币）", 2.6f);
            }
        }

        private void HandleChestInteracted(DungeonRoomController ctrl, bool isBossChest)
        {
            OpenStandardBuffDraw(isBossChest ? "Boss 宝箱奖励" : "战斗宝箱奖励");
        }

        private void HandlePotionInteracted(DungeonRoomController ctrl, BossPotionDrop potion)
        {
            if (potion == null || session == null || session.BuffEngine == null || player == null)
            {
                return;
            }

            switch (potion.Kind)
            {
                case BossPotionKind.Heal:
                    player.Heal(player.MaxHp * 0.45f);
                    break;
                case BossPotionKind.AttackUp:
                    session.BuffEngine.Stats.AddMultiplicative(StatType.AttackDamage, 0.12f);
                    break;
                case BossPotionKind.DefenseUp:
                    session.BuffEngine.Stats.AddAdditive(StatType.DamageReduction, 0.06f);
                    player.AddShield(20f);
                    break;
                case BossPotionKind.MaxHpUp:
                    session.BuffEngine.Stats.AddAdditive(StatType.MaxHp, 25f);
                    player.SyncMaxHpFromStats(false);
                    break;
            }

            ShowToast("已使用 " + potion.DisplayName + "：" + potion.Description, 2.6f);
        }

        private void HandleResonanceBanner(ResonanceDef res)
        {
            if (res != null)
            {
                ShowToast("★ 双生共鸣激活：" + res.Name + " — " + res.Description, 3.6f);
            }
        }

        private void HandleSynergyBanner(SynergyDef syn)
        {
            if (syn != null)
            {
                ShowToast("✦ 以撒协同触发：" + syn.Name + " — " + syn.Description, 3.6f);
            }
        }

        private void HandlePermanentFamiliarGained()
        {
            if (familiarManager != null && player != null)
            {
                familiarManager.SpawnFamiliar(player.Position + Vector3.right * 1.2f, false, 0f);
            }
        }

        private void HandleGrantInvulnerability(float duration)
        {
            if (player != null)
            {
                player.GrantInvulnerability(duration);
                ShowToast("获得 " + Mathf.RoundToInt(duration) + " 秒无敌护盾！", 2.0f);
            }
        }

        private void HandleTeleportRandomRoom()
        {
            if (roomControllers.Count == 0 || player == null)
            {
                return;
            }

            DungeonRoomController target = roomControllers[UnityEngine.Random.Range(0, roomControllers.Count)];
            if (target == null) return;

            CharacterController cc = player.GetComponent<CharacterController>();
            if (cc != null) cc.enabled = false;
            player.transform.position = target.RoomCenter;
            if (cc != null) cc.enabled = true;
            ShowToast("传送至房间 #" + target.RoomNode.RoomId, 2.0f);
        }

        private void HandleRerollDrawRequested()
        {
            OpenStandardBuffDraw("重抽三选一");
        }

        private void EnsureFamiliarManager()
        {
            if (familiarManager == null)
            {
                familiarManager = GetComponent<FamiliarManager>();
                if (familiarManager == null)
                {
                    familiarManager = gameObject.AddComponent<FamiliarManager>();
                }
            }
        }

        private string GetMetaSavePath()
        {
            return Path.Combine(Application.persistentDataPath, "meta_save.json");
        }

        private void LoadMetaData()
        {
            string upgradesPath = Path.Combine(Application.streamingAssetsPath, "Config", "meta_upgrades.json");
            if (File.Exists(upgradesPath))
            {
                try
                {
                    metaService.LoadUpgradeDefsFromJson(File.ReadAllText(upgradesPath, Encoding.UTF8));
                }
                catch
                {
                    metaService.LoadBuiltInDefaults();
                }
            }
            else
            {
                metaService.LoadBuiltInDefaults();
            }

            string savePath = GetMetaSavePath();
            if (File.Exists(savePath))
            {
                try
                {
                    metaService.LoadSaveFromJson(File.ReadAllText(savePath, Encoding.UTF8));
                }
                catch (Exception ex)
                {
                    Debug.LogWarning("局外存档读取失败，将使用空档: " + ex.Message);
                }
            }
        }

        private void SaveMetaData()
        {
            try
            {
                File.WriteAllText(GetMetaSavePath(), metaService.SerializeSaveToJson(), Encoding.UTF8);
            }
            catch (Exception ex)
            {
                Debug.LogWarning("局外存档保存失败: " + ex.Message);
            }
        }

        private void SettleMetaRewards(bool victory)
        {
            if (session == null) return;
            lastEarnedSoulShards = metaService.RecordRunCompleted(session.CurrentFloorIndex, session.TotalKills, victory);
            SaveMetaData();
        }

        private void HandleBuffAltarInteracted(DungeonRoomController ctrl)
        {
            ctrl.MarkBuffRewardClaimed();
            OpenStandardBuffDraw("祭坛恩赐");
        }

        private void HandleShopInteracted(DungeonRoomController ctrl)
        {
            if (session == null || ctrl.RoomNode == null)
            {
                return;
            }

            activeShop = session.GetOrCreateShopInventory(ctrl.RoomNode.RoomId);
            pendingOffer = null;
            isAssemblyPanelOpen = false;
            RefreshTimeScale();
        }

        private void HandlePortalInteracted(DungeonRoomController ctrl)
        {
            AdvanceFloor();
        }

        private void HandleAnyActorKilled(ICombatActor victim, int killerId)
        {
            if (session != null && victim != null && victim.Team == CombatTeam.Enemy)
            {
                session.RecordEnemyKill(5 + session.CurrentFloorIndex * 2);
            }
        }

        private void SpawnExplosionVisual(Vector3 position, float radius, float damage)
        {
            GameObject vfx = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            vfx.name = "AoeExplosionVfx";
            Collider col = vfx.GetComponent<Collider>();
            if (col != null) Destroy(col);

            vfx.transform.position = new Vector3(position.x, 0.35f, position.z);
            float diameter = Mathf.Max(0.6f, radius * 2f);
            vfx.transform.localScale = new Vector3(diameter, 0.18f, diameter);

            Renderer r = vfx.GetComponent<Renderer>();
            if (r != null)
            {
                r.material.color = new Color(1f, 0.55f, 0.12f, 0.85f);
            }

            Destroy(vfx, 0.18f);
        }

        private void CloseAllModals()
        {
            pendingOffer = null;
            activeShop = null;
            isAssemblyPanelOpen = false;
            nearbyInteractPrompt = null;
        }

        private void RefreshTimeScale()
        {
            Time.timeScale = IsPausedForUi ? 0f : 1f;
        }

        private void LoadConfig()
        {
            string configDir = Path.Combine(Application.streamingAssetsPath, "Config");
            try
            {
                configDb = ConfigLoader.LoadFromDirectory(configDir);
                session = new RunSession(configDb);
            }
            catch (Exception ex)
            {
                loadError = "配置加载失败: " + ex.Message;
                Debug.LogError(loadError);
            }
        }

        private void ResolveReferences()
        {
            if (combatBridge == null) combatBridge = FindObjectOfType<CombatBridge>();
            if (projectilePool == null) projectilePool = FindObjectOfType<ProjectilePool>();
            if (player == null) player = FindObjectOfType<PlayerController>();
            if (cameraFollow == null) cameraFollow = FindObjectOfType<TopDownCameraFollow>();
        }

        private static string FormatReforgeError(ReforgeError err)
        {
            switch (err)
            {
                case ReforgeError.InsufficientGold: return "金币不足";
                case ReforgeError.NeedTwoDistinctItems: return "请选择 2 个不同的已拥有 Buff/部件";
                case ReforgeError.NoEligibleHigherRarityChoices: return "当前没有可抽取的更高稀有度条目";
                default: return "原料无效";
            }
        }
    }
}
