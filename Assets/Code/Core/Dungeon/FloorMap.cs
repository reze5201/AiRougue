using System.Collections.Generic;
using AiRougue.Core.Data;

namespace AiRougue.Core.Dungeon
{
    /// <summary>
    /// 地牢中的单个房间节点（纯 C# 拓扑数据）。
    /// </summary>
    public sealed class RoomNode
    {
        public int RoomId;
        public GridCoord Coord;
        public RoomType Type;
        public int DistanceFromStart;
        public readonly List<CardinalDirection> Connections = new List<CardinalDirection>(4);

        public bool Visited;
        public bool Revealed;
        public bool Cleared;
        public bool RewardClaimed;

        public bool HasConnection(CardinalDirection dir)
        {
            for (int i = 0; i < Connections.Count; i++)
            {
                if (Connections[i] == dir)
                {
                    return true;
                }
            }

            return false;
        }

        public void AddConnection(CardinalDirection dir)
        {
            if (!HasConnection(dir))
            {
                Connections.Add(dir);
            }
        }
    }

    /// <summary>
    /// 单层地牢拓扑图（元气骑士式网格连通房间）。
    /// </summary>
    public sealed class FloorMap
    {
        private readonly Dictionary<GridCoord, RoomNode> roomsByCoord = new Dictionary<GridCoord, RoomNode>();
        private readonly Dictionary<int, RoomNode> roomsById = new Dictionary<int, RoomNode>();
        private readonly List<RoomNode> roomList = new List<RoomNode>();

        public FloorDef FloorDef { get; private set; }
        public int Seed { get; private set; }
        public RoomNode StartRoom { get; private set; }
        public RoomNode BossRoom { get; private set; }

        public IReadOnlyList<RoomNode> Rooms
        {
            get { return roomList; }
        }

        public FloorMap(FloorDef floorDef, int seed)
        {
            FloorDef = floorDef;
            Seed = seed;
        }

        public void AddRoom(RoomNode node)
        {
            roomsByCoord[node.Coord] = node;
            roomsById[node.RoomId] = node;
            roomList.Add(node);
            if (node.Type == RoomType.Start)
            {
                StartRoom = node;
            }
            else if (node.Type == RoomType.Boss)
            {
                BossRoom = node;
            }
        }

        public void SetStartAndBoss(RoomNode start, RoomNode boss)
        {
            StartRoom = start;
            BossRoom = boss;
        }

        public bool TryGetRoom(GridCoord coord, out RoomNode node)
        {
            return roomsByCoord.TryGetValue(coord, out node);
        }

        public bool TryGetRoomById(int roomId, out RoomNode node)
        {
            return roomsById.TryGetValue(roomId, out node);
        }

        public void MarkRoomVisited(int roomId)
        {
            RoomNode node;
            if (!roomsById.TryGetValue(roomId, out node))
            {
                return;
            }

            node.Visited = true;
            node.Revealed = true;
            for (int i = 0; i < node.Connections.Count; i++)
            {
                RoomNode neighbor;
                if (roomsByCoord.TryGetValue(node.Coord.Step(node.Connections[i]), out neighbor))
                {
                    neighbor.Revealed = true;
                }
            }
        }
    }
}
