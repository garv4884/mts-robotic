// One input layer for STEVE in VR: every action works with Quest controllers AND with a hand sign, so Quest hand
// tracking and the Rokoko gloves can do everything the controllers can.
//
//   Action                      Controller                    Hand sign (hand tracking or gloves)
//   Grasp (jaw), analog         trigger                       thumb-index pinch
//   Clutch (hold)               grip                          thumb-middle pinch
//   Pause + console menu        Y or Menu (toggle)            flat hand, palm up, held 0.6 s (toggle)
//   Next view                   X                             "V" sign (index + middle straight), held 0.6 s
//   Move the endoscope (hold)   A held + move both hands      both hands in a fist + move both hands
//   Click a menu button         trigger while the ray is on   pinch while the hand ray is on it (or poke it)
//
// While a hand shows a command sign (palm up, V, fist) its instrument is held still, so making the sign never moves
// the tool. Taking the headset off pauses. Everything here is in tracking space (the rig's local space).

using System.Collections.Generic;
using SteveRokoko;
using UnityEngine;
using UnityEngine.XR;
using UnityEngine.XR.Hands;

namespace SteveVR
{
    public enum HandSource { None, Controller, HandTracking, Glove }
    public enum PositionSource { None, Controller, HandTracking }

    /// <summary>One hand this frame, in tracking space.</summary>
    public struct HandState
    {
        public HandSource source;
        public bool tracked;
        /// <summary>The grip / wrist position is in headset tracking space (false for a glove without Quest hand tracking).</summary>
        public bool positionValid;
        /// <summary>Where the position comes from: a change re-anchors that hand (the two do not line up).</summary>
        public PositionSource positionSource;
        public Pose grip;          // controller grip pose / wrist pose
        public Pose aim;           // ray origin and direction (forward)
        public bool aimValid;
        public Vector3 pokeTip;    // controller tip / index fingertip
        public float grasp;        // 0 open .. 1 closed
        public bool clutch;
        public bool select;        // UI click (trigger / pinch)
        public bool palmUp, vSign, fist;
        /// <summary>Showing a command sign: the instrument of this hand must hold still.</summary>
        public bool commandPose;
    }

    [DefaultExecutionOrder(-200)] // before SteveVRHands (-150) and the teleop (-50)
    public sealed class SteveVRInput : MonoBehaviour
    {
        public static SteveVRInput Instance { get; private set; }

        [Header("Hand signs")]
        [Tooltip("Thumb-index distance (m) for an open / closed jaw.")]
        public float pinchOpen = 0.07f, pinchClosed = 0.015f;
        [Tooltip("Thumb-middle distance (m) below which the clutch is held.")]
        public float clutchPinch = 0.024f;
        [Tooltip("Seconds a palm-up or V sign must be held to fire (avoids accidents).")]
        public float dwell = 0.6f;
        [Tooltip("Finger curl (0 straight .. 1 fist) above which a finger counts as bent / below which straight.")]
        public float bent = 0.55f, straight = 0.3f;

        public readonly HandState[] hands = new HandState[2];

        /// <summary>Edge events this frame.</summary>
        public bool PauseToggled { get; private set; }
        public bool ViewNext { get; private set; }
        /// <summary>Held this frame.</summary>
        public bool CameraHeld { get; private set; }
        /// <summary>Headset on the head (false = taken off: pause).</summary>
        public bool UserPresent { get; private set; } = true;
        public Pose Head { get; private set; }
        /// <summary>0..1 progress of a dwell sign per hand (for the on-hand progress ring), and which sign.</summary>
        public readonly float[] dwellProgress = new float[2];
        public readonly string[] dwellSign = new string[2];

