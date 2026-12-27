using System.Collections.Generic;
using AiRougue.Core.Combat;
using AiRougue.Core.V4.Data;
using AiRougue.Core.V4.OpenWorld;
using AiRougue.Runtime.V4.App;
using UnityEngine;

namespace AiRougue.Runtime.V4.UI
{
    /// <summary>
    /// 《未竟之页》手绘纸墨六境图志（按 M 打开并自动暂停昼夜倒计时）：
    /// 暖宣纸卷轴底 + 中央起笔台地标 + 六境邻接路径 + 六色元素祭坛印记 + 墨雀灯书车 + 纸白墨边蚀环褪稿。
    /// </summary>
    public sealed class V4WorldMapUiController : MonoBehaviour
    {
        [SerializeField] private V4PlainsRunManager runManager;

        private Texture2D paperBgTex;
        private Texture2D mapInnerTex;
        private Texture2D btnBgTex;
        private GUIStyle panelStyle;
        private GUIStyle innerStyle;
        private GUIStyle titleStyle;
        private GUIStyle regionStyle;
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
            float w = Mathf.Min(1020f, Screen.width - 40f);
            float h = Mathf.Min(720f, Screen.height - 40f);
            float x = (Screen.width - w) * 0.5f;
            float y = (Screen.height - h) * 0.5f;

            // 外框墨边 + 暖宣纸底
            DrawSolidRect(new Rect(x - 4f, y - 4f, w + 8f, h + 8f), new Color(0.12f, 0.14f, 0.22f, 0.96f));
            GUI.Box(new Rect(x, y, w, h), GUIContent.none, panelStyle);
            DrawBorder(new Rect(x + 6f, y + 6f, w - 12f, h - 12f), 2f, new Color(0.78f, 0.58f, 0.22f, 0.75f));

            GUI.Label(new Rect(x + 22f, y + 14f, w - 180f, 32f),
                "《未竟之页》六境图志  |  彩境:仍在书写  ·  朱框:删线预警  ·  白页:已褪稿(蚀环)", titleStyle);

            if (GUI.Button(new Rect(x + w - 134f, y + 12f, 114f, 34f), "合上图志 [M]", buttonStyle))
            {
                runManager.ToggleWorldMap();
                return;
            }

            Rect mapRect = new Rect(x + 22f, y + 56f, w - 44f, h - 114f);
            GUI.Box(mapRect, GUIContent.none, innerStyle);
            DrawBorder(mapRect, 2f, new Color(0.20f, 0.22f, 0.30f, 0.65f));

            IReadOnlyList<V4RegionRuntimeState> regions = session.RingPlanner.Regions;

            // 1. 先绘制六境之间的墨线通路与中央起笔台连线
            Vector2 originPx = WorldToMapPixel(new Vec3(0f, 0f, 0f), mapRect);
            for (int i = 0; i < regions.Count; i++)
            {
                V4RegionDef def = regions[i].Def;
                Vector2 a = WorldToMapPixel(new Vec3(def.CenterX, 0f, def.CenterZ), mapRect);
                DrawLine(originPx, a, 2f, new Color(0.55f, 0.45f, 0.30f, 0.32f));
                for (int n = 0; n < def.Neighbors.Count; n++)
                {
                    V4RegionRuntimeState nb = session.RingPlanner.GetRegionState(def.Neighbors[n]);
                    if (nb == null || string.CompareOrdinal(def.Id, nb.Def.Id) >= 0) continue;
                    Vector2 b = WorldToMapPixel(new Vec3(nb.Def.CenterX, 0f, nb.Def.CenterZ), mapRect);
                    bool anyDead = regions[i].IsEliminated || nb.IsEliminated;
                    DrawLine(a, b, 3f, anyDead ? new Color(0.65f, 0.65f, 0.66f, 0.35f) : new Color(0.24f, 0.26f, 0.34f, 0.48f));
                }
            }

