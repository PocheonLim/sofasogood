using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using SofaSoGood.Core.Data;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Sim;
using SofaSoGood.Core.Systems;

namespace SofaSoGood.Tests
{
    /// <summary>
    /// M2R2 "같은 모델은 한곳에 쌓는다": 물건은 실제로 쌓인 모양(모델별 더미·대차)과 어느 주문 몫인지(아이템 OrderId 장부)를 따로 다룬다.
    /// </summary>
    public class PileTests
    {
        DataSet _d;

        [SetUp]
        public void SetUp() => _d = TestData.LoadReal();

        static int Dist(Simulation sim, Spot p)
        {
            var d = sim.Factory.DockOut.WorkSpots[0];
            return System.Math.Abs(p.Pos.X - d.X) + System.Math.Abs(p.Pos.Y - d.Y);
        }

        static List<Spot> FrontFirst(Simulation sim) => sim.Spots.Outbound.OrderBy(p => Dist(sim, p)).ToList();

        static FloorStack PutPile(Simulation sim, Spot spot, string model, int n)
        {
            var s = sim.State;
            for (int i = 0; i < n; i++)
            {
                var it = new Item { Id = s.NextItemId++, OrderId = 0, ProductId = model, StepIndex = sim.Data.Product(model).Route.Length, PickupDay = Stock.NoDue };
                s.Items.Add(it);
                Logistics.PutOnFloor(s, spot, it);
            }
            return s.FloorAt(spot.Id);
        }

        /// <summary>1개 주문과 2개 주문: 완성품은 한 더미 3개로 쌓이고, 트럭은 주문 수량만큼만 더미에서 덜어 간다.</summary>
        [Test]
        public void OneAndTwo_OnePileOfThree_TrucksTakeOneAndTwo()
        {
            var sim = OwnKit.Quiet(_d, 1, true);
            var s = sim.State;
            s.Cash = 0; // 자재를 사지 않게
            OwnKit.Crew(sim, "st_asm", "st_pack");
            var one = OwnKit.Retail(sim, "bed_basic", 1, 1);
            var two = OwnKit.Retail(sim, "bed_basic", 2, 2, "shop_maru");
            SimTestKit.PutCart(sim, "st_pack.out", 3, null, "bed_basic", true);
            Assert.Greater(SimTestKit.RunUntil(sim, () => s.FloorStacks.Sum(f => f.Items.Count) == 3, 3000), 0, SimTestKit.Dump(sim));
            Assert.AreEqual(1, s.FloorStacks.Count, "한 더미 3개");
            Assert.AreEqual(FrontFirst(sim)[0].Id, s.FloorStacks[0].SpotId, "출구에 가까운 앞칸");
            OwnKit.Days(sim, 0.05);
            Assert.AreEqual(1, Stock.Gathered(s, one), "장부: 1개 주문 몫");
            Assert.AreEqual(2, Stock.Gathered(s, two), "장부: 2개 주문 몫");

            int left = -1;
            Assert.Greater(SimTestKit.RunUntil(sim, () =>
            {
                if (one.State == OrderState.Done && left < 0) left = s.FloorStacks.Sum(f => f.Items.Count) + s.Items.Count(i => i.State == ItemState.Carried);
                return one.State == OrderState.Done && two.State == OrderState.Done;
            }, 20 * 200), 0, SimTestKit.Dump(sim));
            Assert.AreEqual(1, one.Delivered);
            Assert.AreEqual(2, two.Delivered);
            Assert.AreEqual(2, left, "1개 주문 트럭은 더미에서 1개만 덜어 갔다");
        }

        /// <summary>자재 10개는 대차 8개 + 2개로 나눠 싣는다 (주문 6개·4개를 가리지 않는다).</summary>
        [TestCase(new[] { 6, 4 }, new[] { 2, 8 })]
        [TestCase(new[] { 4 }, new[] { 4 })]
        public void Material_SplitByTotal_NotByOrder(int[] orders, int[] expected)
        {
            var sim = OwnKit.Quiet(_d, 1, true);
            var s = sim.State;
            s.Cash = 100000;
            for (int i = 0; i < orders.Length; i++) OwnKit.Retail(sim, "bed_basic", orders[i], 5, i == 0 ? "shop_sunny" : "shop_maru");
            var most = new Dictionary<int, int>();
            int total = orders.Sum();
            Assert.Greater(SimTestKit.RunUntil(sim, () =>
            {
                foreach (var c in s.Carts)
                {
                    int raw = c.Items.Count(id => s.Item(id).StepIndex == 0);
                    if (raw > 0) most[c.Id] = System.Math.Max(most.TryGetValue(c.Id, out int m) ? m : 0, raw);
                }
                return s.Items.Count(it => it.StepIndex >= 1) >= total;
            }, 30 * 200), 0, SimTestKit.Dump(sim));
            CollectionAssert.AreEqual(expected, most.Values.OrderBy(v => v).ToArray(), "대차별 최대 자재 수");
        }

