using System;
using System.Collections.Generic;
using AiRougue.Core.Combat;
using AiRougue.Core.V4.Data;

namespace AiRougue.Core.V4.OpenWorld
{
    /// <summary>
    /// 大平原 Voronoi 区域归属与 BFS 连通性校验毒圈规划器（纯 C#，零 Unity 依赖）。
    /// 保证每次缩圈淘汰边缘区域后，剩余安全生态区始终保持单连通图。
    /// </summary>
    public sealed class V4PoisonRingPlanner
    {
        private readonly List<V4RegionRuntimeState> regions = new List<V4RegionRuntimeState>(6);
        private readonly Dictionary<string, V4RegionRuntimeState> byId = new Dictionary<string, V4RegionRuntimeState>(6, StringComparer.Ordinal);
        private readonly HashSet<string> activeRegionIdSet = new HashSet<string>(StringComparer.Ordinal);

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
                    ShopCleanserStock = Math.Max(1, def.ShopCleanserStock),
                    AltarCompleted = false
                };
                regions.Add(state);
                byId[def.Id] = state;
                activeRegionIdSet.Add(def.Id);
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

        /// <summary>
        /// 按 Voronoi 最近中心点 O(N) 判定任意 XZ 坐标所属生态区。
        /// </summary>
        public V4RegionRuntimeState GetRegionAtPosition(Vec3 pos)
        {
            V4RegionRuntimeState best = null;
            float bestSqr = float.MaxValue;
            for (int i = 0; i < regions.Count; i++)
            {
                V4RegionDef d = regions[i].Def;
                float dx = pos.X - d.CenterX;
                float dz = pos.Z - d.CenterZ;
                float sqr = dx * dx + dz * dz;
                if (sqr < bestSqr)
                {
                    bestSqr = sqr;
                    best = regions[i];
                }
            }

            return best;
        }

        public bool IsPositionInPoison(Vec3 pos)
        {
            V4RegionRuntimeState r = GetRegionAtPosition(pos);
            if (r == null) return true;
            if (r.IsEliminated) return true;

            // 超出当前生态区外缘过远也视为毒雾外缘
            float dx = pos.X - r.Def.CenterX;
            float dz = pos.Z - r.Def.CenterZ;
            float maxDist = r.Def.Radius * 1.42f;
            return (dx * dx + dz * dz) > (maxDist * maxDist);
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

                // 优先挑选度数较小的边缘区域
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
    }
}
