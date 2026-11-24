// STEVE's physics, kept as the original project designs it (github.com/alberto-rota/STEVE): nothing the trainee moves
// is solid. A grasped object is welded to the tool tip with a FixedJoint (IsPinchable*), its grab sphere is switched off,
// and the robot never collides with the scene; obstacles are handled by STEVE's virtual fixtures (force fields), and a
// task completes by distance (IsTarget). Several targets are placed where the object must overlap the equipment: the
// suturing needle has to be inside the tissue at both markers, the ring has to sit on its end post. An earlier VR
// revision made the objects and the equipment solid; that made those targets unreachable, so it is gone.
// What VR adds, without changing how anything moves:
//  * Contact detection for the score and the live error feedback: detection-only copies of the task's equipment (and
//    of its tissue pad) on the layer that collides with nothing (SteveRokokoTeleop.DetectionOnlyLayer). They never
//    block, push or stop anything; SteveSessionMetrics notices an instrument tip going into them.
//  * Physics steps at the headset's rate and grasped objects interpolate, so a held object follows the tool smoothly.

using System.Collections.Generic;
using SteveRokoko;
using UnityEngine;

namespace SteveVR
{
    public static class SteveVRPhysics
    {
        public const string EquipmentProbe = "STEVE equipment probe", TissueProbe = "STEVE tissue probe";

        /// <param name="drill">Drills only: in a procedure the task root is the anatomy (the metrics' own organ probes
        /// cover it).</param>
        public static string Setup(bool drill)
        {
            Time.fixedDeltaTime = 1f / 72f;
            for (int l = 0; l < 32; l++) Physics.IgnoreLayerCollision(SteveRokokoTeleop.DetectionOnlyLayer, l, true);

            var graspables = new HashSet<GameObject>();
            foreach (var p in Object.FindObjectsByType<IsPinchable>()) graspables.Add(p.gameObject);
            foreach (var p in Object.FindObjectsByType<IsPinchableDuo>()) graspables.Add(p.gameObject);
            foreach (var p in Object.FindObjectsByType<IsPinchableLocal>()) graspables.Add(p.gameObject);
            foreach (var p in Object.FindObjectsByType<IsPinchableDuoLocal>()) graspables.Add(p.gameObject);
            var markers = new HashSet<GameObject>();
            foreach (var t in Object.FindObjectsByType<IsTarget>()) markers.Add(t.gameObject);
            foreach (var t in Object.FindObjectsByType<IsPinchableTarget>()) markers.Add(t.gameObject);

            // Smooth following of a held object (no change to how it moves).
            foreach (var go in graspables)
            {
                var rb = go.GetComponent<Rigidbody>();
                if (rb != null) rb.interpolation = RigidbodyInterpolation.Interpolate;
            }

            // Detection-only copies of the task's equipment and tissue pad.
            int equipment = 0, tissue = 0;
            var roots = new HashSet<Transform>();
            foreach (var c in Object.FindObjectsByType<CheckTaskCompletion>()) roots.Add(c.transform.root);
            foreach (var root in roots)
                foreach (var mf in root.GetComponentsInChildren<MeshFilter>())
                {
                    var go = mf.gameObject;
                    if (mf.sharedMesh == null || graspables.Contains(go) || markers.Contains(go) || go.layer == SteveRokokoTeleop.DetectionOnlyLayer) continue;
                    if (go.GetComponentInParent<RosSharp.Urdf.UrdfLink>() != null || go.transform.Find(EquipmentProbe) != null || go.transform.Find(TissueProbe) != null) continue;
                    var rend = go.GetComponent<Renderer>();
                    if (rend == null || !rend.enabled || Triangles(mf.sharedMesh) > 20000) continue;
                    // Invisible guides (the trajectory nodes along the wire) are not equipment.
                    if (rend.sharedMaterial != null && rend.sharedMaterial.name.IndexOf("Invisible", System.StringComparison.OrdinalIgnoreCase) >= 0) continue;
                    bool soft = go.name.IndexOf("Tissue", System.StringComparison.OrdinalIgnoreCase) >= 0;
                    if (!soft && !drill) continue;
                    var probe = new GameObject(soft ? TissueProbe : EquipmentProbe) { layer = SteveRokokoTeleop.DetectionOnlyLayer };
                    probe.transform.SetParent(go.transform, false);
                    probe.AddComponent<MeshCollider>().sharedMesh = mf.sharedMesh;
                    if (soft) tissue++; else equipment++;
                }

            return equipment + " equipment / " + tissue + " tissue detection meshes (nothing made solid)";
        }

        static int Triangles(Mesh m)
        {
            long t = 0;
            for (int i = 0; i < m.subMeshCount; i++) t += m.GetIndexCount(i) / 3;
            return (int)t;
        }
    }
}
