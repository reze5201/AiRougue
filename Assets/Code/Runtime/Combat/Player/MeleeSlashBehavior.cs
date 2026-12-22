using System.Collections.Generic;
using AiRougue.Core.Data;
using AiRougue.Runtime.Combat.Bridge;
using AiRougue.Runtime.Combat.Projectile;
using UnityEngine;

namespace AiRougue.Runtime.Combat.Player
{
    /// <summary>
    /// 近战扇形挥砍：Origin 为圆心、Range 为半径、前方 110° 扇形内造成伤害。
    /// </summary>
    public class MeleeSlashBehavior : IAttackBehavior
    {
        public const string Id = "melee_slash";
        private const float HalfAngleDegrees = 55f;
        private const float IndicatorLifetime = 0.12f;
        private static readonly float HalfAngleCos = Mathf.Cos(HalfAngleDegrees * Mathf.Deg2Rad);
        private static readonly Color IndicatorColor = new Color(1f, 0.72f, 0.3f, 1f);

        private readonly List<ICombatActor> hitBuffer = new List<ICombatActor>(16);

        public string BehaviorId
        {
            get { return Id; }
        }

        public void Execute(AttackContext context)
        {
            ICombatActor attacker = context.Attacker;
            CombatBridge bridge = context.CombatBridge;
            CharacterDef character = context.CharacterDef;
            if (attacker == null || bridge == null || character == null || character.BaseStats == null)
            {
                return;
            }

            float range = character.BaseStats.Range > 0f ? character.BaseStats.Range : 2f;
            if (bridge.BuffEngine != null)
            {
                range = Mathf.Max(1.2f, bridge.BuffEngine.Stats.GetFinal(AiRougue.Core.Stats.StatType.Range));
            }
            Vector3 aim = NormalizeDirection(context.AimDirection);
            Vector3 origin = context.Origin;
            CombatTeam targetTeam = attacker.Team == CombatTeam.Player
                ? CombatTeam.Enemy
                : CombatTeam.Player;

            bridge.GetActorsInRadiusXZ(origin, range, targetTeam, hitBuffer);
            for (int i = 0; i < hitBuffer.Count; i++)
            {
                ICombatActor target = hitBuffer[i];
                if (target == null || !target.IsAlive)
                {
                    continue;
                }

                Vector3 toTarget = target.Position - origin;
                toTarget.y = 0f;
                if (toTarget.sqrMagnitude > 0.0001f)
                {
                    Vector3 targetDirection = toTarget.normalized;
                    if (Vector3.Dot(aim, targetDirection) < HalfAngleCos)
                    {
                        continue;
                    }
                }

                target.TakeDamage(context.Damage, attacker.ActorId, context.IsCrit, 0);
            }

            SpawnIndicator(origin, aim, range);
            if (context.CameraFollow != null)
            {
                context.CameraFollow.AddShake(0.12f, 0.08f);
            }
        }

        private static Vector3 NormalizeDirection(Vector3 direction)
        {
            direction.y = 0f;
            if (direction.sqrMagnitude < 0.0001f)
            {
                return Vector3.forward;
            }

            return direction.normalized;
        }

        private static void SpawnIndicator(Vector3 origin, Vector3 aim, float range)
        {
            GameObject indicator = PlaceholderCombatVisuals.CreatePrimitive(
                PrimitiveType.Cube,
                "MeleeSlashIndicator",
                IndicatorColor,
                null);
            float distance = range * 0.45f;
            indicator.transform.position = new Vector3(origin.x + aim.x * distance, 0.35f, origin.z + aim.z * distance);
            indicator.transform.rotation = Quaternion.LookRotation(aim, Vector3.up);
            indicator.transform.localScale = new Vector3(range * 0.9f, 0.08f, range * 0.7f);
            PlaceholderCombatVisuals.DestroyAfter(indicator, IndicatorLifetime);
        }
    }
}
