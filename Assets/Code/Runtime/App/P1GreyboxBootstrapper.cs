using System.Collections.Generic;
using System.IO;
using System.Text;
using AiRougue.Core.Buff.Assembly;
using AiRougue.Core.Buff.Element;
using AiRougue.Core.Buff.Engine;
using AiRougue.Core.Buff.Pool;
using AiRougue.Core.Data;
using AiRougue.Core.Stats;
using AiRougue.Runtime.Assets;
using AiRougue.Runtime.CameraRig;
using AiRougue.Runtime.Combat.Bridge;
using AiRougue.Runtime.Combat.Player;
using AiRougue.Runtime.Combat.Projectile;
using AiRougue.Runtime.Dungeon;
using UnityEngine;

namespace AiRougue.Runtime.App
{
    /// <summary>
    /// P1/P2 灰盒战斗原型启动器：加载 JSON 配置、接线 BuffEngine、支持按 B 实时三选一抽 Buff 与爆炸占位特效。
    /// </summary>
    public class P1GreyboxBootstrapper : MonoBehaviour
    {
        [SerializeField] private CombatBridge combatBridge;
        [SerializeField] private ProjectilePool projectilePool;
        [SerializeField] private PlayerController player;
        [SerializeField] private TopDownCameraFollow cameraFollow;
        [SerializeField] private TestRoomController testRoom;
        [SerializeField] private AssetCatalog assetCatalog;
        [SerializeField] private string startCharacterId = "char_melee";
        [SerializeField] private bool showDebugHud = true;

        private GameConfigDatabase configDb;
        private BuffEngine buffEngine;
        private PoolDrawResult activeDraw;
        private ElementType pendingElementChoice = ElementType.Fire;
        private RoomState lastRoomState = RoomState.Idle;
        private string loadError;

        private GUIStyle boxStyle;
        private GUIStyle labelStyle;
        private GUIStyle buttonStyle;

        private void Start()
        {
            ResolveReferences();

            string configDir = Path.Combine(Application.streamingAssetsPath, "Config");
            try
            {
                configDb = ConfigLoader.LoadFromDirectory(configDir);
            }
            catch (System.Exception ex)
            {
                loadError = "配置加载失败: " + ex.Message;
                Debug.LogError(loadError);
                return;
            }

            if (combatBridge != null)
            {
                combatBridge.OnAoeExplosionVisual += SpawnExplosionVisual;
            }

            if (player != null)
            {
                player.OnCharacterSwitched += HandleCharacterSwitched;
                player.Initialize(combatBridge, projectilePool, configDb, assetCatalog, cameraFollow, startCharacterId);
            }
        }

        private void OnDestroy()
        {
            Time.timeScale = 1f;
            if (combatBridge != null)
            {
                combatBridge.OnAoeExplosionVisual -= SpawnExplosionVisual;
            }

            if (player != null)
            {
                player.OnCharacterSwitched -= HandleCharacterSwitched;
            }
        }

        private void Update()
        {
            if (buffEngine == null)
            {
                return;
            }

            if (Input.GetKeyDown(KeyCode.B) && activeDraw == null)
            {
                OpenThreeChoiceDraw();
            }

            if (testRoom != null)
            {
                if (lastRoomState == RoomState.InCombat && testRoom.State == RoomState.Cleared && activeDraw == null)
                {
                    OpenThreeChoiceDraw();
                }

                lastRoomState = testRoom.State;
            }
        }

        private void HandleCharacterSwitched(CharacterDef newChar)
        {
            if (configDb == null || newChar == null)
            {
                return;
            }

            int seed = System.Environment.TickCount;
            buffEngine = new BuffEngine(configDb, newChar, combatBridge, seed);
            if (combatBridge != null)
            {
                combatBridge.SetBuffEngine(buffEngine);
            }

            if (player != null)
            {
                player.SetBuffEngine(buffEngine);
            }

            CloseDraw();
        }

        private void OpenThreeChoiceDraw()
        {
            if (buffEngine == null)
            {
                return;
            }

            activeDraw = buffEngine.DrawThreeChoices();
            if (activeDraw != null && activeDraw.Choices.Count > 0)
            {
                Time.timeScale = 0f;
            }
            else
            {
                activeDraw = null;
            }
        }

        private void CloseDraw()
        {
            activeDraw = null;
            Time.timeScale = 1f;
        }

        private void SpawnExplosionVisual(Vector3 position, float radius, float damage)
        {
            GameObject vfx = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            vfx.name = "AoeExplosionVfx";
            Collider col = vfx.GetComponent<Collider>();
            if (col != null)
            {
                Destroy(col);
            }

            vfx.transform.position = new Vector3(position.x, 0.35f, position.z);
            float diameter = Mathf.Max(0.6f, radius * 2f);
            vfx.transform.localScale = new Vector3(diameter, 0.18f, diameter);

            Renderer r = vfx.GetComponent<Renderer>();
            if (r != null)
            {
                r.material.color = new Color(1f, 0.55f, 0.12f, 0.85f);
            }

            Destroy(vfx, 0.18f);
        }

        private void ResolveReferences()
        {
            if (combatBridge == null) combatBridge = FindObjectOfType<CombatBridge>();
            if (projectilePool == null) projectilePool = FindObjectOfType<ProjectilePool>();
            if (player == null) player = FindObjectOfType<PlayerController>();
            if (cameraFollow == null) cameraFollow = FindObjectOfType<TopDownCameraFollow>();
            if (testRoom == null) testRoom = FindObjectOfType<TestRoomController>();
        }

        private void OnGUI()
        {
            if (!showDebugHud)
            {
                return;
            }

            EnsureStyles();
            DrawMainHud();

            if (activeDraw != null)
            {
                DrawThreeChoiceModal();
            }
        }

