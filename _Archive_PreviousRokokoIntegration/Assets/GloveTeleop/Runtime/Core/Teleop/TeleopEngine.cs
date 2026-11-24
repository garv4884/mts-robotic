using System;
using System.Collections.Generic;

namespace GloveTeleop
{
    // everything between a glove sample and a joint value, with no unity in it so it can be tested anywhere
    public sealed class TeleopEngine
    {
        sealed class HandRuntime
        {
            public readonly HandSide side;
            public readonly HandSample raw = new HandSample();
            public bool hasRaw;
            public bool hasPose;
            public double lastReceive = double.NegativeInfinity;
            public double lastSourceTime = double.NaN;
            public double rate;
            public long rejected;

            public readonly JumpGuard guard = new JumpGuard();
            public readonly YawDriftCompensator drift = new YawDriftCompensator();
            public readonly OneEuroFilterVec3 positionFilter = new OneEuroFilterVec3();
            public readonly OneEuroFilterQuat rotationFilter = new OneEuroFilterQuat();
            public readonly DeadbandVec3 positionDeadband = new DeadbandVec3();
            public readonly DeadbandQuat rotationDeadband = new DeadbandQuat();
            public readonly OneEuroFilter closureFilter = new OneEuroFilter();

            public Vec3 position;
            public Quat rotation = Quat.Identity;
            public bool discontinuity = true;

            public HandShapeCalibration calibration;
            public readonly HandShape shape = new HandShape();
            public double closure;
            public readonly GestureRecognizer gestures = new GestureRecognizer();
            public readonly GestureActionTrigger trigger = new GestureActionTrigger();
            public readonly List<TeleopAction> pendingActions = new List<TeleopAction>();

            public readonly TeleopChannel channel = new TeleopChannel();
            public readonly JawCommandMapper jaw = new JawCommandMapper();
            public Vec3 virtualPosition;
            public bool clutchToggled;
            public string controlledArm;
            public IkResult lastIk;
            public bool lastIkValid;

            public HandRuntime(HandSide side)
            {
                this.side = side;
                calibration = HandShapeCalibration.CreateDefault(side);
            }

            public void ResetFilters(bool keepGuard)
            {
                positionFilter.Reset();
                rotationFilter.Reset();
                positionDeadband.Reset();
                rotationDeadband.Reset();
                closureFilter.Reset();
                drift.Reset();
                if (!keepGuard) guard.Reset();
            }
        }

        sealed class ArmRuntime
        {
            public readonly IArmBinding binding;
            public readonly double[] q;
            public readonly double[] solve;
            public readonly double[] home;
            public bool controlled;
            public bool homing;
            public double jaw;

            public ArmRuntime(IArmBinding binding)
            {
                this.binding = binding;
                int n = binding.Chain.Count;
                q = new double[n];
                solve = new double[n];
                home = new double[n];
                binding.ReadJointValues(q);
                if (binding.HasJaw) jaw = binding.ReadJaw();
            }

            public bool Alive => binding.IsAlive;
        }

        readonly HandRuntime[] hands = { new HandRuntime(HandSide.Left), new HandRuntime(HandSide.Right) };
        readonly List<ArmRuntime> arms = new List<ArmRuntime>();
        readonly ArmAssignment assignment = new ArmAssignment();
        readonly DlsIkSolver solver = new DlsIkSolver();
        readonly TeleopChannel cameraChannel = new TeleopChannel();
        readonly TeleopStatus status = new TeleopStatus();
        readonly TeleopCommands noCommands = new TeleopCommands();
        readonly List<string> scratchIds = new List<string>();
        ArmRuntime cameraArm;
        ChannelSettings cameraSettings;
        int cameraHandSignature = -1;
        IViewSource view;
        Quat operatorFrame;
        Quat cameraMapping = Quat.Identity;
        bool enabled;
        bool cameraToggled;
        bool cameraActive;
        bool homing;

        public TeleopEngine(TeleopSettings settings)
        {
            Settings = settings ?? new TeleopSettings();
            enabled = Settings.startEnabled;
            operatorFrame = OperatorFrame.FromYawDegrees(Settings.operatorYawDegrees);
            status.enabled = enabled;
            status.mode = Settings.trackingMode;
            status.translation = Settings.EffectiveTranslation;
            status.motionScale = Settings.MotionScale;
        }

