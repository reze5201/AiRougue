using System.Collections.Generic;
using AiRougue.Core.Combat;

namespace AiRougue.Core.Buff.Engine
{
    public struct ActorSnapshot
    {
        public int ActorId;
        public Vec3 Position;
        public float CurrentHp;
        public float MaxHp;
        public bool IsAlive;
    }

    /// <summary>
    /// 纯 C# 只读战场查询接口（由 Unity 侧 CombatBridge 实现，供 BuffEngine 选择器解析目标）。
    /// </summary>
    public interface ICombatWorldQuery
    {
        int PlayerActorId { get; }
        bool TryGetActorSnapshot(int actorId, out ActorSnapshot snapshot);
        void GetEnemiesInRadiusXZ(Vec3 center, float radius, List<ActorSnapshot> results);
        void GetAllAliveEnemies(List<ActorSnapshot> results);
        void GetAllAliveFamiliars(bool microOnly, List<ActorSnapshot> results);
    }

    /// <summary>
    /// 用于纯 C# 单元测试的可编程虚拟战场查询。
    /// </summary>
    public sealed class MockCombatWorldQuery : ICombatWorldQuery
    {
        public int PlayerActorId { get; set; }
        public readonly Dictionary<int, ActorSnapshot> Actors = new Dictionary<int, ActorSnapshot>();
        public readonly List<int> EnemyIds = new List<int>();
        public readonly List<int> FamiliarIds = new List<int>();
        public readonly List<int> MicroIds = new List<int>();

        public MockCombatWorldQuery(int playerActorId = 1)
        {
            PlayerActorId = playerActorId;
            Actors[playerActorId] = new ActorSnapshot
            {
                ActorId = playerActorId,
                Position = Vec3.Zero,
                CurrentHp = 100f,
                MaxHp = 100f,
                IsAlive = true
            };
        }

        public void AddEnemy(int actorId, Vec3 position, float hp = 100f)
        {
            Actors[actorId] = new ActorSnapshot
            {
                ActorId = actorId,
                Position = position,
                CurrentHp = hp,
                MaxHp = hp,
                IsAlive = hp > 0f
            };
            if (!EnemyIds.Contains(actorId))
            {
                EnemyIds.Add(actorId);
            }
        }

        public bool TryGetActorSnapshot(int actorId, out ActorSnapshot snapshot)
        {
            return Actors.TryGetValue(actorId, out snapshot);
        }

        public void GetEnemiesInRadiusXZ(Vec3 center, float radius, List<ActorSnapshot> results)
        {
            results.Clear();
            float sqr = radius * radius;
            for (int i = 0; i < EnemyIds.Count; i++)
            {
                ActorSnapshot s;
                if (Actors.TryGetValue(EnemyIds[i], out s) && s.IsAlive)
                {
                    float dx = s.Position.X - center.X;
                    float dz = s.Position.Z - center.Z;
                    if (dx * dx + dz * dz <= sqr)
                    {
                        results.Add(s);
                    }
                }
            }
        }

        public void GetAllAliveEnemies(List<ActorSnapshot> results)
        {
            results.Clear();
            for (int i = 0; i < EnemyIds.Count; i++)
            {
                ActorSnapshot s;
                if (Actors.TryGetValue(EnemyIds[i], out s) && s.IsAlive)
                {
                    results.Add(s);
                }
            }
        }

        public void GetAllAliveFamiliars(bool microOnly, List<ActorSnapshot> results)
        {
            results.Clear();
            List<int> ids = microOnly ? MicroIds : FamiliarIds;
            for (int i = 0; i < ids.Count; i++)
            {
                ActorSnapshot s;
                if (Actors.TryGetValue(ids[i], out s) && s.IsAlive)
                {
                    results.Add(s);
                }
            }
        }
    }
}
