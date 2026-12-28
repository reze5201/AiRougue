using System;
using System.Collections.Generic;
using AiRougue.Core.Combat;
using AiRougue.Core.V4.Data;
using AiRougue.Core.V4.Engine;
using AiRougue.Core.V4.OpenWorld;
using AiRougue.Runtime.Assets;
using AiRougue.Runtime.Combat.Visual;
using UnityEngine;

namespace AiRougue.Runtime.V4.Combat
{
    /// <summary>
    /// V4 战斗实体与对象池统一管理器：管理敌人池、骨偶随从池、弹幕池（严格执行 120 发我方 FIFO 硬上限）与地上掉落物。
    /// </summary>
    public sealed class V4CombatPoolManager : MonoBehaviour
    {
        private readonly List<V4EnemyActor> activeEnemies = new List<V4EnemyActor>(64);
        private readonly Stack<V4EnemyActor> enemyPool = new Stack<V4EnemyActor>(64);

        private readonly List<V4SummonActor> activeSummons = new List<V4SummonActor>(24);
        private readonly Stack<V4SummonActor> summonPool = new Stack<V4SummonActor>(24);

        private readonly List<V4ProjectileActor> activeFriendlyProjectiles = new List<V4ProjectileActor>(128);
        private readonly List<V4ProjectileActor> activeEnemyProjectiles = new List<V4ProjectileActor>(64);
        private readonly Stack<V4ProjectileActor> projectilePool = new Stack<V4ProjectileActor>(128);
        private readonly Stack<List<V4EnemyActor>> enemySnapshotPool = new Stack<List<V4EnemyActor>>(8);
        private readonly Stack<List<V4SummonActor>> summonSnapshotPool = new Stack<List<V4SummonActor>>(4);

        private readonly List<V4LootPickupActor> worldLoot = new List<V4LootPickupActor>(48);

        private AssetCatalog catalog;
        private V4PlayerController player;
        private V4PoisonRingPlanner ringPlanner;
        private bool isInLornTrialArena;
        private int nextActorId = 100;

        public IReadOnlyList<V4EnemyActor> ActiveEnemies { get { return activeEnemies; } }
        public IReadOnlyList<V4SummonActor> ActiveSummons { get { return activeSummons; } }
        public IReadOnlyList<V4LootPickupActor> WorldLoot { get { return worldLoot; } }

        public event Action<V4EnemyActor, bool> OnEnemyDied;
        public event Action<V4EnemyActor, float, bool, bool> OnAnyEnemyDamaged;
        public event Action<float> OnProjectileShieldGranted;
        public event Action<float> OnVampLeechTriggered;
        public event Action<V4SummonActor, bool> OnSummonDied;
        public event Action<V4SummonActor, float, int> OnSummonDamaged;
        public event Action<V4EnemyActor, V4Element> OnElementReactionTriggered;
        public event Action<V4EnemyActor, bool> OnPrimaryWeaponProjectileHit;
        public event Action<float, int, bool> OnPlayerDamagedByEnemy;
        public event Action<float, int> OnPlayerHitByBossShatter;

        public void Initialize(V4PlayerController playerCtrl, AssetCatalog assetCatalog)
        {
            player = playerCtrl;
            catalog = assetCatalog;
        }

        public void SetWorldBounds(V4PoisonRingPlanner planner, bool inLornTrial)
        {
            ringPlanner = planner;
            isInLornTrialArena = inLornTrial;
        }

        public bool IsPointInOriginSafeZone(Vector3 worldPos)
        {
            if (isInLornTrialArena || ringPlanner == null) return false;
            return ringPlanner.IsInsideOriginDesk(new Vec3(worldPos.x, 0f, worldPos.z));
        }

        public bool IsTargetValidForEnemy(V4EnemyTier tier, string regionId, Vector3 targetWorldPos)
        {
            if (isInLornTrialArena || ringPlanner == null) return true;
            Vec3 p = new Vec3(targetWorldPos.x, 0f, targetWorldPos.z);
            if (ringPlanner.IsInsideOriginDesk(p))
            {
                return false; // 地图中央起笔台为绝对安全区，所有敌人不得入内或追击
            }

            if (tier < V4EnemyTier.NightBoss && !string.IsNullOrEmpty(regionId))
            {
                return ringPlanner.IsPositionInsideRegion(p, regionId, 0f);
            }

            return true;
        }

