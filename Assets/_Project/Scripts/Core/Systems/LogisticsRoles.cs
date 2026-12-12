using SofaSoGood.Core.Data;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Sim;

namespace SofaSoGood.Core.Systems
{
    /// <summary>
    /// 공정별 운반 일 (M1.9R·M1.10R, SPEC 7.3, docs/specs/M1R-logistics.md 14·15장).
    /// 가공: 빈 투입 대차를 끌고 가서 자재를 싣고 온다.
    /// 엣지·조립: 빈 투입 대차를 앞 공정 완료 자리 옆 대기 칸에 세우고 (기다렸다가) 맞바꿔 가져온다.
    /// 포장: 완료 대차가 차면 출고로 옮긴다.
    /// </summary>
    public static partial class Logistics
    {
        /// <summary>
        /// 스테이션 index의 투입 대차를 채우는 앞 공정 스테이션 (공정 순서상 바로 앞 공정이면서 완료 대차 자리가 있는 곳).
        /// 첫 공정(자재를 받음)이거나 투입 대차가 없으면 -1.
        /// </summary>
        public static int Upstream(StepContext ctx, int index)
        {
            if (ctx.Spots.StationIn[index] == null) return -1;
            var ps = ctx.Data.Processes;
            string process = ctx.Factory.Stations[index].Process;
            int r = -1;
            for (int i = 0; i < ps.Count; i++) if (ps[i].Id == process) r = i;
            if (r <= 0) return -1;
            string prev = ps[r - 1].Id;
            var st = ctx.Factory.Stations;
            for (int i = 0; i < st.Length; i++)
                if (st[i].Process == prev && ctx.Spots.StationOut[i] != null) return i;
            return -1;
        }

        /// <summary>스테이션 index의 완료 대차를 받아 가는 다음 공정 스테이션. 없으면 -1.</summary>
        public static int Downstream(StepContext ctx, int index)
        {
            for (int i = 0; i < ctx.Factory.Stations.Length; i++) if (Upstream(ctx, i) == index) return i;
            return -1;
        }

        /// <summary>w가 스테이션 index의 담당이거나 지금 거기서 일하는지.</summary>
        static bool WorksAt(GameState s, Worker w, int index)
            => w.Assignment == s.Stations[index].Id || w.TargetStation == s.Stations[index].Id || w.HelpIndex == index;

        /// <summary>스테이션 index에 (except 말고) 일할 사람이 있는지: 담당 직원이 있거나, 누가 거기서 일하는 중이거나 일하러 오는 중이다.</summary>
        public static bool Staffed(GameState s, int index, Worker except)
        {
            for (int i = 0; i < s.Workers.Count; i++)
            {
                var o = s.Workers[i];
                if (o.Fired) continue;
                if (o.Assignment == s.Stations[index].Id) return true;
                if (o == except) continue;
                if (o.TargetStation == s.Stations[index].Id || o.HelpIndex == index || (o.Task != null && o.Task.StationIndex == index)) return true;
            }
            return false;
        }

        /// <summary>마지막 공정(완성품을 만드는 공정, 포장) 스테이션인지.</summary>
        public static bool IsFinalStation(StepContext ctx, int index)
        {
            var ps = ctx.Data.Processes;
            return ps.Count > 0 && ctx.Factory.Stations[index].Process == ps[ps.Count - 1].Id;
        }

        /// <summary>스테이션(가공 라인이면 작업 자리 모두) 완료 대차에 쌓인 아이템 수.</summary>
        public static int OutCount(GameState s, StepContext ctx, int index)
        {
            int n = 0;
            foreach (int k in ctx.Spots.Lanes[ctx.Spots.MainOf[index]])
            {
                var o = ctx.Spots.StationOut[k];
                var c = o == null ? null : s.CartAt(o.Id);
                if (c != null) n += c.Items.Count;
            }
            return n;
        }