            // 2. 绘制六境纸页板块（安全区显各境本色，预警加朱砂边框，淘汰褪为纸白+墨黑边！）
            for (int i = 0; i < regions.Count; i++)
            {
                V4RegionRuntimeState r = regions[i];
                Vector2 centerPx = WorldToMapPixel(new Vec3(r.Def.CenterX, 0f, r.Def.CenterZ), mapRect);
                float bw = Mathf.Clamp(mapRect.width * 0.21f, 130f, 204f);
                float bh = Mathf.Clamp(mapRect.height * 0.24f, 96f, 154f);
                Rect box = new Rect(centerPx.x - bw * 0.5f, centerPx.y - bh * 0.5f, bw, bh);

                Color fill;
                Color borderCol;
                string status;
                if (r.IsEliminated)
                {
                    fill = new Color(0.95f, 0.94f, 0.91f, 0.92f); // 蚀环褪成空白稿纸
                    borderCol = new Color(0.10f, 0.10f, 0.14f, 0.95f); // 墨黑波边
                    status = "[已褪稿 · 蚀环]";
                }
                else if (r.IsWarnedForNextShrink && r.ShrinkProgress > 0.001f)
                {
                    fill = GetBiomeMapTint(r.Def.BiomeElement);
                    borderCol = new Color(0.86f, 0.14f, 0.16f, 1f);
                    status = "[⚠ 蚀环由外向内 " + Mathf.RoundToInt(r.ShrinkProgress * 100f) + "%]";
                }
                else if (r.IsWarnedForNextShrink)
                {
                    fill = Color.Lerp(GetBiomeMapTint(r.Def.BiomeElement), new Color(0.96f, 0.44f, 0.24f, 0.85f), 0.36f);
                    borderCol = new Color(0.86f, 0.14f, 0.16f, 1f); // 朱笔删线预警
                    status = "[⚠ 朱笔删线预警!]";
                }
                else
                {
                    fill = GetBiomeMapTint(r.Def.BiomeElement);
                    borderCol = new Color(0.20f, 0.22f, 0.30f, 0.78f);
                    status = "[安全境]";
                }

                DrawSolidRect(box, fill);

                // 正在渐进缩圈时，在大地图上直观绘制由外围向中心推进的纸白蚀环与墨黑前沿线！
                if (!r.IsEliminated && r.IsWarnedForNextShrink && r.ShrinkProgress > 0.001f)
                {
                    float p = Mathf.Clamp01(r.ShrinkProgress);
                    float padX = bw * 0.5f * p;
                    float padY = bh * 0.5f * p;
                    Color bleachCol = new Color(0.96f, 0.95f, 0.92f, 0.88f);
                    DrawSolidRect(new Rect(box.x, box.y, bw, padY), bleachCol);
                    DrawSolidRect(new Rect(box.x, box.yMax - padY, bw, padY), bleachCol);
                    DrawSolidRect(new Rect(box.x, box.y + padY, padX, Mathf.Max(0f, bh - padY * 2f)), bleachCol);
                    DrawSolidRect(new Rect(box.xMax - padX, box.y + padY, padX, Mathf.Max(0f, bh - padY * 2f)), bleachCol);
                    Rect innerSafe = new Rect(box.x + padX, box.y + padY, Mathf.Max(2f, bw - padX * 2f), Mathf.Max(2f, bh - padY * 2f));
                    DrawBorder(innerSafe, 2.5f, new Color(0.10f, 0.10f, 0.14f, 0.95f));
                }

                DrawBorder(box, r.IsWarnedForNextShrink || r.IsEliminated ? 3f : 2f, borderCol);

                GUI.Label(new Rect(box.x + 10f, box.y + 8f, box.width - 20f, 48f),
                    r.Def.Name + " · " + FormatElementCn(r.Def.BiomeElement) + "\n" + status, regionStyle);
            }

            // 3. 中央地标：起笔台（石笔与悬金墨）
            DrawSolidRect(new Rect(originPx.x - 42f, originPx.y - 18f, 84f, 36f), new Color(0.98f, 0.94f, 0.82f, 0.95f));
            DrawBorder(new Rect(originPx.x - 42f, originPx.y - 18f, 84f, 36f), 2f, new Color(0.82f, 0.60f, 0.14f, 1f));
            GUI.Label(new Rect(originPx.x - 38f, originPx.y - 14f, 76f, 28f), "✦ 起笔台", regionStyle);

