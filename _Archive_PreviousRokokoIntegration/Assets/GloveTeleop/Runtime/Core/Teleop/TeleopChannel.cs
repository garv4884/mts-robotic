using System;

namespace GloveTeleop
{
    [Serializable]
    public class ChannelSettings
    {
        public bool followOrientation = true;
        public double rotationScale = 1.0;
        // when ik cannot reach the target by more than this, the anchor slides so the tool answers
        // the moment the hand turns back, instead of after it travels back through dead space
        public double slipPositionThreshold = 0.0005;
        public double slipRotationThreshold = 0.01;
        public double reanchorOnViewChangeRadians = 0.005;

        public ChannelSettings Clone() => (ChannelSettings)MemberwiseClone();
    }

    public struct ChannelInput
    {
        public bool active;
        public Vec3 handPosition;   // mocap world
        public Quat handRotation;   // mocap world
        public Quat mapping;        // mocap world to unity world, operator axes onto camera axes
        public double motionScale;  // tool metres per hand metre, negative drags the world
        public RigidPose toolPose;  // where the end effector is now
        public bool forceReanchor;
    }

    public enum ChannelState
    {
        Idle = 0,
        Following = 1,
        Holding = 2,
    }

    // relative teleoperation like the da vinci clutch: at engage the hand and tool poses are
    // latched, after that only hand motion since the latch moves the tool
    public sealed class TeleopChannel
    {
        bool anchored;
        Vec3 handAnchorPosition;
        Quat handAnchorRotation = Quat.Identity;
        Vec3 toolAnchorPosition;
        Quat toolAnchorRotation = Quat.Identity;
        Quat mappingAnchor = Quat.Identity;
        double scaleAnchor;

        public ChannelState State { get; private set; }
        public bool Anchored => anchored;
        public int AnchorCount { get; private set; }

        public void Release()
        {
            anchored = false;
            State = ChannelState.Holding;
        }

        public void Reset()
        {
            anchored = false;
            State = ChannelState.Idle;
        }

        public bool Update(ChannelInput input, ChannelSettings s, out RigidPose target)
        {
            target = input.toolPose;
            if (!input.active)
            {
                Release();
                return false;
            }

            bool reanchor = !anchored || input.forceReanchor;
            if (!reanchor && Quat.Angle(mappingAnchor, input.mapping) > s.reanchorOnViewChangeRadians) reanchor = true;
            if (!reanchor && Math.Abs(scaleAnchor - input.motionScale) > 1e-12) reanchor = true;

            if (reanchor)
            {
                anchored = true;
                AnchorCount++;
                handAnchorPosition = input.handPosition;
                handAnchorRotation = input.handRotation.Normalized;
                toolAnchorPosition = input.toolPose.position;
                toolAnchorRotation = input.toolPose.rotation.Normalized;
                mappingAnchor = input.mapping.Normalized;
                scaleAnchor = input.motionScale;
                State = ChannelState.Following;
                return true;
            }

            Vec3 delta = input.handPosition - handAnchorPosition;
            Vec3 position = toolAnchorPosition + (mappingAnchor * delta) * scaleAnchor;
            Quat rotation = toolAnchorRotation;
            if (s.followOrientation)
            {
                Quat handDelta = input.handRotation.Normalized * handAnchorRotation.Conjugate;
                Quat mapped = mappingAnchor * handDelta * mappingAnchor.Conjugate;
                if (Math.Abs(s.rotationScale - 1.0) > 1e-12) mapped = Quat.Slerp(Quat.Identity, mapped, s.rotationScale);
                rotation = (mapped * toolAnchorRotation).Normalized;
            }
            target = new RigidPose(position, rotation, input.toolPose.scale);
            State = ChannelState.Following;
            return true;
        }

        public void ReportAchieved(RigidPose target, RigidPose achieved, ChannelSettings s)
        {
            if (!anchored) return;
            Vec3 dp = achieved.position - target.position;
            if (dp.Magnitude > s.slipPositionThreshold) toolAnchorPosition += dp;
            Quat dq = achieved.rotation * target.rotation.Conjugate;
            if (Quat.Angle(Quat.Identity, dq) > s.slipRotationThreshold) toolAnchorRotation = (dq * toolAnchorRotation).Normalized;
        }
    }

    public static class OperatorFrame
    {
        public static Quat FromYawDegrees(double yawDegrees) => Quat.AngleAxis(yawDegrees * MathUtil.Deg2Rad, Vec3.Up);

        public static double YawDegrees(Quat frame)
        {
            Vec3 f = frame * Vec3.Forward;
            return Math.Atan2(f.x, f.z) * MathUtil.Rad2Deg;
        }

        // hands held out in front: the line from left to right hand is the operator's right
        public static bool TryFromHandPositions(Vec3 left, Vec3 right, out Quat frame)
        {
            Vec3 r = right - left;
            r.y = 0;
            if (r.Magnitude < 0.05)
            {
                frame = Quat.Identity;
                return false;
            }
            Vec3 forward = Vec3.Cross(r.Normalized, Vec3.Up);
            frame = Quat.LookRotation(forward, Vec3.Up);
            return true;
        }

        // fingers pointing at the screen, used when the gloves have no position tracking
        public static bool TryFromPointing(Vec3 direction, out Quat frame)
        {
            Vec3 d = direction;
            d.y = 0;
            if (d.Magnitude < 1e-3)
            {
                frame = Quat.Identity;
                return false;
            }
            frame = Quat.LookRotation(d.Normalized, Vec3.Up);
            return true;
        }

        // operator right/up/forward land on the camera's right/up/forward
        public static Quat Mapping(Quat view, Quat operatorFrame) => (view.Normalized * operatorFrame.Normalized.Conjugate).Normalized;
    }
}
