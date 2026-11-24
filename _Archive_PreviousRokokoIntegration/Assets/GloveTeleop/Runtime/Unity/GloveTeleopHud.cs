using System.Text;
using UnityEngine;

namespace GloveTeleop.Unity
{
    // small on screen status: stream health, mode, which hand drives which arm, grip, ik error
    [RequireComponent(typeof(GloveTeleopController))]
    public sealed class GloveTeleopHud : MonoBehaviour
    {
        const string Green = "#5cd65c";
        const string Red = "#ff5c5c";
        const string Amber = "#ffc04d";

        GloveTeleopController controller;
        GUIStyle label;
        bool showHelp = true;
        readonly StringBuilder sb = new StringBuilder(512);

        void Awake() => controller = GetComponent<GloveTeleopController>();

        void OnGUI()
        {
            if (controller == null || !controller.HudVisible || controller.Engine == null) return;
            if (label == null) label = new GUIStyle(GUI.skin.label) { richText = true, fontSize = 13, wordWrap = false };

            TeleopStatus st = controller.Engine.Status;
            GUILayout.BeginArea(new Rect(10, 10, 620, Screen.height - 20));
            GUILayout.BeginVertical(GUI.skin.box);

            GUILayout.Label(StreamLine(), label);
            GUILayout.Label(ModeLine(st), label);
            GUILayout.Label(HandLine("left ", st.left), label);
            GUILayout.Label(HandLine("right", st.right), label);
            if (!double.IsNaN(controller.StudioCalibrationAt))
            {
                GUILayout.Label(Tint(Amber, "studio is calibrating, hold hands flat..."), label);
            }

            GUILayout.BeginHorizontal();
            foreach (string id in st.instruments)
            {
                GUILayout.Label(id.ToUpperInvariant(), label, GUILayout.Width(60));
                if (GUILayout.Button("L", GUILayout.Width(26))) controller.RequestAssign(HandSide.Left, id);
                if (GUILayout.Button("R", GUILayout.Width(26))) controller.RequestAssign(HandSide.Right, id);
                GUILayout.Space(8);
            }
            string mouseArm = (controller.Input != null && controller.Input.MouseActiveSide == HandSide.Left) ? "PSM2 (Left)" : "PSM1 (Right)";
            GUILayout.Label(Tint(Amber, $"  Mouse Focus: {mouseArm} [Tab]"), label);
            GUILayout.EndHorizontal();

            showHelp = GUILayout.Toggle(showHelp, " Controls Cheat Sheet [F12 to hide]");
            if (showHelp) GUILayout.Label(Help(st), label);

            GUILayout.EndVertical();
            GUILayout.EndArea();
        }

        string StreamLine()
        {
            RokokoLiveStream s = controller.Stream;
            double age = MonotonicClock.Now - s.LastFrameAt;
            sb.Length = 0;
            sb.Append("rokoko ");
            if (s.Sharing) sb.Append("(shared with StudioManager) ");
            else sb.Append(":").Append(s.Port).Append(' ');
            if (!s.Listening) sb.Append(Tint(Red, "not listening " + s.LastError));
            else if (s.Frames == 0 && s.Packets > 0) sb.Append(Tint(Red, "packets arrive but do not decode, set studio to json v3 with lz4"));
            else if (s.Frames == 0) sb.Append(Tint(Amber, "waiting for studio livestream"));
            else if (age > 0.5) sb.Append(Tint(Red, string.Format("stream stalled {0:0.0}s", age)));
            else sb.Append(Tint(Green, "live"));
            sb.Append("   arms ").Append(controller.Arms.Count);
            return sb.ToString();
        }

        static string ModeLine(TeleopStatus st)
        {
            string mode = st.mode == TrackingMode.Hybrid ? "hybrid (gloves: 2D plane + keys: depth)"
                : st.mode == TrackingMode.CoilPro ? "coil pro (full 6-DoF tracking)"
                : "gloves only (IMU rotation + keys/mouse position)";
            string move = st.translation == TranslationSource.HandPosition ? "hand moves tool"
                : st.translation == TranslationSource.Hybrid ? "gloves: Up/Down/Left/Right | keys: Front/Back"
                : st.translation == TranslationSource.VirtualInput ? "keyboard/mouse moves tool" : "rotation only";
            string state = st.enabled ? Tint(Green, "on") : Tint(Red, "off (F8)");
            string extra = st.homing ? Tint(Amber, "  homing") : st.cameraMode ? Tint(Amber, "  camera") : "";
            return string.Format("teleop {0}   {1}   scale {2}{3}", state, Tint(Amber, mode), TeleopSettings.ScaleLabel(st.motionScale), extra);
        }

