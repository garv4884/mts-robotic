using System;

namespace GloveTeleop
{
    // double precision so the control path never loses sub millimetre detail
    [Serializable]
    public struct Vec3 : IEquatable<Vec3>
    {
        public double x;
        public double y;
        public double z;

        public Vec3(double x, double y, double z)
        {
            this.x = x;
            this.y = y;
            this.z = z;
        }

        public static Vec3 Zero => new Vec3(0, 0, 0);
        public static Vec3 One => new Vec3(1, 1, 1);
        public static Vec3 Right => new Vec3(1, 0, 0);
        public static Vec3 Up => new Vec3(0, 1, 0);
        public static Vec3 Forward => new Vec3(0, 0, 1);

        public double this[int i]
        {
            get
            {
                switch (i)
                {
                    case 0: return x;
                    case 1: return y;
                    case 2: return z;
                    default: throw new IndexOutOfRangeException();
                }
            }
            set
            {
                switch (i)
                {
                    case 0: x = value; break;
                    case 1: y = value; break;
                    case 2: z = value; break;
                    default: throw new IndexOutOfRangeException();
                }
            }
        }

        public double SqrMagnitude => x * x + y * y + z * z;
        public double Magnitude => Math.Sqrt(SqrMagnitude);

        public Vec3 Normalized
        {
            get
            {
                double m = Magnitude;
                return m > 1e-15 ? new Vec3(x / m, y / m, z / m) : Zero;
            }
        }

        public bool IsFinite => MathUtil.IsFinite(x) && MathUtil.IsFinite(y) && MathUtil.IsFinite(z);

        public static Vec3 operator +(Vec3 a, Vec3 b) => new Vec3(a.x + b.x, a.y + b.y, a.z + b.z);
        public static Vec3 operator -(Vec3 a, Vec3 b) => new Vec3(a.x - b.x, a.y - b.y, a.z - b.z);
        public static Vec3 operator -(Vec3 a) => new Vec3(-a.x, -a.y, -a.z);
        public static Vec3 operator *(Vec3 a, double s) => new Vec3(a.x * s, a.y * s, a.z * s);
        public static Vec3 operator *(double s, Vec3 a) => new Vec3(a.x * s, a.y * s, a.z * s);
        public static Vec3 operator /(Vec3 a, double s) => new Vec3(a.x / s, a.y / s, a.z / s);

        public static double Dot(Vec3 a, Vec3 b) => a.x * b.x + a.y * b.y + a.z * b.z;

        // same formula as unity so handedness matches
        public static Vec3 Cross(Vec3 a, Vec3 b) => new Vec3(
            a.y * b.z - a.z * b.y,
            a.z * b.x - a.x * b.z,
            a.x * b.y - a.y * b.x);

        public static double Distance(Vec3 a, Vec3 b) => (a - b).Magnitude;

        public static Vec3 Lerp(Vec3 a, Vec3 b, double t) => a + (b - a) * t;

        public static Vec3 Scale(Vec3 a, Vec3 b) => new Vec3(a.x * b.x, a.y * b.y, a.z * b.z);

        public static Vec3 ProjectOnPlane(Vec3 v, Vec3 normal)
        {
            Vec3 n = normal.Normalized;
            return v - n * Dot(v, n);
        }

        public static Vec3 ClampMagnitude(Vec3 v, double max)
        {
            double m = v.Magnitude;
            return m > max && m > 0 ? v * (max / m) : v;
        }

        public bool Equals(Vec3 other) => x == other.x && y == other.y && z == other.z;
        public override bool Equals(object obj) => obj is Vec3 && Equals((Vec3)obj);

        public override int GetHashCode()
        {
            unchecked
            {
                int h = x.GetHashCode();
                h = h * 397 ^ y.GetHashCode();
                return h * 397 ^ z.GetHashCode();
            }
        }

        public override string ToString() => string.Format("({0:F6}, {1:F6}, {2:F6})", x, y, z);
    }
}
