using NUnit.Framework;
using SofaSoGood.Core.Sim;

namespace SofaSoGood.Tests
{
    public class RngTests
    {
        [Test]
        public void SameSeed_SameSequence()
        {
            var a = new Rng(Rng.CreateState(42));
            var b = new Rng(Rng.CreateState(42));
            for (int i = 0; i < 1000; i++) Assert.AreEqual(a.NextULong(), b.NextULong());
        }

        [Test]
        public void DifferentSeed_DifferentSequence()
        {
            var a = new Rng(Rng.CreateState(1));
            var b = new Rng(Rng.CreateState(2));
            int same = 0;
            for (int i = 0; i < 100; i++) if (a.NextULong() == b.NextULong()) same++;
            Assert.Less(same, 2);
        }

        [Test]
        public void ClonedState_ContinuesIdentically()
        {
            var a = new Rng(Rng.CreateState(7));
            for (int i = 0; i < 10; i++) a.NextULong();
            var b = new Rng(a.State.Clone());
            for (int i = 0; i < 100; i++) Assert.AreEqual(a.NextDouble(), b.NextDouble());
        }

        [Test]
        public void Range_StaysInBounds_AndHitsBothEnds()
        {
            var r = new Rng(Rng.CreateState(3));
            bool lo = false, hi = false;
            for (int i = 0; i < 2000; i++)
            {
                int v = r.Range(5, 9);
                Assert.That(v, Is.InRange(5, 9));
                lo |= v == 5;
                hi |= v == 9;
            }
            Assert.IsTrue(lo && hi);
        }

        [Test]
        public void NextDouble_IsInUnitInterval()
        {
            var r = new Rng(Rng.CreateState(9));
            for (int i = 0; i < 2000; i++)
            {
                double d = r.NextDouble();
                Assert.That(d, Is.GreaterThanOrEqualTo(0).And.LessThan(1));
            }
        }

        [Test]
        public void ZeroState_IsReseeded()
        {
            var r = new Rng(new RngState());
            Assert.AreNotEqual(0UL, r.NextULong() | r.NextULong());
        }
    }
}
