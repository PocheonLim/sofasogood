using System;
using SofaSoGood.Core.Data;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Path;
using SofaSoGood.Core.Sim;

namespace SofaSoGood.Core.Systems
{
    /// <summary>
    /// 운반 중인 물건 예측 (SPEC 7.3 "도착 예측"): 누가 작업대로 물건을 옮기고 있으면 거기서 일할 직원이 미리 작업 자리에 가서 기다린다.
    /// 모아 싣기(가공 라인의 두 완료 대차에 나뉜 묶음)도 여기서 한다.
    /// </summary>
    public sealed partial class WorkerSystem
    {
        /// <summary>도착이 정해져 있기만 하면 언제든.</summary>
        const double AnyTime = double.MaxValue / 2;

        // ───────────── 도착 예측 ─────────────

        /// <summary>스테이션 i의 투입 자리로 물건을 옮기는 일이 끝나기까지 어림한 시간(초). 옮기는 사람은 carrier. 없으면 아주 큰 값.</summary>
        double ArrivalSeconds(GameState s, StepContext ctx, int i, out Worker carrier)
        {
            carrier = null;
            double best = double.MaxValue;
            var inSpot = i < 0 ? null : ctx.Spots.StationIn[i];
            if (inSpot == null) return best;
            for (int k = 0; k < s.Workers.Count; k++)
            {
                var o = s.Workers[k];
                if (o.Task == null || o.Task.TargetSpot != inSpot.Id) continue;
                double sec = CarrySeconds(s, ctx, o, i, inSpot.Pos);
                if (sec >= best) continue;
                best = sec;
                carrier = o;
            }
            return best;
        }

        /// <summary>o가 하는 운반 일이 to 칸에 물건을 가져다 놓기까지 어림한 시간(초). 물건을 나르는 일이 아니면 아주 큰 값.</summary>
        double CarrySeconds(GameState s, StepContext ctx, Worker o, int i, GridPos to)
        {
            var t = o.Task;
            var L = ctx.Data.Balance.Logistics;
            double walk = WorkerOps.WalkSpeed(o, ctx.Data.Workers), haul = HaulSpeed(ctx, o);
            if (t.Kind == HaulKind.HandCarry)
            {
                if (t.Load.Count > 0) return Far(o.Tile, to) / walk;
                var from = HandSourcePos(s, ctx, t);
                return (Far(o.Tile, from) + Far(from, to)) / walk + L.CartLoadSecondsPerUnit;
            }
            var held = t.Attached >= 0 ? s.Cart(t.Attached) : null;
            if (held != null && !held.IsEmpty && t.Phase != HaulPhase.Loading && t.Phase != HaulPhase.LoadHaul)
                return Math.Max(o.Path.Count, Far(o.Tile, to) - 1) / haul;
            switch (t.Kind)
            {
                case HaulKind.Restock:
                case HaulKind.Gather:
                {
                    GridPos src;
                    int load;
                    if (t.Kind == HaulKind.Gather)
                    {
                        int up = Logistics.Upstream(ctx, i);
                        src = ctx.Spots.StationOut[up].Pos;
                        load = Logistics.OutCount(s, ctx, up);
                    }
                    else
                    {
                        if (s.Pallets.Count == 0) return held != null && !held.IsEmpty ? Far(o.Tile, to) / haul : double.MaxValue;
                        src = ctx.Spots.Get(s.Pallets[0].SpotId).Pos;
                        string product = Logistics.EarliestPalletProduct(s);
                        load = product == null ? 0 : ctx.Data.Product(product).CartCapFor("raw");
                        if (held != null) load -= held.Items.Count;
                    }
                    double go = held != null ? Far(o.Tile, src) / haul : Far(o.Tile, to) / walk + L.CartAttachSeconds + Far(to, src) / haul;
                    return go + Math.Max(0, load) * L.CartLoadSecondsPerUnit + Far(src, to) / haul;
                }
                case HaulKind.Pull:
                case HaulKind.Fetch:
                {
                    var full = t.CartId >= 0 ? s.Cart(t.CartId) : t.SourceSpot != null ? s.CartAt(t.SourceSpot) : null;
                    var at = full == null ? (GridPos?)null : Logistics.CartPos(ctx, full);
                    if (at == null || (full.IsEmpty && !t.Wait)) return double.MaxValue;
                    double wait = t.Wait ? LotSeconds(s, ctx, Logistics.Upstream(ctx, i)) : 0;
                    if (wait == double.MaxValue) return wait;
                    return wait + Far(o.Tile, at.Value) / walk + Far(at.Value, to) / haul + 2 * L.CartAttachSeconds;
                }
                default: return double.MaxValue;
            }
        }

