using System;
using System.Collections.Generic;
using AiRougue.Core.Combat;
using AiRougue.Runtime.Combat.Bridge;
using AiRougue.Runtime.Combat.Player;
using NUnit.Framework;
using UnityEngine;

namespace AiRougue.Tests.EditMode
{
    [TestFixture]
    public class CombatP1Tests
    {
        private readonly List<UnityEngine.Object> objectsToDestroy = new List<UnityEngine.Object>();
        private GameObject bridgeObject;
        private CombatBridge bridge;

        [SetUp]
        public void SetUp()
        {
            objectsToDestroy.Clear();
            bridgeObject = new GameObject("TestCombatBridge");
            objectsToDestroy.Add(bridgeObject);
            bridge = bridgeObject.AddComponent<CombatBridge>();
        }

        [TearDown]
        public void TearDown()
        {
            for (int i = objectsToDestroy.Count - 1; i >= 0; i--)
            {
                if (objectsToDestroy[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(objectsToDestroy[i]);
                }
            }

            objectsToDestroy.Clear();
            bridgeObject = null;
            bridge = null;
        }

        [Test]
        public void AttackBehaviorRegistry_CreateDefault_ContainsThreeProfessionBehaviors()
        {
            AttackBehaviorRegistry registry = AttackBehaviorRegistry.CreateDefault();

            IAttackBehavior behavior;
            Assert.IsTrue(registry.TryGet("melee_slash", out behavior));
            Assert.IsInstanceOf<MeleeSlashBehavior>(behavior);
            Assert.AreEqual("melee_slash", behavior.BehaviorId);

            Assert.IsTrue(registry.TryGet("archer_shot", out behavior));
            Assert.IsInstanceOf<ArcherShotBehavior>(behavior);
            Assert.AreEqual("archer_shot", behavior.BehaviorId);

            Assert.IsTrue(registry.TryGet("mage_orb", out behavior));
            Assert.IsInstanceOf<MageOrbBehavior>(behavior);
            Assert.AreEqual("mage_orb", behavior.BehaviorId);

            Assert.IsFalse(registry.TryGet("not_exists", out behavior));
            Assert.IsNull(behavior);
        }

        [Test]
        public void AttackBehaviorRegistry_RegisterCustomBehavior_CanBeRetrievedAndExecuted()
        {
            AttackBehaviorRegistry registry = AttackBehaviorRegistry.CreateDefault();
            StubAttackBehavior custom = new StubAttackBehavior("custom_spin");

            Assert.IsTrue(registry.Register(custom));

            IAttackBehavior behavior;
            Assert.IsTrue(registry.TryGet("custom_spin", out behavior));
            Assert.AreSame(custom, behavior);

            behavior.Execute(new AttackContext());
            Assert.AreEqual(1, custom.ExecuteCount);

            Assert.IsFalse(registry.Register(null));
            Assert.IsFalse(registry.Register(new StubAttackBehavior("   ")));
            Assert.IsFalse(registry.TryGet(null, out behavior));
            Assert.IsFalse(registry.TryGet("", out behavior));
        }

        [Test]
        public void CombatBridge_GetActorsInRadiusXZ_FiltersByTeamAliveAndRadius()
        {
            TestActor player = RegisterActor(CombatTeam.Player, Vector3.zero, 100f, 100f);
            TestActor nearEnemy = RegisterActor(CombatTeam.Enemy, new Vector3(1f, 0f, 0f), 100f, 100f);
            TestActor farEnemy = RegisterActor(CombatTeam.Enemy, new Vector3(5f, 0f, 0f), 100f, 100f);
            TestActor deadEnemy = RegisterActor(CombatTeam.Enemy, new Vector3(0f, 0f, 1f), 100f, 0f);

            List<ICombatActor> results = new List<ICombatActor>();
            bridge.GetActorsInRadiusXZ(Vector3.zero, 2f, CombatTeam.Enemy, results);
            Assert.AreEqual(1, results.Count);
            Assert.AreSame(nearEnemy, results[0]);
            Assert.IsFalse(results.Contains(player));
            Assert.IsFalse(results.Contains(farEnemy));
            Assert.IsFalse(results.Contains(deadEnemy));

            bridge.GetActorsInRadiusXZ(Vector3.zero, 2f, CombatTeam.Player, results);
            Assert.AreEqual(1, results.Count);
            Assert.AreSame(player, results[0]);

            bridge.UnregisterActor(nearEnemy);
            bridge.GetActorsInRadiusXZ(Vector3.zero, 2f, CombatTeam.Enemy, results);
            Assert.AreEqual(0, results.Count);
        }

        [Test]
        public void CombatBridge_EmitHit_WithCrit_DispatchesHitAndCritEvents()
        {
            RecordingSink sink = new RecordingSink();
            bridge.SetEventSink(sink);

            bridge.EmitHit(11, 22, new Vector3(1f, 0f, 2f), 25f, true, 9);

            Assert.AreEqual(2, sink.Events.Count);
            GameEvent hit = sink.Events[0];
            GameEvent crit = sink.Events[1];
            Assert.AreEqual(GameEventKind.OnHit, hit.Kind);
            Assert.AreEqual(GameEventKind.OnCrit, crit.Kind);
            Assert.AreEqual(11, hit.SourceActorId);
            Assert.AreEqual(22, hit.TargetActorId);
            Assert.AreEqual(25f, hit.Damage, 0.0001f);
            Assert.IsTrue(hit.IsCrit);
            Assert.AreEqual(9, hit.ProjectileId);
            Assert.AreEqual(1f, hit.Position.X, 0.0001f);
            Assert.AreEqual(2f, hit.Position.Z, 0.0001f);
            Assert.AreEqual(11, crit.SourceActorId);
            Assert.AreEqual(22, crit.TargetActorId);
            Assert.AreEqual(9, crit.ProjectileId);

            sink.Events.Clear();
            bridge.EmitHit(11, 22, Vector3.zero, 5f, false, 0);
            Assert.AreEqual(1, sink.Events.Count);
            Assert.AreEqual(GameEventKind.OnHit, sink.Events[0].Kind);
        }

        [Test]
        public void CombatBridge_Commands_AreExecutedOnActorsAndVisuals()
        {
            TestActor player = RegisterActor(CombatTeam.Player, Vector3.zero, 100f, 40f);
            TestActor enemyA = RegisterActor(CombatTeam.Enemy, new Vector3(1f, 0f, 0f), 100f, 100f);
            TestActor enemyB = RegisterActor(CombatTeam.Enemy, new Vector3(10f, 0f, 0f), 100f, 100f);

            int sourceId = 99;
            bool issued = false;
            RecordingSink sink = new RecordingSink();
            sink.OnProcess = delegate(GameEvent gameEvent, List<CombatCommand> commands)
            {
                if (issued || gameEvent.Kind != GameEventKind.OnHit)
                {
                    return;
                }

                issued = true;
                commands.Add(new CombatCommand
                {
                    Kind = CombatCommandKind.DealDamage,
                    SourceActorId = sourceId,
                    TargetActorId = enemyA.ActorId,
                    ProjectileId = 7,
                    Value = 15f
                });
                commands.Add(new CombatCommand
                {
                    Kind = CombatCommandKind.Heal,
                    TargetActorId = player.ActorId,
                    Value = 20f
                });
                commands.Add(new CombatCommand
                {
                    Kind = CombatCommandKind.AddShield,
                    TargetActorId = player.ActorId,
                    Value = 30f
                });
                commands.Add(new CombatCommand
                {
                    Kind = CombatCommandKind.ApplyStun,
                    TargetActorId = enemyA.ActorId,
                    Duration = 1.5f
                });
                commands.Add(new CombatCommand
                {
                    Kind = CombatCommandKind.SpawnAoeExplosion,
                    SourceActorId = sourceId,
                    Position = CombatBridge.ToCoreVec(new Vector3(10f, 0f, 0f)),
                    Radius = 2f,
                    Value = 5f
                });
            };
            bridge.SetEventSink(sink);

            int explosionCount = 0;
            Vector3 explosionPosition = Vector3.zero;
            float explosionRadius = 0f;
            float explosionValue = 0f;
            bridge.OnAoeExplosionVisual += delegate(Vector3 position, float radius, float value)
            {
                explosionCount++;
                explosionPosition = position;
                explosionRadius = radius;
                explosionValue = value;
            };

            bridge.EmitHit(sourceId, enemyA.ActorId, enemyA.Position, 3f, false, 0);

            Assert.IsTrue(issued);
            Assert.AreEqual(1, enemyA.DamageCount);
            Assert.AreEqual(15f, enemyA.TotalDamageTaken, 0.0001f);
            Assert.AreEqual(sourceId, enemyA.LastDamageSourceId);
            Assert.AreEqual(7, enemyA.LastDamageProjectileId);
            Assert.IsFalse(enemyA.LastDamageIsCrit);
            Assert.AreEqual(1.5f, enemyA.StunDuration, 0.0001f);

            Assert.AreEqual(1, enemyB.DamageCount);
            Assert.AreEqual(5f, enemyB.TotalDamageTaken, 0.0001f);
            Assert.AreEqual(0, enemyB.LastDamageProjectileId);

            Assert.AreEqual(0, player.DamageCount);
            Assert.AreEqual(60f, player.CurrentHp, 0.0001f);
            Assert.AreEqual(30f, player.Shield, 0.0001f);

            Assert.AreEqual(1, explosionCount);
            Assert.AreEqual(10f, explosionPosition.x, 0.0001f);
            Assert.AreEqual(2f, explosionRadius, 0.0001f);
            Assert.AreEqual(5f, explosionValue, 0.0001f);
        }

        [Test]
        public void CombatBridge_CommandTriggeringDeathEvent_HandlesReentrancyWithoutException()
        {
            TestActor player = RegisterActor(CombatTeam.Player, Vector3.zero, 100f, 100f);
            TestActor victim = RegisterActor(CombatTeam.Enemy, new Vector3(2f, 0f, 0f), 5f, 5f);
            victim.Bridge = bridge;
            victim.EmitKillOnDeath = true;

            int sourceId = 77;
            int killedCount = 0;
            bridge.OnActorKilled += delegate(ICombatActor actor, int killerActorId)
            {
                if (actor == victim)
                {
                    killedCount++;
                }
            };

            bool dealDamageIssued = false;
            bool shieldIssued = false;
            RecordingSink sink = new RecordingSink();
            sink.OnProcess = delegate(GameEvent gameEvent, List<CombatCommand> commands)
            {
                if (gameEvent.Kind == GameEventKind.OnHit && !dealDamageIssued)
                {
                    dealDamageIssued = true;
                    commands.Add(new CombatCommand
                    {
                        Kind = CombatCommandKind.DealDamage,
                        SourceActorId = sourceId,
                        TargetActorId = victim.ActorId,
                        Value = 10f
                    });
                }
                else if (gameEvent.Kind == GameEventKind.OnKill && !shieldIssued)
                {
                    shieldIssued = true;
                    commands.Add(new CombatCommand
                    {
                        Kind = CombatCommandKind.AddShield,
                        TargetActorId = player.ActorId,
                        Value = 5f
                    });
                }
            };
            bridge.SetEventSink(sink);

            Assert.DoesNotThrow(delegate
            {
                bridge.EmitHit(sourceId, victim.ActorId, victim.Position, 3f, false, 0);
            });

            Assert.IsFalse(victim.IsAlive);
            Assert.AreEqual(0f, victim.CurrentHp, 0.0001f);
            Assert.AreEqual(1, victim.DeathEventCount);
            Assert.AreEqual(1, killedCount);
            Assert.AreEqual(5f, player.Shield, 0.0001f);

            bool hasKillEvent = false;
            for (int i = 0; i < sink.Events.Count; i++)
            {
                if (sink.Events[i].Kind == GameEventKind.OnKill)
                {
                    hasKillEvent = true;
                    Assert.AreEqual(sourceId, sink.Events[i].SourceActorId);
                    Assert.AreEqual(victim.ActorId, sink.Events[i].TargetActorId);
                }
            }

            Assert.IsTrue(hasKillEvent);
        }

        private TestActor RegisterActor(CombatTeam team, Vector3 position, float maxHp, float currentHp)
        {
            TestActor actor = new TestActor(bridge.AllocateActorId(), team, position, maxHp, currentHp);
            bridge.RegisterActor(actor);
            return actor;
        }

        private sealed class RecordingSink : ICombatEventSink
        {
            public readonly List<GameEvent> Events = new List<GameEvent>();
            public Action<GameEvent, List<CombatCommand>> OnProcess;

            public void ProcessEvent(GameEvent gameEvent, List<CombatCommand> outputCommands)
            {
                Events.Add(gameEvent);
                if (OnProcess != null)
                {
                    OnProcess(gameEvent, outputCommands);
                }
            }
        }

        private sealed class StubAttackBehavior : IAttackBehavior
        {
            private readonly string behaviorId;

            public StubAttackBehavior(string behaviorId)
            {
                this.behaviorId = behaviorId;
            }

            public int ExecuteCount { get; private set; }

            public string BehaviorId
            {
                get { return behaviorId; }
            }

            public void Execute(AttackContext context)
            {
                ExecuteCount++;
            }
        }

        private sealed class TestActor : ICombatActor
        {
            public TestActor(int actorId, CombatTeam team, Vector3 position, float maxHp, float currentHp)
            {
                ActorId = actorId;
                Team = team;
                Position = position;
                MaxHp = maxHp;
                CurrentHp = Mathf.Clamp(currentHp, 0f, maxHp);
            }

            public int ActorId { get; private set; }

            public CombatTeam Team { get; private set; }

            public Vector3 Position { get; set; }

            public float CurrentHp { get; private set; }

            public float MaxHp { get; private set; }

            public bool IsAlive
            {
                get { return CurrentHp > 0f; }
            }

            public CombatBridge Bridge;
            public bool EmitKillOnDeath;
            public int DeathEventCount;
            public int DamageCount;
            public float TotalDamageTaken;
            public float LastDamageAmount;
            public int LastDamageSourceId;
            public int LastDamageProjectileId;
            public bool LastDamageIsCrit;
            public float Shield;
            public float StunDuration;

            public void TakeDamage(float amount, int sourceActorId, bool isCrit, int projectileId = 0)
            {
                if (!IsAlive)
                {
                    return;
                }

                float damage = Mathf.Max(0f, amount);
                DamageCount++;
                TotalDamageTaken += damage;
                LastDamageAmount = damage;
                LastDamageSourceId = sourceActorId;
                LastDamageProjectileId = projectileId;
                LastDamageIsCrit = isCrit;
                CurrentHp = Mathf.Max(0f, CurrentHp - damage);

                if (CurrentHp <= 0f && EmitKillOnDeath && Bridge != null)
                {
                    DeathEventCount++;
                    Bridge.EmitKill(sourceActorId, this, Position);
                }
            }

            public void Heal(float amount)
            {
                CurrentHp = Mathf.Min(MaxHp, CurrentHp + Mathf.Max(0f, amount));
            }

            public void AddShield(float amount)
            {
                Shield += amount;
            }

            public void ApplyStun(float duration)
            {
                StunDuration = Mathf.Max(StunDuration, duration);
            }
        }
    }
}
