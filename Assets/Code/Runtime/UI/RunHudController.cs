using System;
using System.Collections.Generic;
using System.Text;
using AiRougue.Core.Buff.Active;
using AiRougue.Core.Buff.Assembly;
using AiRougue.Core.Buff.Element;
using AiRougue.Core.Buff.Engine;
using AiRougue.Core.Buff.Synergy;
using AiRougue.Core.Data;
using AiRougue.Core.Dungeon;
using AiRougue.Core.Meta;
using AiRougue.Core.Run;
using AiRougue.Core.Stats;
using AiRougue.Runtime.App;
using AiRougue.Runtime.Combat.Enemy;
using AiRougue.Runtime.Combat.Familiar;
using AiRougue.Runtime.Combat.Player;
using UnityEngine;

namespace AiRougue.Runtime.UI
{
    /// <summary>
    /// P3 单局全流程 IMGUI 控制器：挂在 DungeonRunManager 同节点即可零额外 Canvas 配置游玩。
    /// 提供加载错误提示、开局选角、局内 HUD/Boss 血条/交互提示、元气骑士式小地图、
    /// 三选一 Buff 弹窗、商店与高一阶重铸台、Buff 组合改绑面板以及胜负结算界面。
    /// </summary>
    public sealed class RunHudController : MonoBehaviour
    {
        private const float HudMargin = 12f;
        private const float MinimapPanelWidth = 236f;
        private const float MinimapPanelHeight = 236f;

        private static readonly ElementType[] AllElements = new[]
        {
            ElementType.Fire,
            ElementType.Ice,
            ElementType.Poison,
            ElementType.Shock,
            ElementType.Bleed,
            ElementType.ArmorBreak,
            ElementType.Weak,
            ElementType.Mark
        };

        private static readonly Color PanelBackgroundColor = new Color(0.05f, 0.06f, 0.09f, 0.92f);
        private static readonly Color PanelBorderColor = new Color(0.42f, 0.48f, 0.58f, 0.95f);
        private static readonly Color HudBackgroundColor = new Color(0.04f, 0.05f, 0.08f, 0.78f);
        private static readonly Color ToastBackgroundColor = new Color(0.10f, 0.14f, 0.19f, 0.94f);
        private static readonly Color InteractBackgroundColor = new Color(0.62f, 0.42f, 0.08f, 0.96f);
        private static readonly Color BossBackgroundColor = new Color(0.12f, 0.04f, 0.04f, 0.90f);
        private static readonly Color BossBarBackgroundColor = new Color(0.20f, 0.06f, 0.06f, 1f);
        private static readonly Color BossBarFillColor = new Color(0.92f, 0.14f, 0.14f, 1f);
        private static readonly Color ElementButtonColor = new Color(0.20f, 0.26f, 0.36f, 1f);
        private static readonly Color ElementButtonHoverColor = new Color(0.28f, 0.36f, 0.50f, 1f);
        private static readonly Color BoxBackgroundColor = new Color(0.10f, 0.13f, 0.19f, 0.94f);

        [SerializeField] private DungeonRunManager runManager;

        private Texture2D solidTexture;
        private Texture2D buttonTexture;
        private Texture2D buttonHoverTexture;
        private Texture2D boxTexture;

        private GUIStyle titleStyle;
        private GUIStyle headerStyle;
        private GUIStyle sectionHeaderStyle;
        private GUIStyle labelStyle;
        private GUIStyle wrapStyle;
        private GUIStyle centerStyle;
        private GUIStyle centerWrapStyle;
        private GUIStyle smallStyle;
        private GUIStyle smallCenterStyle;
        private GUIStyle goldStyle;
        private GUIStyle errorStyle;
        private GUIStyle buttonStyle;
        private GUIStyle smallButtonStyle;
        private GUIStyle selectedSmallButtonStyle;
        private GUIStyle cardButtonStyle;
        private GUIStyle boxStyle;
        private GUIStyle selectedLabelStyle;
        private GUIStyle miniMapTitleStyle;
        private GUIStyle miniMapRoomStyle;
        private GUIStyle miniMapHintStyle;
        private GUIStyle compactInfoStyle;
        private GUIStyle[] rarityCardStyles;
        private bool stylesReady;

        private ElementType selectedElement = ElementType.Fire;
        private PendingBuffOffer lastOffer;
        private ShopInventory lastShop;
        private RunSession lastSession;
        private readonly List<string> selectedReforgeRecordIds = new List<string>(2);
        private readonly HashSet<string> expandedComboIds = new HashSet<string>(StringComparer.Ordinal);
        private Vector2 offerScroll;
        private Vector2 shopLeftScroll;
        private Vector2 shopRightScroll;
        private Vector2 assemblyScroll;

        private void Awake()
        {
            if (runManager == null)
            {
                runManager = GetComponent<DungeonRunManager>();
            }

            if (runManager == null)
            {
                runManager = FindObjectOfType<DungeonRunManager>();
            }

            EnsureTextures();
        }

        private void OnDestroy()
        {
            if (solidTexture != null)
            {
                Destroy(solidTexture);
                solidTexture = null;
            }

            if (buttonTexture != null)
            {
                Destroy(buttonTexture);
                buttonTexture = null;
            }

            if (buttonHoverTexture != null)
            {
                Destroy(buttonHoverTexture);
                buttonHoverTexture = null;
            }

            if (boxTexture != null)
            {
                Destroy(boxTexture);
                boxTexture = null;
            }
        }

        private void EnsureTextures()
        {
            if (solidTexture == null)
            {
                solidTexture = CreateColorTexture("RunHudWhite", Color.white);
            }

            if (buttonTexture == null)
            {
                buttonTexture = CreateColorTexture("RunHudButton", ElementButtonColor);
            }

            if (buttonHoverTexture == null)
            {
                buttonHoverTexture = CreateColorTexture("RunHudButtonHover", ElementButtonHoverColor);
            }

            if (boxTexture == null)
            {
                boxTexture = CreateColorTexture("RunHudBox", BoxBackgroundColor);
            }
        }

        private static Texture2D CreateColorTexture(string textureName, Color color)
        {
            Texture2D tex = new Texture2D(1, 1, TextureFormat.RGBA32, false);
            tex.name = textureName;
            tex.filterMode = FilterMode.Point;
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.SetPixel(0, 0, color);
            tex.Apply();
            return tex;
        }

