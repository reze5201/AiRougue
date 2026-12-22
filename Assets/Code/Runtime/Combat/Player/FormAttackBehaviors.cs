using System.Collections.Generic;
using AiRougue.Core.Combat;
using AiRougue.Core.Stats;
using AiRougue.Runtime.Combat.Bridge;
using AiRougue.Runtime.Combat.Projectile;
using UnityEngine;

namespace AiRougue.Runtime.Combat.Player
{
    /// <summary>
    /// 方案.txt §9.4 全部 10 种攻击形态（form_*）的真实运行时行为实现，确保任意形态抽到立刻质变、绝不吞 Buff。
    /// </summary>
    public static class FormAttackBehaviors
    {
        public static void RegisterAllForms(AttackBehaviorRegistry registry)
        {
            if (registry == null) return;
            registry.Register(new MeleeThrowFormBehavior());
            registry.Register(new BoomerangFormBehavior());
            registry.Register(new SpellSwordFormBehavior());
            registry.Register(new BeamFormBehavior());
            registry.Register(new LaserFormBehavior());
            registry.Register(new MissileFormBehavior());
            registry.Register(new ShotgunFormBehavior());
            registry.Register(new ChainLightningFormBehavior());
            registry.Register(new SummonAttackFormBehavior());
            registry.Register(new OrbitalFormBehavior());
        }

        internal static void SpawnMultiSpreadProjectiles(
            AttackContext ctx,
            int baseCount,
            float spreadDegrees,
            float speed,
            float range,
            float damage,
            float hitRadius,
            float aoeRadius,
            Color color,
            int extraPierce = 0,
            bool canReturn = false,
            bool isHoming = false)
        {
            if (ctx.ProjectilePool == null || ctx.CombatBridge == null) return;

            int bonusProj = 0;
            if (ctx.CombatBridge.BuffEngine != null)
            {
                bonusProj = Mathf.Max(0, ctx.CombatBridge.BuffEngine.GetProjectileModifiers().ProjectileCount - 1);
            }

            int total = Mathf.Max(1, baseCount + bonusProj);
            float baseAngle = Mathf.Atan2(ctx.AimDirection.x, ctx.AimDirection.z) * Mathf.Rad2Deg;
            float step = total > 1 ? spreadDegrees / (total - 1) : 0f;
            float start = baseAngle - (total > 1 ? spreadDegrees * 0.5f : 0f);

            for (int i = 0; i < total; i++)
            {
                float rad = (start + step * i) * Mathf.Deg2Rad;
                Vector3 dir = new Vector3(Mathf.Sin(rad), 0f, Mathf.Cos(rad));
                ctx.ProjectilePool.Spawn(new ProjectileSpawnData
                {
                    SourceActorId = ctx.Attacker.ActorId,
                    TargetTeam = CombatTeam.Enemy,
                    Origin = ctx.Origin,
                    Direction = dir,
                    Speed = speed,
                    MaxRange = range,
                    Damage = damage,
                    IsCrit = ctx.IsCrit,
                    HitRadius = hitRadius,
                    AoeRadius = aoeRadius,
                    Color = color,
                    CombatBridge = ctx.CombatBridge,
                    Pool = ctx.ProjectilePool,
                    ExtraPierce = extraPierce,
                    CanReturn = canReturn,
                    IsHoming = isHoming
                });
            }
        }

        private static float GetEffectiveRange(AttackContext ctx, float fallback)
        {
            if (ctx.CombatBridge != null && ctx.CombatBridge.BuffEngine != null)
            {
                return Mathf.Max(fallback, ctx.CombatBridge.BuffEngine.Stats.GetFinal(StatType.Range));
            }

            return fallback;
        }

        private static float GetEffectiveProjSpeed(AttackContext ctx, float fallback)
        {
            if (ctx.CombatBridge != null && ctx.CombatBridge.BuffEngine != null)
            {
                float s = ctx.CombatBridge.BuffEngine.Stats.GetFinal(StatType.ProjectileSpeed);
                if (s > 1f) return s;
            }

            return fallback;
        }

        // 108: 近战掷出（飞出返回）
        private sealed class MeleeThrowFormBehavior : IAttackBehavior
        {
            public string BehaviorId { get { return "form_melee_throw"; } }
            public void Execute(AttackContext ctx)
            {
                SpawnMultiSpreadProjectiles(ctx, 1, 14f, 14f, GetEffectiveRange(ctx, 7.5f), ctx.Damage * 1.05f, 0.50f, 0f,
                    new Color(0.95f, 0.72f, 0.35f), extraPierce: 2, canReturn: true);
            }
        }

