using AiRougue.Core.V4.Data;
using AiRougue.Core.V4.Engine;
using AiRougue.Core.V4.OpenWorld;
using AiRougue.Runtime.V4.App;
using AiRougue.Runtime.V4.UI.Persona;
using UnityEngine;

namespace AiRougue.Runtime.V4.UI
{
    /// <summary>
    /// V4 交互弹窗 UI（大字号高对比版）：生态区商店、法则祭坛/夜 Boss 3 选 1 法则弹窗、胜负结算。
    /// </summary>
    public sealed class V4InteractModalUiController : MonoBehaviour
    {
        [SerializeField] private V4PlainsRunManager runManager;

        private V4RunMode selectedMode = V4RunMode.Full50Min;
        private string selectedWeaponId = "carrier_twin_daggers";
        private bool startMenuInitialized;
        private Vector2 startMenuScroll;

        private Texture2D darkBgTex;
        private Texture2D cardBgTex;
        private GUIStyle panelStyle;
        private GUIStyle cardStyle;
        private GUIStyle titleStyle;
        private GUIStyle bodyStyle;
        private GUIStyle buttonStyle;

        private void Awake()
        {
            if (runManager == null) runManager = GetComponent<V4PlainsRunManager>();
        }

        private void OnGUI()
        {
            if (PersonaUiRoot.IsActive) return;
            if (runManager == null) return;
            EnsureStyles();

            if (runManager.IsStartMenuOpen)
            {
                if (!startMenuInitialized)
                {
                    selectedMode = runManager.ConfiguredRunMode;
                    startMenuInitialized = true;
                }
                DrawStartMenu();
                return;
            }

            if (runManager.Session == null) return;

            V4OpenWorldSession session = runManager.Session;
            if (session.Phase == V4DayPhase.Victory || session.Phase == V4DayPhase.Defeat)
            {
                DrawEndScreen(session);
                return;
            }

            if (runManager.PendingLawOffer != null)
            {
                DrawLawOfferModal(runManager.PendingLawOffer);
                return;
            }

            if (runManager.ActiveShop != null)
            {
                DrawShopModal(session, runManager.ActiveShop);
            }
        }

        private void DrawStartMenu()
        {
            float w = Mathf.Min(780f, Screen.width - 20f);
            float h = Mathf.Min(540f, Screen.height - 20f);
            float x = (Screen.width - w) * 0.5f;
            float y = (Screen.height - h) * 0.5f;

            GUI.Box(new Rect(x, y, w, h), GUIContent.none, panelStyle);

            GUILayout.BeginArea(new Rect(x + 18f, y + 14f, w - 36f, h - 28f));
            startMenuScroll = GUILayout.BeginScrollView(startMenuScroll);

            GUILayout.Label("《AiRougue》V4 大平原生存 · 五类栏位造句肉鸽", titleStyle);
            if (!string.IsNullOrEmpty(runManager.LoadError))
            {
                GUILayout.Label("配置报错：" + runManager.LoadError, bodyStyle);
            }
            GUILayout.Label("把词条嵌入武器与核心技能造句，借绑定词组、清洗液解绑与自定义法则构筑核裂变流派！", bodyStyle);
            GUILayout.Space(10f);

            GUILayout.Label("1. 选择单局节奏模式：", titleStyle);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button((selectedMode == V4RunMode.Mvp15Min ? "▶ " : "") + "15 分钟速测 MVP（3区·2天）", buttonStyle, GUILayout.Height(44f)))
            {
                selectedMode = V4RunMode.Mvp15Min;
            }
            if (GUILayout.Button((selectedMode == V4RunMode.Full50Min ? "▶ " : "") + "50 分钟完整版（6区·3天）", buttonStyle, GUILayout.Height(44f)))
            {
                selectedMode = V4RunMode.Full50Min;
            }
            GUILayout.EndHorizontal();
            GUILayout.Space(10f);

