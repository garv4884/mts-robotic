using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace SteveRokoko.EditorTools
{
    public static class SteveRokokoSetup
    {
        public const string PrefabPath = "Assets/SteveRokoko/SteveRokokoTeleop.prefab";
        const string RigName = "SteveRokokoTeleop";

        static readonly string[] TaskScenes =
        {
            "Assets/Playground.unity", "Assets/Training1.unity", "Assets/Training1_LR.unity", "Assets/Training2.unity",
            "Assets/Training3.unity", "Assets/Training4.unity", "Assets/Thymectomy.unity", "Assets/Nephrectomy.unity",
            "Assets/LiverResection.unity", "Assets/Suturing.unity", "Assets/SCENETEMPLATE.unity"
        };

        /// <summary>Creates (or returns) the rig prefab: receiver + teleop + a disabled stream emulator.</summary>
        public static GameObject EnsurePrefab()
        {
            var existing = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            if (existing != null) return existing;
            var go = new GameObject(RigName);
            go.AddComponent<RokokoLiveReceiver>();
            var tele = go.AddComponent<SteveRokokoTeleop>();
            tele.receiver = go.GetComponent<RokokoLiveReceiver>();
            var emu = go.AddComponent<RokokoStreamEmulator>();
            emu.enabled = false;
            Directory.CreateDirectory(Path.GetDirectoryName(PrefabPath));
            var prefab = PrefabUtility.SaveAsPrefabAsset(go, PrefabPath);
            Object.DestroyImmediate(go);
            return prefab;
        }

        [MenuItem("STEVE/Rokoko Teleop/Add Rig To Open Scene")]
        public static void AddToOpenScene()
        {
            var scene = EditorSceneManager.GetActiveScene();
            if (AddToScene(scene)) EditorSceneManager.SaveScene(scene);
        }

        [MenuItem("STEVE/Rokoko Teleop/Add Rig To All Task Scenes")]
        public static void AddToAllScenes()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            string current = EditorSceneManager.GetActiveScene().path;
            var report = new List<string>();
            foreach (var path in TaskScenes)
            {
                if (!File.Exists(path)) continue;
                var scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
                bool added = AddToScene(scene);
                EditorSceneManager.SaveScene(scene);
                report.Add(path + (added ? ": added" : ": already present"));
            }
            if (!string.IsNullOrEmpty(current)) EditorSceneManager.OpenScene(current, OpenSceneMode.Single);
            Debug.Log("[SteveRokoko] " + string.Join("\n", report));
        }

        [MenuItem("STEVE/Rokoko Teleop/Remove Rig From Open Scene")]
        public static void RemoveFromOpenScene()
        {
            var scene = EditorSceneManager.GetActiveScene();
            foreach (var t in Object.FindObjectsByType<SteveRokokoTeleop>(FindObjectsInactive.Include))
                Object.DestroyImmediate(t.gameObject);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
        }

        [MenuItem("STEVE/Rokoko Teleop/Select Rig Prefab")]
        public static void SelectPrefab()
        {
            Selection.activeObject = EnsurePrefab();
            EditorGUIUtility.PingObject(Selection.activeObject);
        }

        public static bool AddToScene(UnityEngine.SceneManagement.Scene scene)
        {
            foreach (var root in scene.GetRootGameObjects())
                if (root.GetComponentInChildren<SteveRokokoTeleop>(true) != null) return false;
            var prefab = EnsurePrefab();
            var inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            inst.name = RigName;
            EditorSceneManager.MarkSceneDirty(scene);
            return true;
        }
    }
}
