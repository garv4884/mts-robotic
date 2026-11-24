using System;

namespace GloveTeleop
{
    // position, rotation and uniform scale, composes exactly like a unity transform hierarchy
    [Serializable]
    public struct RigidPose
    {
        public Vec3 position;
        public Quat rotation;
        public double scale;

        public RigidPose(Vec3 position, Quat rotation, double scale = 1.0)
        {
            this.position = position;
            this.rotation = rotation;
            this.scale = scale;
        }

        public static RigidPose Identity => new RigidPose(Vec3.Zero, Quat.Identity, 1.0);

        public bool IsValid => position.IsFinite && rotation.IsUsable && MathUtil.IsFinite(scale) && Math.Abs(scale) > 1e-12;

        public static RigidPose operator *(RigidPose a, RigidPose b) => new RigidPose(
            a.position + a.rotation * (b.position * a.scale),
            a.rotation * b.rotation,
            a.scale * b.scale);

        public RigidPose Inverse
        {
            get
            {
                Quat inv = rotation.Conjugate;
                double invScale = 1.0 / scale;
                return new RigidPose(inv * (-position) * invScale, inv, invScale);
            }
        }

        public Vec3 TransformPoint(Vec3 p) => position + rotation * (p * scale);
        public Vec3 TransformDirection(Vec3 d) => rotation * d;
        public Vec3 TransformVector(Vec3 v) => rotation * (v * scale);
        public Vec3 InverseTransformPoint(Vec3 p) => (rotation.Conjugate * (p - position)) / scale;

        public override string ToString() => string.Format("[{0} {1} s{2:F4}]", position, rotation, scale);
    }
}
