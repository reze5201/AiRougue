using System.Collections.Generic;
using AiRougue.Core.V4.Data;
using AiRougue.Core.V4.Engine;
using AiRougue.Runtime.V4.App;
using UnityEngine;

namespace AiRougue.Runtime.V4.UI
{
    /// <summary>
    /// V4 五类栏位造句工坊 + 12 格背包 + 清洗液定向解绑 UI（大字号清晰版，按 Tab 打开并自动暂停昼夜倒计时）。
    /// </summary>
    public sealed class V4WorkshopUiController : MonoBehaviour
    {
        [SerializeField] private V4PlainsRunManager runManager;

        private int selectedCarrierIndex;
        private string pendingCleansePhraseId;
        private Vector2 bagScroll;
        private Vector2 slotScroll;

        private Texture2D darkBgTex;
        private Texture2D cardBgTex;
        private GUIStyle panelStyle;
        private GUIStyle cardStyle;
        private GUIStyle headerStyle;
        private GUIStyle normalStyle;
        private GUIStyle warnStyle;
        private GUIStyle lawDiffStyle;
        private GUIStyle buttonStyle;

        private void Awake()
        {
            if (runManager == null) runManager = GetComponent<V4PlainsRunManager>();
        }

        private void OnGUI()
        {
            if (runManager == null || !runManager.IsWorkshopOpen || runManager.Session == null)
            {
                pendingCleansePhraseId = null;
                return;
            }

            EnsureStyles();
            V4SentenceEngine engine = runManager.Session.Engine;
            float w = Mathf.Min(1380f, Screen.width - 28f);
            float h = Mathf.Min(780f, Screen.height - 32f);
            float x = (Screen.width - w) * 0.5f;
            float y = (Screen.height - h) * 0.5f;

            GUI.Box(new Rect(x, y, w, h), GUIContent.none, panelStyle);
            GUI.Label(new Rect(x + 18f, y + 12f, w - 180f, 30f),
                "五类栏位造句工坊（单人暂停中 — 昼夜与毒圈倒计时已冻结）", headerStyle);
            if (GUI.Button(new Rect(x + w - 134f, y + 10f, 118f, 34f), "关闭 [Tab]", buttonStyle))
            {
                runManager.ToggleWorkshop();
                return;
            }

            float col1W = 260f;
            float col3W = 430f;
            float col2W = w - col1W - col3W - 44f;
            float bodyY = y + 54f;
            float bodyH = h - 68f;

            DrawCarrierColumn(new Rect(x + 12f, bodyY, col1W, bodyH), engine);
            DrawSlotsColumn(new Rect(x + 22f + col1W, bodyY, col2W, bodyH), engine);
            DrawBackpackColumn(new Rect(x + 32f + col1W + col2W, bodyY, col3W, bodyH), engine);

            if (!string.IsNullOrEmpty(pendingCleansePhraseId))
            {
                DrawCleanserModal(engine, x + w * 0.5f - 290f, y + h * 0.5f - 190f, 580f, 380f);
            }
        }

        private void DrawCarrierColumn(Rect rect, V4SentenceEngine engine)
        {
            GUI.Box(rect, GUIContent.none, cardStyle);
            GUI.Label(new Rect(rect.x + 12f, rect.y + 10f, rect.width - 24f, 28f), "已装备载体 (1武器+3核心)", headerStyle);

            float cy = rect.y + 44f;
            IReadOnlyList<V4CarrierInstance> carriers = engine.Carriers;
            if (selectedCarrierIndex >= carriers.Count) selectedCarrierIndex = 0;

            for (int i = 0; i < carriers.Count; i++)
            {
                V4CarrierInstance c = carriers[i];
                V4CompiledCarrierPlan p = c.CompiledPlan;
                string tag = c.Def.CarrierType == V4CarrierType.Weapon ? "[武器]" : "[核心]";
                string overload = (p != null && p.IsOverloaded) ? " ⚠过载" : string.Empty;
                string btnText = (i == selectedCarrierIndex ? "▶ " : "") + tag + " " + c.Def.Name + overload;
                if (GUI.Button(new Rect(rect.x + 10f, cy, rect.width - 20f, 44f), btnText, buttonStyle))
                {
                    selectedCarrierIndex = i;
                }
                cy += 50f;
            }

            cy += 14f;
            GUI.Label(new Rect(rect.x + 12f, cy, rect.width - 24f, 24f), "快速切换测试武器：", normalStyle);
            cy += 28f;
            if (GUI.Button(new Rect(rect.x + 10f, cy, rect.width - 20f, 36f), "切换：双生短刃 (2扳机)", buttonStyle))
            {
                runManager.SwapWeaponCarrierForMvp("carrier_twin_daggers");
                selectedCarrierIndex = 0;
            }
            cy += 42f;
            if (GUI.Button(new Rect(rect.x + 10f, cy, rect.width - 20f, 36f), "切换：星陨长弓 (2乘区)", buttonStyle))
            {
                runManager.SwapWeaponCarrierForMvp("carrier_starfall_bow");
                selectedCarrierIndex = 0;
            }
            cy += 48f;
            GUI.Label(new Rect(rect.x + 12f, cy, rect.width - 24f, 24f), "50分钟长局存档点：", normalStyle);
            cy += 28f;
            if (GUI.Button(new Rect(rect.x + 10f, cy, rect.width - 20f, 36f), "保存当前局内进度", buttonStyle))
            {
                runManager.SaveAutoCheckpoint();
            }
            cy += 42f;
            GUI.enabled = runManager.HasAutoCheckpoint();
            if (GUI.Button(new Rect(rect.x + 10f, cy, rect.width - 20f, 36f), "读取上次夜Boss存档", buttonStyle))
            {
                runManager.TryLoadAutoCheckpoint();
            }
            GUI.enabled = true;
        }

