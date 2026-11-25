// Drives STEVE's teleop (SteveRokokoTeleop) from SteveVRInput, in VR only, and draws the trainee's controllers.
//  * Each hand's pose goes to the teleop's "simulator" source in the operator frame (x right, y up, z ahead of the
//    trainee at the last recenter); grasp = trigger / pinch; clutch = grip / thumb-middle pinch (any hand, both
//    instruments, like the da Vinci clutch pedal).
//  * The teleop maps hand motion with the view's frame (the room as seen, or the endoscope image in the console)
//    and the view's motion scale; a recenter or a view change re-anchors the hands (no jump).
//  * Pause (Y / Menu / palm-up sign) holds every arm where it is and opens the console menu; taking the headset off,
//    or looking out of the console viewer, holds the arms too. A hand that points at the menu, makes a hand sign or
//    loses tracking holds its own instrument. After any hold the jaw waits for grip matching (no dropped needles).
//  * Gloves: glove rotation + fingers, position from Quest hand tracking (or the Coil Pro when OramaVR asks).
//  * Haptics (controllers): grasp, clutch, edge of reach, pause, view change.

using SteveRokoko;
using UnityEngine;
using UnityEngine.XR;

namespace SteveVR
{
    [DefaultExecutionOrder(-150)] // after SteveVRInput (-200), before the teleop reads its sources (-50)
    public sealed class SteveVRHands : MonoBehaviour
    {
        public static SteveVRHands Instance { get; private set; }

        /// <summary>Paused: every arm holds still and the console menu is open.</summary>
        public static bool Paused { get; private set; }

        /// <summary>Per hand: its ray is on the menu this frame (set by the menu; holds that hand's instrument).</summary>
        public readonly bool[] uiHover = new bool[2];

        /// <summary>Short message for the status strip (view changed, paused...), and until when to show it.</summary>
        public string Flash { get; private set; } = "";
        public float FlashUntil { get; private set; }

        SteveRokokoTeleop teleop;
        SteveVRRig hookedRig;
        bool modeSet;
        InputMode appliedMode;
        readonly bool[] wasGrasp = new bool[2];
        bool wasClutch;
        readonly float[] nextLimitPulse = new float[2];

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Bootstrap()
        {
            UnityEngine.SceneManagement.SceneManager.sceneLoaded += (sc, m) => Create();
            Create();
        }

        static void Create()
        {
            if (Instance != null || (!XRSettings.isDeviceActive && !XRSettings.enabled && !SteveVRRig.ForceWithoutXR)) return;
            var go = new GameObject("[SteveVRHands]");
            DontDestroyOnLoad(go);
            Instance = go.AddComponent<SteveVRHands>();
        }

        public static void SetPaused(bool paused)
        {
            if (Paused == paused) return;
            Paused = paused;
            if (Instance != null)
            {
                Instance.Say(paused ? "Paused: the arms hold still" : "Resumed: match your grip to the jaws");
                for (int i = 0; i < 2; i++) SteveVRInput.Pulse(i, 0.5f, 0.06f);
            }
        }

        public void Say(string message, float seconds = 2.5f)
        {
            Flash = message;
            FlashUntil = Time.unscaledTime + seconds;
        }

