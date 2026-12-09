using NUnit.Framework;
using SofaSoGood.Core.Data;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Sim;

namespace SofaSoGood.Tests
{
    public class FlowTests
    {
        DataSet _data;

        [SetUp]
        public void SetUp() => _data = TestData.Load();

        Simulation StaffedSim()
        {
            var sim = SimTestKit.NewSim(_data);
            foreach (var st in sim.Factory.Stations) SimTestKit.PlaceWorker(sim, st.Id);
            return sim;
        }

        void AssertCapacities(Simulation sim)
        {
            var s = sim.State;
            for (int i = 0; i < s.Stations.Count; i++)
            {
                var st = s.Stations[i];
                var def = sim.Factory.Stations[i];
                Assert.LessOrEqual(st.Input.Count + st.Incoming, def.InputCap, st.Id + " input");
                Assert.LessOrEqual(st.Output.Count, def.OutputCap, st.Id + " output");
            }
            Assert.LessOrEqual(s.Warehouse.Count + s.WarehouseIncoming, sim.Factory.Warehouse.Capacity);
            Assert.LessOrEqual(s.MaterialPile.Count, sim.Factory.MaterialIn.Capacity);
        }

        [Test]
        public void TenMaterials_GoThroughAllStations_IntoWarehouse()
        {
            var sim = StaffedSim();
            sim.Enqueue(new DebugAddMaterialCommand("nightstand", 10, 10));
            int guard = 20000;
            while (sim.State.Warehouse.Count < 10 && guard-- > 0)
            {
                SimTestKit.Run(sim, 1);
                AssertCapacities(sim);
            }
            Assert.Greater(guard, 0, "시간 안에 끝나지 않음");
            var s = sim.State;
            Assert.AreEqual(10, s.Warehouse.Count);
            Assert.AreEqual(0, s.MaterialPile.Count);
            foreach (var id in s.Warehouse)
            {
                var it = s.Item(id);
                Assert.AreEqual(ItemState.Stored, it.State);
                Assert.AreEqual(4, it.StepIndex);
            }
            foreach (var st in s.Stations)
            {
                Assert.AreEqual(0, st.Input.Count + st.Output.Count + st.Incoming);
                Assert.AreEqual(-1, st.Current);
            }
        }

        [Test]
        public void BufferCapacity_IsRespected_WhenDownstreamIsUnstaffed()
        {
            // 가공에만 사람이 있고 엣지는 비어 있다 → 엣지 입력 버퍼 8개 + 가공 출력 4개에서 막힌다
            var sim = SimTestKit.NewSim(_data);
            SimTestKit.PlaceWorker(sim, "st_cut");
            sim.Enqueue(new DebugAddMaterialCommand("nightstand", 30, 10));
            for (int i = 0; i < 20000; i++)
            {
                SimTestKit.Run(sim, 1);
                AssertCapacities(sim);
            }
            var edge = sim.State.Station("st_edge");
            var cut = sim.State.Station("st_cut");
            Assert.AreEqual(8, edge.Input.Count);
            Assert.AreEqual(4, cut.Output.Count);
            Assert.AreEqual(1.0, cut.Progress, 1e-9, "출력이 차서 완료 상태로 대기");
            Assert.GreaterOrEqual(edge.Current, 0, "엣지는 사람이 없어도 아이템 하나를 기계에 올려 둔다");
            Assert.AreEqual(0, edge.Progress, "사람이 없으니 진행 0");
            Assert.AreEqual(8, cut.Input.Count, "가공 입력도 가득");
            // 30 = 엣지(입력 8 + 기계 1) + 가공(출력 4 + 기계 1 + 입력 8) + 자재 더미
            Assert.AreEqual(30 - 9 - 13, sim.State.MaterialPile.Count);
        }

