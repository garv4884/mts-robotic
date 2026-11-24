// STEVE in VR (Quest, OpenXR, built-in RP), without MAGES. Added at runtime to every STEVE scene while an XR
// device runs (desktop STEVE is unchanged), so all task scenes get the same XR camera without scene edits.
//
// Three views (X button / "V" hand sign / menu; saved on the headset):
//   Surgeon (default): first person at the heart of the robot. The trainee stands where the patient cart is, on the
//     robot's side of the table, with the surgical field 60 cm ahead at working height (the rig is raised or lowered
//     to the trainee's own head height, so it also works seated). The PSM arms reach in on either side like the
//     trainee's own arms; cart and setup-joint parts that would sit inside the trainee's body are hidden. Hand
//     motion maps in the room as the trainee sees it. The 3D endoscope screen floats ahead, above the line of sight
//     to the field.
//   Console: the da Vinci surgeon console. Only the stereo viewer (a dark room); hand motion maps in the endoscope
//     image (eye-hand alignment). Looking away from the viewer locks the instruments, like the console's head sensor.
//   Overview: standing back at the bedside, to see the whole robot, the patient and the theatre.
// In all of them the endoscope looks from the robot's side (the trainee's side), turned about the task's centre, so
// left on the screen = the trainee's left = the left hand's arm. Its two cameras (CameraL / CameraR, normally on
// displays 2 / 1) render into textures, and STEVE's HUD canvases are moved into those images.
// The rig root is the XR tracking space: the head and the controllers are its children at their tracked poses.

using System.Collections.Generic;
using SteveRokoko;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.XR;

namespace SteveVR
{
    public enum ViewMode { Surgeon = 0, Console = 1, Overview = 2 }

    /// <summary>Motion scaling (tool motion : hand motion). Auto = the view's default.</summary>
    public enum ScalePreset { Auto = 0, Fine = 1, Normal = 2, Direct = 3 }

    [DefaultExecutionOrder(-300)]
    public sealed class SteveVRRig : MonoBehaviour
    {
        public const int VRLayer = 30;
        const string ViewPref = "STEVE.ViewMode", ScalePref = "STEVE.Scale", ScreenPref = "STEVE.Screen", HeightPref = "STEVE.AutoHeight";

        public static SteveVRRig Instance { get; private set; }

        [Tooltip("Endoscope image resolution per eye: 16:9 HD, like the da Vinci Xi / 5 vision system (wider than STEVE's 4:3).")]
        public Vector2Int eyeResolution = new Vector2Int(1600, 900);
        [Tooltip("Surgeon view: horizontal distance from the trainee's eyes to the task centre (m).")]
        public float surgeonDistance = 0.6f;
        [Tooltip("Surgeon view: how far below the trainee's eyes the surgical field sits (m), when the height is automatic.")]
        public float fieldBelowEyes = 0.68f;
        [Tooltip("Surgeon view: the endoscope screen's distance ahead of the eyes and its raise above them (m).")]
        public float screenDistance = 1.15f, screenRaise = 0.08f;
        [Tooltip("Room views: the endoscope screen's width (m), normal and large.")]
        public float screenWidth = 1.3f, screenWidthLarge = 1.7f;
        [Tooltip("Console view: viewer distance and width (m). 1.0 m at 0.75 m fills about 67 degrees, like the console viewer.")]
        public float viewerDistance = 0.75f, viewerWidth = 1.1f;

        public Camera Head { get; private set; }
        public Camera EndoscopeLeft { get; private set; }
        public Camera EndoscopeRight { get; private set; }
        public Transform Viewer { get; private set; }

        public static ViewMode View => (ViewMode)Mathf.Clamp(PlayerPrefs.GetInt(ViewPref, (int)ViewMode.Surgeon), 0, 2);
        public static ScalePreset Scale => (ScalePreset)Mathf.Clamp(PlayerPrefs.GetInt(ScalePref, 0), 0, 3);
        /// <summary>Endoscope screen in the room views: 0 hidden, 1 normal, 2 large.</summary>
        public static int ScreenSize => Mathf.Clamp(PlayerPrefs.GetInt(ScreenPref, 1), 0, 2);
        /// <summary>Surgeon view: raise or lower the room so the field is at working height for this trainee.</summary>
        public static bool AutoHeight => PlayerPrefs.GetInt(HeightPref, 1) == 1;

        public static string ViewLabel(ViewMode v) => v == ViewMode.Surgeon ? "Surgeon (first person)" : v == ViewMode.Console ? "Surgeon console" : "Overview";
        public static string ScaleLabel(ScalePreset s) => s == ScalePreset.Fine ? "Fine 1:3" : s == ScalePreset.Normal ? "Normal 1:2" : s == ScalePreset.Direct ? "Direct 1:1" : "Auto";

