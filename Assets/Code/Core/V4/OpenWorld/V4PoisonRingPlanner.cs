using System;
using System.Collections.Generic;
using AiRougue.Core.Combat;
using AiRougue.Core.V4.Data;

namespace AiRougue.Core.V4.OpenWorld
{
    /// <summary>
    /// 《未竟之页》环形扇区大平原分区与 BFS 连通性校验毒圈规划器（纯 C#，零 Unity 依赖）。
    /// 严格参照原版设计：中央「起笔台」圆形安全区（CenterSafeRadius）+ 外围等角六大扇区（WorldRadius），
    /// 缩圈时蚀环从扇区外围 WorldRadius 沿半径平滑向起笔台 CenterSafeRadius 推进。
    /// </summary>
    public sealed class V4PoisonRingPlanner
    {
        public const float WorldRadius = 105f;
        public const float CenterSafeRadius = 15f;

        private readonly List<V4RegionRuntimeState> regions = new List<V4RegionRuntimeState>(6);
        private readonly Dictionary<string, V4RegionRuntimeState> byId = new Dictionary<string, V4RegionRuntimeState>(6, StringComparer.Ordinal);
        private readonly HashSet<string> activeRegionIdSet = new HashSet<string>(StringComparer.Ordinal);
        private readonly Dictionary<string, float> sectorCenterRadById = new Dictionary<string, float>(6, StringComparer.Ordinal);
        private readonly Dictionary<string, float> sectorHalfSpanRadById = new Dictionary<string, float>(6, StringComparer.Ordinal);

        public IReadOnlyList<V4RegionRuntimeState> Regions { get { return regions; } }

        public V4PoisonRingPlanner(IReadOnlyList<V4RegionDef> allRegionDefs, bool mvpOnly)
        {
            for (int i = 0; i < allRegionDefs.Count; i++)
            {
                V4RegionDef def = allRegionDefs[i];
                if (mvpOnly && !def.MvpEnabled)
                {
                    continue;
                }

                V4RegionRuntimeState state = new V4RegionRuntimeState
                {
                    Def = def,
                    IsEliminated = false,
                    IsWarnedForNextShrink = false,
                    ShrinkProgress = 0f,
                    ShopCleanserStock = Math.Max(1, def.ShopCleanserStock),
                    AltarCompleted = false
                };
                regions.Add(state);
                byId[def.Id] = state;
                activeRegionIdSet.Add(def.Id);
            }

            AssignSectorAngles();
        }

        private void AssignSectorAngles()
        {
            sectorCenterRadById.Clear();
            sectorHalfSpanRadById.Clear();
            int n = regions.Count;
            if (n <= 0) return;

            float halfSpan = (float)(Math.PI / n);
            if (n == 6)
            {
                // 完整 6 区：严格沿用各生态区配置方位（正北 +90° 起顺时针每 60° 一境）
                for (int i = 0; i < n; i++)
                {
                    V4RegionDef d = regions[i].Def;
                    float mid = (float)Math.Atan2(d.CenterZ, d.CenterX);
                    sectorCenterRadById[d.Id] = mid;
                    sectorHalfSpanRadById[d.Id] = halfSpan;
                }
            }
            else
            {
                // 3 区 MVP 等非 6 区模式：正北 +90° 起顺时针均分整圆，保证零缝隙零重叠
                float step = (float)(Math.PI * 2.0 / n);
                for (int i = 0; i < n; i++)
                {
                    float mid = (float)(Math.PI * 0.5) - i * step;
                    sectorCenterRadById[regions[i].Def.Id] = mid;
                    sectorHalfSpanRadById[regions[i].Def.Id] = halfSpan;
                }
            }
        }

        public int AliveRegionCount
        {
            get
            {
                int count = 0;
                for (int i = 0; i < regions.Count; i++)
                {
                    if (!regions[i].IsEliminated) count++;
                }
                return count;
            }
        }

        public V4RegionRuntimeState GetRegionState(string regionId)
        {
            V4RegionRuntimeState state;
            return !string.IsNullOrEmpty(regionId) && byId.TryGetValue(regionId, out state) ? state : null;
        }

        public float GetSectorMidAngleRad(V4RegionRuntimeState target)
        {
            if (target == null || target.Def == null) return 0f;
            float rad;
            return sectorCenterRadById.TryGetValue(target.Def.Id, out rad)
                ? rad
                : (float)Math.Atan2(target.Def.CenterZ, target.Def.CenterX);
        }

