using System;
using System.Collections.Generic;
using AiRougue.Core.Buff.Active;
using AiRougue.Core.Buff.Assembly;
using AiRougue.Core.Buff.Element;
using AiRougue.Core.Buff.Pool;
using AiRougue.Core.Buff.Synergy;
using AiRougue.Core.Combat;
using AiRougue.Core.Data;
using AiRougue.Core.Stats;

namespace AiRougue.Core.Buff.Engine
{
    public struct ProjectileModifierSnapshot
    {
        public int ExtraPierce;
        public int ExtraBounce;
        public int ExtraSplit;
        public bool HasReturn;
        public bool SplitNoDamagePenalty;
        public bool BounceBombActive;
        public int ProjectileCount;
    }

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
        private readonly SynergySystem synergies;
        private readonly ActiveItemManager activeItems;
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

        // 全局规则标志与特殊状态
        private bool ruleReverseActive;
        private bool timeDilationActive;
        private bool overchargeResonanceActive;
        private bool instantResolveActive;
        private bool elementOverloadActive;
        private float nextElementOverloadReadyAt;
        private bool familiarElementCopyActive;
        private bool familiarElementEchoActive;
        private bool familiarTriggerCopyActive;
        private bool reverseInheritActive;
        private bool costHealTickActive;
        private int costEnemySpeedStacks;
        private bool costRandomDisableActive;
        private float nextRandomDisableAt = 15f;
        private ComboInstance tempDisabledCombo;
        private float tempDisableEndAt;
        private bool statRandomizeActive;
        private float nextStatRandomizeAt = 10f;
        private int activeItemCount;
        private int costItemCount;
        private bool hasFamiliarSource;
        private string currentFormId;

        public event Action<string> OnFormChanged;
        public event Action<ResonanceDef> OnResonanceActivated;
        public event Action<SynergyDef> OnSynergyActivated;
        public event Action OnPermanentFamiliarGained;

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
            synergies = new SynergySystem();
            activeItems = new ActiveItemManager();

