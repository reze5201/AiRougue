using System;
using System.Collections.Generic;
using AiRougue.Core.Data;
using AiRougue.Core.Dungeon;
using AiRougue.Runtime.Assets;
using AiRougue.Runtime.Combat.Bridge;
using AiRougue.Runtime.Combat.Enemy;
using AiRougue.Runtime.Combat.Player;
using AiRougue.Runtime.Combat.Projectile;
using UnityEngine;

namespace AiRougue.Runtime.Dungeon
{
    public enum BossPotionKind
    {
        Heal = 0,
        AttackUp = 1,
        DefenseUp = 2,
        MaxHpUp = 3
    }

    public sealed class BossPotionDrop
    {
        public BossPotionKind Kind;
        public string DisplayName;
        public string Description;
        public Vector3 WorldPosition;
        public GameObject Visual;
        public bool Claimed;
    }

    /// <summary>
    /// 元气骑士式单个地牢房间控制器：
    /// 负责进房判定、战斗/Boss 房锁门刷怪与清怪开门、清房后生成宝箱（Boss 额外掉落 1 瓶随机基础能力药剂），
    /// 以及 Buff 祭坛/商店台/下一层传送门交互。
    /// </summary>
    public class DungeonRoomController : MonoBehaviour
    {
        private const float InteractRadius = 2.35f;

        private RoomNode roomNode;
        private FloorDef floorDef;
        private Rect roomBounds;
        private Vector3 roomCenter;
        private readonly List<GameObject> doorBarriers = new List<GameObject>(4);
        private readonly List<Vector3> spawnPositions = new List<Vector3>(8);
        private readonly List<ICombatActor> activeEnemies = new List<ICombatActor>(8);

        private GameObject interactableVisual;
        private Vector3 interactablePosition;
        private GameObject rewardChestVisual;
        private Vector3 rewardChestPosition;
        private bool hasRewardChest;
        private bool rewardChestClaimed;
        private bool isBossRewardChest;
        private BossPotionDrop bossPotion;

        private CombatBridge combatBridge;
        private ProjectilePool projectilePool;
        private PlayerController player;
        private AssetCatalog assetCatalog;

        private bool inCombat;
        private bool playerInside;
        private BossController activeBoss;

        public event Action<DungeonRoomController> OnPlayerEnteredRoom;
        public event Action<DungeonRoomController> OnRoomCleared;
        public event Action<DungeonRoomController, bool> OnChestInteracted;
        public event Action<DungeonRoomController, BossPotionDrop> OnPotionInteracted;
        public event Action<DungeonRoomController> OnBuffAltarInteracted;
        public event Action<DungeonRoomController> OnShopInteracted;
        public event Action<DungeonRoomController> OnPortalInteracted;

        public RoomNode RoomNode { get { return roomNode; } }
        public Vector3 RoomCenter { get { return roomCenter; } }
        public bool InCombat { get { return inCombat; } }
        public BossController ActiveBoss { get { return activeBoss; } }

        public int RemainingEnemies
        {
            get
            {
                int count = 0;
                for (int i = 0; i < activeEnemies.Count; i++)
                {
                    if (activeEnemies[i] != null && activeEnemies[i].IsAlive)
                    {
                        count++;
                    }
                }

                return count;
            }
        }

        public void Setup(
            RoomNode node,
            FloorDef floor,
            Vector3 center,
            Rect boundsXZ,
            List<GameObject> barriers,
            List<Vector3> spawns,
            GameObject centerInteractable,
            CombatBridge bridge,
            ProjectilePool pool,
            PlayerController playerController,
            AssetCatalog catalog)
        {
            roomNode = node;
            floorDef = floor;
            roomCenter = center;
            roomBounds = boundsXZ;
            doorBarriers.Clear();
            if (barriers != null)
            {
                doorBarriers.AddRange(barriers);
            }

            spawnPositions.Clear();
            if (spawns != null)
            {
                spawnPositions.AddRange(spawns);
            }

            interactableVisual = centerInteractable;
            interactablePosition = centerInteractable != null ? centerInteractable.transform.position : center;
            combatBridge = bridge;
            projectilePool = pool;
            player = playerController;
            assetCatalog = catalog;

            SetDoorsLocked(false);

            // Boss 房的传送门在击杀 Boss 后才亮起
            if (roomNode.Type == RoomType.Boss && interactableVisual != null)
            {
                interactableVisual.SetActive(false);
            }

            if (combatBridge != null)
            {
                combatBridge.OnActorKilled += HandleActorKilled;
            }
        }

        private void OnDestroy()
        {
            if (combatBridge != null)
            {
                combatBridge.OnActorKilled -= HandleActorKilled;
            }
        }