        private void EnsureStyles()
        {
            if (stylesReady || GUI.skin == null)
            {
                return;
            }

            titleStyle = new GUIStyle(GUI.skin.label);
            titleStyle.fontSize = 28;
            titleStyle.fontStyle = FontStyle.Bold;
            titleStyle.alignment = TextAnchor.MiddleCenter;
            titleStyle.normal.textColor = Color.white;

            headerStyle = new GUIStyle(GUI.skin.label);
            headerStyle.fontSize = 20;
            headerStyle.fontStyle = FontStyle.Bold;
            headerStyle.alignment = TextAnchor.MiddleLeft;
            headerStyle.normal.textColor = Color.white;

            sectionHeaderStyle = new GUIStyle(GUI.skin.label);
            sectionHeaderStyle.fontSize = 16;
            sectionHeaderStyle.fontStyle = FontStyle.Bold;
            sectionHeaderStyle.alignment = TextAnchor.MiddleLeft;
            sectionHeaderStyle.wordWrap = true;
            sectionHeaderStyle.normal.textColor = new Color(0.92f, 0.96f, 1f, 1f);

            labelStyle = new GUIStyle(GUI.skin.label);
            labelStyle.fontSize = 14;
            labelStyle.alignment = TextAnchor.MiddleLeft;
            labelStyle.wordWrap = false;
            labelStyle.normal.textColor = new Color(0.92f, 0.95f, 1f, 1f);

            wrapStyle = new GUIStyle(GUI.skin.label);
            wrapStyle.fontSize = 14;
            wrapStyle.wordWrap = true;
            wrapStyle.alignment = TextAnchor.UpperLeft;
            wrapStyle.normal.textColor = new Color(0.88f, 0.92f, 0.98f, 1f);

            centerStyle = new GUIStyle(GUI.skin.label);
            centerStyle.fontSize = 16;
            centerStyle.fontStyle = FontStyle.Bold;
            centerStyle.alignment = TextAnchor.MiddleCenter;
            centerStyle.normal.textColor = Color.white;

            centerWrapStyle = new GUIStyle(GUI.skin.label);
            centerWrapStyle.fontSize = 14;
            centerWrapStyle.wordWrap = true;
            centerWrapStyle.alignment = TextAnchor.MiddleCenter;
            centerWrapStyle.normal.textColor = new Color(0.92f, 0.95f, 1f, 1f);

            smallStyle = new GUIStyle(GUI.skin.label);
            smallStyle.fontSize = 12;
            smallStyle.wordWrap = true;
            smallStyle.alignment = TextAnchor.MiddleLeft;
            smallStyle.normal.textColor = new Color(0.74f, 0.80f, 0.88f, 1f);

            smallCenterStyle = new GUIStyle(GUI.skin.label);
            smallCenterStyle.fontSize = 13;
            smallCenterStyle.wordWrap = true;
            smallCenterStyle.alignment = TextAnchor.MiddleCenter;
            smallCenterStyle.normal.textColor = new Color(0.80f, 0.86f, 0.94f, 1f);

            goldStyle = new GUIStyle(GUI.skin.label);
            goldStyle.fontSize = 16;
            goldStyle.fontStyle = FontStyle.Bold;
            goldStyle.alignment = TextAnchor.MiddleRight;
            goldStyle.normal.textColor = new Color(1f, 0.84f, 0.30f, 1f);

            errorStyle = new GUIStyle(GUI.skin.label);
            errorStyle.fontSize = 18;
            errorStyle.wordWrap = true;
            errorStyle.alignment = TextAnchor.MiddleCenter;
            errorStyle.normal.textColor = new Color(1f, 0.40f, 0.40f, 1f);

            buttonStyle = new GUIStyle(GUI.skin.button);
            buttonStyle.fontSize = 14;
            buttonStyle.wordWrap = true;
            buttonStyle.alignment = TextAnchor.MiddleCenter;
            buttonStyle.border = new RectOffset(0, 0, 0, 0);
            buttonStyle.padding = new RectOffset(8, 8, 4, 4);
            buttonStyle.normal.background = buttonTexture;
            buttonStyle.hover.background = buttonHoverTexture;
            buttonStyle.active.background = buttonHoverTexture;
            buttonStyle.focused.background = buttonTexture;
            buttonStyle.normal.textColor = Color.white;
            buttonStyle.hover.textColor = Color.white;
            buttonStyle.active.textColor = Color.white;
            buttonStyle.focused.textColor = Color.white;

            smallButtonStyle = new GUIStyle(buttonStyle);
            smallButtonStyle.fontSize = 12;
            smallButtonStyle.padding = new RectOffset(4, 4, 3, 3);

            selectedSmallButtonStyle = new GUIStyle(smallButtonStyle);
            selectedSmallButtonStyle.fontStyle = FontStyle.Bold;
            selectedSmallButtonStyle.normal.background = buttonHoverTexture;
            selectedSmallButtonStyle.hover.background = buttonHoverTexture;
            selectedSmallButtonStyle.normal.textColor = new Color(0.55f, 0.95f, 1f, 1f);
            selectedSmallButtonStyle.hover.textColor = new Color(0.55f, 0.95f, 1f, 1f);

            cardButtonStyle = new GUIStyle(buttonStyle);
            cardButtonStyle.fontSize = 14;
            cardButtonStyle.alignment = TextAnchor.MiddleLeft;
            cardButtonStyle.padding = new RectOffset(14, 14, 8, 8);

            boxStyle = new GUIStyle(GUI.skin.box);
            boxStyle.padding = new RectOffset(10, 10, 8, 8);
            boxStyle.margin = new RectOffset(0, 0, 0, 6);
            boxStyle.border = new RectOffset(0, 0, 0, 0);
            boxStyle.normal.background = boxTexture;
            boxStyle.normal.textColor = Color.white;

            selectedLabelStyle = new GUIStyle(labelStyle);
            selectedLabelStyle.fontStyle = FontStyle.Bold;
            selectedLabelStyle.normal.textColor = new Color(0.45f, 0.92f, 1f, 1f);

            miniMapTitleStyle = new GUIStyle(smallStyle);
            miniMapTitleStyle.fontSize = 13;
            miniMapTitleStyle.fontStyle = FontStyle.Bold;
            miniMapTitleStyle.alignment = TextAnchor.MiddleLeft;
            miniMapTitleStyle.wordWrap = false;
            miniMapTitleStyle.normal.textColor = new Color(0.95f, 0.97f, 1f, 1f);

            miniMapRoomStyle = new GUIStyle(GUI.skin.label);
            miniMapRoomStyle.fontSize = 11;
            miniMapRoomStyle.fontStyle = FontStyle.Bold;
            miniMapRoomStyle.alignment = TextAnchor.MiddleCenter;
            miniMapRoomStyle.clipping = TextClipping.Clip;
            miniMapRoomStyle.normal.textColor = Color.white;

            miniMapHintStyle = new GUIStyle(smallStyle);
            miniMapHintStyle.alignment = TextAnchor.MiddleCenter;

            compactInfoStyle = new GUIStyle(smallStyle);
            compactInfoStyle.fontSize = 11;
            compactInfoStyle.wordWrap = false;
            compactInfoStyle.clipping = TextClipping.Clip;
            compactInfoStyle.alignment = TextAnchor.MiddleLeft;
            compactInfoStyle.normal.textColor = new Color(0.80f, 0.90f, 1f, 1f);

            rarityCardStyles = new GUIStyle[5];
            for (int r = 1; r <= 4; r++)
            {
                GUIStyle style = new GUIStyle(cardButtonStyle);
                Color rarityColor = GetRarityColor((Rarity)r);
                style.normal.textColor = rarityColor;
                style.hover.textColor = rarityColor;
                style.active.textColor = rarityColor;
                style.focused.textColor = rarityColor;
                rarityCardStyles[r] = style;
            }

            stylesReady = true;
        }

        private void OnGUI()
        {
            if (runManager == null)
            {
                return;
            }

            EnsureTextures();
            EnsureStyles();
            if (!stylesReady)
            {
                return;
            }

            string loadError = runManager.LoadError;
            if (!string.IsNullOrEmpty(loadError))
            {
                DrawLoadError(loadError);
                return;
            }

            RunSession session = runManager.Session;
            if (session == null || session.Status == RunStatus.NotStarted)
            {
                DrawCharacterSelect();
                return;
            }

            if (session.Status == RunStatus.Victory || session.Status == RunStatus.Defeat)
            {
                DrawResultScreen(session);
                return;
            }

            if (lastSession != session)
            {
                lastSession = session;
                selectedReforgeRecordIds.Clear();
                expandedComboIds.Clear();
            }

            DrawPlayingHud(session);
            DrawP4StatusPanel(session);
            if (runManager.IsMinimapVisible)
            {
                DrawMinimap(session);
            }

            PendingBuffOffer offer = runManager.PendingOffer;
            if (lastOffer != offer)
            {
                lastOffer = offer;
                if (offer != null)
                {
                    selectedElement = ElementType.Fire;
                }
            }

            if (offer != null)
            {
                DrawBuffOffer(session, offer);
                return;
            }

            ShopInventory shop = runManager.ActiveShop;
            if (lastShop != shop)
            {
                lastShop = shop;
                selectedReforgeRecordIds.Clear();
            }

            if (shop != null)
            {
                DrawShop(session, shop);
                return;
            }

            if (runManager.IsAssemblyPanelOpen)
            {
                DrawAssemblyPanel(session);
            }
        }

        // ==================== 1. 加载错误提示 ====================

        private void DrawLoadError(string message)
        {
            DrawSolid(new Rect(0f, 0f, Screen.width, Screen.height), new Color(0.05f, 0f, 0f, 0.85f));
            float panelWidth = Mathf.Min(720f, Screen.width - 40f);
            float panelHeight = 200f;
            Rect panel = new Rect((Screen.width - panelWidth) * 0.5f, (Screen.height - panelHeight) * 0.5f, panelWidth, panelHeight);
            DrawPanel(panel, PanelBackgroundColor);
            GUI.Label(new Rect(panel.x + 20f, panel.y + 24f, panel.width - 40f, 40f), "配置加载失败", titleStyle);
            GUI.Label(new Rect(panel.x + 20f, panel.y + 72f, panel.width - 40f, 108f), message, errorStyle);
        }

        // ==================== 2. 开局选角界面 ====================

