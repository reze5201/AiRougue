using System;
using System.Collections.Generic;
using AiRougue.Core.Data;

namespace AiRougue.Core.Dungeon
{
    /// <summary>
    /// 元气骑士式纯 C# 地牢拓扑生成器：
    /// 在网格上生成无 2×2 粘连块的树形+少量支路连通房间，保证 Start→Boss 距离，
    /// 并将商店房与 Buff 奖励房优先分配在支路末端叶节点。
    /// </summary>
    public sealed class DungeonGenerator
    {
        private static readonly CardinalDirection[] AllDirections = new[]
        {
            CardinalDirection.North,
            CardinalDirection.South,
            CardinalDirection.East,
            CardinalDirection.West
        };

        public FloorMap Generate(FloorDef floorDef, int seed)
        {
            if (floorDef == null)
            {
                throw new ArgumentNullException("floorDef");
            }

            Random rng = new Random(seed);
            int requiredSpecial = 2 + Math.Max(0, floorDef.BuffRoomCount) + Math.Max(0, floorDef.ShopRoomCount);
            int minTotal = Math.Max(floorDef.MinRooms, requiredSpecial + Math.Max(1, floorDef.CombatRoomCount));
            int maxTotal = Math.Max(minTotal, floorDef.MaxRooms);
            int targetCount = minTotal == maxTotal ? minTotal : rng.Next(minTotal, maxTotal + 1);

            FloorMap map = new FloorMap(floorDef, seed);
            int nextRoomId = 1;

            RoomNode start = new RoomNode
            {
                RoomId = nextRoomId++,
                Coord = new GridCoord(0, 0),
                Type = RoomType.Start,
                DistanceFromStart = 0,
                Visited = true,
                Revealed = true,
                Cleared = true
            };
            map.AddRoom(start);

            List<RoomNode> placed = new List<RoomNode> { start };

            // 1. 先拉出一条尽量达到 MinPathToBoss 步的主路径，保证 Start → Boss 距离感
            int desiredSpine = Math.Max(2, Math.Min(floorDef.MinPathToBoss, targetCount - 1));
            RoomNode spineTip = start;
            for (int step = 0; step < desiredSpine && placed.Count < targetCount; step++)
            {
                RoomNode next = TryExpandFrom(map, spineTip, rng, ref nextRoomId, true);
                if (next == null)
                {
                    next = TryExpandFrom(map, spineTip, rng, ref nextRoomId, false);
                }

                if (next == null)
                {
                    break;
                }

                placed.Add(next);
                spineTip = next;
            }

            // 2. 从已有房间向外生长分支，优先避免 2×2 房间粘连，营造元气骑士清爽房间+走廊布局
            int safety = targetCount * 30;
            while (placed.Count < targetCount && safety-- > 0)
            {
                RoomNode parent = placed[rng.Next(placed.Count)];
                // 尽量避免给起始房塞太多门（最多 2 门）
                if (parent == start && parent.Connections.Count >= 2 && placed.Count > 2)
                {
                    continue;
                }

                bool avoidClusters = safety > targetCount * 8;
                RoomNode created = TryExpandFrom(map, parent, rng, ref nextRoomId, avoidClusters);
                if (created != null)
                {
                    placed.Add(created);
                }
            }

            // 3. BFS 计算精确距离与父节点，确定最远房间作为 Boss 房
            Dictionary<int, int> parentByRoomId;
            ComputeDistances(map, start, out parentByRoomId);

            RoomNode boss = FindFarthestRoom(placed, start);
            boss.Type = RoomType.Boss;
            map.SetStartAndBoss(start, boss);

            // 标记主路径（Start → Boss），商店/Buff 房优先放在支路叶节点，不堵主路
            HashSet<int> mainPathIds = CollectPathIds(boss.RoomId, parentByRoomId);

            // 4. 收集可分配的非 Start/Boss 候选房间，按优先级排序：支路叶节点 > 其他支路 > 非叶主路
            List<RoomNode> candidates = new List<RoomNode>();
            for (int i = 0; i < placed.Count; i++)
            {
                RoomNode r = placed[i];
                if (r == start || r == boss)
                {
                    continue;
                }

                r.Type = RoomType.Combat;
                candidates.Add(r);
            }

            candidates.Sort(delegate(RoomNode a, RoomNode b)
            {
                int scoreA = GetSpecialRoomPriority(a, mainPathIds);
                int scoreB = GetSpecialRoomPriority(b, mainPathIds);
                if (scoreA != scoreB)
                {
                    return scoreB.CompareTo(scoreA);
                }

                return b.DistanceFromStart.CompareTo(a.DistanceFromStart);
            });

            int cursor = 0;
            int shopsToPlace = Math.Max(0, floorDef.ShopRoomCount);
            for (int i = 0; i < shopsToPlace && cursor < candidates.Count; i++, cursor++)
            {
                candidates[cursor].Type = RoomType.Shop;
                candidates[cursor].Cleared = true;
            }

            int buffsToPlace = Math.Max(0, floorDef.BuffRoomCount);
            for (int i = 0; i < buffsToPlace && cursor < candidates.Count; i++, cursor++)
            {
                candidates[cursor].Type = RoomType.BuffReward;
                candidates[cursor].Cleared = true;
            }

            // 初始揭露起点与起点相邻房间的小地图
            map.MarkRoomVisited(start.RoomId);
            return map;
        }

