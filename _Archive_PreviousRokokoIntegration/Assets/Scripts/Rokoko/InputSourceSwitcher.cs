// InputSourceSwitcher.cs
// Master toggle for switching between three Rokoko integration modes:
//   - YourSolution:   RokokoPSMController + RokokoInputModeManager (existing)
//   - FriendSolution: GloveTeleopController auto-bootstrap (friend's)
//   - Combined:       Friend's engine for IK/tracking + your gesture events
//
// Attach to: any persistent GameObject (e.g. Manager, or create a new "InputSwitcher" GO).
// Auto-bootstraps in all scenes if not already present.
// Press F11 at runtime to cycle through modes.
//
// This script lives in Assembly-CSharp so it can directly reference STEVE.Rokoko types.
// It finds GloveTeleop types by reflection since they live in a separate assembly.

using System;
using System.Reflection;
using UnityEngine;

namespace STEVE.Rokoko
{
    public enum InputSourceMode
    {
        YourSolution,    // RokokoPSMController drives arms via CCD IK
        FriendSolution,  // GloveTeleopController drives arms via DLS IK (auto-bootstrap)
        Combined,        // Friend's IK engine + your gesture events
    }

    [DefaultExecutionOrder(-200)] // run before both controllers
    public class InputSourceSwitcher : MonoBehaviour
    {
        [Header("Current Input Mode")]
        [Tooltip("Which Rokoko integration drives the robot arms")]
        public InputSourceMode currentMode = InputSourceMode.FriendSolution;

        [Header("Toggle Key")]
        [Tooltip("Press this key to cycle through modes at runtime")]
        public KeyCode cycleKey = KeyCode.F11;

        [Header("Your Solution References (auto-found if null)")]
        public RokokoPSMController yourController;
        public RokokoInputModeManager yourModeManager;

        // Friend's controller is found by reflection (separate assembly)
        private MonoBehaviour _friendController;
        private Type _friendControllerType;
        private Type _friendBootstrapType;
        private Type _friendHudType;
        private bool _initialized = false;
        private InputSourceMode _appliedMode;

        // UI
        private GUIStyle _labelStyle;

        private static readonly string FriendControllerTypeName = "GloveTeleop.Unity.GloveTeleopController";
        private static readonly string FriendBootstrapTypeName  = "GloveTeleop.Unity.GloveTeleopBootstrap";
        private static readonly string FriendHudTypeName        = "GloveTeleop.Unity.GloveTeleopHud";

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void AutoBootstrap()
        {
            if (FindAnyObjectByType<InputSourceSwitcher>() != null) return;
            var go = new GameObject("InputSwitcher");
            go.AddComponent<InputSourceSwitcher>();
        }

        void Awake()
        {
            if (transform.parent == null)
                DontDestroyOnLoad(gameObject);

            UnityEngine.SceneManagement.SceneManager.sceneLoaded += OnSceneLoaded;

            // Cache friend's types from loaded assemblies
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (_friendControllerType == null)
                    _friendControllerType = asm.GetType(FriendControllerTypeName);
                if (_friendBootstrapType == null)
                    _friendBootstrapType = asm.GetType(FriendBootstrapTypeName);
                if (_friendHudType == null)
                    _friendHudType = asm.GetType(FriendHudTypeName);

                if (_friendControllerType != null && _friendBootstrapType != null && _friendHudType != null)
                    break;
            }

            if (_friendControllerType == null)
                Debug.LogWarning("[InputSourceSwitcher] Could not find GloveTeleopController type. Friend's solution may not be imported.");
        }

        void OnDestroy()
        {
            UnityEngine.SceneManagement.SceneManager.sceneLoaded -= OnSceneLoaded;
        }

        private void OnSceneLoaded(UnityEngine.SceneManagement.Scene scene, UnityEngine.SceneManagement.LoadSceneMode mode)
        {
            RefreshReferences();
            ApplyMode(currentMode);
        }

        void Start()
        {
            RefreshReferences();
            ApplyMode(currentMode);
            _initialized = true;
        }

        void Update()
        {
            if (Input.GetKeyDown(cycleKey))
            {
                CycleMode();
            }

            // Re-check for friend controller if not found yet (it auto-bootstraps after scene load)
            if (_friendController == null && _friendControllerType != null)
            {
                FindFriendController();
                if (_friendController != null && _initialized)
                    ApplyMode(currentMode);
            }
        }

        void OnGUI()
        {
            if (_labelStyle == null)
            {
                _labelStyle = new GUIStyle(GUI.skin.label)
                {
                    richText = true,
                    fontSize = 14,
                    fontStyle = FontStyle.Bold,
                    alignment = TextAnchor.MiddleCenter
                };
            }

            string modeText;
            string color;
            switch (currentMode)
            {
                case InputSourceMode.YourSolution:
                    modeText = "YOUR SOLUTION (CCD IK)";
                    color = "#4da6ff";
                    break;
                case InputSourceMode.FriendSolution:
                    modeText = "FRIEND'S SOLUTION (DLS IK)";
                    color = "#5cd65c";
                    break;
                case InputSourceMode.Combined:
                    modeText = "COMBINED (DLS IK + Your Gestures)";
                    color = "#ffc04d";
                    break;
                default:
                    modeText = "UNKNOWN";
                    color = "#ff5c5c";
                    break;
            }

            float boxWidth = 420f;
            float boxX = (Screen.width - boxWidth) / 2f;
            GUILayout.BeginArea(new Rect(boxX, Screen.height - 40, boxWidth, 35));
            GUILayout.Label($"<color={color}>▶ {modeText}</color>  <color=#aaaaaa>[{cycleKey} cycle]</color>", _labelStyle);
            GUILayout.EndArea();
        }

