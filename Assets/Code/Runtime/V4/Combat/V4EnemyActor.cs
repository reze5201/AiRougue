using System;
using AiRougue.Core.V4.Data;
using AiRougue.Core.V4.Story;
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
        private RiggedCharacter2D characterRig;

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
        private Vector3 homePosition;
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
        private Material shatterTelegraphMat;

        // 朱批追记 (E_ECHO_MARK) + 终页试炼·勇者洛恩模式
        private float echoMarkTimer;
        private float echoStoredDamage;
        private V4Element echoElement;
        private V4LornTrialState lornState;

        public bool IsEnraged { get { return isEnraged; } }
        public bool IsHeroLorn { get { return lornState != null; } }
        public V4LornTrialState LornState { get { return lornState; } }

        public void ConfigureAsHeroLorn(V4LornTrialState state)
        {
            lornState = state;
            if (billboard != null)
            {
                billboard.SetBaseColor(new Color(0.88f, 0.94f, 1f, 1f));
            }
        }

        public void ApplyEchoMark(float duration, V4Element elem)
        {
            if (echoMarkTimer > 0f && echoStoredDamage > 0f)
            {
                DetonateEchoMark();
            }
            echoMarkTimer = Mathf.Max(0.5f, duration);
            echoStoredDamage = 0f;
            echoElement = elem;
            if (characterRig != null) characterRig.SetStatusTint(new Color(0.95f, 0.22f, 0.25f, 1f), 0.35f);
            if (billboard != null) billboard.SetStatusTint(new Color(0.95f, 0.22f, 0.25f, 1f), 0.35f);
        }

        private void DetonateEchoMark()
        {
            float boom = Mathf.Max(18f, echoStoredDamage * 0.45f);
            V4Element el = echoElement;
            echoMarkTimer = 0f;
            echoStoredDamage = 0f;
            if (characterRig != null) characterRig.SetStatusTint(Color.white, 0f);
            if (billboard != null) billboard.SetStatusTint(Color.white, 0f);
            AnimatedShaderVfx.SpawnShockwave(transform.position, 3.6f, new Color(0.95f, 0.18f, 0.22f, 1f), 0.30f);
            if (manager != null)
            {
                manager.ApplyAoeDamageToEnemies(transform.position, 3.6f, boom, el, 0f, true);
            }
        }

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
            echoMarkTimer = 0f;
            echoStoredDamage = 0f;
            lornState = null;
            ClearShatterTelegraph();

            playerTransform = player;
            spawnPos.y = 0f;
            if (manager != null)
            {
                spawnPos = manager.ClampEnemyPosition(tier, regionId, spawnPos);
            }
            homePosition = spawnPos;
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
            bool useBossIllustration = Tier >= V4EnemyTier.NightBoss;
            if (!useBossIllustration)
            {
                if (billboard != null) billboard.gameObject.SetActive(false);
                if (characterRig == null)
                {
                    GameObject rigGo = new GameObject("RiggedVisual");
                    rigGo.transform.SetParent(transform, false);
                    characterRig = rigGo.AddComponent<RiggedCharacter2D>();
                }
                characterRig.gameObject.SetActive(true);
                RigCharacterPreset preset;
                RigWeaponVisualKind wpn;
                ResolveEnemyRigPreset(BiomeElement, isRanged, out preset, out wpn);
                characterRig.Initialize(preset, new Vector3(scale * 1.08f, scale * 1.08f, 1f), wpn);
                characterRig.SetStatusTint(Color.white, 0f);
                return;
            }

            if (characterRig != null) characterRig.gameObject.SetActive(false);
            if (billboard == null)
            {
                GameObject vis = new GameObject("Visual");
                vis.transform.SetParent(transform, false);
                billboard = vis.AddComponent<SpriteBillboard>();
            }
            billboard.gameObject.SetActive(true);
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

        private static void ResolveEnemyRigPreset(V4Element el, bool ranged, out RigCharacterPreset preset, out RigWeaponVisualKind weapon)
        {
            switch (el)
            {
                case V4Element.Earth: preset = RigCharacterPreset.BoneSoldier; weapon = ranged ? RigWeaponVisualKind.EnemyLantern : RigWeaponVisualKind.EnemySpear; break;
                case V4Element.Poison: preset = RigCharacterPreset.SwampFrog; weapon = RigWeaponVisualKind.EnemyLantern; break;
                case V4Element.Wind: preset = RigCharacterPreset.WindArcher; weapon = RigWeaponVisualKind.EnemyBow; break;
                case V4Element.Lightning: preset = RigCharacterPreset.WoodBeetle; weapon = ranged ? RigWeaponVisualKind.EnemyLantern : RigWeaponVisualKind.EnemyClub; break;
                case V4Element.Fire: preset = RigCharacterPreset.VolcanoGolem; weapon = RigWeaponVisualKind.EnemyClub; break;
                case V4Element.Ice: preset = RigCharacterPreset.FrostGuard; weapon = RigWeaponVisualKind.EnemySpear; break;
                default: preset = RigCharacterPreset.BoneSoldier; weapon = ranged ? RigWeaponVisualKind.EnemyBow : RigWeaponVisualKind.EnemySpear; break;
            }
        }

        private void Update()
        {
            if (!IsAlive || playerTransform == null) return;
            float dt = Time.deltaTime;
            if (dt <= 0f) return;

            if (attackTimer > 0f) attackTimer -= dt;

            if (echoMarkTimer > 0f)
            {
                echoMarkTimer -= dt;
                if (echoMarkTimer <= 0f)
                {
                    DetonateEchoMark();
                    if (!IsAlive) return;
                }
            }

            if (lornState != null)
            {
                bool breakWave, featherVolley;
                lornState.Tick(dt, Time.time, out breakWave, out featherVolley);
                if (breakWave)
                {
                    AnimatedShaderVfx.SpawnShockwave(transform.position, 9f, new Color(1f, 0.85f, 0.35f, 1f), 0.45f);
                }
                if (featherVolley && manager != null)
                {
                    Vector3 fDir = (playerTransform.position - transform.position);
                    fDir.y = 0f;
                    manager.SpawnEnemyRadialVolley(transform.position, fDir.sqrMagnitude > 0.01f ? fDir.normalized : Vector3.forward, 7, attackDamage, ActorId);
                }
                if (billboard != null)
                {
                    if (lornState.State == V4LornPhaseState.Mirror) billboard.SetStatusTint(new Color(0.35f, 0.78f, 1f, 1f), 0.55f);
                    else if (lornState.State == V4LornPhaseState.Recover) billboard.SetStatusTint(new Color(0.35f, 0.95f, 0.55f, 1f), 0.35f);
                    else billboard.SetStatusTint(Color.white, 0f);
                }
                if (lornState.State == V4LornPhaseState.Idle)
                {
                    Vector3 toP = playerTransform.position - transform.position;
                    toP.y = 0f;
                    if (toP.magnitude > 5.5f)
                    {
                        transform.position += toP.normalized * (moveSpeed * 0.7f * dt);
                    }
                }
                return;
            }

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
                if (rootTimer <= 0f)
                {
                    if (characterRig != null) characterRig.SetStatusTint(Color.white, 0f);
                    if (billboard != null) billboard.SetStatusTint(Color.white, 0f);
                }
                if (Tier < V4EnemyTier.NightBoss) return;
            }

            // 若附近存在嘲讽墨影分身（E_INK_CLONE），优先被吸引朝分身移动并攻击！
            V4SummonActor tauntDecoy = manager != null ? manager.FindNearestDecoy(transform.position, 11f) : null;
            if (tauntDecoy != null && manager != null && !manager.IsTargetValidForEnemy(Tier, RegionId, tauntDecoy.transform.position))
            {
                tauntDecoy = null;
            }
            Vector3 targetWorldPos = tauntDecoy != null ? tauntDecoy.transform.position : playerTransform.position;

            // 中央起笔台为绝对安全区，且普通/精英敌人绝不可跨区追击或越界攻击
            bool canEngageTarget = manager == null || manager.IsTargetValidForEnemy(Tier, RegionId, targetWorldPos);
            if (!canEngageTarget)
            {
                Vector3 toHome = homePosition - transform.position;
                toHome.y = 0f;
                if (toHome.magnitude > 2.2f)
                {
                    Vector3 homeDir = toHome.normalized;
                    if (Mathf.Abs(homeDir.x) > 0.01f)
                    {
                        if (characterRig != null && characterRig.gameObject.activeSelf) characterRig.SetFacingRight(homeDir.x >= 0f);
                        if (billboard != null && billboard.gameObject.activeSelf) billboard.SetFacingRight(homeDir.x >= 0f);
                    }
                    Vector3 backPos = transform.position + homeDir * (moveSpeed * 0.72f * dt);
                    backPos.y = 0f;
                    transform.position = manager != null ? manager.ClampEnemyPosition(Tier, RegionId, backPos) : backPos;
                }
                else if (manager != null)
                {
                    transform.position = manager.ClampEnemyPosition(Tier, RegionId, transform.position);
                }
                return;
            }

            Vector3 toTarget = targetWorldPos - transform.position;
            toTarget.y = 0f;
            float dist = toTarget.magnitude;
            Vector3 dir = dist > 0.001f ? toTarget / dist : Vector3.forward;

            if (Mathf.Abs(dir.x) > 0.01f)
            {
                if (characterRig != null && characterRig.gameObject.activeSelf) characterRig.SetFacingRight(dir.x >= 0f);
                if (billboard != null && billboard.gameObject.activeSelf) billboard.SetFacingRight(dir.x >= 0f);
            }

            if (Tier >= V4EnemyTier.NightBoss)
            {
                bossPatternTimer -= dt;
                if (bossPatternTimer <= 0f)
                {
                    bossPatternTimer = Tier == V4EnemyTier.FinalBoss ? 3.2f : 2.8f;
                    if (Tier == V4EnemyTier.FinalBoss && dist <= 9.5f)
                    {
                        BeginShatterTelegraph(targetWorldPos);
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
                transform.position = manager != null ? manager.ClampEnemyPosition(Tier, RegionId, nextPos) : nextPos;
            }
            else if (attackTimer <= 0f)
            {
                attackTimer = attackCooldown;
                if (characterRig != null && characterRig.gameObject.activeSelf) characterRig.TriggerAttack(0, isRanged, 0.28f);
                if (billboard != null && billboard.gameObject.activeSelf) billboard.TriggerAttackLunge(dir, 0.14f);

                if (isRanged && manager != null)
                {
                    manager.SpawnProjectile(false, transform.position + Vector3.up * 0.55f, dir, 8.5f, attackRange * 1.4f, attackDamage, 0.38f, 0, V4Element.None, new Color(1f, 0.24f, 0.22f, 1f), ActorId);
                }
                else if (manager != null)
                {
                    if (tauntDecoy != null)
                    {
                        tauntDecoy.TakeDamage(attackDamage, ActorId);
                    }
                    else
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
                if (shatterTelegraphMat != null) Destroy(shatterTelegraphMat);
                shatterTelegraphMat = new Material(sh != null ? sh : Shader.Find("Standard"));
                shatterTelegraphMat.color = new Color(1f, 0.12f, 0.18f, 0.42f);
                r.sharedMaterial = shatterTelegraphMat;
            }
        }

        private void ClearShatterTelegraph()
        {
            if (shatterTelegraphGo != null)
            {
                Destroy(shatterTelegraphGo);
                shatterTelegraphGo = null;
            }
            if (shatterTelegraphMat != null)
            {
                Destroy(shatterTelegraphMat);
                shatterTelegraphMat = null;
            }
        }

        private void OnDestroy()
        {
            ClearShatterTelegraph();
        }

        public void ApplyControlAndElement(V4Element elem, float rootDuration, float now)
        {
            if (!IsAlive) return;
            if (elem != V4Element.None) PreStatusElement = elem;
            if (rootDuration > 0f && now >= controlImmuneUntil)
            {
                rootTimer = Mathf.Max(rootTimer, rootDuration);
                controlImmuneUntil = now + rootDuration + 4.0f;
                Color statusCol = elem == V4Element.Ice
                    ? new Color(0.42f, 0.86f, 1f, 1f)
                    : new Color(0.32f, 0.95f, 0.36f, 1f);
                if (characterRig != null) characterRig.SetStatusTint(statusCol, 0.45f);
                if (billboard != null) billboard.SetStatusTint(statusCol, 0.45f);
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

            // 结算 6 元素循环克制 / 同系共鸣（洛恩无元素免疫）
            float elemMult = lornState != null ? 1.0f : V4ElementUtil.ComputeElementMultiplier(hitElement, BiomeElement, PreStatusElement);
            float finalDamage = amount * elemMult;
            bool isWeak = elemMult >= V4ElementUtil.CounterMultiplier - 0.01f;

            // 洛恩终页试炼：镜返与自适应上限过滤
            if (lornState != null)
            {
                float reflectDmg;
                finalDamage = lornState.FilterIncomingDamageToLorn(finalDamage, Time.time, out reflectDmg);
                if (reflectDmg > 0f && manager != null && playerTransform != null)
                {
                    Vector3 rDir = playerTransform.position - transform.position;
                    rDir.y = 0f;
                    manager.SpawnProjectile(false, transform.position + Vector3.up * 0.55f,
                        rDir.sqrMagnitude > 0.001f ? rDir.normalized : Vector3.forward,
                        9.2f, 15f, reflectDmg, 0.45f, 0, V4Element.Ice, new Color(0.35f, 0.85f, 1f, 1f), ActorId);
                }
                if (finalDamage <= 0.01f)
                {
                    if (billboard != null) billboard.TriggerHitFlash(new Color(0.35f, 0.85f, 1f, 1f), 0.10f);
                    return;
                }
            }

            if (hitElement != V4Element.None && elemMult >= V4ElementUtil.ResonanceMultiplier - 0.01f && manager != null)
            {
                manager.NotifyElementReaction(this, hitElement);
            }

            if (hitElement != V4Element.None) PreStatusElement = hitElement;

            if (echoMarkTimer > 0f)
            {
                echoStoredDamage += finalDamage;
            }

            CurrentHp = Mathf.Max(0f, CurrentHp - finalDamage);
            Color flashCol = isCrit ? Color.yellow : Color.white;
            if (characterRig != null && characterRig.gameObject.activeSelf) characterRig.TriggerHitFlash(flashCol, 0.09f);
            if (billboard != null && billboard.gameObject.activeSelf) billboard.TriggerHitFlash(flashCol, 0.08f);
            if (manager != null) manager.NotifyEnemyDamaged(this, finalDamage, isCrit, isWeak);

            if (CurrentHp <= 0f)
            {
                if (echoMarkTimer > 0f && echoStoredDamage > 0f)
                {
                    DetonateEchoMark();
                }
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