        /// <summary>스테이션(가공 라인이면 작업 자리 중 하나라도)에서 처리 중인지.</summary>
        static bool Busy(GameState s, StepContext ctx, int index)
        {
            foreach (int k in ctx.Spots.Lanes[ctx.Spots.MainOf[index]]) if (s.Stations[k].Current >= 0) return true;
            return false;
        }

        /// <summary>앞 공정 up(가공 라인이면 작업 자리들) 중 완료 대차를 가져올 자리: 묶음이 다 모인 대차(먼저 처리할 주문부터) → 많이 쌓인 대차 → 첫 자리.</summary>
        public static int SourceLane(GameState s, StepContext ctx, int up)
        {
            int best = up, bestRank = -1;
            Item bestItem = null;
            foreach (int k in ctx.Spots.Lanes[up])
            {
                var o = ctx.Spots.StationOut[k];
                var c = o == null ? null : s.CartAt(o.Id);
                if (c == null || c.ReservedBy >= 0) continue;
                int rank = c.Items.Count + (LotReady(s, ctx, c) ? 1000 : 0);
                var first = c.IsEmpty ? null : s.Item(c.Items[ProductionOps.PickEarliest(s, c.Items)]);
                bool both = rank >= 1000 && bestRank >= 1000 && !ProductionOps.SameOrderGroup(s, first.OrderId, bestItem.OrderId);
                if (both ? !OrderPriority.Before(s, first, bestItem) : rank <= bestRank) continue;
                bestRank = rank;
                best = k;
                bestItem = first;
            }
            return best;
        }

        /// <summary>앞으로 스테이션 index에 올 아이템 하나. 없으면 null.</summary>
        public static Item HeadingItem(GameState s, StepContext ctx, int index)
        {
            string process = s.Stations[index].Process;
            for (int i = 0; i < s.Items.Count; i++)
            {
                var it = s.Items[i];
                if (it.State == ItemState.Loaded) continue;
                var route = ctx.Data.Product(it.ProductId).Route;
                for (int k = it.StepIndex; k < route.Length; k++) if (route[k].Process == process) return it;
            }
            return null;
        }

        /// <summary>남는 빈 대차 수: 바닥이나 출고 칸에 서 있고 아무도 쓰지 않는 것.</summary>
        public static int SpareEmpties(GameState s, StepContext ctx)
        {
            int n = 0;
            for (int i = 0; i < s.Carts.Count; i++)
            {
                var c = s.Carts[i];
                if (!c.IsEmpty || c.ReservedBy >= 0 || c.HaulerId >= 0 || s.CartOrderFor(c.Id) != null) continue;
                if (c.Parked || ctx.Spots.Get(c.SpotId)?.Kind == SpotKind.Outbound) n++;
            }
            return n;
        }

        /// <summary>
        /// 모아 두기: 조립 앞 공정(엣지)의 완료 대차가 찼는데 조립 투입 대차가 아직 차 있으면, 남는 빈 대차가 있는 한 찬 대차를 조립대 쪽 바닥에 세워 둔다.
        /// i는 공급을 찾는 스테이션 (조립 또는 그 앞 공정). 없으면 null.
        /// </summary>
        public static HaulTask FindStock(GameState s, StepContext ctx, int i)
        {
            int asm = ctx.Spots.StationDrops[i].Count > 0 ? i : Downstream(ctx, i);
            if (asm < 0 || ctx.Spots.StationDrops[asm].Count == 0) return null;
            int up = Upstream(ctx, asm);
            if (up < 0) return null;
            var src = ctx.Spots.StationOut[up];
            var c = s.CartAt(src.Id);
            var inCart = s.CartAt(ctx.Spots.StationIn[asm].Id);
            if (c == null || !c.Closed || c.ReservedBy >= 0 || inCart == null || inCart.IsEmpty || SpareEmpties(s, ctx) == 0) return null;
            string next = s.Stations[asm].Process;
            int kept = 0;
            for (int k = 0; k < s.Carts.Count; k++)
                if (s.Carts[k].Parked && !s.Carts[k].IsEmpty && ProductionOps.NextProcess(ctx.Data, s.Item(s.Carts[k].Items[0])) == next) kept++;
            for (int k = 0; k < s.Workers.Count; k++) if (s.Workers[k].Task != null && s.Workers[k].Task.Kind == HaulKind.Stock) kept++;
            if (kept >= ctx.Data.Balance.Logistics.StockMaxCarts) return null;
            // 조립 투입 자리에서 두 칸 떨어진 곳부터 (바로 옆은 맞바꿀 때 쓴다)
            var at = ctx.Spots.StationIn[asm].Pos;
            for (int r = 2; r <= 6; r++)
                for (int dy = -r; dy <= r; dy++)
                    for (int k = 0; k < 2; k++)
                    {
                        int dx = r - System.Math.Abs(dy);
                        if (k == 1 && dx == 0) continue;
                        var p = new GridPos(at.X + (k == 0 ? dx : -dx), at.Y + dy);
                        if (IsFreeFloor(s, ctx, p)) return new HaulTask { Kind = HaulKind.Stock, StationIndex = asm, CartId = c.Id, SourceSpot = src.Id, ParkPos = p, HasPark = true };
                    }
            return null;
        }

