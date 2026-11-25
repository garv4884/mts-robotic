# SteveRokoko: Rokoko Smartgloves + Coil Pro teleoperation for STEVE

This drives STEVE's da Vinci PSMs from Rokoko Smartgloves (and Coil Pro) the way the surgeon console
drives them from the MTMs. It replaces two earlier integrations that did not work (see *Audit* below).

```
Rokoko Studio ──UDP 14043──► RokokoLiveReceiver ──► SteveRokokoTeleop ──► PsmArm (IK + joints) ──► STEVE
 (gloves, Coil Pro)          wrist pose, pinch,       clutch, camera-frame     absolute joint values     JawMapper, IsPinchable*,
                             finger curl              mapping, jaw, arm        + jaw (JointJaw-          VFs, LogData see the
                                                      switching, homing        Subscriber.jawPosition)   same signals ROS writes
```

## Files

| File | Role |
|---|---|
| `Runtime/RokokoLiveReceiver.cs` | Own UDP listener for the Studio Live stream (JSON or LZ4). Picks the actor, extracts wrist pose, thumb-index pinch distance and finger curl per hand. |
| `Runtime/PsmArm.cs` | One PSM: finds the 6 dVRK joints by name, reads axes/limits from the URDF joints, writes **absolute** joint values, damped-least-squares IK, ROS hand-over. |
| `Runtime/SteveRokokoTeleop.cs` | The controller: modes, clutch, camera-frame mapping, jaw/grasp, arm assignment and switching, homing, calibration, HUD. |
| `Runtime/KeyboardMouseHands.cs` | Keyboard/mouse hands (Simulated mode, and position source in Gloves-only mode). |
| `Runtime/Filters.cs` | One Euro filters (jitter removal with minimal lag). |
| `Runtime/RokokoStreamEmulator.cs` | Sends fake Studio packets to localhost for testing without Studio/hardware (disabled by default). |
| `Editor/SteveRokokoSetup.cs` | Menu **STEVE ▸ Rokoko Teleop** (add rig to the open scene or all task scenes, remove, select prefab). |
| `SteveRokokoTeleop.prefab` | The rig. One instance is already in every task scene; edit the prefab to change settings everywhere. |

## Rokoko Studio setup

1. Assign the Smartgloves (and later the Coil Pro) to an actor and calibrate in Studio as usual.
2. Livestreaming: add a Unity (or custom) target to `127.0.0.1`, port **14043**. LZ4 on or off both work.
   Raise the stream rate if Studio allows it (it currently streams at 30 fps; 60+ fps feels better).
3. Do **not** also put a Rokoko `StudioManager` in the scene: only one listener can own the port.
4. With several actors in Studio, set `Actor Name` on the receiver; otherwise the first actor with gloves is used.

### Streaming to the Quest (VR build)

1. Put the PC running Rokoko Studio and the Quest on the **same Wi-Fi network**, ideally a dedicated 5 GHz router or
   the PC's own hotspot. Campus and office networks often block traffic between devices (client isolation): then
   nothing arrives at all.
2. In STEVE choose **Input: Gloves** in the console menu. The line at the bottom of the menu shows the headset's IP
   address and the port (for example `192.168.1.42 port 14043`). The same hint shows under the screen while
   nothing arrives.
3. In Rokoko Studio, add a Unity (or custom, JSON v3) live-stream target with **that IP address** and port **14043**.
   Turn LZ4 on (smaller packets survive Wi-Fi better) and set the highest stream rate Studio offers.
4. The menu line turns green: `Gloves: 'actor' from <PC address>, NN fps, both gloves`.
5. Give the Quest a fixed IP address in the router (DHCP reservation). Otherwise the address can change and
   Studio's target has to be updated.

The receiver holds the Quest's Wi-Fi in low-latency mode while it listens. Otherwise Android's power saving delivers
the packets in bursts and the hands move jerkily. It adds the WAKE_LOCK and Wi-Fi multicast permissions to the build
(`Editor/SteveRokokoAndroidManifest.cs`; no prompt on the headset). It reopens the socket after the headset sleeps or
the network drops. While STEVE is in the background it frees the port, so OramaVR's own receiver can bind it.

**Position without the Coil Pro.** The gloves give rotation and fingers only. The wrist position then comes from the
headset's hand tracking, which often loses gloved hands. A Quest controller held in the gloved hand, or strapped to
the wrist or the back of the hand, gives the position instead; the hand re-anchors when the position source
changes. Without either, that arm holds still and a message says why.

