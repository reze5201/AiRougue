using System.Collections.Generic;
using AiRougue.Core.V4.Data;
using UnityEngine;

namespace AiRougue.Runtime.V4.Combat
{
    /// <summary>
    /// V4 对象池化投射物（支持 120 发我方弹幕 FIFO 硬上限与 TrailRenderer 拖尾）。
    /// </summary>
    public sealed class V4ProjectileActor : MonoBehaviour
    {
        private V4CombatPoolManager manager;
        private Renderer meshRenderer;
        private TrailRenderer trail;

        public bool IsPlayerOwned { get; private set; }
        public bool IsPrimaryWeaponShot { get; private set; }
        public bool IsCrit { get; private set; }
        public int SourceActorId { get; private set; }
        public V4Element Element { get; private set; }

        private Vector3 direction;
        private float speed;
        private float maxRange;
        private float travelled;
        private float damage;
        private float hitRadius;
        private int remainingPierce;
        private bool isHoming;
        private bool isBoomerang;
        private bool boomerangReturning;
        private int ricochetLeft;
        private float ricochetMult = 1.18f;
        private bool isSaw;
        private float splashRadius;
        private float shieldOnHit;
        private float leechRatio;
        private bool spawnGravityOnEnd;
        private float gravityDmg;
        private Transform returnOwner;
        private readonly HashSet<int> hitIds = new HashSet<int>();
        private readonly Dictionary<int, float> sawLastHit = new Dictionary<int, float>();

        public void InitializeVisual()
        {
            GameObject sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            sphere.name = "Core";
            sphere.transform.SetParent(transform, false);
            sphere.transform.localScale = Vector3.one * 0.34f;
            Collider col = sphere.GetComponent<Collider>();
            if (col != null) Destroy(col);

            meshRenderer = sphere.GetComponent<Renderer>();
            Shader sh = Shader.Find("Sprites/Default");
            if (meshRenderer != null && sh != null)
            {
                meshRenderer.material = new Material(sh);
            }

            trail = gameObject.AddComponent<TrailRenderer>();
            trail.time = 0.12f;
            trail.startWidth = 0.22f;
            trail.endWidth = 0.02f;
            trail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            trail.receiveShadows = false;
            if (sh != null) trail.sharedMaterial = new Material(sh);
        }

        public void Activate(
            V4CombatPoolManager poolManager,
            bool playerOwned,
            Vector3 origin,
            Vector3 dir,
            float spd,
            float range,
            float dmg,
            float radius,
            int pierce,
            V4Element elem,
            Color color,
            int sourceActorId,
            bool isPrimaryWeaponShot = false,
            bool isCrit = false)
        {
            manager = poolManager;
            IsPlayerOwned = playerOwned;
            IsPrimaryWeaponShot = isPrimaryWeaponShot;
            IsCrit = isCrit;
            SourceActorId = sourceActorId;
            Element = elem;
            dir.y = 0f;
            direction = dir.sqrMagnitude > 0.0001f ? dir.normalized : Vector3.forward;
            speed = spd;
            maxRange = range;
            travelled = 0f;
            damage = dmg;
            hitRadius = radius;
            remainingPierce = pierce;
            isHoming = false;
            isBoomerang = false;
            boomerangReturning = false;
            ricochetLeft = 0;
            ricochetMult = 1.18f;
            isSaw = false;
            splashRadius = 0f;
            shieldOnHit = 0f;
            leechRatio = 0f;
            spawnGravityOnEnd = false;
            gravityDmg = 0f;
            returnOwner = null;
            hitIds.Clear();
            sawLastHit.Clear();

            transform.position = origin;
            if (meshRenderer != null)
            {
                meshRenderer.material.color = color;
                meshRenderer.transform.localScale = Vector3.one * Mathf.Clamp(radius * 0.9f, 0.28f, 0.95f);
            }
            if (trail != null)
            {
                trail.Clear();
                trail.startColor = new Color(color.r, color.g, color.b, 0.85f);
                trail.endColor = new Color(color.r, color.g, color.b, 0f);
            }

            gameObject.SetActive(true);
        }

        public void ConfigureExtra(
            bool homing = false,
            bool boomerang = false,
            Transform owner = null,
            int ricochet = 0,
            float ricochetScale = 1.18f,
            bool saw = false,
            float splash = 0f,
            float shieldGain = 0f,
            bool gravityOnEnd = false,
            float gravDmg = 0f,
            float leech = 0f)
        {
            isHoming = homing;
            isBoomerang = boomerang;
            returnOwner = owner;
            ricochetLeft = ricochet;
            ricochetMult = ricochetScale;
            isSaw = saw;
            splashRadius = splash;
            shieldOnHit = shieldGain;
            spawnGravityOnEnd = gravityOnEnd;
            gravityDmg = gravDmg;
            leechRatio = leech;
        }

