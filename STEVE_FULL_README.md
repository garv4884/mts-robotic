# STEVE — Surgical Training Enhanced Virtual Environment
## Full Technical Reference & Project Documentation

> Developed at the **Medical Robotics Section** of [NearLab](https://nearlab.polimi.it/),  
> Department of Electronics, Information and Bioengineering — *Politecnico di Milano*  
> **Maintainer:** Alberto Rota | **Supervisor:** Prof. Elena De Momi, PhD

---

## Table of Contents
1. [Project Overview](#1-project-overview)
2. [System Architecture](#2-system-architecture)
3. [Hardware — The da Vinci Surgical System](#3-hardware--the-da-vinci-surgical-system)
4. [ROS Integration & Data Inputs](#4-ros-integration--data-inputs)
5. [Unity Scenes & Surgical Tasks](#5-unity-scenes--surgical-tasks)
6. [Virtual Fixtures (Haptic + Visual Guidance)](#6-virtual-fixtures-haptic--visual-guidance)
7. [Data Logging](#7-data-logging)
8. [Project File Structure](#8-project-file-structure)
9. [Setup & Running Instructions](#9-setup--running-instructions)
10. [Future Work](#10-future-work)

---

## 1. Project Overview

**STEVE** is a simulated surgical training platform that integrates directly with the **da Vinci Surgical System** (specifically the **dVRK** — da Vinci Research Kit). It provides:

- A real-time 3D surgical simulation driven by actual robot joint states
- Visuo-haptic assistance (Virtual Fixtures) that guide trainees in performing surgical tasks correctly
- Multiple surgical training scenes from simple exercises to full procedures
- Data logging of all performance metrics per trial

The system is a **closed-loop control system**: the surgeon operates the daVinci MTMs (Master Tool Manipulators = the hand controllers at the surgeon console), their motion is relayed via ROS topics into Unity where virtual PSMs (Patient-Side Manipulators = the robot arms) mirror the motion. Unity then computes haptic guidance forces and sends them back via ROS to the MTMs — the surgeon physically feels the guidance.

---

## 2. System Architecture

```
┌─────────────────────────────────────────────────────────────────────┐
│                        da Vinci Hardware                            │
│                                                                     │
│   [Surgeon Console]        [Patient Cart]                           │
│   MTM-Left  MTM-Right  ←── Teleoperation ──→  PSM1  PSM2  ECM      │
│   (hand controllers)                          (robot arms) (camera) │
└────────────┬───────────────────────────────────────────────────────┘
             │ ROS Topics (via dVRK package)
             ▼
┌─────────────────────────────────────┐
│         ROS (Ubuntu/Linux)          │
│  - dVRK node publishes joint states │
│  - rosbridge_server (ws port 9090)  │
│  - Subscribes to wrench commands    │
└──────────────┬──────────────────────┘
               │ WebSocket (ws://192.168.1.2:9090)
               ▼
┌─────────────────────────────────────────────────────────────────────┐
│                          Unity (STEVE)                              │
│                                                                     │
│  [RosConnector] ←→ [RosBridgeClient]                                │
│        │                                                            │
│        ├── SUBSCRIBERS (ROS → Unity)                                │
│        │     • PSM1/PSM2 Joint States → move virtual arms          │
│        │     • MTM Jaw states → control gripper                    │
│        │     • Pedal buttons (Clutch/Coag/BiCoag/+/−)              │
│        │     • Effort mode string → enable/disable haptics         │
│        │                                                            │
│        ├── PUBLISHERS (Unity → ROS)                                 │
│        │     • WrenchRight / WrenchLeft → haptic force to MTMs     │
│        │     • WrenchFT (force+torque) → extended haptic feedback  │
│        │                                                            │
│        └── VIRTUAL FIXTURES (computed in Unity)                     │
│              • TrajectoryGuidanceVF                                 │
│              • TrajectoryOrientationGuidanceVF                      │
│              • SurfaceGuidanceVF / SurfaceAvoidanceVF               │
│              • ObstacleAvoidanceForceFieldVF                        │
│              • ConeApproachGuidanceVF                               │
└─────────────────────────────────────────────────────────────────────┘
```

---

## 3. Hardware — The da Vinci Surgical System

Yes — this is built **specifically for the da Vinci Surgical System**, a robotic surgical platform made by Intuitive Surgical. The project uses the open-source **dVRK (da Vinci Research Kit)** interface.

### Robot Components Simulated

| Component | Full Name | Role |
|-----------|-----------|------|
| **PSM1** | Patient-Side Manipulator 1 | Right surgical arm |
| **PSM2** | Patient-Side Manipulator 2 | Left surgical arm |
| **ECM** | Endoscopic Camera Manipulator | The laparoscopic camera arm |
| **MTM-R** | Master Tool Manipulator Right | Right surgeon hand controller |
| **MTM-L** | Master Tool Manipulator Left | Left surgeon hand controller |
| **SUJ** | Setup Joints | Passive positioning arms that hold PSMs/ECM |

### Joint Hierarchy (from `Global.cs`)

**PSM1 Tooltip Path:**
```
ROBOT → world → base_link → suj_psm1_L0 → suj_psm1_L1 → suj_psm1_L2
→ suj_psm1_L3 → suj_psm1_L4 → psm1 → psm1_base_link → psm1_yaw_link
→ psm1_pitch_back_link → psm1_pitch_end_link → psm1_main_insertion_link
→ psm1_tool_roll_link → psm1_tool_pitch_link → psm1_tool_yaw_link
→ psm1_tool_gripper2_link → **PSM_TIP**
```

**PSM2 Tooltip Path:**
```
ROBOT → world → base_link → suj_psm2_L0 → ... → psm2_tool_yaw_link
→ psm2_tool_gripper2_link → **PSM_TIP2**
```

The models are loaded as **URDF** (Unified Robot Description Format) files and driven by `URDFJoint.cs` and `URDFRobot.cs`.

---

## 4. ROS Integration & Data Inputs

### 4.1 Connection Setup

The Unity app connects to a **rosbridge_server** running on the ROS machine:

- **Protocol:** WebSocket  
- **Default IP:** `192.168.1.2` (configurable in Inspector via `ROSBRIDGE_SERVER_URI.cs`)  
- **Default Port:** `9090`  
- **Script:** [`RosConnector.cs`](Assets/RosSharp/Scripts/RosBridgeClient/RosCommuncation/RosConnector.cs)

When Unity starts, the `RosConnector.Awake()` method reads the IP/port, opens a WebSocket connection in a background thread, and waits up to 10 seconds for confirmation. The UI shows **green** when connected, **red** when disconnected.

---

### 4.2 ROS Data INPUTS (Subscribed Topics)

Unity receives the following data streams from ROS — **9 distinct data input categories:**

| # | Subscriber Script | ROS Topic/Type | What It Provides |
|---|------------------|----------------|-----------------|
| 1 | `JointStateSubscriber.cs` | `sensor_msgs/JointState` | **PSM1 & PSM2 joint angles** — drives all 7 DOF of each arm in Unity |
| 2 | `JointJawSubscriber.cs` | `sensor_msgs/JointState` | **Jaw/gripper opening angle** — controls the tool jaw in Unity |
| 3 | `EffortModeSubscriber.cs` / `EffortModeSubscriberRight.cs` / `EffortModeSubscriberLeft.cs` | `std_msgs/String` | **Control mode string** — detects if MTM is in `EFFORT_MODE` (haptics enabled) or `TRAJECTORY_MODE` (haptics off) |
| 4 | `PedalClutchSubscriber.cs` | `sensor_msgs/Joy` | **Clutch pedal state** — when pressed, disengages teleoperation |
| 5 | `PedalCoagSubscriber.cs` | `sensor_msgs/Joy` | **Monopolar coagulation pedal** — used to toggle Virtual Fixtures on/off |
| 6 | `PedalBiCoagSubscriber.cs` | `sensor_msgs/Joy` | **Bipolar coagulation pedal** — used to toggle data logging on/off |
| 7 | `PedalPlusSubscriber.cs` | `sensor_msgs/Joy` | **Plus pedal** — loads next random training scene |
| 8 | `PedalMinusSubscriber.cs` | `sensor_msgs/Joy` | **Minus pedal** — reloads the current scene |
| 9 | `WrenchSubscriber.cs` | `geometry_msgs/WrenchStamped` | **External wrench data** — reads force/torque from external sources if applicable |

**Total: 9 distinct ROS data input channels** (though there are also additional secondary connections via UDP for the legacy DVRK namespace at port `8051`).

---

### 4.3 ROS Data OUTPUTS (Published Topics)

Unity sends computed haptic forces back to ROS:

| Publisher Script | ROS Message Type | What It Sends |
|-----------------|-----------------|---------------|
| `WrenchPublisherRight.cs` | `geometry_msgs/Wrench` | Force vector (X,Y,Z) to **MTM-Right** |
| `WrenchPublisherLeft.cs` | `geometry_msgs/Wrench` | Force vector (X,Y,Z) to **MTM-Left** |
| `WrenchPublisher.cs` | `geometry_msgs/Wrench` | Combined/single-arm wrench |
| `WrenchFTPublisherRight.cs` | `geometry_msgs/WrenchStamped` | Force + **Torque** to MTM-Right |
| `WrenchFTPublisherLeft.cs` | `geometry_msgs/WrenchStamped` | Force + **Torque** to MTM-Left |
| `WrenchFTPublisher.cs` | `geometry_msgs/WrenchStamped` | Combined Force+Torque |

### 4.4 The "ROS Client or Provider" Prompt

When you run this in Unity, it asks you to choose because **RosSharp** supports two roles:
- **Client (Subscriber):** Unity *listens* to ROS topics (receives data)
- **Provider (Publisher/Service Provider):** Unity *sends* data to ROS

In STEVE, Unity acts as **both** — it subscribes to joint state and pedal data, and publishes wrench forces back. The prompt lets you select the connection direction for each `RosConnector` component in the scene. For normal operation, Unity should be configured as a **client** (subscriber) for joint states and a **publisher** for wrenches.

---

## 5. Unity Scenes & Surgical Tasks

The project contains **10 Unity scenes:**

| Scene | Description | Arms Used |
|-------|-------------|-----------|
| `Playground.unity` | Free sandbox environment | PSM1+PSM2 |
| `Training1.unity` | Basic trajectory following | PSM1 |
| `Training1_LR.unity` | Training1 with Left-Right dual arm | PSM1+PSM2 |
| `Training2.unity` | Wrist dexterity exercises | PSM1 |
| `Training3.unity` | Steady-hand tasks (peg board style) | PSM1 |
| `Training4.unity` | Visual abstraction exercises | PSM1 |
| `Thymectomy.unity` | Simulated thymus removal | PSM1+PSM2 |
| `Nephrectomy.unity` | Simulated kidney removal | PSM1+PSM2 |
| `LiverResection.unity` | Simulated liver surgery | PSM1+PSM2 |
| `Suturing.unity` | Simulated suturing procedure | PSM1+PSM2 |

### Key Surgical Skills Tested
- **Wrist Dexterity:** Complex orientations of the surgical wrist
- **Steady Hand:** Adherence to prescribed trajectories
- **Visual Abstraction:** Operating in partially occluded areas
- **Hand-to-Hand Cooperation:** Passing objects between PSM1 and PSM2

---

## 6. Virtual Fixtures (Haptic + Visual Guidance)

Virtual Fixtures (VFs) are the core innovation. They are force fields computed in Unity and sent back to the hardware as haptic sensations:

| VF Script | Type | What It Does |
|-----------|------|--------------|
| `TrajectoryGuidanceVF.cs` | Attraction | Pulls the single-arm tool toward a pre-planned path |
| `TrajectoryGuidanceVFRL.cs` | Attraction | Same, but independently for Right and Left arms |
| `TrajectoryOrientationGuidanceVF.cs` | Attraction + Torque | Guides tool position AND orientation along a path |
| `TrajectoryOrientationGuidanceVFRL.cs` | Attraction + Torque | Same, for both arms independently |
| `ObstacleAvoidanceForceFieldVF.cs` | Repulsion | Pushes tool away from obstacle point clouds |
| `SurfaceGuidanceVF.cs` | Attraction | Constrains tool to a 3D surface |
| `SurfaceOrientationGuidanceVF.cs` | Attraction + Torque | Constrains position + orientation to a surface |
| `SurfaceAvoidanceVF.cs` | Repulsion | Pushes tool away from a forbidden surface/mesh |
| `ConeApproachGuidanceVF.cs` | Attraction | Guides tool to approach a target through a cone |

### Force Aggregation
`SumForces.cs` (single arm) and `SumForcesRL.cs` (dual arm) collect all active VF outputs, apply:
- **Damping** (velocity-proportional opposing force)
- **Min/Max clamping** (0–3 N force, 0–0.01 Nm torque by default)
- Send the final vector to the Wrench publishers

### Visual Feedback (Color Coding)
Tools and objects change color based on proximity to targets:
- 🟢 Green = correct position/orientation
- 🟡 Yellow-Orange = approaching error
- 🔴 Red = error / danger zone

---

## 7. Data Logging

`LogData.cs` — toggled via `R` key or BiCoag pedal — saves per-trial CSV files containing:

- **Timestamp** (real-time since startup)
- **Tool position** (X, Y, Z) and **forward direction vector**
- **All active VF force vectors** and distances/angles
- **Assistance on/off** and **assistance factor** (0–1 scaling)
- **Clutch pedal state**
- **Distance from camera**

Files are saved to a subject-specific directory, organized by task name and trial number.

---

## 8. Project File Structure

```
STEVE-main/
├── Assets/
│   ├── Scripts/                    # Main game logic
│   │   ├── dvrk/                   # Sub-directory for dVRK-specific scripts
│   │   ├── Manager.cs              # Scene manager, key bindings, VF toggle
│   │   ├── Global.cs               # Global constants (paths, assistance factor)
│   │   ├── LogData.cs              # Data recording per trial
│   │   ├── ROSBRIDGE_SERVER_URI.cs # IP/Port configuration
│   │   ├── SumForces.cs            # Single-arm haptic aggregation
│   │   ├── SumForcesRL.cs          # Dual-arm haptic aggregation
│   │   ├── WrenchPublisher*.cs     # Haptic output to ROS (force)
│   │   ├── WrenchFTPublisher*.cs   # Haptic output to ROS (force+torque)
│   │   ├── EffortModeSubscriber*.cs # MTM mode detection
│   │   ├── PedalClutch/Coag/BiCoag/Plus/MinusSubscriber.cs
│   │   ├── JointJawSubscriber.cs   # Gripper state
│   │   ├── TrajectoryGuidanceVF*.cs # Path-following guidance
│   │   ├── SurfaceGuidanceVF*.cs   # Surface-constrained guidance
│   │   ├── ObstacleAvoidanceForceFieldVF.cs
│   │   └── ConeApproachGuidanceVF.cs
│   ├── dvrk/                       # dVRK package (Johns Hopkins)
│   │   └── Scripts/
│   │       ├── PSM.cs              # PSM joint state handler (7 DOF)
│   │       ├── MTM.cs              # MTM joint state handler
│   │       ├── ECM.cs              # Camera arm handler
│   │       ├── UDPClient.cs        # UDP fallback data channel (port 8051)
│   │       ├── URDFJoint.cs        # URDF joint control
│   │       └── URDFRobot.cs        # URDF robot base class
│   ├── RosSharp/                   # ROS-Unity bridge (Siemens/MIT)
│   │   └── Scripts/RosBridgeClient/
│   │       ├── RosConnector.cs     # WebSocket connection manager
│   │       ├── JointStateSubscriber.cs
│   │       ├── JointStatePublisher.cs
│   │       ├── PoseStampedSubscriber.cs
│   │       └── ...
│   ├── PSM.prefab                  # Single PSM arm prefab
│   ├── ROBOT.prefab                # Full da Vinci robot prefab
│   ├── world.prefab                # World environment prefab
│   ├── Training1.unity → Training4.unity
│   ├── Thymectomy.unity
│   ├── Nephrectomy.unity
│   ├── LiverResection.unity
│   ├── Suturing.unity
│   └── Playground.unity
├── rosws/                          # ROS workspace (catkin)
│   └── src/                        # ROS package source
├── Notes/readme/                   # Documentation images
├── Papers/                         # Research papers
├── Assessment/                     # Assessment data
└── Essay/                          # Project reports
```

---

## 9. Setup & Running Instructions

### Prerequisites
- **Unity 2020.3 LTS** or later
- **ROS Noetic** (Ubuntu 20.04) or ROS Melodic (18.04)
- **dVRK package** installed on ROS machine
- **rosbridge_suite** ROS package (`sudo apt install ros-noetic-rosbridge-suite`)
- Network connectivity between Unity PC and ROS machine

### Step-by-Step

1. **On the ROS Machine:**
   ```bash
   # Start rosbridge
   roslaunch rosbridge_server rosbridge_websocket.launch
   
   # In a separate terminal, start dVRK
   roslaunch dvrk_robot dvrk_system_Clinical.launch
   ```

2. **In Unity:**
   - Open the project in Unity
   - Select the `ROBOT` GameObject in the scene
   - In the `ROSBRIDGE_SERVER_URI` component, set the IP address of your ROS machine
   - When prompted for "ROS Client or Provider" → select **Client** for subscribers, **Provider** for publishers
   - Press Play

3. **Key Bindings (runtime):**

| Key | Action |
|-----|--------|
| `V` | Toggle Virtual Fixtures on/off |
| `R` | Toggle data logging |
| `D` | Toggle debug mode |
| `O` | Safety override — zero out all haptic forces |
| `ESC` | Quit application |
| `0` | Load Playground |
| `1–4` | Load Training 1–4 |
| `5` | Load Thymectomy |
| `6` | Load Nephrectomy |
| `7` | Load Liver Resection |
| `8` | Load Suturing |
| `9` | Load Training 1 LR (dual arm) |

---

## 10. Future Work (from original project roadmap)

- New surgical training tasks
- Improved GUI and scene navigation
- Task adaptivity based on trainee performance
- Progress monitoring and multi-day database
- Camera control via pedalboard
- Collision-based haptic feedback
- Reinforcement Learning for autonomous task execution
- Adaptive training with ML-driven difficulty adjustment

---

*This document was auto-generated based on full source code analysis of the STEVE project.*