        private void DrawCharacterSelect()
        {
            DrawSolid(new Rect(0f, 0f, Screen.width, Screen.height), new Color(0.02f, 0.03f, 0.05f, 0.72f));
            GameConfigDatabase configDb = runManager.ConfigDb;
            IReadOnlyList<CharacterDef> characters = configDb != null ? configDb.CharacterList : null;

            float panelWidth = Mathf.Min(1020f, Screen.width - 40f);
            float panelHeight = Mathf.Min(640f, Screen.height - 32f);
            Rect panel = new Rect((Screen.width - panelWidth) * 0.5f, (Screen.height - panelHeight) * 0.5f, panelWidth, panelHeight);
            DrawPanel(panel, PanelBackgroundColor);

            string chosenCharacterId = null;
            string pendingUpgradeId = null;
            GUILayout.BeginArea(new Rect(panel.x + 20f, panel.y + 18f, panel.width - 40f, panel.height - 36f));
            GUILayout.Label("AI 肉鸽 · 选择开局职业", titleStyle);
            GUILayout.Space(4f);
            GUILayout.Label("选择一名角色开始单局探索（6 层地牢 · 商店重铸 · 部件化 Buff）", centerWrapStyle);
            GUILayout.Space(16f);

            if (characters == null || characters.Count == 0)
            {
                GUILayout.FlexibleSpace();
                GUILayout.Label("没有可用角色配置", centerStyle);
                GUILayout.FlexibleSpace();
            }
            else
            {
                int cardCount = Mathf.Min(3, characters.Count);
                float spacing = 14f;
                float cardWidth = (panel.width - 40f - spacing * (cardCount - 1)) / cardCount;
                GUILayout.BeginHorizontal(GUILayout.ExpandHeight(true));
                for (int i = 0; i < cardCount; i++)
                {
                    CharacterDef character = characters[i];
                    if (character == null)
                    {
                        continue;
                    }

                    if (i > 0)
                    {
                        GUILayout.Space(spacing);
                    }

                    GUILayout.BeginVertical(boxStyle, GUILayout.Width(cardWidth), GUILayout.ExpandHeight(true));
                    GUILayout.Label(string.IsNullOrEmpty(character.Name) ? character.Id : character.Name, headerStyle);
                    GUILayout.Label("ID: " + character.Id, smallStyle);
                    GUILayout.Space(8f);

                    BaseStatsDef stats = character.BaseStats;
                    if (stats != null)
                    {
                        GUILayout.Label(string.Format("生命: {0:F0}", stats.MaxHp), labelStyle);
                        GUILayout.Label(string.Format("攻击: {0:F1}    攻速: {1:F2}", stats.AttackDamage, stats.AttackSpeed), labelStyle);
                        GUILayout.Label(string.Format("暴击: {0:F0}%    移速: {1:F1}", stats.CritChance * 100f, stats.MoveSpeed), labelStyle);
                        GUILayout.Label(string.Format("射程: {0:F1}    弹速: {1:F1}", stats.Range, stats.ProjectileSpeed), smallStyle);
                    }

                    GUILayout.Space(8f);
                    GUILayout.Label("攻击标签: " + JoinTags(character.BaseAttackTags), wrapStyle);
                    GUILayout.Label("职业标签: " + JoinTags(character.CharacterTags), wrapStyle);
                    GUILayout.FlexibleSpace();
                    if (GUILayout.Button("选择并开始", buttonStyle, GUILayout.Height(40f)))
                    {
                        chosenCharacterId = character.Id;
                    }
                    GUILayout.EndVertical();
                }
                GUILayout.EndHorizontal();
            }

            GUILayout.Space(10f);
            DrawMetaProgressionSection(panel.width - 40f, ref pendingUpgradeId);
            GUILayout.EndArea();

            if (!string.IsNullOrEmpty(chosenCharacterId))
            {
                runManager.StartNewRun(chosenCharacterId);
            }
            else if (!string.IsNullOrEmpty(pendingUpgradeId))
            {
                runManager.TryPurchaseMetaUpgrade(pendingUpgradeId);
            }
        }

        private void DrawMetaProgressionSection(float contentWidth, ref string pendingUpgradeId)
        {
            MetaProgressionService meta = runManager.MetaService;
            int shards = meta != null && meta.SaveData != null ? meta.SaveData.SoulShards : 0;
            GUILayout.Label(string.Format("局外成长（灵魂碎片: {0}）", shards), sectionHeaderStyle);
            GUILayout.Label("永久属性强化跨局保留，点击升级消耗灵魂碎片。", smallStyle);
            GUILayout.Space(4f);

            if (meta == null || meta.UpgradeDefs == null || meta.UpgradeDefs.Count == 0)
            {
                GUILayout.Label("暂无可用的局外强化配置", smallStyle);
                return;
            }

            int count = meta.UpgradeDefs.Count;
            float spacing = 6f;
            float columnWidth = Mathf.Max(110f, (contentWidth - spacing * (count - 1)) / Mathf.Max(1, count));
            GUILayout.BeginHorizontal();
            for (int i = 0; i < count; i++)
            {
                MetaUpgradeDef def = meta.UpgradeDefs[i];
                if (def == null)
                {
                    continue;
                }

                int level = meta.SaveData.GetLevel(def.Id);
                bool maxed = level >= def.MaxLevel;
                int cost = maxed ? 0 : meta.GetUpgradeCost(def.Id);

                GUILayout.BeginVertical(boxStyle, GUILayout.Width(columnWidth));
                GUILayout.Label(string.IsNullOrEmpty(def.Name) ? def.Id : def.Name, selectedLabelStyle);
                GUILayout.Label(def.Description, smallStyle);
                GUILayout.Label(string.Format("等级 {0}/{1}", level, def.MaxLevel), labelStyle);
                GUILayout.Label(maxed ? "已满级" : string.Format("费用: {0} 碎片", cost), smallStyle);
                GUILayout.FlexibleSpace();
                bool previousEnabled = GUI.enabled;
                GUI.enabled = !maxed;
                if (GUILayout.Button(maxed ? "已满级" : "升级", buttonStyle, GUILayout.Height(26f)))
                {
                    pendingUpgradeId = def.Id;
                }
                GUI.enabled = previousEnabled;
                GUILayout.EndVertical();
            }
            GUILayout.EndHorizontal();
        }

        // ==================== 3. 局内主 HUD ====================

        private void DrawPlayingHud(RunSession session)
        {
            if (Event.current == null || Event.current.type != EventType.Repaint)
            {
                return;
            }

            float hudWidth = Mathf.Min(392f, Screen.width - 24f);
            float hudHeight = 196f;
            Rect panel = new Rect(HudMargin, HudMargin, hudWidth, hudHeight);
            DrawPanel(panel, HudBackgroundColor);

            CharacterDef character = session.SelectedCharacter;
            string characterName = character != null && !string.IsNullOrEmpty(character.Name) ? character.Name : "未知职业";

            float hp = 0f;
            float maxHp = 0f;
            float shield = 0f;
            PlayerController player = runManager.Player;
            if (player != null)
            {
                hp = player.CurrentHp;
                maxHp = player.MaxHp;
                shield = player.CurrentShield;
            }
            else if (session.BuffEngine != null)
            {
                maxHp = session.BuffEngine.Stats.GetFinal(StatType.MaxHp);
                hp = maxHp;
            }

            float x = panel.x + 12f;
            float y = panel.y + 8f;
            float w = panel.width - 24f;

            GUI.Label(new Rect(x, y, w, 26f), characterName, headerStyle);
            y += 28f;

            float hpRatio = maxHp > 0f ? Mathf.Clamp01(hp / maxHp) : 0f;
            Rect hpBar = new Rect(x, y + 3f, w, 10f);
            DrawSolid(hpBar, new Color(0.18f, 0.08f, 0.08f, 1f));
            if (hpRatio > 0f)
            {
                DrawSolid(new Rect(hpBar.x, hpBar.y, hpBar.width * hpRatio, hpBar.height), new Color(0.82f, 0.18f, 0.18f, 1f));
            }
            y += 16f;

            GUI.Label(new Rect(x, y, w, 20f), string.Format("HP {0:F0}/{1:F0}    护盾 {2:F0}    金币 {3}", hp, maxHp, shield, session.Gold), labelStyle);
            y += 22f;

            string floorName = session.CurrentFloorMap != null && session.CurrentFloorMap.FloorDef != null
                ? session.CurrentFloorMap.FloorDef.Name
                : "未知区域";
            GUI.Label(new Rect(x, y, w, 20f), string.Format("第 {0}/{1} 层 - {2}", session.CurrentFloorIndex, session.MaxFloorIndex, floorName), selectedLabelStyle);
            y += 22f;

            if (session.BuffEngine != null)
            {
                StatSheet stats = session.BuffEngine.Stats;
                GUI.Label(new Rect(x, y, w, 20f), string.Format(
                    "攻击 {0:F1}    攻速 {1:F2}    暴击 {2:F0}%",
                    stats.GetFinal(StatType.AttackDamage),
                    stats.GetFinal(StatType.AttackSpeed),
                    stats.GetFinal(StatType.CritChance) * 100f), labelStyle);
                y += 20f;

                GUI.Label(new Rect(x, y, w, 20f), "元素链: " + FormatElementChain(session.BuffEngine.ElementChain), labelStyle);
                y += 20f;
            }
            else
            {
                y += 40f;
            }

            y += 2f;
            GUI.Label(new Rect(x, y, w, 20f), "[E]交互  [Tab]组合面板  [M]小地图", smallStyle);

            DrawBossBar();
            DrawToastBanner();
            DrawInteractPrompt();
        }