        void Update()
        {
            var input = SteveVRInput.Instance;
            var rig = SteveVRRig.Instance;
            if (teleop == null)
            {
                teleop = FindAnyObjectByType<SteveRokokoTeleop>();
                modeSet = false;
                if (teleop == null || input == null) return;
            }

            if (rig != null && hookedRig != rig)
            {
                rig.Recentered += () => { if (teleop != null) teleop.Reanchor("recentered"); };
                hookedRig = rig;
            }

            ApplyMode();

            // Commands.
            if (input.PauseToggled) SetPaused(!Paused);
            if (input.HeadsetOff) SetPaused(true);
            if (input.ViewNext && rig != null)
            {
                rig.NextView();
                Say("View: " + SteveVRRig.ViewLabel(SteveVRRig.View));
                for (int i = 0; i < 2; i++) SteveVRInput.Pulse(i, 0.35f, 0.04f);
            }

            bool headOut = rig != null && SteveVRRig.View == ViewMode.Console && !rig.HeadInViewer;
            teleop.hold = Paused || headOut || input.CameraHeld;
            if (rig != null)
            {
                teleop.motionScale = rig.MotionScale;
                teleop.useMappingRotation = true;
                teleop.mappingRotation = rig.MappingRotation;
            }

            Quaternion toOperator = Quaternion.Inverse(rig != null ? rig.OperatorYaw : Quaternion.identity);
            ApplyCoilHeading(rig);
            bool clutch = false;
            for (int i = 0; i < 2; i++)
            {
                var hs = input.hands[i];
                var h = (SteveRokoko.Hand)i;
                var rt = teleop.GetHand(h);
                // Gloves without the Coil Pro: the wrist position comes from Quest hand tracking. When the cameras lose a
                // gloved hand there is no position at all; hold that arm (instead of steering it from a stale pose while
                // the jaws still work) and say why.
                bool noPosition = teleop.mode == SteveRokokoTeleop.Mode.GlovesOnly && hs.tracked && !hs.positionValid;
                if (noPosition && Time.unscaledTime > noPositionHintAt)
                {
                    noPositionHintAt = Time.unscaledTime + 6f;
                    Say("The headset cannot see your " + (i == 0 ? "left" : "right") + " glove: keep it in view, hold or strap a controller to it, or use the Coil Pro", 3.5f);
                }

                // Hand tracking <-> a controller in the gloved hand: the two positions do not line up, re-anchor.
                if (hs.positionValid && hs.positionSource != lastPositionSource[i] && lastPositionSource[i] != PositionSource.None)
                    teleop.Reanchor(h, "position source changed - re-anchoring");
                if (hs.positionValid) lastPositionSource[i] = hs.positionSource;

                rt.externalHold = !hs.tracked || hs.commandPose || uiHover[i] || noPosition;
                if (!hs.tracked) continue;
                clutch |= hs.clutch;
                if (hs.positionValid) teleop.simulator.SetPose(h, toOperator * hs.grip.position, toOperator * hs.grip.rotation, hs.grasp);
            }

            teleop.externalClutch = clutch && !Paused;
            GloveLinkHint();
            CameraControl(input, rig, toOperator);
            Haptics(clutch);
        }

        readonly PositionSource[] lastPositionSource = new PositionSource[2];
        float gloveHintAt;

        /// <summary>Gloves chosen but no Rokoko stream: say where Rokoko Studio must stream to (every 10 s).</summary>
        void GloveLinkHint()
        {
            if (SteveInputMode.Current != InputMode.Gloves || Paused || Time.unscaledTime < gloveHintAt) return;
            var rx = teleop.receiver;
            if (rx == null || (rx.HasStream && (rx.Get(SteveRokoko.Hand.Left).valid || rx.Get(SteveRokoko.Hand.Right).valid))) return;
            gloveHintAt = Time.unscaledTime + 10f;
            Say(GloveLinkText(rx), 4f);
        }

        /// <summary>One line on the glove link: where to stream, and what arrives.</summary>
        public static string GloveLinkText(RokokoLiveReceiver rx)
        {
            if (rx == null) return "Gloves: no receiver in this scene";
            string ip = RokokoLiveReceiver.LocalAddress;
            string target = (string.IsNullOrEmpty(ip) ? "this headset's IP" : ip) + " port " + rx.port;
            if (rx.HasStream)
            {
                var l = rx.Get(SteveRokoko.Hand.Left);
                var r = rx.Get(SteveRokoko.Hand.Right);
                string handsSeen = l.valid && r.valid ? "both gloves" : l.valid ? "left glove only" : r.valid ? "right glove only" : "no gloves on the actor";
                return $"Gloves: '{rx.CurrentActor}' from {rx.LastSender}, {rx.StreamFps:F0} fps, {handsSeen}";
            }

            if (!rx.Listening) return "Gloves: " + rx.Status;
            if (rx.FramesReceived > 0) return $"Gloves: stream lost. Rokoko Studio must stream to {target}";
            return $"Gloves: no stream. In Rokoko Studio, live-stream to {target}";
        }

