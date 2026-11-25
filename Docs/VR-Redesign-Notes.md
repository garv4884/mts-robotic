# STEVE VR redesign: working notes

Running log of what was learned and decided while making STEVE's Quest experience feel like robotic surgery.
Renders are in `Docs/vr-phase1/` (edit-mode renders of the room-view rig rebuilt with temporary objects; the
scenes were reloaded afterwards and their files were not modified).

## Phase 1: study (2026-11-20)

### How the VR layer works today

| Piece | What it does | Problem found |
|---|---|---|
| `SteveVRRig` | XR head camera; endoscope cameras render to two 1280x960 RTs (MSAA 2); Room view (default) / Console view | see layout and endoscope below |
| `SteveVRRig.FindAnchor` | worksite = endoscope ray hit; stand = nearest point on the robot's side whose 0.4 m body column clears every robot/table renderer | the trainee ends up 1.3 m from the field, 45 degrees off, wedged between the table corner and the patient cart (all 6 scenes share the same layout) |
| `SteveVRRig.AimEndoscope` | turns the endoscope rig 133 degrees about the ray-hit point so it looks the trainee's way | the endoscope prefab is not the ECM: the image no longer matches the ECM arm. In Training1_LR the task is pushed half out of frame (the hit point is not the task centre) |
| `SteveVRHands` | controller / hand pose -> `KeyboardMouseHands.SetPose` in an "operator frame" (head yaw at recenter); grip = clutch, trigger = jaw | operator frame changes on every Recenter (also auto 1 s after load) while a hand may be engaged -> the tool jumps |
| `SteveVRPanel` | world-space uGUI, poke only, placed at eye + 0.45 fwd + 0.45 left - 0.38 down on each Recenter | ~0.64 m away horizontally = at the limit of reach; world-fixed, so it is lost as soon as you step; no ray, no hover sound/haptic; a poke also moves the robot (teleop not suspended) |
| `SteveVRTheatre` | primitives OR, merged per material, 2 theatre-only lights | drape/table render saturated cyan, surgical lamp heads hang at eye height in front of the screen, no patient body (only a drape + capsule), anatomy (Thymectomy) lies bare with a skeleton arm sticking out |
| `SteveVRMeshLOD` | swaps 77 decimated anatomy meshes on the headset | fine; Thymectomy still 1.41 M tris in the editor before the swap |
| `SteveInputMode` | Controllers / Gloves / Hands, saved; OramaVR launch overrides once | fine |

### What the trainee sees (Suturing, Room view)

* `Suturing_4_trainee_head_at_worksite.png`: field is a 10 cm pad 1.3 m away, partly hidden by PSM links; the
  setup-joint columns of the cart are inside the trainee's right shoulder; the endoscope screen (1 m wide,
  1.2 m ahead, 0.32 m above eye level) overlaps a surgical lamp and the robot.
* `Suturing_6_topdown_red_is_trainee.png`: red = trainee; robot cart is on +x, table along z.
* `Suturing_2 / Training1_LR_2 / Thymectomy_2`: re-aimed endoscope images. Training1_LR loses its task.
* Endoscope background is STEVE's purple clear colour: no body cavity, no vignette, no depth cues.

### Scene facts (all six scenes share `world.prefab`)

* Robot base at (0, -0.96, -3.08); table centre (-1.53, -0.44, -3.30), 1.13 x 0.83 x 2.20 m; work site about
  (-1.48, -0.01, -3.21), 0.92-1.03 m above the floor.
* PSM remote centres are only ~6.5 cm above the tissue (psm1 (-1.496, 0.031, -3.278), psm2 (-1.507, 0.033,
  -3.129)). Limits: yaw +-1.6, pitch +-0.94 rad, insertion 0-0.24 m, roll +-pi, wrist pitch/yaw +-pi/2. So the
  reachable patch at tissue depth is roughly a 9 cm radius per arm.
* Tool tip is 1.0 cm past the wrist yaw joint, which is 0.9 cm past wrist pitch.
* Endoscope: `Camera` prefab (CameraR/CameraL, 5 mm baseline, FOV 39), NOT attached to the ECM arm; desktop
  view looks from the far side of the table toward the robot.
* Android quality = Medium: hard shadows on, MSAA off (eye buffer aliasing), vsync 1. Gamma colour space.
* No AudioSource or AudioClip anywhere in the project.

### Why the arms glitch (offline IK test, edit mode, real `PsmArm.SolveIK`, 72 Hz, 0.4 mm tracking noise)

| Scenario | Result |
|---|---|
| A: small moves, 20 deg wrist, scale 0.35 | perfect (0.01 mm, no limits) |
| E: hand still, noise only | perfect (0.1 mm max tip step) |
| B: natural controller wrist, 80 deg | wrist joints hit +-90 deg in 10-17 % of frames; the 6-DoF DLS then trades position for orientation: tip off by up to 4.5 mm |
| D: 1:1 scale, 12 cm arm moves | 50-70 % of frames at a joint limit, tip error up to 23 cm, joints jump up to 2.6 rad in one frame, 59-152 direction reversals: the "fight" |

Causes, in order of impact:
1. **Workspace saturation**: the target is not limited to what the RCM mechanism can reach, so DLS with
   per-iteration clamping lands on a different limit configuration each frame (jumps / oscillation).
2. **Position and orientation coupled in one solve**: a saturated wrist drags the tip off target.
3. **Frame mismatch in Room view**: motions map in the endoscope-camera frame (pitched 62 deg down, rotated
   133 deg), while the trainee watches the physical arms from the bedside: hand forward = tool mostly down.
4. **Operator-frame change on Recenter** (auto at 1 s and from the panel) while engaged: tool jumps.
5. Scale 0.35 + One Euro (beta 4) is fine for the console, but with visible arms it reads as "lag".

### Hand-off contract (unchanged, must stay)

`stevesim://start?v&session&task&input&limit&return` -> `oramavrmedical://steve-result?...`; task = scene name;
`SteveLinkProtocol.cs` identical in both projects (verified by diff 2026-11-20); package `com.oramavr.steve`.
Metrics: time (from first 1 cm tip move), targets, path L/R, clutches, grasps, drops, contacts, score.

## Phase 3: plan (proposed 2026-11-20; approved with changes, see "Built" below)

Principle: be the console surgeon of a real da Vinci, but let the trainee see the robot do it. Two views of
ONE robot, each with the mapping that matches what the eyes see. Effort: S = a few hours, M = about a day,
L = two days or more.

