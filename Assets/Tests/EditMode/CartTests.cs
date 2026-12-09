using System.Collections.Generic;
using NUnit.Framework;
using SofaSoGood.Core.Data;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Sim;
using SofaSoGood.Core.Systems;

namespace SofaSoGood.Tests
{
    /// <summary>대차 한 품목 적재·닫기, 스테이션 막힘, 투입 우선순위, 파렛트 (M1.5R.2).</summary>
    public class CartTests
    {
        DataSet _data;

        [SetUp]
        public void SetUp() => _data = TestData.Load();

        static List<int> ProcessedOrder(Simulation sim, string stationId, int count, int maxSteps = 40000)
        {
            var order = new List<int>();
            var events = new List<SimEvent>();
            for (int i = 0; i < maxSteps && order.Count < count; i++)
            {
                SimTestKit.Run(sim, 1);
                events.Clear();
                sim.DrainEvents(events);
                foreach (var e in events)
                    if (e is ItemProcessed p && p.StationId == stationId) order.Add(p.ItemId);
            }
            return order;
        }

        [Test]
        public void Output_GoesOntoOutputCart_WithProduct()
        {
            var sim = SimTestKit.NewSim(_data);
            SimTestKit.PlaceWorker(sim, "st_cut");
            var items = SimTestKit.PutOnInput(sim, "st_cut", 2);
            ProcessedOrder(sim, "st_cut", 2);
            var cart = sim.State.CartAt("st_cut.out");
            Assert.AreEqual(2, cart.Items.Count);
            Assert.AreEqual("nightstand", cart.ProductId);
            Assert.IsFalse(cart.Closed);
            Assert.AreEqual(ItemState.OnCart, items[0].State);
            Assert.AreEqual(2.0 / 12, ProductionOps.Load(sim.State, _data, cart), 1e-9);
            Assert.IsTrue(sim.State.CartAt("st_cut.in").IsEmpty);
            Assert.IsNull(sim.State.CartAt("st_cut.in").ProductId, "비면 품목 초기화");
        }

        [Test]
        public void DifferentProduct_ClosesCart_AndBlocks()
        {
            var sim = SimTestKit.NewSim(_data);
            SimTestKit.PlaceWorker(sim, "st_cut");
            SimTestKit.PutOnInput(sim, "st_cut", 1, "nightstand", pickupDay: 10);
            var other = SimTestKit.PutOnInput(sim, "st_cut", 1, "bookshelf", pickupDay: 11)[0];
            SimTestKit.Run(sim, 2000);
            var cart = sim.State.CartAt("st_cut.out");
            var st = sim.State.Station("st_cut");
            Assert.AreEqual(1, cart.Items.Count);
            Assert.IsTrue(cart.Closed, "다른 품목이 나오면 닫힌다");
            Assert.AreEqual(other.Id, st.Current);
            Assert.AreEqual(1.0, st.Progress, 1e-9);
            Assert.AreEqual(StationBlock.OutputClosed, st.Blocked);

            // 빈 대차로 바꿔 주면 거기 싣는다
            cart.SpotId = "outbound.0";
            var empty = new Cart { Id = SimTestKit.NextCartId(sim.State), SpotId = "st_cut.out" };
            sim.State.Carts.Add(empty);
            SimTestKit.Run(sim, 1);
            Assert.AreEqual(1, empty.Items.Count);
            Assert.AreEqual("bookshelf", empty.ProductId);
            Assert.IsNull(st.Blocked);
        }

        [Test]
        public void FullCart_Closes_AndBlocksWithOutputFull()
        {
            var sim = SimTestKit.NewSim(_data);
            SimTestKit.PlaceWorker(sim, "st_cut", craft: 100);
            int cap = _data.Product("nightstand").CartCapFor("cut");
            SimTestKit.PutOnInput(sim, "st_cut", cap + 1);
            ProcessedOrder(sim, "st_cut", cap);
            SimTestKit.Run(sim, 400);
            var cart = sim.State.CartAt("st_cut.out");
            Assert.AreEqual(cap, cart.Items.Count);
            Assert.IsTrue(cart.Closed);
            Assert.AreEqual(StationBlock.OutputFull, sim.State.Station("st_cut").Blocked);
        }

