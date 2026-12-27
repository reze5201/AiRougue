using System.Collections.Generic;
using AiRougue.Core.V4.Engine;
using AiRougue.Core.V4.OpenWorld;
using AiRougue.Runtime.V4.App;
using AiRougue.Runtime.V4.Combat;
using AiRougue.Runtime.V4.UI.Persona;
using UnityEngine;

namespace AiRougue.Runtime.V4.UI
{
    /// <summary>
    /// V4 主界面 HUD（大字号高对比清晰版）：昼夜与毒圈顶部状态条、玩家血/耐力/法力/等级/不灭信物/无敌状态、
    /// 右上角全链路溯源与安全阀拦截实时日志、底部交互提示与快捷键条。
    /// 默认自动挂载程序化 P5R/P3R 动效 UGUI 总控器 PersonaUiRoot；关闭 usePersonaMotionUi 时回退至原版 IMGUI。
    /// </summary>
    public sealed class V4PlainsHudView : MonoBehaviour
    {
        [SerializeField] private V4PlainsRunManager runManager;
        [SerializeField] private bool usePersonaMotionUi = true;

        private Texture2D darkBgTex;
        private GUIStyle boxStyle;
        private GUIStyle titleStyle;
        private GUIStyle labelStyle;
        private GUIStyle smallStyle;
        private GUIStyle warnStyle;
        private GUIStyle buttonStyle;

        private void Awake()
        {
            if (runManager == null) runManager = GetComponent<V4PlainsRunManager>();
            if (usePersonaMotionUi && runManager != null)
            {
                PersonaUiRoot persona = GetComponent<PersonaUiRoot>();
                if (persona == null) persona = gameObject.AddComponent<PersonaUiRoot>();
                persona.Initialize(runManager);
            }
        }

        private void OnGUI()
        {
            if (PersonaUiRoot.IsActive) return;
            if (runManager == null || runManager.IsStartMenuOpen || runManager.Session == null)
            {
                if (runManager != null && !string.IsNullOrEmpty(runManager.LoadError))
                {
                    GUI.Label(new Rect(20, 20, 900, 50), runManager.LoadError);
                }
                return;
            }

            EnsureStyles();
            V4OpenWorldSession session = runManager.Session;
            V4PlayerRuntimeState p = session.PlayerState;
            V4RegionRuntimeState curRegion = session.RingPlanner.GetRegionAtPosition(p.Position);
            bool inPoison = session.ShrinkStage > 0 && session.RingPlanner.IsPositionInPoison(p.Position);

            DrawTopPhaseBar(session, curRegion, inPoison);
            DrawActiveBossBar(runManager.ActiveBossActor);
            DrawBottomLeftPlayerPanel(session, p);
            DrawTopRightTraceLog(session.Engine);
            DrawBottomActionBar();
            DrawToastBanner(runManager.ToastMessage);
        }

        private void DrawTopPhaseBar(V4OpenWorldSession session, V4RegionRuntimeState curRegion, bool inPoison)
        {
            float w = Mathf.Min(780f, Screen.width - 420f);
            w = Mathf.Max(560f, w);
            float x = (Screen.width - w) * 0.5f;
            float h = inPoison ? 104f : 76f;
            GUI.Box(new Rect(x, 10f, w, h), GUIContent.none, boxStyle);

            int mins = Mathf.FloorToInt(session.PhaseTimeRemaining / 60f);
            int secs = Mathf.FloorToInt(session.PhaseTimeRemaining % 60f);
            string phaseCn = FormatPhase(session.Phase);
            string regionTxt = curRegion != null ? (curRegion.Def.Name + " [" + curRegion.Def.BiomeElement + "]") : "未知荒野";
            string pauseTxt = runManager.IsPausedForUi ? " [UI暂停计时]" : string.Empty;

            GUI.Label(
                new Rect(x + 14f, 16f, w - 28f, 28f),
                string.Format("Day {0}/{1} · {2}   剩余 {3:00}:{4:00}{5}",
                    session.CurrentDay, session.MaxDays, phaseCn, mins, secs, pauseTxt),
                titleStyle);

            GUI.Label(
                new Rect(x + 14f, 46f, w - 28f, 26f),
                string.Format("当前生态区：{0}  |  安全区：{1}  |  毒圈：{2:P1}/s",
                    regionTxt,
                    session.RingPlanner.AliveRegionCount,
                    V4PoisonRingPlanner.GetPoisonDpsPercent(session.ShrinkStage)),
                smallStyle);

            if (inPoison)
            {
                GUI.Label(new Rect(x + 14f, 74f, w - 28f, 26f), "警告：处于毒雾淘汰区！持续掉血（无视无敌帧），按 M 查看安全区！", warnStyle);
            }
            else if (runManager.AltarChallengeRemaining > 0)
            {
                GUI.Box(new Rect(x, 90f, w, 34f), GUIContent.none, boxStyle);
                GUI.Label(new Rect(x + 14f, 94f, w - 28f, 26f),
                    "★ 法则祭坛高危试炼进行中 — 剩余祭坛守卫：" + runManager.AltarChallengeRemaining + "（全灭后解锁 3 选 1 法则）",
                    warnStyle);
            }
        }