        [Test]
        public void FullWarehouse_HoldsItemsInPackOutput()
        {
            var sim = StaffedSim();
            sim.Factory.Warehouse.Capacity = 3;
            sim.Enqueue(new DebugAddMaterialCommand("nightstand", 6, 10));
            SimTestKit.Run(sim, 20000);
            AssertCapacities(sim);
            Assert.AreEqual(3, sim.State.Warehouse.Count);
            Assert.AreEqual(3, sim.State.Station("st_pack").Output.Count);
        }

        [Test]
        public void NoWorkers_NoProgress()
        {
            var sim = SimTestKit.NewSim(_data);
            sim.Enqueue(new DebugAddMaterialCommand("nightstand", 3, 10));
            SimTestKit.Run(sim, 2000);
            var cut = sim.State.Station("st_cut");
            Assert.AreEqual(0, cut.Progress);
            Assert.AreEqual(0, cut.Output.Count);
        }

        [Test]
        public void Handoff_TakesHandoffSeconds()
        {
            var sim = SimTestKit.NewSim(_data);
            sim.Enqueue(new DebugAddMaterialCommand("nightstand", 1, 10));
            int handoffSteps = (int)System.Math.Round(_data.Balance.HandoffSeconds / _data.Config.SimStep);
            SimTestKit.Run(sim, 1); // 커맨드 처리 + 이동 시작
            var it = sim.State.Items[0];
            Assert.AreEqual(ItemState.Moving, it.State);
            SimTestKit.Run(sim, handoffSteps - 1);
            Assert.AreEqual(ItemState.Moving, it.State);
            SimTestKit.Run(sim, 1);
            Assert.AreNotEqual(ItemState.Moving, it.State);
        }

        [Test]
        public void ItemProcessed_EmittedPerStation()
        {
            var sim = StaffedSim();
            sim.Enqueue(new DebugAddMaterialCommand("nightstand", 1, 10));
            var events = new System.Collections.Generic.List<SimEvent>();
            int processed = 0;
            for (int i = 0; i < 5000; i++)
            {
                SimTestKit.Run(sim, 1);
                events.Clear();
                sim.DrainEvents(events);
                foreach (var e in events) if (e is ItemProcessed) processed++;
            }
            Assert.AreEqual(4, processed);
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

    public class PriorityTests
    {
        [Test]
        public void EarlierPickupDay_IsProcessedFirst()
        {
            var data = TestData.Load();
            var sim = SimTestKit.NewSim(data);
            SimTestKit.PlaceWorker(sim, "st_cut");
            // 늦은 주문을 먼저 넣고, 빠른 주문을 나중에 넣는다
            sim.Enqueue(new DebugAddMaterialCommand("nightstand", 3, 20, orderId: 1));
            sim.Enqueue(new DebugAddMaterialCommand("bookshelf", 3, 12, orderId: 2));
            sim.Enqueue(new DebugAddMaterialCommand("nightstand", 3, 15, orderId: 3));
            var order = new System.Collections.Generic.List<int>();
            var events = new System.Collections.Generic.List<SimEvent>();
            for (int i = 0; i < 20000 && order.Count < 9; i++)
            {
                SimTestKit.Run(sim, 1);
                events.Clear();
                sim.DrainEvents(events);
                foreach (var e in events)
                    if (e is ItemProcessed p && p.StationId == "st_cut") order.Add(sim.State.Item(p.ItemId).OrderId);
            }
            CollectionAssert.AreEqual(new[] { 2, 2, 2, 3, 3, 3, 1, 1, 1 }, order);
        }

        [Test]
        public void PickNext_UsesPickupDayThenId()
        {
            var data = TestData.Load();
            var sim = SimTestKit.NewSim(data);
            var s = sim.State;
            var st = s.Station("st_edge");
            foreach (var (id, day) in new[] { (10, 5.0), (11, 3.0), (12, 3.0), (13, 4.0) })
            {
                s.Items.Add(new Item { Id = id, ProductId = "nightstand", StepIndex = 1, State = ItemState.Queued, PickupDay = day, Location = st.Id });
                st.Input.Add(id);
            }
            Assert.AreEqual(11, st.Input[Core.Systems.ProductionSystem.PickNext(s, st)]);
        }
    }
}