        private void Update()
        {
            if (!gameObject.activeSelf || manager == null) return;
            float dt = Time.deltaTime;

            if (isBoomerang && returnOwner != null && travelled >= maxRange * 0.45f)
            {
                if (!boomerangReturning)
                {
                    boomerangReturning = true;
                    hitIds.Clear();
                }
                Vector3 toOwner = returnOwner.position - transform.position;
                toOwner.y = 0f;
                if (toOwner.magnitude < 0.9f)
                {
                    Recycle();
                    return;
                }
                direction = Vector3.Slerp(direction, toOwner.normalized, dt * 8f).normalized;
            }
            else if (isHoming && IsPlayerOwned)
            {
                V4EnemyActor nt = manager.FindEnemyInRadius(transform.position, 8f, isSaw ? null : hitIds);
                if (nt != null)
                {
                    Vector3 des = nt.transform.position - transform.position;
                    des.y = 0f;
                    if (des.sqrMagnitude > 0.01f)
                    {
                        direction = Vector3.Slerp(direction, des.normalized, dt * 6f).normalized;
                    }
                }
            }

            float step = speed * dt;
            transform.position += direction * step;
            travelled += step;

            if (IsPlayerOwned)
            {
                V4EnemyActor hit = manager.FindEnemyInRadius(transform.position, hitRadius, isSaw ? null : hitIds);
                if (hit != null)
                {
                    if (isSaw)
                    {
                        float prevT;
                        if (sawLastHit.TryGetValue(hit.ActorId, out prevT) && Time.time - prevT < 0.18f)
                        {
                            hit = null;
                        }
                        else
                        {
                            sawLastHit[hit.ActorId] = Time.time;
                        }
                    }
                }

                if (hit != null)
                {
                    if (!isSaw) hitIds.Add(hit.ActorId);
                    hit.TakeDamage(damage, Element, IsCrit, true);
                    if (leechRatio > 0f) manager.NotifyVampLeech(damage * leechRatio);
                    if (shieldOnHit > 0f) manager.GrantPlayerShieldFromProjectile(shieldOnHit);
                    if (splashRadius > 0.1f)
                    {
                        manager.ApplyAoeDamageToEnemies(transform.position, splashRadius, damage * 0.65f, Element, 0f, true);
                    }
                    if (spawnGravityOnEnd)
                    {
                        spawnGravityOnEnd = false;
                        manager.SpawnGravityWell(transform.position, 4.2f, 1.8f, gravityDmg > 0f ? gravityDmg : damage * 0.55f, Element);
                    }
                    if (IsPrimaryWeaponShot)
                    {
                        manager.NotifyPrimaryWeaponHit(hit, IsCrit);
                    }
                    if (ricochetLeft > 0)
                    {
                        bool addedTemp = isSaw && hitIds.Add(hit.ActorId);
                        V4EnemyActor nextTarget = manager.FindEnemyInRadius(hit.transform.position, 7.5f, hitIds);
                        if (addedTemp) hitIds.Remove(hit.ActorId);
                        if (nextTarget != null)
                        {
                            ricochetLeft--;
                            damage *= ricochetMult;
                            Vector3 nd = nextTarget.transform.position - hit.transform.position;
                            nd.y = 0f;
                            if (nd.sqrMagnitude > 0.001f) direction = nd.normalized;
                            travelled = Mathf.Min(travelled, maxRange * 0.5f);
                            return;
                        }
                    }
                    if (!isSaw)
                    {
                        if (remainingPierce > 0)
                        {
                            remainingPierce--;
                        }
                        else
                        {
                            Recycle();
                            return;
                        }
                    }
                }
            }
            else
            {
                // 敌方弹幕撞到中央起笔台绝对安全区边界立刻消散，无法伤及安全区内玩家
                if (manager.IsPointInOriginSafeZone(transform.position))
                {
                    Recycle();
                    return;
                }
                if (manager.CheckEnemyProjectileHitSummon(transform.position, hitRadius, damage, SourceActorId)
                    || manager.CheckEnemyProjectileHitPlayer(transform.position, hitRadius, damage, SourceActorId))
                {
                    Recycle();
                    return;
                }
            }

            if (travelled >= maxRange)
            {
                if (spawnGravityOnEnd)
                {
                    spawnGravityOnEnd = false;
                    manager.SpawnGravityWell(transform.position, 4.2f, 1.8f, gravityDmg > 0f ? gravityDmg : damage * 0.55f, Element);
                }
                Recycle();
            }
        }

        public void Recycle()
        {
            if (!gameObject.activeSelf) return;
            gameObject.SetActive(false);
            if (manager != null) manager.ReturnProjectileToPool(this);
        }
    }
}
