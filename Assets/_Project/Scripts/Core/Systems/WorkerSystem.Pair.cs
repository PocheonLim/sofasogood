using System;
using SofaSoGood.Core.Data;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Sim;

namespace SofaSoGood.Core.Systems
{
    /// <summary>
    /// 2인 작업 (SPEC 7.3 "공장 자동화 원칙"): 둘이 하는 품목(침대)의 조립·포장·들기는 혼자도 할 수 있고(느림), 둘이면 정확히 2배 빠르다. 정원은 둘이다.
    /// 짝을 기다리며 서 있지 않는다: 혼자 시작하고, 손이 빈 사람이 생기면 합류한다.
    /// </summary>
    public sealed partial class WorkerSystem
    {
        /// <summary>조립(내려놓는 자리가 있음)·포장(내려놓는 자리에서 받음) 스테이션인지.</summary>
        public static bool IsPairStation(StepContext ctx, int i) => i >= 0 && (ctx.Spots.StationDrops[i].Count > 0 || Logistics.IsCarryFed(ctx, i));

        /// <summary>아이템의 지금 공정이 2인 공정인지 (품목의 필요 인원 2명).</summary>
        static bool PairProcess(StepContext ctx, Item it)
        {
            var route = ctx.Data.Product(it.ProductId).Route;
            return it.StepIndex < route.Length && route[it.StepIndex].RequiredWorkers >= 2;
        }

        /// <summary>포장 완료품을 내려놓을 곳이 있는지: 받을 수 있는 완료 대차, 또는 대차가 없을 때 가까운 출고 칸.</summary>
        bool PackedPlace(GameState s, StepContext ctx, int pack, Item it)
        {
            var o = ctx.Spots.StationOut[pack];
            var c = o == null ? null : s.CartAt(o.Id);
            if (c != null) return !c.Closed && (c.IsEmpty || c.ProductId == it.ProductId) && c.Items.Count < ctx.Data.Product(it.ProductId).CartCapFor(ctx.Data.Process(s.Stations[pack].Process).DoneStage);
            return DirectOutbound(s, ctx, pack, it, null) != null;
        }

        /// <summary>w가 스테이션 i의 작업 자리에 서 있는지 (운반 중이 아님).</summary>
        static bool StandsAt(GameState s, Worker w, int i) => w.Task == null && w.Clear == null && !w.Fired && w.TargetStation == s.Stations[i].Id && AtSpot(w);

        /// <summary>조립한 물건을 내려놓지 않고 바로 포장대에 올릴 수 있는지: 포장대가 비었고 그리로 오는 물건이 없고, 먼저 포장할 높은 순위 물건이 바닥에 없다.</summary>
        bool PackReady(GameState s, StepContext ctx, int asm, Item it)
        {
            int pack = Logistics.CarryTarget(ctx, asm);
            if (pack < 0 || s.Stations[pack].Current >= 0 || LoadPackLiftActive(s) || Logistics.CarryHeadingTo(s, pack) || !PackedPlace(s, ctx, pack, it)) return false;
            if (TeamAt(s, ctx, pack) >= 2) return false; // 포장 팀이 따로 있다: 내려놓으면 포장 팀이 올린다
            var first = Logistics.EarliestOnDrops(s, ctx, asm, out _);
            return first == null || OrderPriority.Rank(s, first.OrderId) >= OrderPriority.Rank(s, it.OrderId);
        }

        /// <summary>다른 작업대에서 한 명이 혼자 하고 있는 2인 작업 (합류할 자리가 있음). 없으면 -1.</summary>
        static int HalfStaffed(GameState s, StepContext ctx, int except)
        {
            for (int i = 0; i < s.Stations.Count; i++)
            {
                if (i == except || !IsPairStation(ctx, i)) continue;
                var st = s.Stations[i];
                if (st.Current >= 0 && st.Progress < 1 && PairProcess(ctx, s.Item(st.Current)) && Claimed(s, st.Id, null) == 1) return i;
            }
            return -1;
        }

