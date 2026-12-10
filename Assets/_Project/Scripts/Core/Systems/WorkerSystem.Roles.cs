using SofaSoGood.Core.Data;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Sim;

namespace SofaSoGood.Core.Systems
{
    /// <summary>
    /// 역할 고정 판단 (M1.9R, SPEC 7.3 "역할 고정", docs/specs/M1R-logistics.md 9장). workers.json fixedRoles가 true일 때 DecideCore 대신 쓴다.
    /// 직원은 담당 역할 일만 한다: 다른 공정 돕기·겸업·생산 직원의 물류 대신하기가 없다. 할 일이 없으면 자기 자리에서 쉰다.
    /// </summary>
    public sealed partial class WorkerSystem
    {
        void DecideFixed(GameState s, StepContext ctx, Worker w)
        {
            if (w.Assignment == Worker.LogisticsAssignment)
            {
                var lt = LogisticsFixed(s, ctx, w);
                if (lt != null) { StartTask(s, ctx, w, lt); if (w.Task != null) return; }
                GoIdle(s, ctx, w);
                return;
            }
            int own = WorkerOps.StationIndex(ctx.Factory, w.Assignment);
            if (own < 0) { GoIdle(s, ctx, w); return; }
            var st = s.Stations[own];

            // 조립: 끝난 완료품을 들어 내려놓는 자리로 (자리가 다 차면 들지 않고 작업대 옆에서 기다린다)
            if (ctx.Spots.StationDrops[own].Count > 0 && st.Current >= 0 && st.Progress >= 1)
            {
                if (TryCarryOut(s, ctx, w, own)) return;
                GoStation(s, ctx, w, own);
                return;
            }

            // 포장: 내려놓는 자리에서 하나씩 들어 온다
            if (Logistics.IsCarryFed(ctx, own) && TryStartCarry(s, ctx, w, own)) return;

            // 공급 (처리 중인 아이템이 없을 때만)
            if (st.Current < 0 || st.Progress >= 1)
            {
                var t = FixedSupply(s, ctx, w, own);
                if (t != null)
                {
                    StartTask(s, ctx, w, t);
                    if (w.Task != null) return;
                }
            }

            // 작업
            if (WorkCount(s, ctx.Spots, own) > 0 || st.Current >= 0)
            {
                GoStation(s, ctx, w, own);
                return;
            }
            GoIdle(s, ctx, w);
        }

        /// <summary>담당 스테이션의 빈 작업자 자리로 간다. 자리가 없으면 쉰다.</summary>
        void GoStation(GameState s, StepContext ctx, Worker w, int own)
        {
            var def = ctx.Factory.Stations[own];
            if (FreeSpot(s, def, w, out var spot)) GoTo(s, ctx, w, def.Id, spot, false);
            else GoIdle(s, ctx, w);
        }

        /// <summary>
        /// 담당 공급 (역할 고정): 투입 대차가 비면 가공은 자재 싣기(물류 담당이 없을 때), 엣지·조립은 앞 공정 완료 자리에서 대기 후 맞바꾸기.
        /// 앞 공정 완료 자리에 대차가 없으면 남는 빈 대차를 가져다 놓는다. 포장은 완료 대차가 차면 출고 이동(물류 담당이 없을 때).
        /// </summary>
        static HaulTask FixedSupply(GameState s, StepContext ctx, Worker w, int own)
        {
            bool logi = Logistics.HasLogisticsWorker(s);
            var inSpot = ctx.Spots.StationIn[own];
            int up = Logistics.Upstream(ctx, own);
            if (inSpot != null)
            {
                var c = s.CartAt(inSpot.Id);
                if (c == null || c.IsEmpty)
                {
                    var t = up < 0 ? (logi ? null : Logistics.FindRestock(s, ctx, own)) : Logistics.FindFetchWait(s, ctx, own);
                    if (t != null) return t;
                }
            }
            if (up >= 0)
            {
                var t = Logistics.FindSpareEmptyFor(s, ctx, w, ctx.Spots.StationOut[up]);
                if (t != null) return t;
            }
            var outSpot = ctx.Spots.StationOut[own];
            if (outSpot != null && !logi && Logistics.IsFinalStation(ctx, own))
            {
                var t = Logistics.FindOutboundFixed(s, ctx, outSpot.Id);
                if (t != null) return t;
                if (s.CartAt(outSpot.Id) == null) return Logistics.FindSpareEmptyFor(s, ctx, w, outSpot);
            }
            return null;
        }

