using System;
using Rokoko.Core;

namespace GloveTeleop.Unity
{
    // reads one hand out of a rokoko json v3 actor frame
    public static class RokokoHandExtractor
    {
        public static int SelectActor(LiveFrame_v4 frame, string actorName)
        {
            if (frame == null) return -1;
            ActorFrame[] actors = frame.scene.actors;
            if (actors == null || actors.Length == 0) return -1;
            if (!string.IsNullOrEmpty(actorName))
            {
                for (int i = 0; i < actors.Length; i++)
                {
                    if (string.Equals(actors[i].name, actorName, StringComparison.OrdinalIgnoreCase)) return i;
                }
                return -1;
            }
            for (int i = 0; i < actors.Length; i++)
            {
                ActorFrame.Meta m = actors[i].meta;
                if (m.hasGloves || m.hasLeftGlove || m.hasRightGlove) return i;
            }
            return 0;
        }

        public static bool HasGlove(ActorFrame actor, HandSide side)
        {
            ActorFrame.Meta m = actor.meta;
            // studio sets the per side flags when it knows them, older builds only the shared one
            if (m.hasLeftGlove || m.hasRightGlove) return side == HandSide.Left ? m.hasLeftGlove : m.hasRightGlove;
            return m.hasGloves;
        }

        public static bool TryExtract(ActorFrame actor, HandSide side, double timestamp, HandSample sample)
        {
            sample.valid = false;
            sample.fingersValid = false;
            BodyFrame b = actor.body;
            if (b == null) return false;

            // If metadata flags are explicitly present, honor them.
            // If neither side nor shared flag is set, allow extraction if actual glove data (wrist + fingers) is streaming
            // (Rokoko Studio sends meta.hasGloves = false when streaming Smartgloves without a Smartsuit).
            bool hasExplicitFlag = actor.meta.hasGloves || actor.meta.hasLeftGlove || actor.meta.hasRightGlove;
            if (hasExplicitFlag && !HasGlove(actor, side)) return false;

            bool left = side == HandSide.Left;
            ActorJointFrame wrist = left ? b.leftHand : b.rightHand;
            Quat wristRotation = ToQuat(wrist.rotation);
            if (!wristRotation.IsUsable) return false;

            sample.timestamp = timestamp;
            sample.wristPosition = ToVec(wrist.position);
            sample.wristRotation = wristRotation.Normalized;

            bool ok = true;
            ok &= SetFinger(sample, Finger.Thumb,
                left ? b.leftThumbProximal : b.rightThumbProximal,
                left ? b.leftThumbMedial : b.rightThumbMedial,
                left ? b.leftThumbDistal : b.rightThumbDistal,
                left ? b.leftThumbTip : b.rightThumbTip);
            ok &= SetFinger(sample, Finger.Index,
                left ? b.leftIndexProximal : b.rightIndexProximal,
                left ? b.leftIndexMedial : b.rightIndexMedial,
                left ? b.leftIndexDistal : b.rightIndexDistal,
                left ? b.leftIndexTip : b.rightIndexTip);
            ok &= SetFinger(sample, Finger.Middle,
                left ? b.leftMiddleProximal : b.rightMiddleProximal,
                left ? b.leftMiddleMedial : b.rightMiddleMedial,
                left ? b.leftMiddleDistal : b.rightMiddleDistal,
                left ? b.leftMiddleTip : b.rightMiddleTip);
            ok &= SetFinger(sample, Finger.Ring,
                left ? b.leftRingProximal : b.rightRingProximal,
                left ? b.leftRingMedial : b.rightRingMedial,
                left ? b.leftRingDistal : b.rightRingDistal,
                left ? b.leftRingTip : b.rightRingTip);
            ok &= SetFinger(sample, Finger.Little,
                left ? b.leftLittleProximal : b.rightLittleProximal,
                left ? b.leftLittleMedial : b.rightLittleMedial,
                left ? b.leftLittleDistal : b.rightLittleDistal,
                left ? b.leftLittleTip : b.rightLittleTip);

            sample.fingersValid = ok;
            sample.valid = true;
            return true;
        }

        static bool SetFinger(HandSample s, Finger f, ActorJointFrame proximal, ActorJointFrame medial, ActorJointFrame distal, ActorJointFrame tip)
        {
            bool ok = Set(s, f, FingerJoint.Proximal, proximal);
            ok &= Set(s, f, FingerJoint.Medial, medial);
            ok &= Set(s, f, FingerJoint.Distal, distal);
            // tips carry a position only, their rotation copies the distal bone
            Quat tipRotation = ToQuat(tip.rotation);
            s.SetJoint(f, FingerJoint.Tip, ToVec(tip.position), tipRotation.IsUsable ? tipRotation.Normalized : s.Rotation(f, FingerJoint.Distal));
            return ok;
        }

        static bool Set(HandSample s, Finger f, FingerJoint j, ActorJointFrame frame)
        {
            Quat r = ToQuat(frame.rotation);
            bool usable = r.IsUsable;
            s.SetJoint(f, j, ToVec(frame.position), usable ? r.Normalized : Quat.Identity);
            return usable;
        }

        public static Vec3 ToVec(Vector3Frame v) => new Vec3(v.x, v.y, v.z);
        public static Quat ToQuat(Vector4Frame v) => new Quat(v.x, v.y, v.z, v.w);
    }
}