        // 109: 回旋标（高速穿透往返）
        private sealed class BoomerangFormBehavior : IAttackBehavior
        {
            public string BehaviorId { get { return "form_boomerang"; } }
            public void Execute(AttackContext ctx)
            {
                SpawnMultiSpreadProjectiles(ctx, 1, 16f, 16f, GetEffectiveRange(ctx, 8.5f), ctx.Damage * 0.95f, 0.48f, 0f,
                    new Color(0.35f, 0.95f, 0.85f), extraPierce: 3, canReturn: true);
            }
        }

        // 110: 法术剑气（近战挥砍 + 同步释放剑气）
        private sealed class SpellSwordFormBehavior : IAttackBehavior
        {
            private readonly MeleeSlashBehavior slash = new MeleeSlashBehavior();
            public string BehaviorId { get { return "form_spell_sword"; } }
            public void Execute(AttackContext ctx)
            {
                slash.Execute(ctx);
                SpawnMultiSpreadProjectiles(ctx, 1, 12f, 16f, GetEffectiveRange(ctx, 8.5f), ctx.Damage * 0.75f, 0.55f, 0f,
                    new Color(0.55f, 0.85f, 1f), extraPierce: 2);
            }
        }

        // 111: 持续光束（宽线穿透全部敌人 + 光束占位线）
        private sealed class BeamFormBehavior : IAttackBehavior
        {
            private readonly List<ICombatActor> buffer = new List<ICombatActor>(16);
            public string BehaviorId { get { return "form_beam"; } }
            public void Execute(AttackContext ctx)
            {
                ExecuteLineBeam(ctx, buffer, GetEffectiveRange(ctx, 10f), 1.0f, ctx.Damage * 1.15f, new Color(0.25f, 0.95f, 1f));
            }
        }

        // 112: 瞬发激光（细长高伤穿透激光）
        private sealed class LaserFormBehavior : IAttackBehavior
        {
            private readonly List<ICombatActor> buffer = new List<ICombatActor>(16);
            public string BehaviorId { get { return "form_laser"; } }
            public void Execute(AttackContext ctx)
            {
                ExecuteLineBeam(ctx, buffer, GetEffectiveRange(ctx, 13f), 0.65f, ctx.Damage * 1.35f, new Color(1f, 0.25f, 0.35f));
            }
        }

        // 113: 追踪导弹（自动拐弯 + 范围爆炸）
        private sealed class MissileFormBehavior : IAttackBehavior
        {
            public string BehaviorId { get { return "form_missile"; } }
            public void Execute(AttackContext ctx)
            {
                SpawnMultiSpreadProjectiles(ctx, 1, 20f, GetEffectiveProjSpeed(ctx, 11f), GetEffectiveRange(ctx, 11f),
                    ctx.Damage * 1.05f, 0.42f, 1.9f, new Color(1f, 0.52f, 0.15f), isHoming: true);
            }
        }

        // 114: 扇形霰弹（5 发扇形齐射）
        private sealed class ShotgunFormBehavior : IAttackBehavior
        {
            public string BehaviorId { get { return "form_shotgun"; } }
            public void Execute(AttackContext ctx)
            {
                SpawnMultiSpreadProjectiles(ctx, 5, 42f, GetEffectiveProjSpeed(ctx, 16f), GetEffectiveRange(ctx, 7.5f),
                    ctx.Damage * 0.45f, 0.32f, 0f, new Color(1f, 0.85f, 0.35f));
            }
        }

        // 115: 连锁闪电（命中首目标后跳跃至最多 4 个附近敌人）
        private sealed class ChainLightningFormBehavior : IAttackBehavior
        {
            private readonly List<ICombatActor> buffer = new List<ICombatActor>(16);
            private readonly HashSet<int> visited = new HashSet<int>();
            public string BehaviorId { get { return "form_chain_lightning"; } }

            public void Execute(AttackContext ctx)
            {
                if (ctx.CombatBridge == null) return;
                float range = GetEffectiveRange(ctx, 9.5f);
                ctx.CombatBridge.GetActorsInRadiusXZ(ctx.Origin, range, CombatTeam.Enemy, buffer);
                if (buffer.Count == 0) return;

                visited.Clear();
                ICombatActor current = FindBestInAim(ctx.Origin, ctx.AimDirection, buffer, visited);
                if (current == null) return;

                Vector3 prevPos = ctx.Origin;
                int maxJumps = 4;
                for (int jump = 0; jump < maxJumps && current != null; jump++)
                {
                    visited.Add(current.ActorId);
                    SpawnBeamVisual(prevPos, current.Position + Vector3.up * 0.6f, 0.22f, new Color(0.45f, 0.78f, 1f), 0.14f);
                    current.TakeDamage(ctx.Damage * (jump == 0 ? 1.0f : 0.75f), ctx.Attacker.ActorId, ctx.IsCrit, 0);

                    prevPos = current.Position + Vector3.up * 0.6f;
                    ctx.CombatBridge.GetActorsInRadiusXZ(current.Position, 5.5f, CombatTeam.Enemy, buffer);
                    current = FindNearestUnvisited(current.Position, buffer, visited);
                }
            }
        }

