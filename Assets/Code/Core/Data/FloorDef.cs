namespace AiRougue.Core.Data
{
    public class FloorDef
    {
        public int FloorIndex { get; set; }

        public string Name { get; set; }

        public int MinRooms { get; set; }

        public int MaxRooms { get; set; }

        public int MinPathToBoss { get; set; }

        public int CombatRoomCount { get; set; }

        public int BuffRoomCount { get; set; }

        public int ShopRoomCount { get; set; }

        public float EnemyHpScale { get; set; }

        public float EnemyDamageScale { get; set; }

        public string BossId { get; set; }
    }
}
