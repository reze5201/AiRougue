namespace AiRougue.Runtime.Combat.Player
{
    /// <summary>
    /// 可扩展的普攻行为接口：由 characters.json 的 attackBehaviorId 匹配。
    /// </summary>
    public interface IAttackBehavior
    {
        string BehaviorId { get; }

        void Execute(AttackContext context);
    }
}