        /// <summary>Tasks of fine needle work, where Auto uses 1:3 in every view.</summary>
        static bool FineTask => UnityEngine.SceneManagement.SceneManager.GetActiveScene().name == "Suturing";

        /// <summary>Tool motion per hand motion: the preset, or the view's default (room 1:2, console 1:3, suturing 1:3).</summary>
        public float MotionScale
        {
            get
            {
                switch (Scale)
                {
                    case ScalePreset.Fine: return 1f / 3f;
                    case ScalePreset.Normal: return 0.5f;
                    case ScalePreset.Direct: return 1f;
                    // Auto: fine 1:3 in the console view and for suturing (needle work: the da Vinci's usual 3:1),
                    // 1:2 otherwise (the drills and procedures need the reach).
                    default: return View == ViewMode.Console || FineTask ? 1f / 3f : 0.5f;
                }
            }
        }

        /// <summary>
        /// Operator frame (x right, y up, z ahead of the trainee) to world, for mapping hand motion: the endoscope image,
        /// in every view, as on the da Vinci and in the original STEVE (the dVRK maps the masters in the camera frame).
        /// Hand right = right on the screen, up = up, toward the screen = into the image, and a turn of the hand turns the
        /// jaw the same way on the screen. (Mapping in the room frame made hand up / down show up as depth on the screen,
        /// which looks down 60 deg at the field, and turns came out about tilted axes.)
        /// </summary>
        public Quaternion MappingRotation => EndoscopeRight != null
            ? EndoscopeRight.transform.rotation
            : transform.rotation * OperatorYaw;

        /// <summary>The direction the trainee faced at the last recenter (tracking space): the hands' operator frame.</summary>
        public Quaternion OperatorYaw { get; private set; } = Quaternion.identity;

        /// <summary>Console view: the head is in the viewer. False = looked away / leaned out: instruments locked.</summary>
        public bool HeadInViewer { get; private set; } = true;

        /// <summary>Raised after every recenter or view change (the hand frame changed: re-anchor the hands).</summary>
        public event System.Action Recentered;

        /// <summary>The task centre the endoscope looks at (world).</summary>
        public Vector3 TaskCentre => worksite;

        readonly List<XRNodeState> nodes = new List<XRNodeState>();
        RenderTexture leftRT, rightRT;
        Material viewerMat;
        Transform floor;

        bool hasAnchor;
        Vector3 worksite, toRobot, surgeonStand;
        float floorY;
        Bounds tableBounds, robotBounds;
        Vector2 fieldHalf = new Vector2(0.2f, 0.2f);
        Vector3 consoleEye;
        readonly List<Renderer> cutaway = new List<Renderer>();
        bool surgicalScene;
        Bounds body;
        Transform robotRoot;
        SteveVRPatient patient;
        Light scopeLight;

        /// <summary>This scene holds anatomy (a procedure), not a dry-lab drill.</summary>
        public bool SurgicalScene => surgicalScene;

        Transform endoscopeRig;
        Pose endoscopeRigOriginal;
        GameObject theatre;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Bootstrap()
        {
            SceneManager.sceneLoaded += (s, m) => EnsureForScene();
            EnsureForScene();
        }

        /// <summary>Editor / desktop check without a headset: builds the rig anyway (mono, no head tracking).</summary>
        public static bool ForceWithoutXR;

        static void EnsureForScene()
        {
            if (!ForceWithoutXR && !XRSettings.isDeviceActive && !XRSettings.enabled) return;
            if (Instance == null)
            {
                var go = new GameObject("[SteveVR]");
                DontDestroyOnLoad(go);
                Instance = go.AddComponent<SteveVRRig>();
                Instance.BuildRoom();
            }

            Instance.HookScene();
        }

        /// <summary>Editor test entry: build the rig in the running scene without an XR device.</summary>
        public static void ForceBuild()
        {
            ForceWithoutXR = true;
            EnsureForScene();
        }

        public void SetView(ViewMode m)
        {
            PlayerPrefs.SetInt(ViewPref, (int)m);
            PlayerPrefs.Save();
            ApplyView();
            Recenter();
        }

        public void NextView() => SetView((ViewMode)(((int)View + 1) % 3));

        public void SetScale(ScalePreset s)
        {
            PlayerPrefs.SetInt(ScalePref, (int)s);
            PlayerPrefs.Save();
        }

        public void SetScreenSize(int size)
        {
            PlayerPrefs.SetInt(ScreenPref, Mathf.Clamp(size, 0, 2));
            PlayerPrefs.Save();
            ApplyView();
            Recenter();
        }

        public void SetAutoHeight(bool on)
        {
            PlayerPrefs.SetInt(HeightPref, on ? 1 : 0);
            PlayerPrefs.Save();
            Recenter();
        }

        // ------------------------------------------------------------------ rig

        static Material Unlit(Color c)
        {
            var m = new Material(Resources.Load<Shader>("SteveVRUnlit"));
            m.SetColor("_Color", c);
            return m;
        }