        /// <summary>앞 공정 up의 완료 대차에 다음 묶음이 다 모이기까지 어림한 시간(초). 다 모였으면 아주 작은 값, 아직 멀었으면 아주 큰 값.</summary>
        static double LotSeconds(GameState s, StepContext ctx, int up)
        {
            if (up < 0) return double.MaxValue;
            var lanes = ctx.Spots.Lanes[up];
            var c = s.CartAt(ctx.Spots.StationOut[Logistics.SourceLane(s, ctx, up)].Id);
            Item lead = c != null && !c.IsEmpty ? s.Item(c.Items[0]) : null;
            if (lead != null && Logistics.LotReady(s, ctx, c)) return 0.1;
            for (int k = 0; k < lanes.Count && lead == null; k++)
                if (s.Stations[lanes[k]].Current >= 0) lead = s.Item(s.Stations[lanes[k]].Current);
            if (lead == null) return double.MaxValue;
            string stage = ctx.Data.Process(s.Stations[up].Process).DoneStage;
            int have = Logistics.LotOnOut(s, ctx, up, lead);
            int missing = Math.Min(ctx.Data.Product(lead.ProductId).CartCapFor(stage), have + Logistics.LotToCome(s, ctx, up, lead)) - have;
            // 남은 것이 모두 지금 만들고 있는 것이면 그중 가장 늦게 끝나는 것을 기다린다
            double last = 0;
            int making = 0;
            foreach (int k in lanes)
            {
                var st = s.Stations[k];
                if (st.Current < 0 || !ProductionOps.SameLot(s, s.Item(st.Current), lead)) continue;
                making++;
                last = Math.Max(last, RemainingSeconds(s, ctx, k));
            }
            return missing > making ? double.MaxValue : Math.Max(last, 0.1);
        }

        // ───────────── 미리 가서 기다리기 ─────────────

        /// <summary>
        /// 스테이션 i로 물건이 오는 중이고 within초 안에 도착하면 작업 자리로 가서 기다린다. 갔으면(이미 서 있으면) true.
        /// 담당이 있으면 담당이, 없으면 쉬는 직원 중 가장 가까운 사람이 간다. 옮기는 사람이 담당이면 2인 작업의 남은 한 자리만 부른다.
        /// </summary>
        bool TryAwait(GameState s, StepContext ctx, Worker w, int i, double within)
        {
            if (i < 0 || ctx.Spots.MainOf[i] != i || MachineDown(s, ctx, i) || InputCount(s, ctx.Spots, i) > 0 || Reserved(s, ctx, i, w)) return false;
            if (s.SinceProgress > ctx.Data.Balance.Logistics.ClearStuckSeconds) return false; // 막혀 있으면 자리를 차지하지 않는다
            if (ArrivalSeconds(s, ctx, i, out var carrier) > within || carrier == null || carrier == w) return false;
            string id = s.Stations[i].Id;
            var at = ctx.Factory.Stations[i].Pos;
            var lanes = ctx.Spots.Lanes[i];
            bool pair = IsPairStation(ctx, i);
            int seats = pair ? 2 : lanes.Count;
            if (carrier.Assignment == id)
            {
                if (!pair) return false;
                seats--;
            }
            bool mine = w.Assignment == id || (pair && Role(ctx, w) == i);
            for (int k = 0; k < s.Workers.Count; k++)
            {
                var o = s.Workers[k];
                if (o == w || o == carrier || o.Fired || o.Task != null || o.Clear != null) continue;
                int st = WorkerOps.StationIndex(ctx.Factory, o.TargetStation);
                if (st >= 0 && ctx.Spots.MainOf[st] == i) seats--;
                else if (!mine && st < 0 && (o.Assignment == id || (Resting(o) && !TeamWaits(s, ctx, o) && Far(o.Tile, at) < Far(w.Tile, at)))) seats--; // 손이 빈 담당이나 더 가까운 사람이 갈 자리
            }
            if (seats <= 0) return false;
            foreach (int lane in lanes)
            {
                if (ctx.Spots.StationOut[lane] != null && (OutCart(s, ctx, lane) == null || OutCart(s, ctx, lane).Closed)) continue; // 도착해도 바로 시작할 수 없다
                if (!FreeSpot(s, ctx, ctx.Factory.Stations[lane], w, out var spot)) continue;
                GoTo(s, ctx, w, s.Stations[lane].Id, spot, w.Assignment != id);
                return w.TargetStation != null;
            }
            return false;
        }