            GUILayout.Label("2. 选择初始武器载体：", titleStyle);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button((selectedWeaponId == "carrier_twin_daggers" ? "▶ " : "") + "双生短刃\n(2扳机·高频近战)", buttonStyle, GUILayout.Height(64f)))
            {
                selectedWeaponId = "carrier_twin_daggers";
            }
            if (GUILayout.Button((selectedWeaponId == "carrier_starfall_bow" ? "▶ " : "") + "星陨长弓\n(2乘区·远程核爆)", buttonStyle, GUILayout.Height(64f)))
            {
                selectedWeaponId = "carrier_starfall_bow";
            }
            if (GUILayout.Button((selectedWeaponId == "carrier_abyss_staff" ? "▶ " : "") + "渊火法杖\n(顺序双效·自带法则槽)", buttonStyle, GUILayout.Height(64f)))
            {
                selectedWeaponId = "carrier_abyss_staff";
            }
            GUILayout.EndHorizontal();
            GUILayout.Space(14f);

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("开始大平原生存！", buttonStyle, GUILayout.Height(52f)))
            {
                runManager.StartNewRun(selectedMode, selectedWeaponId);
            }

            GUI.enabled = runManager.HasAutoCheckpoint();
            if (GUILayout.Button(runManager.HasAutoCheckpoint() ? "继续上次夜 Boss 局内存档" : "暂无夜 Boss 局内存档", buttonStyle, GUILayout.Height(52f)))
            {
                runManager.TryLoadAutoCheckpoint();
            }
            GUI.enabled = true;
            GUILayout.EndHorizontal();
            GUILayout.Space(10f);

            GUILayout.Label("快捷键：WASD 走位 | 左键攻击 | Q/Space 主动 | E 交互拾取 | Tab 工坊(暂停) | M 大地图(暂停)", bodyStyle);

            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }

        private void DrawShopModal(V4OpenWorldSession session, V4ActiveShopModal shop)
        {
            float w = 740f;
            float h = 590f;
            float x = (Screen.width - w) * 0.5f;
            float y = (Screen.height - h) * 0.5f;

            GUI.Box(new Rect(x, y, w, h), GUIContent.none, panelStyle);
            GUI.Label(new Rect(x + 18f, y + 14f, w - 150f, 30f),
                shop.RegionName + " 生态商店   |   金币：" + session.PlayerState.Gold, titleStyle);
            if (GUI.Button(new Rect(x + w - 122f, y + 10f, 106f, 34f), "离开 [Esc]", buttonStyle))
            {
                runManager.CloseShop();
                return;
            }

            V4RegionRuntimeState reg = session.RingPlanner.GetRegionState(shop.RegionId);
            int cleanserPrice = V4DropTableService.GetShopCleanserPrice(session.CurrentDay);
            int stock = reg != null ? reg.ShopCleanserStock : 0;

            float cy = y + 60f;
            GUI.Box(new Rect(x + 18f, cy, w - 36f, 74f), GUIContent.none, cardStyle);
            GUI.Label(new Rect(x + 28f, cy + 8f, w - 210f, 58f),
                "清洗液（占 1 背包格，可销毁绑定词组中任意 1 词并解绑其余词条）\n剩余库存：" + stock, bodyStyle);
            GUI.enabled = stock > 0 && session.PlayerState.Gold >= cleanserPrice;
            if (GUI.Button(new Rect(x + w - 168f, cy + 18f, 138f, 38f), "购买 (" + cleanserPrice + "金)", buttonStyle))
            {
                string msg;
                session.TryBuyShopCleanser(shop.RegionId, out msg);
                runManager.ShowToast(msg, 2.2f);
            }
            GUI.enabled = true;

            cy += 88f;
            GUI.Label(new Rect(x + 18f, cy, w - 36f, 26f), "本区特供单字词条：", titleStyle);
            cy += 34f;

            for (int i = 0; i < shop.Affixes.Count; i++)
            {
                V4AffixDef a = shop.Affixes[i];
                int price = 60 + (int)a.Rarity * 25;
                GUI.Box(new Rect(x + 18f, cy, w - 36f, 76f), GUIContent.none, cardStyle);
                GUI.Label(new Rect(x + 28f, cy + 8f, w - 210f, 60f),
                    "[" + a.Category + "] " + a.Name + " — " + a.Description, bodyStyle);
                GUI.enabled = session.PlayerState.Gold >= price;
                if (GUI.Button(new Rect(x + w - 168f, cy + 18f, 138f, 38f), "购买 (" + price + "金)", buttonStyle))
                {
                    V4BagEntry added;
                    if (session.Engine.Inventory.TryAddSingleAffix(a, shop.RegionName + "商店购买", out added))
                    {
                        session.PlayerState.Gold -= price;
                        shop.Affixes.RemoveAt(i);
                        runManager.ShowToast("已购入 " + a.Name, 2.0f);
                    }
                    else
                    {
                        runManager.ShowToast("背包已满(12/12)！请先拆解多余词条", 2.4f);
                    }
                    break;
                }
                GUI.enabled = true;
                cy += 86f;
            }

            // 载体图纸货架（支持获取全部 6 把武器与 6 个核心技能）
            if (shop.BlueprintOffer != null)
            {
                V4CarrierDef bp = shop.BlueprintOffer;
                GUI.Box(new Rect(x + 18f, cy, w - 36f, 80f), GUIContent.none, cardStyle);
                string typeTag = bp.CarrierType == V4CarrierType.Weapon ? "武器图纸" : "核心图纸";
                GUI.Label(new Rect(x + 28f, cy + 8f, w - 210f, 64f),
                    string.Format("★ [{0}] {1} ({2}T/{3}E/{4}M/{5}C/{6}L)\n{7}",
                        typeTag, bp.Name, bp.TriggerSlots, bp.EffectSlots, bp.MultiplierSlots, bp.CostSlots, bp.LawSlots, bp.Description),
                    bodyStyle);
                GUI.enabled = !shop.BlueprintSold && session.PlayerState.Gold >= shop.BlueprintPrice;
                if (GUI.Button(new Rect(x + w - 168f, cy + 20f, 138f, 38f),
                    shop.BlueprintSold ? "已换装" : "换装 (" + shop.BlueprintPrice + "金)", buttonStyle))
                {
                    runManager.TryBuyShopBlueprint();
                }
                GUI.enabled = true;
            }
        }

        private void DrawLawOfferModal(V4PendingLawOffer offer)
        {
            float w = Mathf.Min(1020f, Screen.width - 36f);
            float h = 440f;
            float x = (Screen.width - w) * 0.5f;
            float y = (Screen.height - h) * 0.5f;

            GUI.Box(new Rect(x, y, w, h), GUIContent.none, panelStyle);
            GUI.Label(new Rect(x + 20f, y + 14f, w - 160f, 32f), "★ " + offer.Title, titleStyle);
            if (GUI.Button(new Rect(x + w - 132f, y + 12f, 114f, 34f), "稍后/跳过", buttonStyle))
            {
                runManager.CloseLawOfferWithoutPicking();
                return;
            }

            float cardW = (w - 60f) / 3f;
            for (int i = 0; i < offer.Choices.Count; i++)
            {
                V4LawDef law = offer.Choices[i];
                float cx = x + 18f + i * (cardW + 12f);
                float cy = y + 60f;
                GUI.Box(new Rect(cx, cy, cardW, h - 82f), GUIContent.none, cardStyle);
                GUI.Label(new Rect(cx + 12f, cy + 12f, cardW - 24f, 30f), law.Name + " [" + law.Rarity + "]", titleStyle);
                GUI.Label(new Rect(cx + 12f, cy + 48f, cardW - 24f, 236f),
                    string.Format("改写目标：{0}\n改写内容：{1} → {2}\n优先级：{3}  复杂度：{4}\n绑定安全阀：{5}\n\n{6}",
                        law.PatchTarget, law.FromPattern, law.ToValue, law.Priority, law.ComplexityCost, law.HardCapId, law.Description),
                    bodyStyle);
                if (GUI.Button(new Rect(cx + 14f, cy + h - 134f, cardW - 28f, 40f), "收入背包", buttonStyle))
                {
                    runManager.PickLawChoice(law);
                    return;
                }
            }
        }

        private void DrawEndScreen(V4OpenWorldSession session)
        {
            float w = 580f;
            float h = 360f;
            float x = (Screen.width - w) * 0.5f;
            float y = (Screen.height - h) * 0.5f;

            GUI.Box(new Rect(x, y, w, h), GUIContent.none, panelStyle);
            bool win = session.Phase == V4DayPhase.Victory;
            GUI.Label(new Rect(x + 24f, y + 20f, w - 48f, 34f),
                win ? "★ 大平原生存通关！击败终局领主！" : "战败 — 倒在了大平原生存之旅中", titleStyle);

            int mins = Mathf.FloorToInt(session.TotalElapsedSeconds / 60f);
            int secs = Mathf.FloorToInt(session.TotalElapsedSeconds % 60f);
            GUI.Label(new Rect(x + 24f, y + 68f, w - 48f, 150f),
                string.Format("模式：{0}\n存活天数：Day {1}/{2}\n本局耗时：{3:00}:{4:00}\n角色等级：Lv.{5}\n总计击杀：{6}",
                    session.Mode, session.CurrentDay, session.MaxDays, mins, secs, session.Engine.Leveling.Level, session.TotalKills),
                bodyStyle);

            if (GUI.Button(new Rect(x + 24f, y + 240f, 256f, 46f), "重开：15分钟 3区 MVP", buttonStyle))
            {
                runManager.StartNewRun(V4RunMode.Mvp15Min);
            }

            if (GUI.Button(new Rect(x + 298f, y + 240f, 256f, 46f), "重开：50分钟 6区完整版", buttonStyle))
            {
                runManager.StartNewRun(V4RunMode.Full50Min);
            }
        }

        private void EnsureStyles()
        {
            if (panelStyle != null) return;
            darkBgTex = new Texture2D(1, 1);
            darkBgTex.SetPixel(0, 0, new Color(0.06f, 0.08f, 0.12f, 0.95f));
            darkBgTex.Apply();

            cardBgTex = new Texture2D(1, 1);
            cardBgTex.SetPixel(0, 0, new Color(0.11f, 0.14f, 0.20f, 0.94f));
            cardBgTex.Apply();

            panelStyle = new GUIStyle(GUI.skin.box);
            panelStyle.normal.background = darkBgTex;
            cardStyle = new GUIStyle(GUI.skin.box);
            cardStyle.normal.background = cardBgTex;

            titleStyle = new GUIStyle(GUI.skin.label) { fontSize = 19, fontStyle = FontStyle.Bold };
            titleStyle.normal.textColor = new Color(0.98f, 0.94f, 0.82f);

            bodyStyle = new GUIStyle(GUI.skin.label) { fontSize = 15, wordWrap = true };
            bodyStyle.normal.textColor = Color.white;

            buttonStyle = new GUIStyle(GUI.skin.button) { fontSize = 15, fontStyle = FontStyle.Bold };
        }
    }
}
