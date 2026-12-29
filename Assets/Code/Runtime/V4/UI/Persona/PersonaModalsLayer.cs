using System;
using System.Collections.Generic;
using AiRougue.Core.V4.Data;
using AiRougue.Core.V4.Engine;
using AiRougue.Core.V4.Expansion;
using AiRougue.Core.V4.OpenWorld;
using AiRougue.Core.V4.Story;
using AiRougue.Runtime.V4.App;
using UnityEngine;
using UnityEngine.UI;

namespace AiRougue.Runtime.V4.UI.Persona
{
    /// <summary>
    /// Persona 风格四大交互弹窗层（纯程序化 UGUI，按需脏标记刷新，零每帧重建 GC）：
    /// 1. 造句工坊 [Tab]（4 载体切换 + 锁定武器专属器铭切换 + 5 类词槽 + 公式预览 + 因果链目标 + 12 格背包 + 浣字露定向解绑）
    /// 2. 生态书车商店（清洗液 + 3 词条 + 1 秘宝 + 1 本武器专属器铭 + 1 核心技能图纸）
    /// 3. 三选一秘仪卡（升级 3 选 1 赐福 & 法则祭坛/夜审 3 选 1 自定义法则）
    /// 4. 校勘记 [J]（六枚古字与残忆、勇者洛恩试炼笔记、战斗溯源、快捷测试按钮）
    /// </summary>
    public sealed class PersonaModalsLayer
    {
        private readonly V4PlainsRunManager runManager;

        // 1. Workshop
        private readonly GameObject workshopGo;
        private PersonaSkewGraphic workshopBg;
        private PersonaSkewGraphic workshopRibbon;
        private RectTransform wsCarrierListRt;
        private RectTransform wsSlotContentRt;
        private RectTransform wsBagContentRt;
        private Text wsBagHeaderText;
        private GameObject wsCleanseOverlayGo;
        private RectTransform wsCleanseContentRt;
        private int selectedCarrierIndex;
        private string pendingCleansePhraseId;
        private bool workshopDirty = true;

        // 2. Shop
        private readonly GameObject shopGo;
        private PersonaSkewGraphic shopBg;
        private PersonaSkewGraphic shopRibbon;
        private Text shopTitleText;
        private RectTransform shopContentRt;
        private V4ActiveShopModal lastShopRef;
        private bool shopDirty = true;

        // 3. 3-Choice Arcana (Boon / Law)
        private readonly GameObject arcanaGo;
        private PersonaSkewGraphic arcanaBg;
        private PersonaSkewGraphic arcanaRibbon;
        private Text arcanaTitleText;
        private Button arcanaSkipBtn;
        private RectTransform arcanaCardsRowRt;
        private object lastOfferRef;

        // 4. Codex
        private readonly GameObject codexGo;
        private PersonaSkewGraphic codexBg;
        private PersonaSkewGraphic codexRibbon;
        private RectTransform codexContentRt;
        private bool codexDirty = true;

        private PersonaPalette activePal = PersonaUiTheme.P3R;

        public PersonaModalsLayer(Transform canvasRoot, V4PlainsRunManager manager)
        {
            runManager = manager;
            workshopGo = BuildWorkshopModal(canvasRoot);
            shopGo = BuildShopModal(canvasRoot);
            arcanaGo = BuildArcanaModal(canvasRoot);
            codexGo = BuildCodexModal(canvasRoot);
        }

        public void MarkAllDirty()
        {
            workshopDirty = true;
            shopDirty = true;
            codexDirty = true;
        }

        public void Tick(PersonaPalette pal)
        {
            if (runManager == null) return;
            activePal = pal;

            // 1. Codex（标题页和局内都可开）
            bool showCodex = runManager.IsCodexOpen;
            if (codexGo.activeSelf != showCodex)
            {
                codexGo.SetActive(showCodex);
                if (showCodex)
                {
                    codexDirty = true;
                    UiTween.AnimateModalOpen(codexGo, codexBg.rectTransform);
                }
            }
            if (showCodex && codexDirty)
            {
                codexDirty = false;
                RebuildCodex(pal);
            }

            if (runManager.Session == null || runManager.IsStartMenuOpen)
            {
                if (workshopGo.activeSelf) workshopGo.SetActive(false);
                if (shopGo.activeSelf) shopGo.SetActive(false);
                if (arcanaGo.activeSelf) arcanaGo.SetActive(false);
                return;
            }

            // 2. Workshop
            bool showWs = runManager.IsWorkshopOpen;
            if (workshopGo.activeSelf != showWs)
            {
                workshopGo.SetActive(showWs);
                if (showWs)
                {
                    pendingCleansePhraseId = null;
                    workshopDirty = true;
                    UiTween.AnimateModalOpen(workshopGo, workshopBg.rectTransform);
                }
            }
            if (showWs && workshopDirty)
            {
                workshopDirty = false;
                RebuildWorkshop(pal);
            }

            // 3. Shop
            bool showShop = runManager.ActiveShop != null;
            if (shopGo.activeSelf != showShop)
            {
                shopGo.SetActive(showShop);
                if (showShop)
                {
                    shopDirty = true;
                    UiTween.AnimateModalOpen(shopGo, shopBg.rectTransform);
                }
            }
            if (showShop && (shopDirty || lastShopRef != runManager.ActiveShop))
            {
                lastShopRef = runManager.ActiveShop;
                shopDirty = false;
                RebuildShop(pal);
            }

            // 4. Arcana (Boon 优先于 Law)
            object activeOffer = (object)runManager.PendingBoonOffer ?? runManager.PendingLawOffer;
            bool showArcana = activeOffer != null;
            if (arcanaGo.activeSelf != showArcana)
            {
                arcanaGo.SetActive(showArcana);
                if (showArcana) UiTween.AnimateModalOpen(arcanaGo, arcanaBg.rectTransform);
            }
            if (showArcana && lastOfferRef != activeOffer)
            {
                lastOfferRef = activeOffer;
                RebuildArcana(pal);
                UiTween.StaggerPopChildren(arcanaCardsRowRt, 0.065f, 3);
            }
            else if (!showArcana)
            {
                lastOfferRef = null;
            }
        }

