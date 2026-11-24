using System.Collections.Generic;
using NUnit.Framework;

namespace GloveTeleop.Tests
{
    [TestFixture]
    public class GestureTests
    {
        static HandShape Shape(double indexPinch = 0, double grip = 0, double thumbCurl = 0, double indexCurl = 0, double otherCurl = 0, double littlePinch = 0)
        {
            var s = new HandShape { valid = true, grip = grip };
            s.pinch[0] = indexPinch;
            s.pinch[3] = littlePinch;
            s.curl[0] = thumbCurl;
            s.curl[1] = indexCurl;
            s.curl[2] = s.curl[3] = s.curl[4] = otherCurl;
            return s;
        }

        [Test]
        public void Pinch_has_hysteresis()
        {
            var r = new GestureRecognizer();
            var s = new GestureSettings();
            Assert.IsFalse(r.Update(Shape(indexPinch: 0.7), 0.01, s).HasFlag(HandGesture.Pinch));
            Assert.IsTrue(r.Update(Shape(indexPinch: 0.9), 0.01, s).HasFlag(HandGesture.Pinch));
            Assert.IsTrue(r.Update(Shape(indexPinch: 0.7), 0.01, s).HasFlag(HandGesture.Pinch));
            Assert.IsFalse(r.Update(Shape(indexPinch: 0.6), 0.01, s).HasFlag(HandGesture.Pinch));
        }

        [Test]
        public void Open_grip_and_point_are_recognised()
        {
            var r = new GestureRecognizer();
            var s = new GestureSettings();
            Assert.IsTrue(r.Update(Shape(), 0.01, s).HasFlag(HandGesture.Open));
            Assert.IsTrue(r.Update(Shape(grip: 0.9, thumbCurl: 1, indexCurl: 1, otherCurl: 1), 0.01, s).HasFlag(HandGesture.Grip));
            HandGesture g = r.Update(Shape(indexCurl: 0.1, otherCurl: 0.9, thumbCurl: 0.5), 0.01, s);
            Assert.IsTrue(g.HasFlag(HandGesture.Point));
            Assert.IsFalse(g.HasFlag(HandGesture.Open));
        }

        [Test]
        public void Thumb_little_needs_the_index_apart()
        {
            var r = new GestureRecognizer();
            var s = new GestureSettings();
            Assert.IsFalse(r.Update(Shape(indexPinch: 0.9, littlePinch: 0.9), 0.01, s).HasFlag(HandGesture.ThumbLittle));
            Assert.IsTrue(r.Update(Shape(indexPinch: 0.1, littlePinch: 0.9), 0.01, s).HasFlag(HandGesture.ThumbLittle));
        }

        [Test]
        public void Held_time_accumulates_and_a_binding_fires_once_per_hold()
        {
            var r = new GestureRecognizer();
            var s = new GestureSettings();
            var trigger = new GestureActionTrigger();
            var bindings = new List<GestureBinding> { new GestureBinding(HandGesture.Pinch, TeleopAction.CycleArm, 0.5) };
            var fired = new List<TeleopAction>();

            for (int i = 0; i < 40; i++)
            {
                r.Update(Shape(indexPinch: 0.95), 0.02, s);
                trigger.Update(HandSide.Right, r, bindings, fired);
            }
            Assert.That(r.HeldSeconds(HandGesture.Pinch), Is.EqualTo(0.8).Within(1e-9));
            Assert.That(fired.Count, Is.EqualTo(1));
            Assert.That(fired[0], Is.EqualTo(TeleopAction.CycleArm));

            r.Update(Shape(indexPinch: 0.0), 0.02, s);
            trigger.Update(HandSide.Right, r, bindings, fired);
            Assert.That(r.HeldSeconds(HandGesture.Pinch), Is.EqualTo(0));
            for (int i = 0; i < 40; i++)
            {
                r.Update(Shape(indexPinch: 0.95), 0.02, s);
                trigger.Update(HandSide.Right, r, bindings, fired);
            }
            Assert.That(fired.Count, Is.EqualTo(2));
        }

        [Test]
        public void Binding_can_be_limited_to_one_hand()
        {
            var r = new GestureRecognizer();
            var s = new GestureSettings();
            var trigger = new GestureActionTrigger();
            var bindings = new List<GestureBinding> { new GestureBinding(HandGesture.Pinch, TeleopAction.ToggleClutch, 0.0) { leftHand = false } };
            var fired = new List<TeleopAction>();
            r.Update(Shape(indexPinch: 0.95), 0.02, s);
            trigger.Update(HandSide.Left, r, bindings, fired);
            Assert.That(fired.Count, Is.EqualTo(0));
            trigger.Update(HandSide.Right, r, bindings, fired);
            Assert.That(fired.Count, Is.EqualTo(1));
        }

        [Test]
        public void Invalid_shape_clears_everything()
        {
            var r = new GestureRecognizer();
            var s = new GestureSettings();
            r.Update(Shape(indexPinch: 0.95), 0.5, s);
            Assert.That(r.Update(new HandShape { valid = false }, 0.01, s), Is.EqualTo(HandGesture.None));
            Assert.That(r.HeldSeconds(HandGesture.Pinch), Is.EqualTo(0));
        }
    }

