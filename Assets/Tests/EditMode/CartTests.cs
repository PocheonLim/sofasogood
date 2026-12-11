using System.Collections.Generic;
using NUnit.Framework;
using SofaSoGood.Core.Data;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Sim;
using SofaSoGood.Core.Systems;

namespace SofaSoGood.Tests
{
    /// <summary>
    /// 대차 한 품목 적재·닫기, 스테이션 막힘, 투입 우선순위, 파렛트 (M1.5R.2).
    /// 생산만 보려고 겸업을 끈다 (겸업이 켜져 있으면 쉬는 직원이 완료 대차를 당겨 간다 — HaulTests).
    /// </summary>
    public class CartTests
    {
        DataSet _data;

        [SetUp]
        public void SetUp() => _data = TestData.Load();

        Simulation NewSim()
        {
            var sim = SimTestKit.NewSim(_data);
            sim.State.Multitask = false;
            return sim;
        }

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
            var sim = NewSim();
            SimTestKit.PlaceWorker(sim, "st_cut");
            var items = SimTestKit.PutOnInput(sim, "st_cut", 2);
            ProcessedOrder(sim, "st_cut", 2);
            var cart = sim.State.CartAt("st_cut.out");
            Assert.AreEqual(2, cart.Items.Count);
            Assert.AreEqual("nightstand", cart.ProductId);
            Assert.IsFalse(cart.Closed);
            Assert.AreEqual(ItemState.OnCart, items[0].State);
            Assert.AreEqual(2.0 / _data.Product("nightstand").CartCapFor("cut"), ProductionOps.Load(sim.State, _data, cart), 1e-9);
            Assert.IsTrue(sim.State.CartAt("st_cut.in").IsEmpty);
            Assert.IsNull(sim.State.CartAt("st_cut.in").ProductId, "비면 품목 초기화");
        }

        [Test]
        public void DifferentProduct_ClosesCart_AndBlocks()
        {
            var sim = NewSim();
            SimTestKit.PlaceWorker(sim, "st_cut");
            SimTestKit.PutOnInput(sim, "st_cut", 1, "nightstand", pickupDay: 10);
            var other = SimTestKit.PutOnInput(sim, "st_cut", 1, "bookshelf", pickupDay: 11)[0];
            var st = sim.State.Station("st_cut");
            var cart = sim.State.CartAt("st_cut.out");
            Assert.Greater(SimTestKit.RunUntil(sim, () => st.Blocked == StationBlock.OutputClosed, 2000), 0, SimTestKit.Dump(sim));
            Assert.AreEqual(1, cart.Items.Count);
            Assert.IsTrue(cart.Closed, "다른 품목이 나오면 닫힌다");
            Assert.AreEqual(-1, st.Current, "받을 수 없으면 다음 아이템을 꺼내지 않는다");
            Assert.AreEqual(ItemState.OnCart, other.State);

            // 빈 대차로 바꿔 주면 거기 싣는다
            cart.SpotId = "outbound.0";
            var empty = new Cart { Id = SimTestKit.NextCartId(sim.State), SpotId = "st_cut.out" };
            sim.State.Carts.Add(empty);
            Assert.Greater(SimTestKit.RunUntil(sim, () => empty.Items.Count == 1, 2000), 0, SimTestKit.Dump(sim));
            Assert.AreEqual("bookshelf", empty.ProductId);
            Assert.IsNull(st.Blocked);
        }

        [Test]
        public void FullCart_Closes_AndBlocksWithOutputFull()
        {
            var sim = NewSim();
            SimTestKit.PlaceWorker(sim, "st_cut", craft: 100);
            int cap = _data.Product("nightstand").CartCapFor("cut");
            SimTestKit.PutOnInput(sim, "st_cut", cap + 1);
            var cart = sim.State.CartAt("st_cut.out");
            var st = sim.State.Station("st_cut");
            Assert.Greater(SimTestKit.RunUntil(sim, () => st.Blocked == StationBlock.OutputFull, 4000), 0, SimTestKit.Dump(sim));
            Assert.AreEqual(cap, cart.Items.Count);
            Assert.IsTrue(cart.Closed);
            Assert.AreEqual(-1, st.Current, "가득 차면 다음 아이템을 꺼내지 않는다 (하나는 투입에 남는다)");
            Assert.AreEqual(1, sim.State.CartAt("st_cut.in").Items.Count);
        }

