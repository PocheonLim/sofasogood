using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using SofaSoGood.Core.Data;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Sim;
using SofaSoGood.Core.Systems;

namespace SofaSoGood.Tests
{
    /// <summary>주문 우선순위·묶기 (SPEC 7.4, 침대 공장 5차 피드백).</summary>
    public class OrderPriorityTests
    {
        DataSet _data;

        [SetUp]
        public void SetUp() => _data = TestData.Load();

        static Order Add(Simulation sim, string product, int qty, int pickup, bool material = true)
        {
            var s = sim.State;
            var o = new Order { Id = s.NextOrderId++, ClientId = "client_a", ProductId = product, Qty = qty, UnitFee = 100, PickupDay = pickup, State = OrderState.Active };
            s.Orders.Add(o);
            if (material) ProductionOps.AddMaterial(s, sim.Data, sim.Spots, o.Id, product, qty, pickup);
            OrderPriority.Refresh(s);
            return o;
        }

        static void Do(Simulation sim, ICommand c)
        {
            sim.Enqueue(c);
            sim.ApplyCommands();
        }

        static string Queue(GameState s) => string.Join("|", s.OrderQueue.Select(g => string.Join(",", g)));

        /// <summary>4개·8개 주문을 4명이 만든다. order로 순위를 정하고, 주문별로 전부 출고에 쌓인 시각(초)을 돌려준다.</summary>
        double[] Run(string mode)
        {
            var sim = SimTestKit.NewSim(_data);
            var s = sim.State;
            s.FirstOfferDone = true;
            foreach (var a in new[] { "st_cut", "st_edge", "st_asm", "st_pack" }) LogisticsSoakTests.AddWorker(sim, _data, a);
            var eight = Add(sim, "bed", 8, 30);
            var four = Add(sim, "bed", 4, 30);
            if (mode == "four") Do(sim, new MoveOrderCommand(four.Id, -1));
            if (mode == "group") Do(sim, new GroupOrdersCommand(eight.Id, four.Id));
            var done = new double[2];
            Assert.Greater(SimTestKit.RunUntil(sim, () =>
            {
                for (int k = 0; k < 2; k++)
                {
                    var o = k == 0 ? four : eight;
                    if (done[k] == 0 && o.Delivered + s.Items.Count(i => i.OrderId == o.Id && i.State != ItemState.Loaded && OnOutbound(sim, i)) >= o.Qty) done[k] = s.TotalDays * _data.Config.SecondsPerDay;
                }
                return done[0] > 0 && done[1] > 0;
            }, 60000), 0, SimTestKit.Dump(sim));
            return done;
        }

        static bool OnOutbound(Simulation sim, Item i)
        {
            foreach (var sp in sim.Spots.Outbound)
            {
                var f = sim.State.FloorAt(sp.Id);
                if (f != null && f.Items.Contains(i.Id)) return true;
                var c = sim.State.CartAt(sp.Id);
                if (c != null && c.HaulerId < 0 && c.Items.Contains(i.Id)) return true;
            }
            return false;
        }

        [Test]
        public void FourFirst_EightFirst_Grouped()
        {
            var four = Run("four");
            var eight = Run("eight");
            var group = Run("group");
            string log = $"4개 먼저 {four[0]:F0}/{four[1]:F0}, 8개 먼저 {eight[0]:F0}/{eight[1]:F0}, 묶음 {group[0]:F0}/{group[1]:F0} (4개/8개 완료 초)";
            TestContext.WriteLine(log);
            Assert.Less(four[0], four[1], log);
            Assert.Less(eight[1], eight[0], log);
            // 묶으면 12개 주문 하나처럼 8·4 묶음으로 옮긴다: 4개 주문만 먼저 끝나지는 않지만 전체가 끝나는 시각은 따로 할 때와 비슷하다
            Assert.LessOrEqual(group.Max(), System.Math.Min(four.Max(), eight.Max()) * 1.05, log);
        }

        [Test]
        public void Default_SortedByPickupDay()
        {
            var sim = SimTestKit.NewSim(_data);
            Add(sim, "bed", 2, 20, false);
            Add(sim, "bed", 2, 10, false);
            Add(sim, "nightstand", 2, 15, false);
            Assert.AreEqual("2|3|1", Queue(sim.State));
        }

        [Test]
        public void Move_Group_Ungroup_Auto()
        {
            var sim = SimTestKit.NewSim(_data);
            var s = sim.State;
            Add(sim, "bed", 2, 10, false);
            Add(sim, "nightstand", 2, 11, false);
            Add(sim, "bed", 2, 12, false);
            Do(sim, new MoveOrderCommand(3, -1));
            Assert.AreEqual("1|3|2", Queue(s));
            Do(sim, new GroupOrdersCommand(1, 2));
            Assert.AreEqual("1|3|2", Queue(s), "다른 품목은 묶을 수 없다");
            Do(sim, new GroupOrdersCommand(1, 3));
            Assert.AreEqual("1,3|2", Queue(s));
            Assert.AreEqual(OrderPriority.Rank(s, 1), OrderPriority.Rank(s, 3), "묶은 주문은 같은 순위");
            Do(sim, new MoveOrderCommand(1, 1));
            Assert.AreEqual("2|1,3", Queue(s), "묶음은 같이 움직인다");
            Do(sim, new UngroupOrderCommand(3));
            Assert.AreEqual(3, s.OrderQueue.Count);
            Do(sim, new AutoSortOrdersCommand());
            Assert.AreEqual("1|2|3", Queue(s));
        }

        /// <summary>같은 품목이면 다른 주문 물건이 한 대차에 섞일 수 있고, 높은 순위 주문의 물건부터 꺼낸다.</summary>
        [Test]
        public void MixedCart_HigherRankFirst()
        {
            var sim = SimTestKit.NewSim(_data);
            var s = sim.State;
            SimTestKit.PlaceWorker(sim, "st_edge");
            var a = Add(sim, "bed", 2, 10, false);
            var b = Add(sim, "bed", 2, 20, false);
            var items = SimTestKit.PutOnInput(sim, "st_edge", 4, "bed");
            for (int i = 0; i < 4; i++) items[i].OrderId = i < 2 ? a.Id : b.Id;
            Do(sim, new MoveOrderCommand(b.Id, -1));
            Assert.Greater(SimTestKit.RunUntil(sim, () => s.Station("st_edge").Current >= 0, 200), 0);
            Assert.AreEqual(b.Id, s.Item(s.Station("st_edge").Current).OrderId);
        }

        /// <summary>포장품은 픽업 트럭에 가장 가까운 완성품 칸(앞칸)에 더미로 내린다 (M2R2).</summary>
        [Test]
        public void PackedCart_UnstackedOnCellNearestTruck()
        {
            var sim = SimTestKit.NewSim(_data);
            SimTestKit.PlaceWorker(sim, "st_pack");
            var cart = SimTestKit.PutCart(sim, "st_pack.out", 3, null, "bed", true);
            Assert.Greater(SimTestKit.RunUntil(sim, () => sim.State.FloorStacks.Sum(f => f.Items.Count) == 3, 1000), 0, SimTestKit.Dump(sim));
            var d = sim.Factory.DockOut.WorkSpots[0];
            int Dist(Spot p) => System.Math.Abs(p.Pos.X - d.X) + System.Math.Abs(p.Pos.Y - d.Y);
            Assert.AreEqual(1, sim.State.FloorStacks.Count, "한 더미");
            Assert.AreEqual(sim.Spots.Outbound.Min(Dist), Dist(sim.Spots.Get(sim.State.FloorStacks[0].SpotId)));
        }
    }
}