        readonly List<InputDevice> devices = new List<InputDevice>();
        readonly List<XRHandSubsystem> subsystems = new List<XRHandSubsystem>();
        readonly List<XRNodeState> nodes = new List<XRNodeState>();
        XRHandSubsystem handSub;
        RokokoLiveReceiver gloves;
        readonly bool[] prevPrimary = new bool[2], prevSecondary = new bool[2];
        bool prevMenu;
        readonly float[] palmSince = { -1f, -1f }, vSince = { -1f, -1f };
        readonly bool[] palmFired = new bool[2], vFired = new bool[2];
        float fistSince = -1f;
        float absentSince = -1f;

        static readonly InputFeatureUsage<Vector3> PointerPosition = new InputFeatureUsage<Vector3>("PointerPosition");
        static readonly InputFeatureUsage<Quaternion> PointerRotation = new InputFeatureUsage<Quaternion>("PointerRotation");

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Bootstrap()
        {
            UnityEngine.SceneManagement.SceneManager.sceneLoaded += (s, m) => Create();
            Create();
        }

        static void Create()
        {
            if (Instance != null || (!XRSettings.isDeviceActive && !XRSettings.enabled && !SteveVRRig.ForceWithoutXR)) return;
            var go = new GameObject("[SteveVRInput]");
            DontDestroyOnLoad(go);
            Instance = go.AddComponent<SteveVRInput>();
        }

        /// <summary>
        /// Test hook (Editor Play mode without a headset): when set, SimulatedHands and the Sim* commands replace the
        /// devices, so the whole VR pipeline (holds, pause, views, camera, teleop) can be driven from a script.
        /// </summary>
        public static bool Simulate;
        public static readonly HandState[] SimulatedHands = new HandState[2];
        public static bool SimPause, SimView, SimCamera;

        void Update()
        {
            PauseToggled = ViewNext = false;
            ReadHead();
            if (Simulate)
            {
                for (int i = 0; i < 2; i++) { hands[i] = SimulatedHands[i]; dwellProgress[i] = 0f; }
                PauseToggled = SimPause;
                ViewNext = SimView;
                CameraHeld = SimCamera;
                SimPause = SimView = false;
                UserPresent = true;
                absentSince = -1f;
                return;
            }

            if (handSub == null || !handSub.running)
            {
                subsystems.Clear();
                SubsystemManager.GetSubsystems(subsystems);
                handSub = subsystems.Count > 0 ? subsystems[0] : null;
            }

            if (gloves == null) gloves = FindAnyObjectByType<RokokoLiveReceiver>();
            var mode = SteveInputMode.Current;
            bool anyPrimary = false;
            for (int i = 0; i < 2; i++)
            {
                var h = new HandState();
                bool left = i == 0;
                bool primary = false, secondary = false;
                // The chosen source first; if it is not tracked, the other one (Quest switches between controllers and
                // hands by itself when the controllers are put down or picked up).
                bool menu = false, gotController = false;
                if (mode == InputMode.Controllers) gotController = ReadController(left, ref h, out primary, out secondary, out menu);
                if (!gotController) ReadHand(left, mode == InputMode.Gloves, ref h);
                if (h.source == HandSource.None && mode != InputMode.Controllers) gotController = ReadController(left, ref h, out primary, out secondary, out menu);
                if (left)
                {
                    if (gotController && menu && !prevMenu) PauseToggled = true;
                    prevMenu = gotController && menu;
                }

                // Controller buttons: Y (left secondary) = pause, X (left primary) = next view, A (right primary) held = camera.
                if (left && secondary && !prevSecondary[i]) PauseToggled = true;
                if (left && primary && !prevPrimary[i]) ViewNext = true;
                if (!left && primary) anyPrimary = true;
                prevPrimary[i] = primary;
                prevSecondary[i] = secondary;
                hands[i] = h;
            }

            // Hand signs (any non-controller hand).
            float now = Time.unscaledTime;
            for (int i = 0; i < 2; i++)
            {
                ref var h = ref hands[i];
                dwellProgress[i] = 0f;
                dwellSign[i] = null;
                if (h.source == HandSource.Controller || !h.tracked) { palmSince[i] = vSince[i] = -1f; palmFired[i] = vFired[i] = false; continue; }
                if (Dwell(h.palmUp, ref palmSince[i], ref palmFired[i], now, out float pp)) PauseToggled = true;
                if (Dwell(h.vSign, ref vSince[i], ref vFired[i], now, out float vp)) ViewNext = true;
                if (h.palmUp) { dwellProgress[i] = pp; dwellSign[i] = "Pause"; }
                else if (h.vSign) { dwellProgress[i] = vp; dwellSign[i] = "View"; }
            }

            bool fists = hands[0].fist && hands[1].fist;
            if (fists) { if (fistSince < 0f) fistSince = now; }
            else fistSince = -1f;
            CameraHeld = anyPrimary || (fists && now - fistSince > 0.15f);

            // Headset off for half a second = pause (as the da Vinci's head sensor locks the instruments).
            if (!UserPresent)
            {
                if (absentSince < 0f) absentSince = now;
            }
            else absentSince = -1f;
        }