        private void DrawSlotsColumn(Rect rect, V4SentenceEngine engine)
        {
            GUI.Box(rect, GUIContent.none, cardStyle);
            if (engine.Carriers.Count == 0) return;

            V4CarrierInstance c = engine.Carriers[selectedCarrierIndex];
            V4CompiledCarrierPlan plan = c.CompiledPlan;

            GUI.Label(new Rect(rect.x + 12f, rect.y + 10f, rect.width - 24f, 28f),
                c.Def.Name + "  (" + plan.EffectiveExecMode + " 模式)", headerStyle);

            string capLine = string.Format("规则复杂度负载：{0} / {1}（基础 {2} + 代价提供 {3}）",
                plan.TotalComplexity, plan.AvailableCapacity, c.Def.BaseCapacity, plan.AvailableCapacity - c.Def.BaseCapacity);
            GUI.Label(new Rect(rect.x + 12f, rect.y + 40f, rect.width - 24f, 26f), capLine, plan.IsOverloaded ? warnStyle : normalStyle);

            // 实时局部独立乘区公式预览（仅作用于本载体）
            float scrollTop = 98f;
            if (plan.Effects.Count > 0)
            {
                V4DamageBreakdown bd;
                float est = plan.EvaluateEffectOutput(
                    0,
                    runManager.Session.PlayerState.LocalAdditiveBonus,
                    engine.Leveling.Level,
                    V4Element.Poison,
                    V4Element.None,
                    engine.SafetyGuard.TotalActiveSummons,
                    out bd);
                GUI.Label(new Rect(rect.x + 12f, rect.y + 66f, rect.width - 24f, 24f),
                    string.Format("槽A公式预览：基础 {0:0.#} × 成长 {1:0.00} × 元素 {2:0.00} × 共鸣 {3:0.00} × 法则 {4:0.00} = {5:0.#}",
                        bd.BaseEffectValue, bd.GrowthMultiplier, bd.ElementalMultiplier, bd.ResonanceMultiplier, bd.LawScaleFactor, est),
                    lawDiffStyle);
                scrollTop = 122f;
            }

            if (plan.IsOverloaded)
            {
                GUI.Label(new Rect(rect.x + 12f, rect.y + (scrollTop - 26f), rect.width - 24f, 26f), "⚠ " + plan.ValidationError, warnStyle);
                scrollTop += 26f;
            }

            // 若装配了因果链式律 (L_CHAIN_LINK)，允许玩家直接点选指定链接的下一个载体
            if (plan.SlotAChainEligible && engine.Carriers.Count > 1)
            {
                V4CarrierInstance linked = engine.FindCarrier(c.LinkedCarrierInstanceId);
                string linkedName = linked != null ? linked.Def.Name : "未指定";
                if (GUI.Button(new Rect(rect.x + 12f, rect.y + scrollTop - 4f, rect.width - 24f, 32f),
                    "因果链目标载体：" + linkedName + "（点击切换）", buttonStyle))
                {
                    CycleLinkedCarrier(engine, c);
                }
                scrollTop += 36f;
            }

            slotScroll = GUI.BeginScrollView(
                new Rect(rect.x + 8f, rect.y + scrollTop, rect.width - 16f, rect.height - scrollTop - 10f),
                slotScroll,
                new Rect(0f, 0f, rect.width - 38f, 920f));

            float sy = 6f;
            sy = DrawAffixCategoryBlock(sy, rect.width - 42f, "1. 触发扳机 (上限 " + c.Def.TriggerSlots + ")", V4SlotCategory.Trigger, c, c.Triggers, engine);
            sy = DrawAffixCategoryBlock(sy, rect.width - 42f, "2. 触发效果 (上限 " + c.Def.EffectSlots + ")", V4SlotCategory.Effect, c, c.Effects, engine);
            sy = DrawAffixCategoryBlock(sy, rect.width - 42f, "3. 独立乘区 [仅作用于本载体] (上限 " + c.Def.MultiplierSlots + ")", V4SlotCategory.Multiplier, c, c.Multipliers, engine);
            sy = DrawAffixCategoryBlock(sy, rect.width - 42f, "4. 限制与代价 (上限 " + c.Def.CostSlots + ")", V4SlotCategory.Cost, c, c.Costs, engine);

            GUI.Label(new Rect(6f, sy, rect.width - 48f, 26f), "5. 自定义法则 (上限 " + c.Def.LawSlots + ")", headerStyle);
            sy += 30f;
            if (c.Laws.Count == 0)
            {
                GUI.Label(new Rect(14f, sy, rect.width - 54f, 24f), "(空槽 — 通过法则祭坛试炼或夜 Boss 获取)", normalStyle);
                sy += 28f;
            }
            else
            {
                for (int i = 0; i < plan.PatchTraces.Count; i++)
                {
                    V4PatchTrace pt = plan.PatchTraces[i];
                    string overwritten = pt.WasOverwritten ? " [⚠已被 " + pt.OverwrittenByLawId + " 覆盖]" : " [生效]";
                    GUI.Label(new Rect(12f, sy, rect.width - 138f, 48f),
                        string.Format("★ {0} (P={1}): {2}  [{3} → {4}]{5}",
                            pt.LawName, pt.Priority, pt.PatchTarget, pt.BeforeValue, pt.AfterValue, overwritten),
                        pt.WasOverwritten ? warnStyle : lawDiffStyle);
                    if (i < c.Laws.Count)
                    {
                        if (GUI.Button(new Rect(rect.width - 120f, sy + 6f, 76f, 30f), "卸下", buttonStyle))
                        {
                            string err;
                            if (!engine.TryUnequipLawToBag(c.InstanceId, c.Laws[i].RuntimeId, out err))
                            {
                                runManager.ShowToast(err, 2.2f);
                            }
                            break;
                        }
                    }
                    sy += 54f;
                }
            }

            GUI.EndScrollView();
        }

