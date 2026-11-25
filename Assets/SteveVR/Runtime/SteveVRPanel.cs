// The console menu and the status strip, in VR only (STEVE has no keyboard on Quest).
//  * Menu: opens with Pause (Y / Menu button / palm-up sign) and closes with Resume. It appears in front of the
//    trainee at chest height, follows if they turn away, and is drawn on top of everything (robot links can never
//    hide it). Buttons are clicked with a ray from either hand (trigger, or pinch with hand tracking / gloves) or by
//    poking them; hovering highlights and ticks the controller. While a hand's ray is on the menu, that hand's
//    instrument holds still.
//  * Controls page: every controller button next to the hand sign that does the same (for gloves and hands).
//  * Status strip: under the endoscope screen: task, time, targets, errors, the arm state (engaged / clutch / paused /
//    head out / grip match), the motion scale, and short messages.
//  * Errors (SteveSessionMetrics.ErrorRaised) show at once: a red message on the strip, a buzz on that hand and a tone
//    (SteveVRAudio), so the trainee links the mistake to the moment it happened.
//  * Scorecard: beside the menu while paused (the run so far), and as the debrief when the task ends: the score, each
//    line that cost points, and the error log with times. In a session it shows for the few seconds before the hand-back
//    to OramaVR; in free practice a finished task pauses with the scorecard and Restart.

