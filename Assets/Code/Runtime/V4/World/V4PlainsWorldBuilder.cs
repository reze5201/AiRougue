using System.Collections.Generic;
using AiRougue.Core.Combat;
using AiRougue.Core.V4.Data;
using AiRougue.Core.V4.OpenWorld;
using AiRougue.Runtime.Assets;
using AiRougue.Runtime.V4.Combat;
using UnityEngine;

namespace AiRougue.Runtime.V4.World
{
    public sealed class V4CampRuntime
    {
        public string CampId;
        public string RegionId;
        public V4Element BiomeElement;
        public Vector3 Center;
        public bool IsEliteCamp;
        public bool IsSpawned;
        public bool IsCleared;
        public int RemainingAlive;
        public float RespawnAt;
    }

    /// <summary>
    /// 《未竟之页》V4 彩墨立体绘本大平原建造器（严格参照原版环形六扇区地图 + 零 Z-Fighting 分队列渲染）：
    /// 1. 中央「起笔台」圆形安全区（r=15m）+ 外围等角六大扇区（r=15m~105m），所有地面与缩圈层按严格 renderQueue (1900~1985) 与高度分层，彻底根除任何闪烁；
    /// 2. 每一扇区采用水彩径向渐变顶点色（近起笔台暖宣纸 #f5efe1 → 外缘各境本色）+ 细腻同心弧纹 + 活的波浪墨黑外框；
    /// 3. 缩圈阶段，预警扇区内的「纸白褪稿带 + 朱砂微光 + 波浪墨黑前沿 + 白纸蝴蝶」从外围 105m 沿半径平滑向中心起笔台 15m 渐进收缩；
    /// 4. 内含各境绘本装饰（骨灯拱、荷叶、风碑纸鸢、翻翻书花、黑陶窑顶、冰晶冻页）、行脚书车+墨雀灯+原住民、六色元素祭坛与洛恩白页圆擂台。
    /// </summary>
    public sealed class V4PlainsWorldBuilder
    {
        private const float CampActivationRadius = 38f;
        private const float CampDeactivationRadius = 52f;
        private const int SectorArcSteps = 24;
        private const int OuterBorderSteps = 96;

        private readonly List<V4CampRuntime> camps = new List<V4CampRuntime>(32);
        private readonly List<Vector3> swampMireCenters = new List<Vector3>(8);
        private readonly List<VolcanoFissure> volcanoFissures = new List<VolcanoFissure>(8);
        private readonly Dictionary<string, SectorShrinkVisual> shrinkVisualByRegion = new Dictionary<string, SectorShrinkVisual>();
        private readonly Dictionary<string, GameObject> shopLanternByRegion = new Dictionary<string, GameObject>();
        private readonly Dictionary<string, Renderer> altarGlowByRegion = new Dictionary<string, Renderer>();
        private readonly List<Object> runtimeAssets = new List<Object>(128);

        private GameObject worldRoot;
        private GameObject centralNightMoonRing;
        private Transform goldenInkDropTransform;
        private Vector3 goldenInkDropBasePos;
        private GameObject lornTrialArenaGo;

        private Mesh outerBorderMesh;
        private Vector3[] outerBorderVerts;

        private sealed class VolcanoFissure
        {
            public Vector3 Center;
            public float PhaseOffset;
            public float LastDamageAt;
            public Renderer VisualRenderer;
        }

        private sealed class SectorShrinkVisual
        {
            public float StartRad;
            public float EndRad;
            public float MidRad;
            public GameObject WarnOutlineGo;
            public GameObject BleachGo;
            public Mesh BleachMesh;
            public Vector3[] BleachVerts;
            public Color[] BleachColors;
            public GameObject FrontierGlowGo;
            public Mesh FrontierGlowMesh;
            public Vector3[] FrontierGlowVerts;
            public GameObject FrontierInkGo;
            public Mesh FrontierInkMesh;
            public Vector3[] FrontierInkVerts;
            public readonly List<Transform> Butterflies = new List<Transform>(4);
            public float LastAppliedProgress = -1f;
        }

        public IReadOnlyList<V4CampRuntime> Camps { get { return camps; } }

        public void DisposeRuntimeAssets()
        {
            if (worldRoot != null)
            {
                Object.Destroy(worldRoot);
                worldRoot = null;
            }

            for (int i = 0; i < runtimeAssets.Count; i++)
            {
                if (runtimeAssets[i] != null)
                {
                    Object.Destroy(runtimeAssets[i]);
                }
            }
            runtimeAssets.Clear();

            camps.Clear();
            swampMireCenters.Clear();
            volcanoFissures.Clear();
            shrinkVisualByRegion.Clear();
            shopLanternByRegion.Clear();
            altarGlowByRegion.Clear();
            centralNightMoonRing = null;
            goldenInkDropTransform = null;
            lornTrialArenaGo = null;
            outerBorderMesh = null;
            outerBorderVerts = null;
            cachedPaperFiberTex = null;
        }

        public GameObject BuildWorld(
            V4OpenWorldSession session,
            AssetCatalog catalog,
            int seed)
        {
            DisposeRuntimeAssets();

            worldRoot = new GameObject("V4_UnfinishedPage_GreatPlains");
            System.Random rng = new System.Random(seed + 77);
            V4PoisonRingPlanner planner = session.RingPlanner;

            // 1. 最底层暖宣纸桌面（queue=1900, Y=-0.30f，永不与任何地表争夺深度）
            Texture2D paperTex = ResolvePaperFiberTexture(catalog);
            Material basePaperMat = CreateGroundVertexColorMaterial(1900, paperTex);
            CreateFlatQuad("BasePaperDesk", worldRoot.transform, new Vector3(0f, -0.30f, 0f), 340f, 340f,
                HexColor("#f7f3ea"), basePaperMat, 36f);

            // 2. 六大环形扇区地面（queue=1910..1985，互不重叠，严格参照 render.js drawGreatPlains）
            IReadOnlyList<V4RegionRuntimeState> regions = planner.Regions;
            for (int i = 0; i < regions.Count; i++)
            {
                BuildSectorRegion(regions[i], i, planner, catalog, rng);
            }

            // 3. 大平原外框：活的波浪墨黑纸边（queue=1940, #242228）
            BuildOuterInkBorder();

            // 4. 中央起笔台安全区（queue=1930 圆形纸台 + 3D 摊开巨页 + 斜立石笔 + 悬垂金墨滴 + 六境路标）
            BuildCentralOriginDesk(planner);

            // 5. POI 地标（行脚书车+墨雀灯+原住民 NPC / 六色元素祭坛 / 精英营地）
            IReadOnlyList<V4PointOfInterest> pois = session.Pois;
            for (int i = 0; i < pois.Count; i++)
            {
                BuildPoiLandmark(pois[i], session, catalog);
            }

            SyncShopAndAltarVisuals(session);
            SyncPoisonOverlays(session);
            return worldRoot;
        }

        public void SpawnLornTrialArena(Vector3 center)
        {
            if (worldRoot == null) return;
            if (lornTrialArenaGo != null) Object.Destroy(lornTrialArenaGo);

            center.y = 0f;
            lornTrialArenaGo = new GameObject("LornTrial_WhitePageArena");
            lornTrialArenaGo.transform.SetParent(worldRoot.transform, false);
            lornTrialArenaGo.transform.position = center;

            Material discMat = CreateGroundVertexColorMaterial(1955, null);
            CreateFlatDisc("WhitePageDisc", lornTrialArenaGo.transform, new Vector3(0f, 0.056f, 0f), 17f, 56, HexColor("#fdfbf5"), discMat);
            CreateRingStrip("WhitePageGoldRim", lornTrialArenaGo.transform, new Vector3(0f, 0.060f, 0f), 16.5f, 17.2f, 56, HexColor("#c9922c"),
                CreateGroundVertexColorMaterial(1958, null));

            Material goldTrimMat = CreateLitColorMaterial(HexColor("#f2c45a"), 0.35f, 0.65f, HexColor("#8c6618"));
            V4Element[] sixElems = { V4Element.Earth, V4Element.Poison, V4Element.Wind, V4Element.Lightning, V4Element.Fire, V4Element.Ice };
            for (int i = 0; i < 6; i++)
            {
                float ang = (90f - i * 60f) * Mathf.Deg2Rad;
                Vector3 pos = new Vector3(Mathf.Cos(ang) * 15.6f, 0f, Mathf.Sin(ang) * 15.6f);
                Color elCol = GetElementAccentColor(sixElems[i]);
                Material elMat = CreateLitColorMaterial(elCol, 0.15f, 0.55f, elCol * 0.65f);

                CreateCylinder("Sigil_" + i, lornTrialArenaGo.transform, pos + new Vector3(0f, 0.16f, 0f), new Vector3(2.1f, 0.14f, 2.1f), goldTrimMat, false);
                CreateCylinder("SilkThread_" + i, lornTrialArenaGo.transform, pos + new Vector3(0f, 9f, 0f), new Vector3(0.16f, 9f, 0.16f), elMat, false);
            }
        }

