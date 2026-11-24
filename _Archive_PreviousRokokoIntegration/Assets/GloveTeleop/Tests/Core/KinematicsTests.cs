using System;
using NUnit.Framework;

namespace GloveTeleop.Tests
{
    [TestFixture]
    public class KinematicsTests
    {
        [Test]
        public void Planar_forward_kinematics_match_the_closed_form()
        {
            KinematicChain chain = Chains.Planar();
            double a = 0.4, b = -1.1;
            RigidPose ee = chain.Forward(RigidPose.Identity, new[] { a, b });
            var expected = new Vec3(Math.Cos(a) + Math.Cos(a + b), Math.Sin(a) + Math.Sin(a + b), 0);
            Assert.IsTrue(Approx.Near(ee.position, expected, 1e-12));
            Assert.That(Quat.TwistAngle(ee.rotation, Vec3.Forward), Is.EqualTo(a + b).Within(1e-12));
        }

        [Test]
        public void Base_pose_moves_and_scales_the_whole_arm()
        {
            KinematicChain chain = Chains.Planar();
            var basePose = new RigidPose(new Vec3(1, 2, 3), Quat.AngleAxis(0.5, Vec3.Up), 2.0);
            RigidPose local = chain.Forward(RigidPose.Identity, new[] { 0.3, 0.2 });
            RigidPose world = chain.Forward(basePose, new[] { 0.3, 0.2 });
            Assert.IsTrue(Approx.Near(world.position, basePose.TransformPoint(local.position), 1e-12));
        }

        [Test]
        public void Joint_values_round_trip_through_local_poses()
        {
            KinematicChain chain = Chains.Psm();
            double[] q = { 0.3, -0.5, 0.17, 2.0, -1.2, 0.9 };
            for (int i = 0; i < chain.Count; i++)
            {
                Assert.That(chain[i].ReadValue(chain[i].LocalPose(q[i])), Is.EqualTo(q[i]).Within(1e-12), chain[i].name);
            }
        }

        [Test]
        public void Revolute_sign_follows_the_ros_sharp_convention()
        {
            JointModel j = Chains.Joint("j", ArmJointType.Revolute, Vec3.Up, -1, -3, 3, Vec3.Zero);
            RigidPose p = j.LocalPose(0.5);
            Assert.That(Quat.TwistAngle(p.rotation, Vec3.Up), Is.EqualTo(-0.5).Within(1e-12));
            JointModel prismatic = Chains.Joint("p", ArmJointType.Prismatic, Vec3.Up, 1, 0, 1, new Vec3(1, 1, 1));
            Assert.IsTrue(Approx.Near(prismatic.LocalPose(0.25).position, new Vec3(1, 1.25, 1), 1e-12));
        }

        [Test]
        public void Jacobian_matches_finite_differences()
        {
            KinematicChain chain = Chains.Psm();
            var basePose = new RigidPose(new Vec3(0.2, -0.1, 0.3), Quat.AngleAxis(0.7, new Vec3(0.1, 1, 0.3)), 1.0);
            double[] q = { 0.3, -0.4, 0.15, 1.1, -0.6, 0.4 };
            int n = chain.Count;
            var frames = new RigidPose[n];
            var parents = new RigidPose[n];
            RigidPose ee = chain.Forward(basePose, q, frames, parents);
            var jac = new double[6, n];
            chain.Jacobian(ee, frames, parents, jac);

            const double h = 1e-6;
            var plus = (double[])q.Clone();
            var minus = (double[])q.Clone();
            for (int i = 0; i < n; i++)
            {
                plus[i] = q[i] + h;
                minus[i] = q[i] - h;
                RigidPose ep = chain.Forward(basePose, plus);
                RigidPose em = chain.Forward(basePose, minus);
                Vec3 lin = (ep.position - em.position) / (2 * h);
                Vec3 ang = (ep.rotation * em.rotation.Conjugate).ToRotationVector() / (2 * h);
                plus[i] = q[i];
                minus[i] = q[i];
                for (int r = 0; r < 3; r++)
                {
                    Assert.That(jac[r, i], Is.EqualTo(lin[r]).Within(1e-6), "linear " + chain[i].name + " row " + r);
                    Assert.That(jac[r + 3, i], Is.EqualTo(ang[r]).Within(1e-6), "angular " + chain[i].name + " row " + r);
                }
            }
        }

        [Test]
        public void Shaft_always_passes_through_the_remote_centre()
        {
            KinematicChain chain = Chains.Psm();
            var frames = new RigidPose[chain.Count];
            var parents = new RigidPose[chain.Count];
            var rng = new Random(7);
            for (int k = 0; k < 20; k++)
            {
                var q = new double[chain.Count];
                for (int i = 0; i < q.Length; i++) q[i] = MathUtil.Lerp(chain[i].lower, chain[i].upper, rng.NextDouble());
                chain.Forward(RigidPose.Identity, q, frames, parents);
                Vec3 shaft = frames[2].rotation * Vec3.Forward;
                Vec3 toRoll = frames[3].position;
                Assert.That(Vec3.Cross(shaft, toRoll).Magnitude, Is.LessThan(1e-9));
            }
        }