        private void DrawBossBar()
        {
            BossController boss = runManager.ActiveBoss;
            if (boss == null || !boss.IsAlive)
            {
                return;
            }

            float leftReserve = Mathf.Min(392f, Screen.width - 24f) + HudMargin * 2f;
            float rightReserve = runManager.IsMinimapVisible ? (MinimapPanelWidth + HudMargin * 2f) : 0f;
            float sideReserve = Mathf.Max(leftReserve, rightReserve);
            float availableWidth = Screen.width - sideReserve * 2f;
            float barWidth = Mathf.Clamp(availableWidth, 220f, 540f);
            Rect panel = new Rect((Screen.width - barWidth) * 0.5f, HudMargin, barWidth, 62f);
            DrawPanel(panel, BossBackgroundColor);

            string bossTitle = string.IsNullOrEmpty(boss.BossName) ? "Boss" : boss.BossName;
            GUI.Label(new Rect(panel.x + 12f, panel.y + 4f, panel.width - 24f, 24f),
                string.Format("{0}   {1:F0}/{2:F0}", bossTitle, boss.CurrentHp, boss.MaxHp), centerStyle);

            Rect bar = new Rect(panel.x + 12f, panel.y + 32f, panel.width - 24f, 18f);
            DrawSolid(bar, BossBarBackgroundColor);
            float ratio = boss.MaxHp > 0f ? Mathf.Clamp01(boss.CurrentHp / boss.MaxHp) : 0f;
            if (ratio > 0f)
            {
                DrawSolid(new Rect(bar.x, bar.y, bar.width * ratio, bar.height), BossBarFillColor);
            }
            DrawSolid(new Rect(bar.x, bar.y, bar.width, 1f), new Color(0f, 0f, 0f, 0.65f));
            DrawSolid(new Rect(bar.x, bar.yMax - 1f, bar.width, 1f), new Color(0f, 0f, 0f, 0.65f));
        }

        private void DrawToastBanner()
        {
            string toast = runManager.ToastMessage;
            if (string.IsNullOrEmpty(toast))
            {
                return;
            }

            float bannerWidth = Mathf.Min(680f, Screen.width - 40f);
            Rect panel = new Rect((Screen.width - bannerWidth) * 0.5f, 84f, bannerWidth, 44f);
            DrawPanel(panel, ToastBackgroundColor);
            GUI.Label(new Rect(panel.x + 14f, panel.y + 3f, panel.width - 28f, panel.height - 6f), toast, centerWrapStyle);
        }

        private void DrawInteractPrompt()
        {
            string prompt = runManager.NearbyInteractPrompt;
            if (string.IsNullOrEmpty(prompt))
            {
                return;
            }

            float promptWidth = Mathf.Min(620f, Screen.width - 40f);
            Rect panel = new Rect((Screen.width - promptWidth) * 0.5f, Screen.height - 92f, promptWidth, 46f);
            DrawPanel(panel, InteractBackgroundColor);
            GUI.Label(new Rect(panel.x + 12f, panel.y + 4f, panel.width - 24f, panel.height - 8f), prompt, centerStyle);
        }

        private void DrawP4StatusPanel(RunSession session)
        {
            if (session == null)
            {
                return;
            }

            BuffEngine engine = session.BuffEngine;
            ActiveItemManager activeItems = engine != null ? engine.ActiveItems : null;
            int maxSlots = activeItems != null ? activeItems.MaxSlots : 0;
            FamiliarManager familiarManager = runManager.FamiliarManager;
            bool showFamiliar = familiarManager != null && (familiarManager.MainCount > 0 || familiarManager.MicroCount > 0);
            int resonanceCount = engine != null && engine.Synergies != null ? engine.Synergies.ActiveResonances.Count : 0;
            int synergyCount = engine != null && engine.Synergies != null ? engine.Synergies.ActiveSynergies.Count : 0;
            if (maxSlots <= 0 && !showFamiliar && resonanceCount <= 0 && synergyCount <= 0)
            {
                return;
            }

            float panelX = HudMargin;
            float panelY = HudMargin + 196f + 8f;
            float panelWidth = Mathf.Min(392f, Screen.width - 24f);
            float panelHeight = 8f + 20f;
            if (maxSlots > 0)
            {
                panelHeight += maxSlots * 25f + 4f;
            }
            if (showFamiliar)
            {
                panelHeight += 20f;
            }
            if (resonanceCount > 0)
            {
                panelHeight += 20f + resonanceCount * 20f;
            }
            if (synergyCount > 0)
            {
                panelHeight += 20f + synergyCount * 20f;
            }
            panelHeight += 8f;

            Rect panel = new Rect(panelX, panelY, panelWidth, panelHeight);
            if (panel.yMax > Screen.height - 8f)
            {
                panel.height = Mathf.Max(80f, Screen.height - 8f - panel.y);
            }
            DrawPanel(panel, HudBackgroundColor);

            float x = panel.x + 10f;
            float y = panel.y + 6f;
            float w = panel.width - 20f;

            if (maxSlots > 0)
            {
                GUI.Label(new Rect(x, y, w, 18f), "主动道具", miniMapTitleStyle);
                y += 20f;

                string[] keyLabels = new string[] { "Q", "F", "Space" };
                bool setActive = engine != null && engine.IsSetActive("set_active");
                bool previousEnabled = GUI.enabled;
                int pendingSlot = -1;
                for (int i = 0; i < maxSlots; i++)
                {
                    ActiveSlot slot = i < activeItems.Slots.Count ? activeItems.Slots[i] : null;
                    string keyLabel = i < keyLabels.Length ? keyLabels[i] : (i + 1).ToString();
                    string slotText;
                    bool canUse = false;
                    if (slot == null || slot.Def == null)
                    {
                        slotText = string.Format("[{0}] 空槽位", keyLabel);
                    }
                    else
                    {
                        int maxCharge = slot.GetEffectiveMaxCharge(setActive);
                        bool ready = slot.IsReady(setActive);
                        string chargeText = ready ? "就绪" : string.Format("{0}/{1}", slot.CurrentCharge, maxCharge);
                        slotText = string.Format("[{0}] {1}  {2}", keyLabel, slot.Def.Name, chargeText);
                        canUse = ready && !runManager.IsPausedForUi;
                    }

                    GUI.enabled = previousEnabled && canUse;
                    if (GUI.Button(new Rect(x, y, w, 23f), slotText, smallButtonStyle))
                    {
                        pendingSlot = i;
                    }
                    GUI.enabled = previousEnabled;
                    y += 25f;
                }

                if (pendingSlot >= 0)
                {
                    runManager.TryUseActiveSlot(pendingSlot);
                }
            }

            if (showFamiliar)
            {
                GUI.Label(new Rect(x, y, w, 18f),
                    string.Format("跟班: 主 {0} / 微型 {1}", familiarManager.MainCount, familiarManager.MicroCount), smallStyle);
                y += 20f;
            }

            if (resonanceCount > 0 && engine != null && engine.Synergies != null)
            {
                GUI.Label(new Rect(x, y, w, 18f), "已激活双生共鸣", miniMapTitleStyle);
                y += 20f;
                IReadOnlyList<ResonanceDef> resonances = engine.Synergies.ActiveResonances;
                for (int i = 0; i < resonances.Count; i++)
                {
                    ResonanceDef res = resonances[i];
                    if (res == null)
                    {
                        continue;
                    }

                    string line = string.Format("★ {0}：{1}", res.Name, res.Description);
                    GUI.Label(new Rect(x, y, w, 18f), new GUIContent(line, line), compactInfoStyle);
                    y += 20f;
                }
            }

            if (synergyCount > 0 && engine != null && engine.Synergies != null)
            {
                GUI.Label(new Rect(x, y, w, 18f), "已激活以撒协同", miniMapTitleStyle);
                y += 20f;
                IReadOnlyList<SynergyDef> synergies = engine.Synergies.ActiveSynergies;
                for (int i = 0; i < synergies.Count; i++)
                {
                    SynergyDef syn = synergies[i];
                    if (syn == null)
                    {
                        continue;
                    }

                    string line = string.Format("✦ {0}：{1}", syn.Name, syn.Description);
                    GUI.Label(new Rect(x, y, w, 18f), new GUIContent(line, line), compactInfoStyle);
                    y += 20f;
                }
            }
        }

        // ==================== 4. 元气骑士式小地图 ====================

