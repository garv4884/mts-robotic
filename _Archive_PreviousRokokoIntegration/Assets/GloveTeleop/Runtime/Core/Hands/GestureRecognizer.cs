using System;
using System.Collections.Generic;

namespace GloveTeleop
{
    [Flags]
    public enum HandGesture
    {
        None = 0,
        Open = 1,
        Pinch = 2,
        Grip = 4,
        Point = 8,
        ThumbMiddle = 16,
        ThumbRing = 32,
        ThumbLittle = 64,
    }

    [Serializable]
    public class GestureSettings
    {
        public double pinchOn = 0.85;
        public double pinchOff = 0.65;
        public double gripOn = 0.8;
        public double gripOff = 0.6;
        public double openMaxCurl = 0.2;
        public double openRelease = 0.35;
        public double pointExtendedMax = 0.25;
        public double pointExtendedRelease = 0.4;
        public double pointCurledMin = 0.7;
        public double pointCurledRelease = 0.55;
        // thumb to middle/ring/little only counts while the index is clearly apart
        public double otherPinchIndexMax = 0.5;
        public double otherPinchIndexRelease = 0.7;

        public GestureSettings Clone() => (GestureSettings)MemberwiseClone();
    }

    public sealed class GestureRecognizer
    {
        const int GestureBits = 7;
        HandGesture state;
        readonly double[] held = new double[GestureBits];

        public HandGesture Current => state;

        public bool Has(HandGesture g) => g != HandGesture.None && (state & g) == g;

        public double HeldSeconds(HandGesture g)
        {
            int i = BitIndex(g);
            return i < 0 ? 0 : held[i];
        }

        public void Reset()
        {
            state = HandGesture.None;
            Array.Clear(held, 0, GestureBits);
        }

        public HandGesture Update(HandShape shape, double dt, GestureSettings s)
        {
            if (shape == null || !shape.valid || s == null)
            {
                Reset();
                return state;
            }

            double maxCurl = 0;
            for (int f = 0; f < 5; f++) maxCurl = Math.Max(maxCurl, shape.curl[f]);
            double minOtherCurl = Math.Min(shape.curl[2], Math.Min(shape.curl[3], shape.curl[4]));
            double indexPinch = shape.pinch[0];

            state = Step(state, HandGesture.Pinch, indexPinch >= s.pinchOn, indexPinch <= s.pinchOff);
            state = Step(state, HandGesture.Grip, shape.grip >= s.gripOn, shape.grip <= s.gripOff);
            state = Step(state, HandGesture.Open,
                maxCurl <= s.openMaxCurl && indexPinch <= s.openMaxCurl,
                maxCurl > s.openRelease || indexPinch > s.openRelease);
            state = Step(state, HandGesture.Point,
                shape.curl[1] <= s.pointExtendedMax && minOtherCurl >= s.pointCurledMin,
                shape.curl[1] > s.pointExtendedRelease || minOtherCurl < s.pointCurledRelease);

            state = Step(state, HandGesture.ThumbMiddle,
                shape.pinch[1] >= s.pinchOn && indexPinch <= s.otherPinchIndexMax,
                shape.pinch[1] <= s.pinchOff || indexPinch > s.otherPinchIndexRelease);
            state = Step(state, HandGesture.ThumbRing,
                shape.pinch[2] >= s.pinchOn && indexPinch <= s.otherPinchIndexMax,
                shape.pinch[2] <= s.pinchOff || indexPinch > s.otherPinchIndexRelease);
            state = Step(state, HandGesture.ThumbLittle,
                shape.pinch[3] >= s.pinchOn && indexPinch <= s.otherPinchIndexMax,
                shape.pinch[3] <= s.pinchOff || indexPinch > s.otherPinchIndexRelease);

            for (int i = 0; i < GestureBits; i++)
            {
                var g = (HandGesture)(1 << i);
                held[i] = (state & g) != 0 ? held[i] + Math.Max(0, dt) : 0;
            }
            return state;
        }

        static HandGesture Step(HandGesture state, HandGesture g, bool on, bool off)
        {
            bool active = (state & g) != 0;
            if (active && off) active = false;
            else if (!active && on) active = true;
            return active ? state | g : state & ~g;
        }

        static int BitIndex(HandGesture g)
        {
            int v = (int)g;
            if (v == 0 || (v & (v - 1)) != 0) return -1;
            int i = 0;
            while ((v >>= 1) != 0) i++;
            return i < GestureBits ? i : -1;
        }
    }

    public enum TeleopAction
    {
        None = 0,
        ToggleClutch = 1,
        CycleArm = 2,
        SwapArms = 3,
        CalibrateOpen = 4,
        CalibratePinch = 5,
        Home = 6,
        ToggleCamera = 7,
    }

    [Serializable]
    public class GestureBinding
    {
        public HandGesture gesture = HandGesture.ThumbLittle;
        public TeleopAction action = TeleopAction.CycleArm;
        public double holdSeconds = 0.6;
        public bool leftHand = true;
        public bool rightHand = true;

        public GestureBinding()
        {
        }

        public GestureBinding(HandGesture gesture, TeleopAction action, double holdSeconds)
        {
            this.gesture = gesture;
            this.action = action;
            this.holdSeconds = holdSeconds;
        }

        public bool AppliesTo(HandSide side) => side == HandSide.Left ? leftHand : rightHand;
    }

    // fires each binding once per hold, re arms when the gesture is let go
    public sealed class GestureActionTrigger
    {
        readonly List<bool> fired = new List<bool>();

        public void Reset() => fired.Clear();

        public void Update(HandSide side, GestureRecognizer recognizer, IList<GestureBinding> bindings, List<TeleopAction> output)
        {
            if (bindings == null) return;
            while (fired.Count < bindings.Count) fired.Add(false);
            for (int i = 0; i < bindings.Count; i++)
            {
                GestureBinding b = bindings[i];
                if (b == null || b.action == TeleopAction.None || !b.AppliesTo(side) || !recognizer.Has(b.gesture))
                {
                    fired[i] = false;
                    continue;
                }
                if (!fired[i] && recognizer.HeldSeconds(b.gesture) >= b.holdSeconds)
                {
                    fired[i] = true;
                    output.Add(b.action);
                }
            }
        }
    }
}
