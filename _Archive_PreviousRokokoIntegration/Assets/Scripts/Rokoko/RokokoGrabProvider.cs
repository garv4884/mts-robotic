// RokokoGrabProvider.cs
// Static singleton that acts as the single source of truth for jaw/pinch state.
// Both the ROS pipeline (JointJawSubscriber) and the Rokoko pipeline
// (RokokoPSMController) write into this class.
// IsPinchable, IsPinchableDuo, and any other STEVE interaction scripts
// read from here — so the rest of the codebase is UNMODIFIED yet works
// correctly with either input source.
//
// Attach ONE instance to the ROBOT root (or any persistent GameObject).

using UnityEngine;

namespace STEVE.Rokoko
{
    /// <summary>
    /// Per-arm jaw state that any STEVE script can query without knowing
    /// whether the data comes from ROS or Rokoko gloves.
    /// </summary>
    public static class RokokoGrabProvider
    {
        // ------------------------------------------------------------------ //
        // PSM1 (typically left glove / right arm in dVRK convention)         //
        // ------------------------------------------------------------------ //

        /// <summary>
        /// Jaw closure [0 = fully open, 1 = fully closed].
        /// Written by ROS subscriber or Rokoko PSM controller.
        /// </summary>
        public static float PSM1JawClosure { get; private set; } = 0f;

        /// <summary>
        /// True when PSM1 jaw is considered "gripping" (power grip).
        /// Threshold is configurable via <see cref="RokokoGrabProviderBridge"/>.
        /// </summary>
        public static bool PSM1IsGripping { get; private set; } = false;

        /// <summary>True when PSM1 is performing a fine pinch gesture.</summary>
        public static bool PSM1IsPinching { get; private set; } = false;

        /// <summary>
        /// Raw jaw position in radians — compatible with the original
        /// JointJawSubscriber.jawPosition field (negative = closed).
        /// Set from ROS in ROS mode; synthesised from closure in Rokoko mode.
        /// </summary>
        public static float PSM1JawPosition { get; private set; } = 0f;

        // ------------------------------------------------------------------ //
        // PSM2                                                                 //
        // ------------------------------------------------------------------ //

        public static float PSM2JawClosure  { get; private set; } = 0f;
        public static bool  PSM2IsGripping  { get; private set; } = false;
        public static bool  PSM2IsPinching  { get; private set; } = false;
        public static float PSM2JawPosition { get; private set; } = 0f;

        // ------------------------------------------------------------------ //
        // PSM3 / PSM4 (multi-arm scenes)                                      //
        // ------------------------------------------------------------------ //

        public static float PSM3JawClosure  { get; private set; } = 0f;
        public static bool  PSM3IsGripping  { get; private set; } = false;
        public static bool  PSM3IsPinching  { get; private set; } = false;
        public static float PSM3JawPosition { get; private set; } = 0f;

        public static float PSM4JawClosure  { get; private set; } = 0f;
        public static bool  PSM4IsGripping  { get; private set; } = false;
        public static bool  PSM4IsPinching  { get; private set; } = false;
        public static float PSM4JawPosition { get; private set; } = 0f;

        // ------------------------------------------------------------------ //
        // Write methods (called by both ROS and Rokoko pipelines)             //
        // ------------------------------------------------------------------ //

        /// <summary>Update PSM1 state from Rokoko gesture values.</summary>
        public static void SetPSM1Rokoko(float closure, bool gripping, bool pinching)
        {
            PSM1JawClosure  = closure;
            PSM1IsGripping  = gripping;
            PSM1IsPinching  = pinching;
            // Synthesise a negative radian value matching JointJawSubscriber convention:
            // fully open = 0 rad, fully closed = -2.0 rad (typical dVRK range)
            PSM1JawPosition = gripping || pinching ? -2.0f * closure : 0f;
        }

        /// <summary>Update PSM2 state from Rokoko gesture values.</summary>
        public static void SetPSM2Rokoko(float closure, bool gripping, bool pinching)
        {
            PSM2JawClosure  = closure;
            PSM2IsGripping  = gripping;
            PSM2IsPinching  = pinching;
            PSM2JawPosition = gripping || pinching ? -2.0f * closure : 0f;
        }

        /// <summary>Update PSM3 state from Rokoko gesture values.</summary>
        public static void SetPSM3Rokoko(float closure, bool gripping, bool pinching)
        {
            PSM3JawClosure  = closure;
            PSM3IsGripping  = gripping;
            PSM3IsPinching  = pinching;
            PSM3JawPosition = gripping || pinching ? -2.0f * closure : 0f;
        }

        /// <summary>Update PSM4 state from Rokoko gesture values.</summary>
        public static void SetPSM4Rokoko(float closure, bool gripping, bool pinching)
        {
            PSM4JawClosure  = closure;
            PSM4IsGripping  = gripping;
            PSM4IsPinching  = pinching;
            PSM4JawPosition = gripping || pinching ? -2.0f * closure : 0f;
        }

        /// <summary>
        /// Update PSM1 state from ROS JointJawSubscriber.jawPosition.
        /// jawPosition is in radians; negative = closed.
        /// Only call this when ROS mode is active.
        /// </summary>
        public static void SetPSM1FromROS(float jawPosition, float gripThreshold = -1.5f)
        {
            PSM1JawPosition = jawPosition;
            float closure   = Mathf.Clamp01(-jawPosition / 2.0f);
            PSM1JawClosure  = closure;
            PSM1IsGripping  = jawPosition < gripThreshold;
            PSM1IsPinching  = false; // ROS doesn't distinguish pinch vs grip
        }

        /// <summary>Update PSM2 from ROS.</summary>
        public static void SetPSM2FromROS(float jawPosition, float gripThreshold = -1.5f)
        {
            PSM2JawPosition = jawPosition;
            float closure   = Mathf.Clamp01(-jawPosition / 2.0f);
            PSM2JawClosure  = closure;
            PSM2IsGripping  = jawPosition < gripThreshold;
            PSM2IsPinching  = false;
        }

        // ------------------------------------------------------------------ //
        // Convenience helpers                                                  //
        // ------------------------------------------------------------------ //

        /// <summary>
        /// Returns true if PSM1 is actively gripping or pinching — suitable
        /// as a direct replacement for the original
        ///   jawPosition &lt; -1.5f
        /// check in IsPinchable / IsPinchableDuo.
        /// </summary>
        public static bool PSM1IsClosing => PSM1IsGripping || PSM1IsPinching;

        /// <summary>Same for PSM2.</summary>
        public static bool PSM2IsClosing => PSM2IsGripping || PSM2IsPinching;

        public static bool PSM3IsClosing => PSM3IsGripping || PSM3IsPinching;
        public static bool PSM4IsClosing => PSM4IsGripping || PSM4IsPinching;

        /// <summary>Returns the jaw closure for a given slot index (1-based).</summary>
        public static bool IsClosing(int psmIndex) => psmIndex switch
        {
            1 => PSM1IsClosing,
            2 => PSM2IsClosing,
            3 => PSM3IsClosing,
            4 => PSM4IsClosing,
            _ => false
        };
    }
}