        void BuildRoom()
        {
            var headGo = new GameObject("Head (XR camera)");
            headGo.transform.SetParent(transform, false);
            Head = headGo.AddComponent<Camera>();
            Head.stereoTargetEye = StereoTargetEyeMask.Both;
            Head.nearClipPlane = 0.02f;
            Head.depth = 100;
            headGo.tag = "Untagged"; // keep STEVE's own Camera.main lookups on its cameras
            if (ForceWithoutXR) headGo.transform.localPosition = new Vector3(0f, 1.65f, 0f); // no headset: a standing eye height

            var viewer = GameObject.CreatePrimitive(PrimitiveType.Quad);
            Destroy(viewer.GetComponent<Collider>());
            viewer.name = "StereoViewer";
            viewer.layer = VRLayer;
            viewer.transform.SetParent(transform, false);
            viewerMat = new Material(Resources.Load<Shader>("SteveVRStereoViewer"));
            viewer.GetComponent<MeshRenderer>().sharedMaterial = viewerMat;
            Viewer = viewer.transform;

            // A dark bezel, so it reads as an OR monitor / the console eyepiece.
            var frame = Unlit(new Color(0.07f, 0.075f, 0.085f));
            float h = (float)eyeResolution.y / eyeResolution.x;
            Box(viewer.transform, new Vector3(0f, 0.5f + 0.03f / h, 0.01f), new Vector3(1.04f, 0.06f / h, 0.02f), frame);
            Box(viewer.transform, new Vector3(0f, -0.5f - 0.03f / h, 0.01f), new Vector3(1.04f, 0.06f / h, 0.02f), frame);
            Box(viewer.transform, new Vector3(0.51f, 0f, 0.01f), new Vector3(0.02f, 1.1f, 0.02f), frame);
            Box(viewer.transform, new Vector3(-0.51f, 0f, 0.01f), new Vector3(0.02f, 1.1f, 0.02f), frame);

            var f = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Destroy(f.GetComponent<Collider>());
            f.name = "Floor";
            f.layer = VRLayer;
            f.transform.SetParent(transform, false);
            f.transform.localScale = new Vector3(8f, 0.02f, 8f);
            f.GetComponent<MeshRenderer>().sharedMaterial = Unlit(new Color(0.06f, 0.065f, 0.075f));
            floor = f.transform;

            // Floor-level tracking, so heights are real.
            var inputs = new List<XRInputSubsystem>();
            SubsystemManager.GetSubsystems(inputs);
            foreach (var i in inputs) i.TrySetTrackingOriginMode(TrackingOriginModeFlags.Floor);

            ApplyView();
        }

        static void Box(Transform parent, Vector3 localPos, Vector3 localScale, Material m)
        {
            var b = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Destroy(b.GetComponent<Collider>());
            b.layer = VRLayer;
            b.transform.SetParent(parent, false);
            b.transform.localPosition = localPos;
            b.transform.localScale = localScale;
            b.GetComponent<MeshRenderer>().sharedMaterial = m;
        }

        void ApplyView()
        {
            if (Head == null) return;
            var view = View;
            bool room = view != ViewMode.Console;
            // Room views: the whole 3D scene inside the operating theatre plus our objects. Console: only our layer.
            Head.cullingMask = room ? ~0 : 1 << VRLayer; // console: not RoomOnlyLayer either (the arms' spines)
            Head.clearFlags = CameraClearFlags.SolidColor;
            Head.backgroundColor = new Color(0.02f, 0.022f, 0.026f);
            Head.farClipPlane = room ? 30f : 20f;
            float w = room ? (ScreenSize == 2 ? screenWidthLarge : screenWidth) : viewerWidth;
            Viewer.localScale = new Vector3(w, w * eyeResolution.y / eyeResolution.x, 1f);
            Viewer.gameObject.SetActive(!room || ScreenSize > 0);
            if (theatre != null) theatre.SetActive(room);
            if (floor != null) floor.gameObject.SetActive(!room || theatre == null);
            foreach (var r in cutaway) if (r != null) r.enabled = view != ViewMode.Surgeon;
            HeadInViewer = true;
        }

        // ------------------------------------------------------------------ endoscope from the trainee's side

        /// <summary>
        /// Turns the endoscope rig about the vertical through the task centre so it looks the way the trainee faces
        /// from the robot's side (as on a real da Vinci): screen left = trainee's left = left hand's arm. Turning about
        /// the task centre (not the endoscope's ray hit) keeps the task framed as the scene designed it.
        /// </summary>
        void AimEndoscope()
        {
            if (endoscopeRig == null) return;
            endoscopeRig.SetPositionAndRotation(endoscopeRigOriginal.position, endoscopeRigOriginal.rotation);
            if (hasAnchor && EndoscopeRight != null)
            {
                Vector3 camFlat = Vector3.ProjectOnPlane(EndoscopeRight.transform.forward, Vector3.up);
                if (camFlat.sqrMagnitude > 1e-4f)
                    endoscopeRig.RotateAround(worksite, Vector3.up, Vector3.SignedAngle(camFlat, -toRobot, Vector3.up));
                FrameTargets();
            }

            aimedEndoscopePosition = endoscopeRig.position;

            StopCoroutine(nameof(ReassignArms));
            StartCoroutine(nameof(ReassignArms));
        }

