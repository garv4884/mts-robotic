using System.Collections.Generic;

namespace GloveTeleop
{
    public sealed class HandStatus
    {
        public bool hasData;
        public bool tracked;
        public double sampleAge;
        public double sampleRate;
        public string arm;
        public ChannelState channel;
        public bool clutched;
        public double closure;
        public double jaw;
        public bool grasping;
        public bool jawWaitingForMatch;
        public HandGesture gestures;
        public double positionErrorMm;
        public double rotationErrorDeg;
        public bool atLimit;
        public double driftDegPerSecond;
        public long rejectedSamples;
        public bool usedFingertips;
        public bool calibratedOpen;
        public bool calibratedPinch;
    }

    public sealed class TeleopStatus
    {
        public bool enabled;
        public TrackingMode mode;
        public TranslationSource translation;
        public double motionScale;
        public bool cameraMode;
        public bool homing;
        public double operatorYawDegrees;
        public string cameraArm;
        public readonly List<string> instruments = new List<string>();
        public readonly HandStatus left = new HandStatus();
        public readonly HandStatus right = new HandStatus();

        public HandStatus Hand(HandSide side) => side == HandSide.Left ? left : right;
    }
}