        /// <summary>True once the headset has been off long enough to pause.</summary>
        public bool HeadsetOff => absentSince >= 0f && Time.unscaledTime - absentSince > 0.5f;

        bool Dwell(bool active, ref float since, ref bool fired, float now, out float progress)
        {
            progress = 0f;
            if (!active)
            {
                since = -1f;
                fired = false;
                return false;
            }

            if (since < 0f) since = now;
            progress = Mathf.Clamp01((now - since) / dwell);
            if (fired || progress < 1f) return false;
            fired = true; // once per sign: lower the hand and show it again to toggle back
            return true;
        }

        // ------------------------------------------------------------------ head

        void ReadHead()
        {
            InputTracking.GetNodeStates(nodes);
            foreach (var n in nodes)
            {
                if (n.nodeType != XRNode.CenterEye) continue;
                n.TryGetPosition(out var p);
                n.TryGetRotation(out var r);
                Head = new Pose(p, r);
            }

            InputDevices.GetDevicesAtXRNode(XRNode.Head, devices);
            bool present = true;
            foreach (var d in devices)
                if (d.isValid && d.TryGetFeatureValue(CommonUsages.userPresence, out bool p)) present = p;
            UserPresent = present;
        }

        // ------------------------------------------------------------------ controllers

        bool ReadController(bool left, ref HandState h, out bool primary, out bool secondary, out bool menu)
        {
            primary = secondary = menu = false;
            var side = left ? InputDeviceCharacteristics.Left : InputDeviceCharacteristics.Right;
            InputDevices.GetDevicesWithCharacteristics(InputDeviceCharacteristics.Controller | InputDeviceCharacteristics.HeldInHand | side, devices);
            foreach (var d in devices)
            {
                if (!d.isValid || !d.TryGetFeatureValue(CommonUsages.devicePosition, out var p)) continue;
                d.TryGetFeatureValue(CommonUsages.deviceRotation, out var r);
                d.TryGetFeatureValue(CommonUsages.trigger, out float trigger);
                d.TryGetFeatureValue(CommonUsages.gripButton, out bool grip);
                d.TryGetFeatureValue(CommonUsages.primaryButton, out primary);
                d.TryGetFeatureValue(CommonUsages.secondaryButton, out secondary);
                d.TryGetFeatureValue(CommonUsages.menuButton, out menu);
                h.source = HandSource.Controller;
                h.tracked = true;
                h.positionValid = true;
                h.positionSource = PositionSource.Controller;
                h.grip = new Pose(p, r);
                h.grasp = trigger;
                h.clutch = grip;
                h.select = trigger > 0.6f;
                h.pokeTip = p + r * new Vector3(0f, -0.02f, 0.06f);
                // Aim pose: the controller's pointer pose when the runtime exposes it, else the grip tilted forward.
                if (d.TryGetFeatureValue(PointerPosition, out var ap) && d.TryGetFeatureValue(PointerRotation, out var ar) && ar != default)
                    h.aim = new Pose(ap, ar);
                else h.aim = new Pose(h.pokeTip, r * Quaternion.Euler(35f, 0f, 0f));
                h.aimValid = true;
                return true;
            }

            return false;
        }

