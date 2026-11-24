using NUnit.Framework;

namespace GloveTeleop.Tests
{
    [TestFixture]
    public class ArmAssignmentTests
    {
        [Test]
        public void Two_arms_take_the_da_vinci_defaults()
        {
            var a = new ArmAssignment();
            a.SetInstruments(new[] { "psm1", "psm2" }, "psm2", "psm1");
            Assert.That(a.Left, Is.EqualTo("psm2"));
            Assert.That(a.Right, Is.EqualTo("psm1"));
        }

        [Test]
        public void One_arm_goes_to_the_right_hand_only()
        {
            var a = new ArmAssignment();
            a.SetInstruments(new[] { "psm1" }, "psm2", "psm1");
            Assert.That(a.Right, Is.EqualTo("psm1"));
            Assert.IsNull(a.Left);
            Assert.IsFalse(a.Cycle(HandSide.Left));
        }

        [Test]
        public void Cycling_with_two_arms_does_nothing_and_swap_exchanges()
        {
            var a = new ArmAssignment();
            a.SetInstruments(new[] { "psm1", "psm2" }, "psm2", "psm1");
            Assert.IsFalse(a.Cycle(HandSide.Right));
            Assert.That(a.Right, Is.EqualTo("psm1"));
            a.Swap();
            Assert.That(a.Left, Is.EqualTo("psm1"));
            Assert.That(a.Right, Is.EqualTo("psm2"));
        }

        [Test]
        public void Cycling_with_three_arms_visits_the_free_arm_and_never_the_other_hands()
        {
            var a = new ArmAssignment();
            a.SetInstruments(new[] { "psm1", "psm2", "psm3" }, "psm2", "psm1");
            Assert.IsTrue(a.Cycle(HandSide.Right));
            Assert.That(a.Right, Is.EqualTo("psm3"));
            Assert.That(a.Left, Is.EqualTo("psm2"));
            Assert.IsTrue(a.Cycle(HandSide.Right));
            Assert.That(a.Right, Is.EqualTo("psm1"));
            Assert.IsTrue(a.Cycle(HandSide.Left));
            Assert.That(a.Left, Is.EqualTo("psm3"));
        }

        [Test]
        public void Assigning_the_other_hands_arm_swaps_and_unknown_ids_are_refused()
        {
            var a = new ArmAssignment();
            a.SetInstruments(new[] { "psm1", "psm2", "psm3" }, "psm2", "psm1");
            Assert.IsTrue(a.Assign(HandSide.Right, "PSM2"));
            Assert.That(a.Right, Is.EqualTo("psm2"));
            Assert.That(a.Left, Is.EqualTo("psm1"));
            Assert.IsFalse(a.Assign(HandSide.Left, "psm9"));
            Assert.That(a.Left, Is.EqualTo("psm1"));
            Assert.IsTrue(a.Assign(HandSide.Left, null));
            Assert.IsNull(a.Left);
        }

        [Test]
        public void Scene_reload_keeps_assignments_that_still_exist()
        {
            var a = new ArmAssignment();
            a.SetInstruments(new[] { "psm1", "psm2", "psm3" }, "psm2", "psm1");
            a.Cycle(HandSide.Right);
            a.SetInstruments(new[] { "psm1", "psm2", "psm3" }, "psm2", "psm1");
            Assert.That(a.Right, Is.EqualTo("psm3"));
            a.SetInstruments(new[] { "psm1", "psm2" }, "psm2", "psm1");
            Assert.That(a.Right, Is.EqualTo("psm1"));
            Assert.That(a.Left, Is.EqualTo("psm2"));
        }

        [Test]
        public void Duplicate_and_empty_ids_are_ignored()
        {
            var a = new ArmAssignment();
            a.SetInstruments(new[] { "psm1", "", null, "PSM1", "psm2" }, "psm2", "psm1");
            Assert.That(a.Instruments.Count, Is.EqualTo(2));
        }
    }
}
