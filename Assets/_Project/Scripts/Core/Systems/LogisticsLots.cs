using SofaSoGood.Core.Data;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Sim;

namespace SofaSoGood.Core.Systems
{
    /// <summary>
    /// 이송 묶음 (SPEC 7.3 "이송 묶음"): 다음 공정으로 옮기는 단위 = min(그 주문이 이 공정을 아직 거쳐야 할 남은 수량, 대차 한도).
    /// 함께 진행하는 주문들은 한 주문으로 본다. 앞 공정이 그 주문을 더 만들 수 없으면 모인 만큼이 묶음이다.
    /// </summary>
    public static partial class Logistics
    {
        static Cart LaneCart(GameState s, StepContext ctx, int lane)
        {
            var o = ctx.Spots.StationOut[lane];
            return o == null ? null : s.CartAt(o.Id);
        }

        /// <summary>스테이션(가공 라인이면 작업 자리 모두) 완료 대차에 쌓인, lead와 같은 묶음의 아이템 수.</summary>
        public static int LotOnOut(GameState s, StepContext ctx, int up, Item lead)
        {
            int n = 0;
            foreach (int k in ctx.Spots.Lanes[ctx.Spots.MainOf[up]])
            {
                var c = LaneCart(s, ctx, k);
                if (c != null && !c.IsEmpty && ProductionOps.SameLot(s, s.Item(c.Items[0]), lead)) n += c.Items.Count;
            }
            return n;
        }

        /// <summary>앞 공정 up의 완료 대차로 lead와 같은 묶음의 물건이 더 나올 수 있는 수 (공장 안의 물건과 지금 내리고 있는 자재. 고장 난 공정 앞에 있는 것은 뺀다).</summary>
        public static int LotToCome(GameState s, StepContext ctx, int up, Item lead)
        {
            var route = ctx.Data.Product(lead.ProductId).Route;
            string process = s.Stations[up].Process;
            int at = -1, from = 0;
            for (int k = 0; k < route.Length; k++)
            {
                if (!CanMake(s, ctx, route[k].Process)) from = k + 1; // 이 공정을 아직 안 거친 것은 여기서 멈춘다
                if (route[k].Process == process) { at = k; break; }
            }
            if (at < 0) return 0;
            int n = 0;
            for (int i = 0; i < s.Items.Count; i++)
            {
                var it = s.Items[i];
                if (it.StepIndex > at + 1 || it.StepIndex < from || it.State == ItemState.Loaded || !ProductionOps.SameLot(s, it, lead)) continue;
                if (it.StepIndex == at + 1)
                {
                    // 이 공정을 막 마친 것: 아직 작업대에 있고 완료 대차로 나갈 수 있을 때만
                    if (it.State != ItemState.InProcess) continue;
                    var st = s.Station(it.Location);
                    if (st == null || st.Blocked != null) continue;
                }
                n++;
            }
            if (from > 0) return n;
            var truck = TruckSystem.DockedTruck(s, TruckKind.Material);
            if (truck == null || truck.Remaining <= 0 || !TruckSystem.LoaderActive(s, truck.Id)) return n;
            var order = s.Order(truck.OrderId);
            if (order != null && order.ProductId == lead.ProductId && (lead.StepIndex == 0 || ProductionOps.SameOrderGroup(s, order.Id, lead.OrderId))) n += truck.Remaining;
            return n;
        }

        /// <summary>그 공정을 지금 돌릴 수 있는지: 고장이 아니고, 담당만 일하는 설정이면 담당이 있다.</summary>
        static bool CanMake(GameState s, StepContext ctx, string process)
        {
            for (int i = 0; i < s.Stations.Count; i++)
            {
                if (s.Stations[i].Process != process || ctx.Spots.MainOf[i] != i || WorkerSystem.MachineDown(s, ctx, i)) continue;
                if (s.Multitask || Staffed(s, i, null)) return true;
            }
            return false;
        }

