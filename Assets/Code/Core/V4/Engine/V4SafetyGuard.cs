using System;
using System.Collections.Generic;

namespace AiRougue.Core.V4.Engine
{
    public enum V4SafetyInterceptKind
    {
        None = 0,
        CarrierIcdFloor = 1,
        CarrierRateCap = 2,
        GlobalRateCap = 3,
        MaxChainDepth = 4,
        ActorDeathDedup = 5,
        SummonCapOverflow = 6,
        FrameSummonThrottle = 7,
        InvulnActiveNoStack = 8,
        InvulnLockoutWindow = 9,
        DotHpLossInterval = 10,
        SameFrameAllyHurtCoalesced = 11,
        ProjectileCapFifo = 12
    }

    public struct V4SafetyInterceptRecord
    {
        public float Timestamp;
        public string CarrierId;
        public V4SafetyInterceptKind Kind;
        public string Detail;
    }

    /// <summary>
    /// V4 全局安全阀与硬上限守卫（任何法则均无法覆盖）：
    /// 1. 单载体全局触发下限 0.05s（每秒 ≤20 次），全角色每秒 ≤40 次；
    /// 2. 最大因果链递归深度 MaxChainDepth = 4；
    /// 3. 实体死亡去重 ActorDeathDedup（同一实体死亡每个载体最多消费 1 次）；
    /// 4. 随从硬上限（单技能 ≤12、全局 ≤24）与单帧实例化限流（≤4/帧）；
    /// 5. 无敌双锁（不可叠加刷新 + 结束后强制 0.20s 不可获无敌空窗期）；
    /// 6. 移动触发距离硬下限 1.8m；毒圈/DOT 掉血最小触发间隔 0.50s；同屏我方弹幕上限 120。
    /// </summary>
    public sealed class V4SafetyGuard
    {
        public const float GlobalIcdFloorSeconds = 0.05f;
        public const int MaxCarrierTriggersPerSecond = 20;
        public const int MaxGlobalTriggersPerSecond = 40;
        public const int MaxChainDepth = 4;
        public const int MaxSummonsPerCarrier = 12;
        public const int MaxSummonsGlobal = 24;
        public const int MaxSummonSpawnsPerFrame = 4;
        public const int MaxSummonQueueBacklog = 8;
        public const float InvulnLockoutSeconds = 0.20f;
        public const float MinMoveTriggerDistanceMeters = 1.8f;
        public const float DotHpLossMinIntervalSeconds = 0.50f;
        public const int MaxFriendlyProjectiles = 120;
        public const int MaxDetonateSummonsPerCast = 10;
        public const int MaxEchoTargets = 5;
        public const float ElementReactionIcdSeconds = 0.30f;
        public const int MaxElementReactionsPerTargetPerSec = 3;

        private const int MaxInterceptLogCount = 128;

        // 全角色 1 秒滑动窗口环形缓冲（零 GC）
        private readonly float[] globalTriggerRing = new float[MaxGlobalTriggersPerSecond];
        private int globalTriggerCursor;
        private int globalTriggerCount;

        // 每个载体的 1 秒滑动窗口 + 上次触发时间
        private readonly Dictionary<string, CarrierRateState> carrierRates = new Dictionary<string, CarrierRateState>(8, StringComparer.Ordinal);

        // 死亡事件去重：carrierId -> 已消费的 deadActorId 集合
        private readonly Dictionary<string, HashSet<int>> consumedDeaths = new Dictionary<string, HashSet<int>>(8, StringComparer.Ordinal);

        // 无敌双锁状态
        private float invulnEndTime = -100f;
        private float invulnLockoutUntil = -100f;

        // 同帧友方受伤合并 + DOT 掉血最小间隔 + 目标元素反应限流
        private int currentFrameIndex;
        private readonly Dictionary<string, int> lastAllyHurtFrameByCarrier = new Dictionary<string, int>(8, StringComparer.Ordinal);
        private readonly Dictionary<string, float> lastDotHpLossTimeByCarrier = new Dictionary<string, float>(8, StringComparer.Ordinal);
        private readonly Dictionary<int, float> lastReactionTimeByTarget = new Dictionary<int, float>(32);

