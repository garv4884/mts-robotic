// Sound for STEVE in VR, all generated in code (the project has no audio files): the operating room's tone and
// ventilator, the patient monitor's pulse beep, each arm's motors (louder and higher the faster its joints move),
// and short cues for clutch, grasp, pause / resume, a view change, the edge of reach, each trainee error and task completion.
// It only listens to the teleop and the VR state, so it never changes how anything behaves.

using System.Collections.Generic;
using SteveRokoko;
using UnityEngine;

namespace SteveVR
{
    public sealed class SteveVRAudio : MonoBehaviour
    {
        const int Rate = 44100;

        [Range(0f, 1f)] public float master = 0.8f;
        [Tooltip("Patient heart rate (beats per minute) for the monitor beep.")]
        public float heartRate = 72f;

        AudioSource ambience, ventilator, cues;
        AudioClip beep, clutchOn, clutchOff, grasp, release, pauseClip, resumeClip, viewClip, edgeClip, successClip, errorClip, motorClip;
        readonly Dictionary<PsmArm, (AudioSource src, float[] q)> motors = new Dictionary<PsmArm, (AudioSource, float[])>();
        SteveRokokoTeleop teleop;
        float nextBeep, nextEdge;
        bool wasClutch, wasPaused, wasComplete;
        readonly bool[] wasGrasp = new bool[2];
        ViewMode lastView;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Bootstrap()
        {
            UnityEngine.SceneManagement.SceneManager.sceneLoaded += (s, m) => Create();
            Create();
        }

        static void Create()
        {
            if (SteveVRRig.Instance == null || FindAnyObjectByType<SteveVRAudio>() != null) return;
            var go = new GameObject("[SteveVRAudio]");
            DontDestroyOnLoad(go);
            go.AddComponent<SteveVRAudio>();
        }

        void Start()
        {
            ambience = Source2D(Loop("OR room tone", 4f, RoomTone), 0.18f);
            ventilator = Source2D(Loop("Ventilator", 5f, Ventilator), 0.12f);
            cues = Source2D(null, 1f);
            ambience.Play();
            ventilator.Play();
            beep = Tone("Monitor beep", 0.09f, t => Sine(t, 980f) * Env(t, 0.005f, 0.09f));
            clutchOn = Tone("Clutch on", 0.05f, t => Sine(t, 520f) * Env(t, 0.002f, 0.05f) * 0.6f);
            clutchOff = Tone("Clutch off", 0.05f, t => Sine(t, 700f) * Env(t, 0.002f, 0.05f) * 0.6f);
            grasp = Tone("Grasp", 0.035f, t => Noise() * Env(t, 0.001f, 0.035f) * 0.5f + Sine(t, 1800f) * Env(t, 0.001f, 0.02f) * 0.3f);
            release = Tone("Release", 0.03f, t => Noise() * Env(t, 0.001f, 0.03f) * 0.3f);
            pauseClip = Tone("Pause", 0.32f, t => Sine(t, t < 0.16f ? 660f : 440f) * Env(t % 0.16f, 0.005f, 0.15f) * 0.6f);
            resumeClip = Tone("Resume", 0.32f, t => Sine(t, t < 0.16f ? 440f : 660f) * Env(t % 0.16f, 0.005f, 0.15f) * 0.6f);
            viewClip = Tone("View", 0.08f, t => Sine(t, 880f) * Env(t, 0.003f, 0.08f) * 0.4f);
            edgeClip = Tone("Edge of reach", 0.06f, t => Sine(t, 220f) * Env(t, 0.004f, 0.06f) * 0.5f);
            successClip = Tone("Task complete", 0.9f, t => Sine(t, t < 0.2f ? 523f : t < 0.4f ? 659f : t < 0.6f ? 784f : 1047f) * Env(t % 0.2f, 0.005f, 0.25f) * 0.6f);
            // An error (collision, clash, tissue, drop, missed grasp): a low, short double buzz, distinct from every other cue.
            errorClip = Tone("Error", 0.26f, t => (Saw(t, 150f) * 0.5f + Sine(t, 300f) * 0.3f) * Env(t % 0.13f, 0.004f, 0.11f) * 0.55f);
            OramaVR.SteveLink.SteveSessionMetrics.ErrorRaised += OnError;
            UnityEngine.SceneManagement.SceneManager.sceneLoaded += OnSceneLoaded;
            motorClip = Loop("Motor", 1f, t => (Saw(t, 110f) * 0.5f + Saw(t, 220f) * 0.25f + Sine(t, 330f) * 0.2f + Noise() * 0.08f) * 0.5f);
            lastView = SteveVRRig.View;
            wasPaused = SteveVRHands.Paused;
        }