        /// <summary>
        /// Pulls the endoscope back along its axis (never closer than the scene had it) until every task target is in
        /// the image with a margin: seen from the robot's side the task's far end could otherwise fall off the edge.
        /// </summary>
        void FrameTargets()
        {
            var cam = EndoscopeRight;
            var points = new List<Vector3>();
            foreach (var t in FindObjectsByType<IsTarget>()) points.Add(t.transform.position);
            foreach (var t in FindObjectsByType<IsPinchableTarget>()) points.Add(t.transform.position);
            foreach (var t in FindObjectsByType<IsPinchable>()) points.Add(t.transform.position);
            foreach (var t in FindObjectsByType<IsPinchableDuo>()) points.Add(t.transform.position);
            if (cam == null || points.Count == 0) return;
            float baseDistance = Vector3.Distance(cam.transform.position, worksite);
            for (int step = 0; step < 12; step++)
            {
                bool inside = true;
                foreach (var p in points)
                {
                    Vector3 v = cam.WorldToViewportPoint(p);
                    if (v.z <= 0f || v.x < 0.07f || v.x > 0.93f || v.y < 0.07f || v.y > 0.93f) { inside = false; break; }
                }

                if (inside) break;
                endoscopeRig.position -= cam.transform.forward * (baseDistance * 0.1f);
            }
        }

        /// <summary>
        /// Camera control (A held / both fists): the endoscope follows the hands' motion in its own frame (hands
        /// right = scope right, up = up, toward the screen = in), scaled down, kept between 4 and 45 cm from the task
        /// centre and within 25 cm of where the scene put it.
        /// </summary>
        public void MoveEndoscope(Vector3 operatorDelta)
        {
            if (endoscopeRig == null || EndoscopeRight == null) return;
            Vector3 world = EndoscopeRight.transform.rotation * (operatorDelta * 0.5f);
            Vector3 cam = EndoscopeRight.transform.position + world;
            float d = Vector3.Distance(cam, worksite);
            if (d < 0.04f || d > 0.45f) world = Vector3.ProjectOnPlane(world, (EndoscopeRight.transform.position - worksite).normalized);
            endoscopeRig.position += world;
            Vector3 home = aimedEndoscopePosition;
            if ((endoscopeRig.position - home).magnitude > 0.25f) endoscopeRig.position = home + (endoscopeRig.position - home).normalized * 0.25f;
        }

        Vector3 aimedEndoscopePosition;

        /// <summary>Gives the left hand the arm whose tip is on the left of the (re-aimed) endoscope image.</summary>
        System.Collections.IEnumerator ReassignArms()
        {
            yield return null; // after the teleop's own Start() has discovered the arms
            yield return null;
            var teleop = FindAnyObjectByType<SteveRokokoTeleop>();
            if (teleop == null || teleop.ViewCamera == null) yield break;
            var arms = teleop.Arms;
            int a = -1, b = -1;
            for (int i = 0; i < arms.Count; i++)
            {
                if (arms[i].Tip == null) continue;
                if (a < 0) a = i;
                else if (b < 0) { b = i; break; }
            }

            if (a < 0 || b < 0) yield break;
            float xa = teleop.ViewCamera.WorldToViewportPoint(arms[a].Tip.position).x;
            float xb = teleop.ViewCamera.WorldToViewportPoint(arms[b].Tip.position).x;
            int left = xa <= xb ? a : b, right = xa <= xb ? b : a;
            if (teleop.LeftHand.armIndex == left && teleop.RightHand.armIndex == right) yield break;
            if (teleop.LeftHand.armIndex == right && teleop.RightHand.armIndex == left) teleop.SwapArms();
            else
            {
                teleop.AssignArm(SteveRokoko.Hand.Left, -1);
                teleop.AssignArm(SteveRokoko.Hand.Right, right);
                teleop.AssignArm(SteveRokoko.Hand.Left, left);
            }

            Debug.Log("[SteveVR] arms by endoscope side: left hand " + arms[left].Name + ", right hand " + arms[right].Name);
        }

        // ------------------------------------------------------------------ placing the trainee

