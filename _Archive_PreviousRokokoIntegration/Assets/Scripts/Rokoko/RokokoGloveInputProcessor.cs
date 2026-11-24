// RokokoGloveInputProcessor.cs
// Bridges the Rokoko SDK (ActorFrame) → STEVE GloveFrameData.
// Attach this component to the same GameObject as (or a child of) the StudioManager.
// It listens for ActorFrame updates via the public UpdateFromActorFrame() method which
// RokokoPSMController calls after it receives data from StudioManager.

using Rokoko.Core;
using Rokoko.Helper;
using UnityEngine;

namespace STEVE.Rokoko
{
    /// <summary>
    /// Converts a Rokoko <see cref="ActorFrame"/> into a <see cref="GloveFrameData"/> struct
    /// and computes derived gesture values (grip, pinch) that the PSM arm driver consumes.
    /// </summary>
    public class RokokoGloveInputProcessor : MonoBehaviour
    {
        // ------------------------------------------------------------------ //
        // Inspector settings                                                   //
        // ------------------------------------------------------------------ //

        [Header("Gesture Thresholds")]
        [Tooltip("0–1: gripValue above this is treated as 'gripping' (power fist)")]
        [Range(0f, 1f)] public float gripThreshold  = 0.45f;

        [Tooltip("0–1: pinchValue above this is treated as 'pinching' (precision grasp)")]
        [Range(0f, 1f)] public float pinchThreshold = 0.38f;

        [Header("Sensitivity & Smoothing")]
        [Tooltip("Multiplier for knuckle curl sensitivity (1.0 = normal, 1.2 = more sensitive, 0.8 = less sensitive)")]
        [Range(0.5f, 2.0f)] public float curlSensitivity = 1.0f;

        [Tooltip("Exponential smoothing factor for rotation data. 1 = no smoothing.")]
        [Range(0.01f, 1f)] public float rotationSmoothing = 0.80f;

        [Tooltip("Exponential smoothing factor for grip / pinch scalar values.")]
        [Range(0.01f, 1f)] public float gestureSmoothing  = 0.75f;

        // ------------------------------------------------------------------ //
        // Public output — polled by RokokoPSMController                        //
        // ------------------------------------------------------------------ //

        /// <summary>Latest processed data for both hands.</summary>
        public GloveFrameData LatestFrame { get; private set; } = new GloveFrameData();

        // ------------------------------------------------------------------ //
        // Private state                                                        //
        // ------------------------------------------------------------------ //

        private GloveFrameData _prev = new GloveFrameData();

        // ------------------------------------------------------------------ //
        // Public API                                                           //
        // ------------------------------------------------------------------ //

        /// <summary>
        /// Called by RokokoPSMController each frame a new ActorFrame arrives.
        /// </summary>
        public void UpdateFromActorFrame(ActorFrame frame)
        {
            if (frame.body != null)
            {
                ProcessHand(frame.body, isLeft: true,  out LatestFrame.leftHand,  _prev.leftHand);
                ProcessHand(frame.body, isLeft: false, out LatestFrame.rightHand, _prev.rightHand);

                // Cache for next-frame smoothing
                _prev.leftHand  = LatestFrame.leftHand;
                _prev.rightHand = LatestFrame.rightHand;
            }
        }

        // ------------------------------------------------------------------ //
        // Private helpers                                                      //
        // ------------------------------------------------------------------ //

