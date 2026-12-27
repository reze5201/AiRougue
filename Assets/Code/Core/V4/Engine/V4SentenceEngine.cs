using System;
using System.Collections.Generic;
using AiRougue.Core.Combat;
using AiRougue.Core.V4.Data;

namespace AiRougue.Core.V4.Engine
{
    /// <summary>
    /// 零 GC 战斗事件载荷（覆盖攻击/移动/受伤/击杀/任意单位死亡/主动技能/暴击/掉血与链深度）。
    /// </summary>
    public struct V4CombatEvent
    {
        public V4TriggerEventKind Kind;
        public float Timestamp;
        public int SourceActorId;
        public int TargetActorId;
        public V4ActorTeam SubjectTeam;
        public Vec3 OriginPosition;
        public Vec3 TargetPosition;
        public V4Element TargetBiomeElement;
        public V4Element TargetPreStatusElement;
        public float Value;
        public int HitTargetCount;
        public bool IsSelfInflictedOrDot;
        public int ChainDepth;
        public string ForcedCarrierId; // 由 L_CHAIN_LINK 指定触发的联动载体
    }

    public sealed class V4PlayerRuntimeState
    {
        public int PlayerActorId = 1;
        public Vec3 Position;
        public Vec3 MoveDirection = new Vec3(0f, 0f, 1f);
        public float MaxHp = 120f;
        public float CurrentHp = 120f;
        public float MaxStamina = 100f;
        public float CurrentStamina = 100f;
        public float MaxMana = 100f;
        public float CurrentMana = 100f;
        public float MaxShield = 100f;
        public float CurrentShield;
        public int Gold;
        public float LocalAdditiveBonus; // 武器强化等局部加算（不与独立乘区混乘）
        public float DynamicDamageBonus; // 秘宝动态增伤（如铜铸镇纸站定 / 留白批注尺空槽），由运行时每帧同步
        public int ComboCount;
        public bool CastFlowActive;
        public bool HasOathSealRelic;
    }

    public enum V4CommandKind
    {
        SpawnProjectile = 0,
        SpawnSplitVolley = 1,
        SpawnSummon = 2,
        OverflowSoulShockwave = 3,
        RollWithInvuln = 4,
        BlinkDisplacement = 5,
        AoeControlDamage = 6,
        AoeNovaDamage = 7,
        DetonateSummons = 8,
        ApplySelfDebuff = 9,
        ConsumeHpPercent = 10,
        ConsumeStamina = 11,
        GrantShieldAndStamina = 12,
        LifestealSlash = 13,
        SacrificeOneSummon = 14,
        SpawnDecoyClone = 15,
        SpawnGoldRain = 16,
        SpawnChainSaw = 17,
        ApplyEchoMark = 18,
        ActivateMirrorWard = 19
    }

    public struct V4ExecutionCommand
    {
        public V4CommandKind Kind;
        public string CarrierInstanceId;
        public string EffectId;
        public int EffectSlotIndex;
        public Vec3 Position;
        public Vec3 Direction;
        public int TargetActorId;
        public float PrimaryValue;      // 伤害/位移距离/召唤数量/扣血量
        public float SecondaryValue;    // 持续时间/范围半径/分裂数
        public V4Element Element;
        public bool InvulnGranted;      // 仅对 RollWithInvuln 有效：false 表示被无敌双锁拦截，只保留翻滚位移
        public bool CanTriggerDeathEvent; // 溢出灵魂震荡为 false，防死循环
        public float MinionLifetime;
        public int DeferredSummonCount; // 单帧 4 个限流后的延后生成数（下一帧队列消费，上限积压 8 个）
        public V4CostType DebuffCostType;
        public bool ProjHoming;
        public bool ProjRing8;
        public float VampLeechRatio;
        public bool OverclockCrit;
    }

    public sealed class V4TraceRecord
    {
        public float Timestamp;
        public string CarrierId;
        public string CarrierName;
        public string Summary;
        public int ChainDepth;
    }

    /// <summary>
    /// V4 核心“五类栏位造句”引擎（纯 C#，零 Unity 依赖）：
    /// 管理 1 武器 + 3 核心技能载体、12 格背包、清洗液解绑、法则编译、全链路溯源与 5 项硬上限安全阀。
    /// </summary>
    public sealed class V4SentenceEngine
    {
        public const int MaxWeaponCarriers = 1;
        public const int MaxCoreSkillCarriers = 3;
        private const int MaxTraceLogs = 128;

        private readonly V4ConfigDatabase db;
        private readonly V4Inventory inventory;
        private readonly V4SafetyGuard safetyGuard;
        private readonly V4LevelingSystem leveling;
        private readonly List<V4CarrierInstance> carriers = new List<V4CarrierInstance>(4);
        private readonly List<V4TraceRecord> traceLogs = new List<V4TraceRecord>(MaxTraceLogs);
        private static readonly V4Element[] RotatingElementCycle =
        {
            V4Element.Wind, V4Element.Fire, V4Element.Poison, V4Element.Earth, V4Element.Lightning, V4Element.Ice
        };

        private readonly Dictionary<string, int> reloadCounts = new Dictionary<string, int>(8, StringComparer.Ordinal);
        private int rotatingElemIndex;
        private bool oathSealRelicActive;
        private int nextRuntimeId = 1;

        public V4ConfigDatabase Database { get { return db; } }
        public V4Inventory Inventory { get { return inventory; } }
        public V4SafetyGuard SafetyGuard { get { return safetyGuard; } }
        public V4LevelingSystem Leveling { get { return leveling; } }
        public IReadOnlyList<V4CarrierInstance> Carriers { get { return carriers; } }
        public IReadOnlyList<V4TraceRecord> TraceLogs { get { return traceLogs; } }

        public V4SentenceEngine(V4ConfigDatabase configDb, int bagCapacity = V4Inventory.DefaultMaxSlots)
        {
            if (configDb == null)
            {
                throw new ArgumentNullException("configDb");
            }

            db = configDb;
            inventory = new V4Inventory(bagCapacity);
            safetyGuard = new V4SafetyGuard();
            leveling = new V4LevelingSystem(1);
        }

        public V4CarrierInstance EquipCarrier(string carrierDefId, out string error)
        {
            error = null;
            V4CarrierDef def;
            if (!db.TryGetCarrier(carrierDefId, out def))
            {
                error = "未找到载体配置: " + carrierDefId;
                return null;
            }

            int weaponCount = 0;
            int coreCount = 0;
            for (int i = 0; i < carriers.Count; i++)
            {
                if (carriers[i].Def.CarrierType == V4CarrierType.Weapon) weaponCount++;
                else coreCount++;
            }

            if (def.CarrierType == V4CarrierType.Weapon && weaponCount >= MaxWeaponCarriers)
            {
                error = "最多同时装备 1 把武器";
                return null;
            }

            if (def.CarrierType == V4CarrierType.CoreSkill && coreCount >= MaxCoreSkillCarriers)
            {
                error = "最多同时装备 3 个核心技能/被动";
                return null;
            }

            V4CarrierInstance inst = new V4CarrierInstance("c_" + (nextRuntimeId++) + "_" + def.Id, def);
            carriers.Add(inst);
            V4CarrierCompiler.Compile(inst, oathSealRelicActive);
            return inst;
        }

