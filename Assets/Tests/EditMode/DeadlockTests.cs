using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using SofaSoGood.Core.Data;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Sim;
using SofaSoGood.Core.Systems;

namespace SofaSoGood.Tests
{
    /// <summary>교착 방지 세 경우와 정체 경고 (docs/specs/M1R-logistics.md 2.8).</summary>
    public class DeadlockTests
    {
        DataSet _data;

        [SetUp]
        public void SetUp() => _data = TestData.Load();

        double Dt => _data.Config.SimStep;

        /// <summary>대차를 cut.in·cut.out·edge.out만 남기고 없앤다 (놀고 있는 빈 대차가 없게).</summary>
        static void KeepOnlyCarts(Simulation sim, params string[] keep)
        {
            foreach (var c in sim.State.Carts.ToList())
                if (System.Array.IndexOf(keep, c.SpotId) < 0) SimTestKit.RemoveCart(sim, c.SpotId);
        }

        [Test]
        public void Case1_NoSpareEmptyCart_PullsEmptyHanded_ThenReturnRestoresFlow()
        {
            var sim = SimTestKit.NewSim(_data);
            KeepOnlyCarts(sim, "st_cut.in", "st_cut.out", "st_edge.out");
            var raw = SimTestKit.PutOnInput(sim, "st_cut", 3);
            SimTestKit.PutCart(sim, "st_cut.out", 12, "edge", closed: true);
            SimTestKit.PlaceWorker(sim, "st_cut");
            SimTestKit.PlaceWorker(sim, "st_edge");
            // 엣지는 빈손으로 당겨 오고 → 가공은 완료 대차가 없어 막힘
            Assert.Greater(SimTestKit.RunUntil(sim, () => sim.State.Station("st_cut").Blocked == StationBlock.NoOutputCart, 2000), 0, SimTestKit.Dump(sim));
            // 엣지가 투입 대차를 비우면 빈 대차가 가공 완료 자리로 돌아와 가공이 다시 돈다
            Assert.Greater(SimTestKit.RunUntil(sim, () => raw.All(it => it.StepIndex >= 1 && it.State == ItemState.OnCart), 8000), 0, SimTestKit.Dump(sim));
            Assert.IsNotNull(sim.State.CartAt("st_cut.out"));
        }

        [Test]
        public void Case2_SwapSpotHasOtherCart_PlacesEmptyAtAlternative()
        {
            var sim = SimTestKit.NewSim(_data);
            sim.State.Multitask = false;
            var w = SimTestKit.PlaceWorker(sim, "st_edge");
            var full = SimTestKit.PutCart(sim, "st_cut.out", 6, "edge");
            var empty = sim.State.CartAt("st_edge.in");
            SimTestKit.RemoveCart(sim, "st_pack.out");
            Assert.Greater(SimTestKit.RunUntil(sim, () => w.Task != null && w.Task.Phase == HaulPhase.HaulToSource, 400), 0, SimTestKit.Dump(sim));
            // 디버그 조작: 예약한 찬 대차를 치우고 다른 대차를 그 자리에 둔다
            full.SpotId = "outbound.0";
            var other = SimTestKit.PutCart(sim, "st_cut.out", 2, "edge");
            Assert.Greater(SimTestKit.RunUntil(sim, () => empty.HaulerId < 0, 1000), 0, SimTestKit.Dump(sim));
            Assert.AreEqual("st_pack.out", empty.SpotId, "빈 대차: 대차 없는 완료 자리(아래 공정부터)\n" + SimTestKit.Dump(sim));
        }

        [Test]
        public void Case2_SwapCartVanished_EmptyLeftAtFreeSource()
        {
            var sim = SimTestKit.NewSim(_data);
            sim.State.Multitask = false;
            var w = SimTestKit.PlaceWorker(sim, "st_edge");
            var full = SimTestKit.PutCart(sim, "st_cut.out", 6, "edge");
            var empty = sim.State.CartAt("st_edge.in");
            Assert.Greater(SimTestKit.RunUntil(sim, () => w.Task != null && w.Task.Phase == HaulPhase.HaulToSource, 400), 0, SimTestKit.Dump(sim));
            full.SpotId = "outbound.0";
            Assert.Greater(SimTestKit.RunUntil(sim, () => empty.HaulerId < 0, 1000), 0, SimTestKit.Dump(sim));
            Assert.AreEqual("st_cut.out", empty.SpotId);
        }

