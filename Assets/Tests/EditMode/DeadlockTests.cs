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

        /// <summary>
        /// 가공 직원이 실은 찬 자재 대차 (채운 직원이 배달하는 교체 순서는 M1.8R부터 자재 → 가공 구간에만 남았다).
        /// 가공 투입 자리에는 기본 빈 대차가 있다.
        /// </summary>
        Cart FullMaterialCart(Simulation sim, Worker w)
        {
            var c = SimTestKit.PutCart(sim, "material.cart", 4, "cut", closed: true);
            c.FilledBy = w.Id;
            return c;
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
        public void ReturnEmpty_ToOutputFirst_ThenOutboundCell_NeverMaterialSpot()
        {
            // M1.10R: 자재 적재 자리는 싣는 동안만 쓴다 (빈 대차가 서 있으면 자재 싣기가 막힘). 완료 자리가 다 차면 출고 빈 칸으로.
            var sim = SimTestKit.NewSim(_data);
            var ctx = sim.Context;
            SimTestKit.RemoveCart(sim, "material.cart");
            SimTestKit.RemoveCart(sim, "st_cut.out");
            Assert.AreEqual("st_cut.out", Logistics.ReturnTarget(sim.State, ctx).Id);
            SimTestKit.PutCart(sim, "st_cut.out", 0, null);
            var t = Logistics.ReturnTarget(sim.State, ctx);
            Assert.IsNotNull(t);
            Assert.AreEqual(SpotKind.Outbound, t.Kind);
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
    
        // ───────────── M1.8R 당겨 오기 (공정 사이): 다음 공정이 빈 대차를 끌고 가서 앞 공정 완료 자리에서 맞바꾼다 ─────────────

        [Test]
        public void Fetch_SwapAtSource_Order_AndOutputEmptyOnlyAFewSeconds()
        {
            var sim = SimTestKit.NewSim(_data);
            sim.State.Multitask = false;
            var edge = SimTestKit.PlaceWorker(sim, "st_edge");
            var full = SimTestKit.PutCart(sim, "st_cut.out", 4, "edge", closed: true);
            var empty = sim.State.CartAt("st_edge.in");
            var outPos = sim.Spots.Get("st_cut.out").Pos;
            var order = new List<string>();
            double vacant = 0;
            Assert.Greater(SimTestKit.RunUntil(sim, () =>
            {
                if (sim.State.CartAt("st_cut.out") == null) vacant += Dt;
                if (order.Count == 0 && empty.Parked) { order.Add("empty parked"); Assert.LessOrEqual(Cheb(empty.ParkPos, outPos), 1, "빈 대차는 완료 자리 옆 칸"); }
                if (order.Count == 1 && full.HaulerId == edge.Id) order.Add("full out");
                if (order.Count == 2 && empty.SpotId == "st_cut.out") order.Add("empty in");
                if (order.Count == 3 && full.SpotId == "st_edge.in") order.Add("full placed");
                return order.Count == 4 && edge.IsWorkingAt("st_edge");
            }, 3000), 0, string.Join(",", order) + "\n" + SimTestKit.Dump(sim));
            Assert.LessOrEqual(vacant, 5.0, $"앞 공정 완료 자리는 맞바꾸는 몇 초만 빈다 ({vacant:F1}초)");
        }

        [Test]
        public void Fetch_NoInputCart_PullsFullOnly()
        {
            var sim = SimTestKit.NewSim(_data);
            sim.State.Multitask = false;
            var edge = SimTestKit.PlaceWorker(sim, "st_edge");
            var full = SimTestKit.PutCart(sim, "st_cut.out", 4, "edge", closed: true);
            SimTestKit.RemoveCart(sim, "st_edge.in");
            Assert.Greater(SimTestKit.RunUntil(sim, () => full.SpotId == "st_edge.in" && edge.Task == null, 2000), 0, SimTestKit.Dump(sim));
        }

        [Test]
        public void Fetch_NoTileBesideOutput_WaitsHoldingEmpty_ThenSwaps()
        {
            var sim = SimTestKit.NewSim(_data);
            sim.State.Multitask = false;
            var edge = SimTestKit.PlaceWorker(sim, "st_edge");
            var full = SimTestKit.PutCart(sim, "st_cut.out", 4, "edge", closed: true);
            var dummies = new List<Cart>();
            for (int y = 0; y < sim.Context.Map.Height; y++)
                for (int x = 0; x < sim.Context.Map.Width; x++)
                {
                    var p = new GridPos(x, y);
                    if (Logistics.IsFreeFloor(sim.State, sim.Context, p)) { dummies.Add(SimTestKit.ParkDummy(sim, p)); Logistics.RefreshCartBlocks(sim.State, sim.Context); }
                }
            Assert.Greater(SimTestKit.RunUntil(sim, () => edge.Task != null && edge.Task.Phase == HaulPhase.FetchHaulEmpty && !edge.Task.HasReturnPark, 1000), 0, SimTestKit.Dump(sim));
            SimTestKit.Run(sim, 100);
            Assert.AreEqual("st_cut.out", full.SpotId, "세울 칸이 없으면 빈 대차를 끈 채 기다리고 찬 대차는 그대로");
            sim.State.Carts.Remove(dummies[dummies.Count / 2]);
            sim.State.Carts.Remove(dummies[dummies.Count / 3]);
            Assert.Greater(SimTestKit.RunUntil(sim, () => full.SpotId == "st_edge.in" && edge.Task == null, 6000), 0, SimTestKit.Dump(sim));
        }

        [Test]
        public void Fetch_OnlyOneTileBesideOutput_StillSwaps()
        {
            // 역할 고정 맞바꿈은 대기 칸 하나로 된다: 찬 대차를 잡은 채 세워 둔 빈 대차를 완료 자리로 밀어 넣는다
            var sim = SimTestKit.NewSim(_data);
            sim.State.Multitask = false;
            var edge = SimTestKit.PlaceWorker(sim, "st_edge");
            var full = SimTestKit.PutCart(sim, "st_cut.out", 4, "edge", closed: true);
            var empty = sim.State.CartAt("st_edge.in");
            // 완료 자리 주변(대각선 포함)과 먼 바닥을 모두 막고, 가장 가까운 한 칸만 남긴다
            var outPos = sim.Spots.Get("st_cut.out").Pos;
            // 붙은 칸 중 하나를 남기고, 나머지 바닥은 길을 끊지 않는 한 모두 막는다
            GridPos? keep = null;
            for (int d = 0; d < 4 && keep == null; d++)
            {
                var n = new GridPos(outPos.X + (d == 0 ? 1 : d == 1 ? -1 : 0), outPos.Y + (d == 2 ? 1 : d == 3 ? -1 : 0));
                if (Logistics.IsFreeFloor(sim.State, sim.Context, n)) keep = n;
            }
            Assert.IsNotNull(keep);
            var map = sim.Context.Map;
            var dist = new int[map.Width * map.Height];
            var edgeInPos = sim.Spots.Get("st_edge.in").Pos;
            for (int y = 0; y < sim.Context.Map.Height; y++)
                for (int x = 0; x < sim.Context.Map.Width; x++)
                {
                    var p = new GridPos(x, y);
                    if (p.Equals(keep.Value) || !Logistics.IsFreeFloor(sim.State, sim.Context, p)) continue;
                    SimTestKit.ParkDummy(sim, p);
                    Logistics.RefreshCartBlocks(sim.State, sim.Context);
                    // 엣지 직원이 빈 투입 대차를 잡은 자리(엣지 투입 칸)에서 남길 칸까지 길이 끊기면 그 칸은 막지 않는다
                    Logistics.DistanceMap(map, edgeInPos, dist);
                    if (!Logistics.IsFreeFloor(sim.State, sim.Context, keep.Value) || dist[keep.Value.Y * map.Width + keep.Value.X] == int.MaxValue)
                    {
                        sim.State.Carts.RemoveAt(sim.State.Carts.Count - 1); // 남길 칸을 못 쓰게 만드는 칸은 비워 둔다
                        Logistics.RefreshCartBlocks(sim.State, sim.Context);
                    }
                }
            // 세울 칸 후보는 남긴 한 칸뿐 (닿을 수 있는지는 대차를 잡은 뒤 실제 실행으로 본다: 잡은 빈 대차 칸이 비어 길이 열린다)
            Assert.AreEqual(keep.Value, Logistics.ParkTileNear(sim.State, sim.Context, outPos, keep.Value), "세울 수 있는 칸은 하나뿐");
            Assert.Greater(SimTestKit.RunUntil(sim, () => full.SpotId == "st_edge.in", 3000), 0, SimTestKit.Dump(sim));
            Assert.AreEqual("st_cut.out", empty.SpotId, "빈 대차는 완료 자리에");
        }

        [Test]
        public void Blocked_ClearsWhenInputRunsOut()
        {
            var sim = SimTestKit.NewSim(_data);
            sim.State.Multitask = false;
            SimTestKit.PlaceWorker(sim, "st_cut");
            SimTestKit.RemoveCart(sim, "st_cut.out");
            var raw = SimTestKit.PutOnInput(sim, "st_cut", 1);
            SimTestKit.Run(sim, 2);
            Assert.AreEqual(StationBlock.NoOutputCart, sim.State.Stations[0].Blocked);
            // 투입이 없어지면(디버그로 비움) 지나간 막힘 표시가 남지 않는다
            sim.State.CartAt("st_cut.in").Items.Clear();
            sim.State.Items.Remove(raw[0]);
            SimTestKit.Run(sim, 2);
            Assert.IsNull(sim.State.Stations[0].Blocked);
        }

        [Test]
        public void SecondOutputSpot_KeepsProducing_WhileFirstIsFetched()
        {
            var f = _data.Factory("tier1");
            f.Stations.First(st => st.Id == "st_cut").OutputCart2 = new GridPos(5, 3);
            f.Carts = f.Carts.Concat(new[] { new GridPos(5, 3) }).ToArray();
            var sim = SimTestKit.NewSim(_data);
            sim.State.Multitask = false;
            SimTestKit.PlaceWorker(sim, "st_cut");
            var full = SimTestKit.PutCart(sim, "st_cut.out", 4, "edge", closed: true);
            var raw = SimTestKit.PutOnInput(sim, "st_cut", 2);
            Assert.Greater(SimTestKit.RunUntil(sim, () => raw.All(it => it.StepIndex >= 1), 2000), 0, "첫 완료 대차가 가득 차도 두 번째 완료 대차에 계속 쌓는다\n" + SimTestKit.Dump(sim));
            Assert.AreEqual(2, sim.State.CartAt("st_cut.out2").Items.Count);
            Assert.AreEqual("st_cut.out", full.SpotId);
        }

        static int Cheb(GridPos a, GridPos b) => System.Math.Max(System.Math.Abs(a.X - b.X), System.Math.Abs(a.Y - b.Y));
    }
}
