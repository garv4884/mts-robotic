using GloveTeleop.Unity;
using NUnit.Framework;
using Rokoko.Core;
using UnityEngine;

namespace GloveTeleop.Tests.Unity
{
    [TestFixture]
    public class RokokoHandExtractorTests
    {
        static ActorJointFrame Joint(float x, float y, float z, Quaternion r)
        {
            return new ActorJointFrame
            {
                position = new Vector3Frame { x = x, y = y, z = z },
                rotation = new Vector4Frame { x = r.x, y = r.y, z = r.z, w = r.w },
            };
        }

        static ActorFrame GlovedActor(string name, bool leftFlag, bool rightFlag, bool sharedFlag)
        {
            Quaternion hand = Quaternion.Euler(10, 20, 30);
            var body = new BodyFrame
            {
                rightHand = Joint(0.3f, 1.2f, 0.4f, hand),
                rightThumbProximal = Joint(0.31f, 1.2f, 0.42f, hand),
                rightThumbMedial = Joint(0.32f, 1.2f, 0.44f, hand),
                rightThumbDistal = Joint(0.33f, 1.2f, 0.46f, hand),
                rightThumbTip = Joint(0.34f, 1.2f, 0.48f, Quaternion.identity),
                rightIndexProximal = Joint(0.3f, 1.2f, 0.49f, hand),
                rightIndexMedial = Joint(0.3f, 1.2f, 0.53f, hand),
                rightIndexDistal = Joint(0.3f, 1.2f, 0.55f, hand),
                rightIndexTip = Joint(0.3f, 1.2f, 0.57f, new Quaternion(0, 0, 0, 0)),
                rightMiddleProximal = Joint(0.29f, 1.2f, 0.49f, hand),
                rightMiddleMedial = Joint(0.29f, 1.2f, 0.53f, hand),
                rightMiddleDistal = Joint(0.29f, 1.2f, 0.55f, hand),
                rightMiddleTip = Joint(0.29f, 1.2f, 0.57f, hand),
                rightRingProximal = Joint(0.28f, 1.2f, 0.49f, hand),
                rightRingMedial = Joint(0.28f, 1.2f, 0.53f, hand),
                rightRingDistal = Joint(0.28f, 1.2f, 0.55f, hand),
                rightRingTip = Joint(0.28f, 1.2f, 0.57f, hand),
                rightLittleProximal = Joint(0.27f, 1.2f, 0.49f, hand),
                rightLittleMedial = Joint(0.27f, 1.2f, 0.53f, hand),
                rightLittleDistal = Joint(0.27f, 1.2f, 0.55f, hand),
                rightLittleTip = Joint(0.27f, 1.2f, 0.57f, hand),
                leftHand = Joint(-0.3f, 1.2f, 0.4f, new Quaternion(0, 0, 0, 0)),
            };
            return new ActorFrame
            {
                name = name,
                body = body,
                meta = new ActorFrame.Meta { hasGloves = sharedFlag, hasLeftGlove = leftFlag, hasRightGlove = rightFlag },
            };
        }

        [Test]
        public void Extracts_the_right_hand_with_fingers()
        {
            var sample = new HandSample();
            Assert.IsTrue(RokokoHandExtractor.TryExtract(GlovedActor("a", false, true, false), HandSide.Right, 1.5, sample));
            Assert.IsTrue(sample.valid);
            Assert.IsTrue(sample.fingersValid);
            Assert.That(sample.timestamp, Is.EqualTo(1.5));
            Assert.That(sample.wristPosition.x, Is.EqualTo(0.3).Within(1e-6));
            Assert.That(Quat.Angle(sample.wristRotation, Quaternion.Euler(10, 20, 30).ToCore()), Is.LessThan(1e-5));
            Assert.That(sample.Position(Finger.Little, FingerJoint.Tip).z, Is.EqualTo(0.57).Within(1e-6));
            // a tip with no rotation borrows the distal bone's
            Assert.That(Quat.Angle(sample.Rotation(Finger.Index, FingerJoint.Tip), sample.Rotation(Finger.Index, FingerJoint.Distal)), Is.LessThan(1e-9));
        }

        [Test]
        public void Missing_left_glove_is_rejected()
        {
            var sample = new HandSample();
            Assert.IsFalse(RokokoHandExtractor.TryExtract(GlovedActor("a", false, true, false), HandSide.Left, 0, sample));
            Assert.IsFalse(sample.valid);
            // shared flag only, but the left wrist rotation is all zeros so it is still unusable
            Assert.IsFalse(RokokoHandExtractor.TryExtract(GlovedActor("a", false, false, true), HandSide.Left, 0, sample));
            Assert.IsTrue(RokokoHandExtractor.TryExtract(GlovedActor("a", false, false, true), HandSide.Right, 0, sample));
        }

