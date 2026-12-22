using System;
using System.Collections.Generic;
using AiRougue.Core.Buff.Engine;
using AiRougue.Core.Stats;
using AiRougue.Runtime.Assets;
using AiRougue.Runtime.Combat.Bridge;
using AiRougue.Runtime.Combat.Projectile;
using AiRougue.Runtime.Combat.Visual;
using UnityEngine;

namespace AiRougue.Runtime.Combat.Familiar
{
    /// <summary>
    /// 2D 纸片人召唤跟班/微型体实体：环绕跟随玩家并自动索敌射击，实时继承 BuffEngine.Stats 召唤物属性。
    /// </summary>
    public class FamiliarController : MonoBehaviour, ICombatActor
    {
        private CombatBridge bridge;
        private ProjectilePool projectilePool;
        private ICombatActor owner;
        private SpriteBillboard billboard;

        private int actorId;
        private bool isMicro;
        private float maxHp;
        private float currentHp;
        private float lifetimeRemaining;
        private bool hasLifetimeLimit;
        private float attackCooldown;
        private float orbitAngle;
        private bool isAlive;
        private bool initialized;

        private readonly List<ICombatActor> enemyBuffer = new List<ICombatActor>(16);
        public event Action<FamiliarController> OnDespawned;

        public int ActorId { get { return actorId; } }
        public CombatTeam Team { get { return CombatTeam.Familiar; } }
        public Vector3 Position { get { return transform.position; } }
        public float CurrentHp { get { return currentHp; } }
        public float MaxHp { get { return maxHp; } }
        public bool IsAlive { get { return isAlive && currentHp > 0f; } }
        public bool IsMicro { get { return isMicro; } }

        public void Initialize(
            CombatBridge combatBridge,
            ProjectilePool pool,
            ICombatActor ownerPlayer,
            bool micro,
            float durationSeconds,
            float initialAngle,
            AssetCatalog catalog = null)
        {
            bridge = combatBridge;
            projectilePool = pool;
            owner = ownerPlayer;
            isMicro = micro;
            orbitAngle = initialAngle;
            hasLifetimeLimit = durationSeconds > 0f;
            lifetimeRemaining = durationSeconds;

            BuffEngine engine = bridge != null ? bridge.BuffEngine : null;
            float baseHp = engine != null ? engine.Stats.GetFamiliarFinal(StatType.MaxHp) : 30f;
            maxHp = Mathf.Max(10f, isMicro ? baseHp * 0.45f : baseHp);
            currentHp = maxHp;
            isAlive = true;

            SetupVisual(catalog, engine);

            if (bridge != null)
            {
                actorId = bridge.AllocateActorId();
                bridge.RegisterActor(this);
                bridge.EmitSummon(actorId, Position, isMicro);
            }

            initialized = true;
        }

        private void SetupVisual(AssetCatalog catalog, BuffEngine engine)
        {
            float sizeMult = engine != null ? Mathf.Clamp(engine.Stats.GetFinal(StatType.FamiliarSize), 0.7f, 2.0f) : 1f;
            float scale = (isMicro ? 0.55f : 0.85f) * sizeMult;

            GameObject vis = new GameObject("Visual");
            vis.transform.SetParent(transform, false);
            vis.transform.localPosition = Vector3.zero;
            vis.transform.localScale = new Vector3(scale, scale, 1f);

            billboard = vis.AddComponent<SpriteBillboard>();
            string vid = isMicro ? "familiar_micro" : "familiar_main";
            Sprite sp = catalog != null
                ? catalog.GetVisualSprite(vid)
                : PlaceholderVisualFactory.GetStandingPlaceholder(vid);
            billboard.SetSprite(sp);
            billboard.SetBaseColor(isMicro ? new Color(0.70f, 1f, 0.80f, 1f) : new Color(0.55f, 0.88f, 1f, 1f));
        }

        private void Update()
        {
            if (!initialized || !isAlive || owner == null || !owner.IsAlive)
            {
                return;
            }

            float dt = Time.deltaTime;
            if (hasLifetimeLimit)
            {
                lifetimeRemaining -= dt;
                if (lifetimeRemaining <= 0f)
                {
                    DieAndCleanup();
                    return;
                }
            }

            BuffEngine engine = bridge != null ? bridge.BuffEngine : null;
            float moveSpeed = engine != null ? Mathf.Max(3.5f, engine.Stats.GetFamiliarFinal(StatType.MoveSpeed) * 1.4f) : 5f;
            float orbitRadius = isMicro ? 1.4f : 2.1f;
            orbitAngle += (isMicro ? 2.4f : 1.4f) * dt;

            Vector3 desired = owner.Position + new Vector3(Mathf.Cos(orbitAngle) * orbitRadius, 0f, Mathf.Sin(orbitAngle) * orbitRadius);
            desired.y = 0f;
            transform.position = Vector3.MoveTowards(transform.position, desired, moveSpeed * dt);

            if (attackCooldown > 0f)
            {
                attackCooldown -= dt;
                return;
            }

            TryFireAtNearestEnemy(engine);
        }

