using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using SofaSoGood.Core.Data;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Sim;
using SofaSoGood.Core.Systems;

namespace SofaSoGood.Tests
{
    /// <summary>자재 구역: 파렛트, 자재 싣기, 가공으로 당겨 가기 (M1.5R.4).</summary>
    public class MaterialTests
    {
        DataSet _data;

        [SetUp]
        public void SetUp() => _data = TestData.Load();

        double Dt => _data.Config.SimStep;

        Simulation NewSim()
        {
            var sim = SimTestKit.NewSim(_data);
            sim.State.Multitask = false;
            return sim;
        }

        [Test]
        public void Material_SplitsIntoPalletsOfPalletCap()
        {
            var sim = NewSim();
            int cap = _data.Product("nightstand").PalletCap;
            sim.Enqueue(new DebugAddMaterialCommand("nightstand", cap + 5, 10, -7));
            SimTestKit.Run(sim, 1);
            CollectionAssert.AreEqual(new[] { cap, 5 }, sim.State.Pallets.Select(p => p.Items.Count).ToArray());
            CollectionAssert.AreEqual(new[] { "pallet.0", "pallet.1" }, sim.State.Pallets.Select(p => p.SpotId).ToArray());
            Assert.IsTrue(sim.State.Items.All(it => it.OrderId == -7 && it.State == ItemState.OnPallet && it.StepIndex == 0));
        }

        [Test]
        public void Material_Overflow_EmitsEvent()
        {
            var sim = NewSim();
            int cap = _data.Product("bed_headboard").PalletCap;
            int spots = sim.Spots.Pallets.Count;
            sim.Enqueue(new DebugAddMaterialCommand("bed_headboard", cap * spots + 4, 10));
            SimTestKit.Run(sim, 1);
            var events = new List<SimEvent>();
            sim.DrainEvents(events);
            var e = events.OfType<MaterialOverflow>().Single();
            Assert.AreEqual(4, e.Dropped);
        }

        [Test]
        public void Loading_TakesCartLoadSecondsPerUnit()
        {
            var sim = NewSim();
            var w = SimTestKit.PlaceWorker(sim, "st_cut");
            sim.Enqueue(new DebugAddMaterialCommand("nightstand", 20, 10));
            var cart = sim.State.CartAt("material.cart");
            int cap = _data.Product("nightstand").CartCapFor("raw");
            Assert.Greater(SimTestKit.RunUntil(sim, () => cart.Items.Count == 1, 600), 0);
            Assert.AreEqual(WorkerState.Handling, w.State);
            int steps = SimTestKit.RunUntil(sim, () => cart.Items.Count == cap, 600);
            Assert.AreEqual((cap - 1) * _data.Balance.Logistics.CartLoadSecondsPerUnit, steps * Dt, 2 * Dt);
        }

        [Test]
        public void Loading_StopsWhenCartFull_ThenCutPullsIt()
        {
            var sim = NewSim();
            SimTestKit.PlaceWorker(sim, "st_cut");
            sim.Enqueue(new DebugAddMaterialCommand("nightstand", 20, 10));
            var cart = sim.State.CartAt("material.cart");
            int cap = _data.Product("nightstand").CartCapFor("raw");
            Assert.Greater(SimTestKit.RunUntil(sim, () => cart.SpotId == "st_cut.in", 2000), 0, SimTestKit.Dump(sim));
            Assert.AreEqual(cap, cart.Items.Count + (sim.State.Station("st_cut").Current >= 0 ? 1 : 0));
            Assert.AreEqual(20 - cap, sim.State.Pallets.Sum(p => p.Items.Count));
        }

        [Test]
        public void Loading_EarliestPickupPallet_AcrossOrdersOfSameProduct()
        {
            var sim = NewSim();
            SimTestKit.PlaceWorker(sim, "st_cut");
            sim.Enqueue(new DebugAddMaterialCommand("nightstand", 4, 20, -1));
            sim.Enqueue(new DebugAddMaterialCommand("nightstand", 4, 11, -2));
            var cart = sim.State.CartAt("material.cart");
            Assert.Greater(SimTestKit.RunUntil(sim, () => cart.Items.Count == 4, 1000), 0);
            Assert.IsTrue(cart.Items.All(id => sim.State.Item(id).OrderId == -2), "픽업일이 빠른 주문 먼저");
        }

        [Test]
        public void MaterialCart_PartialPulled_WhenPalletsOfProductRunOut()
        {
            var sim = NewSim();
            SimTestKit.PlaceWorker(sim, "st_cut");
            sim.Enqueue(new DebugAddMaterialCommand("nightstand", 3, 10)); // 3/12 < pullMinLoad, 파렛트가 떨어지면 쉬는 중
            var cart = sim.State.CartAt("material.cart");
            Assert.Greater(SimTestKit.RunUntil(sim, () => cart.SpotId == "st_cut.in", 1500), 0, SimTestKit.Dump(sim));
            Assert.AreEqual(0, sim.State.Pallets.Count);
        }

        [Test]
        public void NoMaterialCart_CutWorkerBringsEmptyCart_ThenLoads()
        {
            var sim = NewSim();
            SimTestKit.PlaceWorker(sim, "st_cut");
            SimTestKit.RemoveCart(sim, "material.cart");
            sim.Enqueue(new DebugAddMaterialCommand("nightstand", 5, 10));
            SimTestKit.Run(sim, 1);
            Assert.AreEqual(5, sim.State.Pallets.Sum(p => p.Items.Count), "실을 대차가 없다");
            // 모든 완료 자리에 대차가 있으므로 빈 대차(가공 투입 대차)를 자재 적재 자리로 반납할 수 있다
            Assert.Greater(SimTestKit.RunUntil(sim, () => sim.State.CartAt("material.cart") != null, 600), 0, "가공 작업자가 빈 투입 대차를 자재 적재 자리로 가져다 놓는다");
            Assert.Greater(SimTestKit.RunUntil(sim, () => sim.State.Pallets.Count == 0, 1200), 0, SimTestKit.Dump(sim));
        }
    }
}
