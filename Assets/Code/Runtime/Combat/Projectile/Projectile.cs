using System;
using System.Collections.Generic;
using AiRougue.Core.Buff.Engine;
using AiRougue.Runtime.Combat.Bridge;
using UnityEngine;

namespace AiRougue.Runtime.Combat.Projectile
{
    /// <summary>
    /// 对象池投射物生成参数（支持穿透、弹跳、分裂、回旋、追踪与跟班弹道）。
    /// </summary>
    public struct ProjectileSpawnData
    {
        public int ProjectileId;
        public int SourceActorId;
        public CombatTeam TargetTeam;
        public Vector3 Origin;
        public Vector3 Direction;
        public float Speed;
        public float MaxRange;
        public float Damage;
        public bool IsCrit;
        public float HitRadius;
        public float AoeRadius;
        public Color Color;
        public CombatBridge CombatBridge;
        public ProjectilePool Pool;

        // P4 弹道改造与协同参数
        public int ExtraPierce;
        public int ExtraBounce;
        public int SplitCount;
        public bool CanReturn;
        public bool IsHoming;
        public bool SplitNoDamagePenalty;
        public bool BounceBomb;
        public bool IsFamiliarShot;
        public bool DisableSplitChain;
    }

    /// <summary>
    /// 在 XZ 平面飞行的对象池投射物：完整落地穿透/弹跳/分裂/回旋/追踪与协同特效，绝不吞 Buff。
    /// </summary>
    public class Projectile : MonoBehaviour
    {
        private const float MinHitRadius = 0.05f;
        private const float MinCastRadius = 0.08f;
        private const float MaxSubStepDistance = 0.25f;
        private const float BounceSearchRadius = 7.5f;
        private const float HomingTurnRateRad = 7.5f;

        private ProjectileSpawnData data;
        private Action<Projectile> onDespawn;
        private Vector3 normalizedDirection;
        private float travelledDistance;
        private bool isActive;
        private bool returningToOwner;
        private bool hasReturnedOnce;

        private int remainingPierce;
        private int remainingBounce;
        private int pendingSplit;
        private bool canReturn;

        private Transform visualTransform;
        private Renderer visualRenderer;

        private readonly List<ICombatActor> hitBuffer = new List<ICombatActor>(16);
        private readonly List<ICombatActor> aoeBuffer = new List<ICombatActor>(16);
        private readonly HashSet<int> hitActorIds = new HashSet<int>();
        private readonly RaycastHit[] wallHitBuffer = new RaycastHit[16];

        public int ProjectileId { get { return data.ProjectileId; } }
        public bool IsActive { get { return isActive; } }

        public void Initialize(ProjectileSpawnData spawnData, Action<Projectile> despawnCallback)
        {
            data = spawnData;
            onDespawn = despawnCallback;

            Vector3 direction = spawnData.Direction;
            direction.y = 0f;
            normalizedDirection = direction.sqrMagnitude < 0.0001f ? Vector3.forward : direction.normalized;

            travelledDistance = 0f;
            returningToOwner = false;
            hasReturnedOnce = false;
            hitActorIds.Clear();

            // 叠加 BuffEngine 的全局投射物协同被动（syn_split_pierce / syn_pierce_return / syn_boomerang / syn_bounce_bomb）
            remainingPierce = Math.Max(0, spawnData.ExtraPierce);
            remainingBounce = Math.Max(0, spawnData.ExtraBounce);
            pendingSplit = spawnData.DisableSplitChain ? 0 : Math.Max(0, spawnData.SplitCount);
            canReturn = spawnData.CanReturn;

            if (spawnData.TargetTeam == CombatTeam.Enemy && spawnData.CombatBridge != null && spawnData.CombatBridge.BuffEngine != null)
            {
                ProjectileModifierSnapshot mods = spawnData.CombatBridge.BuffEngine.GetProjectileModifiers();
                remainingPierce += mods.ExtraPierce;
                remainingBounce += mods.ExtraBounce;
                if (mods.SplitNoDamagePenalty) data.SplitNoDamagePenalty = true;
                if (mods.BounceBombActive) data.BounceBomb = true;
            }

            isActive = true;
            transform.position = spawnData.Origin;
            ApplyVisual(spawnData);

            if (data.CombatBridge != null)
            {
                data.CombatBridge.RegisterProjectile(this);
            }
        }

