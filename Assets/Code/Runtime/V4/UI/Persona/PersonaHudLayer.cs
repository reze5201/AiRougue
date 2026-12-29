using System;
using System.Collections.Generic;
using AiRougue.Core.V4.Data;
using AiRougue.Core.V4.Engine;
using AiRougue.Core.V4.Expansion;
using AiRougue.Core.V4.OpenWorld;
using AiRougue.Core.V4.Story;
using AiRougue.Runtime.V4.App;
using AiRougue.Runtime.V4.Combat;
using UnityEngine;
using UnityEngine.UI;

namespace AiRougue.Runtime.V4.UI.Persona
{
    /// <summary>
    /// 局内 Persona 动效 HUD 层：
    /// 1. 动态状态暗角（受击/低血心跳/夜审炽红/洛恩晨金）
    /// 2. 左上斜切主角卡（延迟白金残影血条、护盾叠条、耐力/法力、稿次印章、回页签、流派称号与秘宝徽章、受击抖动）
    /// 3. 左上角「阿句 // NAVI」战况战术通讯弹窗
    /// 4. 顶部中置 Persona 日历昼夜盘 + 提前入夜按钮 + 毒圈警报 + 祭坛试炼条 + Boss 残影血条（含洛恩四状态与承教收笔）
    /// 5. 右上斜切指令簇（工坊/地图/校勘记/双魂主题切换）+ 精简溯源安全阀滚动条
    /// 6. 右侧 Persona 连击标尺（弹性缩放 + CRIT/WEAK 斜印 + 衰减条）
    /// 7. 底部四联载体卡组（锁定专属武器+当前器铭徽章 + 3核心技能 + 冷却进度）+ 交互提示与 Toast
    /// </summary>
    public sealed class PersonaHudLayer
    {
        private readonly V4PlainsRunManager runManager;
        private readonly Action onCycleTheme;
        private readonly GameObject rootGo;

        // 暗角
        private Image vignetteTop;
        private Image vignetteBottom;
        private Image vignetteLeft;
        private Image vignetteRight;
        private float hurtFlashTimer;

        // 左上主角卡
        private RectTransform heroCardRt;
        private PersonaSkewGraphic heroCardBg;
        private PersonaSkewGraphic heroAccentBar;
        private Text heroDraftBadge;
        private Text heroHeaderText;
        private Text heroSubText;
        private Text heroHpText;
        private PersonaSkewGraphic hpGhostBar;
        private PersonaSkewGraphic hpFillBar;
        private PersonaSkewGraphic shieldFillBar;
        private PersonaSkewGraphic staminaFillBar;
        private PersonaSkewGraphic manaFillBar;
        private Text heroRelicTitleText;
        private float hpGhostRatio = 1f;
        private float heroShakeTimer;
        private Vector2 heroBasePos;

        // 阿句 Navi 通讯
        private RectTransform naviRt;
        private PersonaSkewGraphic naviBg;
        private PersonaSkewGraphic naviAccent;
        private Text naviTagText;
        private Text naviBodyText;
        private float naviTimer;
        private float naviAnim;

        // 顶部昼夜盘
        private PersonaSkewGraphic phaseBg;
        private PersonaSkewGraphic phaseStrip;
        private Text phaseTitleText;
        private Text phaseSubText;
        private Text phaseWarnText;
        private Button earlyNightBtn;

        // Boss 条
        private GameObject bossGo;
        private PersonaSkewGraphic bossBg;
        private Text bossTitleText;
        private Text bossHpText;
        private PersonaSkewGraphic bossGhostBar;
        private PersonaSkewGraphic bossFillBar;
        private Text bossLornStatusText;
        private Button lornYieldBtn;
        private float bossGhostRatio = 1f;
        private int lastBossId = -1;

        // 右上指令簇 + 溯源
        private Button themeBtn;
        private Text themeBtnLabel;
        private PersonaSkewGraphic traceBg;
        private Text traceText;

        // 右侧 Combo 标尺
        private RectTransform comboRt;
        private PersonaSkewGraphic comboBg;
        private Text comboNumText;
        private Text comboTagText;
        private PersonaSkewGraphic comboDecayBar;
        private float comboPunchTimer;
        private float comboDisplayTimer;
        private int currentCombo;
        private string currentComboTag = "HITS!";

        // 底部 4 载体卡组 + 交互提示 + Toast
        private readonly CarrierCardSlot[] carrierCards = new CarrierCardSlot[4];
        private GameObject interactGo;
        private PersonaSkewGraphic interactBg;
        private Text interactText;
        private GameObject toastGo;
        private PersonaSkewGraphic toastBg;
        private Text toastText;

        private string lastPaletteId;
        private PersonaThemeMode lastThemeMode = (PersonaThemeMode)(-1);
        private Color lastVignetteColor = new Color(-1f, -1f, -1f, -1f);
        private int lastBossHpShown = -1;
        private int lastBossMaxHpShown = -1;
        private bool lastBossEnragedShown;
        private readonly System.Text.StringBuilder sharedSb = new System.Text.StringBuilder(256);
        private float slowTextRefreshTimer;

        private sealed class CarrierCardSlot
        {
            public GameObject Go;
            public PersonaSkewGraphic Bg;
            public PersonaSkewGraphic Accent;
            public Text Header;
            public Text Sub;
            public PersonaSkewGraphic CdFill;
        }

        public PersonaHudLayer(Transform canvasRoot, V4PlainsRunManager manager, Action cycleThemeCallback)
        {
            runManager = manager;
            onCycleTheme = cycleThemeCallback;

            RectTransform rt = PersonaUiFactory.CreateRect("PersonaHudLayer", canvasRoot);
            PersonaUiFactory.Stretch(rt);
            rootGo = rt.gameObject;

            BuildVignette(rt);
            BuildHeroCard(rt);
            BuildNaviBox(rt);
            BuildTopPhaseDial(rt);
            BuildBossBar(rt);
            BuildTopRightCluster(rt);
            BuildComboCounter(rt);
            BuildBottomDock(rt);
        }

        public void SetVisible(bool visible)
        {
            if (rootGo.activeSelf != visible)
            {
                rootGo.SetActive(visible);
                if (visible)
                {
                    // 入场流畅错峰动效（类 DOTween OutExpo / OutBack）
                    UiTween.DOFade(rootGo, 0f, 1f, 0.22f, UiEase.OutCubic);
                    UiTween.DOAnchorPosFrom(heroCardRt, heroBasePos + new Vector2(-42f, 0f), heroBasePos, 0.28f, UiEase.OutExpo);
                    if (phaseBg != null) UiTween.DOAnchorPosFrom(phaseBg.rectTransform, new Vector2(0f, 44f), new Vector2(0f, -14f), 0.28f, UiEase.OutExpo);
                }
            }
        }

        public void TriggerPlayerHurt()
        {
            hurtFlashTimer = 0.42f;
            heroShakeTimer = 0.28f;
            UiTween.DOShake(heroCardRt, heroBasePos, 11f, 0.26f);
        }

        public void ShowNavi(string line)
        {
            if (string.IsNullOrEmpty(line)) return;
            naviBodyText.text = line;
            naviTimer = 5.2f;
        }

        public void TriggerCombo(int combo, bool isCrit, bool isWeak, string label)
        {
            currentCombo = combo;
            comboDisplayTimer = 3.2f;
            comboPunchTimer = 0.22f;
            if (!string.IsNullOrEmpty(label)) currentComboTag = label;
            else if (isCrit) currentComboTag = "CRITICAL!";
            else if (isWeak) currentComboTag = "WEAK!";
            else currentComboTag = "HITS!";

            comboNumText.text = combo.ToString();
            comboTagText.text = currentComboTag;
            UiTween.DOPunchScale(comboRt, isCrit ? 0.24f : 0.14f, 0.22f);
        }

