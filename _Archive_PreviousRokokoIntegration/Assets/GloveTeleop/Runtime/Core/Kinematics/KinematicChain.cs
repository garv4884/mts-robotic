using System;
using System.Collections.Generic;

namespace GloveTeleop
{
    public sealed class KinematicChain
    {
        readonly List<JointModel> joints;
        public RigidPose eeOffset;

        public KinematicChain(IList<JointModel> joints, RigidPose eeOffset)
        {
            if (joints == null || joints.Count == 0) throw new ArgumentException("chain needs at least one joint");
            this.joints = new List<JointModel>(joints);
            this.eeOffset = eeOffset;
        }

        public int Count => joints.Count;
        public JointModel this[int i] => joints[i];
        public IList<JointModel> Joints => joints;

        // frames[i] is the world pose of joint i's link, parents[i] the world pose of the frame it hangs from
        public RigidPose Forward(RigidPose basePose, double[] q, RigidPose[] frames = null, RigidPose[] parents = null)
        {
            RigidPose current = basePose;
            for (int i = 0; i < joints.Count; i++)
            {
                JointModel j = joints[i];
                RigidPose parent = current * j.fromPrevious;
                RigidPose link = parent * j.LocalPose(q[i]);
                if (frames != null) frames[i] = link;
                if (parents != null) parents[i] = parent;
                current = link;
            }
            return current * eeOffset;
        }

        // rows 0..2 linear velocity of the end effector, rows 3..5 angular velocity, per unit joint rate
        public void Jacobian(RigidPose ee, RigidPose[] frames, RigidPose[] parents, double[,] jac)
        {
            for (int i = 0; i < joints.Count; i++)
            {
                JointModel j = joints[i];
                Vec3 lin;
                Vec3 ang;
                if (j.type == ArmJointType.Revolute)
                {
                    ang = (frames[i].rotation * j.UnitAxis) * j.sign;
                    lin = Vec3.Cross(ang, ee.position - frames[i].position);
                }
                else
                {
                    lin = parents[i].rotation * (j.restLocal.rotation * j.UnitAxis) * (j.sign * parents[i].scale);
                    ang = Vec3.Zero;
                }
                jac[0, i] = lin.x;
                jac[1, i] = lin.y;
                jac[2, i] = lin.z;
                jac[3, i] = ang.x;
                jac[4, i] = ang.y;
                jac[5, i] = ang.z;
            }
        }

        public void ClampToLimits(double[] q)
        {
            for (int i = 0; i < joints.Count; i++) q[i] = joints[i].Clamp(q[i]);
        }
    }
}
