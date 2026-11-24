// RokokoInputModeManager.cs
// Scene-level manager that co-ordinates the Rokoko input mode with the existing
// STEVE ROS subscriber pipeline.  When switching to Rokoko mode, it disables
// the JointStateSubscriber & JointJawSubscriber so they don't fight for control.
// When reverting to ROS mode, it re-enables them.
//
// This script also forwards Rokoko grip/pinch values to the existing
// JawMapper and IsPinchable components so the rest of the STEVE logic
// (task completion checks, color feedback, etc.) continues to work unchanged.
//
// Attach to: any persistent scene object (e.g. the Manager/GameManager).

using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;

namespace STEVE.Rokoko
{
    /// <summary>
    /// Co-ordinates ROS subscribers and Rokoko input so they don't conflict.
    /// Also bridges Rokoko gesture output into STEVE's existing jaw / pinch pipeline.
    /// </summary>
    public class RokokoInputModeManager : MonoBehaviour
    {
        // ================================================================== //
        // Inspector                                                            //
        // ================================================================== //

        [Header("References")]
        public RokokoPSMController  rokokoController;
        public RokokoGloveInputProcessor gloveProcessor;

        [Header("ROS Subscriber GameObjects to disable in Rokoko mode")]
        [Tooltip("Drag in the JointStateSubscriber, JointJawSubscriber GameObjects here.")]
        public List<Behaviour> rosSubscribersToDisable = new List<Behaviour>();

        [Header("Jaw Target Scripts (JawMapper & JointJawSubscriber)")]
        [Tooltip("JawMapper for PSM1 jaw")]
        public MonoBehaviour jawMapperPSM1;
        [Tooltip("JawMapper for PSM2 jaw")]
        public MonoBehaviour jawMapperPSM2;
        [Tooltip("JointJawSubscriber for PSM1 (on PSM_TIP)")]
        public RosSharp.RosBridgeClient.JointJawSubscriber jawSubscriberPSM1;
        [Tooltip("JointJawSubscriber for PSM2 (on PSM_TIP2)")]
        public RosSharp.RosBridgeClient.JointJawSubscriber jawSubscriberPSM2;

        [Header("Events")]
        public UnityEvent onSwitchToRokoko;
        public UnityEvent onSwitchToROS;

        // ================================================================== //
        // State                                                                //
        // ================================================================== //

        private bool _lastRokokoActive = false;

        // Cached reference to the static jaw angle fields via reflection
        // (avoids hard-coded dependency on JawMapper.cs internals)
        private System.Reflection.FieldInfo _jawAngleField;

        // ================================================================== //
        // Unity lifecycle                                                      //
        // ================================================================== //

        private void Start()
        {
            // Auto-find if not set
            if (rokokoController == null)
                rokokoController = FindAnyObjectByType<RokokoPSMController>();
            if (gloveProcessor == null && rokokoController != null)
                gloveProcessor = rokokoController.GetComponent<RokokoGloveInputProcessor>();

            ApplyCurrentMode();
            _lastRokokoActive = rokokoController != null && rokokoController.rokokoModeActive;
        }

        private void Update()
        {
            if (rokokoController == null) return;

            bool currentlyRokoko = rokokoController.rokokoModeActive;

            // Detect mode change
            if (currentlyRokoko != _lastRokokoActive)
            {
                ApplyCurrentMode();
                _lastRokokoActive = currentlyRokoko;
            }

            // Forward Rokoko gestures into the STEVE jaw pipeline
            if (currentlyRokoko && gloveProcessor != null)
                ForwardGestureToSTEVEPipeline();
        }

        // ================================================================== //
        // Mode switching                                                       //
        // ================================================================== //

        public void SetRokokoMode(bool enable)
        {
            if (rokokoController != null)
                rokokoController.rokokoModeActive = enable;
            ApplyCurrentMode();
            _lastRokokoActive = enable;
        }

