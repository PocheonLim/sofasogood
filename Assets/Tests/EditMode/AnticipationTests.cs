using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using SofaSoGood.Core.Data;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Sim;
using SofaSoGood.Core.Systems;

namespace SofaSoGood.Tests
{
    /// <summary>다음 일을 예상하고 움직이기, 엣지 대차 합치기, 앞쪽부터 상차, 2인 대열 (침대 공장 6차, SPEC 7.3).</summary>
    public class AnticipationTests
    {
        DataSet _data;

        [SetUp]
        public void SetUp() => _data = TestData.Load();

        static int Far(GridPos a, GridPos b) => Math.Abs(a.X - b.X) + Math.Abs(a.Y - b.Y);

        static void CheckSpace(Simulation sim)
        {
            string e = WorkerSystem.SpaceIssue(sim.State, sim.Context);
            if (e != null) Assert.Fail(e + "\n" + SimTestKit.Dump(sim));
        }

        Worker Stand(Simulation sim, string station, GridPos p)
        {
            var w = SimTestKit.PlaceWorker(sim, station);
            w.X = w.PrevX = p.X;
            w.Y = w.PrevY = p.Y;
            w.State = WorkerState.Idle;
            w.TargetStation = null;
            w.HasTargetSpot = false;
            return w;
        }

        // ---- 1. 제자리 대기와 팀 유지 ----

        /// <summary>w가 station 일을 하고 있는지 (작업, 조립품 내리기, 포장대에 올리기·내리기).</summary>
        static string DoesStation(Worker w)
        {
            if (w.Task != null && w.Task.Kind == HaulKind.Lift) return w.Task.LiftStep == HandlingStep.DropAssembled ? "st_asm" : w.Task.LiftStep == HandlingStep.LoadTruck ? null : "st_pack";
            return w.Task == null ? w.TargetStation : null;
        }

        /// <summary>조립 2·포장 2: 조립 팀은 조립만, 포장 팀은 포장만 하고 역할이 한 번도 뒤바뀌지 않는다. 포장 팀은 포장대 근처에서 기다린다.</summary>
        [TestCase(true)]
        [TestCase(false)]
        public void FourWorkers_TeamsNeverSwapRoles(bool assigned)
        {
            var sim = SimTestKit.NewSim(_data);
            var s = sim.State;
            var asmTeam = new List<Worker>();
            var packTeam = new List<Worker>();
            for (int i = 0; i < 2; i++) asmTeam.Add(SimTestKit.PlaceWorker(sim, "st_asm", 50, i));
            for (int i = 0; i < 2; i++) packTeam.Add(SimTestKit.PlaceWorker(sim, "st_pack", 50, i));
            var beds = SimTestKit.PutOnInput(sim, "st_asm", 6, "bed");
            if (!assigned)
            {
                // 담당이 없어도 이어서 하고 있으면 팀이다
                foreach (var w in s.Workers)
                {
                    w.LastStation = w.Assignment;
                    w.LastCount = 2;
                    w.Assignment = null;
                }
            }
            var table = s.Station("st_pack");
            var pos = sim.Factory.Stations[WorkerOps.StationIndex(sim.Factory, "st_pack")].Pos;
            int cycles = 0;
            int lastBed = -1;
            Assert.Greater(SimTestKit.RunUntil(sim, () =>
            {
                CheckSpace(sim);
                bool left = beds.Any(b => b.StepIndex < 3);
                if (left)
                {
                    foreach (var w in asmTeam) Assert.AreNotEqual("st_pack", DoesStation(w), "조립 팀이 포장하러 갔다\n" + SimTestKit.Dump(sim));
                    foreach (var w in packTeam)
                    {
                        Assert.AreNotEqual("st_asm", DoesStation(w), "포장 팀이 조립하러 갔다\n" + SimTestKit.Dump(sim));
                        if (w.State == WorkerState.Idle && w.Path.Count == 0) Assert.LessOrEqual(Far(w.Tile, pos), 5, "포장 팀은 포장대 근처에서 기다린다\n" + SimTestKit.Dump(sim));
                    }
                }
                if (table.Current >= 0 && table.Current != lastBed)
                {
                    lastBed = table.Current;
                    cycles++;
                }
                return beds.All(b => b.StepIndex >= 4);
            }, 8000), 0, SimTestKit.Dump(sim));
            Assert.AreEqual(6, cycles);
        }