        private static void CycleLinkedCarrier(V4SentenceEngine engine, V4CarrierInstance source)
        {
            List<V4CarrierInstance> others = new List<V4CarrierInstance>(3);
            for (int i = 0; i < engine.Carriers.Count; i++)
            {
                if (engine.Carriers[i].InstanceId != source.InstanceId) others.Add(engine.Carriers[i]);
            }
            if (others.Count == 0) return;

            int curIdx = -1;
            for (int i = 0; i < others.Count; i++)
            {
                if (others[i].InstanceId == source.LinkedCarrierInstanceId) { curIdx = i; break; }
            }
            string nextId = others[(curIdx + 1) % others.Count].InstanceId;
            engine.SetLinkedCarrier(source.InstanceId, nextId);
        }

        private float DrawAffixCategoryBlock(
            float sy,
            float width,
            string title,
            V4SlotCategory category,
            V4CarrierInstance carrier,
            List<V4EquippedAffix> list,
            V4SentenceEngine engine)
        {
            GUI.Label(new Rect(6f, sy, width, 26f), title, headerStyle);
            sy += 30f;
            if (list.Count == 0)
            {
                GUI.Label(new Rect(14f, sy, width - 16f, 24f), "(空槽)", normalStyle);
                return sy + 30f;
            }

            for (int i = 0; i < list.Count; i++)
            {
                V4EquippedAffix eq = list[i];
                bool isBound = !string.IsNullOrEmpty(eq.BoundGroupId);
                string boundMark = isBound ? "[强绑定:" + eq.SourcePhraseId + "] " : string.Empty;
                GUI.Label(new Rect(12f, sy, width - 116f, 42f), boundMark + eq.Def.Name + " — " + eq.Def.Description, normalStyle);
                if (isBound)
                {
                    if (GUI.Button(new Rect(width - 102f, sy + 2f, 98f, 30f), "整组卸下", buttonStyle))
                    {
                        string err;
                        if (!engine.TryUnequipBoundGroupToBag(carrier.InstanceId, eq.BoundGroupId, out err))
                        {
                            runManager.ShowToast(err, 2.2f);
                        }
                        break;
                    }
                }
                else
                {
                    if (GUI.Button(new Rect(width - 82f, sy + 2f, 78f, 30f), "卸下", buttonStyle))
                    {
                        string err;
                        if (!engine.TryUnequipSingleAffixToBag(carrier.InstanceId, category, eq.RuntimeId, out err))
                        {
                            runManager.ShowToast(err, 2.2f);
                        }
                        break;
                    }
                }
                sy += 46f;
            }

            return sy + 12f;
        }