        public Vector3 ClampEnemyPosition(V4EnemyTier tier, string regionId, Vector3 worldPos)
        {
            worldPos.y = 0f;
            if (isInLornTrialArena || ringPlanner == null) return worldPos;
            Vec3 p = new Vec3(worldPos.x, 0f, worldPos.z);
            Vec3 clamped = (tier < V4EnemyTier.NightBoss && !string.IsNullOrEmpty(regionId))
                ? ringPlanner.ClampPositionToRegion(p, regionId, 1.6f, 2.5f)
                : ringPlanner.ClampOutsideOriginDesk(p, 2.0f);
            return new Vector3(clamped.X, 0f, clamped.Z);
        }

        public V4EnemyActor SpawnEnemy(
            V4EnemyTier tier,
            string regionId,
            string campId,
            string displayName,
            string visualId,
            V4Element biomeElement,
            float maxHp,
            float speed,
            float damage,
            float range,
            float cooldown,
            bool isRanged,
            Vector3 pos)
        {
            Vector3 safePos = ClampEnemyPosition(tier, regionId, pos);
            V4EnemyActor enemy = enemyPool.Count > 0 ? enemyPool.Pop() : CreateEnemyObject();
            enemy.Activate(this, nextActorId++, tier, regionId, campId, displayName, visualId, biomeElement, maxHp, speed, damage, range, cooldown, isRanged, safePos, player != null ? player.transform : null, catalog);
            activeEnemies.Add(enemy);
            return enemy;
        }

        public V4SummonActor SpawnSummon(
            string carrierId,
            Vector3 pos,
            float lifetime,
            float damage,
            float maxHp = 22f,
            bool isDecoy = false,
            float decoyBoomDamage = 0f,
            float decoyBoomRadius = 3.6f,
            V4Element decoyBoomElement = V4Element.Earth)
        {
            V4SummonActor s = summonPool.Count > 0 ? summonPool.Pop() : CreateSummonObject();
            s.Activate(this, nextActorId++, carrierId, pos, lifetime, damage, catalog, maxHp, isDecoy, decoyBoomDamage, decoyBoomRadius, decoyBoomElement);
            activeSummons.Add(s);
            return s;
        }

        public V4SummonActor FindNearestDecoy(Vector3 pos, float maxRadius)
        {
            V4SummonActor best = null;
            float bestSqr = maxRadius * maxRadius;
            for (int i = 0; i < activeSummons.Count; i++)
            {
                V4SummonActor s = activeSummons[i];
                if (s == null || !s.IsAlive || !s.IsDecoy) continue;
                Vector3 d = s.transform.position - pos;
                float sqr = d.x * d.x + d.z * d.z;
                if (sqr < bestSqr)
                {
                    bestSqr = sqr;
                    best = s;
                }
            }
            return best;
        }

        /// <summary>
        /// 清理本局全部残留战斗实体（开新局、读档或返回标题时调用，避免幽灵敌人/弹幕/黑洞跨局残留）。
        /// </summary>
        public void ClearAllActive()
        {
            activeGravityWells.Clear();

            for (int i = activeEnemies.Count - 1; i >= 0; i--)
            {
                V4EnemyActor e = activeEnemies[i];
                if (e != null)
                {
                    e.HibernateToPool();
                    enemyPool.Push(e);
                }
            }
            activeEnemies.Clear();

            for (int i = activeSummons.Count - 1; i >= 0; i--)
            {
                V4SummonActor s = activeSummons[i];
                if (s != null)
                {
                    s.gameObject.SetActive(false);
                    summonPool.Push(s);
                }
            }
            activeSummons.Clear();

            for (int i = activeFriendlyProjectiles.Count - 1; i >= 0; i--)
            {
                V4ProjectileActor p = activeFriendlyProjectiles[i];
                if (p != null)
                {
                    p.gameObject.SetActive(false);
                    projectilePool.Push(p);
                }
            }
            activeFriendlyProjectiles.Clear();

            for (int i = activeEnemyProjectiles.Count - 1; i >= 0; i--)
            {
                V4ProjectileActor p = activeEnemyProjectiles[i];
                if (p != null)
                {
                    p.gameObject.SetActive(false);
                    projectilePool.Push(p);
                }
            }
            activeEnemyProjectiles.Clear();

            for (int i = worldLoot.Count - 1; i >= 0; i--)
            {
                if (worldLoot[i] != null) Destroy(worldLoot[i].gameObject);
            }
            worldLoot.Clear();
        }

        private readonly List<GravityWellZone> activeGravityWells = new List<GravityWellZone>(8);

