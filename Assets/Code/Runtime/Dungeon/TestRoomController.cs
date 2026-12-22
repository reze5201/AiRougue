using System.Collections.Generic;
using AiRougue.Runtime.Combat.Bridge;
using AiRougue.Runtime.Combat.Enemy;
using AiRougue.Runtime.Combat.Player;
using AiRougue.Runtime.Combat.Projectile;
using UnityEngine;

namespace AiRougue.Runtime.Dungeon
{
    public enum RoomState
    {
        Idle = 0,
        InCombat = 1,
        Cleared = 2
    }

    /// <summary>
    /// 单房锁门清怪测试控制器：玩家进入后锁门刷怪，清空后开门，按 R 可重置重开。
    /// </summary>
    public class TestRoomController : MonoBehaviour
    {
        private const int MeleeEnemyCount = 3;
        private const int RangedEnemyCount = 2;

        [SerializeField] private int roomId = 1;
        [SerializeField] private GameObject[] doorBarriers = new GameObject[0];
        [SerializeField] private Transform[] spawnPoints = new Transform[0];
        [SerializeField] private Rect roomBounds = new Rect(-5f, -5f, 10f, 10f);
        [SerializeField] private CombatBridge combatBridge;
        [SerializeField] private ProjectilePool projectilePool;
        [SerializeField] private PlayerController player;

        private readonly List<EnemyController> spawnedEnemies = new List<EnemyController>(8);
        private RoomState state = RoomState.Idle;
        private int totalSpawned;
        private CombatBridge subscribedBridge;

        public int RoomId
        {
            get { return roomId; }
        }

        public RoomState State
        {
            get { return state; }
        }

        public int RemainingEnemies
        {
            get
            {
                int count = 0;
                for (int i = 0; i < spawnedEnemies.Count; i++)
                {
                    EnemyController enemy = spawnedEnemies[i];
                    if (enemy != null && enemy.IsAlive)
                    {
                        count++;
                    }
                }

                return count;
            }
        }

        public int TotalSpawned
        {
            get { return totalSpawned; }
        }

        private void Awake()
        {
            ResolveReferences();
            SetBarriersActive(false);
        }

        private void Start()
        {
            ResolveReferences();
            if (state == RoomState.Idle)
            {
                SetBarriersActive(false);
            }
        }

        private void OnEnable()
        {
            ResolveReferences();
        }

        private void OnDisable()
        {
            UnsubscribeBridge();
        }

        private void OnDestroy()
        {
            UnsubscribeBridge();
        }

        private void Update()
        {
            if (Input.GetKeyDown(KeyCode.R))
            {
                ResetRoom();
                return;
            }

            if (state != RoomState.Idle)
            {
                return;
            }

            if (player != null && player.IsAlive && ContainsXZ(player.Position))
            {
                StartEncounter();
            }
        }

        public void StartEncounter()
        {
            if (state == RoomState.InCombat)
            {
                return;
            }

            ResolveReferences();
            if (combatBridge == null || player == null)
            {
                Debug.LogWarning("TestRoomController 缺少 CombatBridge 或 PlayerController，无法开始战斗。");
                return;
            }

            ClearSpawnedEnemies();
            state = RoomState.InCombat;
            totalSpawned = 0;
            SetBarriersActive(true);

            combatBridge.EmitRoomEnter(player.ActorId, roomId, player.Position);

            SpawnWave();
            if (RemainingEnemies == 0)
            {
                CompleteRoom();
            }
        }

        public void ResetRoom()
        {
            ClearSpawnedEnemies();
            SetBarriersActive(false);
            state = RoomState.Idle;
            totalSpawned = 0;
            StartEncounter();
        }

        private void ResolveReferences()
        {
            if (combatBridge == null)
            {
                combatBridge = FindObjectOfType<CombatBridge>();
            }

            if (projectilePool == null)
            {
                projectilePool = FindObjectOfType<ProjectilePool>();
            }

            if (player == null)
            {
                player = FindObjectOfType<PlayerController>();
            }

            SubscribeBridge();
        }

        private void SubscribeBridge()
        {
            if (subscribedBridge == combatBridge)
            {
                return;
            }

            UnsubscribeBridge();
            if (combatBridge != null)
            {
                combatBridge.OnActorKilled += HandleActorKilled;
                subscribedBridge = combatBridge;
            }
        }

