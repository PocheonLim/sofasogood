using System.Linq;
using NUnit.Framework;
using SofaSoGood.Core.Data;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Sim;
using SofaSoGood.Core.Systems;

namespace SofaSoGood.Tests
{
    public class WorkerDecisionTests
    {
        DataSet _data;

        [SetUp]
        public void SetUp() => _data = TestData.Load();

        /// <summary>직원을 지정 칸에 Idle로 놓는다 (판단은 WorkerSystem이 한다).</summary>
        static Worker AddIdle(Simulation sim, string assignment, GridPos pos, int craft = 50, int stamina = 50)
        {
            var w = new Worker
            {
                Id = sim.State.NextWorkerId++, Name = "w", Craft = craft, Stamina = stamina,
                Assignment = assignment, State = WorkerState.Idle,
                X = pos.X, Y = pos.Y, PrevX = pos.X, PrevY = pos.Y,
            };
            sim.State.Workers.Add(w);
            return w;
        }

        /// <summary>스테이션 투입에 아이템을 바로 놓는다.</summary>
        static void Queue(Simulation sim, string stationId, int n, string product = "nightstand") => SimTestKit.PutOnInput(sim, stationId, n, product);

        static GridPos Spot(Simulation sim, string stationId, int i = 0) => SimTestKit.FindStation(sim.Factory, stationId).OperatorSpots[i];

        [Test]
        public void NewGame_HasStartWorkersWithStartAssignments()
        {
            var s = Simulation.NewGame(_data, 7);
            Assert.AreEqual(_data.Config.StartWorkers, s.Workers.Count);
            CollectionAssert.AreEqual(_data.Config.StartAssignments, s.Workers.Select(w => w.Assignment).ToArray());
            foreach (var w in s.Workers)
            {
                Assert.That(w.Craft, Is.InRange(_data.Workers.StatMin, _data.Workers.StatMax));
                Assert.That(w.Stamina, Is.InRange(_data.Workers.StatMin, _data.Workers.StatMax));
                Assert.IsNotEmpty(w.Name);
            }
            Assert.AreEqual(s.Workers.Count, s.Workers.Select(w => w.Name).Distinct().Count(), "이름이 겹치지 않는다");
        }

        [Test]
        public void NewGame_IsDeterministicForSeed()
        {
            var a = Simulation.NewGame(_data, 42);
            var b = Simulation.NewGame(_data, 42);
            for (int i = 0; i < a.Workers.Count; i++)
            {
                Assert.AreEqual(a.Workers[i].Name, b.Workers[i].Name);
                Assert.AreEqual(a.Workers[i].Craft, b.Workers[i].Craft);
            }
        }

        [Test]
        public void Salary_FollowsFormula()
        {
            var w = new Worker { Craft = 40, Stamina = 30, Sense = 20, Sales = 10 };
            Assert.AreEqual(_data.Workers.SalaryBase + 100 * _data.Workers.SalaryPerStatPoint, WorkerOps.Salary(w, _data.Workers));
        }

        [Test]
        public void AssignedWorker_WalksToStation_AndWorks()
        {
            var sim = SimTestKit.NewSim(_data);
            sim.State.Multitask = false; // 끝난 뒤 완료 대차를 당겨 가지 않게
            var w = AddIdle(sim, "st_cut", new GridPos(0, 0));
            Queue(sim, "st_cut", 1);
            SimTestKit.Run(sim, 1);
            Assert.AreEqual(WorkerState.Walking, w.State);
            SimTestKit.Run(sim, 200);
            Assert.AreEqual(Spot(sim, "st_cut"), w.Tile);
            Assert.That(w.State == WorkerState.Working || sim.State.Station("st_cut").Current < 0);
        }

        [Test]
        public void NoWork_StaysIdleAtOwnSpot()
        {
            var sim = SimTestKit.NewSim(_data);
            var w = AddIdle(sim, "st_edge", new GridPos(0, 0));
            SimTestKit.Run(sim, 200);
            Assert.AreEqual(WorkerState.Idle, w.State);
            Assert.AreEqual(Spot(sim, "st_edge"), w.Tile);
        }

        [Test]
        public void WalkSpeed_MatchesFormula()
        {
            // (1,0) → (1,6): 장애물 없는 열을 6칸 이동. stamina 50 → 1.6 + 0.6 = 2.2 타일/초
            var sim = SimTestKit.NewSim(_data);
            var w = AddIdle(sim, null, new GridPos(1, 0), stamina: 50);
            w.TargetSpot = new GridPos(1, 6);
            Assert.IsTrue(sim.Map.IsWalkable(1, 6) && sim.Map.IsWalkable(1, 3));
            var path = new System.Collections.Generic.List<GridPos>();
            Assert.IsTrue(sim.PathFinder.FindPath(new GridPos(1, 0), new GridPos(1, 6), path));
            Assert.AreEqual(6, path.Count);
            w.Path.AddRange(path);
            w.HasTargetSpot = true;
            w.State = WorkerState.Walking;
            w.DecisionTimer = 1000; // 판단으로 목표가 바뀌지 않게
            double speed = WorkerOps.WalkSpeed(w, _data.Workers);
            Assert.AreEqual(2.2, speed, 1e-9);
            int steps = 0;
            while (w.Path.Count > 0 && steps < 10000) { SimTestKit.Run(sim, 1); steps++; }
            Assert.AreEqual(System.Math.Ceiling(6 / speed / _data.Config.SimStep - 1e-6), steps, 1);
        }

