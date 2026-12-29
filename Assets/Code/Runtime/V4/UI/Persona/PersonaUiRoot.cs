using AiRougue.Core.V4.OpenWorld;
using AiRougue.Runtime.V4.App;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace AiRougue.Runtime.V4.UI.Persona
{
    /// <summary>
    /// 程序化 P5R / P3R 双魂动效 UGUI 总控器：
    /// 由 V4PlainsHudView 在 Awake 时自动创建，零场景手动配置依赖，兼容全部已有 .unity 场景。
    /// 当 PersonaUiRoot.IsActive 为 true 时，自动接管 HUD、标题页、工坊、商店、三选一与校勘记（保留大地图 [M] 兼容）。
    /// </summary>
    public sealed class PersonaUiRoot : MonoBehaviour
    {
        public static bool IsActive { get; private set; }

        private V4PlainsRunManager runManager;
        private PersonaThemeMode themeMode = PersonaThemeMode.Auto;
        private GameObject canvasGo;

        private PersonaHudLayer hudLayer;
        private PersonaModalsLayer modalsLayer;
        private PersonaOverlaysAndTitle overlaysLayer;

        public void Initialize(V4PlainsRunManager manager)
        {
            if (runManager != null) return;
            runManager = manager;
            themeMode = PersonaUiTheme.LoadSavedMode();

            EnsureEventSystem();
            UiTweenRunner.Ensure();
            RectTransform canvasRoot = CreateRootCanvas();

            // 渲染层级从下到上：HUD -> Modals -> Title/Story/CutIn/SlashTransition
            hudLayer = new PersonaHudLayer(canvasRoot, runManager, CycleThemeMode);
            modalsLayer = new PersonaModalsLayer(canvasRoot, runManager);
            overlaysLayer = new PersonaOverlaysAndTitle(canvasRoot, runManager, SetThemeMode);

            if (runManager != null)
            {
                runManager.OnCutInRequested += HandleCutIn;
                runManager.OnNaviSpeech += HandleNavi;
                runManager.OnComboHit += HandleCombo;
                runManager.OnPlayerHurtVisual += HandleHurt;
                runManager.OnTransitionRequested += HandleTransition;
                runManager.OnBuildStateChanged += HandleBuildChanged;
            }

            IsActive = true;
        }

        private void OnDestroy()
        {
            IsActive = false;
            if (runManager != null)
            {
                runManager.OnCutInRequested -= HandleCutIn;
                runManager.OnNaviSpeech -= HandleNavi;
                runManager.OnComboHit -= HandleCombo;
                runManager.OnPlayerHurtVisual -= HandleHurt;
                runManager.OnTransitionRequested -= HandleTransition;
                runManager.OnBuildStateChanged -= HandleBuildChanged;
            }
            if (canvasGo != null) Destroy(canvasGo);
        }

        private void Update()
        {
            if (runManager == null || hudLayer == null) return;

            float udt = Mathf.Min(0.05f, Time.unscaledDeltaTime);
            PersonaPalette pal = ResolveCurrentPalette();

            bool showHud = !runManager.IsStartMenuOpen && runManager.Session != null && !runManager.IsWorldMapOpen;
            hudLayer.SetVisible(showHud);
            if (showHud) hudLayer.Tick(udt, pal, themeMode);

            modalsLayer.Tick(pal);
            overlaysLayer.Tick(udt, pal, themeMode);
        }

        private PersonaPalette ResolveCurrentPalette()
        {
            bool isLorn = runManager.IsInLornTrial;
            bool isNight = runManager.Session != null && (runManager.Session.Phase == V4DayPhase.NightBoss || runManager.Session.Phase == V4DayPhase.FinalBoss);
            return PersonaUiTheme.Resolve(themeMode, isNight, isLorn);
        }

        private void CycleThemeMode()
        {
            PersonaThemeMode next = themeMode == PersonaThemeMode.P3R ? PersonaThemeMode.P5R : PersonaThemeMode.P3R;
            SetThemeMode(next);
        }

        private void SetThemeMode(PersonaThemeMode mode)
        {
            themeMode = mode;
            PersonaUiTheme.SaveMode(mode);
            if (runManager != null)
            {
                runManager.ShowToast("UI 动效风格已切换：" + PersonaUiTheme.GetModeLabel(mode), 1.8f);
            }
        }

        private void HandleCutIn(V4PersonaCutInRequest req)
        {
            if (overlaysLayer != null) overlaysLayer.PlayCutIn(req);
        }

        private void HandleNavi(string line)
        {
            if (hudLayer != null) hudLayer.ShowNavi(line);
        }

        private void HandleCombo(int combo, bool isCrit, bool isWeak, string label)
        {
            if (hudLayer != null) hudLayer.TriggerCombo(combo, isCrit, isWeak, label);
        }

        private void HandleHurt()
        {
            if (hudLayer != null) hudLayer.TriggerPlayerHurt();
        }

        private void HandleTransition(string label)
        {
            if (overlaysLayer != null) overlaysLayer.PlayTransition(label, ResolveCurrentPalette());
        }

        private void HandleBuildChanged()
        {
            if (modalsLayer != null) modalsLayer.MarkAllDirty();
            if (overlaysLayer != null) overlaysLayer.RefreshTitleMeta();
        }

        private RectTransform CreateRootCanvas()
        {
            canvasGo = new GameObject("V4_PersonaUiCanvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvasGo.transform.SetParent(transform, false);

            Canvas canvas = canvasGo.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 100;

            CanvasScaler scaler = canvasGo.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;

            return canvasGo.GetComponent<RectTransform>();
        }

        private static void EnsureEventSystem()
        {
            if (FindObjectOfType<EventSystem>() != null) return;
            GameObject esGo = new GameObject("V4_PersonaEventSystem", typeof(EventSystem), typeof(StandaloneInputModule));
            esGo.transform.SetParent(null);
        }
    }
}
