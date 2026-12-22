using UnityEngine;

namespace AiRougue.Runtime.Combat.Bridge
{
    public enum CombatTeam
    {
        Player = 0,
        Enemy = 1,
        Familiar = 2
    }

    /// <summary>
    /// 战斗实体统一契约（玩家、敌人、跟班均实现此接口，供 CombatBridge 与攻击行为解耦交互）。
    /// </summary>
    public interface ICombatActor
    {
        int ActorId { get; }
        CombatTeam Team { get; }
        Vector3 Position { get; }
        float CurrentHp { get; }
        float MaxHp { get; }
        bool IsAlive { get; }

        void TakeDamage(float amount, int sourceActorId, bool isCrit, int projectileId = 0);
        void Heal(float amount);
        void AddShield(float amount);
        void ApplyStun(float duration);
    }
}
