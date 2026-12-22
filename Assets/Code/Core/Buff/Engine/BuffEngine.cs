using System;
using System.Collections.Generic;
using AiRougue.Core.Buff.Assembly;
using AiRougue.Core.Buff.Element;
using AiRougue.Core.Buff.Pool;
using AiRougue.Core.Combat;
using AiRougue.Core.Data;
using AiRougue.Core.Stats;

namespace AiRougue.Core.Buff.Engine
{
    public sealed class ItemAcquireOptions
    {
        public ElementType ChosenElement = ElementType.Fire;
        public bool SpawnMicro;
        public string TargetComboId;
    }

    public sealed class OwnedItemRecord
    {
        public string RecordId;
        public ItemDef Def;
        public string PartInstanceId; // 部件类对应 PartAssembly 中的实例 ID
    }

    /// <summary>
    /// 部件化 Buff 核心引擎（纯 C#，零 Unity 依赖，实现 ICombatEventSink）。
    /// 统筹：属性面板、部件拼装、9 分池抽取、元素链与状态池、事件上下文/链深/ICD/延迟回响/v3.0 预兆保底。
    /// </summary>
    public sealed class BuffEngine : ICombatEventSink
    {
        private static readonly HashSet<string> PityTriggerIds = new HashSet<string>(StringComparer.Ordinal)
        {
            "T_low_hp",
            "T_dodge",
            "T_familiar_death",
            "T_crit",
            "T_summon",
            "T_active_use"
        };

        private sealed class DelayedEchoEntry
        {
            public float ExecuteAt;
            public ComboInstance Combo;
            public GameEvent SourceEvent;
            public List<int> TargetActorIds;
        }

        private readonly GameConfigDatabase configDb;
        private readonly CharacterDef characterDef;
        private readonly StatSheet stats;
        private readonly PartAssembly assembly;
        private readonly ElementChainEngine elementChain;
        private readonly PoolDrawer poolDrawer;
        private readonly EffectHandlerRegistry effectRegistry;
        private readonly BuffEventLog eventLog;
        private readonly Random rng;

        private readonly Dictionary<int, StatusPool> statusPoolsByActor = new Dictionary<int, StatusPool>();
        private readonly Dictionary<string, int> drawnCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly HashSet<string> exhaustedItemIds = new HashSet<string>(StringComparer.Ordinal);
        private readonly Dictionary<string, int> tagCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly HashSet<string> activeSets = new HashSet<string>(StringComparer.Ordinal);
        private readonly List<ElementType> attachedElements = new List<ElementType>();
        private readonly List<OwnedItemRecord> ownedRecords = new List<OwnedItemRecord>();
        private readonly List<DelayedEchoEntry> delayedEchoes = new List<DelayedEchoEntry>();
        private readonly List<ActorSnapshot> queryBuffer = new List<ActorSnapshot>(16);

        private ICombatWorldQuery worldQuery;
        private int nextEventId = 1;
        private int nextRecordSeq = 1;
        private float currentTime;

        // T_consecutive 角色级 5 连击计数器（2 秒内无命中清零）
        private int consecutiveHits;
        private float lastHitTime = -999f;

        // E_block 格挡态
        private float blockExpireTime = -1f;

        // 同一击 on_hit → on_crit 共享上下文
        private BuffEventContext lastTopHitContext;
        private float lastTopHitContextTime = -1f;
        private int lastTopHitTargetId = -1;

        // 全局规则标志
        private bool ruleReverseActive;
        private bool timeDilationActive;
        private bool overchargeResonanceActive;
        private bool instantResolveActive;
        private int activeItemCount;
        private int costItemCount;
        private bool hasFamiliarSource;
        private string currentFormId;

        public BuffEngine(
            GameConfigDatabase configDb,
            CharacterDef characterDef,
            ICombatWorldQuery worldQuery = null,
            int seed = 12345,
            EffectHandlerRegistry customRegistry = null)
        {
            if (configDb == null)
            {
                throw new ArgumentNullException("configDb");
            }

            if (characterDef == null)
            {
                throw new ArgumentNullException("characterDef");
            }

            this.configDb = configDb;
            this.characterDef = characterDef;
            this.worldQuery = worldQuery ?? new MockCombatWorldQuery(1);
            this.rng = new Random(seed);

            stats = new StatSheet();
            stats.ApplyCharacterBase(characterDef.BaseStats);

            assembly = new PartAssembly(characterDef.BaseAttackTags);
            elementChain = new ElementChainEngine();
            poolDrawer = new PoolDrawer(configDb, seed);
            effectRegistry = customRegistry ?? EffectHandlerRegistry.CreateDefault();
            eventLog = new BuffEventLog();
        }

        public StatSheet Stats { get { return stats; } }
        public PartAssembly Assembly { get { return assembly; } }
        public ElementChainEngine ElementChain { get { return elementChain; } }
        public PoolDrawer PoolDrawer { get { return poolDrawer; } }
        public BuffEventLog EventLog { get { return eventLog; } }
        public IReadOnlyList<OwnedItemRecord> OwnedRecords { get { return ownedRecords; } }
        public float CurrentTime { get { return currentTime; } }
        public int PlayerActorId { get { return worldQuery != null ? worldQuery.PlayerActorId : 1; } }
        public int GlobalChainDepthBonus { get; private set; }
        public bool HasBlockCharge { get { return currentTime < blockExpireTime; } }
        public string CurrentFormId { get { return currentFormId; } }

