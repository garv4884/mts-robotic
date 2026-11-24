using System;
using NUnit.Framework;

namespace GloveTeleop.Tests
{
    [TestFixture]
    public class MathTests
    {
        const double Tight = 1e-12;

        [Test]
        public void AngleAxis_rotates_forward_to_right_like_unity()
        {
            Quat q = Quat.AngleAxis(Math.PI / 2, Vec3.Up);
            Assert.IsTrue(Approx.Near(q * Vec3.Forward, Vec3.Right, 1e-12));
            Assert.IsTrue(Approx.Near(q * Vec3.Right, -Vec3.Forward, 1e-12));
        }

        [Test]
        public void Multiplication_composes_right_to_left()
        {
            Quat a = Quat.AngleAxis(0.7, Vec3.Up);
            Quat b = Quat.AngleAxis(-1.1, Vec3.Right);
            var v = new Vec3(0.3, -0.2, 0.9);
            Assert.IsTrue(Approx.Near((a * b) * v, a * (b * v), Tight));
            Assert.IsFalse(Approx.Near((a * b) * v, (b * a) * v, 1e-3));
        }

        [TestCase(0.001, 1, 0, 0)]
        [TestCase(1.3, 0, 1, 0)]
        [TestCase(2.9, 0.3, -0.4, 0.8)]
        [TestCase(-2.0, -1, 2, 0.5)]
        public void Rotation_vector_round_trips(double angle, double x, double y, double z)
        {
            Quat q = Quat.AngleAxis(angle, new Vec3(x, y, z));
            Quat back = Quat.FromRotationVector(q.ToRotationVector());
            Assert.That(Quat.Angle(q, back), Is.LessThan(1e-12));
        }

        [Test]
        public void Rotation_vector_is_accurate_for_tiny_angles()
        {
            Quat q = Quat.AngleAxis(1e-7, Vec3.Up);
            Vec3 rv = q.ToRotationVector();
            Assert.That(rv.y, Is.EqualTo(1e-7).Within(1e-15));
            Assert.That(Math.Abs(rv.x) + Math.Abs(rv.z), Is.LessThan(1e-15));
        }

        [Test]
        public void Angle_ignores_the_double_cover()
        {
            Quat q = Quat.AngleAxis(0.4, Vec3.Up);
            Assert.That(Quat.Angle(q, q.Negated), Is.LessThan(1e-12));
            Assert.That(Quat.Angle(Quat.Identity, q), Is.EqualTo(0.4).Within(1e-12));
            Assert.That(Quat.Angle(Quat.Identity, q.Negated), Is.EqualTo(0.4).Within(1e-12));
        }

        [Test]
        public void Slerp_half_way_is_half_the_angle()
        {
            Quat a = Quat.AngleAxis(0.2, Vec3.Right);
            Quat b = Quat.AngleAxis(1.0, Vec3.Right) * a;
            Quat mid = Quat.Slerp(a, b, 0.5);
            Assert.That(Quat.Angle(a, mid), Is.EqualTo(0.5).Within(1e-12));
            Assert.That(Quat.Angle(mid, b), Is.EqualTo(0.5).Within(1e-12));
        }

        [Test]
        public void Twist_angle_recovers_the_rotation_about_an_axis()
        {
            Quat swing = Quat.AngleAxis(0.6, Vec3.Right);
            Quat twist = Quat.AngleAxis(-1.2, Vec3.Up);
            Assert.That(Quat.TwistAngle(swing * twist, Vec3.Up), Is.EqualTo(-1.2).Within(1e-12));
            Assert.That(Quat.TwistAngle(Quat.AngleAxis(3.0, Vec3.Forward), Vec3.Forward), Is.EqualTo(3.0).Within(1e-12));
            Assert.That(Quat.TwistAngle(Quat.AngleAxis(-3.0, Vec3.Forward), Vec3.Forward), Is.EqualTo(-3.0).Within(1e-12));
        }

        [Test]
        public void Look_rotation_points_z_along_forward_with_y_near_up()
        {
            var f = new Vec3(0.3, 0.1, 0.9).Normalized;
            Quat q = Quat.LookRotation(f, Vec3.Up);
            Assert.IsTrue(Approx.Near(q * Vec3.Forward, f, 1e-12));
            Assert.That(Vec3.Dot(q * Vec3.Up, Vec3.Up), Is.GreaterThan(0.9));
            Assert.That(Quat.Angle(Quat.LookRotation(Vec3.Forward, Vec3.Up), Quat.Identity), Is.LessThan(1e-12));
        }

        [Test]
        public void From_basis_round_trips()
        {
            Quat q = Quat.AngleAxis(2.2, new Vec3(0.2, 0.9, -0.4));
            Quat back = Quat.FromBasis(q.Right, q.Up, q.Forward);
            Assert.That(Quat.Angle(q, back), Is.LessThan(1e-12));
        }

        [Test]
        public void From_to_rotation_maps_vectors_including_antiparallel()
        {
            var a = new Vec3(1, 0.2, 0).Normalized;
            var b = new Vec3(-0.3, 0.5, 0.8).Normalized;
            Assert.IsTrue(Approx.Near(Quat.FromToRotation(a, b) * a, b, 1e-12));
            Assert.IsTrue(Approx.Near(Quat.FromToRotation(Vec3.Up, -Vec3.Up) * Vec3.Up, -Vec3.Up, 1e-12));
            Assert.That(Quat.Angle(Quat.FromToRotation(a, a), Quat.Identity), Is.LessThan(1e-12));
        }