        private void Update()
        {
            if (roomNode == null || player == null || !player.IsAlive)
            {
                return;
            }

            bool nowInside = ContainsXZ(player.Position);
            if (nowInside && !playerInside)
            {
                playerInside = true;
                if (OnPlayerEnteredRoom != null)
                {
                    OnPlayerEnteredRoom(this);
                }

                if (!roomNode.Cleared && !inCombat
                    && (roomNode.Type == RoomType.Combat || roomNode.Type == RoomType.Boss))
                {
                    BeginEncounter();
                }
            }
            else if (!nowInside && playerInside)
            {
                playerInside = false;
            }
        }

        public string GetNearbyInteractPrompt(Vector3 playerPos)
        {
            if (roomNode == null || inCombat)
            {
                return null;
            }

            int bestKind;
            string prompt;
            if (FindBestNearbyInteractable(playerPos, out bestKind, out prompt))
            {
                return prompt;
            }

            return null;
        }

        public bool TryInteract(Vector3 playerPos)
        {
            if (roomNode == null || inCombat)
            {
                return false;
            }

            int bestKind;
            string ignored;
            if (!FindBestNearbyInteractable(playerPos, out bestKind, out ignored))
            {
                return false;
            }

            switch (bestKind)
            {
                case 1: // 宝箱（战斗房 / Boss 房）
                    rewardChestClaimed = true;
                    if (rewardChestVisual != null)
                    {
                        rewardChestVisual.SetActive(false);
                    }

                    if (OnChestInteracted != null)
                    {
                        OnChestInteracted(this, isBossRewardChest);
                    }
                    return true;

                case 2: // Boss 随机药剂
                    if (bossPotion != null && !bossPotion.Claimed)
                    {
                        bossPotion.Claimed = true;
                        if (bossPotion.Visual != null)
                        {
                            bossPotion.Visual.SetActive(false);
                        }

                        if (OnPotionInteracted != null)
                        {
                            OnPotionInteracted(this, bossPotion);
                        }
                        return true;
                    }
                    return false;

                case 3: // Buff 祭坛
                    if (OnBuffAltarInteracted != null)
                    {
                        OnBuffAltarInteracted(this);
                    }
                    return true;

                case 4: // 商店
                    if (OnShopInteracted != null)
                    {
                        OnShopInteracted(this);
                    }
                    return true;

                case 5: // Boss 下一层传送门
                    if (OnPortalInteracted != null)
                    {
                        OnPortalInteracted(this);
                    }
                    return true;
            }

            return false;
        }

        private bool FindBestNearbyInteractable(Vector3 playerPos, out int bestKind, out string prompt)
        {
            bestKind = 0;
            prompt = null;
            float maxSqr = InteractRadius * InteractRadius;
            float bestSqr = maxSqr;

            // 1. 战斗 / Boss 宝箱
            if (hasRewardChest && !rewardChestClaimed)
            {
                float d = SqrDistanceXZ(playerPos, rewardChestPosition);
                if (d <= bestSqr)
                {
                    bestSqr = d;
                    bestKind = 1;
                    prompt = isBossRewardChest
                        ? "[E] 拾取 Boss 宝箱（三选一 Buff）"
                        : "[E] 拾取宝箱（三选一 Buff）";
                }
            }

            // 2. Boss 随机基础能力药剂（仅 1 瓶）
            if (bossPotion != null && !bossPotion.Claimed)
            {
                float d = SqrDistanceXZ(playerPos, bossPotion.WorldPosition);
                if (d <= bestSqr)
                {
                    bestSqr = d;
                    bestKind = 2;
                    prompt = "[E] 拾取 " + bossPotion.DisplayName + "（" + bossPotion.Description + "）";
                }
            }

            // 3. 房间原有中心交互台（祭坛 / 商店 / 传送门）
            float centerSqr = SqrDistanceXZ(playerPos, interactablePosition);
            if (centerSqr <= bestSqr)
            {
                if (roomNode.Type == RoomType.BuffReward && !roomNode.RewardClaimed)
                {
                    bestKind = 3;
                    prompt = "[E] 触碰 Buff 祭坛（三选一）";
                }
                else if (roomNode.Type == RoomType.Shop)
                {
                    bestKind = 4;
                    prompt = "[E] 打开商店与高阶重铸台";
                }
                else if (roomNode.Type == RoomType.Boss && roomNode.Cleared)
                {
                    bestKind = 5;
                    prompt = "[E] 踏入下一层传送门";
                }
            }

            return bestKind != 0;
        }

