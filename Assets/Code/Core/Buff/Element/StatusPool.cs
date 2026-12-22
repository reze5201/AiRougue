using System;
using System.Collections.Generic;

namespace AiRougue.Core.Buff.Element
{
    /// <summary>
    /// 单个实体的状态池（对照方案.txt §10.3）：不消耗、不叠层、重复施加取较长剩余时间。
    /// </summary>
    public sealed class StatusPool
    {
        public sealed class StatusEntry
        {
            public StatusType Status;
            public float RemainingSeconds;
            public float TickDamagePerSecond;
            public int SourceActorId;
        }

        private readonly Dictionary<StatusType, StatusEntry> entries = new Dictionary<StatusType, StatusEntry>();
        private readonly List<StatusType> expiredBuffer = new List<StatusType>(8);

        public int ActiveCount
        {
            get { return entries.Count; }
        }

        public bool HasStatus(StatusType status)
        {
            if (status == StatusType.None)
            {
                return false;
            }

            StatusEntry entry;
            return entries.TryGetValue(status, out entry) && entry.RemainingSeconds > 0f;
        }

        public void Apply(StatusType status, float durationSeconds, int sourceActorId, float tickDps = 0f)
        {
            if (status == StatusType.None || durationSeconds <= 0f)
            {
                return;
            }

            StatusEntry existing;
            if (entries.TryGetValue(status, out existing))
            {
                existing.RemainingSeconds = Math.Max(existing.RemainingSeconds, durationSeconds);
                existing.TickDamagePerSecond = Math.Max(existing.TickDamagePerSecond, tickDps);
                existing.SourceActorId = sourceActorId;
            }
            else
            {
                entries[status] = new StatusEntry
                {
                    Status = status,
                    RemainingSeconds = durationSeconds,
                    TickDamagePerSecond = tickDps,
                    SourceActorId = sourceActorId
                };
            }
        }

        public float Tick(float deltaTime, float tickRateMultiplier, bool poisonNoDecay)
        {
            if (deltaTime <= 0f || entries.Count == 0)
            {
                return 0f;
            }

            float totalDotDamage = 0f;
            expiredBuffer.Clear();

            foreach (KeyValuePair<StatusType, StatusEntry> kv in entries)
            {
                StatusEntry entry = kv.Value;
                if (entry.TickDamagePerSecond > 0f)
                {
                    totalDotDamage += entry.TickDamagePerSecond * deltaTime * Math.Max(0.2f, tickRateMultiplier);
                }

                if (poisonNoDecay && entry.Status == StatusType.Toxin)
                {
                    continue;
                }

                entry.RemainingSeconds -= deltaTime;
                if (entry.RemainingSeconds <= 0f)
                {
                    expiredBuffer.Add(kv.Key);
                }
            }

            for (int i = 0; i < expiredBuffer.Count; i++)
            {
                entries.Remove(expiredBuffer[i]);
            }

            return totalDotDamage;
        }

        public void Clear()
        {
            entries.Clear();
        }

        public void CopyActiveTo(StatusPool other)
        {
            if (other == null)
            {
                return;
            }

            foreach (KeyValuePair<StatusType, StatusEntry> kv in entries)
            {
                if (kv.Value.RemainingSeconds > 0f)
                {
                    other.Apply(kv.Key, kv.Value.RemainingSeconds, kv.Value.SourceActorId, kv.Value.TickDamagePerSecond);
                }
            }
        }
    }
}
