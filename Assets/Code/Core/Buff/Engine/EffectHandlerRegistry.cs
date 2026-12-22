using System;
using System.Collections.Generic;
using AiRougue.Core.Buff.Assembly;
using AiRougue.Core.Buff.Element;
using AiRougue.Core.Combat;
using AiRougue.Core.Stats;

namespace AiRougue.Core.Buff.Engine
{
    /// <summary>
    /// 效果原子处理器注册表（预注册方案.txt §5 全部 13 个效果原子）。
    /// </summary>
    public sealed class EffectHandlerRegistry
    {
        private readonly Dictionary<string, IEffectHandler> handlers = new Dictionary<string, IEffectHandler>(StringComparer.Ordinal);

        public void Register(IEffectHandler handler)
        {
            if (handler != null && !string.IsNullOrEmpty(handler.EffectId))
            {
                handlers[handler.EffectId] = handler;
            }
        }

        public bool TryGet(string effectId, out IEffectHandler handler)
        {
            if (string.IsNullOrEmpty(effectId))
            {
                handler = null;
                return false;
            }

            return handlers.TryGetValue(effectId, out handler);
        }

        public static EffectHandlerRegistry CreateDefault()
        {
            EffectHandlerRegistry registry = new EffectHandlerRegistry();
            registry.Register(new DamageEffectHandler());
            registry.Register(new HealEffectHandler());
            registry.Register(new ShieldEffectHandler());
            registry.Register(new ApplyStateEffectHandler());
            registry.Register(new SpawnEffectHandler());
            registry.Register(new ExplodeEffectHandler());
            registry.Register(new BounceEffectHandler());
            registry.Register(new PierceEffectHandler());
            registry.Register(new SplitEffectHandler());
            registry.Register(new ReturnEffectHandler());
            registry.Register(new TauntEffectHandler());
            registry.Register(new BlockEffectHandler());
            registry.Register(new TriggerAnotherEffectHandler());
            return registry;
        }

        private sealed class DamageEffectHandler : IEffectHandler
        {
            public string EffectId { get { return "E_damage"; } }

            public void Execute(EffectExecutionContext ctx)
            {
                float atk = ctx.Engine.Stats.GetFinal(StatType.AttackDamage);
                float dmg = atk * 0.6f * ctx.Combo.ComputeDamageMultiplier(ctx.Engine.IsSetActive("set_trigger")) * ctx.PowerScale;
                for (int i = 0; i < ctx.TargetActorIds.Count; i++)
                {
                    ctx.OutputCommands.Add(new CombatCommand
                    {
                        Kind = CombatCommandKind.DealDamage,
                        SourceActorId = ctx.Engine.PlayerActorId,
                        TargetActorId = ctx.TargetActorIds[i],
                        Position = ctx.SourceEvent.Position,
                        Value = dmg,
                        StringParam = EffectId
                    });
                }
            }
        }

        private sealed class HealEffectHandler : IEffectHandler
        {
            public string EffectId { get { return "E_heal"; } }

            public void Execute(EffectExecutionContext ctx)
            {
                float maxHp = ctx.Engine.Stats.GetFinal(StatType.MaxHp);
                float heal = maxHp * 0.02f * ctx.PowerScale;
                bool holyBulwark = ctx.Engine.Synergies.HasSynergy("syn_holy_bulwark");
                for (int i = 0; i < ctx.TargetActorIds.Count; i++)
                {
                    ctx.OutputCommands.Add(new CombatCommand
                    {
                        Kind = CombatCommandKind.Heal,
                        SourceActorId = ctx.Engine.PlayerActorId,
                        TargetActorId = ctx.TargetActorIds[i],
                        Value = heal,
                        StringParam = EffectId
                    });

                    if (holyBulwark)
                    {
                        ctx.OutputCommands.Add(new CombatCommand
                        {
                            Kind = CombatCommandKind.AddShield,
                            SourceActorId = ctx.Engine.PlayerActorId,
                            TargetActorId = ctx.TargetActorIds[i],
                            Value = 2f,
                            StringParam = "syn_holy_bulwark"
                        });
                    }
                }
            }
        }

