// RokokoGrabProviderBridge.cs
// MonoBehaviour that runs every frame to:
//   1. In ROKOKO mode: push glove grip/pinch into RokokoGrabProvider for each arm binding.
//   2. In ROS mode:    push JointJawSubscriber.jawPosition into RokokoGrabProvider.
// This keeps all STEVE interaction scripts (IsPinchable, IsPinchableDuo, etc.)
// working regardless of input mode — they just read from RokokoGrabProvider.
//
// Attach to: the ROBOT root GameObject alongside JointJawSubscriber.

using UnityEngine;
using STEVE.Rokoko;

namespace RosSharp.RosBridgeClient
{
    /// <summary>
    /// Every frame, writes the active input source's jaw state into
    /// <see cref="RokokoGrabProvider"/> so all STEVE interaction scripts
    /// can read a unified signal.
    /// </summary>
    public class RokokoGrabProviderBridge : MonoBehaviour
    {
        [Header("References")]
        [Tooltip("The RokokoPSMController in the scene")]
        public RokokoPSMController rokokoController;

        [Tooltip("PSM1 JointJawSubscriber (on PSM_TIP or nearest jaw object)")]
        public JointJawSubscriber jawSubscriberPSM1;

        [Tooltip("PSM2 JointJawSubscriber")]
        public JointJawSubscriber jawSubscriberPSM2;

        [Header("Threshold used in ROS mode")]
        [Tooltip("jawPosition below this (in radians) is treated as gripping")]
        public float rosGripThreshold = -1.5f;

        private void Start()
        {
            // Auto-find if not assigned
            if (rokokoController == null)
                rokokoController = FindAnyObjectByType<RokokoPSMController>();

            if (jawSubscriberPSM1 == null)
            {
                var tip1 = GameObject.Find("PSM_TIP");
                if (tip1 != null) jawSubscriberPSM1 = tip1.GetComponent<JointJawSubscriber>();
            }
            if (jawSubscriberPSM2 == null)
            {
                var tip2 = GameObject.Find("PSM_TIP2");
                if (tip2 != null) jawSubscriberPSM2 = tip2.GetComponent<JointJawSubscriber>();
            }
        }

        private void Update()
        {
            bool rokokoActive = rokokoController != null && rokokoController.rokokoModeActive;

            if (rokokoActive)
                PushRokokoState();
            else
                PushROSState();
        }

        // ------------------------------------------------------------------ //
        // Rokoko → provider                                                    //
        // ------------------------------------------------------------------ //

        private void PushRokokoState()
        {
            if (rokokoController == null) return;

            var proc = rokokoController.GetComponent<RokokoGloveInputProcessor>();
            if (proc == null) return;

            var data = proc.LatestFrame;

            // Walk the bindings list to know which PSM each hand controls
            foreach (var binding in rokokoController.armBindings)
            {
                if (!binding.isActive) continue;

                GloveHandData hand = binding.isLeftHand
                    ? data.leftHand
                    : data.rightHand;

                float closure = Mathf.Max(hand.gripValue, hand.pinchValue);

                switch (binding.targetSlot)
                {
                    case PSMSlot.PSM1:
                        RokokoGrabProvider.SetPSM1Rokoko(closure, hand.isGripping, hand.isPinching);
                        break;
                    case PSMSlot.PSM2:
                        RokokoGrabProvider.SetPSM2Rokoko(closure, hand.isGripping, hand.isPinching);
                        break;
                    case PSMSlot.PSM3:
                        RokokoGrabProvider.SetPSM3Rokoko(closure, hand.isGripping, hand.isPinching);
                        break;
                    case PSMSlot.PSM4:
                        RokokoGrabProvider.SetPSM4Rokoko(closure, hand.isGripping, hand.isPinching);
                        break;
                }
            }
        }

        // ------------------------------------------------------------------ //
        // ROS → provider                                                       //
        // ------------------------------------------------------------------ //

        private void PushROSState()
        {
            if (jawSubscriberPSM1 != null)
                RokokoGrabProvider.SetPSM1FromROS(jawSubscriberPSM1.jawPosition, rosGripThreshold);

            if (jawSubscriberPSM2 != null)
                RokokoGrabProvider.SetPSM2FromROS(jawSubscriberPSM2.jawPosition, rosGripThreshold);
        }
    }
}