        public V4CarrierInstance FindCarrier(string carrierInstanceId)
        {
            for (int i = 0; i < carriers.Count; i++)
            {
                if (string.Equals(carriers[i].InstanceId, carrierInstanceId, StringComparison.Ordinal))
                {
                    return carriers[i];
                }
            }
            return null;
        }

        /// <summary>
        /// 从背包将单字词条、绑定词组或法则装入目标载体，装入后立即重编译。
        /// </summary>
        public bool TryEquipFromBag(string bagEntryId, string carrierInstanceId, out string error)
        {
            error = null;
            V4BagEntry entry = inventory.FindEntry(bagEntryId);
            if (entry == null)
            {
                error = "背包中不存在该条目";
                return false;
            }

            V4CarrierInstance carrier = FindCarrier(carrierInstanceId);
            if (carrier == null)
            {
                error = "目标载体不存在";
                return false;
            }

            if (entry.Kind == V4BagEntryKind.SingleAffix)
            {
                V4EquippedAffix eq = new V4EquippedAffix
                {
                    RuntimeId = "eq_" + (nextRuntimeId++),
                    Def = entry.SingleAffix,
                    OriginTrace = entry.OriginTrace
                };
                if (!carrier.TryEquipSingleAffix(eq, out error))
                {
                    return false;
                }

                inventory.RemoveEntry(bagEntryId);
                V4CarrierCompiler.Compile(carrier, oathSealRelicActive);
                RecordTrace(0f, carrier, "装备单字[" + eq.Def.Name + "] 来源:" + eq.OriginTrace, 0);
                return true;
            }

            if (entry.Kind == V4BagEntryKind.BoundPhrase)
            {
                string groupId = "grp_" + (nextRuntimeId++);
                List<V4EquippedAffix> eqList = new List<V4EquippedAffix>(entry.BoundAffixes.Count);
                for (int i = 0; i < entry.BoundAffixes.Count; i++)
                {
                    eqList.Add(new V4EquippedAffix
                    {
                        RuntimeId = "eq_" + (nextRuntimeId++),
                        Def = entry.BoundAffixes[i],
                        BoundGroupId = groupId,
                        SourcePhraseId = entry.BoundPhraseDef != null ? entry.BoundPhraseDef.Id : string.Empty,
                        OriginTrace = entry.OriginTrace
                    });
                }

                if (!carrier.TryEquipBoundPhrase(eqList, out error))
                {
                    return false;
                }

                inventory.RemoveEntry(bagEntryId);
                V4CarrierCompiler.Compile(carrier, oathSealRelicActive);
                RecordTrace(0f, carrier, "整体装备绑定词组[" + entry.DisplayName + "] 来源:" + entry.OriginTrace, 0);
                return true;
            }

            if (entry.Kind == V4BagEntryKind.Law)
            {
                V4EquippedLaw eqLaw = new V4EquippedLaw
                {
                    RuntimeId = "eqlaw_" + (nextRuntimeId++),
                    Def = entry.Law,
                    OriginTrace = entry.OriginTrace
                };
                if (!carrier.TryEquipLaw(eqLaw, out error))
                {
                    return false;
                }

                inventory.RemoveEntry(bagEntryId);
                V4CarrierCompiler.Compile(carrier, oathSealRelicActive);
                RecordTrace(0f, carrier, "装配法则[" + eqLaw.Def.Name + "] (" + eqLaw.Def.PatchTarget + "→" + eqLaw.Def.ToValue + ")", 0);
                return true;
            }

            error = "清洗液不能直接装备到载体栏位";
            return false;
        }

        /// <summary>
        /// 原子化卸下载体上的整个绑定词组回背包（校验背包空格是否足够）。
        /// </summary>
        public bool TryUnequipBoundGroupToBag(string carrierInstanceId, string boundGroupId, out string error)
        {
            error = null;
            V4CarrierInstance carrier = FindCarrier(carrierInstanceId);
            if (carrier == null || string.IsNullOrEmpty(boundGroupId))
            {
                error = "载体或绑定组 ID 无效";
                return false;
            }

            int groupCount = CountBoundGroupOnCarrier(carrier, boundGroupId);
            if (groupCount < 2)
            {
                error = "载体上未找到该绑定词组";
                return false;
            }

            if (inventory.FreeSlots < groupCount)
            {
                error = "背包剩余格数不足，需要 " + groupCount + " 格";
                return false;
            }

            List<V4EquippedAffix> removed = carrier.RemoveBoundGroup(boundGroupId);
            V4BoundPhraseDef phraseDef = null;
            if (removed.Count > 0 && !string.IsNullOrEmpty(removed[0].SourcePhraseId))
            {
                db.TryGetBoundPhrase(removed[0].SourcePhraseId, out phraseDef);
            }

            List<V4AffixDef> defs = new List<V4AffixDef>(removed.Count);
            for (int i = 0; i < removed.Count; i++) defs.Add(removed[i].Def);

            V4BagEntry added;
            inventory.TryAddExistingBoundGroup(phraseDef, defs, removed[0].OriginTrace, out added);
            V4CarrierCompiler.Compile(carrier, oathSealRelicActive);
            return true;
        }

        /// <summary>
        /// 卸下单个非绑定词条回背包并立即重编译。
        /// </summary>
        public bool TryUnequipSingleAffixToBag(string carrierInstanceId, V4SlotCategory category, string runtimeId, out string error)
        {
            error = null;
            V4CarrierInstance carrier = FindCarrier(carrierInstanceId);
            if (carrier == null || string.IsNullOrEmpty(runtimeId))
            {
                error = "载体或词条 ID 无效";
                return false;
            }

            List<V4EquippedAffix> list = GetCategoryList(carrier, category);
            if (list == null)
            {
                error = "不支持的栏位类型";
                return false;
            }

            int idx = -1;
            for (int i = 0; i < list.Count; i++)
            {
                if (string.Equals(list[i].RuntimeId, runtimeId, StringComparison.Ordinal))
                {
                    idx = i;
                    break;
                }
            }

            if (idx < 0)
            {
                error = "载体上未找到该词条";
                return false;
            }

            V4EquippedAffix target = list[idx];
            if (!string.IsNullOrEmpty(target.BoundGroupId))
            {
                error = "强绑定词组请使用【整组卸下】";
                return false;
            }

            if (inventory.FreeSlots < 1)
            {
                error = "背包已满(12/12)，无法卸下";
                return false;
            }

            list.RemoveAt(idx);
            V4BagEntry added;
            inventory.TryAddSingleAffix(target.Def, target.OriginTrace, out added);
            V4CarrierCompiler.Compile(carrier, oathSealRelicActive);
            return true;
        }