        private void DrawMinimap(RunSession session)
        {
            if (Event.current == null || Event.current.type != EventType.Repaint)
            {
                return;
            }

            FloorMap map = session.CurrentFloorMap;
            float panelWidth = Mathf.Min(MinimapPanelWidth, Screen.width - 24f);
            float panelHeight = MinimapPanelHeight;
            Rect panel = new Rect(Screen.width - panelWidth - HudMargin, HudMargin, panelWidth, panelHeight);
            DrawPanel(panel, PanelBackgroundColor);
            GUI.Label(new Rect(panel.x + 10f, panel.y + 6f, panel.width - 20f, 20f), "小地图 [M]", miniMapTitleStyle);

            if (map == null || map.Rooms == null || map.Rooms.Count == 0)
            {
                GUI.Label(new Rect(panel.x + 10f, panel.y + 70f, panel.width - 20f, 40f), "暂无地图数据", miniMapHintStyle);
                return;
            }

            Rect mapRect = new Rect(panel.x + 10f, panel.y + 30f, panel.width - 20f, panel.height - 40f);
            IReadOnlyList<RoomNode> rooms = map.Rooms;
            int minX = int.MaxValue;
            int maxX = int.MinValue;
            int minY = int.MaxValue;
            int maxY = int.MinValue;
            bool anyVisited = false;
            for (int i = 0; i < rooms.Count; i++)
            {
                RoomNode room = rooms[i];
                if (room == null || !room.Visited)
                {
                    continue;
                }

                anyVisited = true;
                if (room.Coord.X < minX) minX = room.Coord.X;
                if (room.Coord.X > maxX) maxX = room.Coord.X;
                if (room.Coord.Y < minY) minY = room.Coord.Y;
                if (room.Coord.Y > maxY) maxY = room.Coord.Y;
            }

            if (!anyVisited)
            {
                GUI.Label(new Rect(panel.x + 10f, panel.y + 70f, panel.width - 20f, 40f), "尚未探索房间", miniMapHintStyle);
                return;
            }

            // 预留走廊外伸边距，防止指向未探索邻房的通道贴边裁切
            float gap = 10f;
            Rect innerRect = new Rect(
                mapRect.x + gap + 2f,
                mapRect.y + gap + 2f,
                Mathf.Max(20f, mapRect.width - (gap + 2f) * 2f),
                Mathf.Max(20f, mapRect.height - (gap + 2f) * 2f));

            int cols = maxX - minX + 1;
            int rows = maxY - minY + 1;
            float cellW = (innerRect.width - gap * (cols - 1)) / Mathf.Max(1, cols);
            float cellH = (innerRect.height - gap * (rows - 1)) / Mathf.Max(1, rows);
            float cell = Mathf.Min(cellW, cellH);
            if (cell > 28f) cell = 28f;
            if (cell < 8f) cell = 8f;

            float gridWidth = cols * cell + gap * (cols - 1);
            float gridHeight = rows * cell + gap * (rows - 1);
            float originX = innerRect.x + (innerRect.width - gridWidth) * 0.5f;
            float originY = innerRect.y + (innerRect.height - gridHeight) * 0.5f;

            // 先绘制所有已进入房间的通道：
            // - 两端都已进入：绘制完整连接走廊（仅 North/East 画一次避免重叠）
            // - 对端尚未进入：只画出通往未知邻房的通道段，不显示未进入的邻房方块
            Color corridorColor = new Color(0.68f, 0.72f, 0.80f, 0.92f);
            Color fogCorridorColor = new Color(0.55f, 0.60f, 0.68f, 0.85f);
            float passageReach = cell * 0.5f + gap;

            for (int i = 0; i < rooms.Count; i++)
            {
                RoomNode room = rooms[i];
                if (room == null || !room.Visited)
                {
                    continue;
                }

                Vector2 centerA = MinimapRoomCenter(room.Coord, minX, maxY, originX, originY, cell, gap);
                for (int c = 0; c < room.Connections.Count; c++)
                {
                    CardinalDirection dir = room.Connections[c];
                    RoomNode neighbor;
                    bool hasNeighbor = map.TryGetRoom(room.Coord.Step(dir), out neighbor) && neighbor != null;
                    if (hasNeighbor && neighbor.Visited)
                    {
                        if (dir == CardinalDirection.North || dir == CardinalDirection.East)
                        {
                            Vector2 centerB = MinimapRoomCenter(neighbor.Coord, minX, maxY, originX, originY, cell, gap);
                            DrawMinimapLine(centerA, centerB, 4f, corridorColor);
                        }
                    }
                    else
                    {
                        Vector2 tip = centerA + GetMinimapDirectionVector(dir) * passageReach;
                        DrawMinimapLine(centerA, tip, 4f, fogCorridorColor);
                    }
                }
            }

            // 只绘制已实际进入过（Visited）的房间方块
            RoomNode currentRoom = runManager.CurrentRoom;
            int currentRoomId = currentRoom != null ? currentRoom.RoomId : -1;
            for (int i = 0; i < rooms.Count; i++)
            {
                RoomNode room = rooms[i];
                if (room == null || !room.Visited)
                {
                    continue;
                }

                Vector2 center = MinimapRoomCenter(room.Coord, minX, maxY, originX, originY, cell, gap);
                Rect boxRect = new Rect(center.x - cell * 0.5f, center.y - cell * 0.5f, cell, cell);
                if (room.RoomId == currentRoomId)
                {
                    const float border = 2f;
                    DrawSolid(new Rect(boxRect.x - border, boxRect.y - border, boxRect.width + border * 2f, boxRect.height + border * 2f), Color.white);
                }

                DrawSolid(boxRect, GetRoomColor(room));
                GUI.Label(boxRect, GetRoomGlyph(room.Type), miniMapRoomStyle);
            }
        }

        private static Vector2 GetMinimapDirectionVector(CardinalDirection dir)
        {
            switch (dir)
            {
                case CardinalDirection.North: return new Vector2(0f, -1f); // 屏幕 Y 向下，北(+Z)朝上
                case CardinalDirection.South: return new Vector2(0f, 1f);
                case CardinalDirection.East: return new Vector2(1f, 0f);
                case CardinalDirection.West: return new Vector2(-1f, 0f);
                default: return Vector2.zero;
            }
        }

        private static Vector2 MinimapRoomCenter(GridCoord coord, int minX, int maxY, float originX, float originY, float cell, float gap)
        {
            float x = originX + (coord.X - minX) * (cell + gap) + cell * 0.5f;
            float y = originY + (maxY - coord.Y) * (cell + gap) + cell * 0.5f;
            return new Vector2(x, y);
        }

        private void DrawMinimapLine(Vector2 a, Vector2 b, float thickness, Color color)
        {
            if (Mathf.Abs(a.y - b.y) < 0.5f)
            {
                float minX = Mathf.Min(a.x, b.x);
                DrawSolid(new Rect(minX, a.y - thickness * 0.5f, Mathf.Abs(a.x - b.x), thickness), color);
            }
            else if (Mathf.Abs(a.x - b.x) < 0.5f)
            {
                float minY = Mathf.Min(a.y, b.y);
                DrawSolid(new Rect(a.x - thickness * 0.5f, minY, thickness, Mathf.Abs(a.y - b.y)), color);
            }
        }

        private static Color GetRoomColor(RoomNode room)
        {
            if (room == null)
            {
                return Color.gray;
            }

            switch (room.Type)
            {
                case RoomType.Start:
                    return new Color(0.22f, 0.52f, 0.95f, 1f);
                case RoomType.BuffReward:
                    return new Color(0.95f, 0.76f, 0.20f, 1f);
                case RoomType.Shop:
                    return new Color(0.22f, 0.78f, 0.38f, 1f);
                case RoomType.Boss:
                    return new Color(0.90f, 0.18f, 0.22f, 1f);
                case RoomType.Combat:
                    return room.Cleared ? new Color(0.66f, 0.70f, 0.76f, 1f) : new Color(0.40f, 0.44f, 0.50f, 1f);
                default:
                    return new Color(0.45f, 0.48f, 0.54f, 1f);
            }
        }

        private static string GetRoomGlyph(RoomType type)
        {
            switch (type)
            {
                case RoomType.Start: return "起";
                case RoomType.BuffReward: return "祭";
                case RoomType.Shop: return "商";
                case RoomType.Boss: return "王";
                case RoomType.Combat: return "战";
                default: return "?";
            }
        }

        // ==================== 5. 三选一 Buff 弹窗 ====================

        private void DrawBuffOffer(RunSession session, PendingBuffOffer offer)
        {
            DrawSolid(new Rect(0f, 0f, Screen.width, Screen.height), new Color(0f, 0f, 0f, 0.55f));
            float panelWidth = Mathf.Min(880f, Screen.width - 32f);
            float panelHeight = Mathf.Min(600f, Screen.height - 32f);
            Rect panel = new Rect((Screen.width - panelWidth) * 0.5f, (Screen.height - panelHeight) * 0.5f, panelWidth, panelHeight);
            DrawPanel(panel, PanelBackgroundColor);

            int chosenIndex = -1;
            bool skipRequested = false;
            int choiceCount = Mathf.Min(3, offer.Choices.Count);

            GUILayout.BeginArea(new Rect(panel.x + 18f, panel.y + 16f, panel.width - 36f, panel.height - 32f));
            GUILayout.Label(string.IsNullOrEmpty(offer.Title) ? "选择一项强化" : offer.Title, titleStyle);
            if (!string.IsNullOrEmpty(offer.SourceLabel))
            {
                GUILayout.Label(offer.SourceLabel, smallCenterStyle);
            }
            GUILayout.Space(8f);

            bool hasApplyState = false;
            for (int i = 0; i < choiceCount; i++)
            {
                ItemDef candidate = offer.Choices[i];
                if (candidate != null && candidate.Id == "E_apply_state")
                {
                    hasApplyState = true;
                    break;
                }
            }

            if (hasApplyState)
            {
                GUILayout.Label("该奖励包含「施加元素 E_apply_state」，请先选择元素：", smallCenterStyle);
                DrawElementSelector();
                GUILayout.Space(6f);
            }

            offerScroll = GUILayout.BeginScrollView(offerScroll, GUILayout.ExpandHeight(true));
            if (choiceCount == 0)
            {
                GUILayout.Label("当前没有可选的奖励条目", centerStyle);
            }
            else
            {
                for (int i = 0; i < choiceCount; i++)
                {
                    ItemDef item = offer.Choices[i];
                    if (item == null)
                    {
                        continue;
                    }

                    string cardText = FormatItemCard(item);
                    GUIStyle cardStyle = GetRarityCardStyle(item.Rarity);
                    if (GUILayout.Button(cardText, cardStyle, GUILayout.ExpandWidth(true), GUILayout.Height(86f)))
                    {
                        chosenIndex = i;
                    }
                    GUILayout.Space(8f);
                }
            }
            GUILayout.EndScrollView();
            GUILayout.Space(6f);

            if (offer.CanSkip)
            {
                if (GUILayout.Button("跳过本次奖励", buttonStyle, GUILayout.Height(38f)))
                {
                    skipRequested = true;
                }
            }
            GUILayout.EndArea();

            if (chosenIndex >= 0 && chosenIndex < choiceCount)
            {
                runManager.SelectBuffChoice(offer.Choices[chosenIndex], selectedElement);
            }
            else if (skipRequested)
            {
                runManager.SkipBuffChoice();
            }
        }