        /// <summary>
        /// 스테이션 i에서 다 만든 2인 물건을 옮긴다 (조립: 포장대가 비었으면 바로 포장대로, 아니면 내려놓는 자리로. 포장: 완료 대차로).
        /// 작업대에 사람이 있으면 그 사람이 한다. 포장을 마친 둘 중 한 명은 혼자 조립하는 사람이 있으면 그리로 가고, 남은 사람이 혼자 내린다.
        /// </summary>
        bool TryMoveFinished(GameState s, StepContext ctx, Worker w, int i)
        {
            var st = s.Stations[i];
            var pairStep = PairOutStep(s, ctx, i);
            if (pairStep == null || LiftFor(s, st.Current) != null) return false;
            var it = s.Item(st.Current);
            var step = pairStep.Value;
            if (step == HandlingStep.DropAssembled)
            {
                if (PackReady(s, ctx, i, it) && !Reserved(s, ctx, Logistics.CarryTarget(ctx, i), w)) step = HandlingStep.LoadPack; // 포장 팀이 있으면 내려놓고 팀에 맡긴다 (M2R)
                else if (Logistics.FreeDropFor(s, ctx, i) == null) return false;
            }
            else if (!PackedPlace(s, ctx, i, it)) return false;
            Worker mate = null;
            bool here = StandsAt(s, w, i);
            for (int k = 0; k < s.Workers.Count; k++)
            {
                var o = s.Workers[k];
                if (o == w || !StandsAt(s, o, i)) continue;
                if (!here) return false;
                mate = o;
            }
            bool team = mate != null && Role(ctx, w) == i && Role(ctx, mate) == i; // 포장 팀은 흩어지지 않는다
            int half = step == HandlingStep.DropPacked && mate != null && !team ? HalfStaffed(s, ctx, i) : -1;
            if (half >= 0)
            {
                var go = Leaver(s, w, mate, half, i);
                var stay = go == w ? mate : w;
                var def = ctx.Factory.Stations[half];
                if (NearestFreeSpot(s, ctx, def, go, out var spot))
                {
                    EndHelp(go);
                    go.CommitItem = -1;
                    GoTo(s, ctx, go, def.Id, spot, go.Assignment != def.Id);
                    TryStartLift(s, ctx, stay, i, step, it.Id, null);
                    return true;
                }
            }
            return TryStartLift(s, ctx, w, i, step, it.Id, null, -1, mate ?? LiftMate(s, ctx, w, LiftStepStation(ctx, i, step)));
        }

        /// <summary>둘 중 to 스테이션으로 갈 사람: to 담당 → from 담당이 아닌 쪽 → ID가 작은 쪽.</summary>
        static Worker Leaver(GameState s, Worker a, Worker b, int to, int from)
        {
            string t = s.Stations[to].Id, f = s.Stations[from].Id;
            int x = a.Assignment == t ? 0 : a.Assignment != f ? 1 : 2, y = b.Assignment == t ? 0 : b.Assignment != f ? 1 : 2;
            if (x != y) return x < y ? a : b;
            return a.Id < b.Id ? a : b;
        }

        static int LiftStepStation(StepContext ctx, int i, HandlingStep step) => step == HandlingStep.LoadPack ? Logistics.CarryTarget(ctx, i) : i;

        /// <summary>일 없이 쉬는 중인지 (지난 판단에서 할 일을 찾지 못했다).</summary>
        static bool Resting(Worker o) => !o.Fired && o.Task == null && o.Clear == null && o.State == WorkerState.Idle && o.RestSeconds > 0;

        /// <summary>내려놓는 자리의 2인 물건을 포장대로 옮긴다 (쉬는 사람이 있으면 둘이, 없으면 혼자).</summary>
        bool TryLoadPack(GameState s, StepContext ctx, Worker w, int pack)
        {
            if (!Logistics.IsCarryFed(ctx, pack) || Reserved(s, ctx, pack, w) || s.Stations[pack].Current >= 0 || LoadPackLiftActive(s) || Logistics.CarryHeadingTo(s, pack)) return false;
            int asm = ctx.Spots.InputFrom[pack];
            var next = Logistics.EarliestOnDrops(s, ctx, asm, out var sp);
            if (next == null || !NeedsPair(s, ctx, next.ProductId, HandlingStep.LoadPack) || !PackedPlace(s, ctx, pack, next)) return false;
            return TryStartLift(s, ctx, w, asm, HandlingStep.LoadPack, next.Id, sp.Id, -1, LiftMate(s, ctx, w, pack));
        }

        /// <summary>작업 자리 i에 서서 할 일이 있는지 (2인 물건의 포장대는 물건이 올라온 뒤에만).</summary>
        static bool CanWork(GameState s, StepContext ctx, int i)
        {
            if (MachineDown(s, ctx, i) || WorkCount(s, ctx.Spots, i) == 0) return false;
            if (s.Stations[i].Current >= 0 || !Logistics.IsCarryFed(ctx, i)) return true;
            int id = NextInputItem(s, ctx.Spots, i);
            return id < 0 || !NeedsPair(s, ctx, s.Item(id).ProductId, HandlingStep.LoadPack);
        }