        /// <summary>
        /// 엣지 완료 대차 미리 옮기기: 엣지에 더 들어올 물건이 없는데 완료 대차에 물건이 남았고 조립이 아직 투입 대차를 쓰고 있으면,
        /// 그 대차를 조립 투입 대차 옆 빈 칸에 가져다 둔다. 없으면 null.
        /// </summary>
        public static HaulTask FindBringLast(GameState s, StepContext ctx)
        {
            for (int asm = 0; asm < s.Stations.Count; asm++)
            {
                int up = ctx.Spots.StationDrops[asm].Count > 0 ? Upstream(ctx, asm) : -1;
                if (up < 0) continue;
                var src = ctx.Spots.StationOut[up];
                var c = s.CartAt(src.Id);
                var inCart = s.CartAt(ctx.Spots.StationIn[asm].Id);
                if (c == null || c.IsEmpty || c.ReservedBy >= 0 || inCart == null || inCart.IsEmpty || HasMore(s, ctx, up)) continue;
                var at = ctx.Spots.StationIn[asm].Pos;
                for (int r = 1; r <= 4; r++)
                    for (int dy = -r; dy <= r; dy++)
                        for (int k = 0; k < 2; k++)
                        {
                            int dx = r - System.Math.Abs(dy);
                            if (k == 1 && dx == 0) continue;
                            var p = new GridPos(at.X + (k == 0 ? dx : -dx), at.Y + dy);
                            if (IsFreeFloor(s, ctx, p)) return new HaulTask { Kind = HaulKind.Stock, StationIndex = asm, CartId = c.Id, SourceSpot = src.Id, ParkPos = p, HasPark = true };
                        }
            }
            return null;
        }

        /// <summary>트럭에서 product 자재를 지금 내리고 있는지 (곧 파렛트에 더 놓인다).</summary>
        public static bool UnloadingMore(GameState s, string product, Item lead = null)
        {
            var truck = TruckSystem.DockedTruck(s, TruckKind.Material);
            if (truck == null || truck.Remaining <= 0 || !TruckSystem.LoaderActive(s, truck.Id)) return false;
            var order = s.Order(truck.OrderId);
            return order != null && (product == null || order.ProductId == product) && (lead == null || lead.StepIndex == 0 || ProductionOps.SameOrderGroup(s, order.Id, lead.OrderId));
        }

        /// <summary>파렛트에 process 공정으로 갈 자재가 남아 있는지.</summary>
        static bool PalletItemsFor(GameState s, StepContext ctx, string process)
        {
            foreach (var p in s.Pallets)
                if (p.Items.Count > 0 && ProductionOps.NextProcess(ctx.Data, s.Item(p.Items[0])) == process) return true;
            return false;
        }