        public void SyncAtmosphere(V4DayPhase phase, bool isLornTrial)
        {
            bool isNight = !isLornTrial && (phase == V4DayPhase.NightBoss || phase == V4DayPhase.FinalBoss);
            if (centralNightMoonRing != null)
            {
                centralNightMoonRing.SetActive(isNight);
            }

            Light[] lights = Object.FindObjectsOfType<Light>();
            Light mainDir = null;
            for (int i = 0; i < lights.Length; i++)
            {
                if (lights[i] != null && lights[i].type == LightType.Directional)
                {
                    mainDir = lights[i];
                    break;
                }
            }

            if (isLornTrial)
            {
                if (mainDir != null)
                {
                    mainDir.color = new Color(1.00f, 0.97f, 0.88f);
                    mainDir.intensity = 1.28f;
                }
                RenderSettings.ambientLight = new Color(0.64f, 0.62f, 0.58f);
                if (Camera.main != null) Camera.main.backgroundColor = HexColor("#f7f3ea");
            }
            else if (isNight)
            {
                if (mainDir != null)
                {
                    mainDir.color = new Color(0.62f, 0.70f, 0.98f);
                    mainDir.intensity = 0.80f;
                }
                RenderSettings.ambientLight = new Color(0.24f, 0.27f, 0.42f);
                if (Camera.main != null) Camera.main.backgroundColor = HexColor("#252940");
            }
            else
            {
                if (mainDir != null)
                {
                    mainDir.color = new Color(1.00f, 0.95f, 0.84f);
                    mainDir.intensity = 1.18f;
                }
                RenderSettings.ambientLight = new Color(0.56f, 0.54f, 0.49f);
                if (Camera.main != null) Camera.main.backgroundColor = HexColor("#f7f3ea");
            }
        }

        public void SyncShopAndAltarVisuals(V4OpenWorldSession session)
        {
            if (session == null) return;
            IReadOnlyList<V4RegionRuntimeState> regions = session.RingPlanner.Regions;
            for (int i = 0; i < regions.Count; i++)
            {
                V4RegionRuntimeState r = regions[i];
                GameObject lantern;
                if (shopLanternByRegion.TryGetValue(r.Def.Id, out lantern) && lantern != null)
                {
                    lantern.SetActive(r.ShopCleanserStock > 0);
                }

                Renderer altarRen;
                if (altarGlowByRegion.TryGetValue(r.Def.Id, out altarRen) && altarRen != null)
                {
                    Color col = r.AltarCompleted ? HexColor("#f2c45a") : GetElementAccentColor(r.Def.BiomeElement);
                    altarRen.material.color = col;
                    altarRen.material.SetColor("_EmissionColor", col * (r.AltarCompleted ? 1.0f : 0.6f));
                }
            }
        }

        public void UpdateCampStreaming(
            Vector3 playerPos,
            float now,
            V4OpenWorldSession session,
            V4CombatPoolManager pool)
        {
            float actSqr = CampActivationRadius * CampActivationRadius;
            float deactSqr = CampDeactivationRadius * CampDeactivationRadius;

            for (int i = 0; i < camps.Count; i++)
            {
                V4CampRuntime camp = camps[i];
                V4RegionRuntimeState region = session.RingPlanner.GetRegionState(camp.RegionId);
                if (region == null || region.IsEliminated)
                {
                    if (camp.IsSpawned)
                    {
                        pool.HibernateCampEnemies(camp.CampId);
                        camp.IsSpawned = false;
                    }
                    continue;
                }

                if (camp.IsCleared)
                {
                    if (!camp.IsEliteCamp && now >= camp.RespawnAt)
                    {
                        camp.IsCleared = false;
                    }
                    else
                    {
                        continue;
                    }
                }

                Vector3 delta = camp.Center - playerPos;
                float sqr = delta.x * delta.x + delta.z * delta.z;

                if (!camp.IsSpawned && sqr <= actSqr)
                {
                    SpawnCampMonsters(camp, session.CurrentDay, pool);
                }
                else if (camp.IsSpawned && sqr >= deactSqr)
                {
                    pool.HibernateCampEnemies(camp.CampId);
                    camp.IsSpawned = false;
                }
            }
        }

        public void NotifyCampEnemyKilled(string campId, float now)
        {
            for (int i = 0; i < camps.Count; i++)
            {
                V4CampRuntime camp = camps[i];
                if (camp.CampId == campId)
                {
                    camp.RemainingAlive = Mathf.Max(0, camp.RemainingAlive - 1);
                    if (camp.RemainingAlive == 0)
                    {
                        camp.IsSpawned = false;
                        camp.IsCleared = true;
                        camp.RespawnAt = now + 55f;
                    }
                    break;
                }
            }
        }

        /// <summary>
        /// 实时同步所有扇区的预警红边、由外向内（105m→15m）渐进纸白褪稿带、活的波浪墨黑前沿、漂浮白纸蝴蝶与起笔台悬墨动画。
        /// </summary>
        public void SyncPoisonOverlays(V4OpenWorldSession session)
        {
            if (session == null) return;
            float t = Time.time;

            // 起笔台悬垂金墨滴轻柔上下浮动
            if (goldenInkDropTransform != null)
            {
                goldenInkDropTransform.localPosition = goldenInkDropBasePos + new Vector3(0f, Mathf.Sin(t * 3.0f) * 0.25f, 0f);
            }

            // 外框墨边缓慢活波动画
            UpdateOuterBorderWave(t);

            IReadOnlyList<V4RegionRuntimeState> regions = session.RingPlanner.Regions;
            for (int i = 0; i < regions.Count; i++)
            {
                V4RegionRuntimeState r = regions[i];
                SectorShrinkVisual vis;
                if (!shrinkVisualByRegion.TryGetValue(r.Def.Id, out vis) || vis == null) continue;

                float progress = r.IsEliminated ? 1f : (r.IsWarnedForNextShrink ? Mathf.Clamp01(r.ShrinkProgress) : 0f);
                bool showWarnOutline = !r.IsEliminated && r.IsWarnedForNextShrink && progress <= 0.002f;
                if (vis.WarnOutlineGo != null && vis.WarnOutlineGo.activeSelf != showWarnOutline)
                {
                    vis.WarnOutlineGo.SetActive(showWarnOutline);
                }

                bool showBleach = progress > 0.002f;
                if (vis.BleachGo != null && vis.BleachGo.activeSelf != showBleach)
                {
                    vis.BleachGo.SetActive(showBleach);
                }

                bool showFrontier = showBleach && progress < 0.995f;
                if (vis.FrontierGlowGo != null && vis.FrontierGlowGo.activeSelf != showFrontier)
                {
                    vis.FrontierGlowGo.SetActive(showFrontier);
                }
                if (vis.FrontierInkGo != null && vis.FrontierInkGo.activeSelf != showFrontier)
                {
                    vis.FrontierInkGo.SetActive(showFrontier);
                }

                float safeR = session.RingPlanner.GetBiomeSafeRadius(r);
                if (showBleach)
                {
                    if (Mathf.Abs(progress - vis.LastAppliedProgress) > 0.0008f)
                    {
                        vis.LastAppliedProgress = progress;
                        UpdateProgressiveBleachWedge(vis, safeR, progress);
                    }
                    if (showFrontier)
                    {
                        UpdateWavyFrontierArc(vis, safeR, t);
                    }
                }

                // 漂浮白纸蝴蝶（在正在缩毒与已褪白区域内轻盈飞舞）
                bool showButterflies = progress > 0.05f;
                for (int b = 0; b < vis.Butterflies.Count; b++)
                {
                    Transform bf = vis.Butterflies[b];
                    if (bf == null) continue;
                    if (bf.gameObject.activeSelf != showButterflies) bf.gameObject.SetActive(showButterflies);
                    if (!showButterflies) continue;

                    float frac = (b + 0.5f) / vis.Butterflies.Count;
                    float distR = Mathf.Lerp(safeR + 4f, V4PoisonRingPlanner.WorldRadius - 7f, frac);
                    float ang = vis.MidRad + (b - 1.5f) * 0.18f;
                    float bx = Mathf.Cos(ang) * distR + Mathf.Sin(t * 1.8f + b * 1.7f) * 1.4f;
                    float bz = Mathf.Sin(ang) * distR + Mathf.Cos(t * 1.4f + b * 1.3f) * 1.2f;
                    float by = 1.6f + Mathf.Sin(t * 4.2f + b) * 0.45f;
                    bf.position = new Vector3(bx, by, bz);
                    bf.rotation = Quaternion.Euler(0f, (t * 45f + b * 75f) % 360f, Mathf.Sin(t * 11f + b) * 26f);
                }
            }
        }

        public void UpdateBiomeHazards(Vector3 playerPos, float now, V4PlayerController player, out bool hitByVolcanoFire)
        {
            hitByVolcanoFire = false;
            if (player == null || !player.IsAlive) return;

            for (int i = 0; i < swampMireCenters.Count; i++)
            {
                Vector3 d = playerPos - swampMireCenters[i];
                if (d.x * d.x + d.z * d.z <= 5.2f * 5.2f)
                {
                    player.ApplySelfDebuff(V4CostType.Slow, 0.35f, 0.35f);
                    break;
                }
            }

            for (int i = 0; i < volcanoFissures.Count; i++)
            {
                VolcanoFissure f = volcanoFissures[i];
                float cycle = (now + f.PhaseOffset) % 5.5f;
                bool warning = cycle >= 2.0f && cycle < 4.0f;
                bool erupting = cycle >= 4.0f;

                if (f.VisualRenderer != null)
                {
                    if (erupting) f.VisualRenderer.material.color = new Color(1.0f, 0.32f, 0.08f, 0.85f);
                    else if (warning) f.VisualRenderer.material.color = new Color(0.98f, 0.72f, 0.16f, 0.56f);
                    else f.VisualRenderer.material.color = new Color(0.28f, 0.14f, 0.12f, 0.42f);
                }

                if (erupting && now - f.LastDamageAt >= 0.75f)
                {
                    Vector3 d = playerPos - f.Center;
                    if (d.x * d.x + d.z * d.z <= 4.4f * 4.4f)
                    {
                        f.LastDamageAt = now;
                        hitByVolcanoFire = true;
                        AiRougue.Runtime.Combat.Visual.AnimatedShaderVfx.SpawnShockwave(f.Center, 4.4f, new Color(1f, 0.45f, 0.12f, 1f), 0.30f);
                    }
                }
            }
        }

