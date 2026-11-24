// RokokoDebugVisualizer.cs
// Optional in-editor + runtime debug overlay for the Rokoko integration.
// Draws:
//   • Wrist axes (left = blue, right = red) in Scene view
//   • Per-finger curl bars as an IMGUI overlay in Game view
//   • Live grip / pinch values
//   • Connection status badge
//
// Attach to the same GameObject as RokokoPSMController.

using UnityEngine;

namespace STEVE.Rokoko
{
    /// <summary>
    /// Debug visualiser for Rokoko → STEVE PSM integration.
    /// Completely safe to remove from production builds.
    /// </summary>
    [RequireComponent(typeof(RokokoPSMController))]
    public class RokokoDebugVisualizer : MonoBehaviour
    {
        [Header("Toggles")]
        public bool showSceneGizmos = true;
        public bool showGUIOverlay  = true;
        public bool showFingerBars  = true;
        public bool showJawStatus   = true;
        public bool showVisualizer { get => showGUIOverlay; set => showGUIOverlay = value; }

        [Header("Gizmo Size")]
        public float axisLength = 0.05f;

        private RokokoPSMController _ctrl;
        private RokokoGloveInputProcessor _proc;

        // GUI skin colours
        private readonly Color _colLeft      = new Color(0.2f, 0.5f, 1f, 1f);
        private readonly Color _colRight     = new Color(1f, 0.3f, 0.2f, 1f);
        private readonly Color _colGrip      = new Color(0.2f, 0.9f, 0.4f, 1f);
        private readonly Color _colPinch     = new Color(1f, 0.85f, 0.1f, 1f);
        private readonly Color _colConnected = new Color(0.1f, 0.9f, 0.4f, 1f);
        private readonly Color _colLost      = new Color(0.9f, 0.2f, 0.2f, 1f);

        private void Awake()
        {
            _ctrl = GetComponent<RokokoPSMController>();
            _proc = GetComponent<RokokoGloveInputProcessor>();
        }

        // ================================================================== //
        // Scene Gizmos                                                         //
        // ================================================================== //

        private void OnDrawGizmos()
        {
            if (!showSceneGizmos || _proc == null) return;

            GloveFrameData data = _proc.LatestFrame;

            DrawWristAxes(data.leftHand,  Color.blue,   "L-Wrist");
            DrawWristAxes(data.rightHand, Color.red,    "R-Wrist");
        }

        private void DrawWristAxes(GloveHandData hand, Color color, string label)
        {
            if (!hand.hasData) return;

            Vector3 pos = transform.position; // approximate — wrist position in world
            // Forward
            Debug.DrawRay(pos, hand.wristRotation * Vector3.forward * axisLength, color);
            // Up
            Debug.DrawRay(pos, hand.wristRotation * Vector3.up      * axisLength * 0.6f, Color.green);
            // Right
            Debug.DrawRay(pos, hand.wristRotation * Vector3.right   * axisLength * 0.6f, Color.red);
        }

        // ================================================================== //
        // IMGUI Overlay                                                        //
        // ================================================================== //