        /// <summary>w가 (자기 담당이 아니어도) 지금 할 수 있는 일이 있는지. 서서 기다리던 직원이 기다림을 그만둘지 판단한다.</summary>
        bool HasWork(GameState s, StepContext ctx, Worker w)
        {
            int own = WorkerOps.StationIndex(ctx.Factory, w.Assignment);
            for (int i = 0; i < s.Stations.Count; i++)
            {
                if (!s.Multitask && (own < 0 || ctx.Spots.MainOf[i] != own)) continue;
                var st = s.Stations[i];
                if (PairOutStep(s, ctx, i) != null && LiftFor(s, st.Current) == null && Claimed(s, st.Id, w) == 0
                    && (ctx.Spots.StationDrops[i].Count > 0 ? Logistics.FreeDropFor(s, ctx, i) != null : PackedPlace(s, ctx, i, s.Item(st.Current)))) return true;
                if (!CanWork(s, ctx, i)) continue;
                foreach (var p in ctx.Factory.Stations[i].OperatorSpots) if (Occupant(s, p, w) == null) return true;
            }
            return false;
        }

        /// <summary>
        /// 둘이 포장대에 올린 뒤: 조립할 것이 남았고 쉬는 사람이 있으면, 둘 중 한 명(조립 담당)은 다음 조립을 시작하러 가고 쉬던 사람이 그 자리에서 포장을 돕는다.
        /// </summary>
        void SplitAfterLoad(GameState s, StepContext ctx, Worker a, Worker b, int pack)
        {
            int asm = ctx.Spots.InputFrom[pack];
            if (asm < 0 || s.Stations[asm].Current >= 0 || !CanWork(s, ctx, asm)) return;
            if (Role(ctx, a) == pack && Role(ctx, b) == pack) return; // 포장 팀은 흩어지지 않는다
            if (Reserved(s, ctx, asm, a) && Reserved(s, ctx, asm, b) || Reserved(s, ctx, pack, a) || Reserved(s, ctx, pack, b)) return; // 팀 공정은 팀끼리 (M2R)
            Worker third = null;
            for (int i = 0; i < s.Workers.Count; i++)
            {
                var o = s.Workers[i];
                if (o == a || o == b || o.Fired || o.Task != null || o.Clear != null || o.TargetStation != null || Role(ctx, o) == asm || Reserved(s, ctx, pack, o)) continue;
                if (third == null || (o.Assignment == s.Stations[pack].Id && third.Assignment != o.Assignment)) third = o;
            }
            if (third == null) return;
            var go = Leaver(s, a, b, asm, pack);
            if (!NearestFreeSpot(s, ctx, ctx.Factory.Stations[asm], go, out var spot)) return;
            var freed = go.TargetSpot;
            // 포장대 작업 자리가 아닌 칸에 남았으면(내려놓은 자리) 그 칸을 이어받게 하지 않는다
            if (!go.HasTargetSpot || !IsOperatorSpot(ctx.Factory.Stations[pack], freed)) return;
            EndHelp(go);
            go.CommitItem = -1;
            GoTo(s, ctx, go, s.Stations[asm].Id, spot, go.Assignment != s.Stations[asm].Id);
            GoTo(s, ctx, third, s.Stations[pack].Id, freed, third.Assignment != s.Stations[pack].Id);
        }

        /// <summary>두 사람이 포장대 pack으로 물건을 들고 오는 중이고, 그중 한 명이 돌아가 시작할 조립이 남았는지.</summary>
        static bool PackComing(GameState s, StepContext ctx, int pack)
        {
            if (!Logistics.IsCarryFed(ctx, pack)) return false;
            int asm = ctx.Spots.InputFrom[pack];
            if (s.Stations[asm].Current >= 0 && s.Stations[asm].Progress < 1 || InputCount(s, ctx.Spots, asm) == 0) return false;
            for (int i = 0; i < s.Workers.Count; i++)
            {
                var t = s.Workers[i].Task;
                if (t != null && t.Kind == HaulKind.Lift && t.LiftStep == HandlingStep.LoadPack && t.PartnerId >= 0) return true;
            }
            return false;
        }

        // ───────────── 혼자 들기 ─────────────

