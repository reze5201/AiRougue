using System.Collections.Generic;
using AiRougue.Core.Combat;
using AiRougue.Core.V4.OpenWorld;
using AiRougue.Runtime.V4.App;
using UnityEngine;

namespace AiRougue.Runtime.V4.UI
{
    /// <summary>
    /// V4 大平原战略大地图 UI（大字号高对比版，按 M 打开并自动暂停昼夜倒计时）。
    /// </summary>
    public sealed class V4WorldMapUiController : MonoBehaviour
    {
        [SerializeField] private V4PlainsRunManager runManager;

        private Texture2D darkBgTex;
        private GUIStyle panelStyle;
        private GUIStyle titleStyle;
        private GUIStyle smallStyle;
        private GUIStyle buttonStyle;

        private void Awake()
        {
            if (runManager == null) runManager = GetComponent<V4PlainsRunManager>();
        }

        private void OnGUI()
        {
            if (runManager == null || !runManager.IsWorldMapOpen || runManager.Session == null)
            {
                return;
            }

            EnsureStyles();
            V4OpenWorldSession session = runManager.Session;
            float w = Mathf.Min(920f, Screen.width - 40f);
            float h = Mathf.Min(680f, Screen.height - 40f);
            float x = (Screen.width - w) * 0.5f;
            float y = (Screen.height - h) * 0.5f;

            GUI.Box(new Rect(x, y, w, h), GUIContent.none, panelStyle);
            GUI.Label(new Rect(x + 18f, y + 12f, w - 160f, 30f),
                "大平原战略地图（绿:安全区 | 橙:缩圈预警 | 紫:剧毒淘汰）", titleStyle);
            if (GUI.Button(new Rect(x + w - 126f, y + 10f, 110f, 34f), "关闭 [M]", buttonStyle))
            {
                runManager.ToggleWorldMap();
                return;
            }

            Rect mapRect = new Rect(x + 20f, y + 54f, w - 40f, h - 112f);
            GUI.Box(mapRect, GUIContent.none, panelStyle);

            IReadOnlyList<V4RegionRuntimeState> regions = session.RingPlanner.Regions;
            for (int i = 0; i < regions.Count; i++)
            {
                V4RegionRuntimeState r = regions[i];
                Vector2 centerPx = WorldToMapPixel(new Vec3(r.Def.CenterX, 0f, r.Def.CenterZ), mapRect);
                float size = 186f;
                Rect box = new Rect(centerPx.x - size * 0.5f, centerPx.y - size * 0.42f, size, size * 0.84f);

                Color prev = GUI.color;
                if (r.IsEliminated) GUI.color = new Color(0.55f, 0.14f, 0.80f, 0.72f);
                else if (r.IsWarnedForNextShrink) GUI.color = new Color(0.95f, 0.48f, 0.12f, 0.72f);
                else GUI.color = new Color(0.18f, 0.58f, 0.34f, 0.65f);
                GUI.DrawTexture(box, Texture2D.whiteTexture);
                GUI.color = prev;

                string status = r.IsEliminated ? "[剧毒淘汰]" : (r.IsWarnedForNextShrink ? "[缩圈预警!]" : "[安全区]");
                GUI.Label(new Rect(box.x + 8f, box.y + 6f, box.width - 16f, 52f),
                    r.Def.Name + " [" + r.Def.BiomeElement + "]\n" + status, smallStyle);
            }

            IReadOnlyList<V4PointOfInterest> pois = session.Pois;
            for (int i = 0; i < pois.Count; i++)
            {
                V4PointOfInterest poi = pois[i];
                Vector2 pt = WorldToMapPixel(poi.Position, mapRect);
                Color prev = GUI.color;
                string mark;
                if (poi.Kind == V4PoiKind.Shop)
                {
                    GUI.color = new Color(0.25f, 0.95f, 0.55f);
                    mark = "商(" + poi.RemainingCleanserStock + ")";
                }
                else if (poi.Kind == V4PoiKind.LawAltar)
                {
                    GUI.color = poi.IsCompleted ? Color.gray : new Color(1f, 0.84f, 0.22f);
                    mark = poi.IsCompleted ? "坛✓" : "法则坛";
                }
                else
                {
                    GUI.color = new Color(1f, 0.32f, 0.28f);
                    mark = "精英";
                }

                GUI.DrawTexture(new Rect(pt.x - 6f, pt.y - 6f, 12f, 12f), Texture2D.whiteTexture);
                GUI.color = prev;
                GUI.Label(new Rect(pt.x + 8f, pt.y - 11f, 92f, 24f), mark, smallStyle);
            }

            Vector2 playerPx = WorldToMapPixel(session.PlayerState.Position, mapRect);
            Color prevP = GUI.color;
            GUI.color = new Color(0.35f, 0.92f, 1f);
            GUI.DrawTexture(new Rect(playerPx.x - 7f, playerPx.y - 7f, 14f, 14f), Texture2D.whiteTexture);
            GUI.color = prevP;
            GUI.Label(new Rect(playerPx.x + 10f, playerPx.y - 12f, 48f, 26f), "你", titleStyle);

            GUI.Label(new Rect(x + 20f, y + h - 48f, w - 40f, 36f),
                "图例：商(N)=商店及清洗液余量 | 法则坛=3选1自定义法则 | 精英=必掉区域绑定词组 | 蓝点=你的位置",
                smallStyle);
        }

        private static Vector2 WorldToMapPixel(Vec3 worldPos, Rect mapRect)
        {
            const float worldHalfExtent = 165f;
            float nx = Mathf.InverseLerp(-worldHalfExtent, worldHalfExtent, worldPos.X);
            float nz = Mathf.InverseLerp(worldHalfExtent, -worldHalfExtent, worldPos.Z);
            return new Vector2(mapRect.x + nx * mapRect.width, mapRect.y + nz * mapRect.height);
        }

        private void EnsureStyles()
        {
            if (panelStyle != null) return;
            darkBgTex = new Texture2D(1, 1);
            darkBgTex.SetPixel(0, 0, new Color(0.06f, 0.08f, 0.12f, 0.94f));
            darkBgTex.Apply();

            panelStyle = new GUIStyle(GUI.skin.box);
            panelStyle.normal.background = darkBgTex;
            titleStyle = new GUIStyle(GUI.skin.label) { fontSize = 18, fontStyle = FontStyle.Bold };
            titleStyle.normal.textColor = new Color(0.98f, 0.95f, 0.85f);
            smallStyle = new GUIStyle(GUI.skin.label) { fontSize = 15, fontStyle = FontStyle.Bold, wordWrap = true };
            smallStyle.normal.textColor = Color.white;
            buttonStyle = new GUIStyle(GUI.skin.button) { fontSize = 15, fontStyle = FontStyle.Bold };
        }
    }
}
