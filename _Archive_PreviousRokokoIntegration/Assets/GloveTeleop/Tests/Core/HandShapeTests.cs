using NUnit.Framework;

namespace GloveTeleop.Tests
{
    [TestFixture]
    public class HandShapeTests
    {
        static HandShape Analyze(HandSample s, HandShapeCalibration cal = null, HandShapeSettings settings = null)
        {
            var shape = new HandShape();
            HandShapeAnalyzer.Analyze(s, cal ?? HandShapeCalibration.CreateNeutral(), settings ?? new HandShapeSettings(), shape);
            return shape;
        }

        [Test]
        public void Open_hand_reads_as_open()
        {
            HandShape shape = Analyze(Hands.Open());
            Assert.IsTrue(shape.valid);
            Assert.IsTrue(shape.usedFingertips);
            for (int f = 0; f < 5; f++) Assert.That(shape.curl[f], Is.EqualTo(0).Within(1e-9));
            Assert.That(shape.pinch[0], Is.EqualTo(0).Within(1e-9));
            Assert.That(shape.grip, Is.EqualTo(0).Within(1e-9));
            Assert.That(shape.closure, Is.EqualTo(0).Within(1e-9));
            Assert.That(shape.handScale, Is.EqualTo(0.09).Within(1e-9));
        }

        [Test]
        public void Fist_reads_as_fully_closed()
        {
            HandShape shape = Analyze(Hands.Fist());
            for (int f = 0; f < 5; f++) Assert.That(shape.curl[f], Is.EqualTo(1).Within(1e-9));
            Assert.That(shape.grip, Is.EqualTo(1).Within(1e-9));
            Assert.That(shape.closure, Is.EqualTo(1).Within(1e-9));
        }

        [Test]
        public void Pinch_reads_as_pinch_without_grip()
        {
            HandShape shape = Analyze(Hands.Pinch());
            Assert.That(shape.pinch[0], Is.EqualTo(1).Within(1e-9));
            Assert.That(shape.grip, Is.EqualTo(0).Within(1e-9));
            Assert.That(shape.closure, Is.EqualTo(1).Within(1e-9));

            HandShape gripOnly = Analyze(Hands.Pinch(), null, new HandShapeSettings { closureSource = JawClosureSource.Grip });
            Assert.That(gripOnly.closure, Is.EqualTo(0).Within(1e-9));
            HandShape pinchOnly = Analyze(Hands.Pinch(), null, new HandShapeSettings { closureSource = JawClosureSource.Pinch });
            Assert.That(pinchOnly.closure, Is.EqualTo(1).Within(1e-9));
        }

        [Test]
        public void Missing_fingertips_fall_back_to_curl()
        {
            HandSample fist = Hands.Fist();
            HandSample open = Hands.Open();
            for (int f = 0; f < 5; f++)
            {
                fist.SetJoint((Finger)f, FingerJoint.Tip, fist.wristPosition, Quat.Identity);
                open.SetJoint((Finger)f, FingerJoint.Tip, open.wristPosition, Quat.Identity);
            }
            HandShape closed = Analyze(fist);
            HandShape opened = Analyze(open);
            Assert.IsFalse(closed.usedFingertips);
            Assert.That(closed.pinch[0], Is.EqualTo(1).Within(1e-9));
            Assert.That(opened.pinch[0], Is.EqualTo(0).Within(1e-9));
        }

        [Test]
        public void Invalid_sample_gives_invalid_shape()
        {
            HandSample s = Hands.Open();
            s.valid = false;
            Assert.IsFalse(Analyze(s).valid);
            HandSample noFingers = Hands.Open();
            noFingers.fingersValid = false;
            Assert.IsFalse(Analyze(noFingers).valid);
        }

        [Test]
        public void Calibration_captures_open_fist_and_pinch()
        {
            var cal = HandShapeCalibration.CreateNeutral();
            var settings = new HandShapeSettings();
            Assert.IsTrue(HandShapeCalibrator.CaptureOpen(Hands.Open(), settings, cal));
            Assert.IsTrue(cal.calibratedOpen);
            Assert.IsTrue(cal.HasReference);

            Assert.IsTrue(HandShapeCalibrator.CaptureFist(Hands.Fist(), settings, cal));
            Assert.That(cal.closedCurlDegrees[1], Is.EqualTo(225 * 0.9).Within(1e-9));
            Assert.That(cal.closedCurlDegrees[0], Is.EqualTo(90 * 0.9).Within(1e-9));

            HandShape half = Analyze(Hands.Build(new double[] { 0, 40, 40, 40, 40 }, Vec3.Zero, Quat.Identity), cal, settings);
            Assert.That(half.curl[1], Is.EqualTo((120 - 5) / (202.5 - 5)).Within(1e-9));

            Assert.IsFalse(HandShapeCalibrator.CapturePinch(Hands.Open(), settings, cal));
            Assert.IsTrue(HandShapeCalibrator.CapturePinch(Hands.Pinch(), settings, cal));
            Assert.That(cal.closedAperture[0], Is.EqualTo(0).Within(1e-9));
            Assert.That(Analyze(Hands.Open(), cal, settings).pinch[0], Is.EqualTo(0).Within(1e-9));
            Assert.That(Analyze(Hands.Pinch(), cal, settings).pinch[0], Is.EqualTo(1).Within(1e-9));
        }

        [Test]
        public void Calibration_capture_refuses_invalid_samples()
        {
            var cal = HandShapeCalibration.CreateNeutral();
            HandSample bad = Hands.Open();
            bad.valid = false;
            Assert.IsFalse(HandShapeCalibrator.CaptureOpen(bad, new HandShapeSettings(), cal));
            Assert.IsFalse(HandShapeCalibrator.CaptureOpen(null, new HandShapeSettings(), cal));
            Assert.IsFalse(cal.calibratedOpen);
        }

        [Test]
        public void Default_calibration_matches_the_rokoko_t_pose()
        {
            Quat hand = new Quat(0.5, -0.5, 0.5, 0.5).Normalized;
            Quat thumbProximal = new Quat(0.561, -0.701, 0.430, 0.092).Normalized;
            Quat thumbMedial = new Quat(0.653, -0.653, 0.271, 0.271).Normalized;
            var s = new HandSample { valid = true, fingersValid = true, wristRotation = hand };
            for (int f = 0; f < 5; f++)
            {
                for (int j = 0; j < 4; j++)
                {
                    Quat r = hand;
                    if (f == 0) r = j == 0 ? thumbProximal : thumbMedial;
                    s.SetJoint((Finger)f, (FingerJoint)j, new Vec3(f * 0.02, 0, j * 0.03 + 0.05), r);
                }
            }
            HandShapeCalibration cal = HandShapeCalibration.CreateDefault(HandSide.Right);
            Assert.IsTrue(cal.IsWellFormed);
            for (int f = 0; f < 5; f++) Assert.That(HandShapeAnalyzer.BendDegrees(s, cal, f), Is.LessThan(1e-6));
            Assert.IsTrue(HandShapeCalibration.CreateDefault(HandSide.Left).HasReference);
        }

        [Test]
        public void Clone_is_deep()
        {
            var a = HandShapeCalibration.CreateDefault(HandSide.Left);
            HandShapeCalibration b = a.Clone();
            b.closedCurlDegrees[1] = 1;
            b.openReference[0] = Quat.AngleAxis(1, Vec3.Up);
            Assert.That(a.closedCurlDegrees[1], Is.Not.EqualTo(1));
            Assert.That(Quat.Angle(a.openReference[0], b.openReference[0]), Is.GreaterThan(0.1));
        }
    }
}
