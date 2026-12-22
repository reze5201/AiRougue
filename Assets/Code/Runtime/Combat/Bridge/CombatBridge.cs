using System;
using System.Collections.Generic;
using AiRougue.Core.Buff.Engine;
using AiRougue.Core.Combat;
using UnityEngine;

namespace AiRougue.Runtime.Combat.Bridge
{
    /// <summary>
    /// 战斗桥接器：负责注册活跃战斗实体、实现纯 C# 战场查询（ICombatWorldQuery）、
    /// 将 Unity 战斗事件上报给 Core（BuffEngine / ICombatEventSink），并把指令落地执行到场景中。
    /// </summary>
    public class CombatBridge : MonoBehaviour, ICombatWorldQuery
    {
        private readonly Dictionary<int, ICombatActor> actorsById = new Dictionary<int, ICombatActor>();
        private readonly List<ICombatActor> actorList = new List<ICombatActor>();
        private readonly Stack<List<CombatCommand>> commandBufferPool = new Stack<List<CombatCommand>>(4);
        private readonly Stack<List<ICombatActor>> queryBufferPool = new Stack<List<ICombatActor>>(4);

        private int nextActorId = 1;
        private int playerActorId = 1;
        private ICombatEventSink eventSink = new NullCombatEventSink();
        private BuffEngine buffEngine;

        public event Action<GameEvent> OnEventEmitted;
        public event Action<ICombatActor, int> OnActorKilled;
        public event Action<Vector3, float, float> OnAoeExplosionVisual;

        public ICombatEventSink EventSink
        {
            get { return eventSink; }
        }

        public BuffEngine BuffEngine
        {
            get { return buffEngine; }
        }

        public int PlayerActorId
        {
            get { return playerActorId; }
        }

        public int ActiveActorCount
        {
            get { return actorList.Count; }
        }

        public void SetEventSink(ICombatEventSink sink)
        {
            eventSink = sink ?? new NullCombatEventSink();
            buffEngine = sink as BuffEngine;
            if (buffEngine != null)
            {
                buffEngine.SetWorldQuery(this);
            }
        }

        public void SetBuffEngine(BuffEngine engine)
        {
            buffEngine = engine;
            eventSink = (ICombatEventSink)engine ?? new NullCombatEventSink();
            if (buffEngine != null)
            {
                buffEngine.SetWorldQuery(this);
            }
        }

        private void Update()
        {
            if (buffEngine == null)
            {
                return;
            }

            List<CombatCommand> buffer = commandBufferPool.Count > 0
                ? commandBufferPool.Pop()
                : new List<CombatCommand>(16);
            buffer.Clear();
            try
            {
                buffEngine.Tick(Time.deltaTime, buffer);
                for (int i = 0; i < buffer.Count; i++)
                {
                    ExecuteCommand(buffer[i]);
                }
            }
            finally
            {
                buffer.Clear();
                commandBufferPool.Push(buffer);
            }
        }

        public int AllocateActorId()
        {
            return nextActorId++;
        }

        public void RegisterActor(ICombatActor actor)
        {
            if (actor == null)
            {
                return;
            }

            if (actorsById.ContainsKey(actor.ActorId))
            {
                return;
            }

            actorsById.Add(actor.ActorId, actor);
            actorList.Add(actor);
            if (actor.Team == CombatTeam.Player)
            {
                playerActorId = actor.ActorId;
            }
        }

        public void UnregisterActor(ICombatActor actor)
        {
            if (actor == null)
            {
                return;
            }

            if (actorsById.Remove(actor.ActorId))
            {
                actorList.Remove(actor);
            }
        }

        public bool TryGetActor(int actorId, out ICombatActor actor)
        {
            return actorsById.TryGetValue(actorId, out actor);
        }

        public void GetActorsInRadiusXZ(Vector3 center, float radius, CombatTeam targetTeam, List<ICombatActor> results)
        {
            results.Clear();
            float sqrRadius = radius * radius;
            for (int i = 0; i < actorList.Count; i++)
            {
                ICombatActor actor = actorList[i];
                if (actor == null || !actor.IsAlive || actor.Team != targetTeam)
                {
                    continue;
                }

                Vector3 delta = actor.Position - center;
                float sqrDist = delta.x * delta.x + delta.z * delta.z;
                if (sqrDist <= sqrRadius)
                {
                    results.Add(actor);
                }
            }
        }

