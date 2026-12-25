using AiRougue.Core.V4.Data;
using AiRougue.Runtime.Assets;
using AiRougue.Runtime.Combat.Visual;
using UnityEngine;

namespace AiRougue.Runtime.V4.Combat
{
    /// <summary>
    /// V4 骨偶随从实体（驱动 Build A 核裂变召唤循环：存活 3s~10s，死亡/到期时上报己方 OnUnitDeath）。
    /// </summary>
    public sealed class V4SummonActor : MonoBehaviour
    {
        private V4CombatPoolManager manager;
        private SpriteBillboard billboard;

        public int ActorId { get; private set; }
        public string SourceCarrierId { get; private set; }
        public float RemainingLifetime { get; private set; }
        public bool IsAlive { get { return gameObject.activeSelf && RemainingLifetime > 0f && currentHp > 0f; } }

        private float currentHp;
        private float attackDamage;
        private float attackCooldown;

        public void Activate(
            V4CombatPoolManager poolManager,
            int actorId,
            string carrierId,
            Vector3 spawnPos,
            float lifetime,
            float damage,
            AssetCatalog catalog)
        {
            manager = poolManager;
            ActorId = actorId;
            SourceCarrierId = carrierId;
            RemainingLifetime = Mathf.Max(0.5f, lifetime);
            currentHp = 22f;
            attackDamage = Mathf.Max(6f, damage);
            attackCooldown = 0.25f;

            spawnPos.y = 0f;
            transform.position = spawnPos;

            if (billboard == null)
            {
                GameObject vis = new GameObject("Visual");
                vis.transform.SetParent(transform, false);
                billboard = vis.AddComponent<SpriteBillboard>();
            }

            billboard.SetBaseScale(new Vector3(0.68f, 0.68f, 1f));
            bool hasReal = catalog != null && catalog.HasVisualSprite("familiar_micro");
            Sprite sp = catalog != null
                ? catalog.GetVisualSprite("familiar_micro")
                : PlaceholderVisualFactory.GetStandingPlaceholder("familiar_micro");
            billboard.SetSprite(sp);
            billboard.SetBaseColor(hasReal ? Color.white : new Color(0.65f, 1f, 0.85f, 1f));
            gameObject.SetActive(true);
        }

        private void Update()
        {
            if (!IsAlive || manager == null) return;
            float dt = Time.deltaTime;
            RemainingLifetime -= dt;
            if (RemainingLifetime <= 0f)
            {
                Die(true);
                return;
            }

            if (attackCooldown > 0f) attackCooldown -= dt;

            V4EnemyActor target = manager.FindNearestEnemy(transform.position, 14f);
            if (target != null)
            {
                Vector3 toTarget = target.transform.position - transform.position;
                toTarget.y = 0f;
                float dist = toTarget.magnitude;
                if (dist > 0.9f)
                {
                    Vector3 dir = toTarget / dist;
                    transform.position += dir * (5.2f * dt);
                    if (billboard != null) billboard.SetFacingRight(dir.x >= 0f);
                }
                else if (attackCooldown <= 0f)
                {
                    attackCooldown = 0.75f;
                    target.TakeDamage(attackDamage, V4Element.Earth, false, true);
                    if (billboard != null) billboard.TriggerAttackLunge(toTarget.normalized, 0.12f);
                }
            }
        }

        public void ForceDetonate(float boomDamage, float radius, V4Element elem)
        {
            if (!IsAlive) return;
            AnimatedShaderVfx.SpawnShockwave(transform.position, radius, new Color(1f, 0.45f, 0.12f, 1f), 0.28f);
            if (manager != null)
            {
                manager.ApplyAoeDamageToEnemies(transform.position, radius, boomDamage, elem, 0f, true);
            }

            Die(true);
        }

        public void TakeDamage(float damage, int sourceActorId)
        {
            if (!IsAlive || damage <= 0f) return;
            currentHp = Mathf.Max(0f, currentHp - damage);
            if (billboard != null) billboard.TriggerHitFlash(Color.red, 0.08f);
            if (manager != null) manager.NotifySummonDamaged(this, damage, sourceActorId);
            if (currentHp <= 0f)
            {
                Die(true);
            }
        }

        public void Die(bool emitDeathEvent)
        {
            if (!gameObject.activeSelf) return;
            currentHp = 0f;
            RemainingLifetime = 0f;
            gameObject.SetActive(false);
            if (manager != null) manager.NotifySummonDied(this, emitDeathEvent);
        }
    }
}
