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
            int cap = _data.Product("bed").PalletCap;
            int spots = sim.Spots.Pallets.Count;
            sim.Enqueue(new DebugAddMaterialCommand("bed", cap * spots + 4, 10));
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
            var cutIn = sim.State.CartAt("st_cut.in");
            Cart cart = null; // M2R: 가장 가까운 빈 대차에 싣는다 (가공기 가운데 투입 대차는 끌고 오지 않는다)
            int cap = _data.Product("nightstand").CartCapFor("raw");
            Assert.Greater(SimTestKit.RunUntil(sim, () => (cart = cart ?? SimTestKit.LoadingCart(sim)) != null && cart.Items.Count == 1, 600), 0);
            Assert.AreNotSame(cutIn, cart, "가운데 투입 대차를 끌고 가지 않는다");
            Assert.AreEqual(WorkerState.Handling, w.State);
            int steps = SimTestKit.RunUntil(sim, () => cart.Items.Count == cap, 600);
            Assert.AreEqual((cap - 1) * _data.Balance.Logistics.CartLoadSecondsPerUnit, steps * Dt, 2 * Dt);
        }

        [Test]
        public void Loading_StopsWhenCartFull_ThenCutBringsItBack()
        {
            var sim = NewSim();
            SimTestKit.PlaceWorker(sim, "st_cut");
            sim.Enqueue(new DebugAddMaterialCommand("nightstand", 20, 10));
            Cart cart = null;
            int cap = _data.Product("nightstand").CartCapFor("raw");
            Assert.Greater(SimTestKit.RunUntil(sim, () => (cart = cart ?? SimTestKit.LoadingCart(sim)) != null && cart.HaulerId >= 0 && cart.Items.Count > 0, 600), 0, SimTestKit.Dump(sim));
            Assert.Greater(SimTestKit.RunUntil(sim, () => cart.SpotId == "st_cut.in", 2000), 0, SimTestKit.Dump(sim));
            Assert.AreEqual(cap, cart.Items.Count + (sim.State.Station("st_cut").Current >= 0 ? 1 : 0));
            Assert.AreEqual(20 - cap, sim.State.Pallets.Sum(p => p.Items.Count));
        }

        [Test]
        public void Loading_WorkerTouchesPalletAndCart_DiagonalAllowed_NoFixedSpot()
        {
            // 자재 싣기는 정해진 대차 자리 없이: 싣는 동안 직원은 파렛트와 대각선 포함 붙어 있고, 끄는 대차도 직원에게 붙어 있다
            var sim = NewSim();
            var w = SimTestKit.PlaceWorker(sim, "st_cut");
            sim.Enqueue(new DebugAddMaterialCommand("nightstand", 6, 10));
            var pallets = sim.Spots.Pallets.Select(p => p.Pos).ToList();
            int loadingSteps = 0;
            bool diagonal = false;
            int done = SimTestKit.RunUntil(sim, () =>
            {
                if (w.Task != null && w.Task.Phase == HaulPhase.Loading)
                {
                    loadingSteps++;
                    var t = w.Tile;
                    Assert.IsTrue(pallets.Any(p => Logistics.Touching(t, p)), $"싣는 칸 {t}이 파렛트에 붙어 있지 않다");
                    Assert.IsTrue(Logistics.Touching(t, w.TrailFrom), $"대차 {w.TrailFrom}가 직원 {t}에게 붙어 있지 않다");
                    Assert.IsTrue(sim.Context.Map.IsWalkable(t), "직원은 걸을 수 있는 칸에 선다");
                    if (pallets.Any(p => System.Math.Abs(p.X - t.X) == 1 && System.Math.Abs(p.Y - t.Y) == 1)) diagonal = true;
                }
                var cart = sim.State.CartAt("st_cut.in");
                return cart != null && cart.Items.Count + (sim.State.Station("st_cut").Current >= 0 ? 1 : 0) > 0;
            }, 2000);
            Assert.Greater(done, 0, SimTestKit.Dump(sim));
            Assert.Greater(loadingSteps, 0);
            TestContext.WriteLine($"대각선 칸에서 실었다: {diagonal}"); // 어느 칸인지는 배치에 따른다 (가공대를 옮긴 뒤로는 옆 칸)
        }

        [Test]
        public void Loading_EarliestPickupPallet_AcrossOrdersOfSameProduct()
        {
            var sim = NewSim();
            SimTestKit.PlaceWorker(sim, "st_cut");
            sim.Enqueue(new DebugAddMaterialCommand("nightstand", 4, 20, -1));
            sim.Enqueue(new DebugAddMaterialCommand("nightstand", 4, 11, -2));
            Cart cart = null;
            Assert.Greater(SimTestKit.RunUntil(sim, () => (cart = cart ?? SimTestKit.LoadingCart(sim)) != null && cart.Items.Count == 4, 1000), 0);
            Assert.IsTrue(cart.Items.All(id => sim.State.Item(id).OrderId == -2), "픽업일이 빠른 주문 먼저");
        }

        [Test]
        public void PartialCart_BroughtBack_WhenPalletsOfProductRunOut()
        {
            var sim = NewSim();
            SimTestKit.PlaceWorker(sim, "st_cut");
            sim.Enqueue(new DebugAddMaterialCommand("nightstand", 3, 10)); // 대차 한도보다 적어도 파렛트가 떨어지면 싣던 대차를 끌고 돌아온다
            Cart cart = null;
            Assert.Greater(SimTestKit.RunUntil(sim, () => (cart = cart ?? SimTestKit.LoadingCart(sim)) != null && cart.HaulerId >= 0, 600), 0, SimTestKit.Dump(sim));
            Assert.Greater(SimTestKit.RunUntil(sim, () => cart.SpotId == "st_cut.in", 1500), 0, SimTestKit.Dump(sim));
            Assert.AreEqual(0, sim.State.Pallets.Count);
        }

        [Test]
        public void Prestage_IdleWorker_LoadsEmptyCarts_ParksAtStage_UpToMax()
        {
            // 일 없는 직원은 공정 순서 다음으로 빈 대차에 자재를 미리 실어 가공기 근처 대기 칸에 세운다 (최대 prestageMaxCarts대)
            var sim = SimTestKit.NewSim(_data);
            sim.State.Multitask = true;
            SimTestKit.PlaceWorker(sim, "st_cut");
            SimTestKit.PlaceWorker(sim, "st_cut", 50, 0).Assignment = "st_cut"; // 가공 자리가 둘이라 둘 다 일해도 남는 한 명이 미리 싣는다
            SimTestKit.PlaceWorker(sim, "st_pack");
            int max = _data.Balance.Logistics.PrestageMaxCarts;
            sim.Enqueue(new DebugAddMaterialCommand("nightstand", 30, 10));
            bool sawPrestage = false;
            int done = SimTestKit.RunUntil(sim, () =>
            {
                if (sim.State.Workers.Any(x => x.Task != null && x.Task.Kind == HaulKind.Prestage)) sawPrestage = true;
                Assert.LessOrEqual(Logistics.StagedCount(sim.State, sim.Context), max);
                return sim.Spots.Stage.Count(sp => sim.State.CartAt(sp.Id) != null && !sim.State.CartAt(sp.Id).IsEmpty) == max;
            }, 6000);
            Assert.Greater(done, 0, SimTestKit.Dump(sim));
            Assert.IsTrue(sawPrestage);
        }

        [Test]
        public void StagedCart_SwappedIntoCutInput_WhenInputEmpty()
        {
            // 미리 실은 대차가 대기 칸에 있으면 가공 담당은 파렛트로 가지 않고 그 대차를 투입 자리로 가져오고 빈 대차를 대기 칸에 둔다
            var sim = NewSim();
            SimTestKit.PlaceWorker(sim, "st_cut");
            var staged = SimTestKit.PutCart(sim, "stage.0", 4, "cut");
            var input = sim.State.CartAt("st_cut.in");
            Assert.IsTrue(input.IsEmpty);
            Assert.Greater(SimTestKit.RunUntil(sim, () => staged.SpotId == "st_cut.in", 1500), 0, SimTestKit.Dump(sim));
            Assert.GreaterOrEqual(SimTestKit.RunUntil(sim, () => input.SpotId != null && input.SpotId.StartsWith("stage."), 1500), 0, "빈 투입 대차는 대기 칸으로\n" + SimTestKit.Dump(sim));
        }
    }
}
