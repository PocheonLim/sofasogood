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
    /// <summary>대차 옮기기 지시와 대차 겹침 금지 (M1 침대 공장 2차 피드백, SPEC 7.3).</summary>
    public class CartOrderTests
    {
        const int FirstCart = 100;
        DataSet _data;

        [SetUp]
        public void SetUp() => _data = TestData.Load();

        // ---- 좁은 통로 시험장: 공장 오른쪽(x 14~21)에 벽으로 막은 방. open(x, y)인 칸만 걸을 수 있다 ----

        Simulation Arena(Func<int, int, bool> open, (int x, int y)[] carts, (int x, int y)[] workers)
        {
            _data.Offers.FirstOfferOnDay = 9999;
            var f = _data.Factory("tier1");
            f.GridW = 22;
            var walls = new List<GridPos>();
            for (int x = 14; x < f.GridW; x++)
                for (int y = 0; y < f.GridH; y++)
                    if (x == 14 || !open(x, y)) walls.Add(new GridPos(x, y));
            f.Walls = walls.ToArray();
            var sim = SimTestKit.NewSim(_data);
            var s = sim.State;
            s.FirstOfferDone = true;
            for (int i = 0; i < carts.Length; i++) s.Carts.Add(new Cart { Id = FirstCart + i, Parked = true, ParkPos = new GridPos(carts[i].x, carts[i].y) });
            foreach (var (x, y) in workers)
                s.Workers.Add(new Worker { Id = s.NextWorkerId++, Name = "t", Craft = 50, Stamina = 50, X = x, Y = y, PrevX = x, PrevY = y });
            return sim;
        }

        /// <summary>두 방 사이 한 칸 폭 통로 (x 17~19, y 4).</summary>
        static bool Corridor(int x, int y) => x < 17 || x > 19 || y == 4;

        static Cart C(Simulation sim, int k) => sim.State.Cart(FirstCart + k);

        static void Order(Simulation sim, int k, int x, int y) => sim.Enqueue(new MoveCartOrder(FirstCart + k, new GridPos(x, y)));

        /// <summary>지시가 다 끝날 때까지 돌리며 매 스텝 겹침이 없는지 본다.</summary>
        void RunOrders(Simulation sim, double seconds)
        {
            var s = sim.State;
            int n = 0, max = (int)(seconds / _data.Config.SimStep);
            for (; n < max; n++)
            {
                sim.Step(_data.Config.SimStep);
                SimTestKit.AssertNoCartOverlap(sim);
                if (n > 2 && s.CartOrders.Count == 0 && s.Workers.All(w => w.Task == null && w.Clear == null)) return;
            }
            Assert.Fail($"{seconds}초 안에 끝나지 않았다 (교착)\n" + SimTestKit.Dump(sim));
        }

        static void AssertAt(Simulation sim, int k, int x, int y)
        {
            var p = Logistics.CartPos(sim.Context, C(sim, k));
            Assert.IsTrue(p.HasValue, $"대차 {k}를 아직 끌고 있다");
            Assert.AreEqual(new GridPos(x, y), p.Value, $"대차 {k}의 자리");
        }

        [Test]
        public void Cross_TwoCartsMeetInNarrowCorridor_BothArrive()
        {
            var sim = Arena(Corridor, new[] { (15, 4), (21, 4) }, new[] { (16, 4), (20, 4) });
            Order(sim, 0, 21, 6);
            Order(sim, 1, 15, 6);
            RunOrders(sim, 60);
            AssertAt(sim, 0, 21, 6);
            AssertAt(sim, 1, 15, 6);
        }

        [Test]
        public void Cross_FourCarts_AllArrive()
        {
            var sim = Arena(Corridor, new[] { (15, 4), (21, 4), (15, 2), (21, 2) }, new[] { (16, 4), (20, 4), (16, 2), (20, 2) });
            Order(sim, 0, 21, 6);
            Order(sim, 1, 15, 6);
            Order(sim, 2, 21, 7);
            Order(sim, 3, 15, 7);
            RunOrders(sim, 120);
            AssertAt(sim, 0, 21, 6);
            AssertAt(sim, 1, 15, 6);
            AssertAt(sim, 2, 21, 7);
            AssertAt(sim, 3, 15, 7);
        }

        [Test]
        public void ParkedCartBlocksOnlyWay_WhileTowing_ClearedPassedAndPutBack()
        {
            var sim = Arena(Corridor, new[] { (15, 4), (18, 4) }, new[] { (16, 5) });
            Order(sim, 0, 21, 6);
            bool moved = false;
            for (int i = 0; i < 2; i++) sim.Step(_data.Config.SimStep);
            var s = sim.State;
            int n = 0;
            while ((s.CartOrders.Count > 0 || s.Workers[0].Task != null) && n++ < 2000)
            {
                sim.Step(_data.Config.SimStep);
                SimTestKit.AssertNoCartOverlap(sim);
                var p = Logistics.CartPos(sim.Context, C(sim, 1));
                moved |= !p.HasValue;
            }
            Assert.IsTrue(moved, "막는 대차를 치웠다");
            AssertAt(sim, 0, 21, 6);
            AssertAt(sim, 1, 18, 4); // 원위치
            Assert.AreEqual(0, s.CartOrders.Count);
        }

        [Test]
        public void ParkedCartBlocksOnlyWay_WhileWalking_ClearedPassedAndPutBack()
        {
            var sim = Arena(Corridor, new[] { (21, 3), (18, 4) }, new[] { (16, 5) });
            Order(sim, 0, 20, 7);
            RunOrders(sim, 100);
            AssertAt(sim, 0, 20, 7);
            AssertAt(sim, 1, 18, 4);
        }

        [Test]
        public void ParkedCartBlocks_AndAnotherCartComesTheOtherWay_AllArrive()
        {
            var sim = Arena(Corridor, new[] { (15, 4), (18, 4), (21, 7) }, new[] { (16, 5), (20, 5) });
            Order(sim, 0, 21, 6);
            Order(sim, 2, 15, 7);
            RunOrders(sim, 150);
            AssertAt(sim, 0, 21, 6);
            AssertAt(sim, 1, 18, 4);
            AssertAt(sim, 2, 15, 7);
        }

        [Test]
        public void NoFreeTileToClear_WaitsWithoutOverlap_ThenGoesWhenOpened()
        {
            // 한 줄 통로뿐: 막는 대차를 치울 빈 칸이 없다
            var sim = Arena((x, y) => x >= 16 && y == 4, new[] { (20, 4), (18, 4) }, new[] { (16, 4) });
            Order(sim, 0, 21, 4);
            for (int i = 0; i < 30 / _data.Config.SimStep; i++)
            {
                sim.Step(_data.Config.SimStep);
                SimTestKit.AssertNoCartOverlap(sim);
            }
            AssertAt(sim, 1, 18, 4);
            AssertAt(sim, 0, 20, 4);
            Assert.AreEqual(1, sim.State.CartOrders.Count, "지시는 남아 있다");
            sim.State.Carts.Remove(C(sim, 1)); // 막던 대차가 사라지면 이어서 한다
            RunOrders(sim, 60);
            AssertAt(sim, 0, 21, 4);
        }

        [Test]
        public void NoFreeTileToClear_WhileTowing_StaysPut_NoOverlap()
        {
            var sim = Arena((x, y) => x >= 15 && y == 4, new[] { (15, 4), (19, 4) }, new[] { (16, 4) });
            Order(sim, 0, 18, 4);
            RunOrders(sim, 60); // 통로 안 18까지는 갈 수 있다 (막는 대차 앞)
            AssertAt(sim, 0, 18, 4);
            AssertAt(sim, 1, 19, 4);
        }

        [Test]
        public void PullOutOfDeadEnd_ThenPushIntoOther_SwitchesGripAtPocket()
        {
            // 양 끝이 막힌 한 줄(x 16~20, y 4) 가운데에 옆 칸(18, 5) 하나: 당겨 나오다가 옆 칸에서 돌려 잡고 밀어 넣는다
            var sim = Arena((x, y) => (x >= 16 && x <= 20 && y == 4) || (x == 18 && y == 5), new[] { (16, 4) }, new[] { (17, 4) });
            var w = sim.State.Workers[0];
            Order(sim, 0, 20, 4);
            var grips = new List<int>();
            int n = 0;
            for (; n < 60 / _data.Config.SimStep; n++)
            {
                sim.Step(_data.Config.SimStep);
                SimTestKit.AssertNoCartOverlap(sim);
                if (w.TowCart >= 0 && w.Grip != 0 && (grips.Count == 0 || grips[grips.Count - 1] != w.Grip)) grips.Add(w.Grip);
                if (n > 2 && sim.State.CartOrders.Count == 0 && w.Task == null) break;
            }
            AssertAt(sim, 0, 20, 4);
            CollectionAssert.AreEqual(new[] { 1, 2 }, grips, "당기기 → 밀기");
        }

        // ---- 지시 규칙 (실제 공장) ----

        /// <summary>시작 배치에서 바닥에 세워 둔 빈 대차.</summary>
        static Cart ParkedCart(Simulation sim) => sim.State.Carts.First(c => c.Parked);

        static GridPos FreeTile(Simulation sim, Cart c)
        {
            for (int y = 8; y >= 0; y--)
                for (int x = 13; x >= 0; x--)
                {
                    var p = new GridPos(x, y);
                    if (sim.Spots.At(p) == null && Logistics.CartTargetIssue(sim.State, sim.Context, c, p) == null) return p;
                }
            throw new Exception("빈 칸 없음");
        }

        [Test]
        public void Order_IdleWorkerMovesCart()
        {
            var sim = SimTestKit.NewSim(_data);
            sim.State.FirstOfferDone = true;
            SimTestKit.PlaceWorker(sim, "st_pack").State = WorkerState.Idle;
            sim.Step(_data.Config.SimStep);
            var c = ParkedCart(sim);
            var to = FreeTile(sim, c);
            sim.Enqueue(new MoveCartOrder(c.Id, to));
            sim.ApplyCommands();
            Assert.AreEqual(1, sim.State.CartOrders.Count);
            RunOrders(sim, 60);
            Assert.AreEqual(to, c.ParkPos);
        }

        [Test]
        public void EmptyCarts_StayWhereTheyAre_WithoutOrders()
        {
            var sim = new Simulation(_data, SimTestKit.NewGame(_data, 1)) { AllowDebug = true };
            sim.State.FirstOfferDone = true;
            var parked = sim.State.Carts.Where(c => c.Parked).ToDictionary(c => c.Id, c => c.ParkPos);
            Assert.Greater(parked.Count, 0);
            for (int i = 0; i < 400; i++) sim.Step(_data.Config.SimStep);
            foreach (var kv in parked)
            {
                var c = sim.State.Cart(kv.Key);
                Assert.IsTrue(c.Parked && c.ParkPos.Equals(kv.Value), "흩어진 빈 대차는 저절로 정리하지 않는다");
            }
        }

        [Test]
        public void Order_RejectedTiles_Ignored()
        {
            var sim = SimTestKit.NewSim(_data);
            var s = sim.State;
            sim.Enqueue(new DebugAddMaterialCommand("bed", 6, 10));
            sim.Step(_data.Config.SimStep);
            var c = ParkedCart(sim);
            string Issue(GridPos p) => Logistics.CartTargetIssue(s, sim.Context, c, p);
            Assert.AreEqual(CartIssue.Blocked, Issue(sim.Factory.Stations[2].Pos), "작업대");
            Assert.AreEqual(CartIssue.Blocked, Issue(new GridPos(-1, 0)), "공장 밖");
            Assert.AreEqual(CartIssue.Object, Issue(sim.Spots.Get(s.Pallets[0].SpotId).Pos), "자재 파렛트");
            Assert.AreEqual(CartIssue.Cart, Issue(sim.Spots.Get("st_cut.in").Pos), "다른 대차");
            Assert.AreEqual(CartIssue.WorkTile, Issue(sim.Factory.Stations[2].OperatorSpots[0]), "작업 자리");
            foreach (var p in new[] { sim.Factory.Stations[2].Pos, new GridPos(-1, 0), sim.Spots.Get("st_cut.in").Pos, sim.Factory.Stations[2].OperatorSpots[0] })
            {
                sim.Enqueue(new MoveCartOrder(c.Id, p));
                sim.ApplyCommands();
                Assert.AreEqual(0, s.CartOrders.Count, p.ToString());
            }
        }

        [Test]
        public void Order_TileThatClosesThePath_Rejected()
        {
            // 출고 작업 자리 (0,8)로 가는 길 (0,7)·(1,8) 중 (1,8)을 벽으로 막는다: (0,7)은 상차 칸이라 거부, 벽 옆 나머지 길도 거부돼야 한다
            var f = _data.Factory("tier1");
            f.Outbound.WorkSpots = f.Outbound.WorkSpots.Append(new GridPos(13, 8)).ToArray();
            f.Walls = new[] { new GridPos(12, 8) }; // (13,8)로는 (13,7)로만 갈 수 있다
            var sim = SimTestKit.NewSim(_data);
            sim.Step(_data.Config.SimStep);
            Assert.AreEqual(CartIssue.Path, Logistics.CartTargetIssue(sim.State, sim.Context, ParkedCart(sim), new GridPos(13, 7)));
        }

        [Test]
        public void Order_LoadedInputCart_WaitsUntilWorkIsDone()
        {
            var sim = SimTestKit.NewSim(_data);
            var s = sim.State;
            s.FirstOfferDone = true;
            SimTestKit.PlaceWorker(sim, "st_edge");
            SimTestKit.PlaceWorker(sim, "st_pack", assignment: "").State = WorkerState.Idle;
            SimTestKit.PutOnInput(sim, "st_edge", 2, "bed");
            var c = s.CartAt("st_edge.in");
            sim.Step(_data.Config.SimStep);
            var to = FreeTile(sim, c);
            sim.Enqueue(new MoveCartOrder(c.Id, to));
            bool done = false;
            for (int i = 0; i < 4000 && !done; i++)
            {
                sim.Step(_data.Config.SimStep);
                SimTestKit.AssertNoCartOverlap(sim);
                if (c.Items.Count > 0) Assert.AreEqual("st_edge.in", c.SpotId, "쓰는 중인 대차를 빼앗지 않는다");
                done = c.Parked && c.ParkPos.Equals(to);
            }
            Assert.IsTrue(done, "일이 끝난 뒤 옮겼다\n" + SimTestKit.Dump(sim));
        }

        [Test]
        public void Order_CancelAndReplace()
        {
            var sim = SimTestKit.NewSim(_data);
            var s = sim.State;
            sim.Step(_data.Config.SimStep);
            var c = ParkedCart(sim);
            var to = FreeTile(sim, c);
            sim.Enqueue(new MoveCartOrder(c.Id, to));
            sim.ApplyCommands();
            var second = new GridPos(to.X - 1, to.Y);
            Assert.IsNull(Logistics.CartTargetIssue(s, sim.Context, c, second));
            sim.Enqueue(new MoveCartOrder(c.Id, second));
            sim.ApplyCommands();
            Assert.AreEqual(1, s.CartOrders.Count);
            Assert.AreEqual(second, s.CartOrders[0].Target);
            sim.Enqueue(new CancelCartOrder(c.Id));
            sim.ApplyCommands();
            Assert.AreEqual(0, s.CartOrders.Count);
        }

        [Test]
        public void Order_CancelWhileWalkingToCart_WorkerStops()
        {
            var sim = SimTestKit.NewSim(_data);
            var s = sim.State;
            s.FirstOfferDone = true;
            var w = SimTestKit.PlaceWorker(sim, "st_asm");
            w.State = WorkerState.Idle;
            sim.Step(_data.Config.SimStep);
            var c = ParkedCart(sim);
            var at = c.ParkPos;
            sim.Enqueue(new MoveCartOrder(c.Id, FreeTile(sim, c)));
            Assert.GreaterOrEqual(SimTestKit.RunUntil(sim, () => w.Task != null && w.Task.Kind == HaulKind.MoveCart, 200), 0);
            sim.Enqueue(new CancelCartOrder(c.Id));
            SimTestKit.Run(sim, 400);
            Assert.AreEqual(at, c.ParkPos);
            Assert.IsNull(w.Task);
            Assert.AreEqual(-1, c.ReservedBy);
        }

        [Test]
        public void Order_SurvivesSaveLoad_AndSameResult()
        {
            Simulation Make()
            {
                var sim = new Simulation(_data, SimTestKit.NewGame(_data, 3)) { AllowDebug = true };
                sim.Step(_data.Config.SimStep);
                var c = ParkedCart(sim);
                sim.Enqueue(new MoveCartOrder(c.Id, FreeTile(sim, c)));
                sim.ApplyCommands();
                return sim;
            }
            var a = Make();
            var b = new Simulation(_data, SaveCodec.Deserialize(SaveCodec.Serialize(a.State), out _).State) { AllowDebug = true };
            Assert.AreEqual(1, b.State.CartOrders.Count);
            Assert.AreEqual(a.State.CartOrders[0].Target, b.State.CartOrders[0].Target);
            SimTestKit.Run(a, 800);
            SimTestKit.Run(b, 800);
            Assert.AreEqual(0, a.State.CartOrders.Count);
            Assert.AreEqual(SaveCodec.Fingerprint(a.State), SaveCodec.Fingerprint(b.State));
        }

        [Test]
        public void ClearJob_SurvivesSaveLoad()
        {
            var sim = Arena(Corridor, new[] { (15, 4), (18, 4) }, new[] { (16, 5) });
            Order(sim, 0, 21, 6);
            Assert.Greater(SimTestKit.RunUntil(sim, () => sim.State.Workers[0].Clear?.Phase == ClearPhase.HaulAway, 400), 0);
            var b = new Simulation(_data, SaveCodec.Deserialize(SaveCodec.Serialize(sim.State), out _).State);
            SimTestKit.Run(sim, 600);
            SimTestKit.Run(b, 600);
            Assert.AreEqual(SaveCodec.Fingerprint(sim.State), SaveCodec.Fingerprint(b.State));
            AssertAt(b, 1, 18, 4);
        }

        // ---- 실제 흐름 ----

        [TestCase(1ul, 2), TestCase(2ul, 3), TestCase(3ul, 4)]
        public void BedFlow_WithPlayerOrders_NeverOverlaps(ulong seed, int crew)
        {
            var sim = new Simulation(_data, SimTestKit.NewGame(_data, seed)) { AllowDebug = true };
            var s = sim.State;
            s.FirstOfferDone = true;
            while (s.Workers.Count > crew) s.Workers.RemoveAt(s.Workers.Count - 1);
            sim.Enqueue(new DebugAddMaterialCommand("bed", 6, 60));
            var rng = new Rng(Rng.CreateState(seed));
            for (int i = 0; i < 12000; i++)
            {
                if (i % 400 == 200)
                {
                    // 아무 대차나 아무 칸으로 (거부되면 무시)
                    var c = s.Carts[rng.Range(0, s.Carts.Count - 1)];
                    sim.Enqueue(new MoveCartOrder(c.Id, new GridPos(rng.Range(0, 13), rng.Range(0, 8))));
                }
                sim.Step(_data.Config.SimStep);
                SimTestKit.AssertNoCartOverlap(sim);
            }
            int last = _data.Product("bed").Route.Length;
            Assert.IsTrue(s.Items.Count(x => x.StepIndex >= last) >= crew, "대차를 이리저리 옮겨도 생산이 이어진다\n" + SimTestKit.Dump(sim));
        }

        [Test]
        public void SoloWorker_LiftsPairItemAlone_Slowly()
        {
            var sim = SimTestKit.NewSim(_data);
            var s = sim.State;
            s.FirstOfferDone = true;
            SimTestKit.PlaceWorker(sim, "st_asm");
            var it = SimTestKit.PutOnInput(sim, "st_asm", 1, "bed")[0];
            int last = _data.Product("bed").Route.Length;
            bool lift = false;
            Assert.Greater(SimTestKit.RunUntil(sim, () => { lift |= s.Workers[0].Task?.Kind == HaulKind.Lift; return it.StepIndex >= last && it.State != ItemState.InProcess; }, 6000), 0, SimTestKit.Dump(sim));
            Assert.IsFalse(lift, "짝이 될 직원이 아예 없으면 2인 들기를 하지 않는다");
        }

        [Test]
        public void BedTruckLoad_TwoWorkersOneBedAtATime()
        {
            var sim = SimTestKit.NewSim(_data);
            var s = sim.State;
            s.FirstOfferDone = true;
            SimTestKit.PlaceWorker(sim, "st_asm").State = WorkerState.Idle;
            SimTestKit.PlaceWorker(sim, "st_pack").State = WorkerState.Idle;
            SofaSoGood.Unity.Bootstrap.DebugScenarios.TruckLoadPair(sim);
            var order = s.Orders.Last();
            int seen = 0;
            for (int i = 0; i < 2000 && order.State != OrderState.Done; i++)
            {
                sim.Step(_data.Config.SimStep);
                var carried = s.Items.Where(x => x.State == ItemState.Carried).ToList();
                Assert.LessOrEqual(carried.Count, 1, "한 번에 1개");
                if (carried.Count == 1)
                {
                    seen++;
                    Assert.AreEqual(2, s.Workers.Count(w => w.Task != null && w.Task.Kind == HaulKind.Lift && w.Task.ItemId == carried[0].Id), "둘이 든다");
                }
            }
            Assert.Greater(seen, 0);
            Assert.AreEqual(OrderState.Done, order.State, SimTestKit.Dump(sim));
        }
    }
}
