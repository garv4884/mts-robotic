#if UNITY_EDITOR
// EDITOR-ONLY demo driver + recorder for presentation videos (not part of the Quest build).
// In Play mode it builds the VR rig without a headset (SteveVRRig.ForceBuild), then steers the two robot
// instruments through the task's targets as a trainee would: each tip travels to a target (approaching from the
// endoscope side), closes its jaw on it, opens and moves on. The trainee's view (the rig's head camera: the
// theatre, the robot and the floating 3D endoscope screen) is written to an H.264 MP4 with Unity's MediaEncoder.
// Time.captureFramerate locks game time to the video frame rate, so the clip plays at real speed.
// Use: SteveVR.SteveDemoRecorder.Begin("C:/.../clip.mp4", 40f) in Play mode.

using System.Collections.Generic;
using SteveRokoko;
using UnityEditor.Media;
using UnityEngine;

namespace SteveVR
{
    public sealed class SteveDemoRecorder : MonoBehaviour
    {
        const int W = 1280, H = 720, Fps = 30;
        public static string Status { get; private set; } = "idle";

        string path;
        float maxSeconds;
        int frames, warmup;
        MediaEncoder encoder;
        RenderTexture rt, rtFlat;
        Texture2D tex;
        SteveRokokoTeleop teleop;
        readonly List<Transform> targets = new List<Transform>();
        readonly Vector3[] goal = new Vector3[2];
        readonly Vector3[] tipNow = new Vector3[2];
        readonly int[] targetOf = { -1, -1 };
        readonly float[] phaseT = new float[2];
        readonly int[] phase = new int[2]; // 0 travel, 1 descend, 2 close, 3 open/lift
        readonly HashSet<int> done = new HashSet<int>();
        readonly bool[] wasEngaged = new bool[2];
        int reached;
        float worstErr;
        Camera recCam;
        public static float PitchDeg = 22f;

        public static string Begin(string path, float maxSeconds)
        {
            SteveVRRig.ForceBuild();
            var go = new GameObject("[SteveDemoRecorder]");
            var r = go.AddComponent<SteveDemoRecorder>();
            r.path = path;
            r.maxSeconds = maxSeconds;
            Time.captureFramerate = Fps;
            Status = "starting";
            return "demo recorder started -> " + path;
        }

        void Update()
        {
            if (teleop == null)
            {
                teleop = FindAnyObjectByType<SteveRokokoTeleop>();
                if (teleop == null) return;
            }

            if (warmup++ < Fps * 2) { HoldHands(); return; } // let the rig, theatre and arms settle

            if (targets.Count == 0)
            {
                // Without a headset SteveVRHands never applies the input mode, and the teleop stays in its scene
                // default (Coil Pro), which ignores simulated hands. Drive it as the Controllers mode does.
                teleop.SetMode(SteveRokokoTeleop.Mode.Simulated);
                teleop.simulateWhenNoStream = true;
                teleop.collideWithScene = false;
                foreach (var t in FindObjectsByType<IsPinchableTarget>()) targets.Add(t.transform);
                if (targets.Count == 0) foreach (var t in FindObjectsByType<IsTarget>()) targets.Add(t.transform);
                Status = "targets=" + targets.Count;
            }

            for (int i = 0; i < 2; i++) Drive((Hand)i);
        }

        void HoldHands()
        {
            for (int i = 0; i < 2; i++)
            {
                var hr = teleop.GetHand((Hand)i);
                teleop.simulator.SetPose((Hand)i, teleop.simulator.Position((Hand)i), Quaternion.identity, 0f);
                if (hr.armIndex >= 0 && hr.armIndex < teleop.Arms.Count) tipNow[i] = teleop.Arms[hr.armIndex].Tip.position;
            }
        }

