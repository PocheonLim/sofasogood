using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using SofaSoGood.Core.Data;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Sim;
using SofaSoGood.Core.Systems;

namespace SofaSoGood.Tests
{
    /// <summary>고용·해고 (M1.9, SPEC 7.8).</summary>
    public class HiringTests
    {
        DataSet _data;

        [SetUp]
        public void SetUp() => _data = TestData.Load();

        Simulation New(DataSet data = null, ulong seed = 3)
        {
            data ??= _data;
            var s = SimTestKit.NewGame(data, seed);
            s.FirstOfferDone = true;
            return new Simulation(data, s) { AllowDebug = true };
        }

        static void RunDays(Simulation sim, double days)
        {
            int n = (int)System.Math.Round(days * sim.Data.Config.SecondsPerDay / sim.Data.Config.SimStep);
            for (int i = 0; i < n; i++) sim.Step(sim.Data.Config.SimStep);
        }

        int DaysPerMonth => _data.Config.DaysPerWeek * _data.Config.WeeksPerMonth;

        static int OnOutbound(Simulation sim)
        {
            int n = 0;
            foreach (var sp in sim.Spots.Outbound)
            {
                var f = sim.State.FloorAt(sp.Id);
                if (f != null) n += f.Items.Count;
                var c = sim.State.CartAt(sp.Id);
                if (c != null) n += c.Items.Count(id => ProductionOps.IsFinished(sim.Data, sim.State.Item(id)));
            }
            return n;
        }

        [Test]
        public void NewGame_HasFirstMonthCandidates_OneWithHighStamina()
        {
            for (ulong seed = 1; seed <= 20; seed++)
            {
                var s = SimTestKit.NewGame(TestData.LoadReal(), seed);
                Assert.AreEqual(_data.Workers.CandidatesPerMonth, s.Candidates.Count);
                Assert.IsTrue(s.Candidates.Any(c => c.Stamina >= _data.Workers.FirstMonthStaminaMin), "seed " + seed);
                Assert.IsTrue(s.Candidates.All(c => c.Id == -1 && !string.IsNullOrEmpty(c.Name)));
            }
        }

        [Test]
        public void Hire_JoinsImmediately_WithNewId_CandidateRemoved()
        {
            var sim = New();
            var s = sim.State;
            int before = s.Workers.Count, next = s.NextWorkerId;
            var c = s.Candidates[1];
            var events = new List<SimEvent>();
            sim.Enqueue(new HireCandidateCommand(1, c.Name));
            sim.Enqueue(new HireCandidateCommand(1, c.Name)); // 같은 클릭 두 번: 두 번째는 다른 지원자라 무시
            sim.Step(_data.Config.SimStep);
            sim.DrainEvents(events);
            Assert.AreEqual(before + 1, s.Workers.Count);
            Assert.AreSame(c, s.Workers.Last());
            Assert.AreEqual(next, c.Id);
            Assert.IsNull(c.Assignment);
            Assert.AreEqual(_data.Workers.CandidatesPerMonth - 1, s.Candidates.Count);
            Assert.AreEqual(1, events.OfType<WorkerHired>().Count());
        }

        [Test]
        public void Hire_BlockedAtWorkerCap()
        {
            var sim = New();
            var s = sim.State;
            int cap = sim.Factory.WorkerCap;
            while (s.Workers.Count < cap) s.Workers.Add(WorkerOps.CreateRandom(s, _data, new Rng(s.Rng), null, new GridPos(0, 2)));
            sim.Enqueue(new HireCandidateCommand(0, s.Candidates[0].Name));
            sim.Step(_data.Config.SimStep);
            Assert.AreEqual(cap, s.Workers.Count);
            Assert.AreEqual(_data.Workers.CandidatesPerMonth, s.Candidates.Count);
        }

        [Test]
        public void MonthStart_NewCandidates()
        {
            var sim = New();
            var s = sim.State;
            var first = s.Candidates.ToList();
            sim.Enqueue(new HireCandidateCommand(0, first[0].Name));
            var events = new List<SimEvent>();
            RunDays(sim, DaysPerMonth + 0.2);
            sim.DrainEvents(events);
            Assert.AreEqual(_data.Workers.CandidatesPerMonth, s.Candidates.Count, "매월 새로 3명");
            Assert.IsFalse(s.Candidates.Any(c => first.Contains(c)), "지난달 지원자는 떠난다");
            Assert.AreEqual(1, events.OfType<CandidatesArrived>().Count());
        }

        [Test]
        public void HiredWorker_SalaryInMonthReport()
        {
            var sim = New();
            var s = sim.State;
            var c = s.Candidates[0];
            sim.Enqueue(new HireCandidateCommand(0, c.Name));
            sim.Step(_data.Config.SimStep);
            long expected = s.Workers.Sum(w => (long)WorkerOps.Salary(w, _data.Workers));
            RunDays(sim, DaysPerMonth + 0.2);
            Assert.AreEqual(expected, s.Reports.Single().Salaries);
        }