        // ==================== 1. WORKSHOP ====================
        private GameObject BuildWorkshopModal(Transform parent)
        {
            RectTransform root = PersonaUiFactory.CreateRect("WorkshopModal", parent);
            PersonaUiFactory.Stretch(root);
            PersonaUiFactory.CreateSolidImage("Dim", root, new Color(0.005f, 0.008f, 0.018f, 0.86f));

            workshopBg = PersonaUiFactory.CreateSkewPanel("WsFrame", root, PersonaUiTheme.P5R.Bg, 10f, 1.6f, PersonaUiTheme.P5R.Border, new Vector2(8f, -8f), Color.black);
            RectTransform frame = workshopBg.rectTransform;
            frame.anchorMin = new Vector2(0.5f, 0.5f);
            frame.anchorMax = new Vector2(0.5f, 0.5f);
            frame.sizeDelta = new Vector2(1740f, 920f);

            workshopRibbon = CreateTopHairline("WsRibbon", frame, PersonaUiTheme.P5R.Accent);

            Text title = PersonaUiFactory.CreateText("WsTitle", frame, "五类栏位活字造句工坊  //  单人暂停中（昼夜与蚀环计时已冻结）", 22, PersonaUiTheme.P5R.Text, TextAnchor.MiddleLeft, FontStyle.Bold);
            title.rectTransform.anchorMin = new Vector2(0f, 1f);
            title.rectTransform.anchorMax = new Vector2(1f, 1f);
            title.rectTransform.pivot = new Vector2(0f, 1f);
            title.rectTransform.anchoredPosition = new Vector2(26f, -14f);
            title.rectTransform.sizeDelta = new Vector2(-220f, 34f);

            Button closeBtn = PersonaUiFactory.CreateSkewButton("WsClose", frame, "关闭 [Tab]", 15, PersonaUiTheme.P5R.BgCard, PersonaUiTheme.P5R.Accent, PersonaUiTheme.P5R.Accent, () => runManager.ToggleWorkshop(), 8f, 1.5f);
            RectTransform cRt = closeBtn.GetComponent<RectTransform>();
            cRt.anchorMin = new Vector2(1f, 1f);
            cRt.anchorMax = new Vector2(1f, 1f);
            cRt.pivot = new Vector2(1f, 1f);
            cRt.anchoredPosition = new Vector2(-22f, -12f);
            cRt.sizeDelta = new Vector2(150f, 38f);

            // 左栏：4 载体 + 存档
            PersonaSkewGraphic colLeft = PersonaUiFactory.CreateSkewPanel("ColLeft", frame, PersonaUiTheme.P5R.BgDeep, 6f, 1.2f, PersonaUiTheme.P5R.BorderSubtle);
            colLeft.rectTransform.anchorMin = new Vector2(0f, 0f);
            colLeft.rectTransform.anchorMax = new Vector2(0f, 1f);
            colLeft.rectTransform.offsetMin = new Vector2(20f, 20f);
            colLeft.rectTransform.offsetMax = new Vector2(340f, -64f);
            ScrollRect srLeft = PersonaUiFactory.CreateScrollView("CarrierScroll", colLeft.transform, out wsCarrierListRt, 10f);
            PersonaUiFactory.Stretch(srLeft.GetComponent<RectTransform>(), 8f, 8f, 8f, 8f);

            // 中栏：器铭切换 + 槽位
            PersonaSkewGraphic colMid = PersonaUiFactory.CreateSkewPanel("ColMid", frame, PersonaUiTheme.P5R.BgDeep, 6f, 1.2f, PersonaUiTheme.P5R.BorderSubtle);
            colMid.rectTransform.anchorMin = new Vector2(0f, 0f);
            colMid.rectTransform.anchorMax = new Vector2(1f, 1f);
            colMid.rectTransform.offsetMin = new Vector2(354f, 20f);
            colMid.rectTransform.offsetMax = new Vector2(-530f, -64f);
            ScrollRect srMid = PersonaUiFactory.CreateScrollView("SlotScroll", colMid.transform, out wsSlotContentRt, 8f);
            PersonaUiFactory.Stretch(srMid.GetComponent<RectTransform>(), 10f, 10f, 10f, 10f);

            // 右栏：12 格活字箱
            PersonaSkewGraphic colRight = PersonaUiFactory.CreateSkewPanel("ColRight", frame, PersonaUiTheme.P5R.BgDeep, 6f, 1.2f, PersonaUiTheme.P5R.BorderSubtle);
            colRight.rectTransform.anchorMin = new Vector2(1f, 0f);
            colRight.rectTransform.anchorMax = new Vector2(1f, 1f);
            colRight.rectTransform.offsetMin = new Vector2(-516f, 20f);
            colRight.rectTransform.offsetMax = new Vector2(-20f, -64f);

            wsBagHeaderText = PersonaUiFactory.CreateText("BagHdr", colRight.transform, "活字木箱 (0/12)", 17, PersonaUiTheme.P5R.Gold, TextAnchor.MiddleLeft, FontStyle.Bold);
            wsBagHeaderText.rectTransform.anchorMin = new Vector2(0f, 1f);
            wsBagHeaderText.rectTransform.anchorMax = new Vector2(1f, 1f);
            wsBagHeaderText.rectTransform.pivot = new Vector2(0.5f, 1f);
            wsBagHeaderText.rectTransform.anchoredPosition = new Vector2(0f, -8f);
            wsBagHeaderText.rectTransform.sizeDelta = new Vector2(-24f, 30f);

            ScrollRect srRight = PersonaUiFactory.CreateScrollView("BagScroll", colRight.transform, out wsBagContentRt, 8f);
            PersonaUiFactory.Stretch(srRight.GetComponent<RectTransform>(), 8f, 10f, 8f, 44f);

            // 清洗液二级弹窗
            RectTransform cleanseRoot = PersonaUiFactory.CreateRect("CleanseModal", frame);
            PersonaUiFactory.Stretch(cleanseRoot);
            PersonaUiFactory.CreateSolidImage("CleanseDim", cleanseRoot, new Color(0f, 0f, 0f, 0.80f));
            PersonaSkewGraphic cCard = PersonaUiFactory.CreateSkewPanel("CleanseCard", cleanseRoot, PersonaUiTheme.P5R.Bg, 10f, 1.6f, PersonaUiTheme.P5R.Border, new Vector2(8f, -8f), Color.black);
            cCard.rectTransform.anchorMin = new Vector2(0.5f, 0.5f);
            cCard.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            cCard.rectTransform.sizeDelta = new Vector2(720f, 460f);
            CreateTopHairline("CleanseRibbon", cCard.rectTransform, PersonaUiTheme.P5R.Accent);
            ScrollRect srCleanse = PersonaUiFactory.CreateScrollView("CleanseScroll", cCard.transform, out wsCleanseContentRt, 10f);
            PersonaUiFactory.Stretch(srCleanse.GetComponent<RectTransform>(), 16f, 16f, 16f, 18f);
            wsCleanseOverlayGo = cleanseRoot.gameObject;
            wsCleanseOverlayGo.SetActive(false);

            root.gameObject.SetActive(false);
            return root.gameObject;
        }