        public event Action CalibrationChanged;

        public TeleopSettings Settings { get; }
        public TeleopStatus Status => status;
        public ArmAssignment Assignment => assignment;
        public bool CameraActive => cameraActive;
        public bool Homing => homing;

        public bool Enabled
        {
            get { return enabled; }
            set
            {
                enabled = value;
                ForceReanchorAll();
            }
        }

        public Quat OperatorRotation
        {
            get { return operatorFrame; }
            set
            {
                operatorFrame = value.Normalized;
                Settings.operatorYawDegrees = OperatorFrame.YawDegrees(operatorFrame);
                ForceReanchorAll();
            }
        }

        public HandShapeCalibration GetCalibration(HandSide side) => hands[(int)side].calibration;

        public void SetCalibration(HandSide side, HandShapeCalibration calibration)
        {
            if (calibration == null || !calibration.IsWellFormed) return;
            hands[(int)side].calibration = calibration;
        }

        public HandShape Shape(HandSide side) => hands[(int)side].shape;
        public double Closure(HandSide side) => hands[(int)side].closure;
        public HandGesture Gestures(HandSide side) => hands[(int)side].gestures.Current;
        public Vec3 FilteredHandPosition(HandSide side) => hands[(int)side].position;
        public Quat FilteredHandRotation(HandSide side) => hands[(int)side].rotation;

        public void SetView(IViewSource source) => view = source;

        public IArmBinding Arm(string id)
        {
            ArmRuntime a = Find(id);
            return a == null ? null : a.binding;
        }

        public double[] JointValues(string id)
        {
            ArmRuntime a = Find(id);
            return a == null ? null : (double[])a.q.Clone();
        }

        public RigidPose EndEffector(string id)
        {
            ArmRuntime a = Find(id);
            return a == null ? RigidPose.Identity : a.binding.Chain.Forward(a.binding.BasePose, a.q);
        }

        public void SetArms(IList<IArmBinding> bindings)
        {
            ReleaseAll();
            arms.Clear();
            cameraArm = null;
            scratchIds.Clear();
            if (bindings != null)
            {
                foreach (IArmBinding b in bindings)
                {
                    if (b == null || !b.IsAlive || b.Chain == null) continue;
                    var rt = new ArmRuntime(b);
                    arms.Add(rt);
                    if (b.Kind == ArmKind.Camera)
                    {
                        if (cameraArm == null) cameraArm = rt;
                    }
                    else
                    {
                        scratchIds.Add(b.Id);
                    }
                }
            }
            assignment.SetInstruments(scratchIds, Settings.preferredLeftArm, Settings.preferredRightArm);
            foreach (HandRuntime h in hands)
            {
                h.channel.Reset();
                h.controlledArm = null;
                h.lastIkValid = false;
            }
            cameraChannel.Reset();
            homing = false;
            cameraActive = false;
        }

        public void PushSample(HandSide side, HandSample sample, double receiveTime)
        {
            if (sample == null || !sample.valid) return;
            HandRuntime h = hands[(int)side];
            TrackingProfile profile = Settings.ActiveProfile;

            bool fresh = h.hasRaw && receiveTime - h.lastReceive <= Settings.trackingTimeout;
            double dt = SampleDt(h, sample.timestamp, receiveTime, fresh);
            if (!fresh)
            {
                h.ResetFilters(false);
                h.discontinuity = true;
            }
            else if (dt > 0)
            {
                h.rate = h.rate <= 0 ? 1.0 / dt : h.rate + (1.0 / dt - h.rate) * 0.05;
            }
            h.lastReceive = receiveTime;
            h.lastSourceTime = sample.timestamp;
            h.raw.CopyFrom(sample);
            h.hasRaw = true;

            bool checkPosition = Settings.EffectiveTranslation == TranslationSource.HandPosition;
            JumpGuardResult jr = h.guard.Check(sample.wristPosition, sample.wristRotation.Normalized, checkPosition, dt,
                profile.jumpGuard, out Vec3 guardedPosition, out Quat guardedRotation);
            if (jr == JumpGuardResult.Rejected)
            {
                h.rejected++;
                return;
            }
            if (jr == JumpGuardResult.Rebased)
            {
                h.ResetFilters(true);
                h.discontinuity = true;
            }

            Quat r = h.drift.Apply(guardedRotation, dt, profile.drift);
            Vec3 p = h.positionFilter.Filter(guardedPosition, dt, profile.position);
            h.position = h.positionDeadband.Apply(p, profile.positionDeadband);
            Quat rf = h.rotationFilter.Filter(r, dt, profile.rotation);
            h.rotation = h.rotationDeadband.Apply(rf, profile.rotationDeadband);
            h.hasPose = true;

            HandShapeAnalyzer.Analyze(sample, h.calibration, Settings.shape, h.shape);
            if (h.shape.valid) h.closure = MathUtil.Clamp01(h.closureFilter.Filter(h.shape.closure, dt, Settings.closureFilter));
            h.gestures.Update(h.shape, dt, Settings.gestures);
            if (Settings.gestureActionsEnabled) h.trigger.Update(side, h.gestures, Settings.gestureBindings, h.pendingActions);
        }

