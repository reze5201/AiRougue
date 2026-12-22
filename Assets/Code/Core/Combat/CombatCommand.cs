namespace AiRougue.Core.Combat
{
    /// <summary>
    /// 由纯 C# 核心层（BuffEngine）产出、交由 Unity 表现层执行的战斗指令类型。
    /// </summary>
    public enum CombatCommandKind
    {
        DealDamage = 0,
        Heal = 1,
        AddShield = 2,
        SpawnAoeExplosion = 3,
        ApplyStun = 4,
        SpawnFamiliar = 5,
        ModifyProjectile = 6,
        SpawnHomingBolts = 7,
        TimeStop = 8,
        GrantInvulnerability = 9,
        TeleportRandomRoom = 10,
        RerollActiveDraw = 11
    }

    /// <summary>
    /// 核心层输出的纯数据战斗指令，用于解耦 Buff 结算与 Unity 实体执行。
    /// </summary>
    public struct CombatCommand
    {
        public CombatCommandKind Kind;
        public int SourceActorId;
        public int TargetActorId;
        public int ProjectileId;
        public Vec3 Position;
        public float Value;
        public float Radius;
        public float Duration;
        public string StringParam;
    }
}
