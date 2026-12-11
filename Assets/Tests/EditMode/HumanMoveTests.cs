using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using SofaSoGood.Core.Data;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Sim;
using SofaSoGood.Core.Systems;

namespace SofaSoGood.Tests
{
    /// <summary>사람답게 움직이기 (M1 침대 공장 3차 피드백, SPEC 7.3·7.5): 대차 계획, 모아 옮기기, 손으로 나르기, 트럭 최우선.</summary>
    public class HumanMoveTests
    {
        DataSet _data;

        [SetUp]
        public void SetUp()
        {
            _data = TestData.Load();
            _data.Offers.FirstOfferOnDay = 9999;
        }

        // ---- 1. 대차 계획 ----

        /// <summary>
        /// 키패드 예시: 엣지 기계(5) 오른쪽 완료 자리(6)에 찬 대차, 그 아래(3)에 빈 대차, 직원은 기계 아래(2).
        /// 빈 대차를 옆으로 치우고 → 찬 대차를 빼고 → 빈 대차를 넣고 → 찬 대차를 가져간다 (기계를 돌아가지 않는다).
        /// </summary>
        [Test]
        public void KeypadSwap_PicksAsidePlan_WithFewestSteps()
        {
            // 예시의 배치 그대로: 엣지기 앞 (12,2)도 작업 자리라 대차를 잠깐이라도 세울 수 없다 (지금 tier1은 1인 작업이라 (10,2)만)
            _data.Factory("tier1").Stations[1].OperatorSpots = new[] { new GridPos(10, 2), new GridPos(12, 2) };
            var sim = SimTestKit.NewSim(_data);
            var s = sim.State;
            SimTestKit.PlaceWorker(sim, "st_asm");
            var w = s.Workers[0];
            w.X = w.PrevX = 12; w.Y = w.PrevY = 2;
            w.HasTargetSpot = false; w.TargetStation = null; w.State = WorkerState.Idle;
            var full = SimTestKit.PutCart(sim, "st_edge.out", 3, "assemble", "bed", true);
            var empty = s.CartAt("st_asm.in");
            var out6 = sim.Spots.Get("st_edge.out").Pos;
            var target = sim.Spots.Get("st_asm.in").Pos;
            var at3 = new GridPos(out6.X, out6.Y + 1);
            Logistics.ParkCart(s, sim.Context, empty, at3);
            Logistics.RefreshCartBlocks(s, sim.Context);
            int fewest = FewestSteps(sim, w.Tile, at3, out6, out6, target);

            var plan = new WorkerSystem().PlanSwap(s, sim.Context, w, empty, at3, full, out6, target, "st_edge.out", "st_asm.in", true);
            Assert.IsTrue(plan.Aside, "후보 A: 빈 대차를 먼저 옆 칸으로");
            CollectionAssert.AreEqual(new[] { empty.Id, full.Id, empty.Id, full.Id }, plan.Steps.Select(x => x.CartId).ToArray(), "빈 → 찬 → 빈 → 찬 순서");
            Assert.AreEqual(out6, plan.Steps[2].To, "빈 대차는 완료 자리에");
            Assert.AreEqual(target, plan.Steps[3].To, "찬 대차는 투입 자리에");

            w.Task = new HaulTask { Id = s.NextTaskId++, Kind = HaulKind.Fetch, Wait = true, StationIndex = 2, SwapCartId = empty.Id, SourceSpot = "st_edge.out", TargetSpot = "st_asm.in", Phase = HaulPhase.FetchWait, ReturnPark = at3, HasReturnPark = true };
            empty.ReservedBy = w.Task.Id;
            int walked = 0;
            var last = w.Tile;
            int n = SimTestKit.RunUntil(sim, () =>
            {
                SimTestKit.AssertNoCartOverlap(sim);
                if (!w.Tile.Equals(last)) { walked++; last = w.Tile; }
                return full.SpotId == "st_asm.in" && empty.SpotId == "st_edge.out";
            }, 1200);
            Assert.Greater(n, 0, SimTestKit.Dump(sim));
            Assert.AreEqual(fewest, walked, "가능한 모든 방법 중 가장 적은 걸음");
        }