        static double SampleDt(HandRuntime h, double sourceTime, double receiveTime, bool fresh)
        {
            if (!fresh) return 1.0 / 60.0;
            double ds = sourceTime - h.lastSourceTime;
            if (MathUtil.IsFinite(ds) && ds > 1e-4 && ds < 0.25) return ds;
            return MathUtil.Clamp(receiveTime - h.lastReceive, 0.001, 0.1);
        }

        public void Step(double now, double dt, TeleopCommands cmd)
        {
            if (cmd == null) cmd = noCommands;
            dt = MathUtil.Clamp(dt, 0.0, 0.1);

            bool doOpen = cmd.calibrateOpen;
            bool doPinch = cmd.calibratePinch;
            bool doHome = cmd.home;
            foreach (HandRuntime h in hands)
            {
                foreach (TeleopAction action in h.pendingActions)
                {
                    switch (action)
                    {
                        case TeleopAction.ToggleClutch: h.clutchToggled = !h.clutchToggled; break;
                        case TeleopAction.CycleArm: assignment.Cycle(h.side); break;
                        case TeleopAction.SwapArms: assignment.Swap(); break;
                        case TeleopAction.CalibrateOpen: doOpen = true; break;
                        case TeleopAction.CalibratePinch: doPinch = true; break;
                        case TeleopAction.Home: doHome = true; break;
                        case TeleopAction.ToggleCamera: cameraToggled = !cameraToggled; break;
                    }
                }
                h.pendingActions.Clear();
            }

            if (cmd.toggleEnabled) Enabled = !enabled;
            if (cmd.cycleMotionScale && Settings.motionScalePresets != null && Settings.motionScalePresets.Length > 0)
            {
                Settings.motionScaleIndex = (Math.Max(0, Settings.motionScaleIndex) + 1) % Settings.motionScalePresets.Length;
            }
            if (cmd.toggleTrackingMode)
            {
                switch (Settings.trackingMode)
                {
                    case TrackingMode.Hybrid:
                        Settings.trackingMode = TrackingMode.CoilPro;
                        break;
                    case TrackingMode.CoilPro:
                        Settings.trackingMode = TrackingMode.GlovesOnly;
                        break;
                    default:
                        Settings.trackingMode = TrackingMode.Hybrid;
                        break;
                }
                foreach (HandRuntime h in hands)
                {
                    h.ResetFilters(false);
                    h.discontinuity = true;
                }
            }
            for (int s = 0; s < 2; s++)
            {
                if (cmd.clutchToggle[s]) hands[s].clutchToggled = !hands[s].clutchToggled;
            }

            if (doOpen) CalibrateOpen(now);
            if (doPinch) CalibratePinch(now);
            if (cmd.calibrateFist) CalibrateFist(now);

            for (int s = 0; s < 2; s++)
            {
                if (cmd.cycleArm[s]) assignment.Cycle((HandSide)s);
                if (!string.IsNullOrEmpty(cmd.assignArm[s])) assignment.Assign((HandSide)s, cmd.assignArm[s]);
                hands[s].virtualPosition += cmd.virtualDelta[s];
            }
            if (cmd.swapArms) assignment.Swap();
            if (doHome) StartHoming();

            bool wantCamera = cameraArm != null && cameraArm.Alive && (cmd.cameraHeld || cameraToggled) && !homing;
            Quat viewRotation = view != null && view.IsValid ? view.ViewRotation : Quat.Identity;
            Quat mapping = OperatorFrame.Mapping(viewRotation, operatorFrame);
            if (wantCamera && !cameraActive)
            {
                // freeze the mapping, the view moves with the camera arm while it is being driven
                cameraMapping = mapping;
                cameraChannel.Reset();
            }

            UpdateOwnership(wantCamera);

            if (homing)
            {
                StepHoming(dt);
            }
            else if (wantCamera)
            {
                foreach (HandRuntime h in hands) h.channel.Release();
                StepCamera(now, dt, cmd.clutchHeld);
            }
            else
            {
                cameraChannel.Release();
                StepHand(hands[0], now, dt, mapping, cmd.clutchHeld);
                StepHand(hands[1], now, dt, mapping, cmd.clutchHeld);
            }

            bool jawsFrozen = homing || wantCamera;
            StepJaw(hands[0], now, dt, cmd.clutchHeld, jawsFrozen);
            StepJaw(hands[1], now, dt, cmd.clutchHeld, jawsFrozen);

            // absolute writes every frame, nothing else gets to nudge a controlled arm
            foreach (ArmRuntime a in arms)
            {
                if (a.controlled && a.Alive) a.binding.WriteJointValues(a.q);
            }

            cameraActive = wantCamera;
            UpdateStatus(now, cmd.clutchHeld);
        }

