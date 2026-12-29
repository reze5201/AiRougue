using System.Collections.Generic;
using AiRougue.Core.Combat;
using AiRougue.Core.V4.Data;
using AiRougue.Core.V4.OpenWorld;
using AiRougue.Runtime.V4.App;
using UnityEngine;

namespace AiRougue.Runtime.V4.UI
{
    /// <summary>
    /// 《未竟之页》手绘纸墨圆形六境图志（按 M 打开并自动暂停昼夜倒计时）：
    /// 严格参照原版 renderWorldMap：圆形六大扇区 + 中央起笔台 + 实时由外向内纸白渐变褪稿与朱红前沿弧 +
    /// 墨雀灯书车圆点 + 精英红方旗 + 六色元素祭坛标点 + 珊瑚红勇者余白圆点。
    /// </summary>
    public sealed class V4WorldMapUiController : MonoBehaviour
    {
        private const int MapTexSize = 384;

        [SerializeField] private V4PlainsRunManager runManager;

        private Texture2D paperBgTex;
        private Texture2D btnBgTex;
        private Texture2D circleMapTex;
        private Color32[] mapPixels;
        private float lastMapRedrawTime = -99f;
        private string lastMapSignature = string.Empty;
        private float openAnimProgress;
        private bool wasOpen;

        private GUIStyle panelStyle;
        private GUIStyle titleStyle;
        private GUIStyle regionLabelStyle;
        private GUIStyle smallStyle;
        private GUIStyle buttonStyle;

        private void Awake()
        {
            if (runManager == null) runManager = GetComponent<V4PlainsRunManager>();
        }

        private void OnDestroy()
        {
            if (paperBgTex != null) Destroy(paperBgTex);
            if (btnBgTex != null) Destroy(btnBgTex);
            if (circleMapTex != null) Destroy(circleMapTex);
        }

