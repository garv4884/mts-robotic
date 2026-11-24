using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;

namespace GloveTeleop.Unity
{
    public static class UnityConversions
    {
        public static Vector3 ToUnity(this Vec3 v) => new Vector3((float)v.x, (float)v.y, (float)v.z);
        public static Vec3 ToCore(this Vector3 v) => new Vec3(v.x, v.y, v.z);
        public static Quaternion ToUnity(this Quat q) => new Quaternion((float)q.x, (float)q.y, (float)q.z, (float)q.w);
        public static Quat ToCore(this Quaternion q) => new Quat(q.x, q.y, q.z, q.w);

        public static RigidPose LocalPose(Transform t) => new RigidPose(t.localPosition.ToCore(), t.localRotation.ToCore(), t.localScale.x);
        public static RigidPose WorldPose(Transform t) => new RigidPose(t.position.ToCore(), t.rotation.ToCore(), t.lossyScale.x);

        public static bool IsUniform(Vector3 s)
        {
            float tolerance = 1e-4f * Mathf.Max(1f, Mathf.Abs(s.x));
            return Mathf.Abs(s.x - s.y) <= tolerance && Mathf.Abs(s.x - s.z) <= tolerance;
        }

        // pose of descendant expressed in ancestor's frame, built from the local transforms in double
        public static RigidPose RelativePose(Transform ancestor, Transform descendant)
        {
            if (ancestor == descendant) return RigidPose.Identity;
            var path = new List<Transform>();
            Transform t = descendant;
            while (t != null && t != ancestor)
            {
                path.Add(t);
                t = t.parent;
            }
            if (t == null) return WorldPose(ancestor).Inverse * WorldPose(descendant);
            RigidPose p = RigidPose.Identity;
            for (int i = path.Count - 1; i >= 0; i--) p = p * LocalPose(path[i]);
            return p;
        }

        // every transform from ancestor (exclusive) to descendant (inclusive) has uniform scale
        public static bool PathIsUniform(Transform ancestor, Transform descendant)
        {
            for (Transform t = descendant; t != null && t != ancestor; t = t.parent)
            {
                if (!IsUniform(t.localScale)) return false;
            }
            return true;
        }
    }

    // thread safe seconds since start, used for both receive stamps and the frame clock
    public static class MonotonicClock
    {
        static readonly long start = Stopwatch.GetTimestamp();

        public static double Now => (Stopwatch.GetTimestamp() - start) / (double)Stopwatch.Frequency;
    }
}
