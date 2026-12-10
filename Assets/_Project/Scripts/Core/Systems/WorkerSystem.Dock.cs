using System;
using SofaSoGood.Core.Data;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Sim;

namespace SofaSoGood.Core.Systems
{
    /// <summary>
    /// 도크 일 (M1.6, SPEC 7.3·7.5): 자재 트럭 하역과 픽업 트럭 상차.
    /// 하역은 첫 공정(가공) 담당이 1순위, 상차는 마지막 공정(포장) 담당이 1순위다. 1순위 담당은 자기 공정 일보다 먼저 한다
    /// (하던 물건·운반은 끝낸 뒤). 1순위 담당이 없거나 다른 운반 중이면 일 없는 직원(공정 순서로 돕기까지 찾아도 할 일이 없는 직원)이 한다.
    /// 트럭 한 대에 도크 일은 한 명. 상차는 손으로 loadCarryMax개까지 들고 도크로 간다. 개당 loadSecondsPerUnit를 집기·싣기에 반씩 나눈다.
    /// </summary>
    public sealed partial class WorkerSystem
    {
        /// <summary>도크 일을 찾아 시작하면 true. ownOnly면 1순위 담당 몫만, 아니면 일 없는 직원 몫만 본다.</summary>
        bool TryDockDuty(GameState s, StepContext ctx, Worker w, bool ownOnly)
        {
            var order = ProcessOrder(ctx);
            if (order.Length == 0) return false;
            string first = ctx.Factory.Stations[order[0]].Id;
            string last = ctx.Factory.Stations[order[order.Length - 1]].Id;
            return TryUnload(s, ctx, w, first, ownOnly) || TryTruckLoad(s, ctx, w, last, ownOnly);
        }

        /// <summary>
        /// priority 담당이 이 도크 일을 맡을 차례인지 (ownOnly) 또는 다른 직원이 맡아도 되는지 (!ownOnly).
        /// 다른 직원은 1순위 담당이 없거나 모두 다른 운반 일 중일 때만 맡는다.
        /// </summary>
        static bool MayTakeDock(GameState s, Worker w, string priority, bool ownOnly)
        {
            if (ownOnly) return w.Assignment == priority;
            if (w.Assignment == priority) return false;
            for (int i = 0; i < s.Workers.Count; i++)
            {
                var o = s.Workers[i];
                if (o != w && o.Assignment == priority && o.Task == null) return false;
            }
            return true;
        }

        // ───────────── 하역 ─────────────

        bool TryUnload(GameState s, StepContext ctx, Worker w, string priority, bool ownOnly)
        {
            var truck = TruckSystem.DockedTruck(s, TruckKind.Material);
            if (truck == null || truck.Remaining <= 0 || TruckSystem.LoaderActive(s, truck.Id)) return false;
            if (!MayTakeDock(s, w, priority, ownOnly)) return false;
            var order = s.Order(truck.OrderId);
            if (order == null || PalletFor(s, ctx, order, false) == null) return false;
            var spots = ctx.Factory.MaterialIn.WorkSpots;
            if (spots == null || spots.Length == 0) return false;
            var t = new HaulTask { Kind = HaulKind.Unload, TruckId = truck.Id };
            Logistics.Claim(s, w, t);
            t.Phase = HaulPhase.UnloadWalk;
            w.CommitItem = -1;
            if (!PathTo(ctx, w, spots[0])) CancelTask(s, w);
            return w.Task != null;
        }

        /// <summary>
        /// 주문 자재를 내릴 파렛트: 같은 주문의 덜 찬 파렛트 → 빈 파렛트 자리. create면 빈 자리에 새 파렛트를 만든다. 없으면 null.
        /// </summary>
        static Pallet PalletFor(GameState s, StepContext ctx, Order order, bool create)
        {
            int cap = ctx.Data.Product(order.ProductId).PalletCap;
            foreach (var sp in ctx.Spots.Pallets)
            {
                var p = s.PalletAt(sp.Id);
                if (p == null || p.Items.Count >= cap || p.ProductId != order.ProductId) continue;
                if (p.Items.Count > 0 && s.Item(p.Items[0]).OrderId != order.Id) continue;
                return p;
            }
            foreach (var sp in ctx.Spots.Pallets)
            {
                if (s.PalletAt(sp.Id) != null || OtherWorkerOn(s, null, sp.Pos)) continue; // 사람이 서 있는 칸에는 새 파렛트를 놓지 않는다
                if (!create) return new Pallet { SpotId = sp.Id, ProductId = order.ProductId };
                var p = new Pallet { Id = s.NextPalletId++, SpotId = sp.Id, ProductId = order.ProductId };
                s.Pallets.Add(p);
                return p;
            }
            return null;
        }