        /// <summary>
        /// 卸下单个自定义法则回背包并立即重编译。
        /// </summary>
        public bool TryUnequipLawToBag(string carrierInstanceId, string lawRuntimeId, out string error)
        {
            error = null;
            V4CarrierInstance carrier = FindCarrier(carrierInstanceId);
            if (carrier == null || string.IsNullOrEmpty(lawRuntimeId))
            {
                error = "载体或法则 ID 无效";
                return false;
            }

            int idx = -1;
            for (int i = 0; i < carrier.Laws.Count; i++)
            {
                if (string.Equals(carrier.Laws[i].RuntimeId, lawRuntimeId, StringComparison.Ordinal))
                {
                    idx = i;
                    break;
                }
            }

            if (idx < 0)
            {
                error = "载体上未找到该法则";
                return false;
            }

            if (inventory.FreeSlots < 1)
            {
                error = "背包已满(12/12)，无法卸下法则";
                return false;
            }

            V4EquippedLaw removed = carrier.Laws[idx];
            carrier.Laws.RemoveAt(idx);
            V4BagEntry added;
            inventory.TryAddLaw(removed.Def, removed.OriginTrace, out added);
            V4CarrierCompiler.Compile(carrier, oathSealRelicActive);
            return true;
        }

        /// <summary>
        /// 更换载体蓝图（武器换武器 / 核心技能换核心技能），超出新载体槽位的单字自动安全退回背包。
        /// </summary>
        public bool TryReplaceCarrierBlueprint(string carrierInstanceId, string newCarrierDefId, out string error)
        {
            error = null;
            V4CarrierInstance carrier = FindCarrier(carrierInstanceId);
            V4CarrierDef newDef;
            if (carrier == null || !db.TryGetCarrier(newCarrierDefId, out newDef))
            {
                error = "载体或目标图纸不存在";
                return false;
            }

            if (carrier.Def.CarrierType != newDef.CarrierType)
            {
                error = "武器与核心技能载体不可混换";
                return false;
            }

            // 1. 预先统计需要退回的完整绑定词组、超槽单字与超槽法则，并校验背包空格（防吞词条/拆裂绑定组）
            HashSet<string> excessBoundGroups = new HashSet<string>(StringComparer.Ordinal);
            CollectExcessBoundGroups(carrier.Triggers, newDef.TriggerSlots, excessBoundGroups);
            CollectExcessBoundGroups(carrier.Effects, newDef.EffectSlots, excessBoundGroups);
            CollectExcessBoundGroups(carrier.Multipliers, newDef.MultiplierSlots, excessBoundGroups);
            CollectExcessBoundGroups(carrier.Costs, newDef.CostSlots, excessBoundGroups);

            int neededBagSlots = 0;
            foreach (string gid in excessBoundGroups)
            {
                neededBagSlots += CountBoundGroupOnCarrier(carrier, gid);
            }
            neededBagSlots += CountRemainingExcessSingleAffixes(carrier.Triggers, newDef.TriggerSlots, excessBoundGroups);
            neededBagSlots += CountRemainingExcessSingleAffixes(carrier.Effects, newDef.EffectSlots, excessBoundGroups);
            neededBagSlots += CountRemainingExcessSingleAffixes(carrier.Multipliers, newDef.MultiplierSlots, excessBoundGroups);
            neededBagSlots += CountRemainingExcessSingleAffixes(carrier.Costs, newDef.CostSlots, excessBoundGroups);
            neededBagSlots += Math.Max(0, carrier.Laws.Count - newDef.LawSlots);

            if (inventory.FreeSlots < neededBagSlots)
            {
                error = "背包剩余格数不足，更换图纸需要 " + neededBagSlots + " 格，请先清理背包";
                return false;
            }

            // 2. 先整组退回受影响的绑定词组，再退回剩余超槽单字与法则
            foreach (string gid in excessBoundGroups)
            {
                string groupErr;
                if (!TryUnequipBoundGroupToBag(carrier.InstanceId, gid, out groupErr))
                {
                    List<V4EquippedAffix> stray = carrier.RemoveBoundGroup(gid);
                    for (int s = 0; s < stray.Count; s++)
                    {
                        V4BagEntry ignored;
                        inventory.TryAddSingleAffix(stray[s].Def, stray[s].OriginTrace, out ignored);
                    }
                }
            }

            ReturnExcessAffixes(carrier.Triggers, newDef.TriggerSlots);
            ReturnExcessAffixes(carrier.Effects, newDef.EffectSlots);
            ReturnExcessAffixes(carrier.Multipliers, newDef.MultiplierSlots);
            ReturnExcessAffixes(carrier.Costs, newDef.CostSlots);
            while (carrier.Laws.Count > newDef.LawSlots)
            {
                V4EquippedLaw excessLaw = carrier.Laws[carrier.Laws.Count - 1];
                carrier.Laws.RemoveAt(carrier.Laws.Count - 1);
                V4BagEntry ignored;
                inventory.TryAddLaw(excessLaw.Def, excessLaw.OriginTrace, out ignored);
            }

            carrier.Def = newDef;
            V4CarrierCompiler.Compile(carrier, oathSealRelicActive);
            RecordTrace(0f, carrier, "更换载体图纸 → " + newDef.Name, 0);
            return true;
        }

        private static void CollectExcessBoundGroups(List<V4EquippedAffix> list, int maxAllowed, HashSet<string> outGroupIds)
        {
            for (int i = maxAllowed; i < list.Count; i++)
            {
                if (!string.IsNullOrEmpty(list[i].BoundGroupId))
                {
                    outGroupIds.Add(list[i].BoundGroupId);
                }
            }
        }

        private static int CountRemainingExcessSingleAffixes(List<V4EquippedAffix> list, int maxAllowed, HashSet<string> removingGroups)
        {
            int remaining = 0;
            for (int i = 0; i < list.Count; i++)
            {
                string gid = list[i].BoundGroupId;
                if (!string.IsNullOrEmpty(gid) && removingGroups.Contains(gid)) continue;
                remaining++;
            }
            return Math.Max(0, remaining - maxAllowed);
        }

        private void ReturnExcessAffixes(List<V4EquippedAffix> list, int maxAllowed)
        {
            while (list.Count > maxAllowed)
            {
                V4EquippedAffix item = list[list.Count - 1];
                list.RemoveAt(list.Count - 1);
                V4BagEntry ignored;
                inventory.TryAddSingleAffix(item.Def, item.OriginTrace, out ignored);
            }
        }

        private static List<V4EquippedAffix> GetCategoryList(V4CarrierInstance carrier, V4SlotCategory category)
        {
            switch (category)
            {
                case V4SlotCategory.Trigger: return carrier.Triggers;
                case V4SlotCategory.Effect: return carrier.Effects;
                case V4SlotCategory.Multiplier: return carrier.Multipliers;
                case V4SlotCategory.Cost: return carrier.Costs;
                default: return null;
            }
        }

        public void ClearAllCarriersAndBag()
        {
            carriers.Clear();
            inventory.ClearAll();
            traceLogs.Clear();
        }

        public void SetLinkedCarrier(string sourceCarrierId, string targetCarrierId)
        {
            V4CarrierInstance src = FindCarrier(sourceCarrierId);
            if (src != null)
            {
                src.LinkedCarrierInstanceId = targetCarrierId;
                V4CarrierCompiler.Compile(src, oathSealRelicActive);
            }
        }

