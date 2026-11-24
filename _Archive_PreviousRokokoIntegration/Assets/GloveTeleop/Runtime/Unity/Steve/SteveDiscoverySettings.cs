using System;

namespace GloveTeleop.Unity
{
    [Serializable]
    public class SteveDiscoverySettings
    {
        // display 1 in steve, the right eye of the high resolution stereo viewer on the ecm
        public string viewCameraName = "CameraR_ECM";
        public string[] cameraArmPrefixes = { "ecm" };

        // while a glove drives an arm its rosSharp JointStateWriters are switched off so a stray ros
        // message cannot fight it, and steve's StabilizeInsertionLink nudge is not needed with absolute writes
        public bool takeOverRosJointWriters = true;
        public bool disableInsertionStabilizer = true;

        public string jawComponentType = "JointJawSubscriber";
        public string jawFieldName = "jawPosition";
        public bool readJointLimitsFromScene = true;
        public float revoluteMaxVelocity = 6f;
        public float prismaticMaxVelocity = 0.6f;

        public bool useStevePedalClutch = true;
        public string pedalClutchType = "PedalClutchSubscriber";
    }
}
