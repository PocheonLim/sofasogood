using System;
using SofaSoGood.Core.Data;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Path;
using SofaSoGood.Core.Sim;

namespace SofaSoGood.Core.Systems
{
    /// <summary>
    /// 손으로 나르기 (SPEC 7.3 "손으로 나르기"): 자재·부품이 적으면 대차를 끌고 가지 않는다.
    /// handCarryMax 이하면 들고 가서 바로 작업대에 올리고, 그보다 많으면 여러 번 날라 투입 대차에 싣는다 (handCarryTrips번까지, 대차보다 짧을 때).
    /// </summary>
    public sealed partial class WorkerSystem
    {
        /// <summary>스테이션 i로 손으로 나를 일. 대차로 옮기는 편이 낫거나 나를 것이 없으면 null.</summary>
        HaulTask FindHandCarry(GameState s, StepContext ctx, Worker w, int i)
        {
            var inSpot = ctx.Spots.StationIn[i];
            if (inSpot == null || s.Stations[i].Current >= 0 || Logistics.SpotTargeted(s, inSpot.Id)) return null;
            var inCart = s.CartAt(inSpot.Id);
            if (inCart != null && (!inCart.IsEmpty || inCart.ReservedBy >= 0)) return null;
            int up = Logistics.Upstream(ctx, i);
            string source, product, stage;
            int n, cartId = -1;
            if (up < 0)
            {
                // 트럭에서 아직 내리는 중이면 더 온다
                var truck = TruckSystem.DockedTruck(s, TruckKind.Material);
                if (truck != null && truck.Remaining > 0) return null;
                Item lead = null;
                foreach (var p in s.Pallets)
                    foreach (int id in p.Items)
                        if (OrderPriority.Before(s, s.Item(id), lead)) lead = s.Item(id);
                if (lead == null) return null;
                product = lead.ProductId;
                stage = "raw";
                n = 0;
                source = null;
                foreach (var p in s.Pallets)
                {
                    if (p.ProductId != product || p.Items.Count == 0) continue;
                    int same = 0;
                    foreach (int id in p.Items) if (ProductionOps.SameLot(s, s.Item(id), lead)) same++;
                    if (same == 0) continue;
                    n += same;
                    if (source == null) source = p.SpotId;
                }
                if (ProductionOps.NextProcess(ctx.Data, s.Item(s.PalletAt(source).Items[0])) != s.Stations[i].Process) return null;
            }
            else
            {
                source = ctx.Spots.StationOut[Logistics.SourceLane(s, ctx, up)].Id;
                var c = s.CartAt(source);
                if (c == null || c.IsEmpty || c.ReservedBy >= 0) return null;
                if (!Logistics.LotReady(s, ctx, c) || Logistics.LotSplit(s, ctx, c)) return null; // 묶음이 아직 덜 모였거나 두 대차에 나뉘어 있다: 대차로
                var first = s.Item(c.Items[0]);
                product = first.ProductId;
                stage = ProductionOps.Stage(ctx.Data, first);
                n = c.Items.Count;
                cartId = c.Id;
            }
            int max = ctx.Data.Product(product).HandCarryMaxFor(stage);
            if (max <= 0) return null;
            var t = new HaulTask { Kind = HaulKind.HandCarry, StationIndex = i, SourceSpot = source, TargetSpot = inSpot.Id, CartId = cartId, Remaining = n };
            if (n <= max)
            {
                // 하나(또는 한 번에 들 수 있는 만큼): 들고 가서 바로 작업. 여럿이면 투입 대차가 있어야 한다
                // 둘이 하는 공정(조립)이면 바로 올리지 않고 투입 대차에 싣는다
                t.Wait = IsPairStation(ctx, i) && NeedsPair(s, ctx, product, HandlingStep.DropAssembled);
                return (n == 1 && !t.Wait) || inCart != null ? t : null;
            }
            int trips = (n + max - 1) / max;
            if (inCart == null || trips > ctx.Data.Balance.Logistics.HandCarryTrips) return null;
            return HandSeconds(s, ctx, w, source, inSpot, n, trips, product) <= CartSeconds(s, ctx, w, up, source, inSpot, inCart, n) ? t : null;
        }

        static double HandSpeed(StepContext ctx, string product)
        {
            var m = ctx.Data.Balance.Logistics.CarrySpeedMultiplier;
            return m != null && m.TryGetValue(ctx.Data.Product(product).Size, out double k) ? k : 1;
        }