        /// <summary>짝 없이 혼자 든다 (느림). 내려놓을 곳이나 설 자리가 없으면 잠깐 기다렸다가 놓는다.</summary>
        void BeginSoloLift(GameState s, StepContext ctx, Worker w, HaulTask t)
        {
            GridPos stand = default;
            bool ok = LiftTarget(s, ctx, t, out var goal);
            if (ok && t.LiftStep == HandlingStep.LoadPack) ok = NearestFreeSpot(s, ctx, ctx.Factory.Stations[Logistics.CarryTarget(ctx, t.StationIndex)], w, out stand);
            else if (ok) stand = t.LiftStep == HandlingStep.LoadTruck ? goal : Logistics.Approach(s, ctx, w.Tile, goal);
            if (!ok)
            {
                t.WaitSeconds += ctx.Dt;
                if (t.WaitSeconds > ctx.Data.Workers.DecisionInterval) CancelLift(s, w);
                return;
            }
            t.PartnerId = -1;
            t.Solo = true;
            t.Leader = true;
            t.HasPark = false;
            TakeLifted(s, ctx, w, t);
            t.Phase = HaulPhase.LiftCarry;
            PathTo(ctx, w, stand);
        }

        /// <summary>들 물건을 그 자리에서 빼서 손에 든다.</summary>
        static void TakeLifted(GameState s, StepContext ctx, Worker w, HaulTask t)
        {
            var item = s.Item(t.ItemId);
            if (t.LiftStep == HandlingStep.LoadTruck) TakeForTruck(s, t);
            else if (t.SourceSpot != null) Logistics.TakeFromDrop(s, t.SourceSpot, t.ItemId);
            else
            {
                var st = s.Stations[t.StationIndex];
                st.Current = -1;
                st.Progress = 0;
                st.Blocked = null;
                ctx.Events.Emit(new ItemProcessed(st.Id, item.Id));
            }
            item.State = ItemState.Carried;
            item.Location = "worker." + w.Id;
            ProductionOps.NoteProgress(s);
        }

        /// <summary>혼자 든 물건을 놓을 곳 (바라볼 칸).</summary>
        static GridPos SoloGoal(StepContext ctx, HaulTask t)
        {
            if (t.LiftStep == HandlingStep.LoadTruck) return ctx.Factory.DockOut.TruckPos;
            return t.LiftStep == HandlingStep.LoadPack ? TableAnchor(ctx.Factory.Stations[Logistics.CarryTarget(ctx, t.StationIndex)]) : ctx.Spots.Get(t.StackSpot).Pos;
        }

        // ───────────── 합치기 ─────────────

        /// <summary>
        /// 합치기: 물건이 든 투입 대차에 자리가 있고 앞 공정 완료 대차·파렛트에 같은 품목이 mergeMaxItems개 이하로 남았으면,
        /// 일 없는 직원이 하나씩 들어 그 투입 대차로 옮긴다. 없으면 null.
        /// </summary>
        HaulTask FindMerge(GameState s, StepContext ctx)
        {
            int few = ctx.Data.Balance.Logistics.MergeMaxItems;
            for (int i = 0; i < s.Stations.Count; i++)
            {
                var inSpot = ctx.Spots.StationIn[i];
                if (inSpot == null || ctx.Spots.MainOf[i] != i) continue;
                var c = s.CartAt(inSpot.Id);
                if (c == null || c.IsEmpty || c.ReservedBy >= 0) continue;
                if (c.Items.Count >= ProductionOps.Capacity(s, ctx.Data, c) || ctx.Data.Product(c.ProductId).HandCarryMaxFor(ProductionOps.Stage(ctx.Data, s.Item(c.Items[0]))) <= 0) continue;
                int up = Logistics.Upstream(ctx, i);
                string src = null;
                int cart = NearbyCart(s, ctx, i, c);
                if (cart >= 0) return new HaulTask { Kind = HaulKind.HandCarry, StationIndex = i, TargetSpot = inSpot.Id, CartId = cart, Wait = true };
                if (up < 0)
                {
                    int left = 0;
                    foreach (var p in s.Pallets)
                    {
                        if (p.ProductId != c.ProductId || p.Items.Count == 0 || !ProductionOps.SameLot(s, s.Item(p.Items[ProductionOps.PickEarliest(s, p.Items)]), s.Item(c.Items[0]))) continue;
                        left += p.Items.Count;
                        if (!HandSourceTaken(s, p.SpotId)) src = p.SpotId;
                    }
                    if (left > few || Logistics.UnloadingMore(s, c.ProductId)) src = null;
                }
                else
                    foreach (int k in ctx.Spots.Lanes[up])
                    {
                        var o = s.CartAt(ctx.Spots.StationOut[k].Id);
                        if (o == null || o.IsEmpty || o.ReservedBy >= 0 || o.Items.Count > few || !ProductionOps.SameLot(s, s.Item(o.Items[0]), s.Item(c.Items[0])) || !Logistics.LotReady(s, ctx, o) || Logistics.LotSplit(s, ctx, o)) continue;
                        src = o.SpotId;
                        cart = o.Id;
                        break;
                    }
                if (src != null) return new HaulTask { Kind = HaulKind.HandCarry, StationIndex = i, SourceSpot = src, TargetSpot = inSpot.Id, CartId = cart, Wait = true };
            }
            return null;
        }

