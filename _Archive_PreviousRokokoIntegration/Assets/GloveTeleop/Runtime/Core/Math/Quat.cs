using System;

namespace GloveTeleop
{
    // same component layout and multiplication order as UnityEngine.Quaternion
    [Serializable]
    public struct Quat : IEquatable<Quat>
    {
        public double x;
        public double y;
        public double z;
        public double w;

        public Quat(double x, double y, double z, double w)
        {
            this.x = x;
            this.y = y;
            this.z = z;
            this.w = w;
        }

        public static Quat Identity => new Quat(0, 0, 0, 1);

        public double Norm => Math.Sqrt(x * x + y * y + z * z + w * w);

        public bool IsFinite => MathUtil.IsFinite(x) && MathUtil.IsFinite(y) && MathUtil.IsFinite(z) && MathUtil.IsFinite(w);

        // rokoko sends all zeros for bones it does not track
        public bool IsUsable => IsFinite && Norm > 0.5;

        public Quat Normalized
        {
            get
            {
                double n = Norm;
                if (n < 1e-15 || !MathUtil.IsFinite(n)) return Identity;
                return new Quat(x / n, y / n, z / n, w / n);
            }
        }

        public Quat Conjugate => new Quat(-x, -y, -z, w);

        public Quat Inverse
        {
            get
            {
                double n2 = x * x + y * y + z * z + w * w;
                if (n2 < 1e-30) return Identity;
                return new Quat(-x / n2, -y / n2, -z / n2, w / n2);
            }
        }

        public Quat Negated => new Quat(-x, -y, -z, -w);

        public Vec3 Right => this * Vec3.Right;
        public Vec3 Up => this * Vec3.Up;
        public Vec3 Forward => this * Vec3.Forward;

        public static Quat operator *(Quat a, Quat b) => new Quat(
            a.w * b.x + a.x * b.w + a.y * b.z - a.z * b.y,
            a.w * b.y + a.y * b.w + a.z * b.x - a.x * b.z,
            a.w * b.z + a.z * b.w + a.x * b.y - a.y * b.x,
            a.w * b.w - a.x * b.x - a.y * b.y - a.z * b.z);

        public static Vec3 operator *(Quat q, Vec3 v)
        {
            var u = new Vec3(q.x, q.y, q.z);
            Vec3 t = Vec3.Cross(u, v) * 2.0;
            return v + t * q.w + Vec3.Cross(u, t);
        }

        public static double Dot(Quat a, Quat b) => a.x * b.x + a.y * b.y + a.z * b.z + a.w * b.w;

        public static Quat AngleAxis(double radians, Vec3 axis)
        {
            Vec3 n = axis.Normalized;
            if (n.SqrMagnitude < 1e-24) return Identity;
            double h = radians * 0.5;
            double s = Math.Sin(h);
            return new Quat(n.x * s, n.y * s, n.z * s, Math.Cos(h));
        }

        // shortest arc, angle in [0, pi]
        public void ToAngleAxis(out double radians, out Vec3 axis)
        {
            Quat q = Normalized;
            if (q.w < 0) q = q.Negated;
            double s = Math.Sqrt(q.x * q.x + q.y * q.y + q.z * q.z);
            radians = 2.0 * Math.Atan2(s, q.w);
            axis = s > 1e-15 ? new Vec3(q.x / s, q.y / s, q.z / s) : Vec3.Right;
        }

        // log map, axis times angle, shortest arc
        public Vec3 ToRotationVector()
        {
            Quat q = Normalized;
            if (q.w < 0) q = q.Negated;
            double s = Math.Sqrt(q.x * q.x + q.y * q.y + q.z * q.z);
            if (s < 1e-12) return new Vec3(q.x, q.y, q.z) * (2.0 / Math.Max(q.w, 1e-12));
            double angle = 2.0 * Math.Atan2(s, q.w);
            return new Vec3(q.x, q.y, q.z) * (angle / s);
        }

        // exp map
        public static Quat FromRotationVector(Vec3 rv)
        {
            double angle = rv.Magnitude;
            if (angle < 1e-12) return new Quat(rv.x * 0.5, rv.y * 0.5, rv.z * 0.5, 1.0).Normalized;
            return AngleAxis(angle, rv / angle);
        }

