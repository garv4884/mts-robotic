// RokokoPSMController.cs
// Core integration script: receives live Rokoko Smartglove data and drives
// PSM arm joints on the da Vinci STEVE robot.
//
// Architecture:
//  - Hooks into the existing Rokoko StudioManager's actor override list.
//  - Each frame it receives an ActorFrame, extracts hand/wrist pose, converts
//    it to PSM joint commands, and applies them directly to the robot's
//    URDF joint transforms (bypassing ROS when in Rokoko mode).
//  - Works alongside ROS: you can switch input source at runtime.
//  - Supports arm-slot switching (PSM1, PSM2, PSM3 …) with configurable key bindings.
//
// Attach to: The ROBOT root GameObject (same level as existing ROS subscribers).

using System.Collections.Generic;
using Rokoko;
using Rokoko.Core;
using Rokoko.Helper;
using Rokoko.Inputs;
using RosSharp.RosBridgeClient;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace STEVE.Rokoko
{
    /// <summary>
    /// Enumerates which physical PSM arm a glove is mapped to.
    /// </summary>
    public enum PSMSlot { PSM1 = 0, PSM2 = 1, PSM3 = 2, PSM4 = 3 }

    /// <summary>
    /// Drives one PSM arm from one Rokoko hand stream.
    /// </summary>
    [System.Serializable]
    public class HandArmBinding
    {
        [Tooltip("Which glove hand streams this binding (false = right hand / PSM1, true = left hand / PSM2)")]
        public bool isLeftHand = true;

        [Tooltip("Which PSM slot this hand controls")]
        public PSMSlot targetSlot = PSMSlot.PSM1;

        [Tooltip("Root transform of the PSM arm (e.g. the 'psm1' GameObject) - permanently anchored to patient cart/trocar")]
        public Transform psmRoot;

        [Header("IK Kinematic Chain")]
        [Tooltip("Yaw joint transform (psmX_yaw_link)")]
        public Transform yawLink;

        [Tooltip("Pitch joint transform (psmX_pitch_end_link)")]
        public Transform pitchEndLink;

        [Tooltip("Prismatic insertion link (psmX_main_insertion_link)")]
        public Transform mainInsertionLink;

        [Tooltip("Tool roll link (psmX_tool_roll_link)")]
        public Transform toolRollLink;

        [Tooltip("Tool wrist pitch link (psmX_tool_pitch_link)")]
        public Transform toolPitchLink;

        [Tooltip("Tool wrist yaw link (psmX_tool_yaw_link)")]
        public Transform toolYawLink;

        [Tooltip("Tool tip transform (PSM_TIP / PSM_TIP2)")]
        public Transform tipTransform;

        [Tooltip("Remote center of motion link (psmX_remote_center_link)")]
        public Transform remoteCenterLink;

        [Header("Gripper Links")]
        [Tooltip("Gripper jaw1 transform (psmX_tool_gripper1_link)")]
        public Transform jawTransform1;

        [Tooltip("Gripper jaw2 transform (psmX_tool_gripper2_link)")]
        public Transform jawTransform2;

        [Tooltip("JointJawSubscriber component on the tip (drives STEVE JawMapper and ROS subscriber)")]
        public RosSharp.RosBridgeClient.JointJawSubscriber jawSubscriber;

        [Tooltip("Maximum jaw opening angle in degrees")]
        public float maxJawAngle = 60f;

        [Tooltip("Scale factor applied to wrist translation (0.25 = surgical 1:4 scale)")]
        public float translationScale = 0.25f;

        [Tooltip("Whether this binding is currently active")]
        public bool isActive = true;

        [HideInInspector] public Vector3    calibratedWristPosition = Vector3.zero;
        [HideInInspector] public Quaternion calibratedWristRotation = Quaternion.identity;
        [HideInInspector] public bool       isCalibrated            = false;

        // Reference pose stored at calibration time
        [HideInInspector] public Quaternion psmBaseRotation = Quaternion.identity;
        [HideInInspector] public Vector3    psmBasePosition = Vector3.zero;

        // IK Reference pose
        [HideInInspector] public Vector3    baseTipPosition = Vector3.zero;
        [HideInInspector] public Quaternion baseTipRotation = Quaternion.identity;
        [HideInInspector] public Vector3    initialInsertionLocalPos = Vector3.zero;
        [HideInInspector] public Vector3    keyboardOffset = Vector3.zero;
    }

    /// <summary>
    /// Main Rokoko → STEVE PSM integration MonoBehaviour.
    /// </summary>
    public class RokokoPSMController : Actor
    {
        // ================================================================== //
        // Inspector fields                                                     //
        // ================================================================== //

        [Header("Rokoko Profile")]
        [Tooltip("Actor profile name in Rokoko Studio. Supports '*' to auto-bind to whichever actor is streaming.")]
        public string rokokoProfileName = "Newton";

        [Header("Input Source")]
        [Tooltip("When true, Rokoko gloves drive the PSM arms. False = ROS mode.")]
        public bool rokokoModeActive = true;

        [Tooltip("Whether to drive arm kinematics via legacy solver (set false when GloveTeleop handles IK).")]
        public bool driveArms = true;

        [Tooltip("Whether to process gesture events (clutch, logging toggle, VF toggle, etc.).")]
        public bool processGestures = true;

        [Tooltip("Toggle Rokoko/ROS input mode at runtime")]
        public KeyCode toggleInputModeKey = KeyCode.F1;

        [Header("Arm Bindings")]
        [Tooltip("Configure which hand → which PSM arm. Add 3+ entries for multi-arm setups.")]
        public List<HandArmBinding> armBindings = new List<HandArmBinding>();

        [Header("Arm Slot Switching")]
        [Tooltip("Cycle LEFT hand to next PSM slot")]
        public KeyCode cycleLeftArmKey  = KeyCode.LeftBracket;
        [Tooltip("Cycle RIGHT hand to next PSM slot")]
        public KeyCode cycleRightArmKey = KeyCode.RightBracket;

        [Header("Calibration")]
        [Tooltip("Hold hands in neutral pose and press this key to calibrate")]
        public KeyCode calibrateKey = KeyCode.C;
        [Tooltip("Seconds of averaging for calibration capture")]
        public float calibrationDuration = 2f;

        [Header("Position Filtering (Coil Pro)")]
        [Tooltip("One-Euro filter MinCutoff — lower = smoother at rest")]
        [Range(0.001f, 5f)]  public float minCutoff = 0.5f;
        [Tooltip("One-Euro filter Beta — higher = more responsive to fast motion")]
        [Range(0.0001f, 5f)] public float beta      = 0.007f;
        [Tooltip("One-Euro filter DCutoff")]
        [Range(0.1f,   5f)]  public float dCutoff   = 1.0f;

        [Header("Teleoperation Sensitivity & Workspace Envelope")]
        [Tooltip("Global translation scale (0.25 = 1:4 surgical scale, standard for da Vinci)")]
        [Range(0.05f, 1.0f)] public float globalTranslationScale = 0.25f;

        [Tooltip("Max reach radius in meters from initial base pose. Prevents arms from physically disconnecting from the robot stand/cart.")]
        [Range(0.05f, 0.40f)] public float maxArmTravelRadius = 0.18f;

        [Tooltip("Follow speed for wrist rotation (Slerp). Higher = more responsive, lower = smoother")]
        [Range(5f, 50f)] public float rotationFollowSpeed = 22f;

        [Tooltip("Rotation sensitivity factor (0.8 = slight surgical damping, 1.0 = 1:1 rotation)")]
        [Range(0.2f, 1.5f)] public float rotationSensitivity = 0.85f;

        [Header("Inverse Kinematics & Hand Isolation")]
        [Tooltip("Deadzone in meters for hand movement from neutral. Micro-twitches, breathing, and resting hand posture below this threshold will NOT move the robot arm (guarantees strict hand isolation).")]
        [Range(0.001f, 0.02f)] public float handMotionDeadzone = 0.003f;

        [Tooltip("Number of CCD IK solver iterations per frame")]
        [Range(1, 20)] public int ikIterations = 8;

        [Tooltip("Enable prismatic shaft insertion calculation along instrument axis")]
        public bool enablePrismaticInsertion = true;

        [Tooltip("Minimum insertion limit (local Y)")]
        public float minInsertionY = -0.10f;

        [Tooltip("Maximum insertion limit (local Y)")]
        public float maxInsertionY = 0.45f;

        [Header("Planar Glove Motion + Keyboard Depth")]
        [Tooltip("When true, glove displacement only drives Up/Down (Y) and Left/Right (X). Front/Back depth (insertion) is driven strictly via keyboard keys (W/S or E/Q for left arm, Up/Down arrow or ]/[ for right arm). This matches Smartgloves without Coil Pro.")]
        public bool glovePlanarTrackingOnly = true;

        [Header("Desk Testing Assistance (Without Coil Pro)")]
        [Tooltip("Enables keyboard/mouse translation offset so you can navigate the arm in 3D space when testing with gloves alone without Coil Pro.")]
        public bool enableKeyboardTranslationAssistance = true;

        [Tooltip("Speed in m/s for keyboard translation (WASD / Arrow keys for horizontal plane)")]
        [Range(0.01f, 0.20f)] public float keyboardTranslationSpeed = 0.05f;

        [Tooltip("Speed in m/s for vertical/insertion depth adjustment (E/Q, PageUp/PageDown, or Mouse Scroll Wheel)")]
        [Range(0.01f, 0.20f)] public float keyboardInsertionSpeed = 0.04f;

        [Tooltip("Index of the arm currently controlled by keyboard assistance (0 = PSM1 / Right, 1 = PSM2 / Left). Press T to toggle.")]
        public int keyboardAssistedArmIndex = 0;

        [Header("Gesture-to-Scene Events")]
        [Tooltip("Both hands fully closed simultaneously = toggle VF")]
        public bool enableBothGripTogglesVF = true;

        [Tooltip("Left fist (grip > 0.9) held 2 s = toggle data logging")]
        public bool enableLeftFistLogging = true;

        [Tooltip("Right fist (grip > 0.9) held 2 s = safety override (zero haptics)")]
        public bool enableRightFistSafetyOverride = true;

        [Tooltip("Right hand pinch + left hand pinch simultaneously = load next scene")]
        public bool enableDualPinchNextScene = false;

        [Header("Clutch (Teleoperation Decouple)")]
        [Tooltip("Key to engage clutch (freeze arms to reposition hands comfortably).")]
        public KeyCode clutchKey = KeyCode.Space;
        [Tooltip("When true, an open flat palm (all fingers relaxed/spread) triggers clutch mode.")]
        public bool enableOpenPalmClutch = false;
        [Tooltip("When true, index pointing activates STEVE pointer visualizer.")]
        public bool enablePointingGestureForPointer = true;

        public bool isClutched { get; private set; } = false;
        private bool _wasClutched = false;

        [Header("Gesture Hold Timers")]
        public float fistHoldDuration = 2.0f;
        public float dualGripHoldDuration = 0.8f;

        // ================================================================== //
        // Private state                                                        //
        // ================================================================== //

        private RokokoGloveInputProcessor _gloveProcessor;
        private GloveFrameData            _gloveData = new GloveFrameData();

        // One-Euro filters per hand (position only — rotation uses SLERP internally)
        private OneEuroFilterVec3 _leftPositionFilter;
        private OneEuroFilterVec3 _rightPositionFilter;

        // Gesture hold timers
        private float _leftFistTimer    = 0f;
        private float _rightFistTimer   = 0f;
        private float _dualGripTimer    = 0f;
        private float _dualPinchTimer   = 0f;
        private bool  _lastDualGrip     = false;
        private bool  _lastDualPinch    = false;
        private bool  _lastLeftFist     = false;
        private bool  _lastRightFist    = false;

        private bool    _isCalibrating          = false;
        private float   _calibrationTimer        = 0f;
        private Vector3 _calibAccumLeft          = Vector3.zero;
        private Vector3 _calibAccumRight         = Vector3.zero;
        private int     _calibSamples            = 0;

        // ================================================================== //
        // Unity lifecycle                                                      //
        // ================================================================== //

        protected override void Awake()
        {
            // We do NOT call base.Awake() because Actor requires a Humanoid animator
            // which the robot does not have. We register as an override manually.
            profileName = string.IsNullOrEmpty(rokokoProfileName) ? "*" : rokokoProfileName;
        }

        private void Start()
        {
            // Register with StudioManager so we receive actor frames
            StudioManager.AddActorOverride(this);

            // Glove processor lives on the same GameObject
            _gloveProcessor = GetComponent<RokokoGloveInputProcessor>();
            if (_gloveProcessor == null)
                _gloveProcessor = gameObject.AddComponent<RokokoGloveInputProcessor>();

            // Position filters
            _leftPositionFilter  = new OneEuroFilterVec3(minCutoff, beta, dCutoff);
            _rightPositionFilter = new OneEuroFilterVec3(minCutoff, beta, dCutoff);

            if (armBindings == null || armBindings.Count == 0 || armBindings.TrueForAll(b => b.psmRoot == null))
            {
                AutoDetectBindings();
            }

            // Store initial PSM base and tip poses for IK control
            foreach (var binding in armBindings)
            {
                if (binding.psmRoot != null)
                {
                    binding.psmBaseRotation = binding.psmRoot.rotation;
                    binding.psmBasePosition = binding.psmRoot.position;
                }
                if (binding.tipTransform != null)
                {
                    binding.baseTipPosition = binding.tipTransform.position;
                    binding.baseTipRotation = binding.tipTransform.rotation;
                }
                if (binding.mainInsertionLink != null)
                {
                    binding.initialInsertionLocalPos = binding.mainInsertionLink.localPosition;
                }
            }

            UpdateStatusUI();
            UpdateArmSlotUI();
        }

        private void Update()
        {
            HandleKeyInput();

            if (_isCalibrating)
                UpdateCalibration();

            // Apply Rokoko input to arm bindings (either hand active is sufficient)
            if (rokokoModeActive && driveArms && (_gloveData.leftHand.hasData || _gloveData.rightHand.hasData))
                ApplyGloveDataToArms();

            // Gesture-based scene events (runs even when no new actor frame yet)
            if (rokokoModeActive && processGestures)
                HandleGestureEvents();
        }

        // ================================================================== //
        // Rokoko Actor override — called by StudioManager each frame          //
        // ================================================================== //

        /// <summary>
        /// Called by Rokoko StudioManager when a new ActorFrame arrives.
        /// We extract glove data here and cache it for Update().
        /// </summary>
        public override void UpdateActor(ActorFrame actorFrame)
        {
            // Keep profile name synced with incoming stream
            profileName = actorFrame.name;
            rokokoProfileName = actorFrame.name;

            // Feed into glove processor
            _gloveProcessor.UpdateFromActorFrame(actorFrame);
            _gloveData = _gloveProcessor.LatestFrame;

            // Accumulate calibration samples if in progress
            if (_isCalibrating)
            {
                _calibAccumLeft  += _gloveData.leftHand.wristPosition;
                _calibAccumRight += _gloveData.rightHand.wristPosition;
                _calibSamples++;
            }
        }

        // ================================================================== //
        // Arm driving                                                          //
        // ================================================================== //

        private void ApplyGloveDataToArms()
        {
            // Evaluate Clutch condition (holding clutch key or resting with open palm)
            bool keyClutch = Input.GetKey(clutchKey);
            bool palmClutch = enableOpenPalmClutch &&
                              (_gloveData.leftHand.hasData && _gloveData.leftHand.gripValue < 0.08f && !_gloveData.leftHand.isPinching) &&
                              (_gloveData.rightHand.hasData && _gloveData.rightHand.gripValue < 0.08f && !_gloveData.rightHand.isPinching);
            isClutched = keyClutch || palmClutch;

            // Sync with STEVE's built-in PedalClutchSubscriber so the UI turns white (clutched)
            var mgr = GameObject.Find("Manager");
            if (mgr != null)
            {
                var pcs = mgr.GetComponent<PedalClutchSubscriber>();
                if (pcs != null) pcs.pressed = isClutched;
            }

            // When releasing clutch, recenter offsets so hands resume smoothly with zero teleport
            if (_wasClutched && !isClutched)
            {
                foreach (var b in armBindings)
                {
                    if (b.tipTransform == null && b.psmRoot == null) continue;
                    GloveHandData h = b.isLeftHand ? _gloveData.leftHand : _gloveData.rightHand;
                    if (!h.hasData) continue;
                    b.calibratedWristPosition = h.wristPosition;
                    b.calibratedWristRotation = h.wristRotation;
                    if (b.tipTransform != null)
                    {
                        b.baseTipPosition = b.tipTransform.position;
                        b.baseTipRotation = b.tipTransform.rotation;
                    }
                    if (b.mainInsertionLink != null)
                    {
                        b.initialInsertionLocalPos = b.mainInsertionLink.localPosition;
                    }
                }
                _leftPositionFilter?.Reset();
                _rightPositionFilter?.Reset();
            }
            _wasClutched = isClutched;

            Transform camT = Camera.main != null ? Camera.main.transform : null;
            if (camT == null)
            {
                var camGo = GameObject.Find("CameraR_ECM");
                if (camGo != null) camT = camGo.transform;
            }
            Vector3 camRight = camT != null ? camT.right : Vector3.right;
            Vector3 camUp    = camT != null ? camT.up : Vector3.up;
            Vector3 camFwd   = camT != null ? camT.forward : Vector3.forward;

            foreach (var binding in armBindings)
            {
                if (!binding.isActive || binding.psmRoot == null) continue;

                // STRICT HAND ISOLATION:
                // Left glove data routes EXCLUSIVELY to left-hand bindings.
                // Right glove data routes EXCLUSIVELY to right-hand bindings.
                GloveHandData hand = binding.isLeftHand
                    ? _gloveData.leftHand
                    : _gloveData.rightHand;

                if (!hand.hasData) continue;

                Vector3 rawPos = hand.wristPosition;
                if (!binding.isCalibrated)
                {
                    // Auto-calibrate on first data if user hasn't pressed C yet
                    binding.calibratedWristPosition = rawPos;
                    binding.calibratedWristRotation  = hand.wristRotation;
                    if (binding.tipTransform != null)
                    {
                        binding.baseTipPosition = binding.tipTransform.position;
                        binding.baseTipRotation = binding.tipTransform.rotation;
                    }
                    if (binding.mainInsertionLink != null)
                    {
                        binding.initialInsertionLocalPos = binding.mainInsertionLink.localPosition;
                    }
                    binding.isCalibrated = true;
                }

                // --- 1. Hand Isolation Deadzone & Displacement Filtering ---
                Vector3 rawDelta = rawPos - binding.calibratedWristPosition;
                float rawDist = rawDelta.magnitude;

                Vector3 effectiveDelta = Vector3.zero;
                if (rawDist > handMotionDeadzone)
                {
                    // Smooth ramp past deadzone threshold to eliminate abrupt jumping
                    float ramped = (rawDist - handMotionDeadzone);
                    effectiveDelta = rawDelta.normalized * ramped;
                }

                effectiveDelta *= (binding.translationScale * globalTranslationScale);

                // Isolate planar motion (Up/Down and Left/Right only) from glove
                if (glovePlanarTrackingOnly)
                {
                    // Project glove motion exclusively onto camera view plane (Up/Down and Left/Right).
                    // Front/Back depth is zeroed from the gloves and driven strictly via keyboard keys.
                    float sideways = Vector3.Dot(effectiveDelta, camRight);
                    float vertical = Vector3.Dot(effectiveDelta, camUp);
                    effectiveDelta = camRight * sideways + camUp * vertical;
                }

                // Add keyboard assistance offset for Front/Back depth control
                if (enableKeyboardTranslationAssistance)
                {
                    effectiveDelta += binding.keyboardOffset;
                }

                // Filter through One-Euro filter per-hand
                Vector3 filteredDelta = binding.isLeftHand
                    ? _leftPositionFilter.Filter(effectiveDelta,  Time.deltaTime)
                    : _rightPositionFilter.Filter(effectiveDelta, Time.deltaTime);

                filteredDelta = Vector3.ClampMagnitude(filteredDelta, maxArmTravelRadius);

                // --- 2. Inverse Kinematics (Arm Follows Hand Location Precisely) ---
                // Notice: psmRoot (the robot base) remains permanently stationary at the cart/trocar!
                if (!isClutched && binding.tipTransform != null)
                {
                    Vector3 targetTipPos = binding.baseTipPosition + filteredDelta;

                    Quaternion rawRotDelta = hand.wristRotation * Quaternion.Inverse(binding.calibratedWristRotation);
                    Quaternion rotDelta = Quaternion.Slerp(Quaternion.identity, rawRotDelta, rotationSensitivity);
                    Quaternion targetTipRot = rotDelta * binding.baseTipRotation;

                    SolveArmIK(binding, targetTipPos, targetTipRot);
                }

                // --- 3. Gripper / Jaw / Pinching (Closes visually and drives JointJawSubscriber) ---
                ApplyJaw(binding, hand);

                // --- 4. Push into RokokoGrabProvider for STEVE IsPinchable / IsPinchableDuo ---
                float closure = Mathf.Max(hand.gripValue, hand.pinchValue);
                bool isGripping = hand.isGripping || hand.gripValue > 0.45f;
                bool isPinching = hand.isPinching || hand.pinchValue > 0.38f;

                switch (binding.targetSlot)
                {
                    case PSMSlot.PSM1:
                        RokokoGrabProvider.SetPSM1Rokoko(closure, isGripping, isPinching);
                        break;
                    case PSMSlot.PSM2:
                        RokokoGrabProvider.SetPSM2Rokoko(closure, isGripping, isPinching);
                        break;
                    case PSMSlot.PSM3:
                        RokokoGrabProvider.SetPSM3Rokoko(closure, isGripping, isPinching);
                        break;
                    case PSMSlot.PSM4:
                        RokokoGrabProvider.SetPSM4Rokoko(closure, isGripping, isPinching);
                        break;
                }
            }
        }

        /// <summary>
        /// Inverse Kinematics solver for the da Vinci PSM arm.
        /// Keeps psmRoot fixed at the patient cart/trocar and solves joint angles
        /// (Yaw, Pitch, Prismatic Insertion, Roll, Wrist Pitch, Wrist Yaw) so the
        /// instrument tip precisely tracks the surgeon's hand position and orientation.
        /// </summary>
        private void SolveArmIK(HandArmBinding binding, Vector3 targetTipPos, Quaternion targetTipRot)
        {
            if (binding.tipTransform == null) return;

            // 1. Prismatic Insertion along instrument shaft axis (toolRollLink.up)
            if (enablePrismaticInsertion && binding.mainInsertionLink != null && binding.toolRollLink != null)
            {
                Vector3 shaftDir = binding.toolRollLink.up;
                Vector3 errVec = targetTipPos - binding.tipTransform.position;
                float proj = Vector3.Dot(errVec, shaftDir);

                Vector3 curInsPos = binding.mainInsertionLink.localPosition;
                curInsPos.y = Mathf.Clamp(curInsPos.y + proj * 0.85f, minInsertionY, maxInsertionY);
                binding.mainInsertionLink.localPosition = curInsPos;
            }

            // 2. Cyclic Coordinate Descent (CCD) over revolute joints from tip back to base
            int maxIters = Mathf.Max(1, ikIterations);
            for (int iter = 0; iter < maxIters; iter++)
            {
                float distErr = Vector3.Distance(binding.tipTransform.position, targetTipPos);
                if (distErr < 0.0001f) break; // < 0.1 mm precision reached

                // Prismatic insertion refinement
                if (enablePrismaticInsertion && binding.mainInsertionLink != null && binding.toolRollLink != null)
                {
                    Vector3 errVec = targetTipPos - binding.tipTransform.position;
                    float proj = Vector3.Dot(errVec, binding.toolRollLink.up);
                    Vector3 curInsPos = binding.mainInsertionLink.localPosition;
                    curInsPos.y = Mathf.Clamp(curInsPos.y + proj * 0.5f, minInsertionY, maxInsertionY);
                    binding.mainInsertionLink.localPosition = curInsPos;
                }

                // Tool wrist yaw
                if (binding.toolYawLink != null)
                    RotateJointTowardsTarget(binding.toolYawLink, binding.tipTransform.position, targetTipPos, 0.90f);

                // Tool wrist pitch
                if (binding.toolPitchLink != null)
                    RotateJointTowardsTarget(binding.toolPitchLink, binding.tipTransform.position, targetTipPos, 0.90f);

                // Base pitch (psm_pitch_end_link)
                if (binding.pitchEndLink != null)
                    RotateJointTowardsTarget(binding.pitchEndLink, binding.tipTransform.position, targetTipPos, 0.80f);

                // Base yaw (psm_yaw_link)
                if (binding.yawLink != null)
                    RotateJointTowardsTarget(binding.yawLink, binding.tipTransform.position, targetTipPos, 0.80f);
            }

            // 3. Wrist Orientation Alignment
            if (binding.tipTransform != null)
            {
                Quaternion currentTipRot = binding.tipTransform.rotation;
                Quaternion rotDiff = targetTipRot * Quaternion.Inverse(currentTipRot);

                if (binding.toolYawLink != null)
                    binding.toolYawLink.rotation = Quaternion.Slerp(binding.toolYawLink.rotation, rotDiff * binding.toolYawLink.rotation, 0.35f);
                if (binding.toolPitchLink != null)
                    binding.toolPitchLink.rotation = Quaternion.Slerp(binding.toolPitchLink.rotation, rotDiff * binding.toolPitchLink.rotation, 0.35f);
                if (binding.toolRollLink != null)
                    binding.toolRollLink.rotation = Quaternion.Slerp(binding.toolRollLink.rotation, rotDiff * binding.toolRollLink.rotation, 0.30f);
            }
        }

        private static void RotateJointTowardsTarget(Transform joint, Vector3 tipPos, Vector3 targetPos, float weight)
        {
            Vector3 toTip = (tipPos - joint.position).normalized;
            Vector3 toTarget = (targetPos - joint.position).normalized;
            if (toTip.sqrMagnitude > 0.0001f && toTarget.sqrMagnitude > 0.0001f)
            {
                Quaternion rot = Quaternion.FromToRotation(toTip, toTarget);
                if (weight < 1.0f)
                    rot = Quaternion.Slerp(Quaternion.identity, rot, weight);
                joint.rotation = rot * joint.rotation;
            }
        }

        /// <summary>
        /// Maps grip (full-close) and pinch (precision-close) to jaw closure.
        /// Drives both the visual gripper links (Y axis) and the JointJawSubscriber component
        /// so JawMapper and IsPinchable / IsPinchableDuo receive live jaw state.
        /// </summary>
        private void ApplyJaw(HandArmBinding binding, GloveHandData hand)
        {
            float closure = Mathf.Max(hand.gripValue, hand.pinchValue);

            // Boost closure if gestures are detected to ensure visual jaw contact
            if (hand.isPinching && closure < 0.45f) closure = 0.55f;
            if (hand.isGripping && closure < 0.60f) closure = 0.85f;

            // In STEVE's JawMapper:
            // gripper1 angle.y = jawPosition * 5.0f + 40.0f   (40° open -> 25° closed)
            // gripper2 angle.y = jawPosition * (-5.0f) + 10.0f  (10° open -> 25° closed)
            float jawPosition = Mathf.Lerp(0f, -3.2f, closure);

            // 1. Update JointJawSubscriber so JawMapper reads the updated value
            if (binding.jawSubscriber != null)
            {
                binding.jawSubscriber.jawPosition = jawPosition;
            }

            // 2. Directly update localEulerAngles on Y axis for zero-latency visual response
            if (binding.jawTransform1 != null)
            {
                Vector3 ea1 = binding.jawTransform1.localEulerAngles;
                ea1.x = 0f;
                ea1.y = jawPosition * 5f + 40f;
                ea1.z = 0f;
                binding.jawTransform1.localEulerAngles = ea1;
            }
            if (binding.jawTransform2 != null)
            {
                Vector3 ea2 = binding.jawTransform2.localEulerAngles;
                ea2.x = 0f;
                ea2.y = jawPosition * (-5f) + 10f;
                ea2.z = 0f;
                binding.jawTransform2.localEulerAngles = ea2;
            }
        }

        // ================================================================== //
        // Input handling                                                       //
        // ================================================================== //

        [Header("UI Feedback (Optional)")]
        public Text statusText;
        public Text armSlotText;

        private void HandleKeyInput()
        {
            // Toggle input mode
            if (Input.GetKeyDown(toggleInputModeKey))
            {
                rokokoModeActive = !rokokoModeActive;
                UpdateStatusUI();
                Debug.Log($"[Rokoko] Input mode: {(rokokoModeActive ? "ROKOKO GLOVES" : "ROS")}");
            }

            // Calibrate
            if (Input.GetKeyDown(calibrateKey) && !_isCalibrating)
                StartCalibration();

            // Cycle left-hand arm slot
            if (Input.GetKeyDown(cycleLeftArmKey))
            {
                CycleArmSlot(isLeft: true);
                UpdateArmSlotUI();
            }

            // Cycle right-hand arm slot
            if (Input.GetKeyDown(cycleRightArmKey))
            {
                CycleArmSlot(isLeft: false);
                UpdateArmSlotUI();
            }

            // Keyboard translation assistance for testing without Coil Pro
            if (enableKeyboardTranslationAssistance && !isClutched)
            {
                HandleKeyboardTranslationInput();
            }
        }

        private void HandleKeyboardTranslationInput()
        {
            float dt = Time.deltaTime;

            Transform camT = Camera.main != null ? Camera.main.transform : null;
            if (camT == null)
            {
                var camGo = GameObject.Find("CameraR_ECM");
                if (camGo != null) camT = camGo.transform;
            }
            Vector3 camRight = camT != null ? camT.right : Vector3.right;
            Vector3 camUp = camT != null ? camT.up : Vector3.up;
            Vector3 camFwd = camT != null ? camT.forward : Vector3.forward;

            // Tab or T key -> Switch active keyboard/mouse focus arm
            if ((Input.GetKeyDown(KeyCode.T) || Input.GetKeyDown(KeyCode.Tab)) && armBindings.Count > 1)
            {
                keyboardAssistedArmIndex = (keyboardAssistedArmIndex + 1) % armBindings.Count;
                var activeArm = armBindings[keyboardAssistedArmIndex];
                Debug.Log($"[Rokoko Desk Mode] Keyboard translation active on: {(activeArm.isLeftHand ? "PSM2 (Left)" : "PSM1 (Right)")}");
                UpdateStatusUI();
            }

            // Find left-hand binding (PSM2) and right-hand binding (PSM1)
            HandArmBinding leftBinding = armBindings.Find(b => b.isLeftHand);
            HandArmBinding rightBinding = armBindings.Find(b => !b.isLeftHand);

            // 1. LEFT ARM (PSM2):
            // Glove drives Up/Down and Left/Right (planar).
            // Front/Back depth: W / S or E / Q. Left/Right trim: A / D.
            if (leftBinding != null)
            {
                Vector3 leftMove = Vector3.zero;
                if (Input.GetKey(KeyCode.W) || Input.GetKey(KeyCode.E)) leftMove += camFwd * (keyboardInsertionSpeed * dt);
                if (Input.GetKey(KeyCode.S) || Input.GetKey(KeyCode.Q)) leftMove -= camFwd * (keyboardInsertionSpeed * dt);
                if (Input.GetKey(KeyCode.D)) leftMove += camRight * (keyboardTranslationSpeed * dt);
                if (Input.GetKey(KeyCode.A)) leftMove -= camRight * (keyboardTranslationSpeed * dt);
                if (!glovePlanarTrackingOnly)
                {
                    if (Input.GetKey(KeyCode.W)) leftMove += camUp * (keyboardTranslationSpeed * dt);
                    if (Input.GetKey(KeyCode.S)) leftMove -= camUp * (keyboardTranslationSpeed * dt);
                }

                if (leftMove.sqrMagnitude > 0f)
                {
                    leftBinding.keyboardOffset += leftMove;
                    leftBinding.keyboardOffset = Vector3.ClampMagnitude(leftBinding.keyboardOffset, maxArmTravelRadius);
                }
            }

            // 2. RIGHT ARM (PSM1):
            // Glove drives Up/Down and Left/Right (planar).
            // Front/Back depth: Up/Down arrow or ] / [ or PgUp / PgDn. Left/Right trim: Right/Left arrow.
            if (rightBinding != null)
            {
                Vector3 rightMove = Vector3.zero;
                if (Input.GetKey(KeyCode.UpArrow) || Input.GetKey(KeyCode.PageUp) || Input.GetKey(KeyCode.RightBracket) || Input.GetKey(KeyCode.KeypadPlus) || Input.GetKey(KeyCode.Period))
                    rightMove += camFwd * (keyboardInsertionSpeed * dt);
                if (Input.GetKey(KeyCode.DownArrow) || Input.GetKey(KeyCode.PageDown) || Input.GetKey(KeyCode.LeftBracket) || Input.GetKey(KeyCode.KeypadMinus) || Input.GetKey(KeyCode.Comma))
                    rightMove -= camFwd * (keyboardInsertionSpeed * dt);
                if (Input.GetKey(KeyCode.RightArrow)) rightMove += camRight * (keyboardTranslationSpeed * dt);
                if (Input.GetKey(KeyCode.LeftArrow)) rightMove -= camRight * (keyboardTranslationSpeed * dt);
                if (!glovePlanarTrackingOnly)
                {
                    if (Input.GetKey(KeyCode.UpArrow)) rightMove += camUp * (keyboardTranslationSpeed * dt);
                    if (Input.GetKey(KeyCode.DownArrow)) rightMove -= camUp * (keyboardTranslationSpeed * dt);
                }

                if (rightMove.sqrMagnitude > 0f)
                {
                    rightBinding.keyboardOffset += rightMove;
                    rightBinding.keyboardOffset = Vector3.ClampMagnitude(rightBinding.keyboardOffset, maxArmTravelRadius);
                }
            }

            // 3. Mouse Scroll Wheel -> Fine insertion depth on focused arm
            float scroll = Input.GetAxis("Mouse ScrollWheel");
            if (Mathf.Abs(scroll) > 0.01f && armBindings.Count > 0)
            {
                int idx = Mathf.Clamp(keyboardAssistedArmIndex, 0, armBindings.Count - 1);
                var targetBinding = armBindings[idx];
                if (targetBinding != null)
                {
                    targetBinding.keyboardOffset += camFwd * (scroll * keyboardInsertionSpeed * 3f);
                    targetBinding.keyboardOffset = Vector3.ClampMagnitude(targetBinding.keyboardOffset, maxArmTravelRadius);
                }
            }
        }

        // ================================================================== //
        // Gesture → Scene Event Mapping                                        //
        // ================================================================== //
        // GESTURE MAP (all can be toggled off in Inspector):
        //
        //  ┌─────────────────────────────────────────────────────────────────┐
        //  │  GESTURE                             ACTION                     │
        //  ├─────────────────────────────────────────────────────────────────┤
        //  │  Power GRIP (any finger curl > 0.9)  Close jaw / grab object   │
        //  │  PINCH (thumb+index tip near)         Fine jaw close / pinch   │
        //  │  BOTH hands grip simultaneously       Toggle Virtual Fixtures  │
        //  │  LEFT fist held 2 s                   Toggle Data Logging      │
        //  │  RIGHT fist held 2 s                  Safety override (zero F) │
        //  │  LEFT wrist quick roll (pitch >60°)   Cycle left arm slot      │
        //  │  RIGHT wrist quick roll (pitch >60°)  Cycle right arm slot     │
        //  │  DUAL PINCH (both hands)              Load next random scene   │
        //  └─────────────────────────────────────────────────────────────────┘

        private void HandleGestureEvents()
        {
            if (!_gloveData.leftHand.hasData) return;

            float dt = Time.deltaTime;
            GloveHandData L = _gloveData.leftHand;
            GloveHandData R = _gloveData.rightHand;

            bool leftFist  = L.gripValue  > 0.88f;
            bool rightFist = R.gripValue  > 0.88f;
            bool leftPinch = L.isPinching;
            bool rightPinch= R.isPinching;

            // ---- Both Grips → Toggle Virtual Fixtures ---- //
            if (enableBothGripTogglesVF)
            {
                bool dualGrip = leftFist && rightFist;
                if (dualGrip)
                {
                    _dualGripTimer += dt;
                    if (!_lastDualGrip && _dualGripTimer >= dualGripHoldDuration)
                    {
                        Global.vfactive = !Global.vfactive;
                        Debug.Log($"[Rokoko Gesture] VF toggled: {Global.vfactive}");
                        _lastDualGrip = true;
                    }
                }
                else
                {
                    _dualGripTimer = 0f;
                    _lastDualGrip = false;
                }
            }

            // ---- Left Fist held → Toggle Data Logging ---- //
            if (enableLeftFistLogging)
            {
                // Only count if right hand is NOT fisting (to avoid VF conflict)
                if (leftFist && !rightFist)
                {
                    _leftFistTimer += dt;
                    if (!_lastLeftFist && _leftFistTimer >= fistHoldDuration)
                    {
                        var logData = FindAnyObjectByType<LogData>();
                        if (logData != null)
                            logData.enabled = !logData.enabled;
                        Debug.Log("[Rokoko Gesture] Data logging toggled");
                        _lastLeftFist = true;
                    }
                }
                else
                {
                    _leftFistTimer = 0f;
                    _lastLeftFist = false;
                }
            }

            // ---- Right Fist held → Safety Override (zero all haptic forces) ---- //
            if (enableRightFistSafetyOverride)
            {
                if (rightFist && !leftFist)
                {
                    _rightFistTimer += dt;
                    if (!_lastRightFist && _rightFistTimer >= fistHoldDuration)
                    {
                        // Mirror the keyboard 'O' safety behaviour
                        ToggleSafetyOverride();
                        Debug.Log("[Rokoko Gesture] Safety override activated");
                        _lastRightFist = true;
                    }
                }
                else
                {
                    _rightFistTimer = 0f;
                    _lastRightFist = false;
                }
            }

            // ---- Dual Pinch → Load next random scene ---- //
            if (enableDualPinchNextScene && leftPinch && rightPinch)
            {
                _dualPinchTimer += dt;
                if (!_lastDualPinch && _dualPinchTimer >= fistHoldDuration)
                {
                    _lastDualPinch = true;
                    string[] scenes = {"Training1","Training2","Training3","Training4",
                                       "Thymectomy","Nephrectomy","LiverResection","Suturing"};
                    string next = scenes[Random.Range(0, scenes.Length)];
                    SceneManager.LoadScene("Assets/" + next + ".unity", LoadSceneMode.Single);
                }
            }
            else
            {
                _dualPinchTimer = 0f;
                _lastDualPinch = false;
            }

            // ---- Pointing Gesture → Toggle Pointer Visualizer ---- //
            if (enablePointingGestureForPointer)
            {
                bool pointing = (R.gripValue > 0.40f && !rightPinch);
                var pr = GameObject.Find("/Text/CanvasPointer/PointerR");
                var pl = GameObject.Find("/Text/CanvasPointerL/PointerL");
                if (pr != null)
                {
                    var img = pr.GetComponent<UnityEngine.UI.Image>();
                    if (img != null) img.enabled = pointing || Input.GetMouseButton(0);
                }
                if (pl != null)
                {
                    var img = pl.GetComponent<UnityEngine.UI.Image>();
                    if (img != null) img.enabled = pointing || Input.GetMouseButton(0);
                }
            }
        }

        private void ToggleSafetyOverride()
        {
            var robot = GameObject.FindWithTag("ROBOT");
            if (robot == null) return;

            var wr = robot.GetComponent<WrenchPublisherRight>();
            if (wr != null) wr.safetyOverride = true;

            var wl = robot.GetComponent<WrenchPublisherLeft>();
            if (wl != null) wl.safetyOverride = true;

            var wp = robot.GetComponent<WrenchPublisher>();
            if (wp != null) wp.safetyOverride = true;

            var wfr = robot.GetComponent<WrenchFTPublisherRight>();
            if (wfr != null) wfr.safetyOverride = true;

            var wfl = robot.GetComponent<WrenchFTPublisherLeft>();
            if (wfl != null) wfl.safetyOverride = true;

            var wf = robot.GetComponent<WrenchFTPublisher>();
            if (wf != null) wf.safetyOverride = true;
        }

        private void CycleArmSlot(bool isLeft)
        {
            // Find the binding for this hand
            HandArmBinding binding = GetBindingForHand(isLeft);
            if (binding == null) return;

            // Determine max available slot index
            int slotCount = System.Enum.GetValues(typeof(PSMSlot)).Length;
            int currentSlot = (int)binding.targetSlot;
            int nextSlot = (currentSlot + 1) % slotCount;

            binding.targetSlot = (PSMSlot)nextSlot;

            // Reset calibration on slot change so delta starts fresh
            binding.isCalibrated = false;
            if (binding.psmRoot != null)
            {
                binding.psmBaseRotation = binding.psmRoot.rotation;
                binding.psmBasePosition = binding.psmRoot.position;
            }

            Debug.Log($"[Rokoko] {(isLeft ? "Left" : "Right")} hand → PSM{nextSlot + 1}");
        }

        private HandArmBinding GetBindingForHand(bool isLeft)
        {
            foreach (var b in armBindings)
                if (b.isLeftHand == isLeft && b.isActive)
                    return b;
            return null;
        }

        // ================================================================== //
        // Calibration                                                          //
        // ================================================================== //

        private void StartCalibration()
        {
            _isCalibrating    = true;
            _calibrationTimer = 0f;
            _calibAccumLeft   = Vector3.zero;
            _calibAccumRight  = Vector3.zero;
            _calibSamples     = 0;
            Debug.Log("[Rokoko] Calibration started — hold neutral pose...");
            if (statusText) statusText.text = "CALIBRATING... hold neutral pose";
        }

        private void UpdateCalibration()
        {
            _calibrationTimer += Time.deltaTime;
            if (_calibrationTimer >= calibrationDuration)
                FinishCalibration();
        }

        private void FinishCalibration()
        {
            _isCalibrating = false;

            if (_calibSamples == 0)
            {
                Debug.LogWarning("[Rokoko] Calibration failed: no samples received.");
                UpdateStatusUI();
                return;
            }

            Vector3 meanLeft  = _calibAccumLeft  / _calibSamples;
            Vector3 meanRight = _calibAccumRight / _calibSamples;

            foreach (var binding in armBindings)
            {
                if (binding.isLeftHand)
                {
                    binding.calibratedWristPosition = meanLeft;
                    binding.calibratedWristRotation  = _gloveData.leftHand.wristRotation;
                }
                else
                {
                    binding.calibratedWristPosition = meanRight;
                    binding.calibratedWristRotation  = _gloveData.rightHand.wristRotation;
                }

                if (binding.tipTransform != null)
                {
                    binding.baseTipPosition = binding.tipTransform.position;
                    binding.baseTipRotation = binding.tipTransform.rotation;
                }
                if (binding.mainInsertionLink != null)
                {
                    binding.initialInsertionLocalPos = binding.mainInsertionLink.localPosition;
                }

                binding.keyboardOffset = Vector3.zero;
                binding.isCalibrated = true;
            }

            // Reset filters
            _leftPositionFilter  = new OneEuroFilterVec3(minCutoff, beta, dCutoff);
            _rightPositionFilter = new OneEuroFilterVec3(minCutoff, beta, dCutoff);

            Debug.Log("[Rokoko] Calibration complete.");
            UpdateStatusUI();
        }

        // ================================================================== //
        // UI helpers                                                           //
        // ================================================================== //

        private void UpdateStatusUI()
        {
            if (statusText == null) return;
            string deskHelp = enableKeyboardTranslationAssistance
                ? $" | Desk Nav: [WASD/QE/T] {(keyboardAssistedArmIndex == 0 ? "PSM1" : "PSM2")}"
                : "";
            statusText.text = rokokoModeActive
                ? "INPUT: Rokoko Gloves" + deskHelp
                : "INPUT: ROS / dVRK";
        }

        private void UpdateArmSlotUI()
        {
            if (armSlotText == null) return;
            string info = "";
            foreach (var b in armBindings)
                info += $"{(b.isLeftHand ? "L" : "R")} → PSM{(int)b.targetSlot + 1}  ";
            armSlotText.text = info.Trim();
        }

        /// <summary>
        /// Automatically discovers and links PSM1 (right) and PSM2 (left) robot transforms,
        /// including all IK kinematic chain joints, gripper jaws, tool tips, and JawSubscribers.
        /// </summary>
        public void AutoDetectBindings()
        {
            if (armBindings == null)
                armBindings = new List<HandArmBinding>();

            Transform FindTransform(string name)
            {
                Transform found = FindDeepChild(this.transform, name);
                if (found != null) return found;

                var go = GameObject.Find(name);
                if (go != null) return go.transform;

                var allTransforms = Resources.FindObjectsOfTypeAll<Transform>();
                foreach (var t in allTransforms)
                {
                    if (t.name == name && t.gameObject.scene.isLoaded)
                        return t;
                }
                return null;
            }

            void ConfigureArm(string rootName, string prefix, string tipName, bool isLeft, PSMSlot slot)
            {
                var root = FindTransform(rootName);
                if (root == null) return;

                var b = armBindings.Find(x => x.isLeftHand == isLeft);
                if (b == null)
                {
                    b = new HandArmBinding { isLeftHand = isLeft, targetSlot = slot };
                    armBindings.Add(b);
                }

                b.psmRoot = root;
                b.yawLink = FindTransform($"{prefix}_yaw_link");
                b.pitchEndLink = FindTransform($"{prefix}_pitch_end_link");
                b.mainInsertionLink = FindTransform($"{prefix}_main_insertion_link");
                b.toolRollLink = FindTransform($"{prefix}_tool_roll_link");
                b.toolPitchLink = FindTransform($"{prefix}_tool_pitch_link");
                b.toolYawLink = FindTransform($"{prefix}_tool_yaw_link");
                b.remoteCenterLink = FindTransform($"{prefix}_remote_center_link");
                b.jawTransform1 = FindTransform($"{prefix}_tool_gripper1_link");
                b.jawTransform2 = FindTransform($"{prefix}_tool_gripper2_link");
                b.tipTransform = FindTransform(tipName);

                if (b.tipTransform != null)
                {
                    b.jawSubscriber = b.tipTransform.GetComponent<RosSharp.RosBridgeClient.JointJawSubscriber>();
                    b.baseTipPosition = b.tipTransform.position;
                    b.baseTipRotation = b.tipTransform.rotation;
                }

                if (b.mainInsertionLink != null)
                {
                    b.initialInsertionLocalPos = b.mainInsertionLink.localPosition;
                }

                b.translationScale = 0.25f;
                b.isActive = true;
                b.psmBasePosition = root.position;
                b.psmBaseRotation = root.rotation;

                Debug.Log($"[Rokoko] Auto-detected {slot} bindings on '{root.name}' (Tip: {(b.tipTransform != null ? b.tipTransform.name : "null")})");
            }

            // PSM1 (Right hand)
            ConfigureArm("psm1", "psm1", "PSM_TIP", isLeft: false, slot: PSMSlot.PSM1);

            // PSM2 (Left hand)
            ConfigureArm("psm2", "psm2", "PSM_TIP2", isLeft: true, slot: PSMSlot.PSM2);
        }

        private static Transform FindDeepChild(Transform parent, string name)
        {
            if (parent == null) return null;
            foreach (Transform child in parent)
            {
                if (child.name.Equals(name, System.StringComparison.OrdinalIgnoreCase))
                    return child;
                var found = FindDeepChild(child, name);
                if (found != null) return found;
            }
            return null;
        }
    }
}