        private void BuildSectorRegion(
            V4RegionRuntimeState regionState,
            int regionIndex,
            V4PoisonRingPlanner planner,
            AssetCatalog catalog,
            System.Random rng)
        {
            V4RegionDef def = regionState.Def;
            float startRad, endRad;
            planner.GetSectorAngles(regionState, out startRad, out endRad);
            float midRad = planner.GetSectorMidAngleRad(regionState);

            GameObject sectorGo = new GameObject("Sector_" + def.Id);
            sectorGo.transform.SetParent(worldRoot.transform, false);

            Color groundCol = GetBiomeGroundColor(def.Id);
            Color accentCol = GetBiomeAccentColor(def.Id);
            Color innerPaper = HexColor("#f5efe1");

            // 层级 1 (queue=1910, Y=0.00f)：无重叠径向水彩渐变扇区地面（中心暖纸白 → 外缘各境水彩色）
            Texture2D paperTex = ResolvePaperFiberTexture(catalog);
            Material groundMat = CreateGroundVertexColorMaterial(1910, paperTex);
            CreateGradientSectorWedge(
                "SectorGround_" + def.Id,
                sectorGo.transform,
                0.00f,
                V4PoisonRingPlanner.CenterSafeRadius,
                V4PoisonRingPlanner.WorldRadius,
                startRad,
                endRad,
                SectorArcSteps,
                innerPaper,
                groundCol,
                groundMat);

            // 层级 2 (queue=1920, Y=0.014f)：细腻绘本地面装饰线（4 道淡色同心弧 + 中轴虚线 + 扇区墨缝线）
            Material lineMat = CreateGroundVertexColorMaterial(1920, null);
            Color arcCol = new Color(accentCol.r, accentCol.g, accentCol.b, 0.22f);
            float[] guideRings = { 30f, 50f, 70f, 90f };
            for (int g = 0; g < guideRings.Length; g++)
            {
                CreateArcStrip("GuideArc_" + g, sectorGo.transform, 0.014f,
                    guideRings[g] - 0.14f, guideRings[g] + 0.14f, startRad + 0.035f, endRad - 0.035f, 18, arcCol, lineMat);
            }

            // 中轴虚线
            Color dashCol = new Color(accentCol.r, accentCol.g, accentCol.b, 0.26f);
            for (float dr = 20f; dr < 96f; dr += 6.5f)
            {
                CreateRadialLineStrip("MidDash_" + Mathf.RoundToInt(dr), sectorGo.transform, 0.015f,
                    dr, Mathf.Min(98f, dr + 3.0f), midRad, 0.16f, dashCol, lineMat);
            }

            // 扇区边界缝线
            Color seamCol = new Color(0.31f, 0.26f, 0.20f, 0.30f);
            CreateRadialLineStrip("SectorSeam_" + def.Id, sectorGo.transform, 0.016f,
                V4PoisonRingPlanner.CenterSafeRadius, V4PoisonRingPlanner.WorldRadius, startRad, 0.22f, seamCol, lineMat);

            // 层级 3 (queue=1960~1985)：预警红边 + 由外向内纸白褪稿带 + 波浪墨黑前沿 + 白纸蝴蝶
            SectorShrinkVisual vis = CreateSectorShrinkVisual(sectorGo.transform, def.Id, startRad, endRad, midRad);
            shrinkVisualByRegion[def.Id] = vis;

            // 生态专属 3D 绘本装饰物（20 件均匀分布于扇区内，绝不越界）
            BuildSectorStorybookProps(sectorGo.transform, def.Id, startRad, endRad, rng);

            // 沼泽减速泥潭 / 火山地火裂隙（精准落在对应扇区内）
            if (def.Id == "region_mist_swamp")
            {
                Material mireMat = CreateGroundVertexColorMaterial(1950, null);
                float[] mireRs = { 36f, 64f, 84f };
                float[] mireAngs = { -0.18f, 0.16f, -0.06f };
                for (int m = 0; m < mireRs.Length; m++)
                {
                    float a = midRad + mireAngs[m];
                    Vector3 wp = new Vector3(Mathf.Cos(a) * mireRs[m], 0f, Mathf.Sin(a) * mireRs[m]);
                    swampMireCenters.Add(wp);
                    CreateFlatDisc("SwampMire_" + m, sectorGo.transform, wp + new Vector3(0f, 0.048f, 0f), 5.2f, 28,
                        new Color(0.24f, 0.48f, 0.42f, 0.50f), mireMat);
                }
            }
            else if (def.Id == "region_scorch_volcano")
            {
                float[] fissRs = { 38f, 66f, 86f };
                float[] fissAngs = { 0.16f, -0.18f, 0.08f };
                for (int f = 0; f < fissRs.Length; f++)
                {
                    float a = midRad + fissAngs[f];
                    Vector3 wp = new Vector3(Mathf.Cos(a) * fissRs[f], 0f, Mathf.Sin(a) * fissRs[f]);
                    Material fMat = CreateTransparentUnlitMaterial(new Color(0.28f, 0.14f, 0.12f, 0.45f), 1950);
                    GameObject disc = CreateFlatDisc("VolcanoFissure_" + f, sectorGo.transform, wp + new Vector3(0f, 0.048f, 0f), 4.4f, 24,
                        Color.white, fMat);
                    volcanoFissures.Add(new VolcanoFissure
                    {
                        Center = wp,
                        PhaseOffset = f * 1.8f,
                        LastDamageAt = -10f,
                        VisualRenderer = disc.GetComponent<Renderer>()
                    });
                }
            }

            // 注册流式刷怪营地（3 个普通营地 + 1 个精英营地，严格位于扇区内）
            float[] campRs = { 34f, 54f, 82f };
            float[] campAngOffsets = { 0.24f, -0.22f, 0.20f };
            for (int c = 0; c < campRs.Length; c++)
            {
                float a = midRad + campAngOffsets[c];
                camps.Add(new V4CampRuntime
                {
                    CampId = def.Id + "_camp_" + c,
                    RegionId = def.Id,
                    BiomeElement = def.BiomeElement,
                    Center = new Vector3(Mathf.Cos(a) * campRs[c], 0f, Mathf.Sin(a) * campRs[c]),
                    IsEliteCamp = false
                });
            }

            Vec3 elitePos = planner.GetSectorPoint(regionState, 61f, 10.5f);
            camps.Add(new V4CampRuntime
            {
                CampId = def.Id + "_elite",
                RegionId = def.Id,
                BiomeElement = def.BiomeElement,
                Center = new Vector3(elitePos.X, 0f, elitePos.Z),
                IsEliteCamp = true
            });
        }

