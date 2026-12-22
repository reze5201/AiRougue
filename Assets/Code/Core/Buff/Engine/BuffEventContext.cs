using System;
using System.Collections.Generic;
using AiRougue.Core.Combat;

namespace AiRougue.Core.Buff.Engine
{
    /// <summary>
    /// 方案.txt §2.2 事件结算上下文（同一上下文内同一组合最多触发一次；链深默认 3、硬上限 7）。
    /// </summary>
    public sealed class BuffEventContext
    {
        public const int DefaultMaxDepth = 3;
        public const int HardMaxDepth = 7;

        public int EventId;
        public int Depth;
        public int MaxDepth;
        public readonly HashSet<string> TriggeredComboIds = new HashSet<string>(StringComparer.Ordinal);

        public BuffEventContext(int eventId, int depth, int maxDepth)
        {
            EventId = eventId;
            Depth = depth;
            MaxDepth = Math.Min(HardMaxDepth, Math.Max(1, maxDepth));
        }
    }

    public struct BuffLogEntry
    {
        public float Timestamp;
        public int EventId;
        public int Depth;
        public GameEventKind EventKind;
        public string ComboId;
        public string EffectId;
        public int TargetCount;
        public string Note;
    }

    /// <summary>
    /// 可重放事件日志（方案.txt 附录 A：便于回归“同一 seed 同一结果”与调试排查）。
    /// </summary>
    public sealed class BuffEventLog
    {
        private readonly List<BuffLogEntry> entries = new List<BuffLogEntry>(128);
        private readonly int maxEntries;

        public BuffEventLog(int maxEntries = 512)
        {
            this.maxEntries = Math.Max(32, maxEntries);
        }

        public IReadOnlyList<BuffLogEntry> Entries
        {
            get { return entries; }
        }

        public void Record(BuffLogEntry entry)
        {
            if (entries.Count >= maxEntries)
            {
                entries.RemoveAt(0);
            }

            entries.Add(entry);
        }

        public void Clear()
        {
            entries.Clear();
        }
    }
}
