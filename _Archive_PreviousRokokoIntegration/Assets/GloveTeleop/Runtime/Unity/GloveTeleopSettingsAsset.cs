using UnityEngine;

namespace GloveTeleop.Unity
{
    // optional. put one at Resources/GloveTeleopSettings (Tools > Glove Teleop > Create Settings Asset),
    // without it everything runs on these defaults
    [CreateAssetMenu(menuName = "Glove Teleop/Settings", fileName = ResourceName)]
    public sealed class GloveTeleopSettingsAsset : ScriptableObject
    {
        public const string ResourceName = "GloveTeleopSettings";

        [Tooltip("create the rig by itself when play starts, in every scene")]
        public bool autoBootstrap = true;
        public bool keepAcrossScenes = true;
        public bool showHud = true;
        public bool persistCalibration = true;

        public TeleopSettings teleop = new TeleopSettings();
        public RokokoStreamSettings rokoko = new RokokoStreamSettings();
        public SteveDiscoverySettings steve = new SteveDiscoverySettings();
        public KeyBindings keys = new KeyBindings();

        public static GloveTeleopSettingsAsset LoadOrDefault()
        {
            var asset = Resources.Load<GloveTeleopSettingsAsset>(ResourceName);
            if (asset != null) return asset;
            var defaults = CreateInstance<GloveTeleopSettingsAsset>();
            defaults.name = ResourceName + " (defaults)";
            defaults.hideFlags = HideFlags.DontSave;
            return defaults;
        }

        // the engine changes mode, scale and yaw at runtime, work on a copy so the asset file stays as authored
        public TeleopSettings CloneTeleop() => JsonUtility.FromJson<TeleopSettings>(JsonUtility.ToJson(teleop));
    }
}