        private sealed class ShieldEffectHandler : IEffectHandler
        {
            public string EffectId { get { return "E_shield"; } }

            public void Execute(EffectExecutionContext ctx)
            {
                float shield = 5f * ctx.PowerScale;
                bool holyBulwark = ctx.Engine.Synergies.HasSynergy("syn_holy_bulwark");
                float maxHp = ctx.Engine.Stats.GetFinal(StatType.MaxHp);
                for (int i = 0; i < ctx.TargetActorIds.Count; i++)
                {
                    ctx.OutputCommands.Add(new CombatCommand
                    {
                        Kind = CombatCommandKind.AddShield,
                        SourceActorId = ctx.Engine.PlayerActorId,
                        TargetActorId = ctx.TargetActorIds[i],
                        Value = shield,
                        StringParam = EffectId
                    });

                    if (holyBulwark)
                    {
                        ctx.OutputCommands.Add(new CombatCommand
                        {
                            Kind = CombatCommandKind.Heal,
                            SourceActorId = ctx.Engine.PlayerActorId,
                            TargetActorId = ctx.TargetActorIds[i],
                            Value = maxHp * 0.015f,
                            StringParam = "syn_holy_bulwark"
                        });
                    }
                }
            }
        }

        private sealed class ApplyStateEffectHandler : IEffectHandler
        {
            public string EffectId { get { return "E_apply_state"; } }

            public void Execute(EffectExecutionContext ctx)
            {
                ElementType el = ctx.Combo.Effect.ChosenElement;
                float durMult = ctx.Combo.DurationMultiplier;
                float valBonus = ctx.Combo.ElementValueBonus;
                int extraDepth = ctx.Combo.ChainDepthBonus;
                for (int i = 0; i < ctx.TargetActorIds.Count; i++)
                {
                    ctx.Engine.ApplyElementAndResolveChain(
                        ctx.TargetActorIds[i],
                        el,
                        ctx.SourceEvent.Position,
                        ctx.EventContext,
                        ctx.OutputCommands,
                        durMult,
                        (1f + valBonus) * ctx.PowerScale,
                        extraDepth);
                }
            }
        }

        private sealed class SpawnEffectHandler : IEffectHandler
        {
            public string EffectId { get { return "E_spawn"; } }

            public void Execute(EffectExecutionContext ctx)
            {
                bool isMicro = ctx.Combo.Effect.SpawnMicro;
                ctx.OutputCommands.Add(new CombatCommand
                {
                    Kind = CombatCommandKind.SpawnFamiliar,
                    SourceActorId = ctx.Engine.PlayerActorId,
                    Position = ctx.SourceEvent.Position,
                    Value = 1f,
                    Duration = 12f * ctx.Engine.Stats.GetFinal(StatType.FamiliarDuration),
                    StringParam = isMicro ? "micro" : "main"
                });

                // set_familiar_swarm：主跟班生成时额外生成 1 个微型体
                if (!isMicro && ctx.Engine.IsSetActive("set_familiar_swarm"))
                {
                    ctx.OutputCommands.Add(new CombatCommand
                    {
                        Kind = CombatCommandKind.SpawnFamiliar,
                        SourceActorId = ctx.Engine.PlayerActorId,
                        Position = ctx.SourceEvent.Position,
                        Value = 1f,
                        Duration = 10f * ctx.Engine.Stats.GetFinal(StatType.FamiliarDuration),
                        StringParam = "micro"
                    });
                }
            }
        }

        private sealed class ExplodeEffectHandler : IEffectHandler
        {
            public string EffectId { get { return "E_explode"; } }

