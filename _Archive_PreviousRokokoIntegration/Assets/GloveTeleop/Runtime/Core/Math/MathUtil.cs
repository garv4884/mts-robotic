using System;

namespace GloveTeleop
{
    public static class MathUtil
    {
        public const double Deg2Rad = Math.PI / 180.0;
        public const double Rad2Deg = 180.0 / Math.PI;

        public static bool IsFinite(double v) => !double.IsNaN(v) && !double.IsInfinity(v);

        public static double Clamp(double v, double min, double max) => v < min ? min : (v > max ? max : v);

        public static double Clamp01(double v) => Clamp(v, 0.0, 1.0);

        public static double Lerp(double a, double b, double t) => a + (b - a) * t;

        public static double InverseLerp(double a, double b, double v)
        {
            double d = b - a;
            return Math.Abs(d) < 1e-15 ? 0.0 : (v - a) / d;
        }

        // 0 at a, 1 at b, clamped, works when b < a too
        public static double Remap01(double v, double a, double b) => Clamp01(InverseLerp(a, b, v));

        public static double MoveTowards(double current, double target, double maxDelta)
        {
            if (maxDelta < 0) maxDelta = 0;
            double d = target - current;
            if (Math.Abs(d) <= maxDelta) return target;
            return current + Math.Sign(d) * maxDelta;
        }

        public static double WrapPi(double a)
        {
            a %= 2.0 * Math.PI;
            if (a > Math.PI) a -= 2.0 * Math.PI;
            else if (a <= -Math.PI) a += 2.0 * Math.PI;
            return a;
        }

        // exponential smoothing factor for a time constant, frame rate independent
        public static double SmoothingFactor(double dt, double timeConstant)
        {
            if (timeConstant <= 0) return 1.0;
            if (dt <= 0) return 0.0;
            return 1.0 - Math.Exp(-dt / timeConstant);
        }
    }
}
