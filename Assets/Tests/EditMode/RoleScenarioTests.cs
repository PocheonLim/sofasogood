using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using SofaSoGood.Core.Data;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Sim;
using SofaSoGood.Core.Systems;

namespace SofaSoGood.Tests
{
    /// <summary>
    /// 역할 고정 동작 시나리오 (M1.9R): 수치 대신 장면이 그대로 일어나는지 본다.
    /// 모든 시나리오에서 매 스텝 불변 조건(RoleInvariants)을 확인한다.
    /// </summary>
    public class RoleScenarioTests
    {
        DataSet _data;

        [SetUp]
        public void SetUp() => _data = TestData.Load();

        /// <summary>기본 시작 4명(가공·엣지·조립·포장 1명씩)으로 새 게임. extra 담당을 더 붙일 수 있다.</summary>
        Simulation NewGame(params string[] extra)
        {
            var s = Simulation.NewGame(_data, 1);
            var sim = new Simulation(_data, s) { AllowDebug = true };
            foreach (var a in extra) LogisticsSoakTests.AddWorker(sim, _data, a);
            return sim;
        }

        static Worker Of(Simulation sim, string assignment, int nth = 0) => sim.State.Workers.Where(w => w.Assignment == assignment).ElementAt(nth);

        static int Cheb(GridPos a, GridPos b) => System.Math.Max(System.Math.Abs(a.X - b.X), System.Math.Abs(a.Y - b.Y));

        /// <summary>불변 조건을 확인하며 cond가 참이 될 때까지 돌린다. 못 하면 실패.</summary>
        static void RunUntil(Simulation sim, RoleInvariants inv, System.Func<bool> cond, double maxSeconds, string what)
        {
            int steps = (int)(maxSeconds / sim.Data.Config.SimStep);
            for (int i = 0; i < steps; i++)
            {
                if (cond()) return;
                sim.Step(sim.Data.Config.SimStep);
                inv.Check();
            }
            Assert.Fail($"{what}: {maxSeconds}초 안에 일어나지 않음\n{SimTestKit.Dump(sim)}");
        }

        [Test]
        public void S1_MaterialOnly_CutLoads_EdgeWaitsBesideCutOutput_SwapsAtTwo_CutNeverStops_AsmRests()
        {
            var sim = NewGame();
            var s = sim.State;
            var inv = new RoleInvariants(sim);
            sim.Enqueue(new DebugAddMaterialCommand("nightstand", 8, 20, -1));
            var cut = Of(sim, "st_cut");
            var edge = Of(sim, "st_edge");
            var asm = Of(sim, "st_asm");
            var cutIn = s.CartAt("st_cut.in");
            var edgeEmpty = s.CartAt("st_edge.in");
            var cutOutPos = sim.Spots.Get("st_cut.out").Pos;

            // 가공: 빈 투입 대차를 자재 적재 자리로 끌고 가서 싣는다
            RunUntil(sim, inv, () => cut.Task != null && cut.Task.Kind == HaulKind.Restock, 2, "가공이 자재 싣기를 시작");
            RunUntil(sim, inv, () => cutIn.SpotId == "material.cart" && cutIn.Items.Count == 4, 30, "가공 투입 대차에 자재 4개 (cartCap raw)");
            RunUntil(sim, inv, () => cutIn.SpotId == "st_cut.in" && s.Stations[0].Current >= 0, 30, "실은 대차를 투입 자리로 가져와 가공 시작");

            // 조립은 앞 공정(엣지)에 아무것도 없으니 자기 자리에서 쉰다
            Assert.IsNull(asm.Task, "조립은 쉰다");

            // 엣지: 빈 대차를 가공 완료 자리 옆 대기 칸에 세우고 기다린다
            RunUntil(sim, inv, () => edge.Task != null && edge.Task.Phase == HaulPhase.FetchWait, 30, "엣지가 대기 칸에서 기다림");
            Assert.IsTrue(edgeEmpty.Parked && Cheb(edgeEmpty.ParkPos, cutOutPos) == 1, "엣지 빈 대차가 가공 완료 자리 옆에 세워짐");
            Assert.Less(Logistics.OutCount(s, sim.Context, 0), 2);

            // 완료품 2개가 되면 맞바꿔 가져간다. 그 동안 가공은 멈추지 않는다 (완료 자리가 비는 건 맞바꾸는 순간뿐)
            double vacant = 0, cutIdle = 0;
            var cutOutCartBefore = s.CartAt("st_cut.out");
            RunUntil(sim, inv, () =>
            {
                if (s.CartAt("st_cut.out") == null) vacant += sim.Data.Config.SimStep;
                if (s.Stations[0].Current < 0 && s.CartAt("st_cut.in")?.Items.Count > 0) cutIdle += sim.Data.Config.SimStep;
                return s.CartAt("st_edge.in") == cutOutCartBefore && s.Stations[1].Current >= 0;
            }, 60, "엣지가 찬 대차를 가져와 엣지 작업 시작");
            Assert.AreEqual(edgeEmpty, s.CartAt("st_cut.out"), "엣지가 끌고 온 빈 대차가 가공 완료 자리에 들어감");
            Assert.GreaterOrEqual(cutOutCartBefore.Items.Count + (s.Stations[1].Current >= 0 ? 1 : 0), 2, "2개 이상 쌓였을 때 가져감");
            Assert.LessOrEqual(vacant, 5.0, "가공 완료 자리가 빈 시간");
            Assert.LessOrEqual(cutIdle, 5.0, "가공이 투입이 있는데 쉰 시간");
        }