        public void ApplyCurrentMode()
        {
            bool rokokoMode = rokokoController != null && rokokoController.rokokoModeActive;

            // Enable / disable ROS subscribers
            foreach (var sub in rosSubscribersToDisable)
            {
                if (sub != null)
                    sub.enabled = !rokokoMode;
            }

            if (rokokoMode)
            {
                Debug.Log("[InputModeManager] Switched to ROKOKO GLOVE mode.");
                onSwitchToRokoko?.Invoke();
            }
            else
            {
                Debug.Log("[InputModeManager] Switched to ROS/dVRK mode.");
                onSwitchToROS?.Invoke();
            }
        }

        // ================================================================== //
        // Bridge Rokoko gestures → STEVE jaw/pinch                            //
        // ================================================================== //

        /// <summary>
        /// Reads glove grip/pinch and writes them into JointJawSubscriber and JawMapper
        /// so all STEVE task interaction scripts (IsPinchable, IsPinchableDuo) work immediately.
        /// </summary>
        private void ForwardGestureToSTEVEPipeline()
        {
            GloveFrameData data = gloveProcessor.LatestFrame;

            // Auto-discover jaw subscribers if null
            if (jawSubscriberPSM1 == null)
            {
                var tip1 = GameObject.Find("PSM_TIP");
                if (tip1 != null) jawSubscriberPSM1 = tip1.GetComponent<RosSharp.RosBridgeClient.JointJawSubscriber>();
            }
            if (jawSubscriberPSM2 == null)
            {
                var tip2 = GameObject.Find("PSM_TIP2");
                if (tip2 != null) jawSubscriberPSM2 = tip2.GetComponent<RosSharp.RosBridgeClient.JointJawSubscriber>();
            }

            // PSM1 is controlled by Right hand
            if (data.rightHand.hasData && jawSubscriberPSM1 != null)
            {
                float closureR = Mathf.Max(data.rightHand.gripValue, data.rightHand.pinchValue);
                if (data.rightHand.isPinching && closureR < 0.45f) closureR = 0.55f;
                if (data.rightHand.isGripping && closureR < 0.60f) closureR = 0.85f;
                jawSubscriberPSM1.jawPosition = Mathf.Lerp(0f, -3.2f, closureR);
            }

            // PSM2 is controlled by Left hand
            if (data.leftHand.hasData && jawSubscriberPSM2 != null)
            {
                float closureL = Mathf.Max(data.leftHand.gripValue, data.leftHand.pinchValue);
                if (data.leftHand.isPinching && closureL < 0.45f) closureL = 0.55f;
                if (data.leftHand.isGripping && closureL < 0.60f) closureL = 0.85f;
                jawSubscriberPSM2.jawPosition = Mathf.Lerp(0f, -3.2f, closureL);
            }

            // Optional fallback to any custom JawMapper components
            TrySetJawAngle(jawMapperPSM1, data.rightHand.gripValue, data.rightHand.pinchValue);
            TrySetJawAngle(jawMapperPSM2, data.leftHand.gripValue,  data.leftHand.pinchValue);
        }

        private void TrySetJawAngle(MonoBehaviour jawMapper, float grip, float pinch)
        {
            if (jawMapper == null) return;

            // Try to set a public float field named 'jawAngle' or 'angle'
            // This is intentionally flexible so it works with whatever JawMapper looks like.
            System.Type t = jawMapper.GetType();
            foreach (string fieldName in new[] { "jawAngle", "angle", "openAngle" })
            {
                var field = t.GetField(fieldName, System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
                if (field != null && field.FieldType == typeof(float))
                {
                    // Use pinch if pinching, else use grip
                    float closure = Mathf.Max(grip, pinch);
                    field.SetValue(jawMapper, closure);
                    return;
                }
            }

            // Fall back: look for a property
            foreach (string propName in new[] { "JawAngle", "Angle", "Closure" })
            {
                var prop = t.GetProperty(propName, System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
                if (prop != null && prop.PropertyType == typeof(float) && prop.CanWrite)
                {
                    float closure = Mathf.Max(grip, pinch);
                    prop.SetValue(jawMapper, closure);
                    return;
                }
            }
        }
    }
}