        private void BuildCentralOriginDesk(V4PoisonRingPlanner planner)
        {
            GameObject desk = new GameObject("OriginDesk_QiBiTai");
            desk.transform.SetParent(worldRoot.transform, false);
            desk.transform.position = Vector3.zero;

            // 1. 圆形暖白宣纸台面（queue=1930, r=15m）+ 暖褐金边框（#bfa682）
            Material deskDiscMat = CreateGroundVertexColorMaterial(1930, null);
            CreateFlatDisc("DeskParchmentDisc", desk.transform, new Vector3(0f, 0.024f, 0f),
                V4PoisonRingPlanner.CenterSafeRadius, 56, HexColor("#f7f1e3"), deskDiscMat);
            CreateRingStrip("DeskRim", desk.transform, new Vector3(0f, 0.028f, 0f),
                V4PoisonRingPlanner.CenterSafeRadius - 0.55f, V4PoisonRingPlanner.CenterSafeRadius + 0.15f, 56,
                HexColor("#bfa682"), CreateGroundVertexColorMaterial(1932, null));

            // 2. 起笔台边缘六境方向路标色点（刚开局一眼辨认六大生态区方向）
            IReadOnlyList<V4RegionRuntimeState> regions = planner.Regions;
            Material signpostMat = CreateGroundVertexColorMaterial(1934, null);
            for (int i = 0; i < regions.Count; i++)
            {
                float rad = planner.GetSectorMidAngleRad(regions[i]);
                Vector3 sp = new Vector3(Mathf.Cos(rad) * (V4PoisonRingPlanner.CenterSafeRadius - 2.0f), 0.031f,
                    Mathf.Sin(rad) * (V4PoisonRingPlanner.CenterSafeRadius - 2.0f));
                Color edgeCol = GetBiomeEdgeColor(regions[i].Def.Id);
                CreateFlatDisc("BiomeMarker_" + regions[i].Def.Id, desk.transform, sp, 1.15f, 16, edgeCol, signpostMat);
            }

            // 3. 中央摊开的巨书（#fffdf7 书页 + #6e543a 书脊 + 门框红书签）
            Material pageMat = CreateLitColorMaterial(HexColor("#fffdf7"), 0.04f, 0.18f, new Color(0.05f, 0.05f, 0.04f));
            Material woodMat = CreateLitColorMaterial(HexColor("#6e543a"), 0.12f, 0.30f, Color.black);
            Material goldMat = CreateLitColorMaterial(HexColor("#f2c45a"), 0.45f, 0.72f, HexColor("#8c6514"));
            Material inkStoneMat = CreateLitColorMaterial(HexColor("#595561"), 0.18f, 0.40f, Color.black);
            Material vermilionMat = CreateLitColorMaterial(HexColor("#c93b2b"), 0.15f, 0.45f, HexColor("#7a1b12"));

            CreateBox("OpenBook_Cover", desk.transform, new Vector3(0f, 0.12f, 1.2f), new Vector3(8.8f, 0.14f, 6.2f), woodMat, false);
            GameObject leftPage = CreateBox("OpenBook_LeftPage", desk.transform, new Vector3(-2.1f, 0.24f, 1.2f), new Vector3(4.0f, 0.12f, 5.6f), pageMat, false);
            leftPage.transform.localRotation = Quaternion.Euler(0f, 0f, 3.5f);
            GameObject rightPage = CreateBox("OpenBook_RightPage", desk.transform, new Vector3(2.1f, 0.24f, 1.2f), new Vector3(4.0f, 0.12f, 5.6f), pageMat, false);
            rightPage.transform.localRotation = Quaternion.Euler(0f, 0f, -3.5f);
            CreateBox("OpenBook_Spine", desk.transform, new Vector3(0f, 0.22f, 1.2f), new Vector3(0.32f, 0.18f, 5.7f), goldMat, false);
            CreateBox("BookmarkRibbon", desk.transform, new Vector3(-3.2f, 0.31f, 2.2f), new Vector3(0.45f, 0.05f, 1.8f), vermilionMat, false);

            // 4. 斜立石笔与悬空金墨滴
            GameObject brushPivot = new GameObject("GiantStoneBrush");
            brushPivot.transform.SetParent(desk.transform, false);
            brushPivot.transform.localPosition = new Vector3(0.2f, 0.30f, 1.6f);
            brushPivot.transform.localRotation = Quaternion.Euler(14f, 18f, -24f);
            CreateCylinder("BrushShaft", brushPivot.transform, new Vector3(0f, 3.2f, 0f), new Vector3(0.68f, 3.2f, 0.68f), inkStoneMat, false);
            CreateCylinder("BrushCollar", brushPivot.transform, new Vector3(0f, 6.3f, 0f), new Vector3(0.92f, 0.28f, 0.92f), goldMat, false);
            CreateSphere("BrushNib", brushPivot.transform, new Vector3(0f, 7.2f, 0f), new Vector3(0.88f, 1.7f, 0.88f), pageMat, false);

            GameObject dropGo = CreateSphere("GoldenInkDrop", desk.transform, new Vector3(-1.4f, 8.2f, 2.0f), new Vector3(0.72f, 0.95f, 0.72f), goldMat, false);
            goldenInkDropTransform = dropGo.transform;
            goldenInkDropBasePos = dropGo.transform.localPosition;

            // 入夜朱红圈月
            centralNightMoonRing = new GameObject("CrimsonAuditMoon");
            centralNightMoonRing.transform.SetParent(desk.transform, false);
            centralNightMoonRing.transform.localPosition = new Vector3(-1.4f, 8.2f, 2.0f);
            for (int i = 0; i < 16; i++)
            {
                float a = i * (360f / 16f) * Mathf.Deg2Rad;
                CreateBox("MoonSeg_" + i, centralNightMoonRing.transform,
                    new Vector3(Mathf.Cos(a) * 2.6f, Mathf.Sin(a) * 2.6f, 0f),
                    new Vector3(0.70f, 0.26f, 0.26f), vermilionMat, false)
                    .transform.localRotation = Quaternion.Euler(0f, 0f, i * (360f / 16f) + 90f);
            }
            centralNightMoonRing.SetActive(false);
        }

        private void BuildOuterInkBorder()
        {
            GameObject go = new GameObject("GreatPlains_OuterInkBorder");
            go.transform.SetParent(worldRoot.transform, false);
            MeshFilter mf = go.AddComponent<MeshFilter>();
            MeshRenderer mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = CreateGroundVertexColorMaterial(1940, null);

            Mesh mesh = new Mesh { name = "OuterInkBorderMesh" };
            int vCount = (OuterBorderSteps + 1) * 2;
            outerBorderVerts = new Vector3[vCount];
            Color[] colors = new Color[vCount];
            int[] tris = new int[OuterBorderSteps * 6];
            Color inkCol = HexColor("#242228");

            for (int i = 0; i <= OuterBorderSteps; i++)
            {
                colors[i * 2] = inkCol;
                colors[i * 2 + 1] = inkCol;
            }
            for (int i = 0; i < OuterBorderSteps; i++)
            {
                int a = i * 2;
                int b = a + 1;
                int c = a + 2;
                int d = a + 3;
                int ti = i * 6;
                tris[ti] = a; tris[ti + 1] = c; tris[ti + 2] = b;
                tris[ti + 3] = b; tris[ti + 4] = c; tris[ti + 5] = d;
            }

            mesh.vertices = outerBorderVerts;
            mesh.colors = colors;
            mesh.triangles = tris;
            outerBorderMesh = mesh;
            runtimeAssets.Add(mesh);
            mf.sharedMesh = mesh;

            UpdateOuterBorderWave(0f);
        }

        private void UpdateOuterBorderWave(float now)
        {
            if (outerBorderMesh == null || outerBorderVerts == null) return;
            float baseR = V4PoisonRingPlanner.WorldRadius;
            float halfW = 0.55f;
            for (int i = 0; i <= OuterBorderSteps; i++)
            {
                float ang = i * (Mathf.PI * 2f / OuterBorderSteps);
                float wave = Mathf.Sin(ang * 12f + now * 1.8f) * 0.55f;
                float rIn = baseR + wave - halfW;
                float rOut = baseR + wave + halfW;
                float c = Mathf.Cos(ang);
                float s = Mathf.Sin(ang);
                outerBorderVerts[i * 2] = new Vector3(c * rIn, 0.034f, s * rIn);
                outerBorderVerts[i * 2 + 1] = new Vector3(c * rOut, 0.034f, s * rOut);
            }
            outerBorderMesh.vertices = outerBorderVerts;
            outerBorderMesh.RecalculateBounds();
        }

        private SectorShrinkVisual CreateSectorShrinkVisual(Transform parent, string regionId, float startRad, float endRad, float midRad)
        {
            SectorShrinkVisual vis = new SectorShrinkVisual
            {
                StartRad = startRad,
                EndRad = endRad,
                MidRad = midRad
            };

            // 1. 预警红边（queue=1960, 朱砂红 #c93b2b 外弧+两侧警示线）
            GameObject warnRoot = new GameObject("WarnOutline_" + regionId);
            warnRoot.transform.SetParent(parent, false);
            Material warnMat = CreateGroundVertexColorMaterial(1960, null);
            Color warnCol = new Color(0.79f, 0.23f, 0.17f, 0.72f);
            CreateArcStrip("WarnOuterArc", warnRoot.transform, 0.068f,
                V4PoisonRingPlanner.WorldRadius - 1.6f, V4PoisonRingPlanner.WorldRadius, startRad, endRad, SectorArcSteps, warnCol, warnMat);
            CreateRadialLineStrip("WarnSideA", warnRoot.transform, 0.068f,
                V4PoisonRingPlanner.CenterSafeRadius, V4PoisonRingPlanner.WorldRadius, startRad + 0.008f, 0.7f, warnCol, warnMat);
            CreateRadialLineStrip("WarnSideB", warnRoot.transform, 0.068f,
                V4PoisonRingPlanner.CenterSafeRadius, V4PoisonRingPlanner.WorldRadius, endRad - 0.008f, 0.7f, warnCol, warnMat);
            warnRoot.SetActive(false);
            vis.WarnOutlineGo = warnRoot;

            // 2. 渐进纸白褪稿带（queue=1970，3 径向顶点环实现柔和纸白渐变 #faf7f0）
            GameObject bleachGo = new GameObject("ProgressiveBleach_" + regionId);
            bleachGo.transform.SetParent(parent, false);
            MeshFilter bmf = bleachGo.AddComponent<MeshFilter>();
            MeshRenderer bmr = bleachGo.AddComponent<MeshRenderer>();
            bmr.sharedMaterial = CreateGroundVertexColorMaterial(1970, null);

            int cols = SectorArcSteps + 1;
            int rows = 3; // 0: inner feather (alpha 0), 1: safeR edge (alpha 0.72), 2: WorldRadius (alpha 0.96)
            vis.BleachVerts = new Vector3[cols * rows];
            vis.BleachColors = new Color[cols * rows];
            int[] bTris = new int[SectorArcSteps * (rows - 1) * 6];
            Color paperWhite = HexColor("#faf7f0");
            for (int c = 0; c < cols; c++)
            {
                vis.BleachColors[c] = new Color(paperWhite.r, paperWhite.g, paperWhite.b, 0.00f);
                vis.BleachColors[cols + c] = new Color(paperWhite.r, paperWhite.g, paperWhite.b, 0.74f);
                vis.BleachColors[cols * 2 + c] = new Color(paperWhite.r, paperWhite.g, paperWhite.b, 0.97f);
            }
            int ti = 0;
            for (int r = 0; r < rows - 1; r++)
            {
                for (int c = 0; c < SectorArcSteps; c++)
                {
                    int i0 = r * cols + c;
                    int i1 = i0 + 1;
                    int i2 = (r + 1) * cols + c;
                    int i3 = i2 + 1;
                    bTris[ti++] = i0; bTris[ti++] = i1; bTris[ti++] = i2;
                    bTris[ti++] = i1; bTris[ti++] = i3; bTris[ti++] = i2;
                }
            }
            vis.BleachMesh = new Mesh { name = "BleachWedge_" + regionId };
            vis.BleachMesh.vertices = vis.BleachVerts;
            vis.BleachMesh.colors = vis.BleachColors;
            vis.BleachMesh.triangles = bTris;
            runtimeAssets.Add(vis.BleachMesh);
            bmf.sharedMesh = vis.BleachMesh;
            bleachGo.SetActive(false);
            vis.BleachGo = bleachGo;

            // 3. 波浪前沿朱砂微光带（queue=1980, rgba(201,59,43,0.38)）
            vis.FrontierGlowGo = CreateDynamicArcStrip("FrontierCrimsonGlow_" + regionId, parent, 1980,
                new Color(0.79f, 0.23f, 0.17f, 0.42f), out vis.FrontierGlowMesh, out vis.FrontierGlowVerts);
            vis.FrontierGlowGo.SetActive(false);

            // 4. 波浪墨黑前沿线（queue=1985, #242228）
            vis.FrontierInkGo = CreateDynamicArcStrip("FrontierInkWave_" + regionId, parent, 1985,
                HexColor("#242228"), out vis.FrontierInkMesh, out vis.FrontierInkVerts);
            vis.FrontierInkGo.SetActive(false);

            // 5. 4 只漂浮白纸蝴蝶
            Material wingMat = CreateLitColorMaterial(HexColor("#fdfbf5"), 0.02f, 0.15f, new Color(0.10f, 0.10f, 0.10f));
            for (int b = 0; b < 4; b++)
            {
                GameObject bf = new GameObject("PaperButterfly_" + b);
                bf.transform.SetParent(parent, false);
                GameObject wL = CreateBox("WingL", bf.transform, new Vector3(-0.24f, 0f, 0f), new Vector3(0.42f, 0.04f, 0.28f), wingMat, false);
                wL.transform.localRotation = Quaternion.Euler(0f, 0f, 22f);
                GameObject wR = CreateBox("WingR", bf.transform, new Vector3(0.24f, 0f, 0f), new Vector3(0.42f, 0.04f, 0.28f), wingMat, false);
                wR.transform.localRotation = Quaternion.Euler(0f, 0f, -22f);
                bf.SetActive(false);
                vis.Butterflies.Add(bf.transform);
            }

            return vis;
        }