        /// <summary>손으로 여러 번 나르는 데 걸리는 시간(초).</summary>
        double HandSeconds(GameState s, StepContext ctx, Worker w, string source, Spot inSpot, int n, int trips, string product)
        {
            var map = ctx.Map;
            var src = Logistics.Approach(s, ctx, w.Tile, ctx.Spots.Get(source).Pos);
            EnsurePlanDist(map);
            Logistics.DistanceMap(map, w.Tile, _planDist);
            int first = _planDist[src.Y * map.Width + src.X];
            var dst = Logistics.Approach(s, ctx, src, inSpot.Pos);
            Logistics.DistanceMap(map, src, _planDist);
            int d = _planDist[dst.Y * map.Width + dst.X];
            if (first == int.MaxValue || d == int.MaxValue) return double.MaxValue;
            double v = WorkerOps.WalkSpeed(w, ctx.Data.Workers);
            return first / v + trips * d / (v * HandSpeed(ctx, product)) + (trips - 1) * d / v + n * ctx.Data.Balance.Logistics.CartLoadSecondsPerUnit;
        }

        /// <summary>대차로 옮기는 데 걸리는 시간(초). 할 수 없으면 아주 큰 값.</summary>
        double CartSeconds(GameState s, StepContext ctx, Worker w, int up, string source, Spot inSpot, Cart inCart, int n)
        {
            var L = ctx.Data.Balance.Logistics;
            var plan = ctx.CartPlanner;
            double unit = 1.0 / (HaulSpeed(ctx, w) * CartPlanner.StepCost);
            if (up < 0)
            {
                var stand = Logistics.LoadStandTile(s, ctx, inSpot.Pos, s.PalletAt(source).ProductId, inSpot.Pos);
                if (!stand.HasValue) return double.MaxValue;
                AddGrabStarts(s, ctx, w, w.Tile, inSpot.Pos);
                if (!plan.Run(CartGoal.WorkerAt, stand.Value, inSpot.Pos, RegripCost(ctx, w), int.MaxValue, null, null)) return double.MaxValue;
                double go = plan.Cost;
                var sw = plan.EndWorker;
                var sc = plan.EndCart;
                plan.Begin();
                plan.AddStart(sw, sc, 0, 0);
                if (!plan.Run(CartGoal.CartAt, inSpot.Pos, inSpot.Pos, RegripCost(ctx, w), int.MaxValue, null, null)) return double.MaxValue;
                return (go + plan.Cost) * unit + L.CartAttachSeconds + n * L.CartLoadSecondsPerUnit;
            }
            var src = ctx.Spots.Get(source).Pos;
            var park = Logistics.ParkTileNear(s, ctx, src, w.Tile);
            if (park == null) return double.MaxValue;
            int c1 = Segment(ctx, w, w.Tile, inSpot.Pos, park.Value, int.MaxValue, out var end);
            if (c1 == int.MaxValue) return double.MaxValue;
            // 맞바꾸기는 남은 길을 어림한다: 찬 대차 쪽에서 투입 자리까지 끌고 가기 + 빈 대차 밀어 넣기
            ctx.Map.SetCart(inSpot.Pos, false);
            int c2 = Segment(ctx, w, end, src, inSpot.Pos, int.MaxValue, out _);
            ctx.Map.SetCart(inSpot.Pos, true);
            if (c2 == int.MaxValue) return double.MaxValue;
            return (c1 + c2) * unit + 4 * L.CartAttachSeconds;
        }

        void StartHandCarry(GameState s, StepContext ctx, Worker w, HaulTask t)
        {
            Logistics.Claim(s, w, t);
            w.CommitItem = -1;
            // 하나면 바로 작업대로, 여럿이면 투입 대차에 싣는다
            var inCart = s.CartAt(t.TargetSpot);
            t.Single = t.Remaining < 1.5 && !t.Wait;
            t.Wait = false;
            t.Remaining = 0;
            if (!t.Single && inCart != null && !inCart.IsEmpty && inCart.Items.Count < ProductionOps.Capacity(s, ctx.Data, inCart)) inCart.Closed = false; // 쓰는 중인 투입 대차: 다시 받는다
            if (!t.Single && inCart != null) { t.SwapCartId = inCart.Id; inCart.ReservedBy = t.Id; }
            HandGo(s, ctx, w, t);
        }

