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
    /// 담당 우선순위 동작 시나리오 (M1.9R·M1.10R): 수치 대신 장면이 그대로 일어나는지 본다.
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
            var s = SimTestKit.NewGame(_data, 1);
            var sim = new Simulation(_data, s) { AllowDebug = true };
            foreach (var a in extra) LogisticsSoakTests.AddWorker(sim, _data, a);
            return sim;
        }

        /// <summary>시작 직원 중 keep 담당만 남긴 새 게임.</summary>
        Simulation NewGameOnly(params string[] keep)
        {
            var sim = NewGame();
            sim.State.Workers.RemoveAll(w => !keep.Contains(w.Assignment));
            return sim;
        }

        /// <summary>모든 아이템이 출고 칸(바닥 더미 또는 대차째)에 있는지.</summary>
        static bool AllAtOutbound(Simulation sim)
        {
            var s = sim.State;
            if (s.Items.Count == 0) return false;
            foreach (var it in s.Items)
            {
                if (it.State == ItemState.OnFloor) continue;
                if (it.State == ItemState.OnCart)
                {
                    var c = s.Carts.First(x => x.Items.Contains(it.Id));
                    var sp = c.SpotId == null ? null : sim.Spots.Get(c.SpotId);
                    if (c.HaulerId < 0 && sp != null && sp.Kind == SpotKind.Outbound) continue;
                }
                return false;
            }
            return true;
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
        public void S1_MaterialOnly_CutLoads_EdgeWaitsBesideCutOutput_TakesWholeLot_CutNeverStops()
        {
            var sim = NewGame();
            var s = sim.State;
            var inv = new RoleInvariants(sim);
            sim.Enqueue(new DebugAddMaterialCommand("nightstand", 8, 20, -1));
            var cut = Of(sim, "st_cut");
            var edge = Of(sim, "st_edge");
            var cutIn = s.CartAt("st_cut.in");
            var edgeEmpty = s.CartAt("st_edge.in");
            var cutOutPos = sim.Spots.Get("st_cut.out").Pos;
            int cap = _data.Product("nightstand").CartCapFor("raw");

            // 가공: 가장 가까운 빈 대차를 파렛트 옆으로 끌고 가서 싣는다 (M2R: 가운데 투입 대차는 끌고 오지 않는다)
            RunUntil(sim, inv, () => SimTestKit.IsMaterialLoad(cut.Task), 2, "가공이 자재 싣기를 시작");
            var load = s.Cart(cut.Task.CartId);
            Assert.AreNotSame(cutIn, load, "가운데 투입 대차를 끌고 가지 않는다");
            RunUntil(sim, inv, () => load.HaulerId == cut.Id && load.Items.Count == cap, 30, $"실은 대차에 자재 {cap}개 (cartCap raw)");
            RunUntil(sim, inv, () => load.SpotId == "st_cut.in" && s.Stations[0].Current >= 0, 30, "실은 대차를 투입 자리로 가져와 가공 시작");

            // 엣지: 빈 대차를 가공 완료 자리 옆 대기 칸에 세우고 기다린다. M2R: 그 전에 가공 두 번째 자리에서 같이 가공할 수 있으면 돕는다 (놀지 않는다)
            RunUntil(sim, inv, () => (edge.Task != null && edge.Task.Phase == HaulPhase.FetchWait) || edge.TargetStation == "st_cut2", 30, "엣지가 대기 칸에서 기다리거나 가공을 도움");
            if (edge.Task != null && edge.Task.Phase == HaulPhase.FetchWait)
            {
                Assert.IsTrue(edgeEmpty.Parked && Cheb(edgeEmpty.ParkPos, cutOutPos) == 1, "엣지 빈 대차가 가공 완료 자리 옆에 세워짐");
                Assert.Less(Logistics.OutCount(s, sim.Context, 0), 2);
            }

            // 8개 묶음이 다 되면 가져간다 (두 완료 대차에 나뉘었으면 한 대차에 모아서). 그 동안 가공은 멈추지 않는다
            double cutIdle = 0;
            int edgeGot = 0;
            RunUntil(sim, inv, () =>
            {
                if (s.Stations[0].Current < 0 && s.CartAt("st_cut.in")?.Items.Count > 0) cutIdle += sim.Data.Config.SimStep;
                var c = s.CartAt("st_edge.in");
                edgeGot = (c?.Items.Count ?? 0) + (s.Stations[1].Current >= 0 ? 1 : 0);
                return edgeGot > 0;
            }, 90, "엣지가 묶음을 가져옴");
            Assert.AreEqual(8, edgeGot, "8개가 한 번에");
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
            RunUntil(sim, inv, () =>
            {
                if (WorkerSystem.InputCount(s, sim.Spots, 1) > 0 && edge.Task != null) edgeLeft++;
                return s.Items.All(it => it.StepIndex >= 2);
            }, 60, "엣지가 남은 2개도 끝냄");
            Assert.AreEqual(0, edgeLeft, "엣지는 끝까지 자리를 지킨다");
        }

        [Test]
        public void S3_LargeFurniture_TwoAssemblersFromBothSides_CarryTogether_PackTakesIt()
        {
            var sim = NewGame("st_asm");
            var s = sim.State;
            var item = SimTestKit.PutOnInput(sim, "st_asm", 1, "bed")[0];
            var a1 = Of(sim, "st_asm", 0);
            var a2 = Of(sim, "st_asm", 1);
            var inv = new RoleInvariants(sim);
            RunUntil(sim, inv, () => s.Stations[2].Current >= 0 && a1.IsWorkingAt("st_asm") && a2.IsWorkingAt("st_asm"), 30, "둘이 조립대에서 작업");
            var t1 = a1.Tile; var t2 = a2.Tile;
            Assert.AreEqual(t1.X, t2.X, "조립대를 사이에 두고 위·아래 (키패드 8과 2)");
            Assert.AreEqual(2, System.Math.Abs(t1.Y - t2.Y));
            var mid = new GridPos(t1.X, (t1.Y + t2.Y) / 2);
            Assert.IsFalse(sim.Context.Map.IsStaticWalkable(mid), "가운데는 조립대");
            RunUntil(sim, inv, () => item.State == ItemState.Carried, 60, "조립 완료품을 둘이 들기 시작");
            Assert.AreEqual(HaulKind.Lift, a1.Task.Kind);
            Assert.AreEqual(HaulKind.Lift, a2.Task.Kind);
            Assert.IsTrue(a1.Task.Phase == HaulPhase.PairFollow ^ a2.Task.Phase == HaulPhase.PairFollow, "한 명이 앞, 한 명이 반대편에서 함께 든다");
            var leader = a1.Task.Phase == HaulPhase.PairFollow ? a2 : a1;
            var follower = leader == a1 ? a2 : a1;
            Assert.AreEqual(new GridPos(mid.X, mid.Y - 1), leader.Tile, "앞사람은 물건 위 칸에서 출발");
            Assert.AreEqual(-1, s.Stations[2].Current, "들었으면 작업대가 빈다");
            int carried = 0;
            RunUntil(sim, inv, () =>
            {
                if (item.State == ItemState.Carried)
                {
                    carried++;
                    Assert.AreEqual(leader.X, follower.X, 1e-9, "들고 가는 동안 두 사람은 같은 열");
                    Assert.AreEqual(leader.Y + 2, follower.Y, 1e-9, "물건을 사이에 둔 모양 그대로");
                }
                Assert.AreNotEqual(ItemState.OnDropSpot, item.State, "포장대가 비었으면 중간에 내려놓지 않는다");
                return item.State == ItemState.InProcess && item.Location == "st_pack";
            }, 30, "둘이 바로 포장대에 올려 포장 시작");
            Assert.Greater(carried * sim.Data.Config.SimStep, 0.5, "들고 걸어간다 (순간 이동 없음)");
            RunUntil(sim, inv, () => item.State == ItemState.OnCart && s.CartAt("st_pack.out") != null && s.CartAt("st_pack.out").Items.Contains(item.Id), 30, "포장대 옆 대차에 모은다: 둘이 가까운 출고 칸에 바로 내려놓음");
        }

        [Test]
        public void S4_OneWorker_ProcessesOneOrderAlone_ToOutbound()
        {
            var sim = NewGameOnly("st_cut");
            var s = sim.State;
            Assert.AreEqual(1, s.Workers.Count);
            sim.Enqueue(new DebugAddMaterialCommand("nightstand", 8, 20, -1));
            var inv = new RoleInvariants(sim);
            var w = s.Workers[0];
            var worked = new HashSet<string>();
            RunUntil(sim, inv, () =>
            {
                if (w.State == WorkerState.Working && w.TargetStation != null) worked.Add(w.TargetStation);
                return AllAtOutbound(sim);
            }, 900, "직원 1명이 8개를 출고까지");
            CollectionAssert.AreEquivalent(new[] { "st_cut", "st_edge", "st_asm", "st_pack" }, worked, "네 공정을 혼자 다 했다");
        }

        [Test]
        public void S5a_GrabCartFromSideTowardTarget_PlacesWithoutWalkingAround()
        {
            // 키패드: 대차 7(가공 완료 자리), 목적지 8(엣지 투입 자리), 직원은 9(엣지 작업자 자리)
            // → 직원은 8에서 잡고 9로 걸어가며 대차를 8에 놓는다 (직원 2칸, 대차 1칸)
            // 침대 공장 배치는 가공과 엣지 사이가 넓다: 이 장면만 가공 완료 자리를 엣지 투입 자리 바로 왼쪽으로 옮긴다
            var edgeIn = _data.Factory("tier1").Stations[1].InputCart.Value;
            var f1 = _data.Factory("tier1");
            var oldOut = f1.Stations[0].OutputCart.Value;
            f1.Stations[0].OutputCart = new GridPos(edgeIn.X - 1, edgeIn.Y);
            for (int k = 0; k < f1.Carts.Length; k++) if (f1.Carts[k].Equals(oldOut)) f1.Carts[k] = f1.Stations[0].OutputCart.Value;
            var sim = SimTestKit.NewSim(_data);
            var s = sim.State;
            s.Multitask = false;
            SimTestKit.RemoveCart(sim, "st_edge.in");
            var full = SimTestKit.PutCart(sim, "st_cut.out", 2, "edge");
            var w = SimTestKit.PlaceWorker(sim, "st_edge");
            var p7 = sim.Spots.Get("st_cut.out").Pos;
            var p8 = sim.Spots.Get("st_edge.in").Pos;
            var p9 = w.Tile;
            Assert.AreEqual(new GridPos(p7.X + 1, p7.Y), p8);
            Assert.AreEqual(new GridPos(p8.X + 1, p8.Y), p9);
            var inv = new RoleInvariants(sim);
            var tiles = new List<GridPos> { w.Tile };
            GridPos grabAt = default;
            RunUntil(sim, inv, () =>
            {
                if (!w.Tile.Equals(tiles[tiles.Count - 1])) tiles.Add(w.Tile);
                if (full.HaulerId == w.Id && grabAt.Equals(default(GridPos))) grabAt = w.Tile;
                return full.SpotId == "st_edge.in";
            }, 20, "찬 대차를 엣지 투입 자리에 놓음");
            Assert.AreEqual(p8, grabAt, "대차 옆 칸 중 목적지 쪽(8)에서 잡는다");
            Assert.AreEqual(p9, w.Tile, "놓을 때 직원은 목적지 한 칸 앞(9)");
            Assert.AreEqual(2, tiles.Count - 1, "직원 이동 칸 수 (9→8→9): " + string.Join(" ", tiles));
        }

        [Test]
        public void S5b_PickItemFromSideTowardTable_NoDetour()
        {
            // 키패드: 물건 5(포장대 바로 옆 내려놓는 자리), 왼쪽 4가 포장대, 직원 7(포장 작업자 자리)
            // → 8에서 집고 포장대 옆 7로 돌아와 작업. 다른 쪽으로 돌지 않는다
            var sim = SimTestKit.NewSim(_data);
            var s = sim.State;
            s.Multitask = false;
            var w = SimTestKit.PlaceWorker(sim, "st_pack");
            var table = sim.Factory.Stations[3].Pos;
            var p7 = w.Tile;
            var p5 = new GridPos(table.X + 1, table.Y);
            var p8 = new GridPos(p5.X, p5.Y - 1);
            Assert.AreEqual(new GridPos(table.X, table.Y - 1), p7, "직원 7은 포장대 4 바로 위");
            var dropId = sim.Spots.At(p5).Id;
            var item = new Item { Id = s.NextItemId++, OrderId = -1, ProductId = "nightstand", StepIndex = 3, PickupDay = 10, State = ItemState.OnDropSpot, Location = dropId };
            s.Items.Add(item);
            s.Drop(dropId).Items.Add(item.Id);
            var inv = new RoleInvariants(sim);
            var tiles = new List<GridPos> { w.Tile };
            GridPos pickAt = default;
            RunUntil(sim, inv, () =>
            {
                if (!w.Tile.Equals(tiles[tiles.Count - 1])) tiles.Add(w.Tile);
                if (item.State == ItemState.Carried && pickAt.Equals(default(GridPos))) pickAt = w.Tile;
                return item.State == ItemState.InProcess;
            }, 20, "포장 시작");
            Assert.AreEqual(p8, pickAt, "물건 옆 칸 중 8에서 집는다");
            Assert.AreEqual(p7, w.Tile, "포장대 옆 7에서 작업");
            Assert.AreEqual(2, tiles.Count - 1, "직원 이동 칸 수 (옆 칸 8까지 갔다 옴): " + string.Join(" ", tiles));
        }

        [Test]
        public void S6_NoAssembler_OthersContinueInProcessOrder_ThroughAssembly()
        {
            var sim = NewGameOnly("st_cut", "st_edge", "st_pack");
            var s = sim.State;
            sim.Enqueue(new DebugAddMaterialCommand("nightstand", 8, 20, -1));
            var inv = new RoleInvariants(sim);
            var asmBy = new HashSet<string>();
            RunUntil(sim, inv, () =>
            {
                foreach (var w in s.Workers) if (w.IsWorkingAt("st_asm")) asmBy.Add(w.Assignment);
                return AllAtOutbound(sim);
            }, 600, "조립 담당 없이 8개를 출고까지");
            Assert.IsNotEmpty(asmBy, "다른 담당이 조립을 했다");
        }

        [Test]
        public void AsmDropsFull_AssemblerDoesNotHoldItem_AndDoesNotStartNext()
        {
            var sim = NewGame();
            var s = sim.State;
            s.Multitask = false; // 다른 직원이 포장을 돕지 않게
            // 내려놓는 자리마다 assembledStackCap개까지 채운다 (포장 담당을 빼서 그대로 둔다)
            int cap = sim.Data.Product("nightstand").AssembledStackCap;
            foreach (var sp in sim.Spots.StationDrops[2])
                for (int k = 0; k < cap; k++)
                {
                    var it = new Item { Id = s.NextItemId++, OrderId = -1, ProductId = "nightstand", StepIndex = 3, PickupDay = 10, State = ItemState.OnDropSpot, Location = sp.Id };
                    s.Items.Add(it);
                    s.Drop(sp.Id).Items.Add(it.Id);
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
            SimTestKit.PutCart(sim, "stage.0", 0, "cut");
            foreach (var id in new[] { "st_cut.out", "st_edge.out" })
            {
                var p = Logistics.ParkTileNear(s, ctx, sim.Spots.Get(id).Pos, sim.Factory.Stations[0].OperatorSpots[0]);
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
    /// 불변 조건 (매 스텝): 아이템 위치는 손(직원)이나 대차를 거쳐서만 바뀐다 / 직원 경로가 세워진 대차 칸을 지나지 않는다 /
    /// 자기 담당에 일이 있으면 담당 공정을 떠나지 않는다 / 도우러 간 곳은 한 묶음을 끝내기 전에 떠나지 않는다 (M1.10R).
    /// </summary>
    public sealed class RoleInvariants
    {
        readonly Simulation _sim;
        readonly Dictionary<int, string> _loc = new Dictionary<int, string>();
        readonly Dictionary<int, int> _engaged = new Dictionary<int, int>();
        readonly Dictionary<int, (int index, int cart, int item)> _help = new Dictionary<int, (int, int, int)>();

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
            (K.Floor, K.Worker), (K.Cart, K.Worker), (K.Worker, K.None), // M1.6 상차: 바닥 더미·대차에서 손으로 → 트럭
            (K.Pallet, K.Worker), // 손으로 나르기: 자재 1개를 파렛트에서 바로
            (K.Worker, K.Floor), // 포장 완료품을 출고 칸에 바로 내려놓기
            (K.Worker, K.Cart), // M1 침대 공장: 포장 완료 침대를 둘이 들어 완료 대차에 내려놓는다
        };

        /// <summary>직원이 지금 붙어 있는 스테이션 index (운반 일의 스테이션, 또는 가거나 일하는 스테이션). 없으면 -1.</summary>
        int Engaged(Worker w)
        {
            if (w.Task != null) return w.Task.StationIndex;
            return w.TargetStation == null ? -1 : WorkerOps.StationIndex(_sim.Factory, w.TargetStation);
        }

        /// <summary>담당 공정에 w가 지금 할 수 있는 일(처리 중 아이템, 처리할 투입 아이템)이 있는지. 작업자 자리가 남의 차지면 없음.</summary>
        bool OwnHasWork(Worker w, int own)
        {
            var s = _sim.State;
            var st = s.Stations[own];
            bool work = (st.Current >= 0 && st.Progress < 1) || WorkerSystem.WorkCount(s, _sim.Spots, own) > 0;
            if (!work) return false;
            var def = _sim.Factory.Stations[own];
            foreach (var op in def.OperatorSpots)
            {
                bool taken = s.Workers.Any(o => o != w && o.HasTargetSpot && o.TargetSpot.Equals(op));
                if (!taken) return true;
            }
            return false;
        }

        /// <summary>
        /// 도우러 간 한 묶음이 끝났는지 (조립·포장은 그 1건, 그 밖에는 맡은 투입 대차가 비었거나 자리를 떠남).
        /// 스테이션이 막혀 할 수 있는 일이 없거나 작업자 자리가 남의 차지여도 끝난 것으로 본다.
        /// </summary>
        bool BundleDone(Worker w, (int index, int cart, int item) h)
        {
            var s = _sim.State;
            var st = s.Stations[h.index];
            if (h.item >= 0) return st.Current != h.item || (st.Progress >= 1 && Logistics.FreeDropFor(s, _sim.Context, h.index) == null); // 내려놓을 자리가 없어 막혔으면 끝
            if (!OwnHasWork(w, h.index)) return true;
            if (h.cart < 0) return true;
            var c = s.Cart(h.cart);
            var inSpot = _sim.Spots.StationIn[h.index];
            return c == null || inSpot == null || c.SpotId != inSpot.Id || c.IsEmpty;
        }

        /// <summary>M2R 일 고르기 기준으로 공정 i의 (기다리는 물건의 가장 높은 주문 순위, 공정 순서 위치). 순위가 같으면 위치가 클수록 완성에 가깝다.</summary>
        (int rank, int pos) Key(int i)
        {
            var s = _sim.State;
            string proc = s.Stations[i].Process;
            bool final = Logistics.IsFinalStation(_sim.Context, i);
            int rank = int.MaxValue;
            foreach (var it in s.Items)
            {
                if (it.State == ItemState.Loaded) continue;
                string next = ProductionOps.NextProcess(_sim.Data, it);
                if (next == null ? !final || it.Landed : next != proc) continue;
                int r = OrderPriority.Rank(s, it.OrderId);
                rank = System.Math.Min(rank, r == int.MaxValue ? int.MaxValue - 1 : r);
            }
            int pos = _sim.Data.Processes.FindIndex(p => p.Id == proc);
            return (rank, pos);
        }

        /// <summary>공정 to의 일이 from의 일보다 앞서는지 (주문 순위가 높거나, 같은 순위에서 완성에 더 가까움). 이때는 담당·한 묶음을 두고 가도 된다 (M2R).</summary>
        bool Better(int to, int from)
        {
            var a = Key(to);
            var b = Key(from);
            return a.rank < b.rank || (a.rank == b.rank && a.pos > b.pos);
        }

        /// <summary>모아 싣기: 대차를 끌고 온 직원이 바로 옆 완료 대차에서 옮겨 실었는지.</summary>
        bool Gathered(string from, string to)
        {
            if (!from.StartsWith("cart.") || !to.StartsWith("cart.")) return false;
            var s = _sim.State;
            var a = s.Cart(int.Parse(from.Substring(5)));
            var b = s.Cart(int.Parse(to.Substring(5)));
            var w = s.Worker(b.HaulerId);
            return w != null && w.Task != null && w.Task.Kind == HaulKind.Gather && a.SpotId != null && Logistics.Adjacent(w.Tile, _sim.Spots.Get(a.SpotId).Pos);
        }

        /// <summary>네 조건을 확인한다. 어기면 실패.</summary>
        public void Check()
        {
            var s = _sim.State;
            foreach (var it in s.Items)
            {
                if (!_loc.TryGetValue(it.Id, out var prev)) { _loc[it.Id] = it.Location; continue; }
                if (prev != it.Location)
                {
                    var pair = (Kind(prev), Kind(it.Location));
                    Assert.IsTrue(Allowed.Contains(pair) || Gathered(prev, it.Location), $"아이템 {it.Id} 위치가 {prev} → {it.Location} 로 바뀜 (손·대차를 거치지 않음)");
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

                int now = Engaged(w);
                int own = WorkerOps.StationIndex(_sim.Factory, w.Assignment);
                _engaged.TryGetValue(w.Id, out int last);
                if (!_engaged.ContainsKey(w.Id)) last = -1;
                if (now >= 0 && now != last && last >= 0)
                {
                    if (last == own && own >= 0)
                        Assert.IsFalse(OwnHasWork(w, own) && !Better(now, own), $"{w.Name}({w.Assignment})가 담당에 일이 있는데 앞서지 않는 {s.Stations[now].Id}로 감\n{SimTestKit.Dump(_sim)}");
                    if (_help.TryGetValue(w.Id, out var h) && h.index == last)
                        Assert.IsTrue(BundleDone(w, h) || (h.item < 0 && Better(now, last)), $"{w.Name}({w.Assignment})가 {s.Stations[last].Id} 한 묶음을 끝내기 전에 {s.Stations[now].Id}로 감\n{SimTestKit.Dump(_sim)}");
                }
                if (now >= 0) _engaged[w.Id] = now;
                if (w.HelpIndex >= 0) _help[w.Id] = (w.HelpIndex, w.HelpCartId, w.HelpItem);
                else if (_help.ContainsKey(w.Id) && (now < 0 || now != _help[w.Id].index)) _help.Remove(w.Id);
            }
        }
    }
}