        void RunUnload(GameState s, StepContext ctx, Worker w, HaulTask t)
        {
            var truck = FindTruck(s, t.TruckId);
            if (truck == null || truck.Remaining <= 0) { FinishTask(s, w); return; }
            var order = s.Order(truck.OrderId);
            var mi = ctx.Factory.MaterialIn;
            if (t.Phase == HaulPhase.UnloadWalk)
            {
                if (!Arrived(w)) return;
                Face(w, mi.PalletSpots[0]);
                t.Phase = HaulPhase.Unload;
                t.Remaining = ctx.Data.Events.Truck.UnloadSecondsPerUnit;
                w.State = WorkerState.Unloading;
                return;
            }
            t.Remaining -= ctx.Dt;
            if (t.Remaining > 1e-9) return;
            var pallet = order == null ? null : PalletFor(s, ctx, order, true);
            if (pallet == null) { FinishTask(s, w); return; } // 파렛트 자리가 모자라면 트럭은 기다린다
            var it = new Item
            {
                Id = s.NextItemId++, OrderId = order.Id, ProductId = order.ProductId, StepIndex = 0,
                State = ItemState.OnPallet, PickupDay = order.PickupDay, Location = pallet.SpotId,
            };
            s.Items.Add(it);
            pallet.Items.Add(it.Id);
            truck.Remaining--;
            ProductionOps.NoteProgress(s);
            ctx.Events.Emit(new ItemPlaced(it.Id, pallet.SpotId));
            Face(w, ctx.Spots.Get(pallet.SpotId).Pos);
            if (truck.Remaining <= 0) { FinishTask(s, w); return; }
            t.Remaining += ctx.Data.Events.Truck.UnloadSecondsPerUnit;
        }

        static Truck FindTruck(GameState s, int id)
        {
            for (int i = 0; i < s.Trucks.Count; i++) if (s.Trucks[i].Id == id) return s.Trucks[i];
            return null;
        }

        // ───────────── 상차 ─────────────

        bool TryTruckLoad(GameState s, StepContext ctx, Worker w, string priority, bool ownOnly)
        {
            var truck = TruckSystem.DockedTruck(s, TruckKind.Pickup);
            if (truck == null || TruckSystem.LoaderActive(s, truck.Id)) return false;
            if (!MayTakeDock(s, w, priority, ownOnly)) return false;
            var order = s.Order(truck.OrderId);
            if (order == null || order.Delivered >= order.Qty) return false;
            if (NeedsPair(s, ctx, order.ProductId, HandlingStep.LoadTruck)) return StartPairLoad(s, ctx, w);
            var dock = DockSpot(ctx);
            if (!FindLoadSource(s, ctx, order, dock, out var cart, out var stack, out var pos)) return false;
            var t = new HaulTask { Kind = HaulKind.TruckLoad, TruckId = truck.Id, CartId = cart?.Id ?? -1, StackSpot = stack?.SpotId };
            Logistics.Claim(s, w, t); // 대차에서 집으면 그 대차를 예약한다 (출고 이동·정리가 가져가지 않게)
            t.Phase = HaulPhase.LoadPickWalk;
            w.CommitItem = -1;
            t.ParkPos = pos;
            if (!PathTo(ctx, w, Logistics.GrabTile(s, ctx, w.Tile, pos, dock))) CancelTask(s, w);
            return w.Task != null;
        }

