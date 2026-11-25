// SteveRokokoTeleop — drives STEVE's PSMs from Rokoko Smartgloves (+ Coil Pro) the way the da Vinci
// surgeon console drives them from the MTMs:
//
//   * Clutch-based RELATIVE mapping: when a hand engages, its pose and the instrument tip pose are
//     anchored; afterwards the tip follows the hand's displacement (scaled) and rotation (1:1).
//     Engaging, clutching, switching arms or recovering from lost tracking never makes the tool jump.
//   * Mapping is expressed in the VIEW CAMERA frame: hand right = tool moves right on screen,
//     hand forward = tool moves into the screen, hand up = tool moves up on screen.
//   * Thumb-index pinch (or a fist) drives the jaw. The value is written to the arm's
//     JointJawSubscriber.jawPosition, i.e. exactly where ROS writes it, so STEVE's own JawMapper,
//     IsPinchable* and logging keep working unmodified. Grasp uses hysteresis so it never chatters.
//   * Any number of arms (psm1, psm2, psm3...). Each hand owns one arm; [ and ] cycle them,
//     \ swaps hands. A released arm holds its pose and grip, as on the real robot.
//
// Modes: CoilPro (glove pose + Coil Pro position), GlovesOnly (glove rotation + fingers, keyboard/mouse
// position), Simulated (keyboard/mouse only). See Assets/SteveRokoko/README.md.

