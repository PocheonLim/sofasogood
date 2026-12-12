using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using SofaSoGood.Core.Data;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Sim;
using SofaSoGood.Core.Systems;

namespace SofaSoGood.Tests
{
    /// <summary>한 칸에 하나만 (SPEC 7.3 "통과 금지", 침대 공장 5차 2단계): 직원끼리도 겹치거나 통과하지 않고, 마주쳐도 멈추지 않는다.</summary>
    public class SpaceTests
    {
        DataSet _data;

        [SetUp]
        public void SetUp() => _data = TestData.Load();

        /// <summary>공장 오른쪽(x 15~21)에 벽으로 막은 방. open(x, y)인 칸만 걸을 수 있다.</summary>
        Simulation Arena(System.Func<int, int, bool> open)
        {
            var f = _data.Factory("tier1");
            f.GridW = 22;
            var walls = new List<GridPos>();
            for (int x = 14; x < 22; x++)
                for (int y = 0; y < f.GridH; y++)
                    if (x == 14 || !open(x, y)) walls.Add(new GridPos(x, y));
            f.Walls = walls.ToArray();
            var sim = SimTestKit.NewSim(_data);
            sim.State.FirstOfferDone = true;
            return sim;
        }

        static bool Corridor(int x, int y) => x < 17 || x > 19 || y == 4;

        /// <summary>스스로 판단하지 않고 target으로 걷기만 하는 직원.</summary>
        static Worker Walker(Simulation sim, int x, int y, int tx, int ty)
        {
            var w = new Worker { Id = sim.State.NextWorkerId++, Name = "t", Craft = 50, Stamina = 50, X = x, Y = y, PrevX = x, PrevY = y, TargetSpot = new GridPos(tx, ty), HasTargetSpot = true, DecisionTimer = 1e9, State = WorkerState.Walking };
            sim.State.Workers.Add(w);
            return w;
        }

        static bool At(Worker w, int x, int y) => w.Path.Count == 0 && w.X == x && w.Y == y;

        /// <summary>겹치지 않으면서 cond가 될 때까지 돌린다.</summary>
        static void RunClean(Simulation sim, System.Func<bool> cond, int maxSteps, string what)
        {
            Assert.Greater(SimTestKit.RunUntil(sim, () =>
            {
                string e = WorkerSystem.SpaceIssue(sim.State, sim.Context);
                if (e != null) Assert.Fail(e + "\n" + SimTestKit.Dump(sim));
                return cond();
            }, maxSteps), 0, what + "\n" + SimTestKit.Dump(sim));
        }

        /// <summary>한 칸 폭 통로에서 마주친 두 사람: 한쪽이 물러서고 둘 다 도착한다.</summary>
        [TestCase(16, 20)]
        [TestCase(17, 19)]
        public void Corridor_TwoWalkersMeet_BothArrive(int left, int right)
        {
            var sim = Arena(Corridor);
            var a = Walker(sim, left, 4, 21, 4);
            var b = Walker(sim, right, 4, 15, 4);
            RunClean(sim, () => At(a, 21, 4) && At(b, 15, 4), 800, "둘 다 도착");
        }

        /// <summary>둘씩 네 사람이 통로에서 마주쳐도 모두 도착한다.</summary>
        [Test]
        public void Corridor_FourWalkers_AllArrive()
        {
            var sim = Arena(Corridor);
            var w = new[] { Walker(sim, 16, 4, 21, 2), Walker(sim, 15, 4, 21, 6), Walker(sim, 20, 4, 15, 2), Walker(sim, 21, 4, 15, 6) };
            RunClean(sim, () => At(w[0], 21, 2) && At(w[1], 21, 6) && At(w[2], 15, 2) && At(w[3], 15, 6), 2000, "넷 다 도착");
        }

        /// <summary>통로 가운데서 쉬는 사람은 비켜 준다.</summary>
        [Test]
        public void Corridor_IdleWorker_StepsOut()
        {
            var sim = Arena(Corridor);
            var idle = Walker(sim, 18, 4, 18, 4);
            idle.State = WorkerState.Idle;
            var a = Walker(sim, 15, 4, 21, 4);
            RunClean(sim, () => At(a, 21, 4), 600, "지나간다");
        }

