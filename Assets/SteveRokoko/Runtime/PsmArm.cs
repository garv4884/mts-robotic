// SteveRokoko — Rokoko Smartgloves / Coil Pro teleoperation for the STEVE da Vinci simulator.
//
// PsmArm wraps one Patient Side Manipulator exactly the way the dVRK drives it over ROS:
// six actuated joints (outer yaw, outer pitch, insertion, tool roll, wrist pitch, wrist yaw)
// plus the jaw value that STEVE's JawMapper / IsPinchable scripts already read.
//
// Design rules (each one fixes a failure of the previous integration):
//  * Joints are written ABSOLUTELY from a captured rest pose every frame, never incrementally,
//    so nothing can accumulate or drift.
//  * Axes, signs and limits are read from the URDF-imported joints in the scene (the same data the
//    ROS JointStateWriters use), so the arm can never be twisted about a non-existent axis.
//  * IK runs on the real Unity transform chain, so whatever the hierarchy looks like (PSM1 and PSM2
//    are not parented identically in STEVE) the tip lands where the solver says it does.
//  * Hand-over to/from ROS keeps the JointStateWriter's internal state consistent: no snapping.

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text.RegularExpressions;
using RosSharp.RosBridgeClient;
using UnityEngine;

namespace SteveRokoko
{
    public sealed class PsmArm
    {
        public const int Dof = 6;

        /// <summary>STEVE/dVRK link names, in kinematic order, after the "psmN_" prefix.</summary>
        public static readonly string[] JointRoles =
        {
            "yaw_link", "pitch_end_link", "main_insertion_link", "tool_roll_link", "tool_pitch_link", "tool_yaw_link"
        };

        /// <summary>Jaw values in STEVE's ROS convention (/dvrk/PSMx/state_jaw_current).</summary>
        public const float JawOpen = 1f, JawClosed = -2f, JawGraspThreshold = -1.5f;

        public sealed class Joint
        {
            public string role;
            public Transform t;
            public bool prismatic;
            public Vector3 axis;          // joint axis in the link's local frame (UnityEngine.Joint.axis)
            public float min, max;        // limits in ROS units (rad / m)
            public Quaternion restRot;    // local rotation at q = 0
            public Vector3 restPos;       // local position at q = 0
            public Vector3 localDir;      // prismatic: local displacement per metre of q
            public JointStateWriter writer;
        }

        /// <summary>
        /// One link of the pitch parallelogram (pitch_back / bottom / end / front / top). The dVRK drives them all from
        /// the one outer-pitch value with signs +1 / -1 / +1 / +1 / -1, which keeps the shaft pivoting about the remote
        /// centre of motion (the port in the body wall).
        /// </summary>
        public sealed class MimicLink
        {
            public Transform t;
            public float sign;
            public Vector3 axis;
            public Quaternion restRot;
            public JointStateWriter writer;
        }

        public string Name { get; private set; }          // "psm1"
        public Transform Root { get; private set; }       // the UrdfRobot "psm1" object
        public Transform Tip { get; private set; }        // PSM_TIP / PSM_TIP2 (what STEVE's tasks measure)
        public JointJawSubscriber Jaw { get; private set; }
        public readonly Joint[] joints = new Joint[Dof];
        public readonly float[] q = new float[Dof];
        public readonly float[] qStart = new float[Dof];
        public bool Owned { get; private set; }
        public float JawValue { get; private set; } = JawOpen;
        public float LastPositionError { get; private set; }   // metres
        public float LastRotationError { get; private set; }   // degrees

        /// <summary>The remote centre of motion (port). Null if the arm has no psmN_remote_center_link.</summary>
        public Transform Port { get; private set; }
        /// <summary>True when the pitch drives the whole parallelogram so the shaft pivots about <see cref="Port"/>.</summary>
        public bool HasParallelogram => pitchEnd != null;
        /// <summary>True when the last solve stopped at a joint limit (the target is outside the reachable space).</summary>
        public bool AtLimit { get; private set; }

        // Parallelogram: pitch_end's pose in the yaw link's frame at pitch 0, the port and the pitch axis in that frame.
        // Pitch q turns pitch_end rigidly about the port by -q (RosSharp sign), whatever the link hierarchy (PSM1's
        // pitch_end hangs under pitch_back/Collisions instead of pitch_bottom in STEVE's scene, which broke the RCM).
        readonly List<MimicLink> mimics = new List<MimicLink>();
        Transform pitchEnd;
        Vector3 endPosY, portY, pitchAxisY;
        Quaternion endRotY;
        // pitch_end as the URDF chain poses it: rigidly on pitch_bottom (its rest pose there) turned by its own +q.
        Transform pitchBottom;
        Vector3 endPosInBottom, endAxis;
        Quaternion endRotInBottom;

        // Closed-form positioning (yaw / pitch / insertion) for the wrist point, in the yaw link's frame: the shaft
        // direction at yaw = pitch = 0 and the wrist point's signed distance from the port at insertion 0.
        bool analytic;
        Vector3 shaftDirY;
        float shaftS0;
        /// <summary>True when yaw / pitch / insertion are solved in closed form (RCM arms); else damped least squares.</summary>
        public bool AnalyticPositioning => analytic;

        /// <summary>The wrist is never pulled back closer than this to the remote centre (m; the jaw reaches ~9 mm past the
        /// wrist, so shallower than this the jaw cannot keep its angle while the shaft pivots): the instrument stays out of
        /// its cannula, and the shaft direction stays well defined.</summary>
        public float minWristDepth = 0.015f;