        private void RebuildWorkshop(PersonaPalette pal)
        {
            V4OpenWorldSession session = runManager.Session;
            V4SentenceEngine engine = session.Engine;
            V4RunBuildState build = session.BuildState;
            workshopBg.Configure(pal.Bg, 10f, 1.6f, pal.Border, new Vector2(8f, -8f), Color.black);
            if (workshopRibbon != null) workshopRibbon.Configure(pal.Accent, 8f);

            // 左栏
            PersonaUiFactory.ClearChildren(wsCarrierListRt);
            AddSectionHeader(wsCarrierListRt, "已装备载体 (1锁定武器+3核心)", pal.Gold);

            IReadOnlyList<V4CarrierInstance> carriers = engine.Carriers;
            if (selectedCarrierIndex >= carriers.Count) selectedCarrierIndex = 0;
            for (int i = 0; i < carriers.Count; i++)
            {
                int idx = i;
                V4CarrierInstance c = carriers[i];
                bool isSel = i == selectedCarrierIndex;
                string tag = c.Def.CarrierType == V4CarrierType.Weapon ? "[🔒武器] " : "[核心] ";
                string warn = (c.CompiledPlan != null && c.CompiledPlan.IsOverloaded) ? " ⚠过载" : string.Empty;
                Button b = PersonaUiFactory.CreateSkewButton("Car_" + i, wsCarrierListRt, (isSel ? "▶ " : "") + tag + c.Def.Name + warn, 15,
                    isSel ? Color.Lerp(pal.BgCard, pal.Accent, 0.14f) : pal.BgCard,
                    isSel ? pal.Text : pal.TextMuted,
                    isSel ? pal.Accent : pal.BorderSubtle,
                    () => { selectedCarrierIndex = idx; workshopDirty = true; }, 8f, isSel ? 1.8f : 1.0f);
                AddLayoutHeight(b.gameObject, 52f);
            }

            AddSectionHeader(wsCarrierListRt, "本局秘宝 (" + build.OwnedRelics.Count + ")", pal.AccentBright);
            if (build.OwnedRelics.Count == 0)
            {
                AddInfoText(wsCarrierListRt, "暂无秘宝（商店 / 精英 / 夜审 / 升级可获取）", pal.TextMuted, 36f);
            }
            else
            {
                foreach (string rid in build.OwnedRelics)
                {
                    V4RelicDef r = V4ExpansionCatalog.GetRelic(rid);
                    if (r != null) AddInfoText(wsCarrierListRt, r.Icon + " " + r.Name + "：" + r.Description, pal.Text, 44f);
                }
            }

            AddSectionHeader(wsCarrierListRt, "长局存档点", pal.TextMuted);
            Button saveBtn = PersonaUiFactory.CreateSkewButton("SaveCk", wsCarrierListRt, "保存当前局内进度", 14, pal.BgCard, Color.white, pal.Border, () => runManager.SaveAutoCheckpoint(), 8f, 1.5f);
            AddLayoutHeight(saveBtn.gameObject, 40f);
            Button loadBtn = PersonaUiFactory.CreateSkewButton("LoadCk", wsCarrierListRt, "读取夜审存档", 14, pal.BgCard, Color.white, pal.Border, () => { runManager.TryLoadAutoCheckpoint(); workshopDirty = true; }, 8f, 1.5f);
            loadBtn.interactable = runManager.HasAutoCheckpoint();
            AddLayoutHeight(loadBtn.gameObject, 40f);

            // 中栏
            PersonaUiFactory.ClearChildren(wsSlotContentRt);
            if (carriers.Count > 0)
            {
                V4CarrierInstance cur = carriers[selectedCarrierIndex];
                V4CompiledCarrierPlan plan = cur.CompiledPlan;
                AddSectionHeader(wsSlotContentRt, cur.Def.Name + "  (" + plan.EffectiveExecMode + " 模式)  |  负载 " + plan.TotalComplexity + "/" + plan.AvailableCapacity, plan.IsOverloaded ? pal.Danger : pal.Gold);

                if (plan.IsOverloaded)
                {
                    AddInfoText(wsSlotContentRt, "⚠ 过载拦截：" + plan.ValidationError, pal.Danger, 28f);
                }

                // 锁定武器专属器铭（普攻形态改写）切换栏
                if (cur.Def.CarrierType == V4CarrierType.Weapon)
                {
                    AddSectionHeader(wsSlotContentRt, "★ 器铭 · 普攻形态改写（本武器锁定，已解锁 " + build.UnlockedWeaponMods.Count + "/3）", pal.Gold);
                    List<V4WeaponModDef> mods = V4ExpansionCatalog.GetWeaponModsForCarrier(cur.Def.Id);
                    bool isDefault = string.IsNullOrEmpty(build.ActiveWeaponModId);
                    Button defBtn = PersonaUiFactory.CreateSkewButton("Mod_Default", wsSlotContentRt,
                        (isDefault ? "▶ " : "") + "【原式普攻】基础攻击形态", 14,
                        isDefault ? Color.Lerp(pal.BgCard, pal.Accent, 0.14f) : pal.BgCard,
                        isDefault ? pal.Text : pal.TextMuted,
                        isDefault ? pal.Accent : pal.BorderSubtle,
                        () => { runManager.EquipWeaponMod(string.Empty); workshopDirty = true; }, 8f, isDefault ? 1.8f : 1.0f);
                    AddLayoutHeight(defBtn.gameObject, 38f);

                    for (int m = 0; m < mods.Count; m++)
                    {
                        V4WeaponModDef wm = mods[m];
                        bool unlocked = build.UnlockedWeaponMods.Contains(wm.Id);
                        bool equipped = build.ActiveWeaponModId == wm.Id;
                        string capturedModId = wm.Id;
                        string label = (equipped ? "▶ " : "") + wm.Icon + " 【" + wm.Name + "】(" + wm.Tag + ") — " + (unlocked ? wm.Description : "未解锁 · 商店/精英/夜审/升级领悟");
                        Button mb = PersonaUiFactory.CreateSkewButton("Mod_" + wm.Id, wsSlotContentRt, label, 13,
                            equipped ? Color.Lerp(pal.BgCard, pal.Accent, 0.14f) : pal.BgCard,
                            unlocked ? (equipped ? pal.Text : pal.TextMuted) : pal.TextMuted,
                            equipped ? pal.Accent : pal.BorderSubtle,
                            () => { runManager.EquipWeaponMod(capturedModId); workshopDirty = true; }, 8f, equipped ? 1.8f : 1.0f);
                        mb.interactable = unlocked;
                        AddLayoutHeight(mb.gameObject, 48f);
                    }
                }

                // 实时公式预览
                if (plan.Effects.Count > 0)
                {
                    V4DamageBreakdown bd;
                    float est = plan.EvaluateEffectOutput(0, session.PlayerState.LocalAdditiveBonus + session.PlayerState.DynamicDamageBonus, engine.Leveling.Level, V4Element.Poison, V4Element.None, engine.SafetyGuard.TotalActiveSummons, out bd,
                        session.PlayerState.Gold, build.ComboCount, Time.time < build.CastFlowUntil, build.HasRelic("R_OATH_SEAL"));
                    AddInfoText(wsSlotContentRt,
                        string.Format("槽A伤害预览：基础 {0:0.#} × 成长 {1:0.00} × 元素 {2:0.00} × 共鸣 {3:0.00} × 法则 {4:0.00} = {5:0.#}",
                            bd.BaseEffectValue, bd.GrowthMultiplier, bd.ElementalMultiplier, bd.ResonanceMultiplier, bd.LawScaleFactor, est),
                        pal.Contrast, 32f);
                }

                if (plan.SlotAChainEligible && carriers.Count > 1)
                {
                    V4CarrierInstance linked = engine.FindCarrier(cur.LinkedCarrierInstanceId);
                    Button linkBtn = PersonaUiFactory.CreateSkewButton("ChainLink", wsSlotContentRt,
                        "因果链目标载体：" + (linked != null ? linked.Def.Name : "未指定") + "（点击切换）", 14, pal.BgCard, pal.Gold, pal.Gold,
                        () => { CycleLinkedCarrier(engine, cur); workshopDirty = true; }, 8f, 1.5f);
                    AddLayoutHeight(linkBtn.gameObject, 38f);
                }

                BuildAffixSlotGroup(wsSlotContentRt, "1. 起 · 触发扳机 (上限 " + cur.Def.TriggerSlots + ")", V4SlotCategory.Trigger, cur, cur.Triggers, engine, pal);
                BuildAffixSlotGroup(wsSlotContentRt, "2. 承 · 触发效果 (上限 " + cur.Def.EffectSlots + ")", V4SlotCategory.Effect, cur, cur.Effects, engine, pal);
                BuildAffixSlotGroup(wsSlotContentRt, "3. 转 · 独立乘区 (上限 " + cur.Def.MultiplierSlots + ")", V4SlotCategory.Multiplier, cur, cur.Multipliers, engine, pal);
                BuildAffixSlotGroup(wsSlotContentRt, "4. 合 · 限制代价 (上限 " + cur.Def.CostSlots + ")", V4SlotCategory.Cost, cur, cur.Costs, engine, pal);

                // 5. 法则槽
                AddSectionHeader(wsSlotContentRt, "5. 律 · 自定义法则 (上限 " + cur.Def.LawSlots + ")", pal.AccentBright);
                if (cur.Laws.Count == 0)
                {
                    AddInfoText(wsSlotContentRt, "（空槽 — 通过法则祭坛试炼或夜审官获取）", pal.TextMuted, 28f);
                }
                else
                {
                    for (int i = 0; i < plan.PatchTraces.Count; i++)
                    {
                        V4PatchTrace pt = plan.PatchTraces[i];
                        string lawRuntimeId = null;
                        for (int li = 0; li < cur.Laws.Count; li++)
                        {
                            if (cur.Laws[li].Def != null && string.Equals(cur.Laws[li].Def.Id, pt.LawId, StringComparison.Ordinal))
                            {
                                lawRuntimeId = cur.Laws[li].RuntimeId;
                                break;
                            }
                        }
                        string status = pt.WasOverwritten ? " [被覆盖]" : " [生效]";
                        AddActionRow(wsSlotContentRt,
                            string.Format("★ {0} (P={1}): {2} [{3} → {4}]{5}", pt.LawName, pt.Priority, pt.PatchTarget, pt.BeforeValue, pt.AfterValue, status),
                            pt.WasOverwritten ? pal.Danger : pal.Gold,
                            "卸下", () =>
                            {
                                string err;
                                if (lawRuntimeId != null && !engine.TryUnequipLawToBag(cur.InstanceId, lawRuntimeId, out err)) runManager.ShowToast(err, 2.2f);
                                runManager.RefreshBuildTitlesAndNotify();
                                workshopDirty = true;
                            }, pal);
                    }
                }
            }

            // 右栏：12 格背包
            V4Inventory bag = engine.Inventory;
            wsBagHeaderText.text = string.Format("活字木箱 ({0}/{1} 格)   墨金：{2}", bag.UsedSlots, bag.MaxSlots, session.PlayerState.Gold);
            PersonaUiFactory.ClearChildren(wsBagContentRt);
            string firstCleanserId = FindFirstCleanserId(bag);
            V4CarrierInstance targetCar = carriers.Count > 0 ? carriers[selectedCarrierIndex] : null;

            for (int i = 0; i < bag.Entries.Count; i++)
            {
                V4BagEntry e = bag.Entries[i];
                string entryId = e.EntryId;
                PersonaSkewGraphic card = PersonaUiFactory.CreateSkewPanel("Bag_" + i, wsBagContentRt, pal.BgCard, 8f, 1.2f, pal.BorderSubtle);
                AddLayoutHeight(card.gameObject, 96f);

                Text hdr = PersonaUiFactory.CreateText("Hdr", card.transform, FormatEntryKind(e) + " " + e.DisplayName + " (" + e.SlotSize + "格)", 15, pal.Text, TextAnchor.UpperLeft, FontStyle.Bold);
                PersonaUiFactory.Stretch(hdr.rectTransform, 14f, 58f, 12f, 6f);

                Text trace = PersonaUiFactory.CreateText("Tr", card.transform, "溯源: " + e.OriginTrace, 12, pal.TextMuted, TextAnchor.UpperLeft);
                PersonaUiFactory.Stretch(trace.rectTransform, 14f, 36f, 12f, 30f);

                float bx = 14f;
                if (e.Kind != V4BagEntryKind.Cleanser && e.Kind != V4BagEntryKind.PureCleanser && targetCar != null)
                {
                    // 暗黑底 + 仅主操作「装备」使用主撞色边框和文字突出，不再大面积铺亮色块
                    Button eqBtn = PersonaUiFactory.CreateSkewButton("Eq", card.transform, "装备", 13, pal.BgElevated, pal.Accent, pal.Accent, () =>
                    {
                        string err;
                        if (!engine.TryEquipFromBag(entryId, targetCar.InstanceId, out err)) runManager.ShowToast("无法装备：" + err, 2.4f);
                        else runManager.RefreshBuildTitlesAndNotify();
                        workshopDirty = true;
                    }, 6f, 1.4f);
                    PlaceBottomBtn(eqBtn, bx, 86f);
                    bx += 94f;
                }
                if (e.Kind == V4BagEntryKind.BoundPhrase)
                {
                    Button clBtn = PersonaUiFactory.CreateSkewButton("Cl", card.transform, firstCleanserId != null ? "浣字解绑" : "缺清洗液", 13, pal.BgCard, firstCleanserId != null ? pal.Text : pal.TextMuted, pal.Border, () =>
                    {
                        pendingCleansePhraseId = entryId;
                        RebuildCleanseModal(pal);
                    }, 6f, 1.2f);
                    clBtn.interactable = firstCleanserId != null;
                    PlaceBottomBtn(clBtn, bx, 108f);
                    bx += 116f;
                }
                if (e.Kind != V4BagEntryKind.Cleanser && e.Kind != V4BagEntryKind.PureCleanser)
                {
                    Button salBtn = PersonaUiFactory.CreateSkewButton("Sal", card.transform, "拆解换金", 13, pal.BgCard, pal.TextMuted, pal.BorderSubtle, () =>
                    {
                        int gold;
                        if (bag.TrySalvageEntry(entryId, out gold))
                        {
                            session.PlayerState.Gold += gold;
                            runManager.ShowToast("已拆解，获得 +" + gold + " 墨金", 2.0f);
                            workshopDirty = true;
                        }
                    }, 6f, 1.0f);
                    PlaceBottomBtn(salBtn, bx, 104f);
                }
            }

            if (string.IsNullOrEmpty(pendingCleansePhraseId)) wsCleanseOverlayGo.SetActive(false);
        }