        private sealed class GravityWellZone
        {
            public Vector3 Center;
            public float Radius;
            public float Remaining;
            public float TickCd;
            public float Damage;
            public V4Element Element;
        }

        private void Update()
        {
            if (activeGravityWells.Count == 0) return;
            float dt = Time.deltaTime;
            for (int i = activeGravityWells.Count - 1; i >= 0; i--)
            {
                GravityWellZone gw = activeGravityWells[i];
                gw.Remaining -= dt;
                gw.TickCd -= dt;
                float rSqr = gw.Radius * gw.Radius;
                for (int eIdx = activeEnemies.Count - 1; eIdx >= 0; eIdx--)
                {
                    V4EnemyActor e = activeEnemies[eIdx];
                    if (e == null || !e.IsAlive) continue;
                    Vector3 toC = gw.Center - e.transform.position;
                    toC.y = 0f;
                    if (toC.sqrMagnitude <= rSqr && toC.sqrMagnitude > 0.16f)
                    {
                        float pull = e.Tier >= V4EnemyTier.NightBoss ? 1.8f : 5.2f;
                        Vector3 pulled = e.transform.position + toC.normalized * (pull * dt);
                        e.transform.position = e.IsHeroLorn ? pulled : ClampEnemyPosition(e.Tier, e.RegionId, pulled);
                    }
                }
                if (gw.TickCd <= 0f)
                {
                    gw.TickCd = 0.32f;
                    AnimatedShaderVfx.SpawnShockwave(gw.Center, gw.Radius, new Color(0.28f, 0.22f, 0.42f, 1f), 0.24f);
                    ApplyAoeDamageToEnemies(gw.Center, gw.Radius, gw.Damage, gw.Element, 0f, true);
                }
                if (gw.Remaining <= 0f)
                {
                    activeGravityWells.RemoveAt(i);
                }
            }
        }

        public void SpawnGravityWell(Vector3 center, float radius, float duration, float tickDamage, V4Element elem)
        {
            center.y = 0f;
            activeGravityWells.Add(new GravityWellZone
            {
                Center = center, Radius = radius, Remaining = duration, TickCd = 0.12f, Damage = tickDamage, Element = elem
            });
            AnimatedShaderVfx.SpawnShockwave(center, radius, new Color(0.28f, 0.22f, 0.42f, 1f), 0.30f);
        }

        public bool HasEnemyNear(Vector3 pos, float radius)
        {
            return FindNearestEnemy(pos, radius) != null;
        }

        public void GrantPlayerShieldFromProjectile(float amount)
        {
            if (OnProjectileShieldGranted != null && amount > 0f) OnProjectileShieldGranted(amount);
        }

        public void NotifyVampLeech(float amount)
        {
            if (OnVampLeechTriggered != null && amount > 0f) OnVampLeechTriggered(amount);
        }

        public void NotifyEnemyDamaged(V4EnemyActor enemy, float dmg, bool isCrit, bool isWeak)
        {
            if (OnAnyEnemyDamaged != null && enemy != null) OnAnyEnemyDamaged(enemy, dmg, isCrit, isWeak);
        }

        public int ApplyLineBeamDamage(Vector3 start, Vector3 end, float width, float damage, V4Element elem, bool isCrit, out V4EnemyActor firstHit)
        {
            firstHit = null;
            start.y = 0f; end.y = 0f;
            Vector3 seg = end - start;
            float lenSq = Mathf.Max(0.0001f, seg.sqrMagnitude);
            float maxDist = width + 0.55f;
            List<V4EnemyActor> targets = RentEnemySnapshot();
            try
            {
                for (int i = 0; i < activeEnemies.Count; i++)
                {
                    V4EnemyActor e = activeEnemies[i];
                    if (e == null || !e.IsAlive) continue;
                    Vector3 ep = e.transform.position; ep.y = 0f;
                    float t = Mathf.Clamp01(Vector3.Dot(ep - start, seg) / lenSq);
                    Vector3 closest = start + seg * t;
                    if ((ep - closest).magnitude <= maxDist)
                    {
                        targets.Add(e);
                    }
                }

                int hits = 0;
                for (int i = 0; i < targets.Count; i++)
                {
                    V4EnemyActor e = targets[i];
                    if (e == null || !e.IsAlive) continue;
                    if (firstHit == null) firstHit = e;
                    hits++;
                    e.TakeDamage(damage, elem, isCrit, true);
                }
                return hits;
            }
            finally
            {
                ReturnEnemySnapshot(targets);
            }
        }