        /// <summary>직원 1명이 두 대차(a → aTo, b → bTo)를 옮기는 가장 적은 걸음 수 (엣지기·조립대 사이 칸만 쓰는 전수 탐색).</summary>
        static int FewestSteps(Simulation sim, GridPos worker, GridPos a, GridPos b, GridPos aTo, GridPos bTo)
        {
            var map = sim.Context.Map;
            var cells = new List<GridPos>();
            for (int y = 0; y < map.Height; y++)
                for (int x = 8; x < map.Width; x++)
                    if (map.IsStaticWalkable(new GridPos(x, y)) && y <= 6) cells.Add(new GridPos(x, y));
            var ops = new HashSet<GridPos>(sim.Factory.Stations.SelectMany(x => x.OperatorSpots));
            bool In(GridPos p) => cells.Contains(p);
            var dirs = new[] { (1, 0), (0, 1), (-1, 0), (0, -1) };
            var seen = new HashSet<(GridPos, GridPos, GridPos, int)>();
            var q = new Queue<((GridPos w, GridPos a, GridPos b, int held) st, int d)>();
            // 걸음이 0인 상태 바꿈(잡기·놓기)은 같은 거리로 바로 넣는다: held 0 빈손, 1 대차 a, 2 대차 b
            void Push(GridPos w, GridPos ca, GridPos cb, int held, int d)
            {
                if (!seen.Add((w, ca, cb, held))) return;
                q.Enqueue(((w, ca, cb, held), d));
                // 남의 작업 자리에는 잠깐이라도 대차를 세우지 않는다
                if (held != 0) { if (!ops.Contains(held == 1 ? ca : cb)) Push(w, ca, cb, 0, d); }
                else
                {
                    if (Dist(w, ca) == 1) Push(w, ca, cb, 1, d);
                    if (Dist(w, cb) == 1) Push(w, ca, cb, 2, d);
                }
            }
            Push(worker, a, b, 0, 0);
            while (q.Count > 0)
            {
                var (st, d) = q.Dequeue();
                if (st.a.Equals(aTo) && st.b.Equals(bTo)) return d;
                var cart = st.held == 1 ? st.a : st.b;
                var other = st.held == 1 ? st.b : st.a;
                foreach (var (dx, dy) in dirs)
                {
                    var to = new GridPos(st.w.X + dx, st.w.Y + dy);
                    if (!In(to)) continue;
                    if (st.held == 0) { if (!to.Equals(st.a) && !to.Equals(st.b)) Push(to, st.a, st.b, 0, d + 1); continue; }
                    if (to.Equals(other)) continue;
                    if (!to.Equals(cart))
                    {
                        // 당기기: 대차는 직원이 떠난 칸으로
                        if (st.held == 1) Push(to, st.w, st.b, 1, d + 1); else Push(to, st.a, st.w, 2, d + 1);
                        continue;
                    }
                    foreach (var (ex, ey) in dirs)
                    {
                        // 밀기: 대차는 그 앞(옆) 칸으로
                        var c2 = new GridPos(cart.X + ex, cart.Y + ey);
                        if (!In(c2) || c2.Equals(st.w) || c2.Equals(other)) continue;
                        if (st.held == 1) Push(to, c2, st.b, 1, d + 1); else Push(to, st.a, c2, 2, d + 1);
                    }
                }
            }
            return -1;
        }

        // ---- 우회 ----