        /// <summary>둘이 조립하던 팀은 혼자가 되지 않고 이어서 다음 물건을 함께 조립한다.</summary>
        [Test]
        public void FourWorkers_EveryBedIsAssembledAndPackedByTwo()
        {
            var sim = SimTestKit.NewSim(_data);
            var s = sim.State;
            for (int i = 0; i < 2; i++) SimTestKit.PlaceWorker(sim, "st_asm", 50, i);
            for (int i = 0; i < 2; i++) SimTestKit.PlaceWorker(sim, "st_pack", 50, i);
            var beds = SimTestKit.PutOnInput(sim, "st_asm", 4, "bed");
            var most = new Dictionary<string, int>();
            Assert.Greater(SimTestKit.RunUntil(sim, () =>
            {
                foreach (var st in new[] { "st_asm", "st_pack" })
                {
                    int cur = s.Station(st).Current;
                    if (cur < 0) continue;
                    string key = st + cur;
                    int n = s.Workers.Count(w => w.IsWorkingAt(st));
                    most[key] = Math.Max(n, most.TryGetValue(key, out int m) ? m : 0);
                }
                return beds.All(b => b.StepIndex >= 4);
            }, 8000), 0, SimTestKit.Dump(sim));
            Assert.AreEqual(8, most.Count);
            foreach (var p in most) Assert.AreEqual(2, p.Value, p.Key);
        }

        /// <summary>앞 공정에서 곧 물건이 넘어오면 멀리 있는 다른 일을 잡지 않고 그 자리에서 기다린다. 멀었으면 다른 일을 한다.</summary>
        [TestCase(0.9, true)]
        [TestCase(0.0, false)]
        public void ExpectedItem_WaitsInPlace(double progress, bool waits)
        {
            var sim = SimTestKit.NewSim(_data);
            var s = sim.State;
            s.Station("st_asm").Current = -1;
            SimTestKit.PlaceWorker(sim, "st_asm");
            var pack = Stand(sim, "st_pack", new GridPos(6, 7));
            var it = SimTestKit.PutOnInput(sim, "st_asm", 1, waits ? "nightstand" : "bed")[0];
            s.CartAt("st_asm.in").Items.Clear();
            s.Station("st_asm").Current = it.Id;
            s.Station("st_asm").Progress = progress;
            it.State = ItemState.InProcess;
            it.Location = "st_asm";
            SimTestKit.PutOnInput(sim, "st_cut", 3); // 멀리 있는 일
            int steps = (int)(1.0 / _data.Config.SimStep);
            bool left = false;
            for (int i = 0; i < steps; i++)
            {
                sim.Step(_data.Config.SimStep);
                left |= waits ? pack.TargetStation == "st_cut" : pack.TargetStation != null;
            }
            Assert.AreEqual(!waits, left, SimTestKit.Dump(sim));
            if (waits) Assert.LessOrEqual(Far(pack.Tile, new GridPos(6, 7)), 4, SimTestKit.Dump(sim));
        }

        /// <summary>한 일이 끝나고 할 일이 없으면 담당 자리로 돌아가지 않고 그 자리에 있는다.</summary>
        [Test]
        public void AfterWork_StaysWhereItEnded()
        {
            var sim = SimTestKit.NewSim(_data);
            var s = sim.State;
            var w = Stand(sim, "st_edge", new GridPos(6, 4));
            SimTestKit.PutOnInput(sim, "st_pack", 1);
            Assert.Greater(SimTestKit.RunUntil(sim, () => w.IsWorkingAt("st_pack"), 600), 0, SimTestKit.Dump(sim));
            SimTestKit.Run(sim, 1200);
            Assert.AreEqual(WorkerState.Idle, w.State, SimTestKit.Dump(sim));
            Assert.LessOrEqual(Far(w.Tile, new GridPos(6, 6)), 5, "엣지 자리(10, 2)로 돌아가지 않는다\n" + SimTestKit.Dump(sim));
        }