        public void GetSectorAngles(V4RegionRuntimeState target, out float startRad, out float endRad)
        {
            float mid = GetSectorMidAngleRad(target);
            float half;
            if (target == null || target.Def == null || !sectorHalfSpanRadById.TryGetValue(target.Def.Id, out half))
            {
                half = (float)(Math.PI / Math.Max(1, regions.Count));
            }
            startRad = mid - half;
            endRad = mid + half;
        }

        /// <summary>
        /// 计算指定区域在中心径向距离 radius 处的世界坐标（与 3D 扇区网格 100% 对齐）。
        /// </summary>
        public Vec3 GetSectorPoint(V4RegionRuntimeState target, float radialDist, float perpOffset = 0f)
        {
            float rad = GetSectorMidAngleRad(target);
            float perp = rad + (float)(Math.PI * 0.5);
            float x = (float)Math.Cos(rad) * radialDist + (float)Math.Cos(perp) * perpOffset;
            float z = (float)Math.Sin(rad) * radialDist + (float)Math.Sin(perp) * perpOffset;
            return new Vec3(x, 0f, z);
        }

        public bool IsInsideOriginDesk(Vec3 pos)
        {
            return (pos.X * pos.X + pos.Z * pos.Z) < (CenterSafeRadius * CenterSafeRadius);
        }

        /// <summary>
        /// 判断某点是否严格处于指定生态区扇区内部（且不在中央绝对安全区、不越出大平原外缘）。
        /// </summary>
        public bool IsPositionInsideRegion(Vec3 pos, string regionId, float radialMargin = 0f)
        {
            if (string.IsNullOrEmpty(regionId)) return false;
            float distSq = pos.X * pos.X + pos.Z * pos.Z;
            float minR = CenterSafeRadius + Math.Max(0f, radialMargin);
            float maxR = WorldRadius - Math.Max(0f, radialMargin);
            if (distSq < minR * minR || distSq > maxR * maxR) return false;

            V4RegionRuntimeState reg = GetRegionAtPosition(pos);
            return reg != null && reg.Def != null && string.Equals(reg.Def.Id, regionId, StringComparison.Ordinal);
        }

        /// <summary>
        /// 将任意坐标严格限制在指定生态区扇区内部：不可进入中央绝对安全区、不可跨入相邻生态区、不可越出大平原外框。
        /// </summary>
        public Vec3 ClampPositionToRegion(Vec3 pos, string regionId, float radialMargin = 1.6f, float angleMarginDeg = 2.5f)
        {
            V4RegionRuntimeState reg = GetRegionState(regionId);
            if (reg == null)
            {
                return ClampOutsideOriginDesk(pos, radialMargin);
            }

            float minR = CenterSafeRadius + Math.Max(0.5f, radialMargin);
            float maxR = Math.Max(minR + 1f, WorldRadius - Math.Max(0.5f, radialMargin));
            float midRad = GetSectorMidAngleRad(reg);
            float halfSpan;
            if (!sectorHalfSpanRadById.TryGetValue(reg.Def.Id, out halfSpan))
            {
                halfSpan = (float)(Math.PI / Math.Max(1, regions.Count));
            }

            float angleMarginRad = (float)(Math.Max(0f, angleMarginDeg) * Math.PI / 180.0);
            float maxHalf = Math.Max(0.05f, halfSpan - angleMarginRad);

            float r = (float)Math.Sqrt(pos.X * pos.X + pos.Z * pos.Z);
            float ang = r > 0.001f ? (float)Math.Atan2(pos.Z, pos.X) : midRad;
            float diff = NormalizeAnglePi(ang - midRad);

            float clampedR = Math.Max(minR, Math.Min(maxR, r));
            float clampedDiff = Math.Max(-maxHalf, Math.Min(maxHalf, diff));
            float finalAng = midRad + clampedDiff;

            return new Vec3(
                (float)Math.Cos(finalAng) * clampedR,
                0f,
                (float)Math.Sin(finalAng) * clampedR);
        }

        /// <summary>
        /// 将任意坐标严格限制在中央绝对安全区（起笔台）之外且在大平原外框之内（供夜审官/终局 Boss 使用）。
        /// </summary>
        public Vec3 ClampOutsideOriginDesk(Vec3 pos, float radialMargin = 1.8f)
        {
            float minR = CenterSafeRadius + Math.Max(0.5f, radialMargin);
            float maxR = Math.Max(minR + 1f, WorldRadius - Math.Max(0.5f, radialMargin));
            float r = (float)Math.Sqrt(pos.X * pos.X + pos.Z * pos.Z);
            if (r < 0.001f)
            {
                return new Vec3(minR, 0f, 0f);
            }

            float clampedR = Math.Max(minR, Math.Min(maxR, r));
            if (Math.Abs(clampedR - r) < 0.0001f)
            {
                return new Vec3(pos.X, 0f, pos.Z);
            }

            float scale = clampedR / r;
            return new Vec3(pos.X * scale, 0f, pos.Z * scale);
        }

