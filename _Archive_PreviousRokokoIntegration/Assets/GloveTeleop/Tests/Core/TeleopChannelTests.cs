using System;
using NUnit.Framework;

namespace GloveTeleop.Tests
{
    [TestFixture]
    public class TeleopChannelTests
    {
        static readonly RigidPose Tool = new RigidPose(new Vec3(0.1, 0.2, 0.3), Quat.AngleAxis(0.3, Vec3.Up));

        static ChannelInput Input(Vec3 hand, Quat handRot, Quat mapping, double scale = 1.0, bool active = true, RigidPose? tool = null)
        {
            return new ChannelInput
            {
                active = active,
                handPosition = hand,
                handRotation = handRot,
                mapping = mapping,
                motionScale = scale,
                toolPose = tool ?? Tool,
            };
        }

        [Test]
        public void First_update_anchors_and_holds_the_tool_still()
        {
            var c = new TeleopChannel();
            RigidPose target;
            Assert.IsTrue(c.Update(Input(new Vec3(5, 5, 5), Quat.AngleAxis(1, Vec3.Right), Quat.Identity), new ChannelSettings(), out target));
            Assert.IsTrue(Approx.Near(target.position, Tool.position, 1e-15));
            Assert.That(Quat.Angle(target.rotation, Tool.rotation), Is.LessThan(1e-12));
            Assert.That(c.State, Is.EqualTo(ChannelState.Following));
            Assert.That(c.AnchorCount, Is.EqualTo(1));
        }

        [Test]
        public void Hand_delta_moves_the_target_through_the_mapping_and_scale()
        {
            var c = new TeleopChannel();
            var s = new ChannelSettings();
            Quat mapping = Quat.AngleAxis(Math.PI / 2, Vec3.Up);
            RigidPose target;
            c.Update(Input(Vec3.Zero, Quat.Identity, mapping, 0.5), s, out target);
            c.Update(Input(new Vec3(0.02, 0, 0), Quat.Identity, mapping, 0.5), s, out target);
            Assert.IsTrue(Approx.Near(target.position, Tool.position + new Vec3(0, 0, -0.01), 1e-12));
            Assert.That(c.AnchorCount, Is.EqualTo(1));
        }

        [Test]
        public void Hand_rotation_turns_the_tool_in_the_mapped_frame()
        {
            var c = new TeleopChannel();
            var s = new ChannelSettings();
            Quat mapping = Quat.AngleAxis(Math.PI / 2, Vec3.Up);
            RigidPose target;
            c.Update(Input(Vec3.Zero, Quat.Identity, mapping), s, out target);
            c.Update(Input(Vec3.Zero, Quat.AngleAxis(0.2, Vec3.Right), mapping), s, out target);
            Quat expected = Quat.AngleAxis(0.2, mapping * Vec3.Right) * Tool.rotation;
            Assert.That(Quat.Angle(target.rotation, expected), Is.LessThan(1e-12));
        }

        [Test]
        public void Orientation_can_be_frozen_and_scaled()
        {
            var c = new TeleopChannel();
            var frozen = new ChannelSettings { followOrientation = false };
            RigidPose target;
            c.Update(Input(Vec3.Zero, Quat.Identity, Quat.Identity), frozen, out target);
            c.Update(Input(Vec3.Zero, Quat.AngleAxis(1, Vec3.Up), Quat.Identity), frozen, out target);
            Assert.That(Quat.Angle(target.rotation, Tool.rotation), Is.LessThan(1e-12));

            var half = new TeleopChannel();
            var scaled = new ChannelSettings { rotationScale = 0.5 };
            half.Update(Input(Vec3.Zero, Quat.Identity, Quat.Identity), scaled, out target);
            half.Update(Input(Vec3.Zero, Quat.AngleAxis(1, Vec3.Up), Quat.Identity), scaled, out target);
            Assert.That(Quat.Angle(target.rotation, Tool.rotation), Is.EqualTo(0.5).Within(1e-12));
        }