        /// <summary>같은 순위의 일이 둘이면 완성에 가까운 공정을 먼저 한다 (M2R). 가까운 쪽은 같은 공정 안에서만 따진다.</summary>
        [TestCase(7, 3, "st_asm")]
        [TestCase(10, 4, "st_asm")]
        public void SameRank_CloserToCompletionFirst_EvenIfFarther(int x, int y, string expected)
        {
            var sim = SimTestKit.NewSim(_data);
            var w = Stand(sim, "st_cut", new GridPos(x, y));
            w.Assignment = null;
            SimTestKit.PutOnInput(sim, "st_cut", 3);
            SimTestKit.PutOnInput(sim, "st_asm", 3);
            Assert.Greater(SimTestKit.RunUntil(sim, () => w.TargetStation != null, 100), -1);
            Assert.AreEqual(expected.Substring(0, 5), w.TargetStation.Substring(0, 5), SimTestKit.Dump(sim));
        }

        // ---- 2. 엣지 완료 대차 ----

        Simulation EdgeDone(int inAssembly, int left, out Worker helper)
        {
            var sim = SimTestKit.NewSim(_data);
            sim.State.Multitask = true;
            for (int i = 0; i < 2; i++) SimTestKit.PlaceWorker(sim, "st_asm", 50, i);
            SimTestKit.PutOnInput(sim, "st_asm", inAssembly, "bed");
            SimTestKit.PutCart(sim, "st_edge.out", left, "assemble", "bed");
            helper = Stand(sim, "st_edge", new GridPos(10, 2));
            return sim;
        }

        /// <summary>엣지에 더 올 것이 없으면 남은 완료 대차를 조립 투입 대차 옆 빈 칸으로 가져다 둔다.</summary>
        [Test]
        public void EdgeFinished_CartMovesNextToAssembly()
        {
            var sim = EdgeDone(6, 5, out _);
            var c = sim.State.CartAt("st_edge.out");
            var at = sim.Spots.Get("st_asm.in").Pos;
            Assert.Greater(SimTestKit.RunUntil(sim, () => { CheckSpace(sim); return c.Parked; }, 1200), 0, SimTestKit.Dump(sim));
            Assert.LessOrEqual(Far(c.ParkPos, at), 2, SimTestKit.Dump(sim));
        }

        /// <summary>엣지에 아직 물건이 있으면 완료 대차를 그대로 둔다.</summary>
        [Test]
        public void EdgeStillWorking_CartStays()
        {
            var sim = EdgeDone(6, 2, out _);
            SimTestKit.PutOnInput(sim, "st_edge", 4, "bed");
            var c = sim.State.CartAt("st_edge.out");
            SimTestKit.Run(sim, 200);
            Assert.AreEqual("st_edge.out", c.SpotId, SimTestKit.Dump(sim));
        }

        /// <summary>근처에 둔 대차의 물건까지 합쳐 한도 안이면 손으로 옮겨 담고 빈 대차를 치운다.</summary>
        [Test]
        public void NearbyCart_IsMergedByHand_AndCleared()
        {
            var sim = EdgeDone(4, 3, out var helper);
            var s = sim.State;
            var c = s.CartAt("st_edge.out");
            c.SpotId = null;
            c.Parked = true;
            c.ParkPos = new GridPos(12, 4);
            var items = c.Items.ToList();
            bool carried = false;
            Assert.Greater(SimTestKit.RunUntil(sim, () =>
            {
                CheckSpace(sim);
                carried |= helper.Task != null && helper.Task.Kind == HaulKind.HandCarry && helper.Task.Load.Count > 0;
                return c.IsEmpty && !(c.Parked && c.ParkPos.Equals(new GridPos(12, 4))) && c.HaulerId < 0;
            }, 4000), 0, SimTestKit.Dump(sim));
            Assert.IsTrue(carried, "손으로 옮긴다");
            Assert.IsTrue(items.All(i => s.Item(i).Location != "cart." + c.Id));
        }

