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
            double handling = 0, walked = 0, hauled = 0;
            int steps = SimTestKit.RunUntil(sim, () =>
            {
                if (w.Task != null)
                {
                    double d = System.Math.Abs(w.X - w.PrevX) + System.Math.Abs(w.Y - w.PrevY);
                    if (w.State == WorkerState.Handling) handling += Dt;
                    else if (w.Task.Attached >= 0) hauled += d;
                    else walked += d;
                }
                return full.SpotId == "st_edge.in";
            }, 2000);
            Assert.Greater(steps, 0);
            Assert.AreEqual("st_cut.out", empty.SpotId, "M1.8R 당겨 오기: 빈 투입 대차는 앞 공정 완료 자리로");
            Assert.AreEqual(6 * Attach, handling, 6 * Dt, "붙이기 6번: 빈 대차, 옆 칸에 세우기, 찬 대차 빼기, 찬 대차 세우기, 빈 대차 다시, 찬 대차 다시 (도착마다 한 스텝 지연 포함)");
            Assert.AreEqual(handling + walked / v + hauled / (v * Haul), steps * Dt, 6 * Dt, "시간 = 붙이기 + 걷기 ÷ 속도 + 끌기 ÷ (속도 × haul 배율)");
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
        public void BelowPullMinLoad_NotPulled_UntilPreviousStageRests()
        {
            var sim = NewSim();
            SimTestKit.PlaceWorker(sim, "st_edge");
            var part = SimTestKit.PutCart(sim, "st_cut.out", 1, "edge"); // 1/4 < 0.5
            var busy = SimTestKit.PutOnInput(sim, "st_cut", 1)[0];       // 가공 투입에 하나 남음 → 쉬는 중 아님
            SimTestKit.Run(sim, 200);
            Assert.AreEqual("st_cut.out", part.SpotId);
            sim.State.CartAt("st_cut.in").Items.Clear();
            sim.State.Items.Remove(busy);
            Assert.Greater(SimTestKit.RunUntil(sim, () => part.SpotId == "st_edge.in", 400), 0, "가공이 쉬면 일부만 찬 것도 당긴다");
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
        public void SamePull_IsNotClaimedTwice()
        {
            var sim = NewSim(multitask: true);
            for (int i = 0; i < 3; i++)
            {
                var w = SimTestKit.PlaceWorker(sim, "st_pack", spotIndex: i % 2, assignment: null);
                w.Assignment = null;
                w.TargetStation = null;
                w.State = WorkerState.Idle;
            }
            SimTestKit.PutCart(sim, "st_cut.out", 12, "edge", closed: true);
            SimTestKit.Run(sim, 2);
            int pulls = sim.State.Workers.Count(w => w.Task != null && w.Task.Kind == HaulKind.Fetch && w.Task.TargetSpot == "st_edge.in");
            Assert.AreEqual(1, pulls);
            var reserved = sim.State.Carts.Where(c => c.ReservedBy >= 0).Select(c => c.ReservedBy).ToList();
            Assert.AreEqual(reserved.Count, reserved.Distinct().Count() * 2, "교환: 찬 대차와 빈 대차를 한 일이 예약");
        }

        [Test]
        public void LoadMaterial_EarliestPickupPalletFirst_OneUnitPerInterval()
        {
            var sim = NewSim();
            var w = SimTestKit.PlaceWorker(sim, "st_cut");
            sim.Enqueue(new DebugAddMaterialCommand("nightstand", 5, 20));
            sim.Enqueue(new DebugAddMaterialCommand("bookshelf", 5, 12));
            var cart = sim.State.CartAt("material.cart");
            int start = SimTestKit.RunUntil(sim, () => w.Task != null && w.Task.Phase == HaulPhase.Loading, 400);
            Assert.Greater(start, 0);
            double per = _data.Balance.Logistics.CartLoadSecondsPerUnit;
            SimTestKit.Run(sim, (int)System.Math.Round(3 * per / Dt) + 1);
            Assert.AreEqual(3, cart.Items.Count, 1);
            Assert.IsTrue(cart.Items.All(id => sim.State.Item(id).ProductId == "bookshelf"), "픽업일이 빠른 책장 먼저");
        }

        [Test]
        public void LoadMaterial_ClosesWhenProductRunsOut_ThenCutPullsIt()
        {
            var sim = NewSim();
            SimTestKit.PlaceWorker(sim, "st_cut");
            sim.Enqueue(new DebugAddMaterialCommand("bookshelf", 3, 12));
            sim.Enqueue(new DebugAddMaterialCommand("nightstand", 5, 20));
            var cart = sim.State.CartAt("material.cart");
            Assert.Greater(SimTestKit.RunUntil(sim, () => cart.SpotId == "st_cut.in", 2000), 0);
            Assert.AreEqual(3, cart.Items.Count);
            Assert.IsTrue(cart.Closed, "책장 파렛트가 떨어지고 협탁만 남으면 닫힌다");
            Assert.AreEqual("material.cart", sim.State.Carts.First(c => c.Id != cart.Id && c.SpotId == "material.cart").SpotId, "빈 투입 대차는 자재 적재 자리로");
        }

        [Test]
        public void PackedCart_MovesToOutbound_ThenEmptyCartReturns()
        {
            var sim = NewSim(multitask: true);
            var helper = SimTestKit.PlaceWorker(sim, "st_pack");
            helper.Assignment = null;
            var full = SimTestKit.PutCart(sim, "st_pack.out", 12, null, closed: true);
            var parked = sim.State.CartAt("outbound.3");
            Assert.IsTrue(parked.IsEmpty);
            // M1.5R.6: 출고 칸으로 끌고 가 바닥 더미로 내린 뒤 빈 대차를 끌고 포장 완료 자리로 돌아온다
            var items = full.Items.ToList();
            Assert.Greater(SimTestKit.RunUntil(sim, () => full.SpotId == "st_pack.out" && full.IsEmpty, 3000), 0, SimTestKit.Dump(sim));
            Assert.IsTrue(items.All(id => sim.State.Item(id).State == ItemState.OnFloor));
            Assert.AreEqual("outbound.3", parked.SpotId, "세워 둔 빈 대차는 그대로");
            SimTestKit.Run(sim, 2);
            Assert.IsNull(helper.Task);
        }

        [Test]
        public void PackWorker_MovesOwnPackedCart_WhenNoShippingWorker()
        {
            var sim = NewSim();
            SimTestKit.PlaceWorker(sim, "st_pack");
            var full = SimTestKit.PutCart(sim, "st_pack.out", 12, null, closed: true);
            var items = full.Items.ToList();
            Assert.Greater(SimTestKit.RunUntil(sim, () => items.All(id => sim.State.Item(id).State == ItemState.OnFloor), 3000), 0, SimTestKit.Dump(sim));
        }

        [Test]
        public void ShippingWorker_MovesPackedCart_BeforeHelping()
        {
            var sim = NewSim(multitask: true);
            var w = SimTestKit.PlaceWorker(sim, "st_pack");
            w.Assignment = Worker.LogisticsAssignment;
            var full = SimTestKit.PutCart(sim, "st_pack.out", 6, null);
            SimTestKit.PutCart(sim, "st_cut.out", 12, "edge", closed: true); // 겸업 당겨 오기 후보도 있다
            SimTestKit.Run(sim, 1);
            Assert.AreEqual(HaulKind.MoveToOutbound, w.Task.Kind);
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