        [Test]
        public void S2_EdgeHasTwoDoneTwoLeft_AsmFetchesTwo_EdgeKeepsWorking()
        {
            var sim = NewGame();
            var s = sim.State;
            var edgeOut = SimTestKit.PutCart(sim, "st_edge.out", 2, "assemble");
            SimTestKit.PutOnInput(sim, "st_edge", 2);
            var asmEmpty = s.CartAt("st_asm.in");
            var edge = Of(sim, "st_edge");
            var asm = Of(sim, "st_asm");
            var inv = new RoleInvariants(sim);
            int edgeLeft = 0;
            RunUntil(sim, inv, () =>
            {
                // 엣지 담당은 자기 투입에 일감이 있는 동안 자리를 지킨다
                if (WorkerSystem.InputCount(s, sim.Spots, 1) > 0 && edge.Task != null) edgeLeft++;
                return s.CartAt("st_asm.in") == edgeOut && s.Stations[2].Current >= 0;
            }, 60, "조립이 끝난 2개를 가져와 조립 시작");
            Assert.AreEqual(asmEmpty, s.CartAt("st_edge.out"), "조립이 끌고 온 빈 대차가 엣지 완료 자리에 들어감");
            Assert.AreEqual(0, edgeLeft, "엣지는 계속 작업");
            Assert.IsTrue(s.Stations[1].Current >= 0 || WorkerSystem.InputCount(s, sim.Spots, 1) < 2, "엣지가 남은 것을 계속 처리");
            RunUntil(sim, inv, () =>
            {
                if (WorkerSystem.InputCount(s, sim.Spots, 1) > 0 && edge.Task != null) edgeLeft++;
                return s.Items.All(it => it.StepIndex >= 2);
            }, 60, "엣지가 남은 2개도 끝냄");
            Assert.AreEqual(0, edgeLeft, "엣지는 끝까지 자리를 지킨다");
        }

        [Test]
        public void S3_LargeFurniture_TwoAssemblersCarryTogether_PackTakesIt()
        {
            var sim = NewGame("st_asm");
            var s = sim.State;
            var item = SimTestKit.PutOnInput(sim, "st_asm", 1, "bed_headboard")[0];
            var a1 = Of(sim, "st_asm", 0);
            var a2 = Of(sim, "st_asm", 1);
            var inv = new RoleInvariants(sim);
            RunUntil(sim, inv, () => item.State == ItemState.Carried, 60, "조립 완료품을 들기 시작");
            Assert.IsNotNull(a1.Task);
            Assert.IsNotNull(a2.Task);
            Assert.AreEqual(HaulKind.CarryOut, a1.Task.Kind);
            Assert.AreEqual(HaulKind.CarryOut, a2.Task.Kind);
            Assert.AreEqual(item.Id, a1.Task.ItemId);
            Assert.AreEqual(item.Id, a2.Task.ItemId);
            Assert.IsTrue(a1.Task.Phase == HaulPhase.PairFollow ^ a2.Task.Phase == HaulPhase.PairFollow, "한 명이 앞, 한 명이 함께 든다");
            Assert.AreEqual(-1, s.Stations[2].Current, "들었으면 작업대가 빈다");
            int carried = 0;
            RunUntil(sim, inv, () =>
            {
                if (item.State == ItemState.Carried) carried++;
                return item.State == ItemState.OnDropSpot;
            }, 30, "내려놓는 자리에 내려놓음");
            Assert.Greater(carried * sim.Data.Config.SimStep, 0.5, "들고 걸어간다 (순간 이동 없음)");
            var pack = Of(sim, "st_pack");
            RunUntil(sim, inv, () => item.State == ItemState.InProcess && item.Location == "st_pack", 30, "포장이 들어 와서 포장 시작");
            RunUntil(sim, inv, () => item.Location != null && item.Location.StartsWith("cart.") && s.CartAt("st_pack.out")?.Items.Contains(item.Id) == true, 30, "포장 완료 대차에 쌓음");
        }