        public void SetWorldQuery(ICombatWorldQuery query)
        {
            if (query != null)
            {
                worldQuery = query;
            }
        }

        public bool IsSetActive(string setId)
        {
            return activeSets.Contains(setId);
        }

        public StatusPool GetOrCreateStatusPool(int actorId)
        {
            StatusPool pool;
            if (!statusPoolsByActor.TryGetValue(actorId, out pool))
            {
                pool = new StatusPool();
                statusPoolsByActor[actorId] = pool;
            }

            return pool;
        }

        public void ClearActorStatusPool(int actorId)
        {
            statusPoolsByActor.Remove(actorId);
        }

        public void GrantBlockCharge(float durationSeconds)
        {
            blockExpireTime = Math.Max(blockExpireTime, currentTime + Math.Max(0.1f, durationSeconds));
        }

        public bool TryConsumeBlockCharge()
        {
            if (currentTime < blockExpireTime)
            {
                blockExpireTime = -1f;
                return true;
            }

            return false;
        }

        public PoolPlayerSnapshot BuildPoolSnapshot()
        {
            return new PoolPlayerSnapshot
            {
                CharacterTags = characterDef.CharacterTags,
                Assembly = assembly,
                ElementChain = elementChain,
                Stats = stats,
                DrawnCounts = drawnCounts,
                ExhaustedItemIds = exhaustedItemIds,
                TagCounts = tagCounts,
                HasFamiliarSource = hasFamiliarSource,
                ActiveItemCount = activeItemCount,
                CostItemCount = costItemCount,
                CurrentFormId = currentFormId,
                HasChainLock = elementChain.ChainLock,
                HasInstantResolve = instantResolveActive
            };
        }

        public PoolDrawResult DrawThreeChoices(string forcedPool = null)
        {
            return poolDrawer.DrawThree(BuildPoolSnapshot(), forcedPool);
        }

        public List<ItemDef> DrawShopReforgeChoices(Rarity targetRarity)
        {
            return poolDrawer.DrawThreeByRarity(targetRarity, BuildPoolSnapshot());
        }

        /// <summary>
        /// 获得一个 Buff/部件条目，自动完成拼装、属性叠加、标签计数与规则更新。
        /// </summary>
        public OwnedItemRecord AcquireItem(ItemDef item, ItemAcquireOptions options = null)
        {
            if (item == null)
            {
                throw new ArgumentNullException("item");
            }

            int prevCount;
            drawnCounts.TryGetValue(item.Id, out prevCount);
            drawnCounts[item.Id] = prevCount + 1;
            if (item.Exhaust)
            {
                exhaustedItemIds.Add(item.Id);
            }

            string partInstanceId = null;

            if (item.Kind == "part")
            {
                if (item.Subkind == "trigger")
                {
                    TriggerInstance t = assembly.AddTrigger(item, currentTime);
                    partInstanceId = t.InstanceId;
                    ApplyTriggerBuiltinEffect(item);
                    AddTagsToCount(item.Tags);
                }
                else if (item.Subkind == "effect")
                {
                    ElementType el = options != null ? options.ChosenElement : ElementType.Fire;
                    bool spawnMicro = options != null && options.SpawnMicro;
                    string targetComboId = options != null ? options.TargetComboId : null;

                    EffectInstance eff = assembly.AddEffect(item, el, spawnMicro, targetComboId);
                    partInstanceId = eff.InstanceId;
                    AddTagsToCount(eff.RuntimeTags);

                    if (item.Id == "E_spawn")
                    {
                        hasFamiliarSource = true;
                    }
                    else if (item.Id == "E_apply_state")
                    {
                        elementChain.AppendElement(el);
                    }
                }
                else if (item.Subkind == "modifier")
                {
                    ModifierInstance mod = assembly.AddModifier(item);
                    partInstanceId = mod.InstanceId;
                    AddTagsToCount(item.Tags);
                }
            }
            else
            {
                ApplyOverallItem(item);
                // 套装件本身不计入任何标签计数（§11.1）
                if (!item.Id.StartsWith("set_", StringComparison.Ordinal))
                {
                    AddTagsToCount(item.Tags);
                }
            }

            OwnedItemRecord record = new OwnedItemRecord
            {
                RecordId = "rec#" + (nextRecordSeq++),
                Def = item,
                PartInstanceId = partInstanceId
            };
            ownedRecords.Add(record);
            return record;
        }