        private void OnGUI()
        {
            if (runManager == null || !runManager.IsWorldMapOpen || runManager.Session == null)
            {
                wasOpen = false;
                openAnimProgress = 0f;
                return;
            }

            if (!wasOpen)
            {
                wasOpen = true;
                openAnimProgress = 0f;
            }
            openAnimProgress = Mathf.MoveTowards(openAnimProgress, 1f, Mathf.Min(0.05f, Time.unscaledDeltaTime) * 5.2f);
            float ease = 1f - Mathf.Pow(1f - openAnimProgress, 3f);

            EnsureStyles();
            V4OpenWorldSession session = runManager.Session;
            float baseW = Mathf.Min(920f, Screen.width - 40f);
            float baseH = Mathf.Min(700f, Screen.height - 40f);
            float animScale = Mathf.Lerp(0.94f, 1.0f, ease);
            float w = baseW * animScale;
            float h = baseH * animScale;
            float x = (Screen.width - w) * 0.5f;
            float y = (Screen.height - h) * 0.5f;

            // 极暗无彩色炭黑框架 + 静默暗灰细边 + 顶部 3px 唯一朱绯红焦点丝带
            DrawSolidRect(new Rect(0f, 0f, Screen.width, Screen.height), new Color(0.01f, 0.01f, 0.014f, 0.80f * ease));
            DrawSolidRect(new Rect(x - 4f, y - 4f, w + 8f, h + 8f), new Color(0.00f, 0.00f, 0.00f, 0.94f));
            GUI.Box(new Rect(x, y, w, h), GUIContent.none, panelStyle);
            DrawBorder(new Rect(x, y, w, h), 1.5f, new Color(0.18f, 0.18f, 0.215f, 0.96f));
            DrawSolidRect(new Rect(x + 2f, y + 2f, w - 4f, 3f), new Color(0.90f, 0.16f, 0.23f, 0.95f));

            GUI.Label(new Rect(x + 22f, y + 14f, w - 170f, 32f),
                "《未竟之页》六境图志  |  暗域:安全  ·  朱红:删线预警/缩圈  ·  霜灰:已褪稿", titleStyle);

            if (GUI.Button(new Rect(x + w - 134f, y + 12f, 114f, 34f), "合上图志 [M]", buttonStyle))
            {
                runManager.ToggleWorldMap();
                return;
            }

            float canvasSize = Mathf.Min(w - 56f, h - 118f);
            Rect mapRect = new Rect(x + (w - canvasSize) * 0.5f, y + 54f, canvasSize, canvasSize);
            DrawBorder(new Rect(mapRect.x - 1.5f, mapRect.y - 1.5f, mapRect.width + 3f, mapRect.height + 3f), 1.5f, new Color(0.18f, 0.18f, 0.215f, 0.95f));

            RefreshCircleMapTexture(session);
            GUI.DrawTexture(mapRect, circleMapTex, ScaleMode.StretchToFill);

            Vector2 mapCenter = new Vector2(mapRect.x + mapRect.width * 0.5f, mapRect.y + mapRect.height * 0.5f);
            float mapMaxRadius = mapRect.width * 0.45f;
            float scale = mapMaxRadius / V4PoisonRingPlanner.WorldRadius;

            // 1. 六大扇区中文名与实时褪稿进度（素白 / 预警朱绯红 / 褪稿沉灰）
            IReadOnlyList<V4RegionRuntimeState> regions = session.RingPlanner.Regions;
            for (int i = 0; i < regions.Count; i++)
            {
                V4RegionRuntimeState r = regions[i];
                float midRad = session.RingPlanner.GetSectorMidAngleRad(r);
                float lx = mapCenter.x + Mathf.Cos(midRad) * mapMaxRadius * 0.62f;
                float ly = mapCenter.y - Mathf.Sin(midRad) * mapMaxRadius * 0.62f;

                string suffix = r.IsEliminated
                    ? "\n(已褪稿)"
                    : (r.IsWarnedForNextShrink && r.ShrinkProgress > 0.001f
                        ? "\n(缩毒" + Mathf.RoundToInt(r.ShrinkProgress * 100f) + "%)"
                        : (r.IsWarnedForNextShrink ? "\n[⚠ 朱笔预警]" : string.Empty));

                regionLabelStyle.normal.textColor = r.IsEliminated
                    ? new Color(0.22f, 0.22f, 0.26f, 1f)
                    : (r.IsWarnedForNextShrink ? new Color(0.96f, 0.22f, 0.29f, 1f) : new Color(0.92f, 0.92f, 0.94f, 1f));
                GUI.Label(new Rect(lx - 70f, ly - 22f, 140f, 44f), r.Def.Name + suffix, regionLabelStyle);
            }

            // 2. 中央绝对安全区起笔台字标（素白纯净高对比，不再使用亮蓝/电青）
            regionLabelStyle.normal.textColor = new Color(0.94f, 0.94f, 0.96f, 1f);
            GUI.Label(new Rect(mapCenter.x - 42f, mapCenter.y - 12f, 84f, 24f), "起笔台", regionLabelStyle);

            // 3. POI 标点（严格统一黑灰白+朱红体系，去除黄点/六色彩点杂色）
            IReadOnlyList<V4PointOfInterest> pois = session.Pois;
            for (int i = 0; i < pois.Count; i++)
            {
                V4PointOfInterest poi = pois[i];
                V4RegionRuntimeState reg = session.RingPlanner.GetRegionState(poi.RegionId);
                if (reg != null && reg.IsEliminated) continue;

                Vector2 pt = WorldToMapPixel(poi.Position, mapCenter, scale);
                Color markerCol;
                string mark;
                if (poi.Kind == V4PoiKind.Shop)
                {
                    markerCol = poi.RemainingCleanserStock > 0
                        ? new Color(0.92f, 0.92f, 0.94f, 1f)
                        : new Color(0.38f, 0.38f, 0.42f, 1f);
                    mark = "书车(" + poi.RemainingCleanserStock + ")";
                }
                else if (poi.Kind == V4PoiKind.LawAltar)
                {
                    V4Element el = reg != null ? reg.Def.BiomeElement : V4Element.Fire;
                    markerCol = poi.IsCompleted
                        ? new Color(0.36f, 0.36f, 0.40f, 1f)
                        : new Color(0.72f, 0.72f, 0.76f, 1f);
                    mark = poi.IsCompleted ? (FormatElementCn(el) + "坛✓") : (FormatElementCn(el) + "之祭坛");
                }
                else
                {
                    markerCol = new Color(0.68f, 0.14f, 0.20f, 1f);
                    mark = "精英";
                }

                DrawSolidRect(new Rect(pt.x - 5.5f, pt.y - 5.5f, 11f, 11f), markerCol);
                DrawBorder(new Rect(pt.x - 5.5f, pt.y - 5.5f, 11f, 11f), 1.5f, new Color(0.06f, 0.06f, 0.08f, 0.95f));
                GUI.Label(new Rect(pt.x + 8f, pt.y - 10f, 84f, 22f), mark, smallStyle);
            }

            // 4. 勇者余白位置（唯一高饱和朱绯红方点 + 纯白边框）
            Vector2 playerPx = WorldToMapPixel(session.PlayerState.Position, mapCenter, scale);
            DrawSolidRect(new Rect(playerPx.x - 7f, playerPx.y - 7f, 14f, 14f), new Color(0.90f, 0.16f, 0.23f, 1f));
            DrawBorder(new Rect(playerPx.x - 7f, playerPx.y - 7f, 14f, 14f), 2f, Color.white);
            GUI.Label(new Rect(playerPx.x + 10f, playerPx.y - 11f, 56f, 22f), "余白", smallStyle);

            GUI.Label(new Rect(x + 22f, y + h - 42f, w - 44f, 30f),
                "图例：中央白圈=起笔台(安全) | 素白点=行脚书车 | 银灰点=法则祭坛 | 暗红点=精英营地 | 朱红白框=勇者余白",
                smallStyle);
        }