        readonly List<Behaviour> suspended = new List<Behaviour>();
        readonly float[] scratchQ = new float[Dof];
        readonly float[,] jac = new float[6, Dof];   // reused every solve: no garbage per frame on Quest
        readonly float[] err = new float[6];

        static readonly FieldInfo PrevStateField =
            typeof(JointStateWriter).GetField("prevState", BindingFlags.NonPublic | BindingFlags.Instance);

        // ------------------------------------------------------------------ discovery

        /// <summary>Finds every PSM in the loaded scenes (psm1, psm2, psm3 ...), sorted by name.</summary>
        public static List<PsmArm> DiscoverAll(List<string> report = null)
        {
            var arms = new List<PsmArm>();
            var seen = new HashSet<Transform>();
            var rx = new Regex(@"^(psm\d+)_yaw_link$", RegexOptions.IgnoreCase);
            foreach (var t in UnityEngine.Object.FindObjectsByType<Transform>(FindObjectsInactive.Exclude))
            {
                var m = rx.Match(t.name);
                if (!m.Success || !seen.Add(t)) continue;
                var arm = TryBuild(m.Groups[1].Value, t, out string error);
                if (arm != null) arms.Add(arm);
                report?.Add(arm != null ? $"{m.Groups[1].Value}: OK (tip '{arm.Tip.name}')" : $"{m.Groups[1].Value}: skipped - {error}");
            }
            arms.Sort((a, b) => NaturalKey(a.Name).CompareTo(NaturalKey(b.Name)));
            return arms;
        }

        static int NaturalKey(string psmName)
        {
            int.TryParse(Regex.Match(psmName, @"\d+").Value, out int n);
            return n;
        }

        static PsmArm TryBuild(string prefix, Transform yawLink, out string error)
        {
            error = null;
            var arm = new PsmArm { Name = prefix.ToLowerInvariant() };
            for (int i = 0; i < Dof; i++)
            {
                Transform t = i == 0 ? yawLink : FindDeep(yawLink, prefix + "_" + JointRoles[i]);
                if (t == null) { error = $"missing {prefix}_{JointRoles[i]}"; return null; }
                arm.joints[i] = BuildJoint(JointRoles[i], t);
            }

            Transform toolYaw = arm.joints[Dof - 1].t;
            arm.Jaw = toolYaw.GetComponentInChildren<JointJawSubscriber>(true);
            arm.Tip = arm.Jaw != null ? arm.Jaw.transform : FindByPrefix(toolYaw, "PSM_TIP") ?? FindDeep(toolYaw, prefix + "_gripper2_tip") ?? toolYaw;

            Transform r = yawLink;
            while (r != null && !string.Equals(r.name, prefix, StringComparison.OrdinalIgnoreCase)) r = r.parent;
            arm.Root = r != null ? r : yawLink.parent;

            arm.SetUpParallelogram(prefix, yawLink);
            for (int i = 0; i < Dof; i++) arm.qStart[i] = arm.q[i] = arm.ReadJoint(i);
            arm.CaptureShaftModel();
            return arm;
        }

        /// <summary>
        /// Drives the pitch through the whole parallelogram (back +q, bottom -q, end +q, front +q, top -q) and pivots
        /// the shaft about the port. Without the port or the back link the arm keeps the plain pitch_end joint.
        /// </summary>
        void SetUpParallelogram(string prefix, Transform yawLink)
        {
            Transform port = FindDeep(yawLink.parent != null ? yawLink.parent : yawLink, prefix + "_remote_center_link");
            Transform back = FindDeep(yawLink, prefix + "_pitch_back_link");
            if (port == null || back == null || back.GetComponent<UnityEngine.Joint>() == null) return;
            Port = port;

            Transform end = joints[1].t;              // pitch_end_link, found by role
            var endJoint = joints[1];
            joints[1] = BuildJoint("pitch_back_link", back);
            pitchEnd = end;

            void AddMimic(string link, float sign)
            {
                Transform t = link == "pitch_end_link" ? end : FindDeep(yawLink, prefix + "_" + link);
                if (t == null) return;
                var uj = t.GetComponent<UnityEngine.Joint>();
                var m = new MimicLink { t = t, sign = sign, writer = t.GetComponent<JointStateWriter>() };
                m.axis = uj != null && uj.axis.sqrMagnitude > 1e-6f ? uj.axis.normalized : Vector3.up;
                float applied = 0f;
                if (m.writer != null && PrevStateField != null) applied = (float)PrevStateField.GetValue(m.writer) * m.writer.scale;
                m.restRot = t.localRotation * Quaternion.Inverse(Quaternion.AngleAxis(-applied * Mathf.Rad2Deg, m.axis));
                mimics.Add(m);
            }

            AddMimic("pitch_bottom_link", -1f);
            AddMimic("pitch_end_link", 1f);   // posed from pitch_bottom (below); listed for its writer and rest pose
            AddMimic("pitch_front_link", 1f);
            AddMimic("pitch_top_link", -1f);

            // Reference geometry at pitch 0: put the parallelogram at rest, measure, then restore what was shown.
            var saved = new List<(Transform, Vector3, Quaternion)>();
            void Save(Transform t) => saved.Add((t, t.localPosition, t.localRotation));
            Save(back);
            foreach (var m in mimics) Save(m.t);
            back.localRotation = joints[1].restRot;
            foreach (var m in mimics) m.t.localRotation = m.restRot;

            Transform yaw = joints[0].t;
            Quaternion yawInv = Quaternion.Inverse(yaw.rotation);
            endPosY = yaw.InverseTransformPoint(end.position);
            endRotY = yawInv * end.rotation;
            portY = yaw.InverseTransformPoint(port.position);
            pitchAxisY = (yawInv * (back.rotation * joints[1].axis)).normalized;
            foreach (var m in mimics)
            {
                if (m.t.name.EndsWith("pitch_bottom_link")) pitchBottom = m.t;
                if (m.t == end) endAxis = m.axis;
            }

            if (pitchBottom != null)
            {
                // Measured at rest, so it holds even where the scene parents pitch_end elsewhere (PSM1).
                endPosInBottom = pitchBottom.InverseTransformPoint(end.position);
                endRotInBottom = Quaternion.Inverse(pitchBottom.rotation) * end.rotation;
            }

            foreach (var (t, p, r) in saved) { t.localPosition = p; t.localRotation = r; }
        }

