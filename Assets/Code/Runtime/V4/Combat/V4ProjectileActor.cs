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
        private readonly HashSet<int> hitIds = new HashSet<int>();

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
            hitIds.Clear();

            transform.position = origin;
            if (meshRenderer != null) meshRenderer.material.color = color;
            if (trail != null)
            {
                trail.Clear();
                trail.startColor = new Color(color.r, color.g, color.b, 0.85f);
                trail.endColor = new Color(color.r, color.g, color.b, 0f);
            }

            gameObject.SetActive(true);
        }

        private void Update()
        {
            if (!gameObject.activeSelf || manager == null) return;
            float step = speed * Time.deltaTime;
            transform.position += direction * step;
            travelled += step;

            if (IsPlayerOwned)
            {
                V4EnemyActor hit = manager.FindEnemyInRadius(transform.position, hitRadius, hitIds);
                if (hit != null)
                {
                    hitIds.Add(hit.ActorId);
                    hit.TakeDamage(damage, Element, IsCrit, true);
                    if (IsPrimaryWeaponShot)
                    {
                        manager.NotifyPrimaryWeaponHit(hit, IsCrit);
                    }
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
            else
            {
                if (manager.CheckEnemyProjectileHitSummon(transform.position, hitRadius, damage, SourceActorId)
                    || manager.CheckEnemyProjectileHitPlayer(transform.position, hitRadius, damage, SourceActorId))
                {
                    Recycle();
                    return;
                }
            }

            if (travelled >= maxRange)
            {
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
