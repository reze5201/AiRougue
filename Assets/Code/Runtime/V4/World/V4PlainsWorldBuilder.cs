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
    /// V4 大平原六生态区 / 3 区 MVP 场景建造器：
    /// 1. 铺设带 Art Pack 1 石砖纹理与生态色调的无缝大平原地面；
    /// 2. 放置商店台、法则祭坛、精英营地与自然障碍物（命名 Obstacle_* 供敌人局部避障转向）；
    /// 3. 按距离玩家 <= 38m 流式激活/休眠营地怪群，保证 360m 大平原流畅 60 FPS；
    /// 4. 淘汰区域自动覆盖紫色毒雾滤罩，直观显示安全区边界。
    /// </summary>
    public sealed class V4PlainsWorldBuilder
    {
        private const float CampActivationRadius = 38f;
        private const float CampDeactivationRadius = 52f;

        private readonly List<V4CampRuntime> camps = new List<V4CampRuntime>(32);
        private readonly List<Vector3> swampMireCenters = new List<Vector3>(8);
        private readonly List<VolcanoFissure> volcanoFissures = new List<VolcanoFissure>(8);
        private readonly Dictionary<string, GameObject> poisonOverlayByRegion = new Dictionary<string, GameObject>();
        private readonly Dictionary<string, GameObject> warnRingByRegion = new Dictionary<string, GameObject>();
        private GameObject worldRoot;

        private sealed class VolcanoFissure
        {
            public Vector3 Center;
            public float PhaseOffset;
            public float LastDamageAt;
            public Renderer VisualRenderer;
        }

        public IReadOnlyList<V4CampRuntime> Camps { get { return camps; } }

        public GameObject BuildWorld(
            V4OpenWorldSession session,
            AssetCatalog catalog,
            int seed)
        {
            if (worldRoot != null) Object.Destroy(worldRoot);
            camps.Clear();
            swampMireCenters.Clear();
            volcanoFissures.Clear();
            poisonOverlayByRegion.Clear();
            warnRingByRegion.Clear();

            worldRoot = new GameObject("V4_GreatPlains_World");
            System.Random rng = new System.Random(seed + 77);

            // 基础大平原底板（覆盖整个大平原，防止看到虚空）
            Material baseMat = CreatePlainsMaterial(catalog, new Color(0.16f, 0.18f, 0.21f), new Vector2(36f, 36f));
            CreateVisualPlane("BasePlainsGround", worldRoot.transform, new Vector3(0f, -0.08f, 0f), new Vector3(440f, 1f, 440f), baseMat, false);

            IReadOnlyList<V4RegionRuntimeState> regions = session.RingPlanner.Regions;
            for (int i = 0; i < regions.Count; i++)
            {
                V4RegionDef def = regions[i].Def;
                BuildBiomeRegion(def, catalog, rng);
            }

            // 建造 POI 地标（商店 / 法则祭坛 / 精英旗帜）
            IReadOnlyList<V4PointOfInterest> pois = session.Pois;
            for (int i = 0; i < pois.Count; i++)
            {
                BuildPoiLandmark(pois[i], catalog);
            }

            return worldRoot;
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

                // 普通营地清完 60 秒后可刷新，精英营地一次性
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

        public void SyncPoisonOverlays(V4OpenWorldSession session)
        {
            IReadOnlyList<V4RegionRuntimeState> regions = session.RingPlanner.Regions;
            for (int i = 0; i < regions.Count; i++)
            {
                V4RegionRuntimeState r = regions[i];
                GameObject poisonGo;
                if (poisonOverlayByRegion.TryGetValue(r.Def.Id, out poisonGo) && poisonGo != null)
                {
                    poisonGo.SetActive(r.IsEliminated);
                }

                GameObject warnGo;
                if (warnRingByRegion.TryGetValue(r.Def.Id, out warnGo) && warnGo != null)
                {
                    warnGo.SetActive(!r.IsEliminated && r.IsWarnedForNextShrink);
                }
            }
        }

        /// <summary>
        /// 更新生态区特色环境机关：迷雾沼泽减速泥潭（-35% 移速）与焦土火山间歇地火（5.5s 周期预警→喷发）。
        /// </summary>
        public void UpdateBiomeHazards(Vector3 playerPos, float now, V4PlayerController player, out bool hitByVolcanoFire)
        {
            hitByVolcanoFire = false;
            if (player == null || !player.IsAlive) return;

            // 1. 迷雾沼泽减速泥潭（半径 5.5m）
            for (int i = 0; i < swampMireCenters.Count; i++)
            {
                Vector3 d = playerPos - swampMireCenters[i];
                if (d.x * d.x + d.z * d.z <= 5.5f * 5.5f)
                {
                    player.ApplySelfDebuff(V4CostType.Slow, 0.35f, 0.35f);
                    break;
                }
            }

            // 2. 焦土火山间歇地火（5.5s 周期：0~2.0s 休眠，2.0~4.0s 橙色预警，4.0~5.5s 喷发灼伤）
            for (int i = 0; i < volcanoFissures.Count; i++)
            {
                VolcanoFissure f = volcanoFissures[i];
                float cycle = (now + f.PhaseOffset) % 5.5f;
                bool warning = cycle >= 2.0f && cycle < 4.0f;
                bool erupting = cycle >= 4.0f;

                if (f.VisualRenderer != null)
                {
                    if (erupting) f.VisualRenderer.material.color = new Color(1f, 0.25f, 0.08f, 0.78f);
                    else if (warning) f.VisualRenderer.material.color = new Color(1f, 0.68f, 0.14f, 0.45f);
                    else f.VisualRenderer.material.color = new Color(0.28f, 0.12f, 0.10f, 0.35f);
                }

                if (erupting && now - f.LastDamageAt >= 0.75f)
                {
                    Vector3 d = playerPos - f.Center;
                    if (d.x * d.x + d.z * d.z <= 4.6f * 4.6f)
                    {
                        f.LastDamageAt = now;
                        hitByVolcanoFire = true;
                        AiRougue.Runtime.Combat.Visual.AnimatedShaderVfx.SpawnShockwave(f.Center, 4.5f, new Color(1f, 0.38f, 0.10f, 1f), 0.30f);
                    }
                }
            }
        }

        private void BuildBiomeRegion(V4RegionDef def, AssetCatalog catalog, System.Random rng)
        {
            GameObject regionGo = new GameObject("Region_" + def.Id);
            regionGo.transform.SetParent(worldRoot.transform, false);
            regionGo.transform.position = new Vector3(def.CenterX, 0f, def.CenterZ);

            // 生态区地面圆盘（带 Art Pack 1 地砖贴图与生态染色）
            Color biomeTint = GetBiomeColor(def.BiomeElement);
            Material floorMat = CreatePlainsMaterial(catalog, biomeTint, new Vector2(12f, 12f));
            GameObject disc = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            disc.name = "BiomeGround_" + def.Id;
            disc.transform.SetParent(regionGo.transform, false);
            disc.transform.localPosition = new Vector3(0f, -0.05f, 0f);
            disc.transform.localScale = new Vector3(def.Radius * 2.0f, 0.05f, def.Radius * 2.0f);
            Object.Destroy(disc.GetComponent<Collider>());
            disc.GetComponent<Renderer>().sharedMaterial = floorMat;

            // 毒圈预警环（淘汰前高亮橙红提示）
            GameObject warnRing = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            warnRing.name = "ShrinkWarnOverlay";
            warnRing.transform.SetParent(regionGo.transform, false);
            warnRing.transform.localPosition = new Vector3(0f, 0.03f, 0f);
            warnRing.transform.localScale = new Vector3(def.Radius * 1.98f, 0.02f, def.Radius * 1.98f);
            Object.Destroy(warnRing.GetComponent<Collider>());
            Shader unlit = Shader.Find("Sprites/Default");
            Material warnMat = new Material(unlit != null ? unlit : Shader.Find("Standard"));
            warnMat.color = new Color(1f, 0.45f, 0.10f, 0.16f);
            warnRing.GetComponent<Renderer>().sharedMaterial = warnMat;
            warnRing.SetActive(false);
            warnRingByRegion[def.Id] = warnRing;

            // 已淘汰紫色毒雾覆盖层
            GameObject poisonVeil = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            poisonVeil.name = "PoisonEliminatedOverlay";
            poisonVeil.transform.SetParent(regionGo.transform, false);
            poisonVeil.transform.localPosition = new Vector3(0f, 0.08f, 0f);
            poisonVeil.transform.localScale = new Vector3(def.Radius * 2.04f, 0.03f, def.Radius * 2.04f);
            Object.Destroy(poisonVeil.GetComponent<Collider>());
            Material poisonMat = new Material(unlit != null ? unlit : Shader.Find("Standard"));
            poisonMat.color = new Color(0.58f, 0.12f, 0.85f, 0.36f);
            poisonVeil.GetComponent<Renderer>().sharedMaterial = poisonMat;
            poisonVeil.SetActive(false);
            poisonOverlayByRegion[def.Id] = poisonVeil;

            // 散布风格化低多边形石柱/岩块障碍物（远离中心与 POI）
            Material rockMat = ResolveWallMaterial(catalog, biomeTint * 0.72f);
            for (int k = 0; k < 10; k++)
            {
                double ang = (k / 10.0) * System.Math.PI * 2.0 + rng.NextDouble() * 0.4;
                float dist = 20f + (float)rng.NextDouble() * (def.Radius - 28f);
                Vector3 localPos = new Vector3((float)System.Math.Cos(ang) * dist, 1.1f, (float)System.Math.Sin(ang) * dist);
                float sx = 1.6f + (float)rng.NextDouble() * 1.6f;
                float sy = 1.8f + (float)rng.NextDouble() * 1.4f;
                CreateVisualPlane("Obstacle_" + def.Id + "_" + k, regionGo.transform, localPos, new Vector3(sx, sy, sx), rockMat, true);
            }

            // 创建 3 个普通怪物营地 + 1 个精英营地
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

            // 生态特色环境机关：迷雾沼泽减速泥潭 / 焦土火山间歇地火
            if (def.Id == "region_mist_swamp")
            {
                Vector3[] mireOffsets = { new Vector3(-12f, 0f, -6f), new Vector3(14f, 0f, -8f), new Vector3(-4f, 0f, 18f) };
                for (int m = 0; m < mireOffsets.Length; m++)
                {
                    Vector3 worldPos = new Vector3(def.CenterX, 0f, def.CenterZ) + mireOffsets[m];
                    swampMireCenters.Add(worldPos);
                    GameObject mire = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                    mire.name = "SwampSlowMire_" + m;
                    mire.transform.SetParent(regionGo.transform, false);
                    mire.transform.localPosition = new Vector3(mireOffsets[m].x, 0.04f, mireOffsets[m].z);
                    mire.transform.localScale = new Vector3(11.0f, 0.02f, 11.0f);
                    Object.Destroy(mire.GetComponent<Collider>());
                    Material mm = new Material(unlit != null ? unlit : Shader.Find("Standard"));
                    mm.color = new Color(0.20f, 0.44f, 0.24f, 0.55f);
                    mire.GetComponent<Renderer>().sharedMaterial = mm;
                }
            }
            else if (def.Id == "region_scorch_volcano")
            {
                Vector3[] fireOffsets = { new Vector3(-14f, 0f, -6f), new Vector3(14f, 0f, -4f), new Vector3(0f, 0f, 16f) };
                for (int f = 0; f < fireOffsets.Length; f++)
                {
                    Vector3 worldPos = new Vector3(def.CenterX, 0f, def.CenterZ) + fireOffsets[f];
                    GameObject fissure = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                    fissure.name = "VolcanoFissure_" + f;
                    fissure.transform.SetParent(regionGo.transform, false);
                    fissure.transform.localPosition = new Vector3(fireOffsets[f].x, 0.05f, fireOffsets[f].z);
                    fissure.transform.localScale = new Vector3(9.2f, 0.02f, 9.2f);
                    Object.Destroy(fissure.GetComponent<Collider>());
                    Material fm = new Material(unlit != null ? unlit : Shader.Find("Standard"));
                    fm.color = new Color(0.32f, 0.14f, 0.10f, 0.42f);
                    Renderer fr = fissure.GetComponent<Renderer>();
                    fr.sharedMaterial = fm;
                    volcanoFissures.Add(new VolcanoFissure
                    {
                        Center = worldPos,
                        PhaseOffset = f * 1.8f,
                        VisualRenderer = fr
                    });
                }
            }
        }

        private void BuildPoiLandmark(V4PointOfInterest poi, AssetCatalog catalog)
        {
            string prefabId = null;
            if (poi.Kind == V4PoiKind.Shop) prefabId = "prop_shop_kiosk";
            else if (poi.Kind == V4PoiKind.LawAltar) prefabId = "prop_buff_altar";
            else if (poi.Kind == V4PoiKind.EliteCamp) prefabId = "prop_boss_chest";

            GameObject prefab;
            if (catalog != null && !string.IsNullOrEmpty(prefabId) && catalog.TryGetPrefab(prefabId, out prefab))
            {
                GameObject inst = Object.Instantiate(prefab, worldRoot.transform, false);
                inst.name = "POI_" + poi.PoiId;
                inst.transform.position = new Vector3(poi.Position.X, 0f, poi.Position.Z);
                return;
            }

            Color col = poi.Kind == V4PoiKind.Shop ? Color.green : (poi.Kind == V4PoiKind.LawAltar ? Color.yellow : Color.red);
            Material m = new Material(Shader.Find("Standard"));
            m.color = col;
            CreateVisualPlane("POI_" + poi.PoiId, worldRoot.transform, new Vector3(poi.Position.X, 0.8f, poi.Position.Z), new Vector3(1.5f, 1.6f, 1.5f), m, false);
        }

        private static void SpawnCampMonsters(V4CampRuntime camp, int currentDay, V4CombatPoolManager pool)
        {
            camp.IsSpawned = true;
            float dayScale = 1f + (currentDay - 1) * 0.45f;

            if (camp.IsEliteCamp)
            {
                camp.RemainingAlive = 3;
                pool.SpawnEnemy(V4EnemyTier.Elite, camp.RegionId, camp.CampId, "生态精英领主", "boss_floor_1", camp.BiomeElement,
                    240f * dayScale, 3.3f, 14f * dayScale, 2.2f, 1.25f, false, camp.Center);
                pool.SpawnEnemy(V4EnemyTier.Normal, camp.RegionId, camp.CampId, "精英护卫", "enemy_ranged", camp.BiomeElement,
                    55f * dayScale, 2.8f, 8f * dayScale, 7.5f, 1.6f, true, camp.Center + new Vector3(-3.2f, 0f, 2f));
                pool.SpawnEnemy(V4EnemyTier.Normal, camp.RegionId, camp.CampId, "精英护卫", "enemy_melee", camp.BiomeElement,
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
                        ranged ? "荒原射手" : "荒原战士",
                        ranged ? "enemy_ranged" : "enemy_melee",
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

        private static Material CreatePlainsMaterial(AssetCatalog catalog, Color tint, Vector2 tiling)
        {
            Material mat = new Material(Shader.Find("Standard"));
            Material wallOrCorridor;
            if (catalog != null && catalog.TryGetMaterial("corridor_mat", out wallOrCorridor) && wallOrCorridor != null)
            {
                mat.mainTexture = wallOrCorridor.mainTexture;
            }
            mat.mainTextureScale = tiling;
            mat.color = tint;
            mat.SetFloat("_Metallic", 0.04f);
            mat.SetFloat("_Glossiness", 0.16f);
            return mat;
        }

        private static Material ResolveWallMaterial(AssetCatalog catalog, Color tint)
        {
            Material mat = new Material(Shader.Find("Standard"));
            Material wallMat;
            if (catalog != null && catalog.TryGetMaterial("wall_mat", out wallMat) && wallMat != null)
            {
                mat.mainTexture = wallMat.mainTexture;
            }
            mat.color = tint;
            return mat;
        }

        private static Color GetBiomeColor(V4Element elem)
        {
            switch (elem)
            {
                case V4Element.Earth: return new Color(0.55f, 0.52f, 0.46f);
                case V4Element.Poison: return new Color(0.32f, 0.48f, 0.38f);
                case V4Element.Fire: return new Color(0.54f, 0.32f, 0.28f);
                case V4Element.Wind: return new Color(0.42f, 0.54f, 0.56f);
                case V4Element.Lightning: return new Color(0.38f, 0.36f, 0.52f);
                case V4Element.Ice: return new Color(0.50f, 0.62f, 0.72f);
                default: return new Color(0.35f, 0.38f, 0.42f);
            }
        }

        private static void CreateVisualPlane(string name, Transform parent, Vector3 localPos, Vector3 scale, Material mat, bool keepCollider)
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
        }
    }
}