        private void UpdateProgressiveBleachWedge(SectorShrinkVisual vis, float safeR, float progress)
        {
            int cols = SectorArcSteps + 1;
            float outerR = V4PoisonRingPlanner.WorldRadius;
            float featherR = progress >= 0.995f
                ? V4PoisonRingPlanner.CenterSafeRadius
                : Mathf.Max(V4PoisonRingPlanner.CenterSafeRadius, safeR - 6.5f);
            float midR = progress >= 0.995f
                ? V4PoisonRingPlanner.CenterSafeRadius
                : Mathf.Clamp(safeR + 1.2f, V4PoisonRingPlanner.CenterSafeRadius, outerR);

            Color paperWhite = HexColor("#faf7f0");
            float innerAlpha = progress >= 0.995f ? 0.96f : 0.00f;

            for (int c = 0; c < cols; c++)
            {
                float t = c / (float)SectorArcSteps;
                float ang = Mathf.Lerp(vis.StartRad, vis.EndRad, t);
                float cs = Mathf.Cos(ang);
                float sn = Mathf.Sin(ang);

                vis.BleachVerts[c] = new Vector3(cs * featherR, 0.082f, sn * featherR);
                vis.BleachVerts[cols + c] = new Vector3(cs * midR, 0.082f, sn * midR);
                vis.BleachVerts[cols * 2 + c] = new Vector3(cs * outerR, 0.082f, sn * outerR);
                vis.BleachColors[c] = new Color(paperWhite.r, paperWhite.g, paperWhite.b, innerAlpha);
            }

            vis.BleachMesh.vertices = vis.BleachVerts;
            vis.BleachMesh.colors = vis.BleachColors;
            vis.BleachMesh.RecalculateBounds();
        }

        private void UpdateWavyFrontierArc(SectorShrinkVisual vis, float safeR, float now)
        {
            for (int c = 0; c <= SectorArcSteps; c++)
            {
                float t = c / (float)SectorArcSteps;
                float ang = Mathf.Lerp(vis.StartRad, vis.EndRad, t);
                float ripple = Mathf.Sin(ang * 18f + now * 3.8f) * 0.65f;
                float rCenter = Mathf.Clamp(safeR + ripple, V4PoisonRingPlanner.CenterSafeRadius + 0.4f, V4PoisonRingPlanner.WorldRadius);
                float cs = Mathf.Cos(ang);
                float sn = Mathf.Sin(ang);

                // 朱砂微光宽带
                float gIn = Mathf.Max(V4PoisonRingPlanner.CenterSafeRadius, rCenter - 1.15f);
                float gOut = Mathf.Min(V4PoisonRingPlanner.WorldRadius, rCenter + 1.15f);
                vis.FrontierGlowVerts[c * 2] = new Vector3(cs * gIn, 0.092f, sn * gIn);
                vis.FrontierGlowVerts[c * 2 + 1] = new Vector3(cs * gOut, 0.092f, sn * gOut);

                // 墨黑锐利波边
                float iIn = Mathf.Max(V4PoisonRingPlanner.CenterSafeRadius, rCenter - 0.34f);
                float iOut = Mathf.Min(V4PoisonRingPlanner.WorldRadius, rCenter + 0.34f);
                vis.FrontierInkVerts[c * 2] = new Vector3(cs * iIn, 0.100f, sn * iIn);
                vis.FrontierInkVerts[c * 2 + 1] = new Vector3(cs * iOut, 0.100f, sn * iOut);
            }

            vis.FrontierGlowMesh.vertices = vis.FrontierGlowVerts;
            vis.FrontierGlowMesh.RecalculateBounds();
            vis.FrontierInkMesh.vertices = vis.FrontierInkVerts;
            vis.FrontierInkMesh.RecalculateBounds();
        }