        [Test]
        public void Case2_NoAlternative_WaitsHoldingCart_ThenPlacesWhenSpotFrees()
        {
            var sim = SimTestKit.NewSim(_data);
            sim.State.Multitask = false;
            var w = SimTestKit.PlaceWorker(sim, "st_edge");
            var full = SimTestKit.PutCart(sim, "st_cut.out", 6, "edge");
            var empty = sim.State.CartAt("st_edge.in");
            // 빈 대차를 놓을 수 있는 자리를 모두 채운다
            foreach (var sp in sim.Spots.All)
                if (sp.HoldsCart && sim.State.CartAt(sp.Id) == null && sp.Kind != SpotKind.MaterialCart) SimTestKit.PutCart(sim, sp.Id, 1, null);
            Assert.Greater(SimTestKit.RunUntil(sim, () => w.Task != null && w.Task.Phase == HaulPhase.HaulToSource, 400), 0, SimTestKit.Dump(sim));
            full.SpotId = "material.cart"; // 찬 대차를 치우고
            SimTestKit.PutCart(sim, "st_cut.out", 1, "edge"); // 그 자리도 막는다
            Assert.Greater(SimTestKit.RunUntil(sim, () => w.Task != null && w.Task.Phase == HaulPhase.WaitPlace, 1000), 0, SimTestKit.Dump(sim));
            Assert.AreEqual(w.Id, empty.HaulerId, "끈 채 기다린다");
            SimTestKit.Run(sim, 40);
            Assert.AreEqual(HaulPhase.WaitPlace, w.Task.Phase);
            SimTestKit.RemoveCart(sim, "outbound.2");
            Assert.Greater(SimTestKit.RunUntil(sim, () => empty.HaulerId < 0, 1000), 0, SimTestKit.Dump(sim));
            Assert.AreEqual("outbound.2", empty.SpotId);
        }

        [Test]
        public void Case3_NoEmptyCart_BlocksWithNoOutputCart_ThenResumesWhenCartEmpties()
        {
            var sim = SimTestKit.NewSim(_data);
            KeepOnlyCarts(sim, "st_cut.in", "st_edge.in", "st_edge.out");
            var raw = SimTestKit.PutOnInput(sim, "st_cut", 2);
            SimTestKit.PutOnInput(sim, "st_edge", 2);
            SimTestKit.PlaceWorker(sim, "st_cut");
            SimTestKit.PlaceWorker(sim, "st_edge");
            Assert.Greater(SimTestKit.RunUntil(sim, () => sim.State.Station("st_cut").Blocked == StationBlock.NoOutputCart, 400), 0, SimTestKit.Dump(sim));
            // 엣지 투입 대차가 비면 그 빈 대차가 가공 완료 자리로 온다
            Assert.Greater(SimTestKit.RunUntil(sim, () => raw.All(it => it.StepIndex >= 1 && it.State != ItemState.InProcess), 4000), 0, SimTestKit.Dump(sim));
        }

        [Test]
        public void ReturnEmpty_ToMaterialSpot_OnlyWhenAllOutputsHaveCarts()
        {
            var sim = SimTestKit.NewSim(_data);
            var ctx = sim.Context;
            SimTestKit.RemoveCart(sim, "material.cart");
            SimTestKit.RemoveCart(sim, "st_cut.out");
            Assert.AreEqual("st_cut.out", Logistics.ReturnTarget(sim.State, ctx).Id);
            SimTestKit.PutCart(sim, "st_cut.out", 0, null);
            Assert.AreEqual("material.cart", Logistics.ReturnTarget(sim.State, ctx).Id);
        }

        [Test]
        public void ReturnTarget_DownstreamOutputFirst()
        {
            var sim = SimTestKit.NewSim(_data);
            SimTestKit.RemoveCart(sim, "st_cut.out");
            SimTestKit.RemoveCart(sim, "st_pack.out");
            Assert.AreEqual("st_pack.out", Logistics.ReturnTarget(sim.State, sim.Context).Id);
        }

        [Test]
        public void StallWarning_OnceWithReason_ResetsOnProgress()
        {
            var sim = SimTestKit.NewSim(_data);
            foreach (var sp in sim.Spots.Outbound) SimTestKit.PutCart(sim, sp.Id, 4, null);
            SimTestKit.PutCart(sim, "st_pack.out", 12, null, closed: true);
            SimTestKit.PlaceWorker(sim, "st_pack");
            var events = new List<SimEvent>();
            double warn = _data.Balance.Logistics.StallWarnSeconds;
            int steps = (int)System.Math.Ceiling(warn * 2 / Dt);
            var warnings = new List<StallWarning>();
            for (int i = 0; i < steps; i++)
            {
                sim.Step(Dt);
                events.Clear();
                sim.DrainEvents(events);
                warnings.AddRange(events.OfType<StallWarning>());
            }
            Assert.AreEqual(1, warnings.Count, "한 번만");
            Assert.AreEqual(StallReasons.OutboundFull, warnings[0].Reason);
            Assert.AreEqual(warn, warnings[0].Seconds, 0.1);
            Assert.IsTrue(sim.State.StallWarned);

            SimTestKit.RemoveCart(sim, "outbound.0"); // 트럭이 실어 간 셈
            Assert.Greater(SimTestKit.RunUntil(sim, () => sim.State.CartAt("outbound.0") != null, 2000), 0, SimTestKit.Dump(sim));
            Assert.IsFalse(sim.State.StallWarned);
            Assert.IsNull(sim.State.StallReason);
            Assert.Less(sim.State.SinceProgress, warn);
        }

        [Test]
        public void NoStall_WhenNothingUnfinished()
        {
            var sim = SimTestKit.NewSim(_data);
            SimTestKit.Run(sim, (int)System.Math.Ceiling(_data.Balance.Logistics.StallWarnSeconds * 1.5 / Dt));
            Assert.IsFalse(sim.State.StallWarned);
        }
    }
}