        private void RebuildCleanseModal(PersonaPalette pal)
        {
            V4SentenceEngine engine = runManager.Session.Engine;
            V4Inventory bag = engine.Inventory;
            V4BagEntry phrase = bag.FindEntry(pendingCleansePhraseId);
            string cleanserId = FindFirstCleanserId(bag);
            if (phrase == null || cleanserId == null)
            {
                pendingCleansePhraseId = null;
                wsCleanseOverlayGo.SetActive(false);
                return;
            }

            wsCleanseOverlayGo.SetActive(true);
            PersonaUiFactory.ClearChildren(wsCleanseContentRt);
            AddSectionHeader(wsCleanseContentRt, "浣字露定向解绑 — " + phrase.DisplayName, pal.Gold);
            AddInfoText(wsCleanseContentRt, "选择要【永久销毁】的 1 个词条（消耗 1 瓶清洗液），其余词条将解除强绑定成为自由活字：", pal.Danger, 44f);

            for (int i = 0; i < phrase.BoundAffixes.Count; i++)
            {
                int idx = i;
                V4AffixDef a = phrase.BoundAffixes[i];
                Button b = PersonaUiFactory.CreateSkewButton("Kill_" + i, wsCleanseContentRt,
                    "销毁 [" + a.Name + "] (" + a.Category + ") — 解绑其余 " + (phrase.BoundAffixes.Count - 1) + " 词",
                    15, pal.BgCard, Color.white, pal.Accent, () =>
                    {
                        List<V4BagEntry> freed;
                        string destroyedName, err;
                        if (bag.TryCleanseBoundPhrase(phrase.EntryId, cleanserId, idx, out freed, out destroyedName, out err))
                        {
                            runManager.OnCleanserConsumed();
                            runManager.ShowToast("浣字解绑成功！销毁[" + destroyedName + "]，获得 " + freed.Count + " 个自由词条！", 3.0f);
                        }
                        else runManager.ShowToast("清洗失败：" + err, 2.2f);
                        pendingCleansePhraseId = null;
                        wsCleanseOverlayGo.SetActive(false);
                        workshopDirty = true;
                    }, 8f, 2f);
                AddLayoutHeight(b.gameObject, 52f);
            }

            Button cancel = PersonaUiFactory.CreateSkewButton("CancelCleanse", wsCleanseContentRt, "取消", 15, pal.BgCard, pal.Text, pal.Border, () =>
            {
                pendingCleansePhraseId = null;
                wsCleanseOverlayGo.SetActive(false);
            }, 8f, 1.2f);
            AddLayoutHeight(cancel.gameObject, 42f);
        }

