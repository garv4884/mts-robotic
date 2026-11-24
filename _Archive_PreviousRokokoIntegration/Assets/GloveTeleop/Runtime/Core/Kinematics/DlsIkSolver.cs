using System;

namespace GloveTeleop
{
    [Serializable]
    public class IkSettings
    {
        public int maxIterations = 40;
        public double positionTolerance = 1e-6;   // 1 micron
        public double rotationTolerance = 1e-4;   // rad
        public double damping = 1e-3;
        public double orientationWeight = 0.05;   // metres of error one radian is worth
        public double maxPositionStep = 0.02;
        public double maxRotationStep = 0.25;

        public IkSettings Clone() => (IkSettings)MemberwiseClone();
    }

    public struct IkResult
    {
        public bool converged;
        public int iterations;
        public double positionError;
        public double rotationError;
        public bool limited;
    }

    // damped least squares on the real chain geometry, so the pivot the linkage enforces comes for
    // free. warm started from the current joints each frame. position wins over orientation: when the
    // wrist cannot give both, a final position only pass puts the tip exactly where the hand asked.
    public sealed class DlsIkSolver
    {
        const double LimitEps = 1e-9;

        RigidPose[] frames = new RigidPose[0];
        RigidPose[] parents = new RigidPose[0];
        double[,] jac = new double[6, 0];
        readonly double[,] a = new double[6, 6];
        readonly double[,] scratch = new double[6, 6];
        readonly double[] e = new double[6];
        readonly double[] y = new double[6];
        double[] dq = new double[0];
        bool[] locked = new bool[0];

        void Ensure(int n)
        {
            if (frames.Length == n) return;
            frames = new RigidPose[n];
            parents = new RigidPose[n];
            jac = new double[6, n];
            dq = new double[n];
            locked = new bool[n];
        }

        public IkResult Solve(KinematicChain chain, RigidPose basePose, RigidPose target, double[] q, bool useOrientation, IkSettings s)
        {
            int n = chain.Count;
            Ensure(n);
            chain.ClampToLimits(q);

            var result = new IkResult();
            int used = Iterate(chain, basePose, target, q, useOrientation ? 6 : 3, s.maxIterations, s, ref result);
            if (useOrientation && result.positionError > s.positionTolerance)
            {
                used += Iterate(chain, basePose, target, q, 3, Math.Max(4, s.maxIterations / 2), s, ref result);
                result.rotationError = (target.rotation * chain.Forward(basePose, q).rotation.Conjugate).ToRotationVector().Magnitude;
            }
            result.iterations = used;
            result.converged = result.positionError <= s.positionTolerance &&
                               (!useOrientation || result.rotationError <= s.rotationTolerance);
            result.limited = !result.converged && AnyAtLimit(chain, q);
            return result;
        }

        int Iterate(KinematicChain chain, RigidPose basePose, RigidPose target, double[] q, int m, int maxIterations, IkSettings s, ref IkResult result)
        {
            int n = chain.Count;
            bool useOrientation = m == 6;
            double w = s.orientationWeight;
            int iter = 0;
            for (; ; iter++)
            {
                RigidPose ee = chain.Forward(basePose, q, frames, parents);
                Vec3 ep = target.position - ee.position;
                Vec3 er = useOrientation ? (target.rotation * ee.rotation.Conjugate).ToRotationVector() : Vec3.Zero;
                result.positionError = ep.Magnitude;
                if (useOrientation) result.rotationError = er.Magnitude;
                bool done = result.positionError <= s.positionTolerance && (!useOrientation || result.rotationError <= s.rotationTolerance);
                if (done || iter >= maxIterations) break;

                ep = Vec3.ClampMagnitude(ep, s.maxPositionStep);
                er = Vec3.ClampMagnitude(er, s.maxRotationStep);
                e[0] = ep.x;
                e[1] = ep.y;
                e[2] = ep.z;
                e[3] = er.x * w;
                e[4] = er.y * w;
                e[5] = er.z * w;

                chain.Jacobian(ee, frames, parents, jac);
                Array.Clear(locked, 0, n);

                // joints already on a stop that the step would push further are frozen and the step re solved
                for (int pass = 0; pass < 3; pass++)
                {
                    SolveStep(n, m, w, s.damping);
                    bool changed = false;
                    for (int i = 0; i < n; i++)
                    {
                        if (locked[i]) continue;
                        JointModel j = chain[i];
                        double next = q[i] + dq[i];
                        if ((next < j.lower && j.AtLowerLimit(q[i], LimitEps)) || (next > j.upper && j.AtUpperLimit(q[i], LimitEps)))
                        {
                            locked[i] = true;
                            changed = true;
                        }
                    }
                    if (!changed) break;
                }

                bool moved = false;
                for (int i = 0; i < n; i++)
                {
                    if (locked[i]) continue;
                    double maxStep = chain[i].type == ArmJointType.Prismatic ? s.maxPositionStep : s.maxRotationStep;
                    double delta = MathUtil.Clamp(dq[i], -maxStep, maxStep);
                    double next = chain[i].Clamp(q[i] + delta);
                    if (Math.Abs(next - q[i]) > 1e-15) moved = true;
                    q[i] = next;
                }
                if (!moved)
                {
                    iter++;
                    break;
                }
            }
            return iter;
        }

        static bool AnyAtLimit(KinematicChain chain, double[] q)
        {
            for (int i = 0; i < chain.Count; i++)
            {
                if (chain[i].AtLowerLimit(q[i], 1e-7) || chain[i].AtUpperLimit(q[i], 1e-7)) return true;
            }
            return false;
        }

        void SolveStep(int n, int m, double w, double damping)
        {
            double lambda2 = damping * damping;
            for (int r = 0; r < m; r++)
            {
                double wr = r >= 3 ? w : 1.0;
                for (int c = 0; c <= r; c++)
                {
                    double wc = c >= 3 ? w : 1.0;
                    double sum = 0;
                    for (int i = 0; i < n; i++)
                    {
                        if (locked[i]) continue;
                        sum += jac[r, i] * jac[c, i];
                    }
                    sum *= wr * wc;
                    a[r, c] = sum;
                    a[c, r] = sum;
                }
                a[r, r] += lambda2;
            }

            if (!LinearAlgebra.CholeskySolve(a, e, y, m, scratch) && !LinearAlgebra.GaussSolve(a, e, y, m, scratch))
            {
                Array.Clear(dq, 0, n);
                return;
            }

            for (int i = 0; i < n; i++)
            {
                if (locked[i])
                {
                    dq[i] = 0;
                    continue;
                }
                double sum = 0;
                for (int r = 0; r < m; r++) sum += jac[r, i] * (r >= 3 ? w : 1.0) * y[r];
                dq[i] = sum;
            }
        }
    }
}
