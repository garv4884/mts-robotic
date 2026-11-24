// Sends Rokoko Studio Live packets (same JSON v3 schema, optional LZ4) to localhost so the full receive ->
// finger features -> teleop -> IK -> jaw pipeline can be exercised without Rokoko Studio or hardware.
// Leave it disabled for real sessions. Animate = scripted hand motion with periodic pinches; or turn
// Animate off and set the public pose fields from a test/inspector.

using System;
using System.Net.Sockets;
using Rokoko.Core;
using UnityEngine;

namespace SteveRokoko
{
    [DisallowMultipleComponent]
    public sealed class RokokoStreamEmulator : MonoBehaviour
    {
        public string host = "127.0.0.1";
        public int port = 14043;
        [Range(10, 120)] public float sendRate = 60f;
        public bool useLZ4 = false;
        public string actorName = "EmulatedActor";
        public bool sendLeft = true, sendRight = true;

        [Header("Pose")]
        public bool animate = true;
        [Tooltip("Hand centres in tracking space (m). Operator faces +Z.")]
        public Vector3 leftWrist = new Vector3(-0.18f, 1.05f, 0.35f);
        public Vector3 rightWrist = new Vector3(0.18f, 1.05f, 0.35f);
        public Vector3 leftEuler, rightEuler;
        [Range(0, 1)] public float leftPinch, rightPinch;
        [Range(0, 1)] public float leftFist, rightFist;
        [Tooltip("Amplitude of the scripted motion (m).")]
        public float motionAmplitude = 0.05f;

        UdpClient udp;
        float accumulator;
        float t;
        public int PacketsSent { get; private set; }

        void OnEnable()
        {
            udp = new UdpClient();
            accumulator = 0f;
        }

        void OnDisable()
        {
            try { udp?.Close(); } catch { }
            udp = null;
        }

        void Update()
        {
            if (udp == null) return;
            t += Time.unscaledDeltaTime;
            accumulator += Time.unscaledDeltaTime;
            if (accumulator < 1f / sendRate) return;
            accumulator = 0f;

            Vector3 lp = leftWrist, rp = rightWrist;
            Quaternion lr = Quaternion.Euler(leftEuler), rr = Quaternion.Euler(rightEuler);
            float lPinch = leftPinch, rPinch = rightPinch, lFist = leftFist, rFist = rightFist;
            if (animate)
            {
                float a = motionAmplitude;
                rp += new Vector3(a * Mathf.Sin(0.5f * t), 0.6f * a * Mathf.Sin(0.8f * t), 0.8f * a * Mathf.Sin(0.35f * t));
                lp += new Vector3(0.6f * a * Mathf.Sin(0.45f * t + 1f), 0.5f * a * Mathf.Sin(0.7f * t), 0.6f * a * Mathf.Sin(0.3f * t + 2f));
                rr = Quaternion.Euler(15f * Mathf.Sin(0.6f * t), 20f * Mathf.Sin(0.4f * t), 10f * Mathf.Sin(0.7f * t));
                lr = Quaternion.Euler(10f * Mathf.Sin(0.5f * t + 1f), -15f * Mathf.Sin(0.35f * t), 8f * Mathf.Sin(0.6f * t));
                rPinch = Pulse(t, 4f, 0f);
                lPinch = Pulse(t, 5f, 2f);
            }

            var body = new BodyFrame();
            if (sendLeft) FillHand(body, true, lp, lr, lPinch, lFist);
            if (sendRight) FillHand(body, false, rp, rr, rPinch, rFist);
            var frame = new LiveFrame_v4
            {
                version = 3,
                fps = sendRate,
                scene = new SceneFrame
                {
                    timestamp = t,
                    actors = new[]
                    {
                        new ActorFrame
                        {
                            name = actorName,
                            color = new[] { 255, 128, 0 },
                            meta = new ActorFrame.Meta { hasGloves = sendLeft || sendRight, hasLeftGlove = sendLeft, hasRightGlove = sendRight },
                            dimensions = new ActorFrame.Dimensions { totalHeight = 1.8f, hipHeight = 1f },
                            body = body,
                            face = new FaceFrame()
                        }
                    },
                    characters = new CharacterFrame[0],
                    props = new PropFrame[0]
                }
            };

            byte[] json = System.Text.Encoding.UTF8.GetBytes(JsonUtility.ToJson(frame));
            byte[] payload = useLZ4 ? LZ4Wrapper.Compress(json) : json;
            try { udp.Send(payload, payload.Length, host, port); PacketsSent++; }
            catch (Exception ex) { Debug.LogWarning("[SteveRokoko] emulator send failed: " + ex.Message); }
        }

