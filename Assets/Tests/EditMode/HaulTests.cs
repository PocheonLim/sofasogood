using System.Linq;
using NUnit.Framework;
using SofaSoGood.Core.Data;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Sim;
using SofaSoGood.Core.Systems;

namespace SofaSoGood.Tests
{
    /// <summary>당겨 오기(교환·빈손), 끄는 속도, 예약, 자재 싣기, 출고 이동·빈 대차 반납 (M1.5R.3).</summary>
    public class HaulTests
    {
        DataSet _data;

        [SetUp]
        public void SetUp() => _data = TestData.Load();

        double Dt => _data.Config.SimStep;
        double Attach => _data.Balance.Logistics.CartAttachSeconds;
        double Haul => _data.Balance.Logistics.HaulSpeedMultiplier;

        Simulation NewSim(bool multitask = false)
        {
            var sim = SimTestKit.NewSim(_data);
            sim.State.Multitask = multitask;
            return sim;
        }

        [Test]
        public void FetchSwap_EmptyIntoSourceOutput_FullComesIn_InAttachAndHaulTime()
        {
            var sim = NewSim();
            var w = SimTestKit.PlaceWorker(sim, "st_edge");
            var full = SimTestKit.PutCart(sim, "st_cut.out", 4, "edge", closed: true);
            var empty = sim.State.CartAt("st_edge.in");
            double v = WorkerOps.WalkSpeed(w, _data.Workers);
            double handling = 0, walked = 0, hauled = 0, regrip = 0;
            int steps = SimTestKit.RunUntil(sim, () =>
            {
                if (w.Task != null)
                {
                    double d = System.Math.Abs(w.X - w.PrevX) + System.Math.Abs(w.Y - w.PrevY);
                    if (w.Regrip > 0) regrip += Dt; // 밀기·당기기 바꿔 잡기
                    if (w.State == WorkerState.Handling) handling += Dt;
                    else if (w.Task.Attached >= 0) hauled += d;
                    else walked += d;
                }
                return full.SpotId == "st_edge.in";
            }, 2000);
            Assert.Greater(steps, 0);
            Assert.AreEqual("st_cut.out", empty.SpotId, "M1.8R 당겨 오기: 빈 투입 대차는 앞 공정 완료 자리로");
            Assert.AreEqual(4 * Attach, handling, 6 * Dt, "붙이기 4번 (역할 고정 맞바꿈): 빈 대차, 대기 칸에 세우기, 찬 대차 빼기, 빈 대차 밀어 넣기 (도착마다 한 스텝 지연 포함)");
            Assert.AreEqual(handling + walked / v + hauled / (v * Haul) + regrip, steps * Dt, 8 * Dt, "시간 = 붙이기 + 바꿔 잡기 + 걷기 ÷ 속도 + 끌기 ÷ (속도 × haul 배율)");
            Assert.Greater(hauled, 0);
            Assert.AreEqual(-1, full.ReservedBy);
            Assert.AreEqual(-1, empty.ReservedBy);
            Assert.Greater(w.HaulSeconds, 0);
        }

        [Test]
        public void HaulingWorker_MovesAtHaulSpeed_AndShowsHauling()
        {
            var sim = NewSim();
            var w = SimTestKit.PlaceWorker(sim, "st_edge");
            SimTestKit.PutCart(sim, "st_cut.out", 6, "edge");
            Assert.Greater(SimTestKit.RunUntil(sim, () => w.State == WorkerState.Hauling && w.Path.Count > 0, 400), 0);
            double x0 = w.X, y0 = w.Y;
            sim.Step(Dt);
            double moved = System.Math.Abs(w.X - x0) + System.Math.Abs(w.Y - y0);
            Assert.AreEqual(WorkerOps.WalkSpeed(w, _data.Workers) * Haul * Dt, moved, 1e-6);
        }

        [Test]
        public void LotNotGathered_NotPulled_UntilPreviousStageFinishesIt()
        {
            var sim = NewSim();
            SimTestKit.PlaceWorker(sim, "st_edge");
            SimTestKit.PlaceWorker(sim, "st_cut");
            var part = SimTestKit.PutCart(sim, "st_cut.out", 2, "edge");
            SimTestKit.PutOnInput(sim, "st_cut", 1); // 같은 묶음이 가공에 하나 남음
            Assert.Greater(SimTestKit.RunUntil(sim, () =>
            {
                if (part.SpotId != "st_cut.out") Assert.AreEqual(3, part.Items.Count, "묶음 3개가 다 모이기 전에 가져갔다");
                return part.SpotId == "st_edge.in";
            }, 800), 0, SimTestKit.Dump(sim));
        }

