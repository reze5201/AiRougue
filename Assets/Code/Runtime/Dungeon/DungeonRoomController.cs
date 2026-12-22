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
    /// <summary>
    /// 元气骑士式单个地牢房间控制器：
    /// 负责进房判定、战斗/Boss 房锁门刷怪与清怪开门，以及 Buff 祭坛/商店台/下一层传送门交互。
    /// </summary>
    public class DungeonRoomController : MonoBehaviour
    {
        private RoomNode roomNode;
        private FloorDef floorDef;
        private Rect roomBounds;
        private Vector3 roomCenter;
        private readonly List<GameObject> doorBarriers = new List<GameObject>(4);
        private readonly List<Vector3> spawnPositions = new List<Vector3>(8);
        private readonly List<ICombatActor> activeEnemies = new List<ICombatActor>(8);

        private GameObject interactableVisual;
        private Vector3 interactablePosition;
        private CombatBridge combatBridge;
        private ProjectilePool projectilePool;
        private PlayerController player;
        private AssetCatalog assetCatalog;

        private bool inCombat;
        private bool playerInside;
        private BossController activeBoss;

        public event Action<DungeonRoomController> OnPlayerEnteredRoom;
        public event Action<DungeonRoomController> OnRoomCleared;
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
            interactablePosition = center;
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

            float sqrDist = SqrDistanceXZ(playerPos, interactablePosition);
            if (sqrDist > 2.6f * 2.6f)
            {
                return null;
            }

            if (roomNode.Type == RoomType.BuffReward && !roomNode.RewardClaimed)
            {
                return "[E] 触碰 Buff 祭坛（三选一）";
            }

            if (roomNode.Type == RoomType.Shop)
            {
                return "[E] 打开商店与高阶重铸台";
            }

            if (roomNode.Type == RoomType.Boss && roomNode.Cleared)
            {
                return "[E] 踏入下一层传送门";
            }

            return null;
        }

        public bool TryInteract(Vector3 playerPos)
        {
            if (GetNearbyInteractPrompt(playerPos) == null)
            {
                return false;
            }

            if (roomNode.Type == RoomType.BuffReward && !roomNode.RewardClaimed)
            {
                if (OnBuffAltarInteracted != null)
                {
                    OnBuffAltarInteracted(this);
                }
                return true;
            }

            if (roomNode.Type == RoomType.Shop)
            {
                if (OnShopInteracted != null)
                {
                    OnShopInteracted(this);
                }
                return true;
            }

            if (roomNode.Type == RoomType.Boss && roomNode.Cleared)
            {
                if (OnPortalInteracted != null)
                {
                    OnPortalInteracted(this);
                }
                return true;
            }

            return false;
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

            if (roomNode != null && roomNode.Type == RoomType.Boss && interactableVisual != null)
            {
                interactableVisual.SetActive(true);
            }

            if (OnRoomCleared != null)
            {
                OnRoomCleared(this);
            }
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