        private void DrawActiveBossBar(V4EnemyActor boss)
        {
            if (boss == null || !boss.IsAlive) return;
            float w = 580f;
            float x = (Screen.width - w) * 0.5f;
            float y = 128f;
            GUI.Box(new Rect(x, y, w, 54f), GUIContent.none, boxStyle);
            string rage = boss.IsEnraged ? " [狂暴中!]" : string.Empty;
            GUI.Label(new Rect(x + 12f, y + 6f, w - 24f, 24f),
                boss.DisplayName + rage + " [" + boss.BiomeElement + "]  HP: " + Mathf.CeilToInt(boss.CurrentHp) + " / " + Mathf.CeilToInt(boss.MaxHp),
                boss.IsEnraged ? warnStyle : titleStyle);

            float ratio = Mathf.Clamp01(boss.CurrentHp / Mathf.Max(1f, boss.MaxHp));
            Color prev = GUI.color;
            GUI.color = new Color(0.25f, 0.08f, 0.10f, 0.95f);
            GUI.DrawTexture(new Rect(x + 12f, y + 34f, w - 24f, 12f), Texture2D.whiteTexture);
            GUI.color = new Color(0.92f, 0.20f, 0.26f, 1f);
            GUI.DrawTexture(new Rect(x + 12f, y + 34f, (w - 24f) * ratio, 12f), Texture2D.whiteTexture);
            GUI.color = prev;
        }

        private void DrawBottomLeftPlayerPanel(V4OpenWorldSession session, V4PlayerRuntimeState p)
        {
            float w = 410f;
            float h = 208f;
            float y = Screen.height - h - 14f;
            GUI.Box(new Rect(14f, y, w, h), GUIContent.none, boxStyle);

            float now = Time.time;
            V4SafetyGuard guard = session.Engine.SafetyGuard;
            string invulnTag = guard.IsInvulnerableAt(now)
                ? " [无敌中]"
                : (guard.IsInInvulnLockoutAt(now) ? " [无敌空窗]" : string.Empty);

            GUI.Label(new Rect(26f, y + 10f, w - 24f, 26f),
                string.Format("Lv.{0}  经验 {1}/{2}   金币：{3}{4}",
                    session.Engine.Leveling.Level,
                    session.Engine.Leveling.CurrentXp,
                    session.Engine.Leveling.XpToNextLevel,
                    p.Gold,
                    invulnTag),
                titleStyle);

            DrawBar(new Rect(26f, y + 42f, w - 28f, 24f), p.CurrentHp / Mathf.Max(1f, p.MaxHp), new Color(0.84f, 0.20f, 0.22f),
                "生命 " + Mathf.CeilToInt(p.CurrentHp) + " / " + Mathf.CeilToInt(p.MaxHp));
            DrawBar(new Rect(26f, y + 70f, w - 28f, 22f), p.CurrentStamina / Mathf.Max(1f, p.MaxStamina), new Color(0.20f, 0.72f, 0.38f),
                "耐力 " + Mathf.FloorToInt(p.CurrentStamina) + " / " + Mathf.FloorToInt(p.MaxStamina));
            DrawBar(new Rect(26f, y + 96f, w - 28f, 22f), p.CurrentMana / Mathf.Max(1f, p.MaxMana), new Color(0.22f, 0.52f, 0.90f),
                "法力 " + Mathf.FloorToInt(p.CurrentMana) + " / " + Mathf.FloorToInt(p.MaxMana));

            GUI.Label(new Rect(26f, y + 124f, w - 24f, 24f),
                string.Format("背包：{0}/{1} 格  |  随从：{2}/{3}  |  击杀：{4}",
                    session.Engine.Inventory.UsedSlots,
                    session.Engine.Inventory.MaxSlots,
                    guard.TotalActiveSummons,
                    V4SafetyGuard.MaxSummonsGlobal,
                    session.TotalKills),
                smallStyle);

            GUI.Label(new Rect(26f, y + 150f, w - 24f, 24f),
                "不灭信物：" + (session.HasReviveToken ? "就绪（死后回60%血）" : "已消耗"),
                smallStyle);

            GUI.Label(new Rect(26f, y + 176f, w - 24f, 24f),
                "左键普攻 | Q/Space主动触发 | WASD走位",
                smallStyle);
        }

        private void DrawTopRightTraceLog(V4SentenceEngine engine)
        {
            float w = 390f;
            float h = 216f;
            float x = Screen.width - w - 14f;
            GUI.Box(new Rect(x, 10f, w, h), GUIContent.none, boxStyle);
            GUI.Label(new Rect(x + 12f, 14f, w - 24f, 26f), "战斗溯源 & 安全阀拦截", titleStyle);

            float cy = 44f;
            IReadOnlyList<V4TraceRecord> traces = engine.TraceLogs;
            int start = Mathf.Max(0, traces.Count - 4);
            for (int i = start; i < traces.Count; i++)
            {
                GUI.Label(new Rect(x + 12f, cy, w - 24f, 24f),
                    "• " + traces[i].CarrierName + ": " + traces[i].Summary, smallStyle);
                cy += 24f;
            }

            IReadOnlyList<V4SafetyInterceptRecord> intercepts = engine.SafetyGuard.InterceptLogs;
            int istart = Mathf.Max(0, intercepts.Count - 3);
            for (int i = istart; i < intercepts.Count; i++)
            {
                GUI.Label(new Rect(x + 12f, cy, w - 24f, 24f),
                    "[安全阀] " + intercepts[i].Detail, warnStyle);
                cy += 24f;
            }
        }

