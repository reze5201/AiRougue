using System;
using System.Collections.Generic;
using AiRougue.Core.V4.Expansion;
using AiRougue.Core.V4.OpenWorld;
using AiRougue.Core.V4.Story;
using AiRougue.Runtime.V4.App;
using UnityEngine;
using UnityEngine.UI;

namespace AiRougue.Runtime.V4.UI.Persona
{
    /// <summary>
    /// Persona 标题舞台（6 职业 + 4 锁定武器 + 双魂主题 + 节奏选择）、
    /// 4 刀片斜切转场、全宽斜切 Cut-In 演出条，以及《未竟之页》三稿/真结局剧情舞台与胜负结算。
    /// </summary>
    public sealed class PersonaOverlaysAndTitle
    {
        private readonly V4PlainsRunManager runManager;
        private readonly Action<PersonaThemeMode> onSetThemeMode;

        // 标题舞台
        private readonly GameObject titleRootGo;
        private PersonaSkewGraphic titleBg;
        private PersonaSkewGraphic titleAccentBeam;
        private Text metaProgressText;
        private Text weaponModPreviewText;
        private Button loadSaveBtn;
        private Button lornReplayBtn;
        private readonly List<SelectableCard> archCards = new List<SelectableCard>();
        private readonly List<SelectableCard> weaponCards = new List<SelectableCard>();
        private readonly List<SelectableCard> modeCards = new List<SelectableCard>();
        private readonly List<SelectableCard> themeCards = new List<SelectableCard>();

        private V4RunMode selectedMode = V4RunMode.Full50Min;
        private string selectedArchetypeId = "apprentice";
        private string selectedWeaponId = "carrier_twin_daggers";
        private bool titleInitialized;
        private bool titleSelectionDirty = true;
        private string lastTitlePaletteId;
        private PersonaThemeMode lastTitleThemeMode;

        // 剧情与结算舞台
        private readonly GameObject storyRootGo;
        private PersonaSkewGraphic storyCardBg;
        private Text storyKickerText;
        private Text storyTitleText;
        private Text storyBodyText;
        private Text storyBtnText;
        private string activeStoryKeyShown;
        private bool showingEndFallback;

        // Cut-In 演出条
        private readonly GameObject cutInGo;
        private RectTransform cutInBandRt;
        private PersonaSkewGraphic cutInBandBg;
        private PersonaSkewGraphic cutInAccentStripe;
        private Text cutInWatermark;
        private Text cutInStamp;
        private Text cutInKicker;
        private Text cutInTitle;
        private Text cutInSub;
        private float cutInTimer;
        private float cutInDuration = 2.35f;

        // 4 刀片斜切转场
        private readonly GameObject transGo;
        private readonly RectTransform[] transShards = new RectTransform[4];
        private readonly PersonaSkewGraphic[] transShardGraphics = new PersonaSkewGraphic[4];
        private Text transLabel;
        private float transTimer;
        private float transDuration = 0.62f;

        private sealed class SelectableCard
        {
            public string Id;
            public PersonaSkewGraphic Bg;
            public Text Title;
        }

        public PersonaOverlaysAndTitle(Transform canvasRoot, V4PlainsRunManager manager, Action<PersonaThemeMode> setThemeCallback)
        {
            runManager = manager;
            onSetThemeMode = setThemeCallback;

            titleRootGo = BuildTitleStage(canvasRoot);
            storyRootGo = BuildStoryStage(canvasRoot);
            cutInGo = BuildCutInBanner(canvasRoot);
            transGo = BuildSlashTransition(canvasRoot);
        }

        public void PlayCutIn(V4PersonaCutInRequest req)
        {
            cutInKicker.text = req.Kicker ?? "SHOWTIME";
            cutInTitle.text = req.Title ?? string.Empty;
            cutInSub.text = req.Subtitle ?? string.Empty;
            cutInStamp.text = string.IsNullOrEmpty(req.Stamp) ? "★" : req.Stamp;
            cutInWatermark.text = string.IsNullOrEmpty(req.Watermark) ? "页" : req.Watermark;

            // 全游戏 Cut-In 严格统一为墨黑基底 + 唯一朱绯红撞色，绝不弹出蓝/黄杂色条
            Color accent = PersonaUiTheme.P5R.Accent;
            cutInBandBg.Configure(PersonaUiTheme.P5R.BgDeep, 26f, 2f, accent, new Vector2(0f, -8f), PersonaUiTheme.P5R.Shadow);
            cutInAccentStripe.Configure(accent, 22f);
            cutInKicker.color = accent;
            cutInStamp.color = accent;
            cutInTimer = cutInDuration;
            cutInGo.SetActive(true);
        }

        public void PlayTransition(string label, PersonaPalette pal)
        {
            transLabel.text = string.IsNullOrEmpty(label) ? "翻开此页" : label;
            for (int i = 0; i < transShardGraphics.Length; i++)
            {
                Color c = (i % 2 == 0) ? pal.Bg : pal.Accent;
                c.a = 0.98f;
                transShardGraphics[i].Configure(c, 48f);
            }
            transTimer = transDuration;
            transGo.SetActive(true);
        }

