using AiRougue.Runtime.Assets;
using AiRougue.Runtime.Combat.Bridge;
using AiRougue.Runtime.Combat.Projectile;
using AiRougue.Runtime.Combat.Visual;
using UnityEngine;

namespace AiRougue.Runtime.Combat.Enemy
{
    /// <summary>
    /// 层 Boss 控制器（2D 放大纸片人 + 追击/弹幕齐射/冲锋交替行为）。
    /// </summary>
    public class BossController : MonoBehaviour, ICombatActor
    {
        private CombatBridge bridge;
        private ProjectilePool projectilePool;
        private ICombatActor targetPlayer;
        private SpriteBillboard billboard;

        private int actorId;
        private string bossName;
        private float maxHp;
        private float currentHp;
        private float moveSpeed;
        private float attackDamage;
        private float stunTimer;
        private bool isAlive;
        private bool initialized;

        private float patternTimer;
        private int patternIndex;
        private bool isDashing;
        private float dashTimer;
        private Vector3 dashDir;

        public int ActorId { get { return actorId; } }
        public CombatTeam Team { get { return CombatTeam.Enemy; } }
        public Vector3 Position { get { return transform.position; } }
        public float CurrentHp { get { return currentHp; } }
        public float MaxHp { get { return maxHp; } }
        public bool IsAlive { get { return isAlive && currentHp > 0f; } }
        public string BossName { get { return bossName; } }

        public void Initialize(
            CombatBridge combatBridge,
            ProjectilePool pool,
            ICombatActor player,
            string bossId,
            string displayName,
            float hpScale,
            float damageScale,
            AssetCatalog catalog = null)
        {
            bridge = combatBridge;
            projectilePool = pool;
            targetPlayer = player;
            bossName = string.IsNullOrEmpty(displayName) ? bossId : displayName;

            maxHp = 260f * Mathf.Max(0.5f, hpScale);
            currentHp = maxHp;
            moveSpeed = 3.2f;
            attackDamage = 14f * Mathf.Max(0.5f, damageScale);
            patternTimer = 1.4f;
            patternIndex = 0;
            isAlive = true;

            Vector3 pos = transform.position;
            pos.y = 0f;
            transform.position = pos;

            SetupVisual(bossId, catalog);

            if (bridge != null)
            {
                actorId = bridge.AllocateActorId();
                bridge.RegisterActor(this);
            }

            initialized = true;
        }

        private void SetupVisual(string visualId, AssetCatalog catalog)
        {
            GameObject visualGo = new GameObject("Visual");
            visualGo.transform.SetParent(transform, false);
            visualGo.transform.localPosition = Vector3.zero;
            visualGo.transform.localScale = new Vector3(2.2f, 2.2f, 1f);

            billboard = visualGo.AddComponent<SpriteBillboard>();
            Sprite sprite = catalog != null
                ? catalog.GetVisualSprite(visualId)
                : PlaceholderVisualFactory.GetStandingPlaceholder(visualId);
            billboard.SetSprite(sprite);
            billboard.SetBaseColor(new Color(1f, 0.72f, 0.72f, 1f));
        }

        private void Update()
        {
            if (!initialized || !isAlive || targetPlayer == null || !targetPlayer.IsAlive)
            {
                return;
            }

            float dt = Time.deltaTime;
            if (stunTimer > 0f)
            {
                stunTimer = Mathf.Max(0f, stunTimer - dt);
                return;
            }

            Vector3 toPlayer = targetPlayer.Position - transform.position;
            toPlayer.y = 0f;
            float dist = toPlayer.magnitude;
            Vector3 dir = dist > 0.001f ? toPlayer / dist : Vector3.forward;

            if (billboard != null && Mathf.Abs(dir.x) > 0.01f)
            {
                billboard.SetFacingRight(dir.x >= 0f);
            }

            if (isDashing)
            {
                dashTimer -= dt;
                MoveClamped(dashDir * (moveSpeed * 3.1f * dt));
                if (dist <= 1.35f)
                {
                    targetPlayer.TakeDamage(attackDamage * 1.15f, actorId, false, 0);
                    isDashing = false;
                }
                else if (dashTimer <= 0f)
                {
                    isDashing = false;
                }
                return;
            }

            // 常规缓步逼近
            if (dist > 2.6f)
            {
                MoveClamped(dir * (moveSpeed * dt));
            }

            patternTimer -= dt;
            if (patternTimer <= 0f)
            {
                if (patternIndex % 2 == 0)
                {
                    FireRadialVolley(dir, 8);
                    patternTimer = 2.2f;
                }
                else
                {
                    dashDir = dir;
                    dashTimer = 0.55f;
                    isDashing = true;
                    patternTimer = 2.0f;
                }

                patternIndex++;
            }
        }

        private void FireRadialVolley(Vector3 forwardDir, int count)
        {
            if (projectilePool == null || bridge == null)
            {
                return;
            }

            float baseAngle = Mathf.Atan2(forwardDir.x, forwardDir.z) * Mathf.Rad2Deg;
            float step = 360f / count;
            for (int i = 0; i < count; i++)
            {
                float rad = (baseAngle + step * i) * Mathf.Deg2Rad;
                Vector3 shotDir = new Vector3(Mathf.Sin(rad), 0f, Mathf.Cos(rad));
                ProjectileSpawnData data = new ProjectileSpawnData
                {
                    SourceActorId = actorId,
                    TargetTeam = CombatTeam.Player,
                    Origin = transform.position + Vector3.up * 0.7f,
                    Direction = shotDir,
                    Speed = 7.5f,
                    MaxRange = 13f,
                    Damage = attackDamage,
                    IsCrit = false,
                    HitRadius = 0.45f,
                    AoeRadius = 0f,
                    Color = new Color(1f, 0.2f, 0.35f, 1f),
                    CombatBridge = bridge
                };
                projectilePool.Spawn(data);
            }
        }

        private void MoveClamped(Vector3 delta)
        {
            Vector3 next = transform.position + delta;
            next.y = 0f;
            // 简单墙体防穿透检测
            if (!Physics.CheckSphere(next + Vector3.up * 0.8f, 0.65f))
            {
                transform.position = next;
            }
            else
            {
                isDashing = false;
            }
        }

        public void TakeDamage(float amount, int sourceActorId, bool isCrit, int projectileId = 0)
        {
            if (!isAlive)
            {
                return;
            }

            float dmg = Mathf.Max(0f, amount);
            if (dmg <= 0f)
            {
                return;
            }

            currentHp = Mathf.Max(0f, currentHp - dmg);
            bool died = currentHp <= 0f;
            if (died)
            {
                isAlive = false;
            }

            if (billboard != null)
            {
                billboard.TriggerHitFlash(isCrit ? Color.yellow : Color.white, 0.08f);
            }

            if (bridge != null)
            {
                bridge.EmitHit(sourceActorId, actorId, Position, dmg, isCrit, projectileId);
                if (died)
                {
                    bridge.EmitKill(sourceActorId, this, Position);
                    bridge.UnregisterActor(this);
                }
            }

            if (died)
            {
                gameObject.SetActive(false);
                Destroy(gameObject);
            }
        }

        public void Heal(float amount)
        {
            if (isAlive && amount > 0f)
            {
                currentHp = Mathf.Min(maxHp, currentHp + amount);
            }
        }

        public void AddShield(float amount)
        {
        }

        public void ApplyStun(float duration)
        {
            if (isAlive && duration > 0f)
            {
                // Boss 吃控时间减半
                stunTimer = Mathf.Max(stunTimer, duration * 0.5f);
            }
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