        /// <summary>
        /// 按扇区方位角 O(N) 判定任意 XZ 坐标所属生态区（与原版 getBiomeAt 一致）。
        /// </summary>
        public V4RegionRuntimeState GetRegionAtPosition(Vec3 pos)
        {
            if (regions.Count == 0) return null;
            float ang = (float)Math.Atan2(pos.Z, pos.X);
            V4RegionRuntimeState best = regions[0];
            float bestDiff = float.MaxValue;
            for (int i = 0; i < regions.Count; i++)
            {
                float mid = GetSectorMidAngleRad(regions[i]);
                float diff = Math.Abs(NormalizeAnglePi(ang - mid));
                if (diff < bestDiff)
                {
                    bestDiff = diff;
                    best = regions[i];
                }
            }

            return best;
        }

        /// <summary>
        /// 返回指定生态区当前蚀环推进到的安全外半径（由 WorldRadius 渐进收缩至 CenterSafeRadius）。
        /// </summary>
        public float GetBiomeSafeRadius(V4RegionRuntimeState target)
        {
            if (target == null) return CenterSafeRadius;
            if (target.IsEliminated) return CenterSafeRadius;
            float prog = Math.Max(0f, Math.Min(1f, target.ShrinkProgress));
            return WorldRadius - prog * (WorldRadius - CenterSafeRadius);
        }

        /// <summary>
        /// 精确判断某坐标是否已落入由外向内推进的蚀环褪稿带：
        /// 中央起笔台内安全；超出大平原外沿或处于该扇区 safeRadius 之外即落入蚀环。
        /// </summary>
        public bool IsPositionInPoison(Vec3 pos)
        {
            float distSq = pos.X * pos.X + pos.Z * pos.Z;
            if (distSq < CenterSafeRadius * CenterSafeRadius)
            {
                return false; // 中央起笔台安全区
            }

            if (distSq > WorldRadius * WorldRadius)
            {
                return true; // 超出大平原外框
            }

            V4RegionRuntimeState r = GetRegionAtPosition(pos);
            if (r == null) return true;
            if (r.IsEliminated || r.ShrinkProgress >= 0.999f) return true;

            if (r.ShrinkProgress > 0.001f)
            {
                float safeR = GetBiomeSafeRadius(r);
                return distSq > safeR * safeR;
            }

            return false;
        }

        /// <summary>
        /// 兼容旧调用：返回大平原外半径 WorldRadius。
        /// </summary>
        public float ComputeVoronoiBoundaryRadius(V4RegionRuntimeState target, float dirX, float dirZ)
        {
            return WorldRadius;
        }

        /// <summary>
        /// 更新所有预警区域的渐进缩圈进度（0→1，从外围 WorldRadius 向起笔台 CenterSafeRadius 推进）。
        /// </summary>
        public void SetWarnedShrinkProgress(float progress01)
        {
            float clamped = Math.Max(0f, Math.Min(1f, progress01));
            for (int i = 0; i < regions.Count; i++)
            {
                if (regions[i].IsEliminated)
                {
                    regions[i].ShrinkProgress = 1f;
                }
                else if (regions[i].IsWarnedForNextShrink)
                {
                    regions[i].ShrinkProgress = clamped;
                }
                else
                {
                    regions[i].ShrinkProgress = 0f;
                }
            }
        }

        /// <summary>
        /// 依据 §6.3 返回圈外每秒扣血比例（无视普通无敌帧）：
        /// Stage 0 = 0%, Stage 1 = 2.5%/s, Stage 2 = 5.0%/s, Stage 3+ = 10.0%/s。
        /// </summary>
        public static float GetPoisonDpsPercent(int shrinkStage)
        {
            if (shrinkStage <= 0) return 0f;
            if (shrinkStage == 1) return 0.025f;
            if (shrinkStage == 2) return 0.050f;
            return 0.100f;
        }

        /// <summary>
        /// 选择 count 个生态区标记为下阶段淘汰预警区，并通过 BFS 严格保证剩余未淘汰区域全连通。
        /// </summary>
        public List<string> PlanNextShrinkWarnings(int eliminateCount, Random rng)
        {
            List<string> planned = new List<string>(eliminateCount);
            ClearWarnings();

            HashSet<string> alive = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < regions.Count; i++)
            {
                if (!regions[i].IsEliminated)
                {
                    alive.Add(regions[i].Def.Id);
                }
            }