        public void RefreshTitleMeta()
        {
            if (runManager == null) return;
            V4UnfinishedPageMeta m = runManager.Meta;
            string words = string.Empty;
            for (int i = 0; i < V4UnfinishedPageMeta.AncientWords.Length; i++)
            {
                words += ((m.AncientWordMask & (1 << i)) != 0) ? ("[" + V4UnfinishedPageMeta.AncientWords[i].Word + "] ") : "[？] ";
            }
            metaProgressText.text = string.Format("当前稿次: 第 {0} 稿  |  通关 {1} 次  |  六枚古字 ({2}/6): {3}",
                m.ClearCount + 1, m.ClearCount, m.UnlockedWordCount, words);
            loadSaveBtn.interactable = runManager.HasAutoCheckpoint();
            lornReplayBtn.gameObject.SetActive(m.IsLornTrialUnlocked);
        }

        public void Tick(float udt, PersonaPalette pal, PersonaThemeMode themeMode)
        {
            if (runManager == null) return;

            // 1. 标题舞台可见性
            bool showTitle = runManager.IsStartMenuOpen && !runManager.IsCodexOpen && runManager.ActiveStoryScript == null;
            if (titleRootGo.activeSelf != showTitle)
            {
                titleRootGo.SetActive(showTitle);
                if (showTitle)
                {
                    if (!titleInitialized)
                    {
                        selectedMode = runManager.ConfiguredRunMode;
                        titleInitialized = true;
                    }
                    titleSelectionDirty = true;
                    RefreshTitleMeta();
                    UiTween.DOFade(titleRootGo, 0f, 1f, 0.26f, UiEase.OutCubic);
                    for (int i = 0; i < archCards.Count; i++)
                    {
                        UiTween.DOScaleFrom(archCards[i].Bg.rectTransform, new Vector3(0.92f, 0.92f, 1f), Vector3.one, 0.24f, UiEase.OutBack, 0.04f + i * 0.03f);
                    }
                    for (int i = 0; i < weaponCards.Count; i++)
                    {
                        UiTween.DOScaleFrom(weaponCards[i].Bg.rectTransform, new Vector3(0.92f, 0.92f, 1f), Vector3.one, 0.24f, UiEase.OutBack, 0.06f + i * 0.04f);
                    }
                }
            }
            if (showTitle)
            {
                float pulse = Mathf.Sin(Time.unscaledTime * 1.6f) * 18f;
                titleAccentBeam.rectTransform.anchoredPosition = new Vector2(-420f + pulse, 0f);
                if (titleSelectionDirty || lastTitlePaletteId != pal.Id || lastTitleThemeMode != themeMode)
                {
                    titleSelectionDirty = false;
                    lastTitlePaletteId = pal.Id;
                    lastTitleThemeMode = themeMode;
                    RefreshTitleSelections(pal, themeMode);
                }
            }

            // 2. 剧情 / 胜负结算舞台
            bool hasStory = runManager.ActiveStoryScript != null;
            bool isEndFallback = !hasStory && !runManager.IsStartMenuOpen && runManager.Session != null
                && (runManager.Session.Phase == V4DayPhase.Victory || runManager.Session.Phase == V4DayPhase.Defeat);
            bool showStory = hasStory || isEndFallback;
            if (storyRootGo.activeSelf != showStory)
            {
                storyRootGo.SetActive(showStory);
                if (showStory) UiTween.AnimateModalOpen(storyRootGo, storyCardBg.rectTransform);
            }

            if (hasStory)
            {
                V4StoryScriptDef sc = runManager.ActiveStoryScript;
                if (activeStoryKeyShown != sc.Key || showingEndFallback)
                {
                    activeStoryKeyShown = sc.Key;
                    showingEndFallback = false;
                    storyCardBg.Configure(pal.Bg, 14f, 1.6f, pal.Border, new Vector2(8f, -8f), pal.Shadow);
                    storyKickerText.color = pal.Accent;
                    storyKickerText.text = sc.Badge;
                    storyTitleText.text = sc.Title;
                    storyBodyText.text = (string.IsNullOrEmpty(sc.Visual) ? string.Empty : ("【" + sc.Visual + "】\n\n")) + string.Join("\n\n", sc.Lines);
                    storyBtnText.text = !string.IsNullOrEmpty(sc.ButtonText) ? sc.ButtonText : (runManager.ActiveStoryReturnsToTitle ? "合上此页 · 返回标题" : "继续书写");
                }
            }
            else if (isEndFallback)
            {
                if (!showingEndFallback)
                {
                    showingEndFallback = true;
                    activeStoryKeyShown = null;
                    V4OpenWorldSession s = runManager.Session;
                    bool win = s.Phase == V4DayPhase.Victory;
                    storyCardBg.Configure(pal.Bg, 14f, 1.6f, win ? pal.Border : pal.Accent, new Vector2(8f, -8f), pal.Shadow);
                    storyKickerText.color = win ? pal.Text : pal.Accent;
                    storyKickerText.text = win ? "PAGE COMPLETE // 本稿写就" : "INK EXHAUSTED // 墨尽而返";
                    storyTitleText.text = win ? "★ 大平原通关！" : "倒在了未竟的平原上";
                    int mins = Mathf.FloorToInt(s.TotalElapsedSeconds / 60f);
                    int secs = Mathf.FloorToInt(s.TotalElapsedSeconds % 60f);
                    string titlesStr = "无";
                    if (s.BuildState.ActiveBuildTitles.Count > 0)
                    {
                        System.Text.StringBuilder tsb = new System.Text.StringBuilder(64);
                        for (int ti = 0; ti < s.BuildState.ActiveBuildTitles.Count; ti++)
                        {
                            if (ti > 0) tsb.Append(" / ");
                            tsb.Append(s.BuildState.ActiveBuildTitles[ti].Title);
                        }
                        titlesStr = tsb.ToString();
                    }
                    storyBodyText.text = string.Format("模式: {0}\n存活至 Day {1}/{2}  |  耗时 {3:00}:{4:00}\n等级 Lv.{5}  |  击杀 {6}  |  秘宝 {7} 件\n已点亮奇句: {8}",
                        s.Mode, s.CurrentDay, s.MaxDays, mins, secs,
                        s.Engine.Leveling.Level, s.TotalKills, s.BuildState.OwnedRelics.Count,
                        titlesStr);
                    storyBtnText.text = "返回标题舞台";
                }
            }

            // 3. Cut-In 演出动画
            if (cutInTimer > 0f)
            {
                cutInTimer = Mathf.Max(0f, cutInTimer - udt);
                float p = 1f - (cutInTimer / cutInDuration);
                float slideX;
                if (p < 0.14f) slideX = Mathf.Lerp(-1920f, 0f, 1f - Mathf.Pow(1f - p / 0.14f, 3f));
                else if (p > 0.84f) slideX = Mathf.Lerp(0f, 1920f, (p - 0.84f) / 0.16f);
                else slideX = 0f;
                cutInBandRt.anchoredPosition = new Vector2(slideX, 120f);
                float stampScale = p < 0.22f ? Mathf.Lerp(2.2f, 1f, Mathf.Clamp01(p / 0.22f)) : 1f;
                cutInStamp.rectTransform.localScale = new Vector3(stampScale, stampScale, 1f);
                if (cutInTimer <= 0f) cutInGo.SetActive(false);
            }

            // 4. 4 刀片转场动画
            if (transTimer > 0f)
            {
                transTimer = Mathf.Max(0f, transTimer - udt);
                float p = 1f - (transTimer / transDuration);
                for (int i = 0; i < transShards.Length; i++)
                {
                    float stagger = i * 0.06f;
                    float lp = Mathf.Clamp01((p - stagger) / 0.82f);
                    float x = lp < 0.5f
                        ? Mathf.Lerp(-2200f, 0f, 1f - Mathf.Pow(1f - lp * 2f, 3f))
                        : Mathf.Lerp(0f, 2200f, Mathf.Pow((lp - 0.5f) * 2f, 2f));
                    transShards[i].anchoredPosition = new Vector2(x, 360f - i * 240f);
                }
                Color lc = transLabel.color;
                lc.a = p < 0.5f ? Mathf.Clamp01(p * 3f) : Mathf.Clamp01((1f - p) * 3f);
                transLabel.color = lc;
                if (transTimer <= 0f) transGo.SetActive(false);
            }
        }

