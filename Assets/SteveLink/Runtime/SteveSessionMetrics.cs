// Performance metrics for one STEVE task run: what the trainee did well and every error, with a score a surgeon can
// read line by line (see Breakdown). Reported back to OramaVR Medical (MAGES) and shown in the VR debrief.
// Reads STEVE's task components (CheckTaskCompletion, IsTarget, IsPinchable*, IsObstacle) and the teleop
// (SteveRokokoTeleop: arms, hands, clutch, grasp, contact). The only thing it adds to the scene, in procedures, is a set
// of detection-only copies of the anatomy (triggers on their own layer, colliding with nothing) to notice a tool tip
// going into an organ; it never moves or blocks anything.
//
// Errors detected (each one is logged with its time and raised as ErrorRaised for live feedback):
//   collision     an instrument tip goes into the task's equipment (stand, wire, board, pegs) or touches an IsObstacle.
//                 Nothing is solid, as in the original STEVE: the equipment never stops the tool, this only records it
//                 (detection-only copies, SteveVRPhysics). Held objects are not checked: they may overlap equipment.
//   forceful contact  an instrument tip goes right through a part of the equipment, or more than 8 mm into it (the
//                     deepest is also reported)
//   tool clash    the two instruments' shafts come within 6 mm of each other (not while handing an object over)
//   tissue damage a tool tip goes more than 5 mm into an organ (procedures) or the suturing pad
//   drop          a grasped object is let go, not re-grasped within 1.5 s and not left on a target
//   missed grasp  the jaws close within 15 mm of a graspable object or target that does not end up grasped
//   out of view   an engaged tool tip outside the endoscope image (time)

