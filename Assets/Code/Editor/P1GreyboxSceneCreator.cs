using System.IO;
using AiRougue.Runtime.App;
using AiRougue.Runtime.CameraRig;
using AiRougue.Runtime.Combat.Bridge;
using AiRougue.Runtime.Combat.Player;
using AiRougue.Runtime.Combat.Projectile;
using AiRougue.Runtime.Dungeon;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AiRougue.Editor
{
    /// <summary>
    /// 一键生成 P1 灰盒战斗测试场景（3D 地形 + 2D 纸片人 + 锁门清怪循环）。
    /// </summary>
    public static class P1GreyboxSceneCreator
    {
        private const string ScenePath = "Assets/Scenes/P1_GreyboxCombat.unity";

        [MenuItem("AiRougue/Create P1 Greybox Combat Scene")]
        public static void CreateScene()
        {
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            // 1. 光照
            GameObject lightGo = new GameObject("Directional Light");
            Light light = lightGo.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.15f;
            light.color = new Color(1f, 0.97f, 0.92f);
            lightGo.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

            // 2. 2.5D 俯视角相机
            GameObject camGo = new GameObject("Main Camera");
            camGo.tag = "MainCamera";
            UnityEngine.Camera cam = camGo.AddComponent<UnityEngine.Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.11f, 0.13f, 0.17f);
            cam.fieldOfView = 45f;
            camGo.AddComponent<AudioListener>();
            TopDownCameraFollow cameraFollow = camGo.AddComponent<TopDownCameraFollow>();
            camGo.transform.position = new Vector3(0f, 12.5f, -19.5f);
            camGo.transform.rotation = Quaternion.Euler(52f, 0f, 0f);

            // 3. 灰盒 3D 地形与墙体
            GameObject envRoot = new GameObject("Environment");
            Shader standardShader = Shader.Find("Standard");
            Material floorMat = GetOrCreateGreyboxMaterial("Greybox_Floor", standardShader, new Color(0.24f, 0.27f, 0.31f));
            Material corridorMat = GetOrCreateGreyboxMaterial("Greybox_Corridor", standardShader, new Color(0.20f, 0.23f, 0.27f));
            Material wallMat = GetOrCreateGreyboxMaterial("Greybox_Wall", standardShader, new Color(0.42f, 0.45f, 0.50f));
            Material doorMat = GetOrCreateGreyboxMaterial("Greybox_DoorBarrier", standardShader, new Color(0.82f, 0.24f, 0.24f));

            CreateBox("Floor_CombatRoom", envRoot.transform, new Vector3(0f, -0.5f, 0f), new Vector3(16f, 1f, 14f), floorMat);
            CreateBox("Floor_EntryCorridor", envRoot.transform, new Vector3(0f, -0.5f, -10.5f), new Vector3(6f, 1f, 7f), corridorMat);

            // 战斗房四周墙体（命名包含 Wall，供投射物碰撞检测）
            CreateBox("Wall_North", envRoot.transform, new Vector3(0f, 1f, 7.5f), new Vector3(17f, 2f, 1f), wallMat);
            CreateBox("Wall_West", envRoot.transform, new Vector3(-8.5f, 1f, 0f), new Vector3(1f, 2f, 15f), wallMat);
            CreateBox("Wall_East", envRoot.transform, new Vector3(8.5f, 1f, 0f), new Vector3(1f, 2f, 15f), wallMat);
            CreateBox("Wall_SouthLeft", envRoot.transform, new Vector3(-5.5f, 1f, -7.5f), new Vector3(5f, 2f, 1f), wallMat);
            CreateBox("Wall_SouthRight", envRoot.transform, new Vector3(5.5f, 1f, -7.5f), new Vector3(5f, 2f, 1f), wallMat);

            // 入口走廊墙体
            CreateBox("Wall_CorridorWest", envRoot.transform, new Vector3(-3.5f, 1f, -10.5f), new Vector3(1f, 2f, 7f), wallMat);
            CreateBox("Wall_CorridorEast", envRoot.transform, new Vector3(3.5f, 1f, -10.5f), new Vector3(1f, 2f, 7f), wallMat);
            CreateBox("Wall_CorridorSouth", envRoot.transform, new Vector3(0f, 1f, -14.5f), new Vector3(8f, 2f, 1f), wallMat);

            // 门控屏障（进入战斗房后锁门激活）
            GameObject doorBarrier = CreateBox("Wall_DoorBarrier", envRoot.transform, new Vector3(0f, 1f, -7.5f), new Vector3(6f, 2f, 0.8f), doorMat);
            doorBarrier.SetActive(false);

            // 4. 刷怪点
            GameObject spawnRoot = new GameObject("SpawnPoints");
            spawnRoot.transform.SetParent(envRoot.transform, false);
            Vector3[] spawnPositions = new[]
            {
                new Vector3(-5f, 0f, 4f),
                new Vector3(0f, 0f, 5f),
                new Vector3(5f, 0f, 4f),
                new Vector3(-4f, 0f, 1f),
                new Vector3(4f, 0f, 1f)
            };
            Transform[] spawnPoints = new Transform[spawnPositions.Length];
            for (int i = 0; i < spawnPositions.Length; i++)
            {
                GameObject sp = new GameObject("SpawnPoint_" + (i + 1));
                sp.transform.SetParent(spawnRoot.transform, false);
                sp.transform.position = spawnPositions[i];
                spawnPoints[i] = sp.transform;
            }

            // 5. 玩家（出生在入口走廊，往前走即触发锁门战斗）
            GameObject playerGo = new GameObject("Player");
            playerGo.transform.position = new Vector3(0f, 0f, -10.5f);
            PlayerController player = playerGo.AddComponent<PlayerController>();

            // 6. 系统节点
            GameObject systemsGo = new GameObject("GameSystems");
            CombatBridge bridge = systemsGo.AddComponent<CombatBridge>();
            ProjectilePool pool = systemsGo.AddComponent<ProjectilePool>();
            TestRoomController room = systemsGo.AddComponent<TestRoomController>();
            P1GreyboxBootstrapper bootstrapper = systemsGo.AddComponent<P1GreyboxBootstrapper>();

            // 通过 SerializedObject 接线 TestRoomController
            SerializedObject roomSo = new SerializedObject(room);
            roomSo.FindProperty("roomId").intValue = 1;
            roomSo.FindProperty("roomBounds").rectValue = new Rect(-7.5f, -6.5f, 15f, 13f);
            roomSo.FindProperty("combatBridge").objectReferenceValue = bridge;
            roomSo.FindProperty("projectilePool").objectReferenceValue = pool;
            roomSo.FindProperty("player").objectReferenceValue = player;

            SerializedProperty barriersProp = roomSo.FindProperty("doorBarriers");
            barriersProp.arraySize = 1;
            barriersProp.GetArrayElementAtIndex(0).objectReferenceValue = doorBarrier;

            SerializedProperty spawnsProp = roomSo.FindProperty("spawnPoints");
            spawnsProp.arraySize = spawnPoints.Length;
            for (int i = 0; i < spawnPoints.Length; i++)
            {
                spawnsProp.GetArrayElementAtIndex(i).objectReferenceValue = spawnPoints[i];
            }

            roomSo.ApplyModifiedPropertiesWithoutUndo();

            // 接线 P1GreyboxBootstrapper
            SerializedObject bootSo = new SerializedObject(bootstrapper);
            bootSo.FindProperty("combatBridge").objectReferenceValue = bridge;
            bootSo.FindProperty("projectilePool").objectReferenceValue = pool;
            bootSo.FindProperty("player").objectReferenceValue = player;
            bootSo.FindProperty("cameraFollow").objectReferenceValue = cameraFollow;
            bootSo.FindProperty("testRoom").objectReferenceValue = room;
            bootSo.FindProperty("startCharacterId").stringValue = "char_melee";
            bootSo.ApplyModifiedPropertiesWithoutUndo();

            // 确保目录存在并保存场景
            string dir = Path.GetDirectoryName(ScenePath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }

            EditorSceneManager.SaveScene(scene, ScenePath);
            Debug.Log("[AiRougue] 已生成 P1 灰盒战斗场景: " + ScenePath + "，直接按 Play 即可试玩！");
        }

        private static GameObject CreateBox(string name, Transform parent, Vector3 position, Vector3 scale, Material material)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.position = position;
            go.transform.localScale = scale;

            Renderer renderer = go.GetComponent<Renderer>();
            if (renderer != null && material != null)
            {
                renderer.sharedMaterial = material;
            }

            return go;
        }

        private static Material GetOrCreateGreyboxMaterial(string matName, Shader shader, Color color)
        {
            if (shader == null)
            {
                return null;
            }

            const string matDir = "Assets/Greybox/Materials";
            if (!Directory.Exists(matDir))
            {
                Directory.CreateDirectory(matDir);
            }

            string assetPath = matDir + "/" + matName + ".mat";
            Material existing = AssetDatabase.LoadAssetAtPath<Material>(assetPath);
            if (existing != null)
            {
                return existing;
            }

            Material mat = new Material(shader);
            mat.color = color;
            AssetDatabase.CreateAsset(mat, assetPath);
            return mat;
        }
    }
}
