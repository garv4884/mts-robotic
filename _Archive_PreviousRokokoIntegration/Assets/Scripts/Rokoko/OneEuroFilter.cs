// OneEuroFilter.cs
// A scalar and Vector3 One-Euro Filter implementation for Unity.
// One-Euro is the gold-standard real-time smoothing filter for tracked input;
// it minimises lag during fast motion while suppressing jitter at rest —
// ideal for use with Coil Pro which already removes gross drift, leaving only
// high-frequency noise to eliminate.
//
// Reference: Géry Casiez, Nicolas Roussel, Daniel Vogel (CHI 2012)
//   "1€ Filter: A Simple Speed-based Low-pass Filter for Noisy Input in Interactive Systems"

using UnityEngine;

namespace STEVE.Rokoko
{
    // ------------------------------------------------------------------ //
    // Scalar One-Euro Filter                                               //
    // ------------------------------------------------------------------ //

    public class OneEuroFilter
    {
        private readonly float _minCutoff;
        private readonly float _beta;
        private readonly float _dCutoff;

        private float _xPrev;
        private float _dxPrev;
        private bool  _initialized;

        /// <param name="minCutoff">Minimum cutoff frequency (Hz). Lower = smoother at rest.</param>
        /// <param name="beta">Speed coefficient. Higher = more responsive to fast motion.</param>
        /// <param name="dCutoff">Cutoff for the derivative. Typically 1 Hz.</param>
        public OneEuroFilter(float minCutoff = 1f, float beta = 0f, float dCutoff = 1f)
        {
            _minCutoff = minCutoff;
            _beta      = beta;
            _dCutoff   = dCutoff;
        }

        public float Filter(float x, float dt)
        {
            if (!_initialized)
            {
                _xPrev       = x;
                _dxPrev      = 0f;
                _initialized = true;
                return x;
            }

            // Derivative (speed estimate)
            float dx    = (x - _xPrev) / dt;
            float dxHat = LowPassFilter(dx, _dxPrev, Alpha(_dCutoff, dt));
            _dxPrev = dxHat;

            // Adaptive cutoff
            float cutoff = _minCutoff + _beta * Mathf.Abs(dxHat);
            float xHat   = LowPassFilter(x, _xPrev, Alpha(cutoff, dt));
            _xPrev = xHat;

            return xHat;
        }

        public void Reset()
        {
            _initialized = false;
            _xPrev = 0f;
            _dxPrev = 0f;
        }

        private static float Alpha(float cutoff, float dt)
        {
            float tau = 1f / (2f * Mathf.PI * cutoff);
            return 1f / (1f + tau / dt);
        }

        private static float LowPassFilter(float x, float prev, float alpha) =>
            alpha * x + (1f - alpha) * prev;
    }

    // ------------------------------------------------------------------ //
    // Vector3 One-Euro Filter (per-axis)                                  //
    // ------------------------------------------------------------------ //

    public class OneEuroFilterVec3
    {
        private readonly OneEuroFilter _fx;
        private readonly OneEuroFilter _fy;
        private readonly OneEuroFilter _fz;

        public OneEuroFilterVec3(float minCutoff = 1f, float beta = 0f, float dCutoff = 1f)
        {
            _fx = new OneEuroFilter(minCutoff, beta, dCutoff);
            _fy = new OneEuroFilter(minCutoff, beta, dCutoff);
            _fz = new OneEuroFilter(minCutoff, beta, dCutoff);
        }

        public Vector3 Filter(Vector3 v, float dt) =>
            new Vector3(
                _fx.Filter(v.x, dt),
                _fy.Filter(v.y, dt),
                _fz.Filter(v.z, dt));

        public void Reset()
        {
            _fx.Reset();
            _fy.Reset();
            _fz.Reset();
        }
    }

    // ------------------------------------------------------------------ //
    // Quaternion One-Euro Filter (filters each euler angle independently) //
    // ------------------------------------------------------------------ //

    public class OneEuroFilterQuat
    {
        private readonly OneEuroFilter _fx;
        private readonly OneEuroFilter _fy;
        private readonly OneEuroFilter _fz;
        private readonly OneEuroFilter _fw;

        public OneEuroFilterQuat(float minCutoff = 1f, float beta = 0f, float dCutoff = 1f)
        {
            _fx = new OneEuroFilter(minCutoff, beta, dCutoff);
            _fy = new OneEuroFilter(minCutoff, beta, dCutoff);
            _fz = new OneEuroFilter(minCutoff, beta, dCutoff);
            _fw = new OneEuroFilter(minCutoff, beta, dCutoff);
        }

        public Quaternion Filter(Quaternion q, float dt)
        {
            float x = _fx.Filter(q.x, dt);
            float y = _fy.Filter(q.y, dt);
            float z = _fz.Filter(q.z, dt);
            float w = _fw.Filter(q.w, dt);
            // Re-normalise to keep it a valid rotation
            return new Quaternion(x, y, z, w).normalized;
        }

        public void Reset()
        {
            _fx.Reset();
            _fy.Reset();
            _fz.Reset();
            _fw.Reset();
        }
    }
}
