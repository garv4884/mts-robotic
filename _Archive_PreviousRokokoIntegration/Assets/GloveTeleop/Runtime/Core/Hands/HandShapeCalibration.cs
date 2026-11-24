using System;

namespace GloveTeleop
{
    [Serializable]
    public class HandShapeCalibration
    {
        public const int ReferenceCount = HandSample.FingerCount * 3;

        // per finger, summed bend of the three bones in degrees
        public double[] openCurlDegrees = { 15, 15, 15, 15, 15 };
        public double[] closedCurlDegrees = { 80, 200, 210, 210, 200 };

        // thumb tip to index, middle, ring, little tip, divided by wrist to middle knuckle length
        public double[] openAperture = { 0.85, 0.95, 1.0, 1.05 };
        public double[] closedAperture = { 0.18, 0.2, 0.22, 0.25 };

        // bone rotation relative to its parent bone in the open pose, 5 fingers x 3 bones
        public Quat[] openReference = new Quat[0];

        public bool calibratedOpen;
        public bool calibratedPinch;
        public bool calibratedFist;

        public bool HasReference => openReference != null && openReference.Length == ReferenceCount;

        public HandShapeCalibration Clone()
        {
            var c = (HandShapeCalibration)MemberwiseClone();
            c.openCurlDegrees = (double[])openCurlDegrees.Clone();
            c.closedCurlDegrees = (double[])closedCurlDegrees.Clone();
            c.openAperture = (double[])openAperture.Clone();
            c.closedAperture = (double[])closedAperture.Clone();
            c.openReference = openReference == null ? new Quat[0] : (Quat[])openReference.Clone();
            return c;
        }

        public bool IsWellFormed =>
            openCurlDegrees != null && openCurlDegrees.Length == 5 &&
            closedCurlDegrees != null && closedCurlDegrees.Length == 5 &&
            openAperture != null && openAperture.Length == 4 &&
            closedAperture != null && closedAperture.Length == 4;

        // reference bones from the rokoko newton t pose (Actor.SmartsuitTPose), so curl reads near zero
        // with a flat hand before anyone calibrates
        public static HandShapeCalibration CreateDefault(HandSide side)
        {
            var c = new HandShapeCalibration();
            Quat hand, thumbProximal, thumbMedial;
            if (side == HandSide.Left)
            {
                hand = new Quat(-0.5, -0.5, 0.5, -0.5);
                thumbProximal = new Quat(-0.561, -0.701, 0.430, -0.092).Normalized;
                thumbMedial = new Quat(-0.653, -0.653, 0.271, -0.271).Normalized;
            }
            else
            {
                hand = new Quat(0.5, -0.5, 0.5, 0.5);
                thumbProximal = new Quat(0.561, -0.701, 0.430, 0.092).Normalized;
                thumbMedial = new Quat(0.653, -0.653, 0.271, 0.271).Normalized;
            }

            c.openReference = new Quat[ReferenceCount];
            for (int i = 0; i < ReferenceCount; i++) c.openReference[i] = Quat.Identity;
            c.openReference[0] = (hand.Conjugate * thumbProximal).Normalized;
            c.openReference[1] = (thumbProximal.Conjugate * thumbMedial).Normalized;
            c.openReference[2] = Quat.Identity;
            return c;
        }

        // identity references, for synthetic hands in tests and custom sources
        public static HandShapeCalibration CreateNeutral() => new HandShapeCalibration();
    }
}