        [Test]
        public void Ik_reaches_a_nearby_pose_to_micron_precision()
        {
            KinematicChain chain = Chains.Psm();
            var solver = new DlsIkSolver();
            var settings = new IkSettings();
            double[] q = { 0.1, -0.2, 0.12, 0.3, 0.1, -0.1 };
            RigidPose start = chain.Forward(RigidPose.Identity, q);
            var target = new RigidPose(start.position + new Vec3(0.005, -0.003, 0.004), Quat.AngleAxis(0.09, new Vec3(0.3, 1, 0.1)) * start.rotation);

            IkResult r = solver.Solve(chain, RigidPose.Identity, target, q, true, settings);
            RigidPose ee = chain.Forward(RigidPose.Identity, q);
            Assert.IsTrue(r.converged, "iterations " + r.iterations + " pos " + r.positionError + " rot " + r.rotationError);
            Assert.That((ee.position - target.position).Magnitude, Is.LessThan(settings.positionTolerance));
            Assert.That(Quat.Angle(ee.rotation, target.rotation), Is.LessThan(settings.rotationTolerance));
            Assert.That(r.iterations, Is.LessThan(settings.maxIterations));
        }

        [Test]
        public void Ik_converges_on_a_larger_move()
        {
            KinematicChain chain = Chains.Psm();
            var solver = new DlsIkSolver();
            var settings = new IkSettings();
            double[] q = { 0.0, 0.0, 0.12, 0.0, 0.0, 0.0 };
            RigidPose start = chain.Forward(RigidPose.Identity, q);
            var target = new RigidPose(start.position + new Vec3(0.04, 0.03, -0.02), Quat.AngleAxis(0.4, Vec3.Up) * start.rotation);
            IkResult r = solver.Solve(chain, RigidPose.Identity, target, q, true, settings);
            Assert.IsTrue(r.converged, "pos " + r.positionError + " rot " + r.rotationError);
            for (int i = 0; i < q.Length; i++)
            {
                Assert.That(q[i], Is.GreaterThanOrEqualTo(chain[i].lower));
                Assert.That(q[i], Is.LessThanOrEqualTo(chain[i].upper));
            }
        }

        [Test]
        public void Ik_respects_joint_limits_and_reports_them()
        {
            KinematicChain chain = Chains.Psm();
            var solver = new DlsIkSolver();
            double[] q = { 0.0, 0.0, 0.12, 0.0, 0.0, 0.0 };
            RigidPose start = chain.Forward(RigidPose.Identity, q);
            var target = new RigidPose(start.position + new Vec3(0, 0, 1.0), start.rotation);
            double before = (start.position - target.position).Magnitude;
            IkResult r = solver.Solve(chain, RigidPose.Identity, target, q, false, new IkSettings());
            Assert.IsFalse(r.converged);
            Assert.IsTrue(r.limited);
            Assert.That(q[2], Is.EqualTo(chain[2].upper).Within(1e-12));
            Assert.That(r.positionError, Is.LessThan(before));
            Assert.That(r.positionError, Is.EqualTo(before - (chain[2].upper - 0.12)).Within(1e-9));
        }

        [Test]
        public void Ik_keeps_position_exact_when_orientation_is_out_of_reach()
        {
            KinematicChain chain = Chains.Psm();
            chain[4].lower = -0.01;
            chain[4].upper = 0.01;
            chain[5].lower = -0.01;
            chain[5].upper = 0.01;
            var solver = new DlsIkSolver();
            var settings = new IkSettings();
            double[] q = { 0.1, 0.1, 0.12, 0.0, 0.0, 0.0 };
            RigidPose start = chain.Forward(RigidPose.Identity, q);
            var target = new RigidPose(start.position + new Vec3(0.005, 0.004, -0.003), Quat.AngleAxis(0.5, Vec3.Right) * start.rotation);

            IkResult r = solver.Solve(chain, RigidPose.Identity, target, q, true, settings);
            RigidPose ee = chain.Forward(RigidPose.Identity, q);
            Assert.That((ee.position - target.position).Magnitude, Is.LessThan(settings.positionTolerance), "pos " + r.positionError);
            Assert.That(r.rotationError, Is.GreaterThan(0.1));
            Assert.IsFalse(r.converged);
        }

        [Test]
        public void Ik_is_stable_at_the_start_pose()
        {
            KinematicChain chain = Chains.Psm();
            var solver = new DlsIkSolver();
            double[] q = { 0.2, -0.1, 0.1, 0.5, 0.2, 0.1 };
            var before = (double[])q.Clone();
            RigidPose start = chain.Forward(RigidPose.Identity, q);
            IkResult r = solver.Solve(chain, RigidPose.Identity, start, q, true, new IkSettings());
            Assert.IsTrue(r.converged);
            Assert.That(r.iterations, Is.EqualTo(0));
            for (int i = 0; i < q.Length; i++) Assert.That(q[i], Is.EqualTo(before[i]));
        }

        [Test]
        public void Three_joint_camera_arm_solves_position_only()
        {
            KinematicChain chain = Chains.Ecm();
            var solver = new DlsIkSolver();
            double[] q = { 0.0, 0.2, 0.1 };
            RigidPose start = chain.Forward(RigidPose.Identity, q);
            var target = new RigidPose(start.position + new Vec3(-0.01, 0.02, 0.01), Quat.Identity);
            IkResult r = solver.Solve(chain, RigidPose.Identity, target, q, false, new IkSettings());
            Assert.IsTrue(r.converged, "pos " + r.positionError);
        }
    }
}