        void Drive(Hand h)
        {
            int i = (int)h;
            var hr = teleop.GetHand(h);
            if (hr.armIndex < 0 || hr.armIndex >= teleop.Arms.Count || !hr.engaged)
            {
                teleop.simulator.SetPose(h, teleop.simulator.Position(h), Quaternion.identity, 0f);
                wasEngaged[i] = false;
                return;
            }

            Vector3 tip = teleop.Arms[hr.armIndex].Tip.position;
            if (!wasEngaged[i]) { tipNow[i] = tip; wasEngaged[i] = true; } // (re)engaged: start from where the tip is
            Camera view = teleop.ViewCamera;
            Vector3 toCam = view != null ? -view.transform.forward : Vector3.up;

            if (targetOf[i] < 0)
            {
                // Next target: the nearest one not yet taken, preferring the targets on this instrument's side.
                float best = float.MaxValue;
                for (int k = 0; k < targets.Count; k++)
                {
                    if (done.Contains(k) || targetOf[1 - i] == k || targets[k] == null) continue;
                    float d = Vector3.Distance(tip, targets[k].position);
                    if (d < best) { best = d; targetOf[i] = k; }
                }

                if (targetOf[i] < 0) { goal[i] = tipNow[i]; }
                else { phase[i] = 0; phaseT[i] = 0f; tipNow[i] = tip; }
            }

            float grip = 0f;
            float dt = Time.deltaTime;
            if (targetOf[i] >= 0)
            {
                Vector3 tp = targets[targetOf[i]].position;
                Vector3 above = tp + toCam * 0.012f;
                phaseT[i] += dt;
                switch (phase[i])
                {
                    case 0: // travel above the target
                        tipNow[i] = Vector3.MoveTowards(tipNow[i], above, 0.035f * dt);
                        if ((tipNow[i] - above).sqrMagnitude < 1e-6f) { phase[i] = 1; phaseT[i] = 0f; }
                        break;
                    case 1: // descend onto it; go on only when the real tip is there (or after 3 s)
                        tipNow[i] = Vector3.MoveTowards(tipNow[i], tp, 0.015f * dt);
                        float err = Vector3.Distance(tip, tp);
                        if (err < 0.004f || phaseT[i] > 3f)
                        {
                            if (err < 0.004f) reached++;
                            worstErr = Mathf.Max(worstErr, err);
                            phase[i] = 2; phaseT[i] = 0f;
                        }

                        break;
                    case 2: // close the jaw and hold
                        grip = Mathf.Clamp01(phaseT[i] / 0.4f);
                        if (phaseT[i] > 0.9f) { phase[i] = 3; phaseT[i] = 0f; }
                        break;
                    default: // open and lift away, then the next target
                        grip = 1f - Mathf.Clamp01(phaseT[i] / 0.3f);
                        tipNow[i] = Vector3.MoveTowards(tipNow[i], above, 0.02f * dt);
                        if (phaseT[i] > 0.7f) { done.Add(targetOf[i]); targetOf[i] = -1; }
                        break;
                }
            }

            // The teleop maps the hand relative to its engage anchors: tip = tipPos0 + frame0 * (hand - handPos0) * scale.
            Vector3 hand = hr.handPos0 + Quaternion.Inverse(hr.frame0) * (tipNow[i] - hr.tipPos0) / Mathf.Max(0.01f, teleop.motionScale);
            teleop.simulator.SetPose(h, hand, hr.handRot0, grip);
        }

        void LateUpdate()
        {
            if (warmup < Fps * 2) return;
            var rig = SteveVRRig.Instance;
            if (rig == null || rig.Head == null) return;
            if (encoder == null)
            {
                var va = new VideoTrackAttributes { frameRate = new MediaRational(Fps), width = W, height = H, includeAlpha = false, bitRateMode = UnityEditor.VideoBitrateMode.Medium };
                encoder = new MediaEncoder(path, va);
                rt = new RenderTexture(W, H, 24) { antiAliasing = 8 };
                rtFlat = new RenderTexture(W, H, 0);
                tex = new Texture2D(W, H, TextureFormat.RGBA32, false);
                Status = "recording, targets=" + targets.Count;
            }

            // The trainee's eye, a step back and tilted down, wider: the robot arms working at the table and the
            // floating endoscope screen above them in one shot (the head itself looks straight at the screen).
            if (recCam == null)
            {
                recCam = new GameObject("[DemoCamera]").AddComponent<Camera>();
                recCam.CopyFrom(rig.Head);
                recCam.enabled = false;
                recCam.stereoTargetEye = StereoTargetEyeMask.None;
                recCam.fieldOfView = 68f;
            }

            Transform head = rig.Head.transform;
            Vector3 fwd = Vector3.ProjectOnPlane(head.forward, Vector3.up).normalized;
            recCam.transform.SetPositionAndRotation(head.position - fwd * 0.35f + Vector3.up * 0.12f,
                Quaternion.LookRotation(fwd, Vector3.up) * Quaternion.Euler(PitchDeg, 0f, 0f));
            recCam.targetTexture = rt;
            recCam.aspect = (float)W / H;
            recCam.Render();
            Graphics.Blit(rt, rtFlat);
            var prev = RenderTexture.active;
            RenderTexture.active = rtFlat;
            tex.ReadPixels(new Rect(0, 0, W, H), 0, 0);
            tex.Apply();
            RenderTexture.active = prev;
            encoder.AddFrame(tex);
            frames++;

            bool allDone = targets.Count > 0 && done.Count >= targets.Count && targetOf[0] < 0 && targetOf[1] < 0;
            if (frames >= maxSeconds * Fps || (allDone && frames > Fps * 3)) Stop(allDone ? "all targets done" : "time limit");
        }

        public static string End()
        {
            var r = FindAnyObjectByType<SteveDemoRecorder>();
            return r != null ? r.Stop("stopped by command") : Status;
        }

        string Stop(string why)
        {
            encoder?.Dispose();
            encoder = null;
            Time.captureFramerate = 0;
            if (rt != null) rt.Release();
            if (rtFlat != null) rtFlat.Release();
            if (recCam != null) Destroy(recCam.gameObject);
            Status = "done: " + frames + " frames (" + (frames / (float)Fps).ToString("F1") + " s), " + why + ", targets done " + done.Count + "/" + targets.Count + ", tip really reached " + reached + ", worst tip error " + (worstErr * 1000f).ToString("F1") + " mm -> " + path;
            enabled = false;
            Destroy(gameObject);
            return Status;
        }

        void OnDestroy()
        {
            if (encoder != null) Stop("play mode ended");
        }
    }
}
#endif