        [Test]
        public void TwoSidedTable_WorkerTakesNearestSpot_NotFirstInList()
        {
            foreach (int k in new[] { 0, 1 })
            {
                var sim = SimTestKit.NewSim(_data);
                var st = sim.Factory.Stations[3];
                var spot = st.OperatorSpots[k];
                var w = SimTestKit.PlaceWorker(sim, "st_pack", 50, k);
                w.X = w.PrevX = spot.X + 2; // 작업 자리 옆쪽에 서 있다
                var bed = new Item { Id = sim.State.NextItemId++, OrderId = -1, ProductId = "bed", StepIndex = 3, PickupDay = 10, State = ItemState.InProcess, Location = "st_pack" };
                sim.State.Items.Add(bed);
                sim.State.Station("st_pack").Current = bed.Id; // 포장할 것이 있을 때 (없으면 작업 자리를 비우고 한 칸 뒤에서 쉰다)
                w.HasTargetSpot = false; w.TargetStation = null; w.State = WorkerState.Idle;
                SimTestKit.Run(sim, 2);
                Assert.IsTrue(w.HasTargetSpot);
                Assert.AreEqual(spot, w.TargetSpot, "걸어서 가까운 쪽 작업 자리로 간다");
            }
        }

        // ---- 2. 운반 시점 ----

        [Test]
        public void NextProcessUnstaffed_CutFinishesAll_ThenMovesAtOnce()
        {
            var sim = SimTestKit.NewSim(_data);
            var s = sim.State;
            s.Multitask = true;
            var w = SimTestKit.PlaceWorker(sim, "st_cut");
            SimTestKit.PutOnInput(sim, "st_cut", 4, "bed");
            int atMove = -1, moves = 0;
            bool was = false;
            Assert.Greater(SimTestKit.RunUntil(sim, () =>
            {
                var t = w.Task;
                bool go = t != null && t.StationIndex == 1 && t.Phase != HaulPhase.HandBring && (t.Kind == HaulKind.Fetch || t.Kind == HaulKind.Pull || t.Kind == HaulKind.HandCarry);
                if (go && !was)
                {
                    moves++;
                    if (atMove < 0) atMove = s.Items.Count(i => i.StepIndex == 1);
                }
                was = go || t != null;
                return s.Stations[1].Current >= 0;
            }, 6000), 0, SimTestKit.Dump(sim));
            Assert.AreEqual(4, atMove, "네 개를 다 가공한 뒤에 옮기기 시작한다");
            Assert.AreEqual(1, moves, "한 번에 옮긴다");
        }

        [Test]
        public void NextProcessStaffed_PullsAsBefore()
        {
            var sim = SimTestKit.NewSim(_data);
            var s = sim.State;
            s.Multitask = false; // 담당 일만 본다 (아니면 가공 라인의 남은 자리를 돕는다)
            SimTestKit.PlaceWorker(sim, "st_cut");
            var e = SimTestKit.PlaceWorker(sim, "st_edge");
            SimTestKit.PutOnInput(sim, "st_cut", 4, "bed");
            Assert.Greater(SimTestKit.RunUntil(sim, () => e.Task != null && e.Task.Kind == HaulKind.Fetch, 400), 0, "엣지 담당이 있으면 지금처럼 당겨 오러 간다");
        }

        // ---- 손으로 나르기 ----

        [Test]
        public void OneRawItem_CarriedByHand_StraightOntoMachine()
        {
            var sim = SimTestKit.NewSim(_data);
            var s = sim.State;
            var w = SimTestKit.PlaceWorker(sim, "st_cut");
            sim.Enqueue(new DebugAddMaterialCommand("bed", 1, 10));
            sim.ApplyCommands();
            var it = s.Items.Last();
            bool carried = false;
            Assert.Greater(SimTestKit.RunUntil(sim, () =>
            {
                Assert.Less(w.TowCart, 0, "대차를 끌지 않는다");
                Assert.AreNotEqual(ItemState.OnCart, it.State, "대차에 싣지 않는다");
                carried |= it.State == ItemState.Carried && w.Task.Load.Contains(it.Id);
                return it.State == ItemState.InProcess;
            }, 1000), 0, SimTestKit.Dump(sim));
            Assert.IsTrue(carried);
            Assert.AreEqual(it.Id, s.Stations[0].Current);
        }

