using UnityEngine;

namespace GloveTeleop.Unity
{
    // no scene edits needed: the rig creates itself on play and survives steve's scene switching
    public static class GloveTeleopBootstrap
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            var asset = Resources.Load<GloveTeleopSettingsAsset>(GloveTeleopSettingsAsset.ResourceName);
            if (asset != null && !asset.autoBootstrap) return;
            if (Object.FindObjectOfType<GloveTeleopController>() != null) return;

            // If InputSourceSwitcher exists and is set to YourSolution (value 0), skip bootstrap
            foreach (var mb in Object.FindObjectsOfType<MonoBehaviour>())
            {
                if (mb.GetType().Name == "InputSourceSwitcher")
                {
                    var modeField = mb.GetType().GetField("currentMode");
                    if (modeField != null)
                    {
                        int modeValue = (int)modeField.GetValue(mb);
                        if (modeValue == 0) // InputSourceMode.YourSolution
                            return;
                    }
                    break;
                }
            }

            Create(asset);
        }

        public static GloveTeleopController Create(GloveTeleopSettingsAsset asset)
        {
            var go = new GameObject("GloveTeleop");
            go.SetActive(false);
            var controller = go.AddComponent<GloveTeleopController>();
            controller.settingsAsset = asset;
            go.AddComponent<GloveTeleopHud>();
            go.SetActive(true);
            return controller;
        }
    }
}