        [Test]
        public void Glove_flags_prefer_the_per_side_ones()
        {
            Assert.IsTrue(RokokoHandExtractor.HasGlove(GlovedActor("a", true, false, true), HandSide.Left));
            Assert.IsFalse(RokokoHandExtractor.HasGlove(GlovedActor("a", true, false, true), HandSide.Right));
            Assert.IsTrue(RokokoHandExtractor.HasGlove(GlovedActor("a", false, false, true), HandSide.Right));
            Assert.IsFalse(RokokoHandExtractor.HasGlove(GlovedActor("a", false, false, false), HandSide.Right));
        }

        [Test]
        public void Selects_the_actor_by_name_or_by_gloves()
        {
            var frame = new LiveFrame_v4
            {
                scene = new SceneFrame
                {
                    actors = new[] { GlovedActor("Body", false, false, false), GlovedActor("Hands", true, true, true) },
                },
            };
            Assert.That(RokokoHandExtractor.SelectActor(frame, ""), Is.EqualTo(1));
            Assert.That(RokokoHandExtractor.SelectActor(frame, "body"), Is.EqualTo(0));
            Assert.That(RokokoHandExtractor.SelectActor(frame, "nobody"), Is.EqualTo(-1));
            Assert.That(RokokoHandExtractor.SelectActor(null, ""), Is.EqualTo(-1));
            Assert.That(RokokoHandExtractor.SelectActor(new LiveFrame_v4(), ""), Is.EqualTo(-1));
        }

        [Test]
        public void Null_body_is_rejected()
        {
            var actor = new ActorFrame { name = "x", meta = new ActorFrame.Meta { hasGloves = true } };
            Assert.IsFalse(RokokoHandExtractor.TryExtract(actor, HandSide.Right, 0, new HandSample()));
        }
    }

    [TestFixture]
    public class UnityConversionTests
    {
        GameObject root;

        [TearDown]
        public void TearDown()
        {
            if (root != null) Object.DestroyImmediate(root);
        }

        [Test]
        public void Relative_pose_matches_unity_for_nested_transforms_with_uniform_scale()
        {
            root = new GameObject("a");
            root.transform.position = new Vector3(1, 2, 3);
            root.transform.rotation = Quaternion.Euler(10, 50, -20);
            root.transform.localScale = Vector3.one * 2f;
            var b = new GameObject("b").transform;
            b.SetParent(root.transform, false);
            b.localPosition = new Vector3(0.3f, -0.2f, 0.1f);
            b.localRotation = Quaternion.Euler(0, 0, 45);
            b.localScale = Vector3.one * 0.5f;
            var c = new GameObject("c").transform;
            c.SetParent(b, false);
            c.localPosition = new Vector3(0, 0.4f, 0);
            c.localRotation = Quaternion.Euler(30, 0, 0);

            RigidPose rel = UnityConversions.RelativePose(root.transform, c);
            var p = new Vector3(0.2f, 0.1f, -0.3f);
            Vector3 expected = root.transform.InverseTransformPoint(c.TransformPoint(p));
            Vector3 got = rel.TransformPoint(p.ToCore()).ToUnity();
            Assert.That(Vector3.Distance(expected, got), Is.LessThan(1e-5f));
            Assert.That(Quaternion.Angle(rel.rotation.ToUnity(), Quaternion.Inverse(root.transform.rotation) * c.rotation), Is.LessThan(0.001f));

            RigidPose world = UnityConversions.WorldPose(c);
            Assert.That(Vector3.Distance(world.TransformPoint(p.ToCore()).ToUnity(), c.TransformPoint(p)), Is.LessThan(1e-5f));
            Assert.IsTrue(UnityConversions.PathIsUniform(root.transform, c));
            Assert.That(UnityConversions.RelativePose(c, c).position.Magnitude, Is.EqualTo(0));
        }

        [Test]
        public void Uniform_scale_check()
        {
            Assert.IsTrue(UnityConversions.IsUniform(new Vector3(2, 2, 2)));
            Assert.IsTrue(UnityConversions.IsUniform(new Vector3(1, 1.00001f, 1)));
            Assert.IsFalse(UnityConversions.IsUniform(new Vector3(1, 2, 1)));
        }

        [Test]
        public void Quaternion_and_vector_round_trip()
        {
            Quaternion q = Quaternion.Euler(12, -40, 77);
            Assert.That(Quaternion.Angle(q.ToCore().ToUnity(), q), Is.LessThan(1e-4f));
            var v = new Vector3(1.5f, -2.25f, 0.125f);
            Assert.That(v.ToCore().ToUnity(), Is.EqualTo(v));
            Vector3 rotated = q * v;
            Vector3 coreRotated = (q.ToCore() * v.ToCore()).ToUnity();
            Assert.That(Vector3.Distance(rotated, coreRotated), Is.LessThan(1e-5f));
        }
    }
}
