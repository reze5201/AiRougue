using AiRougue.Runtime.Assets;
using AiRougue.Runtime.Combat.Bridge;
using AiRougue.Runtime.Combat.Projectile;
using AiRougue.Runtime.Combat.Visual;
using UnityEngine;

namespace AiRougue.Runtime.Combat.Enemy
{
    /// <summary>
    /// 占位纸片敌人：简单追击 AI、近战/远程攻击、眩晕与死亡上报。
    /// </summary>
    public class EnemyController : MonoBehaviour, ICombatActor
    {
        private const float EnemyProjectileSpeed = 7f;
        private const float EnemyProjectileHitRadius = 0.35f;
        private static readonly Color EnemyProjectileColor = new Color(1f, 0.16f, 0.16f, 1f);

        private CombatBridge bridge;
        private ICombatActor targetPlayer;
        private ProjectilePool projectilePool;
        private string visualId;
        private SpriteBillboard billboard;

        private int actorId;
        private float maxHp;
        private float currentHp;
        private float currentShield;
        private float moveSpeed;
        private float attackDamage;
        private float attackRange;
        private float attackCooldown;
        private float attackCooldownRemaining;
        private float stunTimer;
        private bool isRanged;
        private bool isAlive;
        private bool initialized;

        public int ActorId
        {
            get { return actorId; }
        }

        public CombatTeam Team
        {
            get { return CombatTeam.Enemy; }
        }

        public Vector3 Position
        {
            get { return transform.position; }
        }

        public float CurrentHp
        {
            get { return currentHp; }
        }

        public float MaxHp
        {
            get { return maxHp; }
        }

        public bool IsAlive
        {
            get { return isAlive && currentHp > 0f; }
        }

        public void Initialize(
            CombatBridge bridge,
            ICombatActor targetPlayer,
            string visualId,
            float maxHp,
            float moveSpeed,
            float attackDamage,
            float attackRange,
            float attackCooldown,
            bool isRanged,
            ProjectilePool pool)
        {
            this.bridge = bridge;
            this.targetPlayer = targetPlayer;
            this.visualId = visualId;
            this.maxHp = Mathf.Max(1f, maxHp);
            this.currentHp = this.maxHp;
            this.currentShield = 0f;
            this.moveSpeed = Mathf.Max(0f, moveSpeed);
            this.attackDamage = Mathf.Max(0f, attackDamage);
            this.attackRange = Mathf.Max(0.1f, attackRange);
            this.attackCooldown = Mathf.Max(0.05f, attackCooldown);
            this.attackCooldownRemaining = 0f;
            this.stunTimer = 0f;
            this.isRanged = isRanged;
            this.projectilePool = pool;
            this.isAlive = true;
            this.initialized = true;

            EnsureVisual();

            if (this.bridge != null)
            {
                if (actorId == 0)
                {
                    actorId = this.bridge.AllocateActorId();
                }

                this.bridge.RegisterActor(this);
            }
        }

        private void EnsureVisual()
        {
            if (billboard == null)
            {
                billboard = GetComponentInChildren<SpriteBillboard>();
            }

            if (billboard == null)
            {
                GameObject visualObject = new GameObject("Visual");
                visualObject.transform.SetParent(transform, false);
                visualObject.transform.localPosition = Vector3.zero;
                billboard = visualObject.GetComponent<SpriteBillboard>();
                if (billboard == null)
                {
                    billboard = visualObject.AddComponent<SpriteBillboard>();
                }
            }

            billboard.SetSprite(PlaceholderVisualFactory.GetStandingPlaceholder(visualId));
        }