        // ------------------------------------------------------------------ hands and gloves

        void ReadHand(bool left, bool preferGloves, ref HandState h)
        {
            // Position and aim always come from Quest hand tracking (the gloves' positions are in Rokoko space);
            // the fingers come from the glove when it streams, else from hand tracking.
            bool haveXR = TryXRHand(left, out var wrist, out var palm, out var thumbTip, out var indexTip, out var middleTip, out var ringTip, out var curls);
            GloveHand g = default;
            bool haveGlove = preferGloves && gloves != null && gloves.HasStream && (g = gloves.Get(left ? SteveRokoko.Hand.Left : SteveRokoko.Hand.Right)).valid;
            if (!haveXR && !haveGlove) return;

            h.source = haveGlove ? HandSource.Glove : HandSource.HandTracking;
            h.tracked = haveXR || haveGlove;
            float thumbIndex, thumbMiddle;
            Vector3 palmNormal;
            if (haveGlove)
            {
                thumbIndex = g.pinchDistance >= 0f ? g.pinchDistance : 1f;
                thumbMiddle = g.thumbMiddle >= 0f ? g.thumbMiddle : 1f;
                curls = new Vector4(g.indexCurl, g.middleCurl, g.ringCurl, g.littleCurl);
                palmNormal = g.palmNormal; // Rokoko space: up is up there too
            }
            else
            {
                thumbIndex = Vector3.Distance(thumbTip, indexTip);
                thumbMiddle = Vector3.Distance(thumbTip, middleTip);
                palmNormal = palm.rotation * Vector3.down; // XR Hands palm joint: up = back of the hand
            }

            if (!haveXR && haveGlove)
            {
                // The headset's cameras do not see this gloved hand (gloves are hard to track): a Quest controller held
                // in it, or strapped to the wrist / back of the hand, gives the position instead. Rotation and fingers
                // still come from the glove.
                var c = new HandState();
                if (ReadController(left, ref c, out _, out _, out _))
                {
                    h.positionValid = true;
                    h.positionSource = PositionSource.Controller;
                    h.grip = c.grip;
                    h.pokeTip = c.pokeTip;
                    h.aim = c.aim;
                    h.aimValid = true;
                }
            }

            if (haveXR)
            {
                h.positionValid = true;
                h.positionSource = PositionSource.HandTracking;
                h.grip = wrist;
                h.pokeTip = indexTip;
                // Hand ray like the Quest system: from an estimated shoulder through the palm.
                Vector3 headFlatRight = Head.rotation * Vector3.right;
                headFlatRight.y = 0f;
                headFlatRight = headFlatRight.sqrMagnitude > 1e-4f ? headFlatRight.normalized : Vector3.right;
                Vector3 shoulder = Head.position + Vector3.down * 0.17f + headFlatRight * (left ? -0.17f : 0.17f);
                Vector3 dir = palm.position - shoulder;
                if (dir.sqrMagnitude > 1e-4f)
                {
                    h.aim = new Pose(palm.position, Quaternion.LookRotation(dir.normalized, Vector3.up));
                    h.aimValid = true;
                }
            }

            h.grasp = Mathf.InverseLerp(pinchOpen, pinchClosed, thumbIndex);
            h.select = h.grasp > 0.75f;
            bool pinching = thumbIndex < 0.035f;
            h.clutch = thumbMiddle < clutchPinch && !pinching;
            float meanCurl = (curls.x + curls.y + curls.z + curls.w) * 0.25f;
            h.palmUp = Vector3.Dot(palmNormal, Vector3.up) > 0.7f && meanCurl < straight && !pinching;
            h.vSign = curls.x < straight && curls.y < straight && curls.z > bent && curls.w > bent && !pinching;
            h.fist = curls.x > bent && curls.y > bent && curls.z > bent && curls.w > bent;
            h.commandPose = h.palmUp || h.vSign || h.fist;
        }

