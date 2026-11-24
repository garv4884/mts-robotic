namespace GloveTeleop
{
    // dragging deadband: output only moves once the input leaves a small sphere around it,
    // kills the last bit of sensor buzz without the snapping of a plain threshold
    public sealed class DeadbandVec3
    {
        bool has;
        Vec3 output;

        public Vec3 Output => output;

        public void Reset() => has = false;

        public void Reset(Vec3 v)
        {
            has = true;
            output = v;
        }

        public Vec3 Apply(Vec3 input, double radius)
        {
            if (!has || radius <= 0)
            {
                Reset(input);
                return input;
            }
            Vec3 d = input - output;
            double m = d.Magnitude;
            if (m > radius) output = input - d * (radius / m);
            return output;
        }
    }

    public sealed class DeadbandQuat
    {
        bool has;
        Quat output = Quat.Identity;

        public Quat Output => output;

        public void Reset() => has = false;

        public void Reset(Quat q)
        {
            has = true;
            output = q.Normalized;
        }

        public Quat Apply(Quat input, double radiusRadians)
        {
            if (!has || radiusRadians <= 0)
            {
                Reset(input);
                return output;
            }
            Vec3 rv = (output.Conjugate * input.Normalized).ToRotationVector();
            double m = rv.Magnitude;
            if (m > radiusRadians) output = (output * Quat.FromRotationVector(rv * ((m - radiusRadians) / m))).Normalized;
            return output;
        }
    }
}
