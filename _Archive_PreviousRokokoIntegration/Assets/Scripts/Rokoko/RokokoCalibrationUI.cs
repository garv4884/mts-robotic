// RokokoCalibrationUI.cs
// Full-screen calibration wizard shown at scene start (or on demand via C key).
// Guides the surgeon to:
//   1. Hold a neutral / T-pose for the Coil Pro reference frame to lock.
//   2. Place wrists at the "home" position of each PSM arm.
//   3. Confirm — then the integration goes live.
//
// Attach to: a Canvas in the scene.  Assign the _psmController reference.

using System.Collections;
using UnityEngine;
using UnityEngine.UI;

namespace STEVE.Rokoko
{
    /// <summary>
    /// Step-by-step calibration wizard for the Rokoko → STEVE integration.
    /// </summary>
    public class RokokoCalibrationUI : MonoBehaviour
    {
        // ================================================================== //
        // Inspector                                                            //
        // ================================================================== //

        [Header("References")]
        public RokokoPSMController psmController;
        public Canvas              calibrationCanvas;

        [Header("Wizard UI Elements")]
        public Text  stepTitleText;
        public Text  stepInstructionText;
        public Text  countdownText;
        public Image progressBar;
        public Button confirmButton;
        public Button skipButton;

        [Header("Step Timings (seconds)")]
        public float coilProWarmupDuration  = 3f;
        public float neutralPoseDuration    = 3f;
        public float homePoseDuration       = 3f;

        [Header("Auto-hide after calibration")]
        public bool hideAfterCalibration = true;
        public bool showAtStart          = true;

        // ================================================================== //
        // State machine                                                        //
        // ================================================================== //

        private bool _waitingForConfirm = false;

        // ================================================================== //
        // Unity lifecycle                                                      //
        // ================================================================== //

        private void Start()
        {
            if (confirmButton) confirmButton.onClick.AddListener(OnConfirmClicked);
            if (skipButton)    skipButton.onClick.AddListener(SkipCalibration);

            if (showAtStart)
                StartCoroutine(RunWizard());
            else
                HideCalibrationUI();
        }

        // ================================================================== //
        // Public API                                                           //
        // ================================================================== //

        /// <summary>Trigger calibration wizard manually.</summary>
        public void StartCalibrationWizard() => StartCoroutine(RunWizard());

        // ================================================================== //
        // Wizard coroutine                                                     //
        // ================================================================== //

        private IEnumerator RunWizard()
        {
            ShowCalibrationUI();

            // ---- Step 0: Wait for Rokoko data ---- //
            SetStep("Connecting to Rokoko Studio",
                    "Launch Rokoko Studio and enable Live Streaming to port 14043.\n" +
                    "Make sure both Smartgloves and Coil Pro are active.");
            if (confirmButton) confirmButton.interactable = false;

            while (psmController == null ||
                   (!psmController.enabled) ||
                   (GetGloveData() == null) ||
                   (!GetGloveData().leftHand.hasData && !GetGloveData().rightHand.hasData))
            {
                yield return new WaitForSeconds(0.5f);
            }

            if (confirmButton) confirmButton.interactable = true;

            // ---- Step 1: Coil Pro warmup ---- //
            SetStep("Coil Pro Reference Frame Lock",
                    "The Coil Pro is locking its reference frame.\n" +
                    "Stand still for a moment — do not move the gloves.");
            yield return RunCountdown(coilProWarmupDuration, "Locking...");

            // ---- Step 2: Neutral pose ---- //
            SetStep("Neutral / Home Pose",
                    "Hold your hands in a relaxed, neutral position.\n" +
                    "This becomes the zero-point for PSM arm movement.\n" +
                    "Fingers should be gently open — not gripping anything.");
            if (confirmButton) confirmButton.interactable = false;
            yield return RunCountdown(neutralPoseDuration, "Capturing neutral pose...");

            // Tell controller to calibrate now
            psmController.SendMessage("StartCalibration", SendMessageOptions.DontRequireReceiver);
            yield return new WaitForSeconds(psmController.calibrationDuration + 0.5f);

            if (confirmButton) confirmButton.interactable = true;

            // ---- Step 3: Confirm ---- //
            SetStep("Calibration Ready",
                    "Neutral pose captured ✓\n\n" +
                    "You can now:\n" +
                    "• [ ← ] / [ → ] — cycle left/right hand arm assignment\n" +
                    "• [C] — recalibrate at any time\n" +
                    "• [F1] — toggle Rokoko / ROS input mode\n\n" +
                    "Press CONFIRM to begin surgery simulation.");
            if (progressBar) progressBar.fillAmount = 1f;

            _waitingForConfirm = true;
            while (_waitingForConfirm)
                yield return null;

            // ---- Done ---- //
            if (hideAfterCalibration)
                HideCalibrationUI();

            Debug.Log("[RokokoCalibrationUI] Wizard complete. Rokoko control is live.");
        }

        private IEnumerator RunCountdown(float duration, string message)
        {
            float elapsed = 0f;
            while (elapsed < duration)
            {
                elapsed += Time.deltaTime;
                float t = elapsed / duration;
                if (countdownText) countdownText.text = $"{message}  {duration - elapsed:F1}s";
                if (progressBar)   progressBar.fillAmount = t;
                yield return null;
            }
            if (countdownText) countdownText.text = "✓";
        }

        private void SetStep(string title, string instruction)
        {
            if (stepTitleText)       stepTitleText.text       = title;
            if (stepInstructionText) stepInstructionText.text = instruction;
            if (countdownText)       countdownText.text       = "";
            if (progressBar)         progressBar.fillAmount   = 0f;
        }

        private void OnConfirmClicked() => _waitingForConfirm = false;

        private void SkipCalibration()
        {
            StopAllCoroutines();
            HideCalibrationUI();
            Debug.Log("[RokokoCalibrationUI] Calibration skipped.");
        }

        private void ShowCalibrationUI()
        {
            if (calibrationCanvas) calibrationCanvas.gameObject.SetActive(true);
        }

        private void HideCalibrationUI()
        {
            if (calibrationCanvas) calibrationCanvas.gameObject.SetActive(false);
        }

        private GloveFrameData GetGloveData()
        {
            if (psmController == null) return null;
            var proc = psmController.GetComponent<RokokoGloveInputProcessor>();
            return proc?.LatestFrame;
        }
    }
}
