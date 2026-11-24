using System;

namespace GloveTeleop
{
    // casiez et al one euro filter: heavy smoothing when still, low lag when moving
    [Serializable]
    public class OneEuroSettings
    {
        public bool enabled = true;
        public double minCutoff = 1.0;
        public double beta = 0.0;
        public double derivativeCutoff = 1.0;

        public OneEuroSettings()
        {
        }

        public OneEuroSettings(double minCutoff, double beta, double derivativeCutoff)
        {
            this.minCutoff = minCutoff;
            this.beta = beta;
            this.derivativeCutoff = derivativeCutoff;
        }

        public static OneEuroSettings PassThrough => new OneEuroSettings { enabled = false };

        public OneEuroSettings Clone() => (OneEuroSettings)MemberwiseClone();
    }

    public static class FilterMath
    {
        public static double Alpha(double cutoffHz, double dt)
        {
            if (dt <= 0) return 1.0;
            double tau = 1.0 / (2.0 * Math.PI * Math.Max(cutoffHz, 1e-6));
            return 1.0 / (1.0 + tau / dt);
        }
    }

    public sealed class OneEuroFilter
    {
        bool has;
        double value;
        double derivative;

        public bool HasValue => has;
        public double Value => value;

        public void Reset() => has = false;

        public void Reset(double v)
        {
            has = true;
            value = v;
            derivative = 0;
        }

        public double Filter(double input, double dt, OneEuroSettings s)
        {
            if (s == null || !s.enabled || !has)
            {
                Reset(input);
                return input;
            }
            if (dt <= 0) return value;
            double d = (input - value) / dt;
            derivative += FilterMath.Alpha(s.derivativeCutoff, dt) * (d - derivative);
            double cutoff = s.minCutoff + s.beta * Math.Abs(derivative);
            value += FilterMath.Alpha(cutoff, dt) * (input - value);
            return value;
        }
    }

    // one shared cutoff for all axes so the filter is isotropic
    public sealed class OneEuroFilterVec3
    {
        bool has;
        Vec3 value;
        Vec3 derivative;

        public bool HasValue => has;
        public Vec3 Value => value;
        public double Speed => derivative.Magnitude;

        public void Reset() => has = false;

        public void Reset(Vec3 v)
        {
            has = true;
            value = v;
            derivative = Vec3.Zero;
        }

        public Vec3 Filter(Vec3 input, double dt, OneEuroSettings s)
        {
            if (s == null || !s.enabled || !has)
            {
                Reset(input);
                return input;
            }
            if (dt <= 0) return value;
            Vec3 d = (input - value) / dt;
            derivative += (d - derivative) * FilterMath.Alpha(s.derivativeCutoff, dt);
            double cutoff = s.minCutoff + s.beta * derivative.Magnitude;
            value += (input - value) * FilterMath.Alpha(cutoff, dt);
            return value;
        }
    }

    // works on the rotation manifold through log and exp, no euler angles
    public sealed class OneEuroFilterQuat
    {
        bool has;
        Quat value = Quat.Identity;
        Vec3 angularVelocity;

        public bool HasValue => has;
        public Quat Value => value;
        public double AngularSpeed => angularVelocity.Magnitude;

        public void Reset() => has = false;

        public void Reset(Quat q)
        {
            has = true;
            value = q.Normalized;
            angularVelocity = Vec3.Zero;
        }

        public Quat Filter(Quat input, double dt, OneEuroSettings s)
        {
            if (s == null || !s.enabled || !has)
            {
                Reset(input);
                return value;
            }
            if (dt <= 0) return value;
            Vec3 delta = (value.Conjugate * input.Normalized).ToRotationVector();
            angularVelocity += (delta / dt - angularVelocity) * FilterMath.Alpha(s.derivativeCutoff, dt);
            double cutoff = s.minCutoff + s.beta * angularVelocity.Magnitude;
            double a = FilterMath.Alpha(cutoff, dt);
            value = (value * Quat.FromRotationVector(delta * a)).Normalized;
            return value;
        }
    }
}
