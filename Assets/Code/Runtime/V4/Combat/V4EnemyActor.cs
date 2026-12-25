using System;
using AiRougue.Core.V4.Data;
using AiRougue.Runtime.Assets;
using AiRougue.Runtime.Combat.Visual;
using UnityEngine;

namespace AiRougue.Runtime.V4.Combat
{
    public enum V4EnemyTier
    {
        Normal = 0,
        Elite = 1,
        NightBoss = 2,
        FinalBoss = 3
    }

    /// <summary>
    /// V4 对象池化敌人实体：
    /// 1. 通过 AssetCatalog 加载 2D 纸片人立绘与 SpriteBillboard 程序化动效；
    /// 2. 带轻量局部避障转向（防止在大平原石柱/树木处卡死）；
    /// 3. 终局 Boss 自带红圈预警“破妄重击”（命中直接击碎玩家无敌并施加 2s 封锁）。
    /// </summary>
    public sealed class V4EnemyActor : MonoBehaviour
    {
        private V4CombatPoolManager manager;
        private Transform playerTransform;
        private SpriteBillboard billboard;

        public int ActorId { get; private set; }
        public V4EnemyTier Tier { get; private set; }
        public string RegionId { get; private set; }
        public string CampId { get; private set; }
        public string DisplayName { get; private set; }
        public V4Element BiomeElement { get; private set; }
        public V4Element PreStatusElement { get; private set; }
        public float MaxHp { get; private set; }
        public float CurrentHp { get; private set; }
        public bool IsAlive { get { return gameObject.activeSelf && CurrentHp > 0f; } }

        private float moveSpeed;
        private float attackDamage;
        private float attackRange;
        private float attackCooldown;
        private float attackTimer;
        private bool isRanged;
        private float rootTimer;
        private float controlImmuneUntil;
        private float bossPatternTimer;
        private float shatterWindupTimer;
        private bool isChargingShatter;
        private bool isEnraged;
        private Vector3 shatterCenter;
        private GameObject shatterTelegraphGo;

        public bool IsEnraged { get { return isEnraged; } }

        public void Activate(
            V4CombatPoolManager poolManager,
            int actorId,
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
            bool ranged,
            Vector3 spawnPos,
            Transform player,
            AssetCatalog catalog)
        {
            manager = poolManager;
            ActorId = actorId;
            Tier = tier;
            RegionId = regionId;
            CampId = campId;
            DisplayName = displayName;
            BiomeElement = biomeElement;
            PreStatusElement = V4Element.None;
            MaxHp = Mathf.Max(10f, maxHp);
            CurrentHp = MaxHp;
            moveSpeed = speed;
            attackDamage = damage;
            attackRange = range;
            attackCooldown = cooldown;
            attackTimer = UnityEngine.Random.Range(0.2f, 0.7f);
            isRanged = ranged;
            rootTimer = 0f;
            controlImmuneUntil = 0f;
            bossPatternTimer = 2.4f;
            isChargingShatter = false;
            isEnraged = false;
            shatterWindupTimer = 0f;
            ClearShatterTelegraph();

            playerTransform = player;
            spawnPos.y = 0f;
            transform.position = spawnPos;

            float scale = 1.0f;
            if (tier == V4EnemyTier.Elite) scale = 1.38f;
            else if (tier == V4EnemyTier.NightBoss) scale = 2.0f;
            else if (tier == V4EnemyTier.FinalBoss) scale = 2.45f;

            EnsureVisual(visualId, scale, catalog);
            gameObject.SetActive(true);
        }

        private void EnsureVisual(string visualId, float scale, AssetCatalog catalog)
        {
            if (billboard == null)
            {
                GameObject vis = new GameObject("Visual");
                vis.transform.SetParent(transform, false);
                billboard = vis.AddComponent<SpriteBillboard>();
            }

            billboard.SetBaseScale(new Vector3(scale, scale, 1f));
            bool hasRealArt = catalog != null && catalog.HasVisualSprite(visualId);
            Sprite sp = catalog != null
                ? catalog.GetVisualSprite(visualId)
                : PlaceholderVisualFactory.GetStandingPlaceholder(visualId);
            billboard.SetSprite(sp);

            if (hasRealArt)
            {
                Color tint = Tier == V4EnemyTier.Elite ? new Color(1f, 0.94f, 0.78f, 1f) : Color.white;
                billboard.SetBaseColor(tint);
            }
            else
            {
                billboard.SetBaseColor(Tier >= V4EnemyTier.NightBoss ? new Color(1f, 0.55f, 0.55f, 1f) : Color.white);
            }

            billboard.SetStatusTint(Color.white, 0f);
        }