        /// <summary>합치면 한도를 넘으면 옮기지 않는다.</summary>
        [Test]
        public void NearbyCart_OverCapacity_StaysParked()
        {
            var sim = EdgeDone(6, 6, out var helper);
            var c = sim.State.CartAt("st_edge.out");
            c.SpotId = null;
            c.Parked = true;
            c.ParkPos = new GridPos(12, 4);
            for (int i = 0; i < 60; i++)
            {
                sim.Step(_data.Config.SimStep);
                Assert.IsFalse(helper.Task != null && helper.Task.Kind == HaulKind.HandCarry, SimTestKit.Dump(sim));
            }
        }

        // ---- 3. 출고와 대열 ----

        Simulation Truck(int[] cells, out Order order)
        {
            var sim = SimTestKit.NewSim(_data);
            var s = sim.State;
            s.FirstOfferDone = true;
            int cap = _data.Product("bed").FloorStackCap;
            var offer = new Offer { Id = s.NextOfferId++, ClientId = "client_a", ProductId = "bed", Qty = cells.Length * cap, UnitFee = 100, LeadDays = 1, ExpireDay = 10 };
            s.Offers.Add(offer);
            sim.Enqueue(new AcceptOfferCommand(offer.Id));
            sim.ApplyCommands();
            order = s.Orders.Last();
            int id = order.Id;
            s.Trucks.RemoveAll(t => t.Kind == TruckKind.Material && t.OrderId == id);
            foreach (int x in cells)
            {
                var sp = sim.Spots.At(new GridPos(x, 6));
                var f = new FloorStack { SpotId = sp.Id, ProductId = "bed" };
                for (int i = 0; i < cap; i++)
                {
                    var it = new Item { Id = s.NextItemId++, OrderId = id, ProductId = "bed", StepIndex = _data.Product("bed").Route.Length, PickupDay = order.PickupDay, State = ItemState.OnFloor, Location = sp.Id };
                    s.Items.Add(it);
                    f.Items.Add(it.Id);
                }
                s.FloorStacks.Add(f);
            }
            return sim;
        }

        static Worker Leader(Simulation sim) => sim.State.Workers.FirstOrDefault(w => w.Task != null && w.Task.Kind == HaulKind.Lift && w.Task.Phase == HaulPhase.LiftCarry && !w.Task.Solo);

        /// <summary>상차는 트럭에 가까운 출고 칸(앞쪽)부터.</summary>
        [Test]
        public void Loading_TakesFrontCellFirst()
        {
            var sim = Truck(new[] { 4, 3, 2, 1 }, out var order);
            var s = sim.State;
            Stand(sim, "st_pack", new GridPos(6, 5));
            Stand(sim, "st_pack", new GridPos(6, 7));
            var xs = new List<int>();
            var seen = new HashSet<int>();
            Assert.Greater(SimTestKit.RunUntil(sim, () =>
            {
                CheckSpace(sim);
                var lead = Leader(sim);
                if (lead != null && seen.Add(lead.Task.ItemId)) xs.Add(sim.Spots.Get(lead.Task.SourceSpot).Pos.X);
                return order.State == OrderState.Done;
            }, 4000), 0, SimTestKit.Dump(sim));
            Assert.AreEqual(order.Qty, xs.Count);
            CollectionAssert.AreEqual(xs.OrderBy(x => x).ToList(), xs, "앞쪽 칸부터: " + string.Join(",", xs));
        }