        /// <summary>막다른 곳 안의 사람이 나와야 들어갈 수 있으면, 입구에 선 사람이 먼저 물러선다.</summary>
        [Test]
        public void DeadEnd_InsideWorkerComesOutFirst()
        {
            var sim = Arena((x, y) => x < 18 || (y == 4 && x < 21)); // x 18~20은 한 줄짜리 막다른 길
            var inside = Walker(sim, 20, 4, 15, 4);
            var a = Walker(sim, 17, 4, 20, 4);
            RunClean(sim, () => At(inside, 15, 4) && At(a, 20, 4), 1200, "자리를 바꾼다");
        }

        /// <summary>직원과 대차가 통로에서 마주치면 빈손인 사람이 비킨다.</summary>
        [Test]
        public void Corridor_WalkerMeetsCart_WalkerYields()
        {
            var sim = Arena(Corridor);
            var s = sim.State;
            s.Carts.Add(new Cart { Id = 100, Parked = true, ParkPos = new GridPos(15, 4) });
            s.Workers.Add(new Worker { Id = s.NextWorkerId++, Name = "t", Craft = 50, Stamina = 50, X = 16, Y = 5, PrevX = 16, PrevY = 5 });
            sim.Enqueue(new MoveCartOrder(100, new GridPos(21, 6)));
            Worker b = null;
            RunClean(sim, () =>
            {
                if (b == null && s.Workers[0].TowCart >= 0) b = Walker(sim, 20, 4, 15, 6);
                return b != null && s.Cart(100).Parked && s.Cart(100).ParkPos.Equals(new GridPos(21, 6)) && At(b, 15, 6);
            }, 2000, "대차도 사람도 도착");
        }

        /// <summary>둘이 침대를 들고 가는 길에서 마주 오거나 서 있는 사람은 비키고, 들기는 끝난다.</summary>
        [TestCase(6, 5, 10, 5)]
        [TestCase(6, 7, 10, 7)]
        [TestCase(8, 5, 8, 5)]
        [TestCase(7, 6, 7, 6)]
        public void PairLift_MeetsWalker_BothFinish(int x, int y, int tx, int ty)
        {
            var sim = SimTestKit.NewSim(_data);
            var s = sim.State;
            SimTestKit.PlaceWorker(sim, "st_asm", 50, 0);
            SimTestKit.PlaceWorker(sim, "st_asm", 50, 1);
            var bed = SimTestKit.PutOnInput(sim, "st_asm", 1, "bed")[0];
            Worker b = null;
            RunClean(sim, () =>
            {
                if (b == null && bed.State == ItemState.Carried)
                {
                    b = Walker(sim, x, y, tx, ty);
                    if (x == tx && y == ty) b.State = WorkerState.Idle;
                }
                return b != null && s.Station("st_pack").Current == bed.Id;
            }, 3000, "포장대에 올렸다");
            RunClean(sim, () => bed.StepIndex >= 4 && bed.State == ItemState.OnCart, 3000, "포장해 내려놓았다");
            Assert.IsTrue(s.Workers.All(w => w.Task == null || w.Task.Kind != HaulKind.Lift || w.Task.ItemId != bed.Id));
        }

