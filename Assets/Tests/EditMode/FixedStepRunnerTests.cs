using NUnit.Framework;
using SofaSoGood.Core.Sim;

namespace SofaSoGood.Tests
{
    public class FixedStepRunnerTests
    {
        [Test]
        public void AccumulatesPartialFrames()
        {
            var r = new FixedStepRunner(0.05, 64);
            Assert.AreEqual(0, r.Consume(0.03, 1));
            Assert.AreEqual(1, r.Consume(0.03, 1));
            Assert.AreEqual(0.01, r.Accumulator, 1e-9);
        }

        [Test]
        public void SpeedMultipliesSteps()
        {
            var r1 = new FixedStepRunner(0.05, 64);
            var r4 = new FixedStepRunner(0.05, 64);
            int n1 = 0, n4 = 0;
            for (int i = 0; i < 60; i++)
            {
                n1 += r1.Consume(1.0 / 60, 1);
                n4 += r4.Consume(1.0 / 60, 4);
            }
            Assert.AreEqual(20, n1, 1);
            Assert.AreEqual(80, n4, 1);
        }

        [Test]
        public void Paused_RunsNoSteps()
        {
            var r = new FixedStepRunner(0.05, 64);
            Assert.AreEqual(0, r.Consume(10, 0));
            Assert.AreEqual(0, r.Accumulator);
        }

        [Test]
        public void CapsStepsPerFrame_AndDropsExcess()
        {
            var r = new FixedStepRunner(0.05, 64);
            int n = r.Consume(10, 1); // 200 스텝 분량
            Assert.AreEqual(64, n);
            Assert.Less(r.Accumulator, 0.05);
            Assert.Greater(r.DroppedSeconds, 0);
        }

        [Test]
        public void LongFrame_CountsOnlyMaxFrameDelta()
        {
            var r = new FixedStepRunner(0.05, 64, 0.25);
            Assert.AreEqual(5, r.Consume(0.75, 1)); // 0.75초 멈춘 프레임도 0.25초(5스텝)만 센다
            Assert.AreEqual(5 * 16, new FixedStepRunner(0.05, 1000, 0.25).Consume(0.75, 16));
            Assert.AreEqual(2, r.Consume(0.1, 1)); // 상한 아래는 그대로
        }
    }
}
