namespace AiRougue.Core.Combat
{
    /// <summary>
    /// 对照方案.txt §2.1 的 10 种核心战斗事件类型。
    /// </summary>
    public enum GameEventKind
    {
        OnHit = 0,
        OnCrit = 1,
        OnKill = 2,
        OnHurt = 3,
        OnDodge = 4,
        OnFamiliarDeath = 5,
        OnRoomEnter = 6,
        OnActiveUse = 7,
        OnElementCombo = 8,
        OnSummon = 9
    }

    /// <summary>
    /// 由 Unity 战斗层上报给纯 C# 核心层的标准事件载荷。
    /// </summary>
    public struct GameEvent
    {
        public GameEventKind Kind;
        public int SourceActorId;
        public int TargetActorId;
        public int ProjectileId;
        public int RoomId;
        public Vec3 Position;
        public float Damage;
        public bool IsCrit;
        public string Tag;
    }
}
