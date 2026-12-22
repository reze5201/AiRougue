using System;
using System.Collections.Generic;
using AiRougue.Runtime.Combat.Bridge;
using UnityEngine;

namespace AiRougue.Runtime.Combat.Projectile
{
    /// <summary>
    /// 对象池投射物生成参数（纯数据）。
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
    }

    /// <summary>
    /// 在 XZ 平面飞行的对象池投射物：逻辑命中通过 CombatBridge 查询，墙体通过 SphereCast 检测。
    /// </summary>
    public class Projectile : MonoBehaviour
    {
        private const float MinHitRadius = 0.05f;
        private const float MinCastRadius = 0.08f;
        private const float MaxSubStepDistance = 0.25f;

        private ProjectileSpawnData data;
        private Action<Projectile> onDespawn;
        private Vector3 normalizedDirection;
        private float travelledDistance;
        private bool isActive;

        private Transform visualTransform;
        private Renderer visualRenderer;

        private readonly List<ICombatActor> hitBuffer = new List<ICombatActor>(16);
        private readonly List<ICombatActor> aoeBuffer = new List<ICombatActor>(16);
        private readonly RaycastHit[] wallHitBuffer = new RaycastHit[16];

        public int ProjectileId
        {
            get { return data.ProjectileId; }
        }

        public bool IsActive
        {
            get { return isActive; }
        }

        public void Initialize(ProjectileSpawnData spawnData, Action<Projectile> despawnCallback)
        {
            data = spawnData;
            onDespawn = despawnCallback;

            Vector3 direction = spawnData.Direction;
            direction.y = 0f;
            if (direction.sqrMagnitude < 0.0001f)
            {
                direction = Vector3.forward;
            }
            else
            {
                direction.Normalize();
            }

            normalizedDirection = direction;
            travelledDistance = 0f;
            isActive = true;
            transform.position = spawnData.Origin;
            ApplyVisual(spawnData);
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
                if (CheckWallCollision(current, normalizedDirection, step))
                {
                    Despawn();
                    return;
                }

                Vector3 next = current + normalizedDirection * step;
                travelledDistance += step;

                if (TryHitTargets(next))
                {
                    Despawn();
                    return;
                }

                transform.position = next;

                if (travelledDistance >= data.MaxRange)
                {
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

            if (data.AoeRadius > 0f)
            {
                Explode(position);
                return true;
            }

            ICombatActor firstTarget = hitBuffer[0];
            if (firstTarget != null && firstTarget.IsAlive)
            {
                firstTarget.TakeDamage(data.Damage, data.SourceActorId, data.IsCrit, data.ProjectileId);
            }

            return true;
        }

        private void Explode(Vector3 center)
        {
            CombatBridge bridge = data.CombatBridge;
            if (bridge != null)
            {
                bridge.GetActorsInRadiusXZ(center, data.AoeRadius, data.TargetTeam, aoeBuffer);
                for (int i = 0; i < aoeBuffer.Count; i++)
                {
                    ICombatActor target = aoeBuffer[i];
                    if (target != null && target.IsAlive)
                    {
                        target.TakeDamage(data.Damage, data.SourceActorId, data.IsCrit, data.ProjectileId);
                    }
                }
            }

            SpawnAoeFlash(center, data.AoeRadius, data.Color);
        }

        private static void SpawnAoeFlash(Vector3 center, float radius, Color color)
        {
            float diameter = Mathf.Max(0.2f, radius * 2f);
            GameObject flash = PlaceholderCombatVisuals.CreatePrimitive(PrimitiveType.Sphere, "AoeFlash", color, null);
            flash.transform.position = new Vector3(center.x, 0.25f, center.z);
            flash.transform.localScale = new Vector3(diameter, 0.12f, diameter);
            PlaceholderCombatVisuals.DestroyAfter(flash, 0.18f);
        }

        private bool CheckWallCollision(Vector3 origin, Vector3 direction, float distance)
        {
            float castRadius = Mathf.Max(MinCastRadius, data.HitRadius * 0.75f);
            int hitCount = Physics.SphereCastNonAlloc(
                origin,
                castRadius,
                direction,
                wallHitBuffer,
                distance,
                ~0,
                QueryTriggerInteraction.Ignore);

            for (int i = 0; i < hitCount; i++)
            {
                Collider hitCollider = wallHitBuffer[i].collider;
                if (IsWallCollider(hitCollider))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsWallCollider(Collider hitCollider)
        {
            if (hitCollider == null)
            {
                return false;
            }

            string tag = hitCollider.tag;
            if (!string.IsNullOrEmpty(tag) && string.Equals(tag, "Wall", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            string objectName = hitCollider.gameObject.name;
            return !string.IsNullOrEmpty(objectName)
                && objectName.IndexOf("Wall", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private void ApplyVisual(ProjectileSpawnData spawnData)
        {
            if (visualTransform != null)
            {
                float diameter = Mathf.Max(0.12f, spawnData.HitRadius * 2f);
                if (spawnData.AoeRadius > 0f)
                {
                    visualTransform.localScale = new Vector3(diameter, diameter, diameter);
                }
                else
                {
                    visualTransform.localScale = new Vector3(diameter * 0.45f, diameter * 0.45f, diameter * 1.6f);
                }

                visualTransform.localRotation = Quaternion.LookRotation(normalizedDirection, Vector3.up);
            }

            PlaceholderCombatVisuals.SetRendererColor(visualRenderer, spawnData.Color);
        }

        private void Despawn()
        {
            if (!isActive)
            {
                return;
            }

            isActive = false;
            Action<Projectile> callback = onDespawn;
            onDespawn = null;
            if (callback != null)
            {
                callback(this);
            }
        }
    }

    /// <summary>
    /// 灰盒阶段共用的占位战斗视觉工具：创建无碰撞体彩色 Primitive，并安全销毁。
    /// </summary>
    internal static class PlaceholderCombatVisuals
    {
        private static readonly MaterialPropertyBlock SharedPropertyBlock = new MaterialPropertyBlock();

        public static GameObject CreatePrimitive(PrimitiveType primitiveType, string name, Color color, Transform parent)
        {
            GameObject go = GameObject.CreatePrimitive(primitiveType);
            go.name = name;
            if (parent != null)
            {
                go.transform.SetParent(parent, false);
            }

            Collider collider = go.GetComponent<Collider>();
            if (collider != null)
            {
                collider.enabled = false;
                DestroyObject(collider);
            }

            SetRendererColor(go.GetComponent<Renderer>(), color);
            return go;
        }

        public static void SetRendererColor(Renderer renderer, Color color)
        {
            if (renderer == null)
            {
                return;
            }

            SharedPropertyBlock.Clear();
            SharedPropertyBlock.SetColor("_Color", color);
            SharedPropertyBlock.SetColor("_BaseColor", color);
            renderer.SetPropertyBlock(SharedPropertyBlock);
        }

        public static void DestroyObject(UnityEngine.Object obj)
        {
            if (obj == null)
            {
                return;
            }

#if UNITY_EDITOR
            if (!Application.isPlaying)
            {
                UnityEngine.Object.DestroyImmediate(obj);
                return;
            }
#endif
            UnityEngine.Object.Destroy(obj);
        }

        public static void DestroyAfter(GameObject go, float delay)
        {
            if (go == null)
            {
                return;
            }

            if (Application.isPlaying)
            {
                UnityEngine.Object.Destroy(go, delay);
            }
            else
            {
                DestroyObject(go);
            }
        }
    }
}
