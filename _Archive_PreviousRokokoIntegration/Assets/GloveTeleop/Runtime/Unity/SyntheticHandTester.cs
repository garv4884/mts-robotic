using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace GloveTeleop.Unity
{
    [Serializable]
    public struct JointSnapshot
    {
        public double yaw;        // joint 0: base yaw
        public double pitch;      // joint 1: base pitch
        public double insertion;  // joint 2: prismatic insertion
        public double roll;       // joint 3: tool roll
        public double wristPitch; // joint 4: wrist pitch
        public double wristYaw;   // joint 5: wrist yaw
        public double jaw;        // jaw angle
        public Vector3 tipPos;    // tip world pos
    }

    [Serializable]
    public struct TestReport
    {
        public string testName;
        public string armId;
        public JointSnapshot initial;
        public JointSnapshot final;
        public double deltaYaw;
        public double deltaPitch;
        public double deltaInsertion;
        public double deltaRoll;
        public double deltaWristPitch;
        public double deltaWristYaw;
        public double deltaJaw;
        public Vector3 deltaTip;
        public bool passed;
        public string summary;
    }

    public sealed class SyntheticHandTester : MonoBehaviour
    {
        public static SyntheticHandTester Instance { get; private set; }

        public bool isRunning;
        public string currentPhase = "Idle";
        public TestReport lastReport;

        Vec3 pendingVirtualDeltaLeft;
        Vec3 pendingVirtualDeltaRight;

        void Awake()
        {
            Instance = this;
        }

        void OnEnable()
        {
            var ctrl = GloveTeleopController.Instance;
            if (ctrl != null) ctrl.BeforeStep += OnBeforeStep;
        }

        void OnDisable()
        {
            var ctrl = GloveTeleopController.Instance;
            if (ctrl != null) ctrl.BeforeStep -= OnBeforeStep;
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        void OnBeforeStep(TeleopCommands cmd)
        {
            if (cmd == null) return;
            cmd.virtualDelta[0] += pendingVirtualDeltaLeft;
            cmd.virtualDelta[1] += pendingVirtualDeltaRight;
            pendingVirtualDeltaLeft = Vec3.Zero;
            pendingVirtualDeltaRight = Vec3.Zero;
        }

        public void InjectVirtualDelta(HandSide side, Vec3 delta)
        {
            if (side == HandSide.Left) pendingVirtualDeltaLeft += delta;
            else pendingVirtualDeltaRight += delta;
        }

        public static HandSample CreateSample(Vec3 wristPos, Quat wristRot, double closure, bool pinch, double timestamp)
        {
            var s = new HandSample
            {
                valid = true,
                fingersValid = true,
                timestamp = timestamp,
                wristPosition = wristPos,
                wristRotation = wristRot
            };

            double bend = closure * 75.0 * MathUtil.Deg2Rad;
            for (int f = 0; f < 5; f++)
            {
                Vec3 p = f == 0 ? new Vec3(0.02, 0, 0.03) : new Vec3(-0.03 + f * 0.015, 0, 0.09);
                Vec3 pos = wristPos + wristRot * p;
                for (int j = 0; j < 4; j++)
                {
                    Quat local = Quat.AngleAxis(bend * Math.Min(j + 1, 3) * 0.33, Vec3.Right);
                    Quat rot = wristRot * local;
                    s.SetJoint((Finger)f, (FingerJoint)j, pos, rot);
                    Vec3 dir = bend == 0 ? (f == 0 ? Vec3.Right : Vec3.Forward) : Vec3.Forward;
                    pos = pos + rot * (dir * 0.025);
                }
            }

            if (pinch)
            {
                Vec3 indexTip = s.Position(Finger.Index, FingerJoint.Tip);
                s.SetJoint(Finger.Thumb, FingerJoint.Tip, indexTip, s.Rotation(Finger.Thumb, FingerJoint.Tip));
            }

            return s;
        }

        public JointSnapshot CaptureArm(string armId)
        {
            var snap = new JointSnapshot();
            var ctrl = GloveTeleopController.Instance;
            if (ctrl == null || ctrl.Engine == null) return snap;

            double[] q = ctrl.Engine.JointValues(armId);
            if (q != null && q.Length >= 6)
            {
                snap.yaw = q[0];
                snap.pitch = q[1];
                snap.insertion = q[2];
                snap.roll = q[3];
                snap.wristPitch = q[4];
                snap.wristYaw = q[5];
            }

            var tipGo = GameObject.Find(armId == "psm1" ? "PSM_TIP" : "PSM_TIP2");
            if (tipGo != null)
            {
                snap.tipPos = tipGo.transform.position;
            }

            var arms = ctrl.Arms;
            foreach (var a in arms)
            {
                if (string.Equals(a.Id, armId, StringComparison.OrdinalIgnoreCase) && a.HasJaw)
                {
                    snap.jaw = a.ReadJaw();
                    break;
                }
            }

            return snap;
        }

        public void ResetArmToBaseline(string armId)
        {
            var ctrl = GloveTeleopController.Instance;
            if (ctrl == null) return;
            foreach (var a in ctrl.Arms)
            {
                if (string.Equals(a.Id, armId, StringComparison.OrdinalIgnoreCase))
                {
                    double[] qHome = new double[] { 0.0, 0.0, 0.10, 0.0, 0.0, 0.0 };
                    a.WriteJointValues(qHome);
                    if (a.HasJaw) a.WriteJaw(3.0);
                    break;
                }
            }
        }

        public TestReport BuildReport(string testName, string armId, JointSnapshot init, JointSnapshot fin, Func<JointSnapshot, JointSnapshot, bool> passCheck, string desc)
        {
            var r = new TestReport
            {
                testName = testName,
                armId = armId,
                initial = init,
                final = fin,
                deltaYaw = fin.yaw - init.yaw,
                deltaPitch = fin.pitch - init.pitch,
                deltaInsertion = fin.insertion - init.insertion,
                deltaRoll = fin.roll - init.roll,
                deltaWristPitch = fin.wristPitch - init.wristPitch,
                deltaWristYaw = fin.wristYaw - init.wristYaw,
                deltaJaw = fin.jaw - init.jaw,
                deltaTip = fin.tipPos - init.tipPos,
                passed = passCheck(init, fin),
                summary = desc
            };
            lastReport = r;
            return r;
        }
    }
}