        // ==================== 6. 商店与高一阶重铸弹窗 ====================

        private void DrawShop(RunSession session, ShopInventory shop)
        {
            DrawSolid(new Rect(0f, 0f, Screen.width, Screen.height), new Color(0f, 0f, 0f, 0.52f));
            float panelWidth = Mathf.Min(1000f, Screen.width - 32f);
            float panelHeight = Mathf.Min(650f, Screen.height - 32f);
            Rect panel = new Rect((Screen.width - panelWidth) * 0.5f, (Screen.height - panelHeight) * 0.5f, panelWidth, panelHeight);
            DrawPanel(panel, PanelBackgroundColor);

            string pendingBuyOfferId = null;
            string pendingToggleRecordId = null;
            string pendingReforgeA = null;
            string pendingReforgeB = null;
            bool pendingClose = false;

            GUILayout.BeginArea(new Rect(panel.x + 16f, panel.y + 14f, panel.width - 32f, panel.height - 28f));
            GUILayout.BeginHorizontal();
            GUILayout.Label("商店与高阶重铸台", headerStyle);
            GUILayout.FlexibleSpace();
            GUILayout.Label("金币: " + session.Gold, goldStyle);
            GUILayout.Space(10f);
            if (GUILayout.Button("关闭 [Esc]", buttonStyle, GUILayout.Width(108f), GUILayout.Height(30f)))
            {
                pendingClose = true;
            }
            GUILayout.EndHorizontal();
            GUILayout.Space(4f);

            bool hasElementOffer = false;
            for (int i = 0; i < shop.Offers.Count; i++)
            {
                ShopOffer offer = shop.Offers[i];
                if (offer != null && !offer.Purchased && offer.Kind == ShopOfferKind.BuffItem
                    && offer.BuffItem != null && offer.BuffItem.Id == "E_apply_state")
                {
                    hasElementOffer = true;
                    break;
                }
            }

            if (hasElementOffer)
            {
                GUILayout.Label("购买「施加元素 E_apply_state」商品时使用的元素：", smallStyle);
                DrawElementSelector();
            }
            GUILayout.Space(6f);

            float columnGap = 12f;
            float contentWidth = panel.width - 32f;
            float leftWidth = (contentWidth - columnGap) * 0.45f;

            GUILayout.BeginHorizontal(GUILayout.ExpandHeight(true));
            GUILayout.BeginVertical(GUILayout.Width(leftWidth), GUILayout.ExpandHeight(true));
            GUILayout.Label("商店货架", sectionHeaderStyle);
            shopLeftScroll = GUILayout.BeginScrollView(shopLeftScroll, GUILayout.ExpandHeight(true));
            for (int i = 0; i < shop.Offers.Count; i++)
            {
                ShopOffer offer = shop.Offers[i];
                if (offer == null)
                {
                    continue;
                }

                GUILayout.BeginVertical(boxStyle);
                GUILayout.Label(string.IsNullOrEmpty(offer.Title) ? offer.OfferId : offer.Title, selectedLabelStyle);
                GUILayout.Label(string.IsNullOrEmpty(offer.Description) ? "（无描述）" : offer.Description, wrapStyle);
                GUILayout.Label("价格: " + offer.Price + " 金币" + (offer.Purchased ? " · 已售罄" : string.Empty), smallStyle);

                bool previousEnabled = GUI.enabled;
                GUI.enabled = !offer.Purchased;
                if (GUILayout.Button(offer.Purchased ? "已售罄" : "购买", buttonStyle, GUILayout.Height(30f)))
                {
                    pendingBuyOfferId = offer.OfferId;
                }
                GUI.enabled = previousEnabled;
                GUILayout.EndVertical();
                GUILayout.Space(6f);
            }
            GUILayout.EndScrollView();
            GUILayout.EndVertical();

            GUILayout.Space(columnGap);

            GUILayout.BeginVertical(GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            GUILayout.Label("高阶重铸台（消耗 2 件 + 金币 → 高一阶三选一）", sectionHeaderStyle);
            GUILayout.Label("点击勾选最多 2 件不同的已拥有 Buff/部件（再次点击取消）。", smallStyle);

            BuffEngine engine = session.BuffEngine;
            if (engine != null)
            {
                ValidateReforgeSelection(engine);
            }

            shopRightScroll = GUILayout.BeginScrollView(shopRightScroll, GUILayout.ExpandHeight(true));
            if (engine == null || engine.OwnedRecords.Count == 0)
            {
                GUILayout.Label("当前没有可消耗的已拥有 Buff/部件", smallStyle);
            }
            else
            {
                IReadOnlyList<OwnedItemRecord> records = engine.OwnedRecords;
                for (int i = 0; i < records.Count; i++)
                {
                    OwnedItemRecord rec = records[i];
                    if (rec == null || rec.Def == null)
                    {
                        continue;
                    }

                    bool selected = selectedReforgeRecordIds.Contains(rec.RecordId);
                    GUILayout.BeginHorizontal(boxStyle);
                    string recLabel = string.Format("[{0}] {1} ({2})  {3}",
                        RarityName(rec.Def.Rarity), rec.Def.Name, rec.Def.Id, rec.RecordId);
                    GUILayout.Label(recLabel, selected ? selectedLabelStyle : labelStyle, GUILayout.ExpandWidth(true));
                    if (GUILayout.Button(selected ? "取消" : "选择", smallButtonStyle, GUILayout.Width(64f)))
                    {
                        pendingToggleRecordId = rec.RecordId;
                    }
                    GUILayout.EndHorizontal();
                }
            }
            GUILayout.EndScrollView();

            OwnedItemRecord recA;
            OwnedItemRecord recB;
            if (engine != null && TryGetSelectedReforgeRecords(engine, out recA, out recB))
            {
                Rarity targetRarity = RarityUtil.ClampNext(recA.Def.Rarity, recB.Def.Rarity);
                int cost = session.ReforgeService.ComputeReforgeCost(recA.Def.Rarity, recB.Def.Rarity, session.CurrentFloorIndex);
                GUILayout.Label(string.Format("目标稀有度: {0}    费用: {1} 金币（当前金币: {2}）",
                    RarityName(targetRarity), cost, session.Gold), selectedLabelStyle);
                if (GUILayout.Button("确认重铸", buttonStyle, GUILayout.Height(36f)))
                {
                    pendingReforgeA = recA.RecordId;
                    pendingReforgeB = recB.RecordId;
                }
            }
            else
            {
                GUILayout.Label("请选择 2 件不同的已拥有条目以计算目标稀有度与费用。", smallStyle);
            }
            GUILayout.EndVertical();
            GUILayout.EndHorizontal();
            GUILayout.EndArea();

            if (pendingClose)
            {
                runManager.CloseShop();
                return;
            }

            if (!string.IsNullOrEmpty(pendingBuyOfferId))
            {
                runManager.TryBuyShopOffer(pendingBuyOfferId, selectedElement);
                return;
            }

            if (!string.IsNullOrEmpty(pendingToggleRecordId))
            {
                ToggleReforgeSelection(pendingToggleRecordId);
                return;
            }

            if (!string.IsNullOrEmpty(pendingReforgeA) && !string.IsNullOrEmpty(pendingReforgeB))
            {
                ReforgeResult result = runManager.TryShopReforge(pendingReforgeA, pendingReforgeB);
                if (result != null && result.Success)
                {
                    selectedReforgeRecordIds.Clear();
                }
            }
        }

        private void ValidateReforgeSelection(BuffEngine engine)
        {
            for (int i = selectedReforgeRecordIds.Count - 1; i >= 0; i--)
            {
                string id = selectedReforgeRecordIds[i];
                bool duplicate = false;
                for (int j = 0; j < i; j++)
                {
                    if (selectedReforgeRecordIds[j] == id)
                    {
                        duplicate = true;
                        break;
                    }
                }

                if (duplicate || FindOwnedRecord(engine, id) == null)
                {
                    selectedReforgeRecordIds.RemoveAt(i);
                }
            }

            while (selectedReforgeRecordIds.Count > 2)
            {
                selectedReforgeRecordIds.RemoveAt(selectedReforgeRecordIds.Count - 1);
            }
        }

        private void ToggleReforgeSelection(string recordId)
        {
            if (string.IsNullOrEmpty(recordId))
            {
                return;
            }

            if (selectedReforgeRecordIds.Contains(recordId))
            {
                selectedReforgeRecordIds.Remove(recordId);
                return;
            }

            if (selectedReforgeRecordIds.Count >= 2)
            {
                runManager.ShowToast("高阶重铸最多同时勾选 2 件原料");
                return;
            }

            selectedReforgeRecordIds.Add(recordId);
        }

        private static OwnedItemRecord FindOwnedRecord(BuffEngine engine, string recordId)
        {
            if (engine == null || string.IsNullOrEmpty(recordId))
            {
                return null;
            }

            IReadOnlyList<OwnedItemRecord> records = engine.OwnedRecords;
            for (int i = 0; i < records.Count; i++)
            {
                if (records[i] != null && records[i].RecordId == recordId)
                {
                    return records[i];
                }
            }

            return null;
        }

        private bool TryGetSelectedReforgeRecords(BuffEngine engine, out OwnedItemRecord recA, out OwnedItemRecord recB)
        {
            recA = null;
            recB = null;
            if (engine == null || selectedReforgeRecordIds.Count != 2)
            {
                return false;
            }

            recA = FindOwnedRecord(engine, selectedReforgeRecordIds[0]);
            recB = FindOwnedRecord(engine, selectedReforgeRecordIds[1]);
            return recA != null && recB != null
                && recA.Def != null && recB.Def != null
                && recA.RecordId != recB.RecordId;
        }

        // ==================== 7. Buff 组合改绑面板 ====================

        private void DrawAssemblyPanel(RunSession session)
        {
            BuffEngine engine = session.BuffEngine;
            PartAssembly assembly = engine != null ? engine.Assembly : null;
            if (assembly == null)
            {
                return;
            }

            DrawSolid(new Rect(0f, 0f, Screen.width, Screen.height), new Color(0f, 0f, 0f, 0.55f));
            float panelWidth = Mathf.Min(1020f, Screen.width - 32f);
            float panelHeight = Mathf.Min(700f, Screen.height - 32f);
            Rect panel = new Rect((Screen.width - panelWidth) * 0.5f, (Screen.height - panelHeight) * 0.5f, panelWidth, panelHeight);
            DrawPanel(panel, PanelBackgroundColor);

            string pendingExpandComboId = null;
            string pendingToggleEnabledComboId = null;
            string pendingRebindComboId = null;
            string pendingRebindTriggerId = null;
            string pendingMoveModId = null;
            string pendingMoveTargetComboId = null;
            bool pendingClosePanel = false;

            GUILayout.BeginArea(new Rect(panel.x + 16f, panel.y + 14f, panel.width - 32f, panel.height - 28f));
            GUILayout.BeginHorizontal();
            GUILayout.Label("Buff 组合与改绑 [Tab/Esc 关闭]", headerStyle);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("关闭", buttonStyle, GUILayout.Width(74f), GUILayout.Height(30f)))
            {
                pendingClosePanel = true;
            }
            GUILayout.EndHorizontal();
            GUILayout.Space(6f);

            assemblyScroll = GUILayout.BeginScrollView(assemblyScroll, GUILayout.ExpandHeight(true));
            IReadOnlyList<ComboInstance> combos = assembly.Combos;
            IReadOnlyList<string> attackTags = assembly.CurrentAttackTags;
            if (combos.Count == 0)
            {
                GUILayout.Label("当前还没有任何组合。获得触发器与效果部件后会自动拼装，可在此处展开触发器实时改绑。", wrapStyle);
            }
            else
            {
                for (int i = 0; i < combos.Count; i++)
                {
                    ComboInstance combo = combos[i];
                    if (combo == null)
                    {
                        continue;
                    }

                    string comboId = combo.ComboId;
                    string triggerText = combo.Trigger != null ? FormatTrigger(combo.Trigger) : "无触发器";
                    string effectText = combo.Effect != null && combo.Effect.Def != null
                        ? (combo.Effect.Def.Name + " (" + combo.Effect.Def.Id + ")")
                        : "无效果";
                    if (combo.Effect != null && combo.Effect.Def != null && combo.Effect.Def.Id == "E_apply_state")
                    {
                        effectText += " · " + ElementTypeLabel(combo.Effect.ChosenElement);
                    }

                    float icd = combo.ComputeIcd(false, false, 1f);
                    GUILayout.BeginVertical(boxStyle);
                    GUILayout.BeginHorizontal();
                    GUILayout.Label(string.Format("{0}  +  {1}    ICD {2:F2}s", triggerText, effectText, icd), sectionHeaderStyle, GUILayout.ExpandWidth(true));
                    if (GUILayout.Button(combo.Enabled ? "停用" : "启用", smallButtonStyle, GUILayout.Width(58f)))
                    {
                        pendingToggleEnabledComboId = comboId;
                    }

                    bool expanded = expandedComboIds.Contains(comboId);
                    if (GUILayout.Button(expanded ? "收起触发器" : "展开触发器", smallButtonStyle, GUILayout.Width(92f)))
                    {
                        pendingExpandComboId = comboId;
                    }
                    GUILayout.EndHorizontal();

                    GUILayout.Label(string.Format("已挂修饰器 ({0}/{1}):", combo.Modifiers.Count, ComboInstance.MaxModifiersPerCombo), smallStyle);
                    if (combo.Modifiers.Count == 0)
                    {
                        GUILayout.Label("  - （空）", smallStyle);
                    }
                    else
                    {
                        for (int m = 0; m < combo.Modifiers.Count; m++)
                        {
                            ModifierInstance mod = combo.Modifiers[m];
                            if (mod == null)
                            {
                                continue;
                            }

                            GUILayout.BeginHorizontal();
                            string modText = mod.Def != null
                                ? string.Format("- {0} ({1}) [{2}]", mod.Def.Name, mod.Def.Id, mod.InstanceId)
                                : ("- " + mod.InstanceId);
                            GUILayout.Label(modText, labelStyle, GUILayout.ExpandWidth(true));

                            bool hasTarget = false;
                            if (mod.Def != null)
                            {
                                for (int c = 0; c < combos.Count; c++)
                                {
                                    ComboInstance other = combos[c];
                                    if (other == null || other == combo)
                                    {
                                        continue;
                                    }

                                    if (other.Modifiers.Count >= ComboInstance.MaxModifiersPerCombo
                                        || other.HasModifierDef(mod.Def.Id)
                                        || !TagMatcher.MatchModifier(mod.Def, other, attackTags))
                                    {
                                        continue;
                                    }

                                    hasTarget = true;
                                    string otherEffect = other.Effect != null && other.Effect.Def != null ? other.Effect.Def.Name : "组合";
                                    if (GUILayout.Button("迁移→" + other.ComboId + "(" + otherEffect + ")", smallButtonStyle, GUILayout.Width(150f)))
                                    {
                                        pendingMoveModId = mod.InstanceId;
                                        pendingMoveTargetComboId = other.ComboId;
                                    }
                                }
                            }

                            if (!hasTarget)
                            {
                                GUILayout.Label("（无其他兼容组合）", smallStyle);
                            }
                            GUILayout.EndHorizontal();
                        }
                    }

                    if (expanded && combo.Effect != null && combo.Effect.Def != null)
                    {
                        GUILayout.Label("兼容触发器（点击立即改绑）：", smallStyle);
                        ItemDef effectDef = combo.Effect.Def;
                        DrawCompatibleTriggerButton(combo, assembly.ImplicitHitTrigger, effectDef, attackTags,
                            ref pendingRebindComboId, ref pendingRebindTriggerId);
                        IReadOnlyList<TriggerInstance> ownedTriggers = assembly.OwnedTriggers;
                        for (int t = 0; t < ownedTriggers.Count; t++)
                        {
                            TriggerInstance trigger = ownedTriggers[t];
                            if (trigger == null)
                            {
                                continue;
                            }

                            DrawCompatibleTriggerButton(combo, trigger, effectDef, attackTags,
                                ref pendingRebindComboId, ref pendingRebindTriggerId);
                        }
                    }
                    GUILayout.EndVertical();
                    GUILayout.Space(6f);
                }
            }
            GUILayout.EndScrollView();
            GUILayout.Space(4f);
            GUILayout.Label(string.Format("待绑定效果 PendingEffects: {0}    待挂载修饰器 PendingModifiers: {1}",
                assembly.PendingEffects.Count, assembly.PendingModifiers.Count), smallStyle);
            GUILayout.EndArea();

            if (pendingClosePanel)
            {
                runManager.ToggleAssemblyPanel();
                return;
            }

            if (!string.IsNullOrEmpty(pendingExpandComboId))
            {
                if (!expandedComboIds.Add(pendingExpandComboId))
                {
                    expandedComboIds.Remove(pendingExpandComboId);
                }
                return;
            }

            if (!string.IsNullOrEmpty(pendingToggleEnabledComboId))
            {
                ComboInstance target = assembly.FindCombo(pendingToggleEnabledComboId);
                if (target != null)
                {
                    target.Enabled = !target.Enabled;
                }
                return;
            }

            if (!string.IsNullOrEmpty(pendingRebindComboId) && !string.IsNullOrEmpty(pendingRebindTriggerId))
            {
                runManager.TryRebindCombo(pendingRebindComboId, pendingRebindTriggerId);
                return;
            }

            if (!string.IsNullOrEmpty(pendingMoveModId) && !string.IsNullOrEmpty(pendingMoveTargetComboId))
            {
                runManager.TryMoveModifier(pendingMoveModId, pendingMoveTargetComboId);
            }
        }