        bool cameraWasHeld;
        Vector3 cameraHandsLast;

        /// <summary>A held / both fists: both hands' mean motion moves the endoscope (instruments hold meanwhile).</summary>
        void CameraControl(SteveVRInput input, SteveVRRig rig, Quaternion toOperator)
        {
            bool held = input.CameraHeld && !Paused && rig != null;
            Vector3 mean = Vector3.zero;
            int n = 0;
            for (int i = 0; i < 2; i++)
                if (input.hands[i].tracked && input.hands[i].positionValid) { mean += toOperator * input.hands[i].grip.position; n++; }
            if (n == 0) held = false;
            else mean /= n;
            if (held)
            {
                if (cameraWasHeld) rig.MoveEndoscope(mean - cameraHandsLast);
                else Say("Camera: move your hands to move the endoscope");
                cameraHandsLast = mean;
            }

            cameraWasHeld = held;
        }

        float appliedOperatorYaw = float.NaN;
        SteveRokokoTeleop appliedTeleop;
        float appliedTeleopSince;
        float noPositionHintAt;

        /// <summary>
        /// Gloves: the glove rotations arrive in the Rokoko Coil Pro's frame, which faces wherever the coil was put
        /// (on a side table: turned against the trainee). OramaVR measured that frame's yaw in the Quest floor space at
        /// its start-up calibration and passes it in the launch link; here it becomes the heading the teleop turns the
        /// glove data by: the operator's facing (OperatorYaw, floor space) seen from the coil frame. Re-applied when the
        /// operator frame changes (recenter / view change, when the hands re-anchor anyway). Without a value from
        /// OramaVR the saved "Open hand + direction" calibration stays in use.
        /// </summary>
        void ApplyCoilHeading(SteveVRRig rig)
        {
            var req = OramaVR.SteveLink.SteveSession.Instance != null ? OramaVR.SteveLink.SteveSession.Instance.Request : null;
            if (rig == null || req == null || float.IsNaN(req.coilYaw) || req.input != "coilpro" || SteveInputMode.Current != InputMode.Gloves) return;
            // Each task scene has its own teleop, which loads its saved heading in Start: keep applying ours for the
            // first second of a new teleop, then only when the operator frame turns (so the panel's "Open hand +
            // direction" calibration can still override it afterwards).
            if (appliedTeleop != teleop) { appliedTeleop = teleop; appliedTeleopSince = Time.unscaledTime; appliedOperatorYaw = float.NaN; }
            float op = rig.OperatorYaw.eulerAngles.y;
            bool settling = Time.unscaledTime - appliedTeleopSince < 1f;
            if (!settling && !float.IsNaN(appliedOperatorYaw) && Mathf.Abs(Mathf.DeltaAngle(op, appliedOperatorYaw)) < 0.1f) return;
            float want = Mathf.Repeat(op - req.coilYaw + 180f, 360f) - 180f;
            bool changed = Mathf.Abs(Mathf.DeltaAngle(teleop.operatorHeadingDeg, want)) > 0.05f;
            appliedOperatorYaw = op;
            teleop.operatorHeadingDeg = want;
            if (changed) Debug.Log("[SteveVRHands] Coil Pro heading from OramaVR: " + want.ToString("F0") + " deg");
        }

