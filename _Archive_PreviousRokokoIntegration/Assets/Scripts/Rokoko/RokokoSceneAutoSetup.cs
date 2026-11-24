// RokokoSceneAutoSetup.cs
// Automatically configures any STEVE scene or the world.prefab for Rokoko Smartgloves + Coil Pro.
// Works BOTH at edit-time via the "Rokoko" menu and automatically at runtime when you hit Play!

using System.Collections.Generic;
using UnityEngine;

#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.SceneManagement;
#endif

namespace STEVE.Rokoko
{
    public static class RokokoSceneAutoSetup
    {
        /// <summary>
        /// Automatically called by Unity when entering Play mode in ANY scene.
        /// Ensures you don't even need to click a menu button — it configures on play!
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        public static void RuntimeAutoSetup()
        {
            SetupScene(isRuntime: true);
        }

#if UNITY_EDITOR
        [MenuItem("Rokoko/Auto-Configure Active Scene", priority = 0)]
        public static void EditorAutoSetupScene()
        {
            SetupScene(isRuntime: false);
        }

        [MenuItem("Rokoko/Configure Robot Prefab (world.prefab)", priority = 3)]
        public static void EditorConfigurePrefab()
        {
            string prefabPath = "Assets/world.prefab";
            GameObject prefabRoot = PrefabUtility.LoadPrefabContents(prefabPath);
            if (prefabRoot == null)
            {
                EditorUtility.DisplayDialog("Error", "Could not load Assets/world.prefab", "OK");
                return;
            }

            ConfigureRobotGameObject(prefabRoot);

            PrefabUtility.SaveAsPrefabAsset(prefabRoot, prefabPath);
            PrefabUtility.UnloadPrefabContents(prefabRoot);

            Debug.Log("[Rokoko AutoSetup] ✓ Assets/world.prefab permanently configured for Rokoko across all 11 STEVE surgical scenes!");
        }
#endif

        public static void SetupScene(bool isRuntime)
        {
            // 1. Ensure Rokoko StudioManager exists in scene
            var sm = Object.FindAnyObjectByType<global::Rokoko.StudioManager>();
            if (sm == null)
            {
                var mgrGo = new GameObject("RokokoManager");
                sm = mgrGo.AddComponent<global::Rokoko.StudioManager>();
                sm.receivePort = 14043;
                sm.useLZ4Compression = true;
                sm.autoGenerateInputsWhenNoOverridesFound = false;
                sm.showDefaultActorWhenNoData = false;
                Debug.Log("[Rokoko AutoSetup] ✓ Created 'RokokoManager' with StudioManager listening on port 14043.");
            }

            // 2. Find the ROBOT GameObject in the active scene
            var robot = GameObject.FindWithTag("ROBOT");
            if (robot == null) robot = GameObject.Find("ROBOT");
            if (robot == null) robot = GameObject.Find("world");

            if (robot == null)
            {
                Debug.LogWarning("[Rokoko AutoSetup] ⚠ Could not find 'ROBOT' or 'world' in the active scene.");
                return;
            }

            // 3. Configure robot components
            ConfigureRobotGameObject(robot);

#if UNITY_EDITOR
            if (!isRuntime)
            {
                EditorUtility.SetDirty(robot);
                if (sm != null) EditorUtility.SetDirty(sm.gameObject);
                EditorSceneManager.MarkSceneDirty(robot.scene);
                Debug.Log($"[Rokoko AutoSetup] ✓ Active scene configured for Rokoko Smartgloves! StudioManager port {sm.receivePort}, attached to {robot.name}.");
            }
#endif
        }

        public static void ConfigureRobotGameObject(GameObject robot)
        {
            if (robot == null) return;

            // Ensure ROBOT tag is applied
            if (!robot.CompareTag("ROBOT"))
            {
                try { robot.tag = "ROBOT"; } catch { }
            }

            // Attach RokokoPSMController
            var ctrl = robot.GetComponent<RokokoPSMController>();
            if (ctrl == null)
                ctrl = robot.AddComponent<RokokoPSMController>();
            ctrl.AutoDetectBindings();

            // Attach RokokoGloveInputProcessor
            var proc = robot.GetComponent<RokokoGloveInputProcessor>();
            if (proc == null)
                proc = robot.AddComponent<RokokoGloveInputProcessor>();

            // Attach GrabProviderBridge
            var bridge = robot.GetComponent<RosSharp.RosBridgeClient.RokokoGrabProviderBridge>();
            if (bridge == null)
                bridge = robot.AddComponent<RosSharp.RosBridgeClient.RokokoGrabProviderBridge>();
            bridge.rokokoController = ctrl;

            // Auto-wire JointJawSubscriber for fallback
            var jawSubs = robot.GetComponentsInChildren<RosSharp.RosBridgeClient.JointJawSubscriber>(true);
            foreach (var js in jawSubs)
            {
                if (js.Topic.Contains("PSM1") || js.name.Contains("psm1") || js.name.Contains("PSM1"))
                    bridge.jawSubscriberPSM1 = js;
                else if (js.Topic.Contains("PSM2") || js.name.Contains("psm2") || js.name.Contains("PSM2"))
                    bridge.jawSubscriberPSM2 = js;
            }

            // Attach InputModeManager
            var imm = robot.GetComponent<RokokoInputModeManager>();
            if (imm == null)
                imm = robot.AddComponent<RokokoInputModeManager>();
            imm.rokokoController = ctrl;
            imm.gloveProcessor = proc;

            // Auto-populate ROS subscribers to disable in Rokoko mode
            if (imm.rosSubscribersToDisable == null)
                imm.rosSubscribersToDisable = new List<Behaviour>();
            
            var allSubs = robot.GetComponentsInChildren<RosSharp.RosBridgeClient.UnitySubscriber<RosSharp.RosBridgeClient.MessageTypes.Sensor.JointState>>(true);
            foreach (var s in allSubs)
            {
                if (!imm.rosSubscribersToDisable.Contains(s))
                    imm.rosSubscribersToDisable.Add(s);
            }

            // Attach ArmSwitcher
            var switcher = robot.GetComponent<RokokoArmSwitcher>();
            if (switcher == null)
                switcher = robot.AddComponent<RokokoArmSwitcher>();
            switcher.psmController = ctrl;
            switcher.AutoPopulateArms();

            // Attach DebugVisualizer (live HUD)
            var viz = robot.GetComponent<RokokoDebugVisualizer>();
            if (viz == null)
                viz = robot.AddComponent<RokokoDebugVisualizer>();
            var inputSwitcher = Object.FindAnyObjectByType<InputSourceSwitcher>();
            if (inputSwitcher != null && inputSwitcher.currentMode != InputSourceMode.YourSolution)
            {
                ctrl.rokokoModeActive = false;
                ctrl.enabled = false;
                viz.showGUIOverlay = false;
            }
            else
            {
                viz.showGUIOverlay = true;
            }

            Debug.Log($"[Rokoko AutoSetup] ✓ All Rokoko components configured on '{robot.name}'.");
        }
    }
}
