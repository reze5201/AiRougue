using System.Collections.Generic;

namespace AiRougue.Core.Combat
{
    /// <summary>
    /// 战斗事件接收器接口（P2 将由 BuffEngine 实现并注入 CombatBridge）。
    /// </summary>
    public interface ICombatEventSink
    {
        void ProcessEvent(GameEvent gameEvent, List<CombatCommand> outputCommands);
    }

    /// <summary>
    /// P1 占位空实现：记录最近事件但不产出额外 Buff 指令。
    /// </summary>
    public sealed class NullCombatEventSink : ICombatEventSink
    {
        public int ProcessedEventCount { get; private set; }
        public GameEvent LastEvent { get; private set; }

        public void ProcessEvent(GameEvent gameEvent, List<CombatCommand> outputCommands)
        {
            ProcessedEventCount++;
            LastEvent = gameEvent;
        }
    }
}