        void OnDestroy()
        {
            OramaVR.SteveLink.SteveSessionMetrics.ErrorRaised -= OnError;
            UnityEngine.SceneManagement.SceneManager.sceneLoaded -= OnSceneLoaded;
        }

        void OnSceneLoaded(UnityEngine.SceneManagement.Scene s, UnityEngine.SceneManagement.LoadSceneMode m) => nextListenerCheck = 0f; // fix the listeners on the first frame

        float nextError;
        void OnError(string what, int hand)
        {
            if (Time.unscaledTime < nextError || cues == null) return;
            nextError = Time.unscaledTime + 0.3f;
            cues.PlayOneShot(errorClip, 0.55f * master);
        }

        void Update()
        {
            AudioListenerFollowsHead();
            if (teleop == null)
            {
                teleop = FindAnyObjectByType<SteveRokokoTeleop>();
                motors.Clear();
            }

            float now = Time.unscaledTime;
            if (now >= nextBeep)
            {
                nextBeep = now + 60f / Mathf.Max(30f, heartRate);
                cues.PlayOneShot(beep, 0.12f * master);
            }

            if (SteveVRHands.Paused != wasPaused)
            {
                cues.PlayOneShot(SteveVRHands.Paused ? pauseClip : resumeClip, 0.5f * master);
                wasPaused = SteveVRHands.Paused;
            }

            if (SteveVRRig.View != lastView)
            {
                cues.PlayOneShot(viewClip, 0.4f * master);
                lastView = SteveVRRig.View;
            }

            var metrics = OramaVR.SteveLink.SteveSessionMetrics.Current;
            bool complete = metrics != null && metrics.Complete;
            if (complete && !wasComplete) cues.PlayOneShot(successClip, 0.7f * master);
            wasComplete = complete;

            if (teleop == null) return;
            if (teleop.Clutched != wasClutch)
            {
                cues.PlayOneShot(teleop.Clutched ? clutchOn : clutchOff, 0.45f * master);
                wasClutch = teleop.Clutched;
            }

            for (int i = 0; i < 2; i++)
            {
                var h = teleop.GetHand((SteveRokoko.Hand)i);
                if (h.grasp != wasGrasp[i]) cues.PlayOneShot(h.grasp ? grasp : release, 0.5f * master);
                wasGrasp[i] = h.grasp;
                if (h.atPositionLimit && now >= nextEdge)
                {
                    cues.PlayOneShot(edgeClip, 0.25f * master);
                    nextEdge = now + 0.35f;
                }
            }

            Motors();
        }

        /// <summary>Each arm hums from its yaw link, louder and higher with joint speed (silent when still).</summary>
        void Motors()
        {
            float dt = Mathf.Max(1e-4f, Time.unscaledDeltaTime);
            foreach (var arm in teleop.Arms)
            {
                if (arm == null || !arm.IsAlive) continue;
                if (!motors.TryGetValue(arm, out var m))
                {
                    var go = new GameObject("Motor " + arm.Name);
                    go.transform.SetParent(arm.joints[0].t, false);
                    var src = go.AddComponent<AudioSource>();
                    src.clip = motorClip;
                    src.loop = true;
                    src.spatialBlend = 1f;
                    src.minDistance = 0.3f;
                    src.maxDistance = 4f;
                    src.volume = 0f;
                    src.Play();
                    m = (src, (float[])arm.q.Clone());
                    motors[arm] = m;
                }

                float speed = 0f;
                for (int j = 0; j < PsmArm.Dof; j++) speed += Mathf.Abs(arm.q[j] - m.q[j]) * (arm.joints[j].prismatic ? 10f : 1f);
                speed /= dt;
                System.Array.Copy(arm.q, m.q, PsmArm.Dof);
                float target = Mathf.Clamp01(speed / 3f);
                m.src.volume = Mathf.Lerp(m.src.volume, target * 0.35f * master, 0.25f);
                m.src.pitch = Mathf.Lerp(m.src.pitch, 0.8f + target * 0.7f, 0.25f);
            }
        }