        /// <summary>Places the trainee for the current view from where they look now, and re-anchors the hands.</summary>
        public void Recenter()
        {
            UpdateHead();
            Vector3 headLocal = Head.transform.localPosition;
            Vector3 lookLocal = Vector3.ProjectOnPlane(Head.transform.localRotation * Vector3.forward, Vector3.up);
            if (lookLocal.sqrMagnitude < 1e-4f) lookLocal = Vector3.forward;
            lookLocal.Normalize();
            OperatorYaw = Quaternion.LookRotation(lookLocal, Vector3.up);

            var view = View;
            if (view != ViewMode.Console && hasAnchor)
            {
                Vector3 stand, facing;
                float rigY = floorY;
                if (view == ViewMode.Surgeon)
                {
                    stand = surgeonStand;
                    facing = -toRobot;
                    // Field at working height for this trainee (standing or seated), within reason.
                    if (AutoHeight && headLocal.y > 0.5f)
                        rigY = Mathf.Clamp(worksite.y + fieldBelowEyes - headLocal.y, floorY - 0.45f, floorY + 0.45f);
                }
                else
                {
                    // Overview: back at the bedside, 50 degrees to the trainee's left of the robot's line.
                    Vector3 dir = Quaternion.Euler(0f, -50f, 0f) * toRobot;
                    stand = worksite + dir * 2.0f;
                    facing = Vector3.ProjectOnPlane(worksite - stand, Vector3.up).normalized;
                }

                Quaternion rot = Quaternion.LookRotation(facing, Vector3.up) * Quaternion.Inverse(OperatorYaw);
                Vector3 pos = new Vector3(stand.x, rigY, stand.z) - rot * new Vector3(headLocal.x, 0f, headLocal.z);
                transform.SetPositionAndRotation(pos, rot);

                Vector3 eye = Head.transform.position;
                if (view == ViewMode.Surgeon)
                {
                    Viewer.position = eye + facing * screenDistance + Vector3.up * (screenRaise + (ScreenSize == 2 ? 0.12f : 0f));
                }
                else
                {
                    Viewer.position = worksite - toRobot * 0.6f + Vector3.up * 0.75f; // above the far side of the table
                }

                Viewer.rotation = Quaternion.LookRotation(Viewer.position - eye, Vector3.up);
            }
            else
            {
                transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                Vector3 eye = Head.transform.position;
                Viewer.position = eye + lookLocal * viewerDistance - Vector3.up * 0.04f;
                Viewer.rotation = Quaternion.LookRotation(lookLocal, Vector3.up);
                consoleEye = eye;
            }

            floor.position = new Vector3(Head.transform.position.x, transform.position.y, Head.transform.position.z);
            Recentered?.Invoke();
        }

        // ------------------------------------------------------------------ per scene

        void HookScene()
        {
            var teleop = FindAnyObjectByType<SteveRokokoTeleop>();
            // The endoscope is the scene's CameraR. Never let the teleop pick its view camera by itself in VR: it takes
            // the deepest display-0 camera, which is now the headset camera, and would home, assign and map the arms
            // by the trainee's head instead of the endoscope.
            EndoscopeRight = FindCamera("CameraR");
            if (EndoscopeRight == null && teleop != null && teleop.ViewCamera != null && teleop.ViewCamera != Head) EndoscopeRight = teleop.ViewCamera;
            EndoscopeLeft = FindCamera("CameraL");
            if (EndoscopeLeft == null) EndoscopeLeft = EndoscopeRight;
            if (teleop != null && EndoscopeRight != null) teleop.viewCamera = EndoscopeRight;

            if (leftRT == null)
            {
                leftRT = NewRT("SteveVR Left");
                rightRT = NewRT("SteveVR Right");
            }

            Route(EndoscopeLeft, leftRT);
            if (EndoscopeRight != EndoscopeLeft) Route(EndoscopeRight, rightRT);
            viewerMat.SetTexture("_LeftTex", leftRT);
            viewerMat.SetTexture("_RightTex", EndoscopeRight != EndoscopeLeft ? rightRT : leftRT);

            // STEVE's HUD canvases are screen overlays on display 1 (right) / 2 (left): draw them into the images.
            foreach (var canvas in FindObjectsByType<Canvas>(FindObjectsInactive.Include))
            {
                if (!canvas.isRootCanvas || canvas.renderMode != RenderMode.ScreenSpaceOverlay) continue;
                var cam = canvas.targetDisplay == 1 ? EndoscopeLeft : EndoscopeRight;
                if (cam == null) continue;
                canvas.renderMode = RenderMode.ScreenSpaceCamera;
                canvas.worldCamera = cam;
                canvas.planeDistance = cam.nearClipPlane + 0.01f;
            }

            foreach (var c in FindObjectsByType<Camera>())
            {
                if (c == Head) continue;
                c.cullingMask &= ~(1 << VRLayer);
                c.cullingMask &= ~(1 << SteveVRArmVisibility.RoomOnlyLayer); // the arms' spines: headset only (see there)
                if (c.targetTexture == null) c.enabled = false; // any other camera that would draw to the headset
            }

            endoscopeRig = null;
            if (EndoscopeRight != null)
            {
                var p = EndoscopeRight.transform.parent;
                endoscopeRig = p != null && (EndoscopeLeft == null || EndoscopeLeft.transform.IsChildOf(p)) ? p : EndoscopeRight.transform;
                endoscopeRigOriginal = new Pose(endoscopeRig.position, endoscopeRig.rotation);
            }

            int swapped = SteveVRMeshLOD.Apply(); // Quest copies of the heavy anatomy meshes
            if (swapped > 0) Debug.Log("[SteveVR] " + swapped + " anatomy meshes swapped for their Quest copies");

            // Quest: no real-time shadows (an endoscope's light is coaxial, so real endoscopic images show almost none,
            // and the shadow pass would draw the anatomy again) and 4x MSAA on the eye buffers (no shimmering edges).
#if !UNITY_EDITOR // in the Editor these would be written into the project's quality asset
            QualitySettings.shadows = ShadowQuality.Disable;
            QualitySettings.antiAliasing = 4;
#endif
            EndoscopeLook();

            FindAnchor();
            Debug.Log("[SteveVR] physics: " + SteveVRPhysics.Setup(!surgicalScene));
            BuildTheatre();
            AimEndoscope();
            ApplyView();
            Recenter();
            CancelInvoke(nameof(Recenter));
            Invoke(nameof(Recenter), 1f); // the first head poses arrive a moment after start / a scene load
        }