        /// <summary>6명이 두 달 동안 섞인 품목을 만들어도 겹치지 않고 멈추지 않는다.</summary>
        [TestCase(1ul)]
        [TestCase(2ul)]
        [TestCase(3ul)]
        public void SixWorkers_TwoMonths_NeverOverlapNorStall(ulong seed)
        {
            var sim = SimTestKit.NewSim(_data, seed);
            var s = sim.State;
            s.FirstOfferDone = true;
            foreach (var a in new[] { "st_cut", "st_edge", "st_asm", "st_asm", "st_pack", null }) LogisticsSoakTests.AddWorker(sim, _data, a);
            int perDay = (int)System.Math.Round(_data.Config.SecondsPerDay / _data.Config.SimStep), week = _data.Config.DaysPerWeek;
            var products = new[] { "bed", "bed", "nightstand", "bed", "bookshelf" };
            var ev = new List<SimEvent>();
            int next = 0;
            for (int day = 0; day < week * 8; day++)
            {
                if (day % week == 0 && s.Pallets.Count < sim.Spots.Pallets.Count)
                    sim.Enqueue(new DebugAddMaterialCommand(products[next % products.Length], 6, s.TotalDays + 10, -(++next)));
                for (int k = 0; k < perDay; k++)
                {
                    sim.Step(_data.Config.SimStep);
                    string e = WorkerSystem.SpaceIssue(s, sim.Context);
                    if (e != null) Assert.Fail($"{day}일: {e}\n" + SimTestKit.Dump(sim));
                }
                sim.DrainEvents(ev);
                Assert.IsFalse(ev.OfType<StallWarning>().Any(), $"멈춤 {day}일\n" + SimTestKit.Dump(sim));
                ev.Clear();
                foreach (var f in s.FloorStacks) foreach (int id in f.Items) s.Item(id).State = ItemState.Loaded;
                s.FloorStacks.Clear();
                foreach (var sp in sim.Spots.Outbound)
                {
                    var c = s.CartAt(sp.Id);
                    if (c == null || c.IsEmpty || c.ReservedBy >= 0) continue;
                    foreach (int id in c.Items) s.Item(id).State = ItemState.Loaded;
                    c.Items.Clear();
                    c.ResetIfEmpty();
                }
            }
            Assert.Greater(s.Items.Count(i => i.State == ItemState.Loaded), 20);
        }

        /// <summary>
        /// 제안 수락·하역·픽업까지 있는 실제 게임 석 달: 겹치지 않고 멈추지 않는다.
        /// 시드 2는 작업 자리에서 쉬는 담당과 물건을 들고 온 직원이, 시드 8은 하역 자리에서 기다리는 직원과 하역할 직원이 서로 기다리던 경우다.
        /// </summary>
        [TestCase(2ul, 4)]
        [TestCase(2ul, 3)]
        [TestCase(8ul, 4)]
        [TestCase(8ul, 3)]
        [TestCase(8ul, 2)]
        public void RealGame_ThreeMonths_NeverOverlapNorStall(ulong seed, int crew)
        {
            const double unitsPerDay = 0.5; // 이 속도로 납기 안에 끝낼 수 있는 제안만 받는다
            var s = SimTestKit.NewGame(_data, seed);
            var sim = new Simulation(_data, s);
            var keep = crew == 2 ? new[] { "st_cut", "st_asm" } : crew == 3 ? new[] { "st_cut", "st_edge", "st_asm" } : new[] { "st_cut", "st_edge", "st_asm", "st_pack" };
            s.Workers.RemoveAll(w => !keep.Contains(w.Assignment));
            var ev = new List<SimEvent>();
            int steps = (int)(_data.Config.SecondsPerDay / _data.Config.SimStep) * _data.Config.DaysPerWeek * _data.Config.WeeksPerMonth * 3;
            for (int k = 0; k < steps; k++)
            {
                sim.Step(_data.Config.SimStep);
                string e = WorkerSystem.SpaceIssue(s, sim.Context);
                if (e != null) Assert.Fail($"{s.TotalDays:F2}일: {e}\n" + SimTestKit.Dump(sim));
                sim.DrainEvents(ev);
                Assert.IsFalse(ev.OfType<StallWarning>().Any(), $"멈춤 {s.TotalDays:F1}일\n" + SimTestKit.Dump(sim));
                ev.Clear();
                foreach (var o in s.Offers.ToList())
                {
                    if (!AcceptOfferCommand.CanAccept(s, sim.Factory)) break;
                    int backlog = s.Orders.Where(x => x.State != OrderState.Done).Sum(x => x.Qty - x.Delivered);
                    if (!(s.Orders.Count == 0 && s.TotalDays < 1) && (backlog + o.Qty) / unitsPerDay + 3 > o.LeadDays) continue;
                    sim.Enqueue(new AcceptOfferCommand(o.Id));
                    sim.ApplyCommands();
                }
            }
            Assert.Greater(s.Orders.Count(o => o.State == OrderState.Done), 0, SimTestKit.Dump(sim));
        }
    }
}
