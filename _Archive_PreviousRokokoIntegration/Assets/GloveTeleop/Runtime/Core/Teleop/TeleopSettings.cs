using System;
using System.Collections.Generic;

namespace GloveTeleop
{
    public enum TrackingMode
    {
        CoilPro = 0,     // gloves plus coil pro: drift free hand position and rotation
        GlovesOnly = 1,  // smartgloves alone: rotation and fingers only, translation from keys and mouse
        Hybrid = 2,      // smartgloves without coil pro: hands move Up/Down & Left/Right, keys move Front/Back
    }

    public enum TranslationSource
    {
        Auto = 0,
        HandPosition = 1,
        VirtualInput = 2,
        None = 3,
        Hybrid = 4,      // Planar (Up/Down, Left/Right) from glove; Depth (Front/Back) from keyboard
    }

    [Serializable]
    public class TrackingProfile
    {
        public OneEuroSettings position = new OneEuroSettings(1.2, 30.0, 1.0);
        public OneEuroSettings rotation = new OneEuroSettings(1.5, 4.0, 1.0);
        public double positionDeadband = 0.00005;   // m at the hand, 0.05 mm
        public double rotationDeadband = 0.0009;    // rad, 0.05 degrees
        public JumpGuardSettings jumpGuard = new JumpGuardSettings();
        public DriftCompensationSettings drift = new DriftCompensationSettings();
        public TranslationSource translation = TranslationSource.Auto;

        public static TrackingProfile CoilProDefaults() => new TrackingProfile();

        public static TrackingProfile GlovesOnlyDefaults()
        {
            var p = new TrackingProfile();
            p.rotation = new OneEuroSettings(1.2, 3.0, 1.0);
            p.rotationDeadband = 0.0015;
            return p;
        }

        public static TrackingProfile HybridDefaults()
        {
            var p = new TrackingProfile();
            p.position = new OneEuroSettings(1.2, 30.0, 1.0);
            p.rotation = new OneEuroSettings(1.2, 3.0, 1.0);
            p.positionDeadband = 0.0001; // 0.1 mm
            p.rotationDeadband = 0.0015;
            p.translation = TranslationSource.Hybrid;
            return p;
        }

        public static TrackingProfile PassThrough()
        {
            var p = new TrackingProfile();
            p.position = OneEuroSettings.PassThrough;
            p.rotation = OneEuroSettings.PassThrough;
            p.positionDeadband = 0;
            p.rotationDeadband = 0;
            return p;
        }
    }

    [Serializable]
    public class CameraControlSettings
    {
        public double motionScale = 0.5;
        // moving the hands left slides the scene left, like grabbing the view on the surgeon console
        public bool dragWorld = true;
        public bool useBothHands = true;
    }

    [Serializable]
    public class TeleopSettings
    {
        public TrackingMode trackingMode = TrackingMode.Hybrid;
        public TrackingProfile coilPro = TrackingProfile.CoilProDefaults();
        public TrackingProfile glovesOnly = TrackingProfile.GlovesOnlyDefaults();
        public TrackingProfile hybrid = TrackingProfile.HybridDefaults();

        // tool metres per hand metre, 3:1 2:1 1.5:1 1:1 5:1 like the console's fine/normal/quick
        public double[] motionScalePresets = { 1.0 / 3.0, 0.5, 1.0 / 1.5, 1.0, 0.2 };
        public int motionScaleIndex = 0;

        public ChannelSettings channel = new ChannelSettings();
        public IkSettings ik = new IkSettings();
        public HandShapeSettings shape = new HandShapeSettings();
        public OneEuroSettings closureFilter = new OneEuroSettings(2.0, 1.0, 1.0);
        public JawSettings jaw = new JawSettings();
        public GestureSettings gestures = new GestureSettings();
        public bool gestureActionsEnabled = false;
        public List<GestureBinding> gestureBindings = new List<GestureBinding>
        {
            new GestureBinding(HandGesture.ThumbLittle, TeleopAction.CycleArm, 0.6),
            new GestureBinding(HandGesture.ThumbRing, TeleopAction.ToggleClutch, 0.6),
        };
        public CameraControlSettings camera = new CameraControlSettings();

        public double trackingTimeout = 0.25;
        public double operatorYawDegrees = 0;
        public bool calibrateOperatorOnOpen = true;
        public string preferredLeftArm = "psm2";
        public string preferredRightArm = "psm1";
        public double[] homeInstrumentJoints = { 0, 0, 0.10, 0, 0, 0 };
        public bool startEnabled = true;
        // gloves only mode: arrow keys still move a tool while no glove is streaming, handy for checking a scene
        public bool keyboardOnlyWhenNoGloves = true;

        public TrackingProfile ActiveProfile
        {
            get
            {
                switch (trackingMode)
                {
                    case TrackingMode.CoilPro: return coilPro;
                    case TrackingMode.Hybrid: return hybrid;
                    default: return glovesOnly;
                }
            }
        }

        public double MotionScale
        {
            get
            {
                if (motionScalePresets == null || motionScalePresets.Length == 0) return 1.0 / 3.0;
                int i = Math.Max(0, Math.Min(motionScaleIndex, motionScalePresets.Length - 1));
                return motionScalePresets[i];
            }
        }

        public TranslationSource EffectiveTranslation
        {
            get
            {
                TranslationSource t = ActiveProfile.translation;
                if (t != TranslationSource.Auto) return t;
                switch (trackingMode)
                {
                    case TrackingMode.CoilPro: return TranslationSource.HandPosition;
                    case TrackingMode.Hybrid: return TranslationSource.Hybrid;
                    default: return TranslationSource.VirtualInput;
                }
            }
        }

        public static string ScaleLabel(double scale)
        {
            if (scale <= 0) return "?";
            if (scale >= 0.999) return string.Format("1:{0:0.#}", scale);
            return string.Format("{0:0.#}:1", 1.0 / scale);
        }
    }

    public sealed class TeleopCommands
    {
        public bool clutchHeld;
        public readonly bool[] clutchToggle = new bool[2];
        public readonly bool[] cycleArm = new bool[2];
        public readonly string[] assignArm = new string[2];
        public bool swapArms;
        public bool cameraHeld;
        public bool calibrateOpen;
        public bool calibratePinch;
        public bool calibrateFist;
        public bool toggleEnabled;
        public bool cycleMotionScale;
        public bool toggleTrackingMode;
        public bool home;
        public readonly Vec3[] virtualDelta = new Vec3[2];  // operator frame metres at the hand

        public void Clear()
        {
            clutchHeld = false;
            clutchToggle[0] = clutchToggle[1] = false;
            cycleArm[0] = cycleArm[1] = false;
            assignArm[0] = assignArm[1] = null;
            swapArms = false;
            cameraHeld = false;
            calibrateOpen = calibratePinch = calibrateFist = false;
            toggleEnabled = cycleMotionScale = toggleTrackingMode = home = false;
            virtualDelta[0] = virtualDelta[1] = Vec3.Zero;
        }
    }
}