            public void Execute(EffectExecutionContext ctx)
            {
                float atk = ctx.Engine.Stats.GetFinal(StatType.AttackDamage);
                float aoeMult = ctx.Engine.Stats.GetFinal(StatType.AoeRadius);
                float radius = 2.0f * ctx.Combo.RadiusMultiplier * Math.Max(0.5f, aoeMult);
                float dmg = atk * 0.8f * ctx.Combo.ComputeDamageMultiplier(ctx.Engine.IsSetActive("set_trigger")) * ctx.PowerScale;

                ctx.OutputCommands.Add(new CombatCommand
                {
                    Kind = CombatCommandKind.SpawnAoeExplosion,
                    SourceActorId = ctx.Engine.PlayerActorId,
                    Position = ctx.SourceEvent.Position,
                    Value = dmg,
                    Radius = radius,
                    StringParam = EffectId
                });

                // syn_elemental_burst（元素爆裂）：爆炸命中时对存活敌人附加元素链末端元素（60% 强度）
                if (ctx.Engine.Synergies.HasSynergy("syn_elemental_burst"))
                {
                    ElementType? tail = ctx.Engine.ElementChain.GetTailElement();
                    if (tail.HasValue)
                    {
                        for (int i = 0; i < ctx.TargetActorIds.Count; i++)
                        {
                            ctx.Engine.ApplyElementAndResolveChain(
                                ctx.TargetActorIds[i],
                                tail.Value,
                                ctx.SourceEvent.Position,
                                ctx.EventContext,
                                ctx.OutputCommands,
                                1.0f,
                                0.60f * ctx.PowerScale);
                        }
                    }
                }

                // v2.6 触发链广播：爆炸命中存活敌人时按 depth+1 广播 on_hit
                int nextDepth = ctx.EventContext.Depth + 1;
                int nextMaxDepth = Math.Min(
                    BuffEventContext.HardMaxDepth,
                    Math.Max(ctx.EventContext.MaxDepth, BuffEventContext.DefaultMaxDepth + ctx.Combo.ChainDepthBonus + ctx.Engine.GlobalChainDepthBonus));

                if (nextDepth <= nextMaxDepth)
                {
                    for (int i = 0; i < ctx.TargetActorIds.Count; i++)
                    {
                        GameEvent subHit = new GameEvent
                        {
                            Kind = GameEventKind.OnHit,
                            SourceActorId = ctx.Engine.PlayerActorId,
                            TargetActorId = ctx.TargetActorIds[i],
                            Position = ctx.SourceEvent.Position,
                            Damage = dmg,
                            IsCrit = false,
                            Tag = "explode_proc"
                        };
                        ctx.Engine.BroadcastSubEvent(subHit, nextDepth, nextMaxDepth, ctx.OutputCommands);
                    }
                }
            }
        }

        private sealed class BounceEffectHandler : IEffectHandler
        {
            public string EffectId { get { return "E_bounce"; } }

            public void Execute(EffectExecutionContext ctx)
            {
                ctx.OutputCommands.Add(new CombatCommand
                {
                    Kind = CombatCommandKind.ModifyProjectile,
                    SourceActorId = ctx.Engine.PlayerActorId,
                    ProjectileId = ctx.SourceEvent.ProjectileId,
                    Position = ctx.SourceEvent.Position,
                    Value = 1f,
                    StringParam = "bounce"
                });
            }
        }

        private sealed class PierceEffectHandler : IEffectHandler
        {
            public string EffectId { get { return "E_pierce"; } }

            public void Execute(EffectExecutionContext ctx)
            {
                ctx.OutputCommands.Add(new CombatCommand
                {
                    Kind = CombatCommandKind.ModifyProjectile,
                    SourceActorId = ctx.Engine.PlayerActorId,
                    ProjectileId = ctx.SourceEvent.ProjectileId,
                    Position = ctx.SourceEvent.Position,
                    Value = 1f,
                    StringParam = "pierce"
                });
            }
        }

        private sealed class SplitEffectHandler : IEffectHandler
        {
            public string EffectId { get { return "E_split"; } }