        [Test]
        public void AsmDropsFull_AssemblerDoesNotHoldItem_AndDoesNotStartNext()
        {
            var sim = NewGame();
            var s = sim.State;
            foreach (var sp in sim.Spots.StationDrops[2])
            {
                var it = SimTestKit.PutOnInput(sim, "st_pack", 1)[0];
                // PutOnInput(포장)은 내려놓는 자리에 놓는다. 포장 담당을 빼서 그대로 둔다
            }
            s.Workers.Remove(Of(sim, "st_pack"));
            var items = SimTestKit.PutOnInput(sim, "st_asm", 2);
            var asm = Of(sim, "st_asm");
            var inv = new RoleInvariants(sim);
            RunUntil(sim, inv, () => s.Stations[2].Current >= 0 && s.Stations[2].Progress >= 1, 60, "첫 조립 완료");
            SimTestKit.Run(sim, 200);
            inv.Check();
            Assert.AreEqual(StationBlock.DropFull, s.Stations[2].Blocked);
            Assert.IsTrue(asm.Task == null, "들고 기다리지 않는다");
            Assert.AreEqual(ItemState.InProcess, items[0].State, "완료품은 작업대 위에 남는다");
            Assert.AreEqual(1, WorkerSystem.InputCount(s, sim.Spots, 2), "다음 조립을 시작하지 않는다");
        }

        [Test]
        public void Layout_AllWorkSpotsConnected_WithCartsAtSpotsAndWaitTiles()
        {
            var sim = NewGame();
            var s = sim.State;
            var ctx = sim.Context;
            Logistics.RefreshCartBlocks(s, ctx);
            Assert.IsTrue(Logistics.KeyTilesConnected(s, ctx), "시작 배치");
            // 자재 적재 자리에 대차, 가공·엣지 완료 자리 옆 대기 칸마다 빈 대차를 세워도 길이 남는다
            SimTestKit.PutCart(sim, "material.cart", 0, "cut");
            foreach (var id in new[] { "st_cut.out", "st_edge.out" })
            {
                var p = Logistics.ParkTileNear(s, ctx, sim.Spots.Get(id).Pos);
                Assert.IsTrue(p.HasValue, id + " 옆 대기 칸");
                SimTestKit.ParkDummy(sim, p.Value);
                Logistics.RefreshCartBlocks(s, ctx);
                Assert.IsTrue(Logistics.KeyTilesConnected(s, ctx), id + " 대기 칸에 세운 뒤");
            }
            // 모든 작업 자리 쌍 사이에 경로가 있다
            var f = sim.Factory;
            var tiles = f.Stations.SelectMany(st => st.OperatorSpots).Concat(f.MaterialIn.WorkSpots).Concat(f.Outbound.WorkSpots).ToList();
            var path = new List<GridPos>();
            foreach (var a in tiles)
                foreach (var b in tiles)
                    Assert.IsTrue(ctx.PathFinder.FindPath(a, b, path), $"{a} → {b}");
        }
    }

    /// <summary>
    /// 역할 고정 불변 조건 (매 스텝): 직원은 자기 역할 일만 한다 / 아이템 위치는 손(직원)이나 대차를 거쳐서만 바뀐다 /
    /// 직원 경로가 세워진 대차 칸을 지나지 않는다.
    /// </summary>
    public sealed class RoleInvariants
    {
        readonly Simulation _sim;
        readonly Dictionary<int, string> _loc = new Dictionary<int, string>();

        /// <summary>지금 상태를 기준으로 시작한다.</summary>
        public RoleInvariants(Simulation sim)
        {
            _sim = sim;
            foreach (var it in sim.State.Items) _loc[it.Id] = it.Location;
        }

        enum K { None, Pallet, Cart, Station, Worker, Drop, Floor, Other }