        private void BuildAffixSlotGroup(RectTransform parent, string title, V4SlotCategory cat, V4CarrierInstance car, List<V4EquippedAffix> list, V4SentenceEngine engine, PersonaPalette pal)
        {
            AddSectionHeader(parent, title, pal.Text);
            if (list.Count == 0)
            {
                AddInfoText(parent, "（空槽）", pal.TextMuted, 24f);
                return;
            }
            for (int i = 0; i < list.Count; i++)
            {
                V4EquippedAffix eq = list[i];
                bool bound = !string.IsNullOrEmpty(eq.BoundGroupId);
                string rtId = eq.RuntimeId;
                string grpId = eq.BoundGroupId;
                string txt = (bound ? "[绑定] " : "") + eq.Def.Name + " — " + eq.Def.Description;
                AddActionRow(parent, txt, bound ? pal.Gold : pal.Text, bound ? "整组卸" : "卸下", () =>
                {
                    string err;
                    bool ok = bound
                        ? engine.TryUnequipBoundGroupToBag(car.InstanceId, grpId, out err)
                        : engine.TryUnequipSingleAffixToBag(car.InstanceId, cat, rtId, out err);
                    if (!ok) runManager.ShowToast(err, 2.2f);
                    runManager.RefreshBuildTitlesAndNotify();
                    workshopDirty = true;
                }, pal);
            }
        }

        // ==================== 2. SHOP ====================
        private GameObject BuildShopModal(Transform parent)
        {
            RectTransform root = PersonaUiFactory.CreateRect("ShopModal", parent);
            PersonaUiFactory.Stretch(root);
            PersonaUiFactory.CreateSolidImage("Dim", root, new Color(0.01f, 0.02f, 0.05f, 0.78f));

            shopBg = PersonaUiFactory.CreateSkewPanel("ShopFrame", root, PersonaUiTheme.P5R.Bg, 10f, 1.6f, PersonaUiTheme.P5R.Border, new Vector2(8f, -8f), Color.black);
            RectTransform frame = shopBg.rectTransform;
            frame.anchorMin = new Vector2(0.5f, 0.5f);
            frame.anchorMax = new Vector2(0.5f, 0.5f);
            frame.sizeDelta = new Vector2(1060f, 780f);

            shopRibbon = CreateTopHairline("ShopRibbon", frame, PersonaUiTheme.P5R.Accent);

            shopTitleText = PersonaUiFactory.CreateText("ShopTitle", frame, "生态书车商店", 22, PersonaUiTheme.P5R.Text, TextAnchor.MiddleLeft, FontStyle.Bold);
            shopTitleText.rectTransform.anchorMin = new Vector2(0f, 1f);
            shopTitleText.rectTransform.anchorMax = new Vector2(1f, 1f);
            shopTitleText.rectTransform.pivot = new Vector2(0f, 1f);
            shopTitleText.rectTransform.anchoredPosition = new Vector2(26f, -14f);
            shopTitleText.rectTransform.sizeDelta = new Vector2(-180f, 34f);

            Button closeBtn = PersonaUiFactory.CreateSkewButton("ShopClose", frame, "离开 [Esc]", 15, PersonaUiTheme.P5R.BgCard, PersonaUiTheme.P5R.Text, PersonaUiTheme.P5R.Border, () => runManager.CloseShop(), 8f, 1.4f);
            RectTransform cRt = closeBtn.GetComponent<RectTransform>();
            cRt.anchorMin = new Vector2(1f, 1f);
            cRt.anchorMax = new Vector2(1f, 1f);
            cRt.pivot = new Vector2(1f, 1f);
            cRt.anchoredPosition = new Vector2(-22f, -12f);
            cRt.sizeDelta = new Vector2(138f, 36f);

            ScrollRect sr = PersonaUiFactory.CreateScrollView("ShopScroll", frame, out shopContentRt, 10f);
            PersonaUiFactory.Stretch(sr.GetComponent<RectTransform>(), 20f, 20f, 20f, 62f);

            root.gameObject.SetActive(false);
            return root.gameObject;
        }