        public void Tick(float udt, PersonaPalette pal, PersonaThemeMode themeMode)
        {
            if (!rootGo.activeSelf || runManager == null || runManager.Session == null) return;

            if (lastPaletteId != pal.Id)
            {
                ApplyPalette(pal);
                lastPaletteId = pal.Id;
            }
            if (lastThemeMode != themeMode)
            {
                lastThemeMode = themeMode;
                themeBtnLabel.text = "风格:" + PersonaUiTheme.GetModeLabel(themeMode);
            }

            V4OpenWorldSession session = runManager.Session;
            V4PlayerRuntimeState p = session.PlayerState;
            V4RunBuildState build = session.BuildState;

            UpdateVignette(udt, pal, session, p);
            UpdateHeroCard(udt, pal, session, p, build);
            UpdateNavi(udt);
            UpdateCombo(udt, pal);
            UpdateBossBar(udt, pal, runManager.ActiveBossActor);

            slowTextRefreshTimer -= udt;
            if (slowTextRefreshTimer <= 0f)
            {
                slowTextRefreshTimer = 0.10f;
                UpdatePhaseDial(session, p);
                UpdateTraceTicker(session.Engine);
                UpdateCarrierDock(pal, session, build);
                UpdateInteractAndToast();
            }
        }

        private void BuildVignette(Transform parent)
        {
            vignetteTop = PersonaUiFactory.CreateSolidImage("VigTop", parent, Color.clear);
            vignetteTop.raycastTarget = false;
            vignetteTop.rectTransform.anchorMin = new Vector2(0f, 1f);
            vignetteTop.rectTransform.anchorMax = new Vector2(1f, 1f);
            vignetteTop.rectTransform.pivot = new Vector2(0.5f, 1f);
            vignetteTop.rectTransform.sizeDelta = new Vector2(0f, 34f);

            vignetteBottom = PersonaUiFactory.CreateSolidImage("VigBot", parent, Color.clear);
            vignetteBottom.raycastTarget = false;
            vignetteBottom.rectTransform.anchorMin = new Vector2(0f, 0f);
            vignetteBottom.rectTransform.anchorMax = new Vector2(1f, 0f);
            vignetteBottom.rectTransform.pivot = new Vector2(0.5f, 0f);
            vignetteBottom.rectTransform.sizeDelta = new Vector2(0f, 34f);

            vignetteLeft = PersonaUiFactory.CreateSolidImage("VigLeft", parent, Color.clear);
            vignetteLeft.raycastTarget = false;
            vignetteLeft.rectTransform.anchorMin = new Vector2(0f, 0f);
            vignetteLeft.rectTransform.anchorMax = new Vector2(0f, 1f);
            vignetteLeft.rectTransform.pivot = new Vector2(0f, 0.5f);
            vignetteLeft.rectTransform.sizeDelta = new Vector2(28f, 0f);

            vignetteRight = PersonaUiFactory.CreateSolidImage("VigRight", parent, Color.clear);
            vignetteRight.raycastTarget = false;
            vignetteRight.rectTransform.anchorMin = new Vector2(1f, 0f);
            vignetteRight.rectTransform.anchorMax = new Vector2(1f, 1f);
            vignetteRight.rectTransform.pivot = new Vector2(1f, 0.5f);
            vignetteRight.rectTransform.sizeDelta = new Vector2(28f, 0f);
        }

        private void BuildHeroCard(Transform parent)
        {
            heroCardBg = PersonaUiFactory.CreateSkewPanel("HeroStatusCard", parent, PersonaUiTheme.P5R.Bg, 14f, 1.5f, PersonaUiTheme.P5R.Border, new Vector2(6f, -6f), PersonaUiTheme.P5R.Shadow);
            heroCardRt = heroCardBg.rectTransform;
            heroCardRt.anchorMin = new Vector2(0f, 1f);
            heroCardRt.anchorMax = new Vector2(0f, 1f);
            heroCardRt.pivot = new Vector2(0f, 1f);
            heroBasePos = new Vector2(24f, -18f);
            heroCardRt.anchoredPosition = heroBasePos;
            heroCardRt.sizeDelta = new Vector2(448f, 178f);

            heroAccentBar = PersonaUiFactory.CreateSkewPanel("AccentRibbon", heroCardRt, PersonaUiTheme.P5R.Accent, 10f);
            heroAccentBar.rectTransform.anchorMin = new Vector2(0f, 1f);
            heroAccentBar.rectTransform.anchorMax = new Vector2(1f, 1f);
            heroAccentBar.rectTransform.pivot = new Vector2(0.5f, 1f);
            heroAccentBar.rectTransform.anchoredPosition = new Vector2(0f, -2f);
            heroAccentBar.rectTransform.sizeDelta = new Vector2(-12f, 3f);

            heroDraftBadge = PersonaUiFactory.CreateText("DraftSeal", heroCardRt, "初稿", 14, PersonaUiTheme.P5R.TextMuted, TextAnchor.MiddleRight, FontStyle.Bold);
            heroDraftBadge.rectTransform.anchorMin = new Vector2(0.65f, 1f);
            heroDraftBadge.rectTransform.anchorMax = new Vector2(1f, 1f);
            heroDraftBadge.rectTransform.pivot = new Vector2(1f, 1f);
            heroDraftBadge.rectTransform.anchoredPosition = new Vector2(-14f, -12f);
            heroDraftBadge.rectTransform.sizeDelta = new Vector2(0f, 24f);

            heroHeaderText = PersonaUiFactory.CreateText("HeroHeader", heroCardRt, "Lv.1 余白", 20, PersonaUiTheme.P5R.Text, TextAnchor.MiddleLeft, FontStyle.Bold);
            heroHeaderText.rectTransform.anchorMin = new Vector2(0f, 1f);
            heroHeaderText.rectTransform.anchorMax = new Vector2(0.75f, 1f);
            heroHeaderText.rectTransform.pivot = new Vector2(0f, 1f);
            heroHeaderText.rectTransform.anchoredPosition = new Vector2(18f, -10f);
            heroHeaderText.rectTransform.sizeDelta = new Vector2(0f, 28f);

            heroSubText = PersonaUiFactory.CreateText("HeroSub", heroCardRt, "墨金 0 | 背包 0/12 | 回页签 就绪", 14, PersonaUiTheme.P5R.TextMuted);
            heroSubText.rectTransform.anchorMin = new Vector2(0f, 1f);
            heroSubText.rectTransform.anchorMax = new Vector2(1f, 1f);
            heroSubText.rectTransform.pivot = new Vector2(0f, 1f);
            heroSubText.rectTransform.anchoredPosition = new Vector2(18f, -38f);
            heroSubText.rectTransform.sizeDelta = new Vector2(-30f, 22f);

            // HP Bar (极暗黑槽底 + 素白残影 + 唯一朱绯红血条 + 素白护盾叠条)
            RectTransform hpTrack = PersonaUiFactory.CreateSkewPanel("HpTrack", heroCardRt, PersonaUiTheme.P5R.BgDeep, 10f, 1.2f, PersonaUiTheme.P5R.Border).rectTransform;
            hpTrack.anchorMin = new Vector2(0f, 1f);
            hpTrack.anchorMax = new Vector2(1f, 1f);
            hpTrack.pivot = new Vector2(0f, 1f);
            hpTrack.anchoredPosition = new Vector2(18f, -64f);
            hpTrack.sizeDelta = new Vector2(-36f, 26f);

            hpGhostBar = PersonaUiFactory.CreateSkewPanel("HpGhost", hpTrack, PersonaUiTheme.P5R.HpGhost, 10f);
            hpGhostBar.rectTransform.anchorMin = Vector2.zero;
            hpGhostBar.rectTransform.anchorMax = new Vector2(1f, 1f);
            hpGhostBar.rectTransform.offsetMin = new Vector2(2f, 2f);
            hpGhostBar.rectTransform.offsetMax = new Vector2(-2f, -2f);

            hpFillBar = PersonaUiFactory.CreateSkewPanel("HpFill", hpTrack, PersonaUiTheme.P5R.HpFill, 10f);
            hpFillBar.rectTransform.anchorMin = Vector2.zero;
            hpFillBar.rectTransform.anchorMax = new Vector2(1f, 1f);
            hpFillBar.rectTransform.offsetMin = new Vector2(2f, 2f);
            hpFillBar.rectTransform.offsetMax = new Vector2(-2f, -2f);

            shieldFillBar = PersonaUiFactory.CreateSkewPanel("ShieldFill", hpTrack, PersonaUiTheme.P5R.ShieldFill, 8f);
            shieldFillBar.rectTransform.anchorMin = new Vector2(0f, 0f);
            shieldFillBar.rectTransform.anchorMax = new Vector2(0f, 0.36f);
            shieldFillBar.rectTransform.offsetMin = new Vector2(2f, 1f);
            shieldFillBar.rectTransform.offsetMax = new Vector2(-2f, 0f);

            heroHpText = PersonaUiFactory.CreateText("HpText", hpTrack, "HP 100 / 100", 14, Color.white, TextAnchor.MiddleLeft, FontStyle.Bold);
            PersonaUiFactory.Stretch(heroHpText.rectTransform, 10f, 0f, 8f, 0f);

            // 耐力与法力统一无彩色灰阶（浅银灰 / 沉炭灰），绝不抢红血条视觉焦点
            RectTransform staTrack = PersonaUiFactory.CreateSkewPanel("StaTrack", heroCardRt, PersonaUiTheme.P5R.BgDeep, 8f, 1f, PersonaUiTheme.P5R.BorderSubtle).rectTransform;
            staTrack.anchorMin = new Vector2(0f, 1f);
            staTrack.anchorMax = new Vector2(0.49f, 1f);
            staTrack.pivot = new Vector2(0f, 1f);
            staTrack.anchoredPosition = new Vector2(18f, -96f);
            staTrack.sizeDelta = new Vector2(-22f, 14f);
            staminaFillBar = PersonaUiFactory.CreateSkewPanel("StaFill", staTrack, PersonaUiTheme.P5R.StaminaFill, 8f);
            PersonaUiFactory.Stretch(staminaFillBar.rectTransform, 2f, 2f, 2f, 2f);

            RectTransform mpTrack = PersonaUiFactory.CreateSkewPanel("MpTrack", heroCardRt, PersonaUiTheme.P5R.BgDeep, 8f, 1f, PersonaUiTheme.P5R.BorderSubtle).rectTransform;
            mpTrack.anchorMin = new Vector2(0.51f, 1f);
            mpTrack.anchorMax = new Vector2(1f, 1f);
            mpTrack.pivot = new Vector2(0f, 1f);
            mpTrack.anchoredPosition = new Vector2(4f, -96f);
            mpTrack.sizeDelta = new Vector2(-22f, 14f);
            manaFillBar = PersonaUiFactory.CreateSkewPanel("MpFill", mpTrack, PersonaUiTheme.P5R.ManaFill, 8f);
            PersonaUiFactory.Stretch(manaFillBar.rectTransform, 2f, 2f, 2f, 2f);

            heroRelicTitleText = PersonaUiFactory.CreateText("RelicTitle", heroCardRt, "秘宝: 暂无  |  流派称号: 探索中", 13, PersonaUiTheme.P5R.TextMuted, TextAnchor.UpperLeft, FontStyle.Bold);
            heroRelicTitleText.rectTransform.anchorMin = new Vector2(0f, 0f);
            heroRelicTitleText.rectTransform.anchorMax = new Vector2(1f, 1f);
            heroRelicTitleText.rectTransform.offsetMin = new Vector2(18f, 8f);
            heroRelicTitleText.rectTransform.offsetMax = new Vector2(-16f, -116f);
        }