        [Test]
        public void NoInputCart_PullsEmptyHanded()
        {
            var sim = NewSim();
            SimTestKit.RemoveCart(sim, "st_edge.in");
            SimTestKit.PlaceWorker(sim, "st_edge");
            var full = SimTestKit.PutCart(sim, "st_cut.out", 12, "edge", closed: true);
            Assert.Greater(SimTestKit.RunUntil(sim, () => full.SpotId == "st_edge.in", 800), 0);
            Assert.IsNull(sim.State.CartAt("st_cut.out"), "앞 공정 완료 자리가 빈다");
        }

        [Test]
        public void LoadMaterial_EarliestPickupPalletFirst_OneUnitPerInterval()
        {
            var sim = NewSim();
            var w = SimTestKit.PlaceWorker(sim, "st_cut");
            sim.Enqueue(new DebugAddMaterialCommand("nightstand", 5, 20));
            sim.Enqueue(new DebugAddMaterialCommand("bookshelf", 5, 12));
            int start = SimTestKit.RunUntil(sim, () => w.Task != null && w.Task.Phase == HaulPhase.Loading, 400);
            Assert.Greater(start, 0);
            var cart = sim.State.Cart(w.Task.CartId);
            double per = _data.Balance.Logistics.CartLoadSecondsPerUnit;
            SimTestKit.Run(sim, (int)System.Math.Round(3 * per / Dt) + 1);
            Assert.AreEqual(3, cart.Items.Count, 1);
            Assert.IsTrue(cart.Items.All(id => sim.State.Item(id).ProductId == "bookshelf"), "픽업일이 빠른 책장 먼저");
        }

        [Test]
        public void LoadMaterial_ClosesWhenProductRunsOut_ThenCutBringsItBack()
        {
            var sim = NewSim();
            SimTestKit.PlaceWorker(sim, "st_cut");
            sim.Enqueue(new DebugAddMaterialCommand("bookshelf", 3, 12));
            sim.Enqueue(new DebugAddMaterialCommand("nightstand", 5, 20));
            Cart cart = null;
            Assert.Greater(SimTestKit.RunUntil(sim, () => (cart = cart ?? SimTestKit.LoadingCart(sim)) != null && cart.HaulerId >= 0 && cart.Items.Count > 0, 600), 0);
            Assert.Greater(SimTestKit.RunUntil(sim, () => cart.SpotId == "st_cut.in", 2000), 0);
            Assert.AreEqual(3, cart.Items.Count + (sim.State.Station("st_cut").Current >= 0 ? 1 : 0));
            Assert.IsTrue(cart.Items.All(id => sim.State.Item(id).ProductId == "bookshelf"), "책장 파렛트가 떨어지면 협탁을 섞지 않고 돌아온다");
            Assert.AreEqual(5, sim.State.Pallets.Sum(p => p.Items.Count), "협탁 자재는 다음 번에 싣는다");
        }

        [Test]
        public void PackWorker_MovesOwnPackedCart_WhenNoShippingWorker()
        {
            _data.Balance.Logistics.KeepSpareCarts = 99; // 빈 대차가 모자라 바닥에 내리는 경우
            var sim = NewSim();
            SimTestKit.PlaceWorker(sim, "st_pack");
            var full = SimTestKit.PutCart(sim, "st_pack.out", 12, null, closed: true);
            var items = full.Items.ToList();
            Assert.Greater(SimTestKit.RunUntil(sim, () => items.All(id => sim.State.Item(id).State == ItemState.OnFloor), 3000), 0, SimTestKit.Dump(sim));
        }

        [Test]
        public void HaulRatio_CountsTimeHoldingTask()
        {
            var sim = NewSim();
            var w = SimTestKit.PlaceWorker(sim, "st_edge");
            SimTestKit.PutCart(sim, "st_cut.out", 6, "edge");
            SimTestKit.Run(sim, 400);
            Assert.AreEqual(400 * Dt, w.TotalSeconds, 1e-6);
            Assert.That(w.HaulSeconds, Is.GreaterThan(1).And.LessThan(w.TotalSeconds));
        }
    }
}