        /// <summary>
        /// 移除已拥有条目记录（供 P3 商店高一阶重铸消耗 2 个不需要的 Buff/部件使用）。
        /// </summary>
        public bool ConsumeOwnedRecord(string recordId)
        {
            for (int i = 0; i < ownedRecords.Count; i++)
            {
                if (ownedRecords[i].RecordId != recordId)
                {
                    continue;
                }

                OwnedItemRecord rec = ownedRecords[i];
                ownedRecords.RemoveAt(i);

                if (!string.IsNullOrEmpty(rec.PartInstanceId))
                {
                    assembly.RemovePartInstance(rec.PartInstanceId);
                }

                if (rec.Def != null && rec.Def.Tags != null && !rec.Def.Id.StartsWith("set_", StringComparison.Ordinal))
                {
                    for (int t = 0; t < rec.Def.Tags.Count; t++)
                    {
                        string tag = rec.Def.Tags[t];
                        int cur;
                        if (tagCounts.TryGetValue(tag, out cur) && cur > 0)
                        {
                            tagCounts[tag] = cur - 1;
                        }
                    }
                }

                return true;
            }

            return false;
        }

        /// <summary>
        /// 推进核心引擎时间：结算状态池 DoT 伤害、延迟回响（M_double_trigger）与角色每秒回血。
        /// </summary>
        public void Tick(float deltaTime, List<CombatCommand> outputCommands)
        {
            if (deltaTime <= 0f)
            {
                return;
            }

            currentTime += deltaTime;

            if (outputCommands == null)
            {
                return;
            }

            // 1. 结算各存活目标的状态池 DoT
            float tickRate = stats.GetFinal(StatType.TickRate);
            float dotMult = stats.GetFinal(StatType.DotDamage);
            bool poisonNoDecay = IsSetActive("set_poison");

            foreach (KeyValuePair<int, StatusPool> kv in statusPoolsByActor)
            {
                float rawDot = kv.Value.Tick(deltaTime, tickRate, poisonNoDecay);
                if (rawDot > 0f)
                {
                    outputCommands.Add(new CombatCommand
                    {
                        Kind = CombatCommandKind.DealDamage,
                        SourceActorId = PlayerActorId,
                        TargetActorId = kv.Key,
                        Value = rawDot * dotMult,
                        StringParam = "dot_tick"
                    });
                }
            }

            // 2. 结算到期的延迟回响（M_double_trigger，70% 强度，不进 triggered、不受 ICD 阻塞、不增层）
            for (int i = delayedEchoes.Count - 1; i >= 0; i--)
            {
                if (currentTime < delayedEchoes[i].ExecuteAt)
                {
                    continue;
                }

                DelayedEchoEntry echo = delayedEchoes[i];
                delayedEchoes.RemoveAt(i);
                if (echo.Combo != null && echo.Combo.Enabled)
                {
                    BuffEventContext echoCtx = new BuffEventContext(nextEventId++, 1, GetBaseMaxDepth());
                    ExecuteComboEffect(echo.Combo, echo.SourceEvent, echoCtx, echo.TargetActorIds, 0.70f, outputCommands);
                }
            }

            // 3. 角色每秒回复
            float regen = stats.GetFinal(StatType.Regen);
            if (regen > 0f)
            {
                outputCommands.Add(new CombatCommand
                {
                    Kind = CombatCommandKind.Heal,
                    SourceActorId = PlayerActorId,
                    TargetActorId = PlayerActorId,
                    Value = regen * deltaTime,
                    StringParam = "regen"
                });
            }
        }

        public void ProcessEvent(GameEvent gameEvent, List<CombatCommand> outputCommands)
        {
            if (outputCommands == null)
            {
                return;
            }

            // 清理已死亡敌人的状态池
            if (gameEvent.Kind == GameEventKind.OnKill && gameEvent.TargetActorId > 0)
            {
                ClearActorStatusPool(gameEvent.TargetActorId);
            }

            // 同一击 on_hit → on_crit 共用上下文（§2.2）
            if (gameEvent.Kind == GameEventKind.OnCrit
                && lastTopHitContext != null
                && Math.Abs(currentTime - lastTopHitContextTime) < 0.0001f
                && gameEvent.TargetActorId == lastTopHitTargetId)
            {
                BroadcastInContext(gameEvent, lastTopHitContext, outputCommands);
                return;
            }

            BuffEventContext ctx = new BuffEventContext(nextEventId++, 1, GetBaseMaxDepth());

            if (gameEvent.Kind == GameEventKind.OnHit)
            {
                // 连续命中计数器（2 秒内无命中清零）
                if (currentTime - lastHitTime > 2.0f)
                {
                    consecutiveHits = 0;
                }

                consecutiveHits++;
                lastHitTime = currentTime;

                // 附录 A 关键顺序：命中 → 附魔元素附加 → 结算元素链 → 广播 on_hit
                if (attachedElements.Count > 0 && gameEvent.TargetActorId > 0)
                {
                    ApplyAttachedElementsAndChain(gameEvent.TargetActorId, gameEvent.Position, ctx, outputCommands);
                }

                lastTopHitContext = ctx;
                lastTopHitContextTime = currentTime;
                lastTopHitTargetId = gameEvent.TargetActorId;
            }

            BroadcastInContext(gameEvent, ctx, outputCommands);

            // v3.0 预兆保底：进房时绑定在 6 个条件触发器上的组合各保底触发一次
            if (gameEvent.Kind == GameEventKind.OnRoomEnter)
            {
                RunPityConditionalCombos(gameEvent, outputCommands);
            }
        }

