# SteveVR + SteveLink: STEVE as Level 3 of OramaVR Medical (Quest, no MAGES)

STEVE runs as its own Quest app. The OramaVR Medical app (MAGES) opens it with a deep link and gets the task
metrics back. The full design is in `OramaVRMedical/Docs/Level3-STEVE-Integration.md`.

| Folder | What |
|---|---|
| `SteveLink/Runtime/SteveLinkProtocol.cs` | URI format, shared **verbatim** with OramaVRMedical (keep both copies identical). |
| `SteveLink/Runtime/SteveSession.cs` | Reads `stevesim://start?...`, opens the task scene, returns `oramavrmedical://steve-result?...`, then quits (Android). |
| `SteveLink/Runtime/SteveSessionMetrics.cs` | Time, targets, tool-tip travel, clutch, grasps, drops, obstacle contacts, score. Read-only. |
| `SteveLink/Editor/SteveLinkManifest.cs` | Adds the `stevesim://` intent filter to the Android manifest at build time. |
| `SteveVR/Runtime/SteveVRRig.cs` | XR camera rig. Views: **Surgeon** (default, first person at the patient cart, field at working height), **Console** (stereo viewer, head-in sensing) and **Overview**. Endoscope turned to the trainee's side and framed on the task; camera control; endoscope look. |
| `SteveVR/Runtime/SteveVRInput.cs` | Controllers, Quest hand tracking and Rokoko gloves in one place: every controller button also has a hand sign (table below). |
| `SteveVR/Runtime/SteveVRHands.cs` | Drives the teleop: operator frame, per-view motion scale and mapping frame, pause / holds, re-anchoring, camera control, haptics, controller models. |
| `SteveVR/Runtime/SteveVRPanel.cs` | Console menu (opens on pause; rays, pinch or poke; always on top), Controls page, status strip under the screen, task goal. |
| `SteveVR/Runtime/SteveVRPatient.cs` | Closed patient (draped body, anatomy seen only through the endoscope) or open drape window; cannulas on the ports. |
| `SteveVR/Runtime/SteveVRTheatre.cs` | Procedural operating theatre around the robot (room views only). |
| `SteveVR/Runtime/SteveVRAudio.cs` | Synthesised OR sound, monitor beep, arm motors and cues. |
| `SteveVR/Runtime/SteveVRMeshLOD.cs` | Quest copies of the heavy anatomy meshes (headset only). |
| `SteveVR/Editor/SteveVRSetup.cs` | Menu **STEVE ▸ VR ▸ Configure Quest (OpenXR)** and **Switch build target to Android**. |

Everything VR is idle unless an XR device is running, so desktop STEVE (dual displays, dVRK, keyboard) is
unchanged. The arm fixes in SteveRokoko (`PsmArm` parallelogram + IK, teleop holds / grip matching) apply to
desktop and gloves too. Design notes and renders: `Docs/VR-Redesign-Notes.md`.

## Controls (VR)

| Action | Controller | Hand sign (hand tracking / gloves) |
|---|---|---|
| Grasp (jaw) | Trigger | Pinch thumb + index |
| Clutch (hold) | Grip | Pinch thumb + middle |
| Pause + console menu (toggle) | Y or Menu | Flat hand, palm up, 0.6 s |
| Next view | X | "V" (index + middle up), 0.6 s |
| Move the endoscope (hold) | A held, move both hands | Both fists, move both hands |
| Click a menu button | Ray + trigger, or poke | Ray + pinch, or poke |

After a clutch or a pause the jaw waits until the hand's grip matches it (no dropped needles). Taking the headset
off pauses; looking out of the console viewer locks the arms. A buzz / low tone = the instrument is at the edge of
its reach.

## First-time setup

1. Open the project. The new packages resolve: OpenXR 1.16.1, XR Management 4.5.2, XR Hands 1.7.3 and
   Input System 1.19.0. Active input handling is set to *Both*, so STEVE's keyboard keys keep working.
2. **STEVE ▸ VR ▸ Configure Quest (OpenXR)**, then **STEVE ▸ VR ▸ Switch build target to Android**.
3. Build and install on the Quest next to OramaVR Medical. Rokoko Studio streams to the Quest's IP on UDP 14043.

## Testing on one PC (two Editors)

Enter Play mode in STEVE (any scene). In the OramaVR Editor, open Level 3 from the menu and press Start. The
launch URI is written to `%TEMP%/OramaVR-SteveLink/launch.uri`, STEVE picks it up and opens the task, and the
result comes back through `result.uri`. If no STEVE takes the launch within 8 s, the OramaVR Editor simulates a
result (marked "simulated" in the report).
