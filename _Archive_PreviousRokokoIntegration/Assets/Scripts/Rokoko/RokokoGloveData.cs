// RokokoGloveData.cs
// Shared data structures for the Rokoko Smartglove → STEVE integration.
// Stores per-hand joint rotations and derived gesture values (grip, pinch, etc.)
// that downstream systems (PSM arm driver, UI) can poll each frame.

using UnityEngine;

namespace STEVE.Rokoko
{
    /// <summary>
    /// All finger / wrist data extracted from one Rokoko Smartglove for a single hand.
    /// Rotations are in world-space as delivered by Rokoko Studio JSON v3.
    /// </summary>
    [System.Serializable]
    public class GloveHandData
    {
        // --- Wrist ---
        public Quaternion wristRotation   = Quaternion.identity;
        public Vector3    wristPosition   = Vector3.zero;

        // --- Thumb ---
        public Quaternion thumbProximal     = Quaternion.identity;
        public Quaternion thumbIntermediate = Quaternion.identity;
        public Quaternion thumbDistal       = Quaternion.identity;

        // --- Index ---
        public Quaternion indexProximal     = Quaternion.identity;
        public Quaternion indexIntermediate = Quaternion.identity;
        public Quaternion indexDistal       = Quaternion.identity;

        // --- Middle ---
        public Quaternion middleProximal     = Quaternion.identity;
        public Quaternion middleIntermediate = Quaternion.identity;
        public Quaternion middleDistal       = Quaternion.identity;

        // --- Ring ---
        public Quaternion ringProximal     = Quaternion.identity;
        public Quaternion ringIntermediate = Quaternion.identity;
        public Quaternion ringDistal       = Quaternion.identity;

        // --- Little / Pinky ---
        public Quaternion littleProximal     = Quaternion.identity;
        public Quaternion littleIntermediate = Quaternion.identity;
        public Quaternion littleDistal       = Quaternion.identity;

        // --- Fingertip Positions (when available from Rokoko forward kinematics) ---
        public Vector3 thumbTipPosition = Vector3.zero;
        public Vector3 indexTipPosition = Vector3.zero;

        // --- Per-finger Curl / Fold Metrics (0 = flat open, 1 = fully curled knuckle fold) ---
        public float thumbCurl  = 0f;
        public float indexCurl  = 0f;
        public float middleCurl = 0f;
        public float ringCurl   = 0f;
        public float littleCurl = 0f;

        // ------------------------------------------------------------------ //
        // Derived gesture values (0 = open / released, 1 = closed / engaged)  //
        // ------------------------------------------------------------------ //

        /// <summary>
        /// Overall grip: average curl of all fingers curling into a fist / power grab.
        /// 0 = fully open flat hand, 1 = tight fist.
        /// </summary>
        public float gripValue = 0f;

        /// <summary>
        /// Pinch: precision tip-to-tip pinch between index and thumb.
        /// Evaluates thumb and index flexion while middle/ring/pinky remain open.
        /// </summary>
        public float pinchValue = 0f;

        /// <summary>True when gripValue exceeds the grip-closed threshold.</summary>
        public bool isGripping = false;

        /// <summary>True when pinchValue exceeds the pinch threshold.</summary>
        public bool isPinching = false;

        /// <summary>Whether valid data has been received at least once this session.</summary>
        public bool hasData = false;
    }

    /// <summary>
    /// Combined left + right glove data for a single actor frame.
    /// </summary>
    [System.Serializable]
    public class GloveFrameData
    {
        public GloveHandData leftHand  = new GloveHandData();
        public GloveHandData rightHand = new GloveHandData();
    }
}
