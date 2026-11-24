// One Euro filters (Casiez et al., CHI 2012): adaptive low-pass that removes tremor and sensor jitter
// when the hand is still, but opens up when the hand moves fast so latency stays low.

using System;
using UnityEngine;

namespace SteveRokoko
{
    [Serializable]
    public sealed class OneEuroParams
    {
        [Tooltip("Cutoff (Hz) at rest. Lower = smoother but laggier when still.")]
        public float minCutoff = 1.2f;
        [Tooltip("How fast the cutoff rises with speed. Higher = less lag on fast moves.")]
        public float beta = 4f;
        [Tooltip("Cutoff (Hz) for the speed estimate.")]
        public float dCutoff = 1.0f;

        public static float Alpha(float cutoff, float dt)
        {
            float tau = 1f / (2f * Mathf.PI * Mathf.Max(1e-4f, cutoff));
            return 1f / (1f + tau / Mathf.Max(1e-5f, dt));
        }
    }

    public sealed class OneEuroVector3
    {
        Vector3 x, dx;
        bool init;

        public void Reset() => init = false;

        public Vector3 Filter(Vector3 value, float dt, OneEuroParams p)
        {
            if (!init || dt <= 0f) { x = value; dx = Vector3.zero; init = true; return value; }
            Vector3 rawD = (value - x) / dt;
            dx = Vector3.Lerp(dx, rawD, OneEuroParams.Alpha(p.dCutoff, dt));
            float cutoff = p.minCutoff + p.beta * dx.magnitude;
            x = Vector3.Lerp(x, value, OneEuroParams.Alpha(cutoff, dt));
            return x;
        }
    }

    public sealed class OneEuroQuaternion
    {
        Quaternion x;
        float speed;   // rad/s
        bool init;

        public void Reset() => init = false;

        public Quaternion Filter(Quaternion value, float dt, OneEuroParams p)
        {
            if (!init || dt <= 0f) { x = value; speed = 0f; init = true; return value; }
            if (Quaternion.Dot(x, value) < 0f) value = new Quaternion(-value.x, -value.y, -value.z, -value.w);
            float rawSpeed = Quaternion.Angle(x, value) * Mathf.Deg2Rad / dt;
            speed = Mathf.Lerp(speed, rawSpeed, OneEuroParams.Alpha(p.dCutoff, dt));
            float cutoff = p.minCutoff + p.beta * speed * 0.1f;   // 1 rad/s ~ 10 cm/s of "speed"
            x = Quaternion.Slerp(x, value, OneEuroParams.Alpha(cutoff, dt));
            return x;
        }
    }

    public sealed class OneEuroFloat
    {
        float x, dx;
        bool init;

        public void Reset() => init = false;

        public float Filter(float value, float dt, OneEuroParams p)
        {
            if (!init || dt <= 0f) { x = value; dx = 0f; init = true; return value; }
            dx = Mathf.Lerp(dx, (value - x) / dt, OneEuroParams.Alpha(p.dCutoff, dt));
            x = Mathf.Lerp(x, value, OneEuroParams.Alpha(p.minCutoff + p.beta * Mathf.Abs(dx), dt));
            return x;
        }
    }
}
