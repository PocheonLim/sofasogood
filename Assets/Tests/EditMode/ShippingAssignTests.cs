using NUnit.Framework;
using SofaSoGood.Core.Data;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Sim;
using SofaSoGood.Core.Systems;

namespace SofaSoGood.Tests
{
    /// <summary>물류 담당 (M1.5R.7 재고·출하 → M1.7R 물류 담당).</summary>
    public class ShippingAssignTests
    {
        DataSet _data;

        [SetUp]
        public void SetUp() => _data = TestData.Load();

        [Test]
        public void AssignLogistics_SetsAssignment_AndWorkerGoesToMaterialWorkSpot()
        {
            var sim = SimTestKit.NewSim(_data);
            sim.State.Multitask = false;
            var w = SimTestKit.PlaceWorker(sim, "st_cut");
            sim.Enqueue(new AssignWorkerCommand(w.Id, Worker.LogisticsAssignment));
            SimTestKit.Run(sim, 1);
            Assert.AreEqual(Worker.LogisticsAssignment, w.Assignment);
            var home = sim.Factory.MaterialIn.WorkSpots[0]; // M1.7R: 물류 담당은 자재 하역 자리에서 대기 (가장 잦은 일이 자재 싣기)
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
            sim.Enqueue(new AssignWorkerCommand(w.Id, Worker.LogisticsAssignment));
            sim.ApplyCommands(); // 다음 판단 전 상태를 본다
            Assert.AreEqual(Worker.LogisticsAssignment, w.Assignment);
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
            sim.Enqueue(new AssignWorkerCommand(shipper.Id, Worker.LogisticsAssignment));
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
    
        // ───────────── M1.7R 물류 담당 ─────────────

        static Worker AddLogistics(Simulation sim)
        {
            var home = sim.Factory.MaterialIn.WorkSpots[0];
            var w = new Worker { Id = sim.State.NextWorkerId++, Name = "logi", Craft = 50, Stamina = 50, Assignment = Worker.LogisticsAssignment, State = WorkerState.Idle, X = home.X, Y = home.Y, PrevX = home.X, PrevY = home.Y };
            sim.State.Workers.Add(w);
            return w;
        }

        [Test]
        public void Logistics_LoadsAndDeliversMaterial_CutWorkerStaysAtStation()
        {
            var sim = SimTestKit.NewSim(_data);
            sim.State.Multitask = true;
            var cutter = SimTestKit.PlaceWorker(sim, "st_cut");
            var logi = AddLogistics(sim);
            sim.Enqueue(new DebugAddMaterialCommand("nightstand", 6, 10));
            bool cutterDidMaterial = false;
            int steps = SimTestKit.RunUntil(sim, () =>
            {
                var t = cutter.Task;
                if (t != null && (t.Kind == HaulKind.LoadMaterial || (t.Kind == HaulKind.Pull && t.SourceSpot == sim.Spots.MaterialCart.Id))) cutterDidMaterial = true;
                return sim.State.Stations[0].Current >= 0;
            }, 1200);
            Assert.Greater(steps, 0, SimTestKit.Dump(sim));
            Assert.IsFalse(cutterDidMaterial, "물류 담당이 있으면 자재 싣기·배달은 물류 담당이 한다");
            Assert.AreEqual(logi.Id, sim.State.CartAt("st_cut.in").FilledBy, "자재 대차는 실은 물류 담당이 배달했다");
        }

        [Test]
        public void Logistics_Busy_CutWorkerSubstitutes_WhenCutStarved()
        {
            var sim = SimTestKit.NewSim(_data);
            sim.State.Multitask = true;
            var cutter = SimTestKit.PlaceWorker(sim, "st_cut");
            var logi = AddLogistics(sim);
            // 물류 담당을 출고 이동으로 바쁘게 한다
            var packed = SimTestKit.PutCart(sim, "st_pack.out", 6, null, closed: true);
            sim.Enqueue(new DebugAddMaterialCommand("nightstand", 6, 10));
            Assert.Greater(SimTestKit.RunUntil(sim, () => logi.Task != null && logi.Task.Kind == HaulKind.MoveToOutbound, 200), 0, SimTestKit.Dump(sim));
            Assert.Greater(SimTestKit.RunUntil(sim, () => cutter.Task != null && cutter.Task.Kind == HaulKind.LoadMaterial, 200), 0,
                "물류 담당이 바쁘고 가공이 굶으면 가공 담당이 대신 싣는다\n" + SimTestKit.Dump(sim));
        }

        [Test]
        public void Logistics_Free_PackWorkerDoesNotMoveOut()
        {
            var sim = SimTestKit.NewSim(_data);
            sim.State.Multitask = true;
            var packer = SimTestKit.PlaceWorker(sim, "st_pack");
            var logi = AddLogistics(sim);
            var full = SimTestKit.PutCart(sim, "st_pack.out", 6, null, closed: true);
            full.FilledBy = packer.Id; // 포장 담당이 채운 대차라도
            Assert.Greater(SimTestKit.RunUntil(sim, () => full.ReservedBy >= 0, 200), 0, SimTestKit.Dump(sim));
            Assert.AreEqual(full.Id, logi.Task?.CartId, "출고 이동은 물류 담당이 한다\n" + SimTestKit.Dump(sim));
            Assert.IsTrue(packer.Task == null || packer.Task.Kind != HaulKind.MoveToOutbound);
        }

        [Test]
        public void Logistics_PrestagesFullMaterialCart_BesideCutInput_BeforeItEmpties()
        {
            var sim = SimTestKit.NewSim(_data);
            sim.State.Multitask = true;
            var cutter = SimTestKit.PlaceWorker(sim, "st_cut");
            var logi = AddLogistics(sim);
            sim.Enqueue(new DebugAddMaterialCommand("nightstand", 8, 10));
            // 첫 대차가 들어간 뒤, 두 번째 자재 대차가 투입 대차가 비기 전에 옆 칸에 서야 한다
            Assert.Greater(SimTestKit.RunUntil(sim, () => sim.State.CartAt("st_cut.in") is Cart c && c.Items.Count > 0 && c.FilledBy == logi.Id, 1200), 0, SimTestKit.Dump(sim));
            int staged = -1;
            int steps = SimTestKit.RunUntil(sim, () =>
            {
                var t = logi.Task;
                var input = sim.State.CartAt("st_cut.in");
                if (t != null && t.Prestage && t.HasPark && sim.State.Cart(t.CartId).Parked && input != null && !input.IsEmpty) { staged = t.CartId; return true; }
                return false;
            }, 1200);
            Assert.Greater(steps, 0, "투입 대차에 아이템이 남아 있을 때 찬 대차를 옆 칸에 미리 세운다\n" + SimTestKit.Dump(sim));
            Assert.Greater(SimTestKit.RunUntil(sim, () => sim.State.CartAt("st_cut.in")?.Id == staged, 1200), 0, "투입 대차가 비면 세워 둔 대차로 교체\n" + SimTestKit.Dump(sim));
        }
    }
}
