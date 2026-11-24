using System;
using UnityEngine;

namespace GloveTeleop.Unity
{
    // steve already uses esc, o, v, r, d, l, 0 to 9 and the left mouse button, so none of those are here
    [Serializable]
    public class KeyBindings
    {
        public bool keyboardEnabled = true;
        public bool mouseEnabled = true;

        public KeyCode clutch = KeyCode.Space;
        public KeyCode cycleLeftArm = KeyCode.F1;
        public KeyCode cycleRightArm = KeyCode.F2;
        public KeyCode swapArms = KeyCode.F3;
        public KeyCode camera = KeyCode.F4;
        public KeyCode calibrateOpen = KeyCode.F5;
        public KeyCode calibratePinch = KeyCode.F6;
        public KeyCode calibrateFist = KeyCode.F7;
        public KeyCode toggleTeleop = KeyCode.F8;
        public KeyCode cycleMotionScale = KeyCode.F9;
        public KeyCode toggleTrackingMode = KeyCode.F10;
        public KeyCode home = KeyCode.Home;
        public KeyCode toggleHud = KeyCode.F12;

        // gloves only mode: these move the tool in the camera view, shift for the left hand's tool
        public KeyCode moveLeft = KeyCode.LeftArrow;
        public KeyCode moveRight = KeyCode.RightArrow;
        public KeyCode moveUp = KeyCode.UpArrow;
        public KeyCode moveDown = KeyCode.DownArrow;
        public KeyCode moveIn = KeyCode.PageUp;
        public KeyCode moveOut = KeyCode.PageDown;
        public KeyCode leftHandModifier = KeyCode.LeftShift;
        public KeyCode fineModifier = KeyCode.LeftControl;

        public float keySpeed = 0.25f;              // hand metres per second, scaled down by the motion scale
        public float fineFactor = 0.2f;
        public int mouseButton = 1;                 // right button drag moves the tool in the view plane
        public float mouseMetresPerPixel = 0.0002f;
        public float scrollMetresPerNotch = 0.003f;
    }

    public sealed class KeyboardMouseInput
    {
        bool failed;
        bool dragging;
        Vector3 lastMouse;
        HandSide mouseActiveSide = HandSide.Right;

        public bool ToggleHudPressed { get; private set; }
        public HandSide MouseActiveSide => mouseActiveSide;

