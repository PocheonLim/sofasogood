using System.Linq;
using NUnit.Framework;
using SofaSoGood.Core.Data;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Sim;
using SofaSoGood.Core.Systems;

namespace SofaSoGood.Tests
{
    /// <summary>자재 파렛트 → 출고 영역까지 직원이 대차로 옮기는 전체 흐름 (M1.5R.3).</summary>
    public class LogisticsFlowTests
    {
        DataSet _data;

        [SetUp]
        public void SetUp() => _data = TestData.Load();

        /// <summary>출고 영역(바닥 더미 + 대차째 둔 것)의 완성품 수.</summary>
        static int OnOutbound(Simulation sim)
        {
            int n = 0;
            foreach (var sp in sim.Spots.Outbound)
            {
                var f = sim.State.FloorAt(sp.Id);
                if (f != null) n += f.Items.Count;
                var c = sim.State.CartAt(sp.Id);
                if (c == null) continue;
                n += c.Items.Count(id => ProductionOps.IsFinished(sim.Data, sim.State.Item(id)));
            }
            return n;
        }

        Simulation Run(ulong seed, bool extraAssembler, int qty, out int steps)
        {
            var s = Simulation.NewGame(_data, seed);
            var sim = new Simulation(_data, s) { AllowDebug = true };
            if (extraAssembler)
            {
                var spot = SimTestKit.FindStation(sim.Factory, "st_asm").OperatorSpots[0];
                s.Workers.Add(WorkerOps.CreateRandom(s, _data, new Rng(s.Rng), "st_asm", spot));
            }
            sim.Enqueue(new DebugAddMaterialCommand("nightstand", qty, 10));
            double limit = 900; // 게임 초
            steps = SimTestKit.RunUntil(sim, () => OnOutbound(sim) == qty, (int)(limit / _data.Config.SimStep));
            return sim;
        }

        static void Report(Simulation sim, string label, int steps, double dt)
        {
            double haul = sim.State.Workers.Sum(w => w.HaulSeconds), total = sim.State.Workers.Sum(w => w.TotalSeconds);
            TestContext.WriteLine($"{label}: {steps * dt:F1}초, 운반 시간 비율 {haul / total:P1} ({string.Join(", ", sim.State.Workers.Select(w => $"{w.Assignment ?? "-"} {w.HaulSeconds / w.TotalSeconds:P0}"))})");
        }

        [Test]
        public void StartCrew_TenNightstands_ReachOutbound()
        {
            var sim = Run(1, false, 10, out int steps);
            Report(sim, "시작 직원 3명", steps, _data.Config.SimStep);
            Assert.Greater(steps, 0, "10개가 모두 출고 영역에 도착\n" + SimTestKit.Dump(sim));
            Assert.AreEqual(10, sim.State.Items.Count, "아이템 보존");
            Assert.IsFalse(sim.State.StallWarned);
        }

        [Test]
        public void WithAssembler_TwelveNightstands_ReachOutbound_AndConserveItems()
        {
            var sim = Run(3, true, 12, out int steps); // 출고 바닥 쌓기(R.6) 전이라 출고 영역에 대차 4대까지만 둘 수 있다
            Report(sim, "시작 직원 + 조립 1명", steps, _data.Config.SimStep);
            Assert.Greater(steps, 0, SimTestKit.Dump(sim));
            Assert.AreEqual(12, sim.State.Items.Count);
            Assert.AreEqual(0, sim.State.Pallets.Count);
            // 대차는 어느 자리나 직원에게 하나씩, 자리 하나에 대차 하나
            var spots = sim.State.Carts.Where(c => c.SpotId != null).Select(c => c.SpotId).ToList();
            Assert.AreEqual(spots.Count, spots.Distinct().Count());
            Assert.AreEqual(_data.Factory("tier1").Carts.Length, sim.State.Carts.Count);
        }

        [Test]
        public void SameSeed_SameResult()
        {
            var a = Run(5, true, 12, out int sa);
            var b = Run(5, true, 12, out int sb);
            Assert.AreEqual(sa, sb);
            for (int i = 0; i < a.State.Carts.Count; i++) Assert.AreEqual(a.State.Carts[i].SpotId, b.State.Carts[i].SpotId);
            for (int i = 0; i < a.State.Workers.Count; i++) Assert.AreEqual(a.State.Workers[i].HaulSeconds, b.State.Workers[i].HaulSeconds);
        }
    }
}