        private void ProcessHand(BodyFrame body, bool isLeft, out GloveHandData result, GloveHandData prev)
        {
            result = new GloveHandData();

            if (body == null)
            {
                result.hasData = false;
                return;
            }

            float s  = rotationSmoothing;
            float sg = gestureSmoothing;

            if (isLeft)
            {
                bool hasLeft = (body.leftHand.rotation.w != 0f || body.leftHand.rotation.x != 0f || body.leftHand.rotation.y != 0f || body.leftHand.rotation.z != 0f) ||
                               (body.leftThumbProximal.rotation.w != 0f || body.leftIndexProximal.rotation.w != 0f);
                if (!hasLeft)
                {
                    result.hasData = false;
                    return;
                }

                result.hasData = true;
                result.wristRotation       = Slerp(prev.wristRotation,       body.leftHand.rotation.ToQuaternion(),            s);
                result.wristPosition       = Vector3.Lerp(prev.wristPosition, body.leftHand.position.ToVector3(),               s);

                result.thumbProximal       = Slerp(prev.thumbProximal,       body.leftThumbProximal.rotation.ToQuaternion(),    s);
                result.thumbIntermediate   = Slerp(prev.thumbIntermediate,   body.leftThumbMedial.rotation.ToQuaternion(),      s);
                result.thumbDistal         = Slerp(prev.thumbDistal,         body.leftThumbDistal.rotation.ToQuaternion(),      s);

                result.indexProximal       = Slerp(prev.indexProximal,       body.leftIndexProximal.rotation.ToQuaternion(),    s);
                result.indexIntermediate   = Slerp(prev.indexIntermediate,   body.leftIndexMedial.rotation.ToQuaternion(),      s);
                result.indexDistal         = Slerp(prev.indexDistal,         body.leftIndexDistal.rotation.ToQuaternion(),      s);

                result.middleProximal      = Slerp(prev.middleProximal,      body.leftMiddleProximal.rotation.ToQuaternion(),   s);
                result.middleIntermediate  = Slerp(prev.middleIntermediate,  body.leftMiddleMedial.rotation.ToQuaternion(),     s);
                result.middleDistal        = Slerp(prev.middleDistal,        body.leftMiddleDistal.rotation.ToQuaternion(),     s);

                result.ringProximal        = Slerp(prev.ringProximal,        body.leftRingProximal.rotation.ToQuaternion(),     s);
                result.ringIntermediate    = Slerp(prev.ringIntermediate,    body.leftRingMedial.rotation.ToQuaternion(),       s);
                result.ringDistal          = Slerp(prev.ringDistal,          body.leftRingDistal.rotation.ToQuaternion(),       s);

                result.littleProximal      = Slerp(prev.littleProximal,      body.leftLittleProximal.rotation.ToQuaternion(),   s);
                result.littleIntermediate  = Slerp(prev.littleIntermediate,  body.leftLittleMedial.rotation.ToQuaternion(),     s);
                result.littleDistal        = Slerp(prev.littleDistal,        body.leftLittleDistal.rotation.ToQuaternion(),     s);

                result.thumbTipPosition    = body.leftThumbTip.position.ToVector3();
                result.indexTipPosition    = body.leftIndexTip.position.ToVector3();
            }
            else
            {
                bool hasRight = (body.rightHand.rotation.w != 0f || body.rightHand.rotation.x != 0f || body.rightHand.rotation.y != 0f || body.rightHand.rotation.z != 0f) ||
                                (body.rightThumbProximal.rotation.w != 0f || body.rightIndexProximal.rotation.w != 0f);
                if (!hasRight)
                {
                    result.hasData = false;
                    return;
                }

                result.hasData = true;
                result.wristRotation       = Slerp(prev.wristRotation,       body.rightHand.rotation.ToQuaternion(),            s);
                result.wristPosition       = Vector3.Lerp(prev.wristPosition, body.rightHand.position.ToVector3(),              s);

                result.thumbProximal       = Slerp(prev.thumbProximal,       body.rightThumbProximal.rotation.ToQuaternion(),   s);
                result.thumbIntermediate   = Slerp(prev.thumbIntermediate,   body.rightThumbMedial.rotation.ToQuaternion(),     s);
                result.thumbDistal         = Slerp(prev.thumbDistal,         body.rightThumbDistal.rotation.ToQuaternion(),     s);

                result.indexProximal       = Slerp(prev.indexProximal,       body.rightIndexProximal.rotation.ToQuaternion(),   s);
                result.indexIntermediate   = Slerp(prev.indexIntermediate,   body.rightIndexMedial.rotation.ToQuaternion(),     s);
                result.indexDistal         = Slerp(prev.indexDistal,         body.rightIndexDistal.rotation.ToQuaternion(),     s);

                result.middleProximal      = Slerp(prev.middleProximal,      body.rightMiddleProximal.rotation.ToQuaternion(),  s);
                result.middleIntermediate  = Slerp(prev.middleIntermediate,  body.rightMiddleMedial.rotation.ToQuaternion(),    s);
                result.middleDistal        = Slerp(prev.middleDistal,        body.rightMiddleDistal.rotation.ToQuaternion(),    s);

                result.ringProximal        = Slerp(prev.ringProximal,        body.rightRingProximal.rotation.ToQuaternion(),    s);
                result.ringIntermediate    = Slerp(prev.ringIntermediate,    body.rightRingMedial.rotation.ToQuaternion(),      s);
                result.ringDistal          = Slerp(prev.ringDistal,          body.rightRingDistal.rotation.ToQuaternion(),      s);

                result.littleProximal      = Slerp(prev.littleProximal,      body.rightLittleProximal.rotation.ToQuaternion(),  s);
                result.littleIntermediate  = Slerp(prev.littleIntermediate,  body.rightLittleMedial.rotation.ToQuaternion(),   s);
                result.littleDistal        = Slerp(prev.littleDistal,        body.rightLittleDistal.rotation.ToQuaternion(),   s);

                result.thumbTipPosition    = body.rightThumbTip.position.ToVector3();
                result.indexTipPosition    = body.rightIndexTip.position.ToVector3();
            }

            // ---- Compute individual finger knuckle folding (flexion) ----
            result.thumbCurl  = Mathf.Clamp01(ComputeThumbBend(result.wristRotation, result.thumbIntermediate, result.thumbDistal) * curlSensitivity);
            result.indexCurl  = Mathf.Clamp01(ComputeFingerBend(result.wristRotation, result.indexProximal, result.indexIntermediate, result.indexDistal) * curlSensitivity);
            result.middleCurl = Mathf.Clamp01(ComputeFingerBend(result.wristRotation, result.middleProximal, result.middleIntermediate, result.middleDistal) * curlSensitivity);
            result.ringCurl   = Mathf.Clamp01(ComputeFingerBend(result.wristRotation, result.ringProximal, result.ringIntermediate, result.ringDistal) * curlSensitivity);
            result.littleCurl = Mathf.Clamp01(ComputeFingerBend(result.wristRotation, result.littleProximal, result.littleIntermediate, result.littleDistal) * curlSensitivity);

            // ---- Grip: power grip / fist across all 4 fingers ----
            float rawGrip = (result.indexCurl * 0.30f) + (result.middleCurl * 0.30f) + (result.ringCurl * 0.20f) + (result.littleCurl * 0.20f);
            result.gripValue  = Mathf.Lerp(prev.gripValue, rawGrip, sg);
            result.isGripping = result.gripValue > gripThreshold;

            // ---- Pinch: precision grasp between thumb and index finger ----
            float rawPinch = ComputePinch(result);
            result.pinchValue  = Mathf.Lerp(prev.pinchValue, rawPinch, sg);

            // Pinch is true when pinch exceeds threshold AND it's not a full tight power fist
            result.isPinching  = (result.pinchValue > pinchThreshold) && (!result.isGripping || result.pinchValue >= result.gripValue);
        }