        public void Read(KeyBindings k, TeleopCommands c, float dt, bool isHybridMode = true)
        {
            ToggleHudPressed = false;
            if (failed || k == null || !k.keyboardEnabled) return;
            try
            {
                c.clutchHeld |= Input.GetKey(k.clutch);
                c.cycleArm[(int)HandSide.Left] |= Input.GetKeyDown(k.cycleLeftArm);
                c.cycleArm[(int)HandSide.Right] |= Input.GetKeyDown(k.cycleRightArm);
                c.swapArms |= Input.GetKeyDown(k.swapArms);
                c.cameraHeld |= Input.GetKey(k.camera);
                c.calibrateOpen |= Input.GetKeyDown(k.calibrateOpen);
                c.calibratePinch |= Input.GetKeyDown(k.calibratePinch);
                c.calibrateFist |= Input.GetKeyDown(k.calibrateFist);
                c.toggleEnabled |= Input.GetKeyDown(k.toggleTeleop);
                c.cycleMotionScale |= Input.GetKeyDown(k.cycleMotionScale);
                c.toggleTrackingMode |= Input.GetKeyDown(k.toggleTrackingMode);
                c.home |= Input.GetKeyDown(k.home) || Input.GetKeyDown(KeyCode.H);
                ToggleHudPressed = Input.GetKeyDown(k.toggleHud);

                // Tab toggles which arm mouse drag and scroll wheel operate on
                if (Input.GetKeyDown(KeyCode.Tab))
                {
                    mouseActiveSide = mouseActiveSide == HandSide.Right ? HandSide.Left : HandSide.Right;
                }

                double fine = (Input.GetKey(k.fineModifier) || Input.GetKey(KeyCode.RightControl)) ? k.fineFactor : 1.0;
                float step = (float)(k.keySpeed * fine * dt);

                // 1. RIGHT ARM (PSM1):
                // Front / Back (depth): Up/Down arrows, ] / [, PgUp / PgDn, Keypad +/-, . / ,
                // Left / Right: Left/Right arrows
                double rightIn = (Input.GetKey(KeyCode.UpArrow) || Input.GetKey(k.moveIn) || Input.GetKey(KeyCode.RightBracket) || Input.GetKey(KeyCode.KeypadPlus) || Input.GetKey(KeyCode.Period) || Input.GetKey(KeyCode.Return)) ? 1.0 : 0.0;
                double rightOut = (Input.GetKey(KeyCode.DownArrow) || Input.GetKey(k.moveOut) || Input.GetKey(KeyCode.LeftBracket) || Input.GetKey(KeyCode.KeypadMinus) || Input.GetKey(KeyCode.Comma) || Input.GetKey(KeyCode.Backslash)) ? 1.0 : 0.0;
                double rightX = Axis(k.moveRight, k.moveLeft);
                double rightY = isHybridMode ? 0.0 : Axis(k.moveUp, k.moveDown);
                double rightZ = rightIn - rightOut;
                var rightDir = new Vec3(rightX, rightY, rightZ);

                // 2. LEFT ARM (PSM2):
                // Front / Back (depth): W / S, E / Q
                // Left / Right: A / D
                double leftIn = (Input.GetKey(KeyCode.W) || Input.GetKey(KeyCode.E)) ? 1.0 : 0.0;
                double leftOut = (Input.GetKey(KeyCode.S) || Input.GetKey(KeyCode.Q)) ? 1.0 : 0.0;
                double leftX = Axis(KeyCode.D, KeyCode.A);
                double leftY = isHybridMode ? 0.0 : Axis(KeyCode.W, KeyCode.S);
                double leftZ = leftIn - leftOut;
                var leftDir = new Vec3(leftX, leftY, leftZ);

                // If LeftShift is held, arrow keys also route to left arm (backwards compatibility)
                if (Input.GetKey(k.leftHandModifier))
                {
                    c.virtualDelta[(int)HandSide.Left] += rightDir * step;
                }
                else
                {
                    c.virtualDelta[(int)HandSide.Right] += rightDir * step;
                }
                c.virtualDelta[(int)HandSide.Left] += leftDir * step;

                // 3. MOUSE CONTROL (Right-click drag in view plane, Scroll wheel for depth)
                if (k.mouseEnabled)
                {
                    int mSide = Input.GetKey(k.leftHandModifier) ? (int)HandSide.Left : (int)mouseActiveSide;
                    Vector3 mouse = Input.mousePosition;
                    if (Input.GetMouseButton(k.mouseButton))
                    {
                        if (dragging)
                        {
                            Vector3 d = mouse - lastMouse;
                            c.virtualDelta[mSide] += new Vec3(d.x, d.y, 0) * (k.mouseMetresPerPixel * fine);
                        }
                        dragging = true;
                    }
                    else
                    {
                        dragging = false;
                    }
                    lastMouse = mouse;
                    float scroll = Input.mouseScrollDelta.y;
                    if (Mathf.Abs(scroll) > 0f) c.virtualDelta[mSide] += new Vec3(0, 0, scroll * k.scrollMetresPerNotch * fine);
                }
            }
            catch (InvalidOperationException)
            {
                // project is on the new input system only
                failed = true;
                Debug.LogWarning("GloveTeleop: legacy Input is disabled (Player Settings > Active Input Handling), keyboard controls are off");
            }
        }

        static double Axis(KeyCode positive, KeyCode negative) => (Input.GetKey(positive) ? 1.0 : 0.0) - (Input.GetKey(negative) ? 1.0 : 0.0);
    }
}