            public void Execute(EffectExecutionContext ctx)
            {
                ctx.OutputCommands.Add(new CombatCommand
                {
                    Kind = CombatCommandKind.ModifyProjectile,
                    SourceActorId = ctx.Engine.PlayerActorId,
                    ProjectileId = ctx.SourceEvent.ProjectileId,
                    Position = ctx.SourceEvent.Position,
                    Value = 2f,
                    StringParam = "split"
                });
            }
        }

        private sealed class ReturnEffectHandler : IEffectHandler
        {
            public string EffectId { get { return "E_return"; } }

            public void Execute(EffectExecutionContext ctx)
            {
                ctx.OutputCommands.Add(new CombatCommand
                {
                    Kind = CombatCommandKind.ModifyProjectile,
                    SourceActorId = ctx.Engine.PlayerActorId,
                    ProjectileId = ctx.SourceEvent.ProjectileId,
                    Position = ctx.SourceEvent.Position,
                    Value = 1f,
                    StringParam = "return"
                });
            }
        }

        private sealed class TauntEffectHandler : IEffectHandler
        {
            public string EffectId { get { return "E_taunt"; } }

            public void Execute(EffectExecutionContext ctx)
            {
                float duration = 1.2f * ctx.Combo.DurationMultiplier;
                for (int i = 0; i < ctx.TargetActorIds.Count; i++)
                {
                    ctx.OutputCommands.Add(new CombatCommand
                    {
                        Kind = CombatCommandKind.ApplyStun,
                        SourceActorId = ctx.Engine.PlayerActorId,
                        TargetActorId = ctx.TargetActorIds[i],
                        Duration = duration,
                        StringParam = EffectId
                    });
                }

                // syn_taunt_bomb（嘲讽炸弹）：嘲讽触发时在中心炸一次（半径 3.2m，80% 攻击力）
                if (ctx.Engine.Synergies.HasSynergy("syn_taunt_bomb"))
                {
                    float atk = ctx.Engine.Stats.GetFinal(StatType.AttackDamage);
                    ctx.OutputCommands.Add(new CombatCommand
                    {
                        Kind = CombatCommandKind.SpawnAoeExplosion,
                        SourceActorId = ctx.Engine.PlayerActorId,
                        Position = ctx.SourceEvent.Position,
                        Value = atk * 0.80f * ctx.PowerScale,
                        Radius = 3.2f,
                        StringParam = "syn_taunt_bomb"
                    });
                }
            }
        }

        private sealed class BlockEffectHandler : IEffectHandler
        {
            public string EffectId { get { return "E_block"; } }

            public void Execute(EffectExecutionContext ctx)
            {
                ctx.Engine.GrantBlockCharge(5.0f * ctx.Combo.DurationMultiplier);
                ctx.OutputCommands.Add(new CombatCommand
                {
                    Kind = CombatCommandKind.AddShield,
                    SourceActorId = ctx.Engine.PlayerActorId,
                    TargetActorId = ctx.Engine.PlayerActorId,
                    Value = 5f * ctx.PowerScale,
                    Duration = 5.0f,
                    StringParam = EffectId
                });
            }
        }

        private sealed class TriggerAnotherEffectHandler : IEffectHandler
        {
            public string EffectId { get { return "E_trigger"; } }

            public void Execute(EffectExecutionContext ctx)
            {
                string targetComboId = ctx.Combo.Effect.TargetComboId;
                if (string.IsNullOrEmpty(targetComboId) || targetComboId == ctx.Combo.ComboId)
                {
                    return;
                }

                ComboInstance targetCombo = ctx.Engine.Assembly.FindCombo(targetComboId);
                if (targetCombo == null || !targetCombo.Enabled)
                {
                    return;
                }

                // §5 规则：目标组合在本上下文已触发过、处于 ICD 或停用则无效；
                // 否则强制绕过目标触发器的事件类型限制，按目标自身选择器与修饰器在同上下文结算一次（不新增事件层）
                ctx.Engine.TryResolveSingleComboInContext(targetCombo, ctx.SourceEvent, ctx.EventContext, ctx.OutputCommands, true);
            }
        }
    }
}