using System.Collections.Generic;
using System.Globalization;
using System.Text;
using SteveRokoko;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace OramaVR.SteveLink
{
    [DefaultExecutionOrder(500)] // after the teleop and the task scripts have updated
    public sealed class SteveSessionMetrics : MonoBehaviour
    {
        [Tooltip("Expected time for a good run of this task (s); slower runs lose up to 20 points.")]
        public float parSeconds = 120f;
        [Tooltip("Tool travel (m, both tools) of an economical run; more costs up to 10 points.")]
        public float pathBudget = 0.6f;
        [Tooltip("Tool tip closer than this to an IsObstacle collider counts as a collision (m).")]
        public float contactRadius = 0.003f;
        [Tooltip("All targets must stay reached this long before the task counts as complete (s).")]
        public float completeHoldSeconds = 1.5f;

        public const int TissueLayer = 29; // detection-only anatomy copies (collide with nothing)

        public bool Started { get; private set; }
        public bool Complete { get; private set; }
        public float Elapsed { get; private set; }
        public int TargetsReached { get; private set; }
        public int TargetsTotal { get; private set; }
        public float PathLeft { get; private set; }
        public float PathRight { get; private set; }
        public int Clutches { get; private set; }
        public int Grasps { get; private set; }
        public int Pauses { get; private set; }

        // Errors.
        public int Collisions { get; private set; }
        public float ContactSeconds { get; private set; }
        public int ToolClashes { get; private set; }
        public int TissueDamage { get; private set; }
        public int Drops { get; private set; }
        public int MissedGrasps { get; private set; }
        public float OutOfViewSeconds { get; private set; }
        /// <summary>How far an instrument tip went into the equipment, at most (m).</summary>
        public float MaxPush { get; private set; }
        /// <summary>Collisions that went right through a part, or more than <see cref="HardPush"/> into it.</summary>
        public int HardCollisions { get; private set; }
        public const float HardPush = 0.008f;
        /// <summary>Kept for the protocol's "contacts" key: collisions with equipment and obstacles.</summary>
        public int Contacts => Collisions;
        public int ErrorCount => Collisions + ToolClashes + TissueDamage + Drops + MissedGrasps;

        /// <summary>Every error, in order: (seconds into the task, what happened).</summary>
        public readonly List<(float at, string what)> Log = new List<(float, string)>();

        /// <summary>Raised for each error as it happens: (message, hand 0 left / 1 right / -1 both), for live feedback.</summary>
        public static event System.Action<string, int> ErrorRaised;

        /// <summary>The metrics of the task running now (a session or free practice in VR), or null.</summary>
        public static SteveSessionMetrics Current { get; private set; }

        SteveRokokoTeleop teleop;
        readonly List<CheckTaskCompletion> tasks = new List<CheckTaskCompletion>();
        readonly HashSet<Collider> obstacles = new HashSet<Collider>();
        readonly Dictionary<Transform, Vector3> lastTip = new Dictionary<Transform, Vector3>();
        readonly Dictionary<Transform, Vector3> startTip = new Dictionary<Transform, Vector3>();
        readonly bool[] wasGrasp = new bool[2], wasContact = new bool[2], wasObstacle = new bool[2], inside = new bool[2], insideEquipment = new bool[2], deepFlagged = new bool[2];
        readonly float[] lastCollisionAt = { -10f, -10f };
        readonly Vector3[] entry = new Vector3[2];
        readonly Collider[] hits = new Collider[16];
        readonly List<IsPinchable> pinchables = new List<IsPinchable>();
        readonly List<IsPinchableDuo> pinchableDuos = new List<IsPinchableDuo>();
        readonly List<IsPinchableTarget> pinchTargets = new List<IsPinchableTarget>();
        readonly List<IsTarget> targets = new List<IsTarget>();
        readonly Dictionary<Component, bool> wasPinched = new Dictionary<Component, bool>();
        readonly List<(Component obj, float at)> released = new List<(Component, float)>();
        readonly List<(int hand, Component obj, float at)> graspChecks = new List<(int, Component, float)>();
        bool wasClutched, wasHeld, clashing;
        float lastClashAt = -10f, completeSince = -1f, lastTargetReachedAt = -10f;
        int lastReached;
        int tissueColliders;

        // ------------------------------------------------------------------ task settings

        public static float ParFor(string task)
        {
            switch (task)
            {
                case "Training1": return 60f;
                case "Training1_LR": return 90f;
                case "Training2": return 120f;
                case "Training3": return 150f;
                case "Training4": return 120f;
                case "Suturing": return 240f;
                case "Thymectomy": return 300f;     // 6 tissue grasps around the thymus
                case "Nephrectomy": return 180f;    // guided approach and grasp at the kidney hilum
                case "LiverResection": return 300f; // 4 grasps along the resection surface
                default: return 120f;
            }
        }

        /// <summary>
        /// Tool travel (both tools, metres) of an economical run, from the task's size: these fields are a few cm across,
        /// so a good run travels tens of centimetres (estimates; tune from expert runs).
        /// </summary>
        public static float PathBudgetFor(string task)
        {
            switch (task)
            {
                case "Training1_LR": return 0.5f;
                case "Training3": return 0.4f;
                case "Suturing": return 0.6f;
                case "Thymectomy": return 0.9f;
                case "Nephrectomy": return 0.4f;
                case "LiverResection": return 0.8f;
                default: return 0.6f;
            }
        }

        /// <summary>Creates the metrics for the scene just loaded (sessions, and free practice in VR).</summary>
        public static SteveSessionMetrics CreateFor(string task)
        {
            var go = new GameObject("[SteveSessionMetrics]");
            var m = go.AddComponent<SteveSessionMetrics>();
            m.parSeconds = ParFor(task);
            m.pathBudget = PathBudgetFor(task);
            return m;
        }

        // STEVE's IsTarget / IsPinchableTarget also run in the Editor and latch "reached" for good, and a latched value
        // can be saved into the scene (Suturing was saved with one target already reached, so every run started at
        // 1 / 2). A task always starts with nothing reached.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void ResetTargetsOnLoad()
        {
            SceneManager.sceneLoaded += (s, m) => ResetTargets();
            ResetTargets();
        }

        static void ResetTargets()
        {
            foreach (var t in FindObjectsByType<IsTarget>()) t.reached = false;
            foreach (var t in FindObjectsByType<IsPinchableTarget>()) t.reached = false;
        }

        // ------------------------------------------------------------------ lifecycle

        void OnEnable() => Current = this;

        void OnDisable()
        {
            if (Current == this) Current = null;
        }

        void Start()
        {
            ResetTargets();
            teleop = FindAnyObjectByType<SteveRokokoTeleop>();
            tasks.AddRange(FindObjectsByType<CheckTaskCompletion>());
            foreach (var o in FindObjectsByType<IsObstacle>())
                foreach (var c in o.GetComponentsInChildren<Collider>(true)) obstacles.Add(c);
            pinchables.AddRange(FindObjectsByType<IsPinchable>());
            pinchableDuos.AddRange(FindObjectsByType<IsPinchableDuo>());
            pinchTargets.AddRange(FindObjectsByType<IsPinchableTarget>());
            targets.AddRange(FindObjectsByType<IsTarget>());
            BuildTissueProbes();
        }

        void Update()
        {
            if (teleop == null) teleop = FindAnyObjectByType<SteveRokokoTeleop>();
            AttachTissueProbes();
            if (teleop == null || Complete) return;
            CountTargets(out _, out _); // known from the start, so an early Finish still reports "0 of N"

            // The clock starts when a driven tool tip first moves 1 cm, not when a hand is first tracked, so time
            // spent getting settled at the console does not count.
            if (!Started)
            {
                if (teleop.Homing) { startTip.Clear(); return; } // the automatic homing move is not the trainee's
                for (int i = 0; i < 2 && !Started; i++)
                {
                    var h = Hand(i);
                    if (h == null || !h.engaged || h.armIndex < 0 || h.armIndex >= teleop.Arms.Count) continue;
                    var tip = teleop.Arms[h.armIndex].Tip;
                    if (tip == null) continue;
                    if (!startTip.TryGetValue(tip, out var p0)) startTip[tip] = tip.position;
                    else if (Vector3.Distance(p0, tip.position) > 0.01f) Started = true;
                }

                if (!Started) return;
            }

            // Paused (VR pause, head out of the console, camera move): the arms hold still and the clock stops.
            if (teleop.hold && !wasHeld) Pauses++;
            wasHeld = teleop.hold;
            if (teleop.hold) { wasClutched = teleop.Clutched; return; }
            Elapsed += Time.deltaTime;

            if (teleop.Clutched && !wasClutched) Clutches++;
            wasClutched = teleop.Clutched;

            for (int i = 0; i < 2; i++) PerTool(i);
            ToolClash();
            Grasping();
            TrackDrops();

            // Targets and completion.
            CountTargets(out int reached, out int total);
            if (reached > lastReached) lastTargetReachedAt = Time.time;
            lastReached = reached;
            if (total > 0 && reached >= total)
            {
                if (completeSince < 0f) completeSince = Time.time;
                if (Time.time - completeSince >= completeHoldSeconds) Complete = true;
            }
            else completeSince = -1f;
        }

        SteveRokokoTeleop.HandRuntime Hand(int i) => i == 0 ? teleop.LeftHand : teleop.RightHand;

        Transform TipOf(int i)
        {
            var h = Hand(i);
            return h != null && h.armIndex >= 0 && h.armIndex < teleop.Arms.Count ? teleop.Arms[h.armIndex].Tip : null;
        }

        public enum Penalty { Collision, Forceful, Tissue }

        /// <summary>
        /// An error found by a task's own rules (the ring forced against its wire, the needle tearing the tissue...):
        /// counted like the built-in ones and raised for the live feedback. Ignored before the task starts and after it
        /// is complete.
        /// </summary>
        public void Report(Penalty kind, string what, int hand)
        {
            if (!Started || Complete) return;
            if (kind == Penalty.Collision) Collisions++;
            else if (kind == Penalty.Forceful) HardCollisions++;
            else TissueDamage++;
            Error(what, hand);
        }

        /// <summary>Contact time found by a task's own rules (the ring rubbing on its wire).</summary>
        public void AddContactTime(float seconds)
        {
            if (Started && !Complete && !(teleop != null && teleop.hold)) ContactSeconds += seconds;
        }

        void Error(string what, int hand)
        {
            Log.Add((Elapsed, what));
            ErrorRaised?.Invoke(what, hand);
        }

        // ------------------------------------------------------------------ per tool: travel, view, collisions, tissue

        void PerTool(int i)
        {
            var h = Hand(i);
            var tip = TipOf(i);
            if (h == null || tip == null) return;
            Vector3 p = tip.position;
            bool driven = h.engaged && !teleop.Clutched;
            bool hadLast = lastTip.TryGetValue(tip, out var prev);
            if (hadLast && driven)
            {
                float d = Vector3.Distance(prev, p);
                if (d < 0.05f) // ignore homing jumps
                {
                    if (i == 0) PathLeft += d;
                    else PathRight += d;
                }
            }

            lastTip[tip] = p;
            if (driven && teleop.ViewCamera != null)
            {
                Vector3 v = teleop.ViewCamera.WorldToViewportPoint(p);
                if (v.z <= 0f || v.x < 0f || v.x > 1f || v.y < 0f || v.y > 1f) OutOfViewSeconds += Time.deltaTime;
            }

            // Obstacles (STEVE's IsObstacle): the tip touching one.
            bool obstacle = false;
            if (obstacles.Count > 0)
            {
                int n = Physics.OverlapSphereNonAlloc(p, contactRadius, hits, ~0, QueryTriggerInteraction.Collide);
                for (int k = 0; k < n && !obstacle; k++) obstacle = obstacles.Contains(hits[k]);
            }

            if (hadLast) Probes(i, prev, p);
            bool inEquipment = inside[i] && insideEquipment[i];
            bool contact = obstacle || inEquipment;
            if (contact) ContactSeconds += Time.deltaTime;
            // One collision per touch; a touch within 0.4 s of the last one is the same collision.
            if (contact && !wasContact[i] && Time.time - lastCollisionAt[i] > 0.4f)
            {
                Collisions++;
                Error(obstacle && !wasObstacle[i] ? "Instrument touched an obstacle" : "Collision with the equipment", i);
            }

            if (contact) lastCollisionAt[i] = Time.time;
            wasContact[i] = contact;
            wasObstacle[i] = obstacle;
        }

        /// <summary>The tip of this hand's instrument is inside equipment now (for haptics).</summary>
        public bool InEquipment(int hand) => hand >= 0 && hand < 2 && inside[hand] && insideEquipment[hand];

        // Nothing in STEVE is solid (see SteveVRPhysics): an instrument can go into the equipment and the tissue, as in the
        // original project. Entry and exit are found by casting along the tip's motion against the detection copies
        // (layer 29, colliding with nothing): a cast hits a surface only from outside, so forward = going in, backward =
        // coming out. Equipment: entering is a collision, deeper than 8 mm a forceful one (how far in is reported).
        // Tissue (organs, the suturing pad): touching and grasping at the surface are fine, deeper than 5 mm is damage.
        void Probes(int i, Vector3 from, Vector3 to)
        {
            Vector3 d = to - from;
            float len = d.magnitude;
            if (len > 1e-6f)
            {
                int mask = 1 << TissueLayer;
                bool enter = Physics.Raycast(from, d / len, out var inHit, len, mask, QueryTriggerInteraction.Collide);
                bool exit = Physics.Raycast(to, -d / len, out var outHit, len, mask, QueryTriggerInteraction.Collide);
                if (enter && !inside[i])
                {
                    inside[i] = true;
                    insideEquipment[i] = inHit.collider.name == SteveVR.SteveVRPhysics.EquipmentProbe;
                    deepFlagged[i] = false;
                    entry[i] = inHit.point;
                }

                if (exit && !enter && inside[i])
                {
                    inside[i] = false;
                    // Out somewhere else than in: the instrument went right through a part (STEVE's equipment is thin,
                    // 3 to 6 mm, so this is what pushing into it looks like). Backing out where it went in is a touch.
                    if (insideEquipment[i] && !deepFlagged[i] && Vector3.Distance(outHit.point, entry[i]) > 0.003f)
                    {
                        deepFlagged[i] = true;
                        HardCollisions++;
                        Error("Instrument went through the equipment: back off", i);
                    }
                }
            }

            if (!inside[i]) return;
            float depth = Vector3.Distance(to, entry[i]);
            if (insideEquipment[i])
            {
                MaxPush = Mathf.Max(MaxPush, depth);
                if (!deepFlagged[i] && depth > HardPush)
                {
                    deepFlagged[i] = true;
                    HardCollisions++;
                    Error("Instrument pushed into the equipment: back off", i);
                }
            }
            else if (!deepFlagged[i] && depth > 0.005f)
            {
                deepFlagged[i] = true;
                TissueDamage++;
                Error("Instrument went into the tissue", i);
            }
        }

        // ------------------------------------------------------------------ the two instruments

        void ToolClash()
        {
            var a = Hand(0);
            var b = Hand(1);
            if (a == null || b == null || a.armIndex < 0 || b.armIndex < 0 || a.armIndex >= teleop.Arms.Count || b.armIndex >= teleop.Arms.Count) return;
            var armA = teleop.Arms[a.armIndex];
            var armB = teleop.Arms[b.armIndex];
            float dist = SegmentDistance(armA.PortPosition, armA.Tip.position, armB.PortPosition, armB.Tip.position);
            // Handing an object over: both tips at the same object is the task, not a clash.
            bool handover = false;
            foreach (var o in Graspables())
                if (Vector3.Distance(o.position, armA.Tip.position) < 0.02f && Vector3.Distance(o.position, armB.Tip.position) < 0.02f) handover = true;
            bool now = dist < 0.006f && !handover;
            if (now && !clashing && Time.time - lastClashAt > 0.5f)
            {
                ToolClashes++;
                Error("The two instruments collided", -1);
            }

            if (now) lastClashAt = Time.time;
            clashing = now;
        }

        IEnumerable<Transform> Graspables()
        {
            foreach (var p in pinchables) if (p != null) yield return p.transform;
            foreach (var p in pinchableDuos) if (p != null) yield return p.transform;
            foreach (var p in pinchTargets) if (p != null) yield return p.transform;
        }

        static float SegmentDistance(Vector3 p1, Vector3 q1, Vector3 p2, Vector3 q2)
        {
            Vector3 d1 = q1 - p1, d2 = q2 - p2, r = p1 - p2;
            float a = Vector3.Dot(d1, d1), e = Vector3.Dot(d2, d2), f = Vector3.Dot(d2, r);
            float s, t;
            if (a < 1e-9f && e < 1e-9f) return r.magnitude;
            if (a < 1e-9f) { s = 0f; t = Mathf.Clamp01(f / e); }
            else
            {
                float c = Vector3.Dot(d1, r);
                if (e < 1e-9f) { t = 0f; s = Mathf.Clamp01(-c / a); }
                else
                {
                    float bb = Vector3.Dot(d1, d2), denom = a * e - bb * bb;
                    s = denom > 1e-9f ? Mathf.Clamp01((bb * f - c * e) / denom) : 0f;
                    t = (bb * s + f) / e;
                    if (t < 0f) { t = 0f; s = Mathf.Clamp01(-c / a); }
                    else if (t > 1f) { t = 1f; s = Mathf.Clamp01((bb - c) / a); }
                }
            }

            return ((p1 + d1 * s) - (p2 + d2 * t)).magnitude;
        }

        // ------------------------------------------------------------------ grasps, missed grasps and drops

        bool HeldBy(Component o, Transform tip)
        {
            if (o is IsPinchable p) return p.pinched && p.pincherObject == tip;
            if (o is IsPinchableDuo d) return (d.pinched1 && d.pincherObject1 == tip) || (d.pinched2 && d.pincherObject2 == tip);
            if (o is IsPinchableTarget t) return t.reached;
            return false;
        }

        static bool Held(Component o)
        {
            if (o is IsPinchable p) return p.pinched;
            if (o is IsPinchableDuo d) return d.pinched1 || d.pinched2;
            return false;
        }

        void Grasping()
        {
            for (int i = 0; i < 2; i++)
            {
                var h = Hand(i);
                var tip = TipOf(i);
                bool g = h != null && h.grasp;
                if (g && !wasGrasp[i] && tip != null)
                {
                    Grasps++;
                    // The nearest graspable within 15 mm that is not already in this tool: check it 0.35 s later.
                    Component best = null;
                    float bestD = 0.015f;
                    foreach (var p in pinchables) Consider(p, tip, ref best, ref bestD);
                    foreach (var p in pinchableDuos) Consider(p, tip, ref best, ref bestD);
                    foreach (var p in pinchTargets) if (p != null && !p.reached) Consider(p, tip, ref best, ref bestD);
                    if (best != null) graspChecks.Add((i, best, Time.time));
                }

                wasGrasp[i] = g;
            }

            for (int k = graspChecks.Count - 1; k >= 0; k--)
            {
                var (hand, obj, at) = graspChecks[k];
                if (obj == null) { graspChecks.RemoveAt(k); continue; }
                if (HeldBy(obj, TipOf(hand))) { graspChecks.RemoveAt(k); continue; }
                if (Time.time - at < 0.35f) continue;
                graspChecks.RemoveAt(k);
                MissedGrasps++;
                Error("Missed grasp", hand);
            }
        }

        void Consider(Component c, Transform tip, ref Component best, ref float bestD)
        {
            if (c == null || HeldBy(c, tip)) return;
            float d = Vector3.Distance(c.transform.position, tip.position);
            if (d < bestD) { bestD = d; best = c; }
        }

        // A grasped object let go that is not taken again within 1.5 s (a hand-over or a regrasp) and not left on a
        // target (or completing one) counts as a drop.
        void TrackDrops()
        {
            foreach (var p in pinchables) if (p != null) Edge(p);
            foreach (var p in pinchableDuos) if (p != null) Edge(p);
            for (int i = released.Count - 1; i >= 0; i--)
            {
                var (obj, at) = released[i];
                if (obj == null || Held(obj)) { released.RemoveAt(i); continue; }
                if (Time.time - at < 1.5f) continue;
                released.RemoveAt(i);
                if (OnTarget(obj) || lastTargetReachedAt >= at - 0.5f) continue;
                Drops++;
                Error("Object dropped", -1);
            }
        }

        void Edge(Component c)
        {
            bool pinched = Held(c);
            wasPinched.TryGetValue(c, out bool was);
            if (was && !pinched) released.Add((c, Time.time));
            wasPinched[c] = pinched;
        }

        bool OnTarget(Component obj)
        {
            foreach (var t in targets)
            {
                if (t == null) continue;
                var sc = t.GetComponent<SphereCollider>();
                float r = sc != null ? sc.radius * t.transform.lossyScale.x : 0.005f;
                if (Vector3.Distance(obj.transform.position, t.transform.position) < Mathf.Max(0.015f, r * 2f)) return true;
            }

            return false;
        }

        void CountTargets(out int reached, out int total)
        {
            reached = 0; total = 0;
            foreach (var t in tasks)
            {
                if (t == null) continue;
                reached += t.targetReached;
                total += t.targets != null ? t.targets.Count : 0;
            }

            TargetsReached = reached;
            TargetsTotal = total;
        }

        // ------------------------------------------------------------------ tissue detection copies

        /// <summary>
        /// Procedures: detection-only copies of the anatomy around the work (trigger mesh colliders on their own layer,
        /// colliding with nothing), so a tool tip going into an organ can be noticed. Drills have none.
        /// </summary>
        void BuildTissueProbes()
        {
            if (pinchTargets.Count == 0) return; // the procedures grasp IsPinchableTargets on organs; drills do not
            Vector3 centre = Vector3.zero;
            foreach (var t in pinchTargets) centre += t.transform.position;
            centre /= pinchTargets.Count;
            for (int l = 0; l < 32; l++) Physics.IgnoreLayerCollision(TissueLayer, l, true);
            long budget = 400000; // triangles cooked at most (load time on Quest)
            var candidates = new List<(float d, MeshFilter mf)>();
            foreach (var mf in FindObjectsByType<MeshFilter>())
            {
                if (mf.sharedMesh == null || !mf.sharedMesh.isReadable) continue;
                var r = mf.GetComponent<Renderer>();
                if (r == null || !r.enabled || mf.GetComponentInParent<RosSharp.Urdf.UrdfLink>() != null) continue;
                if (mf.GetComponent<IsPinchableTarget>() != null || mf.GetComponent<IsTarget>() != null) continue;
                float d = Vector3.Distance(r.bounds.ClosestPoint(centre), centre);
                if (d < 0.12f) candidates.Add((d, mf));
            }

            candidates.Sort((a, b) => a.d.CompareTo(b.d));
            var chosen = new List<MeshFilter>();
            var ids = new List<int>();
            foreach (var (_, mf) in candidates)
            {
                long tris = 0;
                for (int s = 0; s < mf.sharedMesh.subMeshCount; s++) tris += mf.sharedMesh.GetIndexCount(s) / 3;
                if (tris > budget) continue;
                budget -= tris;
                chosen.Add(mf);
                ids.Add(mf.sharedMesh.GetInstanceID());
            }

            // Cooking ~400k triangles takes about half a second on a PC and several on a Quest: done on a worker thread
            // (Physics.BakeMesh is thread-safe), so loading never freezes the headset. The colliders are attached once
            // cooked (then instant); until then, tissue is simply not checked.
            probeMeshes = chosen;
            probeBake = System.Threading.Tasks.Task.Run(() => { foreach (int id in ids) Physics.BakeMesh(id, false); });
        }

        List<MeshFilter> probeMeshes;
        System.Threading.Tasks.Task probeBake;

        void AttachTissueProbes()
        {
            if (probeBake == null || !probeBake.IsCompleted) return;
            if (probeBake.IsFaulted) Debug.LogWarning("[SteveLink] tissue detection unavailable: " + probeBake.Exception?.GetBaseException().Message);
            else
                foreach (var mf in probeMeshes)
                {
                    if (mf == null) continue;
                    var probe = new GameObject("STEVE tissue probe") { layer = TissueLayer };
                    probe.transform.SetParent(mf.transform, false);
                    var mc = probe.AddComponent<MeshCollider>();
                    mc.sharedMesh = mf.sharedMesh; // already cooked: no work here
                    mc.isTrigger = false; // concave: a trigger needs convex; the layer collides with nothing anyway
                    tissueColliders++;
                }

            Debug.Log("[SteveLink] tissue detection: " + tissueColliders + " organ meshes near the work");
            probeBake = null;
            probeMeshes = null;
        }

        // ------------------------------------------------------------------ score

        /// <summary>The score as lines a trainee and a surgeon can check: (label, points).</summary>
        public List<(string label, float points)> Breakdown(bool completed)
        {
            var b = new List<(string, float)>();
            b.Add((completed ? "Task completed" : "Targets " + TargetsReached + " / " + TargetsTotal,
                completed ? 100f : (TargetsTotal > 0 ? 60f * TargetsReached / TargetsTotal : 0f)));
            if (Elapsed > parSeconds) b.Add(("Time over " + Mathf.RoundToInt(parSeconds) + " s", -Mathf.Min(20f, (Elapsed - parSeconds) / parSeconds * 20f)));
            if (Collisions > 0) b.Add(("Collisions x" + Collisions, -Mathf.Min(20f, Collisions * 3f)));
            if (HardCollisions > 0) b.Add(("Forceful contact x" + HardCollisions, -Mathf.Min(10f, HardCollisions * 2f)));
            if (ToolClashes > 0) b.Add(("Instrument clashes x" + ToolClashes, -Mathf.Min(12f, ToolClashes * 3f)));
            if (TissueDamage > 0) b.Add(("Tissue damage x" + TissueDamage, -Mathf.Min(25f, TissueDamage * 5f)));
            if (Drops > 0) b.Add(("Drops x" + Drops, -Mathf.Min(15f, Drops * 5f)));
            if (MissedGrasps > 0) b.Add(("Missed grasps x" + MissedGrasps, -Mathf.Min(10f, MissedGrasps * 2f)));
            if (OutOfViewSeconds >= 1f) b.Add(("Out of view " + Mathf.RoundToInt(OutOfViewSeconds) + " s", -Mathf.Min(10f, OutOfViewSeconds * 0.5f)));
            float travel = PathLeft + PathRight;
            if (travel > pathBudget) b.Add(("Extra travel " + Mathf.RoundToInt((travel - pathBudget) * 100f) + " cm", -Mathf.Min(10f, (travel - pathBudget) / pathBudget * 10f)));
            return b;
        }

        /// <summary>0..100: completion, minus each penalty in <see cref="Breakdown"/>.</summary>
        public float Score(bool completed)
        {
            float s = 0f;
            foreach (var (_, pts) in Breakdown(completed)) s += pts;
            return Mathf.Clamp(s, 0f, 100f);
        }

        /// <summary>The breakdown for the result link: "label:points;label:points".</summary>
        public string BreakdownText(bool completed)
        {
            var sb = new StringBuilder();
            foreach (var (label, pts) in Breakdown(completed))
            {
                if (sb.Length > 0) sb.Append(';');
                sb.Append(label.Replace(';', ',').Replace(':', ' ')).Append(':').Append(pts.ToString("0.0", CultureInfo.InvariantCulture));
            }

            return sb.ToString();
        }

        public SteveResult ToResult(string session, string task, string status)
        {
            bool completed = status == "completed";
            return new SteveResult
            {
                session = session,
                task = task,
                status = status,
                timeSeconds = Elapsed,
                targetsReached = TargetsReached,
                targetsTotal = TargetsTotal,
                pathLeft = PathLeft,
                pathRight = PathRight,
                clutches = Clutches,
                grasps = Grasps,
                drops = Drops,
                contacts = Collisions,
                score = Score(completed),
                outOfViewSeconds = OutOfViewSeconds,
                pauses = Pauses,
                toolClashes = ToolClashes,
                tissueDamage = TissueDamage,
                missedGrasps = MissedGrasps,
                contactSeconds = ContactSeconds,
                maxPushMm = MaxPush * 1000f,
                hardContacts = HardCollisions,
                breakdown = BreakdownText(completed),
                input = SteveVR.SteveInputMode.Label(SteveVR.SteveInputMode.Current).ToLowerInvariant(),
                view = SteveVR.SteveVRRig.Instance != null ? SteveVR.SteveVRRig.View.ToString().ToLowerInvariant() : "desktop",
                scale = teleop != null ? (teleop.motionScale > 0.9f ? "1:1" : teleop.motionScale > 0.45f ? "1:2" : "1:3") : "",
                finishedUtc = System.DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
            };
        }
    }
}
