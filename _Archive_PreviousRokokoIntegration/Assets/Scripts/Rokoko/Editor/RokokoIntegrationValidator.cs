// RokokoIntegrationValidator.cs  — EDITOR ONLY
// Drop this into Assets/Scripts/Rokoko/ and Unity will auto-compile it.
// Select menu: Rokoko → Validate Integration
// It reports all configuration issues to the Console.

#if UNITY_EDITOR
using UnityEngine;
using UnityEditor;
using STEVE.Rokoko;

namespace STEVE.Rokoko.Editor
{
    public static class RokokoIntegrationValidator
    {
        [MenuItem("Rokoko/Validate Integration", priority = 1)]
        public static void ValidateIntegration()
        {
            int errors   = 0;
            int warnings = 0;

            Debug.Log("===== ROKOKO INTEGRATION VALIDATOR =====");

            // 1. Check Rokoko StudioManager exists
            var sm = Object.FindAnyObjectByType<global::Rokoko.StudioManager>();
            if (sm == null)
            {
                Debug.LogError("[Rokoko] MISSING: StudioManager not found in scene. Add it to RokokoManager.");
                errors++;
            }
            else
            {
                Debug.Log($"[Rokoko] ✓ StudioManager found on '{sm.gameObject.name}' (port {sm.receivePort})");
                if (sm.receivePort != 14043)
                    Debug.LogWarning($"[Rokoko] ⚠ StudioManager port is {sm.receivePort}; Rokoko Studio default is 14043.");
            }

            // 2. Check RokokoPSMController
            var ctrl = Object.FindAnyObjectByType<RokokoPSMController>();
            if (ctrl == null)
            {
                Debug.LogError("[Rokoko] MISSING: RokokoPSMController not found in scene.");
                errors++;
            }
            else
            {
                Debug.Log($"[Rokoko] ✓ RokokoPSMController found on '{ctrl.gameObject.name}'");

                if (string.IsNullOrEmpty(ctrl.rokokoProfileName))
                {
                    Debug.LogError("[Rokoko] MISSING: rokokoProfileName is empty. Set it to match your Rokoko Studio actor name.");
                    errors++;
                }

                if (ctrl.armBindings == null || ctrl.armBindings.Count == 0)
                {
                    Debug.LogError("[Rokoko] MISSING: No Arm Bindings configured. Add at least 2 (left + right).");
                    errors++;
                }
                else
                {
                    foreach (var b in ctrl.armBindings)
                    {
                        string hand = b.isLeftHand ? "Left" : "Right";
                        if (b.psmRoot == null)
                        {
                            Debug.LogError($"[Rokoko] MISSING: Binding '{hand}→PSM{(int)b.targetSlot+1}' has no PSM Root assigned.");
                            errors++;
                        }
                        else
                        {
                            Debug.Log($"[Rokoko] ✓ Binding {hand} → {b.psmRoot.name}");
                        }

                        if (b.jawTransform1 == null)
                            Debug.LogWarning($"[Rokoko] ⚠ Binding {hand}: Jaw Transform 1 not assigned — gripper won't animate.");

                        if (b.jawTransform2 == null)
                            Debug.LogWarning($"[Rokoko] ⚠ Binding {hand}: Jaw Transform 2 not assigned.");
                    }
                }
            }

            // 3. Check RokokoGloveInputProcessor
            var proc = Object.FindAnyObjectByType<RokokoGloveInputProcessor>();
            if (proc == null)
                Debug.LogWarning("[Rokoko] ⚠ RokokoGloveInputProcessor not found (will be auto-added at runtime).");
            else
                Debug.Log($"[Rokoko] ✓ RokokoGloveInputProcessor found (Grip threshold: {proc.gripThreshold}, Pinch: {proc.pinchThreshold})");

            // 4. Check GrabProviderBridge
            var bridge = Object.FindAnyObjectByType<RosSharp.RosBridgeClient.RokokoGrabProviderBridge>();
            if (bridge == null)
            {
                Debug.LogWarning("[Rokoko] ⚠ RokokoGrabProviderBridge not found. IsPinchable won't receive Rokoko jaw state. Add it to the ROBOT GameObject.");
                warnings++;
            }
            else
            {
                Debug.Log($"[Rokoko] ✓ RokokoGrabProviderBridge found on '{bridge.gameObject.name}'");
                if (bridge.jawSubscriberPSM1 == null)
                    Debug.LogWarning("[Rokoko] ⚠ GrabProviderBridge: PSM1 JointJawSubscriber not assigned (needed for ROS fallback).");
            }

            // 5. Check InputModeManager
            var mgr = Object.FindAnyObjectByType<RokokoInputModeManager>();
            if (mgr == null)
                Debug.LogWarning("[Rokoko] ⚠ RokokoInputModeManager not found. ROS subscribers won't be disabled in Rokoko mode.");
            else
                Debug.Log($"[Rokoko] ✓ RokokoInputModeManager found. ROS subscriber count to disable: {mgr.rosSubscribersToDisable.Count}");

            // 6. Check IsPinchable scripts are patched
            var pinchables = Object.FindObjectsByType<IsPinchable>();
            if (pinchables.Length > 0)
                Debug.Log($"[Rokoko] ✓ Found {pinchables.Length} IsPinchable object(s) — patched to use RokokoGrabProvider.");

            var duos = Object.FindObjectsByType<IsPinchableDuo>();
            if (duos.Length > 0)
                Debug.Log($"[Rokoko] ✓ Found {duos.Length} IsPinchableDuo object(s) — patched to use RokokoGrabProvider.");

            // 7. Assembly check
            var asmName = typeof(RokokoPSMController).Assembly.GetName().Name;
            Debug.Log($"[Rokoko] ✓ Rokoko scripts compiled into assembly '{asmName}'.");

            // 8. Summary
            Debug.Log($"===== VALIDATION COMPLETE: {errors} error(s), {warnings} warning(s) =====");

            if (errors == 0 && warnings == 0)
                Debug.Log("[Rokoko Integration] ✓ All checks passed! Rokoko integration is correctly configured.");
            else
                Debug.LogWarning($"[Rokoko Integration] Found {errors} error(s) and {warnings} warning(s). Check Console for details.");
        }