        // 单帧随从实例化限流
        private int spawnsThisFrame;
        private readonly Dictionary<string, int> activeSummonsByCarrier = new Dictionary<string, int>(8, StringComparer.Ordinal);
        private int totalActiveSummons;

        // 拦截日志（用于溯源审计与 UI 展示，固定上限 128 防内存增长）+ 全程精准累计计数
        private readonly List<V4SafetyInterceptRecord> interceptLogs = new List<V4SafetyInterceptRecord>(MaxInterceptLogCount);
        private readonly int[] interceptTotals = new int[16];
        public IReadOnlyList<V4SafetyInterceptRecord> InterceptLogs { get { return interceptLogs; } }

        public int TotalActiveSummons { get { return totalActiveSummons; } }
        public float InvulnEndTime { get { return invulnEndTime; } }
        public float InvulnLockoutUntil { get { return invulnLockoutUntil; } }

        public void BeginFrame(int frameIndex)
        {
            if (frameIndex != currentFrameIndex)
            {
                currentFrameIndex = frameIndex;
                spawnsThisFrame = 0;
            }
        }

        public bool IsInvulnerableAt(float now)
        {
            return now < invulnEndTime;
        }

        public bool IsInInvulnLockoutAt(float now)
        {
            return now >= invulnEndTime && now < invulnLockoutUntil;
        }

        public bool CheckChainDepth(string carrierId, int chainDepth, float now)
        {
            if (chainDepth >= MaxChainDepth)
            {
                LogIntercept(now, carrierId, V4SafetyInterceptKind.MaxChainDepth, "链深度达到上限 " + MaxChainDepth);
                return false;
            }

            return true;
        }

        public bool HasConsumedActorDeath(string carrierId, int deadActorId)
        {
            if (deadActorId <= 0)
            {
                return false;
            }

            HashSet<int> set;
            return consumedDeaths.TryGetValue(carrierId, out set) && set.Contains(deadActorId);
        }

        public bool TryConsumeActorDeath(string carrierId, int deadActorId, float now)
        {
            if (deadActorId <= 0)
            {
                return true;
            }

            HashSet<int> set;
            if (!consumedDeaths.TryGetValue(carrierId, out set))
            {
                set = new HashSet<int>();
                consumedDeaths[carrierId] = set;
            }

            if (set.Count > 2048)
            {
                set.Clear();
            }

            if (!set.Add(deadActorId))
            {
                LogIntercept(now, carrierId, V4SafetyInterceptKind.ActorDeathDedup, "重复死亡事件已去重 Actor#" + deadActorId);
                return false;
            }

            return true;
        }

        public bool TryAllowAllyHurtThisFrame(string carrierId, float now)
        {
            int lastFrame;
            if (lastAllyHurtFrameByCarrier.TryGetValue(carrierId, out lastFrame) && lastFrame == currentFrameIndex)
            {
                LogIntercept(now, carrierId, V4SafetyInterceptKind.SameFrameAllyHurtCoalesced, "同帧多友方受伤合并为 1 次");
                return false;
            }

            lastAllyHurtFrameByCarrier[carrierId] = currentFrameIndex;
            return true;
        }

        public bool TryAllowDotHpLoss(string carrierId, float now)
        {
            float lastTime;
            if (lastDotHpLossTimeByCarrier.TryGetValue(carrierId, out lastTime)
                && (now - lastTime) < DotHpLossMinIntervalSeconds - 0.0001f)
            {
                LogIntercept(now, carrierId, V4SafetyInterceptKind.DotHpLossInterval, "毒圈/DOT 掉血触发受 0.50s 下限节流");
                return false;
            }

            lastDotHpLossTimeByCarrier[carrierId] = now;
            return true;
        }