        static Joint BuildJoint(string role, Transform t)
        {
            var j = new Joint { role = role, t = t, writer = t.GetComponent<JointStateWriter>() };
            var uj = t.GetComponent<UnityEngine.Joint>();
            j.axis = uj != null && uj.axis.sqrMagnitude > 1e-6f ? uj.axis.normalized : Vector3.up;
            j.prismatic = t.GetComponent<RosSharp.Urdf.UrdfJointPrismatic>() != null || uj is ConfigurableJoint;

            if (j.prismatic)
            {
                var pl = t.GetComponent<RosSharp.PrismaticJointLimitsManager>();
                j.min = pl != null ? pl.PositionLimitMin : 0f;
                j.max = pl != null ? pl.PositionLimitMax : 0.24f;
                // RosSharp moves prismatic joints with transform.Translate(axis * dq) in Self space.
                Vector3 worldPerMetre = t.rotation * j.axis;
                j.localDir = t.parent != null ? t.parent.InverseTransformVector(worldPerMetre) : worldPerMetre;
            }
            else
            {
                // RosSharp rotates by -q about the axis, so ROS limits are the negated hinge limits.
                var hl = t.GetComponent<RosSharp.HingeJointLimitsManager>();
                if (hl != null)
                {
                    j.min = -hl.LargeAngleLimitMax * Mathf.Deg2Rad;
                    j.max = -hl.LargeAngleLimitMin * Mathf.Deg2Rad;
                }
                else if (uj is HingeJoint hj && hj.useLimits)
                {
                    j.min = -hj.limits.max * Mathf.Deg2Rad;
                    j.max = -hj.limits.min * Mathf.Deg2Rad;
                }
                else { j.min = -Mathf.PI; j.max = Mathf.PI; }
            }
            if (j.min > j.max) { float tmp = j.min; j.min = j.max; j.max = tmp; }

            // The writer has already applied prevState*scale to this link (0 before any ROS message),
            // so peel that off to recover the true q = 0 pose.
            float applied = 0f;
            if (j.writer != null && PrevStateField != null) applied = (float)PrevStateField.GetValue(j.writer) * j.writer.scale;
            if (j.prismatic)
            {
                j.restRot = t.localRotation;
                j.restPos = t.localPosition - j.localDir * applied;
            }
            else
            {
                j.restPos = t.localPosition;
                j.restRot = t.localRotation * Quaternion.Inverse(Quaternion.AngleAxis(-applied * Mathf.Rad2Deg, j.axis));
            }
            return j;
        }

        static Transform FindDeep(Transform root, string name)
        {
            if (string.Equals(root.name, name, StringComparison.OrdinalIgnoreCase)) return root;
            for (int i = 0; i < root.childCount; i++)
            {
                var r = FindDeep(root.GetChild(i), name);
                if (r != null) return r;
            }
            return null;
        }