        // Exactly one listener, on the headset camera. Checked every half second, not once: each scene load brings
        // STEVE's own cameras (and their listeners) back, and two listeners make Unity warn every frame.
        float nextListenerCheck;
        void AudioListenerFollowsHead()
        {
            var rig = SteveVRRig.Instance;
            if (rig == null || rig.Head == null || Time.unscaledTime < nextListenerCheck) return;
            nextListenerCheck = Time.unscaledTime + 0.5f;
            var mine = rig.Head.GetComponent<AudioListener>();
            if (mine == null) mine = rig.Head.gameObject.AddComponent<AudioListener>();
            mine.enabled = true;
            foreach (var l in FindObjectsByType<AudioListener>())
                if (l != mine && l.enabled) l.enabled = false;
        }

        // ------------------------------------------------------------------ synthesis

        AudioSource Source2D(AudioClip clip, float volume)
        {
            var s = gameObject.AddComponent<AudioSource>();
            s.clip = clip;
            s.loop = clip != null;
            s.spatialBlend = 0f;
            s.volume = volume * master;
            s.playOnAwake = false;
            return s;
        }

        static System.Random rng = new System.Random(5);
        static float Noise() => (float)(rng.NextDouble() * 2.0 - 1.0);
        static float Sine(float t, float f) => Mathf.Sin(2f * Mathf.PI * f * t);
        static float Saw(float t, float f) => 2f * (t * f - Mathf.Floor(t * f + 0.5f));
        static float Env(float t, float attack, float length) => t < attack ? t / attack : Mathf.Clamp01(1f - (t - attack) / Mathf.Max(1e-4f, length - attack));

        static float lp;
        static float RoomTone(float t)
        {
            lp = lp * 0.985f + Noise() * 0.015f; // brownish noise: air handling
            return lp * 3f + Sine(t, 50f) * 0.05f + Sine(t, 100f) * 0.03f;
        }

        static float vlp;
        static float Ventilator(float t)
        {
            vlp = vlp * 0.9f + Noise() * 0.1f;
            float breath = t < 1.6f ? Mathf.Sin(Mathf.PI * t / 1.6f) : t < 3.8f ? 0.45f * Mathf.Sin(Mathf.PI * (t - 1.6f) / 2.2f) : 0f;
            return vlp * breath * 1.5f;
        }

        static AudioClip Tone(string name, float seconds, System.Func<float, float> f)
        {
            int n = Mathf.CeilToInt(seconds * Rate);
            var data = new float[n];
            for (int i = 0; i < n; i++) data[i] = Mathf.Clamp(f(i / (float)Rate), -1f, 1f);
            var clip = AudioClip.Create(name, n, 1, Rate, false);
            clip.SetData(data, 0);
            return clip;
        }

        /// <summary>A seamless loop: the end cross-fades into the start.</summary>
        static AudioClip Loop(string name, float seconds, System.Func<float, float> f)
        {
            int n = Mathf.CeilToInt(seconds * Rate), fade = Rate / 20;
            var data = new float[n + fade];
            for (int i = 0; i < data.Length; i++) data[i] = Mathf.Clamp(f(i / (float)Rate), -1f, 1f);
            for (int i = 0; i < fade; i++)
            {
                float a = i / (float)fade;
                data[i] = data[i] * a + data[n + i] * (1f - a);
            }

            var clip = AudioClip.Create(name, n, 1, Rate, false);
            System.Array.Resize(ref data, n);
            clip.SetData(data, 0);
            return clip;
        }
    }
}