        /// <summary>
        /// 运行时接收 BuffEngine 产出的 ModifyProjectile 指令（E_pierce / E_bounce / E_split / E_return）。
        /// </summary>
        public void ApplyRuntimeModifier(string modifierType, int amount)
        {
            if (!isActive || string.IsNullOrEmpty(modifierType))
            {
                return;
            }

            int val = Math.Max(1, amount);
            switch (modifierType)
            {
                case "pierce":
                    remainingPierce += val;
                    break;
                case "bounce":
                    remainingBounce += val;
                    break;
                case "split":
                    if (!data.DisableSplitChain)
                    {
                        pendingSplit += val;
                    }
                    break;
                case "return":
                    canReturn = true;
                    break;
            }
        }

        internal void BindVisual(Transform visual, Renderer renderer)
        {
            visualTransform = visual;
            visualRenderer = renderer;
        }

        private void Update()
        {
            if (!isActive)
            {
                return;
            }

            float deltaTime = Time.deltaTime;
            if (deltaTime <= 0f)
            {
                return;
            }

            if (returningToOwner)
            {
                SteerTowardsOwner(deltaTime);
            }
            else if (data.IsHoming)
            {
                SteerTowardsNearestTarget(deltaTime);
            }

            float remaining = data.Speed * deltaTime;
            if (remaining <= 0f)
            {
                return;
            }

            float maxStep = Mathf.Max(MaxSubStepDistance, data.HitRadius);
            int substeps = Mathf.Clamp(Mathf.CeilToInt(remaining / maxStep), 1, 8);
            float step = remaining / substeps;

            for (int i = 0; i < substeps; i++)
            {
                if (!isActive)
                {
                    return;
                }

                Vector3 current = transform.position;
                if (!returningToOwner && CheckWallCollision(current, normalizedDirection, step))
                {
                    if (canReturn && !hasReturnedOnce)
                    {
                        BeginReturnFlight();
                        return;
                    }

                    Despawn();
                    return;
                }

                Vector3 next = current + normalizedDirection * step;
                travelledDistance += step;
                transform.position = next;

                if (returningToOwner && HasReachedOwner(next))
                {
                    Despawn();
                    return;
                }

                if (TryHitTargets(next))
                {
                    return;
                }

                if (travelledDistance >= data.MaxRange)
                {
                    if (canReturn && !hasReturnedOnce)
                    {
                        BeginReturnFlight();
                        return;
                    }

                    Despawn();
                    return;
                }
            }
        }

        private bool TryHitTargets(Vector3 position)
        {
            CombatBridge bridge = data.CombatBridge;
            if (bridge == null)
            {
                return false;
            }

            float radius = Mathf.Max(MinHitRadius, data.HitRadius);
            bridge.GetActorsInRadiusXZ(position, radius, data.TargetTeam, hitBuffer);
            if (hitBuffer.Count == 0)
            {
                return false;
            }

            ICombatActor firstValid = null;
            for (int i = 0; i < hitBuffer.Count; i++)
            {
                ICombatActor candidate = hitBuffer[i];
                if (candidate != null && candidate.IsAlive && !hitActorIds.Contains(candidate.ActorId))
                {
                    firstValid = candidate;
                    break;
                }
            }

            if (firstValid == null)
            {
                return false;
            }

            hitActorIds.Add(firstValid.ActorId);

            // 结算伤害（范围爆炸或单体）
            if (data.AoeRadius > 0f)
            {
                bridge.GetActorsInRadiusXZ(position, data.AoeRadius, data.TargetTeam, aoeBuffer);
                for (int i = 0; i < aoeBuffer.Count; i++)
                {
                    ICombatActor target = aoeBuffer[i];
                    if (target != null && target.IsAlive)
                    {
                        ApplyHitDamage(bridge, target, position);
                    }
                }

                PlaceholderCombatVisuals.SpawnAoePulse(position, data.AoeRadius, data.Color, 0.16f);
            }
            else
            {
                ApplyHitDamage(bridge, firstValid, position);
            }

            // 注意：上面的 TakeDamage 会触发 BuffEngine.ProcessEvent(OnHit)，
            // 从而同步把 E_pierce / E_bounce / E_split / E_return 通过 ApplyRuntimeModifier 写入当前投射物！

            // 1. 分裂处理（E_split）
            if (pendingSplit > 0 && !data.DisableSplitChain && data.Pool != null)
            {
                int count = pendingSplit;
                pendingSplit = 0;
                SpawnSplitChildren(position, count);
            }

            // 2. 穿透优先
            if (remainingPierce > 0)
            {
                remainingPierce--;
                return false; // 继续飞行不销毁
            }

            // 3. 弹跳（E_bounce + syn_bounce_bomb）
            if (remainingBounce > 0 && TryBounceToNextTarget(position, firstValid.ActorId))
            {
                remainingBounce--;
                if (data.BounceBomb)
                {
                    bridge.TriggerBounceBombExplosion(data.SourceActorId, position, data.Damage * 0.40f, 1.6f);
                }

                return false;
            }

            // 4. 回旋（E_return / form_boomerang）
            if (canReturn && !hasReturnedOnce)
            {
                BeginReturnFlight();
                return true;
            }

            Despawn();
            return true;
        }