        [Test]
        public void IdleWorker_HelpsStationOverHelpThreshold()
        {
            var sim = SimTestKit.NewSim(_data);
            var helper = AddIdle(sim, "st_pack", Spot(sim, "st_pack"));
            Queue(sim, "st_asm", _data.Workers.HelpThreshold);
            SimTestKit.Run(sim, 20); // 첫 아이템이 끝나기 전 (4초 = 80스텝)
            Assert.AreEqual("st_asm", helper.TargetStation);
            Assert.IsTrue(helper.Helping);
        }

        [Test]
        public void BelowHelpThreshold_NoHelp()
        {
            var sim = SimTestKit.NewSim(_data);
            var helper = AddIdle(sim, "st_pack", Spot(sim, "st_pack"));
            Queue(sim, "st_asm", _data.Workers.HelpThreshold - 1);
            sim.Enqueue(new DebugAddMaterialCommand("nightstand", 5, 10)); // 조립으로 더 올 아이템이 있다 (없으면 꼬리라 돕는다)
            SimTestKit.Run(sim, 20);
            Assert.AreNotEqual("st_asm", helper.TargetStation);
        }

        [Test]
        public void BelowHelpThreshold_HelpsTail_WhenNothingMoreComing()
        {
            var sim = SimTestKit.NewSim(_data);
            var helper = AddIdle(sim, "st_pack", Spot(sim, "st_pack"));
            Queue(sim, "st_asm", _data.Workers.HelpThreshold - 1);
            SimTestKit.Run(sim, 20);
            Assert.AreEqual("st_asm", helper.TargetStation);
            Assert.IsTrue(helper.Helping);
        }

        [Test]
        public void Helper_LeavesBlockedStation()
        {
            var sim = SimTestKit.NewSim(_data);
            sim.State.Multitask = true;
            var helper = AddIdle(sim, null, new GridPos(5, 4));
            Queue(sim, "st_asm", 6);
            Assert.Greater(SimTestKit.RunUntil(sim, () => helper.TargetStation == "st_asm", 100), -1);
            // 내려놓는 자리를 미리 채워 조립이 막히게 한다
            foreach (var d in sim.State.DropSlots)
            {
                var it = new Item { Id = sim.State.NextItemId++, ProductId = "nightstand", StepIndex = 3, State = ItemState.OnDropSpot, PickupDay = 10, Location = d.SpotId };
                sim.State.Items.Add(it);
                d.ItemId = it.Id;
            }
            Assert.Greater(SimTestKit.RunUntil(sim, () => sim.State.Station("st_asm").Blocked == StationBlock.DropFull, 400), 0);
            // 포장을 돕는 것은 내려놓는 자리의 조립품을 들어 오는 것부터다 (M1.5R.5)
            Assert.Greater(SimTestKit.RunUntil(sim, () => helper.TargetStation == "st_pack" || (helper.Task != null && helper.Task.Kind == HaulKind.Carry), 40), -1, "막힌 조립을 떠나 포장을 돕는다");
        }

        [Test]
        public void MultitaskOff_NoHelp()
        {
            var sim = SimTestKit.NewSim(_data);
            var helper = AddIdle(sim, "st_pack", Spot(sim, "st_pack"));
            sim.Enqueue(new SetMultitaskCommand(false));
            Queue(sim, "st_asm", 6);
            SimTestKit.Run(sim, 20);
            Assert.IsNull(helper.TargetStation);
        }

        [Test]
        public void Helper_ReturnsWhenOwnQueueReachesReturnThreshold()
        {
            var sim = SimTestKit.NewSim(_data);
            var helper = AddIdle(sim, "st_pack", Spot(sim, "st_pack"));
            Queue(sim, "st_asm", 8);
            // 조립 첫 아이템(4초 = 80스텝)이 끝나 포장으로 넘어오기 전에 확인을 마친다
            SimTestKit.Run(sim, 40);
            Assert.AreEqual("st_asm", helper.TargetStation);

            Queue(sim, "st_pack", _data.Workers.ReturnThreshold - 1);
            SimTestKit.Run(sim, 12);
            Assert.AreEqual("st_asm", helper.TargetStation, "returnThreshold 미만이면 계속 돕는다");

            Queue(sim, "st_pack", 1);
            SimTestKit.Run(sim, 12);
            // 포장 담당은 돌아와서 내려놓는 자리의 조립품을 들어 오는 것부터 한다 (M1.5R.5)
            bool carrying = helper.Task != null && helper.Task.Kind == HaulKind.Carry && sim.Factory.Stations[helper.Task.StationIndex].Id == "st_pack";
            Assert.IsTrue(helper.TargetStation == "st_pack" || carrying, SimTestKit.Dump(sim));
            Assert.IsFalse(helper.Helping);
        }