        private void BuildSectorStorybookProps(Transform parent, string regionId, float startRad, float endRad, System.Random rng)
        {
            float marginAng = 0.07f;
            Material ivoryMat = CreateLitColorMaterial(HexColor("#f6efe0"), 0.05f, 0.25f, Color.black);
            Material boneEdgeMat = CreateLitColorMaterial(HexColor("#7d6348"), 0.10f, 0.25f, Color.black);
            Material warmGlowMat = CreateLitColorMaterial(HexColor("#f2ca52"), 0.2f, 0.6f, HexColor("#997a18"));
            Material lotusMat = CreateLitColorMaterial(HexColor("#5d9b8e"), 0.06f, 0.25f, Color.black);
            Material pinkMat = CreateLitColorMaterial(HexColor("#e5989b"), 0.05f, 0.30f, Color.black);
            Material steleMat = CreateLitColorMaterial(HexColor("#f4efe2"), 0.06f, 0.25f, Color.black);
            Material ribbonMat = CreateLitColorMaterial(HexColor("#e5b84b"), 0.15f, 0.5f, HexColor("#7a5a10"));
            Material leafMat = CreateLitColorMaterial(HexColor("#4c8c5e"), 0.06f, 0.25f, Color.black);
            Material flowerMat = CreateLitColorMaterial(HexColor("#e06377"), 0.08f, 0.35f, Color.black);
            Material kilnMat = CreateLitColorMaterial(HexColor("#4d3c3a"), 0.18f, 0.35f, Color.black);
            Material magmaMat = CreateLitColorMaterial(HexColor("#f2a649"), 0.20f, 0.65f, HexColor("#b85814"));
            Material iceMat = CreateLitColorMaterial(HexColor("#b6e0f5"), 0.18f, 0.78f, HexColor("#2d5a78"));
            Material pageMat = CreateLitColorMaterial(HexColor("#fdfbf5"), 0.04f, 0.20f, Color.black);

            for (int i = 0; i < 18; i++)
            {
                float tAng = (float)rng.NextDouble();
                float ang = Mathf.Lerp(startRad + marginAng, endRad - marginAng, tAng);
                float r = 21f + (float)rng.NextDouble() * 76f;
                Vector3 pos = new Vector3(Mathf.Cos(ang) * r, 0f, Mathf.Sin(ang) * r);
                float s = 0.80f + (float)rng.NextDouble() * 0.50f;
                int kind = i % 3;

                if (regionId == "region_bone_wastes")
                {
                    // 枯骨荒原：骨瓷肋骨拱 + 发光骨灯
                    GameObject prop = new GameObject("BoneArch_" + i);
                    prop.transform.SetParent(parent, false);
                    prop.transform.position = pos;
                    prop.transform.localScale = Vector3.one * s;
                    prop.transform.rotation = Quaternion.Euler(0f, (float)(rng.NextDouble() * 360.0), 0f);
                    CreateBox("RibL", prop.transform, new Vector3(-0.9f, 1.3f, 0f), new Vector3(0.32f, 2.6f, 0.42f), ivoryMat, false)
                        .transform.localRotation = Quaternion.Euler(0f, 0f, -18f);
                    CreateBox("RibR", prop.transform, new Vector3(0.9f, 1.3f, 0f), new Vector3(0.32f, 2.6f, 0.42f), ivoryMat, false)
                        .transform.localRotation = Quaternion.Euler(0f, 0f, 18f);
                    CreateBox("ArchTop", prop.transform, new Vector3(0f, 2.5f, 0f), new Vector3(1.5f, 0.28f, 0.40f), boneEdgeMat, false);
                    if (kind == 0)
                    {
                        CreateSphere("BoneLantern", prop.transform, new Vector3(0f, 1.85f, 0f), new Vector3(0.55f, 0.65f, 0.55f), warmGlowMat, false);
                    }
                }
                else if (regionId == "region_mist_swamp")
                {
                    // 迷雾沼泽：翡翠莲叶 + 粉荷苞
                    GameObject pad = CreateCylinder("LotusPad_" + i, parent, pos + new Vector3(0f, 0.10f, 0f),
                        new Vector3(2.8f * s, 0.08f, 2.3f * s), lotusMat, false);
                    pad.transform.rotation = Quaternion.Euler(0f, (float)(rng.NextDouble() * 360.0), 0f);
                    if (kind == 0)
                    {
                        CreateSphere("LotusBud_" + i, parent, pos + new Vector3(0.3f * s, 0.42f, 0f),
                            new Vector3(0.62f * s, 0.55f * s, 0.62f * s), pinkMat, false);
                    }
                }
                else if (regionId == "region_wind_highland")
                {
                    // 风蚀高地：千页风碑 + 纸鸢金丝带
                    GameObject prop = new GameObject("WindStele_" + i);
                    prop.transform.SetParent(parent, false);
                    prop.transform.position = pos;
                    prop.transform.localScale = Vector3.one * s;
                    CreateBox("SteleBody", prop.transform, new Vector3(0f, 1.8f, 0f), new Vector3(0.95f, 3.6f, 0.55f), steleMat, true);
                    GameObject ribbon = CreateBox("KiteRibbon", prop.transform, new Vector3(1.2f, 3.0f, 0f), new Vector3(2.0f, 0.18f, 0.14f), ribbonMat, false);
                    ribbon.transform.localRotation = Quaternion.Euler(0f, 0f, -12f);
                }
                else if (regionId == "region_blight_woods")
                {
                    // 腐化林地：立体翻翻书花与金蕊
                    GameObject prop = new GameObject("PopupFlower_" + i);
                    prop.transform.SetParent(parent, false);
                    prop.transform.position = pos;
                    prop.transform.localScale = Vector3.one * s;
                    CreateCylinder("LeafBush", prop.transform, new Vector3(0f, 0.45f, 0f), new Vector3(2.0f, 0.45f, 2.0f), leafMat, false);
                    CreateSphere("Bloom", prop.transform, new Vector3(0f, 1.15f, 0f), new Vector3(0.95f, 0.72f, 0.95f),
                        kind == 0 ? flowerMat : warmGlowMat, false);
                }
                else if (regionId == "region_scorch_volcano")
                {
                    // 焦土火山：黑陶窑顶与熔金裂纹
                    GameObject prop = new GameObject("BlackKiln_" + i);
                    prop.transform.SetParent(parent, false);
                    prop.transform.position = pos;
                    prop.transform.localScale = Vector3.one * s;
                    CreateCylinder("KilnBase", prop.transform, new Vector3(0f, 1.1f, 0f), new Vector3(2.4f, 1.1f, 2.4f), kilnMat, true);
                    CreateCylinder("KilnTop", prop.transform, new Vector3(0f, 2.3f, 0f), new Vector3(1.2f, 0.75f, 1.2f), kilnMat, false);
                    CreateBox("MoltenCrack", prop.transform, new Vector3(0f, 1.1f, 1.1f), new Vector3(0.24f, 1.5f, 0.24f), magmaMat, false);
                }
                else
                {
                    // 极寒冰原：冰晶与冻在冰里的纸页
                    GameObject prop = new GameObject("IceCrystal_" + i);
                    prop.transform.SetParent(parent, false);
                    prop.transform.position = pos;
                    prop.transform.localScale = Vector3.one * s;
                    GameObject crystal = CreateBox("CrystalShard", prop.transform, new Vector3(0f, 1.7f, 0f), new Vector3(1.35f, 3.4f, 1.1f), iceMat, true);
                    crystal.transform.localRotation = Quaternion.Euler(0f, 35f, 10f);
                    CreateBox("FrozenPage", prop.transform, new Vector3(0f, 1.5f, 0.62f), new Vector3(0.72f, 0.96f, 0.10f), pageMat, false);
                }
            }
        }

        private void BuildPoiLandmark(V4PointOfInterest poi, V4OpenWorldSession session, AssetCatalog catalog)
        {
            Vector3 pos = new Vector3(poi.Position.X, 0f, poi.Position.Z);
            GameObject go = new GameObject(poi.PoiId);
            go.transform.SetParent(worldRoot.transform, false);
            go.transform.position = pos;

            V4RegionRuntimeState reg = session.RingPlanner.GetRegionState(poi.RegionId);
            V4Element regElem = reg != null ? reg.Def.BiomeElement : V4Element.Fire;

            if (poi.Kind == V4PoiKind.Shop)
            {
                // 行脚书车 + 红纸篷顶 + 墨雀灯 + 绘本原住民 NPC
                Material woodMat = CreateLitColorMaterial(HexColor("#8c5e3c"), 0.12f, 0.28f, Color.black);
                Material canopyMat = CreateLitColorMaterial(HexColor("#d84b3a"), 0.08f, 0.28f, Color.black);
                Material lanternMat = CreateLitColorMaterial(HexColor("#f2c45a"), 0.30f, 0.72f, HexColor("#b88618"));

                CreateBox("CartBody", go.transform, new Vector3(0f, 0.72f, 0f), new Vector3(3.4f, 1.1f, 2.2f), woodMat, true);
                CreateBox("CartCanopy", go.transform, new Vector3(0f, 2.35f, 0f), new Vector3(4.0f, 0.28f, 2.7f), canopyMat, false);
                CreateCylinder("PoleL", go.transform, new Vector3(-1.5f, 1.6f, 0.9f), new Vector3(0.14f, 0.9f, 0.14f), woodMat, false);
                CreateCylinder("PoleR", go.transform, new Vector3(1.5f, 1.6f, 0.9f), new Vector3(0.14f, 0.9f, 0.14f), woodMat, false);
                CreateCylinder("PoleL2", go.transform, new Vector3(-1.5f, 1.6f, -0.9f), new Vector3(0.14f, 0.9f, 0.14f), woodMat, false);
                CreateCylinder("PoleR2", go.transform, new Vector3(1.5f, 1.6f, -0.9f), new Vector3(0.14f, 0.9f, 0.14f), woodMat, false);

                GameObject lantern = CreateSphere("InkSparrowLantern", go.transform, new Vector3(2.2f, 2.25f, 0.7f), new Vector3(0.75f, 0.85f, 0.75f), lanternMat, false);
                shopLanternByRegion[poi.RegionId] = lantern;

                // 书车旁的六境原住民小巧身影
                Material cloakMat = CreateLitColorMaterial(GetBiomeAccentColor(poi.RegionId), 0.06f, 0.25f, Color.black);
                Material faceMat = CreateLitColorMaterial(HexColor("#fae8d4"), 0.04f, 0.20f, Color.black);
                GameObject npc = new GameObject("ResidentNpc");
                npc.transform.SetParent(go.transform, false);
                npc.transform.localPosition = new Vector3(3.2f, 0f, -0.8f);
                CreateCylinder("Cloak", npc.transform, new Vector3(0f, 0.65f, 0f), new Vector3(0.85f, 0.65f, 0.85f), cloakMat, false);
                CreateSphere("Head", npc.transform, new Vector3(0f, 1.55f, 0f), new Vector3(0.72f, 0.72f, 0.72f), faceMat, false);
            }
            else if (poi.Kind == V4PoiKind.LawAltar)
            {
                // 六色元素祭坛（圆形印台 + 浮空元素晶石）
                Color elCol = GetElementAccentColor(regElem);
                Material stoneMat = CreateLitColorMaterial(HexColor("#f0e8d8"), 0.08f, 0.24f, Color.black);
                Material crystalMat = CreateLitColorMaterial(elCol, 0.22f, 0.70f, elCol * 0.70f);

                CreateFlatDisc("AltarBaseRing", go.transform, new Vector3(0f, 0.054f, 0f), 3.6f, 28,
                    new Color(elCol.r, elCol.g, elCol.b, 0.35f), CreateGroundVertexColorMaterial(1952, null));
                CreateCylinder("AltarPlinth", go.transform, new Vector3(0f, 0.35f, 0f), new Vector3(4.2f, 0.35f, 4.2f), stoneMat, false);
                GameObject crystal = CreateBox("AltarCrystal", go.transform, new Vector3(0f, 2.25f, 0f), new Vector3(1.1f, 2.0f, 1.1f), crystalMat, false);
                crystal.transform.localRotation = Quaternion.Euler(20f, 45f, 20f);
                altarGlowByRegion[poi.RegionId] = crystal.GetComponent<Renderer>();
            }
            else
            {
                // 精英营地（朱红圆环 + 战旗）
                CreateRingStrip("EliteRing", go.transform, new Vector3(0f, 0.054f, 0f), 3.0f, 3.35f, 28,
                    HexColor("#c93b2b"), CreateGroundVertexColorMaterial(1952, null));
                Material poleMat = CreateLitColorMaterial(HexColor("#3b2617"), 0.10f, 0.25f, Color.black);
                Material bannerMat = CreateLitColorMaterial(HexColor("#c93b2b"), 0.10f, 0.35f, HexColor("#5e1410"));
                CreateCylinder("ElitePole", go.transform, new Vector3(0f, 1.9f, 0f), new Vector3(0.20f, 1.9f, 0.20f), poleMat, false);
                CreateBox("EliteBanner", go.transform, new Vector3(0.75f, 2.85f, 0f), new Vector3(1.45f, 1.05f, 0.12f), bannerMat, false);
            }
        }