        void ApplyMode()
        {
            var inputMode = SteveInputMode.Current;
            if (modeSet && inputMode == appliedMode) return;
            // Gloves: glove rotation + fingers, position from the headset (or the Coil Pro when OramaVR asks).
            // Controllers / Hands: everything from the headset's controllers or hand tracking.
            string req = OramaVR.SteveLink.SteveSession.Instance?.Request?.input;
            teleop.SetMode(inputMode == InputMode.Gloves
                ? (req == "coilpro" ? SteveRokokoTeleop.Mode.CoilPro : SteveRokokoTeleop.Mode.GlovesOnly)
                : SteveRokokoTeleop.Mode.Simulated);
            teleop.simulateWhenNoStream = true;
            // As in the original STEVE the equipment itself is not solid; each task's own rules (the ring stays on its
            // wire, the needle turns along its curve in the tissue) are enforced by SteveVRTasks, which stands in for
            // STEVE's haptic virtual fixtures. Other contacts are detected for the score and fed back, never blocked.
            teleop.collideWithScene = false;
            // Every turn of the hand turns the jaw the same way as seen on the screen (the mapping is the endoscope's
            // frame, SteveVRRig.MappingRotation), as on the da Vinci: to roll the instrument (drive a needle), point the
            // controller along the instrument as it appears and twist. No remapping of the twist.
            teleop.rollFollowsInstrument = false;
            // Speed caps: these scenes are small (port to tip ~7 cm), so an ordinary quick hand move asks the arm for
            // 5+ rad/s; the desktop caps (3 rad/s) made the tool trail ~2.5 cm behind and catch up. Still a safety net.
            teleop.maxArmSpeed = 8f;
            teleop.maxInsertionSpeed = 0.6f;
            teleop.maxWristSpeed = 15f;
            // Quest tracking is already smooth: filter lightly so the tool keeps up with the hand (the desktop default
            // is tuned for 30 fps glove streams and lags ~0.1 s in VR). Tremor (8-12 Hz, sub-mm) is still removed.
            // Bare-hand tracking is noisier (~1 mm, ~0.5 deg) than controllers: a steadier filter at rest, still quick
            // when moving. Gloves: the Rokoko stream is interpolated to the frame rate (RokokoLiveReceiver), filtered
            // like hand tracking.
            if (inputMode == InputMode.Controllers)
            {
                teleop.positionFilter = new OneEuroParams { minCutoff = 2.5f, beta = 40f, dCutoff = 1f };
                teleop.rotationFilter = new OneEuroParams { minCutoff = 2.5f, beta = 25f, dCutoff = 1f };
            }
            else
            {
                teleop.positionFilter = new OneEuroParams { minCutoff = 1f, beta = 60f, dCutoff = 1f };
                teleop.rotationFilter = new OneEuroParams { minCutoff = 1f, beta = 20f, dCutoff = 1f };
            }

            appliedMode = inputMode;
            modeSet = true;
        }

        void Haptics(bool clutch)
        {
            if (clutch && !wasClutch) { SteveVRInput.Pulse(0, 0.3f, 0.03f); SteveVRInput.Pulse(1, 0.3f, 0.03f); }
            wasClutch = clutch;
            for (int i = 0; i < 2; i++)
            {
                var rt = teleop.GetHand((SteveRokoko.Hand)i);
                if (rt.grasp && !wasGrasp[i]) SteveVRInput.Pulse(i, 0.6f, 0.05f);
                else if (!rt.grasp && wasGrasp[i]) SteveVRInput.Pulse(i, 0.2f, 0.03f);
                wasGrasp[i] = rt.grasp;
                // Instrument tip in the equipment: a firmer buzz while it stays there (nothing stops it, as in STEVE).
                var metrics = OramaVR.SteveLink.SteveSessionMetrics.Current;
                if (metrics != null && metrics.InEquipment(i) && Time.unscaledTime >= nextLimitPulse[i])
                {
                    SteveVRInput.Pulse(i, 0.5f, 0.04f);
                    nextLimitPulse[i] = Time.unscaledTime + 0.08f;
                }

                // Edge of reach: a soft buzz that grows with how far the hand pushes past it.
                if (rt.atPositionLimit && Time.unscaledTime >= nextLimitPulse[i])
                {
                    SteveVRInput.Pulse(i, Mathf.Clamp(0.15f + rt.limitPush * 40f, 0.15f, 0.6f), 0.05f);
                    nextLimitPulse[i] = Time.unscaledTime + 0.12f;
                }
            }
        }

        // ------------------------------------------------------------------ controllers and hand markers

        // STEVE draws no controllers or hands: each tracked controller gets a simple model, each hand a fingertip dot,
        // plus a ring that fills while a hand sign is held. All are children of the rig at their tracking-space poses.
        readonly Transform[] tipMarkers = new Transform[2];
        readonly Transform[] controllerModels = new Transform[2];
        readonly Transform[] dwellRings = new Transform[2];