        // radians between two orientations, stable for tiny angles
        public static double Angle(Quat a, Quat b)
        {
            Quat d = a.Normalized.Conjugate * b.Normalized;
            double s = Math.Sqrt(d.x * d.x + d.y * d.y + d.z * d.z);
            return 2.0 * Math.Atan2(s, Math.Abs(d.w));
        }

        public static Quat Slerp(Quat a, Quat b, double t)
        {
            Quat an = a.Normalized;
            Quat delta = an.Conjugate * b.Normalized;
            return (an * FromRotationVector(delta.ToRotationVector() * t)).Normalized;
        }

        // signed rotation about an axis, the twist part of a swing twist split
        public static double TwistAngle(Quat q, Vec3 axis)
        {
            Vec3 n = axis.Normalized;
            Quat u = q.Normalized;
            double proj = u.x * n.x + u.y * n.y + u.z * n.z;
            return MathUtil.WrapPi(2.0 * Math.Atan2(proj, u.w));
        }

        // z along forward, y as close to up as possible, like unity
        public static Quat LookRotation(Vec3 forward, Vec3 up)
        {
            Vec3 f = forward.Normalized;
            if (f.SqrMagnitude < 1e-24) return Identity;
            Vec3 r = Vec3.Cross(up, f);
            if (r.SqrMagnitude < 1e-20)
            {
                r = Vec3.Cross(Math.Abs(f.y) < 0.9 ? Vec3.Up : Vec3.Right, f);
            }
            r = r.Normalized;
            Vec3 u = Vec3.Cross(f, r);
            return FromBasis(r, u, f);
        }

        // columns of a rotation matrix to a quaternion
        public static Quat FromBasis(Vec3 right, Vec3 up, Vec3 forward)
        {
            double m00 = right.x, m01 = up.x, m02 = forward.x;
            double m10 = right.y, m11 = up.y, m12 = forward.y;
            double m20 = right.z, m21 = up.z, m22 = forward.z;
            double trace = m00 + m11 + m22;
            Quat q;
            if (trace > 0)
            {
                double s = Math.Sqrt(trace + 1.0) * 2.0;
                q = new Quat((m21 - m12) / s, (m02 - m20) / s, (m10 - m01) / s, 0.25 * s);
            }
            else if (m00 > m11 && m00 > m22)
            {
                double s = Math.Sqrt(1.0 + m00 - m11 - m22) * 2.0;
                q = new Quat(0.25 * s, (m01 + m10) / s, (m02 + m20) / s, (m21 - m12) / s);
            }
            else if (m11 > m22)
            {
                double s = Math.Sqrt(1.0 + m11 - m00 - m22) * 2.0;
                q = new Quat((m01 + m10) / s, 0.25 * s, (m12 + m21) / s, (m02 - m20) / s);
            }
            else
            {
                double s = Math.Sqrt(1.0 + m22 - m00 - m11) * 2.0;
                q = new Quat((m02 + m20) / s, (m12 + m21) / s, 0.25 * s, (m10 - m01) / s);
            }
            return q.Normalized;
        }

        public static Quat FromToRotation(Vec3 from, Vec3 to)
        {
            Vec3 a = from.Normalized;
            Vec3 b = to.Normalized;
            Vec3 c = Vec3.Cross(a, b);
            double s = c.Magnitude;
            double d = Vec3.Dot(a, b);
            if (s < 1e-12)
            {
                if (d > 0) return Identity;
                Vec3 perp = Vec3.Cross(a, Math.Abs(a.x) < 0.9 ? Vec3.Right : Vec3.Up);
                return AngleAxis(Math.PI, perp);
            }
            return AngleAxis(Math.Atan2(s, d), c / s);
        }

        public bool Equals(Quat other) => x == other.x && y == other.y && z == other.z && w == other.w;
        public override bool Equals(object obj) => obj is Quat && Equals((Quat)obj);

        public override int GetHashCode()
        {
            unchecked
            {
                int h = x.GetHashCode();
                h = h * 397 ^ y.GetHashCode();
                h = h * 397 ^ z.GetHashCode();
                return h * 397 ^ w.GetHashCode();
            }
        }

        public override string ToString() => string.Format("({0:F6}, {1:F6}, {2:F6}, {3:F6})", x, y, z, w);
    }
}