        /// <summary>담당 공정 own에 다른 사람이 물건을 가져다 놓기까지 남은 시간(초). w가 기다릴 것이 없으면 아주 큰 값.</summary>
        double AwaitSeconds(GameState s, StepContext ctx, Worker w, int own)
        {
            if (own < 0 || MachineDown(s, ctx, own) || InputCount(s, ctx.Spots, own) > 0) return double.MaxValue;
            double sec = ArrivalSeconds(s, ctx, own, out var carrier);
            return carrier == null || carrier == w || (carrier.Assignment == w.Assignment && !IsPairStation(ctx, own)) ? double.MaxValue : sec;
        }

        /// <summary>담당이 아니지만 물건이 오고 있는 공정으로 미리 가서 기다린다 (near면 가까운 곳만).</summary>
        bool TryAwaitAny(GameState s, StepContext ctx, Worker w, int own, bool near, double within)
        {
            for (int i = 0; i < s.Stations.Count; i++)
            {
                if (i == own || ctx.Spots.MainOf[i] != i || ctx.Spots.StationIn[i] == null) continue;
                if (near && Far(w.Tile, ctx.Factory.Stations[i].Pos) > ctx.Data.Balance.Logistics.NearWorkTiles) continue;
                if (TryAwait(s, ctx, w, i, within)) return true;
            }
            return false;
        }

        /// <summary>스테이션 k의 물건 하나를 처리하고 담당 공정 own에 물건이 도착하기(eta초 뒤) 전에 돌아올 수 있는지.</summary>
        bool BackInTime(GameState s, StepContext ctx, Worker w, int k, int own, double eta)
        {
            if (eta == double.MaxValue) return true;
            int cur = s.Stations[k].Current;
            int id = cur >= 0 && s.Stations[k].Progress < 1 ? cur : NextInputItem(s, ctx.Spots, k);
            if (id < 0) return false; // 작업이 아니라 나르는 일은 얼마나 걸릴지 모른다
            var it = s.Item(id);
            var route = ctx.Data.Product(it.ProductId).Route;
            double work = it.StepIndex < route.Length ? route[it.StepIndex].BaseTime * (id == cur ? 1 - s.Stations[k].Progress : 1) : 0;
            var a = ctx.Factory.Stations[k].Pos;
            return (Far(w.Tile, a) + Far(a, ctx.Factory.Stations[own].Pos)) / WorkerOps.WalkSpeed(w, ctx.Data.Workers) + work <= eta;
        }

        // ───────────── 모아 싣기 ─────────────

        /// <summary>잡은 대차를 끌고 묶음이 있는 완료 대차 옆으로 간다. 더 실을 것이 없으면 투입 자리로 가져간다.</summary>
        void BeginGather(GameState s, StepContext ctx, Worker w, HaulTask t)
        {
            w.HasHaulDest = false;
            var src = Logistics.GatherSource(s, ctx, Logistics.Upstream(ctx, t.StationIndex), s.Cart(t.Attached), w.Tile);
            if (src != null && PlanHaul(ctx, w, CartGoal.Beside, src.Pos))
            {
                t.StackSpot = src.Id;
                t.Phase = HaulPhase.LoadHaul;
                UpdateArrivedState(w);
                return;
            }
            t.StackSpot = null;
            t.Phase = HaulPhase.HaulToTarget;
            HaulToTarget(s, ctx, w, t);
        }

        void RunGather(GameState s, StepContext ctx, Worker w, HaulTask t)
        {
            var c = s.Cart(t.Attached);
            if (c == null) { FinishTask(s, w); return; }
            var src = ctx.Spots.Get(t.StackSpot);
            if (t.Phase == HaulPhase.LoadHaul)
            {
                if (!Arrived(w)) return;
                if (!Logistics.Adjacent(w.Tile, src.Pos)) { BeginGather(s, ctx, w, t); return; }
                Face(w, src.Pos);
                t.Phase = HaulPhase.Loading;
                t.Remaining = ctx.Data.Balance.Logistics.CartLoadSecondsPerUnit;
                w.State = WorkerState.Handling;
                return;
            }
            w.State = WorkerState.Handling;
            t.Remaining -= ctx.Dt;
            if (t.Remaining > 1e-9) return;
            if (Logistics.GatherUnit(s, ctx, c, src))
            {
                t.Remaining += ctx.Data.Balance.Logistics.CartLoadSecondsPerUnit;
                var from = s.CartAt(src.Id);
                if (from != null && !from.IsEmpty && Logistics.CartHasRoom(s, ctx, c)) return;
            }
            BeginGather(s, ctx, w, t);
        }
    }
}