        /// <summary>Cycle to the next mode.</summary>
        public void CycleMode()
        {
            int count = Enum.GetValues(typeof(InputSourceMode)).Length;
            int next = ((int)currentMode + 1) % count;
            SetMode((InputSourceMode)next);
        }

        /// <summary>Set a specific mode.</summary>
        public void SetMode(InputSourceMode mode)
        {
            currentMode = mode;
            ApplyMode(mode);
            Debug.Log($"[InputSourceSwitcher] Mode → {mode}");
        }

        private void RefreshReferences()
        {
            if (yourController == null)
                yourController = FindAnyObjectByType<RokokoPSMController>();
            if (yourModeManager == null)
                yourModeManager = FindAnyObjectByType<RokokoInputModeManager>();

            FindFriendController();
        }

        private void ApplyMode(InputSourceMode mode)
        {
            _appliedMode = mode;
            RefreshReferences();

            switch (mode)
            {
                case InputSourceMode.YourSolution:
                    SetFriendSolutionActive(false);
                    SetYourSolutionActive(true);
                    if (yourController != null)
                    {
                        yourController.driveArms = true;
                        yourController.processGestures = true;
                    }
                    break;

                case InputSourceMode.FriendSolution:
                    SetYourSolutionActive(false);
                    SetFriendSolutionActive(true);
                    if (yourController != null)
                    {
                        yourController.driveArms = false;
                        yourController.processGestures = false;
                    }
                    break;

                case InputSourceMode.Combined:
                    // Friend's engine handles IK/tracking/jaw
                    SetFriendSolutionActive(true);
                    // Disable your arm driving but keep processor alive for gestures
                    SetYourSolutionActive(false);
                    if (yourController != null)
                    {
                        yourController.enabled = true;
                        yourController.rokokoModeActive = true;
                        yourController.driveArms = false; // Friend's DLS solver drives arms!
                        yourController.processGestures = true; // Your gestures remain active!
                    }
                    var proc = yourController != null
                        ? yourController.GetComponent<RokokoGloveInputProcessor>()
                        : FindAnyObjectByType<RokokoGloveInputProcessor>();
                    if (proc != null) proc.enabled = true;
                    break;
            }
        }

        private void SetYourSolutionActive(bool active)
        {
            var controllers = FindObjectsByType<RokokoPSMController>();
            foreach (var ctrl in controllers)
            {
                ctrl.enabled = active;
                ctrl.rokokoModeActive = active;
                ctrl.driveArms = active;
                ctrl.processGestures = active;
            }

            var managers = FindObjectsByType<RokokoInputModeManager>();
            foreach (var imm in managers)
            {
                imm.enabled = active;
                if (active)
                    imm.SetRokokoMode(true);
            }

            var processors = FindObjectsByType<RokokoGloveInputProcessor>();
            foreach (var proc in processors)
            {
                proc.enabled = active;
            }

            var visualizers = FindObjectsByType<RokokoDebugVisualizer>();
            foreach (var viz in visualizers)
            {
                viz.enabled = active;
                viz.showGUIOverlay = active;
            }

            var armSwitchers = FindObjectsByType<RokokoArmSwitcher>();
            foreach (var sw in armSwitchers)
            {
                sw.enabled = active;
            }
        }

        private void SetFriendSolutionActive(bool active)
        {
            if (_friendController != null)
            {
                _friendController.enabled = active;

                // Also toggle the HUD component on the same GameObject
                if (_friendHudType != null)
                {
                    var hud = _friendController.GetComponent(_friendHudType);
                    if (hud is Behaviour hudBehaviour)
                        hudBehaviour.enabled = active;
                }
            }
            else if (active && _friendControllerType != null)
            {
                // Friend's bootstrap may not have run yet — create manually
                TryCreateFriendController();
            }
        }

        private void FindFriendController()
        {
            if (_friendControllerType == null) return;
            var found = FindAnyObjectByType(_friendControllerType) as MonoBehaviour;
            if (found != null)
                _friendController = found;
            else if (currentMode != InputSourceMode.YourSolution)
                TryCreateFriendController();
        }

        private void TryCreateFriendController()
        {
            if (_friendBootstrapType == null) return;
            // Call GloveTeleopBootstrap.Create(null) via reflection
            var createMethod = _friendBootstrapType.GetMethod("Create",
                BindingFlags.Public | BindingFlags.Static);
            if (createMethod != null)
            {
                try
                {
                    var result = createMethod.Invoke(null, new object[] { null });
                    if (result is MonoBehaviour mb)
                        _friendController = mb;
                }
                catch (Exception ex)
                {
                    Debug.LogError($"[InputSourceSwitcher] Failed to create friend's controller: {ex.Message}");
                }
            }
        }
    }
}
