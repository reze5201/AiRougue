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
        private RiggedCharacter2D characterRig;

        public int ActorId { get; private set; }
        public string SourceCarrierId { get; private set; }
        public float RemainingLifetime { get; private set; }
        public bool IsDecoy { get; private set; }
        public bool IsAlive { get { return gameObject.activeSelf && RemainingLifetime > 0f && currentHp > 0f; } }

        private float currentHp;
        private float attackDamage;
        private float attackCooldown;
        private bool explodeOnDeath;
        private float explodeDamage;
        private float explodeRadius;
        private V4Element explodeElement;

        public void Activate(
            V4CombatPoolManager poolManager,
            int actorId,
            string carrierId,
            Vector3 spawnPos,
            float lifetime,
            float damage,
            AssetCatalog catalog,
            float maxHp = 22f,
            bool isDecoy = false,
            float decoyBoomDamage = 0f,
            float decoyBoomRadius = 3.6f,
            V4Element decoyBoomElement = V4Element.Earth)
        {
            manager = poolManager;
            ActorId = actorId;
            SourceCarrierId = carrierId;
            RemainingLifetime = Mathf.Max(0.5f, lifetime);
            currentHp = Mathf.Max(1f, isDecoy ? maxHp * 1.4f : maxHp);
            attackDamage = Mathf.Max(6f, damage);
            attackCooldown = 0.25f;
            IsDecoy = isDecoy;
            explodeOnDeath = isDecoy && decoyBoomDamage > 0f;
            explodeDamage = decoyBoomDamage;
            explodeRadius = decoyBoomRadius;
            explodeElement = decoyBoomElement;

            spawnPos.y = 0f;
            transform.position = spawnPos;

            if (characterRig == null)
            {
                GameObject rigGo = new GameObject("RiggedVisual");
                rigGo.transform.SetParent(transform, false);
                characterRig = rigGo.AddComponent<RiggedCharacter2D>();
            }
            characterRig.Initialize(
                RigCharacterPreset.PaperMinion,
                isDecoy ? new Vector3(0.95f, 0.95f, 1f) : new Vector3(0.76f, 0.76f, 1f),
                RigWeaponVisualKind.EnemySpear);
            characterRig.SetStatusTint(isDecoy ? new Color(0.55f, 0.82f, 1f, 1f) : Color.white, isDecoy ? 0.32f : 0f);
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

            if (IsDecoy) return; // 墨影分身原地嘲讽吸引敌火，到期/被毁时自爆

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
                    if (characterRig != null) characterRig.SetFacingRight(dir.x >= 0f);
                }
                else if (attackCooldown <= 0f)
                {
                    attackCooldown = 0.75f;
                    target.TakeDamage(attackDamage, V4Element.Earth, false, true);
                    if (characterRig != null) characterRig.TriggerAttack(0, false, 0.24f);
                }
            }
        }

        public void ForceDetonate(float boomDamage, float radius, V4Element elem)
        {
            if (!IsAlive) return;
            explodeOnDeath = false; // 避免与殉爆指令重复爆炸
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
            if (characterRig != null) characterRig.TriggerHitFlash(Color.red, 0.09f);
            if (manager != null) manager.NotifySummonDamaged(this, damage, sourceActorId);
            if (currentHp <= 0f)
            {
                Die(true);
            }
        }

        public void Die(bool emitDeathEvent)
        {
            if (!gameObject.activeSelf) return;
            bool shouldExplode = explodeOnDeath;
            float boomDmg = explodeDamage;
            float boomRad = explodeRadius;
            V4Element boomEl = explodeElement;
            explodeOnDeath = false;
            currentHp = 0f;
            RemainingLifetime = 0f;
            gameObject.SetActive(false);
            if (shouldExplode && manager != null)
            {
                AnimatedShaderVfx.SpawnShockwave(transform.position, boomRad, new Color(0.45f, 0.78f, 1f, 1f), 0.28f);
                manager.ApplyAoeDamageToEnemies(transform.position, boomRad, boomDmg, boomEl, 0f, true);
            }
            if (manager != null) manager.NotifySummonDied(this, emitDeathEvent);
        }
    }
}