        /// <summary>
        /// 切换秘宝「太古封蜡」状态并立即重编译所有载体（原装缚句额外 -1 负载）。
        /// </summary>
        public void SetOathSealRelicActive(bool active)
        {
            oathSealRelicActive = active;
            for (int i = 0; i < carriers.Count; i++)
            {
                V4CarrierCompiler.Compile(carriers[i], oathSealRelicActive);
            }
        }

        /// <summary>
        /// 秘宝「双毫笔架」：缩减全部载体当前扳机冷却时间。
        /// </summary>
        public void ReduceAllTriggerCooldowns(float seconds)
        {
            if (seconds <= 0f) return;
            List<string> keys = null;
            for (int i = 0; i < carriers.Count; i++)
            {
                Dictionary<string, float> map = carriers[i].TriggerReadyAt;
                if (map.Count == 0) continue;
                if (keys == null) keys = new List<string>(4);
                else keys.Clear();
                foreach (string k in map.Keys) keys.Add(k);
                for (int j = 0; j < keys.Count; j++)
                {
                    map[keys[j]] = Math.Max(0f, map[keys[j]] - seconds);
                }
            }
        }

        public void BeginFrame(int frameIndex)
        {
            safetyGuard.BeginFrame(frameIndex);
        }

        /// <summary>
        /// 上报玩家位移：翻滚/闪现等技能位移严格不计入 T_MOVE 移动距离累计（防零成本永动无敌）。
        /// </summary>
        public void RecordMovement(
            float deltaMeters,
            bool isDisplacementSkill,
            float now,
            V4PlayerRuntimeState playerState,
            List<V4ExecutionCommand> outCommands)
        {
            if (deltaMeters <= 0f || isDisplacementSkill || playerState == null)
            {
                return;
            }

            for (int i = 0; i < carriers.Count; i++)
            {
                V4CarrierInstance carrier = carriers[i];
                V4CompiledCarrierPlan plan = carrier.CompiledPlan;
                if (plan == null || plan.IsOverloaded)
                {
                    continue;
                }

                for (int t = 0; t < plan.Triggers.Count; t++)
                {
                    V4CompiledCarrierPlan.CompiledTrigger tr = plan.Triggers[t];
                    if (tr.EventKind != V4TriggerEventKind.OnMoveDistance)
                    {
                        continue;
                    }

                    carrier.MoveDistanceAccumulator += deltaMeters;
                    if (carrier.MoveDistanceAccumulator >= tr.EffectiveThreshold)
                    {
                        carrier.MoveDistanceAccumulator -= tr.EffectiveThreshold;
                        V4CombatEvent moveEvt = new V4CombatEvent
                        {
                            Kind = V4TriggerEventKind.OnMoveDistance,
                            Timestamp = now,
                            SourceActorId = playerState.PlayerActorId,
                            TargetActorId = playerState.PlayerActorId,
                            SubjectTeam = V4ActorTeam.Player,
                            OriginPosition = playerState.Position,
                            TargetPosition = playerState.Position,
                            Value = tr.EffectiveThreshold,
                            HitTargetCount = 1,
                            ChainDepth = 0,
                            ForcedCarrierId = carrier.InstanceId
                        };
                        ProcessEvent(moveEvt, playerState, outCommands);
                    }
                }
            }
        }

        /// <summary>
        /// 停步时平滑衰减 T_MOVE 位移累计（杜绝停停走走蹭步白嫖）。
        /// </summary>
        public void DecayMovementAccumulators(float deltaTime, float decayMetersPerSecond = 2.4f)
        {
            if (deltaTime <= 0f) return;
            for (int i = 0; i < carriers.Count; i++)
            {
                if (carriers[i].MoveDistanceAccumulator > 0f)
                {
                    carriers[i].MoveDistanceAccumulator = Math.Max(0f, carriers[i].MoveDistanceAccumulator - decayMetersPerSecond * deltaTime);
                }
            }
        }

        /// <summary>
        /// 核心事件派发与造句执行入口。
        /// </summary>
        public int ProcessEvent(
            V4CombatEvent evt,
            V4PlayerRuntimeState playerState,
            List<V4ExecutionCommand> outCommands)
        {
            if (playerState == null || outCommands == null)
            {
                return 0;
            }

            int triggeredCount = 0;
            for (int i = 0; i < carriers.Count; i++)
            {
                V4CarrierInstance carrier = carriers[i];
                if (!string.IsNullOrEmpty(evt.ForcedCarrierId)
                    && !string.Equals(carrier.InstanceId, evt.ForcedCarrierId, StringComparison.Ordinal))
                {
                    continue;
                }

                if (TryExecuteCarrier(carrier, evt, playerState, outCommands))
                {
                    triggeredCount++;
                }
            }

            return triggeredCount;
        }