        private void RebuildShop(PersonaPalette pal)
        {
            V4OpenWorldSession session = runManager.Session;
            V4ActiveShopModal shop = runManager.ActiveShop;
            if (shop == null) return;
            shopBg.Configure(pal.Bg, 10f, 1.6f, pal.Border, new Vector2(8f, -8f), Color.black);
            if (shopRibbon != null) shopRibbon.Configure(pal.Accent, 8f);
            shopTitleText.text = shop.RegionName + " 生态书车   |   墨金：" + session.PlayerState.Gold;
            PersonaUiFactory.ClearChildren(shopContentRt);

            V4RegionRuntimeState reg = session.RingPlanner.GetRegionState(shop.RegionId);
            int clPrice = V4DropTableService.GetShopCleanserPrice(session.CurrentDay);
            int stock = reg != null ? reg.ShopCleanserStock : 0;

            int refreshPrice = runManager.GetShopRefreshPrice();
            string refreshTag = session.BuildState.SelectedArchetypeId == "ink_merchant" ? "（金墨商半价！）" : string.Empty;
            AddShopRow(shopContentRt, "【书车换货】重新刷新本区单字、秘宝、器铭与核心图纸货架" + refreshTag,
                "刷新 (" + refreshPrice + "金)",
                session.PlayerState.Gold >= refreshPrice, pal.Gold, () =>
                {
                    if (runManager.TryRefreshShop()) shopDirty = true;
                }, pal);

            AddShopRow(shopContentRt, "【浣字露】清洗液（定向销毁绑定词组中任意 1 词并解绑其余） · 剩余库存 " + stock,
                stock > 0 ? ("购买 (" + clPrice + "金)") : "已售罄",
                stock > 0 && session.PlayerState.Gold >= clPrice, pal.AccentBright, () =>
                {
                    string msg;
                    session.TryBuyShopCleanser(shop.RegionId, out msg);
                    runManager.ShowToast(msg, 2.2f);
                    shopDirty = true;
                }, pal);

            if (shop.RelicOffer != null)
            {
                V4RelicDef rel = shop.RelicOffer;
                AddShopRow(shopContentRt, "★ [文房秘宝] " + rel.Icon + " " + rel.Name + " — " + rel.Description + "（不占背包格）",
                    shop.RelicSold ? "已收入" : ("购买 (" + rel.Price + "金)"),
                    !shop.RelicSold && session.PlayerState.Gold >= rel.Price, pal.Gold, () =>
                    {
                        if (runManager.TryBuyShopRelic()) shopDirty = true;
                    }, pal);
            }

            if (shop.WeaponModOffer != null)
            {
                V4WeaponModDef wm = shop.WeaponModOffer;
                AddShopRow(shopContentRt, "★ [专属器铭改写] " + wm.Icon + " " + wm.Name + " (" + wm.Tag + ") — " + wm.Description,
                    shop.WeaponModSold ? "已觉醒" : ("觉醒 (" + wm.Price + "金)"),
                    !shop.WeaponModSold && session.PlayerState.Gold >= wm.Price, pal.Text, () =>
                    {
                        if (runManager.TryBuyShopWeaponMod()) shopDirty = true;
                    }, pal);
            }

            AddSectionHeader(shopContentRt, "本区特供单字词条", pal.Text);
            for (int i = 0; i < shop.Affixes.Count; i++)
            {
                int idx = i;
                V4AffixDef a = shop.Affixes[i];
                int price = 60 + (int)a.Rarity * 25;
                AddShopRow(shopContentRt, "[" + a.Category + "] " + a.Name + " — " + a.Description,
                    "购买 (" + price + "金)", session.PlayerState.Gold >= price, pal.Text, () =>
                    {
                        V4BagEntry added;
                        if (session.Engine.Inventory.TryAddSingleAffix(a, shop.RegionName + "书车购入", out added))
                        {
                            session.PlayerState.Gold -= price;
                            shop.Affixes.RemoveAt(idx);
                            runManager.ShowToast("已购入 " + a.Name, 2.0f);
                            shopDirty = true;
                        }
                        else runManager.ShowToast("背包已满(12/12)！", 2.2f);
                    }, pal);
            }

            if (shop.BlueprintOffer != null)
            {
                V4CarrierDef bp = shop.BlueprintOffer;
                AddShopRow(shopContentRt, string.Format("★ [核心技能图纸] {0} ({1}T/{2}E/{3}M/{4}C/{5}L) — {6}",
                    bp.Name, bp.TriggerSlots, bp.EffectSlots, bp.MultiplierSlots, bp.CostSlots, bp.LawSlots, bp.Description),
                    shop.BlueprintSold ? "已换装" : ("换装 (" + shop.BlueprintPrice + "金)"),
                    !shop.BlueprintSold && session.PlayerState.Gold >= shop.BlueprintPrice, pal.AccentBright, () =>
                    {
                        if (runManager.TryBuyShopBlueprint()) shopDirty = true;
                    }, pal);
            }
        }

        // ==================== 3. ARCANA 3-CHOICE (BOON / LAW) ====================
        private GameObject BuildArcanaModal(Transform parent)
        {
            RectTransform root = PersonaUiFactory.CreateRect("ArcanaModal", parent);
            PersonaUiFactory.Stretch(root);
            PersonaUiFactory.CreateSolidImage("Dim", root, new Color(0.01f, 0.02f, 0.05f, 0.82f));

            arcanaBg = PersonaUiFactory.CreateSkewPanel("ArcanaFrame", root, PersonaUiTheme.P5R.Bg, 12f, 1.6f, PersonaUiTheme.P5R.Border, new Vector2(10f, -10f), Color.black);
            RectTransform frame = arcanaBg.rectTransform;
            frame.anchorMin = new Vector2(0.5f, 0.5f);
            frame.anchorMax = new Vector2(0.5f, 0.5f);
            frame.sizeDelta = new Vector2(1320f, 590f);

            arcanaRibbon = CreateTopHairline("ArcRibbon", frame, PersonaUiTheme.P5R.Accent);

            arcanaTitleText = PersonaUiFactory.CreateText("ArcTitle", frame, "★ 三选一恩赐", 26, PersonaUiTheme.P5R.Text, TextAnchor.MiddleLeft, FontStyle.Bold);
            arcanaTitleText.rectTransform.anchorMin = new Vector2(0f, 1f);
            arcanaTitleText.rectTransform.anchorMax = new Vector2(1f, 1f);
            arcanaTitleText.rectTransform.pivot = new Vector2(0f, 1f);
            arcanaTitleText.rectTransform.anchoredPosition = new Vector2(32f, -20f);
            arcanaTitleText.rectTransform.sizeDelta = new Vector2(-200f, 38f);

            arcanaSkipBtn = PersonaUiFactory.CreateSkewButton("ArcSkip", frame, "暂不领取", 15, PersonaUiTheme.P5R.BgCard, PersonaUiTheme.P5R.TextMuted, PersonaUiTheme.P5R.Border, () => runManager.CloseLawOfferWithoutPicking(), 8f, 1.2f);
            RectTransform sRt = arcanaSkipBtn.GetComponent<RectTransform>();
            sRt.anchorMin = new Vector2(1f, 1f);
            sRt.anchorMax = new Vector2(1f, 1f);
            sRt.pivot = new Vector2(1f, 1f);
            sRt.anchoredPosition = new Vector2(-26f, -20f);
            sRt.sizeDelta = new Vector2(134f, 36f);

            arcanaCardsRowRt = PersonaUiFactory.CreateRect("CardsRow", frame);
            PersonaUiFactory.Stretch(arcanaCardsRowRt, 28f, 28f, 28f, 76f);
            HorizontalLayoutGroup hlg = arcanaCardsRowRt.gameObject.AddComponent<HorizontalLayoutGroup>();
            hlg.spacing = 22f;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = true;
            hlg.childForceExpandHeight = true;

            root.gameObject.SetActive(false);
            return root.gameObject;
        }