        public V4ProjectileActor SpawnProjectile(
            bool playerOwned,
            Vector3 origin,
            Vector3 dir,
            float speed,
            float maxRange,
            float damage,
            float hitRadius,
            int pierce,
            V4Element elem,
            Color color,
            int sourceActorId,
            bool isPrimaryWeaponShot = false,
            bool isCrit = false)
        {
            if (playerOwned && activeFriendlyProjectiles.Count >= V4SafetyGuard.MaxFriendlyProjectiles)
            {
                V4ProjectileActor oldest = activeFriendlyProjectiles[0];
                oldest.Recycle();
            }

            V4ProjectileActor p = projectilePool.Count > 0 ? projectilePool.Pop() : CreateProjectileObject();
            p.Activate(this, playerOwned, origin, dir, speed, maxRange, damage, hitRadius, pierce, elem, color, sourceActorId, isPrimaryWeaponShot, isCrit);
            if (playerOwned) activeFriendlyProjectiles.Add(p);
            else activeEnemyProjectiles.Add(p);
            return p;
        }

        public void NotifyPrimaryWeaponHit(V4EnemyActor target, bool isCrit)
        {
            if (OnPrimaryWeaponProjectileHit != null && target != null)
            {
                OnPrimaryWeaponProjectileHit(target, isCrit);
            }
        }

        public int ApplyMeleeConeDamage(Vector3 origin, Vector3 aimDir, float range, float halfAngleDeg, float damage, bool isCrit, out V4EnemyActor firstHit)
        {
            firstHit = null;
            Vector3 aim = aimDir;
            aim.y = 0f;
            if (aim.sqrMagnitude < 0.0001f) aim = Vector3.forward;
            aim.Normalize();
            float minDot = Mathf.Cos(halfAngleDeg * Mathf.Deg2Rad);
            float rSqr = (range + 0.55f) * (range + 0.55f);
            List<V4EnemyActor> targets = RentEnemySnapshot();
            try
            {
                for (int i = 0; i < activeEnemies.Count; i++)
                {
                    V4EnemyActor e = activeEnemies[i];
                    if (e == null || !e.IsAlive) continue;
                    Vector3 toEnemy = e.transform.position - origin;
                    toEnemy.y = 0f;
                    if (toEnemy.sqrMagnitude > rSqr) continue;
                    if (toEnemy.sqrMagnitude > 0.001f && Vector3.Dot(aim, toEnemy.normalized) < minDot) continue;
                    targets.Add(e);
                }

                int hitCount = 0;
                for (int i = 0; i < targets.Count; i++)
                {
                    V4EnemyActor e = targets[i];
                    if (e == null || !e.IsAlive) continue;
                    if (firstHit == null) firstHit = e;
                    hitCount++;
                    e.TakeDamage(damage, V4Element.None, isCrit, true);
                }
                return hitCount;
            }
            finally
            {
                ReturnEnemySnapshot(targets);
            }
        }

        public void SpawnEnemyRadialVolley(Vector3 origin, Vector3 forward, int count, float damage, int sourceActorId)
        {
            float baseAngle = Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg;
            float step = 360f / Mathf.Max(1, count);
            for (int i = 0; i < count; i++)
            {
                float rad = (baseAngle + i * step) * Mathf.Deg2Rad;
                Vector3 dir = new Vector3(Mathf.Sin(rad), 0f, Mathf.Cos(rad));
                SpawnProjectile(false, origin + Vector3.up * 0.6f, dir, 8.2f, 14f, damage, 0.42f, 0, V4Element.None, new Color(1f, 0.22f, 0.36f, 1f), sourceActorId);
            }
        }

        public void ClearEnemyProjectiles()
        {
            for (int i = activeEnemyProjectiles.Count - 1; i >= 0; i--)
            {
                activeEnemyProjectiles[i].Recycle();
            }
        }

        public void SpawnLootPickup(V4LootDrop drop, string label, Color glowColor, Vector3 pos)
        {
            GameObject go = new GameObject("Loot_" + drop.Kind);
            go.transform.SetParent(transform, false);
            V4LootPickupActor actor = go.AddComponent<V4LootPickupActor>();
            actor.Setup(drop, label, glowColor, pos);
            worldLoot.Add(actor);
        }

        public void RemoveLootPickup(V4LootPickupActor pickup)
        {
            if (pickup == null) return;
            worldLoot.Remove(pickup);
            Destroy(pickup.gameObject);
        }

