using System;

namespace GloveTeleop
{
    [Serializable]
    public class DriftCompensationSettings
    {
        // off by default: it can mistake a very slow deliberate turn for drift
        public bool enabled = false;
        public double stationaryAngularSpeed = 0.03;  // rad/s, below this the hand counts as still
        public double stationarySeconds = 1.0;
        public double biasTimeConstant = 12.0;        // s, how slowly the drift estimate moves
        public double maxBiasRate = 0.005;            // rad/s cap on the correction
        public double rateSmoothingSeconds = 0.4;

        public DriftCompensationSettings Clone() => (DriftCompensationSettings)MemberwiseClone();
    }

    // imu only gloves drift in heading. while the hand is held still any slow yaw is drift,
    // so learn that rate and keep cancelling it. pitch and roll are gravity referenced and left alone.
    public sealed class YawDriftCompensator
    {
        readonly Vec3 up;
        bool has;
        Quat previous = Quat.Identity;
        Vec3 smoothedRate;
        double stillSeconds;
        double bias;
        double correction;

        public YawDriftCompensator() : this(Vec3.Up)
        {
        }

        public YawDriftCompensator(Vec3 worldUp)
        {
            up = worldUp.Normalized;
        }

        public double BiasRate => bias;
        public double CorrectionRadians => correction;
        public bool Stationary { get; private set; }

        public void Reset()
        {
            has = false;
            smoothedRate = Vec3.Zero;
            stillSeconds = 0;
            Stationary = false;
        }

        public void ResetAll()
        {
            Reset();
            bias = 0;
            correction = 0;
        }

        public Quat Apply(Quat raw, double dt, DriftCompensationSettings s)
        {
            Quat input = raw.Normalized;
            if (s == null || !s.enabled) return input;
            if (!has || dt <= 0)
            {
                has = true;
                previous = input;
                return Corrected(input);
            }

            Vec3 rate = (input * previous.Conjugate).ToRotationVector() / dt;
            previous = input;
            smoothedRate += (rate - smoothedRate) * MathUtil.SmoothingFactor(dt, s.rateSmoothingSeconds);

            if (smoothedRate.Magnitude < s.stationaryAngularSpeed) stillSeconds += dt;
            else stillSeconds = 0;
            Stationary = stillSeconds >= s.stationarySeconds;

            if (Stationary)
            {
                double yawRate = Vec3.Dot(smoothedRate, up);
                bias += (yawRate - bias) * MathUtil.SmoothingFactor(dt, s.biasTimeConstant);
                bias = MathUtil.Clamp(bias, -s.maxBiasRate, s.maxBiasRate);
            }

            correction = MathUtil.WrapPi(correction - bias * dt);
            return Corrected(input);
        }

        Quat Corrected(Quat q) => (Quat.AngleAxis(correction, up) * q).Normalized;
    }
}