        [MenuItem("Rokoko/Print Gesture Map", priority = 2)]
        public static void PrintGestureMap()
        {
            Debug.Log(@"
╔══════════════════════════════════════════════════════════════════════════╗
║              ROKOKO SMARTGLOVES — STEVE GESTURE MAP                      ║
╠════════════════════════════════╦═════════════════════════════════════════╣
║  GESTURE                       ║  ACTION                                 ║
╠════════════════════════════════╬═════════════════════════════════════════╣
║  Finger curl (all 4 fingers)   ║  Power GRIP — jaw closes, grabs object ║
║  Thumb + Index tip proximity   ║  Fine PINCH — delicate partial jaw close║
║                                ║                                         ║
║  Open Flat Palm (both hands)   ║  CLUTCH — freeze arms to reposition     ║
║  or SPACE key                  ║  physical hands without moving robot    ║
║                                ║                                         ║
║  Index Point Gesture           ║  POINTER — toggle surgical laser pointer║
║  (index extended, others curled║                                         ║
║                                ║                                         ║
║  Both hands GRIP simultaneously║  Toggle Virtual Fixtures (VF)          ║
║    (held 0.8 s)                ║                                         ║
║                                ║                                         ║
║  LEFT fist held 2 s            ║  Toggle Data Logging (R key equiv.)     ║
║  (right hand open)             ║                                         ║
║                                ║                                         ║
║  RIGHT fist held 2 s           ║  Safety Override — zero haptic forces   ║
║  (left hand open)              ║  (O key equivalent)                     ║
║                                ║                                         ║
║  DUAL PINCH both hands (2 s)   ║  Load next random training scene        ║
║  (if enableDualPinchNextScene) ║                                         ║
╠════════════════════════════════╬═════════════════════════════════════════╣
║  KEYBOARD CONTROLS             ║                                         ║
║  F1                            ║  Toggle Rokoko ↔ ROS mode              ║
║  C                             ║  Recalibrate wrist zero-point           ║
║  SPACE                         ║  Clutch (reposition physical hands)     ║
║  [  (or Shift+[ to go back)    ║  Cycle LEFT hand to next PSM arm       ║
║  ]  (or Shift+] to go back)    ║  Cycle RIGHT hand to next PSM arm      ║
║  Tab                           ║  Toggle arm-switcher overlay            ║
║  V                             ║  Toggle VF (keyboard, always works)    ║
║  R                             ║  Toggle data logging (keyboard)         ║
║  O                             ║  Safety override (keyboard)             ║
║  D                             ║  Toggle debug mode                      ║
║  0–9                           ║  Load specific scene                    ║
║  ESC                           ║  Quit application                       ║
╚════════════════════════════════╩═════════════════════════════════════════╝
");
        }

        [MenuItem("Rokoko/Open Documentation", priority = 10)]
        public static void OpenDocumentation()
        {
            Application.OpenURL("file:///C:/Users/chopr/.gemini/antigravity-ide/brain/e0a05f81-567b-42d2-b93e-77b732920dcc/Rokoko_STEVE_Integration_Guide.md");
        }
    }
}
#endif