        public void EmitHit(int sourceActorId, int targetActorId, Vector3 position, float damage, bool isCrit, int projectileId = 0)
        {
            GameEvent hitEvent = new GameEvent
            {
                Kind = GameEventKind.OnHit,
                SourceActorId = sourceActorId,
                TargetActorId = targetActorId,
                ProjectileId = projectileId,
                Position = ToCoreVec(position),
                Damage = damage,
                IsCrit = isCrit
            };
            DispatchEvent(hitEvent);

            if (isCrit)
            {
                GameEvent critEvent = hitEvent;
                critEvent.Kind = GameEventKind.OnCrit;
                DispatchEvent(critEvent);
            }
        }

        public void EmitKill(int killerActorId, ICombatActor victim, Vector3 position)
        {
            int victimId = victim != null ? victim.ActorId : 0;
            GameEvent killEvent = new GameEvent
            {
                Kind = GameEventKind.OnKill,
                SourceActorId = killerActorId,
                TargetActorId = victimId,
                Position = ToCoreVec(position)
            };
            DispatchEvent(killEvent);

            if (OnActorKilled != null && victim != null)
            {
                OnActorKilled(victim, killerActorId);
            }
        }

        public void EmitHurt(int attackerActorId, int victimActorId, Vector3 position, float damage)
        {
            GameEvent hurtEvent = new GameEvent
            {
                Kind = GameEventKind.OnHurt,
                SourceActorId = attackerActorId,
                TargetActorId = victimActorId,
                Position = ToCoreVec(position),
                Damage = damage
            };
            DispatchEvent(hurtEvent);
        }

        public void EmitDodge(int attackerActorId, int victimActorId, Vector3 position)
        {
            GameEvent dodgeEvent = new GameEvent
            {
                Kind = GameEventKind.OnDodge,
                SourceActorId = attackerActorId,
                TargetActorId = victimActorId,
                Position = ToCoreVec(position)
            };
            DispatchEvent(dodgeEvent);
        }

        public bool TryGetActorSnapshot(int actorId, out ActorSnapshot snapshot)
        {
            ICombatActor actor;
            if (TryGetActor(actorId, out actor) && actor != null)
            {
                snapshot = new ActorSnapshot
                {
                    ActorId = actor.ActorId,
                    Position = ToCoreVec(actor.Position),
                    CurrentHp = actor.CurrentHp,
                    MaxHp = actor.MaxHp,
                    IsAlive = actor.IsAlive
                };
                return true;
            }

            snapshot = default(ActorSnapshot);
            return false;
        }

        public void GetEnemiesInRadiusXZ(Vec3 center, float radius, List<ActorSnapshot> results)
        {
            results.Clear();
            Vector3 c = ToUnityVec(center);
            float sqrRadius = radius * radius;
            for (int i = 0; i < actorList.Count; i++)
            {
                ICombatActor actor = actorList[i];
                if (actor == null || !actor.IsAlive || actor.Team != CombatTeam.Enemy)
                {
                    continue;
                }

                Vector3 delta = actor.Position - c;
                if (delta.x * delta.x + delta.z * delta.z <= sqrRadius)
                {
                    results.Add(new ActorSnapshot
                    {
                        ActorId = actor.ActorId,
                        Position = ToCoreVec(actor.Position),
                        CurrentHp = actor.CurrentHp,
                        MaxHp = actor.MaxHp,
                        IsAlive = actor.IsAlive
                    });
                }
            }
        }

        public void GetAllAliveEnemies(List<ActorSnapshot> results)
        {
            results.Clear();
            for (int i = 0; i < actorList.Count; i++)
            {
                ICombatActor actor = actorList[i];
                if (actor == null || !actor.IsAlive || actor.Team != CombatTeam.Enemy)
                {
                    continue;
                }

                results.Add(new ActorSnapshot
                {
                    ActorId = actor.ActorId,
                    Position = ToCoreVec(actor.Position),
                    CurrentHp = actor.CurrentHp,
                    MaxHp = actor.MaxHp,
                    IsAlive = actor.IsAlive
                });
            }
        }

