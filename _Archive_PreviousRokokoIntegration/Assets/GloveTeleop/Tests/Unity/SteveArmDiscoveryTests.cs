using System.Collections.Generic;
using GloveTeleop.Unity;
using NUnit.Framework;
using UnityEngine;

namespace GloveTeleop.Tests.Unity
{
    // stand ins with the same type names the discovery looks for in steve
    public class JointJawSubscriber : MonoBehaviour
    {
        public float jawPosition;
    }

    public class JointStateWriter : MonoBehaviour
    {
    }

    public class StabilizeInsertionLink : MonoBehaviour
    {
    }

    public class UnrelatedBehaviour : MonoBehaviour
    {
    }

    [TestFixture]
    public class SteveArmDiscoveryTests
    {
        GameObject root;

        [TearDown]
        public void TearDown()
        {
            if (root != null) Object.DestroyImmediate(root);
        }

        static Transform Child(Transform parent, string name, Vector3 localPos, Quaternion localRot)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = localRot;
            return go.transform;
        }

        static void Hinge(Transform t, float min, float max)
        {
            var h = t.gameObject.AddComponent<HingeJoint>();
            h.axis = Vector3.up;
            h.useLimits = true;
            h.limits = new JointLimits { min = min, max = max };
        }

        static void Prismatic(Transform t)
        {
            var c = t.gameObject.AddComponent<ConfigurableJoint>();
            c.axis = Vector3.up;
        }

        static Transform BuildPsm(Transform parent, string prefix, Vector3 offset)
        {
            Transform b = Child(parent, prefix + "_base_link", offset, Quaternion.Euler(0, 30, 0));
            Transform yaw = Child(b, prefix + "_yaw_link", new Vector3(0, 0.1f, 0), Quaternion.Euler(-90, 0, 0));
            Hinge(yaw, -92f, 91f);
            Transform back = Child(yaw, prefix + "_pitch_back_link", new Vector3(0.0295f, 0, 0.5185f), Quaternion.Euler(0, 0, -15.5f));
            Transform bottom = Child(back, prefix + "_pitch_bottom_link", new Vector3(0.04178f, 0.15007f, -0.0137f), Quaternion.identity);
            Transform end = Child(bottom, prefix + "_pitch_end_link", new Vector3(-0.52f, 0, -0.0155f), Quaternion.Euler(0, 90, 0));
            Hinge(end, -54f, 54f);
            Transform ins = Child(end, prefix + "_main_insertion_link", Vector3.zero, Quaternion.Euler(90, 0, 0));
            Prismatic(ins);
            Transform roll = Child(ins, prefix + "_tool_roll_link", new Vector3(0, 0.4162f, 0), Quaternion.identity);
            Hinge(roll, -180f, 180f);
            Transform tp = Child(roll, prefix + "_tool_pitch_link", new Vector3(0, 0.0091f, 0), Quaternion.Euler(-90, 0, 0));
            Hinge(tp, -90f, 90f);
            Transform ty = Child(tp, prefix + "_tool_yaw_link", new Vector3(0.0102f, 0, 0), Quaternion.Euler(0, 0, -90));
            Hinge(ty, -90f, 90f);
            Transform g1 = Child(ty, prefix + "_tool_gripper1_link", Vector3.zero, Quaternion.Euler(0, 30, 0));
            Transform g2 = Child(ty, prefix + "_tool_gripper2_link", Vector3.zero, Quaternion.Euler(0, 15, 0));
            Child(g1, prefix + "_gripper1_tip", new Vector3(0, 0, 0.01f), Quaternion.identity);
            Child(g2, prefix + "_gripper2_tip", new Vector3(0, 0, 0.01f), Quaternion.identity);
            Transform tip = Child(g2, "PSM_TIP", Vector3.zero, Quaternion.identity);
            tip.gameObject.AddComponent<JointJawSubscriber>();
            return b;
        }

        static Transform BuildEcm(Transform parent)
        {
            Transform b = Child(parent, "ecm_base_link", new Vector3(0, 0, -0.3f), Quaternion.identity);
            Transform yaw = Child(b, "ecm_yaw_link", new Vector3(0, 0.1f, 0), Quaternion.Euler(-90, 0, 0));
            Hinge(yaw, -90f, 90f);
            Transform front = Child(yaw, "ecm_pitch_front_link", new Vector3(0.03f, 0, 0.4f), Quaternion.identity);
            Transform bottom = Child(front, "ecm_pitch_bottom_link", new Vector3(0.04f, 0.15f, 0), Quaternion.identity);
            Transform end = Child(bottom, "ecm_pitch_end_link", new Vector3(-0.5f, 0, 0), Quaternion.Euler(0, 90, 0));
            Hinge(end, -66f, 45f);
            Transform ins = Child(end, "ecm_main_insertion_link", Vector3.zero, Quaternion.Euler(90, 0, 0));
            Prismatic(ins);
            Transform rc = Child(ins, "ecm_remote_center_link", new Vector3(0, 0.3f, 0), Quaternion.identity);
            Transform cam = Child(rc, "CameraR_ECM", new Vector3(0.003f, 0, 0), Quaternion.Euler(0, 0, 30));
            cam.gameObject.AddComponent<Camera>();
            Child(rc, "CameraL_ECM", new Vector3(-0.003f, 0, 0), Quaternion.identity);
            Transform tool = Child(ins, "ecm_tool_link", new Vector3(0, 0.3f, 0), Quaternion.identity);
            Child(tool, "ecm_end_link", Vector3.zero, Quaternion.identity);
            return b;
        }