        /// <summary>막힌 것이 없으면 기본 대열(8·2)로 든다.</summary>
        [Test]
        public void Formation_DefaultIsSides()
        {
            var sim = Truck(new[] { 2 }, out _);
            Stand(sim, "st_pack", new GridPos(2, 4));
            Stand(sim, "st_pack", new GridPos(2, 8));
            Assert.Greater(SimTestKit.RunUntil(sim, () => Leader(sim) != null, 2000), 0, SimTestKit.Dump(sim));
            var q = Leader(sim).Task.Pose;
            Assert.AreEqual(new GridPos(2, 5), q.Lead);
            Assert.AreEqual(new GridPos(2, 7), q.Mate);
        }

        /// <summary>양옆 칸이 막히면 모서리 두 칸에 나란히 서서 든다.</summary>
        [Test]
        public void Formation_SideBlocked_StandsOnCorners()
        {
            var sim = Truck(new[] { 2 }, out var order);
            Stand(sim, "st_pack", new GridPos(4, 4));
            Stand(sim, "st_pack", new GridPos(4, 8));
            SimTestKit.ParkDummy(sim, new GridPos(2, 5));
            Assert.Greater(SimTestKit.RunUntil(sim, () => Leader(sim) != null, 2000), 0, SimTestKit.Dump(sim));
            var q = Leader(sim).Task.Pose;
            Assert.AreEqual(new GridPos(2, 6), q.Item);
            Assert.AreEqual(1, Math.Abs(q.Lead.X - 2), "모서리 칸");
            Assert.AreEqual(1, Math.Abs(q.Lead.Y - 6));
            Assert.AreEqual(1, Math.Abs(q.Mate.X - 2));
            Assert.AreEqual(1, Math.Abs(q.Mate.Y - 6));
            Assert.IsTrue(q.Lead.Y == q.Mate.Y || q.Lead.X == q.Mate.X, "한쪽에 나란히 (7·9, 1·3)");
            Assert.Greater(SimTestKit.RunUntil(sim, () => { CheckSpace(sim); return order.State == OrderState.Done; }, 3000), 0, "싣는다\n" + SimTestKit.Dump(sim));
        }

        /// <summary>벽 옆 좁은 길에서는 앞뒤 한 줄(1·3)로 서서 간다. 앞선 사람은 뒷걸음(가는 쪽의 반대를 봄), 뒷사람은 가는 쪽을 본다. 넓어지면 대열을 돌린다.</summary>
        [Test]
        public void Formation_NarrowPath_GoesInline_FrontWalksBackward()
        {
            _data.Factory("tier1").Walls = new[] { new GridPos(2, 5), new GridPos(3, 5), new GridPos(4, 5) };
            var sim = Truck(new[] { 4 }, out var order);
            var s = sim.State;
            Stand(sim, "st_pack", new GridPos(3, 8));
            Stand(sim, "st_pack", new GridPos(6, 7));
            bool backward = false, turned = false;
            Assert.Greater(SimTestKit.RunUntil(sim, () =>
            {
                CheckSpace(sim);
                var w = Leader(sim);
                if (w != null && w.Task.Poses.Count > 0 && (w.X != w.PrevX || w.Y != w.PrevY))
                {
                    var a = w.Task.Pose;
                    var b = w.Task.Poses[0];
                    var mate = s.Worker(w.Task.PartnerId);
                    int dx = b.Item.X - a.Item.X, dy = b.Item.Y - a.Item.Y;
                    if (a.Item.Equals(b.Item)) turned = true;
                    else if (a.Lead.Y == a.Mate.Y && dx != 0)
                    {
                        var front = (a.Lead.X - a.Mate.X) * dx > 0 ? w : mate;
                        var rear = front == w ? mate : w;
                        Assert.AreEqual(-dx, front.FaceX, "앞사람은 뒷걸음");
                        Assert.AreEqual(dx, rear.FaceX, "뒷사람은 가는 쪽");
                        backward = true;
                    }
                }
                return order.Delivered > 0;
            }, 4000), 0, SimTestKit.Dump(sim));
            Assert.IsTrue(backward, "한 줄로 간 적이 있다");
            Assert.IsTrue(turned, "대열을 돌린다");
        }
    }
}