        [Test]
        public void FewCutItems_NearStations_CarriedByHandOntoInputCart()
        {
            // 가공 완료 자리와 엣지 투입 자리를 가깝게 두면 2~3개는 손이 빠르다
            var sim = SimTestKit.NewSim(_data);
            var s = sim.State;
            var w = SimTestKit.PlaceWorker(sim, "st_edge");
            SimTestKit.PutCart(sim, "st_cut2.out", 2, "edge", "bed", true);
            var inCart = s.CartAt("st_edge.in");
            bool hand = false;
            Assert.Greater(SimTestKit.RunUntil(sim, () =>
            {
                Assert.Less(w.TowCart, 0, "대차를 끌지 않는다");
                hand |= w.Task != null && w.Task.Kind == HaulKind.HandCarry;
                return inCart.Items.Count == 2;
            }, 1000), 0, SimTestKit.Dump(sim));
            Assert.IsTrue(hand);
            Assert.AreEqual("st_edge.in", inCart.SpotId);
        }

        [Test]
        public void ManyItems_MovedByCart()
        {
            var sim = SimTestKit.NewSim(_data);
            var s = sim.State;
            _data.Balance.Logistics.HandCarryTrips = 2; // 두 번까지만 손으로
            var w = SimTestKit.PlaceWorker(sim, "st_edge");
            var full = SimTestKit.PutCart(sim, "st_cut.out", 4, "edge", "bed", true);
            Assert.Greater(SimTestKit.RunUntil(sim, () =>
            {
                Assert.IsFalse(w.Task != null && w.Task.Kind == HaulKind.HandCarry);
                return full.SpotId == "st_edge.in";
            }, 2000), 0, SimTestKit.Dump(sim));
        }

        // ---- 3. 포장 → 출고 ----

        [Test]
        public void PackedBed_OutboundNear_CarriedStraightThere_ByTwo()
        {
            var sim = SimTestKit.NewSim(_data);
            var s = sim.State;
            s.Multitask = false;
            SimTestKit.PlaceWorker(sim, "st_pack", 50, 0);
            SimTestKit.PlaceWorker(sim, "st_pack", 50, 1);
            s.Carts.Clear(); // 포장대 옆에 대차가 없을 때만 바로 들고 간다
            var it = SimTestKit.PutOnInput(sim, "st_pack", 1, "bed")[0];
            Assert.Greater(SimTestKit.RunUntil(sim, () =>
            {
                Assert.AreNotEqual(ItemState.OnCart, it.State, "대차를 거치지 않는다");
                return it.State == ItemState.OnFloor;
            }, 3000), 0, SimTestKit.Dump(sim));
            Assert.AreEqual(SpotKind.Outbound, sim.Spots.Get(it.Location).Kind);
        }

        [Test]
        public void PackedBed_OutboundFar_PutOnCartBesideTable()
        {
            _data.Balance.Logistics.DirectCarryMaxTiles = 0;
            var sim = SimTestKit.NewSim(_data);
            sim.State.Multitask = false;
            SimTestKit.PlaceWorker(sim, "st_pack", 50, 0);
            SimTestKit.PlaceWorker(sim, "st_pack", 50, 1);
            var it = SimTestKit.PutOnInput(sim, "st_pack", 1, "bed")[0];
            Assert.Greater(SimTestKit.RunUntil(sim, () => it.State == ItemState.OnCart, 3000), 0, SimTestKit.Dump(sim));
            Assert.IsTrue(sim.State.CartAt("st_pack.out").Items.Contains(it.Id));
        }

        [Test]
        public void Outbound_OneTileFromPackTable_CartOnOutboundSide()
        {
            var f = _data.Factory("tier1");
            var pack = f.Stations.First(x => x.Id == "st_pack");
            foreach (var c in f.Outbound.Cells)
                Assert.GreaterOrEqual(System.Math.Max(System.Math.Abs(c.X - pack.Pos.X), System.Math.Abs(c.Y - pack.Pos.Y)), 2, $"출고 칸 {c}는 포장대와 한 칸 이상 떨어진다");
            Assert.Less(Dist(pack.OutputCart.Value, f.Outbound.Cells[0]), Dist(pack.Pos, f.Outbound.Cells[0]), "포장 완료 대차는 포장대의 출고 쪽");
        }

        static int Dist(GridPos a, GridPos b) => System.Math.Abs(a.X - b.X) + System.Math.Abs(a.Y - b.Y);