        private void DrawBackpackColumn(Rect rect, V4SentenceEngine engine)
        {
            V4Inventory bag = engine.Inventory;
            GUI.Box(rect, GUIContent.none, cardStyle);
            GUI.Label(new Rect(rect.x + 12f, rect.y + 10f, rect.width - 24f, 28f),
                string.Format("背包 ({0}/{1} 格)   金币：{2}", bag.UsedSlots, bag.MaxSlots, runManager.Session.PlayerState.Gold),
                headerStyle);

            bool hasCleanser = FindFirstCleanserId(bag) != null;
            V4CarrierInstance targetCarrier = engine.Carriers.Count > 0 ? engine.Carriers[selectedCarrierIndex] : null;

            bagScroll = GUI.BeginScrollView(
                new Rect(rect.x + 8f, rect.y + 44f, rect.width - 16f, rect.height - 54f),
                bagScroll,
                new Rect(0f, 0f, rect.width - 38f, Mathf.Max(260f, bag.Entries.Count * 108f)));

            float by = 4f;
            for (int i = 0; i < bag.Entries.Count; i++)
            {
                V4BagEntry e = bag.Entries[i];
                GUI.Box(new Rect(4f, by, rect.width - 46f, 98f), GUIContent.none, panelStyle);
                string kindStr = FormatEntryKind(e);
                GUI.Label(new Rect(12f, by + 6f, rect.width - 62f, 26f),
                    string.Format("{0} {1} ({2}格)", kindStr, e.DisplayName, e.SlotSize), headerStyle);
                GUI.Label(new Rect(12f, by + 34f, rect.width - 62f, 24f), "溯源: " + e.OriginTrace, normalStyle);

                float bx = 12f;
                if (e.Kind != V4BagEntryKind.Cleanser && e.Kind != V4BagEntryKind.PureCleanser && targetCarrier != null)
                {
                    if (GUI.Button(new Rect(bx, by + 62f, 82f, 30f), "装备", buttonStyle))
                    {
                        string err;
                        if (!engine.TryEquipFromBag(e.EntryId, targetCarrier.InstanceId, out err))
                        {
                            runManager.ShowToast("无法装备：" + err, 2.5f);
                        }
                        break;
                    }
                    bx += 88f;
                }

                if (e.Kind == V4BagEntryKind.BoundPhrase)
                {
                    GUI.enabled = hasCleanser;
                    if (GUI.Button(new Rect(bx, by + 62f, 106f, 30f), hasCleanser ? "清洗解绑" : "缺清洗液", buttonStyle))
                    {
                        pendingCleansePhraseId = e.EntryId;
                    }
                    GUI.enabled = true;
                    bx += 112f;
                }

                if (e.Kind != V4BagEntryKind.Cleanser && e.Kind != V4BagEntryKind.PureCleanser)
                {
                    if (GUI.Button(new Rect(bx, by + 62f, 102f, 30f), "拆解换金", buttonStyle))
                    {
                        int gold;
                        if (bag.TrySalvageEntry(e.EntryId, out gold))
                        {
                            runManager.Session.PlayerState.Gold += gold;
                            runManager.ShowToast("已拆解 " + e.DisplayName + "，获得 +" + gold + " 金币", 2.0f);
                        }
                        break;
                    }
                }

                by += 104f;
            }

            GUI.EndScrollView();
        }

