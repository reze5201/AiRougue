using AiRougue.Core.Data;
using AiRougue.Runtime.CameraRig;
using AiRougue.Runtime.Combat.Bridge;
using AiRougue.Runtime.Combat.Projectile;
using UnityEngine;

namespace AiRougue.Runtime.Combat.Player
{
    /// <summary>
    /// 普攻行为执行上下文。
    /// </summary>
    public struct AttackContext
    {
        public ICombatActor Attacker;
        public CharacterDef CharacterDef;
        public Vector3 Origin;
        public Vector3 AimDirection;
        public float Damage;
        public bool IsCrit;
        public CombatBridge CombatBridge;
        public ProjectilePool ProjectilePool;
        public TopDownCameraFollow CameraFollow;

        public CharacterDef Character
        {
            get { return CharacterDef; }
            set { CharacterDef = value; }
        }
    }
}