        private void Update()
        {
            if (!IsAlive || playerTransform == null) return;
            float dt = Time.deltaTime;
            if (dt <= 0f) return;

            if (attackTimer > 0f) attackTimer -= dt;

            if (isChargingShatter)
            {
                shatterWindupTimer -= dt;
                if (shatterWindupTimer <= 0f)
                {
                    isChargingShatter = false;
                    ClearShatterTelegraph();
                    AnimatedShaderVfx.SpawnShockwave(shatterCenter, 3.8f, new Color(1f, 0.15f, 0.25f, 1f), 0.34f);
                    if (manager != null)
                    {
                        manager.ResolveBossShatterSlam(shatterCenter, 3.8f, attackDamage * 1.45f, ActorId);
                    }
                }
                return;
            }

            if (rootTimer > 0f)
            {
                rootTimer -= dt;
                if (rootTimer <= 0f && billboard != null) billboard.SetStatusTint(Color.white, 0f);
                if (Tier < V4EnemyTier.NightBoss) return;
            }

            Vector3 toPlayer = playerTransform.position - transform.position;
            toPlayer.y = 0f;
            float dist = toPlayer.magnitude;
            Vector3 dir = dist > 0.001f ? toPlayer / dist : Vector3.forward;

            if (billboard != null && Mathf.Abs(dir.x) > 0.01f) billboard.SetFacingRight(dir.x >= 0f);

            if (Tier >= V4EnemyTier.NightBoss)
            {
                bossPatternTimer -= dt;
                if (bossPatternTimer <= 0f)
                {
                    bossPatternTimer = Tier == V4EnemyTier.FinalBoss ? 3.2f : 2.8f;
                    if (Tier == V4EnemyTier.FinalBoss && dist <= 9.5f)
                    {
                        BeginShatterTelegraph(playerTransform.position);
                        return;
                    }
                    else if (manager != null)
                    {
                        manager.SpawnEnemyRadialVolley(transform.position, dir, Tier == V4EnemyTier.FinalBoss ? 12 : 8, attackDamage * 0.85f, ActorId);
                    }
                }
            }

            if (dist > attackRange)
            {
                float spd = moveSpeed * (rootTimer > 0f ? 0.60f : 1f);
                Vector3 steered = ComputeSteeredDirection(dir);
                Vector3 nextPos = transform.position + steered * (spd * dt);
                nextPos.y = 0f;
                transform.position = nextPos;
            }
            else if (attackTimer <= 0f)
            {
                attackTimer = attackCooldown;
                if (billboard != null) billboard.TriggerAttackLunge(dir, 0.14f);

                if (isRanged && manager != null)
                {
                    manager.SpawnProjectile(false, transform.position + Vector3.up * 0.55f, dir, 8.5f, attackRange * 1.4f, attackDamage, 0.38f, 0, V4Element.None, new Color(1f, 0.24f, 0.22f, 1f), ActorId);
                }
                else if (manager != null)
                {
                    // 若附近有骨偶随从挡在近处，也会攻击随从从而触发 L_ALLY_HURT（痛觉共享律）
                    V4SummonActor nearbySummon = manager.FindNearestSummon(transform.position, attackRange + 0.8f);
                    if (nearbySummon != null)
                    {
                        nearbySummon.TakeDamage(attackDamage * 0.7f, ActorId);
                    }
                    else
                    {
                        manager.DamagePlayerFromEnemy(attackDamage, ActorId, false);
                    }
                }
            }
        }

