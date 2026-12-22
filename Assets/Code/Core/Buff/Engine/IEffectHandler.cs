using System.Collections.Generic;
using AiRougue.Core.Buff.Assembly;
using AiRougue.Core.Combat;

namespace AiRougue.Core.Buff.Engine
{
    public sealed class EffectExecutionContext
    {
        public BuffEngine Engine;
        public BuffEventContext EventContext;
        public GameEvent SourceEvent;
        public ComboInstance Combo;
        public List<int> TargetActorIds;
        public float PowerScale; // 正常结算为 1.0，M_double_trigger 延迟回响为 0.7
        public List<CombatCommand> OutputCommands;
    }

    /// <summary>
    /// 效果原子处理器接口（开放-封闭注册表模式，新增效果无需修改引擎核心循环）。
    /// </summary>
    public interface IEffectHandler
    {
        string EffectId { get; }
        void Execute(EffectExecutionContext context);
    }
}