        /// <summary>나를 물건이 있는 곳으로 간다.</summary>
        void HandGo(GameState s, StepContext ctx, Worker w, HaulTask t)
        {
            t.Phase = HaulPhase.HandGo;
            var src = t.SourceSpot == null ? null : ctx.Spots.Get(t.SourceSpot);
            var dest = ctx.Spots.Get(t.TargetSpot).Pos;
            GridPos stand;
            if (src != null && src.Kind == SpotKind.Pallet)
            {
                var p = s.PalletAt(src.Id);
                var k = p == null ? null : Logistics.LoadStandTile(s, ctx, w.Tile, p.ProductId, dest);
                if (k == null) { FinishTask(s, w); return; }
                stand = k.Value;
            }
            else stand = Logistics.GrabTile(s, ctx, w.Tile, HandSourcePos(s, ctx, t), dest);
            if (!PathTo(ctx, w, stand) && !TryStartClear(s, ctx, w, stand)) CancelTask(s, w);
        }

        static GridPos HandSourcePos(GameState s, StepContext ctx, HaulTask t) => t.SourceSpot != null ? ctx.Spots.Get(t.SourceSpot).Pos : s.Cart(t.CartId).ParkPos;

        /// <summary>나를 물건 목록 (파렛트 또는 앞 공정 완료 대차). 없어졌으면 null.</summary>
        static System.Collections.Generic.List<int> HandSource(GameState s, StepContext ctx, HaulTask t)
        {
            if (t.SourceSpot == null)
            {
                // 바닥에 세워 둔 대차
                var parked = s.Cart(t.CartId);
                return parked != null && parked.Parked && parked.HaulerId < 0 && parked.ReservedBy == t.Id ? parked.Items : null;
            }
            var src = ctx.Spots.Get(t.SourceSpot);
            if (src.Kind == SpotKind.Pallet) return s.PalletAt(src.Id)?.Items;
            var c = s.CartAt(src.Id);
            return c != null && c.ReservedBy == t.Id ? c.Items : null;
        }

