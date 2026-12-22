using System;

namespace AiRougue.Core.Dungeon
{
    public enum RoomType
    {
        Start = 0,
        Combat = 1,
        BuffReward = 2,
        Shop = 3,
        Boss = 4
    }

    public enum CardinalDirection
    {
        North = 0, // +Z
        South = 1, // -Z
        East = 2,  // +X
        West = 3   // -X
    }

    public struct GridCoord : IEquatable<GridCoord>
    {
        public int X;
        public int Y;

        public GridCoord(int x, int y)
        {
            X = x;
            Y = y;
        }

        public GridCoord Step(CardinalDirection dir)
        {
            switch (dir)
            {
                case CardinalDirection.North: return new GridCoord(X, Y + 1);
                case CardinalDirection.South: return new GridCoord(X, Y - 1);
                case CardinalDirection.East: return new GridCoord(X + 1, Y);
                case CardinalDirection.West: return new GridCoord(X - 1, Y);
                default: return this;
            }
        }

        public static CardinalDirection Opposite(CardinalDirection dir)
        {
            switch (dir)
            {
                case CardinalDirection.North: return CardinalDirection.South;
                case CardinalDirection.South: return CardinalDirection.North;
                case CardinalDirection.East: return CardinalDirection.West;
                case CardinalDirection.West: return CardinalDirection.East;
                default: return CardinalDirection.North;
            }
        }

        public bool Equals(GridCoord other)
        {
            return X == other.X && Y == other.Y;
        }

        public override bool Equals(object obj)
        {
            return obj is GridCoord && Equals((GridCoord)obj);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                return (X * 397) ^ Y;
            }
        }

        public override string ToString()
        {
            return "(" + X + "," + Y + ")";
        }
    }
}