        private GameObject BuildTitleStage(Transform parent)
        {
            RectTransform root = PersonaUiFactory.CreateRect("TitleStage", parent);
            PersonaUiFactory.Stretch(root);

            titleBg = PersonaUiFactory.CreateSkewPanel("TitleBackdrop", root, new Color(0.030f, 0.030f, 0.036f, 0.99f), 0f);
            PersonaUiFactory.Stretch(titleBg.rectTransform);

            // 极轻微暗绯斜影（极简统一单色，绝不喧宾夺主）
            titleAccentBeam = PersonaUiFactory.CreateSkewPanel("AccentBeam", root, new Color(0.90f, 0.16f, 0.23f, 0.055f), 140f);
            titleAccentBeam.rectTransform.anchorMin = new Vector2(0.5f, 0.5f);
            titleAccentBeam.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            titleAccentBeam.rectTransform.sizeDelta = new Vector2(460f, 1300f);

            // 4 字错位墨稿主标题：3 块纯哑光炭黑 + 仅首字「未」使用唯一朱绯红印章撞色
            string[] chars = { "未", "竟", "之", "页" };
            float[] yOff = { 10f, -6f, 8f, -4f };
            for (int i = 0; i < chars.Length; i++)
            {
                Color tileBg = i == 0 ? PersonaUiTheme.P5R.Accent : PersonaUiTheme.P5R.BgCard;
                Color tileBorder = i == 0 ? PersonaUiTheme.P5R.Accent : PersonaUiTheme.P5R.Border;
                PersonaSkewGraphic chip = PersonaUiFactory.CreateSkewPanel("TitleChar_" + i, root, tileBg, 12f, 1.6f, tileBorder, new Vector2(6f, -6f), Color.black);
                RectTransform crt = chip.rectTransform;
                crt.anchorMin = new Vector2(0f, 1f);
                crt.anchorMax = new Vector2(0f, 1f);
                crt.pivot = new Vector2(0f, 1f);
                crt.anchoredPosition = new Vector2(76f + i * 94f, -34f + yOff[i]);
                crt.sizeDelta = new Vector2(82f, 82f);
                Text ct = PersonaUiFactory.CreateText("Char", crt, chars[i], 46, Color.white, TextAnchor.MiddleCenter, FontStyle.Bold, true);
                PersonaUiFactory.Stretch(ct.rectTransform);
            }

            Text subtitle = PersonaUiFactory.CreateText("TitleSub", root, "UNFINISHED PAGE // 五类栏位活字造句肉鸽 · 职业与专属武器开局锁定 · 12器铭改写", 16, PersonaUiTheme.P5R.TextMuted, TextAnchor.MiddleLeft, FontStyle.Bold);
            subtitle.rectTransform.anchorMin = new Vector2(0f, 1f);
            subtitle.rectTransform.anchorMax = new Vector2(1f, 1f);
            subtitle.rectTransform.pivot = new Vector2(0f, 1f);
            subtitle.rectTransform.anchoredPosition = new Vector2(476f, -42f);
            subtitle.rectTransform.sizeDelta = new Vector2(-540f, 30f);

            metaProgressText = PersonaUiFactory.CreateText("MetaProgress", root, "初稿", 15, PersonaUiTheme.P5R.Text, TextAnchor.MiddleLeft, FontStyle.Bold);
            metaProgressText.rectTransform.anchorMin = new Vector2(0f, 1f);
            metaProgressText.rectTransform.anchorMax = new Vector2(1f, 1f);
            metaProgressText.rectTransform.pivot = new Vector2(0f, 1f);
            metaProgressText.rectTransform.anchoredPosition = new Vector2(476f, -76f);
            metaProgressText.rectTransform.sizeDelta = new Vector2(-540f, 28f);

            // 视觉风格与单局节奏行（仅保留统一单色选项，绝无蓝/黄混搭）
            BuildRowSelector(root, "视觉风格：", 76f, -142f, new[]
            {
                ("p5r", "墨黑朱批 (黑灰白+朱红)"),
                ("p3r", "极简纯墨 (纯粹黑灰白)")
            }, 240f, themeCards, id =>
            {
                PersonaThemeMode m = id == "p3r" ? PersonaThemeMode.P3R : PersonaThemeMode.P5R;
                if (onSetThemeMode != null) onSetThemeMode(m);
            });

            BuildRowSelector(root, "单局节奏：", 930f, -142f, new[]
            {
                ("full", "完整六境大平原 (6区·3天)"),
                ("mvp", "15 分钟速测 MVP (3区·2天)")
            }, 260f, modeCards, id =>
            {
                selectedMode = id == "full" ? V4RunMode.Full50Min : V4RunMode.Mvp15Min;
                titleSelectionDirty = true;
            });

            // 1. 6 职业选择区
            Text archHeader = PersonaUiFactory.CreateText("ArchHdr", root, "1. 选择补笔职业（决定初始流派词条、秘宝与起步构筑）", 18, Color.white, TextAnchor.MiddleLeft, FontStyle.Bold);
            archHeader.rectTransform.anchorMin = new Vector2(0f, 1f);
            archHeader.rectTransform.anchorMax = new Vector2(1f, 1f);
            archHeader.rectTransform.pivot = new Vector2(0f, 1f);
            archHeader.rectTransform.anchoredPosition = new Vector2(76f, -206f);
            archHeader.rectTransform.sizeDelta = new Vector2(-150f, 28f);

            float cardW = 282f;
            float cardH = 128f;
            for (int i = 0; i < V4ExpansionCatalog.Archetypes.Length; i++)
            {
                V4ArchetypeDef arch = V4ExpansionCatalog.Archetypes[i];
                int col = i % 3;
                int row = i / 3;
                string capturedId = arch.Id;
                PersonaSkewGraphic card = PersonaUiFactory.CreateSkewPanel("Arch_" + arch.Id, root, PersonaUiTheme.P3R.BgCard, 12f, 2f, new Color(1f, 1f, 1f, 0.35f), new Vector2(5f, -5f), Color.black);
                RectTransform crt = card.rectTransform;
                crt.anchorMin = new Vector2(0f, 1f);
                crt.anchorMax = new Vector2(0f, 1f);
                crt.pivot = new Vector2(0f, 1f);
                crt.anchoredPosition = new Vector2(76f + col * (cardW + 18f), -244f - row * (cardH + 14f));
                crt.sizeDelta = new Vector2(cardW, cardH);

                Button btn = card.gameObject.AddComponent<Button>();
                btn.targetGraphic = card;
                PersonaSkewGraphic capturedCard = card;
                btn.onClick.AddListener(() => { selectedArchetypeId = capturedId; titleSelectionDirty = true; UiTween.DOPunchScale(capturedCard.rectTransform, 0.06f, 0.18f); });
                card.gameObject.AddComponent<UiMotionInteractable>().Configure(1.028f, 0.97f, false);

                Text title = PersonaUiFactory.CreateText("Title", crt, arch.Icon + " " + arch.Name, 16, Color.white, TextAnchor.UpperLeft, FontStyle.Bold);
                PersonaUiFactory.Stretch(title.rectTransform, 16f, 82f, 12f, 10f);

                Text desc = PersonaUiFactory.CreateText("Desc", crt, arch.Description, 13, PersonaUiTheme.P3R.TextMuted, TextAnchor.UpperLeft);
                PersonaUiFactory.Stretch(desc.rectTransform, 16f, 8f, 12f, 44f);

                archCards.Add(new SelectableCard { Id = arch.Id, Bg = card, Title = title });
            }

            // 2. 4 锁定专属武器区（右侧）
            Text weapHeader = PersonaUiFactory.CreateText("WeapHdr", root, "2. 锁定专属武器（进局不可换！可觉醒3种器铭形态）", 18, Color.white, TextAnchor.MiddleLeft, FontStyle.Bold);
            weapHeader.rectTransform.anchorMin = new Vector2(0f, 1f);
            weapHeader.rectTransform.anchorMax = new Vector2(1f, 1f);
            weapHeader.rectTransform.pivot = new Vector2(0f, 1f);
            weapHeader.rectTransform.anchoredPosition = new Vector2(1010f, -206f);
            weapHeader.rectTransform.sizeDelta = new Vector2(-1050f, 28f);

            var weapons = new[]
            {
                ("carrier_twin_daggers", "双生短刃", "2扳机·高频近战·连击流首选"),
                ("carrier_starfall_bow", "星陨长弓", "2乘区·远程狙击·弹幕核爆"),
                ("carrier_abyss_staff", "渊火法杖", "顺序双效·自带法则槽·元素爆发"),
                ("carrier_titan_hammer", "泰坦重锤", "高负载重击·站桩/护盾震荡")
            };
            float ww = 408f;
            float wh = 128f;
            for (int i = 0; i < weapons.Length; i++)
            {
                int col = i % 2;
                int row = i / 2;
                string wid = weapons[i].Item1;
                PersonaSkewGraphic card = PersonaUiFactory.CreateSkewPanel("Weap_" + wid, root, PersonaUiTheme.P3R.BgCard, 12f, 2f, new Color(1f, 1f, 1f, 0.35f), new Vector2(5f, -5f), Color.black);
                RectTransform crt = card.rectTransform;
                crt.anchorMin = new Vector2(0f, 1f);
                crt.anchorMax = new Vector2(0f, 1f);
                crt.pivot = new Vector2(0f, 1f);
                crt.anchoredPosition = new Vector2(1010f + col * (ww + 18f), -244f - row * (wh + 14f));
                crt.sizeDelta = new Vector2(ww, wh);

                Button btn = card.gameObject.AddComponent<Button>();
                btn.targetGraphic = card;
                PersonaSkewGraphic capturedWCard = card;
                btn.onClick.AddListener(() => { selectedWeaponId = wid; titleSelectionDirty = true; UpdateWeaponModPreview(); UiTween.DOPunchScale(capturedWCard.rectTransform, 0.06f, 0.18f); });
                card.gameObject.AddComponent<UiMotionInteractable>().Configure(1.028f, 0.97f, false);

                Text title = PersonaUiFactory.CreateText("Title", crt, "🔒 " + weapons[i].Item2, 18, Color.white, TextAnchor.UpperLeft, FontStyle.Bold);
                PersonaUiFactory.Stretch(title.rectTransform, 16f, 82f, 12f, 10f);

                Text desc = PersonaUiFactory.CreateText("Desc", crt, weapons[i].Item3, 14, PersonaUiTheme.P3R.TextMuted, TextAnchor.UpperLeft);
                PersonaUiFactory.Stretch(desc.rectTransform, 16f, 10f, 12f, 48f);

                weaponCards.Add(new SelectableCard { Id = wid, Bg = card, Title = title });
            }

            // 器铭预览条（沉稳暗黑炭灰底 + 暗钢边框）
            PersonaSkewGraphic modPreviewBg = PersonaUiFactory.CreateSkewPanel("ModPreview", root, new Color(0.055f, 0.060f, 0.080f, 0.97f), 12f, 1.5f, PersonaUiTheme.P5R.Border, new Vector2(5f, -5f), Color.black);
            modPreviewBg.rectTransform.anchorMin = new Vector2(0f, 1f);
            modPreviewBg.rectTransform.anchorMax = new Vector2(1f, 1f);
            modPreviewBg.rectTransform.pivot = new Vector2(0f, 1f);
            modPreviewBg.rectTransform.anchoredPosition = new Vector2(76f, -542f);
            modPreviewBg.rectTransform.sizeDelta = new Vector2(-152f, 134f);

            weaponModPreviewText = PersonaUiFactory.CreateText("ModPreviewTxt", modPreviewBg.transform, string.Empty, 15, PersonaUiTheme.P5R.TextMuted, TextAnchor.MiddleLeft);
            PersonaUiFactory.Stretch(weaponModPreviewText.rectTransform, 22f, 10f, 22f, 10f);
            UpdateWeaponModPreview();

            // 底部行动按钮栏：全屏唯一主高亮撞色按钮「翻开此页 · 开始生存」，其余辅助按钮全部保持低调哑光暗黑
            Button startBtn = PersonaUiFactory.CreateSkewButton("StartRunBtn", root, "▶ 翻开此页 · 开始生存", 22, PersonaUiTheme.P5R.Accent, Color.white, PersonaUiTheme.P5R.AccentBright, () =>
            {
                runManager.StartNewRun(selectedMode, selectedWeaponId, selectedArchetypeId, false);
            }, 14f, 2f, true);
            RectTransform sRt = startBtn.GetComponent<RectTransform>();
            sRt.anchorMin = new Vector2(0f, 0f);
            sRt.anchorMax = new Vector2(0f, 0f);
            sRt.pivot = new Vector2(0f, 0f);
            sRt.anchoredPosition = new Vector2(76f, 54f);
            sRt.sizeDelta = new Vector2(420f, 68f);

            loadSaveBtn = PersonaUiFactory.CreateSkewButton("LoadSaveBtn", root, "续读夜审存档", 18, PersonaUiTheme.P5R.BgCard, PersonaUiTheme.P5R.Text, PersonaUiTheme.P5R.Border, () =>
            {
                runManager.TryLoadAutoCheckpoint();
            }, 12f, 1.4f);
            RectTransform lRt = loadSaveBtn.GetComponent<RectTransform>();
            lRt.anchorMin = new Vector2(0f, 0f);
            lRt.anchorMax = new Vector2(0f, 0f);
            lRt.pivot = new Vector2(0f, 0f);
            lRt.anchoredPosition = new Vector2(520f, 54f);
            lRt.sizeDelta = new Vector2(240f, 68f);

            lornReplayBtn = PersonaUiFactory.CreateSkewButton("LornReplayBtn", root, "★ 终页试炼 · 勇者洛恩", 18, PersonaUiTheme.P5R.BgCard, PersonaUiTheme.P5R.Text, PersonaUiTheme.P5R.Border, () =>
            {
                runManager.StartNewRun(selectedMode, selectedWeaponId, selectedArchetypeId, true);
            }, 12f, 1.4f);
            RectTransform rRt = lornReplayBtn.GetComponent<RectTransform>();
            rRt.anchorMin = new Vector2(0f, 0f);
            rRt.anchorMax = new Vector2(0f, 0f);
            rRt.pivot = new Vector2(0f, 0f);
            rRt.anchoredPosition = new Vector2(784f, 54f);
            rRt.sizeDelta = new Vector2(320f, 68f);

            Button codexBtn = PersonaUiFactory.CreateSkewButton("TitleCodexBtn", root, "校勘记 · 古字/测试", 18, PersonaUiTheme.P5R.BgCard, PersonaUiTheme.P5R.TextMuted, PersonaUiTheme.P5R.Border, () =>
            {
                runManager.OpenCodexFromTitle();
            }, 12f, 1.4f);
            RectTransform cRt = codexBtn.GetComponent<RectTransform>();
            cRt.anchorMin = new Vector2(1f, 0f);
            cRt.anchorMax = new Vector2(1f, 0f);
            cRt.pivot = new Vector2(1f, 0f);
            cRt.anchoredPosition = new Vector2(-76f, 54f);
            cRt.sizeDelta = new Vector2(240f, 68f);

            return root.gameObject;
        }

