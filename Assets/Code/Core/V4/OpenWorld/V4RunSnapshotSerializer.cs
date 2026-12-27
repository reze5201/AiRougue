using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using AiRougue.Core.Combat;
using AiRougue.Core.Data;
using AiRougue.Core.V4.Data;
using AiRougue.Core.V4.Engine;
using AiRougue.Core.V4.Expansion;

namespace AiRougue.Core.V4.OpenWorld
{
    /// <summary>
    /// V4 每晚击败夜 Boss 后的纯 C# 局内存档序列化器（零 Unity 依赖）：
    /// 完整保存并还原天数/阶段/毒圈状态、角色坐标/生命/等级/金币/不灭信物、
    /// 所有生态区商店与祭坛状态、已装备载体与五类栏位（含绑定组与法则）及 12 格背包。
    /// </summary>
    public static class V4RunSnapshotSerializer
    {
        public static string SerializeToJson(V4OpenWorldSession session)
        {
            if (session == null) throw new ArgumentNullException("session");
            StringBuilder sb = new StringBuilder(2048);
            V4PlayerRuntimeState p = session.PlayerState;

            sb.Append("{");
            sb.Append("\"version\":2,");
            sb.Append("\"mode\":").Append((int)session.Mode).Append(",");
            sb.Append("\"currentDay\":").Append(session.CurrentDay).Append(",");
            sb.Append("\"phase\":").Append((int)session.Phase).Append(",");
            sb.Append("\"phaseRemaining\":").Append(Fmt(session.PhaseTimeRemaining)).Append(",");
            sb.Append("\"totalElapsed\":").Append(Fmt(session.TotalElapsedSeconds)).Append(",");
            sb.Append("\"shrinkStage\":").Append(session.ShrinkStage).Append(",");
            sb.Append("\"warningIssued\":").Append(session.ShrinkWarningIssuedForCurrentDay ? "true" : "false").Append(",");
            sb.Append("\"hasReviveToken\":").Append(session.HasReviveToken ? "true" : "false").Append(",");
            sb.Append("\"totalKills\":").Append(session.TotalKills).Append(",");

            // Player
            sb.Append("\"player\":{");
            sb.Append("\"x\":").Append(Fmt(p.Position.X)).Append(",");
            sb.Append("\"z\":").Append(Fmt(p.Position.Z)).Append(",");
            sb.Append("\"hp\":").Append(Fmt(p.CurrentHp)).Append(",");
            sb.Append("\"maxHp\":").Append(Fmt(p.MaxHp)).Append(",");
            sb.Append("\"stamina\":").Append(Fmt(p.CurrentStamina)).Append(",");
            sb.Append("\"maxStamina\":").Append(Fmt(p.MaxStamina)).Append(",");
            sb.Append("\"mana\":").Append(Fmt(p.CurrentMana)).Append(",");
            sb.Append("\"maxMana\":").Append(Fmt(p.MaxMana)).Append(",");
            sb.Append("\"shield\":").Append(Fmt(p.CurrentShield)).Append(",");
            sb.Append("\"localBonus\":").Append(Fmt(p.LocalAdditiveBonus)).Append(",");
            sb.Append("\"gold\":").Append(p.Gold).Append(",");
            sb.Append("\"level\":").Append(session.Engine.Leveling.Level).Append(",");
            sb.Append("\"xp\":").Append(session.Engine.Leveling.CurrentXp);
            sb.Append("},");

            // BuildState (职业、锁定武器、器铭、秘宝、升级赐福加成、已点亮称号)
            V4RunBuildState bs = session.BuildState;
            sb.Append("\"build\":{");
            sb.Append("\"archetype\":").Append(Quote(bs.SelectedArchetypeId)).Append(",");
            sb.Append("\"lockedWeapon\":").Append(Quote(bs.LockedWeaponCarrierId)).Append(",");
            sb.Append("\"weaponLocked\":").Append(bs.IsWeaponLocked ? "true" : "false").Append(",");
            sb.Append("\"activeMod\":").Append(Quote(bs.ActiveWeaponModId ?? string.Empty)).Append(",");
            sb.Append("\"atkSpd\":").Append(Fmt(bs.AttackSpeedBonus)).Append(",");
            sb.Append("\"moveSpd\":").Append(Fmt(bs.MoveSpeedBonus)).Append(",");
            sb.Append("\"critChance\":").Append(Fmt(bs.CritChanceBonus)).Append(",");
            sb.Append("\"critDmg\":").Append(Fmt(bs.CritDamageBonus)).Append(",");
            sb.Append("\"castShield\":").Append(Fmt(bs.CastShieldBonus)).Append(",");
            sb.Append("\"maxShield\":").Append(Fmt(bs.MaxShieldBonus)).Append(",");
            sb.Append("\"dmgRed\":").Append(Fmt(bs.DamageReductionBonus)).Append(",");
            sb.Append("\"stamRegen\":").Append(Fmt(bs.StaminaRegenBonus)).Append(",");
            sb.Append("\"relics\":"); AppendStringSet(sb, bs.OwnedRelics); sb.Append(",");
            sb.Append("\"mods\":"); AppendStringSet(sb, bs.UnlockedWeaponMods); sb.Append(",");
            sb.Append("\"titles\":"); AppendStringSet(sb, bs.UnlockedBuildTitles);
            sb.Append("},");

            // Regions
            sb.Append("\"regions\":[");
            IReadOnlyList<V4RegionRuntimeState> regions = session.RingPlanner.Regions;
            for (int i = 0; i < regions.Count; i++)
            {
                if (i > 0) sb.Append(",");
                V4RegionRuntimeState r = regions[i];
                sb.Append("{");
                sb.Append("\"id\":").Append(Quote(r.Def.Id)).Append(",");
                sb.Append("\"eliminated\":").Append(r.IsEliminated ? "true" : "false").Append(",");
                sb.Append("\"warned\":").Append(r.IsWarnedForNextShrink ? "true" : "false").Append(",");
                sb.Append("\"cleanserStock\":").Append(r.ShopCleanserStock).Append(",");
                sb.Append("\"altarDone\":").Append(r.AltarCompleted ? "true" : "false");
                sb.Append("}");
            }
            sb.Append("],");

            // Carriers
            sb.Append("\"carriers\":[");
            IReadOnlyList<V4CarrierInstance> carriers = session.Engine.Carriers;
            for (int i = 0; i < carriers.Count; i++)
            {
                if (i > 0) sb.Append(",");
                V4CarrierInstance c = carriers[i];
                int linkedIdx = -1;
                if (!string.IsNullOrEmpty(c.LinkedCarrierInstanceId))
                {
                    for (int k = 0; k < carriers.Count; k++)
                    {
                        if (string.Equals(carriers[k].InstanceId, c.LinkedCarrierInstanceId, StringComparison.Ordinal))
                        {
                            linkedIdx = k;
                            break;
                        }
                    }
                }
                sb.Append("{");
                sb.Append("\"defId\":").Append(Quote(c.Def.Id)).Append(",");
                sb.Append("\"linkedIndex\":").Append(linkedIdx).Append(",");
                sb.Append("\"affixes\":[");
                List<V4EquippedAffix> all = CollectCarrierAffixes(c);
                for (int j = 0; j < all.Count; j++)
                {
                    if (j > 0) sb.Append(",");
                    V4EquippedAffix a = all[j];
                    sb.Append("{");
                    sb.Append("\"id\":").Append(Quote(a.Def.Id)).Append(",");
                    sb.Append("\"group\":").Append(Quote(a.BoundGroupId ?? string.Empty)).Append(",");
                    sb.Append("\"phrase\":").Append(Quote(a.SourcePhraseId ?? string.Empty)).Append(",");
                    sb.Append("\"trace\":").Append(Quote(a.OriginTrace ?? string.Empty));
                    sb.Append("}");
                }
                sb.Append("],\"laws\":[");
                for (int j = 0; j < c.Laws.Count; j++)
                {
                    if (j > 0) sb.Append(",");
                    sb.Append("{\"id\":").Append(Quote(c.Laws[j].Def.Id))
                      .Append(",\"trace\":").Append(Quote(c.Laws[j].OriginTrace ?? string.Empty)).Append("}");
                }
                sb.Append("]}");
            }
            sb.Append("],");

            // Backpack
            sb.Append("\"bag\":[");
            IReadOnlyList<V4BagEntry> bag = session.Engine.Inventory.Entries;
            for (int i = 0; i < bag.Count; i++)
            {
                if (i > 0) sb.Append(",");
                V4BagEntry e = bag[i];
                sb.Append("{");
                sb.Append("\"kind\":").Append((int)e.Kind).Append(",");
                sb.Append("\"trace\":").Append(Quote(e.OriginTrace ?? string.Empty)).Append(",");
                string refId = string.Empty;
                if (e.Kind == V4BagEntryKind.SingleAffix && e.SingleAffix != null) refId = e.SingleAffix.Id;
                else if (e.Kind == V4BagEntryKind.BoundPhrase && e.BoundPhraseDef != null) refId = e.BoundPhraseDef.Id;
                else if (e.Kind == V4BagEntryKind.Law && e.Law != null) refId = e.Law.Id;
                sb.Append("\"refId\":").Append(Quote(refId));
                sb.Append("}");
            }
            sb.Append("]}");
            return sb.ToString();
        }