        static Transform FindByPrefix(Transform root, string prefix)
        {
            if (root.name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return root;
            for (int i = 0; i < root.childCount; i++)
            {
                var r = FindByPrefix(root.GetChild(i), prefix);
                if (r != null) return r;
            }
            return null;
        }

        public bool IsAlive
        {
            get
            {
                if (Tip == null) return false;
                for (int i = 0; i < Dof; i++) if (joints[i].t == null) return false;
                return true;
            }
        }

        // ------------------------------------------------------------------ joint IO

        public void ApplyJoint(int i, float value)
        {
            var j = joints[i];
            if (j.prismatic) j.t.localPosition = j.restPos + j.localDir * value;
            else j.t.localRotation = j.restRot * Quaternion.AngleAxis(-value * Mathf.Rad2Deg, j.axis);
            if (i == 1 && pitchEnd != null) ApplyParallelogram(value);
        }

        void ApplyParallelogram(float pitch)
        {
            foreach (var m in mimics)
                if (m.t != pitchEnd) m.t.localRotation = m.restRot * Quaternion.AngleAxis(-m.sign * pitch * Mathf.Rad2Deg, m.axis);
            if (pitchBottom != null)
            {
                // Exactly the URDF parallelogram: pitch_end rides on pitch_bottom and turns by +q. (A rigid turn about the
                // port also keeps the shaft through the port, but slides the instrument rail along the shaft, away from
                // the parallelogram bars that carry it: the arm looked broken at its end.)
                pitchEnd.SetPositionAndRotation(pitchBottom.TransformPoint(endPosInBottom),
                    pitchBottom.rotation * endRotInBottom * Quaternion.AngleAxis(-pitch * Mathf.Rad2Deg, endAxis));
                return;
            }

            Transform yaw = joints[0].t;
            Quaternion r = Quaternion.AngleAxis(-pitch * Mathf.Rad2Deg, pitchAxisY);
            pitchEnd.SetPositionAndRotation(yaw.TransformPoint(portY + r * (endPosY - portY)), yaw.rotation * (r * endRotY));
        }

        /// <summary>Port (remote centre) in world space, or the yaw link if the arm has none.</summary>
        public Vector3 PortPosition => Port != null ? Port.position : joints[0].t.position;

        public void ApplyAll(float[] values)
        {
            for (int i = 0; i < Dof; i++) ApplyJoint(i, values[i]);
        }

        /// <summary>Reads the joint value currently shown by the transform (whoever wrote it).</summary>
        public float ReadJoint(int i)
        {
            var j = joints[i];
            if (j.prismatic)
                return Vector3.Dot(j.t.localPosition - j.restPos, j.localDir) / Mathf.Max(1e-9f, j.localDir.sqrMagnitude);
            Quaternion d = Quaternion.Inverse(j.restRot) * j.t.localRotation;
            d.ToAngleAxis(out float angle, out Vector3 ax);
            if (float.IsNaN(ax.x) || angle < 1e-5f) return 0f;
            if (angle > 180f) angle -= 360f;
            float signed = Vector3.Dot(ax, j.axis) >= 0f ? angle : -angle;
            return -signed * Mathf.Deg2Rad;
        }

        public void SetJaw(float value)
        {
            JawValue = Mathf.Clamp(value, JawClosed, JawOpen);
            if (Jaw != null) Jaw.jawPosition = JawValue;
        }

        public bool IsGrasping => JawValue < JawGraspThreshold;

        // ------------------------------------------------------------------ ownership

        /// <summary>Stop ROS writers (and STEVE's insertion drift hack) from touching this arm.</summary>
        public void TakeOwnership()
        {
            if (Owned) return;
            for (int i = 0; i < Dof; i++) q[i] = Mathf.Clamp(ReadJoint(i), joints[i].min, joints[i].max);
            suspended.Clear();
            var links = new List<Transform>();
            foreach (var j in joints) links.Add(j.t);
            foreach (var m in mimics) links.Add(m.t);
            foreach (var t in links)
            {
                foreach (var b in t.GetComponents<Behaviour>())
                {
                    if (b == null || !b.enabled) continue;
                    if (b is JointStateWriter || b is StabilizeInsertionLink) { b.enabled = false; suspended.Add(b); }
                }
            }
            if (Jaw != null) JawValue = Jaw.jawPosition;
            ApplyAll(q);
            Owned = true;
        }

        /// <summary>
        /// Give the arm back to ROS. The writers' prevState is set to the pose we leave the arm in, so the
        /// next ROS message moves it from here instead of applying a delta against a stale value.
        /// </summary>
        public void ReleaseOwnership()
        {
            if (!Owned) return;
            if (PrevStateField != null)
            {
                for (int i = 0; i < Dof; i++)
                {
                    var w = joints[i].writer;
                    if (w != null && Mathf.Abs(w.scale) > 1e-9f) PrevStateField.SetValue(w, q[i] / w.scale);
                }
                foreach (var m in mimics)
                    if (m.writer != null && Mathf.Abs(m.writer.scale) > 1e-9f) PrevStateField.SetValue(m.writer, m.sign * q[1] / m.writer.scale);
            }
            foreach (var b in suspended) if (b != null) b.enabled = true;
            suspended.Clear();
            Owned = false;
        }

        // ------------------------------------------------------------------ inverse kinematics

        /// <summary>
        /// Measures the shaft model used by the closed-form positioning and checks its assumptions (yaw axis through
        /// the port, pitch axis perpendicular to it, wrist point on the shaft line through the port).
        /// </summary>
        void CaptureShaftModel()
        {
            analytic = false;
            if (pitchEnd == null || !joints[2].prismatic) return;
            var save = (float[])q.Clone();
            var t = new float[Dof];
            Transform yaw = joints[0].t;
            ApplyAll(t);
            Vector3 w0 = yaw.InverseTransformPoint(joints[4].t.position);
            t[2] = 0.1f;
            ApplyAll(t);
            Vector3 w1 = yaw.InverseTransformPoint(joints[4].t.position);
            ApplyAll(save);
            if ((w1 - w0).sqrMagnitude < 1e-8f) return;
            shaftDirY = (w1 - w0).normalized;
            shaftS0 = Vector3.Dot(w0 - portY, shaftDirY);
            Vector3 k = joints[0].axis.normalized;
            Vector3 sc = yaw.lossyScale;
            bool portOnAxis = Vector3.Cross(portY, k).magnitude < 1e-3f;
            bool perpendicular = Mathf.Abs(Vector3.Dot(k, pitchAxisY)) < 1e-3f;
            bool onShaft = Vector3.Cross(w0 - portY, shaftDirY).magnitude < 1e-4f;
            bool unitScale = Mathf.Abs(sc.x - 1f) < 1e-3f && Mathf.Abs(sc.y - 1f) < 1e-3f && Mathf.Abs(sc.z - 1f) < 1e-3f;
            analytic = portOnAxis && perpendicular && onShaft && unitScale;
        }

        /// <summary>
        /// Yaw / pitch / insertion that put the wrist point (wrist pitch axis on the shaft) at w, each clamped to its
        /// limits. A continuous function of w: outside the reachable cone the shaft simply stops at the edge, so the
        /// arm can never flip between boundary solutions from frame to frame. Writes into qOut[0..2].
        /// </summary>
        public void SolvePositionClosedForm(Vector3 w, float[] qOut)
        {
            Transform yaw = joints[0].t;
            Vector3 k = joints[0].axis.normalized;
            ApplyAll(qOut);
            // The point in the yaw frame at the current yaw, taken back to yaw = 0: v = AA(q0, k) * xRest.
            Vector3 xRest = Quaternion.AngleAxis(-qOut[0] * Mathf.Rad2Deg, k) * yaw.InverseTransformPoint(w);
            Vector3 n = xRest - portY;
            Vector3 e1 = pitchAxisY.normalized, e3 = Vector3.Cross(e1, k);
            // Shaft direction and depth. The shaft pivots toward the target wherever the direction is defined: only
            // exactly at the port is it not (within 1 mm). An earlier version froze the direction within 1 cm of the
            // port, so an instrument pulled back near its cannula could only slide in and out: every sideways hand
            // move was lost. The wrist is never pulled back closer than minWristDepth to the port (as on the da Vinci,
            // teleoperation does not retract an instrument into its cannula); a target behind the port keeps the
            // current direction at that depth instead of swinging the shaft round to point at it.
            Vector3 current = ShaftDirection(k, e1, qOut[0], qOut[1]);
            // Shallower than the minimum depth (or behind the port): the target is pushed forward along the current
            // shaft to that depth, keeping its sideways offset. Pulling back further simply stops, and a sideways move
            // there still pivots the shaft by a bounded angle (offset / minimum depth), never swinging it round.
            float depth = Vector3.Dot(n, current);
            if (depth < minWristDepth) n += current * (minWristDepth - depth);
            float rho = n.magnitude;
            Vector3 m = rho > 1e-6f ? n / rho : current;

            // Pitch from the component along the yaw axis (yaw cannot change it): k . (Rp(q1) d) = k . m
            float d2 = Vector3.Dot(shaftDirY, k), d3 = Vector3.Dot(shaftDirY, e3);
            float rr = Mathf.Sqrt(d2 * d2 + d3 * d3);
            float delta = Mathf.Atan2(d3, d2);
            float a = Mathf.Acos(Mathf.Clamp(Vector3.Dot(k, m) / Mathf.Max(1e-6f, rr), -1f, 1f));
            // Two mirror solutions (pitch +-a, yaw half a turn apart). Take the one that needs the least clamping (it can
            // actually be reached), then the one nearest the current pose (continuity, no flipping between them).
            float bestCost = float.MaxValue, bestViolation = 0f, q0 = qOut[0], q1 = qOut[1];
            for (int branch = 0; branch < 2; branch++)
            {
                float c1 = Wrap(branch == 0 ? delta - a : delta + a);
                Vector3 mp = Quaternion.AngleAxis(-c1 * Mathf.Rad2Deg, e1) * shaftDirY;
                Vector3 from = Vector3.ProjectOnPlane(m, k), to = Vector3.ProjectOnPlane(mp, k);
                float c0 = from.sqrMagnitude > 1e-8f && to.sqrMagnitude > 1e-8f ? Vector3.SignedAngle(from, to, k) * Mathf.Deg2Rad : qOut[0];
                float violation = Mathf.Abs(c0 - Mathf.Clamp(c0, joints[0].min, joints[0].max)) + Mathf.Abs(c1 - Mathf.Clamp(c1, joints[1].min, joints[1].max));
                float cost = violation * 10f + Mathf.Abs(c0 - qOut[0]) + Mathf.Abs(c1 - qOut[1]);
                if (cost < bestCost) { bestCost = cost; bestViolation = violation; q0 = c0; q1 = c1; }
            }

            if (bestViolation > 1e-5f)
            {
                // Out of reach: clamping yaw and pitch separately can land far along the edge (the arm would sweep
                // there). Instead walk from the CURRENT pose to the nearest reachable shaft direction: continuous.
                q0 = qOut[0];
                q1 = qOut[1];
                NearestDirection(m, k, e1, ref q0, ref q1);
            }
            else
            {
                // Singularity: with the shaft (almost) along the yaw axis, yaw hardly moves the tip and its solution
                // swings wildly with tiny hand motions. Fade the yaw change out there: the arm glides, never spins.
                float sinToAxis = Vector3.ProjectOnPlane(m, k).magnitude;
                float trustYaw = Mathf.Clamp01((sinToAxis - 0.03f) / 0.12f);
                q0 = qOut[0] + Mathf.DeltaAngle(qOut[0] * Mathf.Rad2Deg, q0 * Mathf.Rad2Deg) * Mathf.Deg2Rad * trustYaw;
            }

            qOut[0] = Mathf.Clamp(q0, joints[0].min, joints[0].max);
            qOut[1] = Mathf.Clamp(q1, joints[1].min, joints[1].max);
            // Insertion: the parallelogram also slides the shaft along itself as it pitches, so measure the wrist
            // point's distance along the shaft at this yaw / pitch with insertion 0, and insert the rest.
            qOut[2] = 0f;
            ApplyAll(qOut); // the yaw link now stands at qOut[0]
            Vector3 dir = yaw.rotation * (Quaternion.AngleAxis(-qOut[1] * Mathf.Rad2Deg, e1) * shaftDirY);
            float along = Vector3.Dot(joints[4].t.position - PortPosition, dir);
            qOut[2] = Mathf.Clamp(rho - along, joints[2].min, joints[2].max);
        }

        /// <summary>Shaft direction (yaw-rest frame) for yaw q0, pitch q1.</summary>
        Vector3 ShaftDirection(Vector3 k, Vector3 e1, float q0, float q1)
            => Quaternion.AngleAxis(-q0 * Mathf.Rad2Deg, k) * (Quaternion.AngleAxis(-q1 * Mathf.Rad2Deg, e1) * shaftDirY);

        /// <summary>Box-constrained Gauss-Newton from the current yaw / pitch toward direction m (nearest reachable).</summary>
        void NearestDirection(Vector3 m, Vector3 k, Vector3 e1, ref float q0, ref float q1)
        {
            for (int it = 0; it < 12; it++)
            {
                Vector3 d = ShaftDirection(k, e1, q0, q1);
                Vector3 err = m - d;
                if (err.sqrMagnitude < 1e-10f) break;
                Vector3 j0 = -Vector3.Cross(k, d);                                            // d d / d yaw
                Vector3 pitched = Quaternion.AngleAxis(-q1 * Mathf.Rad2Deg, e1) * shaftDirY;
                Vector3 j1 = Quaternion.AngleAxis(-q0 * Mathf.Rad2Deg, k) * -Vector3.Cross(e1, pitched); // d d / d pitch
                // A joint pinned at a limit and pushed outward is left out (projected step).
                bool free0 = !((q0 <= joints[0].min && Vector3.Dot(j0, err) < 0f) || (q0 >= joints[0].max && Vector3.Dot(j0, err) > 0f));
                bool free1 = !((q1 <= joints[1].min && Vector3.Dot(j1, err) < 0f) || (q1 >= joints[1].max && Vector3.Dot(j1, err) > 0f));
                if (!free0) j0 = Vector3.zero;
                if (!free1) j1 = Vector3.zero;
                const float lambda = 1e-3f;
                float a00 = Vector3.Dot(j0, j0) + lambda, a01 = Vector3.Dot(j0, j1), a11 = Vector3.Dot(j1, j1) + lambda;
                float b0 = Vector3.Dot(j0, err), b1 = Vector3.Dot(j1, err);
                float det = a00 * a11 - a01 * a01;
                if (Mathf.Abs(det) < 1e-12f) break;
                float s0 = Mathf.Clamp((a11 * b0 - a01 * b1) / det, -0.1f, 0.1f);
                float s1 = Mathf.Clamp((a00 * b1 - a01 * b0) / det, -0.1f, 0.1f);
                float n0 = Mathf.Clamp(q0 + s0, joints[0].min, joints[0].max), n1 = Mathf.Clamp(q1 + s1, joints[1].min, joints[1].max);
                if (Mathf.Abs(n0 - q0) + Mathf.Abs(n1 - q1) < 1e-6f) break;
                q0 = n0;
                q1 = n1;
            }
        }

        static float Wrap(float a)
        {
            while (a > Mathf.PI) a -= 2f * Mathf.PI;
            while (a < -Mathf.PI) a += 2f * Mathf.PI;
            return a;
        }

        readonly float[] decoupledQ = new float[Dof];
        static readonly bool[] PositionJoints = { true, true, true, false, false, false };
        static readonly bool[] WristJoints = { false, false, false, true, true, true };

        /// <summary>
        /// Damped-least-squares IK on the real transform chain, warm-started from the current q and clamped to the URDF
        /// limits. With orientation tracking it is decoupled like the da Vinci itself: yaw / pitch / insertion place the
        /// tip, roll / wrist pitch / wrist yaw turn it, alternated a few times for the 2 cm wrist lever. A saturated
        /// wrist therefore never drags the tip, and an unreachable target ends on the nearest reachable pose instead of
        /// trading position for orientation from frame to frame. Leaves the arm at the solution; true if converged.
        /// </summary>
        public bool SolveIK(Vector3 targetPos, Quaternion targetRot, IkSettings s, bool[] activeJoints = null)
        {
            Array.Copy(q, scratchQ, Dof);
            // The instrument is never pulled back into its cannula. This limits the requested motion, measured on the
            // real wrist: the tip may retract along the shaft only as far as the wrist still has room for; sideways parts
            // of the motion pass unchanged (so the shaft still pivots normally at the stop, and holding the hand back
            // against it never makes the instrument creep). Teleoperation only, not the homing move.
            if (pitchEnd != null && activeJoints == null && s.trackOrientation)
            {
                Vector3 wrist = joints[4].t.position, shaft = wrist - PortPosition;
                if (shaft.sqrMagnitude > 1e-8f)
                {
                    Vector3 dir = shaft.normalized;
                    Vector3 move = targetPos - Tip.position;
                    float back = -Vector3.Dot(move, dir);
                    float room = Mathf.Max(0f, shaft.magnitude - minWristDepth);
                    if (back > room) targetPos += dir * (back - room);
                }
            }

            if (activeJoints == null && s.trackOrientation && s.decoupled)
            {
                for (int outer = 0; outer < Mathf.Max(1, s.outerIterations); outer++)
                {
                    Position(targetPos, s);
                    Iterate(targetPos, targetRot, s, WristJoints, false, true, 1f, s.wristDamping);
                }

                Position(targetPos, s);

                // The alternation converges when the jaw is short next to the instrument's depth. Pulled back near its
                // cannula (depth comparable to the ~19 mm jaw) each wrist correction swings the shaft more than it fixes,
                // and it oscillated: every other frame missed by 2-3 mm / 6 deg, and the edge-of-reach slide turned that
                // into a walk. When it has not converged, finish with one combined 6-joint solve, which handles the
                // coupling; keep it only if it is actually better.
                ApplyAll(scratchQ);
                float pe = (targetPos - Tip.position).magnitude, re = Quaternion.Angle(targetRot, Tip.rotation) * Mathf.Deg2Rad;
                if (pe > s.positionTolerance * 4f || re > 0.5f * Mathf.Deg2Rad)
                {
                    Array.Copy(scratchQ, decoupledQ, Dof);
                    Iterate(targetPos, targetRot, s, null, true, true, s.orientationWeight);
                    ApplyAll(scratchQ);
                    float pe2 = (targetPos - Tip.position).magnitude, re2 = Quaternion.Angle(targetRot, Tip.rotation) * Mathf.Deg2Rad;
                    if (pe2 + re2 * s.orientationWeight > pe + re * s.orientationWeight) Array.Copy(decoupledQ, scratchQ, Dof);
                }
            }
            else Iterate(targetPos, targetRot, s, activeJoints, true, s.trackOrientation, s.trackOrientation ? s.orientationWeight : 0f);

            Array.Copy(scratchQ, q, Dof);
            ApplyAll(q);
            LastPositionError = (targetPos - Tip.position).magnitude;
            LastRotationError = s.trackOrientation ? Quaternion.Angle(targetRot, Tip.rotation) : 0f;
            AtLimit = LastPositionError > s.limitTolerance;
            return LastPositionError < s.positionTolerance * 5f && (!s.trackOrientation || LastRotationError < Mathf.Max(1f, s.rotationToleranceDeg * 20f));
        }

        /// <summary>Places the tip with yaw / pitch / insertion for the current wrist (closed form when available).</summary>
        void Position(Vector3 targetPos, IkSettings s)
        {
            if (!analytic)
            {
                Iterate(targetPos, Quaternion.identity, s, PositionJoints, true, false, 1f);
                return;
            }

            // The wrist lever (wrist point -> tip) hardly changes with the shaft, so a few passes converge.
            for (int pass = 0; pass < 3; pass++)
            {
                ApplyAll(scratchQ);
                Vector3 lever = Tip.position - joints[4].t.position;
                if (pass > 0 && (targetPos - Tip.position).sqrMagnitude < s.positionTolerance * s.positionTolerance) break;
                SolvePositionClosedForm(targetPos - lever, scratchQ);
            }

            ApplyAll(scratchQ);
        }

        void Iterate(Vector3 targetPos, Quaternion targetRot, IkSettings s, bool[] active, bool usePos, bool useRot, float w, float damping = -1f)
        {
            var J = jac;
            var e = err;
            for (int iter = 0; iter < s.maxIterations; iter++)
            {
                ApplyAll(scratchQ);
                Vector3 tipPos = Tip.position;
                Vector3 ep = usePos ? targetPos - tipPos : Vector3.zero;
                Vector3 eo = useRot ? RotationError(targetRot, Tip.rotation) : Vector3.zero;
                bool posOk = !usePos || ep.magnitude < s.positionTolerance;
                bool rotOk = !useRot || eo.magnitude * Mathf.Rad2Deg < s.rotationToleranceDeg;
                if (posOk && rotOk) break;

                e[0] = ep.x; e[1] = ep.y; e[2] = ep.z;
                e[3] = eo.x * w; e[4] = eo.y * w; e[5] = eo.z * w;
                for (int c = 0; c < Dof; c++)
                {
                    Vector3 lin = Vector3.zero, ang = Vector3.zero;
                    if (active == null || active[c])
                    {
                        var j = joints[c];
                        if (j.prismatic) lin = j.t.parent != null ? j.t.parent.TransformVector(j.localDir) : j.localDir;
                        else
                        {
                            ang = -(j.t.rotation * j.axis);                     // +q rotates by -q about the axis
                            Vector3 pivot = c == 1 && pitchEnd != null ? PortPosition : j.t.position; // parallelogram: about the port
                            lin = Vector3.Cross(ang, tipPos - pivot);
                        }
                    }

                    if (!usePos) lin = Vector3.zero;
                    if (!useRot) ang = Vector3.zero;
                    J[0, c] = lin.x; J[1, c] = lin.y; J[2, c] = lin.z;
                    J[3, c] = ang.x * w; J[4, c] = ang.y * w; J[5, c] = ang.z * w;
                }

                if (!DampedStep(J, e, damping >= 0f ? damping : s.damping, out float[] dq)) break;
                bool moved = false;
                for (int c = 0; c < Dof; c++)
                {
                    if (active != null && !active[c]) continue;
                    float maxStep = joints[c].prismatic ? s.maxStepMetres : s.maxStepRadians;
                    float lo = joints[c].min, hi = joints[c].max;
                    if (c == 4) { lo += s.wristPitchMargin; hi -= s.wristPitchMargin; } // stay clear of the roll/yaw singularity
                    float next = Mathf.Clamp(scratchQ[c] + Mathf.Clamp(dq[c], -maxStep, maxStep), Mathf.Min(lo, hi), Mathf.Max(lo, hi));
                    if (Mathf.Abs(next - scratchQ[c]) > 1e-7f) moved = true;
                    scratchQ[c] = next;
                }

                if (!moved) break; // pinned at the limits: this is the nearest reachable pose
            }
        }

        /// <summary>
        /// Caps how far each joint may move from <paramref name="from"/> in dt (a safety net against any sudden jump,
        /// e.g. a tracking glitch), then shows the result.
        /// </summary>
        public void RateLimit(float[] from, float dt, float maxRadPerSec, float maxMetresPerSec, float maxWristRadPerSec)
        {
            for (int i = 0; i < Dof; i++)
            {
                float max = (joints[i].prismatic ? maxMetresPerSec : i >= 3 ? maxWristRadPerSec : maxRadPerSec) * dt;
                q[i] = from[i] + Mathf.Clamp(q[i] - from[i], -max, max);
            }

            ApplyAll(q);
        }

        static Vector3 RotationError(Quaternion target, Quaternion current)
        {
            Quaternion d = target * Quaternion.Inverse(current);
            if (d.w < 0f) { d.x = -d.x; d.y = -d.y; d.z = -d.z; d.w = -d.w; }
            d.ToAngleAxis(out float angleDeg, out Vector3 axis);
            if (angleDeg < 1e-4f || float.IsNaN(axis.x) || float.IsInfinity(axis.x)) return Vector3.zero;
            return axis.normalized * (angleDeg * Mathf.Deg2Rad);
        }

        /// <summary>dq = Jᵀ (J Jᵀ + λ² I)⁻¹ e, solved with partial-pivot Gaussian elimination.</summary>
        static readonly double[,] A = new double[6, 7];
        static readonly double[] y = new double[6];
        static readonly float[] dqBuffer = new float[Dof];

        static bool DampedStep(float[,] J, float[] e, float lambda, out float[] dq)
        {
            const int n = 6;
            for (int r = 0; r < n; r++)
            {
                for (int c = 0; c < n; c++)
                {
                    double sum = 0;
                    for (int k = 0; k < Dof; k++) sum += J[r, k] * J[c, k];
                    A[r, c] = sum + (r == c ? lambda * lambda : 0);
                }
                A[r, n] = e[r];
            }
            for (int col = 0; col < n; col++)
            {
                int piv = col;
                for (int r = col + 1; r < n; r++) if (Math.Abs(A[r, col]) > Math.Abs(A[piv, col])) piv = r;
                if (Math.Abs(A[piv, col]) < 1e-14) { dq = null; return false; }
                if (piv != col) for (int c = 0; c <= n; c++) { double t = A[col, c]; A[col, c] = A[piv, c]; A[piv, c] = t; }
                for (int r = 0; r < n; r++)
                {
                    if (r == col) continue;
                    double f = A[r, col] / A[col, col];
                    if (f == 0) continue;
                    for (int c = col; c <= n; c++) A[r, c] -= f * A[col, c];
                }
            }
            for (int r = 0; r < n; r++) y[r] = A[r, n] / A[r, r];
            dq = dqBuffer;
            for (int c = 0; c < Dof; c++)
            {
                double sum = 0;
                for (int r = 0; r < n; r++) sum += J[r, c] * y[r];
                dq[c] = (float)sum;
            }
            return true;
        }
    }