        public void Shutdown()
        {
            ReleaseAll();
        }

        void UpdateOwnership(bool wantCamera)
        {
            foreach (ArmRuntime a in arms)
            {
                if (!a.Alive)
                {
                    a.controlled = false;
                    continue;
                }
                // teleop off hands every arm back, so steve's own ros writers can drive them again
                bool instrument = a.binding.Kind == ArmKind.Instrument;
                bool assigned = instrument && (SameId(a.binding.Id, assignment.Left) || SameId(a.binding.Id, assignment.Right));
                bool want = enabled && (a.homing || (wantCamera && a == cameraArm) || assigned);
                if (want && !a.controlled) Acquire(a);
                else if (!want && a.controlled) Release(a);
            }

            foreach (HandRuntime h in hands)
            {
                string id = assignment.Get(h.side);
                if (SameId(id, h.controlledArm) || (id == null && h.controlledArm == null)) continue;
                h.controlledArm = id;
                h.channel.Reset();
                h.lastIkValid = false;
                ArmRuntime a = Find(id);
                if (a != null && a.binding.HasJaw) h.jaw.TakeOver(a.jaw, Settings.jaw);
            }
        }

        void Acquire(ArmRuntime a)
        {
            a.binding.ReadJointValues(a.q);
            a.binding.Chain.ClampToLimits(a.q);
            if (a.binding.HasJaw) a.jaw = a.binding.ReadJaw();
            a.binding.BeginControl();
            a.controlled = true;
        }

        void Release(ArmRuntime a)
        {
            if (!a.controlled) return;
            a.controlled = false;
            if (a.Alive) a.binding.EndControl();
        }

        void ReleaseAll()
        {
            foreach (ArmRuntime a in arms) Release(a);
        }

        bool IsTracked(HandRuntime h, double now) => h.hasRaw && h.hasPose && now - h.lastReceive <= Settings.trackingTimeout;

        Vec3 HandPosition(HandRuntime h)
        {
            switch (Settings.EffectiveTranslation)
            {
                case TranslationSource.HandPosition: return h.position;
                case TranslationSource.VirtualInput: return operatorFrame * h.virtualPosition;
                case TranslationSource.Hybrid:
                {
                    // Planar motion (X/Y: Left/Right, Up/Down) driven directly by Rokoko gloves.
                    // Front/Back depth (Z: insertion into cavity) driven exclusively by keyboard keys.
                    // Keyboard planar deltas (X/Y) also provide fine trim/assistance.
                    // Converted via operator frame for perfect camera-relative axis alignment regardless of operator yaw:
                    Vec3 opHand = h.hasPose ? (operatorFrame.Conjugate * h.position) : Vec3.Zero;
                    Vec3 opCombined = new Vec3(
                        opHand.x + h.virtualPosition.x,
                        opHand.y + h.virtualPosition.y,
                        h.virtualPosition.z
                    );
                    return operatorFrame * opCombined;
                }
                default: return Vec3.Zero;
            }
        }