        public void MarkBuffRewardClaimed()
        {
            if (roomNode != null)
            {
                roomNode.RewardClaimed = true;
            }

            if (interactableVisual != null)
            {
                interactableVisual.SetActive(false);
            }
        }

        private void BeginEncounter()
        {
            inCombat = true;
            activeEnemies.Clear();
            SetDoorsLocked(true);

            if (combatBridge != null && player != null)
            {
                combatBridge.EmitRoomEnter(player.ActorId, roomNode.RoomId, player.Position);
            }

            if (roomNode.Type == RoomType.Boss)
            {
                SpawnBoss();
            }
            else
            {
                SpawnCombatWave();
            }

            if (RemainingEnemies == 0)
            {
                CompleteEncounter();
            }
        }

        private void SpawnCombatWave()
        {
            float hpScale = floorDef != null ? floorDef.EnemyHpScale : 1f;
            float dmgScale = floorDef != null ? floorDef.EnemyDamageScale : 1f;
            int enemyCount = Mathf.Clamp(3 + (floorDef != null ? floorDef.FloorIndex : 1), 4, 8);

            for (int i = 0; i < enemyCount; i++)
            {
                Vector3 pos = spawnPositions.Count > 0
                    ? spawnPositions[i % spawnPositions.Count]
                    : roomCenter + new Vector3(UnityEngine.Random.Range(-4f, 4f), 0f, UnityEngine.Random.Range(-3f, 3f));

                bool isRanged = (i % 3 == 2);
                GameObject go = new GameObject((isRanged ? "RangedEnemy_" : "MeleeEnemy_") + roomNode.RoomId + "_" + i);
                go.transform.SetParent(transform, true);
                go.transform.position = pos;

                EnemyController enemy = go.AddComponent<EnemyController>();
                if (isRanged)
                {
                    enemy.Initialize(
                        combatBridge,
                        player,
                        "enemy_ranged",
                        35f * hpScale,
                        2.7f,
                        7f * dmgScale,
                        6.8f,
                        1.7f,
                        true,
                        projectilePool);
                }
                else
                {
                    enemy.Initialize(
                        combatBridge,
                        player,
                        "enemy_melee",
                        50f * hpScale,
                        3.5f,
                        9f * dmgScale,
                        1.4f,
                        1.15f,
                        false,
                        projectilePool);
                }

                activeEnemies.Add(enemy);
            }
        }

        private void SpawnBoss()
        {
            float hpScale = floorDef != null ? floorDef.EnemyHpScale : 1f;
            float dmgScale = floorDef != null ? floorDef.EnemyDamageScale : 1f;
            string bossId = floorDef != null ? floorDef.BossId : "boss_floor_1";
            string bossTitle = floorDef != null ? (floorDef.Name + " 守卫者") : "地牢领主";

            GameObject go = new GameObject("Boss_" + bossId);
            go.transform.SetParent(transform, true);
            go.transform.position = roomCenter;

            BossController boss = go.AddComponent<BossController>();
            boss.Initialize(combatBridge, projectilePool, player, bossId, bossTitle, hpScale, dmgScale, assetCatalog);
            activeBoss = boss;
            activeEnemies.Add(boss);
        }

        private void HandleActorKilled(ICombatActor victim, int killerId)
        {
            if (!inCombat || victim == null)
            {
                return;
            }

            bool belongsHere = false;
            for (int i = 0; i < activeEnemies.Count; i++)
            {
                if (activeEnemies[i] == victim)
                {
                    belongsHere = true;
                    break;
                }
            }

            if (!belongsHere)
            {
                return;
            }

            if (RemainingEnemies == 0)
            {
                CompleteEncounter();
            }
        }

        private void CompleteEncounter()
        {
            inCombat = false;
            activeBoss = null;
            if (roomNode != null)
            {
                roomNode.Cleared = true;
            }

            SetDoorsLocked(false);

            if (roomNode != null && roomNode.Type == RoomType.Combat)
            {
                SpawnRewardChest(roomCenter, false);
            }
            else if (roomNode != null && roomNode.Type == RoomType.Boss)
            {
                if (interactableVisual != null)
                {
                    interactableVisual.SetActive(true);
                }

                SpawnRewardChest(roomCenter + new Vector3(-2.4f, 0f, -0.8f), true);
                SpawnRandomBossPotion(roomCenter + new Vector3(2.4f, 0f, -0.8f));
            }

            if (OnRoomCleared != null)
            {
                OnRoomCleared(this);
            }
        }