        private static RoomNode TryExpandFrom(
            FloorMap map,
            RoomNode parent,
            Random rng,
            ref int nextRoomId,
            bool avoidAdjacentClusters)
        {
            List<CardinalDirection> validDirs = new List<CardinalDirection>(4);
            for (int i = 0; i < AllDirections.Length; i++)
            {
                CardinalDirection dir = AllDirections[i];
                GridCoord nextCoord = parent.Coord.Step(dir);
                RoomNode existing;
                if (map.TryGetRoom(nextCoord, out existing))
                {
                    continue;
                }

                if (avoidAdjacentClusters && CountOccupiedNeighbors(map, nextCoord) > 1)
                {
                    continue;
                }

                validDirs.Add(dir);
            }

            if (validDirs.Count == 0)
            {
                return null;
            }

            CardinalDirection chosen = validDirs[rng.Next(validDirs.Count)];
            GridCoord targetCoord = parent.Coord.Step(chosen);

            RoomNode child = new RoomNode
            {
                RoomId = nextRoomId++,
                Coord = targetCoord,
                Type = RoomType.Combat,
                DistanceFromStart = parent.DistanceFromStart + 1,
                Cleared = false
            };

            parent.AddConnection(chosen);
            child.AddConnection(GridCoord.Opposite(chosen));
            map.AddRoom(child);
            return child;
        }

        private static int CountOccupiedNeighbors(FloorMap map, GridCoord coord)
        {
            int count = 0;
            for (int i = 0; i < AllDirections.Length; i++)
            {
                RoomNode n;
                if (map.TryGetRoom(coord.Step(AllDirections[i]), out n))
                {
                    count++;
                }
            }

            return count;
        }

        private static void ComputeDistances(FloorMap map, RoomNode start, out Dictionary<int, int> parentByRoomId)
        {
            parentByRoomId = new Dictionary<int, int>();
            HashSet<int> visited = new HashSet<int>();
            Queue<RoomNode> queue = new Queue<RoomNode>();

            start.DistanceFromStart = 0;
            visited.Add(start.RoomId);
            queue.Enqueue(start);

            while (queue.Count > 0)
            {
                RoomNode current = queue.Dequeue();
                for (int i = 0; i < current.Connections.Count; i++)
                {
                    RoomNode next;
                    if (!map.TryGetRoom(current.Coord.Step(current.Connections[i]), out next))
                    {
                        continue;
                    }

                    if (visited.Add(next.RoomId))
                    {
                        next.DistanceFromStart = current.DistanceFromStart + 1;
                        parentByRoomId[next.RoomId] = current.RoomId;
                        queue.Enqueue(next);
                    }
                }
            }
        }

        private static RoomNode FindFarthestRoom(List<RoomNode> placed, RoomNode start)
        {
            RoomNode best = start;
            for (int i = 0; i < placed.Count; i++)
            {
                RoomNode r = placed[i];
                if (r == start)
                {
                    continue;
                }

                if (best == start
                    || r.DistanceFromStart > best.DistanceFromStart
                    || (r.DistanceFromStart == best.DistanceFromStart && r.Connections.Count < best.Connections.Count))
                {
                    best = r;
                }
            }

            return best;
        }

        private static HashSet<int> CollectPathIds(int leafRoomId, Dictionary<int, int> parentByRoomId)
        {
            HashSet<int> path = new HashSet<int>();
            int cursor = leafRoomId;
            while (path.Add(cursor))
            {
                int parent;
                if (!parentByRoomId.TryGetValue(cursor, out parent))
                {
                    break;
                }

                cursor = parent;
            }

            return path;
        }

        private static int GetSpecialRoomPriority(RoomNode room, HashSet<int> mainPathIds)
        {
            bool isLeaf = room.Connections.Count == 1;
            bool onMain = mainPathIds.Contains(room.RoomId);

            if (isLeaf && !onMain) return 4;
            if (!onMain) return 3;
            if (isLeaf) return 2;
            return 1;
        }
    }
}