        private void OnGUI()
        {
            if (!showGUIOverlay || _proc == null) return;

            GloveFrameData data = _proc.LatestFrame;

            float panelW = 340f;
            float panelH = showFingerBars ? 400f : 200f;
            Rect  panel  = new Rect(10, 10, panelW, panelH);

            // Background
            GUI.color = new Color(0f, 0f, 0f, 0.72f);
            GUI.DrawTexture(panel, Texture2D.whiteTexture);
            GUI.color = Color.white;

            GUILayout.BeginArea(panel);
            GUILayout.Space(6f);

            // ---- Header / connection status ---- //
            bool connected = data.leftHand.hasData || data.rightHand.hasData;
            int totalPkts = global::Rokoko.Core.StudioReceiver.TotalPacketsReceived;
            int framesParsed = global::Rokoko.Core.StudioReceiver.TotalFramesParsed;
            string actorName = global::Rokoko.Core.StudioReceiver.LastStreamedActorName;
            string statusMsg = global::Rokoko.Core.StudioReceiver.LastStatusMessage;

            GUI.color = connected ? _colConnected : (totalPkts > 0 ? _colPinch : _colLost);
            if (connected)
                GUILayout.Label($"◉  ROKOKO CONNECTED ({actorName})", GUI.skin.label);
            else if (framesParsed > 0)
                GUILayout.Label($"◎  DATA PARSED ({framesParsed} frames, {actorName})", GUI.skin.label);
            else if (totalPkts > 0)
                GUILayout.Label($"◎  UDP {totalPkts} pkts ({statusMsg})", GUI.skin.label);
            else
                GUILayout.Label("◎  ROKOKO WAITING FOR DATA", GUI.skin.label);
            GUI.color = Color.white;

            if (totalPkts == 0)
            {
                GUI.color = _colPinch;
                GUILayout.Label("⚠ In Rokoko Studio > Streaming tab:");
                GUILayout.Label("  Click 'Activate' toggle next to Unity!");
                GUI.color = Color.white;
            }

            bool rokokoActive = _ctrl != null && _ctrl.rokokoModeActive;
            GUILayout.Label($"Mode: {(rokokoActive ? "ROKOKO GLOVES" : "ROS / dVRK")} | Clutch: {(_ctrl != null && _ctrl.isClutched ? "<color=yellow>CLUTCHED</color>" : "Active")}");
            GUILayout.Space(4f);

            // ---- Left Hand ---- //
            GUI.color = _colLeft;
            string gestureL = data.leftHand.isPinching ? "<color=yellow>[PINCH]</color>" :
                              data.leftHand.isGripping ? "<color=green>[GRAB / FIST]</color>" :
                              (data.leftHand.gripValue < 0.15f ? "<color=white>[OPEN PALM]</color>" : "[HOLDING]");
            GUILayout.Label($"◀  LEFT HAND {(data.leftHand.hasData ? "[TRACKED]" : "[OFF]")}  {gestureL}");
            GUI.color = Color.white;
            DrawGestureRow("Grip",  data.leftHand.gripValue,  data.leftHand.isGripping,  _colGrip);
            DrawGestureRow("Pinch", data.leftHand.pinchValue, data.leftHand.isPinching,  _colPinch);

            if (showFingerBars)
            {
                GUILayout.Space(4f);
                DrawFingerBars("L", data.leftHand, _colLeft);
            }

            GUILayout.Space(8f);

            // ---- Right Hand ---- //
            GUI.color = _colRight;
            string gestureR = data.rightHand.isPinching ? "<color=yellow>[PINCH]</color>" :
                              data.rightHand.isGripping ? "<color=green>[GRAB / FIST]</color>" :
                              (data.rightHand.gripValue < 0.15f ? "<color=white>[OPEN PALM]</color>" : "[HOLDING]");
            GUILayout.Label($"▶  RIGHT HAND {(data.rightHand.hasData ? "[TRACKED]" : "[OFF]")}  {gestureR}");
            GUI.color = Color.white;
            DrawGestureRow("Grip",  data.rightHand.gripValue,  data.rightHand.isGripping,  _colGrip);
            DrawGestureRow("Pinch", data.rightHand.pinchValue, data.rightHand.isPinching,   _colPinch);

            if (showFingerBars)
            {
                GUILayout.Space(4f);
                DrawFingerBars("R", data.rightHand, _colRight);
            }

            // ---- Arm assignments ---- //
            if (_ctrl != null)
            {
                GUILayout.Space(6f);
                foreach (var b in _ctrl.armBindings)
                {
                    string handStr = b.isLeftHand ? "L" : "R";
                    string armStr  = b.psmRoot != null ? b.psmRoot.name : "?";
                    float travel = b.psmRoot != null ? Vector3.Distance(b.psmRoot.position, b.psmBasePosition) : 0f;
                    float maxR = _ctrl != null ? _ctrl.maxArmTravelRadius : 0.18f;
                    GUILayout.Label($"  {handStr} → {armStr} [{(b.isCalibrated ? "CAL ✓" : "uncal")}] Travel: {travel * 100f:F1}cm / {maxR * 100f:F0}cm");
                }
            }

            // ---- Keybindings reminder ---- //
            GUILayout.Space(6f);
            GUI.color = new Color(0.7f, 0.7f, 0.7f, 1f);
            GUILayout.Label($"[Space] Clutch  [C] Calibrate  [F1] Mode");
            GUI.color = Color.white;

            GUILayout.EndArea();
        }

        private void DrawGestureRow(string label, float value, bool active, Color activeColor)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label($"  {label}:", GUILayout.Width(45));

            // Bar
            Rect barOuter = GUILayoutUtility.GetRect(180, 14);
            GUI.color = new Color(0.3f, 0.3f, 0.3f, 1f);
            GUI.DrawTexture(barOuter, Texture2D.whiteTexture);
            Rect barFill = new Rect(barOuter.x, barOuter.y, barOuter.width * value, barOuter.height);
            GUI.color = active ? activeColor : new Color(activeColor.r * 0.5f, activeColor.g * 0.5f, activeColor.b * 0.5f, 1f);
            GUI.DrawTexture(barFill, Texture2D.whiteTexture);
            GUI.color = Color.white;

            GUILayout.Label($" {value:F2} {(active ? "●" : "")}", GUILayout.Width(60));
            GUILayout.EndHorizontal();
        }

        private void DrawFingerBars(string prefix, GloveHandData h, Color color)
        {
            // Show per-finger curl indicator from anatomical knuckle metrics
            DrawMiniBar($"{prefix}-Thumb",  h.thumbCurl, color);
            DrawMiniBar($"{prefix}-Index",  h.indexCurl, color);
            DrawMiniBar($"{prefix}-Middle", h.middleCurl, color);
            DrawMiniBar($"{prefix}-Ring",   h.ringCurl, color);
            DrawMiniBar($"{prefix}-Little", h.littleCurl, color);
        }

        private void DrawMiniBar(string label, float value, Color color)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label($"  {label}:", GUILayout.Width(80));
            Rect barOuter = GUILayoutUtility.GetRect(120, 10);
            GUI.color = new Color(0.25f, 0.25f, 0.25f, 1f);
            GUI.DrawTexture(barOuter, Texture2D.whiteTexture);
            Rect barFill = new Rect(barOuter.x, barOuter.y, barOuter.width * value, barOuter.height);
            GUI.color = color;
            GUI.DrawTexture(barFill, Texture2D.whiteTexture);
            GUI.color = Color.white;
            GUILayout.Label($"{value:F2}", GUILayout.Width(40));
            GUILayout.EndHorizontal();
        }

        /// <summary>Normalised curl: 0 = open, 1 = fully curled.</summary>
        private float CurlAngle(Quaternion proximal, Quaternion wrist)
        {
            Vector3 wristFwd  = wrist    * Vector3.forward;
            Vector3 fingerFwd = proximal * Vector3.forward;
            float dot = Vector3.Dot(wristFwd, fingerFwd);
            return Mathf.Clamp01((1f - dot) * 0.5f);
        }
    }
}
