using System.IO;
using AiRougue.Runtime.Assets;
using AiRougue.Runtime.Combat.Visual;
using AiRougue.Runtime.V4.App;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AiRougue.Editor
{
    /// <summary>
    /// 一键导入并绑定第一批正式美术资源包（Art Pack 1）：
    /// 自动配置所有 512x512 透明角色/怪物/Boss/跟班/道具 Sprite 的 BottomCenter 锚点与 PPU，
    /// 配置无缝地砖/墙砖纹理与材质，生成房间/走廊/宝箱/药剂/祭坛/商店/传送门 Prefab，
    /// 填充 AssetCatalog_Main.asset 并自动绑定到 P3_DungeonRun.unity 场景。
    /// </summary>
    public static class ArtPack1Importer
    {
        private const string EntitiesDir = "Assets/Art/Sprites/Entities";
        private const string PropsDir = "Assets/Art/Sprites/Props";
        private const string TexturesDir = "Assets/Art/Textures";
        private const string MaterialsDir = "Assets/Art/Materials";
        private const string PrefabsDir = "Assets/Art/Prefabs";
        private const string CatalogPath = "Assets/Art/AssetCatalog_Main.asset";
        private const string ScenePath = "Assets/Scenes/V4_PlainsMvp.unity";
        private const float DefaultRoomWidth = 16f;
        private const float DefaultRoomDepth = 14f;
        private const float DefaultDoorWidth = 6f;
        private const float DefaultWallHeight = 2.2f;

        [MenuItem("AiRougue/Setup Art Pack 1 (Import & Bind)")]
        public static void SetupArtPack1()
        {
            EnsureFolder(MaterialsDir);
            EnsureFolder(PrefabsDir);

            // 1. 批量设置透明 PNG Sprite 导入参数（BottomCenter Pivot + PPU 300 + 无压缩清晰线条）
            ConfigureSpritesInFolder(EntitiesDir, 300f);
            ConfigureSpritesInFolder(PropsDir, 300f);

            // 2. 设置无缝地砖与墙砖贴图参数
            Texture2D floorTex = ConfigureTileTexture(TexturesDir + "/tile_floor_1.png");
            Texture2D wallTex = ConfigureTileTexture(TexturesDir + "/tile_wall_1.png");
            Texture2D paperPlainsTex = File.Exists(TexturesDir + "/tile_paper_plains.png")
                ? ConfigureTileTexture(TexturesDir + "/tile_paper_plains.png")
                : floorTex;

            AssetDatabase.Refresh();

            // 3. 创建 / 更新地牢与《未竟之页》大平原纸墨材质
            Material paperPlainsMat = CreateOrUpdateTileMaterial(MaterialsDir + "/PaperPlains.mat", paperPlainsTex, new Vector2(14f, 14f), Color.white);
            Material startFloorMat = CreateOrUpdateTileMaterial(MaterialsDir + "/Floor1_Start.mat", floorTex, new Vector2(4f, 3.5f), new Color(0.86f, 0.92f, 1.0f));
            Material combatFloorMat = CreateOrUpdateTileMaterial(MaterialsDir + "/Floor1_Combat.mat", floorTex, new Vector2(4f, 3.5f), new Color(0.92f, 0.94f, 0.97f));
            Material buffFloorMat = CreateOrUpdateTileMaterial(MaterialsDir + "/Floor1_Buff.mat", floorTex, new Vector2(4f, 3.5f), new Color(1.04f, 0.96f, 0.80f));
            Material shopFloorMat = CreateOrUpdateTileMaterial(MaterialsDir + "/Floor1_Shop.mat", floorTex, new Vector2(4f, 3.5f), new Color(0.85f, 0.98f, 0.90f));
            Material bossFloorMat = CreateOrUpdateTileMaterial(MaterialsDir + "/Floor1_Boss.mat", floorTex, new Vector2(4f, 3.5f), new Color(1.02f, 0.82f, 0.84f));
            Material corridorMat = CreateOrUpdateTileMaterial(MaterialsDir + "/Floor1_Corridor.mat", floorTex, new Vector2(1.8f, 2.2f), new Color(0.78f, 0.80f, 0.85f));
            Material wallMat = CreateOrUpdateTileMaterial(MaterialsDir + "/Floor1_Wall.mat", wallTex, new Vector2(2.6f, 1.0f), new Color(0.90f, 0.90f, 0.94f));
            Material trimMat = CreateOrUpdateSolidMaterial(MaterialsDir + "/Floor1_Trim.mat", new Color(0.16f, 0.18f, 0.22f), 0.25f, 0.35f, Color.black);
            Material doorMat = CreateOrUpdateSolidMaterial(MaterialsDir + "/Floor1_DoorBarrier.mat", new Color(0.28f, 0.14f, 0.16f), 0.65f, 0.55f, new Color(0.55f, 0.10f, 0.12f));
            Material altarCrystalMat = CreateOrUpdateSolidMaterial(MaterialsDir + "/AltarCrystal.mat", new Color(1.0f, 0.82f, 0.28f), 0.2f, 0.85f, new Color(0.95f, 0.68f, 0.15f));

            Material portalVortexMat = CreateOrUpdateVortexMaterial(
                MaterialsDir + "/PortalVortex.mat",
                new Color(0.15f, 0.82f, 1.0f, 1f),
                new Color(0.80f, 0.97f, 1.0f, 1f),
                2.4f);
            Material bossAuraMat = CreateOrUpdateVortexMaterial(
                MaterialsDir + "/BossChestAura.mat",
                new Color(1.0f, 0.68f, 0.14f, 0.85f),
                new Color(1.0f, 0.94f, 0.60f, 0.95f),
                1.4f);

            // 4. 创建 / 更新房间、走廊与门闸 Prefab
            GameObject roomStart = CreateRoomPrefab(PrefabsDir + "/room_start.prefab", startFloorMat, trimMat, new Color(0.32f, 0.62f, 0.95f));
            GameObject roomCombat = CreateRoomPrefab(PrefabsDir + "/room_combat.prefab", combatFloorMat, trimMat, new Color(0.22f, 0.25f, 0.30f));
            GameObject roomBuff = CreateRoomPrefab(PrefabsDir + "/room_buff.prefab", buffFloorMat, trimMat, new Color(0.95f, 0.78f, 0.25f));
            GameObject roomShop = CreateRoomPrefab(PrefabsDir + "/room_shop.prefab", shopFloorMat, trimMat, new Color(0.25f, 0.82f, 0.48f));
            GameObject roomBoss = CreateRoomPrefab(PrefabsDir + "/room_boss.prefab", bossFloorMat, trimMat, new Color(0.92f, 0.22f, 0.26f));

            GameObject corridorNs = CreateCorridorPrefab(PrefabsDir + "/corridor_ns.prefab", DefaultDoorWidth, 8.2f, corridorMat);
            GameObject corridorEw = CreateCorridorPrefab(PrefabsDir + "/corridor_ew.prefab", 8.2f, DefaultDoorWidth, corridorMat);
            GameObject doorBarrier = CreateDoorBarrierPrefab(PrefabsDir + "/door_barrier.prefab", doorMat, altarCrystalMat);

            // 5. 创建 / 更新交互道具 Prefab
            Sprite chestSprite = AssetDatabase.LoadAssetAtPath<Sprite>(PropsDir + "/prop_chest.png");
            Sprite potionSprite = AssetDatabase.LoadAssetAtPath<Sprite>(PropsDir + "/prop_potion.png");
            Sprite shopSprite = AssetDatabase.LoadAssetAtPath<Sprite>(PropsDir + "/prop_shop_kiosk.png");

            GameObject propChest = CreateSpritePropPrefab(PrefabsDir + "/prop_chest.prefab", chestSprite, 0.95f, 0.55f, false, Color.white, null);
            GameObject propBossChest = CreateSpritePropPrefab(PrefabsDir + "/prop_boss_chest.prefab", chestSprite, 1.24f, 0.72f, false, new Color(1f, 0.96f, 0.84f), bossAuraMat);
            GameObject propPotion = CreateSpritePropPrefab(PrefabsDir + "/prop_potion.prefab", potionSprite, 0.72f, 0.32f, true, Color.white, null);
            GameObject propShop = CreateSpritePropPrefab(PrefabsDir + "/prop_shop_kiosk.prefab", shopSprite, 1.55f, 1.05f, false, Color.white, null);
            GameObject propAltar = CreateBuffAltarPrefab(PrefabsDir + "/prop_buff_altar.prefab", wallMat, altarCrystalMat, bossAuraMat);
            GameObject propPortal = CreatePortalPrefab(PrefabsDir + "/prop_portal.prefab", portalVortexMat);

            // 6. 创建 / 更新 AssetCatalog_Main.asset 并注册所有 ID
            AssetCatalog catalog = AssetDatabase.LoadAssetAtPath<AssetCatalog>(CatalogPath);
            if (catalog == null)
            {
                catalog = ScriptableObject.CreateInstance<AssetCatalog>();
                AssetDatabase.CreateAsset(catalog, CatalogPath);
            }

            BindVisualSprite(catalog, "char_melee", EntitiesDir + "/char_melee.png");
            BindVisualSprite(catalog, "char_archer", EntitiesDir + "/char_archer.png");
            BindVisualSprite(catalog, "char_mage", EntitiesDir + "/char_mage.png");
            BindVisualSpriteWithFallback(catalog, "hero_yubai", EntitiesDir + "/hero_yubai.png", EntitiesDir + "/char_melee.png");

            BindVisualSprite(catalog, "enemy_melee", EntitiesDir + "/enemy_melee.png");
            BindVisualSprite(catalog, "enemy_ranged", EntitiesDir + "/enemy_ranged.png");
            BindVisualSpriteWithFallback(catalog, "enemy_bone_soldier", EntitiesDir + "/enemy_bone_soldier.png", EntitiesDir + "/enemy_melee.png");
            BindVisualSpriteWithFallback(catalog, "enemy_swamp_frog", EntitiesDir + "/enemy_swamp_frog.png", EntitiesDir + "/enemy_ranged.png");
            BindVisualSpriteWithFallback(catalog, "enemy_wind_archer", EntitiesDir + "/enemy_wind_archer.png", EntitiesDir + "/enemy_ranged.png");
            BindVisualSpriteWithFallback(catalog, "enemy_wood_beetle", EntitiesDir + "/enemy_wood_beetle.png", EntitiesDir + "/enemy_melee.png");
            BindVisualSpriteWithFallback(catalog, "enemy_volcano_golem", EntitiesDir + "/enemy_volcano_golem.png", EntitiesDir + "/enemy_melee.png");
            BindVisualSpriteWithFallback(catalog, "enemy_frost_guard", EntitiesDir + "/enemy_frost_guard.png", EntitiesDir + "/enemy_melee.png");

            BindVisualSpriteWithFallback(catalog, "familiar_aju", EntitiesDir + "/familiar_aju.png", EntitiesDir + "/familiar_main.png");
            BindVisualSprite(catalog, "familiar_main", EntitiesDir + "/familiar_main.png");
            BindVisualSprite(catalog, "familiar_micro", EntitiesDir + "/familiar_micro.png");

            BindVisualSpriteWithFallback(catalog, "boss_night_zhudian", EntitiesDir + "/boss_night_zhudian.png", EntitiesDir + "/boss_floor_1.png");
            BindVisualSpriteWithFallback(catalog, "boss_night_zheye", EntitiesDir + "/boss_night_zheye.png", EntitiesDir + "/boss_floor_1.png");
            BindVisualSpriteWithFallback(catalog, "boss_night_shan", EntitiesDir + "/boss_night_shan.png", EntitiesDir + "/boss_floor_1.png");
            BindVisualSpriteWithFallback(catalog, "boss_final_silentking", EntitiesDir + "/boss_final_silentking.png", EntitiesDir + "/boss_floor_1.png");
            BindVisualSpriteWithFallback(catalog, "boss_hero_lorn", EntitiesDir + "/boss_hero_lorn.png", EntitiesDir + "/boss_floor_1.png");

            Sprite boss1Sprite = AssetDatabase.LoadAssetAtPath<Sprite>(EntitiesDir + "/boss_floor_1.png");
            if (boss1Sprite != null)
            {
                catalog.SetVisualSprite("boss_floor_1", boss1Sprite);
                // 其余楼层暂用 1 层守卫者保底，后续有了对应层 Boss 立绘只需覆盖对应 ID
                for (int f = 2; f <= 6; f++)
                {
                    if (!catalog.HasVisualSprite("boss_floor_" + f))
                    {
                        catalog.SetVisualSprite("boss_floor_" + f, boss1Sprite);
                    }
                }
            }

            catalog.SetPrefab("room_start", roomStart);
            catalog.SetPrefab("room_combat", roomCombat);
            catalog.SetPrefab("room_buff", roomBuff);
            catalog.SetPrefab("room_shop", roomShop);
            catalog.SetPrefab("room_boss", roomBoss);
            catalog.SetPrefab("corridor_ns", corridorNs);
            catalog.SetPrefab("corridor_ew", corridorEw);
            catalog.SetPrefab("door_barrier", doorBarrier);
            catalog.SetPrefab("prop_chest", propChest);
            catalog.SetPrefab("prop_boss_chest", propBossChest);
            catalog.SetPrefab("prop_potion", propPotion);
            catalog.SetPrefab("prop_shop_kiosk", propShop);
            catalog.SetPrefab("prop_buff_altar", propAltar);
            catalog.SetPrefab("prop_portal", propPortal);

            catalog.SetMaterial("wall_mat", wallMat);
            catalog.SetMaterial("corridor_mat", corridorMat);
            catalog.SetMaterial("door_mat", doorMat);
            catalog.SetMaterial("paper_plains_mat", paperPlainsMat);

            EditorUtility.SetDirty(catalog);
            AssetDatabase.SaveAssets();

            // 7. 自动绑定到两个 V4 场景
            BindCatalogToScene(catalog, ScenePath);
            BindCatalogToScene(catalog, "Assets/Scenes/V4_PlainsFull50Min.unity");

            Debug.Log("[AiRougue] 《未竟之页》美术资源包导入与绑定完成！Catalog: " + CatalogPath + "。直接按 Play 即可体验彩墨六境与全套 Boss/阿句/纸偶！");
        }

        private static void BindCatalogToScene(AssetCatalog catalog, string targetScenePath)
        {
            if (!File.Exists(targetScenePath))
            {
                if (targetScenePath == ScenePath) V4PlainsMvpSceneCreator.CreateScene();
                else return;
            }

            Scene scene = EditorSceneManager.OpenScene(targetScenePath, OpenSceneMode.Single);
            V4PlainsRunManager manager = Object.FindObjectOfType<V4PlainsRunManager>();
            if (manager != null)
            {
                SerializedObject so = new SerializedObject(manager);
                so.FindProperty("assetCatalog").objectReferenceValue = catalog;
                so.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(manager);
                EditorSceneManager.SaveScene(scene);
            }
            else
            {
                Debug.LogWarning("[AiRougue] 场景中未找到 V4PlainsRunManager: " + targetScenePath);
            }
        }

        private static void ConfigureSpritesInFolder(string folderAssetPath, float ppu)
        {
            if (!Directory.Exists(folderAssetPath))
            {
                return;
            }

            string[] files = Directory.GetFiles(folderAssetPath, "*.png", SearchOption.TopDirectoryOnly);
            for (int i = 0; i < files.Length; i++)
            {
                string assetPath = files[i].Replace('\\', '/');
                TextureImporter importer = AssetImporter.GetAtPath(assetPath) as TextureImporter;
                if (importer == null)
                {
                    continue;
                }

                importer.textureType = TextureImporterType.Sprite;
                importer.spriteImportMode = SpriteImportMode.Single;
                importer.spritePixelsPerUnit = ppu;
                importer.filterMode = FilterMode.Bilinear;
                importer.mipmapEnabled = false;
                importer.alphaIsTransparency = true;
                importer.textureCompression = TextureImporterCompression.Uncompressed;

                TextureImporterSettings settings = new TextureImporterSettings();
                importer.ReadTextureSettings(settings);
                settings.spriteAlignment = (int)SpriteAlignment.BottomCenter;
                settings.spritePivot = new Vector2(0.5f, 0f);
                importer.SetTextureSettings(settings);

                importer.SaveAndReimport();
            }
        }

        private static Texture2D ConfigureTileTexture(string assetPath)
        {
            TextureImporter importer = AssetImporter.GetAtPath(assetPath) as TextureImporter;
            if (importer != null)
            {
                importer.textureType = TextureImporterType.Default;
                importer.wrapMode = TextureWrapMode.Repeat;
                importer.filterMode = FilterMode.Trilinear;
                importer.anisoLevel = 4;
                importer.mipmapEnabled = true;
                importer.SaveAndReimport();
            }

            return AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
        }

        private static void BindVisualSprite(AssetCatalog catalog, string id, string assetPath)
        {
            Sprite sp = AssetDatabase.LoadAssetAtPath<Sprite>(assetPath);
            if (sp != null)
            {
                catalog.SetVisualSprite(id, sp);
            }
            else
            {
                Debug.LogWarning("[AiRougue] 未找到 Sprite 资源: " + assetPath);
            }
        }

        private static void BindVisualSpriteWithFallback(AssetCatalog catalog, string id, string primaryPath, string fallbackPath)
        {
            Sprite sp = AssetDatabase.LoadAssetAtPath<Sprite>(primaryPath);
            if (sp == null && !string.IsNullOrEmpty(fallbackPath))
            {
                sp = AssetDatabase.LoadAssetAtPath<Sprite>(fallbackPath);
            }
            if (sp != null)
            {
                catalog.SetVisualSprite(id, sp);
            }
        }

        private static Material CreateOrUpdateTileMaterial(string path, Texture2D tex, Vector2 tiling, Color tint)
        {
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            Shader shader = Shader.Find("Standard");
            if (mat == null)
            {
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, path);
            }
            else if (shader != null)
            {
                mat.shader = shader;
            }

            mat.mainTexture = tex;
            mat.mainTextureScale = tiling;
            mat.color = tint;
            mat.SetFloat("_Metallic", 0.05f);
            mat.SetFloat("_Glossiness", 0.18f);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static Material CreateOrUpdateSolidMaterial(string path, Color color, float metallic, float glossiness, Color emission)
        {
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            Shader shader = Shader.Find("Standard");
            if (mat == null)
            {
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, path);
            }
            else if (shader != null)
            {
                mat.shader = shader;
            }

            mat.color = color;
            mat.SetFloat("_Metallic", metallic);
            mat.SetFloat("_Glossiness", glossiness);
            if (emission.maxColorComponent > 0.01f)
            {
                mat.EnableKeyword("_EMISSION");
                mat.SetColor("_EmissionColor", emission);
            }

            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static Material CreateOrUpdateVortexMaterial(string path, Color outerColor, Color innerColor, float speed)
        {
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            Shader shader = Shader.Find("AiRougue/PortalVortex") ?? Shader.Find("Sprites/Default");
            if (mat == null)
            {
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, path);
            }
            else if (shader != null)
            {
                mat.shader = shader;
            }

            mat.SetColor("_Color", outerColor);
            if (mat.HasProperty("_InnerColor")) mat.SetColor("_InnerColor", innerColor);
            if (mat.HasProperty("_Speed")) mat.SetFloat("_Speed", speed);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static GameObject CreateRoomPrefab(string prefabPath, Material floorMat, Material trimMat, Color accentColor)
        {
            GameObject root = new GameObject(Path.GetFileNameWithoutExtension(prefabPath));

            // 1. 铺满石砖的 3D 地板
            GameObject floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
            floor.name = "StoneFloor";
            floor.transform.SetParent(root.transform, false);
            floor.transform.localPosition = new Vector3(0f, -0.5f, 0f);
            floor.transform.localScale = new Vector3(DefaultRoomWidth, 1f, DefaultRoomDepth);
            Object.DestroyImmediate(floor.GetComponent<Collider>());
            floor.GetComponent<Renderer>().sharedMaterial = floorMat;

            // 2. 四角哥特石柱底座装饰（纯视觉，不挡行走）
            float cx = DefaultRoomWidth * 0.5f - 0.65f;
            float cz = DefaultRoomDepth * 0.5f - 0.65f;
            Vector3[] corners =
            {
                new Vector3(-cx, 0.35f, -cz),
                new Vector3(cx, 0.35f, -cz),
                new Vector3(-cx, 0.35f, cz),
                new Vector3(cx, 0.35f, cz)
            };
            for (int i = 0; i < corners.Length; i++)
            {
                GameObject pillar = GameObject.CreatePrimitive(PrimitiveType.Cube);
                pillar.name = "CornerPillar_" + i;
                pillar.transform.SetParent(root.transform, false);
                pillar.transform.localPosition = corners[i];
                pillar.transform.localScale = new Vector3(0.95f, 0.7f, 0.95f);
                Object.DestroyImmediate(pillar.GetComponent<Collider>());
                pillar.GetComponent<Renderer>().sharedMaterial = trimMat;
            }

            GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            Object.DestroyImmediate(root);
            return saved;
        }

        private static GameObject CreateCorridorPrefab(string prefabPath, float width, float depth, Material mat)
        {
            GameObject root = new GameObject(Path.GetFileNameWithoutExtension(prefabPath));
            GameObject floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
            floor.name = "CorridorStoneFloor";
            floor.transform.SetParent(root.transform, false);
            floor.transform.localPosition = new Vector3(0f, -0.5f, 0f);
            floor.transform.localScale = new Vector3(width, 1f, depth);
            Object.DestroyImmediate(floor.GetComponent<Collider>());
            floor.GetComponent<Renderer>().sharedMaterial = mat;

            GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            Object.DestroyImmediate(root);
            return saved;
        }

        private static GameObject CreateDoorBarrierPrefab(string prefabPath, Material gateMat, Material sealMat)
        {
            GameObject root = new GameObject("DoorBarrier");
            // 单一 BoxCollider 保持与 FloorRuntimeBuilder 碰撞体积完全一致
            BoxCollider col = root.AddComponent<BoxCollider>();
            col.center = new Vector3(0f, DefaultWallHeight * 0.5f, 0f);
            col.size = new Vector3(DefaultDoorWidth, DefaultWallHeight, 0.7f);

            // 铁栅栏横梁 + 7 根竖条
            GameObject topBar = GameObject.CreatePrimitive(PrimitiveType.Cube);
            topBar.name = "TopBeam";
            topBar.transform.SetParent(root.transform, false);
            topBar.transform.localPosition = new Vector3(0f, DefaultWallHeight - 0.18f, 0f);
            topBar.transform.localScale = new Vector3(DefaultDoorWidth, 0.24f, 0.42f);
            Object.DestroyImmediate(topBar.GetComponent<Collider>());
            topBar.GetComponent<Renderer>().sharedMaterial = gateMat;

            for (int i = -3; i <= 3; i++)
            {
                GameObject bar = GameObject.CreatePrimitive(PrimitiveType.Cube);
                bar.name = "IronBar_" + (i + 3);
                bar.transform.SetParent(root.transform, false);
                bar.transform.localPosition = new Vector3(i * 0.85f, DefaultWallHeight * 0.5f, 0f);
                bar.transform.localScale = new Vector3(0.18f, DefaultWallHeight, 0.26f);
                Object.DestroyImmediate(bar.GetComponent<Collider>());
                bar.GetComponent<Renderer>().sharedMaterial = gateMat;
            }

            // 中央发光封印棱晶
            GameObject seal = GameObject.CreatePrimitive(PrimitiveType.Cube);
            seal.name = "SealCrystal";
            seal.transform.SetParent(root.transform, false);
            seal.transform.localPosition = new Vector3(0f, DefaultWallHeight * 0.55f, 0f);
            seal.transform.localRotation = Quaternion.Euler(45f, 45f, 0f);
            seal.transform.localScale = new Vector3(0.45f, 0.45f, 0.45f);
            Object.DestroyImmediate(seal.GetComponent<Collider>());
            seal.GetComponent<Renderer>().sharedMaterial = sealMat;

            GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            Object.DestroyImmediate(root);
            return saved;
        }

        private static GameObject CreateSpritePropPrefab(
            string prefabPath,
            Sprite sprite,
            float scale,
            float shadowRadius,
            bool enableMotion,
            Color tint,
            Material groundAuraMat)
        {
            GameObject root = new GameObject(Path.GetFileNameWithoutExtension(prefabPath));

            GameObject visual = new GameObject("Visual");
            visual.transform.SetParent(root.transform, false);
            visual.transform.localPosition = Vector3.zero;
            visual.transform.localScale = new Vector3(scale, scale, 1f);

            SpriteRenderer sr = visual.AddComponent<SpriteRenderer>();
            sr.sprite = sprite;
            sr.color = tint;

            SpriteBillboard bb = visual.AddComponent<SpriteBillboard>();
            SerializedObject bbSo = new SerializedObject(bb);
            bbSo.FindProperty("shadowRadius").floatValue = shadowRadius;
            bbSo.FindProperty("enableProceduralMotion").boolValue = enableMotion;
            bbSo.ApplyModifiedPropertiesWithoutUndo();

            if (groundAuraMat != null)
            {
                GameObject aura = GameObject.CreatePrimitive(PrimitiveType.Quad);
                aura.name = "GroundAura";
                aura.transform.SetParent(root.transform, false);
                aura.transform.localPosition = new Vector3(0f, 0.05f, 0f);
                aura.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                aura.transform.localScale = new Vector3(2.2f, 2.2f, 1f);
                Object.DestroyImmediate(aura.GetComponent<Collider>());
                aura.GetComponent<Renderer>().sharedMaterial = groundAuraMat;
            }

            GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            Object.DestroyImmediate(root);
            return saved;
        }

        private static GameObject CreateBuffAltarPrefab(string prefabPath, Material stoneMat, Material crystalMat, Material auraMat)
        {
            GameObject root = new GameObject("BuffAltar");

            // 双层哥特石阶底座
            GameObject base1 = GameObject.CreatePrimitive(PrimitiveType.Cube);
            base1.name = "StoneBase";
            base1.transform.SetParent(root.transform, false);
            base1.transform.localPosition = new Vector3(0f, 0.18f, 0f);
            base1.transform.localScale = new Vector3(1.9f, 0.36f, 1.9f);
            Object.DestroyImmediate(base1.GetComponent<Collider>());
            base1.GetComponent<Renderer>().sharedMaterial = stoneMat;

            GameObject pedestal = GameObject.CreatePrimitive(PrimitiveType.Cube);
            pedestal.name = "StonePedestal";
            pedestal.transform.SetParent(root.transform, false);
            pedestal.transform.localPosition = new Vector3(0f, 0.68f, 0f);
            pedestal.transform.localScale = new Vector3(1.1f, 0.72f, 1.1f);
            Object.DestroyImmediate(pedestal.GetComponent<Collider>());
            pedestal.GetComponent<Renderer>().sharedMaterial = stoneMat;

            // 悬浮金色符文棱晶
            GameObject crystal = GameObject.CreatePrimitive(PrimitiveType.Cube);
            crystal.name = "FloatingCrystal";
            crystal.transform.SetParent(root.transform, false);
            crystal.transform.localPosition = new Vector3(0f, 1.55f, 0f);
            crystal.transform.localRotation = Quaternion.Euler(35f, 45f, 35f);
            crystal.transform.localScale = new Vector3(0.58f, 0.82f, 0.58f);
            Object.DestroyImmediate(crystal.GetComponent<Collider>());
            crystal.GetComponent<Renderer>().sharedMaterial = crystalMat;

            // 底部金色法阵光环
            GameObject aura = GameObject.CreatePrimitive(PrimitiveType.Quad);
            aura.name = "AltarAura";
            aura.transform.SetParent(root.transform, false);
            aura.transform.localPosition = new Vector3(0f, 0.05f, 0f);
            aura.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            aura.transform.localScale = new Vector3(2.8f, 2.8f, 1f);
            Object.DestroyImmediate(aura.GetComponent<Collider>());
            aura.GetComponent<Renderer>().sharedMaterial = auraMat;

            GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            Object.DestroyImmediate(root);
            return saved;
        }

        private static GameObject CreatePortalPrefab(string prefabPath, Material vortexMat)
        {
            GameObject root = new GameObject("NextFloorPortal");

            GameObject disc = GameObject.CreatePrimitive(PrimitiveType.Quad);
            disc.name = "VortexDisc";
            disc.transform.SetParent(root.transform, false);
            disc.transform.localPosition = new Vector3(0f, 0.06f, 0f);
            disc.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            disc.transform.localScale = new Vector3(3.0f, 3.0f, 1f);
            Object.DestroyImmediate(disc.GetComponent<Collider>());
            disc.GetComponent<Renderer>().sharedMaterial = vortexMat;

            GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            Object.DestroyImmediate(root);
            return saved;
        }

        private static void EnsureFolder(string assetPath)
        {
            if (!Directory.Exists(assetPath))
            {
                Directory.CreateDirectory(assetPath);
            }
        }
    }
}