        private void SpawnRewardChest(Vector3 worldPos, bool isBoss)
        {
            hasRewardChest = true;
            rewardChestClaimed = false;
            isBossRewardChest = isBoss;
            rewardChestPosition = new Vector3(worldPos.x, 0f, worldPos.z);

            GameObject prefab = null;
            if (assetCatalog != null)
            {
                if (isBoss && !assetCatalog.TryGetPrefab("prop_boss_chest", out prefab))
                {
                    assetCatalog.TryGetPrefab("prop_chest", out prefab);
                }
                else if (!isBoss)
                {
                    assetCatalog.TryGetPrefab("prop_chest", out prefab);
                }
            }

            if (prefab != null)
            {
                rewardChestVisual = Instantiate(prefab, transform, true);
                rewardChestVisual.name = isBoss ? "BossRewardChest" : "CombatRewardChest";
                rewardChestVisual.transform.position = rewardChestPosition;
            }
            else
            {
                Color color = isBoss ? new Color(1f, 0.48f, 0.12f) : new Color(0.96f, 0.78f, 0.18f);
                rewardChestVisual = CreateDropVisual(
                    PrimitiveType.Cube,
                    isBoss ? "BossRewardChest" : "CombatRewardChest",
                    rewardChestPosition + new Vector3(0f, 0.45f, 0f),
                    isBoss ? new Vector3(1.35f, 0.9f, 1.05f) : new Vector3(1.1f, 0.75f, 0.85f),
                    color);
            }
        }

        private void SpawnRandomBossPotion(Vector3 worldPos)
        {
            BossPotionKind kind = (BossPotionKind)UnityEngine.Random.Range(0, 4);
            string name;
            string desc;
            Color color;
            switch (kind)
            {
                case BossPotionKind.Heal:
                    name = "生命恢复药剂";
                    desc = "回复 45% 最大生命";
                    color = new Color(0.25f, 0.92f, 0.35f);
                    break;
                case BossPotionKind.AttackUp:
                    name = "狂暴力量药剂";
                    desc = "攻击力 +12%";
                    color = new Color(0.95f, 0.25f, 0.22f);
                    break;
                case BossPotionKind.DefenseUp:
                    name = "铁壁防御药剂";
                    desc = "减伤 +6%，护盾 +20";
                    color = new Color(0.28f, 0.62f, 1f);
                    break;
                default:
                    name = "活力源泉药剂";
                    desc = "最大生命 +25 并等量回复";
                    color = new Color(0.95f, 0.42f, 0.85f);
                    break;
            }

            Vector3 pos = new Vector3(worldPos.x, 0f, worldPos.z);
            GameObject visual = null;
            GameObject prefab;
            if (assetCatalog != null && assetCatalog.TryGetPrefab("prop_potion", out prefab) && prefab != null)
            {
                visual = Instantiate(prefab, transform, true);
                visual.name = "BossPotion_" + kind;
                visual.transform.position = pos;
            }
            else
            {
                visual = CreateDropVisual(
                    PrimitiveType.Cylinder,
                    "BossPotion_" + kind,
                    pos + new Vector3(0f, 0.45f, 0f),
                    new Vector3(0.55f, 0.45f, 0.55f),
                    color);
            }

            bossPotion = new BossPotionDrop
            {
                Kind = kind,
                DisplayName = name,
                Description = desc,
                WorldPosition = pos,
                Visual = visual,
                Claimed = false
            };
        }

        private GameObject CreateDropVisual(PrimitiveType type, string name, Vector3 worldPos, Vector3 scale, Color color)
        {
            GameObject go = GameObject.CreatePrimitive(type);
            go.name = name;
            go.transform.SetParent(transform, true);
            go.transform.position = worldPos;
            go.transform.localScale = scale;

            Collider col = go.GetComponent<Collider>();
            if (col != null)
            {
                Destroy(col);
            }

            Renderer r = go.GetComponent<Renderer>();
            if (r != null)
            {
                Shader shader = Shader.Find("Standard");
                if (shader != null)
                {
                    Material mat = new Material(shader);
                    mat.color = color;
                    r.sharedMaterial = mat;
                }
            }

            return go;
        }

        private void SetDoorsLocked(bool locked)
        {
            for (int i = 0; i < doorBarriers.Count; i++)
            {
                if (doorBarriers[i] != null)
                {
                    doorBarriers[i].SetActive(locked);
                }
            }
        }

        private bool ContainsXZ(Vector3 pos)
        {
            return pos.x >= roomBounds.xMin && pos.x <= roomBounds.xMax
                && pos.z >= roomBounds.yMin && pos.z <= roomBounds.yMax;
        }

        private static float SqrDistanceXZ(Vector3 a, Vector3 b)
        {
            float dx = a.x - b.x;
            float dz = a.z - b.z;
            return dx * dx + dz * dz;
        }
    }
}