        void StepHand(HandRuntime h, double now, double dt, Quat mapping, bool clutchAll)
        {
            ArmRuntime arm = Find(assignment.Get(h.side));
            if (arm == null || !arm.Alive || !arm.controlled)
            {
                h.channel.Reset();
                h.lastIkValid = false;
                return;
            }

            bool tracked = IsTracked(h, now);
            bool canDrive = tracked || ((Settings.EffectiveTranslation == TranslationSource.VirtualInput || Settings.EffectiveTranslation == TranslationSource.Hybrid) && Settings.keyboardOnlyWhenNoGloves);
            bool clutched = clutchAll || h.clutchToggled;

            var input = new ChannelInput
            {
                active = enabled && canDrive && !clutched,
                handPosition = HandPosition(h),
                handRotation = h.rotation,
                mapping = mapping,
                motionScale = Settings.MotionScale,
                forceReanchor = h.discontinuity,
            };
            RigidPose basePose = arm.binding.BasePose;
            input.toolPose = arm.binding.Chain.Forward(basePose, arm.q);
            if (input.active) h.discontinuity = false;

            RigidPose target;
            if (!h.channel.Update(input, Settings.channel, out target))
            {
                h.lastIkValid = false;
                return;
            }
            h.lastIk = Track(arm, basePose, target, true, dt, h.channel, Settings.channel);
            h.lastIkValid = true;
        }

        void StepCamera(double now, double dt, bool clutchAll)
        {
            ArmRuntime arm = cameraArm;
            if (arm == null || !arm.Alive || !arm.controlled) return;

            bool any = false;
            Vec3 handPosition = Vec3.Zero;
            TranslationSource source = Settings.EffectiveTranslation;
            if (source == TranslationSource.HandPosition)
            {
                int count = 0;
                bool right = IsTracked(hands[1], now);
                bool left = IsTracked(hands[0], now);
                if (right)
                {
                    handPosition += hands[1].position;
                    count++;
                }
                if (left && (Settings.camera.useBothHands || !right))
                {
                    handPosition += hands[0].position;
                    count++;
                }
                if (count > 0)
                {
                    handPosition /= count;
                    any = true;
                }
                // a hand appearing or vanishing moves the midpoint, start over from here
                int signature = (left ? 1 : 0) | (right ? 2 : 0);
                if (signature != cameraHandSignature)
                {
                    cameraHandSignature = signature;
                    cameraChannel.Reset();
                }
            }
            else if (source == TranslationSource.Hybrid)
            {
                int count = 0;
                bool right = IsTracked(hands[1], now);
                bool left = IsTracked(hands[0], now);
                if (right) { handPosition += hands[1].position; count++; }
                if (left && (Settings.camera.useBothHands || !right)) { handPosition += hands[0].position; count++; }
                if (count > 0)
                {
                    handPosition /= count;
                    Vec3 opHand = operatorFrame.Conjugate * handPosition;
                    Vec3 virt = hands[0].virtualPosition + hands[1].virtualPosition;
                    Vec3 opCombined = new Vec3(opHand.x + virt.x, opHand.y + virt.y, virt.z);
                    handPosition = operatorFrame * opCombined;
                    any = true;
                }
                else
                {
                    handPosition = operatorFrame * (hands[0].virtualPosition + hands[1].virtualPosition);
                    any = true;
                }
                int signature = (left ? 1 : 0) | (right ? 2 : 0);
                if (signature != cameraHandSignature)
                {
                    cameraHandSignature = signature;
                    cameraChannel.Reset();
                }
            }
            else if (source == TranslationSource.VirtualInput)
            {
                handPosition = operatorFrame * (hands[0].virtualPosition + hands[1].virtualPosition);
                any = true;
            }

            var input = new ChannelInput
            {
                active = enabled && any && !clutchAll,
                handPosition = handPosition,
                handRotation = Quat.Identity,
                mapping = cameraMapping,
                motionScale = Settings.camera.motionScale * (Settings.camera.dragWorld ? -1.0 : 1.0),
            };
            RigidPose basePose = arm.binding.BasePose;
            input.toolPose = arm.binding.Chain.Forward(basePose, arm.q);

            if (cameraSettings == null) cameraSettings = new ChannelSettings();
            cameraSettings.followOrientation = false;
            cameraSettings.slipPositionThreshold = Settings.channel.slipPositionThreshold;
            cameraSettings.reanchorOnViewChangeRadians = Settings.channel.reanchorOnViewChangeRadians;

            RigidPose target;
            if (!cameraChannel.Update(input, cameraSettings, out target)) return;
            Track(arm, basePose, target, false, dt, cameraChannel, cameraSettings);
        }