        internal void BroadcastSubEvent(GameEvent subEvent, int depth, int maxDepth, List<CombatCommand> outputCommands)
        {
            int cappedMax = Math.Min(BuffEventContext.HardMaxDepth, maxDepth);
            if (depth > cappedMax)
            {
                return;
            }

            BuffEventContext subCtx = new BuffEventContext(nextEventId++, depth, cappedMax);
            BroadcastInContext(subEvent, subCtx, outputCommands);
        }

        internal void ApplyElementAndResolveChain(
            int targetActorId,
            ElementType element,
            Vec3 position,
            BuffEventContext parentCtx,
            List<CombatCommand> outputCommands,
            float durationMult,
            float powerScale)
        {
            if (targetActorId <= 0)
            {
                return;
            }

            StatusPool pool = GetOrCreateStatusPool(targetActorId);
            ApplySingleElementStatus(pool, element, durationMult, powerScale, outputCommands, targetActorId);

            ResolveElementChainForTarget(targetActorId, pool, position, parentCtx, outputCommands, durationMult, powerScale);
        }

        internal bool TryResolveSingleComboInContext(
            ComboInstance combo,
            GameEvent gameEvent,
            BuffEventContext ctx,
            List<CombatCommand> outputCommands,
            bool ignoreTriggerMatch)
        {
            if (combo == null || !combo.Enabled || combo.Trigger == null || combo.Effect == null)
            {
                return false;
            }

            if (ctx.TriggeredComboIds.Contains(combo.ComboId))
            {
                return false;
            }

            if (currentTime < combo.NextReadyAt)
            {
                return false;
            }

            if (!ignoreTriggerMatch && !DoesTriggerMatchEvent(combo.Trigger, gameEvent))
            {
                return false;
            }

            List<int> targets = ResolveTargets(combo, gameEvent);
            if (targets.Count == 0)
            {
                return false; // 空目标不触发、不进 ICD（§2.3）
            }

            int limit = combo.MaxTargets;
            if (targets.Count > limit)
            {
                targets.RemoveRange(limit, targets.Count - limit);
            }

            ctx.TriggeredComboIds.Add(combo.ComboId);
            float icd = combo.ComputeIcd(timeDilationActive, overchargeResonanceActive, GetFamiliarSpawnRateMult());
            combo.NextReadyAt = currentTime + icd;

            ExecuteComboEffect(combo, gameEvent, ctx, targets, 1.0f, outputCommands);

            // 额外结算（M_chance_up / set_trigger，不重置 CD、不进 triggered）
            float extraChance = combo.ComputeExtraResolveChance(IsSetActive("set_trigger"));
            if (extraChance > 0f && rng.NextDouble() < extraChance)
            {
                ExecuteComboEffect(combo, gameEvent, ctx, targets, 1.0f, outputCommands);
            }

            // 延迟回响（M_double_trigger，1.0 秒后 70% 强度再结算一次）
            if (combo.HasDelayedEcho)
            {
                delayedEchoes.Add(new DelayedEchoEntry
                {
                    ExecuteAt = currentTime + 1.0f,
                    Combo = combo,
                    SourceEvent = gameEvent,
                    TargetActorIds = new List<int>(targets)
                });
            }

            // T_consecutive 判定成功后清零（§2.1）
            if (combo.Trigger.DefId == "T_consecutive" && consecutiveHits >= 5)
            {
                consecutiveHits = 0;
            }

            return true;
        }

        private void BroadcastInContext(GameEvent gameEvent, BuffEventContext ctx, List<CombatCommand> outputCommands)
        {
            IReadOnlyList<ComboInstance> combos = assembly.Combos;
            for (int i = 0; i < combos.Count; i++)
            {
                TryResolveSingleComboInContext(combos[i], gameEvent, ctx, outputCommands, false);
            }
        }

        private void RunPityConditionalCombos(GameEvent roomEnterEvent, List<CombatCommand> outputCommands)
        {
            IReadOnlyList<ComboInstance> combos = assembly.Combos;
            BuffEventContext pityCtx = new BuffEventContext(nextEventId++, 1, GetBaseMaxDepth());
            for (int i = 0; i < combos.Count; i++)
            {
                ComboInstance c = combos[i];
                if (!c.Enabled || c.Trigger == null || !PityTriggerIds.Contains(c.Trigger.DefId))
                {
                    continue;
                }

                // 构造一个兼容的合成事件以便选择器（如 S_self / S_nearby / S_all_screen）能正常解析
                GameEvent synthetic = roomEnterEvent;
                synthetic.Kind = c.Trigger.ListensAllEvents ? GameEventKind.OnRoomEnter : c.Trigger.EventKind;
                TryResolveSingleComboInContext(c, synthetic, pityCtx, outputCommands, true);
            }
        }

        private void ExecuteComboEffect(
            ComboInstance combo,
            GameEvent sourceEvent,
            BuffEventContext ctx,
            List<int> targetIds,
            float powerScale,
            List<CombatCommand> outputCommands)
        {
            IEffectHandler handler;
            if (!effectRegistry.TryGet(combo.Effect.Def.Id, out handler))
            {
                return;
            }

            eventLog.Record(new BuffLogEntry
            {
                Timestamp = currentTime,
                EventId = ctx.EventId,
                Depth = ctx.Depth,
                EventKind = sourceEvent.Kind,
                ComboId = combo.ComboId,
                EffectId = combo.Effect.Def.Id,
                TargetCount = targetIds.Count,
                Note = powerScale < 1f ? "delayed_echo" : string.Empty
            });

            handler.Execute(new EffectExecutionContext
            {
                Engine = this,
                EventContext = ctx,
                SourceEvent = sourceEvent,
                Combo = combo,
                TargetActorIds = targetIds,
                PowerScale = powerScale,
                OutputCommands = outputCommands
            });
        }

