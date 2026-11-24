using System;
using System.Collections.Generic;

namespace GloveTeleop.Tests
{
    static class Chains
    {
        // yaw and pitch axes cross at the origin, the shaft slides through that point: a remote centre like the psm.
        // signs follow rosSharp (-1 on revolute, +1 on prismatic) so the tests cover the same convention as steve.
        public static KinematicChain Psm(double maxVelocity = 1e6)
        {
            var joints = new List<JointModel>
            {
                Joint("yaw", ArmJointType.Revolute, Vec3.Up, -1, -1.6, 1.6, Vec3.Zero),
                Joint("pitch", ArmJointType.Revolute, Vec3.Right, -1, -0.94, 0.94, Vec3.Zero),
                Joint("insertion", ArmJointType.Prismatic, Vec3.Forward, 1, 0.0, 0.24, Vec3.Zero),
                Joint("roll", ArmJointType.Revolute, Vec3.Forward, -1, -Math.PI, Math.PI, new Vec3(0, 0, 0.30)),
                Joint("wrist_pitch", ArmJointType.Revolute, Vec3.Right, -1, -1.57, 1.57, new Vec3(0, 0, 0.010)),
                Joint("wrist_yaw", ArmJointType.Revolute, Vec3.Up, -1, -1.57, 1.57, new Vec3(0, 0, 0.009)),
            };
            foreach (JointModel j in joints) j.maxVelocity = maxVelocity;
            return new KinematicChain(joints, new RigidPose(new Vec3(0, 0, 0.010), Quat.Identity));
        }

        public static KinematicChain Ecm(double maxVelocity = 1e6)
        {
            var joints = new List<JointModel>
            {
                Joint("yaw", ArmJointType.Revolute, Vec3.Up, -1, -1.6, 1.6, Vec3.Zero),
                Joint("pitch", ArmJointType.Revolute, Vec3.Right, -1, -0.78, 1.15, Vec3.Zero),
                Joint("insertion", ArmJointType.Prismatic, Vec3.Forward, 1, 0.0, 0.254, Vec3.Zero),
            };
            foreach (JointModel j in joints) j.maxVelocity = maxVelocity;
            return new KinematicChain(joints, new RigidPose(new Vec3(0, 0, 0.25), Quat.Identity));
        }

        // two unit links turning about z, ee = (cos a + cos(a+b), sin a + sin(a+b), 0)
        public static KinematicChain Planar()
        {
            var joints = new List<JointModel>
            {
                Joint("a", ArmJointType.Revolute, Vec3.Forward, 1, -Math.PI, Math.PI, Vec3.Zero),
                Joint("b", ArmJointType.Revolute, Vec3.Forward, 1, -Math.PI, Math.PI, new Vec3(1, 0, 0)),
            };
            return new KinematicChain(joints, new RigidPose(new Vec3(1, 0, 0), Quat.Identity));
        }

        public static JointModel Joint(string name, ArmJointType type, Vec3 axis, double sign, double lower, double upper, Vec3 restPosition)
        {
            return new JointModel
            {
                name = name,
                type = type,
                axis = axis,
                sign = sign,
                lower = lower,
                upper = upper,
                restLocal = new RigidPose(restPosition, Quat.Identity),
                fromPrevious = RigidPose.Identity,
            };
        }
    }

    sealed class FakeArm : IArmBinding
    {
        public readonly double[] q;
        public double jaw = 3.0;
        public bool alive = true;
        public int beginCalls;
        public int endCalls;
        public int writes;
        public RigidPose basePose;

        public FakeArm(string id, ArmKind kind, KinematicChain chain, bool hasJaw = true)
            : this(id, kind, chain, RigidPose.Identity, hasJaw)
        {
        }

        public FakeArm(string id, ArmKind kind, KinematicChain chain, RigidPose basePose, bool hasJaw)
        {
            Id = id;
            DisplayName = id.ToUpperInvariant();
            Kind = kind;
            Chain = chain;
            HasJaw = hasJaw;
            this.basePose = basePose;
            q = new double[chain.Count];
            if (chain.Count >= 3) q[2] = 0.12;
        }