        private void TryFireAtNearestEnemy(BuffEngine engine)
        {
            if (bridge == null || projectilePool == null)
            {
                return;
            }

            float range = engine != null ? Mathf.Max(5f, engine.Stats.GetFamiliarFinal(StatType.Range)) : 7f;
            bridge.GetActorsInRadiusXZ(transform.position, range, CombatTeam.Enemy, enemyBuffer);
            if (enemyBuffer.Count == 0)
            {
                return;
            }

            ICombatActor nearest = null;
            float bestSqr = float.MaxValue;
            for (int i = 0; i < enemyBuffer.Count; i++)
            {
                ICombatActor e = enemyBuffer[i];
                if (e == null || !e.IsAlive) continue;
                Vector3 d = e.Position - transform.position;
                float sqr = d.x * d.x + d.z * d.z;
                if (sqr < bestSqr)
                {
                    bestSqr = sqr;
                    nearest = e;
                }
            }

            if (nearest == null)
            {
                return;
            }

            Vector3 aim = nearest.Position - transform.position;
            aim.y = 0f;
            if (aim.sqrMagnitude < 0.001f) return;
            aim.Normalize();

            if (billboard != null)
            {
                billboard.SetFacingRight(aim.x >= 0f);
            }

            float atkSpeed = engine != null ? Mathf.Max(0.6f, engine.Stats.GetFamiliarFinal(StatType.AttackSpeed)) : 1.2f;
            float dmg = engine != null ? Mathf.Max(3f, engine.Stats.GetFamiliarFinal(StatType.AttackDamage)) : 8f;
            if (isMicro) dmg *= 0.60f;
            float critChance = engine != null ? engine.Stats.GetFamiliarFinal(StatType.CritChance) : 0.05f;
            bool isCrit = UnityEngine.Random.value < critChance;
            if (isCrit) dmg *= 1.5f;

            attackCooldown = 1f / atkSpeed;

            // res_familiar（跟班齐射）：每次攻击发射 2 发
            int shotCount = engine != null && engine.Synergies.HasResonance("res_familiar") ? 2 : 1;
            float baseAngle = Mathf.Atan2(aim.x, aim.z) * Mathf.Rad2Deg;

            for (int s = 0; s < shotCount; s++)
            {
                float offsetAngle = shotCount == 2 ? (s == 0 ? -8f : 8f) : 0f;
                float rad = (baseAngle + offsetAngle) * Mathf.Deg2Rad;
                Vector3 dir = new Vector3(Mathf.Sin(rad), 0f, Mathf.Cos(rad));

                projectilePool.Spawn(new ProjectileSpawnData
                {
                    SourceActorId = owner.ActorId,
                    TargetTeam = CombatTeam.Enemy,
                    Origin = transform.position + Vector3.up * 0.5f,
                    Direction = dir,
                    Speed = 13f,
                    MaxRange = range + 1f,
                    Damage = dmg,
                    IsCrit = isCrit,
                    HitRadius = 0.30f,
                    AoeRadius = 0f,
                    Color = isMicro ? new Color(0.55f, 1f, 0.65f) : new Color(0.35f, 0.85f, 1f),
                    CombatBridge = bridge,
                    Pool = projectilePool,
                    IsFamiliarShot = true,
                    DisableSplitChain = true
                });
            }
        }

        public void ForceDespawn()
        {
            DieAndCleanup();
        }

        private void DieAndCleanup()
        {
            if (!isAlive)
            {
                return;
            }

            isAlive = false;
            if (bridge != null)
            {
                // v2.9：临时/微型跟班到期或死亡均广播 on_familiar_death（解决 T_familiar_death 死组合）
                bridge.EmitFamiliarDeath(actorId, Position);
                bridge.UnregisterActor(this);
            }

            if (OnDespawned != null)
            {
                OnDespawned(this);
            }

            gameObject.SetActive(false);
            Destroy(gameObject);
        }

        public void TakeDamage(float amount, int sourceActorId, bool isCrit, int projectileId = 0)
        {
            if (!isAlive || amount <= 0f) return;
            currentHp = Mathf.Max(0f, currentHp - amount);
            if (billboard != null) billboard.TriggerHitFlash(Color.red, 0.08f);
            if (currentHp <= 0f) DieAndCleanup();
        }

        public void Heal(float amount)
        {
            if (isAlive && amount > 0f) currentHp = Mathf.Min(maxHp, currentHp + amount);
        }

        public void AddShield(float amount) { }
        public void ApplyStun(float duration) { }

        private void OnDestroy()
        {
            if (bridge != null && actorId != 0)
            {
                bridge.UnregisterActor(this);
            }
        }
    }
}