        /// <summary>
        /// 물류 담당 (역할 고정): 포장 완료 대차가 막고 있으면 출고 이동 → 가공 자재 싣기 → 출고 이동 → 대차째 둔 것 정리
        /// → 대차가 빠진 포장 완료 자리에 남는 빈 대차. 공정 작업·공정 사이 운반은 하지 않는다.
        /// </summary>
        static HaulTask LogisticsFixed(GameState s, StepContext ctx, Worker w)
        {
            var ob = Logistics.FindOutboundFixed(s, ctx, null);
            if (ob != null && s.Stations[ob.StationIndex].Blocked != null) return ob;
            for (int i = 0; i < s.Stations.Count; i++)
            {
                if (Logistics.Upstream(ctx, i) >= 0) continue;
                var c = ctx.Spots.StationIn[i] == null ? null : s.CartAt(ctx.Spots.StationIn[i].Id);
                if (c == null || !c.IsEmpty) continue;
                var t = Logistics.FindRestock(s, ctx, i);
                if (t != null) return t;
            }
            if (ob != null) return ob;
            var tidy = Logistics.FindTidy(s, ctx);
            if (tidy != null) return tidy;
            for (int i = 0; i < s.Stations.Count; i++)
            {
                var o = ctx.Spots.StationOut[i];
                if (o == null || !Logistics.IsFinalStation(ctx, i) || s.CartAt(o.Id) != null) continue;
                var t = Logistics.FindSpareEmptyFor(s, ctx, w, o);
                if (t != null) return t;
            }
            return null;
        }

        /// <summary>
        /// 조립 완료품 들어 옮기기를 시작한다: 빈 내려놓는 자리가 있어야 한다. 큰 가구는 같은 담당 둘이 작업대에 있으면 함께 들고,
        /// 같은 담당이 더 있는데 지금 자리에 없으면 기다린다 (그 사람이 돌아오면 함께 든다). 담당이 혼자면 혼자 든다.
        /// </summary>
        bool TryCarryOut(GameState s, StepContext ctx, Worker w, int own)
        {
            var st = s.Stations[own];
            var def = ctx.Factory.Stations[own];
            var drop = Logistics.FreeDropFor(s, ctx, own);
            if (drop == null || !w.IsWorkingAt(st.Id) || !AtSpot(w)) return false;
            var item = s.Item(st.Current);
            Worker partner = null;
            if (ctx.Data.Product(item.ProductId).Size == "large")
            {
                bool other = false;
                for (int i = 0; i < s.Workers.Count; i++)
                {
                    var o = s.Workers[i];
                    if (o == w || o.Assignment != w.Assignment) continue;
                    other = true;
                    if (o.Task == null && o.IsWorkingAt(st.Id) && AtSpot(o)) { partner = o; break; }
                }
                if (partner == null && other) return false;
            }
            st.Current = -1;
            st.Progress = 0;
            st.Blocked = null;
            item.State = ItemState.Carried;
            item.Location = "worker." + w.Id;
            ProductionOps.NoteProgress(s);
            ctx.Events.Emit(new ItemProcessed(st.Id, item.Id));
            w.Task = new HaulTask { Id = s.NextTaskId++, Kind = HaulKind.CarryOut, StationIndex = own, ItemId = item.Id, TargetSpot = drop.Id, Phase = HaulPhase.CarryOutWalk, PartnerId = partner?.Id ?? -1 };
            w.TargetStation = null;
            w.Helping = false;
            w.CommitItem = -1;
            if (partner != null)
            {
                partner.Task = new HaulTask { Id = s.NextTaskId++, Kind = HaulKind.CarryOut, StationIndex = own, ItemId = item.Id, TargetSpot = drop.Id, Phase = HaulPhase.PairFollow, PartnerId = w.Id };
                partner.TargetStation = null;
                partner.Helping = false;
                partner.CommitItem = -1;
                partner.HasTargetSpot = false;
                partner.Path.Clear();
            }
            WalkTo(s, ctx, w, drop.Pos);
            if (partner != null) SyncFollower(s, partner);
            return true;
        }