        private void SpawnCampMonsters(V4CampRuntime camp, int currentDay, V4CombatPoolManager pool)
        {
            int count = camp.IsEliteCamp ? 1 : 3;
            camp.IsSpawned = true;
            camp.RemainingAlive = count;

            float dayScale = 1f + (currentDay - 1) * 0.40f;
            for (int i = 0; i < count; i++)
            {
                float angle = (i / (float)count) * Mathf.PI * 2f;
                Vector3 offset = camp.IsEliteCamp ? Vector3.zero : new Vector3(Mathf.Cos(angle) * 3.8f, 0f, Mathf.Sin(angle) * 3.8f);
                string mobName, visualId;
                bool ranged;
                ResolveRegionMobProfile(camp.RegionId, camp.IsEliteCamp, out mobName, out visualId, out ranged);

                float hp = (camp.IsEliteCamp ? 195f : 56f) * dayScale;
                float speed = camp.IsEliteCamp ? 3.5f : (ranged ? 3.1f : 3.8f);
                float dmg = (camp.IsEliteCamp ? 14f : 7f) * dayScale;
                float range = ranged ? 11.5f : (camp.IsEliteCamp ? 2.6f : 1.9f);
                float cd = ranged ? 1.85f : 1.15f;

                pool.SpawnEnemy(
                    camp.IsEliteCamp ? V4EnemyTier.Elite : V4EnemyTier.Normal,
                    camp.RegionId,
                    camp.CampId,
                    mobName,
                    visualId,
                    camp.BiomeElement,
                    hp, speed, dmg, range, cd, ranged,
                    camp.Center + offset);
            }
        }

        private static void ResolveRegionMobProfile(string regionId, bool isElite, out string name, out string visualId, out bool ranged)
        {
            if (regionId == "region_bone_wastes")
            {
                name = isElite ? "枯骨大君" : "骨兵";
                visualId = "enemy_melee_goblin";
                ranged = false;
            }
            else if (regionId == "region_mist_swamp")
            {
                name = isElite ? "雾影行者" : "铃蛙";
                visualId = "enemy_ranged_cultist";
                ranged = !isElite;
            }
            else if (regionId == "region_scorch_volcano")
            {
                name = isElite ? "火鸣萨满" : "窑心傀儡";
                visualId = "enemy_charger_boar";
                ranged = isElite;
            }
            else if (regionId == "region_wind_highland")
            {
                name = isElite ? "风啸领主" : "风哨弓手";
                visualId = "enemy_ranged_cultist";
                ranged = true;
            }
            else if (regionId == "region_blight_woods")
            {
                name = isElite ? "雷藤树妖" : "棘甲虫";
                visualId = "enemy_charger_boar";
                ranged = false;
            }
            else
            {
                name = isElite ? "霜咏大祭司" : "冰甲守卫";
                visualId = "enemy_frost_guard";
                ranged = isElite;
            }
        }

        // ==================== 零 Z-Fighting 程序化扇区/平面几何体 ====================

        private GameObject CreateGradientSectorWedge(
            string name,
            Transform parent,
            float y,
            float innerR,
            float outerR,
            float startRad,
            float endRad,
            int arcSteps,
            Color innerColor,
            Color outerColor,
            Material mat)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            MeshFilter mf = go.AddComponent<MeshFilter>();
            MeshRenderer mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;

            float[] rings = { innerR, Mathf.Lerp(innerR, outerR, 0.24f), Mathf.Lerp(innerR, outerR, 0.62f), outerR };
            Color[] ringCols = { innerColor, outerColor, outerColor, outerColor };

            int cols = arcSteps + 1;
            int rows = rings.Length;
            Vector3[] verts = new Vector3[cols * rows];
            Vector2[] uvs = new Vector2[cols * rows];
            Color[] colors = new Color[cols * rows];
            int[] tris = new int[arcSteps * (rows - 1) * 6];

            for (int r = 0; r < rows; r++)
            {
                float rad = rings[r];
                Color col = ringCols[r];
                for (int c = 0; c < cols; c++)
                {
                    float t = c / (float)arcSteps;
                    float ang = Mathf.Lerp(startRad, endRad, t);
                    float x = Mathf.Cos(ang) * rad;
                    float z = Mathf.Sin(ang) * rad;
                    int idx = r * cols + c;
                    verts[idx] = new Vector3(x, y, z);
                    uvs[idx] = new Vector2(x * 0.08f, z * 0.08f);
                    colors[idx] = col;
                }
            }

            int ti = 0;
            for (int r = 0; r < rows - 1; r++)
            {
                for (int c = 0; c < arcSteps; c++)
                {
                    int i0 = r * cols + c;
                    int i1 = i0 + 1;
                    int i2 = (r + 1) * cols + c;
                    int i3 = i2 + 1;
                    // +Y 朝上绕序：startRad→endRad 为逆时针 (+CCW)，外扩 (+R)，CCW × Outward = +Y
                    tris[ti++] = i0; tris[ti++] = i1; tris[ti++] = i2;
                    tris[ti++] = i1; tris[ti++] = i3; tris[ti++] = i2;
                }
            }

            Mesh mesh = new Mesh { name = name + "_Mesh" };
            mesh.vertices = verts;
            mesh.uv = uvs;
            mesh.colors = colors;
            mesh.triangles = tris;
            mesh.RecalculateNormals();
            runtimeAssets.Add(mesh);
            mf.sharedMesh = mesh;
            return go;
        }

        private GameObject CreateArcStrip(
            string name,
            Transform parent,
            float y,
            float innerR,
            float outerR,
            float startRad,
            float endRad,
            int steps,
            Color color,
            Material mat)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            MeshFilter mf = go.AddComponent<MeshFilter>();
            MeshRenderer mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;

            int vCount = (steps + 1) * 2;
            Vector3[] verts = new Vector3[vCount];
            Color[] colors = new Color[vCount];
            int[] tris = new int[steps * 6];

            for (int i = 0; i <= steps; i++)
            {
                float t = i / (float)steps;
                float ang = Mathf.Lerp(startRad, endRad, t);
                float c = Mathf.Cos(ang);
                float s = Mathf.Sin(ang);
                verts[i * 2] = new Vector3(c * innerR, y, s * innerR);
                verts[i * 2 + 1] = new Vector3(c * outerR, y, s * outerR);
                colors[i * 2] = color;
                colors[i * 2 + 1] = color;
            }
            for (int i = 0; i < steps; i++)
            {
                int a = i * 2;
                int b = a + 1;
                int c = a + 2;
                int d = a + 3;
                int ti = i * 6;
                tris[ti] = a; tris[ti + 1] = c; tris[ti + 2] = b;
                tris[ti + 3] = b; tris[ti + 4] = c; tris[ti + 5] = d;
            }