        private bool TryExecuteCarrier(
            V4CarrierInstance carrier,
            V4CombatEvent evt,
            V4PlayerRuntimeState playerState,
            List<V4ExecutionCommand> outCommands)
        {
            V4CompiledCarrierPlan plan = carrier.CompiledPlan;
            if (plan == null || plan.IsOverloaded || plan.Effects.Count == 0 || plan.Triggers.Count == 0)
            {
                return false;
            }

            // 1. 因果链深度硬截断（MaxChainDepth = 4）
            if (!safetyGuard.CheckChainDepth(carrier.InstanceId, evt.ChainDepth, evt.Timestamp))
            {
                return false;
            }

            // 2. 多扳机 OR 匹配（小刀等双扳机载体任一满足即可）
            V4CompiledCarrierPlan.CompiledTrigger matchedTrigger = null;
            bool anyDeathTriggerMatched = false;
            for (int t = 0; t < plan.Triggers.Count; t++)
            {
                V4CompiledCarrierPlan.CompiledTrigger tr = plan.Triggers[t];
                if (!MatchesTrigger(plan, tr, evt, playerState))
                {
                    continue;
                }

                if (evt.Kind == V4TriggerEventKind.OnUnitDeath)
                {
                    anyDeathTriggerMatched = true;
                }

                // 单扳机自身 ICD 检查
                float readyAt;
                if (carrier.TriggerReadyAt.TryGetValue(tr.SourceDef.Id, out readyAt) && evt.Timestamp < readyAt - 0.0001f)
                {
                    continue;
                }

                matchedTrigger = tr;
                break;
            }

            if (matchedTrigger == null)
            {
                // 即便在 ICD 内，如果同一个已死实体重复广播 OnUnitDeath，也要显式记入 ActorDeathDedup
                if (anyDeathTriggerMatched && evt.Kind == V4TriggerEventKind.OnUnitDeath
                    && safetyGuard.HasConsumedActorDeath(carrier.InstanceId, evt.TargetActorId))
                {
                    safetyGuard.TryConsumeActorDeath(carrier.InstanceId, evt.TargetActorId, evt.Timestamp);
                }

                return false;
            }

            // 3. 死亡去重（仅针对 OnUnitDeath）
            if (evt.Kind == V4TriggerEventKind.OnUnitDeath)
            {
                if (!safetyGuard.TryConsumeActorDeath(carrier.InstanceId, evt.TargetActorId, evt.Timestamp))
                {
                    return false;
                }
            }

            // 4. L_ALLY_HURT 同帧多友方受伤合并
            if (evt.Kind == V4TriggerEventKind.OnHurt && matchedTrigger.EffectiveTargetFilter == V4TargetFilter.AnyAlly)
            {
                if (!safetyGuard.TryAllowAllyHurtThisFrame(carrier.InstanceId, evt.Timestamp))
                {
                    return false;
                }
            }

            // 5. L_HP_LOSS_WIDE 毒圈/DOT 掉血最小 0.50s 间隔
            if (evt.IsSelfInflictedOrDot && (evt.Kind == V4TriggerEventKind.OnHurt || evt.Kind == V4TriggerEventKind.OnHpLoss))
            {
                if (!safetyGuard.TryAllowDotHpLoss(carrier.InstanceId, evt.Timestamp))
                {
                    return false;
                }
            }

            // 6. 前置代价校验（PreCheck，如耐力/法力不足则阻断触发）
            if (!CheckPreCosts(plan, playerState))
            {
                return false;
            }

            // 7. 全局速率安全阀（0.05s 下限 / 单载体 20次/秒 / 全局 40次/秒）
            if (!safetyGuard.TryConsumeTriggerBudget(carrier.InstanceId, evt.Timestamp))
            {
                return false;
            }

            // 8. 锁定本扳机 ICD 并扣除代价
            float extraReloadIcd = 0f;
            for (int ci = 0; ci < plan.Costs.Count; ci++)
            {
                if (plan.Costs[ci].CostType == V4CostType.AmmoReload)
                {
                    int curCount;
                    reloadCounts.TryGetValue(carrier.InstanceId, out curCount);
                    curCount = (curCount + 1) % 3;
                    reloadCounts[carrier.InstanceId] = curCount;
                    if (curCount == 0) extraReloadIcd += plan.Costs[ci].CostValue;
                }
            }
            carrier.TriggerReadyAt[matchedTrigger.SourceDef.Id] = evt.Timestamp + matchedTrigger.EffectiveBaseIcd + extraReloadIcd;
            float selfHpLossPaid = PayCosts(carrier.InstanceId, plan, playerState, outCommands);

            // 9. 结算效果槽（支持 Simultaneous 并行 & Sequential 顺序上下文传递）
            Vec3 slotAContextPos = evt.TargetPosition;
            int slotAContextTargetId = evt.TargetActorId;
            int slotAEchoCount = Math.Max(1, Math.Min(plan.EffectiveEchoMaxTargets, Math.Max(1, evt.HitTargetCount)));

            for (int e = 0; e < plan.Effects.Count; e++)
            {
                V4CompiledCarrierPlan.CompiledEffect eff = plan.Effects[e];
                int repeatCount = (e == 1 && plan.EffectiveExecMode == V4ExecMode.Sequential && plan.EffectiveEchoMaxTargets > 1)
                    ? slotAEchoCount
                    : 1;

                Vec3 execPos = (e == 1 && plan.EffectiveExecMode == V4ExecMode.Sequential) ? slotAContextPos : evt.TargetPosition;
                int execTargetId = (e == 1 && plan.EffectiveExecMode == V4ExecMode.Sequential) ? slotAContextTargetId : evt.TargetActorId;

                for (int r = 0; r < repeatCount; r++)
                {
                    ExecuteSingleEffect(carrier, plan, eff, evt, execPos, execTargetId, playerState, outCommands);
                }

                // Sequential 模式下更新 A 槽产物落点作为 B 槽上下文
                if (e == 0 && plan.EffectiveExecMode == V4ExecMode.Sequential)
                {
                    if (eff.SourceDef.HasTag("displacement"))
                    {
                        slotAContextPos = new Vec3(
                            playerState.Position.X + playerState.MoveDirection.X * eff.SourceDef.BaseValue,
                            0f,
                            playerState.Position.Z + playerState.MoveDirection.Z * eff.SourceDef.BaseValue);
                    }
                }
            }

            RecordTrace(evt.Timestamp, carrier,
                "触发[" + matchedTrigger.SourceDef.Name + "] → 结算 " + plan.Effects.Count + " 效果 (Chain=" + evt.ChainDepth + ")",
                evt.ChainDepth);

            // 10. L_CHAIN_LINK 跨载体因果链传播（自动适配目标载体的阵营/阈值，且绝不污染活体敌人的死亡去重表）
            if (plan.SlotAChainEligible && !string.IsNullOrEmpty(plan.LinkedCarrierInstanceId))
            {
                V4CarrierInstance linked = FindCarrier(plan.LinkedCarrierInstanceId);
                if (linked != null && linked.CompiledPlan != null && linked.CompiledPlan.Triggers.Count > 0)
                {
                    V4CompiledCarrierPlan.CompiledTrigger linkedTr = linked.CompiledPlan.Triggers[0];
                    V4CombatEvent chainedEvt = evt;
                    chainedEvt.Kind = linkedTr.EventKind;
                    chainedEvt.ChainDepth = evt.ChainDepth + 1;
                    chainedEvt.ForcedCarrierId = linked.InstanceId;
                    chainedEvt.Value = Math.Max(chainedEvt.Value, linkedTr.EffectiveThreshold);
                    if (linkedTr.EffectiveTargetFilter == V4TargetFilter.Self || linkedTr.EffectiveTargetFilter == V4TargetFilter.AnyAlly)
                    {
                        chainedEvt.SubjectTeam = V4ActorTeam.Player;
                    }
                    else if (linkedTr.EffectiveTargetFilter == V4TargetFilter.Enemy)
                    {
                        chainedEvt.SubjectTeam = V4ActorTeam.Enemy;
                    }
                    else if (linkedTr.EffectiveTargetFilter == V4TargetFilter.Ally)
                    {
                        chainedEvt.SubjectTeam = V4ActorTeam.Ally;
                    }
                    if (linkedTr.EventKind == V4TriggerEventKind.OnUnitDeath)
                    {
                        chainedEvt.TargetActorId = -(nextRuntimeId++);
                        chainedEvt.TargetPosition = playerState.Position;
                    }
                    ProcessEvent(chainedEvt, playerState, outCommands);
                }
            }

            // 11. 血税自伤反哺 OnHpLoss（支持 C_BLOOD_TAX + T_HPLOSS 或 T_HURT + L_HP_LOSS_WIDE，受 ChainDepth≤4 与 DOT 0.50s 节流保护）
            if (selfHpLossPaid > 0.01f)
            {
                V4CombatEvent hpLossEvt = new V4CombatEvent
                {
                    Kind = V4TriggerEventKind.OnHpLoss,
                    Timestamp = evt.Timestamp,
                    SourceActorId = playerState.PlayerActorId,
                    TargetActorId = playerState.PlayerActorId,
                    SubjectTeam = V4ActorTeam.Player,
                    OriginPosition = playerState.Position,
                    TargetPosition = playerState.Position,
                    Value = selfHpLossPaid,
                    HitTargetCount = 1,
                    IsSelfInflictedOrDot = true,
                    ChainDepth = evt.ChainDepth + 1
                };
                ProcessEvent(hpLossEvt, playerState, outCommands);
            }

            return true;
        }