        [Test]
        public void UnassignedWorker_OnlyHelps_OtherwiseStaysPut()
        {
            var sim = SimTestKit.NewSim(_data);
            var w = AddIdle(sim, null, new GridPos(1, 1));
            SimTestKit.Run(sim, 20);
            Assert.AreEqual(new GridPos(1, 1), w.Tile);
            Assert.AreEqual(WorkerState.Idle, w.State);
            Queue(sim, "st_edge", 4);
            SimTestKit.Run(sim, 20);
            Assert.AreEqual("st_edge", w.TargetStation);
            Assert.IsTrue(w.Helping);
        }

        [Test]
        public void Helper_PrefersUnderstaffedStation()
        {
            // 엣지 일감 4(침대 헤드: 2인 작업, 1명 있음 → 점수 8) vs 조립 일감 6(1인 작업, 0명 → 점수 12)... 
            // 조립에 이미 1명이 있으면 점수 6 → 엣지(8)를 고른다
            var sim = SimTestKit.NewSim(_data);
            SimTestKit.PlaceWorker(sim, "st_edge", 50, 0);
            SimTestKit.PlaceWorker(sim, "st_asm", 50, 0);
            Queue(sim, "st_edge", 4, "bed_headboard");
            Queue(sim, "st_asm", 6, "nightstand");
            var helper = AddIdle(sim, null, new GridPos(1, 1));
            SimTestKit.Run(sim, 1);
            Assert.AreEqual("st_edge", helper.TargetStation);
        }

        [Test]
        public void TwoWorkers_NeverClaimSameSpot()
        {
            var sim = SimTestKit.NewSim(_data);
            for (int i = 0; i < 6; i++) AddIdle(sim, null, new GridPos(1, i));
            Queue(sim, "st_edge", 8);
            Queue(sim, "st_asm", 8);
            Queue(sim, "st_pack", 3); // 내려놓는 자리 3칸
            for (int k = 0; k < 400; k++)
            {
                SimTestKit.Run(sim, 1);
                var spots = sim.State.Workers.Where(w => w.HasTargetSpot).Select(w => w.TargetSpot).ToList();
                Assert.AreEqual(spots.Count, spots.Distinct().Count(), "step " + k + "\n" + SimTestKit.Dump(sim) + string.Join(",", sim.State.Workers.Select(w => w.HasTargetSpot ? w.TargetSpot.ToString() : "-")));
            }
        }

        [Test]
        public void Owner_DisplacesHelper()
        {
            var sim = SimTestKit.NewSim(_data);
            // 가공 자리(1칸)에 겸업 직원이 와 있다
            var helper = AddIdle(sim, "st_pack", Spot(sim, "st_pack"));
            Queue(sim, "st_cut", 8);
            SimTestKit.Run(sim, 200);
            Assert.AreEqual("st_cut", helper.TargetStation);
            // 담당자 등장
            var owner = AddIdle(sim, "st_cut", new GridPos(0, 0));
            SimTestKit.Run(sim, 2);
            Assert.AreEqual("st_cut", owner.TargetStation);
            Assert.AreNotEqual("st_cut", helper.TargetStation);
        }

        [Test]
        public void AssignWorker_ChangesAssignment_IgnoresUnknownStation()
        {
            var sim = SimTestKit.NewSim(_data);
            var w = AddIdle(sim, "st_cut", new GridPos(1, 1));
            sim.Enqueue(new AssignWorkerCommand(w.Id, "st_asm"));
            SimTestKit.Run(sim, 1);
            Assert.AreEqual("st_asm", w.Assignment);
            sim.Enqueue(new AssignWorkerCommand(w.Id, "no_such_station"));
            SimTestKit.Run(sim, 1);
            Assert.AreEqual("st_asm", w.Assignment);
            sim.Enqueue(new AssignWorkerCommand(w.Id, Worker.ShippingAssignment));
            SimTestKit.Run(sim, 1);
            Assert.AreEqual(Worker.ShippingAssignment, w.Assignment);
            sim.Enqueue(new AssignWorkerCommand(w.Id, null));
            SimTestKit.Run(sim, 1);
            Assert.IsNull(w.Assignment);
        }
    }
}