        /// <summary>
        /// 2인 상차 (침대): 출고 칸의 바닥 더미나 대차에서 하나를 둘이 들고 도크로 가서 싣는다. w가 첫 사람. 실을 것이 없으면 false.
        /// </summary>
        bool StartPairLoad(GameState s, StepContext ctx, Worker w)
        {
            var truck = TruckSystem.DockedTruck(s, TruckKind.Pickup);
            var order = truck == null ? null : s.Order(truck.OrderId);
            if (order == null || order.Delivered >= order.Qty || OpenLift(s, w) != null) return false;
            var dock = DockSpot(ctx);
            Spot best = null;
            int bestD = int.MaxValue, item = -1;
            foreach (var sp in ctx.Spots.Outbound)
            {
                var c = s.CartAt(sp.Id);
                if (c != null && c.ReservedBy >= 0) continue;
                var list = LoadList(s, sp.Id);
                if (list == null || !Has(s, ctx, list, order.Id)) continue;
                int d = Math.Abs(sp.Pos.X - dock.X) + Math.Abs(sp.Pos.Y - dock.Y);
                if (d >= bestD || !FormationPath(s, ctx, sp.Pos, dock, _liftPath)) continue;
                best = sp;
                bestD = d;
                for (int i = 0; i < list.Count; i++) if (Ready(ctx, s.Item(list[i]), order.Id)) { item = list[i]; break; }
            }
            return best != null && TryStartLift(s, ctx, w, -1, HandlingStep.LoadTruck, item, best.Id, truck.Id);
        }

        /// <summary>출고 칸에 있는 물건 목록 (바닥 더미 또는 세워 둔 대차). 없으면 null.</summary>
        static System.Collections.Generic.List<int> LoadList(GameState s, string spotId) => s.FloorAt(spotId)?.Items ?? s.CartAt(spotId)?.Items;

        /// <summary>2인 상차: 출고 칸에서 물건을 뺀다.</summary>
        static void TakeForTruck(GameState s, HaulTask t)
        {
            LoadList(s, t.SourceSpot)?.Remove(t.ItemId);
            var f = s.FloorAt(t.SourceSpot);
            if (f != null && f.Items.Count == 0) s.FloorStacks.Remove(f);
            s.CartAt(t.SourceSpot)?.ResetIfEmpty();
        }

        static GridPos DockSpot(StepContext ctx) => ctx.Factory.DockOut.WorkSpots[0];

        /// <summary>주문의 완성품이 다 끝난 상태(포장까지)인지.</summary>
        static bool Ready(StepContext ctx, Item it, int orderId)
            => it.OrderId == orderId && it.StepIndex >= ctx.Data.Product(it.ProductId).Route.Length;

        /// <summary>
        /// 실을 물건이 있는 곳 중 도크에서 가장 가까운 곳: 출고 영역 바닥 더미, 출고 칸에 세워 둔 대차, 마지막 공정 완료 대차
        /// (예약·끌기 중이 아닌 것). 없으면 false.
        /// </summary>
        static bool FindLoadSource(GameState s, StepContext ctx, Order order, GridPos dock, out Cart cart, out FloorStack stack, out GridPos pos)
        {
            cart = null; stack = null; pos = default;
            int best = int.MaxValue;
            foreach (var f in s.FloorStacks)
            {
                if (!Has(s, ctx, f.Items, order.Id)) continue;
                var p = ctx.Spots.Get(f.SpotId).Pos;
                int d = Math.Abs(p.X - dock.X) + Math.Abs(p.Y - dock.Y);
                if (d < best) { best = d; stack = f; cart = null; pos = p; }
            }
            foreach (var c in s.Carts)
            {
                if (c.SpotId == null || c.ReservedBy >= 0 || c.HaulerId >= 0 || c.IsEmpty || !Has(s, ctx, c.Items, order.Id)) continue;
                var sp = ctx.Spots.Get(c.SpotId);
                if (sp.Kind != SpotKind.Outbound && !IsLastOutput(ctx, sp.Id)) continue;
                int d = Math.Abs(sp.Pos.X - dock.X) + Math.Abs(sp.Pos.Y - dock.Y);
                if (d < best) { best = d; cart = c; stack = null; pos = sp.Pos; }
            }
            return best != int.MaxValue;
        }

        static bool IsLastOutput(StepContext ctx, string spotId)
        {
            var outs = ctx.Spots.StationOut;
            for (int i = outs.Length - 1; i >= 0; i--)
                if (outs[i] != null) return outs[i].Id == spotId;
            return false;
        }

        static bool Has(GameState s, StepContext ctx, System.Collections.Generic.List<int> ids, int orderId)
        {
            for (int i = 0; i < ids.Count; i++) if (Ready(ctx, s.Item(ids[i]), orderId)) return true;
            return false;
        }