            // 4. 标点：墨雀灯书车 / 六色元素祭坛 / 精英活字旗
            IReadOnlyList<V4PointOfInterest> pois = session.Pois;
            for (int i = 0; i < pois.Count; i++)
            {
                V4PointOfInterest poi = pois[i];
                Vector2 pt = WorldToMapPixel(poi.Position, mapRect);
                Color markerCol;
                string mark;
                if (poi.Kind == V4PoiKind.Shop)
                {
                    markerCol = poi.RemainingCleanserStock > 0
                        ? new Color(0.95f, 0.72f, 0.18f, 1f)
                        : new Color(0.50f, 0.50f, 0.52f, 1f);
                    mark = "灯·书车(" + poi.RemainingCleanserStock + ")";
                }
                else if (poi.Kind == V4PoiKind.LawAltar)
                {
                    V4RegionRuntimeState reg = session.RingPlanner.GetRegionState(poi.RegionId);
                    V4Element el = reg != null ? reg.Def.BiomeElement : V4Element.Fire;
                    markerCol = poi.IsCompleted ? new Color(0.55f, 0.55f, 0.58f, 1f) : GetElementMarkerColor(el);
                    mark = poi.IsCompleted ? (FormatElementCn(el) + "坛✓") : (FormatElementCn(el) + "之祭坛");
                }
                else
                {
                    markerCol = new Color(0.84f, 0.16f, 0.22f, 1f);
                    mark = "旗·精英";
                }

                DrawSolidRect(new Rect(pt.x - 7f, pt.y - 7f, 14f, 14f), markerCol);
                DrawBorder(new Rect(pt.x - 7f, pt.y - 7f, 14f, 14f), 1.5f, new Color(0.10f, 0.10f, 0.14f, 0.95f));
                GUI.Label(new Rect(pt.x + 10f, pt.y - 11f, 108f, 24f), mark, smallStyle);
            }

            // 5. 勇者余白位置（珊瑚红围巾标识）
            Vector2 playerPx = WorldToMapPixel(session.PlayerState.Position, mapRect);
            DrawSolidRect(new Rect(playerPx.x - 9f, playerPx.y - 9f, 18f, 18f), new Color(0.94f, 0.26f, 0.24f, 1f));
            DrawBorder(new Rect(playerPx.x - 9f, playerPx.y - 9f, 18f, 18f), 2f, Color.white);
            GUI.Label(new Rect(playerPx.x + 12f, playerPx.y - 12f, 76f, 26f), "余白", titleStyle);

            GUI.Label(new Rect(x + 22f, y + h - 46f, w - 44f, 34f),
                "图例：✦起笔台=中央原稿石笔 | 灯·书车(N)=浣字露余量 | 六色元素祭坛=律印+古词 | 旗·精英=缚句 | 珊瑚红点=勇者余白",
                smallStyle);
        }

        private static Vector2 WorldToMapPixel(Vec3 worldPos, Rect mapRect)
        {
            const float worldHalfExtent = 165f;
            float nx = Mathf.InverseLerp(-worldHalfExtent, worldHalfExtent, worldPos.X);
            float nz = Mathf.InverseLerp(worldHalfExtent, -worldHalfExtent, worldPos.Z);
            return new Vector2(mapRect.x + nx * mapRect.width, mapRect.y + nz * mapRect.height);
        }

        private static void DrawSolidRect(Rect r, Color col)
        {
            Color prev = GUI.color;
            GUI.color = col;
            GUI.DrawTexture(r, Texture2D.whiteTexture);
            GUI.color = prev;
        }

        private static void DrawBorder(Rect r, float t, Color col)
        {
            DrawSolidRect(new Rect(r.x, r.y, r.width, t), col);
            DrawSolidRect(new Rect(r.x, r.yMax - t, r.width, t), col);
            DrawSolidRect(new Rect(r.x, r.y, t, r.height), col);
            DrawSolidRect(new Rect(r.xMax - t, r.y, t, r.height), col);
        }

        private static void DrawLine(Vector2 a, Vector2 b, float width, Color col)
        {
            Vector2 delta = b - a;
            float len = delta.magnitude;
            if (len < 1f) return;
            float angle = Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg;
            Matrix4x4 prevMat = GUI.matrix;
            GUIUtility.RotateAroundPivot(angle, a);
            DrawSolidRect(new Rect(a.x, a.y - width * 0.5f, len, width), col);
            GUI.matrix = prevMat;
        }