        private Vector3 ComputeSteeredDirection(Vector3 desiredDir)
        {
            Vector3 origin = transform.position + Vector3.up * 0.6f;
            if (!Physics.SphereCast(origin, 0.42f, desiredDir, out RaycastHit hit, 1.4f)) return desiredDir;
            if (hit.collider != null && hit.collider.gameObject.name.StartsWith("Obstacle", StringComparison.OrdinalIgnoreCase))
            {
                Vector3 tangent = Vector3.Cross(Vector3.up, hit.normal).normalized;
                if (Vector3.Dot(tangent, desiredDir) < 0f) tangent = -tangent;
                return (desiredDir * 0.35f + tangent * 0.85f).normalized;
            }
            return desiredDir;
        }

        private void BeginShatterTelegraph(Vector3 targetPos)
        {
            isChargingShatter = true;
            shatterWindupTimer = 0.95f;
            shatterCenter = new Vector3(targetPos.x, 0f, targetPos.z);

            shatterTelegraphGo = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            shatterTelegraphGo.name = "BossShatterTelegraph";
            Collider col = shatterTelegraphGo.GetComponent<Collider>();
            if (col != null) Destroy(col);
            shatterTelegraphGo.transform.position = new Vector3(shatterCenter.x, 0.05f, shatterCenter.z);
            shatterTelegraphGo.transform.localScale = new Vector3(7.6f, 0.03f, 7.6f);
            Renderer r = shatterTelegraphGo.GetComponent<Renderer>();
            if (r != null)
            {
                Shader sh = Shader.Find("Sprites/Default");
                Material m = new Material(sh != null ? sh : Shader.Find("Standard"));
                m.color = new Color(1f, 0.12f, 0.18f, 0.42f);
                r.sharedMaterial = m;
            }
        }

        private void ClearShatterTelegraph()
        {
            if (shatterTelegraphGo != null)
            {
                Destroy(shatterTelegraphGo);
                shatterTelegraphGo = null;
            }
        }

        public void ApplyControlAndElement(V4Element elem, float rootDuration, float now)
        {
            if (!IsAlive) return;
            if (elem != V4Element.None) PreStatusElement = elem;
            if (rootDuration > 0f && now >= controlImmuneUntil)
            {
                rootTimer = Mathf.Max(rootTimer, rootDuration);
                controlImmuneUntil = now + rootDuration + 4.0f;
                if (billboard != null)
                {
                    Color statusCol = elem == V4Element.Ice
                        ? new Color(0.42f, 0.86f, 1f, 1f)
                        : new Color(0.32f, 0.95f, 0.36f, 1f);
                    billboard.SetStatusTint(statusCol, 0.45f);
                }
            }
        }

        /// <summary>
        /// 夜 Boss 超时未击杀触发狂暴（移速 +45%、攻速 +40%、伤害 +35%、绯红光环警示）。
        /// </summary>
        public void TriggerEnrage()
        {
            if (isEnraged || !IsAlive) return;
            isEnraged = true;
            moveSpeed *= 1.45f;
            attackCooldown *= 0.68f;
            attackDamage *= 1.35f;
            if (billboard != null)
            {
                billboard.SetStatusTint(new Color(1f, 0.18f, 0.18f, 1f), 0.45f);
            }
        }

        public void TakeDamage(float amount, V4Element hitElement, bool isCrit, bool canTriggerDeathEvent = true)
        {
            if (!IsAlive || amount <= 0f) return;

            // 结算 6 元素循环克制 / 同系共鸣，并通知 V4SentenceEngine 触发 T_ELEM_REACT
            float elemMult = V4ElementUtil.ComputeElementMultiplier(hitElement, BiomeElement, PreStatusElement);
            float finalDamage = amount * elemMult;
            if (hitElement != V4Element.None && elemMult >= V4ElementUtil.ResonanceMultiplier - 0.01f && manager != null)
            {
                manager.NotifyElementReaction(this, hitElement);
            }

            if (hitElement != V4Element.None) PreStatusElement = hitElement;

            CurrentHp = Mathf.Max(0f, CurrentHp - finalDamage);
            if (billboard != null) billboard.TriggerHitFlash(isCrit ? Color.yellow : Color.white, 0.08f);

            if (CurrentHp <= 0f)
            {
                ClearShatterTelegraph();
                gameObject.SetActive(false);
                if (manager != null) manager.NotifyEnemyDied(this, canTriggerDeathEvent);
            }
        }

        public void HibernateToPool()
        {
            ClearShatterTelegraph();
            gameObject.SetActive(false);
        }
    }
}