        private void ApplyHitDamage(CombatBridge bridge, ICombatActor target, Vector3 hitPos)
        {
            if (data.IsFamiliarShot)
            {
                target.TakeDamage(data.Damage, data.SourceActorId, data.IsCrit, 0);
                bridge.EmitFamiliarHit(data.SourceActorId, target.ActorId, hitPos, data.Damage);
            }
            else
            {
                target.TakeDamage(data.Damage, data.SourceActorId, data.IsCrit, data.ProjectileId);
            }
        }

        private void SpawnSplitChildren(Vector3 origin, int count)
        {
            float dmgFactor = data.SplitNoDamagePenalty ? 1.0f : 0.85f;
            float baseAngle = Mathf.Atan2(normalizedDirection.x, normalizedDirection.z) * Mathf.Rad2Deg;
            float spreadStep = count > 1 ? 50f / (count - 1) : 0f;
            float startAngle = baseAngle - (count > 1 ? 25f : 0f);

            for (int i = 0; i < count; i++)
            {
                float rad = (startAngle + spreadStep * i) * Mathf.Deg2Rad;
                Vector3 childDir = new Vector3(Mathf.Sin(rad), 0f, Mathf.Cos(rad));
                ProjectileSpawnData child = data;
                child.ProjectileId = 0;
                child.Origin = origin + childDir * 0.35f;
                child.Direction = childDir;
                child.Damage = data.Damage * dmgFactor;
                child.MaxRange = Mathf.Max(3.5f, data.MaxRange * 0.65f);
                child.SplitCount = 0;
                child.DisableSplitChain = true;
                child.CanReturn = false;
                data.Pool.Spawn(child);
            }
        }

        private bool TryBounceToNextTarget(Vector3 origin, int excludeActorId)
        {
            if (data.CombatBridge == null)
            {
                return false;
            }

            data.CombatBridge.GetActorsInRadiusXZ(origin, BounceSearchRadius, data.TargetTeam, aoeBuffer);
            ICombatActor nearest = null;
            float bestSqr = float.MaxValue;
            for (int i = 0; i < aoeBuffer.Count; i++)
            {
                ICombatActor c = aoeBuffer[i];
                if (c == null || !c.IsAlive || c.ActorId == excludeActorId || hitActorIds.Contains(c.ActorId))
                {
                    continue;
                }

                Vector3 d = c.Position - origin;
                float sqr = d.x * d.x + d.z * d.z;
                if (sqr < bestSqr)
                {
                    bestSqr = sqr;
                    nearest = c;
                }
            }

            if (nearest == null)
            {
                return false;
            }

            Vector3 dir = nearest.Position - origin;
            dir.y = 0f;
            if (dir.sqrMagnitude < 0.0001f)
            {
                return false;
            }

            normalizedDirection = dir.normalized;
            travelledDistance = Mathf.Max(0f, travelledDistance - 2.5f);
            return true;
        }

