using System;
using NUnit.Framework;

namespace GloveTeleop.Tests
{
    [TestFixture]
    public class FilterTests
    {
        const double Dt = 0.01;

        [Test]
        public void Disabled_one_euro_passes_input_through()
        {
            var f = new OneEuroFilter();
            OneEuroSettings s = OneEuroSettings.PassThrough;
            Assert.That(f.Filter(1.0, Dt, s), Is.EqualTo(1.0));
            Assert.That(f.Filter(-7.5, Dt, s), Is.EqualTo(-7.5));
        }

        [Test]
        public void One_euro_converges_to_a_constant()
        {
            var f = new OneEuroFilter();
            var s = new OneEuroSettings(1.0, 0.0, 1.0);
            f.Filter(0.0, Dt, s);
            double v = 0;
            for (int i = 0; i < 1500; i++) v = f.Filter(2.5, Dt, s);
            Assert.That(v, Is.EqualTo(2.5).Within(1e-9));
        }

        [Test]
        public void One_euro_removes_most_of_the_noise_at_rest()
        {
            var rng = new Random(1234);
            var f = new OneEuroFilterVec3();
            var s = new OneEuroSettings(1.0, 0.0, 1.0);
            double inSum = 0, inSq = 0, outSum = 0, outSq = 0;
            int counted = 0;
            for (int i = 0; i < 800; i++)
            {
                var noise = new Vec3(rng.NextDouble() - 0.5, rng.NextDouble() - 0.5, rng.NextDouble() - 0.5) * 0.02;
                Vec3 input = new Vec3(1, 0, 0) + noise;
                Vec3 output = f.Filter(input, Dt, s);
                if (i < 300) continue;
                inSum += input.x;
                inSq += input.x * input.x;
                outSum += output.x;
                outSq += output.x * output.x;
                counted++;
            }
            double inStd = Math.Sqrt(inSq / counted - Math.Pow(inSum / counted, 2));
            double outStd = Math.Sqrt(outSq / counted - Math.Pow(outSum / counted, 2));
            Assert.That(outStd, Is.LessThan(inStd * 0.4));
        }

        [Test]
        public void One_euro_has_little_lag_on_fast_motion()
        {
            var f = new OneEuroFilterVec3();
            var s = new OneEuroSettings(1.2, 30.0, 1.0);
            Vec3 output = Vec3.Zero;
            Vec3 input = Vec3.Zero;
            for (int i = 0; i <= 100; i++)
            {
                input = new Vec3(i * Dt, 0, 0);
                output = f.Filter(input, Dt, s);
            }
            Assert.That((input - output).Magnitude, Is.LessThan(0.02));
        }

        [Test]
        public void Quaternion_one_euro_converges_and_keeps_unit_length()
        {
            var f = new OneEuroFilterQuat();
            var s = new OneEuroSettings(1.0, 0.0, 1.0);
            Quat target = Quat.AngleAxis(1.0, new Vec3(0.3, 1, 0.2));
            f.Filter(Quat.Identity, Dt, s);
            Quat v = Quat.Identity;
            for (int i = 0; i < 1500; i++) v = f.Filter(target, Dt, s);
            Assert.That(Quat.Angle(v, target), Is.LessThan(1e-7));
            Assert.That(v.Norm, Is.EqualTo(1.0).Within(1e-9));
        }

        [Test]
        public void Deadband_ignores_tiny_moves_and_drags_on_big_ones()
        {
            var d = new DeadbandVec3();
            d.Apply(Vec3.Zero, 0.0001);
            Assert.That(d.Apply(new Vec3(0.00005, 0, 0), 0.0001).Magnitude, Is.EqualTo(0));
            Vec3 o = d.Apply(new Vec3(0.001, 0, 0), 0.0001);
            Assert.That(o.x, Is.EqualTo(0.0009).Within(1e-12));

            var q = new DeadbandQuat();
            q.Apply(Quat.Identity, 0.001);
            Assert.That(Quat.Angle(q.Apply(Quat.AngleAxis(0.0005, Vec3.Up), 0.001), Quat.Identity), Is.LessThan(1e-12));
            Quat big = q.Apply(Quat.AngleAxis(0.1, Vec3.Up), 0.001);
            Assert.That(Quat.TwistAngle(big, Vec3.Up), Is.EqualTo(0.099).Within(1e-9));
        }