        private bool MatchesTrigger(
            V4CompiledCarrierPlan plan,
            V4CompiledCarrierPlan.CompiledTrigger tr,
            V4CombatEvent evt,
            V4PlayerRuntimeState playerState)
        {
            bool kindMatched = tr.EventKind == evt.Kind;
            // L_HP_LOSS_WIDE 允许 OnHpLoss 触发 OnHurt 扳机
            if (!kindMatched && tr.EventKind == V4TriggerEventKind.OnHurt
                && evt.Kind == V4TriggerEventKind.OnHpLoss
                && plan.EffectiveHpLossSource == V4HpLossSource.AnyHpLoss)
            {
                kindMatched = true;
            }

            if (!kindMatched)
            {
                return false;
            }

            // 未装 L_HP_LOSS_WIDE 时，自残/毒圈掉血不触发 OnHurt
            if (evt.Kind == V4TriggerEventKind.OnHurt && evt.IsSelfInflictedOrDot
                && plan.EffectiveHpLossSource == V4HpLossSource.EnemyDamageOnly)
            {
                return false;
            }

            // 目标阵营过滤（含 L_ANY_DEATH: Enemy→AnyUnit, L_ALLY_HURT: Self→AnyAlly）
            switch (tr.EffectiveTargetFilter)
            {
                case V4TargetFilter.Enemy:
                    if (evt.SubjectTeam != V4ActorTeam.Enemy) return false;
                    break;
                case V4TargetFilter.Self:
                    if (evt.SubjectTeam != V4ActorTeam.Player) return false;
                    break;
                case V4TargetFilter.Ally:
                    if (evt.SubjectTeam != V4ActorTeam.Ally) return false;
                    break;
                case V4TargetFilter.AnyAlly:
                    if (evt.SubjectTeam != V4ActorTeam.Player && evt.SubjectTeam != V4ActorTeam.Ally) return false;
                    break;
                case V4TargetFilter.AnyUnit:
                    break;
            }

            // 站定蓄势阈值校验（确保 T_STAND 遵循 0.95s 与 M_SHORT_DIST/M_HASTE_GROW 缩减）
            if (tr.EventKind == V4TriggerEventKind.OnStandStill && evt.Value + 0.001f < tr.EffectiveThreshold)
            {
                return false;
            }

            // 半径校验（如周围 8m 内单位死亡）
            if (tr.EffectiveRangeMeters > 0f && evt.Kind == V4TriggerEventKind.OnUnitDeath)
            {
                float dist = playerState.Position.DistanceXZ(evt.TargetPosition);
                if (dist > tr.EffectiveRangeMeters)
                {
                    return false;
                }
            }

            return true;
        }

        private static bool CheckPreCosts(V4CompiledCarrierPlan plan, V4PlayerRuntimeState state)
        {
            if (plan.ForceCostsPostPay)
            {
                return true;
            }

            for (int i = 0; i < plan.Costs.Count; i++)
            {
                V4AffixDef c = plan.Costs[i];
                if (c.Enforcement != V4CostEnforcement.PreCheck)
                {
                    continue;
                }

                if (c.CostType == V4CostType.Stamina && state.CurrentStamina < c.CostValue)
                {
                    return false;
                }

                if (c.CostType == V4CostType.Mana && state.CurrentMana < c.CostValue)
                {
                    return false;
                }
            }

            return true;
        }

        private static float PayCosts(
            string carrierId,
            V4CompiledCarrierPlan plan,
            V4PlayerRuntimeState state,
            List<V4ExecutionCommand> outCommands)
        {
            float totalSelfHpLoss = 0f;
            for (int i = 0; i < plan.Costs.Count; i++)
            {
                V4AffixDef c = plan.Costs[i];
                switch (c.CostType)
                {
                    case V4CostType.Stamina:
                        state.CurrentStamina = Math.Max(0f, state.CurrentStamina - c.CostValue);
                        outCommands.Add(new V4ExecutionCommand
                        {
                            Kind = V4CommandKind.ConsumeStamina,
                            CarrierInstanceId = carrierId,
                            PrimaryValue = c.CostValue
                        });
                        break;

                    case V4CostType.Mana:
                        state.CurrentMana = Math.Max(0f, state.CurrentMana - c.CostValue);
                        break;

                    case V4CostType.HpPercent:
                    {
                        float loss = state.CurrentHp * c.CostValue;
                        if (!c.CanLethal)
                        {
                            loss = Math.Min(loss, Math.Max(0f, state.CurrentHp - 1f));
                        }

                        state.CurrentHp = Math.Max(c.CanLethal ? 0f : 1f, state.CurrentHp - loss);
                        totalSelfHpLoss += loss;
                        outCommands.Add(new V4ExecutionCommand
                        {
                            Kind = V4CommandKind.ConsumeHpPercent,
                            CarrierInstanceId = carrierId,
                            PrimaryValue = loss
                        });
                        break;
                    }

                    case V4CostType.Slow:
                    case V4CostType.Fragile:
                    case V4CostType.SelfRoot:
                        outCommands.Add(new V4ExecutionCommand
                        {
                            Kind = V4CommandKind.ApplySelfDebuff,
                            CarrierInstanceId = carrierId,
                            DebuffCostType = c.CostType,
                            PrimaryValue = c.CostValue,
                            SecondaryValue = c.CostDuration > 0f ? c.CostDuration : c.CostValue
                        });
                        break;

                    case V4CostType.SacrificeMinion:
                        outCommands.Add(new V4ExecutionCommand
                        {
                            Kind = V4CommandKind.SacrificeOneSummon,
                            CarrierInstanceId = carrierId,
                            PrimaryValue = c.CostValue
                        });
                        break;
                }
            }
            return totalSelfHpLoss;
        }