        static Vector3 TipMidpoint(SteveArmBinding arm)
        {
            Transform wristYaw = arm.JointTransforms[arm.JointTransforms.Count - 1];
            Transform t1 = null, t2 = null;
            foreach (Transform t in wristYaw.GetComponentsInChildren<Transform>())
            {
                if (t.name.EndsWith("_gripper1_tip")) t1 = t;
                if (t.name.EndsWith("_gripper2_tip")) t2 = t;
            }
            return (t1.position + t2.position) * 0.5f;
        }

        [Test]
        public void Finds_every_arm_and_its_forward_kinematics_match_unity()
        {
            root = new GameObject("world");
            BuildPsm(root.transform, "psm1", new Vector3(0.3f, 0, 0));
            BuildPsm(root.transform, "psm2", new Vector3(-0.3f, 0, 0));
            BuildEcm(root.transform);

            var report = new List<string>();
            List<SteveArmBinding> arms = SteveArmDiscovery.Discover(new[] { root.transform }, new SteveDiscoverySettings(), report);
            Assert.That(arms.Count, Is.EqualTo(3), string.Join("\n", report.ToArray()));
            Assert.That(arms[0].Id, Is.EqualTo("psm1"));
            Assert.That(arms[1].Id, Is.EqualTo("psm2"));
            Assert.That(arms[2].Id, Is.EqualTo("ecm"));
            Assert.That(arms[2].Kind, Is.EqualTo(ArmKind.Camera));
            Assert.That(arms[2].Chain.Count, Is.EqualTo(3));
            Assert.IsFalse(arms[2].HasJaw);
            Assert.That(arms[2].EndEffector.name, Is.EqualTo("CameraR_ECM"));

            SteveArmBinding psm = arms[0];
            Assert.That(psm.Kind, Is.EqualTo(ArmKind.Instrument));
            Assert.IsTrue(psm.HasJaw);
            Assert.That(psm.Chain.Count, Is.EqualTo(6));
            Assert.That(psm.Chain[0].name, Is.EqualTo("psm1_yaw_link"));
            Assert.That(psm.Chain[1].name, Is.EqualTo("psm1_pitch_end_link"));
            Assert.That(psm.Chain[2].name, Is.EqualTo("psm1_main_insertion_link"));
            Assert.That(psm.Chain[5].name, Is.EqualTo("psm1_tool_yaw_link"));
            Assert.That(psm.Chain[2].type, Is.EqualTo(ArmJointType.Prismatic));
            Assert.That(psm.Chain[0].lower, Is.EqualTo(-91 * MathUtil.Deg2Rad).Within(1e-6));
            Assert.That(psm.Chain[0].upper, Is.EqualTo(92 * MathUtil.Deg2Rad).Within(1e-6));
            Assert.That(psm.Chain[2].lower, Is.EqualTo(0).Within(1e-9));
            Assert.That(psm.Chain[2].upper, Is.EqualTo(0.24).Within(1e-9));

            var rng = new System.Random(3);
            var q = new double[6];
            var back = new double[6];
            for (int trial = 0; trial < 12; trial++)
            {
                for (int i = 0; i < 6; i++) q[i] = MathUtil.Lerp(psm.Chain[i].lower * 0.9, psm.Chain[i].upper * 0.9, rng.NextDouble());
                psm.WriteJointValues(q);
                RigidPose fk = psm.Chain.Forward(psm.BasePose, q);
                Vector3 unityTip = TipMidpoint(psm);
                Assert.That(Vector3.Distance(fk.position.ToUnity(), unityTip), Is.LessThan(1e-4), "trial " + trial);
                Quaternion unityRot = psm.JointTransforms[5].rotation;
                Assert.That(Quaternion.Angle(fk.rotation.ToUnity(), unityRot), Is.LessThan(0.01f), "rotation trial " + trial);
                psm.ReadJointValues(back);
                for (int i = 0; i < 6; i++) Assert.That(back[i], Is.EqualTo(q[i]).Within(1e-5), "read back joint " + i);
            }

            psm.WriteJaw(-1.6f);
            Assert.That(psm.ReadJaw(), Is.EqualTo(-1.6).Within(1e-6));
            Assert.That(psm.JawComponent.GetComponent<JointJawSubscriber>().jawPosition, Is.EqualTo(-1.6f).Within(1e-6f));
        }