        private static Color GetBiomeMapTint(V4Element el)
        {
            switch (el)
            {
                case V4Element.Earth: return new Color(0.84f, 0.78f, 0.66f, 0.86f);     // 骨白赭石
                case V4Element.Poison: return new Color(0.54f, 0.80f, 0.70f, 0.86f);    // 孔雀绿雾
                case V4Element.Wind: return new Color(0.68f, 0.86f, 0.94f, 0.86f);      // 晴空麦金
                case V4Element.Lightning: return new Color(0.58f, 0.82f, 0.62f, 0.86f); // 翡翠苔林
                case V4Element.Fire: return new Color(0.86f, 0.56f, 0.44f, 0.86f);      // 赭红熔金
                case V4Element.Ice: return new Color(0.72f, 0.86f, 0.96f, 0.86f);       // 冰蓝雪白
                default: return new Color(0.86f, 0.84f, 0.78f, 0.86f);
            }
        }

        private static Color GetElementMarkerColor(V4Element el)
        {
            switch (el)
            {
                case V4Element.Earth: return new Color(0.82f, 0.64f, 0.24f, 1f);
                case V4Element.Poison: return new Color(0.42f, 0.84f, 0.30f, 1f);
                case V4Element.Wind: return new Color(0.32f, 0.88f, 0.76f, 1f);
                case V4Element.Lightning: return new Color(0.68f, 0.48f, 0.98f, 1f);
                case V4Element.Fire: return new Color(0.98f, 0.52f, 0.16f, 1f);
                case V4Element.Ice: return new Color(0.36f, 0.78f, 0.98f, 1f);
                default: return Color.yellow;
            }
        }

        private static string FormatElementCn(V4Element el)
        {
            switch (el)
            {
                case V4Element.Earth: return "土";
                case V4Element.Poison: return "毒";
                case V4Element.Wind: return "风";
                case V4Element.Lightning: return "雷";
                case V4Element.Fire: return "火";
                case V4Element.Ice: return "冰";
                default: return "原";
            }
        }

        private void EnsureStyles()
        {
            if (panelStyle != null) return;
            paperBgTex = MakeTex(new Color(0.95f, 0.92f, 0.85f, 0.97f));
            mapInnerTex = MakeTex(new Color(0.91f, 0.88f, 0.80f, 0.96f));
            btnBgTex = MakeTex(new Color(0.16f, 0.18f, 0.28f, 0.96f));

            panelStyle = new GUIStyle(GUI.skin.box);
            panelStyle.normal.background = paperBgTex;

            innerStyle = new GUIStyle(GUI.skin.box);
            innerStyle.normal.background = mapInnerTex;

            titleStyle = new GUIStyle(GUI.skin.label) { fontSize = 18, fontStyle = FontStyle.Bold };
            titleStyle.normal.textColor = new Color(0.12f, 0.13f, 0.18f, 1f);

            regionStyle = new GUIStyle(GUI.skin.label) { fontSize = 14, fontStyle = FontStyle.Bold, wordWrap = true };
            regionStyle.normal.textColor = new Color(0.12f, 0.13f, 0.18f, 1f);

            smallStyle = new GUIStyle(GUI.skin.label) { fontSize = 13, fontStyle = FontStyle.Bold, wordWrap = true };
            smallStyle.normal.textColor = new Color(0.16f, 0.16f, 0.20f, 1f);

            buttonStyle = new GUIStyle(GUI.skin.button) { fontSize = 14, fontStyle = FontStyle.Bold };
            buttonStyle.normal.background = btnBgTex;
            buttonStyle.normal.textColor = new Color(0.98f, 0.95f, 0.88f, 1f);
        }

        private void OnDestroy()
        {
            if (paperBgTex != null) { Destroy(paperBgTex); paperBgTex = null; }
            if (mapInnerTex != null) { Destroy(mapInnerTex); mapInnerTex = null; }
            if (btnBgTex != null) { Destroy(btnBgTex); btnBgTex = null; }
        }

        private static Texture2D MakeTex(Color c)
        {
            Texture2D t = new Texture2D(1, 1);
            t.SetPixel(0, 0, c);
            t.Apply();
            return t;
        }
    }
}