        public V4EnemyActor FindNearestEnemy(Vector3 pos, float maxRadius)
        {
            V4EnemyActor best = null;
            float bestSqr = maxRadius * maxRadius;
            for (int i = 0; i < activeEnemies.Count; i++)
            {
                V4EnemyActor e = activeEnemies[i];
                if (e == null || !e.IsAlive) continue;
                Vector3 d = e.transform.position - pos;
                float sqr = d.x * d.x + d.z * d.z;
                if (sqr < bestSqr)
                {
                    bestSqr = sqr;
                    best = e;
                }
            }
            return best;
        }

        public V4EnemyActor FindEnemyInRadius(Vector3 pos, float radius, HashSet<int> excludeIds)
        {
            float rSqr = (radius + 0.55f) * (radius + 0.55f);
            for (int i = 0; i < activeEnemies.Count; i++)
            {
                V4EnemyActor e = activeEnemies[i];
                if (e == null || !e.IsAlive) continue;
                if (excludeIds != null && excludeIds.Contains(e.ActorId)) continue;
                Vector3 d = e.transform.position - pos;
                if (d.x * d.x + d.z * d.z <= rSqr) return e;
            }
            return null;
        }

        public int ApplyAoeDamageToEnemies(Vector3 center, float radius, float damage, V4Element elem, float rootDuration, bool canTriggerDeathEvent)
        {
            float rSqr = (radius + 0.5f) * (radius + 0.5f);
            float now = Time.time;
            List<V4EnemyActor> targets = RentEnemySnapshot();
            try
            {
                for (int i = 0; i < activeEnemies.Count; i++)
                {
                    V4EnemyActor e = activeEnemies[i];
                    if (e == null || !e.IsAlive) continue;
                    Vector3 d = e.transform.position - center;
                    if (d.x * d.x + d.z * d.z <= rSqr)
                    {
                        targets.Add(e);
                    }
                }

                int hits = 0;
                for (int i = 0; i < targets.Count; i++)
                {
                    V4EnemyActor e = targets[i];
                    if (e == null || !e.IsAlive) continue;
                    hits++;
                    if (rootDuration > 0f) e.ApplyControlAndElement(elem, rootDuration, now);
                    e.TakeDamage(damage, elem, false, canTriggerDeathEvent);
                }
                return hits;
            }
            finally
            {
                ReturnEnemySnapshot(targets);
            }
        }

        public void DetonateAllSummons(float baseDamage, float radius, V4Element elem)
        {
            int count = Mathf.Min(V4SafetyGuard.MaxDetonateSummonsPerCast, activeSummons.Count);
            if (count <= 0) return;
            List<V4SummonActor> targets = RentSummonSnapshot();
            try
            {
                for (int i = 0; i < count; i++)
                {
                    V4SummonActor s = activeSummons[i];
                    if (s != null && s.IsAlive) targets.Add(s);
                }
                for (int i = 0; i < targets.Count; i++)
                {
                    V4SummonActor s = targets[i];
                    if (s == null || !s.IsAlive) continue;
                    float dmg = i >= 3 ? baseDamage * 0.50f : baseDamage;
                    s.ForceDetonate(dmg, radius, elem);
                }
            }
            finally
            {
                ReturnSummonSnapshot(targets);
            }
        }

        private List<V4EnemyActor> RentEnemySnapshot()
        {
            List<V4EnemyActor> list = enemySnapshotPool.Count > 0 ? enemySnapshotPool.Pop() : new List<V4EnemyActor>(32);
            list.Clear();
            return list;
        }

        private void ReturnEnemySnapshot(List<V4EnemyActor> list)
        {
            if (list == null) return;
            list.Clear();
            enemySnapshotPool.Push(list);
        }

        private List<V4SummonActor> RentSummonSnapshot()
        {
            List<V4SummonActor> list = summonSnapshotPool.Count > 0 ? summonSnapshotPool.Pop() : new List<V4SummonActor>(16);
            list.Clear();
            return list;
        }

        private void ReturnSummonSnapshot(List<V4SummonActor> list)
        {
            if (list == null) return;
            list.Clear();
            summonSnapshotPool.Push(list);
        }

        public void HibernateCampEnemies(string campId)
        {
            for (int i = activeEnemies.Count - 1; i >= 0; i--)
            {
                V4EnemyActor e = activeEnemies[i];
                if (e != null && string.Equals(e.CampId, campId, StringComparison.Ordinal))
                {
                    e.HibernateToPool();
                    activeEnemies.RemoveAt(i);
                    enemyPool.Push(e);
                }
            }
        }