        private void RefreshCircleMapTexture(V4OpenWorldSession session)
        {
            if (circleMapTex == null)
            {
                circleMapTex = new Texture2D(MapTexSize, MapTexSize, TextureFormat.RGBA32, false);
                circleMapTex.filterMode = FilterMode.Bilinear;
                circleMapTex.wrapMode = TextureWrapMode.Clamp;
                mapPixels = new Color32[MapTexSize * MapTexSize];
            }

            // 仅在状态变化或缩圈动画节流刷新（~12fps）时重绘像素，打开静止时零开销
            IReadOnlyList<V4RegionRuntimeState> regions = session.RingPlanner.Regions;
            string sig = regions.Count.ToString();
            for (int i = 0; i < regions.Count; i++)
            {
                sig += "|" + (regions[i].IsEliminated ? "E" : (regions[i].IsWarnedForNextShrink ? "W" : "A"))
                    + Mathf.RoundToInt(regions[i].ShrinkProgress * 100f);
            }
            if (sig == lastMapSignature && Time.realtimeSinceStartup - lastMapRedrawTime < 0.08f)
            {
                return;
            }
            lastMapSignature = sig;
            lastMapRedrawTime = Time.realtimeSinceStartup;

            float half = MapTexSize * 0.5f;
            float maxR = MapTexSize * 0.45f;
            float centerR = maxR * (V4PoisonRingPlanner.CenterSafeRadius / V4PoisonRingPlanner.WorldRadius);
            float scale = maxR / V4PoisonRingPlanner.WorldRadius;

            Color bgCol = HexColor("#0a0a0d");
            Color paperWhite = HexColor("#c8c8ce");
            Color deskDark = HexColor("#0e0e12");
            Color deskBorder = HexColor("#e8e8ee");
            Color normalBorder = HexColor("#2e2e37");
            Color inkBorder = HexColor("#e5283b");
            Color warnCrimson = HexColor("#e5283b");

            int n = regions.Count;
            float[] midRads = new float[n];
            float[] halfSpans = new float[n];
            float[] safePxRs = new float[n];
            Color[] baseCols = new Color[n];
            bool[] elimFlags = new bool[n];
            bool[] warnFlags = new bool[n];
            float[] progs = new float[n];

            for (int i = 0; i < n; i++)
            {
                float sRad, eRad;
                session.RingPlanner.GetSectorAngles(regions[i], out sRad, out eRad);
                midRads[i] = session.RingPlanner.GetSectorMidAngleRad(regions[i]);
                halfSpans[i] = (eRad - sRad) * 0.5f;
                safePxRs[i] = session.RingPlanner.GetBiomeSafeRadius(regions[i]) * scale;
                baseCols[i] = GetBiomeMapColor(regions[i].Def.Id);
                elimFlags[i] = regions[i].IsEliminated;
                warnFlags[i] = regions[i].IsWarnedForNextShrink;
                progs[i] = regions[i].ShrinkProgress;
            }

            for (int py = 0; py < MapTexSize; py++)
            {
                // Texture2D y=0 在底部，直接对应 Unity +Z 朝上！
                float dy = py - half;
                int rowOff = py * MapTexSize;
                for (int px = 0; px < MapTexSize; px++)
                {
                    float dx = px - half;
                    float dist = Mathf.Sqrt(dx * dx + dy * dy);
                    Color outCol = bgCol;

                    if (dist <= centerR)
                    {
                        outCol = (dist >= centerR - 2.2f) ? deskBorder : deskDark;
                    }
                    else if (dist <= maxR + 1.5f)
                    {
                        float ang = Mathf.Atan2(dy, dx);
                        int bestIdx = 0;
                        float bestDiff = 999f;
                        for (int i = 0; i < n; i++)
                        {
                            float diff = Mathf.Abs(NormalizePi(ang - midRads[i]));
                            if (diff < bestDiff)
                            {
                                bestDiff = diff;
                                bestIdx = i;
                            }
                        }

                        bool isElim = elimFlags[bestIdx];
                        bool isWarn = warnFlags[bestIdx];
                        float prog = progs[bestIdx];
                        float safePx = safePxRs[bestIdx];

                        outCol = isElim ? paperWhite : baseCols[bestIdx];

                        // 渐进缩毒：由外向内平滑渐变纸白 + 朱红前沿弧线
                        if (!isElim && prog > 0.001f)
                        {
                            if (Mathf.Abs(dist - safePx) <= 1.8f)
                            {
                                outCol = warnCrimson;
                            }
                            else if (dist > safePx - 14f)
                            {
                                float tBleach = Mathf.InverseLerp(safePx - 14f, safePx + 6f, dist);
                                outCol = Color.Lerp(outCol, paperWhite, Mathf.Clamp01(tBleach));
                            }
                        }

                        // 扇区径向边界线与外圈描边
                        float distToEdgeArc = Mathf.Abs(bestDiff - halfSpans[bestIdx]) * dist;
                        bool onOuterRim = dist >= maxR - 2.0f;
                        bool onSideRim = distToEdgeArc <= 1.4f;
                        if (onOuterRim || onSideRim)
                        {
                            if (isWarn && !isElim && prog <= 0.001f)
                            {
                                // 虚线朱笔预警边
                                bool dash = onOuterRim ? (((int)(ang * 40f + 400f) & 1) == 0) : (((int)(dist * 0.25f) & 1) == 0);
                                outCol = dash ? warnCrimson : outCol;
                            }
                            else
                            {
                                outCol = isElim ? inkBorder : normalBorder;
                            }
                        }
                    }

                    mapPixels[rowOff + px] = (Color32)outCol;
                }
            }

            circleMapTex.SetPixels32(mapPixels);
            circleMapTex.Apply(false);
        }