    [TestFixture]
    public class JawMapperTests
    {
        [Test]
        public void Open_hand_opens_and_closed_hand_grasps()
        {
            var m = new JawCommandMapper();
            var s = new JawSettings();
            double v = 0;
            for (int i = 0; i < 20; i++) v = m.Update(0, true, 0.1, s);
            Assert.That(v, Is.EqualTo(s.openValue).Within(1e-12));
            Assert.IsFalse(m.Grasping);

            for (int i = 0; i < 20; i++) v = m.Update(1, true, 0.1, s);
            Assert.That(v, Is.EqualTo(s.graspValue).Within(1e-12));
            Assert.IsTrue(m.Grasping);
            Assert.IsTrue(m.HandGrasping);
        }

        [Test]
        public void Jaw_is_proportional_before_contact()
        {
            var m = new JawCommandMapper();
            var s = new JawSettings();
            double v = 0;
            for (int i = 0; i < 20; i++) v = m.Update(0.4, true, 0.1, s);
            double expected = MathUtil.Lerp(s.openValue, s.contactValue + s.preContactMargin, 0.5);
            Assert.That(v, Is.EqualTo(expected).Within(1e-12));
            Assert.IsFalse(m.Grasping);
        }

        [Test]
        public void Jaw_rate_is_limited()
        {
            var m = new JawCommandMapper();
            var s = new JawSettings();
            m.Update(0, true, 0.1, s);
            double v = m.Update(1, true, 0.01, s);
            Assert.That(v, Is.EqualTo(s.openValue - s.maxRate * 0.01).Within(1e-12));
        }

        [Test]
        public void Taking_over_a_grasping_arm_with_an_open_hand_waits_for_the_hand_to_close()
        {
            var m = new JawCommandMapper();
            var s = new JawSettings();
            m.TakeOver(s.graspValue, s);
            Assert.IsTrue(m.Grasping);
            for (int i = 0; i < 10; i++) Assert.That(m.Update(0, true, 0.1, s), Is.EqualTo(s.graspValue));
            Assert.IsTrue(m.WaitingForMatch);

            for (int i = 0; i < 5; i++) Assert.That(m.Update(1, true, 0.1, s), Is.EqualTo(s.graspValue));
            Assert.IsFalse(m.WaitingForMatch);

            double v = 0;
            for (int i = 0; i < 20; i++) v = m.Update(0, true, 0.1, s);
            Assert.That(v, Is.EqualTo(s.openValue).Within(1e-12));
        }

        [Test]
        public void Taking_over_an_open_arm_with_a_closed_hand_waits_for_the_hand_to_open()
        {
            var m = new JawCommandMapper();
            var s = new JawSettings();
            m.TakeOver(s.openValue, s);
            for (int i = 0; i < 10; i++) Assert.That(m.Update(1, true, 0.1, s), Is.EqualTo(s.openValue));
            for (int i = 0; i < 5; i++) Assert.That(m.Update(0, true, 0.1, s), Is.EqualTo(s.openValue));
            double v = 0;
            for (int i = 0; i < 20; i++) v = m.Update(1, true, 0.1, s);
            Assert.That(v, Is.EqualTo(s.graspValue).Within(1e-12));
        }

        [Test]
        public void Clutch_holds_the_jaw_and_resumes_only_when_the_hand_matches()
        {
            var m = new JawCommandMapper();
            var s = new JawSettings();
            for (int i = 0; i < 10; i++) m.Update(0, true, 0.1, s);
            for (int i = 0; i < 10; i++) Assert.That(m.Update(1, false, 0.1, s), Is.EqualTo(s.openValue));
            Assert.IsTrue(m.HandGrasping);

            for (int i = 0; i < 5; i++) Assert.That(m.Update(1, true, 0.1, s), Is.EqualTo(s.openValue));
            for (int i = 0; i < 5; i++) Assert.That(m.Update(0, true, 0.1, s), Is.EqualTo(s.openValue));
            double v = 0;
            for (int i = 0; i < 20; i++) v = m.Update(1, true, 0.1, s);
            Assert.That(v, Is.EqualTo(s.graspValue).Within(1e-12));
        }

        [Test]
        public void Closure_hysteresis_prevents_chatter_at_the_threshold()
        {
            var m = new JawCommandMapper();
            var s = new JawSettings();
            m.Update(0, true, 0.1, s);
            for (int i = 0; i < 20; i++) m.Update(0.85, true, 0.1, s);
            Assert.IsTrue(m.HandGrasping);
            for (int i = 0; i < 20; i++) m.Update(0.7, true, 0.1, s);
            Assert.IsTrue(m.HandGrasping);
            Assert.IsTrue(m.Grasping);
            for (int i = 0; i < 20; i++) m.Update(0.6, true, 0.1, s);
            Assert.IsFalse(m.HandGrasping);
            Assert.IsFalse(m.Grasping);
        }
    }
}