        /// <summary>완료 대차 c를 다음 공정이 가져가도 되는지: 닫혔거나, 묶음이 다 모였거나, 앞 공정이 그 묶음을 더 만들 수 없다.</summary>
        public static bool LotReady(GameState s, StepContext ctx, Cart c)
        {
            if (c == null || c.IsEmpty) return false;
            if (c.Closed) return true;
            var sp = ctx.Spots.Get(c.SpotId);
            if (sp == null || sp.StationIndex < 0) return true;
            if (s.SinceProgress > ctx.Data.Balance.Logistics.WaitForNextSeconds) return true; // 공장이 멈춰 있으면 더 기다려도 오지 않는다
            var lead = s.Item(c.Items[0]);
            return LotOnOut(s, ctx, sp.StationIndex, lead) >= ProductionOps.Capacity(s, ctx.Data, c) || LotToCome(s, ctx, sp.StationIndex, lead) == 0;
        }

        /// <summary>묶음이 가공 라인의 두 완료 대차에 나뉘어 있어 한 대차에 모아 실어 와야 하는지.</summary>
        public static bool LotSplit(GameState s, StepContext ctx, Cart c)
        {
            var sp = c == null || c.IsEmpty ? null : ctx.Spots.Get(c.SpotId);
            if (sp == null || sp.StationIndex < 0 || c.Items.Count >= ProductionOps.Capacity(s, ctx.Data, c)) return false;
            return LotOnOut(s, ctx, sp.StationIndex, s.Item(c.Items[0])) > c.Items.Count;
        }

        /// <summary>
        /// 모아 싣기에서 다음으로 실을 완료 대차 자리: 끌고 있는 대차 c가 비었으면 가장 먼저 처리할 묶음부터, 아니면 같은 묶음만. 여럿이면 from에서 가까운 것. 없으면 null.
        /// </summary>
        public static Spot GatherSource(GameState s, StepContext ctx, int up, Cart c, GridPos from)
        {
            if (up < 0 || !CartHasRoom(s, ctx, c)) return null;
            var first = c.IsEmpty ? LaneCart(s, ctx, SourceLane(s, ctx, up)) : c;
            if (first == null || first.IsEmpty) return null;
            var lead = s.Item(first.Items[0]);
            Spot best = null;
            int bestD = 0;
            foreach (int k in ctx.Spots.Lanes[ctx.Spots.MainOf[up]])
            {
                var o = LaneCart(s, ctx, k);
                if (o == null || o.IsEmpty || o.ReservedBy >= 0 || !ProductionOps.SameLot(s, s.Item(o.Items[0]), lead)) continue;
                var sp = ctx.Spots.StationOut[k];
                int d = System.Math.Abs(from.X - sp.Pos.X) + System.Math.Abs(from.Y - sp.Pos.Y);
                if (best != null && d >= bestD) continue;
                best = sp;
                bestD = d;
            }
            return best;
        }

        /// <summary>완료 대차(spot)에서 끌고 있는 대차 c로 하나 옮겨 싣는다. 실을 수 없으면 false.</summary>
        public static bool GatherUnit(GameState s, StepContext ctx, Cart c, Spot spot)
        {
            var src = s.CartAt(spot.Id);
            if (src == null || src.IsEmpty || src.ReservedBy >= 0 || c.Closed) return false;
            int k = ProductionOps.PickEarliest(s, src.Items);
            var it = s.Item(src.Items[k]);
            if (!c.IsEmpty && !ProductionOps.SameLot(s, s.Item(c.Items[0]), it)) return false;
            if (ProductionOps.CanLoad(s, ctx.Data, c, it) != null) return false;
            src.Items.RemoveAt(k);
            src.Closed = false; // 자리가 났으니 다시 받는다
            src.ResetIfEmpty();
            ProductionOps.LoadOnto(s, ctx.Data, c, it);
            ProductionOps.NoteProgress(s);
            ctx.Events.Emit(new ItemPlaced(it.Id, it.Location));
            return true;
        }
    }
}