        private void BuildRowSelector(Transform parent, string label, float x, float y, (string, string)[] items, float btnW, List<SelectableCard> store, Action<string> onPick)
        {
            Text lbl = PersonaUiFactory.CreateText("Lbl_" + label, parent, label, 15, PersonaUiTheme.P3R.TextMuted, TextAnchor.MiddleLeft, FontStyle.Bold);
            lbl.rectTransform.anchorMin = new Vector2(0f, 1f);
            lbl.rectTransform.anchorMax = new Vector2(0f, 1f);
            lbl.rectTransform.pivot = new Vector2(0f, 1f);
            lbl.rectTransform.anchoredPosition = new Vector2(x, y);
            lbl.rectTransform.sizeDelta = new Vector2(126f, 38f);

            for (int i = 0; i < items.Length; i++)
            {
                string id = items[i].Item1;
                string txt = items[i].Item2;
                PersonaSkewGraphic bg = PersonaUiFactory.CreateSkewPanel("Sel_" + id, parent, PersonaUiTheme.P3R.BgCard, 10f, 2f, new Color(1f, 1f, 1f, 0.35f), new Vector2(3f, -3f), Color.black);
                RectTransform rt = bg.rectTransform;
                rt.anchorMin = new Vector2(0f, 1f);
                rt.anchorMax = new Vector2(0f, 1f);
                rt.pivot = new Vector2(0f, 1f);
                rt.anchoredPosition = new Vector2(x + 128f + i * (btnW + 12f), y);
                rt.sizeDelta = new Vector2(btnW, 38f);

                Button btn = bg.gameObject.AddComponent<Button>();
                btn.targetGraphic = bg;
                PersonaSkewGraphic capBg = bg;
                btn.onClick.AddListener(() => { onPick(id); UiTween.DOPunchScale(capBg.rectTransform, 0.06f, 0.16f); });
                bg.gameObject.AddComponent<UiMotionInteractable>().Configure(1.03f, 0.97f, false);

                Text t = PersonaUiFactory.CreateText("Txt", rt, txt, 14, Color.white, TextAnchor.MiddleCenter, FontStyle.Bold);
                PersonaUiFactory.Stretch(t.rectTransform, 8f, 2f, 8f, 2f);
                store.Add(new SelectableCard { Id = id, Bg = bg, Title = t });
            }
        }