        [Test]
        public void Inactive_releases_and_reactivating_reanchors_without_a_jump()
        {
            var c = new TeleopChannel();
            var s = new ChannelSettings();
            RigidPose target;
            c.Update(Input(Vec3.Zero, Quat.Identity, Quat.Identity), s, out target);
            Assert.IsFalse(c.Update(Input(new Vec3(1, 0, 0), Quat.Identity, Quat.Identity, active: false), s, out target));
            Assert.That(c.State, Is.EqualTo(ChannelState.Holding));
            Assert.IsFalse(c.Anchored);

            var moved = new RigidPose(Tool.position + new Vec3(0, 0.05, 0), Tool.rotation);
            Assert.IsTrue(c.Update(Input(new Vec3(1, 0, 0), Quat.Identity, Quat.Identity, tool: moved), s, out target));
            Assert.IsTrue(Approx.Near(target.position, moved.position, 1e-15));
            c.Update(Input(new Vec3(1.01, 0, 0), Quat.Identity, Quat.Identity, tool: moved), s, out target);
            Assert.IsTrue(Approx.Near(target.position, moved.position + new Vec3(0.01, 0, 0), 1e-12));
        }

        [Test]
        public void Scale_or_view_change_reanchors()
        {
            var c = new TeleopChannel();
            var s = new ChannelSettings();
            RigidPose target;
            c.Update(Input(Vec3.Zero, Quat.Identity, Quat.Identity, 1.0), s, out target);
            c.Update(Input(new Vec3(0.5, 0, 0), Quat.Identity, Quat.Identity, 0.25), s, out target);
            Assert.That(c.AnchorCount, Is.EqualTo(2));
            Assert.IsTrue(Approx.Near(target.position, Tool.position, 1e-15));
            c.Update(Input(new Vec3(0.5, 0, 0), Quat.Identity, Quat.AngleAxis(0.5, Vec3.Up), 0.25), s, out target);
            Assert.That(c.AnchorCount, Is.EqualTo(3));
        }

        [Test]
        public void Unreachable_motion_slips_the_anchor()
        {
            var c = new TeleopChannel();
            var s = new ChannelSettings();
            RigidPose target;
            c.Update(Input(Vec3.Zero, Quat.Identity, Quat.Identity), s, out target);
            c.Update(Input(new Vec3(0.05, 0, 0), Quat.Identity, Quat.Identity), s, out target);
            var achieved = new RigidPose(target.position - new Vec3(0.02, 0, 0), target.rotation);
            c.ReportAchieved(target, achieved, s);
            c.Update(Input(new Vec3(0.05, 0, 0), Quat.Identity, Quat.Identity), s, out target);
            Assert.IsTrue(Approx.Near(target.position, achieved.position, 1e-12));

            var tiny = new RigidPose(target.position - new Vec3(0.0001, 0, 0), target.rotation);
            c.ReportAchieved(target, tiny, s);
            RigidPose after;
            c.Update(Input(new Vec3(0.05, 0, 0), Quat.Identity, Quat.Identity), s, out after);
            Assert.IsTrue(Approx.Near(after.position, target.position, 1e-12));
        }

        [Test]
        public void Operator_frame_from_two_hands_and_mapping()
        {
            Quat frame;
            Assert.IsTrue(OperatorFrame.TryFromHandPositions(new Vec3(-0.2, 1, 0), new Vec3(0.2, 1, 0), out frame));
            Assert.That(Quat.Angle(frame, Quat.Identity), Is.LessThan(1e-12));

            Quat turned = Quat.AngleAxis(Math.PI / 2, Vec3.Up);
            Assert.IsTrue(OperatorFrame.TryFromHandPositions(turned * new Vec3(-0.2, 1, 0), turned * new Vec3(0.2, 1, 0), out frame));
            Assert.That(OperatorFrame.YawDegrees(frame), Is.EqualTo(90).Within(1e-9));
            Assert.IsFalse(OperatorFrame.TryFromHandPositions(Vec3.Zero, new Vec3(0.01, 0, 0), out frame));

            Quat mapping = OperatorFrame.Mapping(turned, turned);
            Assert.That(Quat.Angle(mapping, Quat.Identity), Is.LessThan(1e-12));
            Assert.That(OperatorFrame.YawDegrees(OperatorFrame.FromYawDegrees(-35)), Is.EqualTo(-35).Within(1e-9));

            Assert.IsTrue(OperatorFrame.TryFromPointing(new Vec3(1, 0.5, 0), out frame));
            Assert.That(OperatorFrame.YawDegrees(frame), Is.EqualTo(90).Within(1e-9));
        }
    }
}