        /// <summary>투입 대차 into와 합치면 대차 하나에 다 들어가는, 근처 바닥에 세워 둔 같은 공정행 대차의 ID. 없으면 -1.</summary>
        static int NearbyCart(GameState s, StepContext ctx, int i, Cart into)
        {
            int best = -1, bestD = int.MaxValue;
            var at = ctx.Spots.StationIn[i].Pos;
            for (int k = 0; k < s.Carts.Count; k++)
            {
                var o = s.Carts[k];
                if (!o.Parked || o.IsEmpty || o.HaulerId >= 0 || o.ReservedBy >= 0 || s.CartOrderFor(o.Id) != null || !ProductionOps.SameLot(s, s.Item(o.Items[0]), s.Item(into.Items[0]))) continue;
                if (o.Items.Count + into.Items.Count > ProductionOps.Capacity(s, ctx.Data, into) || ProductionOps.NextProcess(ctx.Data, s.Item(o.Items[0])) != s.Stations[i].Process) continue;
                int d = Far(o.ParkPos, at);
                if (d > NearCartTiles || d >= bestD) continue;
                best = o.Id;
                bestD = d;
            }
            return best;
        }

        /// <summary>합친 뒤 빈 대차를 치운다: 앞 공정 완료 자리가 비었으면 그리로, 아니면 빈 대기 칸, 그것도 없으면 남는 대차 칸으로.</summary>
        HaulTask FindClearEmptied(GameState s, StepContext ctx, int station, int cartId)
        {
            var c = s.Cart(cartId);
            if (c == null || !c.Parked || !c.IsEmpty || c.HaulerId >= 0 || c.ReservedBy >= 0) return null;
            int up = station < 0 ? -1 : Logistics.Upstream(ctx, station);
            var to = up < 0 ? null : ctx.Spots.StationOut[up];
            if (to == null || !Logistics.SpotFree(s, to.Id))
            {
                to = null;
                var all = ctx.Spots.All;
                for (int k = 0; k < all.Count && to == null; k++) if (all[k].Kind == SpotKind.Stage && Logistics.SpotFree(s, all[k].Id)) to = all[k];
            }
            if (to != null) return new HaulTask { Kind = HaulKind.ReturnEmpty, StationIndex = station, CartId = cartId, TargetSpot = to.Id };
            // 자리가 다 찼으면 남는 대차가 처음 서 있던 빈 칸으로
            foreach (var p in ctx.Factory.Carts)
                {
                    if (ctx.Spots.At(p) != null || !Logistics.IsFreeFloor(s, ctx, p)) continue;
                    if (s.CartOrderFor(cartId) == null) s.CartOrders.Add(new CartOrder { CartId = cartId, Target = p, Auto = true });
                    return Logistics.FindCartOrder(s, ctx);
                }
            return null;
        }

        /// <summary>
        /// 손으로 합친 뒤 치울 자리가 없어 바닥에 남은 빈 대차(StrayCarts)를 치우는 일 (M2R). 플레이어가 옮겨 둔 대차는 건드리지 않는다. 없으면 null.
        /// </summary>
        HaulTask FindStrayEmpty(GameState s, StepContext ctx)
        {
            for (int i = s.StrayCarts.Count - 1; i >= 0; i--)
            {
                var c = s.Cart(s.StrayCarts[i]);
                if (c == null || !c.Parked || !c.IsEmpty || s.CartOrderFor(c.Id) != null) { s.StrayCarts.RemoveAt(i); continue; } // 옮기는 중이거나 다시 쓰였다
                if (c.HaulerId >= 0 || c.ReservedBy >= 0) continue;
                var t = FindClearEmptied(s, ctx, -1, c.Id);
                if (t != null) { s.StrayCarts.RemoveAt(i); return t; }
            }
            return null;
        }

        /// <summary>투입 대차 근처로 보는 거리(칸).</summary>
        const int NearCartTiles = 5;

        /// <summary>그 자리에서 손으로 나르는 직원이 이미 있는지.</summary>
        static bool HandSourceTaken(GameState s, string spotId)
        {
            for (int i = 0; i < s.Workers.Count; i++)
                if (s.Workers[i].Task != null && s.Workers[i].Task.Kind == HaulKind.HandCarry && s.Workers[i].Task.SourceSpot == spotId) return true;
            return false;
        }
    }
}