        /// <summary>(Re)builds the operating theatre and the patient (closed or open) for this scene.</summary>
        public void BuildTheatre()
        {
            if (theatre != null) Destroy(theatre);
            bool closed = hasAnchor && SteveVRPatient.ClosedFor(surgicalScene);
            theatre = hasAnchor ? SteveVRTheatre.Build(worksite, floorY, tableBounds, robotBounds, surgeonStand, fieldHalf, closed ? body : (Bounds?)null) : null;
            if (patient == null) patient = gameObject.AddComponent<SteveVRPatient>();
            patient.Setup(Head, closed ? body : (Bounds?)null, robotRoot, tableBounds);
            ApplyView();
        }

        /// <summary>
        /// The endoscope image as the da Vinci shows it: a dark cavity behind the tissue (not STEVE's purple), lit by
        /// the scope's own coaxial light (a cheap vertex light at the tip: near tissue bright, far tissue dim).
        /// </summary>
        void EndoscopeLook()
        {
            foreach (var cam in new[] { EndoscopeLeft, EndoscopeRight })
                if (cam != null) { cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = new Color(0.07f, 0.035f, 0.035f); }
            if (EndoscopeRight == null) return;
            if (scopeLight == null)
            {
                var go = new GameObject("Endoscope light");
                scopeLight = go.AddComponent<Light>();
                scopeLight.type = LightType.Point;
                scopeLight.renderMode = LightRenderMode.ForceVertex;
                scopeLight.shadows = LightShadows.None;
                scopeLight.color = new Color(1f, 0.96f, 0.9f);
                scopeLight.intensity = 0.8f;
                scopeLight.range = 0.35f;
                scopeLight.cullingMask = ~(1 << VRLayer);
            }

            scopeLight.transform.SetParent(EndoscopeRight.transform, false);
            scopeLight.transform.localPosition = Vector3.zero;
        }