        private bool DoesTriggerMatchEvent(TriggerInstance trigger, GameEvent gameEvent)
        {
            if (trigger.DefId == "T_low_hp")
            {
                ActorSnapshot playerSnap;
                if (worldQuery != null && worldQuery.TryGetActorSnapshot(PlayerActorId, out playerSnap) && playerSnap.MaxHp > 0f)
                {
                    return (double)playerSnap.CurrentHp < (double)playerSnap.MaxHp * 0.40; // v2.9 放宽至 40%，双精度避免 40/100 < 0.4f 的 Mono 浮点误差
                }

                return false;
            }

            if (trigger.DefId == "T_consecutive")
            {
                return gameEvent.Kind == GameEventKind.OnHit && consecutiveHits >= 5;
            }

            // §12 rule_reverse：监听 on_hit 的 T_hit 改为监听 on_hurt
            GameEventKind effectiveListen = trigger.EventKind;
            if (ruleReverseActive && (trigger.IsImplicit || trigger.DefId == "T_hit"))
            {
                effectiveListen = GameEventKind.OnHurt;
            }

            return effectiveListen == gameEvent.Kind;
        }

        private List<int> ResolveTargets(ComboInstance combo, GameEvent gameEvent)
        {
            List<int> results = new List<int>(8);
            string selector = combo.Effect != null && combo.Effect.Def != null ? combo.Effect.Def.Selector : string.Empty;
            if (!SelectorRules.IsLegalForEvent(selector, gameEvent.Kind))
            {
                return results;
            }

            switch (selector)
            {
                case "S_self":
                    results.Add(PlayerActorId);
                    break;

                case "S_hit_target":
                    if (gameEvent.Kind == GameEventKind.OnHurt || gameEvent.Kind == GameEventKind.OnDodge)
                    {
                        if (gameEvent.SourceActorId > 0 && gameEvent.SourceActorId != PlayerActorId)
                        {
                            results.Add(gameEvent.SourceActorId);
                        }
                    }
                    else if (gameEvent.TargetActorId > 0)
                    {
                        results.Add(gameEvent.TargetActorId);
                    }
                    break;

                case "S_nearby":
                    if (worldQuery != null)
                    {
                        float baseRadius = 3.0f * combo.RadiusMultiplier * Math.Max(0.5f, stats.GetFinal(StatType.AoeRadius));
                        worldQuery.GetEnemiesInRadiusXZ(gameEvent.Position, baseRadius, queryBuffer);
                        for (int i = 0; i < queryBuffer.Count; i++)
                        {
                            results.Add(queryBuffer[i].ActorId);
                        }
                    }
                    break;

                case "S_chain":
                    if (gameEvent.TargetActorId > 0)
                    {
                        results.Add(gameEvent.TargetActorId);
                    }

                    if (worldQuery != null)
                    {
                        worldQuery.GetEnemiesInRadiusXZ(gameEvent.Position, 5.0f, queryBuffer);
                        for (int i = 0; i < queryBuffer.Count; i++)
                        {
                            if (!results.Contains(queryBuffer[i].ActorId))
                            {
                                results.Add(queryBuffer[i].ActorId);
                            }
                        }
                    }
                    break;

                case "S_all_screen":
                    if (worldQuery != null)
                    {
                        worldQuery.GetAllAliveEnemies(queryBuffer);
                        for (int i = 0; i < queryBuffer.Count; i++)
                        {
                            results.Add(queryBuffer[i].ActorId);
                        }
                    }
                    break;

                case "S_familiars":
                case "S_micro":
                    if (worldQuery != null)
                    {
                        worldQuery.GetAllAliveFamiliars(selector == "S_micro", queryBuffer);
                        for (int i = 0; i < queryBuffer.Count; i++)
                        {
                            results.Add(queryBuffer[i].ActorId);
                        }
                    }
                    break;

                case "S_death_pos":
                    if (gameEvent.Kind == GameEventKind.OnKill)
                    {
                        results.Add(PlayerActorId);
                    }
                    break;

                case "S_random_debuff":
                    if (worldQuery != null)
                    {
                        worldQuery.GetAllAliveEnemies(queryBuffer);
                        List<int> debuffed = new List<int>();
                        for (int i = 0; i < queryBuffer.Count; i++)
                        {
                            StatusPool sp;
                            if (statusPoolsByActor.TryGetValue(queryBuffer[i].ActorId, out sp) && sp.ActiveCount > 0)
                            {
                                debuffed.Add(queryBuffer[i].ActorId);
                            }
                        }

                        if (debuffed.Count > 0)
                        {
                            results.Add(debuffed[rng.Next(debuffed.Count)]);
                        }
                    }
                    break;

                case "S_projectile":
                    if (gameEvent.ProjectileId > 0)
                    {
                        results.Add(gameEvent.TargetActorId > 0 ? gameEvent.TargetActorId : PlayerActorId);
                    }
                    break;
            }

            return results;
        }

