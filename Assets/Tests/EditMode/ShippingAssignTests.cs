using NUnit.Framework;
using SofaSoGood.Core.Data;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Sim;

namespace SofaSoGood.Tests
{
    /// <summary>담당 지정 커맨드 (M1.10R: 물류 담당을 없앴다).</summary>
    public class ShippingAssignTests
    {
        DataSet _data;

        [SetUp]
        public void SetUp() => _data = TestData.Load();

        [Test]
        public void AssignOtherStation_ReleasesUnstartedHaul()
        {
            var sim = SimTestKit.NewSim(_data);
            var w = SimTestKit.PlaceWorker(sim, "st_edge");
            SimTestKit.PutCart(sim, "st_cut.out", 4, "edge", closed: true);
            var empty = sim.State.CartAt("st_edge.in");
            Assert.Greater(SimTestKit.RunUntil(sim, () => w.Task != null, 40), 0);
            Assert.AreEqual(empty.Id, w.Task.SwapCartId);
            Assert.Less(w.Task.Attached, 0, "아직 끌기 전");
            sim.Enqueue(new AssignWorkerCommand(w.Id, "st_pack"));
            sim.ApplyCommands(); // 다음 판단 전 상태를 본다
            Assert.AreEqual("st_pack", w.Assignment);
            Assert.IsNull(w.Task, "끌기 전 운반 일은 놓는다");
            Assert.AreEqual(-1, empty.ReservedBy, "대차 예약도 풀린다");
        }

        [Test]
        public void PackWorker_MovesOwnClosedCart()
        {
            var sim = SimTestKit.NewSim(_data);
            sim.State.Multitask = false;
            var packer = SimTestKit.PlaceWorker(sim, "st_pack");
            SimTestKit.PutCart(sim, "st_pack.out", 8, null, closed: true);
            Assert.Greater(SimTestKit.RunUntil(sim, () => packer.Task != null && packer.Task.Kind == HaulKind.MoveToOutbound, 100), 0, SimTestKit.Dump(sim));
        }

        [Test]
        public void AssignUnknownOrRemovedValue_Ignored()
        {
            var sim = SimTestKit.NewSim(_data);
            var w = SimTestKit.PlaceWorker(sim, "st_cut");
            sim.Enqueue(new AssignWorkerCommand(w.Id, "warehouse"));
            SimTestKit.Run(sim, 1);
            Assert.AreEqual("st_cut", w.Assignment, "옛 값 warehouse는 더 이상 담당이 아니다");
            sim.Enqueue(new AssignWorkerCommand(w.Id, "logistics"));
            SimTestKit.Run(sim, 1);
            Assert.AreEqual("st_cut", w.Assignment, "M1.10R: 물류 담당은 없다");
        }
    }
}