        [Test]
        public void Zero_quaternion_is_not_usable_but_normalizes_to_identity()
        {
            var z = new Quat(0, 0, 0, 0);
            Assert.IsFalse(z.IsUsable);
            Assert.That(Quat.Angle(z.Normalized, Quat.Identity), Is.LessThan(1e-12));
            Assert.IsTrue(Quat.Identity.IsUsable);
        }

        [Test]
        public void Rigid_pose_composition_matches_nested_transforms()
        {
            var a = new RigidPose(new Vec3(1, 2, 3), Quat.AngleAxis(0.4, Vec3.Up), 2.0);
            var b = new RigidPose(new Vec3(-0.5, 0.1, 0.7), Quat.AngleAxis(-0.9, Vec3.Right), 0.5);
            var p = new Vec3(0.2, -0.3, 0.4);
            Assert.IsTrue(Approx.Near((a * b).TransformPoint(p), a.TransformPoint(b.TransformPoint(p)), 1e-12));
            Assert.IsTrue(Approx.Near((a * b).TransformDirection(p), a.TransformDirection(b.TransformDirection(p)), 1e-12));
        }

        [Test]
        public void Rigid_pose_inverse_cancels()
        {
            var a = new RigidPose(new Vec3(1, 2, 3), Quat.AngleAxis(0.4, new Vec3(1, 1, 0)), 2.0);
            RigidPose id = a * a.Inverse;
            Assert.That(id.position.Magnitude, Is.LessThan(1e-12));
            Assert.That(Quat.Angle(id.rotation, Quat.Identity), Is.LessThan(1e-12));
            Assert.That(id.scale, Is.EqualTo(1.0).Within(1e-12));
            var p = new Vec3(0.3, 0.3, -0.1);
            Assert.IsTrue(Approx.Near(a.InverseTransformPoint(a.TransformPoint(p)), p, 1e-12));
        }

        [Test]
        public void Cholesky_solves_a_positive_definite_system()
        {
            var a = new double[,] { { 4, 1, 0 }, { 1, 3, 1 }, { 0, 1, 2 } };
            var b = new[] { 1.0, 2.0, 3.0 };
            var x = new double[3];
            Assert.IsTrue(LinearAlgebra.CholeskySolve(a, b, x, 3, new double[3, 3]));
            for (int r = 0; r < 3; r++)
            {
                double s = 0;
                for (int c = 0; c < 3; c++) s += a[r, c] * x[c];
                Assert.That(s, Is.EqualTo(b[r]).Within(1e-12));
            }
        }

        [Test]
        public void Cholesky_refuses_an_indefinite_system_and_gauss_solves_it()
        {
            var a = new double[,] { { 0, 1, 2 }, { 1, 0, 3 }, { 4, -3, 8 } };
            var b = new[] { 1.0, -2.0, 0.5 };
            var x = new double[3];
            Assert.IsFalse(LinearAlgebra.CholeskySolve(a, b, x, 3, new double[3, 3]));
            Assert.IsTrue(LinearAlgebra.GaussSolve(a, b, x, 3, new double[3, 3]));
            for (int r = 0; r < 3; r++)
            {
                double s = 0;
                for (int c = 0; c < 3; c++) s += a[r, c] * x[c];
                Assert.That(s, Is.EqualTo(b[r]).Within(1e-12));
            }
        }

        [Test]
        public void Math_util_helpers()
        {
            Assert.That(MathUtil.WrapPi(3 * Math.PI + 0.1), Is.EqualTo(-Math.PI + 0.1).Within(1e-12));
            Assert.That(MathUtil.WrapPi(-Math.PI - 0.1), Is.EqualTo(Math.PI - 0.1).Within(1e-12));
            Assert.That(MathUtil.Remap01(5, 0, 10), Is.EqualTo(0.5).Within(1e-12));
            Assert.That(MathUtil.Remap01(5, 10, 0), Is.EqualTo(0.5).Within(1e-12));
            Assert.That(MathUtil.Remap01(20, 0, 10), Is.EqualTo(1.0));
            Assert.That(MathUtil.Remap01(3, 5, 5), Is.EqualTo(0.0));
            Assert.That(MathUtil.MoveTowards(0, 1, 0.25), Is.EqualTo(0.25));
            Assert.That(MathUtil.MoveTowards(0, -1, 5), Is.EqualTo(-1));
            Assert.That(MathUtil.SmoothingFactor(0.01, 0), Is.EqualTo(1.0));
            Assert.That(MathUtil.SmoothingFactor(0.01, 1.0), Is.EqualTo(1 - Math.Exp(-0.01)).Within(1e-15));
        }

        [Test]
        public void Vec3_cross_matches_unity_handedness()
        {
            Assert.IsTrue(Approx.Near(Vec3.Cross(Vec3.Right, Vec3.Up), Vec3.Forward, 1e-15));
            Assert.IsTrue(Approx.Near(Vec3.ClampMagnitude(new Vec3(3, 4, 0), 1), new Vec3(0.6, 0.8, 0), 1e-15));
            Assert.IsTrue(Approx.Near(Vec3.ProjectOnPlane(new Vec3(1, 2, 3), Vec3.Up), new Vec3(1, 0, 3), 1e-15));
        }
    }
}