            int targetEliminate = Math.Min(eliminateCount, Math.Max(0, alive.Count - 1));
            for (int step = 0; step < targetEliminate; step++)
            {
                List<string> candidates = new List<string>(alive.Count);
                foreach (string id in alive)
                {
                    if (RemainsConnectedWithout(alive, id))
                    {
                        candidates.Add(id);
                    }
                }

                if (candidates.Count == 0)
                {
                    break;
                }

                candidates.Sort((a, b) => CountAliveNeighbors(a, alive).CompareTo(CountAliveNeighbors(b, alive)));
                int minDeg = CountAliveNeighbors(candidates[0], alive);
                int edgeBand = 1;
                while (edgeBand < candidates.Count && CountAliveNeighbors(candidates[edgeBand], alive) == minDeg)
                {
                    edgeBand++;
                }

                string chosen = candidates[rng.Next(edgeBand)];
                alive.Remove(chosen);
                planned.Add(chosen);
                byId[chosen].IsWarnedForNextShrink = true;
            }

            return planned;
        }

        public List<string> CommitWarnedEliminations()
        {
            List<string> eliminated = new List<string>(2);
            for (int i = 0; i < regions.Count; i++)
            {
                if (regions[i].IsWarnedForNextShrink && !regions[i].IsEliminated)
                {
                    regions[i].IsEliminated = true;
                    regions[i].IsWarnedForNextShrink = false;
                    regions[i].ShrinkProgress = 1f;
                    eliminated.Add(regions[i].Def.Id);
                }
            }

            return eliminated;
        }

        public bool AreAliveRegionsConnected()
        {
            HashSet<string> alive = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < regions.Count; i++)
            {
                if (!regions[i].IsEliminated) alive.Add(regions[i].Def.Id);
            }

            return IsConnectedSet(alive);
        }

        public V4RegionRuntimeState GetFirstAliveRegion()
        {
            for (int i = 0; i < regions.Count; i++)
            {
                if (!regions[i].IsEliminated) return regions[i];
            }
            return regions.Count > 0 ? regions[0] : null;
        }

        private void ClearWarnings()
        {
            for (int i = 0; i < regions.Count; i++)
            {
                regions[i].IsWarnedForNextShrink = false;
                if (!regions[i].IsEliminated) regions[i].ShrinkProgress = 0f;
            }
        }

        private bool RemainsConnectedWithout(HashSet<string> alive, string removeId)
        {
            if (alive.Count <= 2) return true;
            HashSet<string> testSet = new HashSet<string>(alive, StringComparer.Ordinal);
            testSet.Remove(removeId);
            return IsConnectedSet(testSet);
        }

        private bool IsConnectedSet(HashSet<string> subset)
        {
            if (subset.Count <= 1) return true;
            string start = null;
            foreach (string id in subset) { start = id; break; }

            HashSet<string> visited = new HashSet<string>(StringComparer.Ordinal);
            Queue<string> queue = new Queue<string>(subset.Count);
            visited.Add(start);
            queue.Enqueue(start);

            while (queue.Count > 0)
            {
                string cur = queue.Dequeue();
                V4RegionRuntimeState state;
                if (!byId.TryGetValue(cur, out state)) continue;
                List<string> neighbors = state.Def.Neighbors;
                for (int i = 0; i < neighbors.Count; i++)
                {
                    string n = neighbors[i];
                    if (activeRegionIdSet.Contains(n) && subset.Contains(n) && visited.Add(n))
                    {
                        queue.Enqueue(n);
                    }
                }
            }

            return visited.Count == subset.Count;
        }

        private int CountAliveNeighbors(string id, HashSet<string> alive)
        {
            V4RegionRuntimeState state;
            if (!byId.TryGetValue(id, out state)) return 0;
            int count = 0;
            for (int i = 0; i < state.Def.Neighbors.Count; i++)
            {
                string n = state.Def.Neighbors[i];
                if (activeRegionIdSet.Contains(n) && alive.Contains(n)) count++;
            }
            return count;
        }

        private static float NormalizeAnglePi(float rad)
        {
            const float twoPi = (float)(Math.PI * 2.0);
            while (rad > (float)Math.PI) rad -= twoPi;
            while (rad < -(float)Math.PI) rad += twoPi;
            return rad;
        }
    }
}