        // 116: 召唤攻击（主攻击直接召唤微型跟班参战）
        private sealed class SummonAttackFormBehavior : IAttackBehavior
        {
            public string BehaviorId { get { return "form_summon_attack"; } }
            public void Execute(AttackContext ctx)
            {
                if (ctx.CombatBridge == null) return;
                ctx.CombatBridge.SpawnFamiliarDirect(ctx.Origin + ctx.AimDirection * 1.1f, true, 9f);
                SpawnMultiSpreadProjectiles(ctx, 1, 10f, 13f, GetEffectiveRange(ctx, 8f), ctx.Damage * 0.65f, 0.35f, 0f,
                    new Color(0.55f, 1f, 0.70f));
            }
        }

        // 117: 环绕攻击（向四周释放 4 发短距环绕冲击波/回旋球）
        private sealed class OrbitalFormBehavior : IAttackBehavior
        {
            public string BehaviorId { get { return "form_orbital"; } }
            public void Execute(AttackContext ctx)
            {
                SpawnMultiSpreadProjectiles(ctx, 4, 270f, 11f, 4.2f, ctx.Damage * 0.85f, 0.50f, 1.2f,
                    new Color(0.75f, 0.45f, 1f), extraPierce: 2, canReturn: true);
            }
        }

        private static void ExecuteLineBeam(AttackContext ctx, List<ICombatActor> buffer, float length, float halfWidth, float damage, Color color)
        {
            if (ctx.CombatBridge == null) return;
            Vector3 end = ctx.Origin + ctx.AimDirection * length;
            SpawnBeamVisual(ctx.Origin, end, halfWidth * 0.8f, color, 0.14f);

            ctx.CombatBridge.GetActorsInRadiusXZ(ctx.Origin + ctx.AimDirection * (length * 0.5f), length * 0.6f + halfWidth, CombatTeam.Enemy, buffer);
            for (int i = 0; i < buffer.Count; i++)
            {
                ICombatActor e = buffer[i];
                if (e == null || !e.IsAlive) continue;
                Vector3 rel = e.Position - ctx.Origin;
                rel.y = 0f;
                float proj = Vector3.Dot(rel, ctx.AimDirection);
                if (proj < -0.5f || proj > length + 0.5f) continue;
                Vector3 perp = rel - ctx.AimDirection * proj;
                if (perp.sqrMagnitude <= (halfWidth + 0.45f) * (halfWidth + 0.45f))
                {
                    e.TakeDamage(damage, ctx.Attacker.ActorId, ctx.IsCrit, 0);
                }
            }
        }

        private static ICombatActor FindBestInAim(Vector3 origin, Vector3 aimDir, List<ICombatActor> list, HashSet<int> visited)
        {
            ICombatActor best = null;
            float bestScore = float.MinValue;
            for (int i = 0; i < list.Count; i++)
            {
                ICombatActor c = list[i];
                if (c == null || !c.IsAlive || visited.Contains(c.ActorId)) continue;
                Vector3 d = c.Position - origin;
                d.y = 0f;
                float dist = Mathf.Max(0.2f, d.magnitude);
                float align = Vector3.Dot(d / dist, aimDir);
                float score = align * 10f - dist * 0.5f;
                if (score > bestScore)
                {
                    bestScore = score;
                    best = c;
                }
            }

            return best;
        }

        private static ICombatActor FindNearestUnvisited(Vector3 origin, List<ICombatActor> list, HashSet<int> visited)
        {
            ICombatActor best = null;
            float bestSqr = float.MaxValue;
            for (int i = 0; i < list.Count; i++)
            {
                ICombatActor c = list[i];
                if (c == null || !c.IsAlive || visited.Contains(c.ActorId)) continue;
                Vector3 d = c.Position - origin;
                float sqr = d.x * d.x + d.z * d.z;
                if (sqr < bestSqr)
                {
                    bestSqr = sqr;
                    best = c;
                }
            }

            return best;
        }

        private static void SpawnBeamVisual(Vector3 start, Vector3 end, float width, Color color, float duration)
        {
            Vector3 delta = end - start;
            float len = delta.magnitude;
            if (len < 0.05f) return;

            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = "BeamVfx";
            Collider col = go.GetComponent<Collider>();
            if (col != null) Object.Destroy(col);

            go.transform.position = (start + end) * 0.5f;
            go.transform.rotation = Quaternion.LookRotation(delta.normalized, Vector3.up);
            go.transform.localScale = new Vector3(Mathf.Max(0.12f, width), 0.14f, len);

            Renderer r = go.GetComponent<Renderer>();
            if (r != null) r.material.color = color;
            Object.Destroy(go, duration);
        }
    }
}
