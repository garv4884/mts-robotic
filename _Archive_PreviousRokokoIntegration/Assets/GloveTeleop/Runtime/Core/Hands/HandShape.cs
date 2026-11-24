using System;

namespace GloveTeleop
{
    public enum JawClosureSource
    {
        Pinch = 0,
        Grip = 1,
        PinchOrGrip = 2,
    }

    [Serializable]
    public class HandShapeSettings
    {
        public JawClosureSource closureSource = JawClosureSource.PinchOrGrip;
        // a relaxed hand curls the last three fingers a bit, ignore that much
        public double gripDeadzone = 0.3;
        public double gripFull = 0.9;
        public double minHandScale = 0.04;

        public HandShapeSettings Clone() => (HandShapeSettings)MemberwiseClone();
    }

    public sealed class HandShape
    {
        public bool valid;
        public readonly double[] curlDegrees = new double[5];
        public readonly double[] curl = new double[5];
        public readonly double[] aperture = new double[4];
        public readonly double[] pinch = new double[4];
        public double handScale;
        public double grip;
        public double closure;
        public bool usedFingertips;

        public double Pinch(Finger other) => other == Finger.Thumb ? 0 : pinch[(int)other - 1];

        public void CopyFrom(HandShape o)
        {
            valid = o.valid;
            Array.Copy(o.curlDegrees, curlDegrees, 5);
            Array.Copy(o.curl, curl, 5);
            Array.Copy(o.aperture, aperture, 4);
            Array.Copy(o.pinch, pinch, 4);
            handScale = o.handScale;
            grip = o.grip;
            closure = o.closure;
            usedFingertips = o.usedFingertips;
        }
    }

    public static class HandShapeAnalyzer
    {
        public static void Analyze(HandSample s, HandShapeCalibration cal, HandShapeSettings settings, HandShape result)
        {
            result.valid = s != null && s.valid && s.fingersValid && cal != null && cal.IsWellFormed;
            if (!result.valid) return;

            for (int f = 0; f < 5; f++)
            {
                double total = BendDegrees(s, cal, f);
                result.curlDegrees[f] = total;
                result.curl[f] = MathUtil.Remap01(total, cal.openCurlDegrees[f], cal.closedCurlDegrees[f]);
            }

            double scale = Vec3.Distance(s.wristPosition, s.Position(Finger.Middle, FingerJoint.Proximal));
            result.handScale = scale;
            bool tipsOk = scale >= settings.minHandScale && FingertipsUsable(s);
            result.usedFingertips = tipsOk;

            Vec3 thumbTip = s.Position(Finger.Thumb, FingerJoint.Tip);
            for (int k = 0; k < 4; k++)
            {
                var other = (Finger)(k + 1);
                if (tipsOk)
                {
                    double ap = Vec3.Distance(thumbTip, s.Position(other, FingerJoint.Tip)) / scale;
                    result.aperture[k] = ap;
                    result.pinch[k] = 1.0 - MathUtil.Remap01(ap, cal.closedAperture[k], cal.openAperture[k]);
                }
                else
                {
                    // no usable fingertip positions, fall back to how curled the two fingers are
                    result.aperture[k] = 0;
                    result.pinch[k] = 0.5 * (result.curl[0] + result.curl[k + 1]);
                }
            }

            result.grip = (result.curl[2] + result.curl[3] + result.curl[4]) / 3.0;
            double gripClosure = MathUtil.Remap01(result.grip, settings.gripDeadzone, settings.gripFull);
            switch (settings.closureSource)
            {
                case JawClosureSource.Pinch:
                    result.closure = result.pinch[0];
                    break;
                case JawClosureSource.Grip:
                    result.closure = gripClosure;
                    break;
                default:
                    result.closure = Math.Max(result.pinch[0], gripClosure);
                    break;
            }
        }

        public static double BendDegrees(HandSample s, HandShapeCalibration cal, int finger)
        {
            double total = 0;
            Quat parent = s.wristRotation.Normalized;
            for (int j = 0; j < 3; j++)
            {
                Quat bone = s.jointRotations[finger * HandSample.JointsPerFinger + j].Normalized;
                Quat rel = parent.Conjugate * bone;
                Quat reference = cal.HasReference ? cal.openReference[finger * 3 + j] : Quat.Identity;
                total += Quat.Angle(reference, rel);
                parent = bone;
            }
            return total * MathUtil.Rad2Deg;
        }

        static bool FingertipsUsable(HandSample s)
        {
            Vec3 thumb = s.Position(Finger.Thumb, FingerJoint.Tip);
            if (!thumb.IsFinite) return false;
            for (int f = 1; f < 5; f++)
            {
                Vec3 tip = s.Position((Finger)f, FingerJoint.Tip);
                if (!tip.IsFinite) return false;
                if ((tip - s.wristPosition).SqrMagnitude < 1e-6) return false;
            }
            return (thumb - s.wristPosition).SqrMagnitude >= 1e-6;
        }
    }

    public static class HandShapeCalibrator
    {
        // hand flat and relaxed, fingers together
        public static bool CaptureOpen(HandSample s, HandShapeSettings settings, HandShapeCalibration cal)
        {
            if (s == null || !s.valid || !s.fingersValid || cal == null) return false;
            var refs = new Quat[HandShapeCalibration.ReferenceCount];
            for (int f = 0; f < 5; f++)
            {
                Quat parent = s.wristRotation.Normalized;
                for (int j = 0; j < 3; j++)
                {
                    Quat bone = s.jointRotations[f * HandSample.JointsPerFinger + j].Normalized;
                    refs[f * 3 + j] = (parent.Conjugate * bone).Normalized;
                    parent = bone;
                }
            }
            cal.openReference = refs;
            for (int f = 0; f < 5; f++) cal.openCurlDegrees[f] = 5.0;

            var shape = new HandShape();
            HandShapeAnalyzer.Analyze(s, cal, settings, shape);
            if (shape.usedFingertips)
            {
                for (int k = 0; k < 4; k++)
                {
                    // keep the open end clear of the closed end so the mapping never inverts
                    cal.openAperture[k] = Math.Max(shape.aperture[k] * 0.95, cal.closedAperture[k] + 0.1);
                }
            }
            cal.calibratedOpen = true;
            return true;
        }

        // thumb and index tips pressed together, like holding the da vinci master grip shut
        public static bool CapturePinch(HandSample s, HandShapeSettings settings, HandShapeCalibration cal)
        {
            if (s == null || !s.valid || !s.fingersValid || cal == null) return false;
            var shape = new HandShape();
            HandShapeAnalyzer.Analyze(s, cal, settings, shape);
            if (!shape.usedFingertips) return false;
            double closed = shape.aperture[0] * 1.1;
            if (closed >= cal.openAperture[0] - 0.1) return false;
            cal.closedAperture[0] = closed;
            cal.calibratedPinch = true;
            return true;
        }

        // tight fist
        public static bool CaptureFist(HandSample s, HandShapeSettings settings, HandShapeCalibration cal)
        {
            if (s == null || !s.valid || !s.fingersValid || cal == null) return false;
            bool any = false;
            for (int f = 0; f < 5; f++)
            {
                double bend = HandShapeAnalyzer.BendDegrees(s, cal, f);
                double closed = bend * 0.9;
                if (closed < cal.openCurlDegrees[f] + 20.0) continue;
                cal.closedCurlDegrees[f] = closed;
                any = true;
            }
            cal.calibratedFist = any;
            return any;
        }
    }
}