        private void UnsubscribeBridge()
        {
            if (subscribedBridge != null)
            {
                subscribedBridge.OnActorKilled -= HandleActorKilled;
                subscribedBridge = null;
            }
        }

        private void SpawnWave()
        {
            int spawnIndex = 0;
            for (int i = 0; i < MeleeEnemyCount; i++)
            {
                SpawnEnemy(false, spawnIndex);
                spawnIndex++;
            }

            for (int i = 0; i < RangedEnemyCount; i++)
            {
                SpawnEnemy(true, spawnIndex);
                spawnIndex++;
            }
        }

        private void SpawnEnemy(bool isRanged, int spawnIndex)
        {
            Vector3 spawnPosition = GetSpawnPosition(spawnIndex);
            GameObject enemyObject = new GameObject(isRanged ? "Enemy_Ranged" : "Enemy_Melee");
            enemyObject.transform.SetParent(transform, true);
            enemyObject.transform.position = new Vector3(spawnPosition.x, 0f, spawnPosition.z);

            EnemyController enemy = enemyObject.AddComponent<EnemyController>();
            if (isRanged)
            {
                enemy.Initialize(
                    combatBridge,
                    player,
                    "enemy_ranged",
                    30f,
                    2.4f,
                    6f,
                    6.5f,
                    1.8f,
                    true,
                    projectilePool);
            }
            else
            {
                enemy.Initialize(
                    combatBridge,
                    player,
                    "enemy_melee",
                    45f,
                    3f,
                    8f,
                    1.6f,
                    1.1f,
                    false,
                    projectilePool);
            }

            spawnedEnemies.Add(enemy);
            totalSpawned++;
        }

        private Vector3 GetSpawnPosition(int index)
        {
            if (spawnPoints != null && spawnPoints.Length > 0)
            {
                Transform point = spawnPoints[index % spawnPoints.Length];
                if (point != null)
                {
                    Vector3 position = point.position;
                    int cycle = index / spawnPoints.Length;
                    if (cycle > 0)
                    {
                        float angle = index * 47f * Mathf.Deg2Rad;
                        float offset = 0.75f * cycle;
                        position.x += Mathf.Cos(angle) * offset;
                        position.z += Mathf.Sin(angle) * offset;
                    }

                    position.y = 0f;
                    return position;
                }
            }

            Vector2 center = roomBounds.center;
            float radius = Mathf.Max(1f, Mathf.Min(roomBounds.width, roomBounds.height) * 0.25f);
            float fallbackAngle = (index * 72f + 30f) * Mathf.Deg2Rad;
            return new Vector3(
                center.x + Mathf.Cos(fallbackAngle) * radius,
                0f,
                center.y + Mathf.Sin(fallbackAngle) * radius);
        }

        private void HandleActorKilled(ICombatActor victim, int killerActorId)
        {
            if (state != RoomState.InCombat)
            {
                return;
            }

            EnemyController enemy = victim as EnemyController;
            if (enemy == null)
            {
                return;
            }

            if (!spawnedEnemies.Remove(enemy))
            {
                return;
            }

            if (RemainingEnemies == 0)
            {
                CompleteRoom();
            }
        }

        private void CompleteRoom()
        {
            state = RoomState.Cleared;
            SetBarriersActive(false);
        }

        private void ClearSpawnedEnemies()
        {
            for (int i = 0; i < spawnedEnemies.Count; i++)
            {
                EnemyController enemy = spawnedEnemies[i];
                if (enemy == null)
                {
                    continue;
                }

                if (combatBridge != null)
                {
                    combatBridge.UnregisterActor(enemy);
                }

                enemy.gameObject.SetActive(false);
                PlaceholderCombatVisuals.DestroyObject(enemy.gameObject);
            }

            spawnedEnemies.Clear();
        }

        private bool ContainsXZ(Vector3 position)
        {
            return position.x >= roomBounds.xMin
                && position.x <= roomBounds.xMax
                && position.z >= roomBounds.yMin
                && position.z <= roomBounds.yMax;
        }

        private void SetBarriersActive(bool active)
        {
            if (doorBarriers == null)
            {
                return;
            }

            for (int i = 0; i < doorBarriers.Length; i++)
            {
                GameObject barrier = doorBarriers[i];
                if (barrier != null)
                {
                    barrier.SetActive(active);
                }
            }
        }
    }
}