        private void BuildNaviBox(Transform parent)
        {
            naviBg = PersonaUiFactory.CreateSkewPanel("AjuNaviBox", parent, PersonaUiTheme.P5R.Bg, 12f, 1.5f, PersonaUiTheme.P5R.Border, new Vector2(5f, -5f), PersonaUiTheme.P5R.Shadow);
            naviRt = naviBg.rectTransform;
            naviRt.anchorMin = new Vector2(0f, 1f);
            naviRt.anchorMax = new Vector2(0f, 1f);
            naviRt.pivot = new Vector2(0f, 1f);
            naviRt.anchoredPosition = new Vector2(-500f, -206f);
            naviRt.sizeDelta = new Vector2(436f, 74f);

            naviAccent = PersonaUiFactory.CreateSkewPanel("NaviTab", naviRt, PersonaUiTheme.P5R.Accent, 8f);
            naviAccent.rectTransform.anchorMin = new Vector2(0f, 1f);
            naviAccent.rectTransform.anchorMax = new Vector2(0f, 1f);
            naviAccent.rectTransform.pivot = new Vector2(0f, 1f);
            naviAccent.rectTransform.anchoredPosition = new Vector2(12f, 10f);
            naviAccent.rectTransform.sizeDelta = new Vector2(142f, 22f);

            naviTagText = PersonaUiFactory.CreateText("NaviTag", naviAccent.transform, "阿句 // NAVI", 12, Color.white, TextAnchor.MiddleCenter, FontStyle.Bold);
            PersonaUiFactory.Stretch(naviTagText.rectTransform, 4f, 0f, 4f, 0f);

            naviBodyText = PersonaUiFactory.CreateText("NaviBody", naviRt, string.Empty, 14, PersonaUiTheme.P5R.Text, TextAnchor.MiddleLeft, FontStyle.Normal);
            PersonaUiFactory.Stretch(naviBodyText.rectTransform, 18f, 6f, 14f, 16f);
            naviRt.gameObject.SetActive(false);
        }

