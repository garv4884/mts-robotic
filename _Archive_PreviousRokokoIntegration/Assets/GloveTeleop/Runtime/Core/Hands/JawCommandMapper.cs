using System;

namespace GloveTeleop
{
    // values are in steve jaw units: the JawMapper on the two gripper links turns jaw j into an
    // opening of 15 + 10 j degrees, so -1.5 is jaws touching, and IsPinchable grabs below -1.5
    [Serializable]
    public class JawSettings
    {
        public double openValue = 3.0;          // about 45 degrees open
        public double contactValue = -1.5;      // jaws touching
        public double graspValue = -1.75;       // squeezed, past steve's grab threshold
        public double preContactMargin = 0.1;   // stay this far above contact until the grasp engages
        public double engageClosure = 0.8;
        public double releaseClosure = 0.65;
        public double maxRate = 40.0;           // jaw units per second
        public bool holdWhileClutched = true;

        public JawSettings Clone() => (JawSettings)MemberwiseClone();
    }

    public sealed class JawCommandMapper
    {
        bool initialized;
        bool handGrasping;
        bool waiting;
        bool armGraspingAtTakeover;
        double output;
        double contact = -1.5;

        public bool Grasping => output < contact;
        public bool HandGrasping => handGrasping;
        public bool WaitingForMatch => waiting;
        public double Output => output;

        // take over an arm whose jaw is already at currentJaw. if the arm is holding something and
        // the hand is not closed (or the other way round) the jaw stays put until the hand matches,
        // so switching arms or letting go of the clutch can never drop or grab by surprise
        public void TakeOver(double currentJaw, JawSettings s)
        {
            initialized = true;
            output = currentJaw;
            contact = s.contactValue;
            armGraspingAtTakeover = currentJaw < s.contactValue;
            waiting = true;
        }

        public double DesiredFor(double closure, bool grasping, JawSettings s)
        {
            if (grasping) return s.graspValue;
            if (closure <= 1e-4) return s.openValue;
            double t = s.engageClosure > 1e-6 ? MathUtil.Clamp01(closure / s.engageClosure) : 1.0;
            return MathUtil.Lerp(s.openValue, s.contactValue + s.preContactMargin, t);
        }

        public double Update(double closure, bool follow, double dt, JawSettings s)
        {
            if (!initialized) TakeOver(s.openValue, s);
            contact = s.contactValue;
            closure = MathUtil.Clamp01(closure);

            if (handGrasping)
            {
                if (closure <= s.releaseClosure) handGrasping = false;
            }
            else if (closure >= s.engageClosure)
            {
                handGrasping = true;
            }

            if (!follow)
            {
                if (!waiting)
                {
                    waiting = true;
                    armGraspingAtTakeover = output < s.contactValue;
                }
                return output;
            }

            if (waiting)
            {
                if (handGrasping != armGraspingAtTakeover) return output;
                waiting = false;
            }

            double desired = DesiredFor(closure, handGrasping, s);
            output = MathUtil.MoveTowards(output, desired, s.maxRate * Math.Max(0, dt));
            return output;
        }
    }
}
