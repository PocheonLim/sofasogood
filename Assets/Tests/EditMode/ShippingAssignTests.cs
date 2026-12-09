using NUnit.Framework;
using SofaSoGood.Core.Data;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Sim;
using SofaSoGood.Core.Systems;

namespace SofaSoGood.Tests
{
    /// <summary>재고·출하 담당 (M1.5R.7).</summary>
    public class ShippingAssignTests
    {
        DataSet _data;

        [SetUp]
        public void SetUp() => _data = TestData.Load();

        [Test]
        public void AssignShipping_SetsAssignment_AndWorkerGoesToOutboundWorkSpot()
        {
            var sim = SimTestKit.NewSim(_data);
            sim.State.Multitask = false;
            var w = SimTestKit.PlaceWorker(sim, "st_cut");
            sim.Enqueue(new AssignWorkerCommand(w.Id, Worker.ShippingAssignment));
            SimTestKit.Run(sim, 1);
            Assert.AreEqual(Worker.ShippingAssignment, w.Assignment);
            var home = sim.Factory.Outbound.WorkSpots[0];
            Assert.Greater(SimTestKit.RunUntil(sim, () => w.Tile.Equals(home) && w.Path.Count == 0, 600), 0, SimTestKit.Dump(sim));
        }

        [Test]
        public void AssignShipping_ReleasesUnstartedHaul()
        {
            var sim = SimTestKit.NewSim(_data);
            sim.State.Multitask = true;
            var w = SimTestKit.PlaceWorker(sim, "st_cut", 50, 0, "st_asm");
            w.Assignment = null;
            var full = SimTestKit.PutCart(sim, "st_cut.out", 12, "edge", closed: true);
            Assert.Greater(SimTestKit.RunUntil(sim, () => w.Task != null, 40), 0);
            Assert.AreEqual(full.Id, w.Task.CartId);
            Assert.Less(w.Task.Attached, 0, "아직 끌기 전");
            sim.Enqueue(new AssignWorkerCommand(w.Id, Worker.ShippingAssignment));
            sim.ApplyCommands(); // 다음 판단 전 상태를 본다
            Assert.AreEqual(Worker.ShippingAssignment, w.Assignment);
            Assert.IsNull(w.Task, "끌기 전 운반 일은 놓는다");
            Assert.AreEqual(-1, full.ReservedBy, "대차 예약도 풀린다");
        }

        [Test]
        public void ShippingWorker_TakesOutboundMove_PackWorkerKeepsPacking()
        {
            var sim = SimTestKit.NewSim(_data);
            sim.State.Multitask = false;
            var packer = SimTestKit.PlaceWorker(sim, "st_pack");
            var shipper = SimTestKit.PlaceWorker(sim, "st_pack", 50, 1);
            sim.Enqueue(new AssignWorkerCommand(shipper.Id, Worker.ShippingAssignment));
            var full = SimTestKit.PutCart(sim, "st_pack.out", 12, null, closed: true);
            Assert.Greater(SimTestKit.RunUntil(sim, () => full.ReservedBy >= 0, 100), 0, SimTestKit.Dump(sim));
            Assert.IsNotNull(shipper.Task);
            Assert.AreEqual(HaulKind.MoveToOutbound, shipper.Task.Kind);
            Assert.IsTrue(packer.Task == null || packer.Task.Kind != HaulKind.MoveToOutbound);
        }

        [Test]
        public void NoShippingWorker_PackWorkerMovesOwnCart()
        {
            var sim = SimTestKit.NewSim(_data);
            sim.State.Multitask = false;
            var packer = SimTestKit.PlaceWorker(sim, "st_pack");
            var full = SimTestKit.PutCart(sim, "st_pack.out", 12, null, closed: true);
            Assert.Greater(SimTestKit.RunUntil(sim, () => packer.Task != null && packer.Task.Kind == HaulKind.MoveToOutbound, 100), 0, SimTestKit.Dump(sim));
        }

        [Test]
        public void AssignUnknownStation_Ignored()
        {
            var sim = SimTestKit.NewSim(_data);
            var w = SimTestKit.PlaceWorker(sim, "st_cut");
            sim.Enqueue(new AssignWorkerCommand(w.Id, "warehouse"));
            SimTestKit.Run(sim, 1);
            Assert.AreEqual("st_cut", w.Assignment, "옛 값 warehouse는 더 이상 담당이 아니다");
        }
    }
}