        [Test]
        public void Jump_guard_drops_a_single_glitch_and_rebases_on_a_real_jump()
        {
            var g = new JumpGuard();
            var s = new JumpGuardSettings();
            Vec3 p;
            Quat r;
            for (int i = 0; i < 3; i++)
            {
                Assert.That(g.Check(new Vec3(i * 0.001, 0, 0), Quat.Identity, true, Dt, s, out p, out r), Is.EqualTo(JumpGuardResult.Accepted));
            }

            Assert.That(g.Check(new Vec3(1, 0, 0), Quat.Identity, true, Dt, s, out p, out r), Is.EqualTo(JumpGuardResult.Rejected));
            Assert.That(p.x, Is.EqualTo(0.002).Within(1e-15));
            Assert.That(g.Check(new Vec3(0.003, 0, 0), Quat.Identity, true, Dt, s, out p, out r), Is.EqualTo(JumpGuardResult.Accepted));

            JumpGuardResult last = JumpGuardResult.Accepted;
            for (int i = 0; i < s.samplesToAccept; i++)
            {
                last = g.Check(new Vec3(1 + i * 0.001, 0, 0), Quat.Identity, true, Dt, s, out p, out r);
                if (i < s.samplesToAccept - 1) Assert.That(last, Is.EqualTo(JumpGuardResult.Rejected));
            }
            Assert.That(last, Is.EqualTo(JumpGuardResult.Rebased));
            Assert.That(p.x, Is.GreaterThan(0.99));
        }

        [Test]
        public void Jump_guard_can_ignore_position_and_still_catch_rotation_jumps()
        {
            var g = new JumpGuard();
            var s = new JumpGuardSettings();
            Vec3 p;
            Quat r;
            g.Check(Vec3.Zero, Quat.Identity, false, Dt, s, out p, out r);
            Assert.That(g.Check(new Vec3(5, 0, 0), Quat.Identity, false, Dt, s, out p, out r), Is.EqualTo(JumpGuardResult.Accepted));
            Assert.That(g.Check(Vec3.Zero, Quat.AngleAxis(2.5, Vec3.Up), false, Dt, s, out p, out r), Is.EqualTo(JumpGuardResult.Rejected));
        }

        [Test]
        public void Yaw_drift_compensation_cancels_slow_heading_drift_and_leaves_pitch_alone()
        {
            var c = new YawDriftCompensator();
            var s = new DriftCompensationSettings { enabled = true };
            const double drift = 0.003;
            Quat pitch = Quat.AngleAxis(0.3, Vec3.Right);
            Quat output = Quat.Identity;
            double t = 0;
            for (int i = 0; i < 6000; i++)
            {
                t = i * Dt;
                output = c.Apply(Quat.AngleAxis(drift * t, Vec3.Up) * pitch, Dt, s);
            }
            double rawYaw = drift * t;
            double outYaw = Quat.TwistAngle(output, Vec3.Up);
            Assert.That(Math.Abs(outYaw), Is.LessThan(rawYaw * 0.5));
            Assert.That(Quat.TwistAngle(output, Vec3.Right), Is.EqualTo(0.3).Within(1e-9));
            Assert.That(c.BiasRate, Is.EqualTo(drift).Within(drift * 0.25));
            Assert.IsTrue(c.Stationary);
        }

        [Test]
        public void Yaw_drift_compensation_does_nothing_when_disabled()
        {
            var c = new YawDriftCompensator();
            var s = new DriftCompensationSettings { enabled = false };
            Quat q = Quat.AngleAxis(0.7, Vec3.Up);
            for (int i = 0; i < 10; i++) Assert.That(Quat.Angle(c.Apply(q, Dt, s), q), Is.LessThan(1e-12));
        }
    }
}
