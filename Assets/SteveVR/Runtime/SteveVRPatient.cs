// The patient in the VR operating room, as in real robotic surgery: the abdomen / chest is closed, insufflated and
// draped; the instruments enter it through cannulas at the ports (the PSMs' remote centres); what happens inside is
// seen only through the endoscope.
//  * Closed (default for the surgical scenes): the theatre draws the draped body as a dome whose top passes through
//    the ports, and the anatomy is hidden from the trainee's own eyes (the head camera) but not from the endoscope.
//    That also halves the anatomy's cost on Quest (0.6 M triangles drawn by the endoscope only).
//  * Open (default for the drills, or chosen in the menu): a drape window shows the task directly.
//  * Cannulas: a trocar on every PSM port, turned with the instrument shaft each frame.

using System.Collections.Generic;
using SteveRokoko;
using UnityEngine;
using UnityEngine.Rendering;

namespace SteveVR
{
    public enum PatientMode { Auto = 0, Closed = 1, Open = 2 }

    public sealed class SteveVRPatient : MonoBehaviour
    {
        const string Pref = "STEVE.Patient";

        public static PatientMode Mode => (PatientMode)Mathf.Clamp(PlayerPrefs.GetInt(Pref, 0), 0, 2);
        public static string Label(PatientMode m) => m == PatientMode.Closed ? "Closed (draped)" : "Open";

        public static void SetMode(PatientMode m)
        {
            PlayerPrefs.SetInt(Pref, (int)m);
            PlayerPrefs.Save();
        }

        /// <summary>
        /// Closed only when the trainee chooses it in the menu. Default (Auto / Open): everything visible to the naked
        /// eye as well as through the endoscope, in every scene.
        /// </summary>
        public static bool ClosedFor(bool surgicalScene) => Mode == PatientMode.Closed;

        Camera head;
        readonly List<Renderer> inside = new List<Renderer>();
        readonly List<(PsmArm arm, Transform cannula)> cannulas = new List<(PsmArm, Transform)>();
        bool hidden;

        /// <summary>
        /// Sets up the scene's patient: what to hide from the head camera (closed) and the cannulas. body = the dome
        /// (null when open).
        /// </summary>
        public void Setup(Camera headCamera, Bounds? body, Transform robot, Bounds tableArea)
        {
            head = headCamera;
            inside.Clear();
            foreach (var (_, c) in cannulas) if (c != null) Destroy(c.gameObject);
            cannulas.Clear();

            if (body.HasValue)
            {
                var b = body.Value;
                foreach (var r in FindObjectsByType<Renderer>())
                {
                    if (r == null || r.gameObject.layer == SteveVRRig.VRLayer || r is ParticleSystemRenderer) continue;
                    if (robot != null && r.transform.IsChildOf(robot)) continue;
                    var rb = r.bounds;
                    // Everything of the patient's anatomy on the table (not just under the dome: limbs reach beyond it).
                    bool onTable = rb.max.x > tableArea.min.x && rb.min.x < tableArea.max.x && rb.max.z > tableArea.min.z && rb.min.z < tableArea.max.z;
                    if (onTable && rb.min.y < b.max.y + 0.4f && rb.max.y > tableArea.min.y - 0.05f) inside.Add(r);
                }
            }

            var teleop = FindAnyObjectByType<SteveRokokoTeleop>();
            if (teleop != null)
                foreach (var arm in teleop.Arms)
                    if (arm.Port != null) cannulas.Add((arm, NewCannula(arm.Name)));
            LateUpdate();
        }

        void OnEnable()
        {
            Camera.onPreCull += PreCull;
            Camera.onPostRender += PostRender;
        }

        void OnDisable()
        {
            Camera.onPreCull -= PreCull;
            Camera.onPostRender -= PostRender;
            Show(true);
        }

        void PreCull(Camera cam)
        {
            if (cam != null && cam == head && SteveVRRig.View != ViewMode.Console) Show(false);
        }

        void PostRender(Camera cam)
        {
            if (cam != null && cam == head) Show(true);
        }

        void Show(bool on)
        {
            if (hidden == !on) return;
            foreach (var r in inside) if (r != null) r.forceRenderingOff = !on;
            hidden = !on;
        }

        void LateUpdate()
        {
            // Each cannula sits on its port along the instrument shaft, mostly outside the body (like a trocar).
            foreach (var (arm, c) in cannulas)
            {
                if (arm == null || c == null || !arm.IsAlive || arm.Port == null) continue;
                Vector3 port = arm.PortPosition;
                Vector3 shaft = (arm.joints[3].t.rotation * arm.joints[3].axis).normalized;
                if (Vector3.Dot(shaft, arm.Tip.position - port) < 0f) shaft = -shaft; // point into the body
                c.gameObject.SetActive(arm.Root.gameObject.activeInHierarchy);
                c.SetPositionAndRotation(port - shaft * 0.035f, Quaternion.FromToRotation(Vector3.up, shaft));
            }
        }

        Transform NewCannula(string name)
        {
            var root = new GameObject("Cannula " + name).transform;
            root.SetParent(transform, false);
            var shader = Resources.Load<Shader>("SteveVRUnlit");
            Shader std = Shader.Find("Standard");
            Material Mat(Color c, float gloss)
            {
                if (std == null) { var u = new Material(shader); u.SetColor("_Color", c); return u; }
                var m = new Material(std);
                m.SetColor("_Color", c);
                m.SetFloat("_Glossiness", gloss);
                return m;
            }

            // Tube from 2 cm inside the body wall to 6 cm out, and the darker seal housing on top.
            Part(PrimitiveType.Cylinder, root, new Vector3(0f, 0.005f, 0f), new Vector3(0.011f, 0.04f, 0.011f), Mat(new Color(0.78f, 0.8f, 0.82f), 0.8f));
            Part(PrimitiveType.Cylinder, root, new Vector3(0f, -0.045f, 0f), new Vector3(0.024f, 0.012f, 0.024f), Mat(new Color(0.12f, 0.13f, 0.15f), 0.4f));
            return root;
        }

        static void Part(PrimitiveType type, Transform parent, Vector3 pos, Vector3 scale, Material m)
        {
            var go = GameObject.CreatePrimitive(type);
            Destroy(go.GetComponent<Collider>());
            go.layer = SteveVRRig.VRLayer;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localScale = scale;
            var r = go.GetComponent<MeshRenderer>();
            r.sharedMaterial = m;
            r.shadowCastingMode = ShadowCastingMode.Off;
        }
    }
}