        private void ApplyAttachedElementsAndChain(
            int targetActorId,
            Vec3 position,
            BuffEventContext ctx,
            List<CombatCommand> outputCommands)
        {
            StatusPool pool = GetOrCreateStatusPool(targetActorId);
            for (int i = 0; i < attachedElements.Count; i++)
            {
                ApplySingleElementStatus(pool, attachedElements[i], 1.0f, 1.0f, outputCommands, targetActorId);
            }

            ResolveElementChainForTarget(targetActorId, pool, position, ctx, outputCommands, 1.0f, 1.0f);
        }

        private void ApplySingleElementStatus(
            StatusPool pool,
            ElementType element,
            float durationMult,
            float powerScale,
            List<CombatCommand> outputCommands,
            int targetActorId)
        {
            ElementBaseDef def = ElementReactionTable.GetBaseDef(element);
            float atk = stats.GetFinal(StatType.AttackDamage);
            float elPower = stats.GetFinal(StatType.ElementPower);
            float elDmg = stats.GetFinal(StatType.ElementDamage);
            float strength = atk * def.BaseDamageCoeff * elPower * elDmg * powerScale;

            float duration = def.DurationSeconds * durationMult * elementChain.DurationMultiplier;
            if (element == ElementType.Fire && IsSetActive("set_fire"))
            {
                strength *= 1.30f;
                duration += 3.0f;
            }
            else if (element == ElementType.Ice && IsSetActive("set_ice"))
            {
                duration *= 1.50f;
            }

            if (def.IsDot && instantResolveActive)
            {
                // #145 instant_resolve：DoT 施加时一次性结算总伤害 ×0.6
                float instantDmg = strength * duration * 0.6f;
                outputCommands.Add(new CombatCommand
                {
                    Kind = CombatCommandKind.DealDamage,
                    SourceActorId = PlayerActorId,
                    TargetActorId = targetActorId,
                    Value = instantDmg,
                    StringParam = "instant_dot_" + ElementTypeUtil.ToTag(element)
                });
                return;
            }

            pool.Apply(def.AppliedStatus, duration, PlayerActorId, def.IsDot ? strength : 0f);
            if (!def.IsDot && strength > 0f)
            {
                outputCommands.Add(new CombatCommand
                {
                    Kind = CombatCommandKind.DealDamage,
                    SourceActorId = PlayerActorId,
                    TargetActorId = targetActorId,
                    Value = strength,
                    StringParam = "element_" + ElementTypeUtil.ToTag(element)
                });
            }
        }

        private void ResolveElementChainForTarget(
            int targetActorId,
            StatusPool pool,
            Vec3 position,
            BuffEventContext parentCtx,
            List<CombatCommand> outputCommands,
            float durationMult,
            float powerScale)
        {
            if (elementChain.Chain.Count < 2)
            {
                return;
            }

            ElementChainResolveResult res = elementChain.ResolveChain(pool, PlayerActorId, durationMult);
            if (res.Steps.Count == 0)
            {
                return;
            }

            float atk = stats.GetFinal(StatType.AttackDamage);
            float elDmg = stats.GetFinal(StatType.ElementDamage);
            float setElMult = IsSetActive("set_element") && !elementChain.ChainLock ? 1.25f : 1.0f;

            for (int i = 0; i < res.Steps.Count; i++)
            {
                ElementReactionStepResult step = res.Steps[i];
                float reactionDamage = atk * 0.35f * step.FinalMultiplier * elDmg * setElMult * powerScale;

                if (step.AoeRadius > 0f)
                {
                    outputCommands.Add(new CombatCommand
                    {
                        Kind = CombatCommandKind.SpawnAoeExplosion,
                        SourceActorId = PlayerActorId,
                        TargetActorId = targetActorId,
                        Position = position,
                        Value = reactionDamage,
                        Radius = step.AoeRadius * Math.Max(0.5f, stats.GetFinal(StatType.AoeRadius)),
                        StringParam = "reaction_" + step.Reaction.Id
                    });
                }
                else
                {
                    outputCommands.Add(new CombatCommand
                    {
                        Kind = CombatCommandKind.DealDamage,
                        SourceActorId = PlayerActorId,
                        TargetActorId = targetActorId,
                        Position = position,
                        Value = reactionDamage,
                        StringParam = "reaction_" + step.Reaction.Id
                    });
                }

                // §10.5：每个反应结算后按 depth+1 广播 on_element_combo
                GameEvent comboEvt = new GameEvent
                {
                    Kind = GameEventKind.OnElementCombo,
                    SourceActorId = PlayerActorId,
                    TargetActorId = targetActorId,
                    Position = position,
                    Damage = reactionDamage,
                    Tag = step.Reaction.Id
                };
                BroadcastSubEvent(comboEvt, parentCtx.Depth + 1, parentCtx.MaxDepth, outputCommands);
            }
        }