        private void BeginReturnFlight()
        {
            hasReturnedOnce = true;
            returningToOwner = true;
            hitActorIds.Clear(); // 回程可再次命中路径上的敌人
            travelledDistance = 0f;
            normalizedDirection = -normalizedDirection;
        }

        private void SteerTowardsOwner(float dt)
        {
            if (data.CombatBridge == null)
            {
                return;
            }

            ICombatActor owner;
            if (!data.CombatBridge.TryGetActor(data.SourceActorId, out owner) || owner == null)
            {
                return;
            }

            Vector3 toOwner = owner.Position - transform.position;
            toOwner.y = 0f;
            if (toOwner.sqrMagnitude > 0.01f)
            {
                normalizedDirection = Vector3.RotateTowards(normalizedDirection, toOwner.normalized, HomingTurnRateRad * 2f * dt, 0f).normalized;
            }
        }

        private bool HasReachedOwner(Vector3 pos)
        {
            if (data.CombatBridge == null)
            {
                return false;
            }

            ICombatActor owner;
            if (!data.CombatBridge.TryGetActor(data.SourceActorId, out owner) || owner == null)
            {
                return true;
            }

            Vector3 delta = owner.Position - pos;
            return delta.x * delta.x + delta.z * delta.z <= 0.65f * 0.65f;
        }

        private void SteerTowardsNearestTarget(float dt)
        {
            if (data.CombatBridge == null)
            {
                return;
            }

            data.CombatBridge.GetActorsInRadiusXZ(transform.position, 9f, data.TargetTeam, aoeBuffer);
            ICombatActor best = null;
            float bestSqr = float.MaxValue;
            for (int i = 0; i < aoeBuffer.Count; i++)
            {
                ICombatActor c = aoeBuffer[i];
                if (c == null || !c.IsAlive || hitActorIds.Contains(c.ActorId))
                {
                    continue;
                }

                Vector3 d = c.Position - transform.position;
                float sqr = d.x * d.x + d.z * d.z;
                if (sqr < bestSqr)
                {
                    bestSqr = sqr;
                    best = c;
                }
            }

            if (best != null)
            {
                Vector3 toTarget = best.Position - transform.position;
                toTarget.y = 0f;
                if (toTarget.sqrMagnitude > 0.01f)
                {
                    normalizedDirection = Vector3.RotateTowards(normalizedDirection, toTarget.normalized, HomingTurnRateRad * dt, 0f).normalized;
                }
            }
        }

        private bool CheckWallCollision(Vector3 origin, Vector3 direction, float distance)
        {
            float castRadius = Mathf.Max(MinCastRadius, data.HitRadius * 0.45f);
            int hitCount = Physics.SphereCastNonAlloc(origin, castRadius, direction, wallHitBuffer, distance, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < hitCount; i++)
            {
                Collider col = wallHitBuffer[i].collider;
                if (IsWallCollider(col))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsWallCollider(Collider col)
        {
            if (col == null)
            {
                return false;
            }

            string name = col.gameObject.name;
            if (!string.IsNullOrEmpty(name) && name.IndexOf("Wall", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }

            return col.gameObject.CompareTag("Wall");
        }

        private void ApplyVisual(ProjectileSpawnData spawnData)
        {
            if (visualTransform != null)
            {
                float diameter = Mathf.Clamp(spawnData.HitRadius * 1.6f, 0.25f, 1.0f);
                visualTransform.localScale = new Vector3(diameter, diameter, diameter);
            }

            if (visualRenderer != null)
            {
                visualRenderer.material.color = spawnData.Color;
            }
        }

        private void Despawn()
        {
            if (!isActive)
            {
                return;
            }

            isActive = false;
            if (data.CombatBridge != null)
            {
                data.CombatBridge.UnregisterProjectile(data.ProjectileId);
            }

            if (onDespawn != null)
            {
                onDespawn(this);
            }
            else
            {
                gameObject.SetActive(false);
            }
        }
    }
}