        [Test]
        public void NoOutputCart_Blocks()
        {
            var sim = NewSim();
            sim.State.Carts.Remove(sim.State.CartAt("st_cut.out"));
            sim.State.Carts.RemoveAll(c => c.Parked || c.SpotId.StartsWith("stage") || c.SpotId == "st_cut2.out"); // 채워 줄 빈 대차도, 다른 가공 자리도 없다
            SimTestKit.PlaceWorker(sim, "st_cut");
            SimTestKit.PutOnInput(sim, "st_cut", 1);
            var st = sim.State.Station("st_cut");
            // 완료 대차가 올 때까지 꺼내지 않는다 (역할 고정: 가공 담당은 자리에서 기다린다. 대차는 다음 공정이 맞바꿔 넣는다)
            SimTestKit.Run(sim, 200);
            Assert.AreEqual(-1, st.Current, "완료 대차 없이 꺼냈다");
            Assert.AreEqual(StationBlock.NoOutputCart, st.Blocked);
            SimTestKit.PutCart(sim, "st_cut.out", 0, "edge");
            Assert.Greater(SimTestKit.RunUntil(sim, () => sim.State.CartAt("st_cut.out").Items.Count == 1, 2000), 0, SimTestKit.Dump(sim));
        }

        [Test]
        public void Assembly_UsesDropSpots_ThenBlocksWhenFull()
        {
            var sim = NewSim();
            SimTestKit.PlaceWorker(sim, "st_asm", craft: 100);
            // 내려놓는 자리는 칸마다 assembledStackCap개까지 쌓는다 (M1 침대 공장)
            int drops = sim.State.DropSlots.Count * _data.Product("nightstand").AssembledStackCap;
            SimTestKit.PutOnInput(sim, "st_asm", drops + 1);
            ProcessedOrder(sim, "st_asm", drops);
            SimTestKit.Run(sim, 200);
            var st = sim.State.Station("st_asm");
            string diag = $"cur={st.Current} prog={st.Progress} blocked={st.Blocked} in={sim.State.CartAt("st_asm.in").Items.Count} w={sim.State.Workers[0].State}@{sim.State.Workers[0].TargetStation}";
            foreach (var slot in sim.State.DropSlots) Assert.AreEqual(_data.Product("nightstand").AssembledStackCap, slot.Items.Count, diag);
            Assert.AreEqual(StationBlock.DropFull, sim.State.Station("st_asm").Blocked);
        }

        [Test]
        public void Pack_TakesFromDropSpots_EarliestPickupFirst()
        {
            var sim = NewSim();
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
            var sim = NewSim();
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
            var sim = NewSim();
            SimTestKit.PutOnInput(sim, "st_cut", 3);
            SimTestKit.Run(sim, 200);
            Assert.AreEqual(-1, sim.State.Station("st_cut").Current);
            Assert.AreEqual(3, sim.State.CartAt("st_cut.in").Items.Count);
        }

        [Test]
        public void ClosedCart_IsPullable_RegardlessOfLoad()
        {
            var sim = NewSim();
            var cart = sim.State.CartAt("st_cut.out");
            var it = SimTestKit.PutOnInput(sim, "st_edge", 1)[0]; // 엣지 단계 아이템 하나를 만들어 가공 완료 대차로 옮긴다
            sim.State.CartAt("st_edge.in").Items.Clear();
            cart.Items.Add(it.Id);
            cart.ProductId = it.ProductId;
            var ctx = TestCtx(sim);
            var spot = sim.Spots.Get("st_cut.out");
            SimTestKit.PutOnInput(sim, "st_cut", 1); // 가공을 거칠 협탁이 남아 있다 → 쉬는 중이 아님
            Assert.IsFalse(Logistics.IsPullable(sim.State, ctx, spot, cart), "1/12 < pullMinLoad");
            cart.Closed = true;
            Assert.IsTrue(Logistics.IsPullable(sim.State, ctx, spot, cart));
        }

        [Test]
        public void EmptiedCart_ResetsProductAndClosed()
        {
            var c = new Cart { Id = 1, ProductId = "bookshelf", Closed = true };
            c.Items.Add(5);
            c.ResetIfEmpty();
            Assert.IsTrue(c.Closed, "비어 있지 않으면 그대로");
            c.Items.Clear();
            c.ResetIfEmpty();
            Assert.IsNull(c.ProductId);
            Assert.IsFalse(c.Closed);
        }

        static StepContext TestCtx(Simulation sim) => sim.Context;

        [Test]
        public void DebugMaterial_MakesPallets_UpToPalletSpots()
        {
            var sim = NewSim();
            int cap = _data.Product("bed").PalletCap;
            int spots = sim.Spots.Pallets.Count;
            sim.Enqueue(new DebugAddMaterialCommand("bed", cap * spots + 3, 10));
            SimTestKit.Run(sim, 1);
            Assert.AreEqual(spots, sim.State.Pallets.Count);
            foreach (var p in sim.State.Pallets) Assert.AreEqual(cap, p.Items.Count);
            Assert.AreEqual(cap * spots, sim.State.Items.Count, "자리가 모자라면 남는 수량은 버린다");
            Assert.AreEqual(ItemState.OnPallet, sim.State.Items[0].State);
        }

        [Test]
        public void DebugMaterial_IgnoredWithoutDebug()
        {
            var sim = NewSim();
            sim.AllowDebug = false;
            sim.Enqueue(new DebugAddMaterialCommand("nightstand", 3, 10));
            SimTestKit.Run(sim, 1);
            Assert.AreEqual(0, sim.State.Items.Count);
        }
    }
}