| # | What | Why | Effort |
|---|---|---|---|
| 1 | **Teleop core.** Analytic RCM IK (yaw/pitch/insertion from the target's direction and distance to the port, wrist solved separately with the tip offset), target projected onto the reachable cone before solving, soft limits in the last 5 deg, per-joint speed cap as a safety net, operator frame frozen while engaged | Fixes the jumps and fighting at the root; the tip goes exactly where the hand says or stops smoothly at the edge | L |
| 2 | **Mapping per view.** Bedside: world frame (hand right = tool right as you see it), scale 1:1 default, 1:2 / 1:3 presets. Console: endoscope frame, 1:3 default. Tremor filter retuned (One Euro + 8 Hz cap). Recenter re-anchors instead of jumping | Eye-hand alignment, the core of how a da Vinci feels | M |
| 3 | **XR UI.** Controller ray (trigger clicks, hover highlight, haptic tick), pinch-ray for hands and gloves plus near pinch-poke; panel on the left wrist (menu button / palm up), lazily following at chest height, drawn on top of robot links; the pointing hand's tool holds still and re-anchors afterwards | Problem 1; no new package (own ray, keeps OpenXR/uGUI as is) | M |
| 4 | **Bedside layout, "be the patient cart".** Stand where the cart's column is, field 50-60 cm ahead at elbow height (rig height from your head height), PSM arms reaching in on either side like your arms; cart column and setup joints that would sit in your body hidden; left hand = physically left arm | Problem 3 | M |
| 5 | **Endoscope = ECM.** Mount CameraL/R on the ECM tip and aim the ECM at the field by IK at load (instead of rotating the free camera prefab); camera control: hold the camera button (A/X, or a glove gesture) and move both hands to pan/zoom, like the camera pedal | Image and visible robot always agree; real camera skill | M |
| 6 | **Stereo views.** Bedside: 3D monitor on a vision cart beyond the far side of the table (never over the field), hideable. Console: viewer hood filling ~70 deg with head-in sensing (head out = instruments locked, "Head out" banner, OR visible around the console) | Problem 3 stereo requirement + a real safety behaviour | M |
| 7 | **Haptics and sound.** Controller pulses for engage, clutch, grasp, tissue/obstacle contact (scaled by depth), workspace limit, UI hover. Sound generated in code (the project has no clips): OR ambience, SpO2 beep tied to vitals, motor whine pitched by joint speed, clutch/engage chimes, energy buzz, success tones | Problem 4; biggest "aliveness" gain per hour | M |
| 8 | **OR and endoscope look.** Recoloured theatre and drape, surgical lamps above head height, a patient body under the drape with trocars/cannulas at each port so instruments visibly enter the body; anatomy hidden from the room view (seen only through the endoscope); endoscope: dark cavity instead of purple, scope light, vignette | Problem 4; also removes bare anatomy from the head camera = faster | M |
| 9 | **Quest performance.** VR quality: no realtime shadows in the head view, MSAA 4x eye buffer, fixed foveation, endoscope RTs only rendered when visible, 72 Hz target | 72 fps budget with 2 eyes + 2 endoscope cameras | S |
| 10 | **Console ritual and in-image HUD.** Engage by closing both grips (grip match), arm labels at the image edges, clutch/camera/energy icons, off-screen instrument arrows, range-of-motion warnings, step guidance and a short debrief before returning to OramaVR | Feels like a da Vinci session; clear guidance | M |
| 11 | **Energy pedal.** B/Y (gloves: panel or gesture) = cautery: on tissue contact a burn mark, smoke and buzz; energy without contact counted | A defining robotic-surgery action, used in Thymectomy/Liver | M |
| 12 | **Trustworthy scoring.** Metrics like dV-Trainer/GEARS: economy of motion, instrument collisions, excessive contact, instruments out of view, workspace range, clutch use, drops, energy misuse, critical errors; folded into the v1 score so the OramaVR contract stays unchanged | Score a surgeon would recognise | M |
| 13 | Instrument exchange (per-arm tool type) | Cosmetic without new instrument models | L, later |

**IK choice (problem 2): direct tip-follow with analytic IK and graceful limits.** A smoothed target with
velocity limits only adds lag and still fights at limits. Visually attaching the instrument to the hand makes the
tip lie about where the robot is, which breaks grasping, contacts and scoring. With the RCM solved analytically
and the target projected onto what the arm can reach, the tip is exact inside the workspace and slides along its
edge outside it, with a haptic buzz instead of a jump.

Order: 1-2, 3, 4-6, 7, 8-9, 10, 11, 12. After each: recompile with 0 errors, OpenXR validation for Android,
renders, re-run the offline IK table (target: no frame-to-frame joint jump over 0.05 rad in any scenario);
full Android build before hand-over.

Open decisions (defaults in brackets): bedside as the default view [yes, console one button away]; hide the
cart column/setup joints in bedside [yes]; bedside scale [1:1]; edit SteveRokoko's PsmArm/Teleop directly, as
the IK fix also helps desktop and gloves [yes]; Play-mode testing in the Editor with simulated hands [asking].

User's changes to the plan (2026-11-20): stand at the heart / just in front of the robot in first person, with a
view switch; keep the endoscope screen in front; a pause button that freezes the arms and frees the hands; every
controller button also as a hand sign for gloves / hand tracking; design for the trainee's learning.

## Built (2026-11-20)

Renders: `Docs/vr-step2/<Scene>_1..6_*.png` (edit-mode renders of the real rig, menu and patient; scenes reloaded
afterwards, scene files untouched).

### Arms (SteveRokoko: PsmArm, SteveRokokoTeleop)

* **The PSM pitch never pivoted about the port.** Only `pitch_end_link` was rotated; the dVRK drives the whole
  parallelogram (back +q, bottom -q, end +q, front +q, top -q). Pitched, the shaft missed the remote centre by
  64-90 mm (PSM1's `pitch_end` hangs under `pitch_back/Collisions`, so even the full mimic set fails there).
  Now `pitch_end` is turned rigidly about the port, the other links by their mimic signs: shaft-to-port 0.01 mm
  over the whole range, both arms. ROS hand-over writes the mimic writers' prevState too.
* **IK:** yaw / pitch / insertion in closed form from the wrist point's direction and distance to the port (both
  mirror branches, least clamping then nearest to the current pose; yaw faded near the RCM singularity; out of
  reach: projected Gauss-Newton from the current pose to the nearest reachable direction), wrist (roll / pitch /
  yaw) by damped least squares with stronger damping and pitch kept 0.2 rad off its +-90 deg singularity,
  alternated 3 times for the wrist lever. Buffers reused (no garbage per frame).
* **Teleop:** mapping frame per view (`useMappingRotation`), frozen per hand at engage; slide at limits (the
  anchor follows the tool at the edge of reach or wrist range: no dead zone, no flip); joint speed caps (3 rad/s,
  0.4 m/s, 10 rad/s wrist); `hold` (pause: arms hold, jaws keep their grip, filters reset); per-hand
  `externalHold`; `Reanchor()`; grip matching after every engage (jaw waits until the hand's grip meets it);
  `Tick(dt)` for tests.
* Offline teleop test (real teleop + IK, 72 Hz, 0.4 mm noise, Suturing): at 1:3 and 1:2, small or large moves and
  80-90 deg wrist turns: 0 joint jumps, 0 flips, tip tracks the hand to 0.15-0.24 mm per frame; pushing 20 cm past
  reach and back: tool stops at the edge and returns at once. True 1:1 with 12 cm sweeps still hits the edge often
  (the scenes' ports are only 6.5 cm above the tissue: ~9 cm reach radius per arm), so the room default is 1:2.

### VR layer (SteveVR)

* `SteveVRInput` (new): controllers, Quest hand tracking and Rokoko gloves in one place. Every action has a
  controller button and a hand sign: grasp = trigger / thumb-index pinch; clutch = grip / thumb-middle pinch;
  pause + menu = Y or Menu / flat palm up 0.6 s; next view = X / "V" 0.6 s; camera = A held / both fists; click =
  ray + trigger / ray + pinch / poke. A hand showing a sign holds its instrument. Headset off = pause. Glove data
  gained per-finger curls, thumb-middle / thumb-ring distances and the palm normal (`RokokoLiveReceiver`).
* `SteveVRRig`: views Surgeon (default, first person at the patient cart, field 60 cm ahead, 68 cm below the eyes
  with "Table: My height"; cart, setup joints and the ECM cut away), Console (viewer ~67 deg, head-in sensing:
  looking away locks the arms) and Overview. Endoscope turned about the task's own targets, then pulled back until
  every target is in frame (fixes Training1_LR). Camera control moves the endoscope in its own frame (limits:
  4-45 cm from the task, 25 cm from home). Endoscope look: dark cavity, coaxial vertex light, vignette.
  Player only: shadows off, 4x MSAA.
* `SteveVRHands`: bridge to the teleop (operator frame, per-view scale and frame, VR-tuned filters, holds,
  re-anchor on recenter, camera control), haptics (grasp, clutch, edge of reach, pause, view, UI hover / click),
  controller models, fingertip dots, sign-progress ring.
* `SteveVRPanel`: console menu (opens on pause, follows the head, always on top, rays + pinch + poke, hover tick):
  Resume, View, Scale (Auto / Fine 1:3 / Normal 1:2 / Direct 1:1), Screen (off / normal / large), Table height,
  Input, Recenter, Home tools, Controls page (every button and its hand sign), Patient, Swap arms, glove
  calibration, Finish. Status strip under the screen: task, time, targets, ENGAGED / CLUTCH / PAUSED / HEAD OUT /
  CAMERA / match your grip, scale, messages; the task's goal when it starts.
* `SteveVRPatient` (new): closed patient (default for procedures): draped insufflated body whose top passes
  through the ports, anatomy hidden from the head camera only (drawn by the endoscope), cannulas on every port
  following the shaft. Open (default for drills) keeps the drape window.
* `SteveVRAudio` (new, synthesised): OR room tone, ventilator, monitor beep, motor whine per arm by joint speed,
  clutch / grasp / pause / resume / view / edge-of-reach / task-complete cues.
* Metrics: the clock stops while the arms are held (pause, head out, camera move); new "out of view" time (tool tip
  outside the endoscope image while engaged) costs up to 10 points. Protocol v1 unchanged.
* `SteveVRSetup`: also sets OpenXR latency optimisation to Prioritize Input Polling (Meta's recommendation).

### Not done / open

* Play-mode and headset tests (asked first): everything above was verified by compile, offline teleop tests and
  edit-mode renders only.
* Fixed foveated rendering: OpenXR's Foveated Rendering feature targets SRP; not available in built-in RP here.
* Endoscope on the physical ECM (it is hidden in the Surgeon view; in Overview the ECM arm does not follow the
  camera), energy pedal, instrument exchange, in-image instrument labels / off-screen arrows.
* Thymectomy and Training3 have PSM2 switched off in the scene: one-arm tasks as STEVE designed them.

## Revision 2 and Play-mode test (2026-11-20)

User feedback: no covering cloth (the whole field must be visible to the naked eye), and the screen looked small
and not in its earlier proportion.

* Patient: open by default in every scene (anatomy visible directly and through the endoscope); the drape window
  is wider (half size up to 0.6 x 0.75 m). "Closed (draped)" stays only as a menu option.
* Screen: 16:9 HD endoscope image (1600 x 900 per eye, like the da Vinci Xi / 5) instead of 4:3; 1.3 m wide at
  1.15 m (about 59 degrees; large 1.7 m); console viewer 1.1 m at 0.75 m. Status strip as wide as the screen.
* Bug found in Play mode: after a scene load the teleop chose its view camera itself (the deepest display-0
  camera), which is the headset camera in VR. It homed the arms toward the trainee's head (tips out of the
  endoscope image), assigned left / right by the head's view and would have measured "out of view" against it.
  The rig now sets `teleop.viewCamera` to the endoscope (CameraR) on every scene.
* `SteveVRInput.Simulate` (+ `SimulatedHands`, `SimPause`, `SimView`, `SimCamera`): test hook to drive the whole VR
  pipeline without a headset; `SteveVRRig.ForceBuild()` gives a standing eye height when there is no headset.

Play-mode test (Editor, no headset, `ForceBuild` + scene reload through the real bootstraps, simulated
controllers), Suturing then Thymectomy:

| Check | Result |
|---|---|
| All VR components bootstrap | rig, input, hands, menu, audio, patient: yes |
| Homing | both tips inside the endoscope image; left hand = arm on the image's left |
| Right hand +6 cm right (Surgeon, 1:2) | tip +3.0 cm along the trainee's right, right in the image; left arm still |
| Clutch held, hand back 6 cm | tool did not move |
| Hand 4 cm back | tool 2.0 cm back |
| Trigger | jaw closed (-2.0), grasp latched |
| Pause, hand moved 15 cm, trigger released | both tools held, jaw stayed closed; menu 45 cm ahead |
| Resume with trigger released | jaw stayed closed until the grip matched, then opened |
| Console view | hand motion mapped in the endoscope image (1:3) |
| Camera (A) both hands +5 cm | endoscope +2.5 cm right, tools held |
| Errors / warnings during pause, views, motion | 0 |
| Cost (Editor, all cameras) | Suturing 281 draw calls, 0.31 M triangles; Thymectomy (open) 1030 draw calls, 3.2 M triangles: verify fps on Quest |

## Revision 3 (2026-11-20, after the first headset test)

User report: the arm looked disconnected at its end; the needle and the ring went through the equipment; returning
to OramaVR should open the report directly.

* **Arm end:** my rigid turn of `pitch_end` about the port kept the shaft through the port but slid the instrument
  rail along the shaft, away from the parallelogram bars. `pitch_end` is now posed exactly like the URDF chain
  (rest pose on `pitch_bottom`, turned by +q; also right for PSM1's misparented link); the closed-form IK measures
  the parallelogram's slide along the shaft at each pitch for the insertion. Shaft-to-port 0.02 mm, closed form 0
  failures, teleop tests unchanged (0 jumps / flips at 1:2 and 1:3). Render: `Docs/vr-step3/arms_pitched_side.png`.
* **Solid equipment:** STEVE's task objects were never physical (grasp = distance check + FixedJoint weld; the
  pinchables' sphere colliders are grab zones that `IsPinchable` / `IsTarget` switch off at Start, saved off in the
  scenes; Training3's board and pegs have no colliders). Nothing was removed by the VR work. Now (VR only):
  `SteveVRPhysics` adds static mesh colliders to visible task equipment, gives grasped objects real bodies (a ring
  of 12 capsules for a ring, so it stays threaded; convex hull otherwise), ignores robot contacts for them,
  interpolates them and steps physics at 72 Hz; the teleop's `collideWithScene` stops the tool tip (2.5 mm sphere,
  cast from 3 mm back) at solid surfaces and slides along them, and holds the tool back when physics stops a held
  object (lag > 1.2 mm), so the grip never visibly tears; tissue stays soft for a held needle. Contact = haptic buzz.
  Play-mode checks: held ring pulled up off the wire stops at the wire with the tool 1.2 mm behind it (before: the
  tool left the ring behind); the ring slides along the wire and catches where it curves; an empty tool pressed 3 cm
  into a stand rests on its surface; Training3's object stays on its board; 0 errors.
* **Result link:** verified end to end in the Editor (simulated OramaVR launch -> task -> Finish): the URI and its
  parse are correct. Added (still v1) `oov`, `pauses`, `view`, `input`, `scale`, `finished`. STEVE's
  `SteveLinkProtocol.cs` now differs from OramaVR's until the OramaVR chat copies it
  (`Docs/OramaVR-Prompt-Report-Return.md`). The VR status strip says "opening your report" while returning.
* Opening the report directly is OramaVR work: today it reloads the Robotic scene and presses Start
  (`SteveLink.AutoStartForReport`). Prompt for that chat: `Docs/OramaVR-Prompt-Report-Return.md`.

## Full verification (2026-11-21)

Fixed while checking:
* IK: a target behind the port (tool pulled out past the body wall) was read as "point the shaft at it"; it is
  now a negative depth on a continuous shaft (retract). Test: pulling 20 cm up past the port, 0 jumps / flips.
* Physics: equipment colliders were also being added to light anatomy meshes in the procedures (task root =
  anatomy model); now drills only. Procedure detection now uses triangles only (Training1_LR's 29 invisible path
  markers made it look like a procedure).
* Menu: in free practice "Finish task" did nothing; it is now "Restart task" ("Finish and return to report" in an
  OramaVR session).

Results:
| Check | Result |
|---|---|
| Compile / OpenXR Android validation | 0 errors / 0 errors (2 optional Input System notes) |
| Shaft through port, closed-form IK | 0.02 mm; 0 / 300 failures per arm |
| Teleop motion tests (1:2, 1:3, retract, push past reach) | 0 jumps, 0 flips, tracking 0.14-0.24 mm |
| All 6 scenes in Play mode (VR forced, simulated controllers) | components start; viewCam = CameraR; tips home into view; left hand = image-left arm; tool follows the hand (2.0 mm per 4 mm at 1:2 in steps); pause holds exactly; 0 warnings / errors |
| Desktop Play mode (no VR) | no VR objects; cameras / displays, scale 0.35, physics 0.02 s unchanged; keyboard teleop 10.5 mm as expected |
| OramaVR hand-off | launch picked up, input mode applied, clock starts on first tool motion, 6 s limit -> status=timeout, full result URI written; protocol file identical to OramaVR's copy |
| Your APK (21 Nov 03:15) | package com.oramavr.steve, stevesim:// VIEW+BROWSABLE, queries oramavrmedical, singleTask, INTERNET + hand tracking + OpenXR, arm64, min API 32 |
| Cost in the Editor (all cameras) | drills 0.12-0.30 M triangles; procedures 1.1-2.1 M (check fps on Quest) |

Known, not changed (STEVE's own scene design): Thymectomy, Training3 and LiverResection have one active PSM, so
the left hand drives nothing; Nephrectomy's right PSM homes at its yaw / pitch limits; Suturing counts one of its
two targets as reached at the start; at the far corner of reach (pitch limit near the RCM singularity) the arm
sweeps yaw at its speed cap. The APK also carries Unity Ads / IAP permissions from packages already in the project.

## Revision 4: errors, feedback and score breakdown (2026-11-21)

Asked for: record equipment and tissue contacts (count, time, how hard), instrument clashes, missed grasps, drops
as releases away from a target, tissue detection in the procedures, a path budget per task, Suturing's target that
started reached, live error feedback in VR, and a score breakdown sent to OramaVR.

### Metrics (`SteveLink/Runtime/SteveSessionMetrics.cs`)

* Errors, each logged with its time and raised live (`ErrorRaised`):
  * **Collision**: the instrument itself is stopped by equipment, or touches an `IsObstacle`. One per touch: a
    contact that stays held counts once. A held object resting or sliding on equipment (the ring on its wire) adds
    contact time only, because that is part of the task.
  * **Forceful contact**: the hand drives the instrument, or the object it holds, more than 8 mm past a surface
    it is stopped at. The hardest push is reported in mm.
  * **Instrument clash**: the two shafts come within 6 mm, except while both tips are at the same object (a
    hand-over).
  * **Tissue damage** (procedures): a tip goes more than 5 mm into an organ. Detection-only copies of the anatomy
    within 12 cm of the targets (layer 29, colliding with nothing, at most 400k triangles) are cooked on a worker
    thread (`Physics.BakeMesh`), so loading never freezes the headset: 0.56 s of cooking on the PC, done off the
    main thread.
  * **Drop**: a grasped object let go, not re-grasped within 1.5 s and not on a target.
  * **Missed grasp**: jaws closed within 15 mm of a graspable object or target that is not held 0.35 s later.
  * Out of view (time), as before.
* Par time and **path budget per task** (`ParFor`, `PathBudgetFor`); extra travel costs up to 10 points.
* **Targets reset at load**: STEVE's `IsTarget` / `IsPinchableTarget` latch "reached" in the Editor, and Suturing
  was saved with one reached, so every run started at 1/2. Now 0/2.
* **Breakdown**: `Breakdown()` lists completion and each penalty that applied. The score is their sum, clamped
  to 0–100. Penalties: time over par up to −20, collisions −3 each (up to −20), forceful contact −2 (up to −10),
  clashes −3 (up to −12), tissue −5 (up to −25), drops −5 (up to −15), missed grasps −2 (up to −10), out of view
  −1 per 2 s (up to −10), extra travel up to −10.
* Free practice in VR is measured too (the panel creates the metrics); sessions use `SteveSessionMetrics.CreateFor`.

### Protocol (`SteveLinkProtocol.cs`, still v1, additive)

New keys: `clashes`, `tissue`, `missed`, `contactTime`, `push` (mm), `hard`, `breakdown`
(`label:points;...`, parsed by `SteveResult.BreakdownLines()`). STEVE's copy now differs from OramaVR's. The prompt
for the OramaVR side is `Docs/OramaVR-Prompt-Score-Breakdown.md`.

### In VR

* Each error shows at once: a red message on the status strip, a buzz on that hand (both for a clash or a drop),
  and a short low tone. The strip shows the running error count.
* **Scorecard** (`SteveVRPanel`): while paused, beside the menu, the run so far: score, each line that cost
  points, time, travel, clutches, hardest push, and the error log with times. The menu moves right so the pair is
  centred.
* **Debrief**: in a session the scorecard shows in front of the trainee for 7 s before the hand-back
  (`SteveSession.ReturnDelaySeconds`), with a countdown. The Finish button is hidden while returning. In free
  practice, completing the task pauses with the scorecard and Restart.
* Haptic contact buzz now grows with how hard the trainee presses (`pushDepth`).

### Fixes found while testing

* **The ring could not be grasped**: its solid body (added so it stays on the wire) stopped the tool tip
  9.5 mm from the ring, outside its 6.9 mm grab zone. Graspable objects no longer block the tip. Physics already
  ignored robot-object contact, and a held object is still swept against the equipment.
* Tip constraint hardening: a cast that starts touching a mesh (a corner, overlapping meshes) used to skip that
  whole mesh. It now finds the surface ahead with a ray. After the IK, a tip move that crosses a surface is
  refused (the solved tip can land a few mm off the constrained target).
* Contact used to end whenever the hand paused (the limit slide re-anchors it), so one press counted as many
  collisions and "how hard" read only a few mm. Contact now lasts while the tip still touches the surface.
* "2 audio listeners" console spam after a scene reload: the headset listener is now enforced every 0.5 s and
  on every scene load.

### Verified (Play mode, simulated hands, 2026-11-21)

* Training1_LR: collision with Stand2 logged once per touch. Pressing into it logged "Pushing hard" with a
  33.7 mm push. A clash logged once. A missed grasp 11 mm from the ring was logged. Grasping the ring, lifting it
  and releasing it in the air logged one drop, and the lift along the wire logged no collision. The paused
  scorecard is correct.
* Session hand-off: a launch file started the session (one metrics object, the session's). Finish showed the
  debrief (score 0, −3 collision, −2 forceful, error log, countdown) and hid Finish. After 7 s `result.uri`
  carried every new key and the breakdown.
* Thymectomy: 42 organ probes, built in the background. Driving a tip into the thymus from outside logged tissue
  damage. Note: the homed right tip starts inside the right thymus lobe, so that first contact is not counted
  (only a re-entry is).
* Suturing starts at 0/2. Forcing its targets reached completed the task, paused, and showed "Task complete
  100/100".
* IK regression suite clean (no flips, tracking ~0.2 mm). OpenXR validation 0 errors. Desktop Play mode
  unchanged (no VR objects, no metrics, 0 errors). One audio listener.
* Renders: `Docs/vr-step4/`.

### Open

* Copy the protocol file to OramaVR and update `SteveReportPanel` (prompt above).
* Thymectomy's home pose leaves the right tip inside the thymus.
* Penalty weights, par times and path budgets are estimates: tune them from expert runs.
* Not yet checked on the Quest: frame time with the scorecard and probes, and how the error tone and haptics feel.

## Revision 5: motion quality, needle driving, gloves and Coil Pro (2026-11-23)

The user's headset test: drills fine; Suturing hard with controllers, robot motion "not very clean". The hands and
gloves (Coil Pro) path had to be checked without hardware.

### Measured first (Play mode, VR rig, Suturing, scripted hand motion with Quest-level tracking noise)

New test: tracking against the ideal tip path, the offset left once the hand stops, jitter, and teleop cost.

* At rest the tool shook 0.05 mm. Slow fine motion tracked within ~1 mm. The teleop costs < 0.1 ms per frame, so
  speed was not the problem.
* **Fast moves left the tool permanently offset from the hand: 15–24 mm and up to 10°.** The arm's speed cap
  (3 rad/s) held the tool back during a quick move. The edge-of-reach check then mistook that lag for "out of reach"
  and slid the hand's anchor, so the hand lost that part of its motion for good. This also fired the edge-of-reach
  buzz on ordinary quick moves.
* **Rolling the wrist did not roll the instrument.** Hand rotation was applied about the axes as seen, so a ±80°
  forearm roll swung the jaw's axis round a cone (up to 37°) and rolled it only ±52°. A needle in the jaws wandered
  instead of turning through its arc. That is the hard part of Suturing: it needs the needle tip within 3.7 mm of
  the entry marker and its tail within 3.7 mm of the exit marker.

### Fixed

* **Edge of reach** is judged from the IK solution, before the speed cap (`SteveRokokoTeleop`). A delayed move
  catches up and keeps no offset. Fast forward move: offset 23.8 mm → 0.05 mm.
* **Speed caps for VR:** 8 rad/s arm, 0.6 m/s insertion, 15 rad/s wrist. These scenes are miniaturised (port to tip
  ~7 cm), so ordinary hand speeds need over 5 rad/s. The tool used to trail a quick move by up to 26 mm; it now
  trails by 2.5 mm at most. The caps are still a safety net. Desktop keeps its old caps.
* **Roll follows the instrument** (`rollFollowsInstrument`, VR only). The hand's rotation is split into a twist about
  the forearm and the swing that remains. The twist rolls the instrument about its own jaw axis; the swing turns the
  jaw as seen. ±80° wrist roll → ±80° jaw roll, with the jaw axis steady within 4°. A row in the Controls page says
  "Twist your wrist".
* **Suturing defaults to fine scale 1:3** (Auto). This is the da Vinci's usual setting for needle work. The Scale
  button shows the value Auto picks.
* **Bare-hand tracking filter:** a steadier rest with no extra lag while moving (1.0/60 position, 1.0/20 rotation).
  With 1 mm / 0.5° hand-tracking noise, rest shake is 0.28 → 0.23 mm, and the moving error is unchanged or better.
* **Glove stream smoothed to the frame rate** (`RokokoLiveReceiver.smoothToFrameRate`). Each Rokoko frame is
  blended in over one measured stream period (about one stream frame of added delay). With the 30 fps emulator,
  rendered frames with no movement went 87% → 14%, and frame-to-frame speed variation went 262% → 41%.
* **Glove / Coil Pro direction:** the open-hand calibration also sets which way the Rokoko/Coil space faces (from
  where the fingers point). In VR its button ("Open hand + direction") now counts down 3 s, so the hands can be held
  open and pointing at the screen instead of at the menu.
* **Input source change re-anchors.** If the glove stream drops and headset hand tracking takes over, or the
  reverse, the tool no longer jumps between the two spaces.

### Verified

Suturing motion test (above). Roll test: old against new mapping. Glove emulator at 30 fps: smoothness, and the
Coil Pro chain engaged with the tool following. Training1_LR: ring grasp and lift still work. Desktop IK suite: no
flips, ~0.2 mm, and one spurious edge removed. OpenXR: 0 errors. Desktop Play mode: unchanged, 0 errors.

### Not verified (needs the hardware)

How Quest hand tracking and the Rokoko gloves with the Coil Pro feel. In particular: whether the forearm axis
(operator forward) suits the glove's wrist frame, and the Coil's real latency and noise.

## Revision 6: arms looked disconnected in the Surgeon view (2026-11-23)

The user's headset screenshots showed each arm's grey base floating, with an open-ended setup-arm tube beside it.
Cause: the Surgeon-view cutaway hides robot parts inside a 0.3 m column where the trainee stands. That column held
each instrument arm's last setup link (`suj_psm1_L4`, `suj_psm2_L4`) and its mount (the `psmN` robot's
`base_link`), which sit at hip height (0.57–0.63 m below the eyes). Hiding them cut every arm off from the cart.

Fix (`SteveVRRig`): nothing in an instrument arm's chain is ever cut away (`suj_psmN_*`, `psmN` and below). The
cutaway now hides only the endoscope arm (`suj_ecm_*` and, in Suturing, the full `ecm` model), which would be in the
trainee's face. Checked in Training1_LR, Suturing and Thymectomy: only the endoscope arm is hidden, and the nearest
visible robot part is 0.47–0.50 m from the eyes. Renders: `Docs/vr-step5/` (`arm0-before.png` and `arm0-after.png`,
`look-down-after.png`).

## Revision 7: the arms' spines were missing in Play mode (2026-11-23)

The user's Scene-view screenshots: in edit mode each arm has its long light-grey spine with the instrument carriage
and housing, but in Play mode the spine is gone and the coloured housing floats by the remote centre.
Cause: STEVE's own `MakeInvisibleOnPlay` (on `psm1/psm2_pitch_end_link` in every scene) swaps the spine's material for
`Materials/Invisible` on Play, presumably so it never blocks STEVE's desktop endoscope view. The kinematics were fine:
with the pitch swept, the spine stays parallel to the back link and the shaft passes within 0.01 mm of the remote
centre.

Fix (VR only, `SteveVRArmVisibility`): on each scene load, before Start, `MakeInvisibleOnPlay` on the robot links is
switched off, so the spine keeps its material ("rgba-0.75294…"). If the script had already run, that material is put
back. The spine goes on layer 28: the headset draws it in the room views, while the endoscope cameras (the big
screen) and the console view do not, so the endoscopic image is unchanged. Desktop STEVE is unchanged: the spine is
still hidden. Renders: `Docs/vr-step5/psm2-side-edit.png`, `psm2-side-play.png` (before),
`psm2-side-play-fixed.png`, `surgeon-suturing-fixed.png`.

## Revision 8: audit against the original STEVE (github.com/alberto-rota/STEVE), 2026-11-23

The repository was read for reference only (README, wiki, scripts); nothing was pushed, committed or cloned into the
project.

### How the original works

The arms follow joint states (the dVRK console over ROS). Nothing the trainee moves is solid. A grasped object is welded
to the tool tip by a FixedJoint (`IsPinchable*`), with gravity off. Obstacles are virtual fixtures, force fields fed
back to the console's masters (`ObstacleAvoidanceForceFieldVF`), not colliders. A task completes by distance
(`IsTarget`, `CheckTaskCompletion`). The endoscope is fixed at an optimal pose per task, and the default motion scale
is 0.5.

### Original scripts in this project, compared with upstream (whitespace-insensitive SHA-256)

Identical: `IsTarget`, `IsPinchableTarget`, `CheckTaskCompletion`, `CheckIfReached`, `IsObstacle`, `Global`,
`JawMapper`, `JointJawSubscriber`, `MakeInvisibleOnPlay`.

Different: the four `IsPinchable*` scripts. They add null guards, and the jaw can also come from the glove teleop (the
earlier Rokoko integration). `IsPinchable` also releases when the jaw opens even if the object drifted just outside
its radius (the original keeps it stuck), uses mass 0.05 instead of 0, and calls `Destroy` in Play. The grasp-and-carry
behaviour is the same. None of this came from the VR work.

### Conflict found and fixed: VR had made things solid

Revision 3 gave grasped objects solid bodies, made the drills' equipment solid, and stopped the tool tip at surfaces
(`collideWithScene`). Measured against the tasks, that made targets unreachable:

* Suturing: both markers need the needle *inside* the tissue pad (4.6 mm and 21.6 mm in); the solid needle was pushed
  out.
* Training1_LR: the ring's target is on the end post (21.5 mm of overlap); the solid ring could not get there.

Restored to the original (VR, `SteveVRPhysics`, `SteveVRHands`): nothing is solid, and the tools and grasped objects
pass through the equipment and the tissue. Kept, without changing any motion:

* contact detection for the score and the live feedback, on detection-only copies (layer 29, colliding with nothing):
  * an instrument tip entering equipment is a collision;
  * going right through a part, or more than 8 mm in, is forceful;
  * the suturing pad and the organs count as tissue (more than 5 mm in is damage);
  * held objects are not checked;
* a 72 Hz physics step and interpolation for held objects (smoother following only).

Verified in Play mode:

* Training1_LR:
  * the ring carried onto the post completes the task;
  * the tip through a 4 mm wall logs a collision plus "went through" (depth 4.1 mm);
  * a touch that backs out logs one collision;
  * moving into an open slot logs nothing.
* Suturing: needle tip to the entry marker inside the pad (reached), tail to the exit marker (reached); the task
  completes at 2/2.
* 0 console errors. OpenXR: 0 errors.
* Desktop unchanged: no probes, the 0.02 s step, no blocking.

### Every other VR change, against the original experience

* **Task logic, targets and grasping:** unchanged (the original scripts). One deliberate fix: targets are reset to "not
  reached" on load. Suturing was saved with one target already reached, so it began at 1/2.
* **Endoscope:**
  * STEVE's framing is kept: same height, distance and tilt.
  * It is turned about the task centre so screen-left is the trainee's left at the robot, and pulled back only if a
    target would fall off the image.
  * Its background is tinted, and a small coaxial light is added.
  * The camera can be moved (A, or both fists); the original had a fixed camera, with moving it listed as future work.
* **Endoscopic image:** the same cameras, plus STEVE's HUD canvases drawn into them; on Quest, simplified anatomy
  meshes. The arms' spines stay hidden from it, as STEVE does, and are shown only in the headset room views.
* **Arms:**
  * Driven by the VR teleop (controllers, hands, gloves) instead of ROS.
  * The parallelogram is posed exactly: the spine stays parallel and the shaft passes within 0.01 mm of the remote
    centre.
  * Clutch, pause and grip matching work as on the da Vinci.
* **Motion scale:** Auto is 1:2 (the original default of 0.5), and 1:3 in the console view and for Suturing.
* **Additions only, nothing removed:** the theatre room, the patient, sound, the menu, the scorecard and metrics, the
  hand-off to OramaVR, and the Surgeon-view cutaway (only the endoscope arm is hidden).
* **Not available in VR:** STEVE's haptic virtual fixtures. They push the console's master arms, and controllers or
  gloves can only buzz. Contact is fed back by a buzz and a message instead.

## Revision 9: task rules, guidance and arm movement (2026-11-24)

The user's report after testing:
* the ring may leave the wire, and it should be held on it (it may slip), with a penalty;
* Suturing was a trigger: touch one marker, touch the other, and it is done;
* the arms move only at the insertion stage, and rotations do not follow the controller.

### What the original does (read from the scenes and scripts)

* **Suturing:**
  * A guide arc of 7 control points (`GenerateHermiteTrajectory`) runs into the tissue under the incision and back out.
  * `TrajectoryOrientationGuidanceVFRL` guides the **needle tip** along that arc, including the needle's orientation.
  * The entry marker is checked against the needle tip, 1.6 mm under the surface. The exit marker is checked against
    the needle's **tail**, so it is reached only once the needle has been driven round and pulled through.
* **Ring (Training1_LR):** a 26-point path down the wire's centre (drawn invisible); `TrajectoryGuidanceVFRL` keeps
  the **ring's centre** on it.
* **On the real console these are haptic forces on the master arms.** The arrows in the README GIF are
  `Debug.DrawLine`, which exists only in the Editor (never in a build). "VF ACTIVE" is STEVE's guidance switch (V key
  or a pedal), off by default.

### Built: `SteveVRTasks` (VR only), the virtual fixtures as constraints

The teleop gained a generic hook, `constrainTarget`: a task may move the tool's target to the nearest pose it allows,
and the hand's anchors slide with it. `ForceRelease` makes a held object slip out of the jaws.

* **Ring on the wire:**
  * The ring's centre may stray from the wire's centre line only as far as the hole allows: hole radius 5.57 mm ×
    cos(tilt) − wire radius 0.64 mm. Both are measured from the meshes; the wire is the mesh that lies along the line.
  * The ring may tilt at most 60° to the wire, and cannot go past the posts. The tool stops there; along the wire the
    ring slides.
  * Errors: touching the wire is a collision and adds contact time; forcing it is forceful contact. Pulling on (about
    12 mm of tool motion) makes the ring slip out of the jaws, which counts as a drop.
  * Verified:
    * pulled 3 cm sideways, the centre stays ≤ 4.74 mm from the line (allowed 4.93), with one touch, one forcing and a
      slip after about 7 mm of hand travel;
    * slid along the wire, ≤ 0.99 mm and no touches, it reaches the target;
    * pushed past the end, it stops and slips.
* **Needle in tissue:**
  * The needle's circle is fitted from its mesh: 8.64 mm radius, 0.17 mm error. The mesh is modelled flat and bent by
    a very uneven scale (0.00033 / 0.00864), so it is fitted after scaling.
  * The tissue is the pad's visible surface, through a detection copy. Its box collider sits 3 mm higher.
  * The needle goes in **point first** only. Once in, it can only turn along its own circle, tracked as the entry
    pose turned by an angle, so IK errors never add up.
  * Pulling it any other way tears the tissue (a tissue error), and the tool stops. Taking it out and putting it in
    again is an error.
  * Verified, scripted through the real teleop with physics stepped:
    * Correct technique completes it: enter at the planned point; drive (the tip comes out at 121°); regrasp with the
      other tool; regrasp again with a relaxed wrist; the tail reaches the exit marker at 247° (the geometry predicts
      247°).
    * The needle stays ≤ 0.26 mm off its track, and a 6 mm sideways pull mid-drive logs one tear.
    * The old shortcut fails: the tip carried to the entry marker, then the tail carried to the exit marker, is
      stopped 17.2 mm short with a tear logged. Tail-first fails too.
* **Guidance (menu: "Guidance: On / Off" = `Global.vfactive`, default on in VR):**
  * STEVE's suturing arc is drawn so it shows through the tissue (`SteveVR/Guide` shader, no depth test). A line from
    the needle tip to the nearest point of the arc is green (< 1.5 mm), yellow (< 4 mm) or red.
  * STEVE's "VF ACTIVE" label in the image is set too: its Manager finds the robot by tag, and in these scenes the tag
    is on "world", so the label never updated.
  * Nephrectomy's approach path shows as well.
  * Render: `Docs/vr-step6/suturing-endoscope-guidance.png`.

### Arm movement, measured and fixed

* **The mapping frame was the room** in the Surgeon and Overview views, while the trainee watches the endoscope
  screen, which looks 62° down. Raising the hand moved the tool mostly toward the camera on the screen, and pushing
  forward moved it up the screen.
  * It is now the **endoscope camera frame in every view**, as on the da Vinci and the original STEVE (dVRK).
  * Measured on both arms: right, up and forward land exactly on screen right, up and into the image (10.0 mm each).
* **Rotation:** the wrist-twist remap (revision 5) is removed. A turn of the controller turns the jaw about the same
  axis on the screen: 20.0° for 20°, about exactly (1,0,0), (0,1,0) and (0,0,1) in the camera frame, on both arms. To
  roll the instrument, point the controller like the tool and twist, as on the da Vinci.
* **The arm froze into insertion-only near its cannula.** The closed-form IK kept the shaft direction fixed whenever
  the wrist was within 1 cm of the remote centre. A pulled-back instrument could then only slide in and out: three of
  four lateral moves gave 0° of yaw and pitch and missed by 3–5 mm.
  * Now the shaft pivots wherever its direction is defined.
  * The instrument cannot be pulled back closer than 15 mm wrist depth, as the da Vinci stops an instrument going into
    its cannula. The ~19 mm jaw makes shallower depths unworkable.
  * The stop limits only the retracting part of each motion, measured on the real wrist (teleoperation only, not the
    homing move).
* **The alternating IK oscillated at shallow depth.** With the jaw lever comparable to the depth, every other frame
  missed by 2–3 mm / 6°, and the edge-of-reach slide turned that into a 44 mm walk. When the alternation has not
  converged, a combined 6-joint solve now finishes the job (kept only if better). Afterwards: 0.02–0.04 mm, 0.0°, no
  slide.

### Regression (all after these changes)

* Desktop IK suite unchanged (no flips, ~0.2 mm).
* VR motion: fine 0.43 mm mean, fast 2.5 mm max, no offset; teleop about 0.15 ms per frame.
* All six scenes load with 0 console errors. Task rules: ring only in Training1_LR, needle only in Suturing; guide
  lines in Suturing and Nephrectomy.
* Desktop: no task rules or guidance changes, 0 errors. OpenXR: 0 errors.

### Not verified (needs the headset)

How the stops and slips feel; whether the default of guidance on suits the course; tuning the thresholds (ring forced
4 mm, slip 12 mm, needle tear 4 mm of refused motion).

## Revision 10: review of every input path; Rokoko Studio to the Quest over Wi-Fi (2026-11-26)

### Rokoko Studio → Quest (UDP)

* **Wi-Fi power saving.** Android Wi-Fi power saving batches incoming packets, so a 60 fps stream arrives in bursts
  and the hands move jerkily.
  * `RokokoLiveReceiver` now holds a `WIFI_MODE_FULL_LOW_LATENCY` Wi-Fi lock, plus a multicast lock, while it listens.
  * `Editor/SteveRokokoAndroidManifest.cs` adds the `WAKE_LOCK`, `CHANGE_WIFI_MULTICAST_STATE`, `ACCESS_WIFI_STATE` and
    `INTERNET` permissions to the Gradle manifest. These are install-time permissions: no prompt.
* **Dead socket.**
  * Before: after the headset slept or the Wi-Fi reconnected, the receive loop spun on errors forever.
  * Now it reopens the socket: on resume, after repeated errors, and every 2 s when the port could not be bound.
* **Port hand-off.** While STEVE is in the background it frees the port, so OramaVR's receiver can bind it. OramaVR
  already releases it before launching STEVE, and STEVE kills its process on return.
* **Stale actor.** When the named actor left the stream, the last hand poses stayed "valid" and froze. Now there are no
  hands, and the status says why.
* **The receiver runs first** (execution order −250): every reader sees this frame's data.
* **Where to stream.**
  * The console menu shows a glove line: the headset's IP and port, the sender, the fps and which gloves arrive (green
    when they do).
  * With Gloves chosen and nothing arriving, the same hint appears under the screen every 10 s.
* Verified in Play mode with the emulator over real UDP (LZ4, the native lz4 plugin; Android arm64 plugin enabled):
  * GlovesOnly: glove seen at 50 fps; the arm held with "keep it in view / hold or strap a controller".
  * CoilPro: the arm follows; 120 frames at about 94 fps with no frame without motion (stream interpolated).
  * Pause frees the port (another socket could bind it); resume receives again (147 frames in 2 s).
  * A simulated dead socket reopens by itself.

### Gloves without the Coil Pro: position source

* Quest hand tracking often loses a gloved hand, and then the arm had no position at all. A Quest controller held in
  the gloved hand (or strapped to the wrist) now gives the position; rotation and fingers stay the glove's.
* Hand tracking and the controller do not line up, so a change of position source re-anchors that hand
  (`SteveRokokoTeleop.Reanchor(Hand, …)`): no jump.

### Homing (all scenes; it made Nephrectomy's PSM2 lurch)

* Scenes start with the instrument fully retracted, wrist at the port, where the shaft direction is undefined.
* For PSM2 in Nephrectomy the positioning solve ran to the wrong side (yaw −1.61 and pitch −0.94, both limits), and
  the fallback solve bent the wrist (−1.18 / 1.37 / 0.44).
* When the hand took over, the arm swung about 1 rad in a quarter second. A sideways move then went 22° off its
  direction.
* Now:
  * the solve starts part-way in;
  * homing tries spots from the hand's side toward the view centre and takes the first one reached with a neutral
    wrist and at least 0.15 rad from the yaw and pitch limits;
  * a bent-wrist pose is never used.
* Result: PSM2 homes to (0.37, 0.74, 0.115, 0, 0, 0). The other scenes' homing is unchanged.
* Six-scene sweep (Controllers):
  * 20.0 mm for 20.0 mm with a 0° direction error (Suturing 13.3 / 13.3 at its fine scale);
  * pause holds exactly;
  * 0 console warnings.
* Nephrectomy right tool: 19.4 / 20 mm, 6°. Moving right needs PSM2's pitch past its limit (0.94 rad, the scene's
  setup joints, as upstream). The wrist makes up the position to 0.28 mm.

### Reviewed, no change needed

* Gestures with each source:
  * pinch = jaw (gloves: calibrated thumb-index or fist);
  * thumb-middle = clutch;
  * palm-up = pause, V = view, both fists = camera, each held 0.6 s.
  * A fist or sign holds its own instrument, and the jaw waits for grip matching afterwards.
* One-arm scenes (Training3, Thymectomy, LiverResection: PSM2 is off, as in STEVE): the right hand drives PSM1; "Swap
  arms" gives it to the left hand.
* OramaVR side: `RokokoPortRelease` releases and reclaims the port around the launch.

### Needs the headset

* The glove stream on the real network.
* Hand tracking on gloved hands.
* A controller strapped to a glove.