using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace SteveRokoko
{
    [DefaultExecutionOrder(-50)]   // before STEVE's Update scripts (JawMapper, IsPinchable, VFs, logging)
    [DisallowMultipleComponent]
    public sealed class SteveRokokoTeleop : MonoBehaviour
    {
        public enum Mode { CoilPro, GlovesOnly, Simulated }

        [Header("Input")]
        [Tooltip("CoilPro: everything from the glove stream.\nGlovesOnly: glove rotation + fingers, wrist position from keyboard/mouse (use until the Coil Pro arrives).\nSimulated: keyboard/mouse only, no hardware.")]
        public Mode mode = Mode.GlovesOnly;
        public RokokoLiveReceiver receiver;
        [Tooltip("When the glove stream is absent, let the keyboard/mouse drive that hand completely so the scene is always testable.")]
        public bool simulateWhenNoStream = true;
        public KeyboardMouseHands simulator = new KeyboardMouseHands();

        [Header("Mapping")]
        [Tooltip("Camera whose frame the motions are mapped into. Empty = the display-1 camera STEVE renders (CameraR).")]
        public Camera viewCamera;
        [Tooltip("Tool displacement / hand displacement. The dVRK default is between 0.2 and 0.5.")]
        [Range(0.05f, 1.5f)] public float motionScale = 0.35f;
        [Tooltip("Which way the operator faces in Rokoko tracking space (deg about up). Set by Calibrate (F3).")]
        public float operatorHeadingDeg = 0f;
        public IkSettings ik = new IkSettings();
        public OneEuroParams positionFilter = new OneEuroParams { minCutoff = 1.2f, beta = 4f, dCutoff = 1f };
        public OneEuroParams rotationFilter = new OneEuroParams { minCutoff = 1.5f, beta = 3f, dCutoff = 1f };
        [Tooltip("A wrist jump larger than this in one frame is treated as a tracking glitch: the hand re-anchors instead of yanking the tool.")]
        public float maxHandJumpMetres = 0.12f;

        [Header("Homing")]
        [Tooltip("In every STEVE scene the PSMs start retracted and outside the camera view (on the real robot the dVRK homes and inserts them). Homing moves the hand-controlled tools to just above the task the view camera sees.")]
        public bool homeOnActivate = true;
        [Tooltip("Home tip distance in front of the first surface seen by the camera (m).")]
        public float homeStandoff = 0.02f;
        [Tooltip("Horizontal separation of the left/right home points from the task centre, in viewport units.")]
        [Range(0f, 0.3f)] public float homeSpread = 0.1f;
        public float homingSeconds = 1.2f;

        [Header("Jaw / grasp")]
        [Tooltip("Closure (0..1) at which the jaw latches shut (grasp). Must stay above it minus the hysteresis to keep holding.")]
        [Range(0.3f, 1f)] public float graspOn = 0.8f;
        [Range(0.2f, 0.95f)] public float graspOff = 0.6f;
        [Tooltip("Defaults; replaced by Calibrate open (F3) / Calibrate pinch (F4).")]
        public HandCalibration leftCalibration = new HandCalibration();
        public HandCalibration rightCalibration = new HandCalibration();
        public OneEuroParams closureFilter = new OneEuroParams { minCutoff = 3f, beta = 0.5f, dCutoff = 1f };

        [Header("Keys")]
        public KeyCode toggleTeleopKey = KeyCode.F1;
        public KeyCode cycleModeKey = KeyCode.F2;
        public KeyCode calibrateOpenKey = KeyCode.F3;
        public KeyCode calibratePinchKey = KeyCode.F4;
        public KeyCode homeKey = KeyCode.F5;
        public KeyCode toggleMarkersKey = KeyCode.F9;
        public KeyCode toggleHudKey = KeyCode.F10;
        public KeyCode clutchKey = KeyCode.Space;
        public KeyCode cycleLeftArmKey = KeyCode.LeftBracket;
        public KeyCode cycleRightArmKey = KeyCode.RightBracket;
        public KeyCode swapArmsKey = KeyCode.Backslash;
        [Tooltip("Also treat STEVE's ROS clutch pedal (Manager/PedalClutchSubscriber) as clutch.")]
        public bool useRosClutchPedal = true;
        [Tooltip("Clutch from code (USB foot pedal, VR controller, tests).")]
        public bool externalClutch;
        [Tooltip("Pause / hold: every arm stays exactly where it is (jaws keep their grip) and the hands are free, e.g. to rest or use a menu. Unlike the clutch it is not counted as a clutch.")]
        public bool hold;

        [Tooltip("Grip matching after every engage (clutch, pause, resume): the jaw follows the hand only once the hand's grip has reached the jaw's current state, as on the da Vinci.")]
        public bool requireGripMatch = true;

        [Header("Mapping frame and limits")]
        [Tooltip("Map hand motion with mappingRotation (hand-source space -> world) instead of the view camera's rotation. VR sets this per view: the room as you see it, or the endoscope image.")]
        public bool useMappingRotation;
        public Quaternion mappingRotation = Quaternion.identity;
        [Tooltip("At the edge of the reachable space the hand's anchor slides with it, so the tool stops at the edge and moves back the moment the hand does (no dead zone, no flip).")]
        public bool slideAtLimits = true;
        [Tooltip("Safety net against any sudden jump: joint speed caps (rad/s for the yaw/pitch, m/s insertion, rad/s wrist).")]
        public float maxArmSpeed = 3f, maxInsertionSpeed = 0.4f, maxWristSpeed = 10f;
        [Tooltip("Turning the hand about the forearm (pronation / supination) rolls the instrument about its own jaw axis, as when driving a needle; other turns of the hand turn the jaw as seen in the view. Off = every turn of the hand is applied as seen in the view.")]
        public bool rollFollowsInstrument;
        [Tooltip("The forearm direction in the hand source's space (operator frame: x right, y up, z ahead), the axis of a hand roll.")]
        public Vector3 forearmAxis = Vector3.forward;

        [Header("Contact with the scene")]
        [Tooltip("The instrument tips and what they hold stop at solid scene colliders (stands, pegs, boards, wire, table) and slide along them, instead of passing through. Soft colliders (names below) stop the tips but let a held needle through.")]
        public bool collideWithScene;
        [Tooltip("Radius of the instrument tip for contact (m).")]
        public float tipRadius = 0.0025f;
        [Tooltip("Colliders whose name contains one of these are soft tissue: a held needle may pass through them.")]
        public string[] softColliderNames = { "Tissue" };

        [Header("Startup / display")]
        public bool activeOnStart = true;
        [Tooltip("Optional arm names (e.g. psm2 / psm1). Empty = choose by on-screen position.")]
        public string defaultLeftArm = "", defaultRightArm = "";
        public bool showHud = true;
        public bool showTargetMarkers = false;
        public bool persistCalibration = true;

        // ------------------------------------------------------------------ public state (HUD / tests)

        public bool Active { get; private set; }
        public IReadOnlyList<PsmArm> Arms => arms;
        public Camera ViewCamera => viewCamera;
        public HandRuntime LeftHand => hands[0];
        public HandRuntime RightHand => hands[1];
        public HandRuntime GetHand(Hand h) => hands[(int)h];
        public bool Clutched { get; private set; }
        public bool Homing => homing.Count > 0;
        public readonly List<string> discoveryReport = new List<string>();

        [Serializable]
        public sealed class HandCalibration
        {
            public float openPinch = 0.085f;    // thumb-index distance with relaxed open hand (m)
            public float closedPinch = 0.018f;  // thumb-index distance when pinched (m)
            public float openCurl = 0.15f;
            public float closedCurl = 0.75f;    // full fist
        }

        public sealed class HandRuntime
        {
            public Hand hand;
            public int armIndex = -1;
            public bool engaged;
            public string state = "idle";
            public string source = "-";
            public float closure;
            public bool grasp;
            /// <summary>
            /// Grip matching (da Vinci): after every engage the jaw ignores the hand until the hand's grip reaches the
            /// jaw's current state, so a held needle is never dropped by a clutch, a pause or a gesture.
            /// </summary>
            public bool gripMatched = true;
            /// <summary>Hold this hand's instrument still from code (e.g. the hand is pointing at a menu or making a hand sign).</summary>
            public bool externalHold;
            internal float gripFrom;
            public Vector3 targetPos;
            public Quaternion targetRot = Quaternion.identity;
            /// <summary>This frame the tool is at the edge of its reachable space (position) or wrist range (rotation).</summary>
            public bool atPositionLimit, atWristLimit;
            /// <summary>How far the hand pushed past the edge this frame (m of tool motion), for haptics.</summary>
            public float limitPush;
            /// <summary>This frame the tool (or what it holds) is pressed against solid equipment, and how far the hand pushed into it (m of tool motion).</summary>
            public bool inContact;
            public float contactPush;
            /// <summary>How far the hand has driven past the surface during this contact, in total (m of tool motion):
            /// how hard the trainee is pushing. 0 when not in contact.</summary>
            public float pushDepth;
            /// <summary>The contact is the held object against equipment (not the instrument itself).</summary>
            public bool contactByHeld;
            /// <summary>This frame a task constraint (constrainTarget) changed the tool's target, and by how much (m).</summary>
            public bool constrained;
            public float constraintPush;
            internal Rigidbody heldBody;
            internal Vector3 heldOffset; // the held object's position in the tip's frame when it was grasped
            internal Vector3 handPos0, tipPos0, lastRawPos;
            internal Quaternion handRot0 = Quaternion.identity, tipRot0 = Quaternion.identity, frame0 = Quaternion.identity;
            internal Vector3 rollAxisHand = Vector3.forward, jawAxisTip = Vector3.forward; // roll axes, in the hand's / tip's own frame at engage
            internal readonly float[] qPrev = new float[PsmArm.Dof];
            internal bool hasLastRaw;
            internal readonly OneEuroVector3 posFilter = new OneEuroVector3();
            internal readonly OneEuroQuaternion rotFilter = new OneEuroQuaternion();
            internal readonly OneEuroFloat closureFilter = new OneEuroFloat();
            internal Transform marker;

            public void Disengage(string why)
            {
                engaged = false;
                state = why;
            }
        }

        readonly List<PsmArm> arms = new List<PsmArm>();
        readonly HandRuntime[] hands = { new HandRuntime { hand = Hand.Left }, new HandRuntime { hand = Hand.Right } };
        Component rosClutchPedal;
        System.Reflection.FieldInfo rosClutchField;
        GUIStyle hudStyle;
        string flash = "";
        float flashUntil;

        sealed class HomingJob { public PsmArm arm; public readonly float[] from = new float[PsmArm.Dof], to = new float[PsmArm.Dof]; }
        readonly List<HomingJob> homing = new List<HomingJob>();
        readonly HashSet<string> homedArms = new HashSet<string>();   // by arm name, survives re-discovery
        float homingT;
        static readonly bool[] PositioningJoints = { true, true, true, false, false, false };   // yaw, pitch, insertion
        readonly IkSettings homingIk = new IkSettings { trackOrientation = false, maxIterations = 80 };

        // ------------------------------------------------------------------ lifecycle

        void Awake()
        {
            if (receiver == null) receiver = GetComponent<RokokoLiveReceiver>();
            if (persistCalibration) LoadCalibration();
        }

        void Start()
        {
            Discover();
            if (activeOnStart) Activate();
        }

        void OnDisable() => Deactivate();

        void OnDestroy()
        {
            foreach (var h in hands) if (h.marker != null) Destroy(h.marker.gameObject);
        }

        public void Discover()
        {
            bool wasActive = Active;
            string prevLeft = ArmName(hands[0].armIndex), prevRight = ArmName(hands[1].armIndex);
            if (wasActive) Deactivate();
            discoveryReport.Clear();
            arms.Clear();
            arms.AddRange(PsmArm.DiscoverAll(discoveryReport));
            if (viewCamera == null) viewCamera = PickViewCamera();
            discoveryReport.Add("view camera: " + (viewCamera != null ? viewCamera.name : "NONE"));
            Debug.Log("[SteveRokoko] discovered " + arms.Count + " arm(s):\n  " + string.Join("\n  ", discoveryReport));
            AssignDefaultArms();
            // keep what the operator had chosen if those arms still exist
            int l = arms.FindIndex(a => a.Name == prevLeft), r = arms.FindIndex(a => a.Name == prevRight);
            if (l >= 0 || r >= 0)
            {
                hands[0].armIndex = l;
                hands[1].armIndex = r;
            }
            FindRosClutch();
            if (wasActive || (activeOnStart && !Active && Application.isPlaying)) Activate();
        }

        public void Activate()
        {
            if (Active) return;
            foreach (var a in arms) if (a.IsAlive) a.TakeOwnership();
            foreach (var h in hands) h.Disengage("waiting");
            Active = true;
            Flash("Glove teleop ON (" + mode + ")");
            if (homeOnActivate && homedArms.Count == 0) HomeArms();
        }

        public void Deactivate()
        {
            if (!Active) return;
            foreach (var a in arms) if (a.IsAlive) a.ReleaseOwnership();
            foreach (var h in hands) h.Disengage("teleop off");
            Active = false;
            Flash("Glove teleop OFF - arms returned to ROS/dVRK");
        }

        static Camera PickViewCamera()
        {
            Camera best = null;
            foreach (var c in UnityEngine.Object.FindObjectsByType<Camera>(FindObjectsInactive.Exclude))
            {
                if (!c.enabled || c.targetDisplay != 0) continue;
                if (best == null || c.depth > best.depth) best = c;
            }
            return best != null ? best : Camera.main;
        }

        void AssignDefaultArms()
        {
            foreach (var h in hands) { h.armIndex = -1; h.Disengage("no arm"); }
            if (arms.Count == 0) return;

            int byName(string n) => string.IsNullOrEmpty(n) ? -1 : arms.FindIndex(a => string.Equals(a.Name, n, StringComparison.OrdinalIgnoreCase));
            int left = byName(defaultLeftArm), right = byName(defaultRightArm);

            if (right < 0 || left < 0)
            {
                // STEVE convention: the two lowest-numbered PSMs are the working pair (PSM1 right, PSM2 left).
                // Which one is on which side is decided by where their tips are on screen; extra arms start parked.
                var pair = new List<int>();
                for (int i = 0; i < arms.Count && pair.Count < 2; i++) if (i != left && i != right) pair.Add(i);
                pair.Sort((a, b) => ScreenX(arms[a]).CompareTo(ScreenX(arms[b])));
                if (right < 0 && pair.Count > 0) { right = pair[pair.Count - 1]; pair.RemoveAt(pair.Count - 1); }
                if (left < 0 && pair.Count > 0) left = pair[0];
            }
            if (left == right) left = -1;
            hands[0].armIndex = left;
            hands[1].armIndex = right;
        }

        string ArmName(int index) => index >= 0 && index < arms.Count ? arms[index].Name : null;

        float ScreenX(PsmArm a)
        {
            if (viewCamera == null || a.Tip == null) return 0f;
            return viewCamera.WorldToViewportPoint(a.Tip.position).x;
        }

        void FindRosClutch()
        {
            rosClutchPedal = null;
            rosClutchField = null;
            if (!useRosClutchPedal) return;
            var mgr = GameObject.Find("Manager");
            var c = mgr != null ? mgr.GetComponent("PedalClutchSubscriber") : null;
            if (c == null) return;
            rosClutchField = c.GetType().GetField("pressed");
            if (rosClutchField != null && rosClutchField.FieldType == typeof(bool)) rosClutchPedal = c;
        }

        // ------------------------------------------------------------------ frame

        void Update()
        {
            for (int i = 0; i < arms.Count; i++)
            {
                if (!arms[i].IsAlive) { Discover(); break; }
            }

            HandleKeys();
            if (!Active) return;
            Tick(Mathf.Clamp(Time.unscaledDeltaTime, 1e-4f, 0.1f));
        }

        /// <summary>One teleop step of dt seconds (Update calls it; tests and tools can drive it directly).</summary>
        public void Tick(float dt)
        {
            if (!Active) return;
            bool hasStream = receiver != null && receiver.HasStream;

            // the simulator rotates/grips the active hand only when that hand isn't getting those from a glove
            Hand simHand = simulator.activeHand;
            bool simHandHasGlove = hasStream && receiver.Get(simHand).valid && mode != Mode.Simulated;
            simulator.Tick(dt, rotateWithMouse: !simHandHasGlove, gripWithInput: !simHandHasGlove);

            bool rosPedal = rosClutchPedal != null && (bool)rosClutchField.GetValue(rosClutchPedal);
            Clutched = Input.GetKey(clutchKey) || rosPedal || externalClutch;

            if (homing.Count > 0) StepHoming(dt);
            else if (hold)
            {
                // Paused: every arm holds its pose and grip; hands re-anchor when the pause ends (no jump).
                foreach (var h in hands)
                {
                    h.Disengage("PAUSED");
                    h.hasLastRaw = false;
                    h.posFilter.Reset(); // the hand may be far away when the pause ends: no filter catch-up drift
                    h.rotFilter.Reset();
                    h.atPositionLimit = h.atWristLimit = false;
                    h.limitPush = 0f;
                    h.inContact = false; h.contactPush = h.pushDepth = 0f;
                    if (h.armIndex >= 0 && h.armIndex < arms.Count) arms[h.armIndex].ApplyAll(arms[h.armIndex].q);
                }
            }
            else foreach (var h in hands) StepHand(h, dt, hasStream);

            // parked arms (not assigned to a hand) hold their last commanded pose
            for (int i = 0; i < arms.Count; i++)
            {
                if (i == hands[0].armIndex || i == hands[1].armIndex) continue;
                if (arms[i].Owned) arms[i].ApplyAll(arms[i].q);
            }
        }

        void StepHand(HandRuntime h, float dt, bool hasStream)
        {
            UpdateMarker(h);
            if (h.armIndex < 0 || h.armIndex >= arms.Count) { h.Disengage("no arm"); h.source = "-"; return; }
            PsmArm arm = arms[h.armIndex];
            if (!arm.Owned) arm.TakeOwnership();

            if (!SampleHand(h.hand, hasStream, out Vector3 rawPos, out Quaternion rawRot, out float rawClosure, out string source))
            {
                h.source = source;
                h.Disengage("no tracking - holding");
                h.hasLastRaw = false;
                arm.ApplyAll(arm.q);
                return;
            }
            // A change of source (glove stream lost -> headset hand tracking, or back) changes the space the positions
            // and rotations are in: re-anchor instead of letting the tool jump between the two.
            bool sourceChanged = h.source != source;
            h.source = source;
            if (sourceChanged && h.engaged)
            {
                h.posFilter.Reset();
                h.rotFilter.Reset();
                h.hasLastRaw = false;
                h.Disengage("input source changed - re-anchoring");
            }

            if (h.hasLastRaw && (rawPos - h.lastRawPos).magnitude > maxHandJumpMetres)
            {
                h.lastRawPos = rawPos;
                h.posFilter.Reset();
                h.rotFilter.Reset();
                h.Disengage("tracking jump - re-anchoring");
                return;
            }
            h.lastRawPos = rawPos;
            h.hasLastRaw = true;

            Vector3 p = h.posFilter.Filter(rawPos, dt, positionFilter);
            Quaternion r = h.rotFilter.Filter(rawRot, dt, rotationFilter);

            if (Clutched || h.externalHold)
            {
                h.Disengage(Clutched ? "CLUTCH" : "HELD");
                h.atPositionLimit = h.atWristLimit = false;
                h.limitPush = 0f;
                h.inContact = false; h.contactPush = h.pushDepth = 0f;
                arm.ApplyAll(arm.q);
                return;
            }

            if (!h.engaged)
            {
                h.handPos0 = p;
                h.handRot0 = r;
                h.tipPos0 = arm.Tip.position;
                h.tipRot0 = arm.Tip.rotation;
                // The mapping frame is frozen while engaged: a recenter, a view change or a moving endoscope must
                // never turn a hand motion already in progress (the tool would jump). It updates on re-engage.
                h.frame0 = useMappingRotation ? mappingRotation : viewCamera != null ? viewCamera.transform.rotation : Quaternion.identity;
                // Roll axes for rollFollowsInstrument: the forearm in the hand's frame, and the jaw (wrist -> tip) in
                // the tip's frame. Both are fixed for this engagement.
                h.rollAxisHand = Quaternion.Inverse(r) * (forearmAxis.sqrMagnitude > 1e-6f ? forearmAxis.normalized : Vector3.forward);
                Vector3 jawDir = arm.Tip.position - arm.joints[4].t.position;
                if (jawDir.sqrMagnitude < 1e-8f) jawDir = arm.Tip.position - arm.PortPosition;
                h.jawAxisTip = Quaternion.Inverse(arm.Tip.rotation) * jawDir.normalized;
                h.engaged = true;
                if (requireGripMatch)
                {
                    h.gripMatched = false;
                    h.gripFrom = Mathf.Sign(rawClosure - (h.grasp ? 1f : h.closure));
                }
            }

            Quaternion frame = h.frame0;
            Vector3 dWorld = frame * ((p - h.handPos0) * motionScale);
            // Hand rotation since engage, applied to the tool: targetRot = swing (as seen) * tipRot0 * roll (own axis).
            Quaternion swingOp, rollTip;
            if (rollFollowsInstrument)
            {
                // Split the hand's own-frame rotation into a twist about the forearm and the swing that remains: the
                // twist rolls the instrument about its jaw axis (needle driving), the swing turns it as seen.
                Quaternion local = Quaternion.Inverse(h.handRot0) * r;
                SwingTwist(local, h.rollAxisHand, out Quaternion swingLocal, out float twistDeg);
                swingOp = h.handRot0 * swingLocal * Quaternion.Inverse(h.handRot0);
                rollTip = Quaternion.AngleAxis(twistDeg, h.jawAxisTip);
            }
            else
            {
                swingOp = r * Quaternion.Inverse(h.handRot0);
                rollTip = Quaternion.identity;
            }

            Quaternion dRotWorld = frame * swingOp * Quaternion.Inverse(frame);

            h.targetPos = h.tipPos0 + dWorld;
            h.targetRot = dRotWorld * h.tipRot0 * rollTip;
            bool hadContact = h.inContact;
            h.inContact = false;
            h.contactPush = 0f;
            if (collideWithScene)
            {
                Vector3 wanted = h.targetPos;
                h.targetPos = ConstrainToScene(h, arm, wanted, out float blockedBy);
                if (blockedBy <= 0f)
                {
                    // The hand is not pushing further this frame. If the tip is still resting on the surface (held
                    // against it), the contact and how hard it was pressed carry on; once it comes off, both end.
                    if (hadContact && Touching(arm)) h.inContact = true;
                    else h.pushDepth = 0f;
                }
                if (blockedBy > 0f)
                {
                    h.inContact = true;
                    h.contactPush = blockedBy;
                    h.pushDepth += blockedBy;
                    if (slideAtLimits) h.tipPos0 += h.targetPos - wanted; // no dead zone when the hand comes back
                }
            }

            // A task's own constraint (a ring threaded on its wire, a needle in tissue): it may move the target to the
            // nearest pose the task allows. The anchors slide with it, so the hand never builds up a dead zone.
            h.constrained = false;
            h.constraintPush = 0f;
            if (constrainTarget != null)
            {
                Vector3 wantedPos = h.targetPos;
                Quaternion wantedRot = h.targetRot;
                float push = 0f;
                if (constrainTarget(h, arm, ref h.targetPos, ref h.targetRot, ref push))
                {
                    h.constrained = true;
                    h.constraintPush = push;
                    if (slideAtLimits)
                    {
                        h.tipPos0 += h.targetPos - wantedPos;
                        if (Quaternion.Angle(wantedRot, h.targetRot) > 1e-3f) h.tipRot0 = Quaternion.Inverse(dRotWorld) * h.targetRot * Quaternion.Inverse(rollTip);
                    }
                }
            }

            Array.Copy(arm.q, h.qPrev, PsmArm.Dof);
            Vector3 tipBefore = arm.Tip.position;
            bool ok = arm.SolveIK(h.targetPos, h.targetRot, ik);
            // What the arm CAN reach (before the speed cap): only this decides the edge of reach. A fast hand move that
            // the speed cap merely delays must not count as out of reach, or the anchor would slide and the hand would
            // permanently lose part of its motion (the tool ends offset from the hand after every quick move).
            Vector3 solvedPos = arm.Tip.position;
            Quaternion solvedRot = arm.Tip.rotation;
            arm.RateLimit(h.qPrev, dt, maxArmSpeed, maxInsertionSpeed, maxWristSpeed);
            // The constraint above bounds the target, but the solved tip can land a few mm off it (the wrist trading
            // position for orientation). If the tip's actual move this frame crosses a solid surface, the arm stays
            // where it was: a tip never ends up inside equipment, where the surface could no longer be seen.
            if (collideWithScene && SweepBlocked(arm, tipBefore, arm.Tip.position))
            {
                Array.Copy(h.qPrev, arm.q, PsmArm.Dof);
                arm.ApplyAll(arm.q);
                h.inContact = true;
            }

            // Edge of the reachable space / wrist range: the tool stops at the nearest pose it can reach. Sliding the
            // anchor makes that pose the new target, so the target never runs away from the tool: no dead zone when
            // the hand comes back, and the wrist never has to flip to chase an orientation it cannot reach.
            float posErr = (h.targetPos - solvedPos).magnitude;
            float rotErr = Quaternion.Angle(h.targetRot, solvedRot);
            h.atPositionLimit = posErr > ik.limitTolerance;
            h.atWristLimit = ik.trackOrientation && rotErr > 2f;
            h.limitPush = h.atPositionLimit ? posErr : 0f;
            if (slideAtLimits)
            {
                if (h.atPositionLimit) h.tipPos0 += solvedPos - h.targetPos;
                if (h.atWristLimit) h.tipRot0 = Quaternion.Inverse(dRotWorld) * solvedRot * Quaternion.Inverse(rollTip);
            }

            h.state = h.atPositionLimit ? "ENGAGED (edge of reach)" : h.atWristLimit ? "ENGAGED (wrist limit)" : ok ? "ENGAGED" : "ENGAGED (converging)";

            // jaw (after grip matching: until the hand's grip meets the jaw's state, the jaw holds)
            if (!h.gripMatched)
            {
                float current = h.grasp ? 1f : h.closure;
                if (Mathf.Abs(rawClosure - current) < 0.12f || Mathf.Sign(rawClosure - current) != h.gripFrom) h.gripMatched = true;
                else
                {
                    h.closureFilter.Reset();
                    return;
                }
            }

            float c = h.closureFilter.Filter(rawClosure, dt, closureFilter);
            h.closure = Mathf.Clamp01(c);
            if (!h.grasp && h.closure >= graspOn) h.grasp = true;
            else if (h.grasp && h.closure <= graspOff) h.grasp = false;
            float jaw = h.grasp ? PsmArm.JawClosed : Mathf.Lerp(PsmArm.JawOpen, PsmArm.JawGraspThreshold + 0.2f, Mathf.Clamp01(h.closure / graspOn));
            arm.SetJaw(jaw);
        }

        /// <summary>q = swing * twist, with twist a rotation about axis (unit); twist angle in degrees, -180..180.</summary>
        static void SwingTwist(Quaternion q, Vector3 axis, out Quaternion swing, out float twistDeg)
        {
            Vector3 v = new Vector3(q.x, q.y, q.z);
            Vector3 pr = Vector3.Dot(v, axis) * axis;
            var twist = new Quaternion(pr.x, pr.y, pr.z, q.w);
            float m = Mathf.Sqrt(twist.x * twist.x + twist.y * twist.y + twist.z * twist.z + twist.w * twist.w);
            if (m < 1e-6f) { twist = Quaternion.identity; twistDeg = 0f; }
            else
            {
                twist = new Quaternion(twist.x / m, twist.y / m, twist.z / m, twist.w / m);
                if (twist.w < 0f) twist = new Quaternion(-twist.x, -twist.y, -twist.z, -twist.w);
                twistDeg = 2f * Mathf.Atan2(Vector3.Dot(new Vector3(twist.x, twist.y, twist.z), axis), twist.w) * Mathf.Rad2Deg;
            }

            swing = q * Quaternion.Inverse(twist);
        }

        /// <summary>Hand pose in OPERATOR space (x right, y up, z forward from the operator) + jaw closure 0..1.</summary>
        bool SampleHand(Hand hand, bool hasStream, out Vector3 pos, out Quaternion rot, out float closure, out string source)
        {
            pos = Vector3.zero; rot = Quaternion.identity; closure = 0f;
            GloveHand g = hasStream ? receiver.Get(hand) : default;
            bool glove = g.valid && mode != Mode.Simulated;

            if (!glove)
            {
                if (mode != Mode.Simulated && !simulateWhenNoStream) { source = "no glove data"; return false; }
                pos = simulator.Position(hand);
                rot = simulator.Rotation(hand);
                closure = simulator.Grip(hand);
                source = mode == Mode.Simulated ? "keyboard/mouse" : "keyboard/mouse (no glove stream)";
                return true;
            }

            Quaternion toOp = Quaternion.Euler(0f, -operatorHeadingDeg, 0f);
            rot = toOp * g.wristRotation;
            closure = GloveClosure(hand, g);
            if (mode == Mode.CoilPro)
            {
                pos = toOp * g.wristPosition;
                source = "glove + Coil Pro";
            }
            else
            {
                pos = simulator.Position(hand);
                source = "glove rot/fingers + keyboard position";
            }
            return true;
        }

        float GloveClosure(Hand hand, GloveHand g)
        {
            var cal = hand == Hand.Left ? leftCalibration : rightCalibration;
            float pinch = g.pinchDistance >= 0f ? Mathf.InverseLerp(cal.openPinch, cal.closedPinch, g.pinchDistance) : 0f;
            float fist = Mathf.InverseLerp(Mathf.Lerp(cal.openCurl, cal.closedCurl, 0.25f), cal.closedCurl, g.curl);
            return Mathf.Max(pinch, fist);
        }

        // ------------------------------------------------------------------ commands

        void HandleKeys()
        {
            if (Input.GetKeyDown(toggleHudKey)) showHud = !showHud;
            if (Input.GetKeyDown(toggleMarkersKey)) showTargetMarkers = !showTargetMarkers;
            if (Input.GetKeyDown(toggleTeleopKey)) { if (Active) Deactivate(); else Activate(); }
            if (!Active) return;
            if (Input.GetKeyDown(cycleModeKey)) SetMode((Mode)(((int)mode + 1) % 3));
            if (Input.GetKeyDown(calibrateOpenKey)) CalibrateOpen();
            if (Input.GetKeyDown(calibratePinchKey)) CalibratePinch();
            if (Input.GetKeyDown(homeKey)) HomeArms();
            if (Input.GetKeyDown(cycleLeftArmKey)) CycleArm(Hand.Left);
            if (Input.GetKeyDown(cycleRightArmKey)) CycleArm(Hand.Right);
            if (Input.GetKeyDown(swapArmsKey)) SwapArms();
        }

        // ------------------------------------------------------------------ contact with the scene

        readonly RaycastHit[] castHits = new RaycastHit[32];
        readonly Collider[] touchHits = new Collider[16];

        /// <summary>The tip (or a hair around it) touches solid equipment.</summary>
        bool Touching(PsmArm arm)
        {
            Rigidbody held = HeldBody(arm);
            int n = Physics.OverlapSphereNonAlloc(arm.Tip.position, tipRadius + 0.0008f, touchHits, ~(1 << DetectionOnlyLayer), QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                var c = touchHits[i];
                if (c == null || IsRobot(c) || IsGraspable(c) || (held != null && c.attachedRigidbody == held)) continue;
                return true;
            }

            return false;
        }
        readonly List<Joint> heldJoints = new List<Joint>();
        float nextJointScan;

        static bool IsRobot(Collider c) => c.GetComponentInParent<RosSharp.Urdf.UrdfLink>() != null;

        // A graspable object (needle, ring, peg object) never blocks the tool tip: the jaws must close around it, and
        // physics already ignores robot-object contact. Once held, the object itself is swept against the equipment.
        readonly Dictionary<Collider, bool> graspable = new Dictionary<Collider, bool>();
        bool IsGraspable(Collider c)
        {
            if (graspable.TryGetValue(c, out bool g)) return g;
            var rb = c.attachedRigidbody;
            g = rb != null && (rb.GetComponent<IsPinchable>() != null || rb.GetComponent<IsPinchableDuo>() != null
                || rb.GetComponent<IsPinchableLocal>() != null || rb.GetComponent<IsPinchableDuoLocal>() != null);
            graspable[c] = g;
            return g;
        }

        /// <summary>Layer of detection-only colliders (the metrics' tissue copies): never blocks or homes the tools.</summary>
        public const int DetectionOnlyLayer = 29;

        bool IsSoft(Collider c)
        {
            foreach (var n in softColliderNames) if (!string.IsNullOrEmpty(n) && c.name.IndexOf(n, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        /// <summary>The rigidbody welded to this arm's tip (a grasped needle, ring, peg...), if any.</summary>
        Rigidbody HeldBody(PsmArm arm)
        {
            if (Time.unscaledTime >= nextJointScan)
            {
                nextJointScan = Time.unscaledTime + 0.25f;
                heldJoints.Clear();
                heldJoints.AddRange(UnityEngine.Object.FindObjectsByType<FixedJoint>(FindObjectsInactive.Exclude));
            }

            var tipBody = arm.Tip.GetComponent<Rigidbody>();
            if (tipBody == null) return null;
            foreach (var j in heldJoints)
                if (j != null && j.connectedBody == tipBody) return j.GetComponent<Rigidbody>();
            return null;
        }

        /// <summary>
        /// Moves the tip from where it is toward target, but stops at the first solid scene surface the tip (a small
        /// sphere) or the object it holds would hit, then slides the rest of the way along that surface. Returns the
        /// allowed target; blockedBy = how much of the motion was refused (0 = free).
        /// </summary>
        Vector3 ConstrainToScene(HandRuntime h, PsmArm arm, Vector3 target, out float blockedBy)
        {
            blockedBy = 0f;
            h.contactByHeld = false;
            Vector3 from = arm.Tip.position;
            Vector3 move = target - from;
            Rigidbody held = HeldBody(arm);

            // A held object that physics has stopped (it lags behind where the jaws hold it) is touching something
            // solid: the tool must not move further away from it, and is drawn back to it so it never lets go
            // visually. This uses the physics contacts themselves, so it works for any shape, touching or not.
            if (held != h.heldBody)
            {
                h.heldBody = held;
                if (held != null) h.heldOffset = arm.Tip.InverseTransformPoint(held.position);
            }

            if (held != null)
            {
                Vector3 lag = held.position - arm.Tip.TransformPoint(h.heldOffset);
                if (lag.magnitude > 0.0012f)
                {
                    Vector3 n = lag.normalized;
                    float away = Vector3.Dot(move, -n);
                    if (away > 0f) { move += n * away; blockedBy += away; h.contactByHeld = true; }
                    move += lag * 0.5f;
                    target = from + move;
                }
            }

            if (move.sqrMagnitude < 1e-12f) return target;
            Vector3 pos = from;
            Vector3 remaining = move;
            for (int pass = 0; pass < 2 && remaining.sqrMagnitude > 1e-12f; pass++)
            {
                float dist = remaining.magnitude;
                Vector3 dir = remaining / dist;
                float allowed = dist;
                Vector3 normal = Vector3.zero;
                bool byHeld = false;
                // Cast from a little behind the tip: a tip resting on (or a hair into) a surface still finds it.
                const float back = 0.003f;
                int n = Physics.SphereCastNonAlloc(pos - dir * back, tipRadius, dir, castHits, dist + back, ~(1 << DetectionOnlyLayer), QueryTriggerInteraction.Ignore);
                for (int i = 0; i < n; i++)
                {
                    var hit = castHits[i];
                    if (hit.collider == null || IsRobot(hit.collider) || IsGraspable(hit.collider)) continue;
                    if (held != null && hit.collider.attachedRigidbody == held) continue;
                    float d;
                    Vector3 hitNormal;
                    if (hit.distance <= 0f)
                    {
                        // The cast started touching this collider (the tip resting in a corner, or meshes that overlap):
                        // PhysX then reports only that touch and nothing further along, so skipping it let the tip walk
                        // through the whole object. The surface ahead is found with a ray along the motion instead.
                        if (!hit.collider.Raycast(new Ray(pos - dir * back, dir), out var rh, dist + back + tipRadius)) continue;
                        d = rh.distance - back - tipRadius;
                        hitNormal = rh.normal;
                    }
                    else
                    {
                        d = hit.distance - back;
                        hitNormal = hit.normal;
                    }

                    if (d < allowed) { allowed = Mathf.Max(0f, d); normal = hitNormal; }
                }

                if (held != null)
                    foreach (var hit in held.SweepTestAll(dir, dist, QueryTriggerInteraction.Ignore))
                    {
                        if (hit.distance <= 0f || hit.collider == null || hit.collider.gameObject.layer == DetectionOnlyLayer || IsRobot(hit.collider) || IsSoft(hit.collider)) continue;
                        if (hit.distance < allowed) { allowed = hit.distance; normal = hit.normal; byHeld = true; }
                    }

                if (allowed >= dist) { pos += remaining; remaining = Vector3.zero; break; }
                allowed = Mathf.Max(0f, allowed - 0.0003f); // stay a hair off the surface
                if (byHeld) h.contactByHeld = true;
                pos += dir * allowed;
                Vector3 rest = remaining - dir * allowed;
                Vector3 slide = Vector3.ProjectOnPlane(rest, normal);
                blockedBy += (rest - slide).magnitude;
                remaining = slide;
            }

            return pos;
        }

        /// <summary>True if the tip's move from a to b passes into solid equipment (a thinner sphere than the constraint's,
        /// so sliding along a surface, which keeps a hair off it, is never refused).</summary>
        bool SweepBlocked(PsmArm arm, Vector3 a, Vector3 b)
        {
            Vector3 move = b - a;
            float len = move.magnitude;
            if (len < 1e-5f) return false;
            Vector3 dir = move / len;
            const float back = 0.003f;
            float r = tipRadius * 0.6f;
            Rigidbody held = HeldBody(arm);
            int n = Physics.SphereCastNonAlloc(a - dir * back, r, dir, castHits, len + back, ~(1 << DetectionOnlyLayer), QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                var hit = castHits[i];
                if (hit.collider == null || IsRobot(hit.collider) || IsGraspable(hit.collider)) continue;
                if (held != null && hit.collider.attachedRigidbody == held) continue;
                float d;
                if (hit.distance <= 0f)
                {
                    if (!hit.collider.Raycast(new Ray(a - dir * back, dir), out var rh, len + back + r)) continue;
                    d = rh.distance - back - r;
                }
                else d = hit.distance - back;
                if (d < len - 0.0002f) return true;
            }

            return false;
        }

        /// <summary>Re-anchors both hands (their next sample becomes the new reference): use after the hand space changed, e.g. a recenter.</summary>
        /// <summary>
        /// A task constraint on a hand's tool target, called every frame before the IK: change pos / rot to the nearest
        /// pose the task allows and return true (push = how far the hand's wish was refused, m), or return false.
        /// </summary>
        public delegate bool TargetConstraint(HandRuntime h, PsmArm arm, ref Vector3 pos, ref Quaternion rot, ref float push);
        public TargetConstraint constrainTarget;

        /// <summary>
        /// Opens a hand's jaw now (what it held slips out) and keeps it open until the hand opens and closes again (grip
        /// matching), so the object is not picked straight back up.
        /// </summary>
        public void ForceRelease(Hand hand)
        {
            var h = hands[(int)hand];
            h.grasp = false;
            h.closure = 0f;
            h.closureFilter.Reset();
            h.gripMatched = false;
            h.gripFrom = 1f; // matched once the hand's grip falls back to open
            if (h.armIndex >= 0 && h.armIndex < arms.Count) arms[h.armIndex].SetJaw(PsmArm.JawOpen);
        }

        public void Reanchor(string why = "re-anchored")
        {
            foreach (var h in hands)
            {
                h.Disengage(why);
                h.hasLastRaw = false;
                h.posFilter.Reset();
                h.rotFilter.Reset();
            }
        }

        /// <summary>Re-anchors one hand (its input source changed: the new positions do not line up with the old).</summary>
        public void Reanchor(Hand hand, string why)
        {
            var h = hands[(int)hand];
            h.Disengage(why);
            h.hasLastRaw = false;
            h.posFilter.Reset();
            h.rotFilter.Reset();
        }

        public void SetMode(Mode m)
        {
            mode = m;
            foreach (var h in hands) { h.Disengage("mode changed"); h.hasLastRaw = false; h.posFilter.Reset(); h.rotFilter.Reset(); }
            Flash("Mode: " + m);
        }

        /// <summary>Gives the hand the next arm not held by the other hand (round-robin).</summary>
        public void CycleArm(Hand hand)
        {
            if (arms.Count == 0) return;
            var h = hands[(int)hand];
            int other = hands[1 - (int)hand].armIndex;
            for (int step = 1; step <= arms.Count; step++)
            {
                int cand = ((h.armIndex < 0 ? -1 : h.armIndex) + step + arms.Count) % arms.Count;
                if (cand == other) continue;
                AssignArm(hand, cand);
                return;
            }
        }

        public void AssignArm(Hand hand, int armIndex)
        {
            var h = hands[(int)hand];
            if (armIndex == hands[1 - (int)hand].armIndex) return;
            h.armIndex = armIndex;
            h.grasp = armIndex >= 0 && arms[armIndex].IsGrasping;   // keep holding whatever this arm holds
            h.Disengage("switched");
            Flash($"{hand} hand -> {(armIndex >= 0 ? arms[armIndex].Name.ToUpperInvariant() : "none")}");
            if (armIndex >= 0 && homeOnActivate && !homedArms.Contains(arms[armIndex].Name))
                StartHoming(new List<(PsmArm, Hand)> { (arms[armIndex], hand) });
        }

        public void SwapArms()
        {
            int l = hands[0].armIndex;
            hands[0].armIndex = hands[1].armIndex;
            hands[1].armIndex = l;
            foreach (var h in hands) h.Disengage("switched");
            Flash("Swapped arms");
        }

        // ------------------------------------------------------------------ homing

        /// <summary>Moves the hand-controlled tools (wrist neutral, jaw open) to just above the task in view.</summary>
        public void HomeArms()
        {
            var items = new List<(PsmArm, Hand)>();
            foreach (var h in hands)
                if (h.armIndex >= 0 && h.armIndex < arms.Count && arms[h.armIndex].Owned) items.Add((arms[h.armIndex], h.hand));
            simulator.ResetHand(Hand.Left);
            simulator.ResetHand(Hand.Right);
            StartHoming(items);
        }

        void StartHoming(List<(PsmArm arm, Hand side)> items)
        {
            if (items.Count == 0 || viewCamera == null) return;
            ComputeTaskFrame(out float cx, out float cy, out float fallbackDepth);
            var saved = new float[PsmArm.Dof];
            var unreachable = new List<string>();
            foreach (var (arm, side) in items)
            {
                if (!arm.Owned) continue;
                var job = new HomingJob { arm = arm };
                Array.Copy(arm.q, job.from, PsmArm.Dof);
                Array.Copy(arm.q, saved, PsmArm.Dof);
                Quaternion startRot = arm.Tip.rotation;

                // Spots over the task, from the hand's side toward the centre of the view. The arm goes to the first it
                // reaches with yaw / pitch / insertion alone (neutral wrist) and some room left at its joint limits, so
                // the trainee can move it every way from there (in Nephrectomy PSM2 reaches the right of the view only
                // at its pitch limit). Never a bent wrist: that start made the arm lurch when the hand took over.
                float bestScore = float.PositiveInfinity, bestError = 0f;
                var best = new float[PsmArm.Dof];
                foreach (float f in HomeSpreadSteps)
                {
                    float vx = Mathf.Clamp(cx + (side == Hand.Right ? 1f : -1f) * homeSpread * f, 0.15f, 0.85f);
                    Ray ray = viewCamera.ViewportPointToRay(new Vector3(vx, cy, 0f));
                    float depth = SurfaceDistance(ray, out float d) ? d : fallbackDepth;
                    Vector3 target = ray.GetPoint(Mathf.Clamp(depth - homeStandoff, 0.05f, 0.22f));
                    Array.Copy(saved, arm.q, PsmArm.Dof);
                    arm.q[3] = arm.q[4] = arm.q[5] = 0f;                   // neutral wrist
                    // Scenes start with the instrument fully retracted (wrist at the port, shaft direction undefined):
                    // from there the solve can run to the wrong side. Start it with the instrument part-way in.
                    if (arm.q[2] < 0.05f) arm.q[2] = 0.05f;
                    arm.ApplyAll(arm.q);
                    arm.SolveIK(target, startRot, homingIk, PositioningJoints);
                    float error = arm.LastPositionError;
                    float score = error * 1000f + LimitCrowding(arm) * 4f + (1f - f) * 0.5f; // mm, then room, then spread
                    if (score < bestScore) { bestScore = score; bestError = error; Array.Copy(arm.q, best, PsmArm.Dof); }
                    if (error < 0.002f && LimitCrowding(arm) == 0f) break;  // reached with room to spare
                }

                if (bestError > 0.005f) unreachable.Add($"{arm.Name.ToUpperInvariant()} ({bestError * 1000f:F0} mm short)");
                Array.Copy(best, job.to, PsmArm.Dof);
                Array.Copy(saved, arm.q, PsmArm.Dof);
                arm.ApplyAll(arm.q);
                arm.SetJaw(PsmArm.JawOpen);

                homing.RemoveAll(j => j.arm == arm);
                homing.Add(job);
                homedArms.Add(arm.Name);
            }
            homingT = 0f;
            foreach (var h in hands) { h.grasp = false; h.Disengage("homing"); }
            Flash(unreachable.Count == 0
                ? "Homing " + items.Count + " arm(s) to the task"
                : "Homing: " + string.Join(", ", unreachable) + " cannot reach the camera view - check its setup joints");
        }

        static readonly float[] HomeSpreadSteps = { 1f, 0.5f, 0f, -0.5f };

        /// <summary>0 when yaw and pitch are at least 0.15 rad from their limits; grows to 1 per joint at the limit.</summary>
        static float LimitCrowding(PsmArm arm)
        {
            const float margin = 0.15f;
            float c = 0f;
            for (int i = 0; i < 2; i++)
            {
                var j = arm.joints[i];
                float room = Mathf.Min(arm.q[i] - j.min, j.max - arm.q[i]);
                c += Mathf.Clamp01((margin - room) / margin);
            }

            return c;
        }

        void StepHoming(float dt)
        {
            homingT += dt / Mathf.Max(0.01f, homingSeconds);
            float s = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(homingT));
            foreach (var job in homing)
            {
                for (int i = 0; i < PsmArm.Dof; i++) job.arm.q[i] = Mathf.Lerp(job.from[i], job.to[i], s);
                job.arm.ApplyAll(job.arm.q);
            }
            foreach (var h in hands) h.Disengage("homing");
            if (homingT >= 1f) homing.Clear();
        }

        /// <summary>Viewport centre and typical depth of the scene the view camera sees (robot links excluded).</summary>
        void ComputeTaskFrame(out float cx, out float cy, out float depth)
        {
            float sx = 0f, sy = 0f;
            var dists = new List<float>();
            for (int ix = 0; ix < 9; ix++)
            for (int iy = 0; iy < 9; iy++)
            {
                float x = 0.1f + 0.1f * ix, y = 0.1f + 0.1f * iy;
                if (!SurfaceDistance(viewCamera.ViewportPointToRay(new Vector3(x, y, 0f)), out float d)) continue;
                sx += x; sy += y; dists.Add(d);
            }
            if (dists.Count == 0) { cx = 0.5f; cy = 0.5f; depth = 0.12f; return; }
            cx = sx / dists.Count;
            cy = sy / dists.Count;
            dists.Sort();
            depth = dists[dists.Count / 2];
        }

        static bool SurfaceDistance(Ray ray, out float distance)
        {
            distance = float.PositiveInfinity;
            foreach (var hit in Physics.RaycastAll(ray, 1.5f, ~(1 << DetectionOnlyLayer), QueryTriggerInteraction.Ignore))
            {
                if (hit.transform.GetComponentInParent<RosSharp.Urdf.UrdfLink>() != null) continue;   // robot itself
                if (hit.distance < distance) distance = hit.distance;
            }
            return !float.IsPositiveInfinity(distance);
        }

        /// <summary>Hold both hands relaxed and open, palms down, fingers pointing at the screen.</summary>
        public void CalibrateOpen()
        {
            var fwd = Vector3.zero;
            int n = 0;
            var sb = new StringBuilder("Calibrated open hand:");
            foreach (Hand hand in new[] { Hand.Left, Hand.Right })
            {
                var g = receiver != null && receiver.HasStream ? receiver.Get(hand) : default;
                if (!g.valid) continue;
                var cal = hand == Hand.Left ? leftCalibration : rightCalibration;
                if (g.pinchDistance > 0.03f) cal.openPinch = g.pinchDistance;
                cal.openCurl = g.curl;
                cal.closedCurl = Mathf.Max(cal.closedCurl, cal.openCurl + 0.3f);
                fwd += Vector3.ProjectOnPlane(g.handForward, Vector3.up);
                n++;
                sb.Append($" {hand}(pinch {cal.openPinch * 100f:F1} cm, curl {cal.openCurl:F2})");
            }
            if (n > 0 && fwd.sqrMagnitude > 1e-6f)
            {
                operatorHeadingDeg = Mathf.Atan2(fwd.x, fwd.z) * Mathf.Rad2Deg;
                sb.Append($" heading {operatorHeadingDeg:F0} deg");
            }
            if (n == 0) sb.Append(" no glove data (simulated hands reset)");
            simulator.ResetHand(Hand.Left);
            simulator.ResetHand(Hand.Right);
            foreach (var h in hands) h.Disengage("calibrated");
            SaveCalibration();
            Flash(sb.ToString());
        }

        /// <summary>Touch thumb and index tips together on both hands.</summary>
        public void CalibratePinch()
        {
            var sb = new StringBuilder("Calibrated pinch:");
            foreach (Hand hand in new[] { Hand.Left, Hand.Right })
            {
                var g = receiver != null && receiver.HasStream ? receiver.Get(hand) : default;
                if (!g.valid || g.pinchDistance < 0f) continue;
                var cal = hand == Hand.Left ? leftCalibration : rightCalibration;
                if (g.pinchDistance < cal.openPinch * 0.7f) { cal.closedPinch = g.pinchDistance + 0.004f; sb.Append($" {hand} {cal.closedPinch * 100f:F1} cm"); }
                else sb.Append($" {hand} ignored (fingers not pinched)");
            }
            SaveCalibration();
            Flash(sb.ToString());
        }

        void SaveCalibration()
        {
            if (!persistCalibration) return;
            PlayerPrefs.SetString("SteveRokoko.cal", JsonUtility.ToJson(new CalSave { left = leftCalibration, right = rightCalibration, heading = operatorHeadingDeg }));
            PlayerPrefs.Save();
        }

        void LoadCalibration()
        {
            string s = PlayerPrefs.GetString("SteveRokoko.cal", "");
            if (string.IsNullOrEmpty(s)) return;
            try
            {
                var c = JsonUtility.FromJson<CalSave>(s);
                if (c.left != null) leftCalibration = c.left;
                if (c.right != null) rightCalibration = c.right;
                operatorHeadingDeg = c.heading;
            }
            catch { /* ignore corrupt prefs */ }
        }

        [Serializable] class CalSave { public HandCalibration left, right; public float heading; }

        void Flash(string msg)
        {
            flash = msg;
            flashUntil = Time.unscaledTime + 3f;
            Debug.Log("[SteveRokoko] " + msg);
        }

        // ------------------------------------------------------------------ visuals

        void UpdateMarker(HandRuntime h)
        {
            bool show = showTargetMarkers && Active && h.engaged;
            if (show && h.marker == null)
            {
                var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                go.name = "SteveRokoko target " + h.hand;
                Destroy(go.GetComponent<Collider>());
                go.transform.localScale = Vector3.one * 0.003f;
                var mr = go.GetComponent<Renderer>();
                mr.material.color = h.hand == Hand.Left ? new Color(0.2f, 0.6f, 1f) : new Color(1f, 0.55f, 0.1f);
                h.marker = go.transform;
            }
            if (h.marker != null)
            {
                h.marker.gameObject.SetActive(show);
                if (show) h.marker.position = h.targetPos;
            }
        }

        void OnGUI()
        {
            if (!showHud) return;
            if (hudStyle == null)
            {
                hudStyle = new GUIStyle(GUI.skin.label) { fontSize = 13, richText = true, wordWrap = false };
                hudStyle.normal.textColor = Color.white;
            }

            var sb = new StringBuilder();
            sb.Append("<b>STEVE · Rokoko teleop</b>  ").Append(Active ? "<color=#7CFC00>ON</color>" : "<color=#FF6060>OFF (F1)</color>")
              .Append("   mode: <b>").Append(mode).Append("</b>").Append(Clutched ? "   <color=#FFD700><b>CLUTCH</b></color>" : "").Append('\n');
            if (receiver != null)
            {
                string col = receiver.HasStream ? "#7CFC00" : "#FFA040";
                sb.Append("stream: <color=").Append(col).Append('>').Append(receiver.Status).Append("</color>");
                if (receiver.HasStream) sb.Append($"  {receiver.StreamFps:F0} fps  L:{(receiver.Left.valid ? "ok" : "--")} R:{(receiver.Right.valid ? "ok" : "--")}");
                sb.Append('\n');
            }
            foreach (var h in hands)
            {
                string armName = h.armIndex >= 0 && h.armIndex < arms.Count ? arms[h.armIndex].Name.ToUpperInvariant() : "none";
                string err = "";
                if (h.armIndex >= 0 && h.armIndex < arms.Count && h.engaged)
                    err = $"  err {arms[h.armIndex].LastPositionError * 1000f:F2} mm / {arms[h.armIndex].LastRotationError:F1}°";
                string kb = (mode != Mode.CoilPro && simulator.activeHand == h.hand) ? " <color=#9AD0FF>[keys]</color>" : "";
                sb.Append($"<b>{h.hand}</b>{kb} → {armName}: {h.state}  jaw {(h.grasp ? "<color=#FF8080>GRASP</color>" : $"{h.closure * 100f:F0}%")}{err}\n");
                sb.Append($"   <size=11><color=#BBBBBB>{h.source}</color></size>\n");
            }
            sb.Append($"<size=11><color=#CCCCCC>arms: {arms.Count}   F1 on/off  F2 mode  F3 calib open  F4 calib pinch  F5 home  Space clutch  [ ] cycle arm  \\ swap  F9 targets  F10 HUD</color></size>\n");
            if (mode != Mode.CoilPro) sb.Append("<size=11><color=#CCCCCC>").Append(KeyboardMouseHands.Help).Append("</color></size>\n");
            if (Time.unscaledTime < flashUntil) sb.Append("<color=#FFE680>").Append(flash).Append("</color>\n");

            var content = new GUIContent(sb.ToString());
            Vector2 size = hudStyle.CalcSize(content);
            var rect = new Rect(10, 10, size.x + 16, size.y + 10);
            var old = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, 0.6f);
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = old;
            GUI.Label(new Rect(rect.x + 8, rect.y + 5, size.x, size.y), content, hudStyle);
        }
    }
}