        IkResult Track(ArmRuntime arm, RigidPose basePose, RigidPose target, bool useOrientation, double dt,
            TeleopChannel channel, ChannelSettings channelSettings)
        {
            KinematicChain chain = arm.binding.Chain;
            Array.Copy(arm.q, arm.solve, arm.q.Length);
            IkResult r = solver.Solve(chain, basePose, target, arm.solve, useOrientation, Settings.ik);

            RigidPose achieved = chain.Forward(basePose, arm.solve);
            if (!useOrientation) achieved.rotation = target.rotation;
            channel.ReportAchieved(target, achieved, channelSettings);

            for (int i = 0; i < arm.q.Length; i++)
            {
                arm.q[i] = MathUtil.MoveTowards(arm.q[i], arm.solve[i], chain[i].maxVelocity * dt);
            }
            return r;
        }

        void StepJaw(HandRuntime h, double now, double dt, bool clutchAll, bool frozen)
        {
            ArmRuntime arm = Find(assignment.Get(h.side));
            if (arm == null || !arm.Alive || !arm.controlled || !arm.binding.HasJaw) return;
            bool tracked = IsTracked(h, now) && h.shape.valid;
            bool clutched = clutchAll || h.clutchToggled;
            bool follow = enabled && tracked && !frozen && (!clutched || !Settings.jaw.holdWhileClutched);
            arm.jaw = h.jaw.Update(h.closure, follow, dt, Settings.jaw);
            arm.binding.WriteJaw(arm.jaw);
        }

        void StartHoming()
        {
            double[] home = Settings.homeInstrumentJoints;
            bool any = false;
            foreach (ArmRuntime a in arms)
            {
                if (!a.Alive || a.binding.Kind != ArmKind.Instrument || home == null || home.Length != a.q.Length) continue;
                for (int i = 0; i < a.q.Length; i++) a.home[i] = a.binding.Chain[i].Clamp(home[i]);
                a.homing = true;
                any = true;
            }
            if (!any) return;
            homing = true;
            foreach (HandRuntime h in hands) h.channel.Reset();
        }

        void StepHoming(double dt)
        {
            bool done = true;
            foreach (ArmRuntime a in arms)
            {
                if (!a.homing || !a.Alive || !a.controlled) continue;
                KinematicChain chain = a.binding.Chain;
                for (int i = 0; i < a.q.Length; i++)
                {
                    a.q[i] = MathUtil.MoveTowards(a.q[i], a.home[i], chain[i].maxVelocity * 0.5 * dt);
                    if (Math.Abs(a.q[i] - a.home[i]) > 1e-9) done = false;
                }
            }
            if (!done) return;
            homing = false;
            foreach (ArmRuntime a in arms) a.homing = false;
            foreach (HandRuntime h in hands)
            {
                h.channel.Reset();
                h.discontinuity = true;
            }
        }

