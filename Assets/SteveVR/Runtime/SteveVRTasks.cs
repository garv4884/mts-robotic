// The task rules STEVE enforces on the real console through its haptic virtual fixtures, enforced in VR as constraints
// (controllers and gloves cannot push the hand). In the original (github.com/alberto-rota/STEVE) nothing is solid; the
// trainee is guided by forces on the master arms toward each task's trajectory (TrajectoryGuidanceVF*). Here:
//
//  * Ring on the wire (a graspable whose guidance trajectory is a wire, Training1_LR): the ring stays threaded. Its
//    centre can move from the wire's centre line only as far as the hole allows (hole radius x cos(tilt) - wire radius),
//    it can tilt at most 60 deg to the wire, and it cannot go past the posts at the ends. The tool stops there instead,
//    and the ring slides along the wire. Touching the wire is a collision, forcing it is forceful contact, and pulling
//    hard makes the ring slip out of the jaws (a drop).
//  * Needle in tissue (Suturing): the needle goes in point first only. Once it is in, it can only turn along its own
//    curve (about the circle it is made of), as a real curved needle does. Pulling it any other way tears the tissue
//    (an error) and the tool stops; taking it out and putting it in again is an error too. So the targets (needle tip
//    at the entry marker, its tail at the exit marker, both under the surface) are reached only by entering at the
//    right point with the right needle angle and driving the needle round, regrasping it as it comes through.
//  * Guidance (STEVE's "VF ACTIVE", Global.vfactive; a menu switch): the suturing path is drawn so it shows through
//    the tissue, with a line from the needle tip to the nearest point of the path. STEVE drew these with Debug.DrawLine,
//    which only exists in the Editor.
// VR only: desktop STEVE is unchanged.

using System.Collections.Generic;
using OramaVR.SteveLink;
using SteveRokoko;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.XR;
using Hand = SteveRokoko.Hand;

namespace SteveVR
{
    public sealed class SteveVRTasks : MonoBehaviour
    {
        const string GuidancePref = "STEVE.Guidance";