        private void RebuildArcana(PersonaPalette pal)
        {
            PersonaUiFactory.ClearChildren(arcanaCardsRowRt);
            arcanaBg.Configure(pal.Bg, 12f, 1.6f, pal.Border, new Vector2(10f, -10f), Color.black);
            if (arcanaRibbon != null) arcanaRibbon.Configure(pal.Accent, 8f);

            if (runManager.PendingBoonOffer != null)
            {
                V4PendingBoonOffer boonOffer = runManager.PendingBoonOffer;
                arcanaTitleText.text = "★ 等级提升 Lv." + boonOffer.NewLevel + " — 基础属性成长 3 选 1";
                arcanaSkipBtn.gameObject.SetActive(false);

                // 全 3 张卡严格统一「黑灰白 + 唯一朱绯红」美学，彻底杜绝红黄蓝三色拼盘！
                for (int i = 0; i < boonOffer.Choices.Count; i++)
                {
                    V4LevelBoonDef b = boonOffer.Choices[i];
                    BuildArcanaCard(arcanaCardsRowRt, b.Icon + " " + b.Name, "BASE STAT // 基础属性", b.Description, "确认强化", pal.Accent, pal, () => runManager.PickLevelBoon(b));
                }
            }
            else if (runManager.PendingLawOffer != null)
            {
                V4PendingLawOffer lawOffer = runManager.PendingLawOffer;
                arcanaTitleText.text = "★ " + lawOffer.Title;
                arcanaSkipBtn.gameObject.SetActive(true);

                for (int i = 0; i < lawOffer.Choices.Count; i++)
                {
                    V4LawDef l = lawOffer.Choices[i];
                    string detail = string.Format("改写目标：{0}\n改写内容：{1} → {2}\n优先级：{3}  |  复杂度：{4}\n绑定安全阀：{5}\n\n{6}",
                        l.PatchTarget, l.FromPattern, l.ToValue, l.Priority, l.ComplexityCost, l.HardCapId, l.Description);
                    BuildArcanaCard(arcanaCardsRowRt, l.Name + " [" + l.Rarity + "]", "CUSTOM LAW // 自定义法则", detail, "收入活字箱", pal.Accent, pal, () => runManager.PickLawChoice(l));
                }
            }
        }

        private static void BuildArcanaCard(Transform parent, string title, string kicker, string body, string btnLabel, Color accent, PersonaPalette pal, Action onPick)
        {
            PersonaSkewGraphic card = PersonaUiFactory.CreateSkewPanel("ArcCard", parent, pal.BgCard, 10f, 1.5f, pal.Border, new Vector2(6f, -6f), Color.black);
            card.gameObject.AddComponent<UiMotionInteractable>().Configure(1.025f, 0.985f, false);

            // 顶部 4px 手术级撞色亮带（暗黑卡面上唯一亮色焦点）
            PersonaSkewGraphic topRibbon = PersonaUiFactory.CreateSkewPanel("TopRibbon", card.transform, accent, 8f);
            topRibbon.raycastTarget = false;
            topRibbon.rectTransform.anchorMin = new Vector2(0f, 1f);
            topRibbon.rectTransform.anchorMax = new Vector2(1f, 1f);
            topRibbon.rectTransform.pivot = new Vector2(0.5f, 1f);
            topRibbon.rectTransform.anchoredPosition = new Vector2(0f, -2f);
            topRibbon.rectTransform.sizeDelta = new Vector2(-12f, 4f);

            Text kTxt = PersonaUiFactory.CreateText("K", card.transform, kicker, 13, accent, TextAnchor.UpperLeft, FontStyle.Bold);
            PersonaUiFactory.Stretch(kTxt.rectTransform, 22f, 404f, 20f, 18f);

            Text tTxt = PersonaUiFactory.CreateText("T", card.transform, title, 24, pal.Text, TextAnchor.UpperLeft, FontStyle.Bold);
            PersonaUiFactory.Stretch(tTxt.rectTransform, 22f, 350f, 20f, 46f);

            Text bTxt = PersonaUiFactory.CreateText("B", card.transform, body, 16, pal.TextMuted, TextAnchor.UpperLeft);
            PersonaUiFactory.Stretch(bTxt.rectTransform, 22f, 88f, 20f, 108f);

            // 按钮：深黑底 + 撞色亮框亮字，保持暗黑质感又清晰可点
            Button btn = PersonaUiFactory.CreateSkewButton("PickBtn", card.transform, btnLabel, 17, pal.BgDeep, accent, accent, onPick, 10f, 1.8f);
            RectTransform bRt = btn.GetComponent<RectTransform>();
            bRt.anchorMin = new Vector2(0f, 0f);
            bRt.anchorMax = new Vector2(1f, 0f);
            bRt.pivot = new Vector2(0.5f, 0f);
            bRt.anchoredPosition = new Vector2(0f, 18f);
            bRt.sizeDelta = new Vector2(-44f, 50f);
        }

        // ==================== 4. CODEX [J] ====================
        private GameObject BuildCodexModal(Transform parent)
        {
            RectTransform root = PersonaUiFactory.CreateRect("CodexModal", parent);
            PersonaUiFactory.Stretch(root);
            PersonaUiFactory.CreateSolidImage("Dim", root, new Color(0.01f, 0.02f, 0.05f, 0.80f));

            codexBg = PersonaUiFactory.CreateSkewPanel("CodexFrame", root, PersonaUiTheme.P5R.Bg, 10f, 1.6f, PersonaUiTheme.P5R.Border, new Vector2(8f, -8f), Color.black);
            RectTransform frame = codexBg.rectTransform;
            frame.anchorMin = new Vector2(0.5f, 0.5f);
            frame.anchorMax = new Vector2(0.5f, 0.5f);
            frame.sizeDelta = new Vector2(1240f, 840f);

            codexRibbon = CreateTopHairline("CodexRibbon", frame, PersonaUiTheme.P5R.Accent);

            Text title = PersonaUiFactory.CreateText("CodexTitle", frame, "校勘记 · 《未竟之页》三稿残忆、六枚古字与试炼手记", 22, PersonaUiTheme.P5R.Text, TextAnchor.MiddleLeft, FontStyle.Bold);
            title.rectTransform.anchorMin = new Vector2(0f, 1f);
            title.rectTransform.anchorMax = new Vector2(1f, 1f);
            title.rectTransform.pivot = new Vector2(0f, 1f);
            title.rectTransform.anchoredPosition = new Vector2(26f, -14f);
            title.rectTransform.sizeDelta = new Vector2(-180f, 34f);

            Button closeBtn = PersonaUiFactory.CreateSkewButton("CodexClose", frame, "关闭 [J/Esc]", 15, PersonaUiTheme.P5R.BgCard, PersonaUiTheme.P5R.Text, PersonaUiTheme.P5R.Border, () => runManager.ToggleCodex(), 8f, 1.4f);
            RectTransform cRt = closeBtn.GetComponent<RectTransform>();
            cRt.anchorMin = new Vector2(1f, 1f);
            cRt.anchorMax = new Vector2(1f, 1f);
            cRt.pivot = new Vector2(1f, 1f);
            cRt.anchoredPosition = new Vector2(-22f, -12f);
            cRt.sizeDelta = new Vector2(148f, 36f);

            ScrollRect sr = PersonaUiFactory.CreateScrollView("CodexScroll", frame, out codexContentRt, 10f);
            PersonaUiFactory.Stretch(sr.GetComponent<RectTransform>(), 22f, 22f, 22f, 62f);

            root.gameObject.SetActive(false);
            return root.gameObject;
        }

