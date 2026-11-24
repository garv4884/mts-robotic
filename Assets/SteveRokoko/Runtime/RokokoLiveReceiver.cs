// Receives the Rokoko Studio Live stream (Unity / JSON v3 preset, LZ4 or plain) and turns the
// selected actor's gloves into per-hand wrist poses + finger features.
//
// This deliberately does NOT go through Rokoko's StudioManager/Actor humanoid retargeting: for
// teleoperation we want the raw tracked wrist pose (Coil Pro gives it absolutely, drift-free) and the
// finger geometry, not an avatar with T-pose offsets. Only one process may bind the port, so do not
// also run a StudioManager in the same scene.

using System;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using Rokoko.Core;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace SteveRokoko
{
    public enum Hand { Left = 0, Right = 1 }

    /// <summary>One hand as reported by the glove stream, in Rokoko/Unity tracking space.</summary>
    public struct GloveHand
    {
        public bool valid;
        public Vector3 wristPosition;     // metres, tracking space
        public Quaternion wristRotation;  // tracking space
        public Vector3 handForward;       // wrist -> middle knuckle, tracking space
        public float pinchDistance;       // thumb tip <-> index tip (m)
        public float curl;                // 0 = flat hand, 1 = full fist (uncalibrated)
        // Per finger, for hand signs (STEVE VR gestures): curls 0 = straight .. 1 = fully bent; thumb-tip distances (m,
        // -1 = unknown); palm normal (out of the palm, tracking space).
        public float indexCurl, middleCurl, ringCurl, littleCurl;
        public float thumbMiddle, thumbRing;
        public Vector3 palmNormal;
    }

    [DefaultExecutionOrder(-200)]
    [DisallowMultipleComponent]
    public sealed class RokokoLiveReceiver : MonoBehaviour
    {
        [Tooltip("Must match the port of the Custom/Unity Live Stream target in Rokoko Studio.")]
        public int port = 14043;
        [Tooltip("Actor (profile) name to follow. Empty = first actor that has gloves.")]
        public string actorName = "";
        [Tooltip("A hand with no new packet for this long (s) is reported as not tracked.")]
        public float staleAfterSeconds = 0.3f;

        [Tooltip("Blend each new stream frame in over one stream period, so the hands move smoothly at the app's frame rate instead of in steps at the stream rate (adds about one stream frame of delay).")]
        public bool smoothToFrameRate = true;

        /// <summary>The latest stream frame per hand, as received.</summary>
        public GloveHand Left { get; private set; }
        public GloveHand Right { get; private set; }
        /// <summary>Measured time between stream frames (s).</summary>
        public float StreamPeriod { get; private set; } = 1f / 60f;
        public bool Listening => thread != null && thread.IsAlive;
        public bool HasStream => Listening && SecondsSinceLastFrame < staleAfterSeconds;
        public float SecondsSinceLastFrame => lastFrameTicks == 0 ? float.PositiveInfinity : (float)((clock.ElapsedTicks - Interlocked.Read(ref lastFrameTicks)) / (double)Stopwatch.Frequency);
        public float StreamFps { get; private set; }
        public string CurrentActor { get; private set; } = "";
        public string Status { get; private set; } = "not started";
        public int FramesReceived => framesReceived;

        /// <summary>A hand for this frame: smoothed to the frame rate (see smoothToFrameRate), else the latest frame.</summary>
        public GloveHand Get(Hand h) => smoothToFrameRate ? (h == Hand.Left ? shownLeft : shownRight) : (h == Hand.Left ? Left : Right);

        GloveHand shownLeft, shownRight, fromLeft, fromRight;
        float blendStart;
        long lastArrivalTicks;

        UdpClient client;
        Thread thread;
        volatile bool running;
        readonly object gate = new object();
        LiveFrame_v4 pending;
        long pendingTicks;
        int framesReceived, parseErrors;
        long lastFrameTicks;
        readonly Stopwatch clock = Stopwatch.StartNew();
        int fpsFrames;
        float fpsTimer;

        void OnEnable() => StartListening();
        void OnDisable() => StopListening();

        public void StartListening()
        {
            if (Listening) return;
            try
            {
                client = new UdpClient();
                client.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                client.Client.ReceiveBufferSize = 1 << 20;
                client.Client.Bind(new IPEndPoint(IPAddress.Any, port));
                client.Client.ReceiveTimeout = 500;
            }
            catch (Exception ex)
            {
                Status = $"cannot bind UDP {port}: {ex.Message}";
                Debug.LogError($"[SteveRokoko] {Status}. Is Rokoko StudioManager or another app already using the port?");
                client?.Close();
                client = null;
                return;
            }
            running = true;
            thread = new Thread(ReceiveLoop) { IsBackground = true, Name = "SteveRokoko UDP" };
            thread.Start();
            Status = $"listening on UDP {port}";
        }

        public void StopListening()
        {
            running = false;
            try { client?.Close(); } catch { }
            try { if (thread != null && thread.IsAlive) thread.Join(600); } catch { }
            thread = null;
            client = null;
            Left = default;
            Right = default;
            Status = "stopped";
        }

        void ReceiveLoop()
        {
            var any = new IPEndPoint(IPAddress.Any, 0);
            while (running)
            {
                byte[] data;
                try { data = client.Receive(ref any); }
                catch (SocketException) { continue; }          // timeout: loop to re-check `running`
                catch (ObjectDisposedException) { break; }
                catch (Exception) { if (!running) break; continue; }
                if (data == null || data.Length == 0) continue;

                try
                {
                    byte[] json = data[0] == (byte)'{' ? data : LZ4Wrapper.Decompress(data);
                    if (json == null || json.Length == 0) { parseErrors++; continue; }
                    var frame = JsonUtility.FromJson<LiveFrame_v4>(System.Text.Encoding.UTF8.GetString(json));
                    if (frame == null) { parseErrors++; continue; }
                    long now = clock.ElapsedTicks;
                    lock (gate) { pending = frame; pendingTicks = now; }
                    Interlocked.Exchange(ref lastFrameTicks, now);
                    Interlocked.Increment(ref framesReceived);
                }
                catch (Exception) { parseErrors++; }
            }
        }

        void Update()
        {
            LiveFrame_v4 frame;
            long ticks;
            lock (gate) { frame = pending; pending = null; ticks = pendingTicks; }

            if (frame != null)
            {
                fpsFrames++;
                // Stream period from the arrival times (smoothed: network delivery is jittery).
                if (lastArrivalTicks != 0)
                {
                    float gap = (float)((ticks - lastArrivalTicks) / (double)Stopwatch.Frequency);
                    if (gap > 0.004f && gap < 0.2f) StreamPeriod = Mathf.Lerp(StreamPeriod, gap, 0.1f);
                }

                lastArrivalTicks = ticks;
                if (TrySelectActor(frame, out ActorFrame actor))
                {
                    CurrentActor = actor.name;
                    bool anyGlove = actor.meta.hasGloves || actor.meta.hasLeftGlove || actor.meta.hasRightGlove;
                    Left = ExtractHand(actor.body, Hand.Left, !anyGlove || actor.meta.hasLeftGlove);
                    Right = ExtractHand(actor.body, Hand.Right, !anyGlove || actor.meta.hasRightGlove);
                    Status = $"streaming '{actor.name}'";
                    // Blend from what is shown now to this frame over one stream period.
                    fromLeft = shownLeft;
                    fromRight = shownRight;
                    blendStart = Time.unscaledTime;
                }
                else Status = "stream has no actor";
            }

            float a = Mathf.Clamp01((Time.unscaledTime - blendStart) / Mathf.Clamp(StreamPeriod, 0.008f, 0.05f));
            shownLeft = Blend(fromLeft, Left, a);
            shownRight = Blend(fromRight, Right, a);

            fpsTimer += Time.unscaledDeltaTime;
            if (fpsTimer >= 1f) { StreamFps = fpsFrames / fpsTimer; fpsFrames = 0; fpsTimer = 0f; }

            if (!HasStream)
            {
                if (Left.valid || Right.valid) { Left = default; Right = default; }
                shownLeft = shownRight = fromLeft = fromRight = default;
                if (Listening) Status = framesReceived == 0 ? $"listening on UDP {port} - no data yet" : $"stream lost ({SecondsSinceLastFrame:F1}s)";
            }
        }

        bool TrySelectActor(LiveFrame_v4 frame, out ActorFrame actor)
        {
            actor = default;
            var actors = frame.scene.actors;
            if (actors == null || actors.Length == 0) return false;
            if (!string.IsNullOrEmpty(actorName))
            {
                foreach (var a in actors)
                    if (string.Equals(a.name, actorName, StringComparison.OrdinalIgnoreCase)) { actor = a; return true; }
                return false;
            }
            foreach (var a in actors)
                if (a.meta.hasGloves || a.meta.hasLeftGlove || a.meta.hasRightGlove) { actor = a; return true; }
            actor = actors[0];
            return true;
        }

        /// <summary>a = 0: from, a = 1: to. A hand that was not valid before starts at the new frame (no glide in).</summary>
        static GloveHand Blend(GloveHand from, GloveHand to, float a)
        {
            if (!to.valid || !from.valid || a >= 1f) return to;
            var g = to;
            g.wristPosition = Vector3.Lerp(from.wristPosition, to.wristPosition, a);
            g.wristRotation = Quaternion.Slerp(from.wristRotation, to.wristRotation, a);
            g.handForward = Vector3.Slerp(from.handForward, to.handForward, a);
            g.palmNormal = Vector3.Slerp(from.palmNormal, to.palmNormal, a);
            g.pinchDistance = from.pinchDistance >= 0f && to.pinchDistance >= 0f ? Mathf.Lerp(from.pinchDistance, to.pinchDistance, a) : to.pinchDistance;
            g.thumbMiddle = from.thumbMiddle >= 0f && to.thumbMiddle >= 0f ? Mathf.Lerp(from.thumbMiddle, to.thumbMiddle, a) : to.thumbMiddle;
            g.thumbRing = from.thumbRing >= 0f && to.thumbRing >= 0f ? Mathf.Lerp(from.thumbRing, to.thumbRing, a) : to.thumbRing;
            g.curl = Mathf.Lerp(from.curl, to.curl, a);
            g.indexCurl = Mathf.Lerp(from.indexCurl, to.indexCurl, a);
            g.middleCurl = Mathf.Lerp(from.middleCurl, to.middleCurl, a);
            g.ringCurl = Mathf.Lerp(from.ringCurl, to.ringCurl, a);
            g.littleCurl = Mathf.Lerp(from.littleCurl, to.littleCurl, a);
            return g;
        }

        // ------------------------------------------------------------------ hand features

        static Vector3 P(ActorJointFrame j) => new Vector3(j.position.x, j.position.y, j.position.z);
        static Quaternion R(ActorJointFrame j) => new Quaternion(j.rotation.x, j.rotation.y, j.rotation.z, j.rotation.w);

        static GloveHand ExtractHand(BodyFrame b, Hand h, bool present)
        {
            var g = new GloveHand();
            if (b == null || !present) return g;
            bool L = h == Hand.Left;
            ActorJointFrame wrist = L ? b.leftHand : b.rightHand;
            Quaternion rot = R(wrist);
            float qn = rot.x * rot.x + rot.y * rot.y + rot.z * rot.z + rot.w * rot.w;
            if (qn < 0.5f || float.IsNaN(qn)) return g;   // no data for this hand
            rot = Normalize(rot);

            Vector3 w = P(wrist);
            Vector3 thumbTip = P(L ? b.leftThumbTip : b.rightThumbTip);
            Vector3 indexTip = P(L ? b.leftIndexTip : b.rightIndexTip);
            Vector3 middleProx = P(L ? b.leftMiddleProximal : b.rightMiddleProximal);

            float curl = 0f; int n = 0;
            float ci = FingerCurl(w, L ? b.leftIndexProximal : b.rightIndexProximal, L ? b.leftIndexMedial : b.rightIndexMedial, L ? b.leftIndexDistal : b.rightIndexDistal, L ? b.leftIndexTip : b.rightIndexTip, ref n);
            float cm = FingerCurl(w, L ? b.leftMiddleProximal : b.rightMiddleProximal, L ? b.leftMiddleMedial : b.rightMiddleMedial, L ? b.leftMiddleDistal : b.rightMiddleDistal, L ? b.leftMiddleTip : b.rightMiddleTip, ref n);
            float cr = FingerCurl(w, L ? b.leftRingProximal : b.rightRingProximal, L ? b.leftRingMedial : b.rightRingMedial, L ? b.leftRingDistal : b.rightRingDistal, L ? b.leftRingTip : b.rightRingTip, ref n);
            float cl = FingerCurl(w, L ? b.leftLittleProximal : b.rightLittleProximal, L ? b.leftLittleMedial : b.rightLittleMedial, L ? b.leftLittleDistal : b.rightLittleDistal, L ? b.leftLittleTip : b.rightLittleTip, ref n);
            curl = ci + cm + cr + cl;
            g.indexCurl = ci; g.middleCurl = cm; g.ringCurl = cr; g.littleCurl = cl;
            Vector3 middleTip = P(L ? b.leftMiddleTip : b.rightMiddleTip), ringTip = P(L ? b.leftRingTip : b.rightRingTip);
            bool thumbOk = (thumbTip - w).sqrMagnitude > 1e-8f;
            g.thumbMiddle = thumbOk && (middleTip - w).sqrMagnitude > 1e-8f ? Vector3.Distance(thumbTip, middleTip) : -1f;
            g.thumbRing = thumbOk && (ringTip - w).sqrMagnitude > 1e-8f ? Vector3.Distance(thumbTip, ringTip) : -1f;
            // Palm normal from the knuckle line and the hand's forward: out of the palm for both hands.
            Vector3 across = P(L ? b.leftIndexProximal : b.rightIndexProximal) - P(L ? b.leftLittleProximal : b.rightLittleProximal);
            Vector3 along = middleProx - w;
            Vector3 pn = L ? Vector3.Cross(across, along) : Vector3.Cross(along, across);
            g.palmNormal = pn.sqrMagnitude > 1e-10f ? pn.normalized : rot * Vector3.down;

            g.valid = true;
            g.wristPosition = w;
            g.wristRotation = rot;
            Vector3 fwd = middleProx - w;
            g.handForward = fwd.sqrMagnitude > 1e-6f ? fwd.normalized : rot * Vector3.forward;
            g.pinchDistance = (thumbTip - indexTip).sqrMagnitude > 0f ? Vector3.Distance(thumbTip, indexTip) : -1f;
            g.curl = n > 0 ? curl / n : 0f;
            return g;
        }

        /// <summary>Sum of MCP+PIP+DIP flexion from joint positions, normalised so ~240° = 1 (full fist).</summary>
        static float FingerCurl(Vector3 wrist, ActorJointFrame prox, ActorJointFrame med, ActorJointFrame dist, ActorJointFrame tip, ref int n)
        {
            Vector3 a = P(prox) - wrist, b = P(med) - P(prox), c = P(dist) - P(med), d = P(tip) - P(dist);
            if (a.sqrMagnitude < 1e-8f || b.sqrMagnitude < 1e-8f || c.sqrMagnitude < 1e-8f || d.sqrMagnitude < 1e-8f) return 0f;
            n++;
            float bend = Vector3.Angle(a, b) + Vector3.Angle(b, c) + Vector3.Angle(c, d);
            return Mathf.Clamp01(bend / 240f);
        }

        static Quaternion Normalize(Quaternion q)
        {
            float m = Mathf.Sqrt(q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w);
            return new Quaternion(q.x / m, q.y / m, q.z / m, q.w / m);
        }
    }
}