        /// <summary>같은 날 산 같은 모델 자재 트럭은 도크에서 한 대로 합쳐지고, 몫 장부대로 주문에 붙는다.</summary>
        [Test]
        public void MaterialTrucks_Merged_SharesFollowLedger()
        {
            var sim = OwnKit.Quiet(_d, 1, true);
            var s = sim.State;
            s.Cash = 100000;
            var a = OwnKit.Retail(sim, "bed_basic", 3, 4);
            var b = OwnKit.Retail(sim, "bed_basic", 2, 5, "shop_maru");
            Assert.Greater(SimTestKit.RunUntil(sim, () => s.Trucks.Any(t => t.Kind == TruckKind.Material && t.Docked), 3 * 200), 0);
            var docked = s.Trucks.Single(t => t.Kind == TruckKind.Material && t.Docked);
            Assert.AreEqual(5, docked.Remaining, "두 트럭이 한 대로");
            Assert.AreEqual(1, s.Trucks.Count(t => t.Kind == TruckKind.Material));
            Assert.Greater(SimTestKit.RunUntil(sim, () => !s.Trucks.Any(t => t.Kind == TruckKind.Material), 3 * 200), 0);
            Assert.AreEqual(3, s.Items.Count(i => i.OrderId == a.Id));
            Assert.AreEqual(2, s.Items.Count(i => i.OrderId == b.Id));
        }

        /// <summary>앞칸이 칸 한도로 차면 같은 모델은 다음 칸에 쌓는다.</summary>
        [Test]
        public void FrontCellFull_NextCell()
        {
            var sim = OwnKit.Quiet(_d, 1, true);
            var s = sim.State;
            s.Cash = 0;
            OwnKit.Crew(sim, "st_pack");
            var cells = FrontFirst(sim);
            int cap = _d.Product("bed_basic").FloorStackCap;
            Assert.AreEqual(8, cap, "칸 한도 = 대차 한도 8");
            PutPile(sim, cells[0], "bed_basic", cap - 1);
            SimTestKit.PutCart(sim, "st_pack.out", 3, null, "bed_basic", true);
            Assert.Greater(SimTestKit.RunUntil(sim, () => s.FloorStacks.Sum(f => f.Items.Count) == cap + 2, 3000), 0, SimTestKit.Dump(sim));
            Assert.AreEqual(cap, s.FloorAt(cells[0].Id).Items.Count, "앞칸을 먼저 채운다");
            Assert.AreEqual(2, s.FloorAt(cells[1].Id).Items.Count, "넘친 것은 다음 칸");
        }

        /// <summary>모델이 다르면 한 더미에 섞지 않는다.</summary>
        [Test]
        public void DifferentModels_NeverMix()
        {
            var sim = OwnKit.Quiet(_d, 1, true);
            var s = sim.State;
            s.Cash = 0;
            OwnKit.Crew(sim, "st_pack");
            var cells = FrontFirst(sim);
            var other = PutPile(sim, cells[0], "bed_storage", 2);
            SimTestKit.PutCart(sim, "st_pack.out", 3, null, "bed_basic", true);
            Assert.Greater(SimTestKit.RunUntil(sim, () => s.FloorStacks.Sum(f => f.Items.Count) == 5, 3000), 0, SimTestKit.Dump(sim));
            Assert.AreEqual(2, other.Items.Count);
            Assert.IsTrue(other.Items.All(id => s.Item(id).ProductId == "bed_storage"));
            var basic = s.FloorStacks.Single(f => f.ProductId == "bed_basic");
            Assert.AreEqual(3, basic.Items.Count);
            Assert.AreEqual(cells[1].Id, basic.SpotId, "남은 칸 중 앞칸");
        }
    }
}
