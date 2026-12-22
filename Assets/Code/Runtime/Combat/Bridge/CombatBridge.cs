using System;
using System.Collections.Generic;
using AiRougue.Core.Buff.Engine;
using AiRougue.Core.Combat;
using AiRougue.Runtime.Combat.Familiar;
using AiRougue.Runtime.Combat.Projectile;
using UnityEngine;

namespace AiRougue.Runtime.Combat.Bridge
{
    /// <summary>
    /// 战斗桥接器：负责注册活跃战斗实体与投射物、实现纯 C# 战场查询（ICombatWorldQuery）、
    /// 将 Unity 战斗事件上报给 Core（BuffEngine / ICombatEventSink），并完整落地执行全部 12 类 CombatCommand。
    /// </summary>
    public class CombatBridge : MonoBehaviour, ICombatWorldQuery
    {
        private readonly Dictionary<int, ICombatActor> actorsById = new Dictionary<int, ICombatActor>();
        private readonly List<ICombatActor> actorList = new List<ICombatActor>();
        private readonly Dictionary<int, Projectile.Projectile> activeProjectiles = new Dictionary<int, Projectile.Projectile>();
        private readonly Stack<List<CombatCommand>> commandBufferPool = new Stack<List<CombatCommand>>(4);
        private readonly Stack<List<ICombatActor>> queryBufferPool = new Stack<List<ICombatActor>>(4);

        private int nextActorId = 1;
        private int playerActorId = 1;
        private ICombatEventSink eventSink = new NullCombatEventSink();
        private BuffEngine buffEngine;
        private ProjectilePool projectilePool;
        private FamiliarManager familiarManager;

        public event Action<GameEvent> OnEventEmitted;
        public event Action<ICombatActor, int> OnActorKilled;
        public event Action<Vector3, float, float> OnAoeExplosionVisual;
        public event Action<float> OnGrantPlayerInvulnerability;
        public event Action OnTeleportRandomRoomRequested;
        public event Action OnRerollDrawRequested;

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

        public void SetRuntimeExecutors(ProjectilePool pool, FamiliarManager famManager)
        {
            projectilePool = pool;
            familiarManager = famManager;
        }

        public void RegisterProjectile(Projectile.Projectile projectile)
        {
            if (projectile != null && projectile.ProjectileId > 0)
            {
                activeProjectiles[projectile.ProjectileId] = projectile;
            }
        }

        public void UnregisterProjectile(int projectileId)
        {
            if (projectileId > 0)
            {
                activeProjectiles.Remove(projectileId);
            }
        }

        public void SpawnFamiliarDirect(Vector3 position, bool isMicro, float durationSeconds)
        {
            if (familiarManager != null)
            {
                familiarManager.SpawnFamiliar(position, isMicro, durationSeconds);
            }
        }

        public void TriggerBounceBombExplosion(int sourceActorId, Vector3 center, float damage, float radius)
        {
            ExecuteCommand(new CombatCommand
            {
                Kind = CombatCommandKind.SpawnAoeExplosion,
                SourceActorId = sourceActorId,
                Position = ToCoreVec(center),
                Value = damage,
                Radius = radius,
                StringParam = "syn_bounce_bomb"
            });
        }

        public bool ExecuteActiveSlot(int slotIndex, Vector3 playerPosition)
        {
            if (buffEngine == null)
            {
                return false;
            }

            List<CombatCommand> buffer = commandBufferPool.Count > 0
                ? commandBufferPool.Pop()
                : new List<CombatCommand>(16);
            buffer.Clear();
            try
            {
                bool ok = buffEngine.UseActiveSlot(slotIndex, ToCoreVec(playerPosition), buffer);
                if (ok)
                {
                    for (int i = 0; i < buffer.Count; i++)
                    {
                        ExecuteCommand(buffer[i]);
                    }
                }

                return ok;
            }
            finally
            {
                buffer.Clear();
                commandBufferPool.Push(buffer);
            }
        }