        /// <summary>
        /// Where the work happens in this scene: the centre of what the endoscope sees (the task, not the robot), the
        /// robot's side, the floor, the table, and the surgeon's standing point with what to cut away around it.
        /// </summary>
        void FindAnchor()
        {
            hasAnchor = false;
            cutaway.Clear();
            var endo = EndoscopeRight != null ? EndoscopeRight : EndoscopeLeft;
            if (endo == null) return;

            // Task centre: mean of the surfaces seen on a 9 x 9 grid of the endoscope's view, robot links excluded.
            Vector3 sum = Vector3.zero;
            int hits = 0;
            for (int ix = 0; ix < 9; ix++)
                for (int iy = 0; iy < 9; iy++)
                {
                    var ray = endo.ViewportPointToRay(new Vector3(0.1f + 0.1f * ix, 0.1f + 0.1f * iy, 0f));
                    float best = float.MaxValue;
                    Vector3 point = default;
                    foreach (var hit in Physics.RaycastAll(ray, 1.5f, ~((1 << VRLayer) | (1 << SteveRokokoTeleop.DetectionOnlyLayer)), QueryTriggerInteraction.Ignore))
                    {
                        if (hit.transform.GetComponentInParent<RosSharp.Urdf.UrdfLink>() != null) continue;
                        if (hit.distance < best) { best = hit.distance; point = hit.point; }
                    }

                    if (best < float.MaxValue) { sum += point; hits++; }
                }

            worksite = hits > 0 ? sum / hits : endo.transform.position + endo.transform.forward * 0.15f;

            // Better: the task's own objects (targets, pinchable needle / pegs / tissue), when the scene has them; the
            // grid above also sees large pads and anatomy around the task.
            Vector3 tsum = Vector3.zero;
            int tn = 0;
            foreach (var t in FindObjectsByType<IsTarget>()) { tsum += t.transform.position; tn++; }
            foreach (var t in FindObjectsByType<IsPinchableTarget>()) { tsum += t.transform.position; tn++; }
            foreach (var t in FindObjectsByType<IsPinchable>()) { tsum += t.transform.position; tn++; }
            foreach (var t in FindObjectsByType<IsPinchableDuo>()) { tsum += t.transform.position; tn++; }
            if (tn > 0 && Vector3.Distance(tsum / tn, worksite) < 0.3f) worksite = tsum / tn;

            Transform robot = null, cart = null, table = null;
            foreach (var t in FindObjectsByType<Transform>())
                if (t.name == "ROBOT" && t.gameObject.scene.IsValid()) { robot = t; break; }
            if (robot != null)
                foreach (Transform c in robot)
                {
                    if (c.name == "world") cart = c;
                    else if (c.name == "Table") table = c;
                }

            var all = robot != null ? robot.GetComponentsInChildren<Renderer>() : FindObjectsByType<Renderer>();
            bool any = Encapsulate(all, out var everything);
            robotBounds = cart != null && Encapsulate(cart.GetComponentsInChildren<Renderer>(), out var rb) ? rb : everything;
            tableBounds = table != null && Encapsulate(table.GetComponentsInChildren<Renderer>(), out var tb) ? tb : new Bounds(worksite - Vector3.up * 0.45f, new Vector3(0.6f, 0.9f, 2f));
            floorY = any ? Mathf.Min(everything.min.y, worksite.y - 0.7f) : worksite.y - 0.9f;

            // The surgical field (task objects and anatomy near the work, not the robot): the drape window fits it.
            Bounds field = new Bounds(worksite, new Vector3(0.3f, 0.05f, 0.3f));
            int fieldMeshes = 0;
            long fieldTriangles = 0;
            foreach (var r in FindObjectsByType<Renderer>())
            {
                if (r.gameObject.layer == VRLayer || r is LineRenderer || r is TrailRenderer || r is ParticleSystemRenderer) continue;
                if (robot != null && r.transform.IsChildOf(robot)) continue;
                var b = r.bounds;
                Vector2 d = new Vector2(b.center.x - worksite.x, b.center.z - worksite.z);
                if (d.magnitude > 0.5f || b.size.x > 1.2f || b.size.z > 1.2f || b.max.y < worksite.y - 0.3f) continue;
                field.Encapsulate(b);
                fieldMeshes++;
                var mf = r.GetComponent<MeshFilter>();
                if (mf != null && mf.sharedMesh != null)
                    for (int sm = 0; sm < mf.sharedMesh.subMeshCount; sm++) fieldTriangles += mf.sharedMesh.GetIndexCount(sm) / 3;
            }

            // A procedure (anatomy around the work) rather than a dry-lab drill on a pad.
            surgicalScene = fieldTriangles > 60000; // anatomy: hundreds of thousands of triangles (drills: a few thousand; mesh counts mislead, e.g. 29 invisible path markers)
            robotRoot = robot;

            // The closed patient's body: over the field, on the table, its top through the PSM ports.
            float portTop = worksite.y + 0.05f;
            bool anyPort = false;
            foreach (var t in FindObjectsByType<Transform>())
                if (System.Text.RegularExpressions.Regex.IsMatch(t.name, @"^psm\d+_remote_center_link$"))
                {
                    portTop = anyPort ? Mathf.Max(portTop, t.position.y) : t.position.y;
                    anyPort = true;
                }

            float tableTop = Mathf.Min(tableBounds.max.y, worksite.y - 0.01f);
            Vector3 bodySize = new Vector3(Mathf.Clamp(field.size.x + 0.1f, 0.36f, Mathf.Max(0.36f, tableBounds.size.x - 0.04f)), Mathf.Max(0.05f, portTop + 0.008f - tableTop), Mathf.Clamp(field.size.z + 0.1f, 0.45f, 1.1f));
            body = new Bounds(new Vector3(field.center.x, tableTop + bodySize.y * 0.5f, field.center.z), bodySize);

            // Wide enough that the whole field (all the anatomy) is visible to the naked eye, not just the task.
            fieldHalf = new Vector2(Mathf.Clamp(field.extents.x + 0.06f, 0.15f, 0.6f), Mathf.Clamp(field.extents.z + 0.06f, 0.15f, 0.75f));

            // The robot's side: from the task toward the patient cart's base.
            Transform baseLink = cart != null ? FindDeep(cart, "base_link") : null;
            Vector3 robotPoint = baseLink != null ? baseLink.position : robotBounds.center;
            toRobot = Vector3.ProjectOnPlane(robotPoint - worksite, Vector3.up);
            toRobot = toRobot.sqrMagnitude > 1e-4f ? toRobot.normalized : -Vector3.ProjectOnPlane(endo.transform.forward, Vector3.up).normalized;
            surgeonStand = worksite + toRobot * surgeonDistance;
            surgeonStand.y = floorY;

            // Surgeon view cutaway: robot parts that would be inside the trainee's body (a 0.3 m column from the
            // floor to above the head). The PSM arms themselves stay: they are the trainee's arms.
            if (cart != null)
            {
                var keep = new HashSet<Transform>();
                foreach (var t in cart.GetComponentsInChildren<Transform>())
                    if (System.Text.RegularExpressions.Regex.IsMatch(t.name, @"^psm\d+_yaw_link$")) keep.Add(t);
                foreach (var r in cart.GetComponentsInChildren<Renderer>())
                {
                    if (r == null || !r.enabled) continue;
                    bool isArm = false;
                    foreach (var k in keep) if (r.transform.IsChildOf(k)) { isArm = true; break; }
                    // The whole chain that carries an instrument arm stays too: its setup-joint links (suj_psmN_*) and
                    // its mount (the psmN robot's base_link). Hiding them (they are at hip height where the trainee
                    // stands) left every arm floating, cut off from the cart.
                    for (var t = r.transform; t != null && t != cart && !isArm; t = t.parent)
                        if (System.Text.RegularExpressions.Regex.IsMatch(t.name, @"^(suj_psm\d+|psm\d+)(_|$)")) isArm = true;
                    if (isArm) continue;
                    // The endoscope arm is the trainee's eyes in this view (its image is the screen): hidden too, or
                    // its shaft would hang in the middle of the field.
                    bool ecm = false;
                    for (var t = r.transform; t != null && t != cart; t = t.parent)
                        if (t.name.StartsWith("ecm_") || t.name.StartsWith("suj_ecm")) { ecm = true; break; }
                    if (ecm) { cutaway.Add(r); continue; }
                    var b = r.bounds;
                    float dx = Mathf.Max(0f, Mathf.Max(b.min.x - surgeonStand.x, surgeonStand.x - b.max.x));
                    float dz = Mathf.Max(0f, Mathf.Max(b.min.z - surgeonStand.z, surgeonStand.z - b.max.z));
                    if (dx * dx + dz * dz < 0.3f * 0.3f && b.min.y < floorY + 2.1f) cutaway.Add(r);
                }
            }

            hasAnchor = true;
        }