        private void UpdateWeaponModPreview()
        {
            List<V4WeaponModDef> mods = V4ExpansionCatalog.GetWeaponModsForCarrier(selectedWeaponId);
            System.Text.StringBuilder sb = new System.Text.StringBuilder(256);
            sb.AppendLine("★ 本武器可觉醒的 3 种专属「器铭 · 普攻形态改写」（商店 / 精英 / 夜审 / 升级领悟解锁，工坊内一键切换）：");
            for (int i = 0; i < mods.Count; i++)
            {
                sb.Append("  ").Append(mods[i].Icon).Append(" 【").Append(mods[i].Name).Append("】(").Append(mods[i].Tag).Append(") — ").AppendLine(mods[i].Description);
            }
            weaponModPreviewText.text = sb.ToString();
        }

        private void RefreshTitleSelections(PersonaPalette pal, PersonaThemeMode themeMode)
        {
            string themeId = themeMode == PersonaThemeMode.P3R ? "p3r" : "p5r";
            string modeId = selectedMode == V4RunMode.Full50Min ? "full" : "mvp";

            // 全屏严格单色统一：未选中项为静默哑光深灰，所有选中项统一用同一个主撞色（朱绯红）高亮，绝不同屏混红黄蓝！
            Color darkIdle = pal.BgCard;
            Color subtleRim = pal.Border;
            titleAccentBeam.Configure(new Color(pal.Accent.r, pal.Accent.g, pal.Accent.b, 0.055f), 140f);

            ApplySelectionVisuals(themeCards, themeId, pal.Accent, darkIdle, subtleRim);
            ApplySelectionVisuals(modeCards, modeId, pal.Accent, darkIdle, subtleRim);
            ApplySelectionVisuals(archCards, selectedArchetypeId, pal.Accent, darkIdle, subtleRim);
            ApplySelectionVisuals(weaponCards, selectedWeaponId, pal.Accent, darkIdle, subtleRim);
        }