        [Test]
        public void NoOutputCart_Blocks()
        {
            var sim = SimTestKit.NewSim(_data);
            sim.State.Carts.Remove(sim.State.CartAt("st_cut.out"));
            SimTestKit.PlaceWorker(sim, "st_cut");
            SimTestKit.PutOnInput(sim, "st_cut", 1);
            SimTestKit.Run(sim, 200);
            Assert.AreEqual(StationBlock.NoOutputCart, sim.State.Station("st_cut").Blocked);
            Assert.AreEqual(1.0, sim.State.Station("st_cut").Progress, 1e-9);
        }

        [Test]
        public void Assembly_UsesDropSpots_ThenBlocksWhenFull()
        {
            var sim = SimTestKit.NewSim(_data);
            sim.State.Multitask = false; // 내려놓는 자리가 차면 조립 작업자가 포장을 도우러 가므로 겸업을 끈다
            SimTestKit.PlaceWorker(sim, "st_asm", craft: 100);
            int drops = sim.State.DropSlots.Count;
            SimTestKit.PutOnInput(sim, "st_asm", drops + 1);
            ProcessedOrder(sim, "st_asm", drops);
            SimTestKit.Run(sim, 200);
            var st = sim.State.Station("st_asm");
            string diag = $"cur={st.Current} prog={st.Progress} blocked={st.Blocked} in={sim.State.CartAt("st_asm.in").Items.Count} w={sim.State.Workers[0].State}@{sim.State.Workers[0].TargetStation}";
            foreach (var slot in sim.State.DropSlots) Assert.GreaterOrEqual(slot.ItemId, 0, diag);
            Assert.AreEqual(StationBlock.DropFull, sim.State.Station("st_asm").Blocked);
        }

        [Test]
        public void Pack_TakesFromDropSpots_EarliestPickupFirst()
        {
            var sim = SimTestKit.NewSim(_data);
            SimTestKit.PlaceWorker(sim, "st_pack");
            var late = SimTestKit.PutOnInput(sim, "st_pack", 1, pickupDay: 20)[0];
            var early = SimTestKit.PutOnInput(sim, "st_pack", 1, pickupDay: 12)[0];
            var order = ProcessedOrder(sim, "st_pack", 2);
            CollectionAssert.AreEqual(new[] { early.Id, late.Id }, order);
            Assert.AreEqual(2, sim.State.CartAt("st_pack.out").Items.Count);
        }

        [Test]
        public void InputCart_EarliestPickupFirst_ThenId()
        {
            var sim = SimTestKit.NewSim(_data);
            SimTestKit.PlaceWorker(sim, "st_cut");
            var a = SimTestKit.PutOnInput(sim, "st_cut", 2, pickupDay: 20);
            var b = SimTestKit.PutOnInput(sim, "st_cut", 1, pickupDay: 12);
            var c = SimTestKit.PutOnInput(sim, "st_cut", 1, pickupDay: 15);
            var order = ProcessedOrder(sim, "st_cut", 4);
            CollectionAssert.AreEqual(new[] { b[0].Id, c[0].Id, a[0].Id, a[1].Id }, order);
        }

        [Test]
        public void NoWorker_DoesNotTakeFromInput()
        {
            var sim = SimTestKit.NewSim(_data);
            SimTestKit.PutOnInput(sim, "st_cut", 3);
            SimTestKit.Run(sim, 200);
            Assert.AreEqual(-1, sim.State.Station("st_cut").Current);
            Assert.AreEqual(3, sim.State.CartAt("st_cut.in").Items.Count);
        }

        [Test]
        public void DebugMaterial_MakesPallets_UpToPalletSpots()
        {
            var sim = SimTestKit.NewSim(_data);
            int cap = _data.Product("bed_headboard").PalletCap;
            int spots = sim.Spots.Pallets.Count;
            sim.Enqueue(new DebugAddMaterialCommand("bed_headboard", cap * spots + 3, 10));
            SimTestKit.Run(sim, 1);
            Assert.AreEqual(spots, sim.State.Pallets.Count);
            foreach (var p in sim.State.Pallets) Assert.AreEqual(cap, p.Items.Count);
            Assert.AreEqual(cap * spots, sim.State.Items.Count, "자리가 모자라면 남는 수량은 버린다");
            Assert.AreEqual(ItemState.OnPallet, sim.State.Items[0].State);
        }

        [Test]
        public void DebugMaterial_IgnoredWithoutDebug()
        {
            var sim = SimTestKit.NewSim(_data);
            sim.AllowDebug = false;
            sim.Enqueue(new DebugAddMaterialCommand("nightstand", 3, 10));
            SimTestKit.Run(sim, 1);
            Assert.AreEqual(0, sim.State.Items.Count);
        }
    }
}