        /// <summary>
        /// 元素反应内部冷却（0.30s，单目标每秒最多 3 次爆发，遵守 §4.3 硬上限）。
        /// </summary>
        public bool TryAllowElementReaction(int targetActorId, float now)
        {
            if (lastReactionTimeByTarget.Count > 512)
            {
                lastReactionTimeByTarget.Clear();
            }

            float lastTime;
            if (lastReactionTimeByTarget.TryGetValue(targetActorId, out lastTime)
                && (now - lastTime) < ElementReactionIcdSeconds - 0.0001f)
            {
                return false;
            }

            lastReactionTimeByTarget[targetActorId] = now;
            return true;
        }

        /// <summary>
        /// 校验并记账单载体触发下限（0.05s / 20次每秒）与全角色触发上限（40次每秒）。
        /// </summary>
        public bool TryConsumeTriggerBudget(string carrierId, float now)
        {
            CarrierRateState state;
            if (!carrierRates.TryGetValue(carrierId, out state))
            {
                state = new CarrierRateState();
                carrierRates[carrierId] = state;
            }

            // 1. 单载体 0.05s 全局下限
            if ((now - state.LastTriggerTime) < GlobalIcdFloorSeconds - 0.0001f)
            {
                LogIntercept(now, carrierId, V4SafetyInterceptKind.CarrierIcdFloor, "触发间隔低于全局下限 0.05s");
                return false;
            }

            // 2. 单载体每秒 ≤ 20 次
            int carrierInWindow = CountInOneSecondWindow(state.Ring, state.Count, now);
            if (carrierInWindow >= MaxCarrierTriggersPerSecond)
            {
                LogIntercept(now, carrierId, V4SafetyInterceptKind.CarrierRateCap, "单载体每秒触发已达上限 20");
                return false;
            }

            // 3. 全角色每秒 ≤ 40 次
            int globalInWindow = CountInOneSecondWindow(globalTriggerRing, globalTriggerCount, now);
            if (globalInWindow >= MaxGlobalTriggersPerSecond)
            {
                LogIntercept(now, carrierId, V4SafetyInterceptKind.GlobalRateCap, "全角色每秒触发已达上限 40");
                return false;
            }

            // 记账
            state.LastTriggerTime = now;
            state.Ring[state.Cursor] = now;
            state.Cursor = (state.Cursor + 1) % MaxCarrierTriggersPerSecond;
            if (state.Count < MaxCarrierTriggersPerSecond) state.Count++;

            globalTriggerRing[globalTriggerCursor] = now;
            globalTriggerCursor = (globalTriggerCursor + 1) % MaxGlobalTriggersPerSecond;
            if (globalTriggerCount < MaxGlobalTriggersPerSecond) globalTriggerCount++;
            return true;
        }

        /// <summary>
        /// 申请召唤随从名额：严格执行单技能 12、全局 24 硬上限与单帧 4 个限流，返回实际可生成数与溢出数。
        /// </summary>
        public void AllocateSummonQuota(
            string carrierId,
            int requestedCount,
            float now,
            out int allowedSpawnNow,
            out int overflowCount,
            out int deferredCount)
        {
            allowedSpawnNow = 0;
            overflowCount = 0;
            deferredCount = 0;

            if (requestedCount <= 0)
            {
                return;
            }

            int carrierActive = GetCarrierActiveSummons(carrierId);
            int carrierSpace = Math.Max(0, MaxSummonsPerCarrier - carrierActive);
            int globalSpace = Math.Max(0, MaxSummonsGlobal - totalActiveSummons);
            int capacityAllowed = Math.Min(requestedCount, Math.Min(carrierSpace, globalSpace));
            overflowCount = requestedCount - capacityAllowed;

            if (overflowCount > 0)
            {
                LogIntercept(now, carrierId, V4SafetyInterceptKind.SummonCapOverflow,
                    "随从达上限(" + carrierActive + "/" + MaxSummonsPerCarrier + ", 全局" + totalActiveSummons + "/" + MaxSummonsGlobal + ")，溢出 " + overflowCount + " 转灵魂震荡");
            }

            int frameSpace = Math.Max(0, MaxSummonSpawnsPerFrame - spawnsThisFrame);
            allowedSpawnNow = Math.Min(capacityAllowed, frameSpace);
            deferredCount = capacityAllowed - allowedSpawnNow;

            if (deferredCount > 0)
            {
                LogIntercept(now, carrierId, V4SafetyInterceptKind.FrameSummonThrottle,
                    "单帧随从实例化限流(" + MaxSummonSpawnsPerFrame + "/帧)，延后 " + deferredCount + " 个");
            }

            if (allowedSpawnNow > 0)
            {
                spawnsThisFrame += allowedSpawnNow;
                activeSummonsByCarrier[carrierId] = carrierActive + allowedSpawnNow;
                totalActiveSummons += allowedSpawnNow;
            }
        }