        private static void ApplySelectionVisuals(List<SelectableCard> list, string activeId, Color activeCol, Color idleCol, Color idleBorder)
        {
            for (int i = 0; i < list.Count; i++)
            {
                bool on = list[i].Id == activeId;
                Color fill = on ? Color.Lerp(idleCol, activeCol, 0.14f) : idleCol;
                list[i].Bg.Configure(fill, 12f, on ? 2.0f : 1.1f, on ? activeCol : idleBorder, new Vector2(5f, -5f), Color.black);
                list[i].Title.color = on ? Color.white : new Color(0.76f, 0.76f, 0.80f, 1f);
            }
        }

        private GameObject BuildStoryStage(Transform parent)
        {
            RectTransform root = PersonaUiFactory.CreateRect("StoryStage", parent);
            PersonaUiFactory.Stretch(root);
            PersonaUiFactory.CreateSolidImage("Backdrop", root, new Color(0.01f, 0.01f, 0.015f, 0.88f));

            storyCardBg = PersonaUiFactory.CreateSkewPanel("StoryCard", root, PersonaUiTheme.P5R.Bg, 14f, 1.6f, PersonaUiTheme.P5R.Border, new Vector2(10f, -10f), Color.black);
            RectTransform rt = storyCardBg.rectTransform;
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = new Vector2(980f, 560f);

            PersonaSkewGraphic storyRibbon = PersonaUiFactory.CreateSkewPanel("StoryRibbon", rt, PersonaUiTheme.P5R.Accent, 10f);
            storyRibbon.raycastTarget = false;
            storyRibbon.rectTransform.anchorMin = new Vector2(0f, 1f);
            storyRibbon.rectTransform.anchorMax = new Vector2(1f, 1f);
            storyRibbon.rectTransform.pivot = new Vector2(0.5f, 1f);
            storyRibbon.rectTransform.anchoredPosition = new Vector2(0f, -2f);
            storyRibbon.rectTransform.sizeDelta = new Vector2(-16f, 3.5f);

            storyKickerText = PersonaUiFactory.CreateText("Kicker", rt, "UNFINISHED PAGE", 15, PersonaUiTheme.P5R.Accent, TextAnchor.MiddleLeft, FontStyle.Bold);
            storyKickerText.rectTransform.anchorMin = new Vector2(0f, 1f);
            storyKickerText.rectTransform.anchorMax = new Vector2(1f, 1f);
            storyKickerText.rectTransform.pivot = new Vector2(0.5f, 1f);
            storyKickerText.rectTransform.anchoredPosition = new Vector2(0f, -24f);
            storyKickerText.rectTransform.sizeDelta = new Vector2(-80f, 26f);

            storyTitleText = PersonaUiFactory.CreateText("Title", rt, "标题", 32, Color.white, TextAnchor.MiddleLeft, FontStyle.Bold);
            storyTitleText.rectTransform.anchorMin = new Vector2(0f, 1f);
            storyTitleText.rectTransform.anchorMax = new Vector2(1f, 1f);
            storyTitleText.rectTransform.pivot = new Vector2(0.5f, 1f);
            storyTitleText.rectTransform.anchoredPosition = new Vector2(0f, -54f);
            storyTitleText.rectTransform.sizeDelta = new Vector2(-80f, 44f);

            storyBodyText = PersonaUiFactory.CreateText("Body", rt, string.Empty, 19, PersonaUiTheme.P5R.Text, TextAnchor.UpperLeft);
            PersonaUiFactory.Stretch(storyBodyText.rectTransform, 44f, 96f, 44f, 114f);

            Button okBtn = PersonaUiFactory.CreateSkewButton("StoryOkBtn", rt, "继续", 20, PersonaUiTheme.P5R.Accent, Color.white, PersonaUiTheme.P5R.AccentBright, () =>
            {
                if (runManager.ActiveStoryScript != null) runManager.CloseStoryModal();
                else runManager.ReturnToTitle();
            }, 12f, 1.8f, true);
            RectTransform bRt = okBtn.GetComponent<RectTransform>();
            bRt.anchorMin = new Vector2(1f, 0f);
            bRt.anchorMax = new Vector2(1f, 0f);
            bRt.pivot = new Vector2(1f, 0f);
            bRt.anchoredPosition = new Vector2(-42f, 28f);
            bRt.sizeDelta = new Vector2(280f, 54f);
            storyBtnText = okBtn.GetComponentInChildren<Text>();

            root.gameObject.SetActive(false);
            return root.gameObject;
        }

