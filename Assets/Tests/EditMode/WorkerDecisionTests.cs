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
            var s = SimTestKit.NewGame(_data, 7);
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
            var a = SimTestKit.NewGame(_data, 42);
            var b = SimTestKit.NewGame(_data, 42);
            for (int i = 0; i < a.Workers.Count; i++)
            {
                Assert.AreEqual(a.Workers[i].Name, b.Workers[i].Name);
                Assert.AreEqual(a.Workers[i].Craft, b.Workers[i].Craft);
            }
        }

        [Test]
        public void WorkerWithWork_DoesNotLeaveStation()
        {
            var sim = SimTestKit.NewSim(_data);
            var cutter = SimTestKit.PlaceWorker(sim, "st_cut");
            var raw = SimTestKit.PutOnInput(sim, "st_cut", 3);
            // 다른 곳에 끌리는 일을 깔아 둔다: 파렛트 자재 (같은 공정의 공급이라 앞서지 않는다).
            // 완성에 더 가까운 공정의 일(조립 배달 등)은 M2R부터 담당보다 먼저 한다: WorkPickTests.TopOrderAtAssembly_BothWorkersAssembleAndPack
            sim.Enqueue(new DebugAddMaterialCommand("bookshelf", 8, 20));
            int cut = WorkerOps.StationIndex(sim.Factory, "st_cut");
            Assert.Greater(SimTestKit.RunUntil(sim, () =>
            {
                if (WorkerSystem.WorkCount(sim.State, sim.Spots, cut) > 0)
                {
                    Assert.IsNull(cutter.Task, "일감이 있는 동안 운반 일을 잡지 않는다\n" + SimTestKit.Dump(sim));
                    Assert.AreEqual("st_cut", cutter.TargetStation, SimTestKit.Dump(sim));
                }
                return raw.All(it => it.StepIndex >= 1);
            }, 2000), 0, SimTestKit.Dump(sim));
        }

        [Test]
        public void FirstMonthCandidates_OneHasStaminaFloor()
        {
            int min = _data.Workers.FirstMonthStaminaMin;
            for (ulong seed = 1; seed <= 40; seed++)
            {
                var s = SimTestKit.NewGame(_data, seed);
                var rng = new Rng(s.Rng);
                int next = s.NextWorkerId;
                var list = WorkerOps.CreateCandidates(s, _data, rng, true);
                Assert.AreEqual(_data.Workers.CandidatesPerMonth, list.Count);
                Assert.IsTrue(list.Any(w => w.Stamina >= min), $"seed {seed}: 체력 {min} 이상 지원자가 있다");
                Assert.IsTrue(list.All(w => w.Id == -1 && w.Assignment == null));
                Assert.AreEqual(next, s.NextWorkerId, "지원자는 직원 ID를 쓰지 않는다");
            }
            var a = WorkerOps.CreateCandidates(SimTestKit.NewGame(_data, 5), _data, new Rng(SimTestKit.NewGame(_data, 5).Rng), true);
            var b = WorkerOps.CreateCandidates(SimTestKit.NewGame(_data, 5), _data, new Rng(SimTestKit.NewGame(_data, 5).Rng), true);
            CollectionAssert.AreEqual(a.Select(w => w.Stamina), b.Select(w => w.Stamina), "같은 시드 같은 지원자");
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
            // 가서 일한다 (끝나면 자기가 채운 대차를 배달하러 떠날 수 있다)
            Assert.Greater(SimTestKit.RunUntil(sim, () => w.Tile.Equals(Spot(sim, "st_cut")) && w.IsWorkingAt("st_cut") && sim.State.Station("st_cut").Current >= 0, 200), 0, SimTestKit.Dump(sim));
        }

        [Test]
        public void NoWork_StaysIdleWhereItStands()
        {
            // 할 일이 없으면 담당 자리로 돌아가지 않고 그 자리에 선다 (SPEC 7.3 "제자리 대기")
            var sim = SimTestKit.NewSim(_data);
            var w = AddIdle(sim, "st_edge", new GridPos(5, 4));
            SimTestKit.Run(sim, 200);
            Assert.AreEqual(WorkerState.Idle, w.State);
            Assert.AreEqual(new GridPos(5, 4), w.Tile);
        }

        /// <summary>하역 자리 같은 물건·트럭 칸에 서 있으면 가까운 빈 칸으로 한 칸 비킨다.</summary>
        [Test]
        public void NoWork_StepsOffUnloadSpot()
        {
            var sim = SimTestKit.NewSim(_data);
            var at = new GridPos(1, 1);
            var w = AddIdle(sim, "st_edge", at);
            SimTestKit.Run(sim, 200);
            Assert.AreEqual(WorkerState.Idle, w.State);
            Assert.AreEqual(1, System.Math.Abs(w.Tile.X - at.X) + System.Math.Abs(w.Tile.Y - at.Y), "한 칸만 비킨다");
        }

        [Test]
        public void WalkSpeed_MatchesFormula()
        {
            // (3,4) → (9,4): 장애물 없는 줄을 6칸 이동. stamina 50 → 1.6 + 0.6 = 2.2 타일/초
            var sim = SimTestKit.NewSim(_data);
            var w = AddIdle(sim, null, new GridPos(3, 4), stamina: 50);
            w.TargetSpot = new GridPos(9, 4);
            Assert.IsTrue(sim.Map.IsWalkable(9, 4) && sim.Map.IsWalkable(6, 4));
            var path = new System.Collections.Generic.List<GridPos>();
            Assert.IsTrue(sim.PathFinder.FindPath(new GridPos(3, 4), new GridPos(9, 4), path));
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
        public void IdleWorker_HelpsWorkClosestToCompletion_EvenFewItems()
        {
            // M2R: 일 고르기는 주문 순위 → 완성에 가까운 공정. 담당(포장)에 일이 없으면 조립 1건이라도 돕는다 (도움 문턱 없음)
            var sim = SimTestKit.NewSim(_data);
            var helper = AddIdle(sim, "st_pack", Spot(sim, "st_pack"));
            Queue(sim, "st_asm", 1);
            sim.Enqueue(new DebugAddMaterialCommand("nightstand", 5, 10)); // 가공으로 갈 자재도 있지만 조립이 완성에 더 가깝다
            SimTestKit.Run(sim, 20);
            Assert.AreEqual("st_asm", helper.TargetStation, SimTestKit.Dump(sim));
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
            sim.Enqueue(new AssignWorkerCommand(w.Id, "logistics"));
            SimTestKit.Run(sim, 1);
            Assert.AreEqual("st_asm", w.Assignment, "M1.10R: 물류 담당은 없다");
            sim.Enqueue(new AssignWorkerCommand(w.Id, null));
            SimTestKit.Run(sim, 1);
            Assert.IsNull(w.Assignment);
        }
    }
}