        private void DrawCompatibleTriggerButton(
            ComboInstance combo,
            TriggerInstance trigger,
            ItemDef effectDef,
            IReadOnlyList<string> attackTags,
            ref string pendingComboId,
            ref string pendingTriggerId)
        {
            if (combo == null || trigger == null || effectDef == null)
            {
                return;
            }

            if (!TagMatcher.MatchEffect(effectDef, trigger, attackTags))
            {
                return;
            }

            if (!TagMatcher.IsSelectorLegalForTrigger(effectDef.Selector, trigger))
            {
                return;
            }

            bool isCurrent = combo.Trigger == trigger;
            string label = (isCurrent ? "● " : "○ ") + FormatTrigger(trigger) + (isCurrent ? " [当前]" : string.Empty);
            if (GUILayout.Button(label, isCurrent ? selectedSmallButtonStyle : smallButtonStyle, GUILayout.Height(24f)))
            {
                pendingComboId = combo.ComboId;
                pendingTriggerId = trigger.InstanceId;
            }
        }

        // ==================== 8. 胜负结算界面 ====================

        private void DrawResultScreen(RunSession session)
        {
            bool victory = session.Status == RunStatus.Victory;
            DrawSolid(new Rect(0f, 0f, Screen.width, Screen.height), new Color(0f, 0f, 0f, 0.70f));
            float panelWidth = Mathf.Min(620f, Screen.width - 32f);
            float panelHeight = Mathf.Min(440f, Screen.height - 32f);
            Rect panel = new Rect((Screen.width - panelWidth) * 0.5f, (Screen.height - panelHeight) * 0.5f, panelWidth, panelHeight);
            DrawPanel(panel, PanelBackgroundColor);
            DrawSolid(new Rect(panel.x + 20f, panel.y + 18f, panel.width - 40f, 3f),
                victory ? new Color(0.30f, 0.85f, 0.45f, 1f) : new Color(0.90f, 0.25f, 0.25f, 1f));

            int comboCount = 0;
            if (session.BuffEngine != null && session.BuffEngine.Assembly != null)
            {
                comboCount = session.BuffEngine.Assembly.Combos.Count;
            }

            bool restartRequested = false;
            GUILayout.BeginArea(new Rect(panel.x + 24f, panel.y + 30f, panel.width - 48f, panel.height - 54f));
            GUILayout.Label(victory ? "通关成功！" : "探索阵亡", titleStyle);
            GUILayout.Space(14f);

            string floorName = session.CurrentFloorMap != null && session.CurrentFloorMap.FloorDef != null
                ? session.CurrentFloorMap.FloorDef.Name
                : string.Empty;
            GUILayout.Label(string.Format("到达层数: {0} / {1} {2}", session.CurrentFloorIndex, session.MaxFloorIndex, floorName), centerStyle);
            GUILayout.Space(6f);
            GUILayout.Label(string.Format("击杀数: {0}", session.TotalKills), centerStyle);
            GUILayout.Space(6f);
            GUILayout.Label(string.Format("最终金币: {0}", session.Gold), centerStyle);
            GUILayout.Space(6f);
            GUILayout.Label(string.Format("已拼装组合数: {0}", comboCount), centerStyle);
            GUILayout.Space(6f);
            GUILayout.Label(string.Format("本局获得灵魂碎片: +{0}", runManager.LastEarnedSoulShards), centerStyle);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("再来一局", buttonStyle, GUILayout.Height(44f)))
            {
                restartRequested = true;
            }
            GUILayout.EndArea();