## Modes (F2 cycles)

| Mode | Position | Rotation + jaw | Use |
|---|---|---|---|
| **GlovesOnly** | keyboard/mouse | gloves | Before the Coil Pro is set up. Smartgloves alone give orientation and fingers but no absolute wrist translation. |
| **CoilPro** (default at Play) | gloves (Coil Pro) | gloves | Once the Coil Pro is set up in Studio. Fully hands-free. |
| **Simulated** | keyboard/mouse | keyboard/mouse | No hardware at all. |

If the glove stream drops, a hand falls back to keyboard/mouse (`Simulate When No Stream`), so the scene is always usable.

## Controls

| Key | Action |
|---|---|
| F1 | Glove teleop on/off. Off returns the arms to ROS/dVRK without a jump. |
| F2 | Cycle mode |
| F3 | Calibrate **open hand**: both hands relaxed, open, palms down, fingers toward the screen. Also sets which way you face. |
| F4 | Calibrate **pinch**: touch thumb and index tips on both hands. |
| F5 | Home the controlled tools to just above the task in view |
| Space (hold) | Clutch, like the dVRK clutch pedal: reposition your hands, the tools stay still. The ROS clutch pedal also works. |
| `[` / `]` | Give the left / right hand the next free arm (PSM1, PSM2, PSM3 ...) |
| `\` | Swap the arms of the two hands |
| F9 / F10 | Target markers / HUD |
| Keyboard hand | Tab = which hand; I/K, J/L, Y/H = forward/back, left/right, up/down; middle-drag = move in screen plane; right-drag = rotate wrist, + wheel = roll; wheel = jaw; G (hold) = close jaw; Shift = fine |

These avoid STEVE's own keys (Esc, O, V, R, D, 0-9, left mouse).

## How the mapping works

- **Relative, clutch-based**: when a hand engages, its pose and the tool tip pose are anchored; afterwards the
  tip follows the hand displacement × `Motion Scale` (default 0.35) and the hand rotation 1:1. Engaging,
  clutching, switching arms, changing mode or losing tracking re-anchors instead of jumping.
- **Camera frame**: hand right moves the tool right on screen, forward moves it into the screen, up moves it up.
  The view camera is the display-1 camera STEVE renders (`CameraR`).
- **Jaw**: closure = max(thumb-index pinch, fist), using your calibration. It latches closed at 80 % and opens
  below 60 % (hysteresis), and is written to `JointJawSubscriber.jawPosition` in the ROS convention
  (open 1, closed −2, grasp below −1.5), so STEVE's grasping works unchanged.
- **Homing**: every STEVE scene starts with the PSMs retracted and outside the camera view (the dVRK normally
  homes them). On activation, F5, or switching to a never-used arm, the tool is moved over ~1 s to just above
  the surface the camera sees, using yaw/pitch/insertion only, with a neutral wrist and open jaw.
- **Multi-arm**: every `psmN` in the scene is found automatically. PSM1/PSM2 start on the right/left hand by
  screen side; extra arms start parked. A parked arm holds its pose and grip, like the real robot.

## 2026-11-20: parallelogram, IK and VR holds

- **Pitch pivots about the port.** The dVRK pitch drives the whole parallelogram (back +q, bottom -q, end +q,
  front +q, top -q). Only `pitch_end_link` used to be rotated, so a pitched shaft missed the remote centre by
  64-90 mm. `PsmArm` now turns `pitch_end` rigidly about `psmN_remote_center_link` (exact even for PSM1, whose
  `pitch_end` is parented under `pitch_back/Collisions`) and the other links by their mimic signs: 0.01 mm.
- **IK:** yaw / pitch / insertion in closed form about the port, wrist by damped least squares (decoupled, like
  the robot), nearest reachable pose when the target is out of reach, wrist kept off its singularity. Settings:
  `decoupled`, `outerIterations`, `wristDamping`, `wristPitchMargin`, `limitTolerance`.
- **Teleop:** `useMappingRotation` / `mappingRotation` (frame frozen per hand at engage), `slideAtLimits`, joint
  speed caps, `hold` (pause), per-hand `externalHold`, `Reanchor()`, `requireGripMatch`, `Tick(dt)`.
- Offline test at 1:3 and 1:2: no joint jumps or flips, the tip tracks the hand to about 0.2 mm per frame.

## Verified in the Editor (play mode)

- Tip tracking: hand moved 5/3/4 cm and rotated 30° → tip moved 24.74 mm (expected 24.75), position error
  0.010 mm, orientation error 0.000°. IK residual is typically below 0.03 mm across the workspace.
- Grasp: tool driven onto the Suturing needle, closed → `IsPinchableDuo` pinched, `FixedJoint` to `PSM_TIP`,
  needle carried 2.4 cm, released on opening.
- Clutch: hand moved 10 cm and rotated 40° while clutched → tool moved 0 mm; no jump on release.
- ROS hand-over: writers re-enabled with consistent state, insertion stabilizer restored, re-take jump 0.001 mm.
- Live Rokoko Studio stream (actor "Newton", both gloves, LZ4, 30 fps) received and parsed.
- CoilPro mode over the emulator (LZ4, ~60 fps): both tips follow, pinches latch and release the grasp.
- Three arms (PSM3 cloned at runtime): discovery, `[`/`]` cycling, parked arms holding, homing of new arms.
- Scenes Suturing, Training1, Training1_LR, Thymectomy and LiverResection load and home correctly.

## Before the first session with the Coil Pro

1. Set up the Coil Pro in Studio so the glove actor gets positional tracking, and check the hands move in Studio.
2. In Unity press F2 until the HUD says **CoilPro**, hold the open-hand pose and press F3, pinch and press F4.
3. Adjust `Motion Scale` on the prefab to taste (0.2 to 0.5 is the dVRK range).

Not yet tested with a real Coil Pro (it is not here yet). The CoilPro path uses the same stream fields as the
emulator test, so the remaining unknown is the Studio side (actor/tracker setup), not the Unity code.

---

## Audit of the previous integration (now archived)

The earlier work was moved, not deleted, to `_Archive_PreviousRokokoIntegration/` at the project root
(outside `Assets/`, so Unity ignores it).

**Architecture**
1. Two complete, competing integrations (`Assets/Scripts/Rokoko`, ~15 files, and `Assets/GloveTeleop`, ~45 files)
   were active at the same time and wrote the same PSM joints in the same frame.
2. `RokokoPSMController` was added to `world.prefab`, so it ran in every scene, plus three separate
   `RuntimeInitializeOnLoadMethod` bootstraps injected more rigs into every scene at play time.
3. The vendor Rokoko package was patched: `StudioManager` routed any actor to any override and rewrote its
   `profileName`.
4. STEVE's `IsPinchable*` scripts were rewired to a new static `RokokoGrabProvider` instead of the native jaw
   signal, which `GloveTeleop` then fed through reflection.

**Kinematics**
5. The IK was CCD with `Quaternion.FromToRotation`, which rotates each link about an arbitrary axis instead of its
   hinge axis, ignores joint limits and breaks the remote centre of motion, so the instrument came apart visually.
6. Insertion wrote `localPosition.y` with invented limits (−0.10 to 0.45 m; the real range is 0 to 0.24 m).
7. Wrist "alignment" slerped whole world rotations of three links toward the target.
8. Joint updates were incremental, so errors accumulated (drift), on top of STEVE's own drift hack.
9. Glove depth was thrown away (planar tracking only) and replaced by keyboard keys.
10. Nothing brought the tools into the camera view: in all scenes they start retracted and off-screen.

**Jaw and integration**
11. Jaw angles were hard-coded with PSM1's JawMapper constants for every arm, used a −3.2 range (ROS uses 1 to −2),
    and overwrote the gripper transforms that `JawMapper` already drives.
12. `GameObject.Find("Manager")` every frame, and the ROS clutch pedal's `pressed` flag was overwritten.

**Restored or fixed in STEVE itself**
- `IsPinchable.cs`, `IsPinchableDuo.cs`, `IsPinchableLocal.cs`, `IsPinchableDuoLocal.cs`: back to the native
  `jawPosition < −1.5` signal (the earlier null-safety fixes are kept).
- `Rokoko/Scripts/Mono/StudioManager.cs`: actor-hijacking fallback removed.
- `world.prefab` and `Suturing.unity`: old components removed.
- Build scene list was empty, so STEVE's own number-key scene switching (`Manager`) could not load any scene.
  The 10 task scenes are now registered in the order `Manager` expects.

**Pre-existing, not changed:** `SCENETEMPLATE.unity` references a missing `Manager` prefab. In PSM1 the
`pitch_end_link` is parented under `pitch_back_link/Collisions` (unlike PSM2); the IK works on the real
transform chain, so this does not affect accuracy.