using System.Collections.Generic;
using OramaVR.SteveLink;
using SteveRokoko;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace SteveVR
{
    [DefaultExecutionOrder(-180)] // after SteveVRInput, before SteveVRHands reads uiHover
    public sealed class SteveVRPanel : MonoBehaviour
    {
        const float PxToM = 0.0009f;

        sealed class Button
        {
            public RectTransform rect;
            public Image image;
            public Text label;
            public System.Func<string> text;
            public System.Action action;
            public System.Func<bool> visible;
            public Color baseColor;
            public readonly bool[] hovered = new bool[2];
            public readonly bool[] poking = new bool[2];
        }

        readonly List<Button> buttons = new List<Button>();
        Canvas menu, strip, card;
        Text cardTitle, cardBody;
        string errorMsg = "";
        float errorUntil;
        SteveSessionMetrics completedShown;
        RectTransform menuRect, legend;
        Text status, gloveLink, stripLeft, stripRight, stripFlash;
        Font font;
        Material onTop;
        bool showLegend;
        readonly LineRenderer[] rays = new LineRenderer[2];
        readonly Transform[] cursors = new Transform[2];
        readonly bool[] prevSelect = new bool[2];
        bool wasOpen;
        string announcedScene;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Bootstrap()
        {
            UnityEngine.SceneManagement.SceneManager.sceneLoaded += (s, m) => Create();
            Create();
        }

        static void Create()
        {
            if (SteveVRRig.Instance == null || FindAnyObjectByType<SteveVRPanel>() != null) return;
            var go = new GameObject("[SteveVRPanel]");
            DontDestroyOnLoad(go);
            go.AddComponent<SteveVRPanel>();
        }

        void Start()
        {
            font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            // Drawn on top of the scene: the UI's own shader with depth testing off.
            onTop = new Material(Shader.Find("UI/Default"));
            onTop.SetInt("unity_GUIZTestMode", (int)CompareFunction.Always);
            onTop.renderQueue = 4000;
            BuildMenu();
            BuildStrip();
            for (int i = 0; i < 2; i++)
            {
                rays[i] = NewRay(i);
                cursors[i] = NewCursor();
            }

            menu.gameObject.SetActive(false);
            BuildCard();
            SteveSessionMetrics.ErrorRaised += OnError;
        }

        void OnDestroy() => SteveSessionMetrics.ErrorRaised -= OnError;

        void OnError(string what, int hand)
        {
            errorMsg = what;
            errorUntil = Time.unscaledTime + 3f;
            if (hand <= 0) SteveVRInput.Pulse(0, 0.8f, 0.12f);
            if (hand != 0) SteveVRInput.Pulse(1, 0.8f, 0.12f);
        }

        // ------------------------------------------------------------------ building

        void BuildMenu()
        {
            var go = new GameObject("ConsoleMenu", typeof(RectTransform));
            go.transform.SetParent(transform, false);
            menu = go.AddComponent<Canvas>();
            menu.renderMode = RenderMode.WorldSpace;
            menu.sortingOrder = 100;
            menuRect = (RectTransform)go.transform;
            menuRect.sizeDelta = new Vector2(440f, 720f);
            go.transform.localScale = Vector3.one * PxToM;
            go.AddComponent<CanvasScaler>().dynamicPixelsPerUnit = 4f;

            var bg = NewImage("Background", go.transform, new Color(0.05f, 0.06f, 0.075f, 0.94f));
            Stretch(bg.rectTransform);
            var title = NewText("Title", go.transform, "Robotic console  ·  PAUSED", 28, FontStyle.Bold);
            Place(title.rectTransform, 0f, 290f, 420f, 40f);
            status = NewText("Status", go.transform, "", 19, FontStyle.Normal);
            status.alignment = TextAnchor.UpperLeft;
            status.horizontalOverflow = HorizontalWrapMode.Wrap;
            Place(status.rectTransform, 0f, 230f, 400f, 72f);
            // Gloves: where Rokoko Studio must stream to, and what arrives (under the last button).
            gloveLink = NewText("GloveLink", go.transform, "", 15, FontStyle.Normal);
            gloveLink.horizontalOverflow = HorizontalWrapMode.Wrap;
            Place(gloveLink.rectTransform, 0f, -339f, 420f, 38f);

            var green = new Color(0.16f, 0.5f, 0.3f);
            var blue = new Color(0.15f, 0.33f, 0.55f);
            var grey = new Color(0.2f, 0.23f, 0.28f);
            AddButton(() => "Resume", 0f, 160f, 400f, 58f, () => SteveVRHands.SetPaused(false), green);
            float c0 = -102f, c1 = 102f, w = 196f, h = 48f;
            AddButton(() => "View: " + Short(SteveVRRig.View), c0, 96f, w, h, () => { SteveVRRig.Instance.NextView(); }, blue);
            AddButton(() => "Scale: " + SteveVRRig.ScaleLabel(SteveVRRig.Scale) + (SteveVRRig.Scale == ScalePreset.Auto ? " " + ScaleShort(SteveVRRig.Instance.MotionScale) : ""), c1, 96f, w, h, () => SteveVRRig.Instance.SetScale((ScalePreset)(((int)SteveVRRig.Scale + 1) % 4)), blue);
            AddButton(() => "Screen: " + (SteveVRRig.ScreenSize == 0 ? "Off" : SteveVRRig.ScreenSize == 1 ? "Normal" : "Large"), c0, 42f, w, h, () => SteveVRRig.Instance.SetScreenSize((SteveVRRig.ScreenSize + 1) % 3), blue);
            AddButton(() => "Table: " + (SteveVRRig.AutoHeight ? "My height" : "Real height"), c1, 42f, w, h, () => SteveVRRig.Instance.SetAutoHeight(!SteveVRRig.AutoHeight), blue);
            AddButton(() => "Input: " + SteveInputMode.Label(SteveInputMode.Current), c0, -12f, w, h, () => SteveInputMode.Next(), blue);
            AddButton(() => "Recenter", c1, -12f, w, h, () => SteveVRRig.Instance.Recenter(), grey);
            AddButton(() => "Home tools", c0, -66f, w, h, () => Teleop()?.HomeArms(), grey);
            AddButton(() => showLegend ? "Hide controls" : "Controls / signs", c1, -66f, w, h, () => showLegend = !showLegend, grey);
            AddButton(() => "Patient: " + SteveVRPatient.Label(SteveVRPatient.Mode), c0, -120f, w, h, () =>
            {
                SteveVRPatient.SetMode(SteveVRPatient.Mode == PatientMode.Closed ? PatientMode.Open : PatientMode.Closed);
                SteveVRRig.Instance.BuildTheatre();
            }, blue);
            AddButton(() => "Swap arms", c1, -120f, w, h, () => Teleop()?.SwapArms(), grey);
            System.Func<bool> gloves = () => SteveInputMode.Current == InputMode.Gloves;
            AddButton(() => calibrating ? "Hold still..." : "Open hand + direction", c0, -174f, w, h, () => { if (!calibrating) StartCoroutine(CalibrateOpenCountdown()); }, grey, gloves);
            AddButton(() => "Calibrate pinch", c1, -174f, w, h, () => Teleop()?.CalibratePinch(), grey, gloves);
            // STEVE's virtual fixtures ("VF ACTIVE"): the task's path shown, with the line from the needle to it.
            AddButton(() => "Guidance: " + (SteveVRTasks.Guidance ? "On (path shown)" : "Off"), 0f, -228f, 400f, h, () => SteveVRTasks.Guidance = !SteveVRTasks.Guidance, blue);
            // In an OramaVR session: end it and go back to the report. Practising on its own: start the task again.
            AddButton(() => InSession ? "Finish and return to report" : "Restart task", 0f, -296f, 400f, 48f, () =>
            {
                if (InSession) SteveSession.Instance.Finish();
                else
                {
                    SteveVRHands.SetPaused(false);
                    UnityEngine.SceneManagement.SceneManager.LoadScene(UnityEngine.SceneManagement.SceneManager.GetActiveScene().name);
                }
            }, new Color(0.6f, 0.2f, 0.18f), () => SteveSession.Instance == null || !SteveSession.Instance.Returned);

            // Controls page beside the menu.
            var lg = NewImage("Controls", go.transform, new Color(0.05f, 0.06f, 0.075f, 0.94f));
            legend = lg.rectTransform;
            legend.anchorMin = legend.anchorMax = new Vector2(1f, 0.5f);
            legend.pivot = new Vector2(0f, 0.5f);
            legend.sizeDelta = new Vector2(660f, 640f);
            legend.anchoredPosition = new Vector2(12f, 0f);
            float y = 285f;
            for (int r = 0; r < Legend.GetLength(0); r++)
            {
                bool head = r == 0;
                for (int c = 0; c < 3; c++)
                {
                    var cell = NewText("Cell", legend, Legend[r, c], head ? 18 : 17, head || c == 0 ? FontStyle.Bold : FontStyle.Normal);
                    cell.alignment = TextAnchor.UpperLeft;
                    cell.horizontalOverflow = HorizontalWrapMode.Wrap;
                    cell.color = head ? new Color(0.6f, 0.85f, 1f) : Color.white;
                    float x = c == 0 ? -320f : c == 1 ? -120f : 60f, cw = c == 0 ? 190f : c == 1 ? 170f : 260f;
                    var rt = cell.rectTransform;
                    rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
                    rt.pivot = new Vector2(0f, 1f);
                    rt.sizeDelta = new Vector2(cw, 60f);
                    rt.anchoredPosition = new Vector2(x + 5f, y);
                }

                y -= head ? 40f : 62f;
            }

            var note = NewText("Note", legend, LegendNote, 16, FontStyle.Italic);
            note.alignment = TextAnchor.UpperLeft;
            note.horizontalOverflow = HorizontalWrapMode.Wrap;
            note.color = new Color(0.8f, 0.85f, 0.9f);
            Place(note.rectTransform, 0f, y - 40f, 620f, 90f);
            ApplyOnTop(go.transform);
        }

        static readonly string[,] Legend =
        {
            { "Action", "Controller", "Hand sign (hands / gloves)" },
            { "Grasp (jaw)", "Trigger", "Pinch thumb + index" },
            { "Turn the jaw (drive a needle: point the controller like the tool, twist)", "Turn the controller", "Turn your hand" },
            { "Clutch (hold): move hands, tools stay", "Grip", "Pinch thumb + middle" },
            { "Pause + this menu (toggle)", "Y  or  Menu", "Flat hand, palm up, hold 0.6 s" },
            { "Next view", "X", "\"V\": index + middle up, hold 0.6 s" },
            { "Move the endoscope", "Hold A, move both hands", "Both fists, move both hands" },
            { "Click a button", "Ray + trigger, or poke", "Ray + pinch, or poke" },
        };

        const string LegendNote =
            "After a clutch or a pause the jaw waits until your grip matches it, so a held needle is never dropped. " +
            "Taking the headset off pauses. A buzz means the instrument is at the edge of its reach.";

        void BuildCard()
        {
            var go = new GameObject("Scorecard", typeof(RectTransform));
            go.transform.SetParent(transform, false);
            card = go.AddComponent<Canvas>();
            card.renderMode = RenderMode.WorldSpace;
            card.sortingOrder = 90;
            ((RectTransform)go.transform).sizeDelta = new Vector2(520f, 640f);
            go.transform.localScale = Vector3.one * PxToM;
            go.AddComponent<CanvasScaler>().dynamicPixelsPerUnit = 4f;
            var bg = NewImage("Background", go.transform, new Color(0.05f, 0.06f, 0.075f, 1f));
            Stretch(bg.rectTransform);
            cardTitle = NewText("Title", go.transform, "", 28, FontStyle.Bold);
            Place(cardTitle.rectTransform, 0f, 255f, 490f, 110f);
            cardBody = NewText("Body", go.transform, "", 18, FontStyle.Normal);
            cardBody.alignment = TextAnchor.UpperLeft;
            cardBody.horizontalOverflow = HorizontalWrapMode.Wrap;
            cardBody.verticalOverflow = VerticalWrapMode.Truncate;
            Place(cardBody.rectTransform, 0f, -55f, 480f, 500f);
            ApplyOnTop(go.transform);
            // Drawn after the status strip (it can sit in front of the screen and strip during the debrief).
            var cardTop = new Material(onTop) { renderQueue = onTop.renderQueue + 10 };
            foreach (var g in go.GetComponentsInChildren<Graphic>(true)) g.material = cardTop;
            go.SetActive(false);
        }

        void BuildStrip()
        {
            var go = new GameObject("StatusStrip", typeof(RectTransform));
            go.transform.SetParent(transform, false);
            strip = go.AddComponent<Canvas>();
            strip.renderMode = RenderMode.WorldSpace;
            strip.sortingOrder = 50;
            ((RectTransform)go.transform).sizeDelta = new Vector2(900f, 70f);
            go.transform.localScale = Vector3.one * PxToM;
            go.AddComponent<CanvasScaler>().dynamicPixelsPerUnit = 4f;
            var bg = NewImage("Background", go.transform, new Color(0.04f, 0.045f, 0.055f, 0.9f));
            Stretch(bg.rectTransform);
            stripLeft = NewText("Left", go.transform, "", 20, FontStyle.Normal);
            stripLeft.alignment = TextAnchor.MiddleLeft;
            Place(stripLeft.rectTransform, -215f, 0f, 450f, 64f);
            stripRight = NewText("Right", go.transform, "", 20, FontStyle.Bold);
            stripRight.alignment = TextAnchor.MiddleRight;
            Place(stripRight.rectTransform, 215f, 0f, 450f, 64f);
            stripFlash = NewText("Flash", go.transform, "", 22, FontStyle.Bold);
            stripFlash.color = new Color(1f, 0.85f, 0.4f);
            Place(stripFlash.rectTransform, 0f, 62f, 900f, 40f);
        }

        // ------------------------------------------------------------------ frame

        void Update()
        {
            var rig = SteveVRRig.Instance;
            var input = SteveVRInput.Instance;
            var hands = SteveVRHands.Instance;
            if (menu == null || rig == null || input == null || hands == null) return;
            bool open = SteveVRHands.Paused;
            if (open != wasOpen)
            {
                menu.gameObject.SetActive(open);
                if (open) PlaceMenu(true);
                wasOpen = open;
            }

            if (open) PlaceMenu(false);
            legend.gameObject.SetActive(showLegend);
            foreach (var b in buttons)
            {
                bool vis = b.visible == null || b.visible();
                b.rect.gameObject.SetActive(vis);
                b.label.text = b.text();
            }

            UpdateStatus();
            string scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;
            if (scene != announcedScene)
            {
                announcedScene = scene;
                hands.Say(TaskTitle(scene) + ": " + TaskGoal(scene), 9f);
                errorUntil = 0f;
            }

            // Free practice in VR is measured too (a session's metrics are made by SteveSession).
            var session = SteveSession.Instance;
            bool inRequest = session != null && session.Request != null;
            if (!inRequest && SteveSessionMetrics.Current == null && Teleop() != null) SteveSessionMetrics.CreateFor(scene);
            var metrics = SteveSessionMetrics.Current;
            if (!inRequest && metrics != null && metrics.Complete && completedShown != metrics)
            {
                completedShown = metrics;
                hands.Say("Task complete: score " + Mathf.RoundToInt(metrics.Score(true)), 6f);
                if (!SteveVRHands.Paused) SteveVRHands.SetPaused(true); // the scorecard and Restart, arms at rest
            }

            UpdateCard(SteveVRHands.Paused, metrics);
            for (int i = 0; i < 2; i++) Point(i, open, rig, input, hands);
            UpdateStrip(rig);
        }

        void UpdateCard(bool menuOpen, SteveSessionMetrics m)
        {
            var session = SteveSession.Instance;
            bool returning = session != null && session.Returned && session.LastResult != null;
            bool show = returning || (menuOpen && m != null && m.Started);
            if (card.gameObject.activeSelf != show)
            {
                card.gameObject.SetActive(show);
                if (show && !menuOpen) PlaceCard(true);
                if (menuOpen) PlaceMenu(true); // the menu moves aside to make room (or back)
            }

            if (!show) return;
            if (menuOpen)
            {
                // Left of the menu (the controls page opens on its right).
                float half = (menuRect.sizeDelta.x * 0.5f + 12f + 260f) * PxToM;
                // Left of the menu, turned toward the trainee's face so it reads square-on.
                Vector3 pos = menu.transform.position - menu.transform.right * half + menu.transform.forward * 0.06f;
                Vector3 head = SteveVRRig.Instance.Head.transform.position;
                card.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(Vector3.ProjectOnPlane(pos - head, Vector3.up), Vector3.up));
            }
            else PlaceCard(false);

            string title;
            List<(string label, float points)> lines;
            float score;
            if (returning)
            {
                var r = session.LastResult;
                title = r.status == "completed" ? "Task complete" : r.status == "timeout" ? "Time is up" : "Task ended";
                lines = new List<(string label, float points)>();
                foreach (var kv in r.BreakdownLines()) lines.Add((kv.Key, kv.Value));
                score = r.score;
            }
            else
            {
                bool done = m.Complete;
                title = done ? "Task complete" : "Your run so far";
                lines = m.Breakdown(done);
                score = m.Score(done);
            }

            cardTitle.text = title + "\n<size=44><color=" + ScoreColour(score) + ">" + Mathf.RoundToInt(score) + "</color></size><size=20> / 100</size>";
            var sb = new System.Text.StringBuilder();
            foreach (var (label, pts) in lines)
                sb.Append(pts >= 0f ? "<color=#7CFC9A>+" : "<color=#FF8A7A>").Append(pts.ToString("0")).Append("</color>   ").Append(label).Append('\n');
            if (m != null)
            {
                sb.Append("\n<color=#9AD0FF>Time</color> ").Append(Clock(m.Elapsed))
                  .Append("   <color=#9AD0FF>travel</color> ").Append(((m.PathLeft + m.PathRight) * 100f).ToString("0")).Append(" cm")
                  .Append("   <color=#9AD0FF>clutches</color> ").Append(m.Clutches).Append('\n');
                if (m.MaxPush > 0.001f) sb.Append("<color=#9AD0FF>Deepest into equipment</color> ").Append((m.MaxPush * 1000f).ToString("0")).Append(" mm\n");
                sb.Append("\n<b>Errors (").Append(m.Log.Count).Append(")</b>\n");
                if (m.Log.Count == 0) sb.Append("<color=#7CFC9A>None: clean run.</color>\n");
                int from = Mathf.Max(0, m.Log.Count - 8);
                if (from > 0) sb.Append("... ").Append(from).Append(" earlier\n");
                for (int k = from; k < m.Log.Count; k++) sb.Append(Clock(m.Log[k].at)).Append("   ").Append(m.Log[k].what).Append('\n');
            }

            if (returning) sb.Append("\n<color=#FFC857>Opening your report in OramaVR Medical in ").Append(Mathf.CeilToInt(Mathf.Max(0f, session.ReturnAt - Time.unscaledTime))).Append(" s...</color>");
            else if (m.Complete) sb.Append("\n<color=#FFC857>Restart to try again, or Resume to keep practising.</color>");
            cardBody.text = sb.ToString();
        }

        static string ScoreColour(float s) => s >= 80f ? "#7CFC9A" : s >= 50f ? "#FFC857" : "#FF8A7A";

        void PlaceCard(bool force)
        {
            var head = SteveVRRig.Instance.Head.transform;
            Vector3 fwd = Vector3.ProjectOnPlane(head.forward, Vector3.up);
            if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.ProjectOnPlane(head.up, Vector3.up);
            fwd.Normalize();
            Vector3 to = card.transform.position - head.position;
            bool lost = Vector3.Angle(fwd, Vector3.ProjectOnPlane(to, Vector3.up)) > 45f || to.magnitude > 1.2f;
            if (!force && !lost) return;
            Vector3 pos = head.position + fwd * 0.6f - Vector3.up * 0.1f;
            card.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(pos - head.position, Vector3.up));
        }

        void PlaceMenu(bool force)
        {
            var head = SteveVRRig.Instance.Head.transform;
            Vector3 fwd = Vector3.ProjectOnPlane(head.forward, Vector3.up);
            if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.ProjectOnPlane(head.up, Vector3.up);
            fwd.Normalize();
            Vector3 toMenu = menu.transform.position - head.position;
            bool lost = Vector3.Angle(fwd, Vector3.ProjectOnPlane(toMenu, Vector3.up)) > 55f || toMenu.magnitude > 0.95f;
            if (!force && !lost) return;
            // Within easy reach: 45 cm ahead, 25 cm below the eyes, turned toward the face. With the scorecard up, the
            // menu sits right of centre and the card left of it, so the pair is centred in view.
            Vector3 right = Vector3.Cross(Vector3.up, fwd);
            Vector3 pos = head.position + fwd * 0.45f - Vector3.up * 0.25f + (card != null && card.gameObject.activeSelf ? right * 0.23f : Vector3.zero);
            menu.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(pos - head.position, Vector3.up));
        }

        /// <summary>One hand's ray and poke against the menu: hover, click, and holding that hand's instrument.</summary>
        void Point(int i, bool open, SteveVRRig rig, SteveVRInput input, SteveVRHands hands)
        {
            var hs = input.hands[i];
            hands.uiHover[i] = false;
            bool select = hs.select;
            bool clicked = select && !prevSelect[i];
            prevSelect[i] = select;
            bool active = open && hs.tracked && hs.positionValid;
            rays[i].enabled = active && hs.aimValid;
            cursors[i].gameObject.SetActive(false);
            foreach (var b in buttons) if (!active) b.hovered[i] = b.poking[i] = false;
            if (!active) return;

            Vector3 origin = rig.transform.TransformPoint(hs.aim.position);
            Vector3 dir = rig.transform.TransformDirection(hs.aim.rotation * Vector3.forward);
            var plane = new Plane(-menu.transform.forward, menu.transform.position);
            Vector3 end = origin + dir * 1.2f;
            bool onMenu = false;
            if (hs.aimValid && plane.Raycast(new Ray(origin, dir), out float dist) && dist < 2f)
            {
                Vector3 hit = origin + dir * dist;
                Vector2 local = menuRect.InverseTransformPoint(hit);
                Rect r = menuRect.rect;
                if (showLegend) r.xMax += legend.sizeDelta.x + 12f;
                if (r.Contains(local))
                {
                    onMenu = true;
                    end = hit;
                    cursors[i].gameObject.SetActive(true);
                    cursors[i].position = hit - menu.transform.forward * 0.002f;
                }

                foreach (var b in buttons)
                {
                    if (!b.rect.gameObject.activeInHierarchy) { b.hovered[i] = false; continue; }
                    Vector2 lp = b.rect.InverseTransformPoint(hit);
                    bool over = onMenu && b.rect.rect.Contains(lp);
                    if (over && !b.hovered[i]) SteveVRInput.Pulse(i, 0.12f, 0.015f); // hover tick
                    b.hovered[i] = over;
                    if (over && clicked) Click(b, i);
                }
            }
            else foreach (var b in buttons) b.hovered[i] = false;

            // Poke: the fingertip / controller tip through a button, once per touch.
            Vector3 tip = rig.transform.TransformPoint(hs.pokeTip);
            float depth = plane.GetDistanceToPoint(tip);
            foreach (var b in buttons)
            {
                if (!b.rect.gameObject.activeInHierarchy) continue;
                Vector2 lp = b.rect.InverseTransformPoint(tip);
                bool touching = Mathf.Abs(depth) < 0.02f && b.rect.rect.Contains(lp);
                if (touching && !b.poking[i]) Click(b, i);
                b.poking[i] = touching;
                if (touching) onMenu = true;
            }

            hands.uiHover[i] = onMenu;
            rays[i].SetPosition(0, origin);
            rays[i].SetPosition(1, end);
            rays[i].startColor = rays[i].endColor = onMenu ? new Color(0.5f, 0.9f, 1f, 0.9f) : new Color(1f, 1f, 1f, 0.35f);
        }

        bool calibrating;

        /// <summary>
        /// Gloves: the open-hand calibration also sets which way the glove / Coil Pro space faces (from where the fingers
        /// point), so it needs the hands held open and pointing ahead, not pointing at this menu: a countdown first.
        /// </summary>
        System.Collections.IEnumerator CalibrateOpenCountdown()
        {
            calibrating = true;
            var hands = SteveVRHands.Instance;
            for (int k = 3; k > 0; k--)
            {
                hands?.Say("Hands open and flat, fingers pointing straight ahead at the screen: " + k, 1.1f);
                for (int i = 0; i < 2; i++) SteveVRInput.Pulse(i, 0.2f, 0.03f);
                yield return new WaitForSecondsRealtime(1f);
            }

            Teleop()?.CalibrateOpen();
            for (int i = 0; i < 2; i++) SteveVRInput.Pulse(i, 0.6f, 0.08f);
            hands?.Say("Calibrated: open hand and the gloves' direction", 3f);
            calibrating = false;
        }

        void Click(Button b, int hand)
        {
            b.action?.Invoke();
            SteveVRInput.Pulse(hand, 0.45f, 0.03f);
        }

        void LateUpdate()
        {
            foreach (var b in buttons)
            {
                bool hot = b.hovered[0] || b.hovered[1] || b.poking[0] || b.poking[1];
                b.image.color = Color.Lerp(b.image.color, hot ? Color.Lerp(b.baseColor, Color.white, 0.45f) : b.baseColor, 0.35f);
            }
        }

        // ------------------------------------------------------------------ status

        void UpdateStatus()
        {
            var session = SteveSession.Instance;
            string s = "";
            if (session != null && session.Request != null)
            {
                s += TaskTitle(session.Request.task);
                var m = session.Metrics;
                if (m != null)
                {
                    s += "   " + Clock(m.Elapsed) + " / " + Clock(Mathf.Max(0f, session.Request.limitSeconds));
                    if (m.TargetsTotal > 0) s += "   targets " + m.TargetsReached + " / " + m.TargetsTotal;
                }
            }
            else s += TaskTitle(UnityEngine.SceneManagement.SceneManager.GetActiveScene().name) + "   (free practice)";

            s += "\n<color=#9AD0FF>Goal:</color> " + TaskGoal(UnityEngine.SceneManagement.SceneManager.GetActiveScene().name);
            status.text = s;
            bool gloves = SteveInputMode.Current == InputMode.Gloves;
            gloveLink.gameObject.SetActive(gloves);
            if (gloves)
            {
                var rx = Teleop()?.receiver;
                bool ok = rx != null && rx.HasStream && (rx.Get(SteveRokoko.Hand.Left).valid || rx.Get(SteveRokoko.Hand.Right).valid);
                gloveLink.text = SteveVRHands.GloveLinkText(rx);
                gloveLink.color = ok ? new Color(0.56f, 0.89f, 0.63f) : new Color(1f, 0.69f, 0.44f);
            }
        }

        void UpdateStrip(SteveVRRig rig)
        {
            // Under the endoscope screen; if the screen is hidden, low in front of the trainee.
            Transform v = rig.Viewer;
            Vector3 pos;
            Quaternion rot;
            if (v.gameObject.activeInHierarchy)
            {
                pos = v.position - v.up * (v.localScale.y * 0.5f + 0.05f);
                rot = v.rotation;
            }
            else
            {
                var head = rig.Head.transform;
                Vector3 fwd = Vector3.ProjectOnPlane(head.forward, Vector3.up).normalized;
                pos = head.position + fwd * 1.0f + Vector3.up * 0.15f;
                rot = Quaternion.LookRotation(pos - head.position, Vector3.up);
            }

            strip.transform.SetPositionAndRotation(pos, rot);
            float scale = Mathf.Max(0.6f, v.localScale.x / 0.81f) * PxToM; // as wide as the screen
            strip.transform.localScale = Vector3.one * scale;

            var session = SteveSession.Instance;
            var teleop = Teleop();
            string left = TaskTitle(session != null && session.Request != null ? session.Request.task : UnityEngine.SceneManagement.SceneManager.GetActiveScene().name);
            var m = SteveSessionMetrics.Current;
            if (m != null)
            {
                left += "   " + Clock(m.Elapsed);
                if (m.TargetsTotal > 0) left += "   " + m.TargetsReached + "/" + m.TargetsTotal;
                if (m.Log.Count > 0) left += "   <color=#FF8A7A>errors " + m.Log.Count + "</color>";
            }

            stripLeft.text = left;
            string state;
            if (SteveVRHands.Paused) state = "<color=#FFC857>PAUSED</color>";
            else if (SteveVRRig.View == ViewMode.Console && !rig.HeadInViewer) state = "<color=#FF8A7A>HEAD OUT · arms locked</color>";
            else if (SteveVRInput.Instance != null && SteveVRInput.Instance.CameraHeld) state = "<color=#9AD0FF>CAMERA</color>";
            else if (teleop != null && teleop.Clutched) state = "<color=#FFC857>CLUTCH</color>";
            else if (teleop != null && (!teleop.LeftHand.gripMatched || !teleop.RightHand.gripMatched)) state = "<color=#9AD0FF>match your grip</color>";
            else state = "<color=#7CFC9A>ENGAGED</color>";
            stripRight.text = state + "   scale " + ScaleShort(rig.MotionScale) + "   menu: Y / palm up";
            var hands = SteveVRHands.Instance;
            if (session != null && session.Returned) stripFlash.text = "Task finished: opening your report in OramaVR Medical...";
            else if (Time.unscaledTime < errorUntil) stripFlash.text = "<color=#FF6B5B>! " + errorMsg + "</color>";
            else stripFlash.text = hands != null && Time.unscaledTime < hands.FlashUntil ? hands.Flash : "";
        }

        static string ScaleShort(float s) => s > 0.9f ? "1:1" : s > 0.45f ? "1:2" : "1:3";

        static string Short(ViewMode v) => v == ViewMode.Surgeon ? "Surgeon" : v == ViewMode.Console ? "Console" : "Overview";

        /// <summary>What to do in each task, in one line (shown when it starts and in the menu).</summary>
        public static string TaskGoal(string task)
        {
            switch (task)
            {
                case "Training1_LR": return "Guide the ring along the wire from one post to the other, handing it between the arms.";
                case "Training3": return "Pick up the object and place it on the glowing target, keeping it in view.";
                case "Suturing": return "Drive the needle in at one marker and out at the other, then pull it through.";
                case "Thymectomy": return "Grasp the thymus at each marked point (6), without touching the vessels.";
                case "Nephrectomy": return "Approach the kidney hilum and grasp at the marked point.";
                case "LiverResection": return "Grasp the liver at each marked point along the resection line (4).";
                default: return "Bring the instruments into view, then complete the task's targets.";
            }
        }

        static string TaskTitle(string task)
        {
            switch (task)
            {
                case "Training1": return "Trajectory following";
                case "Training1_LR": return "Two-arm control";
                case "Training2": return "Wrist dexterity";
                case "Training3": return "Peg transfer";
                case "Training4": return "Visual abstraction";
                case "Suturing": return "Robotic suturing";
                case "Thymectomy": return "Robotic thymectomy";
                case "Nephrectomy": return "Robotic nephrectomy";
                case "LiverResection": return "Robotic liver resection";
                default: return task;
            }
        }

        static string Clock(float s) => Mathf.FloorToInt(s / 60f).ToString("00") + ":" + Mathf.FloorToInt(s % 60f).ToString("00");

        static SteveRokokoTeleop Teleop() => FindAnyObjectByType<SteveRokokoTeleop>();

        static bool InSession => SteveSession.Instance != null && SteveSession.Instance.Request != null && !SteveSession.Instance.Returned;

        // ------------------------------------------------------------------ UI helpers

        void AddButton(System.Func<string> text, float x, float y, float w, float h, System.Action action, Color color, System.Func<bool> visible = null)
        {
            var img = NewImage("Button", menu.transform, color);
            Place(img.rectTransform, x, y, w, h);
            var t = NewText("Label", img.transform, text(), 20, FontStyle.Bold);
            Stretch(t.rectTransform);
            buttons.Add(new Button { rect = img.rectTransform, image = img, label = t, text = text, action = action, baseColor = color, visible = visible });
        }

        void ApplyOnTop(Transform root)
        {
            foreach (var g in root.GetComponentsInChildren<Graphic>(true)) g.material = onTop;
            SetLayer(root, SteveVRRig.VRLayer);
        }

        Image NewImage(string name, Transform parent, Color c)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            go.layer = SteveVRRig.VRLayer;
            var img = go.GetComponent<Image>();
            img.color = c;
            if (onTop != null) img.material = onTop;
            return img;
        }

        Text NewText(string name, Transform parent, string text, int size, FontStyle style)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Text));
            go.transform.SetParent(parent, false);
            go.layer = SteveVRRig.VRLayer;
            var t = go.GetComponent<Text>();
            t.font = font;
            t.text = text;
            t.fontSize = size;
            t.fontStyle = style;
            t.alignment = TextAnchor.MiddleCenter;
            t.color = Color.white;
            t.supportRichText = true;
            t.horizontalOverflow = HorizontalWrapMode.Overflow;
            if (onTop != null) t.material = onTop;
            return t;
        }

        LineRenderer NewRay(int i)
        {
            var go = new GameObject(i == 0 ? "LeftRay" : "RightRay");
            go.transform.SetParent(transform, false);
            go.layer = SteveVRRig.VRLayer;
            var lr = go.AddComponent<LineRenderer>();
            lr.positionCount = 2;
            lr.useWorldSpace = true;
            lr.startWidth = 0.004f;
            lr.endWidth = 0.002f;
            lr.material = new Material(Shader.Find("Sprites/Default"));
            lr.shadowCastingMode = ShadowCastingMode.Off;
            lr.receiveShadows = false;
            lr.enabled = false;
            return lr;
        }

        Transform NewCursor()
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            Destroy(go.GetComponent<Collider>());
            go.name = "RayCursor";
            go.layer = SteveVRRig.VRLayer;
            go.transform.SetParent(transform, false);
            go.transform.localScale = Vector3.one * 0.012f;
            var m = new Material(Resources.Load<Shader>("SteveVRUnlit"));
            m.SetColor("_Color", new Color(0.6f, 0.95f, 1f));
            go.GetComponent<MeshRenderer>().sharedMaterial = m;
            go.SetActive(false);
            return go.transform;
        }

        static void Place(RectTransform r, float x, float y, float w, float h)
        {
            r.anchorMin = r.anchorMax = new Vector2(0.5f, 0.5f);
            r.sizeDelta = new Vector2(w, h);
            r.anchoredPosition = new Vector2(x, y);
        }

        static void Stretch(RectTransform r)
        {
            r.anchorMin = Vector2.zero;
            r.anchorMax = Vector2.one;
            r.offsetMin = r.offsetMax = Vector2.zero;
        }

        static void SetLayer(Transform t, int layer)
        {
            t.gameObject.layer = layer;
            foreach (Transform c in t) SetLayer(c, layer);
        }
    }
}