            if (restartRequested)
            {
                runManager.RestartToCharacterSelect();
            }
        }

        // ==================== 通用绘制与格式化工具 ====================

        private void DrawSolid(Rect rect, Color color)
        {
            if (solidTexture == null)
            {
                return;
            }

            if (Event.current == null || Event.current.type != EventType.Repaint)
            {
                return;
            }

            Color previous = GUI.color;
            GUI.color = color;
            GUI.DrawTexture(rect, solidTexture, ScaleMode.StretchToFill);
            GUI.color = previous;
        }

        private void DrawPanel(Rect rect, Color fillColor)
        {
            DrawSolid(rect, fillColor);
            DrawSolid(new Rect(rect.x, rect.y, rect.width, 2f), PanelBorderColor);
            DrawSolid(new Rect(rect.x, rect.yMax - 2f, rect.width, 2f), PanelBorderColor);
            DrawSolid(new Rect(rect.x, rect.y, 2f, rect.height), PanelBorderColor);
            DrawSolid(new Rect(rect.xMax - 2f, rect.y, 2f, rect.height), PanelBorderColor);
        }

        private void DrawElementSelector()
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label("元素:", smallStyle, GUILayout.Width(40f));
            for (int i = 0; i < AllElements.Length; i++)
            {
                ElementType element = AllElements[i];
                bool selected = element == selectedElement;
                GUIStyle style = selected ? selectedSmallButtonStyle : smallButtonStyle;
                string label = (selected ? "●" : string.Empty) + ElementTypeLabel(element);
                if (GUILayout.Button(label, style, GUILayout.Width(48f)))
                {
                    selectedElement = element;
                }
            }
            GUILayout.EndHorizontal();
        }

        private GUIStyle GetRarityCardStyle(Rarity rarity)
        {
            int index = (int)rarity;
            if (rarityCardStyles != null && index >= 1 && index < rarityCardStyles.Length
                && rarityCardStyles[index] != null)
            {
                return rarityCardStyles[index];
            }

            return cardButtonStyle;
        }

        private static Color GetRarityColor(Rarity rarity)
        {
            switch (rarity)
            {
                case Rarity.Common: return Color.white;
                case Rarity.Uncommon: return new Color(0.45f, 0.95f, 0.45f, 1f);
                case Rarity.Rare: return new Color(0.35f, 0.78f, 1f, 1f);
                case Rarity.Epic: return new Color(0.82f, 0.48f, 1f, 1f);
                default: return Color.white;
            }
        }

        private static string RarityName(Rarity rarity)
        {
            switch (rarity)
            {
                case Rarity.Common: return "Common";
                case Rarity.Uncommon: return "Uncommon";
                case Rarity.Rare: return "Rare";
                case Rarity.Epic: return "Epic";
                default: return rarity.ToString();
            }
        }

        private static string FormatItemCard(ItemDef item)
        {
            if (item == null)
            {
                return "（空条目）";
            }

            string displayName = string.IsNullOrEmpty(item.Name) ? item.Id : item.Name;
            string description = string.IsNullOrEmpty(item.Description) ? "（无描述）" : item.Description;
            return string.Format("[{0}] {1} ({2}) - {3}\n标签: {4}",
                RarityName(item.Rarity), displayName, item.Id, description, JoinTags(item.Tags));
        }

        private static string FormatTrigger(TriggerInstance trigger)
        {
            if (trigger == null)
            {
                return "无触发器";
            }

            if (trigger.IsImplicit)
            {
                return "T_hit_0(隐式命中)";
            }

            string name = trigger.Def != null && !string.IsNullOrEmpty(trigger.Def.Name)
                ? trigger.Def.Name
                : trigger.DefId;
            return name + "(" + trigger.InstanceId + ")";
        }

        private static string FormatElementChain(ElementChainEngine chainEngine)
        {
            if (chainEngine == null || chainEngine.Chain == null || chainEngine.Chain.Count == 0)
            {
                return "（空）";
            }

            StringBuilder sb = new StringBuilder();
            IReadOnlyList<ElementType> chain = chainEngine.Chain;
            for (int i = 0; i < chain.Count; i++)
            {
                if (i > 0)
                {
                    sb.Append(" → ");
                }
                sb.Append(ElementTypeLabel(chain[i]));
            }

            return sb.ToString();
        }

        private static string ElementTypeLabel(ElementType element)
        {
            switch (element)
            {
                case ElementType.Fire: return "火";
                case ElementType.Ice: return "冰";
                case ElementType.Poison: return "毒";
                case ElementType.Shock: return "电";
                case ElementType.Bleed: return "血";
                case ElementType.ArmorBreak: return "破";
                case ElementType.Weak: return "弱";
                case ElementType.Mark: return "标";
                default: return element.ToString();
            }
        }

        private static string JoinTags(IReadOnlyList<string> tags)
        {
            if (tags == null || tags.Count == 0)
            {
                return "无";
            }

            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < tags.Count; i++)
            {
                if (string.IsNullOrEmpty(tags[i]))
                {
                    continue;
                }

                if (sb.Length > 0)
                {
                    sb.Append(" / ");
                }
                sb.Append(tags[i]);
            }

            return sb.Length > 0 ? sb.ToString() : "无";
        }
    }
}
