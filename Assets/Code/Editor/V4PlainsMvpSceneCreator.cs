using System.IO;
using AiRougue.Core.V4.OpenWorld;
using AiRougue.Runtime.Assets;
using AiRougue.Runtime.CameraRig;
using AiRougue.Runtime.V4.App;
using AiRougue.Runtime.V4.Combat;
using AiRougue.Runtime.V4.UI;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AiRougue.Editor
{
    /// <summary>
    /// 一键生成 V4 大平原生存场景（支持 15 分钟 3 区 MVP 与 50 分钟 6 区完整版）。
    /// </summary>
    public static class V4PlainsMvpSceneCreator
    {
        public const string MvpScenePath = "Assets/Scenes/V4_PlainsMvp.unity";
        public const string FullScenePath = "Assets/Scenes/V4_PlainsFull50Min.unity";
        private const string MainCatalogPath = "Assets/Art/AssetCatalog_Main.asset";

        [MenuItem("AiRougue/Create V4 Plains MVP Scene (15 Min · 3 Regions)")]
        public static void CreateScene()
        {
            CreatePlainsScene(MvpScenePath, V4RunMode.Mvp15Min);
        }

        [MenuItem("AiRougue/Create V4 Full 50-Min Scene (50 Min · 6 Regions)")]
        public static void CreateFull50MinScene()
        {
            CreatePlainsScene(FullScenePath, V4RunMode.Full50Min);
        }

        private static void CreatePlainsScene(string scenePath, V4RunMode mode)
        {
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            GameObject lightGo = new GameObject("Directional Light");
            Light light = lightGo.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.18f;
            light.color = new Color(1f, 0.96f, 0.90f);
            lightGo.transform.rotation = Quaternion.Euler(52f, -32f, 0f);

            GameObject camGo = new GameObject("Main Camera");
            camGo.tag = "MainCamera";
            UnityEngine.Camera cam = camGo.AddComponent<UnityEngine.Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.08f, 0.10f, 0.14f);
            cam.fieldOfView = 46f;
            camGo.AddComponent<AudioListener>();
            TopDownCameraFollow cameraFollow = camGo.AddComponent<TopDownCameraFollow>();
            camGo.transform.position = new Vector3(0f, 13.5f, -10.5f);
            camGo.transform.rotation = Quaternion.Euler(52f, 0f, 0f);

            GameObject playerGo = new GameObject("V4_Player");
            playerGo.transform.position = Vector3.zero;
            V4PlayerController player = playerGo.AddComponent<V4PlayerController>();

            GameObject systemsGo = new GameObject("V4_PlainsSystems");
            V4CombatPoolManager poolManager = systemsGo.AddComponent<V4CombatPoolManager>();
            V4PlainsRunManager runManager = systemsGo.AddComponent<V4PlainsRunManager>();
            V4PlainsHudView hudView = systemsGo.AddComponent<V4PlainsHudView>();
            V4WorkshopUiController workshopUi = systemsGo.AddComponent<V4WorkshopUiController>();
            V4WorldMapUiController worldMapUi = systemsGo.AddComponent<V4WorldMapUiController>();
            V4InteractModalUiController modalUi = systemsGo.AddComponent<V4InteractModalUiController>();

            AssetCatalog mainCatalog = AssetDatabase.LoadAssetAtPath<AssetCatalog>(MainCatalogPath);

            SerializedObject runSo = new SerializedObject(runManager);
            runSo.FindProperty("runMode").enumValueIndex = (int)mode;
            runSo.FindProperty("assetCatalog").objectReferenceValue = mainCatalog;
            runSo.FindProperty("cameraFollow").objectReferenceValue = cameraFollow;
            runSo.FindProperty("player").objectReferenceValue = player;
            runSo.FindProperty("combatPool").objectReferenceValue = poolManager;
            runSo.ApplyModifiedPropertiesWithoutUndo();

            BindUiManager(hudView, runManager);
            BindUiManager(workshopUi, runManager);
            BindUiManager(worldMapUi, runManager);
            BindUiManager(modalUi, runManager);

            string dir = Path.GetDirectoryName(scenePath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }

            EditorSceneManager.SaveScene(scene, scenePath);
            Debug.Log("[AiRougue] 已生成 V4 大平原生存场景 (" + mode + "): " + scenePath);
        }

        private static void BindUiManager(MonoBehaviour uiComp, V4PlainsRunManager manager)
        {
            SerializedObject so = new SerializedObject(uiComp);
            SerializedProperty prop = so.FindProperty("runManager");
            if (prop != null)
            {
                prop.objectReferenceValue = manager;
                so.ApplyModifiedPropertiesWithoutUndo();
            }
        }
    }
}