        private void ExecuteSingleEffect(
            V4CarrierInstance carrier,
            V4CompiledCarrierPlan plan,
            V4CompiledCarrierPlan.CompiledEffect eff,
            V4CombatEvent evt,
            Vec3 execPos,
            int execTargetId,
            V4PlayerRuntimeState playerState,
            List<V4ExecutionCommand> outCommands)
        {
            V4DamageBreakdown breakdown;
            float computedValue = plan.EvaluateEffectOutput(
                eff.SlotIndex,
                playerState.LocalAdditiveBonus + playerState.DynamicDamageBonus,
                leveling.Level,
                evt.TargetBiomeElement,
                evt.TargetPreStatusElement,
                safetyGuard.TotalActiveSummons,
                out breakdown,
                playerState.Gold,
                playerState.ComboCount,
                playerState.CastFlowActive,
                playerState.HasOathSealRelic);

            V4Element effElem = eff.EffectiveElement;
            if (plan.RotatingElement)
            {
                effElem = RotatingElementCycle[rotatingElemIndex % RotatingElementCycle.Length];
                rotatingElemIndex++;
            }

            string effectId = eff.SourceDef.EffectId;
            switch (effectId)
            {
                case "E_SUMMON2":
                {
                    int requested = Math.Max(1, (int)Math.Round(eff.SourceDef.BaseValue * eff.DuplicateScale));
                    int allowedNow, overflow, deferred;
                    safetyGuard.AllocateSummonQuota(carrier.InstanceId, requested, evt.Timestamp, out allowedNow, out overflow, out deferred);

                    float lifetime = plan.HasMinionDecayCost
                        ? plan.MinionDecayDurationSeconds
                        : (eff.SourceDef.SecondaryValue > 0f ? eff.SourceDef.SecondaryValue : 10f);

                    if (allowedNow > 0 || deferred > 0)
                    {
                        outCommands.Add(new V4ExecutionCommand
                        {
                            Kind = V4CommandKind.SpawnSummon,
                            CarrierInstanceId = carrier.InstanceId,
                            EffectId = effectId,
                            EffectSlotIndex = eff.SlotIndex,
                            Position = execPos,
                            PrimaryValue = allowedNow,
                            SecondaryValue = computedValue,
                            MinionLifetime = lifetime,
                            DeferredSummonCount = deferred,
                            Element = effElem,
                            VampLeechRatio = plan.VampLeechRatio,
                            OverclockCrit = plan.OverclockCrit
                        });
                    }

                    if (overflow > 0)
                    {
                        // 溢出保护：不生成实体，转为不可触发死亡事件的“灵魂震荡”范围伤害
                        outCommands.Add(new V4ExecutionCommand
                        {
                            Kind = V4CommandKind.OverflowSoulShockwave,
                            CarrierInstanceId = carrier.InstanceId,
                            EffectId = effectId,
                            EffectSlotIndex = eff.SlotIndex,
                            Position = execPos,
                            PrimaryValue = 12f * overflow * plan.LawEffectScaleFactor,
                            SecondaryValue = 3.0f,
                            Element = effElem,
                            CanTriggerDeathEvent = false,
                            VampLeechRatio = plan.VampLeechRatio,
                            OverclockCrit = plan.OverclockCrit
                        });
                    }
                    break;
                }

                case "E_ROLL_INV":
                {
                    bool granted = safetyGuard.TryGrantInvulnerability(carrier.InstanceId, evt.Timestamp, eff.SourceDef.SecondaryValue);
                    outCommands.Add(new V4ExecutionCommand
                    {
                        Kind = V4CommandKind.RollWithInvuln,
                        CarrierInstanceId = carrier.InstanceId,
                        EffectId = effectId,
                        EffectSlotIndex = eff.SlotIndex,
                        Position = playerState.Position,
                        Direction = playerState.MoveDirection,
                        PrimaryValue = eff.SourceDef.BaseValue,
                        SecondaryValue = granted ? eff.SourceDef.SecondaryValue : 0f,
                        InvulnGranted = granted,
                        Element = effElem
                    });
                    break;
                }

                case "E_BLINK":
                    outCommands.Add(new V4ExecutionCommand
                    {
                        Kind = V4CommandKind.BlinkDisplacement,
                        CarrierInstanceId = carrier.InstanceId,
                        EffectId = effectId,
                        EffectSlotIndex = eff.SlotIndex,
                        Position = playerState.Position,
                        Direction = playerState.MoveDirection,
                        PrimaryValue = eff.SourceDef.BaseValue,
                        Element = effElem
                    });
                    break;

                case "E_SPLIT_SHOT":
                    outCommands.Add(new V4ExecutionCommand
                    {
                        Kind = V4CommandKind.SpawnSplitVolley,
                        CarrierInstanceId = carrier.InstanceId,
                        EffectId = effectId,
                        EffectSlotIndex = eff.SlotIndex,
                        Position = playerState.Position,
                        TargetActorId = execTargetId,
                        PrimaryValue = computedValue * 0.45f, // 分裂单发 45% 衰减
                        SecondaryValue = eff.SourceDef.SecondaryValue,
                        Element = effElem,
                        ProjHoming = plan.ProjHoming,
                        ProjRing8 = plan.ProjRing8,
                        VampLeechRatio = plan.VampLeechRatio,
                        OverclockCrit = plan.OverclockCrit
                    });
                    break;

                case "E_MINION_BOOM":
                    outCommands.Add(new V4ExecutionCommand
                    {
                        Kind = V4CommandKind.DetonateSummons,
                        CarrierInstanceId = carrier.InstanceId,
                        EffectId = effectId,
                        EffectSlotIndex = eff.SlotIndex,
                        Position = execPos,
                        PrimaryValue = computedValue,
                        SecondaryValue = eff.SourceDef.SecondaryValue,
                        Element = effElem,
                        VampLeechRatio = plan.VampLeechRatio,
                        OverclockCrit = plan.OverclockCrit
                    });
                    break;

                case "E_TENDRIL":
                case "E_ICE_CAGE":
                    outCommands.Add(new V4ExecutionCommand
                    {
                        Kind = V4CommandKind.AoeControlDamage,
                        CarrierInstanceId = carrier.InstanceId,
                        EffectId = effectId,
                        EffectSlotIndex = eff.SlotIndex,
                        Position = execPos,
                        TargetActorId = execTargetId,
                        PrimaryValue = computedValue,
                        SecondaryValue = eff.SourceDef.SecondaryValue,
                        Element = effElem,
                        VampLeechRatio = plan.VampLeechRatio,
                        OverclockCrit = plan.OverclockCrit
                    });
                    break;

                case "E_SPIKE_NOVA":
                case "E_CHAIN_LIGHTNING":
                case "E_METEOR_DROP":
                    outCommands.Add(new V4ExecutionCommand
                    {
                        Kind = V4CommandKind.AoeNovaDamage,
                        CarrierInstanceId = carrier.InstanceId,
                        EffectId = effectId,
                        EffectSlotIndex = eff.SlotIndex,
                        Position = effectId == "E_SPIKE_NOVA" ? playerState.Position : execPos,
                        PrimaryValue = computedValue,
                        SecondaryValue = eff.SourceDef.SecondaryValue,
                        Element = effElem,
                        VampLeechRatio = plan.VampLeechRatio,
                        OverclockCrit = plan.OverclockCrit
                    });
                    break;

                case "E_EARTH_QUAKE":
                    outCommands.Add(new V4ExecutionCommand
                    {
                        Kind = V4CommandKind.AoeControlDamage,
                        CarrierInstanceId = carrier.InstanceId,
                        EffectId = effectId,
                        EffectSlotIndex = eff.SlotIndex,
                        Position = playerState.Position,
                        TargetActorId = execTargetId,
                        PrimaryValue = computedValue,
                        SecondaryValue = 0.6f,
                        Element = effElem,
                        VampLeechRatio = plan.VampLeechRatio,
                        OverclockCrit = plan.OverclockCrit
                    });
                    break;

                case "E_SHIELD_PULSE":
                    playerState.CurrentShield = Math.Min(Math.Max(80f, playerState.MaxShield), playerState.CurrentShield + computedValue);
                    playerState.CurrentStamina = Math.Min(playerState.MaxStamina, playerState.CurrentStamina + 10f);
                    outCommands.Add(new V4ExecutionCommand
                    {
                        Kind = V4CommandKind.GrantShieldAndStamina,
                        CarrierInstanceId = carrier.InstanceId,
                        EffectId = effectId,
                        EffectSlotIndex = eff.SlotIndex,
                        Position = playerState.Position,
                        PrimaryValue = computedValue,
                        SecondaryValue = 10f,
                        Element = effElem
                    });
                    break;

                case "E_LIFESTEAL_SLASH":
                    playerState.CurrentHp = Math.Min(playerState.MaxHp, playerState.CurrentHp + eff.SourceDef.SecondaryValue);
                    outCommands.Add(new V4ExecutionCommand
                    {
                        Kind = V4CommandKind.LifestealSlash,
                        CarrierInstanceId = carrier.InstanceId,
                        EffectId = effectId,
                        EffectSlotIndex = eff.SlotIndex,
                        Position = playerState.Position,
                        PrimaryValue = computedValue,
                        SecondaryValue = eff.SourceDef.SecondaryValue,
                        Element = effElem,
                        VampLeechRatio = plan.VampLeechRatio,
                        OverclockCrit = plan.OverclockCrit
                    });
                    break;

                case "E_INK_CLONE":
                    outCommands.Add(new V4ExecutionCommand
                    {
                        Kind = V4CommandKind.SpawnDecoyClone,
                        CarrierInstanceId = carrier.InstanceId,
                        EffectId = effectId,
                        EffectSlotIndex = eff.SlotIndex,
                        Position = playerState.Position,
                        PrimaryValue = computedValue,
                        SecondaryValue = eff.SourceDef.SecondaryValue > 0f ? eff.SourceDef.SecondaryValue : 5.5f,
                        Element = effElem,
                        VampLeechRatio = plan.VampLeechRatio,
                        OverclockCrit = plan.OverclockCrit
                    });
                    break;

                case "E_GOLD_RAIN":
                    outCommands.Add(new V4ExecutionCommand
                    {
                        Kind = V4CommandKind.SpawnGoldRain,
                        CarrierInstanceId = carrier.InstanceId,
                        EffectId = effectId,
                        EffectSlotIndex = eff.SlotIndex,
                        Position = playerState.Position,
                        TargetActorId = execTargetId,
                        PrimaryValue = computedValue * (1f + Math.Min(0.80f, playerState.Gold / 1000f)),
                        SecondaryValue = eff.SourceDef.SecondaryValue > 0f ? eff.SourceDef.SecondaryValue : 6f,
                        Element = effElem,
                        ProjHoming = plan.ProjHoming,
                        ProjRing8 = plan.ProjRing8,
                        VampLeechRatio = plan.VampLeechRatio,
                        OverclockCrit = plan.OverclockCrit
                    });
                    break;

                case "E_CHAIN_SAW":
                    outCommands.Add(new V4ExecutionCommand
                    {
                        Kind = V4CommandKind.SpawnChainSaw,
                        CarrierInstanceId = carrier.InstanceId,
                        EffectId = effectId,
                        EffectSlotIndex = eff.SlotIndex,
                        Position = playerState.Position,
                        TargetActorId = execTargetId,
                        PrimaryValue = computedValue,
                        SecondaryValue = eff.SourceDef.SecondaryValue > 0f ? eff.SourceDef.SecondaryValue : 2.2f,
                        Element = effElem,
                        ProjHoming = plan.ProjHoming,
                        ProjRing8 = plan.ProjRing8,
                        VampLeechRatio = plan.VampLeechRatio,
                        OverclockCrit = plan.OverclockCrit
                    });
                    break;

                case "E_ECHO_MARK":
                    outCommands.Add(new V4ExecutionCommand
                    {
                        Kind = V4CommandKind.ApplyEchoMark,
                        CarrierInstanceId = carrier.InstanceId,
                        EffectId = effectId,
                        EffectSlotIndex = eff.SlotIndex,
                        Position = execPos,
                        TargetActorId = execTargetId,
                        PrimaryValue = computedValue,
                        SecondaryValue = eff.SourceDef.SecondaryValue > 0f ? eff.SourceDef.SecondaryValue : 2.5f,
                        Element = effElem,
                        VampLeechRatio = plan.VampLeechRatio,
                        OverclockCrit = plan.OverclockCrit
                    });
                    break;

                case "E_MIRROR_WARD":
                    outCommands.Add(new V4ExecutionCommand
                    {
                        Kind = V4CommandKind.ActivateMirrorWard,
                        CarrierInstanceId = carrier.InstanceId,
                        EffectId = effectId,
                        EffectSlotIndex = eff.SlotIndex,
                        Position = playerState.Position,
                        PrimaryValue = computedValue,
                        SecondaryValue = eff.SourceDef.SecondaryValue > 0f ? eff.SourceDef.SecondaryValue : 1.45f,
                        Element = effElem
                    });
                    break;

                default:
                    outCommands.Add(new V4ExecutionCommand
                    {
                        Kind = V4CommandKind.SpawnProjectile,
                        CarrierInstanceId = carrier.InstanceId,
                        EffectId = effectId,
                        EffectSlotIndex = eff.SlotIndex,
                        Position = playerState.Position,
                        TargetActorId = execTargetId,
                        PrimaryValue = computedValue,
                        SecondaryValue = eff.SourceDef.SecondaryValue,
                        Element = effElem,
                        ProjHoming = plan.ProjHoming,
                        ProjRing8 = plan.ProjRing8,
                        VampLeechRatio = plan.VampLeechRatio,
                        OverclockCrit = plan.OverclockCrit
                    });
                    break;
            }
        }

        private static int CountBoundGroupOnCarrier(V4CarrierInstance c, string groupId)
        {
            int count = 0;
            for (int i = 0; i < c.Triggers.Count; i++) if (c.Triggers[i].BoundGroupId == groupId) count++;
            for (int i = 0; i < c.Effects.Count; i++) if (c.Effects[i].BoundGroupId == groupId) count++;
            for (int i = 0; i < c.Multipliers.Count; i++) if (c.Multipliers[i].BoundGroupId == groupId) count++;
            for (int i = 0; i < c.Costs.Count; i++) if (c.Costs[i].BoundGroupId == groupId) count++;
            return count;
        }

        private void RecordTrace(float timestamp, V4CarrierInstance carrier, string summary, int chainDepth)
        {
            if (traceLogs.Count >= MaxTraceLogs)
            {
                traceLogs.RemoveAt(0);
            }

            traceLogs.Add(new V4TraceRecord
            {
                Timestamp = timestamp,
                CarrierId = carrier.InstanceId,
                CarrierName = carrier.Def.Name,
                Summary = summary,
                ChainDepth = chainDepth
            });
        }
    }
}