    [Serializable]
    public sealed class IkSettings
    {
        [Tooltip("Track the hand's rotation with the instrument wrist (roll / wrist pitch / wrist yaw).")]
        public bool trackOrientation = true;
        [Tooltip("Metres of position error considered equal to 1 rad of orientation error.")]
        public float orientationWeight = 0.03f;
        [Tooltip("DLS damping. Higher = smoother near singularities, slightly slower convergence.")]
        public float damping = 0.004f;
        public int maxIterations = 20;
        [Tooltip("Stop iterating once the tip is within this distance (m) of the target.")]
        public float positionTolerance = 0.00005f;
        public float rotationToleranceDeg = 0.05f;
        public float maxStepRadians = 0.25f;
        public float maxStepMetres = 0.02f;
        [Tooltip("Solve position (yaw, pitch, insertion) and wrist orientation separately, alternating, like the robot's own decoupled kinematics. Off = one combined 6-DoF solve.")]
        public bool decoupled = true;
        [Tooltip("Position / wrist alternations per solve (the wrist moves the tip by up to 2 cm).")]
        public int outerIterations = 3;
        [Tooltip("A tip further than this (m) from its target after the solve is at the edge of the reachable space.")]
        public float limitTolerance = 0.0005f;
        [Tooltip("DLS damping of the wrist stage (rad). Keeps roll and wrist yaw calm near +-90 deg wrist pitch, where their axes line up.")]
        public float wristDamping = 0.08f;
        [Tooltip("Wrist pitch is kept this far (rad) inside its +-90 deg limits, where the roll and wrist-yaw axes line up and the wrist would spin.")]
        public float wristPitchMargin = 0.2f;
    }
}