        public void NotifyEnemyDied(V4EnemyActor enemy, bool canTriggerDeathEvent)
        {
            activeEnemies.Remove(enemy);
            enemyPool.Push(enemy);
            if (OnEnemyDied != null) OnEnemyDied(enemy, canTriggerDeathEvent);
        }

        public void NotifySummonDied(V4SummonActor summon, bool emitDeathEvent)
        {
            activeSummons.Remove(summon);
            summonPool.Push(summon);
            if (OnSummonDied != null) OnSummonDied(summon, emitDeathEvent);
        }

        public void ReturnProjectileToPool(V4ProjectileActor p)
        {
            if (p.IsPlayerOwned) activeFriendlyProjectiles.Remove(p);
            else activeEnemyProjectiles.Remove(p);
            projectilePool.Push(p);
        }

        public V4SummonActor FindNearestSummon(Vector3 pos, float maxRadius)
        {
            V4SummonActor best = null;
            float bestSqr = maxRadius * maxRadius;
            for (int i = 0; i < activeSummons.Count; i++)
            {
                V4SummonActor s = activeSummons[i];
                if (s == null || !s.IsAlive) continue;
                Vector3 d = s.transform.position - pos;
                float sqr = d.x * d.x + d.z * d.z;
                if (sqr < bestSqr)
                {
                    bestSqr = sqr;
                    best = s;
                }
            }
            return best;
        }

        public bool CheckEnemyProjectileHitSummon(Vector3 pos, float hitRadius, float damage, int sourceActorId)
        {
            float rSqr = (hitRadius + 0.42f) * (hitRadius + 0.42f);
            for (int i = 0; i < activeSummons.Count; i++)
            {
                V4SummonActor s = activeSummons[i];
                if (s == null || !s.IsAlive) continue;
                Vector3 d = s.transform.position - pos;
                if (d.x * d.x + d.z * d.z <= rSqr)
                {
                    s.TakeDamage(damage, sourceActorId);
                    return true;
                }
            }
            return false;
        }

        public void NotifySummonDamaged(V4SummonActor summon, float damage, int sourceActorId)
        {
            if (OnSummonDamaged != null && summon != null) OnSummonDamaged(summon, damage, sourceActorId);
        }

        public void NotifyElementReaction(V4EnemyActor enemy, V4Element elem)
        {
            if (OnElementReactionTriggered != null && enemy != null) OnElementReactionTriggered(enemy, elem);
        }

        public bool CheckEnemyProjectileHitPlayer(Vector3 pos, float hitRadius, float damage, int sourceActorId)
        {
            if (player == null || !player.IsAlive) return false;
            Vector3 d = player.transform.position - pos;
            float r = hitRadius + 0.45f;
            if (d.x * d.x + d.z * d.z <= r * r)
            {
                DamagePlayerFromEnemy(damage, sourceActorId, false);
                return true;
            }
            return false;
        }

        public void DamagePlayerFromEnemy(float damage, int sourceActorId, bool isShatter)
        {
            if (player != null && IsPointInOriginSafeZone(player.transform.position))
            {
                return; // 中央起笔台绝对安全区免疫敌方伤害
            }
            if (OnPlayerDamagedByEnemy != null) OnPlayerDamagedByEnemy(damage, sourceActorId, isShatter);
        }

        public void ResolveBossShatterSlam(Vector3 center, float radius, float damage, int sourceActorId)
        {
            if (player == null || !player.IsAlive) return;
            if (IsPointInOriginSafeZone(player.transform.position)) return;
            Vector3 d = player.transform.position - center;
            if (d.x * d.x + d.z * d.z <= radius * radius)
            {
                if (OnPlayerHitByBossShatter != null) OnPlayerHitByBossShatter(damage, sourceActorId);
            }
        }

        private V4EnemyActor CreateEnemyObject()
        {
            GameObject go = new GameObject("V4Enemy");
            go.transform.SetParent(transform, false);
            go.SetActive(false);
            return go.AddComponent<V4EnemyActor>();
        }

        private V4SummonActor CreateSummonObject()
        {
            GameObject go = new GameObject("V4Summon");
            go.transform.SetParent(transform, false);
            go.SetActive(false);
            return go.AddComponent<V4SummonActor>();
        }

        private V4ProjectileActor CreateProjectileObject()
        {
            GameObject go = new GameObject("V4Projectile");
            go.transform.SetParent(transform, false);
            V4ProjectileActor p = go.AddComponent<V4ProjectileActor>();
            p.InitializeVisual();
            go.SetActive(false);
            return p;
        }
    }
}