        static Transform FindDeep(Transform root, string name)
        {
            if (root.name == name) return root;
            foreach (Transform c in root)
            {
                var r = FindDeep(c, name);
                if (r != null) return r;
            }

            return null;
        }

        static bool Encapsulate(Renderer[] renderers, out Bounds bounds)
        {
            bounds = default;
            bool any = false;
            foreach (var r in renderers)
            {
                if (r == null || r.gameObject.layer == VRLayer || r is ParticleSystemRenderer || r is LineRenderer || r is TrailRenderer) continue;
                if (!any) { bounds = r.bounds; any = true; }
                else bounds.Encapsulate(r.bounds);
            }

            return any;
        }

        static Camera FindCamera(string name)
        {
            foreach (var c in FindObjectsByType<Camera>()) if (c.name == name) return c;
            return null;
        }

        RenderTexture NewRT(string name)
        {
            var rt = new RenderTexture(eyeResolution.x, eyeResolution.y, 24, RenderTextureFormat.ARGB32) { name = name, antiAliasing = 2 };
            rt.Create();
            return rt;
        }

        static void Route(Camera cam, RenderTexture rt)
        {
            if (cam == null) return;
            cam.targetTexture = rt;
            cam.stereoTargetEye = StereoTargetEyeMask.None;
            cam.enabled = true;
        }

        // ------------------------------------------------------------------ head tracking

        void OnEnable() => Application.onBeforeRender += UpdateHead;
        void OnDisable() => Application.onBeforeRender -= UpdateHead;

        void Update()
        {
            UpdateHead();
            if (View == ViewMode.Console && Head != null)
            {
                // Head sensor: within 22 cm of where the head was when it went into the viewer, looking at it.
                Vector3 eye = Head.transform.position;
                float away = Vector3.Angle(Head.transform.forward, Viewer.position - eye);
                bool inside = (eye - consoleEye).magnitude < 0.22f && away < 32f;
                HeadInViewer = inside;
                viewerMat.SetFloat("_Brightness", inside ? 1f : 0.3f);
            }
            else viewerMat.SetFloat("_Brightness", 1f);
        }

        void UpdateHead()
        {
            if (Head == null) return;
            InputTracking.GetNodeStates(nodes);
            foreach (var n in nodes)
            {
                if (n.nodeType != XRNode.CenterEye) continue;
                if (n.TryGetPosition(out var p)) Head.transform.localPosition = p;
                if (n.TryGetRotation(out var r)) Head.transform.localRotation = r;
            }
        }
    }
}