        [Test]
        public void Camera_arm_forward_kinematics_match_unity()
        {
            root = new GameObject("world");
            BuildEcm(root.transform);
            List<SteveArmBinding> arms = SteveArmDiscovery.Discover(new[] { root.transform }, new SteveDiscoverySettings(), null);
            Assert.That(arms.Count, Is.EqualTo(1));
            SteveArmBinding ecm = arms[0];
            var q = new[] { 0.4, -0.3, 0.1 };
            ecm.WriteJointValues(q);
            RigidPose fk = ecm.Chain.Forward(ecm.BasePose, q);
            Assert.That(Vector3.Distance(fk.position.ToUnity(), ecm.EndEffector.position), Is.LessThan(1e-4));
            Assert.That(Quaternion.Angle(fk.rotation.ToUnity(), ecm.EndEffector.rotation), Is.LessThan(0.01f));
        }

        [Test]
        public void Taking_control_disables_only_the_ros_writers_and_gives_them_back()
        {
            root = new GameObject("world");
            Transform b = BuildPsm(root.transform, "psm1", Vector3.zero);
            Transform yaw = b.Find("psm1_yaw_link");
            var writer = yaw.gameObject.AddComponent<JointStateWriter>();
            var stabilizer = yaw.gameObject.AddComponent<StabilizeInsertionLink>();
            var other = yaw.gameObject.AddComponent<UnrelatedBehaviour>();

            SteveArmBinding arm = SteveArmDiscovery.Discover(new[] { root.transform }, new SteveDiscoverySettings(), null)[0];
            arm.BeginControl();
            Assert.IsFalse(writer.enabled);
            Assert.IsFalse(stabilizer.enabled);
            Assert.IsTrue(other.enabled);
            Assert.IsTrue(arm.UnderControl);
            arm.EndControl();
            Assert.IsTrue(writer.enabled);
            Assert.IsTrue(stabilizer.enabled);
            Assert.IsFalse(arm.UnderControl);

            var keep = new SteveDiscoverySettings { takeOverRosJointWriters = false };
            SteveArmBinding gentle = SteveArmDiscovery.Discover(new[] { root.transform }, keep, null)[0];
            gentle.BeginControl();
            Assert.IsTrue(writer.enabled);
            Assert.IsFalse(stabilizer.enabled);
            gentle.EndControl();
        }

        [Test]
        public void Override_component_claims_its_subtree()
        {
            root = new GameObject("world");
            Transform custom = Child(root.transform, "custom_arm", Vector3.zero, Quaternion.identity);
            Transform j0 = Child(custom, "j0", new Vector3(0, 0.1f, 0), Quaternion.identity);
            Transform j1 = Child(j0, "j1", new Vector3(0, 0.2f, 0), Quaternion.identity);
            Transform tip = Child(j1, "tip", new Vector3(0, 0.05f, 0), Quaternion.identity);
            Child(j1, "decoy_main_insertion_link", Vector3.zero, Quaternion.identity);
            var o = custom.gameObject.AddComponent<GloveArmOverride>();
            o.armId = "arm9";
            o.joints.Add(new GloveArmOverride.JointSpec { transform = j0, type = ArmJointType.Revolute, axis = Vector3.forward, sign = 1, limits = new Vector2(-45, 45), readLimitsFromScene = false });
            o.joints.Add(new GloveArmOverride.JointSpec { transform = j1, type = ArmJointType.Prismatic, axis = Vector3.up, sign = 1, limits = new Vector2(0, 0.1f), readLimitsFromScene = false });
            o.endEffector = tip;

            var report = new List<string>();
            List<SteveArmBinding> arms = SteveArmDiscovery.Discover(new[] { root.transform }, new SteveDiscoverySettings(), report);
            Assert.That(arms.Count, Is.EqualTo(1), string.Join("\n", report.ToArray()));
            Assert.That(arms[0].Id, Is.EqualTo("arm9"));
            Assert.That(arms[0].Chain.Count, Is.EqualTo(2));
            Assert.That(arms[0].Chain[0].upper, Is.EqualTo(45 * MathUtil.Deg2Rad).Within(1e-9));
            Assert.That(arms[0].Chain[1].upper, Is.EqualTo(0.1).Within(1e-6));

            var q = new[] { 0.3, 0.05 };
            arms[0].WriteJointValues(q);
            RigidPose fk = arms[0].Chain.Forward(arms[0].BasePose, q);
            Assert.That(Vector3.Distance(fk.position.ToUnity(), tip.position), Is.LessThan(1e-5));
        }

        [Test]
        public void Natural_order_and_unique_ids()
        {
            Assert.That(SteveArmDiscovery.NaturalCompare("psm2", "psm10"), Is.LessThan(0));
            Assert.That(SteveArmDiscovery.NaturalCompare("psm10", "psm2"), Is.GreaterThan(0));
            Assert.That(SteveArmDiscovery.NaturalCompare("psm1", "PSM1"), Is.EqualTo(0));

            root = new GameObject("world");
            BuildPsm(root.transform, "psm1", Vector3.zero);
            BuildPsm(Child(root.transform, "second", new Vector3(1, 0, 0), Quaternion.identity), "psm1", Vector3.zero);
            List<SteveArmBinding> arms = SteveArmDiscovery.Discover(new[] { root.transform }, new SteveDiscoverySettings(), null);
            Assert.That(arms.Count, Is.EqualTo(2));
            Assert.That(arms[0].Id, Is.Not.EqualTo(arms[1].Id));
        }
    }
}