        private GameObject BuildCutInBanner(Transform parent)
        {
            RectTransform root = PersonaUiFactory.CreateRect("CutInOverlay", parent);
            PersonaUiFactory.Stretch(root);

            cutInBandBg = PersonaUiFactory.CreateSkewPanel("CutInBand", root, new Color(0.04f, 0.04f, 0.07f, 0.96f), 26f, 3f, PersonaUiTheme.P5R.Accent, new Vector2(0f, -8f), Color.black);
            cutInBandRt = cutInBandBg.rectTransform;
            cutInBandRt.anchorMin = new Vector2(0.5f, 0.5f);
            cutInBandRt.anchorMax = new Vector2(0.5f, 0.5f);
            cutInBandRt.sizeDelta = new Vector2(1680f, 152f);
            cutInBandRt.localRotation = Quaternion.Euler(0f, 0f, -2.6f);
            cutInBandBg.raycastTarget = false;

            cutInAccentStripe = PersonaUiFactory.CreateSkewPanel("Stripe", cutInBandRt, PersonaUiTheme.P5R.Accent, 22f);
            cutInAccentStripe.raycastTarget = false;
            cutInAccentStripe.rectTransform.anchorMin = new Vector2(0f, 1f);
            cutInAccentStripe.rectTransform.anchorMax = new Vector2(1f, 1f);
            cutInAccentStripe.rectTransform.pivot = new Vector2(0.5f, 1f);
            cutInAccentStripe.rectTransform.sizeDelta = new Vector2(0f, 10f);

            cutInWatermark = PersonaUiFactory.CreateText("Watermark", cutInBandRt, "页", 136, new Color(1f, 1f, 1f, 0.08f), TextAnchor.MiddleRight, FontStyle.Bold, false);
            PersonaUiFactory.Stretch(cutInWatermark.rectTransform, 0f, -20f, 110f, -20f);

            cutInStamp = PersonaUiFactory.CreateText("Stamp", cutInBandRt, "★", 72, PersonaUiTheme.P5R.Accent, TextAnchor.MiddleCenter, FontStyle.Bold);
            cutInStamp.rectTransform.anchorMin = new Vector2(0f, 0.5f);
            cutInStamp.rectTransform.anchorMax = new Vector2(0f, 0.5f);
            cutInStamp.rectTransform.anchoredPosition = new Vector2(210f, 0f);
            cutInStamp.rectTransform.sizeDelta = new Vector2(110f, 110f);

            cutInKicker = PersonaUiFactory.CreateText("Kicker", cutInBandRt, "SHOWTIME", 18, PersonaUiTheme.P5R.AccentBright, TextAnchor.MiddleLeft, FontStyle.Bold);
            cutInKicker.rectTransform.anchorMin = new Vector2(0f, 1f);
            cutInKicker.rectTransform.anchorMax = new Vector2(1f, 1f);
            cutInKicker.rectTransform.pivot = new Vector2(0f, 1f);
            cutInKicker.rectTransform.anchoredPosition = new Vector2(290f, -18f);
            cutInKicker.rectTransform.sizeDelta = new Vector2(-360f, 26f);

            cutInTitle = PersonaUiFactory.CreateText("Title", cutInBandRt, "TITLE", 44, Color.white, TextAnchor.MiddleLeft, FontStyle.Bold);
            cutInTitle.rectTransform.anchorMin = new Vector2(0f, 0.5f);
            cutInTitle.rectTransform.anchorMax = new Vector2(1f, 0.5f);
            cutInTitle.rectTransform.anchoredPosition = new Vector2(290f, -2f);
            cutInTitle.rectTransform.sizeDelta = new Vector2(-360f, 56f);

            cutInSub = PersonaUiFactory.CreateText("Sub", cutInBandRt, "SUB", 18, new Color(0.92f, 0.92f, 0.96f, 1f), TextAnchor.MiddleLeft);
            cutInSub.rectTransform.anchorMin = new Vector2(0f, 0f);
            cutInSub.rectTransform.anchorMax = new Vector2(1f, 0f);
            cutInSub.rectTransform.pivot = new Vector2(0f, 0f);
            cutInSub.rectTransform.anchoredPosition = new Vector2(290f, 14f);
            cutInSub.rectTransform.sizeDelta = new Vector2(-360f, 28f);

            root.gameObject.SetActive(false);
            return root.gameObject;
        }

        private GameObject BuildSlashTransition(Transform parent)
        {
            RectTransform root = PersonaUiFactory.CreateRect("SlashTransition", parent);
            PersonaUiFactory.Stretch(root);

            for (int i = 0; i < 4; i++)
            {
                PersonaSkewGraphic g = PersonaUiFactory.CreateSkewPanel("Shard_" + i, root, Color.black, 48f);
                g.raycastTarget = false;
                RectTransform rt = g.rectTransform;
                rt.anchorMin = new Vector2(0.5f, 0.5f);
                rt.anchorMax = new Vector2(0.5f, 0.5f);
                rt.sizeDelta = new Vector2(2400f, 300f);
                transShards[i] = rt;
                transShardGraphics[i] = g;
            }

            transLabel = PersonaUiFactory.CreateText("TransLabel", root, "翻开此页", 56, Color.white, TextAnchor.MiddleCenter, FontStyle.Bold);
            PersonaUiFactory.Stretch(transLabel.rectTransform);
            root.gameObject.SetActive(false);
            return root.gameObject;
        }
    }
}