        // ---- 4. 트럭 ----

        Simulation TruckGame(string product, int packed, out Order order)
        {
            var s = Simulation.NewGame(_data, 1);
            var sim = new Simulation(_data, s) { AllowDebug = true };
            s.FirstOfferDone = true;
            var offer = new Offer { Id = s.NextOfferId++, ClientId = "client_a", ProductId = product, Qty = packed, UnitFee = 100, LeadDays = 1, ExpireDay = 10 };
            s.Offers.Add(offer);
            sim.Enqueue(new AcceptOfferCommand(offer.Id));
            sim.ApplyCommands();
            order = s.Orders.Last();
            int id = order.Id;
            s.Trucks.RemoveAll(t => t.Kind == TruckKind.Material && t.OrderId == id);
            var f = new FloorStack { SpotId = sim.Spots.Outbound[0].Id, ProductId = product };
            for (int i = 0; i < packed; i++)
            {
                var it = new Item { Id = s.NextItemId++, OrderId = id, ProductId = product, StepIndex = _data.Product(product).Route.Length, PickupDay = order.PickupDay, State = ItemState.OnFloor, Location = f.SpotId };
                s.Items.Add(it);
                f.Items.Add(it.Id);
            }
            s.FloorStacks.Add(f);
            return sim;
        }

        [Test]
        public void PickupTruck_ArrivesWhileBusy_TwoWorkersGoAtOnce()
        {
            var sim = TruckGame("bed", 2, out var order);
            var s = sim.State;
            sim.Enqueue(new DebugAddMaterialCommand("bed", 6, 20));
            Assert.Greater(SimTestKit.RunUntil(sim, () => TruckSystem.DockedTruck(s, TruckKind.Pickup) != null, 1000), 0);
            Assert.Greater(SimTestKit.RunUntil(sim, () => s.Workers.Count(w => w.Task != null && w.Task.Kind == HaulKind.Lift && w.Task.LiftStep == HandlingStep.LoadTruck) == 2, (int)(2 / _data.Config.SimStep)), -1, "2초 안에 두 명이 간다\n" + SimTestKit.Dump(sim));
            CollectionAssert.AreEquivalent(new[] { "st_asm", "st_pack" }, s.Workers.Where(w => w.Task != null && w.Task.LiftStep == HandlingStep.LoadTruck && w.Task.Kind == HaulKind.Lift).Select(w => w.Assignment).ToArray(), "일이 없는 두 사람 (조립·포장 담당)이 간다");
            Assert.Greater(SimTestKit.RunUntil(sim, () => order.State == OrderState.Done, 2000), 0, SimTestKit.Dump(sim));
        }

        [Test]
        public void MaterialTruck_Arrives_HandsFreeWorkerUnloads_EvenIfNotCutter()
        {
            var sim = SimTestKit.NewSim(_data);
            var s = sim.State;
            s.FirstOfferDone = true;
            SimTestKit.PlaceWorker(sim, "st_cut");
            SimTestKit.PlaceWorker(sim, "st_asm");
            SimTestKit.PutOnInput(sim, "st_cut", 4, "bed");
            SimTestKit.Run(sim, 10); // 가공 담당은 일하는 중
            var offer = new Offer { Id = s.NextOfferId++, ClientId = "client_a", ProductId = "bed", Qty = 4, UnitFee = 100, LeadDays = 20, ExpireDay = 10 };
            s.Offers.Add(offer);
            sim.Enqueue(new AcceptOfferCommand(offer.Id));
            sim.ApplyCommands();
            s.Trucks.Single(t => t.Kind == TruckKind.Material).ArriveDay = s.TotalDays;
            Assert.Greater(SimTestKit.RunUntil(sim, () => s.Workers.Any(w => w.State == WorkerState.Unloading), (int)(12 / _data.Config.SimStep)), 0, SimTestKit.Dump(sim));
            Assert.AreEqual("st_asm", s.Workers.First(w => w.State == WorkerState.Unloading).Assignment, "손이 빈 직원이 바로 간다");
        }
    }
}
