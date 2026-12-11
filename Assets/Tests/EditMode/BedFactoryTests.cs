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
    /// 침대 공장 (M1 플레이테스트 피드백): 작업 자리는 앞뒤좌우만, 물건·대차 칸은 걸을 수 없음, 침대의 2인 단계는 반드시 둘이.
    /// </summary>
    public class BedFactoryTests
    {
        DataSet _data;

        [SetUp]
        public void SetUp() => _data = TestData.Load();

        [Test]
        public void AllOperatorSpots_EdgeAdjacent_NoDiagonal()
        {
            foreach (var st in _data.Factory("tier1").Stations)
                foreach (var op in st.OperatorSpots)
                    Assert.AreNotEqual(0, DataValidator.OperatorSide(st.Pos, st.Footprint, op), $"{st.Id} 작업 자리 {op}는 마주 보는 두 변(키패드 8·2)에만 있다");
        }

        [Test]
        public void BedTables_OperatorsAboveAndBelow_CartAndDropAtTableEnds()
        {
            var f = _data.Factory("tier1");
            foreach (var id in new[] { "st_asm", "st_pack" })
            {
                var st = f.Stations.First(x => x.Id == id);
                Assert.AreEqual(2, st.OperatorSpots.Length, id);
                var a = st.OperatorSpots[0];
                var b = st.OperatorSpots[1];
                Assert.AreEqual(a.X, b.X, id + ": 두 작업 자리는 같은 열 (키패드 8과 2)");
                Assert.AreEqual(st.Pos.Y - 1, System.Math.Min(a.Y, b.Y), id);
                Assert.AreEqual(st.Pos.Y + 1, System.Math.Max(a.Y, b.Y), id);
            }
            var asm = f.Stations.First(x => x.Id == "st_asm");
            var pack = f.Stations.First(x => x.Id == "st_pack");
            Assert.AreEqual(asm.Pos.Y, asm.InputCart.Value.Y, "엣지 완료 투입 대차는 조립대 끝 (키패드 6)");
            Assert.AreEqual(asm.Pos.X + asm.Footprint.X, asm.InputCart.Value.X);
            Assert.AreEqual(3, asm.DropSpots.Length, "내려놓는 자리는 한 줄 3칸");
            Assert.AreEqual(new GridPos(asm.Pos.X - 1, asm.Pos.Y), asm.DropSpots[0], "첫 내려놓는 자리는 조립대 끝 바로 옆 (키패드 4)");
            Assert.IsTrue(asm.DropSpots.All(p => p.Y == asm.Pos.Y));
            Assert.AreEqual(new GridPos(pack.Pos.X - 1, pack.Pos.Y), pack.OutputCart.Value, "포장 완료 대차는 포장대의 출고 쪽 변 (키패드 4)");
            Assert.AreEqual(new GridPos(pack.Pos.X + 1, pack.Pos.Y), asm.DropSpots[asm.DropSpots.Length - 1], "포장 전 물건 자리는 반대쪽 변 (키패드 6)");
            var cut = f.Stations.First(x => x.Id == "st_cut");
            var edge = f.Stations.First(x => x.Id == "st_edge");
            Assert.GreaterOrEqual(edge.Pos.X - (cut.Pos.X + cut.Footprint.X), 4, "가공기와 엣지기 사이는 한 칸 이상 더 띄운다");
        }

        [Test]
        public void Layout_StillConnected_WithEveryObjectSpotFilled()
        {
            // 파렛트 자리 전부에 자재, 내려놓는 자리마다 한도까지 쌓은 침대, 출고 칸마다 바닥 더미, 대차 자리마다 대차를 놓아도 모든 작업 자리끼리 길이 있다
            var sim = SimTestKit.NewSim(_data);
            var s = sim.State;
            var ctx = sim.Context;
            sim.Enqueue(new DebugAddMaterialCommand("bed", _data.Product("bed").PalletCap * sim.Spots.Pallets.Count, 10));
            SimTestKit.Run(sim, 1);
            Assert.AreEqual(sim.Spots.Pallets.Count, s.Pallets.Count, "파렛트 자리가 다 찼다");
            int cap = _data.Product("bed").AssembledStackCap;
            foreach (var slot in s.DropSlots)
                for (int k = 0; k < cap; k++)
                {
                    var it = new Item { Id = s.NextItemId++, OrderId = -1, ProductId = "bed", StepIndex = 3, PickupDay = 10, State = ItemState.OnDropSpot, Location = slot.SpotId };
                    s.Items.Add(it);
                    slot.Items.Add(it.Id);
                }
            foreach (var sp in sim.Spots.Outbound)
            {
                var it = new Item { Id = s.NextItemId++, OrderId = -1, ProductId = "bed", StepIndex = _data.Product("bed").Route.Length, PickupDay = 10, State = ItemState.OnFloor, Location = sp.Id };
                s.Items.Add(it);
                s.FloorStacks.Add(new FloorStack { SpotId = sp.Id, ProductId = "bed", Items = new List<int> { it.Id } });
            }
            foreach (var sp in sim.Spots.All)
                if (sp.Kind != SpotKind.Outbound && sp.HoldsCart && s.CartAt(sp.Id) == null) SimTestKit.PutCart(sim, sp.Id, 0, null);
            Logistics.RefreshCartBlocks(s, ctx);
            foreach (var p in s.Pallets) Assert.IsFalse(ctx.Map.IsWalkable(sim.Spots.Get(p.SpotId).Pos), "자재 파렛트 칸은 걸을 수 없다");
            foreach (var slot in s.DropSlots) Assert.IsFalse(ctx.Map.IsWalkable(sim.Spots.Get(slot.SpotId).Pos), "조립 완료품이 놓인 칸은 걸을 수 없다");
            foreach (var sp in sim.Spots.Outbound) Assert.IsFalse(ctx.Map.IsWalkable(sp.Pos), "포장품 더미 칸은 걸을 수 없다");
            Assert.IsTrue(Logistics.KeyTilesConnected(s, ctx), "물건을 다 채워도 작업 자리끼리 이어진다");
            var f = sim.Factory;
            var tiles = f.Stations.SelectMany(st => st.OperatorSpots).Concat(f.MaterialIn.WorkSpots).Concat(f.Outbound.WorkSpots).Concat(f.DockOut.WorkSpots).ToList();
            var path = new List<GridPos>();
            foreach (var a in tiles)
                foreach (var b in tiles)
                    Assert.IsTrue(a.Equals(b) || ctx.PathFinder.FindPath(a, b, path), $"{a} → {b}");
        }

        /// <summary>한 침대 주문을 자재 싣기부터 출하까지 돌리며 매 스텝 확인한다.</summary>
        [Test]
        public void OneBed_MaterialToShipping_PairRules_OrthogonalSpots_NoWalkingOnObjects()
        {
            var s = Simulation.NewGame(_data, 1);
            var sim = new Simulation(_data, s) { AllowDebug = true };
            var ctx = sim.Context;
            var offer = new Offer { Id = s.NextOfferId++, ClientId = "client_a", ProductId = "bed", Qty = 1, UnitFee = 100, LeadDays = 22, ExpireDay = s.TotalDays + 10 };
            s.Offers.Add(offer);
            sim.Enqueue(new AcceptOfferCommand(offer.Id));
            sim.ApplyCommands();
            var order = s.Orders.Last();
            var bed = _data.Product("bed");
            var pallets = sim.Spots.Pallets.Select(p => p.Pos).ToList();
            var liftsSeen = new HashSet<HandlingStep>();
            bool handSeen = false, loadedTouching = false, prevLifted = false;
            int maxSteps = (int)(_data.Config.SecondsPerDay * 25 / _data.Config.SimStep);
            int n = 0;
            for (; n < maxSteps && order.State != OrderState.Done; n++)
            {
                sim.Step(_data.Config.SimStep);
                SimTestKit.AssertNoCartOverlap(sim);
                Logistics.RefreshCartBlocks(s, ctx);
                string at = $" (t={s.TotalDays:F2}일)\n" + SimTestKit.Dump(sim);
                foreach (var w in s.Workers)
                {
                    var t = w.Tile;
                    Assert.IsTrue(ctx.Map.IsStaticWalkable(t), $"직원 {w.Id}가 기계 칸 {t}에 섰다" + at);
                    Assert.IsFalse(ctx.Map.IsObjectBlocked(t), $"직원 {w.Id}가 물건 칸 {t} 위에 섰다" + at);
                    foreach (var c in s.Carts)
                    {
                        var cp = c.HaulerId < 0 ? Logistics.CartPos(ctx, c) : null;
                        Assert.IsFalse(cp.HasValue && cp.Value.Equals(t), $"직원 {w.Id}가 세워진 대차 칸 {t} 위에 섰다" + at);
                    }
                    bool centered = System.Math.Abs(w.X - t.X) < 1e-6 && System.Math.Abs(w.Y - t.Y) < 1e-6;
                    if (w.State == WorkerState.Working && w.TargetStation != null && centered)
                    {
                        var def = sim.Factory.Stations[WorkerOps.StationIndex(sim.Factory, w.TargetStation)];
                        Assert.Contains(DataValidator.OperatorSide(def.Pos, def.Footprint, t), def.OperatorSides, $"직원 {w.Id}가 {def.Id}의 8·2가 아닌 칸 {t}에서 일한다" + at);
                    }
                    if (w.Task != null && w.Task.Phase == HaulPhase.Loading)
                    {
                        Assert.IsTrue(pallets.Any(p => Logistics.Touching(t, p)), $"자재 싣기: 직원 {t}가 파렛트에 붙어 있지 않다" + at);
                        Assert.IsTrue(Logistics.Touching(t, w.TrailFrom), "자재 싣기: 대차가 직원에게 붙어 있다" + at);
                        loadedTouching = true;
                    }
                }
                foreach (var it in s.Items)
                {
                    if (it.State != ItemState.Carried) continue;
                    if (it.StepIndex < 3)
                    {
                        // 자재·부품 1개는 한 명이 손으로 나른다
                        var hand = s.Workers.Single(w => w.Task != null && w.Task.Kind == HaulKind.HandCarry && w.Task.Load.Contains(it.Id));
                        if (it.StepIndex == 0 && !handSeen)
                        {
                            handSeen = true;
                            Assert.IsTrue(pallets.Any(p => Logistics.Touching(hand.Tile, p)), $"자재 집기: 직원 {hand.Tile}가 파렛트에 붙어 있지 않다" + at);
                            loadedTouching = true;
                        }
                        continue;
                    }
                    var lifters = s.Workers.Where(w => w.Task != null && w.Task.Kind == HaulKind.Lift && w.Task.ItemId == it.Id).ToList();
                    bool truck = s.Workers.Any(w => w.Task != null && w.Task.Kind == HaulKind.TruckLoad && w.Task.Load.Contains(it.Id));
                    Assert.IsFalse(truck, "침대 상차도 혼자 들지 않는다" + at);
                    Assert.AreEqual(2, lifters.Count, $"조립 뒤 침대(단계 {it.StepIndex})를 둘이 들지 않았다" + at);
                    Assert.IsTrue(lifters.Any(w => w.Task.Phase == HaulPhase.LiftCarry) && lifters.Any(w => w.Task.Phase == HaulPhase.PairFollow), "한 명은 앞, 한 명은 반대편" + at);
                    var lead = lifters.First(w => w.Task.Phase == HaulPhase.LiftCarry);
                    var follow = lifters.First(w => w.Task.Phase == HaulPhase.PairFollow);
                    Assert.AreEqual(lead.X, follow.X, 1e-9, "물건을 사이에 두고 같은 열" + at);
                    Assert.AreEqual(lead.Y + 2, follow.Y, 1e-9, "위·아래 칸 (키패드 8과 2) 모양 그대로" + at);
                    Assert.AreEqual(2, bed.Need(lead.Task.LiftStep), "2인 단계에서만 둘이 든다");
                    liftsSeen.Add(lead.Task.LiftStep);
                    prevLifted = true;
                }
            }
            Assert.AreEqual(OrderState.Done, order.State, "침대 1개가 출하됐다\n" + SimTestKit.Dump(sim));
            Assert.IsTrue(loadedTouching, "자재 싣기를 했다");
            Assert.IsTrue(prevLifted);
            CollectionAssert.AreEquivalent(new[] { HandlingStep.DropAssembled, HandlingStep.LoadPack, HandlingStep.DropPacked, HandlingStep.LoadTruck }, liftsSeen,
                "조립 완료품 내려놓기·포장대에 올리기·포장 완료품 내려놓기·상차를 모두 둘이 했다");
            Assert.AreEqual(0, order.LateDays);
        }
    }
}