        K Kind(string loc)
        {
            if (loc == null) return K.None;
            if (loc.StartsWith("cart.")) return K.Cart;
            if (loc.StartsWith("worker.")) return K.Worker;
            foreach (var st in _sim.State.Stations) if (st.Id == loc) return K.Station;
            var sp = _sim.Spots.Get(loc);
            if (sp == null) return K.Other;
            switch (sp.Kind)
            {
                case SpotKind.Pallet: return K.Pallet;
                case SpotKind.Drop: return K.Drop;
                case SpotKind.Outbound: return K.Floor;
                default: return K.Other;
            }
        }

        static readonly HashSet<(K, K)> Allowed = new HashSet<(K, K)>
        {
            (K.Pallet, K.Cart), (K.Cart, K.Station), (K.Station, K.Cart), (K.Station, K.Worker), (K.Worker, K.Drop),
            (K.Drop, K.Worker), (K.Worker, K.Station), (K.Cart, K.Floor), (K.Floor, K.None), (K.Cart, K.None),
        };

        /// <summary>세 조건을 확인한다. 어기면 실패.</summary>
        public void Check()
        {
            var s = _sim.State;
            var ctx = _sim.Context;
            foreach (var it in s.Items)
            {
                _loc.TryGetValue(it.Id, out var prev);
                if (!_loc.ContainsKey(it.Id)) { _loc[it.Id] = it.Location; continue; }
                if (prev != it.Location)
                {
                    var pair = (Kind(prev), Kind(it.Location));
                    Assert.IsTrue(Allowed.Contains(pair), $"아이템 {it.Id} 위치가 {prev} → {it.Location} 로 바뀜 (손·대차를 거치지 않음)");
                    _loc[it.Id] = it.Location;
                }
            }
            var blocked = new HashSet<GridPos>();
            foreach (var c in s.Carts)
            {
                if (c.HaulerId >= 0) continue;
                if (c.Parked) blocked.Add(c.ParkPos);
                else if (c.SpotId != null) blocked.Add(_sim.Spots.Get(c.SpotId).Pos);
            }
            foreach (var w in s.Workers)
            {
                var here = w.Tile;
                foreach (var p in w.Path)
                    Assert.IsFalse(!p.Equals(here) && blocked.Contains(p), $"{w.Name}({w.Assignment}) 경로가 세워진 대차 칸 {p}을 지남");
                CheckRole(s, ctx, w);
            }
        }

        void CheckRole(GameState s, StepContext ctx, Worker w)
        {
            var t = w.Task;
            string a = w.Assignment;
            if (w.State == WorkerState.Working && w.TargetStation != null)
                Assert.AreEqual(a, w.TargetStation, $"{w.Name}({a})가 다른 공정에서 작업");
            if (t == null) return;
            if (a == Worker.LogisticsAssignment)
            {
                Assert.IsTrue(t.Kind == HaulKind.Restock || t.Kind == HaulKind.Pull || t.Kind == HaulKind.MoveToOutbound || t.Kind == HaulKind.ReturnEmpty || t.Kind == HaulKind.Tidy,
                    $"물류 담당이 {t.Kind}");
                if (t.Kind == HaulKind.Pull) Assert.IsTrue(Logistics.Upstream(ctx, t.StationIndex) < 0, "물류 담당은 자재 쪽만 배달");
                return;
            }
            int own = WorkerOps.StationIndex(ctx.Factory, a);
            Assert.GreaterOrEqual(own, 0);
            string inId = ctx.Spots.StationIn[own]?.Id, outId = ctx.Spots.StationOut[own]?.Id;
            int up = Logistics.Upstream(ctx, own);
            string upOut = up >= 0 ? ctx.Spots.StationOut[up].Id : null;
            bool Mine(string id) => id != null && (id == inId || id == outId);
            bool ok = Mine(t.TargetSpot) || Mine(t.SourceSpot) || (t.ReturnSpot != null && t.ReturnSpot == inId)
                || ((t.Kind == HaulKind.Carry || t.Kind == HaulKind.CarryOut || t.Kind == HaulKind.PairCarry) && t.StationIndex == own)
                || (t.Kind == HaulKind.ReturnEmpty && upOut != null && t.TargetSpot == upOut);
            Assert.IsTrue(ok, $"{w.Name}({a})가 남의 일 {t.Kind} {t.SourceSpot}→{t.TargetSpot}");
            Assert.AreNotEqual(HaulKind.Tidy, t.Kind, "생산 직원은 정리를 하지 않는다");
            if (t.Kind == HaulKind.MoveToOutbound || t.Kind == HaulKind.Restock)
                Assert.IsFalse(Logistics.HasLogisticsWorker(s), $"물류 담당이 있는데 {a}가 {t.Kind}");
        }
    }
}
