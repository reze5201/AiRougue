using System;
using System.Collections.Generic;
using UnityEngine;

namespace AiRougue.Runtime.Combat.Projectile
{
    /// <summary>
    /// 投射物对象池：按需创建并复用无碰撞体占位视觉的投射物对象。
    /// </summary>
    public class ProjectilePool : MonoBehaviour
    {
        private readonly Stack<Projectile> pool = new Stack<Projectile>(16);
        private int nextProjectileId = 1;
        private Action<Projectile> cachedDespawnAction;

        public int NextProjectileId
        {
            get { return nextProjectileId; }
        }

        public int PooledCount
        {
            get { return pool.Count; }
        }

        public int AllocateProjectileId()
        {
            return nextProjectileId++;
        }

        public Projectile Spawn(ProjectileSpawnData data)
        {
            if (data.ProjectileId <= 0)
            {
                data.ProjectileId = nextProjectileId++;
            }

            if (cachedDespawnAction == null)
            {
                cachedDespawnAction = HandleProjectileDespawn;
            }

            Projectile projectile = null;
            while (pool.Count > 0)
            {
                Projectile candidate = pool.Pop();
                if (candidate != null)
                {
                    projectile = candidate;
                    break;
                }
            }

            if (projectile == null)
            {
                projectile = CreateProjectile();
            }

            projectile.gameObject.SetActive(true);
            projectile.Initialize(data, cachedDespawnAction);
            return projectile;
        }

        private Projectile CreateProjectile()
        {
            GameObject root = new GameObject("Projectile");
            root.transform.SetParent(transform, false);
            Projectile projectile = root.AddComponent<Projectile>();

            GameObject visual = PlaceholderCombatVisuals.CreatePrimitive(
                PrimitiveType.Sphere,
                "Visual",
                Color.white,
                root.transform);
            visual.transform.localPosition = Vector3.zero;
            visual.transform.localScale = Vector3.one * 0.35f;
            projectile.BindVisual(visual.transform, visual.GetComponent<Renderer>());

            root.SetActive(false);
            return projectile;
        }

        private void HandleProjectileDespawn(Projectile projectile)
        {
            if (projectile == null)
            {
                return;
            }

            projectile.gameObject.SetActive(false);
            pool.Push(projectile);
        }
    }
}