        private void ApplyTriggerBuiltinEffect(ItemDef triggerDef)
        {
            // 对照方案.txt §3 v2.8 全部 12 个触发器自带最小效果
            switch (triggerDef.Id)
            {
                case "T_hit": stats.AddAdditive(StatType.AttackDamage, 0.03f); break;
                case "T_crit": stats.AddAdditive(StatType.CritChance, 0.05f); break;
                case "T_kill": stats.AddAdditive(StatType.AttackDamage, 0.04f); break;
                case "T_hurt": stats.AddAdditive(StatType.DamageReduction, 0.04f); break;
                case "T_dodge": stats.AddAdditive(StatType.Dodge, 0.05f); break;
                case "T_familiar_death": stats.AddMultiplicative(StatType.FamiliarDamage, 0.10f); break;
                case "T_room_enter": stats.AddAdditive(StatType.MaxHp, 6f); break;
                case "T_active_use": stats.AddAdditive(StatType.AttackSpeed, 0.04f); break;
                case "T_element_combo": stats.AddAdditive(StatType.ElementPower, 0.10f); break;
                case "T_summon": stats.AddMultiplicative(StatType.FamiliarDamage, 0.08f); break;
                case "T_consecutive": stats.AddAdditive(StatType.AttackSpeed, 0.03f); break;
                case "T_low_hp": stats.AddAdditive(StatType.DamageReduction, 0.04f); break;
            }
        }