        private void RebuildCodex(PersonaPalette pal)
        {
            codexBg.Configure(pal.Bg, 10f, 1.6f, pal.Border, new Vector2(8f, -8f), Color.black);
            if (codexRibbon != null) codexRibbon.Configure(pal.Accent, 8f);
            PersonaUiFactory.ClearChildren(codexContentRt);
            V4UnfinishedPageMeta m = runManager.Meta;

            AddSectionHeader(codexContentRt, string.Format("一、三稿进度与六枚古字（已通关 {0} 次 · 古字 {1}/6 · 洛恩战绩 {2}胜/{3}负）", m.ClearCount, m.UnlockedWordCount, m.LornWins, m.LornLosses), pal.Gold);
            for (int i = 0; i < V4UnfinishedPageMeta.AncientWords.Length; i++)
            {
                V4AncientWordDef w = V4UnfinishedPageMeta.AncientWords[i];
                bool unlocked = (m.AncientWordMask & (1 << w.Bit)) != 0;
                string header = unlocked ? ("★ 【" + w.Word + "】 — " + w.AltarName) : ("（？？？） — " + w.AltarName + "（二稿后解锁）");
                string detail = unlocked ? w.RestoredMemory : w.BrokenMemory;
                AddInfoText(codexContentRt, header + "\n    " + detail, unlocked ? pal.Text : pal.TextMuted, 54f);
            }

            AddSectionHeader(codexContentRt, "二、终页试炼 · 勇者洛恩战术校勘", pal.AccentBright);
            AddInfoText(codexContentRt, "• 公平原则：单次受击上限保护；无论击败洛恩或倒下/承教收笔，均计通关并进入真结局「下一页」。\n• 破防窗口：累计压制积满「破坏值」→ 进入 9 秒破坏（易伤×1.35 且解除自适应）；每次重招后有 2.1 秒「收笔硬直」（易伤×1.40）。\n• 回字镜反制：洛恩举起青白回字镜时请停手走位，强打会触发镜返反击！", pal.Text, 86f);

            AddSectionHeader(codexContentRt, "三、校勘书签（快捷测试工具）", pal.Gold);
            if (runManager.Session != null && !runManager.IsStartMenuOpen)
            {
                AddActionRow(codexContentRt, "立即解锁当前锁定武器的全部 3 种「器铭普攻形态改写」", pal.Text, "解锁3器铭", () => { runManager.UnlockAllWeaponModsForTesting(); codexDirty = true; }, pal);
                AddActionRow(codexContentRt, "发放 F8 构筑测试补给（法则+绑定词组+清洗液+250墨金）", pal.Text, "发放补给", () => { runManager.GrantDebugBuildKit(); codexDirty = true; }, pal);
            }
            AddActionRow(codexContentRt, "立即点亮全部 6 枚古字并解锁「终页试炼 · 勇者洛恩」", pal.Text, "解锁洛恩", () => { runManager.UnlockLornTrialForTesting(); codexDirty = true; }, pal);
            AddActionRow(codexContentRt, "重置三稿永久进度与六枚古字（重新体验初稿→三稿）", pal.Danger, "重置进度", () => { runManager.ResetMetaForTesting(); codexDirty = true; }, pal);
        }

        // ==================== HELPERS ====================
        private static PersonaSkewGraphic CreateTopHairline(string name, RectTransform frame, Color accent)
        {
            PersonaSkewGraphic line = PersonaUiFactory.CreateSkewPanel(name, frame, accent, 8f);
            line.raycastTarget = false;
            line.rectTransform.anchorMin = new Vector2(0f, 1f);
            line.rectTransform.anchorMax = new Vector2(1f, 1f);
            line.rectTransform.pivot = new Vector2(0.5f, 1f);
            line.rectTransform.anchoredPosition = new Vector2(0f, -2f);
            line.rectTransform.sizeDelta = new Vector2(-16f, 3.5f);
            return line;
        }

        private static void AddLayoutHeight(GameObject go, float h)
        {
            LayoutElement le = go.GetComponent<LayoutElement>();
            if (le == null) le = go.AddComponent<LayoutElement>();
            le.preferredHeight = h;
            le.minHeight = h;
        }

        private static void AddSectionHeader(RectTransform parent, string text, Color col)
        {
            Text t = PersonaUiFactory.CreateText("SecHdr", parent, text, 16, col, TextAnchor.MiddleLeft, FontStyle.Bold);
            AddLayoutHeight(t.gameObject, 28f);
        }

        private static void AddInfoText(RectTransform parent, string text, Color col, float h)
        {
            Text t = PersonaUiFactory.CreateText("Info", parent, text, 14, col, TextAnchor.UpperLeft);
            AddLayoutHeight(t.gameObject, h);
        }

        private static void AddActionRow(RectTransform parent, string label, Color textCol, string btnLabel, Action onClick, PersonaPalette pal)
        {
            PersonaSkewGraphic row = PersonaUiFactory.CreateSkewPanel("Row", parent, pal.BgCard, 6f, 1f, pal.BorderSubtle);
            AddLayoutHeight(row.gameObject, 46f);
            Text t = PersonaUiFactory.CreateText("Lbl", row.transform, label, 14, textCol, TextAnchor.MiddleLeft);
            PersonaUiFactory.Stretch(t.rectTransform, 14f, 4f, 128f, 4f);

            // 暗黑次级按钮（静默深灰底+细暗边），绝不用满屏亮色块轰炸
            Button b = PersonaUiFactory.CreateSkewButton("Act", row.transform, btnLabel, 13, pal.BgElevated, pal.Text, pal.Border, onClick, 6f, 1.1f);
            RectTransform bRt = b.GetComponent<RectTransform>();
            bRt.anchorMin = new Vector2(1f, 0.5f);
            bRt.anchorMax = new Vector2(1f, 0.5f);
            bRt.pivot = new Vector2(1f, 0.5f);
            bRt.anchoredPosition = new Vector2(-10f, 0f);
            bRt.sizeDelta = new Vector2(106f, 32f);
        }

        private static void AddShopRow(RectTransform parent, string label, string btnLabel, bool interactable, Color textCol, Action onClick, PersonaPalette pal)
        {
            PersonaSkewGraphic row = PersonaUiFactory.CreateSkewPanel("ShopRow", parent, pal.BgCard, 8f, 1.2f, pal.BorderSubtle);
            AddLayoutHeight(row.gameObject, 64f);
            Text t = PersonaUiFactory.CreateText("Lbl", row.transform, label, 15, textCol, TextAnchor.MiddleLeft);
            PersonaUiFactory.Stretch(t.rectTransform, 18f, 6f, 180f, 6f);

            // 可买时用暗黑底 + 素白字与唯一朱绯红边框突出；不可买时沉入暗灰
            Color btnTxt = interactable ? pal.Text : pal.TextMuted;
            Color btnBorder = interactable ? pal.Accent : pal.BorderSubtle;
            Button b = PersonaUiFactory.CreateSkewButton("Buy", row.transform, btnLabel, 14, pal.BgDeep, btnTxt, btnBorder, onClick, 8f, 1.4f);
            b.interactable = interactable;
            RectTransform bRt = b.GetComponent<RectTransform>();
            bRt.anchorMin = new Vector2(1f, 0.5f);
            bRt.anchorMax = new Vector2(1f, 0.5f);
            bRt.pivot = new Vector2(1f, 0.5f);
            bRt.anchoredPosition = new Vector2(-14f, 0f);
            bRt.sizeDelta = new Vector2(150f, 40f);
        }

        private static void PlaceBottomBtn(Button b, float x, float w)
        {
            RectTransform rt = b.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0f, 0f);
            rt.anchorMax = new Vector2(0f, 0f);
            rt.pivot = new Vector2(0f, 0f);
            rt.anchoredPosition = new Vector2(x, 6f);
            rt.sizeDelta = new Vector2(w, 28f);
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
            engine.SetLinkedCarrier(source.InstanceId, others[(curIdx + 1) % others.Count].InstanceId);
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
    }
}
