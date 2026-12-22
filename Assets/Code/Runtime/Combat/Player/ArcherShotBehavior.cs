using AiRougue.Core.Data;
using AiRougue.Runtime.Combat.Bridge;
using AiRougue.Runtime.Combat.Projectile;
using UnityEngine;

namespace AiRougue.Runtime.Combat.Player
{
    /// <summary>
    /// 射手高速直线箭矢。
    /// </summary>
    public class ArcherShotBehavior : IAttackBehavior
    {
        public const string Id = "archer_shot";
        private const float HitRadius = 0.35f;
        private static readonly Color ProjectileColor = new Color(1f, 0.95f, 0.55f, 1f);

        public string BehaviorId
        {
            get { return Id; }
        }

        public void Execute(AttackContext context)
        {
            ICombatActor attacker = context.Attacker;
            CharacterDef character = context.CharacterDef;
            ProjectilePool pool = context.ProjectilePool;
            if (attacker == null || character == null || character.BaseStats == null || pool == null)
            {
                return;
            }

            Vector3 aim = NormalizeDirection(context.AimDirection);
            float speed = character.BaseStats.ProjectileSpeed > 0f ? character.BaseStats.ProjectileSpeed : 18f;
            float maxRange = character.BaseStats.Range > 0f ? character.BaseStats.Range : 8f;
            CombatTeam targetTeam = attacker.Team == CombatTeam.Player
                ? CombatTeam.Enemy
                : CombatTeam.Player;

            ProjectileSpawnData data = new ProjectileSpawnData();
            data.ProjectileId = 0;
            data.SourceActorId = attacker.ActorId;
            data.TargetTeam = targetTeam;
            data.Origin = context.Origin;
            data.Direction = aim;
            data.Speed = speed;
            data.MaxRange = maxRange;
            data.Damage = context.Damage;
            data.IsCrit = context.IsCrit;
            data.HitRadius = HitRadius;
            data.AoeRadius = 0f;
            data.Color = ProjectileColor;
            data.CombatBridge = context.CombatBridge;
            pool.Spawn(data);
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
    }
}