        void RunHand(GameState s, StepContext ctx, Worker w, HaulTask t)
        {
            var L = ctx.Data.Balance.Logistics;
            switch (t.Phase)
            {
                case HaulPhase.HandGo:
                {
                    var list = HandSource(s, ctx, t);
                    if (list == null || list.Count == 0) { FinishTask(s, w); return; }
                    if (!Arrived(w)) return;
                    Face(w, HandSourcePos(s, ctx, t));
                    t.Phase = HaulPhase.HandPick;
                    t.Remaining = L.CartLoadSecondsPerUnit;
                    w.State = WorkerState.Handling;
                    return;
                }
                case HaulPhase.HandPick:
                {
                    t.Remaining -= ctx.Dt;
                    if (t.Remaining > 1e-9) return;
                    var list = HandSource(s, ctx, t);
                    if (list == null || list.Count == 0)
                    {
                        if (t.Load.Count == 0) { FinishTask(s, w); return; }
                    }
                    else
                    {
                        int k = ProductionOps.PickEarliest(s, list);
                        var it = s.Item(list[k]);
                        int max = Math.Max(1, ctx.Data.Product(it.ProductId).HandCarryMaxFor(ProductionOps.Stage(ctx.Data, it)));
                        list.RemoveAt(k);
                        it.State = ItemState.Carried;
                        it.Location = "worker." + w.Id;
                        t.Load.Add(it.Id);
                        ProductionOps.NoteProgress(s);
                        var src = t.SourceSpot == null ? null : ctx.Spots.Get(t.SourceSpot);
                        if (src == null) s.Cart(t.CartId).ResetIfEmpty();
                        else if (src.Kind != SpotKind.Pallet) s.CartAt(src.Id).ResetIfEmpty();
                        else if (list.Count == 0) s.Pallets.Remove(s.PalletAt(src.Id));
                        if (t.Load.Count < max && list.Count > 0) { t.Remaining = L.CartLoadSecondsPerUnit; return; }
                    }
                    t.Phase = HaulPhase.HandBring;
                    HandBring(s, ctx, w, t);
                    return;
                }
                case HaulPhase.HandBring:
                {
                    if (!Arrived(w)) return;
                    var st = s.Stations[t.StationIndex];
                    var def = ctx.Factory.Stations[t.StationIndex];
                    var it = s.Item(t.Load[0]);
                    if (t.Single)
                    {
                        // 바로 작업대에 올리고 그 자리에서 일한다. 자리나 작업대가 그새 찼으면 투입 대차에 싣는다
                        if (IsOperatorSpot(def, w.Tile) && st.Current < 0 && ProductionOps.OutputBlock(s, ctx.Spots, t.StationIndex, it) == null)
                        {
                            t.Load.Clear();
                            st.Current = it.Id;
                            st.Progress = 0;
                            it.State = ItemState.InProcess;
                            it.Location = st.Id;
                            ProductionOps.NoteProgress(s);
                            ctx.Events.Emit(new ItemPlaced(it.Id, st.Id));
                            FinishLiftWorker(s, ctx, w, t.StationIndex, it.Id);
                            return;
                        }
                        t.Single = false;
                        HandBring(s, ctx, w, t);
                        return;
                    }
                    var cart = s.CartAt(t.TargetSpot);
                    if (cart == null || !CartTakes(s, ctx, cart, it))
                    {
                        // 놓을 대차가 없다: 작업대가 비었으면 바로 올리고, 아니면 들고 기다린다
                        w.State = WorkerState.Handling;
                        if (st.Current >= 0 || t.Load.Count != 1 || ProductionOps.OutputBlock(s, ctx.Spots, t.StationIndex, it) != null) return;
                        // 작업 자리에 서서 쉬는 사람이 자리를 다 차지했으면 그 사람에게 넘겨준다 (서로 기다리지 않게)
                        if (!NearestFreeSpot(s, ctx, def, w, out _))
                        {
                            if (!RestingAtSpots(s, def, w)) return;
                            t.Load.Clear();
                            st.Current = it.Id;
                            st.Progress = 0;
                            it.State = ItemState.InProcess;
                            it.Location = st.Id;
                            ProductionOps.NoteProgress(s);
                            ctx.Events.Emit(new ItemPlaced(it.Id, st.Id));
                            FinishTask(s, w);
                            return;
                        }
                        t.Single = true;
                        HandBring(s, ctx, w, t);
                        return;
                    }
                    Face(w, ctx.Spots.Get(t.TargetSpot).Pos);
                    while (t.Load.Count > 0 && CartTakes(s, ctx, cart, s.Item(t.Load[0])))
                    {
                        var item = s.Item(t.Load[0]);
                        t.Load.RemoveAt(0);
                        ProductionOps.LoadOnto(s, ctx.Data, cart, item);
                        ctx.Events.Emit(new ItemPlaced(item.Id, item.Location));
                    }
                    ProductionOps.NoteProgress(s);
                    if (t.Load.Count > 0) return;
                    var left = HandSource(s, ctx, t);
                    if (left != null && left.Count > 0 && CartTakes(s, ctx, cart, s.Item(left[ProductionOps.PickEarliest(s, left)]))) { HandGo(s, ctx, w, t); return; }
                    FinishTask(s, w);
                    var clear = t.SourceSpot == null && !w.Fired ? FindClearEmptied(s, ctx, t.StationIndex, t.CartId) : null;
                    if (clear != null) StartTask(s, ctx, w, clear);
                    else if (t.SourceSpot == null && s.Cart(t.CartId) is Cart emptied && emptied.Parked && emptied.IsEmpty && !s.StrayCarts.Contains(emptied.Id)) s.StrayCarts.Add(emptied.Id);
                    return;
                }
            }
        }

        /// <summary>작업 자리에 선 다른 직원 중 할 일 없이 쉬는 사람이 있는지.</summary>
        static bool RestingAtSpots(GameState s, StationDef def, Worker w)
        {
            foreach (var p in def.OperatorSpots)
            {
                var o = Occupant(s, p, w);
                if (o != null && o.Task == null && o.State == WorkerState.Idle && Arrived(o)) return true;
            }
            return false;
        }

        /// <summary>든 물건을 작업 자리(하나) 또는 투입 대차 옆으로 가져간다.</summary>
        void HandBring(GameState s, StepContext ctx, Worker w, HaulTask t)
        {
            w.HasTargetSpot = false;
            GridPos to;
            if (!t.Single || !NearestFreeSpot(s, ctx, ctx.Factory.Stations[t.StationIndex], w, out to))
            {
                t.Single = false;
                to = Logistics.Approach(s, ctx, w.Tile, ctx.Spots.Get(t.TargetSpot).Pos);
            }
            PathTo(ctx, w, to);
            UpdateArrivedState(w);
        }

    }
}
