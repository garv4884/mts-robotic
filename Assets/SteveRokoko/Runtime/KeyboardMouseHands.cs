// Keyboard + mouse stand-in for the operator's hands.
//  * Simulated mode: drives position, rotation and grip of a virtual hand (no hardware needed).
//  * Gloves-only mode (Smartgloves without Coil Pro): drives only the wrist POSITION, because without the
//    Coil Pro the gloves report orientation and fingers but no absolute wrist translation.
// Keys avoid everything STEVE's Manager already uses (Esc, O, V, R, D, 0-9, left mouse).

using System;
using UnityEngine;

namespace SteveRokoko
{
    [Serializable]
    public sealed class KeyboardMouseHands
    {
        [Tooltip("Operator-space hand speed (m/s). Multiplied by the motion scale before reaching the tool.")]
        public float moveSpeed = 0.12f;
        [Tooltip("Speed multiplier while holding Left Shift (precision moves).")]
        public float fineMultiplier = 0.25f;
        public float mouseRotateDegPerPixel = 0.25f;
        public float mouseMoveMetresPerPixel = 0.0006f;
        public float scrollGripStep = 0.12f;

        [NonSerialized] public Hand activeHand = Hand.Right;
        readonly Vector3[] pos = { new Vector3(-0.15f, 0f, 0f), new Vector3(0.15f, 0f, 0f) };
        readonly Quaternion[] rot = { Quaternion.identity, Quaternion.identity };
        readonly float[] grip = { 0f, 0f };
        readonly bool[] gripHeld = { false, false };
        Vector3 lastMouse;
        bool mouseInit;

        public Vector3 Position(Hand h) => pos[(int)h];
        public Quaternion Rotation(Hand h) => rot[(int)h];
        public float Grip(Hand h) => gripHeld[(int)h] ? 1f : grip[(int)h];

        public static readonly string Help =
            "Tab: switch hand   I/K J/L Y/H: move fwd/back left/right up/down   Middle-drag: move in screen plane\n" +
            "Right-drag: rotate wrist (pitch/yaw)   Right-drag + wheel: roll   Wheel: jaw   G (hold): close jaw   Shift: fine";

        /// <summary>Reads input for this frame. rotateWithMouse=false in Gloves-only mode (glove gives rotation).</summary>
        public void Tick(float dt, bool rotateWithMouse, bool gripWithInput)
        {
            if (Input.GetKeyDown(KeyCode.Tab)) activeHand = activeHand == Hand.Left ? Hand.Right : Hand.Left;
            int i = (int)activeHand;
            float speed = moveSpeed * (Input.GetKey(KeyCode.LeftShift) ? fineMultiplier : 1f);

            Vector3 v = Vector3.zero;
            if (Input.GetKey(KeyCode.I)) v.z += 1f;
            if (Input.GetKey(KeyCode.K)) v.z -= 1f;
            if (Input.GetKey(KeyCode.L)) v.x += 1f;
            if (Input.GetKey(KeyCode.J)) v.x -= 1f;
            if (Input.GetKey(KeyCode.Y)) v.y += 1f;
            if (Input.GetKey(KeyCode.H)) v.y -= 1f;
            pos[i] += v * (speed * dt);

            Vector3 mouse = Input.mousePosition;
            Vector3 md = mouseInit ? mouse - lastMouse : Vector3.zero;
            lastMouse = mouse;
            mouseInit = true;
            float fine = Input.GetKey(KeyCode.LeftShift) ? fineMultiplier : 1f;
            float wheel = Input.mouseScrollDelta.y;

            if (Input.GetMouseButton(2))
                pos[i] += new Vector3(md.x, md.y, 0f) * (mouseMoveMetresPerPixel * fine);

            if (Input.GetMouseButton(1) && rotateWithMouse)
            {
                float k = mouseRotateDegPerPixel * fine;
                // yaw about operator up, pitch about operator right (both extrinsic, feels like turning your wrist)
                rot[i] = Quaternion.AngleAxis(md.x * k, Vector3.up) * Quaternion.AngleAxis(-md.y * k, Vector3.right) * rot[i];
                if (Mathf.Abs(wheel) > 0f) rot[i] = Quaternion.AngleAxis(-wheel * 8f * fine, Vector3.forward) * rot[i];
            }
            else if (gripWithInput && Mathf.Abs(wheel) > 0f)
            {
                grip[i] = Mathf.Clamp01(grip[i] + wheel * scrollGripStep);
            }

            gripHeld[i] = gripWithInput && Input.GetKey(KeyCode.G);
        }

        public void ResetHand(Hand h)
        {
            int i = (int)h;
            pos[i] = new Vector3(h == Hand.Left ? -0.15f : 0.15f, 0f, 0f);
            rot[i] = Quaternion.identity;
            grip[i] = 0f;
        }

        /// <summary>Lets a test or script drive the virtual hand directly.</summary>
        public void SetPose(Hand h, Vector3 position, Quaternion rotation, float gripValue)
        {
            pos[(int)h] = position;
            rot[(int)h] = rotation;
            grip[(int)h] = Mathf.Clamp01(gripValue);
        }
    }
}
