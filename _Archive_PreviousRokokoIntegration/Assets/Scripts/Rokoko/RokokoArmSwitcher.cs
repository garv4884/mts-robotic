// RokokoArmSwitcher.cs
// Manages the multi-arm switching UI and state for scenes with 3+ PSM arms.
// Displays an on-screen overlay showing the current arm mapping for each hand,
// and exposes public methods for other scripts to query or change assignments.
//
// Attach to: Any persistent GameObject in the scene (e.g. the Manager object).

using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace STEVE.Rokoko
{
    /// <summary>
    /// Describes one available PSM arm in the scene.
    /// </summary>
    [System.Serializable]
    public class PSMArmDescriptor
    {
        [Tooltip("Human-readable name shown in UI (e.g. 'PSM1 – Right Arm')")]
        public string displayName = "PSM1";

        [Tooltip("Root transform of this PSM arm")]
        public Transform psmRoot;

        [Tooltip("Jaw transform 1 (optional)")]
        public Transform jawTransform1;

        [Tooltip("Jaw transform 2 (optional)")]
        public Transform jawTransform2;

        [Tooltip("Maximum jaw angle in degrees")]
        public float maxJawAngle = 60f;

        [Tooltip("Translation scale factor for this arm")]
        public float translationScale = 1.0f;

        [Tooltip("Mark true for arms that are present in this scene")]
        public bool available = true;
    }

    /// <summary>
    /// Manages multi-arm assignment and switching for Rokoko glove control.
    /// Works in concert with <see cref="RokokoPSMController"/>.
    /// </summary>
    public class RokokoArmSwitcher : MonoBehaviour
    {
        // ================================================================== //
        // Inspector                                                            //
        // ================================================================== //

        [Header("PSM Arms in Scene")]
        [Tooltip("All PSM arms available in this scene. Add entries for PSM3, PSM4 etc.")]
        public List<PSMArmDescriptor> availableArms = new List<PSMArmDescriptor>();

        [Header("Controller Reference")]
        public RokokoPSMController psmController;

        [Header("Key Bindings")]
        [Tooltip("Press to cycle LEFT glove to next available arm")]
        public KeyCode leftCycleKey = KeyCode.LeftBracket;
        [Tooltip("Press to cycle RIGHT glove to next available arm")]
        public KeyCode rightCycleKey = KeyCode.RightBracket;
        [Tooltip("Hold Shift while pressing cycle key to go backward")]
        public bool shiftForReverse = true;

        [Header("UI Panel (Optional)")]
        [Tooltip("Canvas panel shown with current arm assignments")]
        public GameObject uiPanel;
        public Text leftArmLabel;
        public Text rightArmLabel;
        public Text instructionLabel;

        [Tooltip("Press to toggle the arm-switcher UI panel")]
        public KeyCode toggleUIKey = KeyCode.Tab;

        // ================================================================== //
        // State                                                                //
        // ================================================================== //

        private int _leftArmIndex  = 1;  // default: left→PSM2
        private int _rightArmIndex = 0;  // default: right→PSM1

        // ================================================================== //
        // Unity lifecycle                                                      //
        // ================================================================== //

        private void Start()
        {
            if (availableArms == null || availableArms.Count == 0)
            {
                AutoPopulateArms();
            }

            // Clamp indices to available arms count
            int count = AvailableCount();
            if (count > 1)
            {
                _leftArmIndex  = Mathf.Clamp(_leftArmIndex,  0, count - 1);
                _rightArmIndex = Mathf.Clamp(_rightArmIndex, 0, count - 1);
            }
            else if (count == 1)
            {
                _leftArmIndex = 0;
                _rightArmIndex = 0;
            }

            // Apply initial assignment
            ApplyAssignment();
            UpdateUI();
        }

        private void Update()
        {
            if (Input.GetKeyDown(toggleUIKey))
                ToggleUI();

            bool reverse = shiftForReverse && (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift));

            if (Input.GetKeyDown(leftCycleKey))
            {
                CycleArm(isLeft: true, reverse: reverse);
                UpdateUI();
            }
            if (Input.GetKeyDown(rightCycleKey))
            {
                CycleArm(isLeft: false, reverse: reverse);
                UpdateUI();
            }
        }

        // ================================================================== //
        // Public API                                                           //
        // ================================================================== //

        /// <summary>Cycle the left or right hand to the next (or previous) available arm.</summary>
        public void CycleArm(bool isLeft, bool reverse = false)
        {
            int count = AvailableCount();
            if (count == 0) return;

            if (isLeft)
            {
                _leftArmIndex = Step(_leftArmIndex, count, reverse);
                // Avoid same arm as right hand if more than one arm exists
                if (count > 1 && _leftArmIndex == _rightArmIndex)
                    _leftArmIndex = Step(_leftArmIndex, count, reverse);
            }
            else
            {
                _rightArmIndex = Step(_rightArmIndex, count, reverse);
                if (count > 1 && _rightArmIndex == _leftArmIndex)
                    _rightArmIndex = Step(_rightArmIndex, count, reverse);
            }

            ApplyAssignment();
            Debug.Log($"[ArmSwitcher] L→{GetArm(_leftArmIndex)?.displayName}  R→{GetArm(_rightArmIndex)?.displayName}");
        }

        /// <summary>Returns the PSMArmDescriptor currently assigned to the left hand.</summary>
        public PSMArmDescriptor GetLeftHandArm()  => GetArm(_leftArmIndex);

        /// <summary>Returns the PSMArmDescriptor currently assigned to the right hand.</summary>
        public PSMArmDescriptor GetRightHandArm() => GetArm(_rightArmIndex);

        // ================================================================== //
        // Private helpers                                                      //
        // ================================================================== //

        private void ApplyAssignment()
        {
            if (psmController == null) return;

            PSMArmDescriptor leftArm  = GetArm(_leftArmIndex);
            PSMArmDescriptor rightArm = GetArm(_rightArmIndex);

            foreach (var binding in psmController.armBindings)
            {
                PSMArmDescriptor arm = binding.isLeftHand ? leftArm : rightArm;
                if (arm == null || arm.psmRoot == null) continue;

                RebindArmLinks(binding, arm.psmRoot);
                if (arm.maxJawAngle > 0f) binding.maxJawAngle = arm.maxJawAngle;
                if (arm.translationScale > 0f) binding.translationScale = arm.translationScale;
            }
        }

        private static void RebindArmLinks(HandArmBinding binding, Transform root)
        {
            if (binding == null || root == null) return;
            string prefix = root.name.ToLower();
            string tipName = prefix == "psm1" ? "PSM_TIP" : (prefix == "psm2" ? "PSM_TIP2" : $"{prefix}_tip");

            binding.psmRoot = root;
            binding.yawLink = FindDeepChild(root, $"{prefix}_yaw_link");
            binding.pitchEndLink = FindDeepChild(root, $"{prefix}_pitch_end_link");
            binding.mainInsertionLink = FindDeepChild(root, $"{prefix}_main_insertion_link");
            binding.toolRollLink = FindDeepChild(root, $"{prefix}_tool_roll_link");
            binding.toolPitchLink = FindDeepChild(root, $"{prefix}_tool_pitch_link");
            binding.toolYawLink = FindDeepChild(root, $"{prefix}_tool_yaw_link");
            binding.remoteCenterLink = FindDeepChild(root, $"{prefix}_remote_center_link");
            binding.jawTransform1 = FindDeepChild(root, $"{prefix}_tool_gripper1_link");
            binding.jawTransform2 = FindDeepChild(root, $"{prefix}_tool_gripper2_link");

            var tip = FindDeepChild(root, tipName) ?? GameObject.Find(tipName)?.transform;
            binding.tipTransform = tip;
            if (tip != null)
            {
                binding.jawSubscriber = tip.GetComponent<RosSharp.RosBridgeClient.JointJawSubscriber>();
                binding.baseTipPosition = tip.position;
                binding.baseTipRotation = tip.rotation;
            }
            if (binding.mainInsertionLink != null)
            {
                binding.initialInsertionLocalPos = binding.mainInsertionLink.localPosition;
            }
            binding.psmBasePosition = root.position;
            binding.psmBaseRotation = root.rotation;
            binding.isCalibrated = false;
        }

        private static Transform FindDeepChild(Transform parent, string name)
        {
            if (parent == null) return null;
            foreach (Transform child in parent)
            {
                if (child.name.Equals(name, System.StringComparison.OrdinalIgnoreCase))
                    return child;
                var found = FindDeepChild(child, name);
                if (found != null) return found;
            }
            return null;
        }

        private void ToggleUI()
        {
            if (uiPanel != null)
                uiPanel.SetActive(!uiPanel.activeSelf);
        }

        private void UpdateUI()
        {
            if (leftArmLabel)
                leftArmLabel.text  = $"LEFT  → {GetArm(_leftArmIndex)?.displayName ?? "None"}";
            if (rightArmLabel)
                rightArmLabel.text = $"RIGHT → {GetArm(_rightArmIndex)?.displayName ?? "None"}";
            if (instructionLabel)
                instructionLabel.text = $"[{leftCycleKey}] Cycle Left  |  [{rightCycleKey}] Cycle Right  |  [Shift] Reverse";
        }

        private int AvailableCount()
        {
            int n = 0;
            foreach (var a in availableArms)
                if (a.available && a.psmRoot != null) n++;
            return n;
        }

        private PSMArmDescriptor GetArm(int index)
        {
            int n = 0;
            foreach (var a in availableArms)
            {
                if (!a.available || a.psmRoot == null) continue;
                if (n == index) return a;
                n++;
            }
            return null;
        }

        private static int Step(int index, int count, bool reverse) =>
            reverse
                ? (index - 1 + count) % count
                : (index + 1) % count;

        [ContextMenu("Auto-Populate Arms")]
        public void AutoPopulateArms()
        {
            if (psmController == null)
                psmController = GetComponent<RokokoPSMController>() ?? Object.FindAnyObjectByType<RokokoPSMController>();

            availableArms.Clear();

            var psm1 = GameObject.Find("psm1");
            if (psm1 != null)
            {
                availableArms.Add(new PSMArmDescriptor
                {
                    displayName = "PSM1 (Right Master)",
                    psmRoot = psm1.transform,
                    translationScale = 1.0f,
                    available = true
                });
            }

            var psm2 = GameObject.Find("psm2");
            if (psm2 != null)
            {
                availableArms.Add(new PSMArmDescriptor
                {
                    displayName = "PSM2 (Left Master)",
                    psmRoot = psm2.transform,
                    translationScale = 1.0f,
                    available = true
                });
            }

            var psm3 = GameObject.Find("psm3");
            if (psm3 != null)
            {
                availableArms.Add(new PSMArmDescriptor
                {
                    displayName = "PSM3 (Auxiliary)",
                    psmRoot = psm3.transform,
                    translationScale = 1.0f,
                    available = true
                });
            }
        }
    }
}