        bool TryXRHand(bool left, out Pose wrist, out Pose palm, out Vector3 thumbTip, out Vector3 indexTip, out Vector3 middleTip, out Vector3 ringTip, out Vector4 curls)
        {
            wrist = palm = default;
            thumbTip = indexTip = middleTip = ringTip = default;
            curls = default;
            if (handSub == null || !handSub.running) return false;
            var hand = left ? handSub.leftHand : handSub.rightHand;
            if (!hand.isTracked) return false;
            if (!hand.GetJoint(XRHandJointID.Wrist).TryGetPose(out wrist)) return false;
            if (!hand.GetJoint(XRHandJointID.Palm).TryGetPose(out palm)) palm = wrist;
            if (!Pos(hand, XRHandJointID.ThumbTip, out thumbTip) || !Pos(hand, XRHandJointID.IndexTip, out indexTip)) return false;
            Pos(hand, XRHandJointID.MiddleTip, out middleTip);
            Pos(hand, XRHandJointID.RingTip, out ringTip);
            curls = new Vector4(
                Curl(hand, wrist.position, XRHandJointID.IndexProximal, XRHandJointID.IndexIntermediate, XRHandJointID.IndexDistal, XRHandJointID.IndexTip),
                Curl(hand, wrist.position, XRHandJointID.MiddleProximal, XRHandJointID.MiddleIntermediate, XRHandJointID.MiddleDistal, XRHandJointID.MiddleTip),
                Curl(hand, wrist.position, XRHandJointID.RingProximal, XRHandJointID.RingIntermediate, XRHandJointID.RingDistal, XRHandJointID.RingTip),
                Curl(hand, wrist.position, XRHandJointID.LittleProximal, XRHandJointID.LittleIntermediate, XRHandJointID.LittleDistal, XRHandJointID.LittleTip));
            return true;
        }

        static bool Pos(XRHand hand, XRHandJointID id, out Vector3 p)
        {
            p = default;
            if (!hand.GetJoint(id).TryGetPose(out var pose)) return false;
            p = pose.position;
            return true;
        }

        /// <summary>Same measure as the glove receiver: MCP + PIP + DIP flexion, ~240 degrees = 1.</summary>
        static float Curl(XRHand hand, Vector3 wrist, XRHandJointID prox, XRHandJointID mid, XRHandJointID dist, XRHandJointID tip)
        {
            if (!Pos(hand, prox, out var a) || !Pos(hand, mid, out var b) || !Pos(hand, dist, out var c) || !Pos(hand, tip, out var d)) return 0f;
            Vector3 s0 = a - wrist, s1 = b - a, s2 = c - b, s3 = d - c;
            if (s0.sqrMagnitude < 1e-8f || s1.sqrMagnitude < 1e-8f || s2.sqrMagnitude < 1e-8f || s3.sqrMagnitude < 1e-8f) return 0f;
            return Mathf.Clamp01((Vector3.Angle(s0, s1) + Vector3.Angle(s1, s2) + Vector3.Angle(s2, s3)) / 240f);
        }

        // ------------------------------------------------------------------ haptics

        /// <summary>A controller pulse (no-op for hands and gloves). amplitude 0..1, seconds.</summary>
        public static void Pulse(int hand, float amplitude, float seconds)
        {
            if (Instance == null || hand < 0 || hand > 1 || Instance.hands[hand].source != HandSource.Controller) return;
            var side = hand == 0 ? InputDeviceCharacteristics.Left : InputDeviceCharacteristics.Right;
            InputDevices.GetDevicesWithCharacteristics(InputDeviceCharacteristics.Controller | InputDeviceCharacteristics.HeldInHand | side, Instance.devices);
            foreach (var d in Instance.devices)
                if (d.isValid && d.TryGetHapticCapabilities(out var caps) && caps.supportsImpulse)
                    d.SendHapticImpulse(0, Mathf.Clamp01(amplitude), seconds);
        }
    }
}