            synergies.OnResonanceActivated += HandleResonanceActivated;
            synergies.OnSynergyActivated += HandleSynergyActivated;
        }

        public StatSheet Stats { get { return stats; } }
        public PartAssembly Assembly { get { return assembly; } }
        public ElementChainEngine ElementChain { get { return elementChain; } }
        public PoolDrawer PoolDrawer { get { return poolDrawer; } }
        public BuffEventLog EventLog { get { return eventLog; } }
        public SynergySystem Synergies { get { return synergies; } }
        public ActiveItemManager ActiveItems { get { return activeItems; } }
        public IReadOnlyList<OwnedItemRecord> OwnedRecords { get { return ownedRecords; } }
        public float CurrentTime { get { return currentTime; } }
        public int PlayerActorId { get { return worldQuery != null ? worldQuery.PlayerActorId : 1; } }
        public int GlobalChainDepthBonus { get; private set; }
        public bool HasBlockCharge { get { return currentTime < blockExpireTime; } }
        public string CurrentFormId { get { return currentFormId; } }
        public bool HasFamiliarElementCopy { get { return familiarElementCopyActive; } }
        public bool HasFamiliarElementEcho { get { return familiarElementEchoActive; } }
        public bool HasFamiliarTriggerCopy { get { return familiarTriggerCopyActive; } }
        public float EnemySpeedMultiplier
        {
            get
            {
                if (costEnemySpeedStacks <= 0) return 1f;
                float multPerStack = IsCostExemptActive ? 0.15f : 0.30f;
                return 1f + costEnemySpeedStacks * multPerStack;
            }
        }
        public bool IsCostExemptActive { get; private set; }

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

        public bool HasActorStatus(int actorId, StatusType status)
        {
            StatusPool pool;
            return statusPoolsByActor.TryGetValue(actorId, out pool) && pool.HasStatus(status);
        }

        public void GrantBlockCharge(float durationSeconds)
        {
            blockExpireTime = Math.Max(blockExpireTime, currentTime + Math.Max(0.1f, durationSeconds));
        }

        public bool TryConsumeBlockCharge()
        {
            float ignored;
            return TryConsumeBlockCharge(out ignored);
        }

        public bool TryConsumeBlockCharge(out float bonusIronwallShield)
        {
            bonusIronwallShield = 0f;
            if (currentTime < blockExpireTime)
            {
                blockExpireTime = -1f;
                // syn_ironwall（铁壁）：格挡成功后额外获得 10 点护盾
                if (synergies.HasSynergy("syn_ironwall"))
                {
                    bonusIronwallShield = 10f;
                }

                return true;
            }

            return false;
        }

        /// <summary>
        /// 获取当前投射物被动强化与两两协同汇总（供 Projectile / AttackBehavior 实时落地，绝不吞效果）。
        /// </summary>
        public ProjectileModifierSnapshot GetProjectileModifiers()
        {
            int pierce = 0;
            int bounce = 0;
            int split = 0;
            bool hasReturn = false;

            if (synergies.HasSynergy("syn_split_pierce"))
            {
                pierce += 1;
            }

            if (synergies.HasSynergy("syn_pierce_return"))
            {
                pierce += 2;
            }

            if (synergies.HasSynergy("syn_boomerang"))
            {
                bounce += 1;
            }

            int projCount = (int)Math.Round(stats.GetFinal(StatType.ProjectileCount));
            // §11.2 冲突：form_beam 不享受投射物数量加成
            if (currentFormId == "form_beam")
            {
                projCount = 1;
            }

            return new ProjectileModifierSnapshot
            {
                ExtraPierce = pierce,
                ExtraBounce = bounce,
                ExtraSplit = split,
                HasReturn = hasReturn,
                SplitNoDamagePenalty = synergies.HasSynergy("syn_split_pierce"),
                BounceBombActive = synergies.HasSynergy("syn_bounce_bomb"),
                ProjectileCount = Math.Max(1, projCount)
            };
        }

        public void ChargeActivesOnRoomCleared()
        {
            activeItems.ChargeOnRoomCleared(IsSetActive("set_active"), 1);
        }

        /// <summary>
        /// 触发指定槽位的主动道具（§9.3 全部 10 个主动道具落地执行 + 广播 OnActiveUse + res_guardian 元素护壁）。
        /// </summary>
        public bool UseActiveSlot(int slotIndex, Vec3 playerPosition, List<CombatCommand> outputCommands)
        {
            ItemDef used;
            if (!activeItems.TryConsumeCharge(slotIndex, IsSetActive("set_active"), out used) || used == null)
            {
                return false;
            }

            BuffEventContext ctx = new BuffEventContext(nextEventId++, 1, GetBaseMaxDepth());
            float atk = stats.GetFinal(StatType.AttackDamage);

            switch (used.Id)
            {
                case "active_nuke":
                    if (worldQuery != null)
                    {
                        float chainMult = Math.Max(1f, elementChain.Chain.Count);
                        float dmg = atk * chainMult * 2.0f;
                        worldQuery.GetAllAliveEnemies(queryBuffer);
                        for (int i = 0; i < queryBuffer.Count; i++)
                        {
                            ActorSnapshot e = queryBuffer[i];
                            outputCommands.Add(new CombatCommand
                            {
                                Kind = CombatCommandKind.DealDamage,
                                SourceActorId = PlayerActorId,
                                TargetActorId = e.ActorId,
                                Position = e.Position,
                                Value = dmg,
                                StringParam = "active_nuke"
                            });
                            ResolveElementChainForTarget(e.ActorId, GetOrCreateStatusPool(e.ActorId), e.Position, ctx, outputCommands, 1.0f, 1.0f);
                        }
                    }
                    break;

                case "active_heal":
                    outputCommands.Add(new CombatCommand
                    {
                        Kind = CombatCommandKind.Heal,
                        SourceActorId = PlayerActorId,
                        TargetActorId = PlayerActorId,
                        Value = stats.GetFinal(StatType.MaxHp) * 0.50f,
                        StringParam = "active_heal"
                    });
                    break;

                case "active_shield":
                    outputCommands.Add(new CombatCommand
                    {
                        Kind = CombatCommandKind.GrantInvulnerability,
                        SourceActorId = PlayerActorId,
                        TargetActorId = PlayerActorId,
                        Duration = 10.0f,
                        StringParam = "active_shield"
                    });
                    break;

                case "active_summon_swarm":
                    for (int i = 0; i < 5; i++)
                    {
                        outputCommands.Add(new CombatCommand
                        {
                            Kind = CombatCommandKind.SpawnFamiliar,
                            SourceActorId = PlayerActorId,
                            Position = playerPosition,
                            Value = 1f,
                            Duration = 10.0f * stats.GetFinal(StatType.FamiliarDuration),
                            StringParam = "main_temp"
                        });
                    }
                    break;

                case "active_element_burst":
                    if (worldQuery != null)
                    {
                        worldQuery.GetAllAliveEnemies(queryBuffer);
                        for (int i = 0; i < queryBuffer.Count; i++)
                        {
                            ActorSnapshot e = queryBuffer[i];
                            ResolveElementChainForTarget(e.ActorId, GetOrCreateStatusPool(e.ActorId), e.Position, ctx, outputCommands, 1.0f, 1.0f);
                        }
                    }
                    break;

                case "active_time_stop":
                    outputCommands.Add(new CombatCommand
                    {
                        Kind = CombatCommandKind.TimeStop,
                        SourceActorId = PlayerActorId,
                        Duration = 3.0f,
                        StringParam = "active_time_stop"
                    });
                    break;

                case "active_teleport":
                    outputCommands.Add(new CombatCommand
                    {
                        Kind = CombatCommandKind.TeleportRandomRoom,
                        SourceActorId = PlayerActorId,
                        StringParam = "active_teleport"
                    });
                    break;

                case "active_reroll":
                    outputCommands.Add(new CombatCommand
                    {
                        Kind = CombatCommandKind.RerollActiveDraw,
                        SourceActorId = PlayerActorId,
                        StringParam = "active_reroll"
                    });
                    break;

                case "active_duplicate":
                    ElementType? tail = elementChain.GetTailElement();
                    if (tail.HasValue)
                    {
                        elementChain.AppendElement(tail.Value);
                    }
                    break;

                case "active_cost_remove":
                    RemoveOneCostRecord();
                    break;
            }

            // res_guardian（元素护壁）：使用主动时对全屏敌人结算 70% 强度元素链
            if (synergies.HasResonance("res_guardian") && worldQuery != null)
            {
                worldQuery.GetAllAliveEnemies(queryBuffer);
                for (int i = 0; i < queryBuffer.Count; i++)
                {
                    ActorSnapshot e = queryBuffer[i];
                    ResolveElementChainForTarget(e.ActorId, GetOrCreateStatusPool(e.ActorId), e.Position, ctx, outputCommands, 1.0f, 0.70f);
                }
            }

            GameEvent activeEvt = new GameEvent
            {
                Kind = GameEventKind.OnActiveUse,
                SourceActorId = PlayerActorId,
                TargetActorId = PlayerActorId,
                Position = playerPosition,
                Tag = used.Id
            };
            BroadcastInContext(activeEvt, ctx, outputCommands);
            return true;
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

            // 每次获得条目后自动重评 10 条以撒协同 + 10 条双生共鸣（上限 2）
            synergies.Evaluate(assembly, elementChain, tagCounts, activeItems.Slots.Count, rng);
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

            // 3. 角色每秒回复 & cost_heal_tick（血祭每秒扣 0.5% 最大生命，cost_exempt 减半）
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

            if (costHealTickActive)
            {
                float drainRate = IsCostExemptActive ? 0.0025f : 0.005f;
                outputCommands.Add(new CombatCommand
                {
                    Kind = CombatCommandKind.DealDamage,
                    SourceActorId = PlayerActorId,
                    TargetActorId = PlayerActorId,
                    Value = stats.GetFinal(StatType.MaxHp) * drainRate * deltaTime,
                    StringParam = "cost_heal_tick"
                });
            }

            // 4. cost_random_disable（每 15 秒随机禁用一个组合 3 秒）
            if (costRandomDisableActive)
            {
                if (tempDisabledCombo != null && currentTime >= tempDisableEndAt)
                {
                    tempDisabledCombo.Enabled = true;
                    tempDisabledCombo = null;
                }

                if (currentTime >= nextRandomDisableAt && assembly.Combos.Count > 0)
                {
                    nextRandomDisableAt = currentTime + 15f;
                    ComboInstance picked = assembly.Combos[rng.Next(assembly.Combos.Count)];
                    if (picked.Enabled)
                    {
                        picked.Enabled = false;
                        tempDisabledCombo = picked;
                        tempDisableEndAt = currentTime + (IsCostExemptActive ? 1.5f : 3.0f);
                    }
                }
            }

            // 5. stat_randomize（#152：每 10 秒随机交换两项属性的 buff 加区数值）
            if (statRandomizeActive && currentTime >= nextStatRandomizeAt)
            {
                nextStatRandomizeAt = currentTime + 10f;
                stats.SwapTwoAdditiveBonuses(rng);
            }
        }

        public void ProcessEvent(GameEvent gameEvent, List<CombatCommand> outputCommands)
        {
            if (outputCommands == null)
            {
                return;
            }

            // 清理已死亡敌人的状态池（reverse_inherit 复制状态给最近主跟班）
            if (gameEvent.Kind == GameEventKind.OnKill && gameEvent.TargetActorId > 0)
            {
                if (reverseInheritActive && worldQuery != null)
                {
                    StatusPool deadPool;
                    if (statusPoolsByActor.TryGetValue(gameEvent.TargetActorId, out deadPool) && deadPool.ActiveCount > 0)
                    {
                        worldQuery.GetAllAliveFamiliars(false, queryBuffer);
                        if (queryBuffer.Count > 0)
                        {
                            deadPool.CopyActiveTo(GetOrCreateStatusPool(queryBuffer[0].ActorId));
                        }
                    }
                }

                ClearActorStatusPool(gameEvent.TargetActorId);
            }

            // 同一击 on_hit → on_crit 共用上下文（§2.2）
            if (gameEvent.Kind == GameEventKind.OnCrit
                && lastTopHitContext != null
                && Math.Abs(currentTime - lastTopHitContextTime) < 0.0001f
                && gameEvent.TargetActorId == lastTopHitTargetId)
            {
                ApplyCritResonanceHooks(gameEvent, lastTopHitContext, outputCommands);
                BroadcastInContext(gameEvent, lastTopHitContext, outputCommands);
                return;
            }

            BuffEventContext ctx = new BuffEventContext(nextEventId++, 1, GetBaseMaxDepth());

            if (gameEvent.Kind == GameEventKind.OnHit)
            {
                bool isFamiliarHit = gameEvent.Tag == "familiar_hit";

                if (!isFamiliarHit)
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

                    ApplyOnHitPassiveAndSynergyHooks(gameEvent, ctx, outputCommands);

                    lastTopHitContext = ctx;
                    lastTopHitContextTime = currentTime;
                    lastTopHitTargetId = gameEvent.TargetActorId;
                }
                else
                {
                    ApplyFamiliarHitHooks(gameEvent, ctx, outputCommands);
                    if (!familiarTriggerCopyActive)
                    {
                        return;
                    }
                }
            }
            else if (gameEvent.Kind == GameEventKind.OnCrit)
            {
                ApplyCritResonanceHooks(gameEvent, ctx, outputCommands);
            }
            else if (gameEvent.Kind == GameEventKind.OnHurt)
            {
                ApplyOnHurtPassiveAndResonanceHooks(gameEvent, outputCommands);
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
            float powerScale,
            int extraChainDepth = 0)
        {
            if (targetActorId <= 0)
            {
                return;
            }

            StatusPool pool = GetOrCreateStatusPool(targetActorId);
            ApplySingleElementStatus(pool, element, durationMult, powerScale, outputCommands, targetActorId);

            ResolveElementChainForTarget(targetActorId, pool, position, parentCtx, outputCommands, durationMult, powerScale, extraChainDepth);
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
            float powerScale,
            int extraChainDepth = 0)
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

            // §10.3 状态池易伤/标记对元素反应增伤
            float statusElementAmp = 1.0f;
            if (pool != null)
            {
                if (pool.HasStatus(StatusType.Mark)) statusElementAmp += 0.15f;
                if (pool.HasStatus(StatusType.Vulnerable)) statusElementAmp += 0.20f;
            }

            int nextMaxDepth = Math.Min(
                BuffEventContext.HardMaxDepth,
                Math.Max(parentCtx.MaxDepth, BuffEventContext.DefaultMaxDepth + extraChainDepth + GlobalChainDepthBonus));

            for (int i = 0; i < res.Steps.Count; i++)
            {
                ElementReactionStepResult step = res.Steps[i];
                float reactionDamage = atk * 0.35f * step.FinalMultiplier * elDmg * setElMult * statusElementAmp * powerScale;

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

                // 若该反应施加冻结状态，真正下发 ApplyStun 冻住敌人
                if (step.Reaction.AppliedStatus == StatusType.Freeze)
                {
                    float freezeDur = step.Reaction.AppliedDuration * (IsSetActive("set_ice") ? 1.50f : 1.0f);
                    outputCommands.Add(new CombatCommand
                    {
                        Kind = CombatCommandKind.ApplyStun,
                        SourceActorId = PlayerActorId,
                        TargetActorId = targetActorId,
                        Duration = freezeDur,
                        StringParam = "freeze"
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
                BroadcastSubEvent(comboEvt, parentCtx.Depth + 1, nextMaxDepth, outputCommands);
            }

            // §10.5 元素风暴（火+冰+毒+电）：每上下文额外触发一次全屏元素爆发
            if (res.TriggeredElementStorm && !parentCtx.TriggeredComboIds.Contains("__element_storm__"))
            {
                parentCtx.TriggeredComboIds.Add("__element_storm__");
                outputCommands.Add(new CombatCommand
                {
                    Kind = CombatCommandKind.SpawnAoeExplosion,
                    SourceActorId = PlayerActorId,
                    Position = position,
                    Value = atk * 1.4f * elDmg * setElMult * powerScale,
                    Radius = 12f,
                    StringParam = "terminal_element_storm"
                });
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

                if (OnFormChanged != null)
                {
                    OnFormChanged(currentFormId);
                }
                return;
            }

            // 3. 套装件（set_*）
            if (item.Id.StartsWith("set_", StringComparison.Ordinal))
            {
                activeSets.Add(item.Id);
                switch (item.Id)
                {
                    case "set_poison":
                        elementChain.SetPoisonActive = true;
                        break;
                    case "set_shock":
                        elementChain.SetShockActive = true;
                        break;
                    case "set_projectile":
                        stats.AddAdditive(StatType.ProjectileCount, 1f);
                        stats.AddMultiplicative(StatType.ProjectileSpeed, 0.30f);
                        break;
                    case "set_familiar":
                        hasFamiliarSource = true;
                        stats.AddAdditive(StatType.FamiliarMaxCount, 1f);
                        stats.AddAdditive(StatType.FamiliarStatInherit, 0.25f);
                        if (OnPermanentFamiliarGained != null) OnPermanentFamiliarGained();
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
                activeItems.Equip(item);
                activeItemCount = activeItems.Slots.Count;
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
                    if (OnPermanentFamiliarGained != null) OnPermanentFamiliarGained();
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
                case "familiar_element_copy": familiarElementCopyActive = true; break;
                case "familiar_element_echo": familiarElementEchoActive = true; break;
                case "familiar_trigger_copy": familiarTriggerCopyActive = true; break;

                // 配对修饰器与特殊条件/元效果
                case "explosive_mod":
                case "chain_mod":
                case "melt_mod":
                case "conduct_mod":
                    elementChain.SetPairedModifierOwned(item.Id, true);
                    break;
                case "element_overload":
                    elementOverloadActive = true;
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
                case "reverse_inherit":
                    reverseInheritActive = true;
                    break;
                case "rule_reverse":
                    ruleReverseActive = true;
                    break;
                case "time_dilation":
                    timeDilationActive = true;
                    elementChain.DurationMultiplier *= 1.5f;
                    break;
                case "cost_exempt":
                    IsCostExemptActive = true;
                    stats.SetCostExempt(true);
                    break;
                case "stat_convert":
                    stats.SetStatConvert(true);
                    break;
                case "stat_randomize":
                    statRandomizeActive = true;
                    break;
                case "active_slot_up":
                    activeItems.ExpandSlotLimit();
                    break;

                // 代价类（全部 8 条，收益走加区，代价走减区）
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
                case "cost_slot_down":
                    costItemCount++;
                    stats.AddMultiplicative(StatType.AttackDamage, -0.10f);
                    stats.AddMultiplicative(StatType.MaxHp, -0.10f);
                    break;
                case "cost_summon_down":
                    costItemCount++;
                    stats.AddAdditive(StatType.FamiliarStatInherit, 0.25f);
                    stats.AddAdditive(StatType.FamiliarMaxCount, -1f);
                    break;
                case "cost_heal_tick":
                    costItemCount++;
                    stats.AddAdditive(StatType.ElementPower, 0.30f);
                    costHealTickActive = true;
                    break;
                case "cost_enemy_speed":
                    costItemCount++;
                    stats.AddAdditive(StatType.AttackDamage, 0.35f);
                    costEnemySpeedStacks++;
                    break;
                case "cost_random_disable":
                    costItemCount++;
                    stats.AddAdditive(StatType.AttackDamage, 0.35f);
                    costRandomDisableActive = true;
                    break;
            }
        }

        private void HandleResonanceActivated(ResonanceDef res)
        {
            switch (res.Id)
            {
                case "res_melt": elementChain.ResMeltActive = true; break;
                case "res_burn": elementChain.ResBurnActive = true; break;
                case "res_shock": elementChain.ResShockActive = true; break;
                case "res_crit": stats.AddAdditive(StatType.CritDamage, 0.15f); break;
                case "res_overcharge": overchargeResonanceActive = true; break;
            }

            if (OnResonanceActivated != null)
            {
                OnResonanceActivated(res);
            }
        }

        private void HandleSynergyActivated(SynergyDef syn)
        {
            if (syn.Id == "syn_boomerang")
            {
                stats.AddAdditive(StatType.AttackDamage, 0.15f);
            }
            else if (syn.Id == "syn_pierce_return")
            {
                stats.AddAdditive(StatType.AttackDamage, 0.20f);
            }

            if (OnSynergyActivated != null)
            {
                OnSynergyActivated(syn);
            }
        }

        private void ApplyOnHitPassiveAndSynergyHooks(GameEvent hitEvent, BuffEventContext ctx, List<CombatCommand> outputCommands)
        {
            // 状态池易伤/破甲/熔甲与 set_ice 碎冰增伤（§10.3 & §11.1）
            if (hitEvent.TargetActorId > 0 && hitEvent.Damage > 0f)
            {
                StatusPool targetPool;
                if (statusPoolsByActor.TryGetValue(hitEvent.TargetActorId, out targetPool) && targetPool.ActiveCount > 0)
                {
                    float extraAmp = 0f;
                    if (targetPool.HasStatus(StatusType.Vulnerable)) extraAmp += 0.20f;
                    if (targetPool.HasStatus(StatusType.MeltArmor)) extraAmp += 0.30f;
                    else if (targetPool.HasStatus(StatusType.ArmorBreak)) extraAmp += 0.15f;
                    if (IsSetActive("set_ice") && targetPool.HasStatus(StatusType.Freeze)) extraAmp += 0.50f;

                    if (extraAmp > 0f)
                    {
                        outputCommands.Add(new CombatCommand
                        {
                            Kind = CombatCommandKind.DealDamage,
                            SourceActorId = PlayerActorId,
                            TargetActorId = hitEvent.TargetActorId,
                            Position = hitEvent.Position,
                            Value = hitEvent.Damage * extraAmp,
                            StringParam = "status_debuff_amp"
                        });
                    }
                }
            }

            // 吸血（life_steal_up）
            float lifeSteal = stats.GetFinal(StatType.LifeSteal);
            if (lifeSteal > 0f && hitEvent.Damage > 0f)
            {
                outputCommands.Add(new CombatCommand
                {
                    Kind = CombatCommandKind.Heal,
                    SourceActorId = PlayerActorId,
                    TargetActorId = PlayerActorId,
                    Value = hitEvent.Damage * lifeSteal,
                    StringParam = "life_steal"
                });
            }

            // 处决（execute_up）
            float execThreshold = stats.GetFinal(StatType.ExecuteThreshold);
            if (execThreshold > 0f && hitEvent.TargetActorId > 0 && worldQuery != null)
            {
                ActorSnapshot targetSnap;
                if (worldQuery.TryGetActorSnapshot(hitEvent.TargetActorId, out targetSnap)
                    && targetSnap.IsAlive && targetSnap.MaxHp > 0f
                    && (targetSnap.CurrentHp / targetSnap.MaxHp) <= execThreshold)
                {
                    outputCommands.Add(new CombatCommand
                    {
                        Kind = CombatCommandKind.DealDamage,
                        SourceActorId = PlayerActorId,
                        TargetActorId = hitEvent.TargetActorId,
                        Value = targetSnap.CurrentHp + 999f,
                        StringParam = "execute"
                    });
                }
            }

            // res_barrage（弹幕炼金）：投射物命中附加链末端元素（80% 强度）
            if (hitEvent.ProjectileId > 0 && hitEvent.TargetActorId > 0 && synergies.HasResonance("res_barrage"))
            {
                ElementType? tail = elementChain.GetTailElement();
                if (tail.HasValue)
                {
                    ApplyElementAndResolveChain(hitEvent.TargetActorId, tail.Value, hitEvent.Position, ctx, outputCommands, 1.0f, 0.80f);
                }
            }

            // syn_cluster（集束炸弹）：投射物命中额外爆炸（半径 1.8m，35% 伤害）
            if (hitEvent.ProjectileId > 0 && synergies.HasSynergy("syn_cluster"))
            {
                outputCommands.Add(new CombatCommand
                {
                    Kind = CombatCommandKind.SpawnAoeExplosion,
                    SourceActorId = PlayerActorId,
                    Position = hitEvent.Position,
                    Value = Math.Max(1f, hitEvent.Damage * 0.35f),
                    Radius = 1.8f,
                    StringParam = "syn_cluster"
                });
            }

            // element_overload（#134）：敌人身上状态 ≥4 时触发全屏元素爆发（3s CD）
            if (elementOverloadActive && hitEvent.TargetActorId > 0 && currentTime >= nextElementOverloadReadyAt)
            {
                StatusPool sp;
                if (statusPoolsByActor.TryGetValue(hitEvent.TargetActorId, out sp) && sp.ActiveCount >= 4)
                {
                    nextElementOverloadReadyAt = currentTime + 3.0f;
                    outputCommands.Add(new CombatCommand
                    {
                        Kind = CombatCommandKind.SpawnAoeExplosion,
                        SourceActorId = PlayerActorId,
                        Position = hitEvent.Position,
                        Value = stats.GetFinal(StatType.AttackDamage) * 1.6f * stats.GetFinal(StatType.ElementDamage),
                        Radius = 12f,
                        StringParam = "element_overload"
                    });
                }
            }
        }

        private void ApplyFamiliarHitHooks(GameEvent hitEvent, BuffEventContext ctx, List<CombatCommand> outputCommands)
        {
            // syn_bomb_familiar（自爆跟班）：跟班/微型体命中爆炸（半径 1.8m，50% 伤害）
            if (synergies.HasSynergy("syn_bomb_familiar"))
            {
                outputCommands.Add(new CombatCommand
                {
                    Kind = CombatCommandKind.SpawnAoeExplosion,
                    SourceActorId = PlayerActorId,
                    Position = hitEvent.Position,
                    Value = Math.Max(1f, hitEvent.Damage * 0.50f),
                    Radius = 1.8f,
                    StringParam = "syn_bomb_familiar"
                });
            }

            // res_familiar（跟班齐射）或 familiar_element_copy：附加链末端元素
            if (hitEvent.TargetActorId > 0 && (synergies.HasResonance("res_familiar") || familiarElementCopyActive))
            {
                ElementType? tail = elementChain.GetTailElement();
                if (tail.HasValue)
                {
                    float elInherit = stats.GetFinal(StatType.FamiliarElementInherit);
                    ApplyElementAndResolveChain(hitEvent.TargetActorId, tail.Value, hitEvent.Position, ctx, outputCommands, 1.0f, 0.80f * elInherit);
                }
            }

            // familiar_element_echo（#70）：20% 概率结算当前元素链
            if (familiarElementEchoActive && hitEvent.TargetActorId > 0 && rng.NextDouble() < 0.20)
            {
                float elInherit = stats.GetFinal(StatType.FamiliarElementInherit);
                ResolveElementChainForTarget(hitEvent.TargetActorId, GetOrCreateStatusPool(hitEvent.TargetActorId), hitEvent.Position, ctx, outputCommands, 1.0f, elInherit);
            }
        }

        private void ApplyCritResonanceHooks(GameEvent critEvent, BuffEventContext ctx, List<CombatCommand> outputCommands)
        {
            // res_crit（暴击弹幕）：暴击时额外发射 2 发追踪子弹（60% 攻击力）
            if (synergies.HasResonance("res_crit"))
            {
                outputCommands.Add(new CombatCommand
                {
                    Kind = CombatCommandKind.SpawnHomingBolts,
                    SourceActorId = PlayerActorId,
                    Position = critEvent.Position,
                    Value = stats.GetFinal(StatType.AttackDamage) * 0.60f,
                    Radius = 2f, // 2 发追踪弹
                    StringParam = "res_crit"
                });
            }

            // res_crit_element（元素暴击）：暴击时追加一次 70% 强度元素链结算
            if (synergies.HasResonance("res_crit_element") && critEvent.TargetActorId > 0)
            {
                ResolveElementChainForTarget(critEvent.TargetActorId, GetOrCreateStatusPool(critEvent.TargetActorId), critEvent.Position, ctx, outputCommands, 1.0f, 0.70f);
            }
        }

        private void ApplyOnHurtPassiveAndResonanceHooks(GameEvent hurtEvent, List<CombatCommand> outputCommands)
        {
            float atk = stats.GetFinal(StatType.AttackDamage);
            float thornsMult = stats.GetFinal(StatType.ThornsDamage);

            // res_thorns（荆棘壁垒）：受击时对 3.5m 内敌人造成 1.5× 攻击力爆炸伤害
            if (synergies.HasResonance("res_thorns"))
            {
                outputCommands.Add(new CombatCommand
                {
                    Kind = CombatCommandKind.SpawnAoeExplosion,
                    SourceActorId = PlayerActorId,
                    Position = hurtEvent.Position,
                    Value = atk * 1.5f * thornsMult,
                    Radius = 3.5f,
                    StringParam = "res_thorns"
                });
            }
            else if (thornsMult > 1.01f && hurtEvent.SourceActorId > 0 && hurtEvent.SourceActorId != PlayerActorId)
            {
                outputCommands.Add(new CombatCommand
                {
                    Kind = CombatCommandKind.DealDamage,
                    SourceActorId = PlayerActorId,
                    TargetActorId = hurtEvent.SourceActorId,
                    Value = atk * 0.4f * thornsMult,
                    StringParam = "thorns"
                });
            }
        }

        private void RemoveOneCostRecord()
        {
            for (int i = ownedRecords.Count - 1; i >= 0; i--)
            {
                if (ownedRecords[i].Def != null && ownedRecords[i].Def.Id.StartsWith("cost_", StringComparison.Ordinal))
                {
                    ownedRecords.RemoveAt(i);
                    costItemCount = Math.Max(0, costItemCount - 1);
                    if (costItemCount == 0)
                    {
                        costHealTickActive = false;
                        costEnemySpeedStacks = 0;
                        costRandomDisableActive = false;
                    }
                    return;
                }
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