        private void ApplyOverallItem(ItemDef item)
        {
            // 1. 元素附魔（*_attach）
            if (item.Id.EndsWith("_attach", StringComparison.Ordinal))
            {
                string elName = item.Id.Substring(0, item.Id.Length - "_attach".Length);
                ElementType el;
                if (ElementTypeUtil.TryParse(elName, out el))
                {
                    if (!attachedElements.Contains(el))
                    {
                        attachedElements.Add(el);
                    }

                    elementChain.AppendElement(el);
                }
                return;
            }

            // 2. 形态件（form_*）
            if (item.Id.StartsWith("form_", StringComparison.Ordinal))
            {
                currentFormId = item.Id;
                List<string> formTags = item.Params != null
                    ? JsonReader.GetStringList(item.Params, "formTags", false, item.Tags)
                    : item.Tags;
                assembly.SetCurrentAttackTags(formTags);
                if (item.Id == "form_summon_attack")
                {
                    hasFamiliarSource = true;
                }
                return;
            }

            // 3. 套装件（set_*）
            if (item.Id.StartsWith("set_", StringComparison.Ordinal))
            {
                activeSets.Add(item.Id);
                switch (item.Id)
                {
                    case "set_projectile":
                        stats.AddAdditive(StatType.ProjectileCount, 1f);
                        stats.AddMultiplicative(StatType.ProjectileSpeed, 0.30f);
                        break;
                    case "set_familiar":
                        stats.AddAdditive(StatType.FamiliarMaxCount, 1f);
                        stats.AddAdditive(StatType.FamiliarStatInherit, 0.25f);
                        break;
                    case "set_element":
                        elementChain.SetElementActive = true;
                        break;
                    case "set_defense":
                        stats.AddAdditive(StatType.DamageReduction, 0.15f);
                        stats.AddAdditive(StatType.ShieldMax, 30f);
                        break;
                }
                return;
            }

            // 4. 主动道具（active_*）
            if (item.Id.StartsWith("active_", StringComparison.Ordinal) && item.Id != "active_slot_up")
            {
                activeItemCount++;
                if (item.Id == "active_summon_swarm")
                {
                    hasFamiliarSource = true;
                }
                return;
            }

            // 5. 25 个属性修改类 + 跟班/配对/元效果/代价核心支持
            switch (item.Id)
            {
                case "damage_up": stats.AddMultiplicative(StatType.AttackDamage, 0.15f); break;
                case "fire_rate_up": stats.AddMultiplicative(StatType.AttackSpeed, 0.15f); break;
                case "range_up": stats.AddMultiplicative(StatType.Range, 0.20f); break;
                case "projectile_speed_up": stats.AddMultiplicative(StatType.ProjectileSpeed, 0.20f); break;
                case "move_speed_up": stats.AddMultiplicative(StatType.MoveSpeed, 0.10f); break;
                case "luck_up": stats.AddAdditive(StatType.Luck, 1f); break;
                case "crit_chance_up": stats.AddAdditive(StatType.CritChance, 0.08f); break;
                case "crit_damage_up": stats.AddAdditive(StatType.CritDamage, 0.25f); break;
                case "aoe_radius_up": stats.AddMultiplicative(StatType.AoeRadius, 0.20f); break;
                case "projectile_count_up": stats.AddAdditive(StatType.ProjectileCount, 1f); break;
                case "element_damage_up": stats.AddMultiplicative(StatType.ElementDamage, 0.20f); break;
                case "dot_damage_up": stats.AddMultiplicative(StatType.DotDamage, 0.25f); break;
                case "tick_rate_up": stats.AddMultiplicative(StatType.TickRate, 0.20f); break;
                case "cooldown_down": stats.AddCooldownReduction(0.10f); break;
                case "max_health_up": stats.AddAdditive(StatType.MaxHp, 20f); break;
                case "shield_up": stats.AddAdditive(StatType.ShieldMax, 15f); break;
                case "damage_reduction_up": stats.AddAdditive(StatType.DamageReduction, 0.05f); break;
                case "life_steal_up": stats.AddAdditive(StatType.LifeSteal, 0.03f); break;
                case "dodge_up": stats.AddAdditive(StatType.Dodge, 0.05f); break;
                case "regen_up": stats.AddAdditive(StatType.Regen, 0.5f); break;
                case "armor_pen_up": stats.AddAdditive(StatType.ArmorPen, 0.10f); break;
                case "execute_up": stats.AddAdditive(StatType.ExecuteThreshold, 0.05f); break;
                case "energy_regen_up": stats.AddAdditive(StatType.EnergyRegen, 0.5f); break;
                case "max_energy_up": stats.AddAdditive(StatType.MaxEnergy, 10f); break;
                case "thorns_damage_up": stats.AddMultiplicative(StatType.ThornsDamage, 0.15f); break;

                // 跟班数值
                case "familiar_count_up":
                    hasFamiliarSource = true;
                    stats.AddAdditive(StatType.FamiliarMaxCount, 1f);
                    break;
                case "familiar_damage_up": stats.AddMultiplicative(StatType.FamiliarDamage, 0.20f); break;
                case "familiar_speed_up": stats.AddMultiplicative(StatType.FamiliarAttackSpeed, 0.15f); break;
                case "familiar_move_speed_up": stats.AddMultiplicative(StatType.FamiliarMoveSpeed, 0.15f); break;
                case "familiar_range_up": stats.AddMultiplicative(StatType.FamiliarRange, 0.25f); break;
                case "familiar_health_up": stats.AddMultiplicative(StatType.FamiliarHealth, 0.30f); break;
                case "familiar_size_up": stats.AddMultiplicative(StatType.FamiliarSize, 0.20f); break;
                case "familiar_crit_up": stats.AddAdditive(StatType.FamiliarCrit, 0.10f); break;
                case "familiar_duration_up": stats.AddMultiplicative(StatType.FamiliarDuration, 0.30f); break;
                case "familiar_spawn_rate_up": stats.AddMultiplicative(StatType.FamiliarSpawnRate, -0.20f); break;
                case "familiar_inherit_up": stats.AddAdditive(StatType.FamiliarElementInherit, 0.15f); break;
                case "familiar_stat_inherit": stats.AddAdditive(StatType.FamiliarStatInherit, 0.30f); break;

                // 配对修饰器与元效果
                case "explosive_mod":
                case "chain_mod":
                case "melt_mod":
                case "conduct_mod":
                    elementChain.SetPairedModifierOwned(item.Id, true);
                    break;
                case "recursion_deep":
                    GlobalChainDepthBonus += 2;
                    break;
                case "chain_extend":
                    elementChain.ChainExtend = true;
                    break;
                case "chain_lock":
                    elementChain.ChainLock = true;
                    break;
                case "chain_reverse":
                    elementChain.ChainReverse = true;
                    break;
                case "stack_share":
                    elementChain.ApplyStackShareNow();
                    break;
                case "tag_fusion":
                    elementChain.TagFusion = true;
                    break;
                case "instant_resolve":
                    instantResolveActive = true;
                    break;
                case "rule_reverse":
                    ruleReverseActive = true;
                    break;
                case "time_dilation":
                    timeDilationActive = true;
                    elementChain.DurationMultiplier *= 1.5f;
                    break;
                case "cost_exempt":
                    stats.SetCostExempt(true);
                    break;
                case "stat_convert":
                    stats.SetStatConvert(true);
                    break;

                // 代价类（收益走加区，代价走减区）
                case "cost_damage_up":
                    costItemCount++;
                    stats.AddAdditive(StatType.AttackDamage, 0.40f);
                    stats.AddMultiplicative(StatType.MoveSpeed, -0.15f);
                    break;
                case "cost_speed_up":
                    costItemCount++;
                    stats.AddAdditive(StatType.AttackSpeed, 0.30f);
                    stats.AddMultiplicative(StatType.Cooldown, 0.10f);
                    break;
                case "cost_health_down":
                    costItemCount++;
                    stats.AddAdditive(StatType.AttackDamage, 0.25f);
                    stats.AddMultiplicative(StatType.MaxHp, -0.20f);
                    break;
            }
        }

        private void AddTagsToCount(IReadOnlyList<string> tags)
        {
            if (tags == null)
            {
                return;
            }

            for (int i = 0; i < tags.Count; i++)
            {
                string tag = tags[i];
                if (string.IsNullOrEmpty(tag))
                {
                    continue;
                }

                int cur;
                tagCounts.TryGetValue(tag, out cur);
                tagCounts[tag] = cur + 1;
            }
        }

        private int GetBaseMaxDepth()
        {
            return Math.Min(BuffEventContext.HardMaxDepth, BuffEventContext.DefaultMaxDepth + GlobalChainDepthBonus);
        }

        private float GetFamiliarSpawnRateMult()
        {
            float baseRate = stats.GetFinal(StatType.FamiliarSpawnRate);
            float setMult = IsSetActive("set_familiar_swarm") ? 0.70f : 1.0f;
            return Math.Max(0.2f, baseRate * setMult);
        }
    }
}