        private static Vector2 WorldToMapPixel(Vec3 worldPos, Vector2 mapCenter, float scale)
        {
            return new Vector2(mapCenter.x + worldPos.X * scale, mapCenter.y - worldPos.Z * scale);
        }

        private static float NormalizePi(float rad)
        {
            while (rad > Mathf.PI) rad -= Mathf.PI * 2f;
            while (rad < -Mathf.PI) rad += Mathf.PI * 2f;
            return rad;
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

        private static Color GetBiomeMapColor(string regionId)
        {
            // 极低饱和度暗黑炭色扇区，确保暗色为主体、仅关键警示与玩家标点亮色撞出
            switch (regionId)
            {
                case "region_bone_wastes": return HexColor("#1f1d1b");
                case "region_mist_swamp": return HexColor("#151f1e");
                case "region_wind_highland": return HexColor("#161d24");
                case "region_blight_woods": return HexColor("#16201a");
                case "region_scorch_volcano": return HexColor("#241717");
                case "region_frost_tundra": return HexColor("#171c26");
                default: return HexColor("#191b22");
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

        private static Color HexColor(string hex)
        {
            Color c;
            return ColorUtility.TryParseHtmlString(hex, out c) ? c : Color.white;
        }

        private void EnsureStyles()
        {
            if (panelStyle != null) return;
            paperBgTex = MakeTex(HexColor("#0c0c0f"));
            btnBgTex = MakeTex(HexColor("#16161b"));

            panelStyle = new GUIStyle(GUI.skin.box);
            panelStyle.normal.background = paperBgTex;

            titleStyle = new GUIStyle(GUI.skin.label) { fontSize = 17, fontStyle = FontStyle.Bold };
            titleStyle.normal.textColor = HexColor("#ececef");

            regionLabelStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 13,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter,
                wordWrap = true
            };

            smallStyle = new GUIStyle(GUI.skin.label) { fontSize = 12, fontStyle = FontStyle.Bold, wordWrap = true };
            smallStyle.normal.textColor = HexColor("#8c8c98");

            buttonStyle = new GUIStyle(GUI.skin.button) { fontSize = 14, fontStyle = FontStyle.Bold };
            buttonStyle.normal.background = btnBgTex;
            buttonStyle.normal.textColor = HexColor("#ececef");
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