        public string Id { get; }
        public string DisplayName { get; }
        public ArmKind Kind { get; }
        public KinematicChain Chain { get; }
        public bool IsAlive => alive;
        public RigidPose BasePose => basePose;
        public bool HasJaw { get; }
        public bool Controlled => beginCalls > endCalls;

        public RigidPose Ee => Chain.Forward(basePose, q);

        public void ReadJointValues(double[] into) => Array.Copy(q, into, q.Length);

        public void WriteJointValues(double[] from)
        {
            Array.Copy(from, q, q.Length);
            writes++;
        }

        public double ReadJaw() => jaw;
        public void WriteJaw(double value) => jaw = value;
        public void BeginControl() => beginCalls++;
        public void EndControl() => endCalls++;
    }

    // synthetic glove data. palm frame: x across the palm, y out of the palm, z along the fingers
    static class Hands
    {
        static readonly double[] FingerX = { 0.045, 0.015, 0.0, -0.015, -0.03 };
        static readonly double[] BoneLength = { 0.04, 0.025, 0.02, 0.02 };

        public static HandSample Build(double[] bendDegrees, Vec3 wrist, Quat rotation, double time = 0, bool pinch = false)
        {
            var s = new HandSample { valid = true, fingersValid = true, timestamp = time, wristPosition = wrist, wristRotation = rotation };
            for (int f = 0; f < 5; f++)
            {
                double bend = bendDegrees[f] * MathUtil.Deg2Rad;
                Vec3 p = f == 0 ? new Vec3(FingerX[0], 0, 0.03) : new Vec3(FingerX[f], 0, 0.09);
                Vec3 alongOpen = f == 0 ? Vec3.Right : Vec3.Forward;
                Vec3 pos = wrist + rotation * p;
                for (int j = 0; j < 4; j++)
                {
                    Quat local = Quat.AngleAxis(bend * Math.Min(j + 1, 3), Vec3.Right);
                    Quat rot = rotation * local;
                    s.SetJoint((Finger)f, (FingerJoint)j, pos, rot);
                    Vec3 dir = bend == 0 ? alongOpen : Vec3.Forward;
                    pos = pos + rot * (dir * BoneLength[j]);
                }
            }
            if (pinch)
            {
                Vec3 indexTip = s.Position(Finger.Index, FingerJoint.Tip);
                s.SetJoint(Finger.Thumb, FingerJoint.Tip, indexTip, s.Rotation(Finger.Thumb, FingerJoint.Tip));
            }
            return s;
        }

        public static HandSample Open(Vec3 wrist, Quat rotation, double time = 0) => Build(new double[] { 0, 0, 0, 0, 0 }, wrist, rotation, time);
        public static HandSample Open(double time = 0) => Open(Vec3.Zero, Quat.Identity, time);

        public static HandSample Fist(Vec3 wrist, Quat rotation, double time = 0) => Build(new double[] { 30, 75, 75, 75, 75 }, wrist, rotation, time);
        public static HandSample Fist(double time = 0) => Fist(Vec3.Zero, Quat.Identity, time);

        public static HandSample Pinch(Vec3 wrist, Quat rotation, double time = 0) => Build(new double[] { 15, 20, 0, 0, 0 }, wrist, rotation, time, true);
        public static HandSample Pinch(double time = 0) => Pinch(Vec3.Zero, Quat.Identity, time);

        public static HandSample Point(double time = 0) => Build(new double[] { 20, 0, 75, 75, 75 }, Vec3.Zero, Quat.Identity, time);
    }

    static class Approx
    {
        public static bool Near(Vec3 a, Vec3 b, double tol) => (a - b).Magnitude <= tol;
        public static bool Near(Quat a, Quat b, double tolRadians) => Quat.Angle(a, b) <= tolRadians;
    }
}