            Mesh mesh = new Mesh { name = name + "_Mesh" };
            mesh.vertices = verts;
            mesh.colors = colors;
            mesh.triangles = tris;
            runtimeAssets.Add(mesh);
            mf.sharedMesh = mesh;
            return go;
        }

        private GameObject CreateDynamicArcStrip(
            string name,
            Transform parent,
            int renderQueue,
            Color color,
            out Mesh mesh,
            out Vector3[] verts)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            MeshFilter mf = go.AddComponent<MeshFilter>();
            MeshRenderer mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = CreateGroundVertexColorMaterial(renderQueue, null);

            int vCount = (SectorArcSteps + 1) * 2;
            verts = new Vector3[vCount];
            Color[] colors = new Color[vCount];
            int[] tris = new int[SectorArcSteps * 6];
            for (int i = 0; i < vCount; i++) colors[i] = color;
            for (int i = 0; i < SectorArcSteps; i++)
            {
                int a = i * 2;
                int b = a + 1;
                int c = a + 2;
                int d = a + 3;
                int ti = i * 6;
                tris[ti] = a; tris[ti + 1] = c; tris[ti + 2] = b;
                tris[ti + 3] = b; tris[ti + 4] = c; tris[ti + 5] = d;
            }

            mesh = new Mesh { name = name + "_Mesh" };
            mesh.vertices = verts;
            mesh.colors = colors;
            mesh.triangles = tris;
            runtimeAssets.Add(mesh);
            mf.sharedMesh = mesh;
            return go;
        }

        private GameObject CreateRadialLineStrip(
            string name,
            Transform parent,
            float y,
            float rStart,
            float rEnd,
            float angleRad,
            float width,
            Color color,
            Material mat)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            MeshFilter mf = go.AddComponent<MeshFilter>();
            MeshRenderer mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;

            float dx = Mathf.Cos(angleRad);
            float dz = Mathf.Sin(angleRad);
            float px = -dz * (width * 0.5f);
            float pz = dx * (width * 0.5f);

            Vector3 v0 = new Vector3(dx * rStart - px, y, dz * rStart - pz);
            Vector3 v1 = new Vector3(dx * rStart + px, y, dz * rStart + pz);
            Vector3 v2 = new Vector3(dx * rEnd + px, y, dz * rEnd + pz);
            Vector3 v3 = new Vector3(dx * rEnd - px, y, dz * rEnd - pz);

            Mesh mesh = new Mesh { name = name + "_Mesh" };
            mesh.vertices = new[] { v0, v1, v2, v3 };
            mesh.colors = new[] { color, color, color, color };
            mesh.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            runtimeAssets.Add(mesh);
            mf.sharedMesh = mesh;
            return go;
        }

        private GameObject CreateRingStrip(
            string name,
            Transform parent,
            Vector3 localPos,
            float innerR,
            float outerR,
            int steps,
            Color color,
            Material mat)
        {
            GameObject go = CreateArcStrip(name, parent, localPos.y, innerR, outerR, 0f, Mathf.PI * 2f, steps, color, mat);
            go.transform.localPosition = new Vector3(localPos.x, 0f, localPos.z);
            return go;
        }

        private GameObject CreateFlatDisc(
            string name,
            Transform parent,
            Vector3 localPos,
            float radius,
            int segments,
            Color color,
            Material mat)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            MeshFilter mf = go.AddComponent<MeshFilter>();
            MeshRenderer mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;

            Vector3[] verts = new Vector3[segments + 1];
            Color[] colors = new Color[segments + 1];
            int[] tris = new int[segments * 3];
            verts[0] = Vector3.zero;
            colors[0] = color;

            for (int i = 0; i < segments; i++)
            {
                float ang = i * (Mathf.PI * 2f / segments);
                verts[i + 1] = new Vector3(Mathf.Cos(ang) * radius, 0f, Mathf.Sin(ang) * radius);
                colors[i + 1] = color;
                int next = (i + 1) % segments;
                tris[i * 3] = 0;
                tris[i * 3 + 1] = next + 1;
                tris[i * 3 + 2] = i + 1;
            }

            Mesh mesh = new Mesh { name = name + "_Mesh" };
            mesh.vertices = verts;
            mesh.colors = colors;
            mesh.triangles = tris;
            runtimeAssets.Add(mesh);
            mf.sharedMesh = mesh;
            return go;
        }

        private GameObject CreateFlatQuad(
            string name,
            Transform parent,
            Vector3 localPos,
            float width,
            float length,
            Color color,
            Material mat,
            float uvTiling = 1f)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            MeshFilter mf = go.AddComponent<MeshFilter>();
            MeshRenderer mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;

            float hw = width * 0.5f;
            float hl = length * 0.5f;
            Mesh mesh = new Mesh { name = name + "_Mesh" };
            mesh.vertices = new[]
            {
                new Vector3(-hw, 0f, -hl),
                new Vector3(-hw, 0f, hl),
                new Vector3(hw, 0f, hl),
                new Vector3(hw, 0f, -hl)
            };
            mesh.uv = new[]
            {
                new Vector2(0f, 0f),
                new Vector2(0f, uvTiling),
                new Vector2(uvTiling, uvTiling),
                new Vector2(uvTiling, 0f)
            };
            mesh.colors = new[] { color, color, color, color };
            mesh.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            runtimeAssets.Add(mesh);
            mf.sharedMesh = mesh;
            return go;
        }

        // ==================== 材质与精确原版配色 ====================

        private Texture2D cachedPaperFiberTex;

        private Texture2D ResolvePaperFiberTexture(AssetCatalog catalog)
        {
            if (cachedPaperFiberTex != null) return cachedPaperFiberTex;
            if (catalog != null)
            {
                Material srcMat;
                if ((catalog.TryGetMaterial("mat_paper_plains", out srcMat) || catalog.TryGetMaterial("mat_floor_plains", out srcMat))
                    && srcMat != null && srcMat.mainTexture is Texture2D existingTex)
                {
                    return existingTex;
                }
            }

            // 参照原版 render.js createPaperPattern()：生成轻量 128x128 宣纸纤维纹理（一次生成，零帧率开销）
            const int sz = 128;
            Texture2D tex = new Texture2D(sz, sz, TextureFormat.RGBA32, false);
            tex.wrapMode = TextureWrapMode.Repeat;
            tex.filterMode = FilterMode.Bilinear;
            Color32[] px = new Color32[sz * sz];
            Color32 baseC = new Color32(252, 250, 245, 255);
            for (int i = 0; i < px.Length; i++) px[i] = baseC;

            Color32 warmFiber = new Color32(236, 228, 214, 255);
            Color32 brightFiber = new Color32(255, 254, 250, 255);
            for (int i = 0; i < 160; i++)
            {
                int fx = (i * 53) % sz;
                int fy = (i * 97) % sz;
                int len = 2 + (i % 5);
                Color32 fc = (i % 2 == 0) ? warmFiber : brightFiber;
                for (int k = 0; k < len; k++)
                {
                    px[fy * sz + ((fx + k) % sz)] = fc;
                }
            }
            for (int i = 0; i < 24; i++)
            {
                int fx = (i * 37) % sz;
                int fy = (i * 61) % sz;
                int len = 6 + (i % 8);
                for (int k = 0; k < len; k++)
                {
                    px[((fy + k) % sz) * sz + fx] = warmFiber;
                }
            }
            tex.SetPixels32(px);
            tex.Apply(false);
            cachedPaperFiberTex = tex;
            runtimeAssets.Add(tex);
            return tex;
        }

        private Material CreateGroundVertexColorMaterial(int renderQueue, Texture2D mainTex)
        {
            Shader sh = Shader.Find("Sprites/Default");
            if (sh == null) sh = Shader.Find("Unlit/Transparent");
            if (sh == null) sh = Shader.Find("Standard");
            Material mat = new Material(sh);
            mat.color = Color.white;
            if (mainTex != null)
            {
                mat.mainTexture = mainTex;
            }
            mat.renderQueue = renderQueue;
            runtimeAssets.Add(mat);
            return mat;
        }

        private Material CreateTransparentUnlitMaterial(Color col, int renderQueue)
        {
            Shader sh = Shader.Find("Sprites/Default");
            if (sh == null) sh = Shader.Find("Unlit/Color");
            Material mat = new Material(sh);
            mat.color = col;
            mat.renderQueue = renderQueue;
            runtimeAssets.Add(mat);
            return mat;
        }

        private Material CreateLitColorMaterial(Color col, float metallic, float glossiness, Color emission)
        {
            Shader sh = Shader.Find("Standard");
            if (sh == null) sh = Shader.Find("Sprites/Default");
            Material mat = new Material(sh);
            mat.color = col;
            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", metallic);
            if (mat.HasProperty("_Glossiness")) mat.SetFloat("_Glossiness", glossiness);
            if (emission.maxColorComponent > 0.001f && mat.HasProperty("_EmissionColor"))
            {
                mat.EnableKeyword("_EMISSION");
                mat.SetColor("_EmissionColor", emission);
            }
            runtimeAssets.Add(mat);
            return mat;
        }

        private GameObject CreateBox(string name, Transform parent, Vector3 localPos, Vector3 scale, Material mat, bool keepCollider)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = scale;
            go.GetComponent<Renderer>().sharedMaterial = mat;
            if (!keepCollider) Object.Destroy(go.GetComponent<Collider>());
            return go;
        }

        private GameObject CreateCylinder(string name, Transform parent, Vector3 localPos, Vector3 scale, Material mat, bool keepCollider)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = scale;
            go.GetComponent<Renderer>().sharedMaterial = mat;
            if (!keepCollider) Object.Destroy(go.GetComponent<Collider>());
            return go;
        }

        private GameObject CreateSphere(string name, Transform parent, Vector3 localPos, Vector3 scale, Material mat, bool keepCollider)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = scale;
            go.GetComponent<Renderer>().sharedMaterial = mat;
            if (!keepCollider) Object.Destroy(go.GetComponent<Collider>());
            return go;
        }

        private static Color GetBiomeGroundColor(string regionId)
        {
            switch (regionId)
            {
                case "region_bone_wastes": return HexColor("#e9decb");
                case "region_mist_swamp": return HexColor("#cfe0d7");
                case "region_wind_highland": return HexColor("#dce9ee");
                case "region_blight_woods": return HexColor("#cbe0c5");
                case "region_scorch_volcano": return HexColor("#e3cfc2");
                case "region_frost_tundra": return HexColor("#d9eaf4");
                default: return HexColor("#ebe3d2");
            }
        }

        private static Color GetBiomeAccentColor(string regionId)
        {
            switch (regionId)
            {
                case "region_bone_wastes": return HexColor("#c49a6c");
                case "region_mist_swamp": return HexColor("#5d9b8e");
                case "region_wind_highland": return HexColor("#82b8d9");
                case "region_blight_woods": return HexColor("#4c8c5e");
                case "region_scorch_volcano": return HexColor("#c95c3c");
                case "region_frost_tundra": return HexColor("#69a2c9");
                default: return HexColor("#8f6d4a");
            }
        }

        private static Color GetBiomeEdgeColor(string regionId)
        {
            switch (regionId)
            {
                case "region_bone_wastes": return HexColor("#8f6d4a");
                case "region_mist_swamp": return HexColor("#3f7066");
                case "region_wind_highland": return HexColor("#5185a8");
                case "region_blight_woods": return HexColor("#2f6142");
                case "region_scorch_volcano": return HexColor("#8c3520");
                case "region_frost_tundra": return HexColor("#41658f");
                default: return HexColor("#5c4b39");
            }
        }

        private static Color GetElementAccentColor(V4Element el)
        {
            switch (el)
            {
                case V4Element.Earth: return HexColor("#b58445");
                case V4Element.Poison: return HexColor("#6ea832");
                case V4Element.Wind: return HexColor("#45a89c");
                case V4Element.Lightning: return HexColor("#8252c4");
                case V4Element.Fire: return HexColor("#e05b2b");
                case V4Element.Ice: return HexColor("#4290c9");
                default: return HexColor("#7a6852");
            }
        }

        private static Color HexColor(string hex)
        {
            Color c;
            return ColorUtility.TryParseHtmlString(hex, out c) ? c : Color.white;
        }
    }
}
