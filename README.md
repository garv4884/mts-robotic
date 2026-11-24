# MTS-Robotic — STEVE-VR (Level 3 of MTS-VR)

Standalone **Meta Quest 3** VR adaptation of **STEVE — Surgical Training Enhanced Virtual Environment**, the
open-source da Vinci surgical-robot simulator developed by **NEARLab, Politecnico di Milano** (maintainer Alberto
Rota, supervisor Prof. Elena De Momi) — original project: <https://github.com/alberto-rota/STEVE>
(original README kept in [README_STEVE_ORIGINAL.md](README_STEVE_ORIGINAL.md)).

It is Level 3 (robotic surgery) of **MTS-VR: Medical Training Simulation in Virtual Reality** — capstone project,
Computer Science and Engineering Department, Thapar Institute of Engineering and Technology, 2026 (mentor
Dr. Sachin Kansal). Main app: [garv4884/mts-vr](https://github.com/garv4884/mts-vr).

## What this fork adds to STEVE
* **Standalone VR (OpenXR, Quest 3)** — the trainee stands in a virtual operating theatre on the robot's side,
  with a floating stereo **3D endoscope screen**; a surgeon-console view is also available.
* **Input** — Quest controllers (hand moves the arm, trigger closes the jaws, grip = clutch), Quest hand tracking,
  or **Rokoko Smartgloves** (pinch closes the jaws) with wrist position from the **Coil Pro**, aligned using the
  coil direction measured by MTS-VR's start-up calibration.
* **Quest optimisation** — surgical anatomy simplified from 2.3 M to 0.7 M triangles (vertex clustering LODs).
* **Session metrics and debrief** — time, targets, instrument travel per arm, clutch uses, grasps/drops,
  collisions, tool clashes, tissue damage, hardest push; score 0–100.
* **Hand-off with MTS-VR** — launched by deep link (`stevesim://start?...`), returns the result
  (`oramavrmedical://steve-result?...`) and exits so every task is a clean start.

## Tasks in the build
| Task | Type | Scene |
|---|---|---|
| Two-arm control | Skills drill | `Assets/Training1_LR.unity` |
| Peg transfer | Skills drill | `Assets/Training3.unity` |
| Robotic suturing | Procedure | `Assets/Suturing.unity` |
| Thymectomy | Procedure | `Assets/Thymectomy.unity` |
| Nephrectomy | Procedure | `Assets/Nephrectomy.unity` |
| Liver resection | Procedure | `Assets/LiverResection.unity` |

The other original STEVE scenes are still in the project but not in the build.

## Requirements
* Unity **6000.4.0f1** with Android build support; OpenXR; Vulkan (Gamma colour space)
* Meta Quest 3 (developer mode) — package `com.oramavr.steve`, min API 32
* [Git LFS](https://git-lfs.com/) — models (`.blend`, `.obj`, `.stl`, `.dae`), GIFs and PDFs are in LFS:
  run `git lfs install` before cloning. Unity imports the `.blend` task models through Blender, so install Blender.
* Optional: Rokoko Smartgloves + Coil Pro + Rokoko Studio streaming to UDP 14043

## Getting started
1. `git lfs install` then `git clone https://github.com/garv4884/mts-robotic.git`
2. Open in Unity 6000.4.0f1, build for Android, install on the Quest.
3. Launch from the MTS-VR menu (Robotic · Level-3) — or open STEVE directly and pick a task/input on its VR panel.
4. Editor testing without a headset: Play a task scene; MTS-VR's editor drops launch links in
   `%TEMP%/OramaVR-SteveLink/`.

## Team code in this repository
| Path | Contents |
|---|---|
| `Assets/SteveVR` | VR rig and views, theatre builder, controller/hand/glove input, VR panel, task rules, Quest LODs, demo recorder |
| `Assets/SteveLink` | Deep-link session, protocol (shared with MTS-VR), session metrics and score |
| `Assets/SteveRokoko` | Rokoko live receiver, teleoperation (relative mapping, clutch, One-Euro filtering), PSM arm |

Everything else (robot model, task scenes, original desktop teleoperation, research notes and papers) is
NEARLab's original STEVE.

## Changes to the original repository setup
NEARLab's `.gitignore` excluded `ProjectSettings`, `Packages`, `.meta` files and the task assets, so a clone
could not be opened; it is kept as `.gitignore.nearlab-original` and replaced with a standard Unity one.
Not included: `rosws.zip` (425 MB ROS workspace archive), Blender backup files, deprecated OBJ scenes and raw
study data.

## Licence
GPL-3.0, as the original STEVE (see [LICENSE](LICENSE)). The modifications in `Assets/SteveVR`, `Assets/SteveLink`
and `Assets/SteveRokoko` are released under the same licence. Before publishing, check that the research-paper
PDFs in `Papers/` may be redistributed (or remove them).