        /// <summary>들고 온 조립 완료품을 내려놓는다. 자리가 그새 찼으면 다른 빈 자리로, 없으면 들고 기다린다.</summary>
        void RunCarryOut(GameState s, StepContext ctx, Worker w, HaulTask t)
        {
            if (!Arrived(w)) return;
            var sp = ctx.Spots.Get(t.TargetSpot);
            Face(w, sp.Pos);
            var slot = s.Drop(sp.Id);
            if (slot.ItemId >= 0)
            {
                t.TargetSpot = null;
                var alt = Logistics.FreeDropFor(s, ctx, t.StationIndex);
                if (alt == null) { t.TargetSpot = sp.Id; w.State = WorkerState.Handling; return; }
                t.TargetSpot = alt.Id;
                WalkTo(s, ctx, w, alt.Pos);
                return;
            }
            var it = s.Item(t.ItemId);
            slot.ItemId = it.Id;
            it.State = ItemState.OnDropSpot;
            it.Location = sp.Id;
            ProductionOps.NoteProgress(s);
            ctx.Events.Emit(new ItemPlaced(it.Id, sp.Id));
            FinishTask(s, w);
        }

        /// <summary>
        /// 당겨 오기 대기 (FetchWait): 대기 칸에 세운 빈 대차 옆에서 앞 공정 완료 대차를 지켜본다. 맞바꿀 때가 되면 찬 대차를 예약하고 맞바꾸러 간다.
        /// 앞 공정이 더 만들 것이 없고 완료 대차도 비었으면 빈 대차를 끌고 자기 투입 자리로 돌아간다.
        /// </summary>
        void RunFetchWait(GameState s, StepContext ctx, Worker w, HaulTask t)
        {
            var srcPos = ctx.Spots.Get(t.SourceSpot).Pos;
            var e = s.Cart(t.SwapCartId);
            if (e == null || !e.Parked || !e.ParkPos.Equals(t.ReturnPark) || e.HaulerId >= 0) { CancelTask(s, w); return; }
            if (Arrived(w)) { Face(w, srcPos); w.State = WorkerState.Idle; }
            var c = Logistics.FetchReady(s, ctx, t);
            if (c != null)
            {
                t.Wait = false;
                t.CartId = c.Id;
                c.ReservedBy = t.Id;
                t.Phase = HaulPhase.FetchGoToFull;
                WalkTo(s, ctx, w, srcPos);
                return;
            }
            int up = ctx.Spots.Get(t.SourceSpot).StationIndex;
            if (up >= 0 && Logistics.OutCount(s, ctx, up) == 0 && !Logistics.HasMore(s, ctx, up))
            {
                // 더 올 것이 없다: 세운 빈 대차를 다시 끌고 투입 자리로 돌아간다
                t.Wait = false;
                t.CartId = t.SwapCartId;
                t.SwapCartId = -1;
                t.ParkPos = t.ReturnPark;
                t.HasPark = true;
                t.HasReturnPark = false;
                t.Phase = HaulPhase.GoToParked;
                WalkTo(s, ctx, w, t.ParkPos);
            }
        }
    }
}