        /// <summary>투입 자리로 아이템을 실은 대차가 오고 있는지 (싣고 오는 중·끌고 오는 중).</summary>
        internal static bool InboundLoaded(GameState s, StepContext ctx, int index)
        {
            var inSpot = ctx.Spots.StationIn[index];
            if (inSpot == null) return false;
            for (int i = 0; i < s.Workers.Count; i++)
            {
                var t = s.Workers[i].Task;
                if (t == null) continue;
                if (t.Kind == HaulKind.HandCarry && t.TargetSpot == inSpot.Id) return true;
                if (t.Kind == HaulKind.Gather && t.TargetSpot == inSpot.Id) return true;
                if (t.Kind == HaulKind.Restock && (t.ReturnSpot == inSpot.Id || t.TargetSpot == inSpot.Id || t.SourceSpot == inSpot.Id)) return true;
                if (t.TargetSpot != inSpot.Id || t.Wait) continue;
                var c = t.CartId >= 0 ? s.Cart(t.CartId) : t.Attached >= 0 ? s.Cart(t.Attached) : null;
                if (c != null && !c.IsEmpty) return true;
            }
            return false;
        }

        /// <summary>
        /// 스테이션이 아직 더 만들 것이 있는지: 처리 중·투입에 아이템이 있거나, 투입으로 실은 대차가 오는 중이거나,
        /// 앞 공정 완료 대차에 쌓였거나 앞 공정이 더 만들 것이 있다 (첫 공정은 파렛트 자재).
        /// </summary>
        public static bool HasMore(GameState s, StepContext ctx, int index, int depth = 0)
        {
            var st = s.Stations[index];
            if (Busy(s, ctx, index) || WorkerSystem.InputCount(s, ctx.Spots, index) > 0 || InboundLoaded(s, ctx, index)) return true;
            if (depth > s.Stations.Count) return false;
            int up = Upstream(ctx, index);
            if (up < 0) return ctx.Spots.StationIn[index] != null && PalletItemsFor(s, ctx, st.Process);
            return OutCount(s, ctx, up) > 0 || HasMore(s, ctx, up, depth + 1);
        }

        /// <summary>앞 공정이 지금 무언가 하고 있는지 (처리 중·투입·완료 대차에 아이템, 실은 대차가 오는 중). 당겨 오기 대기를 시작하는 조건.</summary>
        public static bool UpstreamActive(GameState s, StepContext ctx, int up)
        {
            return Busy(s, ctx, up) || WorkerSystem.InputCount(s, ctx.Spots, up) > 0 || OutCount(s, ctx, up) > 0 || InboundLoaded(s, ctx, up);
        }

        /// <summary>
        /// 대기 중인 당겨 오기가 맞바꿀 때가 됐는지: 완료 대차에 이송 묶음이 다 모였다 (LotReady).
        /// </summary>
        public static Cart FetchReady(GameState s, StepContext ctx, HaulTask t)
        {
            var c = s.CartAt(t.SourceSpot);
            if (c == null || c.IsEmpty || c.ReservedBy >= 0) return null;
            return LotReady(s, ctx, c) ? c : null;
        }