        // smooth 0 -> 1 -> 0 pinch, closed for ~40% of the period
        static float Pulse(float time, float period, float phase)
        {
            float x = Mathf.Repeat(time + phase, period) / period;
            return Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.1f, 0.25f, x)) * (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.65f, 0.8f, x)));
        }

        static ActorJointFrame J(Vector3 p, Quaternion r) => new ActorJointFrame
        {
            position = new Vector3Frame { x = p.x, y = p.y, z = p.z },
            rotation = new Vector4Frame { x = r.x, y = r.y, z = r.z, w = r.w }
        };

        /// <summary>Simple hand model: fingers point along hand +Z, curl bends them toward -Y, thumb moves onto the index tip when pinching.</summary>
        static void FillHand(BodyFrame b, bool left, Vector3 wrist, Quaternion rot, float pinch, float fist)
        {
            float side = left ? -1f : 1f;   // thumb is on the medial side
            ActorJointFrame[] Finger(float x, float curlDeg)
            {
                var res = new ActorJointFrame[4];
                Vector3 p = wrist + rot * new Vector3(x, 0f, 0.09f);
                Vector3 dir = Vector3.forward;
                float[] len = { 0.045f, 0.028f, 0.022f };
                res[0] = J(p, rot);
                for (int k = 0; k < 3; k++)
                {
                    dir = Quaternion.AngleAxis(curlDeg, Vector3.right) * dir;
                    p += rot * (dir * len[k]);
                    res[k + 1] = J(p, rot);
                }
                return res;
            }

            float curl = Mathf.Lerp(5f, 80f, fist);
            var index = Finger(-0.03f * side, Mathf.Max(curl, 30f * pinch));
            var middle = Finger(-0.01f * side, curl);
            var ring = Finger(0.01f * side, curl);
            var little = Finger(0.03f * side, curl);

            Vector3 indexTip = new Vector3(index[3].position.x, index[3].position.y, index[3].position.z);
            Vector3 thumbBase = wrist + rot * new Vector3(-0.035f * side, -0.015f, 0.03f);
            Vector3 thumbOpen = wrist + rot * new Vector3(-0.08f * side, -0.01f, 0.07f);
            Vector3 thumbTip = Vector3.Lerp(thumbOpen, indexTip + rot * new Vector3(0f, -0.006f, 0f), pinch);
            var thumb = new[] { J(thumbBase, rot), J(Vector3.Lerp(thumbBase, thumbTip, 0.4f), rot), J(Vector3.Lerp(thumbBase, thumbTip, 0.75f), rot), J(thumbTip, rot) };

            if (left)
            {
                b.leftHand = J(wrist, rot);
                b.leftThumbProximal = thumb[0]; b.leftThumbMedial = thumb[1]; b.leftThumbDistal = thumb[2]; b.leftThumbTip = thumb[3];
                b.leftIndexProximal = index[0]; b.leftIndexMedial = index[1]; b.leftIndexDistal = index[2]; b.leftIndexTip = index[3];
                b.leftMiddleProximal = middle[0]; b.leftMiddleMedial = middle[1]; b.leftMiddleDistal = middle[2]; b.leftMiddleTip = middle[3];
                b.leftRingProximal = ring[0]; b.leftRingMedial = ring[1]; b.leftRingDistal = ring[2]; b.leftRingTip = ring[3];
                b.leftLittleProximal = little[0]; b.leftLittleMedial = little[1]; b.leftLittleDistal = little[2]; b.leftLittleTip = little[3];
            }
            else
            {
                b.rightHand = J(wrist, rot);
                b.rightThumbProximal = thumb[0]; b.rightThumbMedial = thumb[1]; b.rightThumbDistal = thumb[2]; b.rightThumbTip = thumb[3];
                b.rightIndexProximal = index[0]; b.rightIndexMedial = index[1]; b.rightIndexDistal = index[2]; b.rightIndexTip = index[3];
                b.rightMiddleProximal = middle[0]; b.rightMiddleMedial = middle[1]; b.rightMiddleDistal = middle[2]; b.rightMiddleTip = middle[3];
                b.rightRingProximal = ring[0]; b.rightRingMedial = ring[1]; b.rightRingDistal = ring[2]; b.rightRingTip = ring[3];
                b.rightLittleProximal = little[0]; b.rightLittleMedial = little[1]; b.rightLittleDistal = little[2]; b.rightLittleTip = little[3];
            }
        }
    }
}