        /// <summary>
        /// Computes finger curl (0 = flat open, 1 = curled fist) using true relative knuckle bend angles,
        /// combining MCP (proximal to wrist), PIP (intermediate to proximal), and DIP (distal to intermediate).
        /// </summary>
        private float ComputeFingerBend(Quaternion wrist, Quaternion proximal, Quaternion intermediate, Quaternion distal)
        {
            float mcp = Quaternion.Angle(wrist, proximal);
            float pip = Quaternion.Angle(proximal, intermediate);
            float dip = Quaternion.Angle(intermediate, distal);

            float totalAngle = (mcp * 0.35f) + (pip * 0.45f) + (dip * 0.20f);
            return Mathf.Clamp01((totalAngle - 10f) / 70f);
        }

        private float ComputeThumbBend(Quaternion wrist, Quaternion intermediate, Quaternion distal)
        {
            float mp = Quaternion.Angle(wrist, intermediate);
            float ip = Quaternion.Angle(intermediate, distal);
            float total = (mp * 0.5f) + (ip * 0.5f);
            return Mathf.Clamp01((total - 10f) / 60f);
        }

        /// <summary>
        /// Pinch = precision tip-to-tip closure between thumb and index finger.
        /// Evaluates thumb/index convergence while differentiating from a full fist.
        /// </summary>
        private float ComputePinch(GloveHandData h)
        {
            // 1. Tip-to-tip distance if valid 3D positions exist from Rokoko Studio
            float tipPinch;
            if (h.thumbTipPosition.sqrMagnitude > 0.001f && h.indexTipPosition.sqrMagnitude > 0.001f)
            {
                float dist = Vector3.Distance(h.thumbTipPosition, h.indexTipPosition);
                // When touching: dist is 0.015m - 0.025m; when open: > 0.08m
                tipPinch = Mathf.Clamp01(1f - (dist - 0.018f) / 0.055f);
            }
            else
            {
                // Orientation fallback: distal vectors pointing toward each other
                Vector3 thumbTipFwd = h.thumbDistal * Vector3.forward;
                Vector3 indexTipFwd = h.indexDistal * Vector3.forward;
                float dotTips = Vector3.Dot(thumbTipFwd, indexTipFwd);
                tipPinch = Mathf.Clamp01((-dotTips + 1f) * 0.5f);
            }

            // 2. Index and thumb must both be flexing
            float thumbIndexFlex = Mathf.Min(h.indexCurl, h.thumbCurl);

            // 3. Other fingers (middle, ring, pinky) should be relatively open/relaxed during a precision pinch
            float otherFingersFold = (h.middleCurl + h.ringCurl + h.littleCurl) / 3f;

            float pinchScore = (tipPinch * 0.50f) + (thumbIndexFlex * 0.50f);

            // If other fingers are in a tight fist (> 0.70), this is a power grab, NOT a precision pinch!
            if (otherFingersFold > 0.70f)
            {
                pinchScore *= Mathf.Clamp01(1.6f - otherFingersFold);
            }
            else if (otherFingersFold < 0.45f && pinchScore > 0.25f)
            {
                // Precision bonus: index and thumb close while remaining fingers open
                pinchScore = Mathf.Clamp01(pinchScore * 1.25f);
            }

            return pinchScore;
        }

        private static Quaternion Slerp(Quaternion a, Quaternion b, float t) =>
            Quaternion.Slerp(a, b, t);
    }
}
