using System.Collections.Generic;
using GloveTeleop.Unity;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace GloveTeleop.EditorTools
{
    public static class GloveTeleopMenu
    {
        [MenuItem("Tools/Glove Teleop/Create Settings Asset")]
        static void CreateSettings()
        {
            string folder = AssetDatabase.IsValidFolder("Assets/GloveTeleop") ? "Assets/GloveTeleop/Resources" : "Assets/Resources";
            if (!AssetDatabase.IsValidFolder(folder))
            {
                string parent = folder.Substring(0, folder.LastIndexOf('/'));
                AssetDatabase.CreateFolder(parent, "Resources");
            }
            string path = folder + "/" + GloveTeleopSettingsAsset.ResourceName + ".asset";
            var asset = AssetDatabase.LoadAssetAtPath<GloveTeleopSettingsAsset>(path);
            if (asset == null)
            {
                asset = ScriptableObject.CreateInstance<GloveTeleopSettingsAsset>();
                AssetDatabase.CreateAsset(asset, path);
                AssetDatabase.SaveAssets();
            }
            Selection.activeObject = asset;
            EditorGUIUtility.PingObject(asset);
        }

        [MenuItem("Tools/Glove Teleop/Add Rig To Open Scene")]
        static void AddRig()
        {
            if (Object.FindObjectOfType<GloveTeleopController>() != null)
            {
                Debug.Log("GloveTeleop: this scene already has a rig");
                return;
            }
            var go = new GameObject("GloveTeleop");
            go.AddComponent<GloveTeleopController>();
            go.AddComponent<GloveTeleopHud>();
            Undo.RegisterCreatedObjectUndo(go, "Add Glove Teleop Rig");
            EditorSceneManager.MarkSceneDirty(go.scene);
            Selection.activeGameObject = go;
        }

        // checks which arms the gloves would drive without entering play mode
        [MenuItem("Tools/Glove Teleop/Report Arms In Open Scenes")]
        static void ReportArms()
        {
            var roots = new List<Transform>();
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                Scene s = SceneManager.GetSceneAt(i);
                if (!s.isLoaded) continue;
                foreach (GameObject go in s.GetRootGameObjects()) roots.Add(go.transform);
            }
            var report = new List<string>();
            var settings = GloveTeleopSettingsAsset.LoadOrDefault();
            List<SteveArmBinding> arms = SteveArmDiscovery.Discover(roots, settings.steve, report);
            string header = arms.Count == 0 ? "GloveTeleop: no arms found" : "GloveTeleop: " + arms.Count + " arm(s)";
            Debug.Log(header + "\n" + string.Join("\n", report.ToArray()));
        }

        [MenuItem("Tools/Glove Teleop/Delete Saved Calibration")]
        static void DeleteCalibration()
        {
            CalibrationStore.Delete();
            Debug.Log("GloveTeleop: deleted " + CalibrationStore.FilePath);
        }
    }
}