        private void BuildTopPhaseDial(Transform parent)
        {
            phaseBg = PersonaUiFactory.CreateSkewPanel("PhaseDial", parent, PersonaUiTheme.P5R.Bg, 14f, 1.5f, PersonaUiTheme.P5R.Border, new Vector2(6f, -6f), PersonaUiTheme.P5R.Shadow);
            RectTransform rt = phaseBg.rectTransform;
            rt.anchorMin = new Vector2(0.5f, 1f);
            rt.anchorMax = new Vector2(0.5f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.anchoredPosition = new Vector2(0f, -14f);
            rt.sizeDelta = new Vector2(640f, 92f);

            phaseStrip = PersonaUiFactory.CreateSkewPanel("PhaseStrip", rt, PersonaUiTheme.P5R.Accent, 10f);
            phaseStrip.rectTransform.anchorMin = new Vector2(0f, 1f);
            phaseStrip.rectTransform.anchorMax = new Vector2(1f, 1f);
            phaseStrip.rectTransform.pivot = new Vector2(0.5f, 1f);
            phaseStrip.rectTransform.anchoredPosition = new Vector2(0f, -2f);
            phaseStrip.rectTransform.sizeDelta = new Vector2(-14f, 3f);

            phaseTitleText = PersonaUiFactory.CreateText("PhaseTitle", rt, "Day 1/2 · 白天探索   03:00", 20, PersonaUiTheme.P5R.Text, TextAnchor.MiddleLeft, FontStyle.Bold);
            phaseTitleText.rectTransform.anchorMin = new Vector2(0f, 1f);
            phaseTitleText.rectTransform.anchorMax = new Vector2(0.74f, 1f);
            phaseTitleText.rectTransform.pivot = new Vector2(0f, 1f);
            phaseTitleText.rectTransform.anchoredPosition = new Vector2(20f, -12f);
            phaseTitleText.rectTransform.sizeDelta = new Vector2(0f, 30f);

            earlyNightBtn = PersonaUiFactory.CreateSkewButton("EarlyNightBtn", rt, "提前入夜", 13, PersonaUiTheme.P5R.BgCard, PersonaUiTheme.P5R.Accent, PersonaUiTheme.P5R.Accent, () => runManager.SummonNightEarly(), 8f, 1.4f);
            RectTransform eRt = earlyNightBtn.GetComponent<RectTransform>();
            eRt.anchorMin = new Vector2(1f, 1f);
            eRt.anchorMax = new Vector2(1f, 1f);
            eRt.pivot = new Vector2(1f, 1f);
            eRt.anchoredPosition = new Vector2(-18f, -12f);
            eRt.sizeDelta = new Vector2(114f, 28f);

            phaseSubText = PersonaUiFactory.CreateText("PhaseSub", rt, "生态区 | 安全区", 14, PersonaUiTheme.P5R.TextMuted, TextAnchor.MiddleLeft);
            phaseSubText.rectTransform.anchorMin = new Vector2(0f, 1f);
            phaseSubText.rectTransform.anchorMax = new Vector2(1f, 1f);
            phaseSubText.rectTransform.pivot = new Vector2(0f, 1f);
            phaseSubText.rectTransform.anchoredPosition = new Vector2(20f, -44f);
            phaseSubText.rectTransform.sizeDelta = new Vector2(-34f, 22f);

            phaseWarnText = PersonaUiFactory.CreateText("PhaseWarn", rt, string.Empty, 13, PersonaUiTheme.P5R.TextMuted, TextAnchor.MiddleLeft, FontStyle.Bold);
            phaseWarnText.rectTransform.anchorMin = new Vector2(0f, 0f);
            phaseWarnText.rectTransform.anchorMax = new Vector2(1f, 0f);
            phaseWarnText.rectTransform.pivot = new Vector2(0.5f, 0f);
            phaseWarnText.rectTransform.anchoredPosition = new Vector2(0f, 4f);
            phaseWarnText.rectTransform.sizeDelta = new Vector2(-36f, 22f);
        }

        private void BuildBossBar(Transform parent)
        {
            bossBg = PersonaUiFactory.CreateSkewPanel("BossBar", parent, PersonaUiTheme.P5R.Bg, 14f, 2f, PersonaUiTheme.P5R.Accent, new Vector2(6f, -6f), PersonaUiTheme.P5R.Shadow);
            bossGo = bossBg.gameObject;
            RectTransform rt = bossBg.rectTransform;
            rt.anchorMin = new Vector2(0.5f, 1f);
            rt.anchorMax = new Vector2(0.5f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.anchoredPosition = new Vector2(0f, -114f);
            rt.sizeDelta = new Vector2(640f, 82f);

            bossTitleText = PersonaUiFactory.CreateText("BossName", rt, "BOSS", 18, Color.white, TextAnchor.MiddleLeft, FontStyle.Bold);
            bossTitleText.rectTransform.anchorMin = new Vector2(0f, 1f);
            bossTitleText.rectTransform.anchorMax = new Vector2(0.70f, 1f);
            bossTitleText.rectTransform.pivot = new Vector2(0f, 1f);
            bossTitleText.rectTransform.anchoredPosition = new Vector2(18f, -8f);
            bossTitleText.rectTransform.sizeDelta = new Vector2(0f, 26f);

            bossHpText = PersonaUiFactory.CreateText("BossHp", rt, "0 / 0", 14, PersonaUiTheme.P5R.Text, TextAnchor.MiddleRight, FontStyle.Bold);
            bossHpText.rectTransform.anchorMin = new Vector2(0.68f, 1f);
            bossHpText.rectTransform.anchorMax = new Vector2(1f, 1f);
            bossHpText.rectTransform.pivot = new Vector2(1f, 1f);
            bossHpText.rectTransform.anchoredPosition = new Vector2(-18f, -10f);
            bossHpText.rectTransform.sizeDelta = new Vector2(0f, 24f);

            RectTransform track = PersonaUiFactory.CreateSkewPanel("BossTrack", rt, PersonaUiTheme.P5R.BgDeep, 10f, 1.2f, PersonaUiTheme.P5R.Border).rectTransform;
            track.anchorMin = new Vector2(0f, 1f);
            track.anchorMax = new Vector2(1f, 1f);
            track.pivot = new Vector2(0.5f, 1f);
            track.anchoredPosition = new Vector2(0f, -38f);
            track.sizeDelta = new Vector2(-36f, 16f);

            bossGhostBar = PersonaUiFactory.CreateSkewPanel("BossGhost", track, PersonaUiTheme.P5R.HpGhost, 10f);
            PersonaUiFactory.Stretch(bossGhostBar.rectTransform, 2f, 2f, 2f, 2f);

            bossFillBar = PersonaUiFactory.CreateSkewPanel("BossFill", track, PersonaUiTheme.P5R.Accent, 10f);
            PersonaUiFactory.Stretch(bossFillBar.rectTransform, 2f, 2f, 2f, 2f);

            bossLornStatusText = PersonaUiFactory.CreateText("LornStatus", rt, string.Empty, 13, PersonaUiTheme.P5R.TextMuted, TextAnchor.MiddleLeft, FontStyle.Bold);
            bossLornStatusText.rectTransform.anchorMin = new Vector2(0f, 0f);
            bossLornStatusText.rectTransform.anchorMax = new Vector2(0.75f, 0f);
            bossLornStatusText.rectTransform.pivot = new Vector2(0f, 0f);
            bossLornStatusText.rectTransform.anchoredPosition = new Vector2(18f, 4f);
            bossLornStatusText.rectTransform.sizeDelta = new Vector2(0f, 22f);

            lornYieldBtn = PersonaUiFactory.CreateSkewButton("LornYieldBtn", rt, "承教收笔 (输亦通关)", 12, PersonaUiTheme.P5R.BgCard, PersonaUiTheme.P5R.Text, PersonaUiTheme.P5R.Border, () => runManager.YieldLornTrial(), 8f, 1.2f);
            RectTransform yRt = lornYieldBtn.GetComponent<RectTransform>();
            yRt.anchorMin = new Vector2(1f, 0f);
            yRt.anchorMax = new Vector2(1f, 0f);
            yRt.pivot = new Vector2(1f, 0f);
            yRt.anchoredPosition = new Vector2(-16f, 4f);
            yRt.sizeDelta = new Vector2(158f, 24f);
            bossGo.SetActive(false);
        }

        private void BuildTopRightCluster(Transform parent)
        {
            RectTransform cluster = PersonaUiFactory.CreateRect("TopRightCluster", parent);
            cluster.anchorMin = new Vector2(1f, 1f);
            cluster.anchorMax = new Vector2(1f, 1f);
            cluster.pivot = new Vector2(1f, 1f);
            cluster.anchoredPosition = new Vector2(-22f, -16f);
            cluster.sizeDelta = new Vector2(430f, 220f);

            float bw = 102f;
            float gap = 6f;
            CreateCmdBtn(cluster, "工坊[Tab]", 0, bw, gap, () => runManager.ToggleWorkshop());
            CreateCmdBtn(cluster, "图志[M]", 1, bw, gap, () => runManager.ToggleWorldMap());
            CreateCmdBtn(cluster, "校勘[J]", 2, bw, gap, () => runManager.ToggleCodex());
            themeBtn = CreateCmdBtn(cluster, "风格:朱批", 3, bw, gap, () => { if (onCycleTheme != null) onCycleTheme(); });
            themeBtnLabel = themeBtn.GetComponentInChildren<Text>();

            traceBg = PersonaUiFactory.CreateSkewPanel("TraceTicker", cluster, PersonaUiTheme.P5R.Bg, 10f, 1.2f, PersonaUiTheme.P5R.BorderSubtle, new Vector2(4f, -4f), PersonaUiTheme.P5R.Shadow);
            RectTransform tRt = traceBg.rectTransform;
            tRt.anchorMin = new Vector2(0f, 1f);
            tRt.anchorMax = new Vector2(1f, 1f);
            tRt.pivot = new Vector2(0.5f, 1f);
            tRt.anchoredPosition = new Vector2(0f, -46f);
            tRt.sizeDelta = new Vector2(0f, 152f);

            traceText = PersonaUiFactory.CreateText("TraceLog", tRt, "战斗溯源 & 安全阀就绪", 13, PersonaUiTheme.P5R.TextMuted, TextAnchor.UpperLeft);
            PersonaUiFactory.Stretch(traceText.rectTransform, 14f, 8f, 12f, 8f);
        }

        private static Button CreateCmdBtn(Transform parent, string label, int index, float w, float gap, Action onClick)
        {
            // 纯粹无彩色暗黑指令键，绝不加任何花哨彩边
            Button btn = PersonaUiFactory.CreateSkewButton("Cmd_" + index, parent, label, 13,
                PersonaUiTheme.P5R.BgCard,
                PersonaUiTheme.P5R.Text,
                PersonaUiTheme.P5R.Border,
                onClick, 8f, 1.2f);
            RectTransform rt = btn.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(index * (w + gap), 0f);
            rt.sizeDelta = new Vector2(w, 36f);
            return btn;
        }

        private void BuildComboCounter(Transform parent)
        {
            comboBg = PersonaUiFactory.CreateSkewPanel("ComboCounter", parent, PersonaUiTheme.P5R.BgDeep, 14f, 1.8f, PersonaUiTheme.P5R.Accent, new Vector2(6f, -6f), PersonaUiTheme.P5R.Shadow);
            comboRt = comboBg.rectTransform;
            comboRt.anchorMin = new Vector2(1f, 0.5f);
            comboRt.anchorMax = new Vector2(1f, 0.5f);
            comboRt.pivot = new Vector2(1f, 0.5f);
            comboRt.anchoredPosition = new Vector2(-28f, 30f);
            comboRt.sizeDelta = new Vector2(188f, 92f);

            comboNumText = PersonaUiFactory.CreateText("ComboNum", comboRt, "0", 42, PersonaUiTheme.P5R.Text, TextAnchor.MiddleRight, FontStyle.Bold);
            comboNumText.rectTransform.anchorMin = new Vector2(0f, 0.25f);
            comboNumText.rectTransform.anchorMax = new Vector2(1f, 1f);
            comboNumText.rectTransform.offsetMin = new Vector2(10f, 0f);
            comboNumText.rectTransform.offsetMax = new Vector2(-18f, -4f);

            comboTagText = PersonaUiFactory.CreateText("ComboTag", comboRt, "HITS!", 15, PersonaUiTheme.P5R.Accent, TextAnchor.MiddleRight, FontStyle.Bold);
            comboTagText.rectTransform.anchorMin = new Vector2(0f, 0.10f);
            comboTagText.rectTransform.anchorMax = new Vector2(1f, 0.36f);
            comboTagText.rectTransform.offsetMin = new Vector2(10f, 0f);
            comboTagText.rectTransform.offsetMax = new Vector2(-18f, 0f);

            comboDecayBar = PersonaUiFactory.CreateSkewPanel("ComboDecay", comboRt, PersonaUiTheme.P5R.Accent, 8f);
            comboDecayBar.rectTransform.anchorMin = new Vector2(0f, 0f);
            comboDecayBar.rectTransform.anchorMax = new Vector2(1f, 0f);
            comboDecayBar.rectTransform.pivot = new Vector2(0f, 0f);
            comboDecayBar.rectTransform.anchoredPosition = new Vector2(10f, 6f);
            comboDecayBar.rectTransform.sizeDelta = new Vector2(-20f, 6f);
            comboRt.gameObject.SetActive(false);
        }

        private void BuildBottomDock(Transform parent)
        {
            // 交互提示（极暗炭黑 + 素白细边，简洁醒目）
            interactBg = PersonaUiFactory.CreateSkewPanel("InteractPrompt", parent, PersonaUiTheme.P5R.BgCard, 12f, 1.5f, PersonaUiTheme.P5R.Accent, new Vector2(4f, -4f), PersonaUiTheme.P5R.Shadow);
            interactGo = interactBg.gameObject;
            RectTransform iRt = interactBg.rectTransform;
            iRt.anchorMin = new Vector2(0.5f, 0f);
            iRt.anchorMax = new Vector2(0.5f, 0f);
            iRt.pivot = new Vector2(0.5f, 0f);
            iRt.anchoredPosition = new Vector2(0f, 118f);
            iRt.sizeDelta = new Vector2(540f, 40f);
            interactText = PersonaUiFactory.CreateText("InteractTxt", iRt, string.Empty, 16, PersonaUiTheme.P5R.Text, TextAnchor.MiddleCenter, FontStyle.Bold);
            PersonaUiFactory.Stretch(interactText.rectTransform, 14f, 2f, 14f, 2f);
            interactGo.SetActive(false);

            // Toast
            toastBg = PersonaUiFactory.CreateSkewPanel("ToastBanner", parent, PersonaUiTheme.P5R.BgDeep, 12f, 1.4f, PersonaUiTheme.P5R.Border, new Vector2(5f, -5f), PersonaUiTheme.P5R.Shadow);
            toastGo = toastBg.gameObject;
            RectTransform tRt = toastBg.rectTransform;
            tRt.anchorMin = new Vector2(0.5f, 1f);
            tRt.anchorMax = new Vector2(0.5f, 1f);
            tRt.pivot = new Vector2(0.5f, 1f);
            tRt.anchoredPosition = new Vector2(0f, -206f);
            tRt.sizeDelta = new Vector2(720f, 42f);
            toastText = PersonaUiFactory.CreateText("ToastTxt", tRt, string.Empty, 16, PersonaUiTheme.P5R.Text, TextAnchor.MiddleCenter, FontStyle.Bold);
            PersonaUiFactory.Stretch(toastText.rectTransform, 16f, 4f, 16f, 4f);
            toastGo.SetActive(false);

            // 底部 4 张载体卡（全炭黑统一，仅第1张锁定主武器带一抹朱绯细线）
            RectTransform dock = PersonaUiFactory.CreateRect("CarrierDock", parent);
            dock.anchorMin = new Vector2(0.5f, 0f);
            dock.anchorMax = new Vector2(0.5f, 0f);
            dock.pivot = new Vector2(0.5f, 0f);
            dock.anchoredPosition = new Vector2(0f, 16f);
            dock.sizeDelta = new Vector2(960f, 92f);

            float cardW = 228f;
            float gap = 16f;
            float startX = -((4 * cardW + 3 * gap) * 0.5f) + cardW * 0.5f;
            for (int i = 0; i < 4; i++)
            {
                int captured = i;
                PersonaSkewGraphic bg = PersonaUiFactory.CreateSkewPanel("CarrierCard_" + i, dock, PersonaUiTheme.P5R.Bg, 12f, 1.4f, PersonaUiTheme.P5R.Border, new Vector2(5f, -5f), PersonaUiTheme.P5R.Shadow);
                RectTransform cRt = bg.rectTransform;
                cRt.anchorMin = new Vector2(0.5f, 0.5f);
                cRt.anchorMax = new Vector2(0.5f, 0.5f);
                cRt.pivot = new Vector2(0.5f, 0.5f);
                cRt.anchoredPosition = new Vector2(startX + i * (cardW + gap), 0f);
                cRt.sizeDelta = new Vector2(cardW, 86f);

                Button click = bg.gameObject.AddComponent<Button>();
                click.targetGraphic = bg;
                click.onClick.AddListener(() => { if (captured >= 0) runManager.ToggleWorkshop(); });
                bg.gameObject.AddComponent<UiMotionInteractable>().Configure(1.035f, 0.97f, false);

                PersonaSkewGraphic acc = PersonaUiFactory.CreateSkewPanel("CardAccent", cRt, i == 0 ? PersonaUiTheme.P5R.Accent : PersonaUiTheme.P5R.Border, 8f);
                acc.rectTransform.anchorMin = new Vector2(0f, 1f);
                acc.rectTransform.anchorMax = new Vector2(1f, 1f);
                acc.rectTransform.pivot = new Vector2(0.5f, 1f);
                acc.rectTransform.anchoredPosition = new Vector2(0f, -2f);
                acc.rectTransform.sizeDelta = new Vector2(-10f, 3f);

                Text hdr = PersonaUiFactory.CreateText("Hdr", cRt, "-", 15, PersonaUiTheme.P5R.Text, TextAnchor.MiddleLeft, FontStyle.Bold);
                hdr.rectTransform.anchorMin = new Vector2(0f, 1f);
                hdr.rectTransform.anchorMax = new Vector2(1f, 1f);
                hdr.rectTransform.pivot = new Vector2(0.5f, 1f);
                hdr.rectTransform.anchoredPosition = new Vector2(0f, -10f);
                hdr.rectTransform.sizeDelta = new Vector2(-24f, 24f);

                Text sub = PersonaUiFactory.CreateText("Sub", cRt, "-", 12, PersonaUiTheme.P5R.TextMuted, TextAnchor.UpperLeft);
                sub.rectTransform.anchorMin = new Vector2(0f, 0f);
                sub.rectTransform.anchorMax = new Vector2(1f, 1f);
                sub.rectTransform.offsetMin = new Vector2(14f, 12f);
                sub.rectTransform.offsetMax = new Vector2(-12f, -34f);

                PersonaSkewGraphic cdFill = PersonaUiFactory.CreateSkewPanel("CdFill", cRt, PersonaUiTheme.P5R.StaminaFill, 6f);
                cdFill.rectTransform.anchorMin = new Vector2(0f, 0f);
                cdFill.rectTransform.anchorMax = new Vector2(1f, 0f);
                cdFill.rectTransform.pivot = new Vector2(0f, 0f);
                cdFill.rectTransform.anchoredPosition = new Vector2(10f, 5f);
                cdFill.rectTransform.sizeDelta = new Vector2(-20f, 5f);

                carrierCards[i] = new CarrierCardSlot { Go = bg.gameObject, Bg = bg, Accent = acc, Header = hdr, Sub = sub, CdFill = cdFill };
            }
        }

        private void ApplyPalette(PersonaPalette pal)
        {
            // 90% 哑光暗黑底色 + 暗钢细框；仅在血条/极细顶条/连击/主武器标保留 10% 手术级撞色亮点
            heroCardBg.Configure(pal.Bg, 14f, 1.5f, pal.Border, new Vector2(6f, -6f), pal.Shadow);
            heroAccentBar.Configure(pal.Accent, 10f);
            heroDraftBadge.color = pal.TextMuted;
            heroRelicTitleText.color = pal.TextMuted;
            hpFillBar.Configure(pal.HpFill, 10f);
            hpGhostBar.Configure(pal.HpGhost, 10f);
            shieldFillBar.Configure(pal.ShieldFill, 8f);
            staminaFillBar.Configure(pal.StaminaFill, 8f);
            manaFillBar.Configure(pal.ManaFill, 8f);

            naviBg.Configure(pal.Bg, 12f, 1.5f, pal.Border, new Vector2(5f, -5f), pal.Shadow);
            naviAccent.Configure(pal.Accent, 8f);
            naviTagText.color = (pal.Accent.g > 0.65f) ? Color.black : Color.white;

            phaseBg.Configure(pal.Bg, 14f, 1.5f, pal.Border, new Vector2(6f, -6f), pal.Shadow);
            phaseStrip.Configure(pal.Accent, 10f);
            phaseWarnText.color = pal.TextMuted;
            traceBg.Configure(pal.Bg, 10f, 1.2f, pal.BorderSubtle, new Vector2(4f, -4f), pal.Shadow);

            // 连击标尺：唯一高撞色战斗爆发焦点
            comboBg.Configure(pal.BgDeep, 14f, 2.2f, pal.Accent, new Vector2(6f, -6f), pal.Shadow);
            comboNumText.color = pal.Contrast;
            comboTagText.color = pal.Accent;
            comboDecayBar.Configure(pal.Accent, 8f);

            interactBg.Configure(pal.Bg, 12f, 1.6f, pal.Accent, new Vector2(4f, -4f), pal.Shadow);
            interactText.color = pal.Text;
            toastBg.Configure(pal.BgDeep, 12f, 1.6f, pal.Border, new Vector2(5f, -5f), pal.Shadow);

            for (int i = 0; i < carrierCards.Length; i++)
            {
                Color stripCol = i == 0 ? pal.Accent : pal.Border;
                Color rimCol = i == 0 ? new Color(pal.Accent.r, pal.Accent.g, pal.Accent.b, 0.55f) : pal.Border;
                carrierCards[i].Bg.Configure(pal.Bg, 12f, 1.4f, rimCol, new Vector2(5f, -5f), pal.Shadow);
                carrierCards[i].Accent.Configure(stripCol, 8f);
                carrierCards[i].CdFill.Configure(i == 0 ? pal.Accent : pal.StaminaFill, 6f);
            }
        }

        private void UpdateVignette(float udt, PersonaPalette pal, V4OpenWorldSession session, V4PlayerRuntimeState p)
        {
            if (hurtFlashTimer > 0f) hurtFlashTimer = Mathf.Max(0f, hurtFlashTimer - udt);
            float hpRatio = p.CurrentHp / Mathf.Max(1f, p.MaxHp);
            Color tint = Color.clear;
            if (hurtFlashTimer > 0f)
            {
                tint = new Color(0.90f, 0.12f, 0.18f, Mathf.Clamp01(hurtFlashTimer * 1.4f) * 0.52f);
            }
            else if (hpRatio < 0.32f)
            {
                float pulse = 0.14f + 0.14f * Mathf.Sin(Time.unscaledTime * 7.5f);
                tint = new Color(0.88f, 0.12f, 0.18f, pulse);
            }
            else if (session.Phase == V4DayPhase.NightBoss || session.Phase == V4DayPhase.FinalBoss || runManager.IsInLornTrial)
            {
                tint = new Color(0.82f, 0.12f, 0.18f, 0.12f);
            }
            if (tint != lastVignetteColor)
            {
                lastVignetteColor = tint;
                vignetteTop.color = tint;
                vignetteBottom.color = tint;
                vignetteLeft.color = tint;
                vignetteRight.color = tint;
            }
        }

        private void UpdateHeroCard(float udt, PersonaPalette pal, V4OpenWorldSession session, V4PlayerRuntimeState p, V4RunBuildState build)
        {
            float hpRatio = Mathf.Clamp01(p.CurrentHp / Mathf.Max(1f, p.MaxHp));
            if (hpGhostRatio < hpRatio) hpGhostRatio = hpRatio;
            else hpGhostRatio = Mathf.MoveTowards(hpGhostRatio, hpRatio, udt * 0.65f);

            hpFillBar.rectTransform.anchorMax = new Vector2(hpRatio, 1f);
            hpGhostBar.rectTransform.anchorMax = new Vector2(hpGhostRatio, 1f);

            float maxSh = build.ComputeEffectiveMaxShield(p);
            float shRatio = maxSh > 0f ? Mathf.Clamp01(p.CurrentShield / maxSh) : 0f;
            shieldFillBar.rectTransform.anchorMax = new Vector2(shRatio, 0.34f);
            shieldFillBar.gameObject.SetActive(p.CurrentShield > 0.5f);

            staminaFillBar.rectTransform.anchorMax = new Vector2(Mathf.Clamp01(p.CurrentStamina / Mathf.Max(1f, p.MaxStamina)), 1f);
            manaFillBar.rectTransform.anchorMax = new Vector2(Mathf.Clamp01(p.CurrentMana / Mathf.Max(1f, p.MaxMana)), 1f);

            if (heroShakeTimer > 0f)
            {
                heroShakeTimer = Mathf.Max(0f, heroShakeTimer - udt);
                float mag = heroShakeTimer * 28f;
                heroCardRt.anchoredPosition = heroBasePos + new Vector2(Mathf.Sin(Time.unscaledTime * 80f) * mag, Mathf.Cos(Time.unscaledTime * 68f) * mag * 0.5f);
            }
            else
            {
                heroCardRt.anchoredPosition = heroBasePos;
            }

            if (slowTextRefreshTimer <= 0f)
            {
                V4ArchetypeDef arch = V4ExpansionCatalog.GetArchetype(build.SelectedArchetypeId);
                string archName = arch != null ? arch.Name : "补笔学徒";
                string draft = runManager.Meta.TrueEndingAchieved ? "终稿·真名" : (runManager.Meta.ClearCount >= 2 ? "三稿" : (runManager.Meta.ClearCount == 1 ? "二稿" : "初稿"));
                heroDraftBadge.text = draft + " · 古字 " + runManager.Meta.UnlockedWordCount + "/6";
                heroHeaderText.text = string.Format("Lv.{0}  {1}", session.Engine.Leveling.Level, archName);
                heroSubText.text = string.Format("墨金:{0}  背包:{1}/{2}  回页签:{3}  击杀:{4}",
                    p.Gold, session.Engine.Inventory.UsedSlots, session.Engine.Inventory.MaxSlots,
                    session.HasReviveToken ? "就绪" : "已耗", session.TotalKills);

                string shTxt = p.CurrentShield > 0.5f ? (" +" + Mathf.CeilToInt(p.CurrentShield) + "盾") : string.Empty;
                heroHpText.text = string.Format("HP {0}/{1}{2}", Mathf.CeilToInt(p.CurrentHp), Mathf.CeilToInt(p.MaxHp), shTxt);

                string relicStr = build.OwnedRelics.Count > 0 ? ("秘宝×" + build.OwnedRelics.Count) : "秘宝:无";
                string titleStr = build.ActiveBuildTitles.Count > 0 ? ("奇句:" + FormatBuildTitles(build.ActiveBuildTitles)) : "奇句:构筑中";
                heroRelicTitleText.text = relicStr + "   |   " + titleStr;
            }
        }

        private void UpdateNavi(float udt)
        {
            if (naviTimer > 0f)
            {
                naviTimer = Mathf.Max(0f, naviTimer - udt);
                if (!naviRt.gameObject.activeSelf) naviRt.gameObject.SetActive(true);
                naviAnim = Mathf.MoveTowards(naviAnim, 1f, udt * 6.5f);
            }
            else
            {
                naviAnim = Mathf.MoveTowards(naviAnim, 0f, udt * 5.0f);
                if (naviAnim <= 0.001f && naviRt.gameObject.activeSelf) naviRt.gameObject.SetActive(false);
            }
            float ease = 1f - Mathf.Pow(1f - naviAnim, 3f);
            naviRt.anchoredPosition = new Vector2(Mathf.Lerp(-480f, 24f, ease), -208f);
        }

        private void UpdateCombo(float udt, PersonaPalette pal)
        {
            if (comboDisplayTimer > 0f)
            {
                comboDisplayTimer = Mathf.Max(0f, comboDisplayTimer - udt);
                if (!comboRt.gameObject.activeSelf) comboRt.gameObject.SetActive(true);
                if (comboPunchTimer > 0f)
                {
                    comboPunchTimer = Mathf.Max(0f, comboPunchTimer - udt);
                    float s = 1f + (comboPunchTimer / 0.22f) * 0.28f;
                    comboRt.localScale = new Vector3(s, s, 1f);
                }
                else
                {
                    comboRt.localScale = Vector3.one;
                }
                comboDecayBar.rectTransform.anchorMax = new Vector2(Mathf.Clamp01(comboDisplayTimer / 3.2f), 0f);
            }
            else if (comboRt.gameObject.activeSelf)
            {
                comboRt.gameObject.SetActive(false);
            }
        }

        private void UpdateBossBar(float udt, PersonaPalette pal, V4EnemyActor boss)
        {
            bool show = boss != null && boss.IsAlive;
            if (bossGo.activeSelf != show)
            {
                bossGo.SetActive(show);
                if (show)
                {
                    UiTween.DOFade(bossGo, 0f, 1f, 0.22f, UiEase.OutCubic);
                    UiTween.DOAnchorPosFrom(bossBg.rectTransform, new Vector2(0f, -60f), new Vector2(0f, -114f), 0.30f, UiEase.OutBack);
                }
            }
            if (!show) return;

            if (boss.ActorId != lastBossId)
            {
                lastBossId = boss.ActorId;
                bossGhostRatio = 1f;
                lastBossHpShown = -1;
                lastBossMaxHpShown = -1;
                lastBossEnragedShown = !boss.IsEnraged;
            }
            float ratio = Mathf.Clamp01(boss.CurrentHp / Mathf.Max(1f, boss.MaxHp));
            if (bossGhostRatio < ratio) bossGhostRatio = ratio;
            else bossGhostRatio = Mathf.MoveTowards(bossGhostRatio, ratio, udt * 0.55f);

            bossFillBar.rectTransform.anchorMax = new Vector2(ratio, 1f);
            bossGhostBar.rectTransform.anchorMax = new Vector2(bossGhostRatio, 1f);

            int curHpInt = Mathf.CeilToInt(boss.CurrentHp);
            int maxHpInt = Mathf.CeilToInt(boss.MaxHp);
            if (curHpInt != lastBossHpShown || maxHpInt != lastBossMaxHpShown || boss.IsEnraged != lastBossEnragedShown)
            {
                lastBossHpShown = curHpInt;
                lastBossMaxHpShown = maxHpInt;
                lastBossEnragedShown = boss.IsEnraged;
                string rage = boss.IsEnraged ? " [狂暴]" : string.Empty;
                bossTitleText.text = boss.DisplayName + rage;
                bossHpText.text = curHpInt + " / " + maxHpInt;
            }

            if (slowTextRefreshTimer <= 0f)
            {
                if (boss.IsHeroLorn && boss.LornState != null)
                {
                    V4LornTrialState ls = boss.LornState;
                    float now = Time.time;
                    sharedSb.Length = 0;
                    if (ls.IsBreakActive(now)) sharedSb.Append("[★ 破坏窗口 9s] ");
                    if (ls.State == V4LornPhaseState.Recover) sharedSb.Append("[★ 收笔硬直 · 爆发窗口!] ");
                    if (ls.State == V4LornPhaseState.Mirror) sharedSb.Append("[⚠ 回字镜·请停手!] ");
                    if (ls.IsAdaptiveActive(now)) sharedSb.Append("[自适应护壳] ");
                    if (!string.IsNullOrEmpty(ls.TelegraphMove)) sharedSb.Append(ls.TelegraphMove);
                    bossLornStatusText.text = sharedSb.ToString();
                    if (!lornYieldBtn.gameObject.activeSelf) lornYieldBtn.gameObject.SetActive(true);
                }
                else
                {
                    bossLornStatusText.text = "属性: " + boss.BiomeElement + "  |  击破后解锁传说恩赐";
                    if (lornYieldBtn.gameObject.activeSelf) lornYieldBtn.gameObject.SetActive(false);
                }
            }
        }

        private void UpdatePhaseDial(V4OpenWorldSession session, V4PlayerRuntimeState p)
        {
            int mins = Mathf.FloorToInt(session.PhaseTimeRemaining / 60f);
            int secs = Mathf.FloorToInt(session.PhaseTimeRemaining % 60f);
            V4RegionRuntimeState reg = session.RingPlanner.GetRegionAtPosition(p.Position);
            bool shrinkActive = session.ShrinkStage > 0 || session.Phase == V4DayPhase.RingShrink;
            bool inPoison = shrinkActive && session.RingPlanner.IsPositionInPoison(p.Position);
            int displayStage = session.Phase == V4DayPhase.RingShrink ? Mathf.Max(1, session.ShrinkStage + 1) : session.ShrinkStage;

            phaseTitleText.text = string.Format("DAY {0}/{1} · {2}   {3:00}:{4:00}",
                session.CurrentDay, session.MaxDays, FormatPhase(session.Phase), mins, secs);
            phaseSubText.text = string.Format("生态区:{0}  |  安全区:{1}  |  蚀环:{2:P1}/s",
                reg != null ? (reg.Def.Name + "[" + reg.Def.BiomeElement + "]") : "荒原",
                session.RingPlanner.AliveRegionCount,
                V4PoisonRingPlanner.GetPoisonDpsPercent(displayStage));

            earlyNightBtn.gameObject.SetActive(session.Phase == V4DayPhase.Day);

            if (inPoison)
            {
                phaseWarnText.color = PersonaUiTheme.P5R.Danger;
                phaseWarnText.text = "⚠ 处于蚀环毒雾中！按 [M] 查看安全区并立即撤离！";
            }
            else if (runManager.AltarChallengeRemaining > 0)
            {
                phaseWarnText.color = PersonaUiTheme.P5R.Text;
                phaseWarnText.text = "★ 法则祭坛试炼中 — 剩余守卫 " + runManager.AltarChallengeRemaining + " 名";
            }
            else
            {
                phaseWarnText.color = PersonaUiTheme.P5R.TextMuted;
                phaseWarnText.text = "WASD走位 | 左键普攻 | 右键/Q/Space主动 | E拾取交互 | Tab工坊 | M地图 | J校勘";
            }
        }

        private void UpdateTraceTicker(V4SentenceEngine engine)
        {
            IReadOnlyList<V4TraceRecord> traces = engine.TraceLogs;
            IReadOnlyList<V4SafetyInterceptRecord> intercepts = engine.SafetyGuard.InterceptLogs;
            sharedSb.Length = 0;
            sharedSb.AppendLine("▸ 造句溯源 & 安全阀");
            int ts = Mathf.Max(0, traces.Count - 3);
            for (int i = ts; i < traces.Count; i++)
            {
                sharedSb.Append("• ").Append(traces[i].CarrierName).Append(": ").AppendLine(traces[i].Summary);
            }
            int isIdx = Mathf.Max(0, intercepts.Count - 2);
            for (int i = isIdx; i < intercepts.Count; i++)
            {
                sharedSb.Append("[阀] ").AppendLine(intercepts[i].Detail);
            }
            traceText.text = sharedSb.ToString();
        }

        private void UpdateCarrierDock(PersonaPalette pal, V4OpenWorldSession session, V4RunBuildState build)
        {
            IReadOnlyList<V4CarrierInstance> carriers = session.Engine.Carriers;
            V4WeaponModDef activeMod = string.IsNullOrEmpty(build.ActiveWeaponModId) ? null : V4ExpansionCatalog.GetWeaponMod(build.ActiveWeaponModId);
            for (int i = 0; i < carrierCards.Length; i++)
            {
                CarrierCardSlot slot = carrierCards[i];
                if (i >= carriers.Count)
                {
                    slot.Go.SetActive(false);
                    continue;
                }
                slot.Go.SetActive(true);
                V4CarrierInstance c = carriers[i];
                V4CompiledCarrierPlan plan = c.CompiledPlan;
                bool isWeapon = c.Def.CarrierType == V4CarrierType.Weapon;
                string overload = (plan != null && plan.IsOverloaded) ? " ⚠过载" : string.Empty;
                slot.Header.text = (isWeapon ? "[锁·武] " : "[核心] ") + c.Def.Name + overload;

                if (isWeapon)
                {
                    string modTag = activeMod != null ? ("器铭:" + activeMod.Icon + activeMod.Name) : ("器铭:原式 (已解锁" + build.UnlockedWeaponMods.Count + "/3)");
                    slot.Sub.text = modTag + "\n负载 " + (plan != null ? plan.TotalComplexity + "/" + plan.AvailableCapacity : "-");
                }
                else
                {
                    slot.Sub.text = string.Format("词槽 {0}T/{1}E/{2}M/{3}L\n负载 {4}/{5}",
                        c.Triggers.Count, c.Effects.Count, c.Multipliers.Count, c.Laws.Count,
                        plan != null ? plan.TotalComplexity : 0, plan != null ? plan.AvailableCapacity : 0);
                }

                float ratio = (plan != null && plan.IsOverloaded) ? 0.25f : 1f;
                slot.CdFill.rectTransform.anchorMax = new Vector2(ratio, 0f);
                slot.CdFill.color = (plan != null && plan.IsOverloaded) ? pal.Danger : (isWeapon ? pal.Accent : pal.StaminaFill);
            }
        }

        private void UpdateInteractAndToast()
        {
            bool showInteract = !string.IsNullOrEmpty(runManager.NearbyInteractPrompt) && !runManager.IsPausedForUi;
            if (interactGo.activeSelf != showInteract)
            {
                interactGo.SetActive(showInteract);
                if (showInteract)
                {
                    UiTween.DOFade(interactGo, 0f, 1f, 0.14f, UiEase.OutCubic);
                    UiTween.DOScaleFrom(interactBg.rectTransform, new Vector3(0.92f, 0.92f, 1f), Vector3.one, 0.18f, UiEase.OutBack);
                }
            }
            if (showInteract) interactText.text = runManager.NearbyInteractPrompt;

            string toast = runManager.ToastMessage;
            bool showToast = !string.IsNullOrEmpty(toast);
            if (toastGo.activeSelf != showToast)
            {
                toastGo.SetActive(showToast);
                if (showToast)
                {
                    UiTween.DOFade(toastGo, 0f, 1f, 0.14f, UiEase.OutCubic);
                    UiTween.DOAnchorPosFrom(toastBg.rectTransform, new Vector2(0f, -184f), new Vector2(0f, -206f), 0.22f, UiEase.OutBack);
                }
            }
            if (showToast) toastText.text = toast;
        }

        private string FormatBuildTitles(List<V4BuildTitleDef> list)
        {
            sharedSb.Length = 0;
            for (int i = 0; i < list.Count; i++)
            {
                if (i > 0) sharedSb.Append('·');
                sharedSb.Append(list[i].Title);
            }
            return sharedSb.ToString();
        }

        private static string FormatPhase(V4DayPhase phase)
        {
            switch (phase)
            {
                case V4DayPhase.Day: return "白昼探索";
                case V4DayPhase.NightBoss: return "夜审降临";
                case V4DayPhase.RingShrink: return "蚀环收缩";
                case V4DayPhase.FinalBoss: return "终局决战";
                case V4DayPhase.Victory: return "大平原通关";
                case V4DayPhase.Defeat: return "墨尽而返";
                default: return phase.ToString();
            }
        }
    }
}
