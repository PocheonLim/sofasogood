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
            KeepOnlyCarts(sim, "st_cut.in", "st_cut.out", "st_edge.out", "st_asm.in", "st_pack.out");
            var raw = SimTestKit.PutOnInput(sim, "st_cut", 3);
            SimTestKit.PutCart(sim, "st_cut.out", 4, "edge", closed: true);
            SimTestKit.PlaceWorker(sim, "st_cut");
            SimTestKit.PlaceWorker(sim, "st_edge");
            // 엣지는 빈손으로 당겨 오고(투입 대차 없음) → 가공은 완료 대차가 없어 멈춘다
            Assert.Greater(SimTestKit.RunUntil(sim, () => sim.State.CartAt("st_edge.in") != null && sim.State.CartAt("st_cut.out") == null, 2000), 0, SimTestKit.Dump(sim));
            Assert.AreEqual(3, raw.Count(it => it.StepIndex == 0), "완료 대차가 없으니 가공하지 않는다");
            // 엣지 완료 대차를 조립으로 배달하며 치운 빈 대차가 가공 완료 자리로 돌아와 가공이 다시 돈다
            Assert.Greater(SimTestKit.RunUntil(sim, () => raw.All(it => it.StepIndex >= 1), 8000), 0, SimTestKit.Dump(sim));
        }

        /// <summary>엣지 직원이 채운 가공 완료 대차 (채운 직원 = 엣지 직원이라 그 직원이 배달한다).</summary>
        Cart FullCutCart(Simulation sim, Worker w)
        {
            var c = SimTestKit.PutCart(sim, "st_cut.out", 4, "edge", closed: true);
            c.FilledBy = w.Id;
            return c;
        }

        [Test]
        public void Case2_EmptyVanishedWhileParked_PlacesFullDirectly()
        {
            var sim = SimTestKit.NewSim(_data);
            sim.State.Multitask = false;
            var w = SimTestKit.PlaceWorker(sim, "st_edge");
            var full = FullCutCart(sim, w);
            Assert.Greater(SimTestKit.RunUntil(sim, () => full.Parked, 600), 0, SimTestKit.Dump(sim));
            SimTestKit.RemoveCart(sim, "st_edge.in"); // 디버그 조작: 치우러 갈 빈 대차가 사라짐
            Assert.Greater(SimTestKit.RunUntil(sim, () => full.SpotId == "st_edge.in" && w.Task == null, 1000), 0, SimTestKit.Dump(sim));
        }

        [Test]
        public void Case2_ReturnSpotTaken_EmptyGoesToAlternative()
        {
            var sim = SimTestKit.NewSim(_data);
            sim.State.Multitask = false;
            var w = SimTestKit.PlaceWorker(sim, "st_edge");
            var full = FullCutCart(sim, w);
            var empty = sim.State.CartAt("st_edge.in");
            SimTestKit.RemoveCart(sim, "st_pack.out");
            Assert.Greater(SimTestKit.RunUntil(sim, () => w.Task != null && w.Task.Phase == HaulPhase.HaulEmpty && w.Task.ReturnSpot != null, 1000), 0, SimTestKit.Dump(sim));
            string first = w.Task.ReturnSpot;
            Assert.AreEqual("st_cut.out", first, "반납 자리: 대차가 필요한 완료 자리가 없으면 찬 대차를 가져온 자리 (M1.6R)");
            SimTestKit.PutCart(sim, first, 0, null); // 디버그 조작: 그 자리를 다른 대차가 차지
            Assert.Greater(SimTestKit.RunUntil(sim, () => empty.HaulerId < 0, 1500), 0, SimTestKit.Dump(sim));
            Assert.AreNotEqual(first, empty.SpotId);
            Assert.Greater(SimTestKit.RunUntil(sim, () => full.SpotId == "st_edge.in", 1500), 0, SimTestKit.Dump(sim));
        }

        [Test]
        public void Case2_NoSpotForEmpty_ParksItOnFloor_ThenFullPlaced()
        {
            var sim = SimTestKit.NewSim(_data);
            sim.State.Multitask = false;
            var w = SimTestKit.PlaceWorker(sim, "st_edge");
            var full = FullCutCart(sim, w);
            var empty = sim.State.CartAt("st_edge.in");
            // 빈 대차를 놓을 수 있는 자리를 모두 채운다 (가공 완료 자리는 찬 대차를 떼면 빈다 → 그것도 막는다)
            foreach (var sp in sim.Spots.All)
                if (sp.HoldsCart && sim.State.CartAt(sp.Id) == null) SimTestKit.PutCart(sim, sp.Id, 1, null);
            Assert.Greater(SimTestKit.RunUntil(sim, () => full.HaulerId == w.Id, 600), 0, SimTestKit.Dump(sim));
            SimTestKit.PutCart(sim, "st_cut.out", 1, null);
            Assert.Greater(SimTestKit.RunUntil(sim, () => full.SpotId == "st_edge.in" && w.Task == null, 2000), 0, SimTestKit.Dump(sim));
            Assert.IsTrue(empty.Parked, "놓을 자리가 없는 빈 대차는 바닥 칸에 세운다\n" + SimTestKit.Dump(sim));
            // 자리가 생기면 세운 빈 대차도 반납된다
            SimTestKit.RemoveCart(sim, "st_cut.out");
            sim.State.Multitask = true;
            Assert.Greater(SimTestKit.RunUntil(sim, () => empty.SpotId != null, 3000), 0, SimTestKit.Dump(sim));
        }

        [Test]
        public void SwapOrder_ParkBeside_ClearEmpty_PlaceFull_ThenWork()
        {
            var sim = SimTestKit.NewSim(_data);
            sim.State.Multitask = false;
            var w = SimTestKit.PlaceWorker(sim, "st_edge");
            var full = FullCutCart(sim, w);
            var empty = sim.State.CartAt("st_edge.in");
            var inPos = sim.Spots.Get("st_edge.in").Pos;
            var order = new List<string>();
            GridPos parkedAt = default;
            Assert.Greater(SimTestKit.RunUntil(sim, () =>
            {
                if (full.Parked && order.Count == 0) { order.Add("park"); parkedAt = full.ParkPos; }
                if (order.Count == 1 && empty.HaulerId < 0 && empty.SpotId != "st_edge.in" && empty.SpotId != null) order.Add("empty:" + empty.SpotId);
                if (order.Count == 2 && full.SpotId == "st_edge.in") order.Add("place");
                return order.Count == 3 && w.IsWorkingAt("st_edge");
            }, 3000), 0, string.Join(",", order) + "\n" + SimTestKit.Dump(sim));
            Assert.AreEqual("park", order[0]);
            Assert.AreEqual("empty:st_cut.out", order[1], "빈 대차는 반납 자리(비게 된 가공 완료 자리)로");
            Assert.LessOrEqual(System.Math.Max(System.Math.Abs(parkedAt.X - inPos.X), System.Math.Abs(parkedAt.Y - inPos.Y)), 1, "투입 자리 옆 칸에 세운다");
        }

        [Test]
        public void NoTileBesideInput_ParksAtNearestFreeFloor()
        {
            var sim = SimTestKit.NewSim(_data);
            sim.State.Multitask = false;
            var w = SimTestKit.PlaceWorker(sim, "st_edge");
            var full = FullCutCart(sim, w);
            var inPos = sim.Spots.Get("st_edge.in").Pos;
            for (int dx = -1; dx <= 1; dx++)
                for (int dy = -1; dy <= 1; dy++)
                {
                    var p = new GridPos(inPos.X + dx, inPos.Y + dy);
                    if (Logistics.IsFreeFloor(sim.State, sim.Context, p)) SimTestKit.ParkDummy(sim, p);
                }
            Assert.IsNull(FirstBeside(sim, inPos), "옆 칸이 모두 막혔다");
            GridPos parkedAt = default;
            Assert.Greater(SimTestKit.RunUntil(sim, () => { if (full.Parked) parkedAt = full.ParkPos; return full.SpotId == "st_edge.in" && w.Task == null; }, 3000), 0, SimTestKit.Dump(sim));
            Assert.Greater(System.Math.Abs(parkedAt.X - inPos.X) + System.Math.Abs(parkedAt.Y - inPos.Y), 1, "대체: 가장 가까운 빈 바닥 칸");
        }

        [Test]
        public void NoFreeFloorAtAll_WaitsHoldingFull_ThenParksWhenTileFrees()
        {
            var sim = SimTestKit.NewSim(_data);
            sim.State.Multitask = false;
            var w = SimTestKit.PlaceWorker(sim, "st_edge");
            var full = FullCutCart(sim, w);
            var dummies = new List<Cart>();
            for (int y = 0; y < sim.Context.Map.Height; y++)
                for (int x = 0; x < sim.Context.Map.Width; x++)
                {
                    var p = new GridPos(x, y);
                    if (Logistics.IsFreeFloor(sim.State, sim.Context, p)) dummies.Add(SimTestKit.ParkDummy(sim, p));
                }
            Assert.Greater(SimTestKit.RunUntil(sim, () => w.Task != null && w.Task.Phase == HaulPhase.WaitPark, 1000), 0, SimTestKit.Dump(sim));
            Assert.AreEqual(w.Id, full.HaulerId, "끈 채 기다린다");
            Assert.AreEqual(StallReasons.NoFreeSpot, Logistics.StallReason(sim.State, sim.Context));
            sim.State.Carts.Remove(dummies[dummies.Count / 2]);
            Assert.Greater(SimTestKit.RunUntil(sim, () => full.SpotId == "st_edge.in" && w.Task == null, 4000), 0, SimTestKit.Dump(sim));
        }

        static GridPos? FirstBeside(Simulation sim, GridPos p)
        {
            for (int dx = -1; dx <= 1; dx++)
                for (int dy = -1; dy <= 1; dy++)
                {
                    var n = new GridPos(p.X + dx, p.Y + dy);
                    if ((dx != 0 || dy != 0) && Logistics.IsFreeFloor(sim.State, sim.Context, n)) return n;
                }
            return null;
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
            SimTestKit.Run(sim, 40);
            Assert.AreEqual(2, sim.State.CartAt("st_cut.in").Items.Count, "완료 대차가 없으면 가공은 꺼내지 않는다");
            Assert.IsTrue(Logistics.NeedsOutputCart(sim.State, sim.Context, 0), "가공 완료 자리가 대차를 먼저 받는다");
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