        private void DrawCleanserModal(V4SentenceEngine engine, float x, float y, float w, float h)
        {
            V4Inventory bag = engine.Inventory;
            V4BagEntry phrase = bag.FindEntry(pendingCleansePhraseId);
            string cleanserId = FindFirstCleanserId(bag);
            if (phrase == null || cleanserId == null)
            {
                pendingCleansePhraseId = null;
                return;
            }

            GUI.Box(new Rect(x, y, w, h), GUIContent.none, panelStyle);
            GUI.Label(new Rect(x + 18f, y + 14f, w - 36f, 28f), "清洗液定向解绑 — " + phrase.DisplayName, headerStyle);
            GUI.Label(new Rect(x + 18f, y + 48f, w - 36f, 48f),
                "选择要【永久销毁】的 1 个词条（消耗 1 瓶清洗液），其余词条将解除绑定成为自由单字：",
                warnStyle);

            float py = y + 104f;
            for (int i = 0; i < phrase.BoundAffixes.Count; i++)
            {
                V4AffixDef a = phrase.BoundAffixes[i];
                if (GUI.Button(new Rect(x + 18f, py, w - 36f, 52f),
                    "销毁 [" + a.Name + "] (" + a.Category + ") — 解绑其余 " + (phrase.BoundAffixes.Count - 1) + " 个词条",
                    buttonStyle))
                {
                    List<V4BagEntry> freed;
                    string destroyedName, err;
                    if (bag.TryCleanseBoundPhrase(phrase.EntryId, cleanserId, i, out freed, out destroyedName, out err))
                    {
                        runManager.ShowToast("清洗成功！已销毁[" + destroyedName + "]，解绑获得 " + freed.Count + " 个自由词条！", 3.0f);
                    }
                    else
                    {
                        runManager.ShowToast("清洗失败：" + err, 2.2f);
                    }
                    pendingCleansePhraseId = null;
                    return;
                }
                py += 60f;
            }

            if (GUI.Button(new Rect(x + w - 126f, y + h - 48f, 108f, 36f), "取消", buttonStyle))
            {
                pendingCleansePhraseId = null;
            }
        }

        private static string FindFirstCleanserId(V4Inventory bag)
        {
            for (int i = 0; i < bag.Entries.Count; i++)
            {
                V4BagEntryKind k = bag.Entries[i].Kind;
                if (k == V4BagEntryKind.Cleanser || k == V4BagEntryKind.PureCleanser) return bag.Entries[i].EntryId;
            }
            return null;
        }

        private static string FormatEntryKind(V4BagEntry e)
        {
            switch (e.Kind)
            {
                case V4BagEntryKind.SingleAffix: return "[" + e.SingleAffix.Category + "]";
                case V4BagEntryKind.BoundPhrase: return "[强绑定词组]";
                case V4BagEntryKind.Law: return "[★法则]";
                case V4BagEntryKind.PureCleanser: return "[高纯清洗液]";
                default: return "[清洗液]";
            }
        }

        private void EnsureStyles()
        {
            if (panelStyle != null) return;
            darkBgTex = new Texture2D(1, 1);
            darkBgTex.SetPixel(0, 0, new Color(0.06f, 0.08f, 0.12f, 0.94f));
            darkBgTex.Apply();

            cardBgTex = new Texture2D(1, 1);
            cardBgTex.SetPixel(0, 0, new Color(0.10f, 0.13f, 0.18f, 0.92f));
            cardBgTex.Apply();

            panelStyle = new GUIStyle(GUI.skin.box);
            panelStyle.normal.background = darkBgTex;
            cardStyle = new GUIStyle(GUI.skin.box);
            cardStyle.normal.background = cardBgTex;

            headerStyle = new GUIStyle(GUI.skin.label) { fontSize = 18, fontStyle = FontStyle.Bold };
            headerStyle.normal.textColor = new Color(0.99f, 0.95f, 0.84f);

            normalStyle = new GUIStyle(GUI.skin.label) { fontSize = 15, wordWrap = true };
            normalStyle.normal.textColor = new Color(0.92f, 0.94f, 0.98f);

            warnStyle = new GUIStyle(GUI.skin.label) { fontSize = 15, fontStyle = FontStyle.Bold, wordWrap = true };
            warnStyle.normal.textColor = new Color(1f, 0.50f, 0.30f);

            lawDiffStyle = new GUIStyle(GUI.skin.label) { fontSize = 15, fontStyle = FontStyle.Bold, wordWrap = true };
            lawDiffStyle.normal.textColor = new Color(0.88f, 0.62f, 1f);

            buttonStyle = new GUIStyle(GUI.skin.button) { fontSize = 15, fontStyle = FontStyle.Bold };
        }
    }
}