        public void GetAllAliveFamiliars(bool microOnly, List<ActorSnapshot> results)
        {
            results.Clear();
            for (int i = 0; i < actorList.Count; i++)
            {
                ICombatActor actor = actorList[i];
                if (actor == null || !actor.IsAlive || actor.Team != CombatTeam.Familiar)
                {
                    continue;
                }

                results.Add(new ActorSnapshot
                {
                    ActorId = actor.ActorId,
                    Position = ToCoreVec(actor.Position),
                    CurrentHp = actor.CurrentHp,
                    MaxHp = actor.MaxHp,
                    IsAlive = actor.IsAlive
                });
            }
        }

        public void EmitRoomEnter(int playerActorId, int roomId, Vector3 position)
        {
            GameEvent roomEvent = new GameEvent
            {
                Kind = GameEventKind.OnRoomEnter,
                SourceActorId = playerActorId,
                RoomId = roomId,
                Position = ToCoreVec(position)
            };
            DispatchEvent(roomEvent);
        }

        private void DispatchEvent(GameEvent gameEvent)
        {
            if (OnEventEmitted != null)
            {
                OnEventEmitted(gameEvent);
            }

            List<CombatCommand> buffer = commandBufferPool.Count > 0
                ? commandBufferPool.Pop()
                : new List<CombatCommand>(16);
            buffer.Clear();

            try
            {
                eventSink.ProcessEvent(gameEvent, buffer);
                for (int i = 0; i < buffer.Count; i++)
                {
                    ExecuteCommand(buffer[i]);
                }
            }
            finally
            {
                buffer.Clear();
                commandBufferPool.Push(buffer);
            }
        }

        private void ExecuteCommand(CombatCommand command)
        {
            ICombatActor target;
            switch (command.Kind)
            {
                case CombatCommandKind.DealDamage:
                    if (TryGetActor(command.TargetActorId, out target) && target.IsAlive)
                    {
                        target.TakeDamage(command.Value, command.SourceActorId, false, command.ProjectileId);
                    }
                    break;

                case CombatCommandKind.Heal:
                    if (TryGetActor(command.TargetActorId, out target) && target.IsAlive)
                    {
                        target.Heal(command.Value);
                    }
                    break;

                case CombatCommandKind.AddShield:
                    if (TryGetActor(command.TargetActorId, out target) && target.IsAlive)
                    {
                        target.AddShield(command.Value);
                    }
                    break;

                case CombatCommandKind.ApplyStun:
                    if (TryGetActor(command.TargetActorId, out target) && target.IsAlive)
                    {
                        target.ApplyStun(command.Duration);
                    }
                    break;

                case CombatCommandKind.SpawnAoeExplosion:
                    Vector3 center = ToUnityVec(command.Position);
                    if (OnAoeExplosionVisual != null)
                    {
                        OnAoeExplosionVisual(center, command.Radius, command.Value);
                    }

                    List<ICombatActor> hits = queryBufferPool.Count > 0
                        ? queryBufferPool.Pop()
                        : new List<ICombatActor>(16);
                    try
                    {
                        GetActorsInRadiusXZ(center, command.Radius, CombatTeam.Enemy, hits);
                        for (int i = 0; i < hits.Count; i++)
                        {
                            if (hits[i] != null && hits[i].IsAlive)
                            {
                                hits[i].TakeDamage(command.Value, command.SourceActorId, false, 0);
                            }
                        }
                    }
                    finally
                    {
                        hits.Clear();
                        queryBufferPool.Push(hits);
                    }
                    break;
            }
        }

        public static Vec3 ToCoreVec(Vector3 v)
        {
            return new Vec3(v.x, v.y, v.z);
        }

        public static Vector3 ToUnityVec(Vec3 v)
        {
            return new Vector3(v.X, v.Y, v.Z);
        }
    }
}
