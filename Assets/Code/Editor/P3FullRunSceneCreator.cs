using System.IO;
using AiRougue.Runtime.App;
using AiRougue.Runtime.CameraRig;
using AiRougue.Runtime.Combat.Bridge;
using AiRougue.Runtime.Combat.Player;
using AiRougue.Runtime.Combat.Projectile;
using AiRougue.Runtime.UI;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AiRougue.Editor
{
    /// <summary>
    /// 一键生成 P3 完整 5-6 层元气骑士式肉鸽探索场景（选角、地牢、小地图、商店重铸、Boss 与组合改绑全闭环）。
    /// </summary>
    public static class P3FullRunSceneCreator
    {
        private const string ScenePath = "Assets/Scenes/P3_DungeonRun.unity";

        [MenuItem("AiRougue/Create P3 Full Run Scene")]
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

            // 2. 2.5D 俯视角相机（严格跟随，无鼠标偏移）
            GameObject camGo = new GameObject("Main Camera");
            camGo.tag = "MainCamera";
            UnityEngine.Camera cam = camGo.AddComponent<UnityEngine.Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.09f, 0.11f, 0.15f);
            cam.fieldOfView = 45f;
            camGo.AddComponent<AudioListener>();
            TopDownCameraFollow cameraFollow = camGo.AddComponent<TopDownCameraFollow>();
            camGo.transform.position = new Vector3(0f, 12.5f, -9.5f);
            camGo.transform.rotation = Quaternion.Euler(52f, 0f, 0f);

            // 3. 玩家节点（关闭原型 1/2/3 热切换，走正式选角界面）
            GameObject playerGo = new GameObject("Player");
            playerGo.transform.position = Vector3.zero;
            PlayerController player = playerGo.AddComponent<PlayerController>();
            SerializedObject playerSo = new SerializedObject(player);
            playerSo.FindProperty("allowHotSwitchKeys").boolValue = false;
            playerSo.ApplyModifiedPropertiesWithoutUndo();

            // 4. 系统与 UI 节点
            GameObject systemsGo = new GameObject("RunSystems");
            CombatBridge bridge = systemsGo.AddComponent<CombatBridge>();
            ProjectilePool pool = systemsGo.AddComponent<ProjectilePool>();
            DungeonRunManager runManager = systemsGo.AddComponent<DungeonRunManager>();
            RunHudController hud = systemsGo.AddComponent<RunHudController>();

            SerializedObject runSo = new SerializedObject(runManager);
            runSo.FindProperty("combatBridge").objectReferenceValue = bridge;
            runSo.FindProperty("projectilePool").objectReferenceValue = pool;
            runSo.FindProperty("player").objectReferenceValue = player;
            runSo.FindProperty("cameraFollow").objectReferenceValue = cameraFollow;
            runSo.ApplyModifiedPropertiesWithoutUndo();

            SerializedObject hudSo = new SerializedObject(hud);
            hudSo.FindProperty("runManager").objectReferenceValue = runManager;
            hudSo.ApplyModifiedPropertiesWithoutUndo();

            string dir = Path.GetDirectoryName(ScenePath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }

            EditorSceneManager.SaveScene(scene, ScenePath);
            Debug.Log("[AiRougue] 已生成 P3 完整地牢探索场景: " + ScenePath + "，按 Play 即可选角开局！");
        }
    }
}