        /// <summary>Guidance on (STEVE's virtual fixtures shown): default on.</summary>
        public static bool Guidance
        {
            get => Global.vfactive;
            set { Global.vfactive = value; PlayerPrefs.SetInt(GuidancePref, value ? 1 : 0); }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Hook() => SceneManager.sceneLoaded += (s, m) => Create();

        static void Create()
        {
            if (!XRSettings.isDeviceActive && !XRSettings.enabled && !SteveVRRig.ForceWithoutXR) return;
            if (FindAnyObjectByType<SteveVRTasks>() != null) return;
            Global.vfactive = PlayerPrefs.GetInt(GuidancePref, 1) == 1;
            new GameObject("[SteveVRTasks]").AddComponent<SteveVRTasks>();
        }

        SteveRokokoTeleop teleop;
        RingOnWire ring;
        NeedleInTissue needle;
        readonly List<(LineRenderer source, LineRenderer guide)> guides = new List<(LineRenderer, LineRenderer)>();
        LineRenderer deviationLine;
        Transform guidedPoint;
        LineRenderer guidedPath;
        bool ready;

        public RingOnWire Ring => ring;
        public NeedleInTissue Needle => needle;

        void Update()
        {
            if (teleop == null)
            {
                teleop = FindAnyObjectByType<SteveRokokoTeleop>();
                if (teleop == null) return;
                teleop.constrainTarget = Constrain;
            }

            if (!ready && Time.frameCount > 2) Setup(); // after STEVE's trajectories have been generated
            if (!ready) return;
            ring?.Tick(teleop, Time.deltaTime);
            needle?.Tick(teleop, Time.deltaTime);
            DrawGuidance();
        }

        void OnDestroy()
        {
            if (teleop != null && teleop.constrainTarget == (SteveRokokoTeleop.TargetConstraint)Constrain) teleop.constrainTarget = null;
        }

        bool Constrain(SteveRokokoTeleop.HandRuntime h, PsmArm arm, ref Vector3 pos, ref Quaternion rot, ref float push)
        {
            bool any = false;
            if (ring != null) any |= ring.Constrain(h, arm, ref pos, ref rot, ref push);
            if (needle != null) any |= needle.Constrain(h, arm, ref pos, ref rot, ref push);
            return any;
        }

        void Setup()
        {
            ready = true;
            // STEVE's guidance components name the guided point and its trajectory.
            foreach (var mb in FindObjectsByType<MonoBehaviour>())
            {
                var t = mb.GetType();
                if (!t.Name.StartsWith("Trajectory") || !t.Name.Contains("GuidanceVF")) continue;
                var subject = t.GetField("subject")?.GetValue(mb) as Transform;
                var path = t.GetField("Trajectory")?.GetValue(mb) as Transform;
                var line = path != null ? path.GetComponent<LineRenderer>() : null;
                if (subject == null || line == null || line.positionCount < 2) continue;
                var graspable = Graspable(subject);
                if (graspable != null && graspable.transform == subject && ring == null) ring = RingOnWire.Create(graspable, line);
                else if (graspable != null && subject.IsChildOf(graspable.transform) && needle == null) needle = NeedleInTissue.Create(graspable, subject);
                if (guidedPoint == null && graspable != null && subject != graspable.transform) { guidedPoint = subject; guidedPath = line; }
            }

            // Visible guide over every trajectory STEVE draws (alpha > 0); the ring's wire trajectory is invisible by design.
            var mat = new Material(Resources.Load<Shader>("SteveVRGuide"));
            foreach (var gen in FindObjectsByType<GenerateHermiteTrajectory>())
            {
                var src = gen.GetComponent<LineRenderer>();
                if (src == null || gen.color.a < 0.05f) continue;
                var go = new GameObject("VR guide");
                go.transform.SetParent(gen.transform, false);
                var lr = go.AddComponent<LineRenderer>();
                lr.sharedMaterial = mat;
                lr.useWorldSpace = true;
                lr.widthMultiplier = 0.0007f;
                lr.startColor = lr.endColor = new Color(0.2f, 1f, 0.35f, 0.55f);
                lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                lr.receiveShadows = false;
                guides.Add((src, lr));
            }

            if (guidedPoint != null)
            {
                var go = new GameObject("VR guide deviation");
                go.transform.SetParent(transform, false);
                deviationLine = go.AddComponent<LineRenderer>();
                deviationLine.sharedMaterial = mat;
                deviationLine.useWorldSpace = true;
                deviationLine.positionCount = 2;
                deviationLine.widthMultiplier = 0.0004f;
                deviationLine.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }

            Debug.Log("[SteveVR] task rules: " + (ring != null ? ring.Describe() : "no ring") + " | " + (needle != null ? needle.Describe() : "no needle") + " | " + guides.Count + " guide lines");
        }

        static MonoBehaviour Graspable(Transform t)
        {
            foreach (var mb in t.GetComponentsInParent<MonoBehaviour>())
            {
                string n = mb.GetType().Name;
                if (n.StartsWith("IsPinchable") && n != "IsPinchableTarget") return mb;
            }

            return null;
        }

        UnityEngine.UI.Text[] vfLabels;

        void DrawGuidance()
        {
            bool on = Guidance;
            // STEVE's own "VF ACTIVE / INACTIVE" label (drawn into the endoscope image). Its Manager updates it only when
            // the object tagged ROBOT carries the force components, which is not so in every scene.
            if (vfLabels == null)
            {
                var list = new List<UnityEngine.UI.Text>();
                foreach (var path in new[] { "Text/CanvasVF/VFActiveText", "Text/CanvasVFL/VFActiveText" })
                {
                    var go = GameObject.Find(path);
                    var t = go != null ? go.GetComponent<UnityEngine.UI.Text>() : null;
                    if (t != null) list.Add(t);
                }

                vfLabels = list.ToArray();
            }

            foreach (var t in vfLabels)
            {
                if (t == null) continue;
                t.text = on ? "VF ACTIVE" : "VF INACTIVE";
                t.color = on ? Color.green : Color.red;
            }

            foreach (var (src, lr) in guides)
            {
                lr.enabled = on && src != null && src.enabled && src.gameObject.activeInHierarchy;
                if (!lr.enabled) continue;
                if (lr.positionCount != src.positionCount) lr.positionCount = src.positionCount;
                for (int i = 0; i < src.positionCount; i++) lr.SetPosition(i, src.GetPosition(i));
            }

            if (deviationLine == null) return;
            bool show = on && guidedPoint != null && guidedPath != null && needle != null && (needle.Held != null || needle.InTissue);
            deviationLine.enabled = show;
            if (!show) return;
            Vector3 p = guidedPoint.position, best = p;
            float bestD = float.MaxValue;
            for (int i = 0; i < guidedPath.positionCount; i++)
            {
                Vector3 q = guidedPath.GetPosition(i);
                float d = (q - p).sqrMagnitude;
                if (d < bestD) { bestD = d; best = q; }
            }

            float dist = Mathf.Sqrt(bestD);
            deviationLine.SetPosition(0, p);
            deviationLine.SetPosition(1, best);
            var c = dist < 0.0015f ? new Color(0.3f, 1f, 0.4f, 0.9f) : dist < 0.004f ? new Color(1f, 0.85f, 0.2f, 0.9f) : new Color(1f, 0.3f, 0.25f, 0.9f);
            deviationLine.startColor = deviationLine.endColor = c;
        }

        // ------------------------------------------------------------------ helpers shared by the rules

        /// <summary>Which hand's tool holds this object now (its FixedJoint is welded to that tool's tip), or -1.</summary>
        static int Holder(SteveRokokoTeleop teleop, MonoBehaviour obj, out PsmArm arm)
        {
            arm = null;
            var joint = obj != null ? obj.GetComponent<FixedJoint>() : null;
            if (joint == null || joint.connectedBody == null) return -1;
            for (int i = 0; i < 2; i++)
            {
                var h = teleop.GetHand((Hand)i);
                if (h.armIndex < 0 || h.armIndex >= teleop.Arms.Count) continue;
                var a = teleop.Arms[h.armIndex];
                if (a.Tip != null && joint.connectedBody.transform == a.Tip) { arm = a; return i; }
            }

            return -1;
        }

        /// <summary>Forcing / tearing builds up while the hand keeps pushing and fades when it stops (m of tool motion).</summary>
        sealed class Strain
        {
            public float amount;
            public bool flagged;
            public void Add(float push, float dt, float tolerance)
            {
                if (push > tolerance) amount += push;
                else amount = Mathf.Max(0f, amount - dt * 0.01f);
                if (amount < 0.001f) flagged = false;
            }
        }

        // ================================================================== ring on the wire

        public sealed class RingOnWire
        {
            MonoBehaviour ring;
            Vector3[] line;          // the wire's centre line (STEVE's trajectory for the ring), from the start post on
            float[] cum;
            float innerRadius, wireRadius;
            Vector3 axisLocal;       // the ring's own axis (through its hole), in its mesh space
            const float MaxTilt = 60f;
            readonly Strain[] strain = { new Strain(), new Strain() };
            readonly bool[] touching = new bool[2];
            readonly float[] lastTouch = { -10f, -10f };
            public bool Touching(int hand) => touching[hand];
            /// <summary>Counts since the scene loaded (for tests and the notes).</summary>
            public int TouchCount, ForcedCount, SlipCount;

            public static RingOnWire Create(MonoBehaviour ring, LineRenderer path)
            {
                var r = new RingOnWire { ring = ring };
                var pts = new Vector3[path.positionCount];
                path.GetPositions(pts);
                // The ring rests on its start post, before the trajectory begins: the wire goes on to there.
                var list = new List<Vector3>(pts);
                Vector3 c = ring.transform.position;
                if ((c - list[0]).sqrMagnitude <= (c - list[list.Count - 1]).sqrMagnitude) { if ((c - list[0]).magnitude > 0.001f) list.Insert(0, c); }
                else if ((c - list[list.Count - 1]).magnitude > 0.001f) list.Add(c);
                r.line = list.ToArray();
                r.cum = new float[r.line.Length];
                for (int i = 1; i < r.line.Length; i++) r.cum[i] = r.cum[i - 1] + (r.line[i] - r.line[i - 1]).magnitude;

                // Hole radius from the ring's mesh, around its thinnest axis.
                var mesh = ring.GetComponent<MeshFilter>().sharedMesh;
                Vector3 size = mesh.bounds.size;
                r.axisLocal = size.x <= size.y && size.x <= size.z ? Vector3.right : size.y <= size.z ? Vector3.up : Vector3.forward;
                float rMin = float.MaxValue;
                foreach (var v in mesh.vertices) rMin = Mathf.Min(rMin, Vector3.ProjectOnPlane(v - mesh.bounds.center, r.axisLocal).magnitude);
                r.innerRadius = rMin * ring.transform.lossyScale.x;

                // Wire radius: how far the wire's surface lies from its centre line. The wire is the task's mesh that lies
                // (nearly) all along the line; the posts at its ends only touch it, so they are left out.
                float bestShare = 0f;
                r.wireRadius = 0.0007f;
                foreach (var mf in ring.transform.root.GetComponentsInChildren<MeshFilter>())
                {
                    if (mf.transform == ring.transform || mf.sharedMesh == null || !mf.sharedMesh.isReadable) continue;
                    var verts = mf.sharedMesh.vertices;
                    var d = new List<float>();
                    int total = 0;
                    for (int i = 0; i < verts.Length; i += 2, total++)
                    {
                        float dist = r.Nearest(mf.transform.TransformPoint(verts[i]), out _, out _, out _);
                        if (dist < 0.0025f) d.Add(dist);
                    }

                    float share = total > 0 ? d.Count / (float)total : 0f;
                    if (d.Count < 20 || share <= bestShare) continue;
                    bestShare = share;
                    d.Sort();
                    r.wireRadius = d[d.Count / 2];
                }
                return r;
            }

            bool AtEnd(Vector3 q) => (q - line[0]).sqrMagnitude < 1e-10f || (q - line[line.Length - 1]).sqrMagnitude < 1e-10f;

            public string Describe() => "ring on wire (hole " + (innerRadius * 1000f).ToString("F2") + " mm, wire " + (wireRadius * 1000f).ToString("F2") + " mm, " + (cum[cum.Length - 1] * 1000f).ToString("F0") + " mm long)";

            /// <summary>Distance to the centre line; the nearest point, the line's direction there, and how far along.</summary>
            public float Nearest(Vector3 p, out Vector3 q, out Vector3 tangent, out float along)
            {
                float best = float.MaxValue;
                q = line[0];
                tangent = (line[1] - line[0]).normalized;
                along = 0f;
                for (int i = 0; i + 1 < line.Length; i++)
                {
                    Vector3 a = line[i], ab = line[i + 1] - a;
                    float l2 = ab.sqrMagnitude;
                    if (l2 < 1e-12f) continue;
                    float t = Mathf.Clamp01(Vector3.Dot(p - a, ab) / l2);
                    Vector3 c = a + ab * t;
                    float d = (p - c).sqrMagnitude;
                    if (d < best) { best = d; q = c; tangent = ab / Mathf.Sqrt(l2); along = cum[i] + Mathf.Sqrt(l2) * t; }
                }

                return Mathf.Sqrt(best);
            }

            public bool Constrain(SteveRokokoTeleop.HandRuntime h, PsmArm arm, ref Vector3 pos, ref Quaternion rot, ref float push)
            {
                var joint = ring.GetComponent<FixedJoint>();
                if (joint == null || joint.connectedBody == null || joint.connectedBody.transform != arm.Tip) return false;
                Transform tip = arm.Tip;
                Vector3 offPos = Quaternion.Inverse(tip.rotation) * (ring.transform.position - tip.position);
                Quaternion offRot = Quaternion.Inverse(tip.rotation) * ring.transform.rotation;
                Vector3 c = pos + rot * offPos;
                Nearest(c, out Vector3 q, out Vector3 t, out _);
                float pushed = 0f;

                // Tilt: the wire must still pass through the hole.
                Vector3 axis = rot * offRot * axisLocal;
                Vector3 toward = Vector3.Dot(axis, t) >= 0f ? t : -t;
                float tilt = Vector3.Angle(axis, toward);
                if (tilt > MaxTilt)
                {
                    Vector3 allowed = Vector3.RotateTowards(axis, toward, (tilt - MaxTilt) * Mathf.Deg2Rad, 0f);
                    Quaternion fix = Quaternion.FromToRotation(axis, allowed);
                    rot = fix * rot;
                    pos = c - rot * offPos; // turn about the ring's centre
                    pushed += (tilt - MaxTilt) * Mathf.Deg2Rad * innerRadius;
                    tilt = MaxTilt;
                }

                // Position: the hole, seen along the wire, is an ellipse of semi-minor axis r cos(tilt).
                float clearance = Mathf.Max(0.0005f, innerRadius * Mathf.Cos(tilt * Mathf.Deg2Rad) - wireRadius);
                Vector3 off = c - q;
                // At an end of the wire (a post) the ring cannot go on past it: only the play across the wire is left.
                bool atEnd = AtEnd(q);
                if (atEnd) off = Vector3.ProjectOnPlane(off, t);
                int hand = (int)h.hand;
                touching[hand] = off.magnitude >= clearance - 0.0002f;
                if (off.magnitude > clearance || atEnd && (c - q - off).sqrMagnitude > 1e-10f)
                {
                    Vector3 fixedC = q + (off.magnitude > clearance ? off.normalized * clearance : off);
                    pos += fixedC - c;
                    pushed += (fixedC - c).magnitude;
                }

                if (pushed <= 0f) return false;
                push = Mathf.Max(push, pushed);
                lastPush[hand] = pushed;
                return true;
            }

            readonly float[] lastPush = new float[2];

            public void Tick(SteveRokokoTeleop teleop, float dt)
            {
                int holder = Holder(teleop, ring, out _);
                var metrics = SteveSessionMetrics.Current;
                for (int i = 0; i < 2; i++)
                {
                    float p = i == holder ? lastPush[i] : 0f;
                    lastPush[i] = 0f;
                    if (i != holder) touching[i] = false;
                    var s = strain[i];
                    s.Add(p, dt, 0.0002f);
                    if (touching[i])
                    {
                        metrics?.AddContactTime(dt);
                        if (Time.time - lastTouch[i] > 0.5f) { TouchCount++; metrics?.Report(SteveSessionMetrics.Penalty.Collision, "Ring touching the wire", i); }
                        lastTouch[i] = Time.time;
                    }

                    if (s.amount > 0.004f && !s.flagged)
                    {
                        s.flagged = true;
                        ForcedCount++;
                        metrics?.Report(SteveSessionMetrics.Penalty.Forceful, "Ring forced against the wire: ease off", i);
                    }

                    if (s.amount > 0.012f)
                    {
                        // Pulled too hard: the ring slips out of the jaws (it stays on the wire; a release away from the
                        // target counts as a drop).
                        teleop.ForceRelease((Hand)i);
                        SlipCount++;
                        SteveVRHands.Instance?.Say("The ring slipped out of the jaws: you pulled it against the wire", 3f);
                        s.amount = 0f;
                    }
                }
            }
        }

        // ================================================================== needle in tissue

        public sealed class NeedleInTissue
        {
            MonoBehaviour needle;
            Transform tipPoint, tailPoint;
            Collider tissueProbe;
            // The circle the needle is made of, in the needle's frame (its rotation, world units: the needle's mesh is
            // modelled flat and bent by a very uneven scale, so everything is measured after scaling).
            Vector3 centreLocal, axisLocal;
            float radius, fitError;
            Vector3[] samples;               // points along the needle, tip first (needle frame, world units)
            Vector3 trackCentre, trackAxis;  // the needle's circle where it went in (world), the track it must follow
            // Where it went in and how far it has turned along its track since: the ideal pose is always the entry pose
            // turned by trackAngle, so small IK errors never add up into a drift off the track.
            Vector3 entryPos;
            Quaternion entryRot;
            float trackAngle;
            int entries;
            readonly Strain[] strain = { new Strain(), new Strain() };
            readonly float[] lastPush = new float[2];
            bool blockedTail;

            public bool InTissue { get; private set; }
            public SteveRokokoTeleop.HandRuntime Held { get; private set; }
            public int Entries => entries;
            public int TearCount, BlockedCount;
            public Vector3 TrackCentre => trackCentre;
            public Vector3 TrackAxis => trackAxis;
            public float Radius => radius;
            public Vector3 CentreLocal => centreLocal;
            public Vector3 AxisLocal => axisLocal;
            /// <summary>Largest distance of the needle's points from the circle it went in on (m): 0 = on its track.</summary>
            public float OffTrack()
            {
                if (!InTissue) return 0f;
                float worst = 0f;
                foreach (var sp in samples)
                {
                    Vector3 p = needle.transform.position + needle.transform.rotation * sp - trackCentre;
                    float axial = Vector3.Dot(p, trackAxis);
                    float radial = Vector3.ProjectOnPlane(p, trackAxis).magnitude - radius;
                    worst = Mathf.Max(worst, Mathf.Sqrt(axial * axial + radial * radial));
                }

                return worst;
            }

            public static NeedleInTissue Create(MonoBehaviour needle, Transform tipPoint)
            {
                var n = new NeedleInTissue { needle = needle, tipPoint = tipPoint };
                // Its tail: the other end the scene marks (STEVE's NeedleFeather).
                foreach (Transform c in needle.transform)
                    if (c != tipPoint && (c.name.IndexOf("Feather", System.StringComparison.OrdinalIgnoreCase) >= 0 || c.name.IndexOf("Tail", System.StringComparison.OrdinalIgnoreCase) >= 0)) n.tailPoint = c;
                // The tissue: the task's mesh named Tissue, seen through a detection-only copy (layer 29).
                foreach (var mf in needle.transform.root.GetComponentsInChildren<MeshFilter>())
                    if (mf.name.IndexOf("Tissue", System.StringComparison.OrdinalIgnoreCase) >= 0 && mf.sharedMesh != null)
                    {
                        var probe = mf.transform.Find(SteveVRPhysics.TissueProbe);
                        if (probe == null)
                        {
                            var go = new GameObject(SteveVRPhysics.TissueProbe) { layer = SteveRokokoTeleop.DetectionOnlyLayer };
                            go.transform.SetParent(mf.transform, false);
                            go.AddComponent<MeshCollider>().sharedMesh = mf.sharedMesh;
                            probe = go.transform;
                        }

                        n.tissueProbe = probe.GetComponent<Collider>();
                        break;
                    }

                n.FitCircle();
                return n;
            }

            public string Describe() => "needle in tissue (radius " + (radius * 1000f).ToString("F2") + " mm, fit " + (fitError * 1000f).ToString("F2") + " mm, tissue " + (tissueProbe != null ? "found" : "MISSING") + ")";

            /// <summary>Least-squares circle through the needle's vertices, in the plane of its tip, tail and centroid.</summary>
            void FitCircle()
            {
                var mesh = needle.GetComponent<MeshFilter>().sharedMesh;
                Vector3 sc = needle.transform.lossyScale;
                var verts = mesh.vertices;
                for (int i = 0; i < verts.Length; i++) verts[i] = Vector3.Scale(sc, verts[i]);
                Vector3 tip = Vector3.Scale(sc, needle.transform.InverseTransformPoint(tipPoint.position));
                Vector3 tail = tailPoint != null ? Vector3.Scale(sc, needle.transform.InverseTransformPoint(tailPoint.position)) : verts[0];
                Vector3 centroid = Vector3.zero;
                foreach (var v in verts) centroid += v;
                centroid /= verts.Length;
                Vector3 normal = Vector3.Cross(tail - tip, centroid - tip).normalized;
                if (normal.sqrMagnitude < 0.5f) normal = Vector3.up;
                Vector3 e1 = (tail - tip).normalized, e2 = Vector3.Cross(normal, e1);
                // Kasa fit: x^2 + y^2 + D x + E y + F = 0
                double sxx = 0, sxy = 0, syy = 0, sx = 0, sy = 0, sxz = 0, syz = 0, sz = 0; int n = 0;
                foreach (var v in verts)
                {
                    Vector3 d = v - centroid;
                    double x = Vector3.Dot(d, e1), y = Vector3.Dot(d, e2), z = x * x + y * y;
                    sxx += x * x; sxy += x * y; syy += y * y; sx += x; sy += y; sxz += x * z; syz += y * z; sz += z; n++;
                }

                // Normal equations for [D E F]
                double[,] A = { { sxx, sxy, sx }, { sxy, syy, sy }, { sx, sy, n } };
                double[] b = { -sxz, -syz, -sz };
                var sol = Solve3(A, b);
                double cx = -sol[0] / 2, cy = -sol[1] / 2, r = System.Math.Sqrt(System.Math.Max(1e-12, cx * cx + cy * cy - sol[2]));
                centreLocal = centroid + e1 * (float)cx + e2 * (float)cy;
                axisLocal = normal;
                radius = (float)r;
                double err = 0;
                foreach (var v in verts) err += System.Math.Abs(Vector3.ProjectOnPlane(v - centreLocal, normal).magnitude - r);
                fitError = (float)(err / verts.Length);

                // Samples along the needle from tip to tail (the side of the circle the mesh is on).
                Vector3 a0 = Vector3.ProjectOnPlane(tip - centreLocal, normal), a1 = Vector3.ProjectOnPlane(tail - centreLocal, normal);
                float span = Vector3.SignedAngle(a0, a1, normal);
                Vector3 mid = Vector3.ProjectOnPlane(centroid - centreLocal, normal);
                float midAngle = Vector3.SignedAngle(a0, mid, normal);
                if (Mathf.Sign(midAngle) != Mathf.Sign(span) || Mathf.Abs(midAngle) > Mathf.Abs(span)) span = span > 0f ? span - 360f : span + 360f;
                samples = new Vector3[9];
                for (int i = 0; i < samples.Length; i++)
                    samples[i] = centreLocal + Quaternion.AngleAxis(span * i / (samples.Length - 1), normal) * a0.normalized * (float)r;
            }

            static double[] Solve3(double[,] A, double[] b)
            {
                var M = new double[3, 4];
                for (int i = 0; i < 3; i++) { for (int j = 0; j < 3; j++) M[i, j] = A[i, j]; M[i, 3] = b[i]; }
                for (int c = 0; c < 3; c++)
                {
                    int p = c;
                    for (int r = c + 1; r < 3; r++) if (System.Math.Abs(M[r, c]) > System.Math.Abs(M[p, c])) p = r;
                    for (int j = 0; j < 4; j++) { var t = M[c, j]; M[c, j] = M[p, j]; M[p, j] = t; }
                    for (int r = 0; r < 3; r++)
                    {
                        if (r == c || System.Math.Abs(M[c, c]) < 1e-18) continue;
                        double f = M[r, c] / M[c, c];
                        for (int j = c; j < 4; j++) M[r, j] -= f * M[c, j];
                    }
                }

                return new[] { M[0, 3] / M[0, 0], M[1, 3] / M[1, 1], M[2, 3] / M[2, 2] };
            }

            /// <summary>A point is in the tissue if the tissue's surface lies above it.</summary>
            bool Inside(Vector3 p)
            {
                if (tissueProbe == null) return false;
                var ray = new Ray(p + Vector3.up * 0.04f, Vector3.down);
                return tissueProbe.Raycast(ray, out var hit, 0.04f) && hit.point.y > p.y && p.y > tissueProbe.bounds.min.y;
            }

            int InsideCount(Vector3 pos, Quaternion rot, out bool tipIn)
            {
                int n = 0;
                tipIn = false;
                for (int i = 0; i < samples.Length; i++)
                    if (Inside(pos + rot * samples[i])) { n++; if (i == 0) tipIn = true; }
                return n;
            }

            public bool Constrain(SteveRokokoTeleop.HandRuntime h, PsmArm arm, ref Vector3 pos, ref Quaternion rot, ref float push)
            {
                var joint = needle.GetComponent<FixedJoint>();
                if (joint == null || joint.connectedBody == null || joint.connectedBody.transform != arm.Tip) return false;
                Transform tip = arm.Tip, nt = needle.transform;
                Vector3 offPos = Quaternion.Inverse(tip.rotation) * (nt.position - tip.position);
                Quaternion offRot = Quaternion.Inverse(tip.rotation) * nt.rotation;
                Vector3 nPos = pos + rot * offPos;
                Quaternion nRot = rot * offRot;
                int hand = (int)h.hand;

                if (!InTissue)
                {
                    // Point first only: the needle's body or its blunt tail cannot be pushed into the tissue.
                    int inNow = InsideCount(nPos, nRot, out bool tipIn);
                    if (inNow == 0 || tipIn) return false;
                    pos = tip.position;
                    rot = tip.rotation;
                    push = Mathf.Max(push, 0.001f);
                    if (!blockedTail) BlockedCount++;
                    blockedTail = true;
                    return true;
                }

                // In the tissue: the needle turns along its own circle only. Find the turn that best matches where the
                // hand wants the needle (least squares over points along it), from the ideal pose on the track.
                Quaternion now = Quaternion.AngleAxis(trackAngle, trackAxis);
                Vector3 idealPos = trackCentre + now * (entryPos - trackCentre);
                Quaternion idealRot = now * entryRot;
                float num = 0f, den = 0f;
                for (int i = 0; i < samples.Length; i++)
                {
                    Vector3 w = samples[i];
                    Vector3 u = Vector3.ProjectOnPlane(idealPos + idealRot * w - trackCentre, trackAxis);
                    Vector3 v = Vector3.ProjectOnPlane(nPos + nRot * w - trackCentre, trackAxis);
                    num += Vector3.Dot(trackAxis, Vector3.Cross(u, v));
                    den += Vector3.Dot(u, v);
                }

                float theta = Mathf.Clamp(Mathf.Atan2(num, den) * Mathf.Rad2Deg, -25f, 25f);
                float bestAngle = trackAngle, bestErr = float.MaxValue;
                foreach (float cand in new[] { trackAngle + theta, trackAngle - theta })
                {
                    Quaternion q = Quaternion.AngleAxis(cand, trackAxis);
                    Vector3 cp = trackCentre + q * (entryPos - trackCentre);
                    Quaternion cr = q * entryRot;
                    float e = 0f;
                    for (int i = 0; i < samples.Length; i++) e += ((cp + cr * samples[i]) - (nPos + nRot * samples[i])).sqrMagnitude;
                    if (e < bestErr) { bestErr = e; bestAngle = cand; }
                }

                trackAngle = bestAngle;
                Quaternion turn = Quaternion.AngleAxis(trackAngle, trackAxis);
                Quaternion allowedRot = turn * entryRot;
                Vector3 allowedPos = trackCentre + turn * (entryPos - trackCentre);
                rot = allowedRot * Quaternion.Inverse(offRot);
                pos = allowedPos - rot * offPos;
                float rejected = Mathf.Sqrt(bestErr / samples.Length);
                push = Mathf.Max(push, rejected);
                lastPush[hand] = rejected;
                return true;
            }

            public void Tick(SteveRokokoTeleop teleop, float dt)
            {
                int holder = Holder(teleop, needle, out var arm);
                Held = holder >= 0 ? teleop.GetHand((Hand)holder) : null;
                var metrics = SteveSessionMetrics.Current;
                int inside = InsideCount(needle.transform.position, needle.transform.rotation, out bool tipIn);
                if (!InTissue && inside > 0 && tipIn)
                {
                    // In, point first: the track is the needle's circle as it is now.
                    InTissue = true;
                    entries++;
                    trackCentre = needle.transform.position + needle.transform.rotation * centreLocal;
                    trackAxis = (needle.transform.rotation * axisLocal).normalized;
                    entryPos = needle.transform.position;
                    entryRot = needle.transform.rotation;
                    trackAngle = 0f;
                    if (entries > 1) metrics?.Report(SteveSessionMetrics.Penalty.Tissue, "Needle put in again: each new hole hurts the tissue", holder);
                }
                else if (InTissue && inside == 0) InTissue = false;

                if (blockedTail && holder >= 0)
                {
                    blockedTail = false;
                    SteveVRHands.Instance?.Say("The needle goes in point first", 2f);
                }

                for (int i = 0; i < 2; i++)
                {
                    float p = i == holder && InTissue ? lastPush[i] : 0f;
                    lastPush[i] = 0f;
                    var s = strain[i];
                    s.Add(p, dt, 0.0004f);
                    if (s.amount > 0.004f && !s.flagged)
                    {
                        s.flagged = true;
                        TearCount++;
                        metrics?.Report(SteveSessionMetrics.Penalty.Tissue, "Tissue torn: turn the needle along its curve, do not pull it sideways", i);
                    }
                }
            }
        }
    }
}
