using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using SofaSoGood.Core.Data;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Sim;
using SofaSoGood.Core.Systems;

namespace SofaSoGood.Tests
{
    /// <summary>고장·수리 (M1.8, SPEC 7.7).</summary>
    public class BreakdownTests
    {
        DataSet _data;

        [SetUp]
        public void SetUp() => _data = TestData.Load();

        Simulation New()
        {
            var s = Simulation.NewGame(_data, 3);
            s.FirstOfferDone = true;
            return new Simulation(_data, s) { AllowDebug = true };
        }

        static void RunDays(Simulation sim, double days)
        {
            int n = (int)System.Math.Round(days * sim.Data.Config.SecondsPerDay / sim.Data.Config.SimStep);
            for (int i = 0; i < n; i++) sim.Step(sim.Data.Config.SimStep);
        }

        [Test]
        public void DailyChance_BreaksOnlyMachineStations_AtDayStart()
        {
            _data.Events.Breakdown.DailyChancePerMachine = 1.0;
            var sim = New();
            var events = new List<SimEvent>();
            RunDays(sim, 0.5);
            Assert.IsFalse(sim.State.Stations.Any(st => st.Broken), "하루 시작 전에는 고장 없음");
            RunDays(sim, 0.6);
            sim.DrainEvents(events);
            foreach (var st in sim.State.Stations)
                Assert.AreEqual(_data.Process(st.Process).HasMachine, st.Broken, st.Id + ": 기계 공정만 고장");
            Assert.AreEqual(sim.State.Stations.Count(st => st.Broken), events.OfType<StationBroken>().Count());
        }

        [Test]
        public void ZeroChance_NeverBreaks()
        {
            _data.Events.Breakdown.DailyChancePerMachine = 0;
            var sim = New();
            RunDays(sim, 30);
            Assert.IsFalse(sim.State.Stations.Any(st => st.Broken));
        }

        [Test]
        public void Broken_StopsProgress_WorkerLeaves()
        {
            _data.Events.Breakdown.DailyChancePerMachine = 0;
            var sim = New();
            var s = sim.State;
            sim.Enqueue(new DebugAddMaterialCommand("nightstand", 8, 20));
            var cut = s.Station("st_cut");
            Assert.IsTrue(SimTestKit.RunUntil(sim, () => cut.Current >= 0 && cut.Progress > 0.2, 4000) >= 0, "가공 시작");
            sim.Enqueue(new DebugBreakStationCommand("st_cut"));
            sim.Step(_data.Config.SimStep);
            double p = cut.Progress;
            RunDays(sim, 2);
            Assert.AreEqual(p, cut.Progress, 1e-9, "고장 나면 진행이 멈춘다");
            Assert.IsFalse(s.Workers.Any(w => w.State == WorkerState.Working && w.TargetStation == "st_cut"), "고장 난 기계에서 일하지 않는다");
            Assert.IsTrue(s.Workers.Any(w => w.Assignment == "st_cut" && w.CommitItem < 0), "하던 아이템도 놓는다");
        }

        [Test]
        public void CallRepair_PaysCost_TechArrives_ThenRepaired()
        {
            _data.Events.Breakdown.DailyChancePerMachine = 0;
            var sim = New();
            var s = sim.State;
            var b = _data.Events.Breakdown;
            sim.Enqueue(new DebugBreakStationCommand("st_edge"));
            sim.Step(_data.Config.SimStep);
            var st = s.Station("st_edge");
            Assert.IsTrue(st.Broken);
            RunDays(sim, 3);
            Assert.IsTrue(st.Broken, "부르지 않으면 계속 고장");
            long cash = s.Cash;
            double called = s.TotalDays;
            var events = new List<SimEvent>();
            sim.Enqueue(new CallRepairCommand("st_edge"));
            sim.Enqueue(new CallRepairCommand("st_edge")); // 두 번 눌러도 한 번만
            sim.Step(_data.Config.SimStep);
            Assert.AreEqual(cash - b.RepairCost, s.Cash, "수리비는 부를 때 낸다");
            Assert.AreEqual(b.RepairCost, s.MonthRepairs);
            Assert.IsTrue(SimTestKit.RunUntil(sim, () => BreakdownSystem.Repairing(st), 4000) >= 0);
            Assert.AreEqual(called + b.TechArrivalDays, s.TotalDays, 0.02, "기사는 techArrivalDays 뒤 도착");
            Assert.IsTrue(SimTestKit.RunUntil(sim, () => !st.Broken, 4000) >= 0);
            Assert.AreEqual(called + b.TechArrivalDays + b.RepairDays, s.TotalDays, 0.02, "repairDays 뒤 복구");
            sim.DrainEvents(events);
            Assert.AreEqual(1, events.OfType<RepairCalled>().Count());
            Assert.AreEqual(1, events.OfType<StationRepaired>().Count());
            Assert.IsFalse(st.RepairCalled);
        }

        [Test]
        public void Repairs_AppearInMonthReport()
        {
            _data.Events.Breakdown.DailyChancePerMachine = 0;
            var sim = New();
            var s = sim.State;
            sim.Enqueue(new DebugBreakStationCommand("st_cut"));
            sim.Step(_data.Config.SimStep);
            sim.Enqueue(new CallRepairCommand("st_cut"));
            RunDays(sim, _data.Config.DaysPerWeek * _data.Config.WeeksPerMonth + 0.2);
            var rep = s.Reports.Single();
            Assert.AreEqual(_data.Events.Breakdown.RepairCost, rep.Repairs);
            Assert.AreEqual(rep.Revenue - rep.Salaries - rep.Rent - rep.Repairs, rep.Profit);
            Assert.AreEqual(0, s.MonthRepairs, "다음 달은 0부터");
        }

        [Test]
        public void NonMachine_CannotBreak_RepairOnHealthy_Ignored()
        {
            var sim = New();
            var s = sim.State;
            long cash = s.Cash;
            sim.Enqueue(new DebugBreakStationCommand("st_asm"));
            sim.Enqueue(new CallRepairCommand("st_cut"));
            sim.Step(_data.Config.SimStep);
            Assert.IsFalse(s.Station("st_asm").Broken, "조립은 기계가 없다");
            Assert.AreEqual(cash, s.Cash, "고장 안 난 곳은 부를 수 없다");
        }
    }
}