        /// <summary>
        /// 엣지·조립의 당겨 오기 대기 (역할 고정): 자기 투입 대차가 비었고 앞 공정이 무언가 하고 있으면,
        /// 빈 투입 대차를 앞 공정 완료 자리 옆 대기 칸에 세우고 기다리는 일. 없으면 null.
        /// </summary>
        public static HaulTask FindFetchWait(GameState s, StepContext ctx, int index)
        {
            var inSpot = ctx.Spots.StationIn[index];
            int up = Upstream(ctx, index);
            if (inSpot == null || up < 0 || SpotTargeted(s, inSpot.Id)) return null;
            var src = ctx.Spots.StationOut[SourceLane(s, ctx, up)];
            var c = s.CartAt(inSpot.Id);
            if (c != null && (!c.IsEmpty || c.ReservedBy >= 0)) return null;
            if (s.CartAt(src.Id) == null) return null; // 완료 자리의 대차를 바꾸는 중: 새 대차가 놓인 뒤에
            if (!UpstreamActive(s, ctx, up) || HandSized(s, ctx, index)) return null;
            for (int i = 0; i < s.Workers.Count; i++)
            {
                var t = s.Workers[i].Task;
                if (t != null && t.Kind == HaulKind.Fetch && t.SourceSpot == src.Id) return null;
            }
            if (c == null)
            {
                // 투입 대차가 없다 (드묾): 찬 대차만 가져올 수 있을 때 가져온다
                var full = s.CartAt(src.Id);
                if (full == null || full.IsEmpty || full.ReservedBy >= 0) return null;
                var probe = new HaulTask { SourceSpot = src.Id };
                if (FetchReady(s, ctx, probe) == null) return null;
                // 묶음이 두 완료 대차에 나뉘어 있으면 근처의 남는 빈 대차로 모아 싣는다
                if (LotSplit(s, ctx, full) && NearestSpareEmpty(s, ctx, src.Pos) is Cart spare)
                    return new HaulTask { Kind = HaulKind.Gather, StationIndex = index, CartId = spare.Id, SourceSpot = spare.SpotId, TargetSpot = inSpot.Id };
                return new HaulTask { Kind = HaulKind.Fetch, StationIndex = index, CartId = full.Id, SourceSpot = src.Id, TargetSpot = inSpot.Id };
            }
            return new HaulTask { Kind = HaulKind.Fetch, Wait = true, StationIndex = index, SwapCartId = c.Id, SourceSpot = src.Id, TargetSpot = inSpot.Id };
        }

        /// <summary>p에서 가장 가까운, 바닥이나 출고 칸에 서 있고 아무도 쓰지 않는 빈 대차. 없으면 null.</summary>
        static Cart NearestSpareEmpty(GameState s, StepContext ctx, GridPos p)
        {
            Cart best = null;
            int bestD = int.MaxValue;
            for (int i = 0; i < s.Carts.Count; i++)
            {
                var c = s.Carts[i];
                if (!c.IsEmpty || c.ReservedBy >= 0 || c.HaulerId >= 0 || s.CartOrderFor(c.Id) != null) continue;
                var at = CartPos(ctx, c);
                if (!at.HasValue || (!c.Parked && ctx.Spots.Get(c.SpotId)?.Kind != SpotKind.Outbound)) continue;
                int d = System.Math.Abs(at.Value.X - p.X) + System.Math.Abs(at.Value.Y - p.Y);
                if (d < bestD) { best = c; bestD = d; }
            }
            return best;
        }

        /// <summary>이 공정으로 올 물건이 손으로 한 번에 나를 만큼뿐인지 (빈 대차를 미리 끌고 가서 기다릴 필요가 없다).</summary>
        static bool HandSized(GameState s, StepContext ctx, int index)
        {
            string process = s.Stations[index].Process;
            int cur = s.Stations[index].Progress < 1 ? s.Stations[index].Current : -1; // 지금 이 공정에서 처리 중인 것은 뺀다
            if (CountHeadingTo(s, ctx, process, null) - (cur >= 0 ? 1 : 0) != 1) return false;
            for (int i = 0; i < s.Items.Count; i++)
            {
                var it = s.Items[i];
                if (it.Id == cur || it.State == ItemState.Loaded || ProductionOps.IsFinished(ctx.Data, it)) continue;
                var route = ctx.Data.Product(it.ProductId).Route;
                for (int k = it.StepIndex; k < route.Length; k++)
                    if (route[k].Process == process) return ctx.Data.Product(it.ProductId).HandCarryMaxFor(ctx.Data.Process(route[k > 0 ? k - 1 : 0].Process).DoneStage) > 0;
            }
            return false;
        }