        private void DrawBottomActionBar()
        {
            if (!string.IsNullOrEmpty(runManager.NearbyInteractPrompt) && !runManager.IsPausedForUi)
            {
                float pw = 560f;
                GUI.Box(new Rect((Screen.width - pw) * 0.5f, Screen.height - 114f, pw, 42f), GUIContent.none, boxStyle);
                GUI.Label(new Rect((Screen.width - pw) * 0.5f + 14f, Screen.height - 106f, pw - 28f, 28f), runManager.NearbyInteractPrompt, titleStyle);
            }

            float bw = 588f;
            float bx = (Screen.width - bw) * 0.5f;
            float by = Screen.height - 56f;
            if (GUI.Button(new Rect(bx, by, 140f, 40f), "[Tab] 造句工坊", buttonStyle)) runManager.ToggleWorkshop();
            if (GUI.Button(new Rect(bx + 148f, by, 140f, 40f), "[M] 大地图", buttonStyle)) runManager.ToggleWorldMap();
            if (GUI.Button(new Rect(bx + 296f, by, 140f, 40f), "[F8] 测试词条", buttonStyle)) SendDebugKeyHint(0);
            if (GUI.Button(new Rect(bx + 444f, by, 140f, 40f), "[F9] 快进阶段", buttonStyle)) SendDebugKeyHint(1);
        }

        private void SendDebugKeyHint(int idx)
        {
            if (idx == 1 && runManager.Session != null)
            {
                runManager.Session.AdvancePhaseForTesting();
                runManager.ShowToast("已快进至 Day " + runManager.Session.CurrentDay + " " + runManager.Session.Phase, 2.2f);
            }
            else
            {
                runManager.GrantDebugBuildKit();
            }
        }

        private void DrawToastBanner(string msg)
        {
            if (string.IsNullOrEmpty(msg)) return;
            float w = Mathf.Min(760f, Screen.width - 40f);
            float x = (Screen.width - w) * 0.5f;
            float y = 186f;
            GUI.Box(new Rect(x, y, w, 46f), GUIContent.none, boxStyle);
            GUI.Label(new Rect(x + 14f, y + 10f, w - 28f, 28f), msg, titleStyle);
        }

        private void DrawBar(Rect rect, float ratio, Color fillColor, string text)
        {
            Color prev = GUI.color;
            GUI.color = new Color(0.10f, 0.12f, 0.16f, 0.96f);
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = fillColor;
            GUI.DrawTexture(new Rect(rect.x, rect.y, rect.width * Mathf.Clamp01(ratio), rect.height), Texture2D.whiteTexture);
            GUI.color = prev;
            GUI.Label(new Rect(rect.x + 8f, rect.y + 1f, rect.width - 12f, rect.height), text, smallStyle);
        }

        private static string FormatPhase(V4DayPhase phase)
        {
            switch (phase)
            {
                case V4DayPhase.Day: return "白天探索";
                case V4DayPhase.NightBoss: return "夜晚·夜Boss降临";
                case V4DayPhase.RingShrink: return "毒圈收缩中";
                case V4DayPhase.FinalBoss: return "终局单区决战";
                case V4DayPhase.Victory: return "大平原通关！";
                case V4DayPhase.Defeat: return "战败";
                default: return phase.ToString();
            }
        }

        private void EnsureStyles()
        {
            if (boxStyle != null) return;
            darkBgTex = new Texture2D(1, 1);
            darkBgTex.SetPixel(0, 0, new Color(0.07f, 0.09f, 0.13f, 0.88f));
            darkBgTex.Apply();

            boxStyle = new GUIStyle(GUI.skin.box);
            boxStyle.normal.background = darkBgTex;

            titleStyle = new GUIStyle(GUI.skin.label) { fontSize = 18, fontStyle = FontStyle.Bold };
            titleStyle.normal.textColor = new Color(0.98f, 0.96f, 0.88f);

            labelStyle = new GUIStyle(GUI.skin.label) { fontSize = 16, wordWrap = true };
            labelStyle.normal.textColor = Color.white;

            smallStyle = new GUIStyle(GUI.skin.label) { fontSize = 15, wordWrap = true };
            smallStyle.normal.textColor = new Color(0.90f, 0.93f, 0.97f);

            warnStyle = new GUIStyle(GUI.skin.label) { fontSize = 15, fontStyle = FontStyle.Bold, wordWrap = true };
            warnStyle.normal.textColor = new Color(1f, 0.65f, 0.25f);

            buttonStyle = new GUIStyle(GUI.skin.button) { fontSize = 15, fontStyle = FontStyle.Bold };
        }
    }
}
