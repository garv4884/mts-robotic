using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace GloveTeleop.Tests
{
    sealed class Rig
    {
        public const double Dt = 0.01;
        public readonly TeleopSettings settings;
        public readonly TeleopEngine engine;
        public readonly FakeArm psm1;
        public readonly FakeArm psm2;
        public readonly FakeArm psm3;
        public readonly FakeArm ecm;
        public readonly TeleopCommands cmd = new TeleopCommands();
        public double now;

        public Rig(int instruments = 2, bool withCamera = false, TrackingMode mode = TrackingMode.CoilPro, double maxVelocity = 1e6)
        {
            settings = new TeleopSettings
            {
                trackingMode = mode,
                coilPro = TrackingProfile.PassThrough(),
                glovesOnly = TrackingProfile.PassThrough(),
                hybrid = TrackingProfile.PassThrough(),
                motionScalePresets = new[] { 1.0 },
            };
            engine = new TeleopEngine(settings);
            engine.SetCalibration(HandSide.Left, HandShapeCalibration.CreateNeutral());
            engine.SetCalibration(HandSide.Right, HandShapeCalibration.CreateNeutral());
            engine.SetView(new FixedViewSource(Quat.Identity));

            psm1 = new FakeArm("psm1", ArmKind.Instrument, Chains.Psm(maxVelocity), new RigidPose(new Vec3(0.2, 0, 0), Quat.Identity), true);
            psm2 = new FakeArm("psm2", ArmKind.Instrument, Chains.Psm(maxVelocity), new RigidPose(new Vec3(-0.2, 0, 0), Quat.Identity), true);
            var list = new List<IArmBinding> { psm1, psm2 };
            if (instruments >= 3)
            {
                psm3 = new FakeArm("psm3", ArmKind.Instrument, Chains.Psm(maxVelocity), new RigidPose(new Vec3(0, 0, 0.2), Quat.Identity), true);
                list.Add(psm3);
            }
            if (withCamera)
            {
                ecm = new FakeArm("ecm", ArmKind.Camera, Chains.Ecm(maxVelocity), new RigidPose(new Vec3(0, 0.3, 0), Quat.Identity), false);
                list.Add(ecm);
            }
            engine.SetArms(list);
        }

        public void Push(HandSide side, HandSample s)
        {
            s.timestamp = now;
            engine.PushSample(side, s, now);
        }

        public void Step(Action<TeleopCommands> configure = null)
        {
            cmd.Clear();
            if (configure != null) configure(cmd);
            engine.Step(now, Dt, cmd);
            now += Dt;
        }

        public void Run(int frames, Func<int, HandSample> right = null, Func<int, HandSample> left = null, Action<TeleopCommands> configure = null)
        {
            for (int i = 0; i < frames; i++)
            {
                if (right != null) Push(HandSide.Right, right(i));
                if (left != null) Push(HandSide.Left, left(i));
                Step(configure);
            }
        }

        public static HandSample OpenAt(double x, double y = 0, double z = 0) => Hands.Open(new Vec3(x, y, z), Quat.Identity);
    }

    [TestFixture]
    public class TeleopEngineTests
    {
        const double IkTol = 2e-5;
        const int R = (int)HandSide.Right;
        const int L = (int)HandSide.Left;

        [Test]
        public void Right_hand_drives_psm1_one_to_one_and_left_hand_drives_psm2()
        {
            var rig = new Rig();
            rig.Run(1, i => Hands.Open(), i => Hands.Open());
            Vec3 ee1 = rig.psm1.Ee.position;
            Vec3 ee2 = rig.psm2.Ee.position;

            rig.Run(20, i => Rig.OpenAt(0.0005 * (i + 1)), i => Rig.OpenAt(0, 0.0005 * (i + 1)));
            Assert.IsTrue(Approx.Near(rig.psm1.Ee.position, ee1 + new Vec3(0.01, 0, 0), IkTol), rig.psm1.Ee.position.ToString());
            Assert.IsTrue(Approx.Near(rig.psm2.Ee.position, ee2 + new Vec3(0, 0.01, 0), IkTol), rig.psm2.Ee.position.ToString());
            Assert.That(rig.engine.Status.right.arm, Is.EqualTo("psm1"));
            Assert.That(rig.engine.Status.left.arm, Is.EqualTo("psm2"));
            Assert.That(rig.engine.Status.right.channel, Is.EqualTo(ChannelState.Following));
            Assert.That(rig.engine.Status.right.positionErrorMm, Is.LessThan(0.01));
        }

        [Test]
        public void Orientation_follows_the_hand()
        {
            var rig = new Rig();
            rig.Run(1, i => Hands.Open());
            RigidPose ee0 = rig.psm1.Ee;
            rig.Run(20, i => Hands.Open(Vec3.Zero, Quat.AngleAxis(0.01 * (i + 1), Vec3.Up)));
            Assert.IsTrue(Approx.Near(rig.psm1.Ee.position, ee0.position, IkTol));
            Assert.That(Quat.Angle(rig.psm1.Ee.rotation, Quat.AngleAxis(0.2, Vec3.Up) * ee0.rotation), Is.LessThan(1e-3));
        }

        [Test]
        public void Clutch_freezes_the_tool_and_release_reanchors_without_a_jump()
        {
            var rig = new Rig();
            rig.Run(1, i => Hands.Open());
            Vec3 ee0 = rig.psm1.Ee.position;

            rig.Run(10, i => Rig.OpenAt(0.005 * (i + 1)), null, c => c.clutchHeld = true);
            Assert.IsTrue(Approx.Near(rig.psm1.Ee.position, ee0, 1e-12));
            Assert.IsTrue(rig.engine.Status.right.clutched);

            rig.Run(1, i => Rig.OpenAt(0.05));
            Assert.IsTrue(Approx.Near(rig.psm1.Ee.position, ee0, 1e-12));

            rig.Run(10, i => Rig.OpenAt(0.05 + 0.001 * (i + 1)));
            Assert.IsTrue(Approx.Near(rig.psm1.Ee.position, ee0 + new Vec3(0.01, 0, 0), IkTol));
        }

        [Test]
        public void Per_hand_clutch_toggle_only_affects_that_hand()
        {
            var rig = new Rig();
            rig.Run(1, i => Hands.Open(), i => Hands.Open());
            Vec3 ee1 = rig.psm1.Ee.position;
            Vec3 ee2 = rig.psm2.Ee.position;
            rig.Run(1, i => Hands.Open(), i => Hands.Open(), c => c.clutchToggle[R] = true);
            rig.Run(10, i => Rig.OpenAt(0.001 * (i + 1)), i => Rig.OpenAt(0.001 * (i + 1)));
            Assert.IsTrue(Approx.Near(rig.psm1.Ee.position, ee1, 1e-12));
            Assert.IsTrue(Approx.Near(rig.psm2.Ee.position, ee2 + new Vec3(0.01, 0, 0), IkTol));
            Assert.IsTrue(rig.engine.Status.right.clutched);
            Assert.IsFalse(rig.engine.Status.left.clutched);
        }

        [Test]
        public void Motion_scale_scales_hand_motion()
        {
            var rig = new Rig();
            rig.settings.motionScalePresets = new[] { 1.0 / 3.0 };
            rig.Run(1, i => Hands.Open());
            Vec3 ee0 = rig.psm1.Ee.position;
            rig.Run(30, i => Rig.OpenAt(0.001 * (i + 1)));
            Assert.IsTrue(Approx.Near(rig.psm1.Ee.position, ee0 + new Vec3(0.01, 0, 0), IkTol));
            Assert.That(rig.engine.Status.motionScale, Is.EqualTo(1.0 / 3.0).Within(1e-12));
        }

        [Test]
        public void Changing_the_scale_preset_reanchors_instead_of_jumping()
        {
            var rig = new Rig();
            rig.settings.motionScalePresets = new[] { 1.0, 0.25 };
            rig.Run(1, i => Hands.Open());
            rig.Run(10, i => Rig.OpenAt(0.001 * (i + 1)));
            Vec3 moved = rig.psm1.Ee.position;
            rig.Run(1, i => Rig.OpenAt(0.01), null, c => c.cycleMotionScale = true);
            Assert.IsTrue(Approx.Near(rig.psm1.Ee.position, moved, 1e-12));
            rig.Run(4, i => Rig.OpenAt(0.01 + 0.01 * (i + 1)));
            Assert.IsTrue(Approx.Near(rig.psm1.Ee.position, moved + new Vec3(0.01, 0, 0), IkTol));
        }

        [Test]
        public void Hand_axes_follow_the_camera_view()
        {
            var rig = new Rig();
            rig.engine.SetView(new FixedViewSource(Quat.AngleAxis(Math.PI / 2, Vec3.Up)));
            rig.Run(1, i => Hands.Open());
            Vec3 ee0 = rig.psm1.Ee.position;
            rig.Run(10, i => Rig.OpenAt(0.001 * (i + 1)));
            Assert.IsTrue(Approx.Near(rig.psm1.Ee.position, ee0 + new Vec3(0, 0, -0.01), IkTol), rig.psm1.Ee.position.ToString());
        }

        [Test]
        public void Calibrating_open_sets_the_operator_facing_from_both_hands()
        {
            var rig = new Rig();
            Quat turned = Quat.AngleAxis(Math.PI / 2, Vec3.Up);
            Vec3 leftPos = turned * new Vec3(-0.2, 1, 0.3);
            Vec3 rightPos = turned * new Vec3(0.2, 1, 0.3);
            rig.Push(HandSide.Left, Hands.Open(leftPos, turned));
            rig.Push(HandSide.Right, Hands.Open(rightPos, turned));
            rig.Step(c => c.calibrateOpen = true);
            Assert.That(OperatorFrame.YawDegrees(rig.engine.OperatorRotation), Is.EqualTo(90).Within(1e-6));
            Assert.That(rig.engine.Status.operatorYawDegrees, Is.EqualTo(90).Within(1e-6));
            Assert.IsTrue(rig.engine.Status.right.calibratedOpen);
            Assert.IsTrue(rig.engine.Status.left.calibratedOpen);

            Vec3 ee0 = rig.psm1.Ee.position;
            rig.Run(10, i => Hands.Open(rightPos + new Vec3(0, 0, -0.001 * (i + 1)), turned), i => Hands.Open(leftPos, turned));
            Assert.IsTrue(Approx.Near(rig.psm1.Ee.position, ee0 + new Vec3(0.01, 0, 0), IkTol), rig.psm1.Ee.position.ToString());
        }

        [Test]
        public void Cycling_the_right_hand_moves_it_to_the_free_arm_and_releases_the_old_one()
        {
            var rig = new Rig(3);
            rig.Run(1, i => Hands.Open());
            Assert.IsTrue(rig.psm1.Controlled);
            Assert.IsFalse(rig.psm3.Controlled);

            rig.Run(1, i => Hands.Open(), null, c => c.cycleArm[R] = true);
            Assert.That(rig.engine.Assignment.Right, Is.EqualTo("psm3"));
            Assert.That(rig.engine.Assignment.Left, Is.EqualTo("psm2"));
            Assert.IsFalse(rig.psm1.Controlled);
            Assert.IsTrue(rig.psm3.Controlled);

            Vec3 p1 = rig.psm1.Ee.position;
            Vec3 p3 = rig.psm3.Ee.position;
            rig.Run(10, i => Rig.OpenAt(0.001 * (i + 1)));
            Assert.IsTrue(Approx.Near(rig.psm1.Ee.position, p1, 1e-12));
            Assert.IsTrue(Approx.Near(rig.psm3.Ee.position, p3 + new Vec3(0.01, 0, 0), IkTol));
            Assert.That(rig.engine.Status.instruments.Count, Is.EqualTo(3));
        }

        [Test]
        public void Swap_and_direct_assignment_work_from_commands()
        {
            var rig = new Rig(3);
            rig.Run(1, i => Hands.Open());
            rig.Run(1, i => Hands.Open(), null, c => c.swapArms = true);
            Assert.That(rig.engine.Assignment.Left, Is.EqualTo("psm1"));
            Assert.That(rig.engine.Assignment.Right, Is.EqualTo("psm2"));

            rig.Run(1, i => Hands.Open(), null, c => c.assignArm[R] = "psm3");
            Assert.That(rig.engine.Assignment.Right, Is.EqualTo("psm3"));
            Assert.That(rig.engine.Assignment.Left, Is.EqualTo("psm1"));

            rig.Run(1, i => Hands.Open(), null, c => c.assignArm[L] = "PSM3");
            Assert.That(rig.engine.Assignment.Left, Is.EqualTo("psm3"));
            Assert.That(rig.engine.Assignment.Right, Is.EqualTo("psm1"));
            Assert.IsTrue(rig.psm1.Controlled);
            Assert.IsTrue(rig.psm3.Controlled);
            Assert.IsFalse(rig.psm2.Controlled);
        }

        [Test]
        public void Closing_the_hand_closes_the_jaw_and_opening_opens_it()
        {
            var rig = new Rig();
            JawSettings jaw = rig.settings.jaw;
            rig.Run(5, i => Hands.Open());
            Assert.That(rig.psm1.jaw, Is.EqualTo(jaw.openValue).Within(1e-9));

            rig.Run(80, i => Hands.Fist());
            Assert.That(rig.psm1.jaw, Is.EqualTo(jaw.graspValue).Within(1e-9));
            Assert.IsTrue(rig.engine.Status.right.grasping);
            Assert.That(rig.engine.Status.right.closure, Is.GreaterThan(0.9));

            rig.Run(80, i => Hands.Open());
            Assert.That(rig.psm1.jaw, Is.EqualTo(jaw.openValue).Within(1e-9));
            Assert.IsFalse(rig.engine.Status.right.grasping);
        }

        [Test]
        public void Pinch_also_closes_the_jaw()
        {
            var rig = new Rig();
            rig.Run(5, i => Hands.Open());
            rig.Run(80, i => Hands.Pinch());
            Assert.That(rig.psm1.jaw, Is.EqualTo(rig.settings.jaw.graspValue).Within(1e-9));
        }

        [Test]
        public void Switching_to_an_open_arm_while_grasping_waits_for_the_hand_to_open()
        {
            var rig = new Rig(3);
            JawSettings jaw = rig.settings.jaw;
            rig.Run(5, i => Hands.Open());
            rig.Run(80, i => Hands.Fist());
            Assert.That(rig.psm1.jaw, Is.EqualTo(jaw.graspValue).Within(1e-9));

            rig.Run(1, i => Hands.Fist(), null, c => c.cycleArm[R] = true);
            rig.Run(40, i => Hands.Fist());
            Assert.That(rig.psm3.jaw, Is.EqualTo(jaw.openValue).Within(1e-9));
            Assert.That(rig.psm1.jaw, Is.EqualTo(jaw.graspValue).Within(1e-9));
            Assert.IsTrue(rig.engine.Status.right.jawWaitingForMatch);

            rig.Run(80, i => Hands.Open());
            Assert.That(rig.psm3.jaw, Is.EqualTo(jaw.openValue).Within(1e-9));
            Assert.IsFalse(rig.engine.Status.right.jawWaitingForMatch);

            rig.Run(80, i => Hands.Fist());
            Assert.That(rig.psm3.jaw, Is.EqualTo(jaw.graspValue).Within(1e-9));
        }

        [Test]
        public void Clutch_holds_the_jaw()
        {
            var rig = new Rig();
            rig.Run(5, i => Hands.Open());
            rig.Run(80, i => Hands.Fist(), null, c => c.clutchHeld = true);
            Assert.That(rig.psm1.jaw, Is.EqualTo(rig.settings.jaw.openValue).Within(1e-9));
        }

        [Test]
        public void Tracking_loss_holds_the_tool_and_a_return_does_not_jump()
        {
            var rig = new Rig();
            rig.Run(1, i => Hands.Open());
            rig.Run(10, i => Rig.OpenAt(0.001 * (i + 1)));
            Vec3 moved = rig.psm1.Ee.position;

            rig.Run(40);
            Assert.IsFalse(rig.engine.Status.right.tracked);
            Assert.That(rig.engine.Status.right.channel, Is.EqualTo(ChannelState.Holding));
            Assert.IsTrue(Approx.Near(rig.psm1.Ee.position, moved, 1e-12));

            rig.Run(1, i => Rig.OpenAt(0.11));
            Assert.IsTrue(Approx.Near(rig.psm1.Ee.position, moved, 1e-12));
            Assert.IsTrue(rig.engine.Status.right.tracked);

            rig.Run(10, i => Rig.OpenAt(0.11 + 0.001 * (i + 1)));
            Assert.IsTrue(Approx.Near(rig.psm1.Ee.position, moved + new Vec3(0.01, 0, 0), IkTol));
        }

        [Test]
        public void A_single_glitch_sample_is_ignored()
        {
            var rig = new Rig();
            rig.Run(1, i => Hands.Open());
            Vec3 ee0 = rig.psm1.Ee.position;
            rig.Run(5, i => Rig.OpenAt(0.001 * (i + 1)));
            Vec3 before = rig.psm1.Ee.position;

            rig.Run(1, i => Rig.OpenAt(5.0));
            Assert.IsTrue(Approx.Near(rig.psm1.Ee.position, before, 1e-12));
            Assert.That(rig.engine.Status.right.rejectedSamples, Is.EqualTo(1));

            rig.Run(1, i => Rig.OpenAt(0.006));
            Assert.IsTrue(Approx.Near(rig.psm1.Ee.position, ee0 + new Vec3(0.006, 0, 0), IkTol));
        }

        [Test]
        public void Teleop_off_hands_the_arms_back_and_on_resumes_without_a_jump()
        {
            var rig = new Rig();
            rig.Run(1, i => Hands.Open());
            Assert.IsTrue(rig.psm1.Controlled && rig.psm2.Controlled);

            rig.Run(1, i => Hands.Open(), null, c => c.toggleEnabled = true);
            Assert.IsFalse(rig.engine.Status.enabled);
            Assert.IsFalse(rig.psm1.Controlled);
            Assert.IsFalse(rig.psm2.Controlled);
            Assert.That(rig.psm1.endCalls, Is.EqualTo(1));

            Vec3 p = rig.psm1.Ee.position;
            rig.Run(5, i => Rig.OpenAt(0.01 * (i + 1)));
            Assert.IsTrue(Approx.Near(rig.psm1.Ee.position, p, 1e-12));

            rig.Run(1, i => Rig.OpenAt(0.05), null, c => c.toggleEnabled = true);
            Assert.IsTrue(rig.psm1.Controlled);
            Assert.IsTrue(Approx.Near(rig.psm1.Ee.position, p, 1e-12));

            rig.Run(5, i => Rig.OpenAt(0.05 + 0.001 * (i + 1)));
            Assert.IsTrue(Approx.Near(rig.psm1.Ee.position, p + new Vec3(0.005, 0, 0), IkTol));
        }

        [Test]
        public void Gloves_only_mode_moves_the_tool_from_virtual_input_without_a_glove()
        {
            var rig = new Rig(2, false, TrackingMode.GlovesOnly);
            rig.Run(1);
            Assert.That(rig.engine.Status.translation, Is.EqualTo(TranslationSource.VirtualInput));
            Vec3 ee0 = rig.psm1.Ee.position;
            rig.Run(10, null, null, c => c.virtualDelta[R] = new Vec3(0.001, 0, 0));
            Assert.IsTrue(Approx.Near(rig.psm1.Ee.position, ee0 + new Vec3(0.01, 0, 0), IkTol), rig.psm1.Ee.position.ToString());
        }

        [Test]
        public void Gloves_only_mode_takes_orientation_from_the_glove_and_ignores_its_position()
        {
            var rig = new Rig(2, false, TrackingMode.GlovesOnly);
            var far = new Vec3(3, 3, 3);
            rig.Run(1, i => Hands.Open(far, Quat.Identity));
            RigidPose ee0 = rig.psm1.Ee;
            rig.Run(20, i => Hands.Open(far + new Vec3(0.5 * (i + 1), 0, 0), Quat.AngleAxis(0.01 * (i + 1), Vec3.Up)));
            Assert.IsTrue(Approx.Near(rig.psm1.Ee.position, ee0.position, IkTol));
            Assert.That(Quat.Angle(rig.psm1.Ee.rotation, Quat.AngleAxis(0.2, Vec3.Up) * ee0.rotation), Is.LessThan(1e-3));
            Assert.That(rig.engine.Status.right.rejectedSamples, Is.EqualTo(0));
        }

        [Test]
        public void Switching_tracking_mode_reanchors()
        {
            var rig = new Rig();
            rig.Run(1, i => Hands.Open());
            rig.Run(10, i => Rig.OpenAt(0.001 * (i + 1)));
            Vec3 moved = rig.psm1.Ee.position;
            rig.Run(1, i => Rig.OpenAt(0.01), null, c => c.toggleTrackingMode = true);
            Assert.That(rig.engine.Status.mode, Is.EqualTo(TrackingMode.GlovesOnly));
            rig.Run(5, i => Rig.OpenAt(0.5));
            Assert.IsTrue(Approx.Near(rig.psm1.Ee.position, moved, 1e-12));
        }

        [Test]
        public void Homing_moves_instruments_to_the_home_pose_and_control_resumes()
        {
            var rig = new Rig();
            rig.Run(1, i => Hands.Open());
            rig.Run(10, i => Rig.OpenAt(0.002 * (i + 1)));
            rig.Run(1, i => Rig.OpenAt(0.02), null, c => c.home = true);
            rig.Run(1, i => Rig.OpenAt(0.02));
            Assert.IsFalse(rig.engine.Status.homing);
            double[] home = rig.settings.homeInstrumentJoints;
            foreach (string id in new[] { "psm1", "psm2" })
            {
                double[] q = rig.engine.JointValues(id);
                for (int i = 0; i < q.Length; i++) Assert.That(q[i], Is.EqualTo(home[i]).Within(1e-9), id + " joint " + i);
            }

            Vec3 homed = rig.psm1.Ee.position;
            rig.Run(10, i => Rig.OpenAt(0.02 + 0.001 * (i + 1)));
            Assert.IsTrue(Approx.Near(rig.psm1.Ee.position, homed + new Vec3(0.01, 0, 0), IkTol));
        }

        [Test]
        public void Camera_mode_drives_the_ecm_and_drags_the_world()
        {
            var rig = new Rig(2, true);
            rig.Run(1, i => Hands.Open());
            Vec3 cam0 = rig.ecm.Ee.position;
            Vec3 tool0 = rig.psm1.Ee.position;

            rig.Run(1, i => Hands.Open(), null, c => c.cameraHeld = true);
            Assert.IsTrue(rig.ecm.Controlled);
            Assert.IsTrue(rig.engine.Status.cameraMode);

            rig.Run(10, i => Rig.OpenAt(0.001 * (i + 1)), null, c => c.cameraHeld = true);
            Assert.IsTrue(Approx.Near(rig.ecm.Ee.position, cam0 + new Vec3(-0.005, 0, 0), IkTol), rig.ecm.Ee.position.ToString());
            Assert.IsTrue(Approx.Near(rig.psm1.Ee.position, tool0, 1e-12));

            rig.Run(1, i => Rig.OpenAt(0.01));
            Assert.IsFalse(rig.ecm.Controlled);
            Assert.IsFalse(rig.engine.Status.cameraMode);
            Assert.IsTrue(Approx.Near(rig.psm1.Ee.position, tool0, 1e-12));

            rig.Run(5, i => Rig.OpenAt(0.01 + 0.001 * (i + 1)));
            Assert.IsTrue(Approx.Near(rig.psm1.Ee.position, tool0 + new Vec3(0.005, 0, 0), IkTol));
        }

        [Test]
        public void Joint_rate_limit_smooths_a_step_and_still_arrives()
        {
            var rig = new Rig(2, false, TrackingMode.CoilPro, 0.05);
            rig.Run(1, i => Hands.Open());
            Vec3 ee0 = rig.psm1.Ee.position;
            rig.Run(1, i => Rig.OpenAt(0.01));
            Assert.That((rig.psm1.Ee.position - ee0).Magnitude, Is.LessThan(0.005));
            rig.Run(300, i => Rig.OpenAt(0.01));
            Assert.IsTrue(Approx.Near(rig.psm1.Ee.position, ee0 + new Vec3(0.01, 0, 0), IkTol), rig.psm1.Ee.position.ToString());
        }

        [Test]
        public void Status_reports_stream_health()
        {
            var rig = new Rig();
            rig.Run(50, i => Hands.Open());
            TeleopStatus st = rig.engine.Status;
            Assert.IsTrue(st.right.hasData);
            Assert.IsTrue(st.right.tracked);
            Assert.That(st.right.sampleRate, Is.EqualTo(100).Within(15));
            Assert.IsFalse(st.left.hasData);
            Assert.IsFalse(st.left.tracked);
            Assert.That(st.left.channel, Is.EqualTo(ChannelState.Holding));
            Assert.That(st.instruments, Is.EquivalentTo(new[] { "psm1", "psm2" }));
            Assert.IsNull(st.cameraArm);
        }

        [Test]
        public void Dead_arm_is_skipped_and_no_arms_is_harmless()
        {
            var rig = new Rig(3);
            rig.psm3.alive = false;
            rig.engine.SetArms(new List<IArmBinding> { rig.psm1, rig.psm2, rig.psm3 });
            rig.Run(2, i => Hands.Open());
            Assert.That(rig.engine.Status.instruments.Count, Is.EqualTo(2));

            var empty = new TeleopEngine(new TeleopSettings());
            empty.SetArms(new List<IArmBinding>());
            empty.PushSample(HandSide.Right, Hands.Open(), 0);
            empty.Step(0, 0.01, new TeleopCommands());
            Assert.IsNull(empty.Status.right.arm);
        }

        [Test]
        public void Scale_labels_read_like_the_console()
        {
            Assert.That(TeleopSettings.ScaleLabel(1.0 / 3.0), Is.EqualTo("3:1"));
            Assert.That(TeleopSettings.ScaleLabel(0.5), Is.EqualTo("2:1"));
            Assert.That(TeleopSettings.ScaleLabel(1.0), Is.EqualTo("1:1"));
        }

        [Test]
        public void Hybrid_mode_uses_glove_xy_and_keyboard_depth_z()
        {
            var rig = new Rig(2, false, TrackingMode.Hybrid);
            rig.settings.hybrid.translation = TranslationSource.Hybrid;
            rig.Run(1, i => Hands.Open(new Vec3(0, 0, 0), Quat.Identity));
            Assert.That(rig.engine.Status.mode, Is.EqualTo(TrackingMode.Hybrid));
            Assert.That(rig.engine.Status.translation, Is.EqualTo(TranslationSource.Hybrid));

            Vec3 ee0 = rig.psm1.Ee.position;
            // Move glove sideways (+0.01 X), but with large Z noise (+0.50 Z)
            // In Hybrid mode, glove Z is ignored!
            rig.Run(20, i => Hands.Open(new Vec3(0.0005 * (i + 1), 0, 0.50), Quat.Identity));

            // Tool should move +0.01 in X, but NOT +0.50 in Z!
            Assert.That(rig.psm1.Ee.position.x, Is.EqualTo(ee0.x + 0.01).Within(IkTol));
            Assert.That(Math.Abs(rig.psm1.Ee.position.z - ee0.z), Is.LessThan(0.005));

            // Now provide depth via keyboard virtual delta
            Vec3 eeBeforeKey = rig.psm1.Ee.position;
            rig.Run(20, i => Hands.Open(new Vec3(0.01, 0, 0.50), Quat.Identity), null, c => c.virtualDelta[R] = new Vec3(0, 0, 0.0005));
            Assert.That(rig.psm1.Ee.position.z, Is.EqualTo(eeBeforeKey.z + 0.01).Within(IkTol));
        }

        [Test]
        public void Toggle_tracking_mode_cycles_hybrid_coilpro_glovesonly()
        {
            var rig = new Rig(2, false, TrackingMode.Hybrid);
            Assert.That(rig.engine.Status.mode, Is.EqualTo(TrackingMode.Hybrid));

            // Hybrid -> CoilPro
            rig.Run(1, null, null, c => c.toggleTrackingMode = true);
            Assert.That(rig.engine.Status.mode, Is.EqualTo(TrackingMode.CoilPro));

            // CoilPro -> GlovesOnly
            rig.Run(1, null, null, c => c.toggleTrackingMode = true);
            Assert.That(rig.engine.Status.mode, Is.EqualTo(TrackingMode.GlovesOnly));

            // GlovesOnly -> Hybrid
            rig.Run(1, null, null, c => c.toggleTrackingMode = true);
            Assert.That(rig.engine.Status.mode, Is.EqualTo(TrackingMode.Hybrid));
        }
    }
}