        static string HandLine(string name, HandStatus h)
        {
            string arm = string.IsNullOrEmpty(h.arm) ? Tint(Amber, "no arm") : h.arm.ToUpperInvariant();
            string track = !h.hasData ? Tint(Red, "no glove") : h.tracked ? Tint(Green, string.Format("{0:0}hz", h.sampleRate)) : Tint(Red, "lost");
            string state = h.clutched ? Tint(Amber, "clutch") : h.channel == ChannelState.Following ? "follow" : "hold";
            string jaw = string.Format("grip {0:0}%{1}{2}", h.closure * 100.0, h.grasping ? Tint(Green, " grasp") : "",
                h.jawWaitingForMatch ? Tint(Amber, " match grip") : "");
            string ik = h.positionErrorMm > 0.5 || h.atLimit ? Tint(Amber, string.Format(" ik {0:0.00}mm{1}", h.positionErrorMm, h.atLimit ? " limit" : "")) : "";
            string gest = h.gestures == HandGesture.None ? "" : " " + h.gestures.ToString().ToLowerInvariant();
            return string.Format("{0} {1}  {2}  {3}  {4}{5}{6}", name, arm, track, state, jaw, ik, gest);
        }

        static string Help(TeleopStatus st)
        {
            if (st.mode == TrackingMode.Hybrid)
            {
                return Tint(Green, "★ HYBRID MODE (Gloves 2D Motion + Keyboard Front/Back):") + "\n" +
                       Tint(Amber, "  ▶ GLOVES: ") + "Move hand <b>Left/Right & Up/Down</b> directly moves arm! Wrist twist = Tool roll, Pinch = Jaw grasp\n" +
                       Tint(Amber, "  ▶ LEFT ARM (PSM2) DEPTH: ") + "<b>W</b> = Move Front (In) | <b>S</b> = Move Back (Out) | (E / Q also work)\n" +
                       Tint(Amber, "  ▶ RIGHT ARM (PSM1) DEPTH: ") + "<b>Up Arrow</b> = Move Front (In) | <b>Down Arrow</b> = Move Back (Out) | (] / [ also work)\n" +
                       Tint(Amber, "  ▶ MOUSE (Focus Arm): ") + "<b>Scroll Wheel</b> = Front/Back Depth | <b>Right-Drag</b> = View Plane | <b>Tab</b> = Switch Arm\n" +
                       Tint(Amber, "  ▶ SHORTCUTS: ") + "<b>Space</b> = Clutch | <b>H</b> = Re-Home Arms | <b>Ctrl</b> = Fine slow step | <b>F10</b> = Cycle Tracking Mode | <b>F11</b> = Solution Mode";
            }
            else if (st.mode == TrackingMode.GlovesOnly)
            {
                return Tint(Green, "★ WITHOUT COIL PRO (Keys/Mouse Position Only):") + " Gloves give wrist rotation & jaw pinch.\n" +
                       Tint(Amber, "  ▶ LEFT ARM (PSM2): ") + "<b>W / A / S / D</b> = Move in view | <b>E / Q</b> = Depth In/Out\n" +
                       Tint(Amber, "  ▶ RIGHT ARM (PSM1): ") + "<b>Arrow Keys</b> = Move in view | <b>] / [</b> or <b>PgUp/Dn</b> = Depth In/Out\n" +
                       Tint(Amber, "  ▶ MOUSE (Focus Arm): ") + "<b>Right-Drag</b> = Move in view | <b>Wheel</b> = Depth | <b>Tab</b> = Switch Arm\n" +
                       Tint(Amber, "  ▶ GLOVES: ") + "Twist wrist = Tool tip rotation | Pinch fingers/fist = Close jaw\n" +
                       Tint(Amber, "  ▶ SHORTCUTS: ") + "<b>Space</b> = Clutch | <b>H</b> = Re-Home Arms | <b>Ctrl</b> = Fine step | <b>F10</b> = Hybrid Mode";
            }
            else
            {
                return Tint(Green, "★ COIL PRO MODE:") + " Hand 3D position & rotation directly track into robot tools.\n" +
                       "  <b>Space hold</b>: Clutch (freeze arms to reposition) | <b>H</b>: Home Arms\n" +
                       "  <b>F1/F2</b>: Cycle arms | <b>F3</b>: Swap hands | <b>F5</b>: Calibrate open hands | <b>F10</b>: Cycle Mode | <b>F11</b>: Solution Mode";
            }
        }

        static string Tint(string hex, string text) => "<color=" + hex + ">" + text + "</color>";
    }
}
