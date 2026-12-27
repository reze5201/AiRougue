using System.Collections.Generic;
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
    /// 《未竟之页》V4 彩墨立体绘本六境大平原建造器（零 Z-Fighting 真 Voronoi 拼块版 + 外围向中心渐进蚀环）：
    /// 1. 每一生态区地面按 Voronoi 中垂线精确裁剪为互不重叠的 72 边平面网格，并严格错层排布（彻底杜绝任何闪烁）；
    /// 2. 缩圈阶段，预警区内的「纸白褪稿 + 墨黑前沿波边」由外围边界平滑向区域中心实时内缩，与 Core 判定 100% 同源；
    /// 3. 中央「起笔台」、六境专属立体地标、六色元素祭坛、墨雀灯书车、昼夜光影联动与洛恩白页圆擂台。
    /// </summary>
    public sealed class V4PlainsWorldBuilder
    {
        private const float CampActivationRadius = 38f;
        private const float CampDeactivationRadius = 52f;
        private const int VoronoiSegments = 72;

        private readonly List<V4CampRuntime> camps = new List<V4CampRuntime>(32);
        private readonly List<Vector3> swampMireCenters = new List<Vector3>(8);
        private readonly List<VolcanoFissure> volcanoFissures = new List<VolcanoFissure>(8);
        private readonly Dictionary<string, RegionShrinkVisual> shrinkVisualByRegion = new Dictionary<string, RegionShrinkVisual>();
        private readonly Dictionary<string, GameObject> shopLanternByRegion = new Dictionary<string, GameObject>();
        private readonly Dictionary<string, Renderer> altarGlowByRegion = new Dictionary<string, Renderer>();
        private readonly List<Mesh> runtimeMeshes = new List<Mesh>(64);
        private readonly List<Material> runtimeMaterials = new List<Material>(64);

        private GameObject worldRoot;
        private GameObject centralNightMoonRing;
        private GameObject lornTrialArenaGo;

        private sealed class VolcanoFissure
        {
            public Vector3 Center;
            public float PhaseOffset;
            public float LastDamageAt;
            public Renderer VisualRenderer;
        }

        private sealed class RegionShrinkVisual
        {
            public float[] RadialBounds; // 72 方向 Voronoi 边界距离（与 Core 100% 同步）
            public GameObject WarnRingGo;
            public GameObject BleachBandGo;
            public Mesh BleachBandMesh;
            public Vector3[] BleachVerts;
            public GameObject FrontierRimGo;
            public Mesh FrontierRimMesh;
            public Vector3[] FrontierVerts;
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
            for (int i = 0; i < runtimeMeshes.Count; i++)
            {
                if (runtimeMeshes[i] != null) Object.Destroy(runtimeMeshes[i]);
            }
            runtimeMeshes.Clear();
            for (int i = 0; i < runtimeMaterials.Count; i++)
            {
                if (runtimeMaterials[i] != null) Object.Destroy(runtimeMaterials[i]);
            }
            runtimeMaterials.Clear();
            centralNightMoonRing = null;
            lornTrialArenaGo = null;
        }

        public GameObject BuildWorld(
            V4OpenWorldSession session,
            AssetCatalog catalog,
            int seed)
        {
            DisposeRuntimeAssets();
            camps.Clear();
            swampMireCenters.Clear();
            volcanoFissures.Clear();
            shrinkVisualByRegion.Clear();
            shopLanternByRegion.Clear();
            altarGlowByRegion.Clear();

            worldRoot = new GameObject("V4_UnfinishedPage_SixBiomes");
            System.Random rng = new System.Random(seed + 77);

            // 层级 0 (Y = -0.28f)：暖宣纸色底层平面（远低于地面，永不 Z-Fighting）
            Material baseMat = CreatePlainsMaterial(catalog, new Color(0.84f, 0.80f, 0.72f), new Vector2(44f, 44f));
            CreateFlatQuad("BasePaperPlains", worldRoot.transform, new Vector3(0f, -0.28f, 0f), 480f, 480f, baseMat);

            // 层级 1 (Y = 0.00f ~ 0.118f)：六境零重叠 Voronoi 地面 + 折边 + 渐进外围向中心蚀环 + 地标 + 营地
            IReadOnlyList<V4RegionRuntimeState> regions = session.RingPlanner.Regions;
            for (int i = 0; i < regions.Count; i++)
            {
                BuildBiomeRegion(regions[i], i, session.RingPlanner, catalog, rng);
            }

            // 层级 2 (Y = 0.032f + pathIdx*0.004f)：六境互联纸墨石径（错层平面 Quad，互不闪烁）
            BuildRegionPathways(session, catalog);

            // 层级 3 (Y = 0.13f+)：中央起笔台（摊开巨页 + 斜立石笔 + 悬垂金墨 + 入夜朱红圈月）
            BuildCentralOriginDesk(catalog);

            // 层级 4：POI 地标（墨雀灯书车 / 六色元素祭坛 / 精英活字旗）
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

            Material whitePageMat = CreateLitColorMaterial(new Color(0.97f, 0.96f, 0.93f), 0.04f, 0.18f, new Color(0.08f, 0.08f, 0.07f));
            CreateFlatDisc("WhitePageDisc", lornTrialArenaGo.transform, new Vector3(0f, 0.078f, 0f), 17f, 48, whitePageMat);

            Material goldTrimMat = CreateLitColorMaterial(new Color(0.95f, 0.78f, 0.28f), 0.35f, 0.65f, new Color(0.55f, 0.40f, 0.10f));
            V4Element[] sixElems = { V4Element.Earth, V4Element.Poison, V4Element.Wind, V4Element.Lightning, V4Element.Fire, V4Element.Ice };
            for (int i = 0; i < 6; i++)
            {
                float ang = i * 60f * Mathf.Deg2Rad;
                Vector3 pos = new Vector3(Mathf.Cos(ang) * 15.8f, 0f, Mathf.Sin(ang) * 15.8f);
                Color elCol = GetElementAccentColor(sixElems[i]);
                Material elMat = CreateLitColorMaterial(elCol, 0.15f, 0.55f, elCol * 0.65f);

                CreateCylinder("Sigil_" + i, lornTrialArenaGo.transform, pos + new Vector3(0f, 0.18f, 0f), new Vector3(2.2f, 0.15f, 2.2f), goldTrimMat, false);
                CreateCylinder("SilkThread_" + i, lornTrialArenaGo.transform, pos + new Vector3(0f, 9f, 0f), new Vector3(0.18f, 9f, 0.18f), elMat, false);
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
                    mainDir.color = new Color(1.00f, 0.96f, 0.86f);
                    mainDir.intensity = 1.30f;
                }
                RenderSettings.ambientLight = new Color(0.62f, 0.60f, 0.56f);
                if (Camera.main != null) Camera.main.backgroundColor = new Color(0.88f, 0.86f, 0.82f);
            }
            else if (isNight)
            {
                if (mainDir != null)
                {
                    mainDir.color = new Color(0.60f, 0.68f, 0.98f);
                    mainDir.intensity = 0.78f;
                }
                RenderSettings.ambientLight = new Color(0.22f, 0.24f, 0.36f);
                if (Camera.main != null) Camera.main.backgroundColor = new Color(0.08f, 0.10f, 0.18f);
            }
            else
            {
                if (mainDir != null)
                {
                    mainDir.color = new Color(1.00f, 0.94f, 0.80f);
                    mainDir.intensity = 1.18f;
                }
                RenderSettings.ambientLight = new Color(0.46f, 0.54f, 0.52f);
                if (Camera.main != null) Camera.main.backgroundColor = new Color(0.48f, 0.62f, 0.66f);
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
                if (altarGlowByRegion.TryGetValue(r.Def.Id, out altarRen) && altarRen != null && altarRen.sharedMaterial != null)
                {
                    Color col = r.AltarCompleted ? new Color(1.0f, 0.88f, 0.42f) : GetElementAccentColor(r.Def.BiomeElement);
                    altarRen.sharedMaterial.color = col;
                    altarRen.sharedMaterial.SetColor("_EmissionColor", col * (r.AltarCompleted ? 1.1f : 0.65f));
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
        /// 实时同步所有区域的预警红圈与「从外围向中心渐进内缩的纸白蚀环 + 墨黑波边」（零每帧 GC）。
        /// </summary>
        public void SyncPoisonOverlays(V4OpenWorldSession session)
        {
            if (session == null) return;
            IReadOnlyList<V4RegionRuntimeState> regions = session.RingPlanner.Regions;
            for (int i = 0; i < regions.Count; i++)
            {
                V4RegionRuntimeState r = regions[i];
                RegionShrinkVisual vis;
                if (!shrinkVisualByRegion.TryGetValue(r.Def.Id, out vis) || vis == null) continue;

                // 1. 预警红边（尚未开始推进或正在缩圈中的预警区显示）
                bool showWarn = !r.IsEliminated && r.IsWarnedForNextShrink;
                if (vis.WarnRingGo != null && vis.WarnRingGo.activeSelf != showWarn)
                {
                    vis.WarnRingGo.SetActive(showWarn);
                }

                // 2. 渐进纸白蚀环（ShrinkProgress: 0→1，从外围 r_k 向中心 0 平滑收缩！）
                float progress = r.IsEliminated ? 1f : (r.IsWarnedForNextShrink ? Mathf.Clamp01(r.ShrinkProgress) : 0f);
                bool showBleach = progress > 0.002f;
                if (vis.BleachBandGo != null && vis.BleachBandGo.activeSelf != showBleach)
                {
                    vis.BleachBandGo.SetActive(showBleach);
                }

                bool showFrontier = showBleach && progress < 0.992f;
                if (vis.FrontierRimGo != null && vis.FrontierRimGo.activeSelf != showFrontier)
                {
                    vis.FrontierRimGo.SetActive(showFrontier);
                }

                if (showBleach && Mathf.Abs(progress - vis.LastAppliedProgress) > 0.001f)
                {
                    vis.LastAppliedProgress = progress;
                    UpdateProgressiveRingGeometry(vis, progress);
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
                if (d.x * d.x + d.z * d.z <= 5.5f * 5.5f)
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

                if (f.VisualRenderer != null && f.VisualRenderer.sharedMaterial != null)
                {
                    if (erupting) f.VisualRenderer.sharedMaterial.color = new Color(1.0f, 0.32f, 0.08f, 0.84f);
                    else if (warning) f.VisualRenderer.sharedMaterial.color = new Color(0.98f, 0.72f, 0.16f, 0.54f);
                    else f.VisualRenderer.sharedMaterial.color = new Color(0.28f, 0.14f, 0.12f, 0.42f);
                }

                if (erupting && now - f.LastDamageAt >= 0.75f)
                {
                    Vector3 d = playerPos - f.Center;
                    if (d.x * d.x + d.z * d.z <= 4.6f * 4.6f)
                    {
                        f.LastDamageAt = now;
                        hitByVolcanoFire = true;
                        AiRougue.Runtime.Combat.Visual.AnimatedShaderVfx.SpawnShockwave(f.Center, 4.5f, new Color(1f, 0.45f, 0.12f, 1f), 0.30f);
                    }
                }
            }
        }

        private void BuildCentralOriginDesk(AssetCatalog catalog)
        {
            GameObject desk = new GameObject("OriginDesk_QiBiTai");
            desk.transform.SetParent(worldRoot.transform, false);
            desk.transform.position = Vector3.zero;

            Material stoneBaseMat = CreateLitColorMaterial(new Color(0.84f, 0.80f, 0.72f), 0.06f, 0.22f, Color.black);
            Material pageMat = CreateLitColorMaterial(new Color(0.98f, 0.96f, 0.90f), 0.04f, 0.20f, new Color(0.06f, 0.05f, 0.04f));
            Material goldMat = CreateLitColorMaterial(new Color(0.96f, 0.78f, 0.24f), 0.50f, 0.75f, new Color(0.55f, 0.40f, 0.08f));
            Material inkStoneMat = CreateLitColorMaterial(new Color(0.14f, 0.17f, 0.24f), 0.20f, 0.42f, Color.black);
            Material vermilionMat = CreateLitColorMaterial(new Color(0.92f, 0.16f, 0.18f), 0.15f, 0.45f, new Color(0.75f, 0.10f, 0.12f));

            // 底座抬高至 Y=0.14f 以上，完全避开所有地面与蚀环层
            CreateCylinder("DeskPlinth", desk.transform, new Vector3(0f, 0.22f, 0f), new Vector3(13.5f, 0.10f, 13.5f), stoneBaseMat, false);
            GameObject leftPage = CreateBox("OpenPage_L", desk.transform, new Vector3(-3.0f, 0.42f, 0f), new Vector3(5.6f, 0.16f, 8.0f), pageMat, false);
            leftPage.transform.localRotation = Quaternion.Euler(0f, 0f, 4f);
            GameObject rightPage = CreateBox("OpenPage_R", desk.transform, new Vector3(3.0f, 0.42f, 0f), new Vector3(5.6f, 0.16f, 8.0f), pageMat, false);
            rightPage.transform.localRotation = Quaternion.Euler(0f, 0f, -4f);
            CreateBox("BookSpine", desk.transform, new Vector3(0f, 0.38f, 0f), new Vector3(0.6f, 0.24f, 8.2f), goldMat, false);

            GameObject brushPivot = new GameObject("GiantStoneBrush");
            brushPivot.transform.SetParent(desk.transform, false);
            brushPivot.transform.localPosition = new Vector3(0f, 0.45f, 0f);
            brushPivot.transform.localRotation = Quaternion.Euler(14f, 22f, -18f);

            CreateCylinder("BrushShaft", brushPivot.transform, new Vector3(0f, 4.4f, 0f), new Vector3(0.85f, 4.2f, 0.85f), inkStoneMat, true);
            CreateCylinder("BrushCollar", brushPivot.transform, new Vector3(0f, 8.4f, 0f), new Vector3(1.15f, 0.35f, 1.15f), goldMat, false);
            CreateSphere("BrushNib", brushPivot.transform, new Vector3(0f, 9.6f, 0f), new Vector3(1.1f, 2.2f, 1.1f), pageMat, false);

            CreateSphere("GoldenInkDrop", desk.transform, new Vector3(1.8f, 11.5f, 1.2f), new Vector3(0.85f, 1.15f, 0.85f), goldMat, false);

            centralNightMoonRing = new GameObject("CrimsonAuditMoon");
            centralNightMoonRing.transform.SetParent(desk.transform, false);
            centralNightMoonRing.transform.localPosition = new Vector3(1.8f, 12.3f, 1.2f);
            for (int i = 0; i < 16; i++)
            {
                float a = i * (360f / 16f) * Mathf.Deg2Rad;
                CreateBox("MoonSeg_" + i, centralNightMoonRing.transform,
                    new Vector3(Mathf.Cos(a) * 3.8f, Mathf.Sin(a) * 3.8f, 0f),
                    new Vector3(0.95f, 0.36f, 0.36f), vermilionMat, false)
                    .transform.localRotation = Quaternion.Euler(0f, 0f, i * (360f / 16f) + 90f);
            }
            centralNightMoonRing.SetActive(false);
        }

        private void BuildRegionPathways(V4OpenWorldSession session, AssetCatalog catalog)
        {
            Material pathMat = CreatePlainsMaterial(catalog, new Color(0.92f, 0.88f, 0.78f), new Vector2(1.5f, 12f));
            IReadOnlyList<V4RegionRuntimeState> regions = session.RingPlanner.Regions;
            int pathIndex = 0;

            for (int i = 0; i < regions.Count; i++)
            {
                V4RegionDef def = regions[i].Def;
                Vector3 a = new Vector3(def.CenterX, 0f, def.CenterZ);

                for (int n = 0; n < def.Neighbors.Count; n++)
                {
                    V4RegionRuntimeState nb = session.RingPlanner.GetRegionState(def.Neighbors[n]);
                    if (nb == null || string.CompareOrdinal(def.Id, nb.Def.Id) >= 0) continue;
                    Vector3 b = new Vector3(nb.Def.CenterX, 0f, nb.Def.CenterZ);
                    // 每条路径赋予唯一错层高度，路口交叉处绝不 Z-Fighting！
                    float y = 0.028f + (pathIndex++) * 0.003f;
                    CreatePathQuad("Path_" + def.Id + "_" + nb.Def.Id, a, b, 4.2f, y, pathMat);
                }

                if (a.magnitude < 95f)
                {
                    float y = 0.028f + (pathIndex++) * 0.003f;
                    CreatePathQuad("Path_Origin_" + def.Id, Vector3.zero, a, 4.6f, y, pathMat);
                }
            }
        }

        private void CreatePathQuad(string name, Vector3 a, Vector3 b, float width, float yHeight, Material mat)
        {
            Vector3 diff = b - a;
            diff.y = 0f;
            float len = diff.magnitude;
            if (len < 1f) return;

            Vector3 mid = (a + b) * 0.5f;
            mid.y = yHeight;

            GameObject go = CreateFlatQuad(name, worldRoot.transform, mid, width, len, mat);
            go.transform.rotation = Quaternion.LookRotation(diff.normalized, Vector3.up);
        }

        private void BuildBiomeRegion(V4RegionRuntimeState regionState, int regionIndex, V4PoisonRingPlanner planner, AssetCatalog catalog, System.Random rng)
        {
            V4RegionDef def = regionState.Def;
            GameObject regionGo = new GameObject("Region_" + def.Id);
            regionGo.transform.SetParent(worldRoot.transform, false);
            regionGo.transform.position = new Vector3(def.CenterX, 0f, def.CenterZ);

            // 1. 计算 72 方向精确 Voronoi 边界距离（留 0.16m 纸折缝，确保相邻生态区 0 重叠、0 闪烁！）
            float[] radialBounds = new float[VoronoiSegments];
            for (int s = 0; s < VoronoiSegments; s++)
            {
                float ang = (s / (float)VoronoiSegments) * Mathf.PI * 2f;
                float r = planner.ComputeVoronoiBoundaryRadius(regionState, Mathf.Cos(ang), Mathf.Sin(ang));
                radialBounds[s] = Mathf.Max(4f, r - 0.16f);
            }

            // 2. 零重叠 Voronoi 生态地面网格（Y = 0.00f）
            Color biomeTint = GetBiomeGroundColor(def.BiomeElement);
            Material floorMat = CreatePlainsMaterial(catalog, biomeTint, Vector2.one);
            CreateVoronoiPolygonObject("BiomeGround_" + def.Id, regionGo.transform, 0.00f, radialBounds, floorMat, 0.11f);

            // 3. 生态纸折描边环（Y = 0.014f，仅绕 Voronoi 外缘一圈细边）
            Material edgeMat = CreateLitColorMaterial(GetBiomeAccentPropColor(def.BiomeElement), 0.05f, 0.25f, Color.black);
            CreateVoronoiAnnulusObject("BiomePaperEdge_" + def.Id, regionGo.transform, 0.014f, radialBounds, 0.982f, 1.003f, edgeMat, out _);

            Shader unlit = Shader.Find("Sprites/Default");

            // 4. 朱笔删线预警外环（Y = 0.088f，透明无 ZWrite，仅框住外围 10% 提醒玩家即将内缩）
            Material warnMat = CreateOverlayMaterial(unlit, new Color(0.94f, 0.20f, 0.16f, 0.36f), 3010);
            GameObject warnGo = CreateVoronoiAnnulusObject("ShrinkWarnRing_" + def.Id, regionGo.transform, 0.088f, radialBounds, 0.90f, 1.00f, warnMat, out _);
            warnGo.SetActive(false);

            // 5. 动态外围→中心渐进纸白蚀环（Y = 0.098f）+ 墨黑波边前沿线（Y = 0.110f）
            Material bleachMat = CreateOverlayMaterial(unlit, new Color(0.96f, 0.95f, 0.92f, 0.78f), 3020);
            Mesh bleachMesh;
            GameObject bleachGo = CreateVoronoiAnnulusObject("ProgressiveBleach_" + def.Id, regionGo.transform, 0.098f, radialBounds, 0.99f, 1.002f, bleachMat, out bleachMesh);
            bleachGo.SetActive(false);

            Material frontierMat = CreateOverlayMaterial(unlit, new Color(0.10f, 0.10f, 0.15f, 0.94f), 3030);
            Mesh frontierMesh;
            GameObject frontierGo = CreateVoronoiAnnulusObject("BleachFrontierRim_" + def.Id, regionGo.transform, 0.110f, radialBounds, 0.97f, 1.00f, frontierMat, out frontierMesh);
            frontierGo.SetActive(false);

            shrinkVisualByRegion[def.Id] = new RegionShrinkVisual
            {
                RadialBounds = radialBounds,
                WarnRingGo = warnGo,
                BleachBandGo = bleachGo,
                BleachBandMesh = bleachMesh,
                BleachVerts = bleachMesh.vertices,
                FrontierRimGo = frontierGo,
                FrontierRimMesh = frontierMesh,
                FrontierVerts = frontierMesh.vertices,
                LastAppliedProgress = -1f
            };

            // 6. 六境专属纸艺立体地标与障碍物（确保摆放在本区 Voronoi 边界以内！）
            BuildBiomeSignatureLandmarks(def, radialBounds, regionGo.transform, rng);

            // 7. 普通营地 + 精英营地
            Vector3[] normalOffsets =
            {
                new Vector3(-24f, 0f, -14f),
                new Vector3(24f, 0f, -12f),
                new Vector3(0f, 0f, 26f)
            };
            for (int c = 0; c < normalOffsets.Length; c++)
            {
                camps.Add(new V4CampRuntime
                {
                    CampId = "camp_" + def.Id + "_" + c,
                    RegionId = def.Id,
                    BiomeElement = def.BiomeElement,
                    Center = new Vector3(def.CenterX, 0f, def.CenterZ) + normalOffsets[c],
                    IsEliteCamp = false
                });
            }

            camps.Add(new V4CampRuntime
            {
                CampId = "elite_" + def.Id,
                RegionId = def.Id,
                BiomeElement = def.BiomeElement,
                Center = new Vector3(def.CenterX, 0f, def.CenterZ - 16f),
                IsEliteCamp = true
            });

            // 8. 生态特色机关（扁平圆片网格置于 Y = 0.058f，不与地面闪烁）
            if (def.Id == "region_mist_swamp")
            {
                Vector3[] mireOffsets = { new Vector3(-12f, 0f, -6f), new Vector3(14f, 0f, -8f), new Vector3(-4f, 0f, 18f) };
                for (int m = 0; m < mireOffsets.Length; m++)
                {
                    Vector3 worldPos = new Vector3(def.CenterX, 0f, def.CenterZ) + mireOffsets[m];
                    swampMireCenters.Add(worldPos);
                    Material mm = CreateOverlayMaterial(unlit, new Color(0.18f, 0.56f, 0.42f, 0.52f), 2990);
                    CreateFlatDisc("SwampSlowMire_" + m, regionGo.transform, new Vector3(mireOffsets[m].x, 0.058f, mireOffsets[m].z), 5.5f, 28, mm);
                }
            }
            else if (def.Id == "region_scorch_volcano")
            {
                Vector3[] fireOffsets = { new Vector3(-14f, 0f, -6f), new Vector3(14f, 0f, -4f), new Vector3(0f, 0f, 16f) };
                for (int f = 0; f < fireOffsets.Length; f++)
                {
                    Vector3 worldPos = new Vector3(def.CenterX, 0f, def.CenterZ) + fireOffsets[f];
                    Material fm = CreateOverlayMaterial(unlit, new Color(0.32f, 0.14f, 0.10f, 0.46f), 2990);
                    GameObject fissure = CreateFlatDisc("VolcanoFissure_" + f, regionGo.transform, new Vector3(fireOffsets[f].x, 0.058f, fireOffsets[f].z), 4.6f, 28, fm);
                    volcanoFissures.Add(new VolcanoFissure
                    {
                        Center = worldPos,
                        PhaseOffset = f * 1.8f,
                        VisualRenderer = fissure.GetComponent<Renderer>()
                    });
                }
            }
        }

        private static void UpdateProgressiveRingGeometry(RegionShrinkVisual vis, float progress01)
        {
            float innerFrac = Mathf.Clamp01(1f - progress01);
            float[] bounds = vis.RadialBounds;
            Vector3[] bVerts = vis.BleachVerts;
            Vector3[] fVerts = vis.FrontierVerts;

            for (int s = 0; s < VoronoiSegments; s++)
            {
                float ang = (s / (float)VoronoiSegments) * Mathf.PI * 2f;
                float cos = Mathf.Cos(ang);
                float sin = Mathf.Sin(ang);
                float outerR = bounds[s] + 0.18f;
                float innerR = bounds[s] * innerFrac;

                // 纸白蚀环：由外围 outerR 向中心 innerR 渐进吞没
                bVerts[s * 2] = new Vector3(cos * innerR, 0f, sin * innerR);
                bVerts[s * 2 + 1] = new Vector3(cos * outerR, 0f, sin * outerR);

                // 墨黑前沿波边：紧贴推进中的 innerR 内缘（宽 1.6m，微幅水墨波纹）
                float wave = Mathf.Sin(ang * 12f + progress01 * 18f) * 0.35f;
                float rimInner = Mathf.Max(0f, innerR - 0.55f + wave);
                float rimOuter = Mathf.Min(outerR, innerR + 1.15f + wave);
                fVerts[s * 2] = new Vector3(cos * rimInner, 0f, sin * rimInner);
                fVerts[s * 2 + 1] = new Vector3(cos * rimOuter, 0f, sin * rimOuter);
            }

            vis.BleachBandMesh.vertices = bVerts;
            vis.BleachBandMesh.RecalculateBounds();
            vis.FrontierRimMesh.vertices = fVerts;
            vis.FrontierRimMesh.RecalculateBounds();
        }

        private void BuildBiomeSignatureLandmarks(V4RegionDef def, float[] radialBounds, Transform regionParent, System.Random rng)
        {
            Material mainMat = CreateLitColorMaterial(GetBiomePropMainColor(def.BiomeElement), 0.06f, 0.24f, Color.black);
            Material accentMat = CreateLitColorMaterial(GetBiomeAccentPropColor(def.BiomeElement), 0.14f, 0.42f, GetElementAccentColor(def.BiomeElement) * 0.25f);
            Material glowMat = CreateLitColorMaterial(GetElementAccentColor(def.BiomeElement), 0.10f, 0.65f, GetElementAccentColor(def.BiomeElement) * 0.72f);

            for (int k = 0; k < 10; k++)
            {
                int seg = (k * VoronoiSegments / 10 + rng.Next(0, 4)) % VoronoiSegments;
                float ang = (seg / (float)VoronoiSegments) * Mathf.PI * 2f;
                float maxAllowed = Mathf.Max(22f, radialBounds[seg] - 6f);
                float dist = Mathf.Lerp(19f, maxAllowed, (float)rng.NextDouble());
                Vector3 pos = new Vector3(Mathf.Cos(ang) * dist, 0f, Mathf.Sin(ang) * dist);
                string obsName = "Obstacle_" + def.Id + "_" + k;

                switch (def.BiomeElement)
                {
                    case V4Element.Earth:
                        if (k % 3 == 0)
                        {
                            GameObject arch = CreateBox(obsName, regionParent, pos + new Vector3(0f, 1.7f, 0f), new Vector3(1.1f, 3.4f, 1.1f), mainMat, true);
                            CreateBox("RibTop", arch.transform, new Vector3(0.5f, 0.45f, 0f), new Vector3(2.2f, 0.18f, 0.6f), mainMat, false);
                            CreateSphere("BoneLantern", arch.transform, new Vector3(0.95f, 0.18f, 0f), new Vector3(0.55f, 0.25f, 0.55f), glowMat, false);
                        }
                        else
                        {
                            GameObject stele = CreateBox(obsName, regionParent, pos + new Vector3(0f, 1.3f, 0f), new Vector3(1.4f, 2.6f, 0.7f), mainMat, true);
                            stele.transform.localRotation = Quaternion.Euler(0f, ang * Mathf.Rad2Deg, 0f);
                            CreateBox("NameCarving", stele.transform, new Vector3(0f, 0.1f, 0f), new Vector3(0.45f, 0.55f, 1.15f), accentMat, false);
                        }
                        break;

                    case V4Element.Poison:
                        GameObject post = CreateCylinder(obsName, regionParent, pos + new Vector3(0f, 1.5f, 0f), new Vector3(0.85f, 1.5f, 0.85f), mainMat, true);
                        CreateBox("LanternSign", post.transform, new Vector3(0f, 0.85f, 0f), new Vector3(1.6f, 0.42f, 1.6f), glowMat, false);
                        CreateFlatDisc("LotusPad", regionParent, pos + new Vector3(1.8f, 0.052f, 1.1f), 1.7f, 18, accentMat);
                        break;

                    case V4Element.Wind:
                        GameObject slab = CreateBox(obsName, regionParent, pos + new Vector3(0f, 2.2f, 0f), new Vector3(1.8f, 4.4f, 0.55f), mainMat, true);
                        slab.transform.localRotation = Quaternion.Euler(0f, ang * Mathf.Rad2Deg, (k % 2 == 0 ? 6f : -6f));
                        CreateBox("KiteRibbon", slab.transform, new Vector3(0.7f, 0.35f, 0f), new Vector3(1.2f, 0.08f, 0.28f), glowMat, false);
                        break;

                    case V4Element.Lightning:
                        GameObject trunk = CreateCylinder(obsName, regionParent, pos + new Vector3(0f, 1.4f, 0f), new Vector3(1.25f, 1.4f, 1.25f), mainMat, true);
                        CreateSphere("BookFlowerCrown", trunk.transform, new Vector3(0f, 0.95f, 0f), new Vector3(2.4f, 1.1f, 2.4f), accentMat, false);
                        CreateBox("LightningVine", trunk.transform, new Vector3(0f, 0.25f, 0.55f), new Vector3(0.24f, 0.95f, 0.24f), glowMat, false);
                        break;

                    case V4Element.Fire:
                        GameObject kiln = CreateCylinder(obsName, regionParent, pos + new Vector3(0f, 1.3f, 0f), new Vector3(2.4f, 1.3f, 2.4f), mainMat, true);
                        CreateSphere("KilnDome", kiln.transform, new Vector3(0f, 0.85f, 0f), new Vector3(1.0f, 0.7f, 1.0f), mainMat, false);
                        CreateBox("KilnVent", kiln.transform, new Vector3(0f, 0.1f, 0.52f), new Vector3(0.36f, 0.45f, 0.16f), glowMat, false);
                        CreateBox("TurquoiseTrim", kiln.transform, new Vector3(0f, 0.6f, 0f), new Vector3(1.06f, 0.14f, 1.06f), accentMat, false);
                        break;

                    case V4Element.Ice:
                        GameObject spire = CreateBox(obsName, regionParent, pos + new Vector3(0f, 2.1f, 0f), new Vector3(1.35f, 4.2f, 1.35f), mainMat, true);
                        spire.transform.localRotation = Quaternion.Euler(0f, 45f, (k % 2 == 0 ? 5f : -5f));
                        CreateBox("FrozenPage", spire.transform, new Vector3(0.9f, 0.15f, 0f), new Vector3(0.75f, 0.28f, 0.08f), glowMat, false);
                        break;
                }
            }
        }

        private void BuildPoiLandmark(V4PointOfInterest poi, V4OpenWorldSession session, AssetCatalog catalog)
        {
            Vector3 worldPos = new Vector3(poi.Position.X, 0f, poi.Position.Z);
            V4RegionRuntimeState reg = session.RingPlanner.GetRegionState(poi.RegionId);
            V4Element el = reg != null ? reg.Def.BiomeElement : V4Element.Fire;

            if (poi.Kind == V4PoiKind.Shop)
            {
                GameObject shopNode = new GameObject("POI_" + poi.PoiId);
                shopNode.transform.SetParent(worldRoot.transform, false);
                shopNode.transform.position = worldPos;

                GameObject prefab;
                if (catalog != null && catalog.TryGetPrefab("prop_shop_kiosk", out prefab))
                {
                    Object.Instantiate(prefab, shopNode.transform, false);
                }
                else
                {
                    Material woodMat = CreateLitColorMaterial(new Color(0.55f, 0.36f, 0.22f), 0.05f, 0.25f, Color.black);
                    CreateBox("BookCart", shopNode.transform, new Vector3(0f, 0.8f, 0f), new Vector3(2.2f, 1.6f, 1.4f), woodMat, false);
                }

                Material lanternMat = CreateLitColorMaterial(new Color(1.0f, 0.78f, 0.26f), 0.10f, 0.80f, new Color(0.98f, 0.68f, 0.14f));
                GameObject lantern = CreateSphere("InkSparrowLantern", shopNode.transform, new Vector3(0.95f, 2.35f, 0f), new Vector3(0.52f, 0.62f, 0.52f), lanternMat, false);
                shopLanternByRegion[poi.RegionId] = lantern;
                return;
            }

            if (poi.Kind == V4PoiKind.LawAltar)
            {
                GameObject altarNode = new GameObject("POI_" + poi.PoiId);
                altarNode.transform.SetParent(worldRoot.transform, false);
                altarNode.transform.position = worldPos;

                Color elCol = GetElementAccentColor(el);
                Material elGlowMat = CreateLitColorMaterial(elCol, 0.15f, 0.70f, elCol * 0.75f);
                Material stoneMat = CreateLitColorMaterial(new Color(0.90f, 0.86f, 0.78f), 0.05f, 0.22f, Color.black);

                CreateCylinder("AltarBase", altarNode.transform, new Vector3(0f, 0.20f, 0f), new Vector3(4.2f, 0.16f, 4.2f), stoneMat, false);
                GameObject glyphCrystal = CreateBox("AltarGlyphStele", altarNode.transform, new Vector3(0f, 1.8f, 0f), new Vector3(1.1f, 2.6f, 0.45f), elGlowMat, false);
                altarGlowByRegion[poi.RegionId] = glyphCrystal.GetComponent<Renderer>();

                GameObject prefab;
                if (catalog != null && catalog.TryGetPrefab("prop_buff_altar", out prefab))
                {
                    GameObject inst = Object.Instantiate(prefab, altarNode.transform, false);
                    inst.transform.localPosition = new Vector3(0f, 0.28f, 0f);
                }
                return;
            }

            GameObject elitePrefab;
            if (catalog != null && catalog.TryGetPrefab("prop_boss_chest", out elitePrefab))
            {
                GameObject inst = Object.Instantiate(elitePrefab, worldRoot.transform, false);
                inst.name = "POI_" + poi.PoiId;
                inst.transform.position = worldPos;
                return;
            }
            Material flagMat = CreateLitColorMaterial(new Color(0.88f, 0.22f, 0.22f), 0.10f, 0.35f, new Color(0.35f, 0.06f, 0.06f));
            CreateBox("POI_" + poi.PoiId, worldRoot.transform, worldPos + new Vector3(0f, 1.2f, 0f), new Vector3(1.2f, 2.4f, 0.4f), flagMat, false);
        }

        private static void SpawnCampMonsters(V4CampRuntime camp, int currentDay, V4CombatPoolManager pool)
        {
            camp.IsSpawned = true;
            float dayScale = 1f + (currentDay - 1) * 0.45f;

            string meleeName, rangedName, eliteName, visualId;
            ResolveBiomeMonsterRoster(camp.BiomeElement, out meleeName, out rangedName, out eliteName, out visualId);

            if (camp.IsEliteCamp)
            {
                camp.RemainingAlive = 3;
                pool.SpawnEnemy(V4EnemyTier.Elite, camp.RegionId, camp.CampId, eliteName, visualId, camp.BiomeElement,
                    240f * dayScale, 3.3f, 14f * dayScale, 2.2f, 1.25f, false, camp.Center);
                pool.SpawnEnemy(V4EnemyTier.Normal, camp.RegionId, camp.CampId, rangedName, visualId, camp.BiomeElement,
                    55f * dayScale, 2.8f, 8f * dayScale, 7.5f, 1.6f, true, camp.Center + new Vector3(-3.2f, 0f, 2f));
                pool.SpawnEnemy(V4EnemyTier.Normal, camp.RegionId, camp.CampId, meleeName, visualId, camp.BiomeElement,
                    65f * dayScale, 3.6f, 9f * dayScale, 1.5f, 1.1f, false, camp.Center + new Vector3(3.2f, 0f, 2f));
            }
            else
            {
                camp.RemainingAlive = 4;
                for (int i = 0; i < 4; i++)
                {
                    bool ranged = (i == 3);
                    float ang = i * 1.57f;
                    Vector3 offset = new Vector3(Mathf.Cos(ang) * 3.5f, 0f, Mathf.Sin(ang) * 3.5f);
                    pool.SpawnEnemy(
                        V4EnemyTier.Normal,
                        camp.RegionId,
                        camp.CampId,
                        ranged ? rangedName : meleeName,
                        visualId,
                        camp.BiomeElement,
                        (ranged ? 42f : 58f) * dayScale,
                        ranged ? 2.7f : 3.5f,
                        (ranged ? 7f : 9f) * dayScale,
                        ranged ? 7.2f : 1.5f,
                        ranged ? 1.65f : 1.15f,
                        ranged,
                        camp.Center + offset);
                }
            }
        }

        private static void ResolveBiomeMonsterRoster(V4Element elem, out string meleeName, out string rangedName, out string eliteName, out string visualId)
        {
            switch (elem)
            {
                case V4Element.Earth:
                    meleeName = "骨灯兵"; rangedName = "骨灯哨"; eliteName = "牵魂牧人"; visualId = "enemy_bone_soldier"; break;
                case V4Element.Poison:
                    meleeName = "铃蛙"; rangedName = "渡雾毒蛙"; eliteName = "迷雾影行者"; visualId = "enemy_swamp_frog"; break;
                case V4Element.Wind:
                    meleeName = "风行哨兵"; rangedName = "风哨弓手"; eliteName = "千页风行精英"; visualId = "enemy_wind_archer"; break;
                case V4Element.Lightning:
                    meleeName = "棘甲虫"; rangedName = "雷藤花精"; eliteName = "繁茂庭师精"; visualId = "enemy_wood_beetle"; break;
                case V4Element.Fire:
                    meleeName = "窑心傀儡"; rangedName = "火鸣萨满"; eliteName = "千窑熔心领主"; visualId = "enemy_volcano_golem"; break;
                case V4Element.Ice:
                    meleeName = "冰甲守卫"; rangedName = "霜咏法师"; eliteName = "藏句冰原守馆人"; visualId = "enemy_frost_guard"; break;
                default:
                    meleeName = "蚀化墨兽"; rangedName = "蚀化飞墨"; eliteName = "缚句墨领主"; visualId = "enemy_melee"; break;
            }
        }

        // ==================== 零重叠平面网格构建工具 ====================

        private GameObject CreateVoronoiPolygonObject(string name, Transform parent, float yHeight, float[] radialBounds, Material mat, float uvScale)
        {
            int n = radialBounds.Length;
            Vector3[] verts = new Vector3[n + 1];
            Vector2[] uvs = new Vector2[n + 1];
            int[] tris = new int[n * 3];

            verts[0] = Vector3.zero;
            uvs[0] = Vector2.zero;

            for (int i = 0; i < n; i++)
            {
                float ang = (i / (float)n) * Mathf.PI * 2f;
                float vx = Mathf.Cos(ang) * radialBounds[i];
                float vz = Mathf.Sin(ang) * radialBounds[i];
                verts[i + 1] = new Vector3(vx, 0f, vz);
                uvs[i + 1] = new Vector2(vx * uvScale, vz * uvScale);

                int next = (i + 1) % n;
                tris[i * 3] = 0;
                tris[i * 3 + 1] = next + 1;
                tris[i * 3 + 2] = i + 1;
            }

            Mesh mesh = new Mesh { name = name + "_Mesh" };
            runtimeMeshes.Add(mesh);
            mesh.vertices = verts;
            mesh.uv = uvs;
            mesh.triangles = tris;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();

            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = new Vector3(0f, yHeight, 0f);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return go;
        }

        private GameObject CreateVoronoiAnnulusObject(
            string name,
            Transform parent,
            float yHeight,
            float[] radialBounds,
            float innerFraction,
            float outerFraction,
            Material mat,
            out Mesh mesh)
        {
            int n = radialBounds.Length;
            Vector3[] verts = new Vector3[n * 2];
            Vector2[] uvs = new Vector2[n * 2];
            int[] tris = new int[n * 6];

            for (int i = 0; i < n; i++)
            {
                float ang = (i / (float)n) * Mathf.PI * 2f;
                float cos = Mathf.Cos(ang);
                float sin = Mathf.Sin(ang);
                float rIn = radialBounds[i] * innerFraction;
                float rOut = radialBounds[i] * outerFraction;

                verts[i * 2] = new Vector3(cos * rIn, 0f, sin * rIn);
                verts[i * 2 + 1] = new Vector3(cos * rOut, 0f, sin * rOut);
                uvs[i * 2] = new Vector2(i / (float)n, 0f);
                uvs[i * 2 + 1] = new Vector2(i / (float)n, 1f);

                int next = (i + 1) % n;
                int v0 = i * 2;
                int v1 = i * 2 + 1;
                int v2 = next * 2;
                int v3 = next * 2 + 1;

                int t = i * 6;
                tris[t] = v0;
                tris[t + 1] = v2;
                tris[t + 2] = v1;
                tris[t + 3] = v1;
                tris[t + 4] = v2;
                tris[t + 5] = v3;
            }

            mesh = new Mesh { name = name + "_Mesh" };
            runtimeMeshes.Add(mesh);
            mesh.MarkDynamic();
            mesh.vertices = verts;
            mesh.uv = uvs;
            mesh.triangles = tris;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();

            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = new Vector3(0f, yHeight, 0f);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return go;
        }

        private GameObject CreateFlatQuad(string name, Transform parent, Vector3 localPos, float width, float length, Material mat)
        {
            float hw = width * 0.5f;
            float hl = length * 0.5f;
            Mesh mesh = new Mesh { name = name + "_Quad" };
            runtimeMeshes.Add(mesh);
            mesh.vertices = new[]
            {
                new Vector3(-hw, 0f, -hl),
                new Vector3(-hw, 0f, hl),
                new Vector3(hw, 0f, hl),
                new Vector3(hw, 0f, -hl)
            };
            mesh.uv = new[] { Vector2.zero, new Vector2(0f, 1f), Vector2.one, new Vector2(1f, 0f) };
            mesh.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            mesh.RecalculateNormals();

            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return go;
        }

        private GameObject CreateFlatDisc(string name, Transform parent, Vector3 localPos, float radius, int segs, Material mat)
        {
            float[] rArr = new float[segs];
            for (int i = 0; i < segs; i++) rArr[i] = radius;
            GameObject go = CreateVoronoiPolygonObject(name, parent, localPos.y, rArr, mat, 0.2f);
            go.transform.localPosition = localPos;
            return go;
        }

        private Material CreatePlainsMaterial(AssetCatalog catalog, Color tint, Vector2 tiling)
        {
            Material mat = new Material(Shader.Find("Standard"));
            runtimeMaterials.Add(mat);
            Material paperMat;
            if (catalog != null && catalog.TryGetMaterial("paper_plains_mat", out paperMat) && paperMat != null && paperMat.mainTexture != null)
            {
                mat.mainTexture = paperMat.mainTexture;
            }
            else if (catalog != null && catalog.TryGetMaterial("corridor_mat", out paperMat) && paperMat != null)
            {
                mat.mainTexture = paperMat.mainTexture;
            }
            mat.mainTextureScale = tiling;
            mat.color = tint;
            mat.SetFloat("_Metallic", 0.02f);
            mat.SetFloat("_Glossiness", 0.14f);
            return mat;
        }

        private Material CreateLitColorMaterial(Color color, float metallic, float gloss, Color emission)
        {
            Material mat = new Material(Shader.Find("Standard"));
            runtimeMaterials.Add(mat);
            mat.color = color;
            mat.SetFloat("_Metallic", metallic);
            mat.SetFloat("_Glossiness", gloss);
            if (emission.maxColorComponent > 0.001f)
            {
                mat.EnableKeyword("_EMISSION");
                mat.SetColor("_EmissionColor", emission);
            }
            return mat;
        }

        private Material CreateOverlayMaterial(Shader unlit, Color col, int renderQueue)
        {
            Material mat = new Material(unlit != null ? unlit : Shader.Find("Standard"));
            runtimeMaterials.Add(mat);
            mat.color = col;
            mat.renderQueue = renderQueue;
            return mat;
        }

        private static Color GetBiomeGroundColor(V4Element elem)
        {
            switch (elem)
            {
                case V4Element.Earth: return new Color(0.84f, 0.77f, 0.65f);
                case V4Element.Poison: return new Color(0.52f, 0.76f, 0.66f);
                case V4Element.Wind: return new Color(0.68f, 0.84f, 0.90f);
                case V4Element.Lightning: return new Color(0.50f, 0.76f, 0.56f);
                case V4Element.Fire: return new Color(0.76f, 0.46f, 0.36f);
                case V4Element.Ice: return new Color(0.74f, 0.88f, 0.96f);
                default: return new Color(0.82f, 0.78f, 0.70f);
            }
        }

        private static Color GetBiomePropMainColor(V4Element elem)
        {
            switch (elem)
            {
                case V4Element.Earth: return new Color(0.94f, 0.90f, 0.82f);
                case V4Element.Poison: return new Color(0.36f, 0.30f, 0.24f);
                case V4Element.Wind: return new Color(0.92f, 0.88f, 0.80f);
                case V4Element.Lightning: return new Color(0.34f, 0.26f, 0.20f);
                case V4Element.Fire: return new Color(0.24f, 0.21f, 0.22f);
                case V4Element.Ice: return new Color(0.64f, 0.88f, 0.98f);
                default: return Color.gray;
            }
        }

        private static Color GetBiomeAccentPropColor(V4Element elem)
        {
            switch (elem)
            {
                case V4Element.Earth: return new Color(0.58f, 0.44f, 0.54f);
                case V4Element.Poison: return new Color(0.24f, 0.62f, 0.48f);
                case V4Element.Wind: return new Color(0.88f, 0.76f, 0.42f);
                case V4Element.Lightning: return new Color(0.92f, 0.42f, 0.38f);
                case V4Element.Fire: return new Color(0.22f, 0.72f, 0.68f);
                case V4Element.Ice: return new Color(0.30f, 0.44f, 0.68f);
                default: return Color.white;
            }
        }

        private static Color GetElementAccentColor(V4Element elem)
        {
            switch (elem)
            {
                case V4Element.Earth: return new Color(0.92f, 0.74f, 0.30f);
                case V4Element.Poison: return new Color(0.55f, 0.94f, 0.34f);
                case V4Element.Wind: return new Color(0.42f, 0.96f, 0.84f);
                case V4Element.Lightning: return new Color(0.82f, 0.68f, 1.00f);
                case V4Element.Fire: return new Color(1.00f, 0.56f, 0.18f);
                case V4Element.Ice: return new Color(0.54f, 0.88f, 1.00f);
                default: return Color.white;
            }
        }

        private static GameObject CreateBox(string name, Transform parent, Vector3 localPos, Vector3 scale, Material mat, bool keepCollider)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = scale;
            if (!keepCollider)
            {
                Collider col = go.GetComponent<Collider>();
                if (col != null) Object.Destroy(col);
            }
            go.GetComponent<Renderer>().sharedMaterial = mat;
            return go;
        }

        private static GameObject CreateCylinder(string name, Transform parent, Vector3 localPos, Vector3 scale, Material mat, bool keepCollider)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = scale;
            if (!keepCollider)
            {
                Collider col = go.GetComponent<Collider>();
                if (col != null) Object.Destroy(col);
            }
            go.GetComponent<Renderer>().sharedMaterial = mat;
            return go;
        }

        private static GameObject CreateSphere(string name, Transform parent, Vector3 localPos, Vector3 scale, Material mat, bool keepCollider)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = scale;
            if (!keepCollider)
            {
                Collider col = go.GetComponent<Collider>();
                if (col != null) Object.Destroy(col);
            }
            go.GetComponent<Renderer>().sharedMaterial = mat;
            return go;
        }
    }
}