        public static V4OpenWorldSession DeserializeFromJson(string json, V4ConfigDatabase db, int seed = 1001)
        {
            if (string.IsNullOrWhiteSpace(json)) throw new FormatException("存档内容为空");
            Dictionary<string, object> root = SimpleJson.Parse(json) as Dictionary<string, object>;
            if (root == null) throw new FormatException("存档根节点无效");

            V4RunMode mode = (V4RunMode)JsonReader.GetInt(root, "mode", true);
            V4OpenWorldSession session = new V4OpenWorldSession(db, mode, seed);
            session.Engine.ClearAllCarriersAndBag();

            session.RestoreSessionMeta(
                JsonReader.GetInt(root, "currentDay", true),
                (V4DayPhase)JsonReader.GetInt(root, "phase", true),
                JsonReader.GetFloat(root, "phaseRemaining", true),
                JsonReader.GetFloat(root, "totalElapsed", true),
                JsonReader.GetInt(root, "shrinkStage", true),
                JsonReader.GetBool(root, "warningIssued", false, false),
                JsonReader.GetBool(root, "hasReviveToken", false, true),
                JsonReader.GetInt(root, "totalKills", false, 0));

            Dictionary<string, object> pObj = JsonReader.GetObject(root, "player", true);
            session.PlayerState.Position = new Vec3(JsonReader.GetFloat(pObj, "x", false, 0f), 0f, JsonReader.GetFloat(pObj, "z", false, 0f));
            session.PlayerState.MaxHp = JsonReader.GetFloat(pObj, "maxHp", false, 150f);
            session.PlayerState.CurrentHp = JsonReader.GetFloat(pObj, "hp", false, session.PlayerState.MaxHp);
            session.PlayerState.MaxStamina = JsonReader.GetFloat(pObj, "maxStamina", false, 100f);
            session.PlayerState.CurrentStamina = JsonReader.GetFloat(pObj, "stamina", false, session.PlayerState.MaxStamina);
            session.PlayerState.MaxMana = JsonReader.GetFloat(pObj, "maxMana", false, 100f);
            session.PlayerState.CurrentMana = JsonReader.GetFloat(pObj, "mana", false, session.PlayerState.MaxMana);
            session.PlayerState.CurrentShield = JsonReader.GetFloat(pObj, "shield", false, 0f);
            session.PlayerState.LocalAdditiveBonus = JsonReader.GetFloat(pObj, "localBonus", false, 0f);
            session.PlayerState.Gold = JsonReader.GetInt(pObj, "gold", false, 0);
            session.Engine.Leveling.SetLevelForTest(JsonReader.GetInt(pObj, "level", false, 1));
            int xp = JsonReader.GetInt(pObj, "xp", false, 0);
            if (xp > 0) session.Engine.Leveling.AddXp(xp);

            // 恢复扩充构筑状态（向后兼容 v1 存档）
            Dictionary<string, object> bObj = JsonReader.GetObject(root, "build", false);
            if (bObj != null)
            {
                V4RunBuildState bs = session.BuildState;
                bs.SelectedArchetypeId = JsonReader.GetString(bObj, "archetype", false, "apprentice");
                bs.LockedWeaponCarrierId = JsonReader.GetString(bObj, "lockedWeapon", false, "carrier_twin_daggers");
                bs.IsWeaponLocked = JsonReader.GetBool(bObj, "weaponLocked", false, true);
                string activeMod = JsonReader.GetString(bObj, "activeMod", false, string.Empty);
                bs.ActiveWeaponModId = string.IsNullOrEmpty(activeMod) ? null : activeMod;
                bs.AttackSpeedBonus = JsonReader.GetFloat(bObj, "atkSpd", false, 0f);
                bs.MoveSpeedBonus = JsonReader.GetFloat(bObj, "moveSpd", false, 0f);
                bs.CritChanceBonus = JsonReader.GetFloat(bObj, "critChance", false, 0f);
                bs.CritDamageBonus = JsonReader.GetFloat(bObj, "critDmg", false, 0f);
                bs.CastShieldBonus = JsonReader.GetFloat(bObj, "castShield", false, 0f);
                bs.MaxShieldBonus = JsonReader.GetFloat(bObj, "maxShield", false, 0f);
                bs.DamageReductionBonus = JsonReader.GetFloat(bObj, "dmgRed", false, 0f);
                bs.StaminaRegenBonus = JsonReader.GetFloat(bObj, "stamRegen", false, 0f);
                ReadStringSet(JsonReader.GetArray(bObj, "relics", false), bs.OwnedRelics);
                ReadStringSet(JsonReader.GetArray(bObj, "mods", false), bs.UnlockedWeaponMods);
                ReadStringSet(JsonReader.GetArray(bObj, "titles", false), bs.UnlockedBuildTitles);
                session.PlayerState.HasOathSealRelic = bs.HasRelic("R_OATH_SEAL");
                session.PlayerState.MaxShield = bs.ComputeEffectiveMaxShield(session.PlayerState);
            }

            List<object> regArr = JsonReader.GetArray(root, "regions", false);
            if (regArr != null)
            {
                for (int i = 0; i < regArr.Count; i++)
                {
                    Dictionary<string, object> ro = regArr[i] as Dictionary<string, object>;
                    if (ro == null) continue;
                    session.RestoreRegionState(
                        JsonReader.GetString(ro, "id", true),
                        JsonReader.GetBool(ro, "eliminated", false, false),
                        JsonReader.GetBool(ro, "warned", false, false),
                        JsonReader.GetInt(ro, "cleanserStock", false, 0),
                        JsonReader.GetBool(ro, "altarDone", false, false));
                }
            }

            List<object> carArr = JsonReader.GetArray(root, "carriers", false);
            List<V4CarrierInstance> restoredCarriers = carArr != null ? new List<V4CarrierInstance>(carArr.Count) : null;
            List<int> restoredLinkedIndices = carArr != null ? new List<int>(carArr.Count) : null;
            if (carArr != null)
            {
                for (int i = 0; i < carArr.Count; i++)
                {
                    Dictionary<string, object> co = carArr[i] as Dictionary<string, object>;
                    if (co == null)
                    {
                        restoredCarriers.Add(null);
                        restoredLinkedIndices.Add(-1);
                        continue;
                    }
                    string err;
                    V4CarrierInstance inst = session.Engine.EquipCarrier(JsonReader.GetString(co, "defId", true), out err);
                    restoredCarriers.Add(inst);
                    restoredLinkedIndices.Add(JsonReader.GetInt(co, "linkedIndex", false, -1));
                    if (inst == null) continue;

                    List<object> affArr = JsonReader.GetArray(co, "affixes", false);
                    if (affArr != null)
                    {
                        for (int j = 0; j < affArr.Count; j++)
                        {
                            Dictionary<string, object> ao = affArr[j] as Dictionary<string, object>;
                            if (ao == null) continue;
                            V4AffixDef def;
                            if (!db.TryGetAffix(JsonReader.GetString(ao, "id", true), out def)) continue;
                            string grp = JsonReader.GetString(ao, "group", false, string.Empty);
                            inst.TryEquipSingleAffix(new V4EquippedAffix
                            {
                                RuntimeId = "restored_" + i + "_" + j,
                                Def = def,
                                BoundGroupId = string.IsNullOrEmpty(grp) ? null : grp,
                                SourcePhraseId = JsonReader.GetString(ao, "phrase", false, string.Empty),
                                OriginTrace = JsonReader.GetString(ao, "trace", false, "读档恢复")
                            }, out err);
                        }
                    }

                    List<object> lawArr = JsonReader.GetArray(co, "laws", false);
                    if (lawArr != null)
                    {
                        for (int j = 0; j < lawArr.Count; j++)
                        {
                            Dictionary<string, object> lo = lawArr[j] as Dictionary<string, object>;
                            if (lo == null) continue;
                            V4LawDef lawDef;
                            if (!db.TryGetLaw(JsonReader.GetString(lo, "id", true), out lawDef)) continue;
                            inst.TryEquipLaw(new V4EquippedLaw
                            {
                                RuntimeId = "rlaw_" + i + "_" + j,
                                Def = lawDef,
                                OriginTrace = JsonReader.GetString(lo, "trace", false, "读档恢复")
                            }, out err);
                        }
                    }

                    V4CarrierCompiler.Compile(inst);
                }

                for (int i = 0; i < restoredCarriers.Count; i++)
                {
                    int targetIdx = restoredLinkedIndices[i];
                    if (restoredCarriers[i] != null && targetIdx >= 0 && targetIdx < restoredCarriers.Count && restoredCarriers[targetIdx] != null)
                    {
                        session.Engine.SetLinkedCarrier(restoredCarriers[i].InstanceId, restoredCarriers[targetIdx].InstanceId);
                    }
                }
            }

            List<object> bagArr = JsonReader.GetArray(root, "bag", false);
            if (bagArr != null)
            {
                for (int i = 0; i < bagArr.Count; i++)
                {
                    Dictionary<string, object> bo = bagArr[i] as Dictionary<string, object>;
                    if (bo == null) continue;
                    V4BagEntryKind kind = (V4BagEntryKind)JsonReader.GetInt(bo, "kind", true);
                    string refId = JsonReader.GetString(bo, "refId", false, string.Empty);
                    string trace = JsonReader.GetString(bo, "trace", false, "读档恢复");
                    V4BagEntry ignored;
                    if (kind == V4BagEntryKind.SingleAffix)
                    {
                        V4AffixDef a;
                        if (db.TryGetAffix(refId, out a)) session.Engine.Inventory.TryAddSingleAffix(a, trace, out ignored);
                    }
                    else if (kind == V4BagEntryKind.BoundPhrase)
                    {
                        V4BoundPhraseDef bp;
                        if (db.TryGetBoundPhrase(refId, out bp)) session.Engine.Inventory.TryAddBoundPhrase(bp, db, trace, out ignored);
                    }
                    else if (kind == V4BagEntryKind.Law)
                    {
                        V4LawDef l;
                        if (db.TryGetLaw(refId, out l)) session.Engine.Inventory.TryAddLaw(l, trace, out ignored);
                    }
                    else if (kind == V4BagEntryKind.Cleanser)
                    {
                        session.Engine.Inventory.TryAddCleanser(false, trace, out ignored);
                    }
                    else if (kind == V4BagEntryKind.PureCleanser)
                    {
                        session.Engine.Inventory.TryAddCleanser(true, trace, out ignored);
                    }
                }
            }

            if (session.BuildState.HasRelic("R_OATH_SEAL"))
            {
                session.Engine.SetOathSealRelicActive(true);
            }
            session.BuildState.RefreshBuildTitles(session.Engine.Carriers);

            return session;
        }

        private static void AppendStringSet(StringBuilder sb, HashSet<string> set)
        {
            sb.Append("[");
            int idx = 0;
            foreach (string s in set)
            {
                if (idx > 0) sb.Append(",");
                sb.Append(Quote(s));
                idx++;
            }
            sb.Append("]");
        }

        private static void ReadStringSet(List<object> arr, HashSet<string> target)
        {
            target.Clear();
            if (arr == null) return;
            for (int i = 0; i < arr.Count; i++)
            {
                string s = arr[i] as string;
                if (!string.IsNullOrEmpty(s)) target.Add(s);
            }
        }

        private static List<V4EquippedAffix> CollectCarrierAffixes(V4CarrierInstance c)
        {
            List<V4EquippedAffix> list = new List<V4EquippedAffix>(8);
            list.AddRange(c.Triggers);
            list.AddRange(c.Effects);
            list.AddRange(c.Multipliers);
            list.AddRange(c.Costs);
            return list;
        }

        private static string Fmt(float v)
        {
            return v.ToString("0.###", CultureInfo.InvariantCulture);
        }

        private static string Quote(string s)
        {
            if (string.IsNullOrEmpty(s)) return "\"\"";
            return "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n").Replace("\r", "") + "\"";
        }
    }
}