        public void NotifySummonDespawned(string carrierId, int count = 1)
        {
            if (count <= 0) return;
            int current = GetCarrierActiveSummons(carrierId);
            int removed = Math.Min(current, count);
            activeSummonsByCarrier[carrierId] = current - removed;
            totalActiveSummons = Math.Max(0, totalActiveSummons - removed);
        }

        public int GetCarrierActiveSummons(string carrierId)
        {
            int count;
            return activeSummonsByCarrier.TryGetValue(carrierId, out count) ? count : 0;
        }

        /// <summary>
        /// 尝试赋予无敌帧：无敌中不叠加/不刷新；无敌结束后强制 0.20s 不可获无敌空窗期。
        /// </summary>
        public bool TryGrantInvulnerability(string carrierId, float now, float durationSeconds)
        {
            if (durationSeconds <= 0f)
            {
                return false;
            }

            if (now < invulnEndTime)
            {
                LogIntercept(now, carrierId, V4SafetyInterceptKind.InvulnActiveNoStack, "无敌状态中禁止叠加或刷新持续时间");
                return false;
            }

            if (now < invulnLockoutUntil)
            {
                LogIntercept(now, carrierId, V4SafetyInterceptKind.InvulnLockoutWindow, "处于 0.20s 强制脆弱空窗期，无敌被拦截");
                return false;
            }

            invulnEndTime = now + durationSeconds;
            invulnLockoutUntil = invulnEndTime + InvulnLockoutSeconds;
            return true;
        }

        /// <summary>
        /// Boss 破妄重击：直接击碎无敌并延长锁窗。
        /// </summary>
        public void ShatterInvulnerability(float now, float silenceLockoutSeconds = 2.0f)
        {
            invulnEndTime = now;
            invulnLockoutUntil = Math.Max(invulnLockoutUntil, now + Math.Max(InvulnLockoutSeconds, silenceLockoutSeconds));
        }

        public int CountIntercepts(V4SafetyInterceptKind kind)
        {
            int idx = (int)kind;
            if (idx < 0 || idx >= interceptTotals.Length)
            {
                return 0;
            }

            return interceptTotals[idx];
        }

        private void LogIntercept(float now, string carrierId, V4SafetyInterceptKind kind, string detail)
        {
            int idx = (int)kind;
            if (idx >= 0 && idx < interceptTotals.Length)
            {
                interceptTotals[idx]++;
            }

            if (interceptLogs.Count >= MaxInterceptLogCount)
            {
                interceptLogs.RemoveAt(0);
            }

            interceptLogs.Add(new V4SafetyInterceptRecord
            {
                Timestamp = now,
                CarrierId = carrierId ?? string.Empty,
                Kind = kind,
                Detail = detail
            });
        }

        private static int CountInOneSecondWindow(float[] ring, int count, float now)
        {
            int hits = 0;
            float cutoff = now - 1.0f;
            for (int i = 0; i < count; i++)
            {
                if (ring[i] > cutoff)
                {
                    hits++;
                }
            }

            return hits;
        }

        private sealed class CarrierRateState
        {
            public float LastTriggerTime = -100f;
            public readonly float[] Ring = new float[MaxCarrierTriggersPerSecond];
            public int Cursor;
            public int Count;
        }
    }
}
