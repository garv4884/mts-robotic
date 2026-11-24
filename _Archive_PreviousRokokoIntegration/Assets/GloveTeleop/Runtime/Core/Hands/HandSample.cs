namespace GloveTeleop
{
    public enum HandSide
    {
        Left = 0,
        Right = 1,
    }

    public enum Finger
    {
        Thumb = 0,
        Index = 1,
        Middle = 2,
        Ring = 3,
        Little = 4,
    }

    public enum FingerJoint
    {
        Proximal = 0,
        Medial = 1,
        Distal = 2,
        Tip = 3,
    }

    // one hand from one mocap frame, world space of the mocap source (rokoko: unity axes, metres)
    public sealed class HandSample
    {
        public const int FingerCount = 5;
        public const int JointsPerFinger = 4;
        public const int JointCount = FingerCount * JointsPerFinger;

        public bool valid;
        public bool fingersValid;
        public double timestamp;
        public Vec3 wristPosition;
        public Quat wristRotation = Quat.Identity;
        public readonly Vec3[] jointPositions = new Vec3[JointCount];
        public readonly Quat[] jointRotations = new Quat[JointCount];

        public HandSample()
        {
            for (int i = 0; i < JointCount; i++) jointRotations[i] = Quat.Identity;
        }

        public static int Index(Finger finger, FingerJoint joint) => (int)finger * JointsPerFinger + (int)joint;

        public Vec3 Position(Finger finger, FingerJoint joint) => jointPositions[Index(finger, joint)];
        public Quat Rotation(Finger finger, FingerJoint joint) => jointRotations[Index(finger, joint)];

        public void SetJoint(Finger finger, FingerJoint joint, Vec3 position, Quat rotation)
        {
            int i = Index(finger, joint);
            jointPositions[i] = position;
            jointRotations[i] = rotation;
        }

        public void CopyFrom(HandSample other)
        {
            valid = other.valid;
            fingersValid = other.fingersValid;
            timestamp = other.timestamp;
            wristPosition = other.wristPosition;
            wristRotation = other.wristRotation;
            System.Array.Copy(other.jointPositions, jointPositions, JointCount);
            System.Array.Copy(other.jointRotations, jointRotations, JointCount);
        }

        public HandSample Clone()
        {
            var s = new HandSample();
            s.CopyFrom(this);
            return s;
        }
    }
}
