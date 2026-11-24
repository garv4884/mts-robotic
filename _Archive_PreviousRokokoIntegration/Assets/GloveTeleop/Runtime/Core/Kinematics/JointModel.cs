using System;

namespace GloveTeleop
{
    public enum ArmJointType
    {
        Revolute = 0,
        Prismatic = 1,
    }

    // one driven joint. the link's local pose is always rebuilt from its rest pose and the joint
    // value, never accumulated, so repeated updates cannot drift
    [Serializable]
    public sealed class JointModel
    {
        public string name = "";
        public ArmJointType type = ArmJointType.Revolute;
        public Vec3 axis = Vec3.Up;          // in the link's own frame
        public double sign = 1.0;            // unity motion = sign * q (rosSharp revolute joints use -1)
        public double lower = -Math.PI;      // rad or m, in ros joint convention
        public double upper = Math.PI;
        public double maxVelocity = 6.0;     // rad/s or m/s
        public RigidPose restLocal = RigidPose.Identity;     // local pose of the link at q = 0
        public RigidPose fromPrevious = RigidPose.Identity;  // previous joint link frame to this link's parent frame

        public Vec3 UnitAxis
        {
            get
            {
                Vec3 n = axis.Normalized;
                return n.SqrMagnitude > 0.5 ? n : Vec3.Up;
            }
        }

        public double Clamp(double q) => q < lower ? lower : (q > upper ? upper : q);

        public bool AtLowerLimit(double q, double eps) => q <= lower + eps;
        public bool AtUpperLimit(double q, double eps) => q >= upper - eps;

        public RigidPose LocalPose(double q)
        {
            if (type == ArmJointType.Revolute)
            {
                Quat r = (restLocal.rotation * Quat.AngleAxis(sign * q, UnitAxis)).Normalized;
                return new RigidPose(restLocal.position, r, restLocal.scale);
            }
            Vec3 p = restLocal.position + restLocal.rotation * (UnitAxis * (sign * q));
            return new RigidPose(p, restLocal.rotation, restLocal.scale);
        }

        public double ReadValue(RigidPose local)
        {
            if (type == ArmJointType.Revolute)
            {
                Quat d = restLocal.rotation.Conjugate * local.rotation;
                return Quat.TwistAngle(d, UnitAxis) / sign;
            }
            Vec3 delta = restLocal.rotation.Conjugate * (local.position - restLocal.position);
            return Vec3.Dot(delta, UnitAxis) / sign;
        }

        public JointModel Clone() => (JointModel)MemberwiseClone();
    }
}