        private void Update()
        {
            if (!initialized || !IsAlive)
            {
                return;
            }

            float deltaTime = Time.deltaTime;
            if (attackCooldownRemaining > 0f)
            {
                attackCooldownRemaining = Mathf.Max(0f, attackCooldownRemaining - deltaTime);
            }

            if (stunTimer > 0f)
            {
                stunTimer -= deltaTime;
                if (stunTimer < 0f)
                {
                    stunTimer = 0f;
                }

                return;
            }

            if (targetPlayer == null || !targetPlayer.IsAlive)
            {
                return;
            }

            Vector3 toTarget = targetPlayer.Position - transform.position;
            toTarget.y = 0f;
            float distance = toTarget.magnitude;
            Vector3 direction = distance > 0.0001f ? toTarget / distance : Vector3.forward;

            if (distance > 0.0001f && billboard != null)
            {
                billboard.SetFacingRight(direction.x >= 0f);
            }

            if (distance > attackRange)
            {
                float speedMult = 1f;
                if (bridge != null && bridge.BuffEngine != null)
                {
                    speedMult *= bridge.BuffEngine.EnemySpeedMultiplier;
                    if (bridge.BuffEngine.HasActorStatus(actorId, AiRougue.Core.Buff.Element.StatusType.Slow))
                    {
                        speedMult *= 0.75f; // 冰减速 -25%
                    }
                }

                float step = Mathf.Min(moveSpeed * speedMult * deltaTime, distance - attackRange);
                if (step > 0f)
                {
                    transform.position += direction * step;
                    Vector3 grounded = transform.position;
                    grounded.y = 0f;
                    transform.position = grounded;
                }
            }

            if (distance <= attackRange && attackCooldownRemaining <= 0f)
            {
                PerformAttack(direction);
                attackCooldownRemaining = attackCooldown;
            }
        }

        private void PerformAttack(Vector3 direction)
        {
            if (isRanged)
            {
                if (projectilePool == null)
                {
                    return;
                }

                ProjectileSpawnData data = new ProjectileSpawnData();
                data.ProjectileId = 0;
                data.SourceActorId = actorId;
                data.TargetTeam = CombatTeam.Player;
                data.Origin = transform.position + Vector3.up * 0.6f;
                data.Direction = direction;
                data.Speed = EnemyProjectileSpeed;
                data.MaxRange = Mathf.Max(attackRange * 1.5f, 8f);
                data.Damage = attackDamage;
                data.IsCrit = false;
                data.HitRadius = EnemyProjectileHitRadius;
                data.AoeRadius = 0f;
                data.Color = EnemyProjectileColor;
                data.CombatBridge = bridge;
                projectilePool.Spawn(data);
            }
            else if (targetPlayer != null && targetPlayer.IsAlive)
            {
                targetPlayer.TakeDamage(attackDamage, actorId, false, 0);
            }
        }

        public void TakeDamage(float amount, int sourceActorId, bool isCrit, int projectileId = 0)
        {
            if (!IsAlive)
            {
                return;
            }

            float damage = Mathf.Max(0f, amount);
            if (damage <= 0f)
            {
                return;
            }

            float remaining = damage;
            if (currentShield > 0f)
            {
                float absorbed = Mathf.Min(currentShield, remaining);
                currentShield -= absorbed;
                remaining -= absorbed;
            }

            if (remaining > 0f)
            {
                currentHp = Mathf.Max(0f, currentHp - remaining);
            }

            bool died = currentHp <= 0f;
            if (died)
            {
                currentHp = 0f;
                isAlive = false;
            }

            if (billboard != null)
            {
                billboard.TriggerHitFlash(Color.red);
            }

            if (bridge != null)
            {
                bridge.EmitHit(sourceActorId, actorId, Position, damage, isCrit, projectileId);
            }

            if (died)
            {
                if (bridge != null)
                {
                    bridge.EmitKill(sourceActorId, this, Position);
                    bridge.UnregisterActor(this);
                }

                HandleDeath();
            }
        }

        public void Heal(float amount)
        {
            if (!IsAlive || amount <= 0f)
            {
                return;
            }

            currentHp = Mathf.Min(maxHp, currentHp + amount);
        }

        public void AddShield(float amount)
        {
            if (!IsAlive || amount <= 0f)
            {
                return;
            }

            currentShield += amount;
        }

        public void ApplyStun(float duration)
        {
            if (!IsAlive || duration <= 0f)
            {
                return;
            }

            stunTimer = Mathf.Max(stunTimer, duration);
        }

        private void HandleDeath()
        {
            gameObject.SetActive(false);
            PlaceholderCombatVisuals.DestroyObject(gameObject);
        }

        private void OnDestroy()
        {
            if (bridge != null && actorId != 0)
            {
                bridge.UnregisterActor(this);
            }
        }
    }
}