        [Test]
        public void HiredMidMonth_SalaryProrated()
        {
            var sim = New();
            var s = sim.State;
            long starters = s.Workers.Sum(w => (long)WorkerOps.Salary(w, _data.Workers));
            RunDays(sim, 14.2);
            var c = s.Candidates[0];
            sim.Enqueue(new HireCandidateCommand(0, c.Name));
            sim.Step(_data.Config.SimStep);
            var hired = s.Workers.Last();
            Assert.AreEqual(14, hired.HiredDay, 1e-9, "고용한 날 기록");
            RunDays(sim, DaysPerMonth - 14.2 + 0.2);
            long part = (long)System.Math.Round(WorkerOps.Salary(hired, _data.Workers) * (DaysPerMonth - 14) / (double)DaysPerMonth);
            Assert.AreEqual(starters + part, s.Reports.Single().Salaries, "월중 고용은 일한 날만큼 (일할 계산)");
        }

        [Test]
        public void FiredMidMonth_PaidWorkedDays_AtFiring()
        {
            var sim = New();
            var s = sim.State;
            RunDays(sim, 7.2);
            var w = s.Workers.First(x => x.Task == null);
            long sev = FireWorkerCommand.Severance(w, _data.Workers);
            long part = (long)System.Math.Round(WorkerOps.Salary(w, _data.Workers) * 7 / (double)DaysPerMonth);
            long cash = s.Cash;
            sim.Enqueue(new FireWorkerCommand(w.Id));
            sim.Step(_data.Config.SimStep);
            Assert.AreEqual(cash - sev - part, s.Cash, "퇴직금 + 일한 7일 월급을 바로 낸다");
            RunDays(sim, DaysPerMonth - 7.2 + 0.2);
            var rep = s.Reports.Single();
            long others = s.Workers.Sum(x => (long)WorkerOps.Salary(x, _data.Workers));
            Assert.AreEqual(others + part, rep.Salaries, "정산 월급에는 해고 직원 일할 몫이 들어간다");
            Assert.AreEqual(sev, rep.Severance);
        }

        [Test]
        public void Fire_PaysSeverance_LeavesFactory_InMonthReport()
        {
            var sim = New();
            var s = sim.State;
            var w = s.Workers[1];
            long sev = (long)System.Math.Round(WorkerOps.Salary(w, _data.Workers) * _data.Workers.SeveranceMonths);
            long cash = s.Cash;
            var events = new List<SimEvent>();
            sim.Enqueue(new FireWorkerCommand(w.Id));
            sim.Enqueue(new FireWorkerCommand(w.Id));
            sim.Step(_data.Config.SimStep);
            sim.Step(_data.Config.SimStep);
            sim.DrainEvents(events);
            Assert.AreEqual(cash - sev, s.Cash, "퇴직금은 한 번, 바로 낸다");
            Assert.IsNull(s.Worker(w.Id), "손이 비어 있으면 바로 떠난다");
            Assert.AreEqual(1, events.OfType<WorkerFired>().Count());
            RunDays(sim, DaysPerMonth + 0.2);
            var rep = s.Reports.Single();
            Assert.AreEqual(sev, rep.Severance);
            Assert.AreEqual(s.Workers.Sum(x => (long)WorkerOps.Salary(x, _data.Workers)), rep.Salaries, "떠난 직원은 월급 없음");
            Assert.AreEqual(rep.Revenue - rep.Salaries - rep.Rent - rep.Repairs - rep.Severance, rep.Profit);
        }

        [Test]
        public void CannotFire_LastWorker()
        {
            var data = TestData.LoadReal();
            data.Config.StartWorkers = 1;
            var sim = New(data);
            var s = sim.State;
            long cash = s.Cash;
            sim.Enqueue(new FireWorkerCommand(s.Workers[0].Id));
            sim.Step(data.Config.SimStep);
            Assert.AreEqual(1, s.Workers.Count);
            Assert.IsFalse(s.Workers[0].Fired);
            Assert.AreEqual(cash, s.Cash);
        }

        [Test]
        public void FireDuringWork_FinishesCarry_ThenLeaves_ItemsConserved()
        {
            var sim = New();
            var s = sim.State;
            sim.Enqueue(new DebugAddMaterialCommand("nightstand", 8, 30));
            int total = -1;
            // 누군가 대차를 끌거나 들고 있을 때 해고
            Assert.IsTrue(SimTestKit.RunUntil(sim, () => s.Workers.Any(w => w.Task != null && !w.Task.CanAbandon), 20000) >= 0);
            var victim = s.Workers.First(w => w.Task != null && !w.Task.CanAbandon);
            total = s.Items.Count;
            sim.Enqueue(new FireWorkerCommand(victim.Id));
            sim.Step(_data.Config.SimStep);
            Assert.IsNotNull(s.Worker(victim.Id), "옮기던 것은 끝까지 옮긴다");
            Assert.IsTrue(SimTestKit.RunUntil(sim, () => s.Worker(victim.Id) == null, 20000) >= 0, "운반을 마치면 떠난다");
            Assert.AreEqual(total, s.Items.Count, "물건이 사라지지 않는다");
            Assert.IsFalse(s.Carts.Any(c => c.HaulerId == victim.Id || c.FilledBy == victim.Id));
            Assert.IsTrue(SimTestKit.RunUntil(sim, () => OnOutbound(sim) == 8, 60000) >= 0, "남은 직원들이 끝까지 만든다\n" + SimTestKit.Dump(sim));
        }
    }
}