        void RunTruckLoad(GameState s, StepContext ctx, Worker w, HaulTask t)
        {
            var truck = FindTruck(s, t.TruckId);
            var order = truck == null ? null : s.Order(truck.OrderId);
            var tr = ctx.Data.Events.Truck;
            switch (t.Phase)
            {
                case HaulPhase.LoadPickWalk:
                {
                    if (order == null || SourceList(s, t) == null || !Has(s, ctx, SourceList(s, t), order.Id)) { CancelTask(s, w); return; }
                    if (!Arrived(w)) return;
                    Face(w, t.ParkPos);
                    t.Phase = HaulPhase.LoadPick;
                    t.Remaining = tr.LoadSecondsPerUnit * 0.5;
                    w.State = WorkerState.Loading;
                    return;
                }
                case HaulPhase.LoadPick:
                {
                    t.Remaining -= ctx.Dt;
                    if (t.Remaining > 1e-9) return;
                    var list = SourceList(s, t);
                    int id = -1;
                    if (order != null && list != null)
                        for (int i = 0; i < list.Count; i++) if (Ready(ctx, s.Item(list[i]), order.Id)) { id = list[i]; list.RemoveAt(i); break; }
                    if (id >= 0)
                    {
                        var it = s.Item(id);
                        it.State = ItemState.Carried;
                        it.Location = "worker." + w.Id;
                        t.Load.Add(id);
                        ProductionOps.NoteProgress(s);
                    }
                    CleanSource(s, t);
                    list = SourceList(s, t);
                    bool more = id >= 0 && t.Load.Count < (ctx.Data.Product(s.Item(id).ProductId).Need(HandlingStep.LoadTruck) == 2 ? 1 : tr.LoadCarryMax) && order.Delivered + t.Load.Count < order.Qty && list != null && Has(s, ctx, list, order.Id);
                    if (more) { t.Remaining += tr.LoadSecondsPerUnit * 0.5; return; }
                    if (t.Load.Count == 0) { CancelTask(s, w); return; }
                    // 다 들었으면 대차 예약을 풀고 도크로
                    var c = t.CartId >= 0 ? s.Cart(t.CartId) : null;
                    if (c != null && c.ReservedBy == t.Id) c.ReservedBy = -1;
                    t.CartId = -1;
                    t.Phase = HaulPhase.LoadCarry;
                    w.State = WorkerState.Carrying;
                    PathTo(ctx, w, DockSpot(ctx));
                    return;
                }
                case HaulPhase.LoadCarry:
                {
                    if (!Arrived(w)) return;
                    var tp = ctx.Factory.DockOut.TruckPos;
                    Face(w, new GridPos(tp.X, w.Tile.Y));
                    t.Phase = HaulPhase.LoadPut;
                    t.Remaining = tr.LoadSecondsPerUnit * 0.5;
                    w.State = WorkerState.Loading;
                    return;
                }
                case HaulPhase.LoadPut:
                {
                    t.Remaining -= ctx.Dt;
                    if (t.Remaining > 1e-9) return;
                    int id = t.Load[t.Load.Count - 1];
                    t.Load.RemoveAt(t.Load.Count - 1);
                    var it = s.Item(id);
                    it.State = ItemState.Loaded;
                    it.Location = null;
                    if (order != null) order.Delivered++;
                    ProductionOps.NoteProgress(s);
                    ctx.Events.Emit(new ItemPlaced(id, "truck"));
                    if (t.Load.Count == 0) { FinishTask(s, w); return; }
                    t.Remaining += tr.LoadSecondsPerUnit * 0.5;
                    return;
                }
            }
        }

        /// <summary>상차 일이 집는 곳의 아이템 목록 (대차 또는 바닥 더미). 없어졌으면 null.</summary>
        static System.Collections.Generic.List<int> SourceList(GameState s, HaulTask t)
        {
            if (t.CartId >= 0) return s.Cart(t.CartId)?.Items;
            return t.StackSpot != null ? s.FloorAt(t.StackSpot)?.Items : null;
        }

        /// <summary>빈 바닥 더미는 지우고, 빈 대차는 품목·닫힘을 초기화한다.</summary>
        static void CleanSource(GameState s, HaulTask t)
        {
            if (t.CartId >= 0) { s.Cart(t.CartId)?.ResetIfEmpty(); return; }
            var f = t.StackSpot != null ? s.FloorAt(t.StackSpot) : null;
            if (f != null && f.Items.Count == 0) s.FloorStacks.Remove(f);
        }
    }
}
