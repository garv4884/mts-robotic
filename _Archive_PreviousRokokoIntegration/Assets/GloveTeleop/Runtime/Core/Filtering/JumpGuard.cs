using System;

namespace GloveTeleop
{
    [Serializable]
    public class JumpGuardSettings
    {
        public bool enabled = true;
        public double maxLinearSpeed = 2.5;     // m/s, faster than any real surgical hand move
        public double linearTolerance = 0.03;   // m allowed on top of speed * dt
        public double maxAngularSpeed = 25.0;   // rad/s
        public double angularTolerance = 0.35;  // rad
        public int samplesToAccept = 6;         // consistent outliers in a row mean the hand really is there

        public JumpGuardSettings Clone() => (JumpGuardSettings)MemberwiseClone();
    }

    public enum JumpGuardResult
    {
        Accepted = 0,
        Rejected = 1,
        Rebased = 2,
    }

    // drops single frame tracking glitches, and when a jump turns out to be real it reports a
    // rebase so the teleop channel re anchors instead of yanking the tool
    public sealed class JumpGuard
    {
        bool has;
        Vec3 lastPosition;
        Quat lastRotation = Quat.Identity;
        int rejected;
        Vec3 candidatePosition;
        Quat candidateRotation = Quat.Identity;

        public int RejectedInARow => rejected;

        public void Reset()
        {
            has = false;
            rejected = 0;
        }

        public JumpGuardResult Check(Vec3 position, Quat rotation, bool checkPosition, double dt, JumpGuardSettings s,
            out Vec3 outPosition, out Quat outRotation)
        {
            if (s == null || !s.enabled || !has)
            {
                Accept(position, rotation);
                outPosition = position;
                outRotation = rotation;
                return JumpGuardResult.Accepted;
            }

            double step = MathUtil.Clamp(dt, 0.0, 0.5);
            if (!IsJump(lastPosition, lastRotation, position, rotation, checkPosition, step, s))
            {
                Accept(position, rotation);
                outPosition = position;
                outRotation = rotation;
                return JumpGuardResult.Accepted;
            }

            bool agrees = rejected > 0 && !IsJump(candidatePosition, candidateRotation, position, rotation, checkPosition, step, s);
            rejected = agrees ? rejected + 1 : 1;
            candidatePosition = position;
            candidateRotation = rotation;

            if (rejected >= Math.Max(1, s.samplesToAccept))
            {
                Accept(position, rotation);
                outPosition = position;
                outRotation = rotation;
                return JumpGuardResult.Rebased;
            }

            outPosition = lastPosition;
            outRotation = lastRotation;
            return JumpGuardResult.Rejected;
        }

        static bool IsJump(Vec3 p0, Quat r0, Vec3 p1, Quat r1, bool checkPosition, double dt, JumpGuardSettings s)
        {
            if (checkPosition && (p1 - p0).Magnitude > s.maxLinearSpeed * dt + s.linearTolerance) return true;
            return Quat.Angle(r0, r1) > s.maxAngularSpeed * dt + s.angularTolerance;
        }

        void Accept(Vec3 position, Quat rotation)
        {
            has = true;
            rejected = 0;
            lastPosition = position;
            lastRotation = rotation;
        }
    }
}