        /// <summary>
        /// 지금 당겨 올 것이 있을 때만의 당겨 오기 (M1.10R 담당 우선순위의 "일"): FindFetchWait와 같되 앞 공정 완료 대차가 이미 맞바꿀 때가 됐을 때만.
        /// </summary>
        public static HaulTask FindFetchNow(GameState s, StepContext ctx, int index, Worker w = null)
        {
            var t = FindFetchWait(s, ctx, index);
            if (t == null) return t;
            // 이 공정에 일할 사람이 없으면 앞 공정 작업자는 미리 옮기지 않는다: 완료 대차가 찼거나 앞 공정이 투입을 다 처리했을 때 한 번에
            int up = Upstream(ctx, index);
            if (w != null && up >= 0 && w.Assignment != s.Stations[index].Id && WorksAt(s, w, up) && !Staffed(s, index, w))
            {
                var full = s.CartAt(t.SourceSpot);
                bool drained = !Busy(s, ctx, up) && WorkerSystem.InputCount(s, ctx.Spots, up) == 0 && !InboundLoaded(s, ctx, up);
                if (full == null || (!full.Closed && !drained)) return null;
            }
            if (!t.Wait) return t;
            var src = FetchReady(s, ctx, t);
            if (src == null) return null;
            return LotSplit(s, ctx, src) ? new HaulTask { Kind = HaulKind.Gather, StationIndex = index, CartId = t.SwapCartId, SourceSpot = t.TargetSpot, TargetSpot = t.TargetSpot } : t;
        }

        /// <summary>
        /// 출고 이동 (역할 고정): 완성품 완료 대차가 닫혔거나(가득·품목 바뀜) 더 쌓일 것이 없을 때만. 없으면 null.
        /// sourceSpot이 주어지면 그 자리의 대차만 (포장 담당은 자기 완료 대차만).
        /// </summary>
        public static HaulTask FindOutboundFixed(GameState s, StepContext ctx, string sourceSpot)
        {
            var t = FindMoveToOutbound(s, ctx, out _);
            if (t == null || (sourceSpot != null && t.SourceSpot != sourceSpot)) return null;
            var c = s.Cart(t.CartId);
            var sp = ctx.Spots.Get(t.SourceSpot);
            if (!c.Closed && !IsResting(s, ctx, sp, c) && !TruckWaitsFor(s, c) && !OrderGathered(s, ctx, c)) return null;
            return t;
        }

        /// <summary>
        /// 대차가 없는 자리(target)로 남는 빈 대차를 가져다 놓는 일 (역할 고정): 바닥에 세워 둔 빈 대차(당겨 오기 대체 동작 뒤 남은 것)
        /// 출고 칸의 빈 대차. 다른 공정의 투입·완료 대차·대기 칸 대차는 가져가지 않는다. 가까운 것. 없으면 null.
        /// </summary>
        public static HaulTask FindSpareEmptyFor(GameState s, StepContext ctx, Worker w, Spot target)
        {
            if (target == null || !SpotFree(s, target.Id)) return null;
            Cart best = null;
            Spot bestSpot = null;
            int bestD = int.MaxValue;
            for (int i = 0; i < s.Carts.Count; i++)
            {
                var c = s.Carts[i];
                if (!c.IsEmpty || c.ReservedBy >= 0 || c.HaulerId >= 0 || s.CartOrderFor(c.Id) != null) continue;
                Spot sp = null;
                GridPos pos;
                if (c.Parked) pos = c.ParkPos;
                else
                {
                    sp = ctx.Spots.Get(c.SpotId);
                    if (sp == null || sp.Kind != SpotKind.Outbound) continue;
                    pos = sp.Pos;
                }
                int d = Dist(w, pos);
                if (d < bestD) { best = c; bestSpot = sp; bestD = d; }
            }
            if (best == null) return null;
            return new HaulTask { Kind = HaulKind.ReturnEmpty, StationIndex = target.StationIndex, CartId = best.Id, SourceSpot = bestSpot?.Id, TargetSpot = target.Id };
        }
    }
}