        void LateUpdate()
        {
            var rig = SteveVRRig.Instance;
            var input = SteveVRInput.Instance;
            if (rig == null || input == null) return;
            for (int i = 0; i < 2; i++)
            {
                if (tipMarkers[i] == null) tipMarkers[i] = NewTipMarker(rig.transform, i == 0 ? "LeftTip" : "RightTip");
                if (controllerModels[i] == null) controllerModels[i] = NewControllerModel(rig.transform, i == 0);
                if (dwellRings[i] == null) dwellRings[i] = NewRing(rig.transform);
                var hs = input.hands[i];
                bool show = hs.tracked && hs.positionValid;
                tipMarkers[i].gameObject.SetActive(show && hs.source != HandSource.Controller);
                if (show) tipMarkers[i].localPosition = hs.pokeTip;
                bool controller = show && hs.source == HandSource.Controller;
                controllerModels[i].gameObject.SetActive(controller);
                if (controller) controllerModels[i].SetLocalPositionAndRotation(hs.grip.position, hs.grip.rotation);

                float progress = input.dwellProgress[i];
                dwellRings[i].gameObject.SetActive(show && progress > 0.05f && progress < 1f);
                if (dwellRings[i].gameObject.activeSelf)
                {
                    dwellRings[i].localPosition = hs.grip.position + Vector3.up * 0.09f;
                    dwellRings[i].localScale = new Vector3(0.05f, 0.002f, 0.05f) * (0.4f + 0.6f * progress);
                    dwellRings[i].localRotation = Quaternion.identity;
                }
            }
        }

        static Material Mat(Color c)
        {
            var m = new Material(Resources.Load<Shader>("SteveVRUnlit"));
            m.SetColor("_Color", c);
            return m;
        }

        // A plain Quest-style controller in the grip pose's frame: handle angled down and back, tracking ring on top.
        static Transform NewControllerModel(Transform parent, bool left)
        {
            var root = new GameObject(left ? "LeftController" : "RightController").transform;
            root.SetParent(parent, false);
            var body = Mat(new Color(0.16f, 0.17f, 0.19f));
            var accent = Mat(new Color(0.3f, 0.55f, 0.85f));
            Part(PrimitiveType.Capsule, root, new Vector3(0f, -0.025f, -0.01f), Quaternion.Euler(60f, 0f, 0f), new Vector3(0.034f, 0.05f, 0.034f), body);
            Part(PrimitiveType.Cylinder, root, new Vector3(0f, 0.01f, 0.035f), Quaternion.Euler(70f, 0f, 0f), new Vector3(0.075f, 0.006f, 0.075f), accent);
            Part(PrimitiveType.Cube, root, new Vector3(left ? 0.012f : -0.012f, 0.012f, 0.012f), Quaternion.Euler(20f, 0f, 0f), new Vector3(0.03f, 0.012f, 0.04f), body);
            return root;
        }

        static void Part(PrimitiveType type, Transform parent, Vector3 pos, Quaternion rot, Vector3 scale, Material m)
        {
            var go = GameObject.CreatePrimitive(type);
            Destroy(go.GetComponent<Collider>());
            go.layer = SteveVRRig.VRLayer;
            go.transform.SetParent(parent, false);
            go.transform.SetLocalPositionAndRotation(pos, rot);
            go.transform.localScale = scale;
            go.GetComponent<MeshRenderer>().sharedMaterial = m;
        }

        static Transform NewTipMarker(Transform parent, string name)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            Destroy(go.GetComponent<Collider>());
            go.name = name;
            go.layer = SteveVRRig.VRLayer;
            go.transform.SetParent(parent, false);
            go.transform.localScale = Vector3.one * 0.012f;
            go.GetComponent<MeshRenderer>().sharedMaterial = Mat(new Color(0.55f, 0.85f, 1f));
            return go.transform;
        }

        static Transform NewRing(Transform parent)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            Destroy(go.GetComponent<Collider>());
            go.name = "SignProgress";
            go.layer = SteveVRRig.VRLayer;
            go.transform.SetParent(parent, false);
            go.GetComponent<MeshRenderer>().sharedMaterial = Mat(new Color(1f, 0.8f, 0.3f));
            go.SetActive(false);
            return go.transform;
        }
    }
}