        void CalibrateOpen(double now)
        {
            bool any = false;
            foreach (HandRuntime h in hands)
            {
                if (IsTracked(h, now) && HandShapeCalibrator.CaptureOpen(h.raw, Settings.shape, h.calibration)) any = true;
            }

            if (Settings.calibrateOperatorOnOpen)
            {
                HandRuntime l = hands[0];
                HandRuntime r = hands[1];
                Quat frame = Quat.Identity;
                bool ok = false;
                if ((Settings.EffectiveTranslation == TranslationSource.HandPosition || Settings.EffectiveTranslation == TranslationSource.Hybrid) && IsTracked(l, now) && IsTracked(r, now))
                {
                    ok = OperatorFrame.TryFromHandPositions(l.raw.wristPosition, r.raw.wristPosition, out frame);
                }
                if (!ok)
                {
                    Vec3 pointing = Vec3.Zero;
                    foreach (HandRuntime h in hands)
                    {
                        if (!IsTracked(h, now) || !h.raw.fingersValid) continue;
                        pointing += (h.raw.Position(Finger.Middle, FingerJoint.Proximal) - h.raw.wristPosition).Normalized;
                    }
                    ok = OperatorFrame.TryFromPointing(pointing, out frame);
                }
                if (ok) OperatorRotation = frame;
            }

            ForceReanchorAll();
            if (any) RaiseCalibrationChanged();
        }

        void CalibratePinch(double now)
        {
            bool any = false;
            foreach (HandRuntime h in hands)
            {
                if (IsTracked(h, now) && HandShapeCalibrator.CapturePinch(h.raw, Settings.shape, h.calibration)) any = true;
            }
            if (any) RaiseCalibrationChanged();
        }

        void CalibrateFist(double now)
        {
            bool any = false;
            foreach (HandRuntime h in hands)
            {
                if (IsTracked(h, now) && HandShapeCalibrator.CaptureFist(h.raw, Settings.shape, h.calibration)) any = true;
            }
            if (any) RaiseCalibrationChanged();
        }

        void RaiseCalibrationChanged()
        {
            Action handler = CalibrationChanged;
            if (handler != null) handler();
        }

        void ForceReanchorAll()
        {
            foreach (HandRuntime h in hands) h.discontinuity = true;
            cameraChannel.Reset();
        }

        ArmRuntime Find(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            foreach (ArmRuntime a in arms)
            {
                if (SameId(a.binding.Id, id)) return a;
            }
            return null;
        }

        static bool SameId(string a, string b) => a != null && b != null && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        void UpdateStatus(double now, bool clutchAll)
        {
            status.enabled = enabled;
            status.mode = Settings.trackingMode;
            status.translation = Settings.EffectiveTranslation;
            status.motionScale = Settings.MotionScale;
            status.cameraMode = cameraActive;
            status.homing = homing;
            status.operatorYawDegrees = OperatorFrame.YawDegrees(operatorFrame);
            status.cameraArm = cameraArm != null ? cameraArm.binding.Id : null;
            status.instruments.Clear();
            foreach (string id in assignment.Instruments) status.instruments.Add(id);

            foreach (HandRuntime h in hands)
            {
                HandStatus hs = status.Hand(h.side);
                ArmRuntime arm = Find(assignment.Get(h.side));
                hs.hasData = h.hasRaw;
                hs.tracked = IsTracked(h, now);
                hs.sampleAge = h.hasRaw ? now - h.lastReceive : double.PositiveInfinity;
                hs.sampleRate = h.rate;
                hs.arm = arm != null ? arm.binding.Id : null;
                hs.channel = h.channel.State;
                hs.clutched = clutchAll || h.clutchToggled;
                hs.closure = h.closure;
                hs.jaw = arm != null ? arm.jaw : 0;
                hs.grasping = h.jaw.Grasping;
                hs.jawWaitingForMatch = h.jaw.WaitingForMatch;
                hs.gestures = h.gestures.Current;
                hs.positionErrorMm = h.lastIkValid ? h.lastIk.positionError * 1000.0 : 0;
                hs.rotationErrorDeg = h.lastIkValid ? h.lastIk.rotationError * MathUtil.Rad2Deg : 0;
                hs.atLimit = h.lastIkValid && h.lastIk.limited;
                hs.driftDegPerSecond = h.drift.BiasRate * MathUtil.Rad2Deg;
                hs.rejectedSamples = h.rejected;
                hs.usedFingertips = h.shape.usedFingertips;
                hs.calibratedOpen = h.calibration.calibratedOpen;
                hs.calibratedPinch = h.calibration.calibratedPinch;
            }
        }
    }
}