        private void DrawMainHud()
        {
            GUILayout.BeginArea(new Rect(14f, 14f, 390f, 265f), boxStyle);
            if (!string.IsNullOrEmpty(loadError))
            {
                GUILayout.Label(loadError, labelStyle);
                GUILayout.EndArea();
                return;
            }

            string className = player != null && player.CurrentCharacter != null
                ? player.CurrentCharacter.Name + " (" + player.CurrentCharacter.Id + ")"
                : "未初始化";

            float hp = player != null ? player.CurrentHp : 0f;
            float maxHp = player != null ? player.MaxHp : 0f;
            float shield = player != null ? player.CurrentShield : 0f;

            GUILayout.Label("职业: " + className, labelStyle);
            GUILayout.Label(string.Format("生命: {0:0}/{1:0}   护盾: {2:0}", hp, maxHp, shield), labelStyle);

            if (buffEngine != null)
            {
                GUILayout.Label(
                    string.Format("攻击: {0:0.0}  攻速: {1:0.00}  暴击: {2:0}%",
                        buffEngine.Stats.GetFinal(StatType.AttackDamage),
                        buffEngine.Stats.GetFinal(StatType.AttackSpeed),
                        buffEngine.Stats.GetFinal(StatType.CritChance) * 100f),
                    labelStyle);

                GUILayout.Label("元素链: " + FormatElementChain(), labelStyle);
                GUILayout.Label("已生效组合(" + buffEngine.Assembly.Combos.Count + "): " + FormatCombos(), labelStyle);
            }

            if (testRoom != null)
            {
                GUILayout.Label(
                    string.Format("房间状态: {0}   剩余敌人: {1}/{2}", testRoom.State, testRoom.RemainingEnemies, testRoom.TotalSpawned),
                    labelStyle);
            }

            if (player != null && !player.IsAlive)
            {
                GUILayout.Label("已阵亡 - 按 1 / 2 / 3 切换职业并满血重生", labelStyle);
            }
            else
            {
                GUILayout.Label("操作: WASD 移动 | 鼠标瞄准 | 左键攻击", labelStyle);
                GUILayout.Label("热键: [1/2/3]换职业  [B]抽 Buff 三选一  [R]重置房间", labelStyle);
            }

            GUILayout.EndArea();
        }

        private void DrawThreeChoiceModal()
        {
            float width = 560f;
            float height = 310f;
            Rect rect = new Rect((Screen.width - width) * 0.5f, (Screen.height - height) * 0.5f, width, height);

            GUILayout.BeginArea(rect, boxStyle);
            GUILayout.Label(
                string.Format("第 {0} 次三选一  [来源池: {1}]", activeDraw.DrawIndex, activeDraw.SelectedPool),
                labelStyle);

            for (int i = 0; i < activeDraw.Choices.Count; i++)
            {
                ItemDef item = activeDraw.Choices[i];
                string btnText = string.Format("[{0}] {1} ({2}) - {3}", item.Rarity, item.Name, item.Id, item.Description);
                if (GUILayout.Button(btnText, buttonStyle, GUILayout.Height(52f)))
                {
                    ItemAcquireOptions opts = new ItemAcquireOptions
                    {
                        ChosenElement = pendingElementChoice
                    };
                    if (item.Id == "E_apply_state")
                    {
                        pendingElementChoice = (ElementType)(((int)pendingElementChoice + 1) % 8);
                    }

                    buffEngine.AcquireItem(item, opts);
                    if (player != null)
                    {
                        player.SyncMaxHpFromStats(false);
                    }

                    CloseDraw();
                    break;
                }
            }

            GUILayout.Space(8f);
            if (GUILayout.Button("跳过本次奖励", buttonStyle, GUILayout.Height(34f)))
            {
                CloseDraw();
            }

            GUILayout.EndArea();
        }

        private string FormatElementChain()
        {
            IReadOnlyList<ElementType> chain = buffEngine.ElementChain.Chain;
            if (chain.Count == 0)
            {
                return "无";
            }

            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < chain.Count; i++)
            {
                if (i > 0) sb.Append(" -> ");
                sb.Append(ElementTypeUtil.ToTag(chain[i]));
            }

            return sb.ToString();
        }

        private string FormatCombos()
        {
            IReadOnlyList<ComboInstance> combos = buffEngine.Assembly.Combos;
            if (combos.Count == 0)
            {
                return "无";
            }

            StringBuilder sb = new StringBuilder();
            int show = Mathf.Min(3, combos.Count);
            for (int i = 0; i < show; i++)
            {
                if (i > 0) sb.Append("; ");
                ComboInstance c = combos[i];
                sb.Append(c.Trigger.DefId).Append("+").Append(c.Effect.Def.Id);
                if (c.Modifiers.Count > 0)
                {
                    sb.Append("(").Append(c.Modifiers.Count).Append("M)");
                }
            }

            if (combos.Count > show)
            {
                sb.Append(" ...");
            }

            return sb.ToString();
        }

        private void EnsureStyles()
        {
            if (boxStyle != null && labelStyle != null && buttonStyle != null)
            {
                return;
            }

            boxStyle = new GUIStyle(GUI.skin.box);
            boxStyle.padding = new RectOffset(12, 12, 10, 10);

            labelStyle = new GUIStyle(GUI.skin.label);
            labelStyle.fontSize = 14;
            labelStyle.wordWrap = true;
            labelStyle.normal.textColor = Color.white;

            buttonStyle = new GUIStyle(GUI.skin.button);
            buttonStyle.fontSize = 13;
            buttonStyle.wordWrap = true;
            buttonStyle.alignment = TextAnchor.MiddleLeft;
        }
    }
}