        public void EmitFamiliarHit(int sourceActorId, int targetActorId, Vector3 position, float damage)
        {
            DispatchEvent(new GameEvent
            {
                Kind = GameEventKind.OnHit,
                SourceActorId = sourceActorId,
                TargetActorId = targetActorId,
                Position = ToCoreVec(position),
                Damage = damage,
                Tag = "familiar_hit"
            });
        }

        public void EmitSummon(int familiarActorId, Vector3 position, bool isMicro)
        {
            DispatchEvent(new GameEvent
            {
                Kind = GameEventKind.OnSummon,
                SourceActorId = playerActorId,
                TargetActorId = familiarActorId,
                Position = ToCoreVec(position),
                Tag = isMicro ? "micro" : "main"
            });
        }

        public void EmitFamiliarDeath(int familiarActorId, Vector3 position)
        {
            DispatchEvent(new GameEvent
            {
                Kind = GameEventKind.OnFamiliarDeath,
                SourceActorId = playerActorId,
                TargetActorId = familiarActorId,
                Position = ToCoreVec(position)
            });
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

                case CombatCommandKind.SpawnFamiliar:
                    if (familiarManager != null)
                    {
                        bool isMicro = command.StringParam == "micro";
                        float dur = command.Duration > 0f ? command.Duration : 12f;
                        familiarManager.SpawnFamiliar(ToUnityVec(command.Position), isMicro, dur);
                    }
                    break;

                case CombatCommandKind.ModifyProjectile:
                    Projectile.Projectile proj;
                    if (command.ProjectileId > 0 && activeProjectiles.TryGetValue(command.ProjectileId, out proj) && proj != null)
                    {
                        proj.ApplyRuntimeModifier(command.StringParam, Mathf.Max(1, Mathf.RoundToInt(command.Value)));
                    }
                    break;

                case CombatCommandKind.SpawnHomingBolts:
                    if (projectilePool != null)
                    {
                        int count = Mathf.Clamp(Mathf.RoundToInt(command.Radius), 1, 6);
                        Vector3 origin = ToUnityVec(command.Position);
                        origin.y = 0.6f;
                        for (int b = 0; b < count; b++)
                        {
                            float angle = (b * (360f / count) + UnityEngine.Random.Range(-25f, 25f)) * Mathf.Deg2Rad;
                            Vector3 dir = new Vector3(Mathf.Sin(angle), 0f, Mathf.Cos(angle));
                            projectilePool.Spawn(new ProjectileSpawnData
                            {
                                SourceActorId = command.SourceActorId,
                                TargetTeam = CombatTeam.Enemy,
                                Origin = origin,
                                Direction = dir,
                                Speed = 13f,
                                MaxRange = 12f,
                                Damage = Mathf.Max(1f, command.Value),
                                IsCrit = false,
                                HitRadius = 0.35f,
                                Color = new Color(1f, 0.90f, 0.25f),
                                CombatBridge = this,
                                Pool = projectilePool,
                                IsHoming = true,
                                DisableSplitChain = true
                            });
                        }
                    }
                    break;

                case CombatCommandKind.TimeStop:
                    float stopDuration = command.Duration > 0f ? command.Duration : 3f;
                    for (int i = 0; i < actorList.Count; i++)
                    {
                        if (actorList[i] != null && actorList[i].IsAlive && actorList[i].Team == CombatTeam.Enemy)
                        {
                            actorList[i].ApplyStun(stopDuration);
                        }
                    }
                    break;

                case CombatCommandKind.GrantInvulnerability:
                    if (OnGrantPlayerInvulnerability != null)
                    {
                        OnGrantPlayerInvulnerability(command.Duration > 0f ? command.Duration : 10f);
                    }
                    break;

                case CombatCommandKind.TeleportRandomRoom:
                    if (OnTeleportRandomRoomRequested != null)
                    {
                        OnTeleportRandomRoomRequested();
                    }
                    break;

                case CombatCommandKind.RerollActiveDraw:
                    if (OnRerollDrawRequested != null)
                    {
                        OnRerollDrawRequested();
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
