using System;
using SofaSoGood.Core.Data;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Path;
using SofaSoGood.Core.Sim;

namespace SofaSoGood.Core.Systems
{
    /// <summary>
    /// 직원 판단·운반 일 실행·이동 (SPEC 7.3, docs/specs/M1R-logistics.md 4장). 판단은 decisionInterval마다, 이동은 매 스텝.
    /// 우선순위: 0 하던 운반 끝내기 → (1 도크 일 M1.6) → 2 담당 스테이션 작업 → 3 담당 공급(당겨 오기·자재 싣기·출고 이동·빈 대차 반납)
    /// → 4 겸업(4a 운반 돕기, 4b 현장 돕기) → 6 담당 자리에서 대기.
    /// </summary>
    public sealed partial class WorkerSystem : ISimSystem
    {
        readonly System.Collections.Generic.List<GridPos> _path = new System.Collections.Generic.List<GridPos>();

        /// <inheritdoc />
        public void Step(GameState s, StepContext ctx)
        {
            double interval = ctx.Data.Workers.DecisionInterval;
            _state = s;
            Logistics.RefreshCartBlocks(s, ctx);
            RemoveFired(s);
            CallForTrucks(s, ctx);
            Rescue(s, ctx);
            for (int i = 0; i < s.Workers.Count; i++)
            {
                var w = s.Workers[i];
                w.PrevX = w.X;
                w.PrevY = w.Y;
                w.TotalSeconds += ctx.Dt;
                if (LeadsPair(w) && !w.Task.HasPose) RestorePose(w);
                if (w.ClearWait > 0) w.ClearWait -= ctx.Dt;
                if (w.Clear != null)
                {
                    w.HaulSeconds += ctx.Dt;
                    RunClear(s, ctx, w);
                    continue;
                }
                if (w.Task != null)
                {
                    // 들고 와서 포장 중인 시간과 당겨 오기 대기 칸에서 서 있는 시간, 2인 들기 짝 기다림은 운반이 아니다
                    if (w.State != WorkerState.Working && w.Task.Phase != HaulPhase.FetchWait && w.Task.Phase != HaulPhase.LiftWait)
                        w.HaulSeconds += ctx.Dt;
                    RunTask(s, ctx, w);
                    if (w.Task != null) continue;
                    w.DecisionTimer = 0; // 일을 마쳤으면 이번 스텝에 바로 판단
                }
                if (w.TowHold > 0) continue; // 길을 비켜서 있는 중
                w.DecisionTimer -= ctx.Dt;
                if (w.DecisionTimer <= 1e-9)
                {
                    Decide(s, ctx, w);
                    w.DecisionTimer += interval;
                    if (w.DecisionTimer <= 0) w.DecisionTimer = interval;
                }
            }
            Logistics.RefreshObjectBlocks(s, ctx); // 이번 스텝에 내려놓은 물건 칸으로 끄는 대차가 들어가지 않게
            for (int i = 0; i < s.Workers.Count; i++) Move(s, ctx, s.Workers[i]);
            for (int i = 0; i < s.Workers.Count; i++) SyncFollower(s, s.Workers[i]);
            for (int i = 0; i < s.Workers.Count; i++)
            {
                var w = s.Workers[i];
                FaceStation(ctx, w);
                NoteWork(s, w);
                w.RestSeconds = w.Task == null && w.Clear == null && w.State == WorkerState.Idle ? w.RestSeconds + ctx.Dt : 0;
            }
        }

        /// <summary>작업 중이면 스테이션(가장 가까운 기계 칸) 쪽을 바라본다.</summary>
        static void FaceStation(StepContext ctx, Worker w)
        {
            if (w.State != WorkerState.Working || w.TargetStation == null) return;
            var def = WorkerOps.FindStation(ctx.Factory, w.TargetStation);
            if (def == null) return;
            var t = w.Tile;
            int bx = def.Pos.X, by = def.Pos.Y, best = int.MaxValue;
            for (int dx = 0; dx < def.Footprint.X; dx++)
                for (int dy = 0; dy < def.Footprint.Y; dy++)
                {
                    int x = def.Pos.X + dx, y = def.Pos.Y + dy;
                    int d = Math.Abs(x - t.X) + Math.Abs(y - t.Y);
                    if (d < best) { best = d; bx = x; by = y; }
                }
            Face(w, new GridPos(bx, by));
        }

        /// <summary>2인 운반 팔로워는 시뮬레이션 위치를 리더와 같게 둔다 (표시 오프셋은 뷰가 준다).</summary>
        static void SyncFollower(GameState s, Worker w)
        {
            var t = w.Task;
            if (t == null || t.Phase != HaulPhase.PairFollow) return;
            var leader = s.Worker(t.PartnerId);
            if (leader == null) return;
            w.X = leader.X;
            w.Y = leader.Y;
            if (t.Kind == HaulKind.Lift && LeadsPair(leader)) MatePos(leader, out w.X, out w.Y); // 2인 들기: 대열의 짝 자리
            w.State = leader.State == WorkerState.PairCarrying ? WorkerState.PairCarrying : WorkerState.Handling;
        }

        /// <summary>스테이션 투입(대차 또는 내려놓는 자리)에 있는 아이템 수.</summary>
        public static int InputCount(GameState s, SpotTable spots, int index)
        {
            var inSpot = spots.StationIn[index];
            if (inSpot != null)
            {
                var c = s.CartAt(inSpot.Id);
                return c == null ? 0 : c.Items.Count;
            }
            int from = spots.InputFrom[index];
            if (from < 0) return 0;
            int n = 0;
            foreach (var sp in spots.StationDrops[from]) n += s.Drop(sp.Id).Items.Count;
            return n;
        }

        /// <summary>기계가 고장 나 그 스테이션에서 지금 일할 수 없는지 (M1.8: 기계 공정만 고장이 효과가 있다).</summary>
        public static bool MachineDown(GameState s, StepContext ctx, int index)
            => s.Stations[ctx.Spots.MainOf[index]].Broken && ctx.Data.Process(s.Stations[index].Process).HasMachine;

        /// <summary>
        /// 스테이션의 일감 수: 투입 아이템 + 처리 중. 완료품을 놓을 곳이 없어 막혀 있으면 0 (지금 할 수 있는 일이 없다).
        /// </summary>
        public static int WorkCount(GameState s, SpotTable spots, int index)
        {
            var st = s.Stations[index];
            if (st.Current >= 0 && st.Progress >= 1) return 0;
            int n = InputCount(s, spots, index);
            if (st.Current >= 0 && st.Progress < 1) return n + 1;
            // 작업대로 들고 오는 중인 아이템도 곧 할 일이다 (함께 일할 직원이 그 사이 자리를 뜨지 않게)
            for (int k = 0; k < s.Workers.Count; k++)
            {
                var t = s.Workers[k].Task;
                if (t != null && t.Kind == HaulKind.Carry && t.StationIndex == index && t.ItemId >= 0 && s.Item(t.ItemId).State == ItemState.Carried) n++;
            }
            // 완료 대차가 다음 아이템을 받을 수 없으면 지금 할 수 있는 일이 없다 (대차를 배달해야 한다)
            if (n > 0)
            {
                int next = NextInputItem(s, spots, index);
                if (next >= 0 && ProductionOps.OutputBlock(s, spots, index, s.Item(next)) != null) return 0;
            }
            return n;
        }

        /// <summary>지금 또는 다음에 처리할 아이템이 요구하는 인원. 일감이 없으면 1.</summary>
        public static int RequiredWorkers(GameState s, StepContext ctx, int index)
        {
            var st = s.Stations[index];
            int id = st.Current >= 0 ? st.Current : NextInputItem(s, ctx.Spots, index);
            if (id < 0) return 1;
            var it = s.Item(id);
            var route = ctx.Data.Product(it.ProductId).Route;
            return it.StepIndex < route.Length ? route[it.StepIndex].RequiredWorkers : 1;
        }

        /// <summary>투입에서 다음에 꺼낼 아이템 ID. 없으면 -1.</summary>
        public static int NextInputItem(GameState s, SpotTable spots, int index)
        {
            var inSpot = spots.StationIn[index];
            if (inSpot != null)
            {
                var c = s.CartAt(inSpot.Id);
                if (c == null || c.IsEmpty) return -1;
                return c.Items[ProductionOps.PickEarliest(s, c.Items)];
            }
            int from = spots.InputFrom[index];
            if (from < 0) return -1;
            // 들어 오기(Logistics.FindCarry)와 같은 순서: 픽업일이 빠른 것, 같으면 ID 작은 것
            Item best = null;
            foreach (var sp in spots.StationDrops[from])
                foreach (int id in s.Drop(sp.Id).Items)
                {
                    var it = s.Item(id);
                    if (OrderPriority.Before(s, it, best)) best = it;
                }
            return best == null ? -1 : best.Id;
        }

        /// <summary>스테이션에 자리를 잡은(가는 중 포함) 직원 수.</summary>
        static int Claimed(GameState s, string stationId, Worker except)
        {
            int n = 0;
            for (int i = 0; i < s.Workers.Count; i++)
            {
                var o = s.Workers[i];
                if (o != except && o.TargetStation == stationId) n++;
            }
            return n;
        }

        /// <summary>spot을 다른 직원이 차지했으면 그 직원. 없으면 null.</summary>
        static Worker Occupant(GameState s, GridPos spot, Worker except)
        {
            for (int i = 0; i < s.Workers.Count; i++)
            {
                var o = s.Workers[i];
                if (o != except && o.HasTargetSpot && o.TargetSpot.Equals(spot)) return o;
            }
            return null;
        }

        /// <summary>스테이션의 빈 workSpot. 이미 그 스테이션에 자리가 있으면 그 자리. 없으면 false.</summary>
        bool FreeSpot(GameState s, StepContext ctx, StationDef def, Worker w, out GridPos spot)
        {
            if (w.TargetStation == def.Id && w.HasTargetSpot)
            {
                spot = w.TargetSpot;
                return true;
            }
            return NearestFreeSpot(s, ctx, def, w, out spot);
        }

        /// <summary>스테이션의 빈 작업 자리 중 걸어서 가장 가까운 자리 (목록 첫 자리로 작업대를 돌아가지 않게). 없으면 false.</summary>
        bool NearestFreeSpot(GameState s, StepContext ctx, StationDef def, Worker w, out GridPos spot)
        {
            var map = ctx.Map;
            spot = default;
            bool found = false;
            int best = int.MaxValue;
            EnsurePlanDist(map);
            if (def.OperatorSpots.Length > 1) Logistics.DistanceMap(map, w.Tile, _planDist);
            foreach (var p in def.OperatorSpots)
            {
                if (Occupant(s, p, w) != null) continue;
                int d = def.OperatorSpots.Length > 1 ? _planDist[p.Y * map.Width + p.X] : 0;
                if (found && d >= best) continue;
                found = true;
                best = d;
                spot = p;
            }
            return found;
        }

        /// <summary>해고된 직원 중 하던 운반이 없는 사람을 공장에서 뺀다 (M1.9).</summary>
        static void RemoveFired(GameState s)
        {
            for (int i = s.Workers.Count - 1; i >= 0; i--)
            {
                var w = s.Workers[i];
                if (!w.Fired) continue;
                // 하던 운반은 끝까지 한다 (자재 싣기는 실은 대차를 투입 자리에 돌려놓을 때까지 한 일이라 중간에 놓으면 대차가 남는다)
                if (w.Task != null || w.Clear != null || IsPartnerOfSomeone(s, w.Id)) continue;
                Logistics.Release(s, w);
                foreach (var c in s.Carts)
                {
                    if (c.FilledBy == w.Id) c.FilledBy = -1;
                    if (c.HaulerId == w.Id) c.HaulerId = -1;
                }
                s.Workers.RemoveAt(i);
            }
        }

        static bool IsPartnerOfSomeone(GameState s, int id)
        {
            foreach (var o in s.Workers) if (o.Task != null && o.Task.PartnerId == id) return true;
            return false;
        }

        void Decide(GameState s, StepContext ctx, Worker w)
        {
            var f = ctx.Factory;
            var cfg = ctx.Data.Workers;
            if (w.Fired) { GoIdle(s, ctx, w); return; } // 떠나기 전에는 새 일을 잡지 않는다 (M1.9)
            int own = WorkerOps.StationIndex(f, w.Assignment);
            int ownWork = own >= 0 && !MachineDown(s, ctx, own) ? WorkCount(s, ctx.Spots, own) : 0;

            // 하던 아이템은 끝낸다: 자리에 남기로 한 뒤 처리 중인 아이템이 끝날 때까지 다시 판단하지 않는다
            int at = w.State == WorkerState.Working ? WorkerOps.StationIndex(f, w.TargetStation) : -1;
            if (at >= 0 && w.CommitItem >= 0 && s.Stations[at].Current == w.CommitItem && s.Stations[at].Progress < 1 && !MachineDown(s, ctx, at)) return;
            w.CommitItem = -1;
            DecidePriority(s, ctx, w);
            at = w.Task == null && w.State == WorkerState.Working ? WorkerOps.StationIndex(f, w.TargetStation) : -1;
            if (at >= 0 && s.Stations[at].Current >= 0 && s.Stations[at].Progress < 1) w.CommitItem = s.Stations[at].Current;
        }

        /// <summary>손으로 들어 오는 스테이션이고 포장대가 비었으면 들어 오기 일을 잡는다.</summary>
        bool TryStartCarry(GameState s, StepContext ctx, Worker w, int index)
        {
            if (!Logistics.IsCarryFed(ctx, index)) return false;
            if (LoadPackLiftActive(s)) return false; // 둘이 포장대로 들고 오는 물건이 먼저
            int from = ctx.Spots.InputFrom[index];
            var next = Logistics.EarliestOnDrops(s, ctx, from, out _);
            if (next != null && NeedsPair(s, ctx, next.ProductId, HandlingStep.LoadPack)) return false; // TryLoadPack
            var t = Logistics.FindCarry(s, ctx, index);
            if (t == null) return false;
            StartTask(s, ctx, w, t);
            return w.Task != null;
        }

        /// <summary>운반 일을 잡고 첫 칸(물건 옆 칸)으로 출발한다. 갈 수 없으면 일을 놓는다.</summary>
        void StartTask(GameState s, StepContext ctx, Worker w, HaulTask t)
        {
            if (t.Kind == HaulKind.HandCarry) { StartHandCarry(s, ctx, w, t); return; }
            Logistics.Claim(s, w, t);
            w.CommitItem = -1;
            // 잡을 칸: (지금 → 잡는 칸) + (잡는 칸 → 다음 목적지)가 가장 짧은 이웃 칸 (M1.10R)
            var first = Logistics.FirstPos(s, ctx, t);
            if (t.Kind == HaulKind.Pull && t.SwapCartId >= 0 && BeginSwapPlan(s, ctx, w, t)) return;
            var next = GrabNext(s, ctx, w, t, first);
            var start = default(GridPos);
            bool loads = t.Kind == HaulKind.Restock || t.Kind == HaulKind.Prestage;
            if (t.CartId < 0 && t.SwapCartId < 0 || !GrabCart(s, ctx, w, first, loads ? CartGoal.WorkerAt : CartGoal.CartAt, next, out start))
                start = Logistics.GrabTile(s, ctx, w.Tile, first, next);
            if (!PathTo(ctx, w, start) && !TryStartClear(s, ctx, w, start)) CancelTask(s, w);
        }

        /// <summary>운반 일에서 처음 잡을 물건을 잡은 뒤 향할 곳 (잡을 칸 고르기용).</summary>
        GridPos GrabNext(GameState s, StepContext ctx, Worker w, HaulTask t, GridPos first)
        {
            if (t.Phase == HaulPhase.FetchGoToEmpty) return ctx.Spots.Get(t.SourceSpot).Pos; // 빈 투입 대차 → 앞 공정 완료 자리 옆
            if (t.Kind == HaulKind.Restock || t.Kind == HaulKind.Prestage)
            {
                // 자재 싣기: 대차를 잡은 뒤 파렛트 옆으로 간다
                var stand = Logistics.LoadStandTile(s, ctx, first, Logistics.EarliestPalletProduct(s), first, Logistics.EarliestPalletItem(s));
                if (stand.HasValue) return stand.Value;
            }
            if (t.Phase == HaulPhase.GoToPick)
            {
                var def = ctx.Factory.Stations[t.StationIndex];
                return FreeSpot(s, ctx, def, w, out var p) ? p : first;
            }
            if (t.TargetSpot != null) return ctx.Spots.Get(t.TargetSpot).Pos;
            if (t.Kind == HaulKind.MoveCart || t.Kind == HaulKind.Stock) return t.ParkPos;
            return first;
        }

        /// <summary>물건 obj를 잡으러 간다: 잡은 뒤 next로 갈 때 걸음 수가 가장 적은 이웃 칸으로.</summary>
        void GrabWalk(GameState s, StepContext ctx, Worker w, GridPos obj, GridPos next)
        {
            WalkTo(s, ctx, w, obj, next);
        }

        /// <summary>
        /// 끄는 대차가 dest 칸에 들어갔는지 (직원은 그 한 칸 앞에 섰다). 도착했는데 대차가 dest에 없으면 다시 dest를 지나가게 한다.
        /// dest가 막혀 있으면 도착만으로 true (부른 쪽이 대체 자리를 찾는다).
        /// </summary>
        bool HaulArrived(GameState s, StepContext ctx, Worker w, GridPos dest)
        {
            if (!Arrived(w)) return false;
            if (w.TrailFrom.Equals(dest)) return !OtherWorkerOn(s, w, dest); // 다른 직원이 그 칸에 서 있으면 비킬 때까지 대차를 내려놓지 않는다
            if (!ctx.Map.IsWalkable(dest)) return true;
            HaulTo(s, ctx, w, dest);
            return false;
        }

        /// <summary>
        /// w가 아닌 직원이 p 칸에 서 있거나 끄는 대차로 차지하고 있는지 (M1 침대 공장: 물건·대차가 놓이는 칸은 걸을 수 없으므로, 사람이 서 있는 칸에는 내려놓지 않고 비킬 때까지 기다린다).
        /// </summary>
        public static bool OtherWorkerOn(GameState s, Worker w, GridPos p)
        {
            for (int i = 0; i < s.Workers.Count; i++)
            {
                var o = s.Workers[i];
                if (o != w && Occupies(o, p)) return true;
            }
            return false;
        }

        // ───────────── 운반 일 실행 (우선순위 0: 끝날 때까지 다시 판단하지 않는다) ─────────────
        // 모든 상호작용(대차 붙이기·세우기·놓기, 싣기, 집기, 바닥에 내리기)은 대상 칸 옆에 서서 대상을 바라보고 한다 (M1R 2.9).

        void RunTask(GameState s, StepContext ctx, Worker w)
        {
            var t = w.Task;
            var L = ctx.Data.Balance.Logistics;
            if (t.Kind == HaulKind.MoveCart && t.Attached < 0)
            {
                // 잡기 전에 지시가 취소되거나 목표가 바뀌었으면 그만둔다
                var order = s.CartOrderFor(t.CartId);
                if (order == null || !order.Target.Equals(t.ParkPos)) { CancelTask(s, w); return; }
            }
            if (AttachBlocked(s, ctx, w, t)) return;
            switch (t.Phase)
            {
                case HaulPhase.GoToFirst:
                {
                    var c = s.Cart(t.CartId);
                    if (!Logistics.CartIsAt(c, t.SourceSpot)) { CancelTask(s, w); return; }
                    if (!Arrived(w)) return;
                    if (!Logistics.Adjacent(w.Tile, Logistics.CartPos(ctx, c).Value)) { CancelTask(s, w); return; } // 길이 막혀 대차 옆에 서지 못했다: 다시 판단
                    Face(w, Logistics.CartPos(ctx, c).Value);
                    t.Phase = HaulPhase.AttachFirst;
                    t.Remaining = L.CartAttachSeconds;
                    w.State = WorkerState.Handling;
                    return;
                }
                case HaulPhase.AttachFirst:
                {
                    t.Remaining -= ctx.Dt;
                    if (t.Remaining > 1e-9) return;
                    var c = s.Cart(t.CartId);
                    if (!Logistics.CartIsAt(c, t.SourceSpot)) { CancelTask(s, w); return; }
                    Logistics.Attach(s, ctx, c, w);
                    t.Attached = c.Id;
                    if (t.Kind == HaulKind.Gather) { BeginGather(s, ctx, w, t); return; }
                    if (t.Kind == HaulKind.Tidy) { BeginUnstack(s, ctx, w, t); return; }
                    if (t.Kind == HaulKind.MoveToOutbound && t.SwapCartId < 0 && !c.IsEmpty && ProductionOps.IsFinished(ctx.Data, s.Item(c.Items[0]))) { BeginUnstack(s, ctx, w, t); return; } // M2R2: 같은 모델 더미에 내린다
                    if (t.Kind == HaulKind.Restock || t.Kind == HaulKind.Prestage) { BeginLoadHaul(s, ctx, w, t); return; }
                    var swap = t.SwapCartId >= 0 ? s.Cart(t.SwapCartId) : null;
                    if (swap != null && swap.SpotId == t.TargetSpot && swap.HaulerId < 0) { BeginPark(s, ctx, w, t); return; }
                    t.Phase = HaulPhase.HaulToTarget;
                    HaulToTarget(s, ctx, w, t);
                    return;
                }
                case HaulPhase.WaitPark:
                {
                    w.State = WorkerState.Hauling;
                    t.Remaining -= ctx.Dt;
                    if (t.Remaining > 1e-9) return;
                    BeginPark(s, ctx, w, t);
                    return;
                }
                case HaulPhase.HaulToPark:
                {
                    if (!HaulArrived(s, ctx, w, t.ParkPos)) return;
                    Face(w, t.ParkPos);
                    t.Phase = HaulPhase.Park;
                    t.Remaining = L.CartAttachSeconds;
                    w.State = WorkerState.Handling;
                    return;
                }
                case HaulPhase.Park:
                {
                    t.Remaining -= ctx.Dt;
                    if (t.Remaining > 1e-9) return;
                    if (!CanSetCart(s, ctx, w, t.ParkPos)) { BeginPark(s, ctx, w, t); return; }
                    // 찬 대차를 투입 자리 옆 칸에 세우고 빈 대차를 치우러 간다
                    Logistics.ParkCart(s, ctx, s.Cart(t.Attached), t.ParkPos);
                    t.Attached = -1;
                    t.Phase = HaulPhase.GoToEmpty;
                    WalkTo(s, ctx, w, ctx.Spots.Get(t.TargetSpot).Pos);
                    return;
                }
                case HaulPhase.GoToEmpty:
                {
                    var empty = s.Cart(t.SwapCartId);
                    // 미리 세워 두기: 투입 대차에 아직 아이템이 있으면 그 옆에서 빌 때까지 기다린다
                    if (t.Prestage && empty != null && empty.SpotId == t.TargetSpot && empty.HaulerId < 0 && !empty.IsEmpty)
                    {
                        if (Arrived(w)) { Face(w, ctx.Spots.Get(t.TargetSpot).Pos); w.State = WorkerState.Handling; }
                        return;
                    }
                    if (empty == null || empty.SpotId != t.TargetSpot || empty.HaulerId >= 0)
                    {
                        // 빈 대차가 없어졌다: 세운 찬 대차를 바로 가져온다
                        t.Phase = HaulPhase.GoToParked;
                        WalkTo(s, ctx, w, t.ParkPos, ctx.Spots.Get(t.TargetSpot).Pos);
                        return;
                    }
                    if (!Arrived(w)) return;
                    Face(w, ctx.Spots.Get(t.TargetSpot).Pos);
                    t.Phase = HaulPhase.AttachEmpty;
                    t.Remaining = L.CartAttachSeconds;
                    w.State = WorkerState.Handling;
                    return;
                }
                case HaulPhase.AttachEmpty:
                {
                    t.Remaining -= ctx.Dt;
                    if (t.Remaining > 1e-9) return;
                    var empty = s.Cart(t.SwapCartId);
                    if (empty == null || empty.SpotId != t.TargetSpot || empty.HaulerId >= 0)
                    {
                        t.Phase = HaulPhase.GoToParked;
                        WalkTo(s, ctx, w, t.ParkPos);
                        return;
                    }
                    Logistics.Attach(s, ctx, empty, w);
                    t.Attached = empty.Id;
                    t.Phase = HaulPhase.HaulEmpty;
                    PickReturn(s, ctx, w, t);
                    return;
                }
                case HaulPhase.HaulEmpty:
                {
                    if (t.ReturnSpot == null && !t.HasReturnPark)
                    {
                        // 빈 대차를 둘 곳이 없다: 끈 채 기다리며 판단 주기마다 다시 찾는다
                        w.State = WorkerState.Hauling;
                        t.Remaining -= ctx.Dt;
                        if (t.Remaining > 1e-9) return;
                        PickReturn(s, ctx, w, t);
                        return;
                    }
                    if (!HaulArrived(s, ctx, w, t.ReturnSpot != null ? ctx.Spots.Get(t.ReturnSpot).Pos : t.ReturnPark)) return;
                    var empty = s.Cart(t.Attached);
                    if (t.ReturnSpot != null)
                    {
                        if (s.CartAt(t.ReturnSpot) != null || s.FloorAt(t.ReturnSpot) != null) { t.ReturnSpot = null; PickReturn(s, ctx, w, t); return; }
                        Face(w, ctx.Spots.Get(t.ReturnSpot).Pos);
                        Logistics.Detach(s, ctx, empty, t.ReturnSpot);
                    }
                    else
                    {
                        if (!CanSetCart(s, ctx, w, t.ReturnPark)) { t.HasReturnPark = false; PickReturn(s, ctx, w, t); return; }
                        Face(w, t.ReturnPark);
                        Logistics.ParkCart(s, ctx, empty, t.ReturnPark);
                    }
                    t.ReturnSpot = null;
                    t.HasReturnPark = false;
                    t.Attached = -1;
                    t.Phase = HaulPhase.GoToParked;
                    WalkTo(s, ctx, w, t.ParkPos, ctx.Spots.Get(t.TargetSpot).Pos);
                    return;
                }
                case HaulPhase.GoToParked:
                {
                    var full = s.Cart(t.CartId);
                    if (full == null || !full.Parked || !full.ParkPos.Equals(t.ParkPos)) { FinishTask(s, w); return; }
                    if (!Arrived(w)) return;
                    Face(w, t.ParkPos);
                    t.Phase = HaulPhase.AttachParked;
                    t.Remaining = L.CartAttachSeconds;
                    w.State = WorkerState.Handling;
                    return;
                }
                case HaulPhase.AttachParked:
                {
                    t.Remaining -= ctx.Dt;
                    if (t.Remaining > 1e-9) return;
                    var full = s.Cart(t.CartId);
                    Logistics.Attach(s, ctx, full, w);
                    t.Attached = full.Id;
                    t.HasPark = false;
                    t.Phase = HaulPhase.HaulToTarget;
                    HaulToTarget(s, ctx, w, t);
                    return;
                }
                case HaulPhase.HaulToTarget:
                {
                    if (!HaulArrived(s, ctx, w, HaulTargetPos(ctx, t))) return;
                    var c = s.Cart(t.Attached);
                    if (t.TargetSpot == null)
                    {
                        // 놓을 자리가 없는 빈 대차: 바닥 칸에 세운다
                        if (!t.HasPark || !CanSetCart(s, ctx, w, t.ParkPos)) { Relocate(s, ctx, w, t); return; }
                        Face(w, t.ParkPos);
                        Logistics.ParkCart(s, ctx, c, t.ParkPos);
                        if (t.Kind == HaulKind.MoveCart) DoneCartOrder(s, ctx, c);
                        FinishTask(s, w);
                        return;
                    }
                    Face(w, ctx.Spots.Get(t.TargetSpot).Pos);
                    if (t.Kind == HaulKind.MoveToOutbound && !t.PlaceOnly && !c.IsEmpty)
                    {
                        // 출고 칸에 도착: 바닥 더미로 하나씩 내린다
                        BeginUnstack(s, ctx, w, t);
                        return;
                    }
                    if (s.CartAt(t.TargetSpot) == null && s.FloorAt(t.TargetSpot) == null && CanSetCart(s, ctx, w, ctx.Spots.Get(t.TargetSpot).Pos))
                    {
                        Logistics.Detach(s, ctx, c, t.TargetSpot);
                        if (t.Kind == HaulKind.MoveCart) DoneCartOrder(s, ctx, c);
                        FinishTask(s, w);
                        return;
                    }
                    Relocate(s, ctx, w, t);
                    return;
                }
                case HaulPhase.FetchGoToEmpty:
                case HaulPhase.FetchAttachEmpty:
                case HaulPhase.FetchHaulEmpty:
                case HaulPhase.FetchParkEmpty:
                case HaulPhase.FetchGoToFull:
                case HaulPhase.FetchAttachFull:
                case HaulPhase.FetchHaulFull:
                case HaulPhase.FetchParkFull:
                case HaulPhase.FetchGoToEmptyParked:
                case HaulPhase.FetchAttachEmptyParked:
                case HaulPhase.FetchPlaceEmpty:
                    RunFetch(s, ctx, w, t);
                    return;
                case HaulPhase.HandGo:
                case HaulPhase.HandPick:
                case HaulPhase.HandBring:
                    RunHand(s, ctx, w, t);
                    return;
                case HaulPhase.PlanGo:
                case HaulPhase.PlanAttach:
                case HaulPhase.PlanHaul:
                    RunPlan(s, ctx, w, t);
                    return;
                case HaulPhase.FetchWait:
                    RunFetchWait(s, ctx, w, t);
                    return;
                case HaulPhase.CarryOutWalk:
                    RunCarryOut(s, ctx, w, t);
                    return;
                case HaulPhase.LiftGo:
                case HaulPhase.LiftWait:
                case HaulPhase.LiftCarry:
                    RunLift(s, ctx, w, t);
                    return;
                case HaulPhase.LoadHaul:
                {
                    if (t.Kind == HaulKind.Gather) { RunGather(s, ctx, w, t); return; }
                    if (!Arrived(w)) return;
                    var c = s.Cart(t.Attached);
                    if (c == null) { FinishTask(s, w); return; }
                    bool waits = Logistics.CartHasRoom(s, ctx, c) && Logistics.UnloadingMore(s, c.ProductId, Logistics.LoadLead(s, c)) && BesidePallets(ctx, w.Tile); // 마저 내리기를 기다린다
                    if (!waits && !Logistics.CanLoadHere(s, ctx, c, w)) { AfterLoading(s, ctx, w, t); return; }
                    t.Phase = HaulPhase.Loading;
                    t.Remaining = L.CartLoadSecondsPerUnit;
                    w.State = WorkerState.Handling;
                    return;
                }
                case HaulPhase.UnloadWalk:
                case HaulPhase.Unload:
                    RunUnload(s, ctx, w, t);
                    return;
                case HaulPhase.LoadPickWalk:
                case HaulPhase.LoadPick:
                case HaulPhase.LoadCarry:
                case HaulPhase.LoadPut:
                    RunTruckLoad(s, ctx, w, t);
                    return;
                case HaulPhase.WaitPlace:
                {
                    t.Remaining -= ctx.Dt;
                    if (t.Remaining > 1e-9) return;
                    Relocate(s, ctx, w, t);
                    return;
                }
                case HaulPhase.HaulToStack:
                {
                    if (!Arrived(w)) return;
                    if (!UnstackReady(w.Tile, w.TrailFrom, ctx.Spots.Get(t.StackSpot).Pos)) { BeginUnstack(s, ctx, w, t); return; } // 길을 못 잡고 섰다: 다시 잡는다
                    Face(w, ctx.Spots.Get(t.StackSpot).Pos);
                    t.Phase = HaulPhase.Unstack;
                    t.Remaining = L.FloorStackSecondsPerUnit;
                    w.State = WorkerState.Handling;
                    return;
                }
                case HaulPhase.Unstack:
                {
                    w.State = WorkerState.Handling;
                    t.Remaining -= ctx.Dt;
                    if (t.Remaining > 1e-9) return;
                    var c = s.Cart(t.Attached);
                    if (c == null) { FinishTask(s, w); return; }
                    if (c.IsEmpty) { FinishUnstack(s, ctx, w, t); return; }
                    var sp = ctx.Spots.Get(t.StackSpot);
                    string product = c.ProductId ?? s.Item(c.Items[0]).ProductId;
                    if (sp == null || !StackOk(s, ctx, sp, product, t) || !UnstackReady(w.Tile, w.TrailFrom, sp.Pos)) { BeginUnstack(s, ctx, w, t); return; }
                    if (OtherWorkerOn(s, w, sp.Pos))
                    {
                        // 지나가는 사람이 비킬 때까지. 그 사람도 나에게 막혀 오래 기다리면 먼저 내리고 자리를 비켜 준다
                        t.Remaining = ctx.Dt;
                        t.WaitSeconds += ctx.Dt;
                        if (t.WaitSeconds < L.ClearStuckSeconds) return;
                    }
                    t.WaitSeconds = 0;
                    Logistics.StackOne(s, c, sp);
                    if (c.IsEmpty) { FinishUnstack(s, ctx, w, t); return; }
                    BeginUnstack(s, ctx, w, t);
                    return;
                }
                case HaulPhase.GoToPick:
                {
                    var slot = s.Drop(t.SourceSpot);
                    if (slot == null || !slot.Items.Contains(t.ItemId)) { CancelTask(s, w); return; }
                    if (!Arrived(w)) return;
                    Face(w, ctx.Spots.Get(t.SourceSpot).Pos);
                    slot.Items.Remove(t.ItemId);
                    var it = s.Item(t.ItemId);
                    it.State = ItemState.Carried;
                    it.Location = "worker." + w.Id;
                    ProductionOps.NoteProgress(s);
                    var def = ctx.Factory.Stations[t.StationIndex];
                    w.HasTargetSpot = false; // 지금 목표(내려놓는 자리 옆 칸)를 작업자 자리로 착각하지 않게
                    // 작업자 자리가 다 차 있으면 그 옆 빈 칸으로 가서 올려만 준다 (자리를 겹쳐 잡지 않는다)
                    var spot = FreeSpot(s, ctx, def, w, out var p) ? p : NearFreeTile(s, ctx, def, w);
                    t.Phase = HaulPhase.CarryToTable;
                    PathTo(ctx, w, spot);
                    return;
                }
                case HaulPhase.CarryToTable:
                {
                    if (w.Path.Count == 0 && !AtSpot(w)) { PathTo(ctx, w, w.TargetSpot); return; }
                    if (!Arrived(w)) return;
                    var st = s.Stations[t.StationIndex];
                    var def = ctx.Factory.Stations[t.StationIndex];
                    Face(w, def.Pos);
                    if (st.Current >= 0) { w.State = WorkerState.Handling; return; } // 포장대가 빌 때까지 들고 기다린다
                    var it = s.Item(t.ItemId);
                    st.Current = it.Id;
                    st.Progress = 0;
                    it.State = ItemState.InProcess;
                    it.Location = st.Id;
                    ProductionOps.NoteProgress(s);
                    ctx.Events.Emit(new ItemPlaced(it.Id, st.Id));
                    if (!IsOperatorSpot(def, w.TargetSpot)) { FinishCarry(s, w); return; } // 옆 칸에서 올려만 줌
                    t.Phase = HaulPhase.Process;
                    w.TargetStation = def.Id;
                    UpdateArrivedState(w);
                    if (t.Kind == HaulKind.PairCarry)
                    {
                        var f = s.Worker(t.PartnerId);
                        if (f != null && f.Task != null && f.Task.Phase == HaulPhase.PairFollow)
                        {
                            f.Task.Phase = HaulPhase.Process;
                            f.TargetStation = def.Id;
                            var fs = def.OperatorSpots[0];
                            foreach (var op in def.OperatorSpots) if (!op.Equals(w.TargetSpot)) { fs = op; break; }
                            PathTo(ctx, f, fs);
                        }
                    }
                    return;
                }
                case HaulPhase.PairFollow:
                {
                    var leader = s.Worker(t.PartnerId);
                    if (leader == null || leader.Task == null || leader.Task.ItemId != t.ItemId) FinishCarry(s, w);
                    return;
                }
                case HaulPhase.Process:
                {
                    var st = s.Stations[t.StationIndex];
                    if (st.Current != t.ItemId || st.Progress >= 1) FinishCarry(s, w);
                    return;
                }
                case HaulPhase.Loading:
                {
                    if (t.Kind == HaulKind.Gather) { RunGather(s, ctx, w, t); return; }
                    w.State = WorkerState.Handling;
                    t.Remaining -= ctx.Dt;
                    if (t.Remaining > 1e-9) return;
                    var c = s.Cart(t.Attached);
                    if (c == null) { FinishTask(s, w); return; }
                    bool put = Logistics.LoadMaterialUnit(s, ctx, c, w);
                    if (!put || !Logistics.CanLoadHere(s, ctx, c, w))
                    {
                        // 트럭에서 아직 내리는 중이면 마저 실으려고 기다린다 (지금까지 내린 것만 싣고 가지 않게)
                        if (Logistics.CartHasRoom(s, ctx, c) && Logistics.UnloadingMore(s, c.ProductId, Logistics.LoadLead(s, c)))
                        {
                            t.Remaining = ctx.Dt;
                            // 하역 자리를 막고 있으면 옆으로 비켜서 기다린다. 비킬 곳이 없으면 실은 만큼만 가져간다
                            if (!OnUnloadSpot(ctx, w)) return;
                            if (StandBesidePallets(s, ctx, w)) { t.Phase = HaulPhase.LoadHaul; return; }
                        }
                        AfterLoading(s, ctx, w, t);
                        return;
                    }
                    t.Remaining += L.CartLoadSecondsPerUnit;
                    return;
                }
            }
        }

        /// <summary>
        /// 자재 싣기·미리 싣기: 끄는 대차를 파렛트와 (대각선 포함) 붙은 칸으로 끌고 간다. 대차는 직원 바로 뒤를 따라오므로
        /// 도착하면 직원은 파렛트와 대차 양쪽에 붙어 있다. 실을 자재가 없으면 바로 돌아가는 단계로.
        /// </summary>
        void BeginLoadHaul(GameState s, StepContext ctx, Worker w, HaulTask t)
        {
            var c = s.Cart(t.Attached);
            var target = ctx.Spots.Get(t.TargetSpot).Pos;
            var stand = c != null && Logistics.CartHasRoom(s, ctx, c) ? Logistics.LoadStandTile(s, ctx, w.Tile, c.ProductId ?? Logistics.EarliestPalletProduct(s), target, Logistics.LoadLead(s, c)) : null;
            if (!stand.HasValue || !HaulStand(s, ctx, w, stand.Value)) { t.Phase = HaulPhase.HaulToTarget; HaulToTarget(s, ctx, w, t); return; }
            t.Phase = HaulPhase.LoadHaul;
        }

        static bool IsUnloadSpot(StepContext ctx, GridPos p) => Array.IndexOf(ctx.Factory.MaterialIn.WorkSpots, p) >= 0;

        /// <summary>직원이나 잡은 대차가 하역 자리를 막고 있는지.</summary>
        static bool OnUnloadSpot(StepContext ctx, Worker w) => IsUnloadSpot(ctx, w.Tile) || (w.TowCart >= 0 && IsUnloadSpot(ctx, w.TrailFrom));

        static bool BesidePallets(StepContext ctx, GridPos p)
        {
            foreach (var sp in ctx.Spots.Pallets) if (Logistics.Touching(p, sp.Pos)) return true;
            return false;
        }

        /// <summary>대차를 잡은 채 파렛트 옆의, 직원도 대차도 하역 자리를 막지 않는 가장 가까운 빈 칸으로 간다. 없으면 false.</summary>
        bool StandBesidePallets(GameState s, StepContext ctx, Worker w)
        {
            var map = ctx.Map;
            for (int r = 1; r <= map.Width + map.Height; r++)
                for (int y = 0; y < map.Height; y++)
                    for (int x = 0; x < map.Width; x++)
                    {
                        var p = new GridPos(x, y);
                        if (Math.Abs(x - w.Tile.X) + Math.Abs(y - w.Tile.Y) != r || !map.IsWalkable(p) || IsUnloadSpot(ctx, p) || !BesidePallets(ctx, p) || OccupantOf(s, w, p) != null) continue;
                        if (!PlanHaul(ctx, w, CartGoal.WorkerAt, p)) continue;
                        if (w.CartPath.Count > 0 && !IsUnloadSpot(ctx, w.CartPath[w.CartPath.Count - 1])) { w.HasHaulDest = false; UpdateArrivedState(w); return true; }
                        w.ClearPath();
                        w.TargetSpot = w.Tile;
                    }
            return false;
        }

        /// <summary>여기서 더 실을 수 없다: 대차에 자리가 있고 다른 파렛트에 같은 자재가 있으면 그 옆으로, 아니면 목표 자리로 끌고 간다.</summary>
        void AfterLoading(GameState s, StepContext ctx, Worker w, HaulTask t)
        {
            var c = s.Cart(t.Attached);
            if (c != null && Logistics.CartHasRoom(s, ctx, c) && Logistics.AnyPalletItems(s, c.ProductId))
            {
                var stand = Logistics.LoadStandTile(s, ctx, w.Tile, c.ProductId, ctx.Spots.Get(t.TargetSpot).Pos, Logistics.LoadLead(s, c));
                if (stand.HasValue && !stand.Value.Equals(w.Tile) && HaulStand(s, ctx, w, stand.Value)) { t.Phase = HaulPhase.LoadHaul; return; }
            }
            t.Phase = HaulPhase.HaulToTarget;
            HaulToTarget(s, ctx, w, t);
        }

        /// <summary>교체 순서 1단계: 찬 대차를 세울 투입 자리 옆 칸을 정하고 그 옆으로 끌고 간다. 칸이 없으면 끈 채 기다린다 (대체 동작).</summary>
        void BeginPark(GameState s, StepContext ctx, Worker w, HaulTask t)
        {
            var target = ctx.Spots.Get(t.TargetSpot).Pos;
            var k = Logistics.ParkTileNear(s, ctx, target, w.Tile);
            if (k == null)
            {
                t.Phase = HaulPhase.WaitPark;
                t.Remaining = ctx.Data.Workers.DecisionInterval;
                w.State = WorkerState.Hauling;
                return;
            }
            t.ParkPos = k.Value;
            t.HasPark = true;
            t.Phase = HaulPhase.HaulToPark;
            HaulTo(s, ctx, w, t.ParkPos);
        }

        /// <summary>
        /// 교체 순서 3단계: 끌고 있는 빈 대차를 둘 곳을 정한다. 반납 자리(SwapReturnTarget: 대차가 필요한 완료 자리·가져온 자리·자재 적재 자리)
        /// → 없으면 투입 자리 근처 바닥 빈 칸에 세운다 (멀리 출고 칸까지 끌고 가지 않는다. 세운 빈 대차는 나중에 반납 일이 가져간다).
        /// 모두 없으면 끈 채 기다린다.
        /// </summary>
        void PickReturn(GameState s, StepContext ctx, Worker w, HaulTask t)
        {
            var r = Logistics.SwapReturnTarget(s, ctx, w.Tile, t.SourceSpot);
            if (r != null)
            {
                t.ReturnSpot = r.Id;
                HaulTo(s, ctx, w, r.Pos);
                return;
            }
            var p = Logistics.ParkTileNear(s, ctx, ctx.Spots.Get(t.TargetSpot).Pos, w.Tile);
            if (p != null)
            {
                t.ReturnPark = p.Value;
                t.HasReturnPark = true;
                HaulTo(s, ctx, w, p.Value);
                return;
            }
            t.Remaining = ctx.Data.Workers.DecisionInterval;
            w.State = WorkerState.Hauling;
        }

        /// <summary>바닥에 내릴 다음 출고 칸을 고르고 그 옆으로 간다. 내릴 곳이 없으면 대차째 목표 칸에 두러 간다.</summary>
        void BeginUnstack(GameState s, StepContext ctx, Worker w, HaulTask t)
        {
            var c = s.Cart(t.Attached);
            if (c.IsEmpty) { FinishUnstack(s, ctx, w, t); return; }
            var sp = Logistics.StackSpotFor(s, ctx, c.ProductId ?? s.Item(c.Items[0]).ProductId);
            if (sp == null)
            {
                // 바닥 자리가 모자라다: 남은 것은 대차째 목표 칸에 둔다 (목표 칸이 없으면 대체 자리)
                t.PlaceOnly = true;
                if (t.TargetSpot == null) { Relocate(s, ctx, w, t); return; }
                t.Phase = HaulPhase.HaulToTarget;
                HaulToTarget(s, ctx, w, t);
                return;
            }
            t.StackSpot = sp.Id;
            if (Centered(w) && w.Path.Count == 0 && UnstackReady(w.Tile, w.TrailFrom, sp.Pos))
            {
                w.TargetSpot = w.Tile;
                w.HasTargetSpot = true;
                Face(w, sp.Pos);
                t.Phase = HaulPhase.Unstack;
                t.Remaining = ctx.Data.Balance.Logistics.FloorStackSecondsPerUnit;
                w.State = WorkerState.Handling;
                return;
            }
            t.Phase = HaulPhase.HaulToStack;
            if (t.TargetSpot != null)
            {
                // 내릴 칸 옆에 설 길이 없으면 (구역이 더미로 막힘) 남은 것은 대차째 목표 칸에 둔다
                w.HasHaulDest = false;
                if (!PlanHaul(ctx, w, CartGoal.Beside, sp.Pos))
                {
                    t.PlaceOnly = true;
                    t.Phase = HaulPhase.HaulToTarget;
                    HaulToTarget(s, ctx, w, t);
                    return;
                }
                UpdateArrivedState(w);
                return;
            }
            HaulBeside(s, ctx, w, sp.Pos);
        }

        /// <summary>내릴 칸 옆에 섰는지: 직원이 그 칸과 붙어 있고, 대차가 그 칸 위에 있지 않다.</summary>
        static bool UnstackReady(GridPos worker, GridPos cart, GridPos cell)
            => !cart.Equals(cell) && Logistics.Adjacent(worker, cell);

        /// <summary>정한 출고 칸에 아직 내릴 수 있는지 (같은 품목 덜 찬 더미, 또는 비어 있고 다른 일이 예약하지 않은 칸).</summary>
        static bool StackOk(GameState s, StepContext ctx, Spot sp, string product, HaulTask t)
        {
            if (s.CartAt(sp.Id) != null) return false;
            var f = s.FloorAt(sp.Id);
            if (f != null) return f.ProductId == product && f.Items.Count < ctx.Data.Product(product).FloorStackCap;
            return Logistics.SpotFree(s, sp.Id);
        }

        /// <summary>다 내렸다: 빈 대차를 출고 이동이면 원래 완료 자리로, 정리면 반납 자리로 끌고 간다 (차 있으면 대체 자리·바닥 칸).</summary>
        void FinishUnstack(GameState s, StepContext ctx, Worker w, HaulTask t)
        {
            var empty = s.Cart(t.Attached);
            string home = t.Kind == HaulKind.MoveToOutbound ? t.SourceSpot : null;
            t.Kind = HaulKind.ReturnEmpty;
            t.PlaceOnly = false;
            t.TargetSpot = null; // 출고 칸 예약을 푼다
            var r = home != null && Logistics.SpotFree(s, home) ? ctx.Spots.Get(home) : Logistics.ReturnTarget(s, ctx) ?? Logistics.FindAlternative(s, ctx, empty, t);
            t.Phase = HaulPhase.HaulToTarget;
            if (r != null) { t.TargetSpot = r.Id; HaulToTarget(s, ctx, w, t); return; }
            Relocate(s, ctx, w, t);
        }

        /// <summary>
        /// 당겨 오기 맞바꾸기 (M1.8R): 빈 투입 대차를 앞 공정 완료 자리 옆 칸에 세움(ReturnPark) → 찬 대차를 빼서 다른 옆 칸에 세움(ParkPos)
        /// → 빈 대차를 완료 자리에 넣음 → 찬 대차를 다시 끌고(GoToParked·AttachParked) 투입 자리에 놓는다.
        /// 완료 자리가 비는 시간은 찬 대차를 뺀 뒤 빈 대차를 넣을 때까지 몇 초다.
        /// </summary>
        void RunFetch(GameState s, StepContext ctx, Worker w, HaulTask t)
        {
            var L = ctx.Data.Balance.Logistics;
            var srcPos = ctx.Spots.Get(t.SourceSpot).Pos;
            var full = s.Cart(t.CartId);
            switch (t.Phase)
            {
                case HaulPhase.FetchGoToEmpty:
                case HaulPhase.FetchAttachEmpty:
                {
                    var e = s.Cart(t.SwapCartId);
                    if (!t.Wait && !Logistics.CartIsAt(full, t.SourceSpot)) { CancelTask(s, w); return; }
                    if (!Logistics.CartIsAt(e, t.TargetSpot) || !e.IsEmpty)
                    {
                        if (t.Wait) { CancelTask(s, w); return; }
                        // 빈 투입 대차가 없어졌다: 찬 대차만 끌고 온다
                        Logistics.DropSwap(s, t);
                        t.Phase = HaulPhase.GoToFirst;
                        WalkTo(s, ctx, w, srcPos);
                        return;
                    }
                    if (t.Phase == HaulPhase.FetchGoToEmpty)
                    {
                        if (!Arrived(w)) return;
                        Face(w, ctx.Spots.Get(t.TargetSpot).Pos);
                        t.Phase = HaulPhase.FetchAttachEmpty;
                        t.Remaining = L.CartAttachSeconds;
                        w.State = WorkerState.Handling;
                        return;
                    }
                    t.Remaining -= ctx.Dt;
                    if (t.Remaining > 1e-9) return;
                    Logistics.Attach(s, ctx, e, w);
                    t.Attached = e.Id;
                    t.Phase = HaulPhase.FetchHaulEmpty;
                    t.HasReturnPark = false;
                    PickFetchPark(s, ctx, w, t, srcPos);
                    return;
                }
                case HaulPhase.FetchHaulEmpty:
                {
                    if (!t.HasReturnPark)
                    {
                        w.State = WorkerState.Hauling;
                        t.Remaining -= ctx.Dt;
                        if (t.Remaining > 1e-9) return;
                        PickFetchPark(s, ctx, w, t, srcPos);
                        return;
                    }
                    if (!HaulArrived(s, ctx, w, t.ReturnPark)) return;
                    if (s.CartParkedAt(t.ReturnPark) != null) { t.HasReturnPark = false; PickFetchPark(s, ctx, w, t, srcPos); return; }
                    Face(w, t.ReturnPark);
                    t.Phase = HaulPhase.FetchParkEmpty;
                    t.Remaining = L.CartAttachSeconds;
                    w.State = WorkerState.Handling;
                    return;
                }
                case HaulPhase.FetchParkEmpty:
                {
                    t.Remaining -= ctx.Dt;
                    if (t.Remaining > 1e-9) return;
                    if (!CanSetCart(s, ctx, w, t.ReturnPark)) { t.Phase = HaulPhase.FetchHaulEmpty; t.HasReturnPark = false; PickFetchPark(s, ctx, w, t, srcPos); return; }
                    Logistics.ParkCart(s, ctx, s.Cart(t.Attached), t.ReturnPark);
                    t.Attached = -1;
                    if (t.Wait)
                    {
                        // 역할 고정: 대기 칸에 세운 빈 대차 옆에서 기다린다
                        t.Phase = HaulPhase.FetchWait;
                        w.State = WorkerState.Idle;
                        RunFetchWait(s, ctx, w, t);
                        return;
                    }
                    if (BeginSwapPlan(s, ctx, w, t)) return;
                    t.Phase = HaulPhase.FetchGoToFull;
                    WalkTo(s, ctx, w, srcPos, ctx.Spots.Get(t.TargetSpot).Pos);
                    return;
                }
                case HaulPhase.FetchGoToFull:
                case HaulPhase.FetchAttachFull:
                {
                    if (!Logistics.CartIsAt(full, t.SourceSpot)) { FinishTask(s, w); return; } // 세운 빈 대차는 반납 일이 가져간다
                    if (t.Phase == HaulPhase.FetchGoToFull)
                    {
                        if (!Arrived(w)) return;
                        Face(w, srcPos);
                        t.Phase = HaulPhase.FetchAttachFull;
                        t.Remaining = L.CartAttachSeconds;
                        w.State = WorkerState.Handling;
                        return;
                    }
                    t.Remaining -= ctx.Dt;
                    if (t.Remaining > 1e-9) return;
                    Logistics.Attach(s, ctx, full, w);
                    t.Attached = full.Id;
                    t.ReturnSpot = t.SourceSpot; // 빈 대차를 넣을 때까지 완료 자리를 다른 반납 일이 노리지 않게
                    if (t.SwapCartId >= 0)
                    {
                        // 역할 고정: 찬 대차를 잡은 채 세워 둔 빈 대차 옆으로 가서 빈 대차를 완료 자리로 밀어 넣는다 (대기 칸 하나로 맞바꿈)
                        t.Phase = HaulPhase.FetchGoToEmptyParked;
                        PathTo(ctx, w, Logistics.PushTile(s, ctx, w, t.ReturnPark, srcPos, ctx.Spots.Get(t.TargetSpot).Pos));
                        return;
                    }
                    var k = Logistics.ParkTileNear(s, ctx, srcPos, w.Tile);
                    if (k == null)
                    {
                        // 찬 대차를 세울 칸이 없다: 찬 대차를 바로 가져가고 세운 빈 대차는 반납 일에 맡긴다
                        t.ReturnSpot = null;
                        Logistics.DropSwap(s, t);
                        t.Phase = HaulPhase.HaulToTarget;
                        HaulToTarget(s, ctx, w, t);
                        return;
                    }
                    t.ParkPos = k.Value;
                    t.HasPark = true;
                    t.Phase = HaulPhase.FetchHaulFull;
                    HaulTo(s, ctx, w, t.ParkPos);
                    return;
                }
                case HaulPhase.FetchHaulFull:
                {
                    if (!HaulArrived(s, ctx, w, t.ParkPos)) return;
                    if (s.CartParkedAt(t.ParkPos) != null)
                    {
                        var k = Logistics.ParkTileNear(s, ctx, srcPos, w.Tile);
                        if (k == null) { t.ReturnSpot = null; Logistics.DropSwap(s, t); t.Phase = HaulPhase.HaulToTarget; HaulToTarget(s, ctx, w, t); return; }
                        t.ParkPos = k.Value;
                        HaulTo(s, ctx, w, t.ParkPos);
                        return;
                    }
                    Face(w, t.ParkPos);
                    t.Phase = HaulPhase.FetchParkFull;
                    t.Remaining = L.CartAttachSeconds;
                    w.State = WorkerState.Handling;
                    return;
                }
                case HaulPhase.FetchParkFull:
                {
                    t.Remaining -= ctx.Dt;
                    if (t.Remaining > 1e-9) return;
                    if (!CanSetCart(s, ctx, w, t.ParkPos)) { t.Phase = HaulPhase.FetchHaulFull; HaulTo(s, ctx, w, t.ParkPos); return; }
                    Logistics.ParkCart(s, ctx, full, t.ParkPos);
                    t.Attached = -1;
                    t.Phase = HaulPhase.FetchGoToEmptyParked;
                    WalkTo(s, ctx, w, t.ReturnPark);
                    return;
                }
                case HaulPhase.FetchGoToEmptyParked:
                case HaulPhase.FetchAttachEmptyParked:
                {
                    var e = s.Cart(t.SwapCartId);
                    bool holding = t.Attached >= 0; // 찬 대차를 잡은 채 (역할 고정 맞바꿈)
                    if (e == null || !e.Parked || !e.ParkPos.Equals(t.ReturnPark) || e.HaulerId >= 0)
                    {
                        t.ReturnSpot = null;
                        if (holding) { Logistics.DropSwap(s, t); t.Phase = HaulPhase.HaulToTarget; HaulToTarget(s, ctx, w, t); return; }
                        t.Phase = HaulPhase.GoToParked;
                        WalkTo(s, ctx, w, t.ParkPos);
                        return;
                    }
                    if (t.Phase == HaulPhase.FetchGoToEmptyParked)
                    {
                        if (!Arrived(w)) return;
                        Face(w, t.ReturnPark);
                        t.Phase = HaulPhase.FetchAttachEmptyParked;
                        t.Remaining = L.CartAttachSeconds;
                        w.State = WorkerState.Handling;
                        return;
                    }
                    t.Remaining -= ctx.Dt;
                    if (t.Remaining > 1e-9) return;
                    if (holding)
                    {
                        // 빈 대차를 바로 옆 완료 자리로 밀어 넣고, 잡고 있던 찬 대차를 끌고 투입 자리로 돌아간다
                        t.ReturnSpot = null;
                        if (s.CartAt(t.SourceSpot) == null && s.FloorAt(t.SourceSpot) == null && Logistics.Adjacent(e.ParkPos, srcPos) && Logistics.TowerOn(s, null, srcPos) == null && CanSetCart(s, ctx, w, srcPos)) Logistics.Slide(s, ctx, e, t.SourceSpot);
                        Logistics.DropSwap(s, t);
                        t.HasReturnPark = false;
                        t.Phase = HaulPhase.HaulToTarget;
                        HaulToTarget(s, ctx, w, t);
                        return;
                    }
                    Logistics.Attach(s, ctx, e, w);
                    t.Attached = e.Id;
                    t.HasReturnPark = false;
                    t.Phase = HaulPhase.FetchPlaceEmpty;
                    HaulTo(s, ctx, w, srcPos);
                    return;
                }
                case HaulPhase.FetchPlaceEmpty:
                {
                    if (!HaulArrived(s, ctx, w, srcPos)) return;
                    var e = s.Cart(t.Attached);
                    Face(w, srcPos);
                    t.ReturnSpot = null;
                    if (s.CartAt(t.SourceSpot) == null && s.FloorAt(t.SourceSpot) == null && CanSetCart(s, ctx, w, srcPos)) Logistics.Detach(s, ctx, e, t.SourceSpot);
                    else
                    {
                        // 완료 자리가 막혔다 (드묾): 빈 대차를 근처 바닥에 세운다
                        var k = Logistics.ParkTileNear(s, ctx, srcPos, w.Tile);
                        if (k == null) { t.Phase = HaulPhase.WaitPlace; t.Remaining = ctx.Data.Workers.DecisionInterval; return; }
                        Logistics.ParkCart(s, ctx, e, k.Value);
                    }
                    t.Attached = -1;
                    t.Phase = HaulPhase.GoToParked;
                    WalkTo(s, ctx, w, t.ParkPos);
                    return;
                }
            }
        }

        /// <summary>당겨 오기: 끌고 있는 빈 대차를 세울 앞 공정 완료 자리 옆 칸을 고른다. 없으면 끈 채 기다린다.</summary>
        void PickFetchPark(GameState s, StepContext ctx, Worker w, HaulTask t, GridPos srcPos)
        {
            var k = BestWaitCell(s, ctx, w, s.Cart(t.Attached), srcPos, ctx.Spots.Get(t.TargetSpot).Pos) ?? Logistics.ParkTileNear(s, ctx, srcPos, w.Tile);
            if (k == null)
            {
                t.Remaining = ctx.Data.Workers.DecisionInterval;
                w.State = WorkerState.Hauling;
                return;
            }
            t.ReturnPark = k.Value;
            t.HasReturnPark = true;
            HaulTo(s, ctx, w, t.ReturnPark);
        }

        /// <summary>목표 칸(또는 세울 바닥 칸)으로 끌고 간다 (대차가 그 칸에 들어가도록 한 칸 더 간다).</summary>
        void HaulToTarget(GameState s, StepContext ctx, Worker w, HaulTask t)
        {
            HaulTo(s, ctx, w, HaulTargetPos(ctx, t));
        }

        static GridPos HaulTargetPos(StepContext ctx, HaulTask t) => t.TargetSpot != null ? ctx.Spots.Get(t.TargetSpot).Pos : t.ParkPos;

        /// <summary>
        /// 대상 칸 옆으로 경로를 만든다. 갈 수 없으면 그 자리에서 다시 찾는다. next가 있으면 대상은 대차이고,
        /// 그 대차를 잡아 next로 옮기기까지 가장 짧은 옆 칸으로 간다 (잡은 뒤 되돌아오지 않게).
        /// </summary>
        void WalkTo(GameState s, StepContext ctx, Worker w, GridPos target, GridPos? next = null)
        {
            if (next.HasValue && w.TowCart < 0)
            {
                if (!GrabCart(s, ctx, w, target, CartGoal.CartAt, next.Value, out var stand)) stand = Logistics.GrabTile(s, ctx, w.Tile, target, next.Value);
                PathTo(ctx, w, stand);
                return;
            }
            // 길이 막혔으면 단계를 그대로 두고 목표 칸만 기억한다 (Move가 길이 열리면 다시 찾는다)
            PathTo(ctx, w, Logistics.Approach(s, ctx, w.Tile, target));
        }

        /// <summary>대상 칸 쪽을 바라본다.</summary>
        static void Face(Worker w, GridPos target)
        {
            var t = w.Tile;
            int dx = Math.Sign(target.X - t.X), dy = Math.Sign(target.Y - t.Y);
            if (dx == 0 && dy == 0) return;
            w.FaceX = dx;
            w.FaceY = dy;
        }

        /// <summary>목표가 막혔을 때 대체 자리로 간다. 빈 대차는 바닥 빈 칸에라도 세운다. 없으면 끈 채 기다리며 판단 주기마다 다시 찾는다.</summary>
        void Relocate(GameState s, StepContext ctx, Worker w, HaulTask t)
        {
            var c = s.Cart(t.Attached);
            bool floor = t.Kind == HaulKind.MoveCart || t.Kind == HaulKind.Stock;
            var alt = floor ? null : Logistics.FindAlternative(s, ctx, c, t);
            if (alt != null)
            {
                t.TargetSpot = alt.Id;
                t.HasPark = false;
                t.Phase = HaulPhase.HaulToTarget;
                HaulToTarget(s, ctx, w, t);
                return;
            }
            if (c.IsEmpty || floor)
            {
                var p = Logistics.ParkTileNear(s, ctx, w.Tile, w.Tile);
                if (p != null)
                {
                    t.TargetSpot = null;
                    t.ParkPos = p.Value;
                    t.HasPark = true;
                    t.Phase = HaulPhase.HaulToTarget;
                    HaulToTarget(s, ctx, w, t);
                    return;
                }
                var ob = Logistics.FreeOutbound(s, ctx);
                if (ob != null)
                {
                    t.TargetSpot = ob.Id;
                    t.HasPark = false;
                    t.Phase = HaulPhase.HaulToTarget;
                    HaulToTarget(s, ctx, w, t);
                    return;
                }
            }
            t.Phase = HaulPhase.WaitPlace;
            t.Remaining = ctx.Data.Workers.DecisionInterval;
            w.State = WorkerState.Hauling;
        }

        /// <summary>목표 칸에 닿은 대차의 옮기기 지시를 지운다 (옮기는 동안 목표가 바뀐 지시는 남는다).</summary>
        static void DoneCartOrder(GameState s, StepContext ctx, Cart c)
        {
            var p = Logistics.CartPos(ctx, c);
            for (int i = s.CartOrders.Count - 1; i >= 0; i--)
                if (s.CartOrders[i].CartId == c.Id && p.HasValue && s.CartOrders[i].Target.Equals(p.Value)) s.CartOrders.RemoveAt(i);
        }

        /// <summary>끌고 온 대차를 p 칸에 놓아도 되는지: 다른 대차·물건·사람·끌려가는 대차가 없다.</summary>
        static bool CanSetCart(GameState s, StepContext ctx, Worker w, GridPos p) => ctx.Map.IsWalkable(p) && !OtherWorkerOn(s, w, p);

        static bool IsOperatorSpot(StationDef def, GridPos p)
        {
            foreach (var op in def.OperatorSpots) if (op.Equals(p)) return true;
            return false;
        }

        /// <summary>작업자 자리 옆(상하좌우)의 걸을 수 있고 아무도 잡지 않은 칸. 없으면 지금 칸.</summary>
        static GridPos NearFreeTile(GameState s, StepContext ctx, StationDef def, Worker w)
        {
            foreach (var op in def.OperatorSpots)
                for (int d = 0; d < 4; d++)
                {
                    var n = new GridPos(op.X + (d == 0 ? 1 : d == 1 ? -1 : 0), op.Y + (d == 2 ? 1 : d == 3 ? -1 : 0));
                    if (ctx.Map.IsWalkable(n) && !IsOperatorSpot(def, n) && Occupant(s, n, w) == null) return n;
                }
            return w.Tile;
        }

        /// <summary>들어 오기·2인 운반을 마친다. 다음 스텝 판단에서 담당이나 돕기로 다시 정한다.</summary>
        static void FinishCarry(GameState s, Worker w)
        {
            Logistics.Release(s, w);
            w.TargetStation = null;
            w.HasTargetSpot = false;
            StopAtNearestTile(w);
        }

        static void FinishTask(GameState s, Worker w)
        {
            Logistics.Release(s, w);
            w.HasTargetSpot = false;
            w.State = WorkerState.Idle;
        }

        /// <summary>대차를 끌기 전에 일을 놓는다 (대차가 사라졌거나 담당이 바뀜).</summary>
        static void CancelTask(GameState s, Worker w)
        {
            Logistics.Release(s, w);
            w.HasTargetSpot = false;
            StopAtNearestTile(w);
        }

        /// <summary>목표 칸까지 경로를 만든다 (운반 일용). 갈 수 없으면 false.</summary>
        bool PathTo(StepContext ctx, Worker w, GridPos spot)
        {
            w.HasHaulDest = false;
            if (w.TowCart >= 0 && PlanHaul(ctx, w, CartGoal.WorkerAt, spot)) { UpdateArrivedState(w); return true; }
            w.TowHold = 0;
            w.TargetSpot = spot;
            w.HasTargetSpot = true;
            w.ClearPath();
            // 서 있는 사람을 피해 가는 길이 조금만 길면 그 길로 간다
            if (_state != null && PathAround(ctx, w, spot)) { UpdateArrivedState(w); return true; }
            var from = FirstTile(ctx, w, spot);
            if (Math.Abs(w.X - from.X) > 1e-9 || Math.Abs(w.Y - from.Y) > 1e-9) w.Path.Add(from);
            if (!from.Equals(spot))
            {
                if (!ctx.PathFinder.FindPath(from, spot, _path)) { w.ClearPath(); return false; }
                w.Path.AddRange(_path);
            }
            UpdateArrivedState(w);
            return true;
        }

        /// <summary>칸 사이에 있으면 앞뒤 두 칸 중 goal까지 더 짧은 쪽 칸 (뒤로 돌아갔다 다시 나오지 않게). 칸 중심이면 그 칸.</summary>
        GridPos FirstTile(StepContext ctx, Worker w, GridPos goal)
        {
            var near = w.Tile;
            double dx = w.X - near.X, dy = w.Y - near.Y;
            if (w.TowCart >= 0 || (Math.Abs(dx) < 1e-9 && Math.Abs(dy) < 1e-9)) return near;
            var other = new GridPos(near.X + (Math.Abs(dx) < 1e-9 ? 0 : Math.Sign(dx)), near.Y + (Math.Abs(dy) < 1e-9 ? 0 : Math.Sign(dy)));
            if ((other.X != near.X && other.Y != near.Y) || !ctx.Map.IsWalkable(other) || !ctx.Map.IsWalkable(near)) return near;
            double f = Math.Abs(dx) + Math.Abs(dy);
            if (!ctx.PathFinder.FindPath(near, goal, _path)) return near;
            double a = f + _path.Count;
            if (!ctx.PathFinder.FindPath(other, goal, _path)) return near;
            return 1 - f + _path.Count < a - 1e-9 ? other : near;
        }

        static bool Arrived(Worker w) => w.Path.Count == 0 && AtSpot(w);

        /// <summary>담당자가 돌아왔는데 자리가 없으면 돕던 직원의 자리를 넘겨받는다. 돕던 직원은 곧바로 다시 판단한다.</summary>
        static bool TakeFromHelper(GameState s, StationDef def, Worker w, out GridPos spot)
        {
            foreach (var p in def.OperatorSpots)
            {
                var o = Occupant(s, p, w);
                if (o != null && o.Helping && o.TargetStation == def.Id)
                {
                    o.TargetStation = null;
                    o.HasTargetSpot = false;
                    o.Helping = false;
                    o.ClearPath();
                    if (o.State == WorkerState.Working) o.State = WorkerState.Idle;
                    o.DecisionTimer = 0;
                    spot = p;
                    return true;
                }
            }
            spot = default;
            return false;
        }

        /// <summary>할 일이 없다: 그 자리에 선다 (걷는 중이면 지금 칸에서). 대차가 들어올 칸이나 물건 자리·하역·상차 칸이면 가까운 빈 칸으로 비킨다.</summary>
        void GoIdle(GameState s, StepContext ctx, Worker w)
        {
            w.Helping = false;
            w.TargetStation = null;
            if (StepAside(s, ctx, w)) return;
            w.HasTargetSpot = false;
            if (w.Path.Count > 0) StopAtNearestTile(w);
            if (w.Path.Count == 0) w.State = WorkerState.Idle;
        }

        static void StopAtNearestTile(Worker w)
        {
            var t = w.Tile;
            w.ClearPath();
            if (w.TowCart >= 0 && w.HasTowNext && !Centered(w)) t = w.TowNext; // 대차를 잡고 있으면 하던 걸음은 마친다
            if (Math.Abs(w.X - t.X) > 1e-9 || Math.Abs(w.Y - t.Y) > 1e-9) w.Path.Add(t);
            w.State = w.Path.Count > 0 ? WorkerState.Walking : WorkerState.Idle;
        }

        void GoTo(GameState s, StepContext ctx, Worker w, string stationId, GridPos spot, bool helping)
        {
            w.TargetStation = stationId;
            w.Helping = helping;
            SetTarget(s, ctx, w, spot, true);
        }

        /// <summary>목표 칸을 정하고 경로를 만든다. 이미 같은 칸으로 가는 중이면 경로를 유지한다.</summary>
        void SetTarget(GameState s, StepContext ctx, Worker w, GridPos spot, bool clear)
        {
            bool same = w.HasTargetSpot && w.TargetSpot.Equals(spot);
            w.TargetSpot = spot;
            w.HasTargetSpot = true;
            if (same && (w.Path.Count > 0 || AtSpot(w))) { UpdateArrivedState(w); return; }

            var from = FirstTile(ctx, w, spot);
            w.ClearPath();
            // 칸 사이에 있으면 가까운 칸 중심으로 먼저 돌아가 축 방향 이동을 지킨다
            if (Math.Abs(w.X - from.X) > 1e-9 || Math.Abs(w.Y - from.Y) > 1e-9) w.Path.Add(from);
            if (!from.Equals(spot))
            {
                if (!ctx.PathFinder.FindPath(from, spot, _path))
                {
                    if (clear && TryStartClear(s, ctx, w, spot)) return;
                    // 갈 수 없는 자리: 포기하고 대기
                    w.HasTargetSpot = false;
                    w.TargetStation = null;
                    w.Helping = false;
                    StopAtNearestTile(w);
                    return;
                }
                w.Path.AddRange(_path);
            }
            UpdateArrivedState(w);
        }

        static bool AtSpot(Worker w) => w.HasTargetSpot && w.Path.Count == 0 && Math.Abs(w.X - w.TargetSpot.X) < 1e-9 && Math.Abs(w.Y - w.TargetSpot.Y) < 1e-9;

        static void UpdateArrivedState(Worker w)
        {
            if (w.Clear != null)
            {
                w.State = w.TowCart >= 0 ? WorkerState.Hauling : w.Path.Count > 0 ? WorkerState.Walking : WorkerState.Handling;
                return;
            }
            if (w.Task != null && w.Task.IsCarry)
            {
                var ph = w.Task.Phase;
                bool moving = w.Path.Count > 0;
                if (ph == HaulPhase.CarryToTable) w.State = moving ? (w.Task.Kind == HaulKind.PairCarry ? WorkerState.PairCarrying : WorkerState.Carrying) : WorkerState.Handling;
                else if (ph == HaulPhase.Process) w.State = moving ? WorkerState.Walking : WorkerState.Working;
                else if (ph == HaulPhase.PairFollow) w.State = WorkerState.PairCarrying;
                else w.State = moving ? WorkerState.Walking : WorkerState.Handling;
                return;
            }
            if (w.Task != null && w.Task.Kind == HaulKind.CarryOut)
            {
                bool moving = w.Path.Count > 0;
                if (w.Task.Phase == HaulPhase.PairFollow) w.State = WorkerState.PairCarrying;
                else w.State = moving ? (w.Task.PartnerId >= 0 ? WorkerState.PairCarrying : WorkerState.Carrying) : WorkerState.Handling;
                return;
            }
            if (w.Task != null && w.Task.Phase == HaulPhase.FetchWait && w.Path.Count == 0) { w.State = WorkerState.Idle; return; }
            if (w.Task != null && w.Task.Kind == HaulKind.Lift)
            {
                bool moving = w.Path.Count > 0;
                var ph = w.Task.Phase;
                if (ph == HaulPhase.LiftCarry) w.State = moving ? (w.Task.Solo ? WorkerState.Carrying : WorkerState.PairCarrying) : WorkerState.Handling;
                else if (ph == HaulPhase.PairFollow) w.State = WorkerState.PairCarrying;
                else w.State = moving ? WorkerState.Walking : WorkerState.Handling;
                return;
            }
            if (w.Task != null && w.Task.Kind == HaulKind.HandCarry && w.Path.Count > 0)
            {
                w.State = w.Task.Load.Count > 0 ? WorkerState.Carrying : WorkerState.Walking;
                return;
            }
            if (w.Task != null)
            {
                bool hauling = w.Task.Attached >= 0;
                if (w.Path.Count > 0) w.State = hauling ? WorkerState.Hauling : WorkerState.Walking;
                else w.State = hauling ? WorkerState.Hauling : WorkerState.Handling;
                return;
            }
            if (w.Path.Count > 0) w.State = WorkerState.Walking;
            else if (AtSpot(w)) w.State = w.TargetStation != null ? WorkerState.Working : WorkerState.Idle;
            else w.State = WorkerState.Idle;
        }

        /// <summary>남은 경로가 세워진 대차 칸을 지나지 않는지 (지금 서 있는 칸은 뺀다).</summary>
        static bool PathClear(StepContext ctx, Worker w)
        {
            var here = w.Tile;
            for (int i = 0; i < w.Path.Count; i++)
                if (!w.Path[i].Equals(here) && !ctx.Map.IsWalkable(w.Path[i])) return false;
            if (w.TowCart >= 0 && w.CartPath.Count == w.Path.Count)
                for (int i = 0; i < w.CartPath.Count; i++)
                    if (!w.CartPath[i].Equals(here) && !ctx.Map.IsWalkable(w.CartPath[i])) return false;
            return true;
        }

        /// <summary>
        /// 대차가 길을 막았거나 길을 못 찾아 서 있으면 다시 찾는다 (M1.9R). 목표 칸 자체가 막혔으면 그 옆 빈 칸을 새 목표로 한다.
        /// 갈 수 없으면 지금 칸에서 멈추고 다음 스텝에 다시 찾는다.
        /// </summary>
        void Replan(GameState s, StepContext ctx, Worker w)
        {
            w.TowHold = 0;
            if (w.HasHaulDest && w.TowCart >= 0)
            {
                // 대차를 넣으러 가는 중: 다시 그 칸을 지나가게 찾는다
                var keepState = w.State;
                if (!HaulTo(s, ctx, w, w.HaulDest) && w.Clear == null) { StopAtNearestTile(w); if (w.Path.Count == 0) w.State = keepState; }
                return;
            }
            var goal = w.TargetSpot;
            if (!ctx.Map.IsWalkable(goal))
            {
                var map = ctx.Map;
                var blocked = goal;
                EnsurePlanDist(map);
                Logistics.DistanceMap(map, w.Tile, _planDist); // 걸음 수로 고른다 (직선 거리로 고르면 기계 반대편 칸을 골라 돌아간다)
                int best = int.MaxValue;
                for (int d = 0; d < 4; d++)
                {
                    var n = new GridPos(blocked.X + CX[d], blocked.Y + CY[d]);
                    if (!map.IsWalkable(n)) continue;
                    int c = _planDist[n.Y * map.Width + n.X];
                    if (c < best) { best = c; goal = n; }
                }
            }
            var keep = w.State;
            if (!PathTo(ctx, w, goal))
            {
                w.TargetSpot = goal;
                w.HasTargetSpot = true;
                var t = w.Tile;
                w.ClearPath();
                if (Math.Abs(w.X - t.X) > 1e-9 || Math.Abs(w.Y - t.Y) > 1e-9) w.Path.Add(t);
                if (w.Path.Count == 0) w.State = keep;
                TryStartClear(s, ctx, w, goal);
            }
        }

        /// <summary>걷는 동안 길이 열려 더 짧은 길이 생겼으면 그 길로 바꾼다 (막는 대차가 치워졌는데 먼저 정한 먼 길로 가지 않게).</summary>
        void ShortenPath(GameState s, StepContext ctx, Worker w)
        {
            if (w.Clear != null || w.TowCart >= 0 || !w.HasTargetSpot || w.Path.Count < 3 || !Centered(w)) return;
            if (w.Task != null && w.Task.Kind == HaulKind.Lift && w.Task.Phase == HaulPhase.LiftCarry && !w.Task.Solo) return;
            var here = w.Tile;
            if (!w.Path[w.Path.Count - 1].Equals(w.TargetSpot)) return;
            if (Math.Abs(here.X - w.TargetSpot.X) + Math.Abs(here.Y - w.TargetSpot.Y) >= w.Path.Count) return; // 이미 가장 짧다
            if (!ctx.PathFinder.FindPath(here, w.TargetSpot, _path) || _path.Count >= w.Path.Count) return;
            for (int i = 0; i < _path.Count; i++)
            {
                var o = OccupantOf(s, w, _path[i]);
                if (o != null && (o.Path.Count == 0 || i < 2)) return; // 서 있는 사람을 피해 돌아가는 중이다
            }
            w.Path.Clear();
            w.Path.AddRange(_path);
        }

        void Move(GameState s, StepContext ctx, Worker w)
        {
            bool follower = w.Task != null && w.Task.Phase == HaulPhase.PairFollow;
            bool hauling = w.TowCart >= 0;
            if (!follower && HoldYield(s, ctx, w)) return;
            if (w.TowWait > 0) ResolveBlocked(s, ctx, w);
            if (w.Clear == null && w.Task != null && w.Task.Kind == HaulKind.Lift && w.Task.Phase == HaulPhase.LiftCarry && !w.Task.Solo)
            {
                // 둘이 든 물건은 정한 모양 경로를 그대로 간다: 다음 칸 둘 중 하나가 막혔으면 서서 기다린다
                if (w.Path.Count > 0 && !LiftStepClear(ctx, w))
                {
                    // 길이 바뀌었다: 잠깐 기다려 보고, 그래도 막혀 있으면 대열을 돌리거나 돌아가는 길을 찾는다
                    w.TowWait += ctx.Dt;
                    if (w.TowWait < ctx.Data.Balance.Logistics.TowWaitSeconds * 0.5) return;
                    if (!Detour(s, ctx, w) && (w.TowWait < ctx.Data.Balance.Logistics.TowWaitSeconds * 2 || !ReroutePair(s, ctx, w))) return;
                }
            }
            else if (!follower && w.HasTargetSpot && !AtSpot(w) && (w.Path.Count == 0 || !PathClear(ctx, w))) Replan(s, ctx, w);
            else if (w.Path.Count > 0 && !PathClear(ctx, w)) Replan(s, ctx, w);
            if (w.Path.Count == 0) return;
            if (!follower) ShortenPath(s, ctx, w);
            double speed = WorkerOps.WalkSpeed(w, ctx.Data.Workers);
            var t = w.Task;
            var L = ctx.Data.Balance.Logistics;
            if (hauling) speed *= L.HaulSpeedMultiplier;
            else if (w.Clear != null) { } // 치우러 걸어가는 중
            else if (t != null && t.Phase == HaulPhase.LoadCarry && t.Load.Count > 0 && ctx.Data.Product(s.Item(t.Load[0]).ProductId).Need(HandlingStep.LoadTruck) == 2) speed *= L.SoloLargeCarrySpeedMultiplier; // 둘이 들 물건을 혼자
            else if (t != null && t.Phase == HaulPhase.HandBring && t.Load.Count > 0) speed *= HandSpeed(ctx, s.Item(t.Load[0]).ProductId);
            else if (t != null && t.Phase == HaulPhase.LoadCarry)
            {
                if (L.CarrySpeedMultiplier != null && L.CarrySpeedMultiplier.TryGetValue("small", out double lm)) speed *= lm; // 포장품을 손에 들고 도크로
            }
            else if (t != null && t.Kind == HaulKind.Lift && t.Phase == HaulPhase.LiftCarry)
            {
                var p = t.Solo ? null : s.Worker(t.PartnerId);
                if (p != null) speed = Math.Min(speed, WorkerOps.WalkSpeed(p, ctx.Data.Workers));
                speed *= t.Solo ? L.SoloLargeCarrySpeedMultiplier : L.PairCarrySpeedMultiplier;
            }
            else if (t != null && (t.Phase == HaulPhase.CarryToTable || t.Phase == HaulPhase.CarryOutWalk))
            {
                if (t.Kind == HaulKind.PairCarry || (t.Kind == HaulKind.CarryOut && t.PartnerId >= 0))
                {
                    var p = s.Worker(t.PartnerId);
                    if (p != null) speed = Math.Min(speed, WorkerOps.WalkSpeed(p, ctx.Data.Workers));
                    speed *= L.PairCarrySpeedMultiplier;
                }
                else
                {
                    var prod = ctx.Data.Product(s.Item(t.ItemId).ProductId);
                    string size = prod.Size;
                    if ((size == "large" && t.Kind == HaulKind.CarryOut) || prod.Need(HandlingStep.LoadPack) == 2) speed *= L.SoloLargeCarrySpeedMultiplier; // 큰 가구를 혼자 들기 (2인 운반보다 확실히 느림)
                    else if (L.CarrySpeedMultiplier != null && L.CarrySpeedMultiplier.TryGetValue(size, out double m)) speed *= m;
                }
            }
            double dist = speed * ctx.Dt;
            while (dist > 1e-12 && w.Path.Count > 0)
            {
                var next = w.Path[0];
                bool planned = hauling && w.CartPath.Count == w.Path.Count;
                var cartNext = w.TrailTo;
                if (hauling)
                {
                    if (w.HasTowNext && w.TowNext.Equals(next)) cartNext = w.CartNext;
                    else if (planned) cartNext = w.CartPath[0];
                    // 잡은 방향(밀기·당기기)을 바꾸려면 잠깐 걸린다
                    if (!next.Equals(w.TrailTo))
                    {
                        int grip = next.Equals(w.TrailFrom) ? 2 : 1;
                        if (w.Grip == 0) w.Grip = grip;
                        else if (w.Grip != grip)
                        {
                            if (w.Regrip <= 0) w.Regrip = L.RegripSeconds;
                            w.Regrip -= ctx.Dt;
                            if (w.Regrip > 1e-9) return;
                            w.Grip = grip;
                            w.Regrip = 0;
                        }
                    }
                }
                if (hauling && !ReserveNext(s, w, next, cartNext))
                {
                    // 다른 끌려가는 대차가 차지한 칸: 비킬 때까지 기다린다
                    w.TowWait += ctx.Dt;
                    return;
                }
                if (LeadsPair(w) && !LiftStepClear(ctx, w)) return; // 걸음 중간에 다음 칸이 막혔다
                if (!hauling && StepBlocker(s, w, next, next) != null)
                {
                    // 다음 칸에 다른 직원이 있다: 비킬 때까지 기다린다 (한 칸에 하나만)
                    w.TowWait += ctx.Dt;
                    if (w.State == WorkerState.Walking && w.Task == null && w.TargetStation == null && w.HasTargetSpot && w.TowWait > ctx.Data.Balance.Logistics.TowWaitSeconds * 2 && Centered(w) && Occupies(StepBlocker(s, w, next, next), w.TargetSpot))
                    {
                        // 쉬러 가던 칸에 누가 있으면 여기서 쉰다
                        w.TargetSpot = w.Tile;
                        w.ClearPath();
                        w.TowWait = 0;
                        UpdateArrivedState(w);
                    }
                    return;
                }
                if (!hauling) { w.TowWait = 0; w.TowRetry = 0; }
                double dx = next.X - w.X, dy = next.Y - w.Y;
                if (Math.Abs(dx) + Math.Abs(dy) > 1e-12)
                {
                    w.FaceX = Math.Sign(dx);
                    w.FaceY = Math.Sign(dy);
                    if (LeadsPair(w)) FacePair(s, w);
                }
                double len = Math.Abs(dx) + Math.Abs(dy); // 축 방향 이동만 하므로 맨해튼 = 유클리드
                if (len <= dist + 1e-12)
                {
                    w.X = next.X;
                    w.Y = next.Y;
                    dist -= len;
                    w.Path.RemoveAt(0);
                    if (planned) w.CartPath.RemoveAt(0);
                    if (LeadsPair(w) && t.Poses.Count > 0)
                    {
                        t.Pose = t.Poses[0];
                        t.Poses.RemoveAt(0);
                    }
                    // 직원이 새 칸에 닿으면 대차도 다음 칸에 닿는다 (당기면 직원이 떠난 칸, 밀면 대차 앞 칸)
                    if (hauling && !next.Equals(w.TrailTo))
                    {
                        w.TrailFrom = cartNext;
                        w.TrailTo = next;
                    }
                    if (hauling) w.HasTowNext = false;
                }
                else
                {
                    w.X += dx / len * dist;
                    w.Y += dy / len * dist;
                    dist = 0;
                }
            }
            if (w.Path.Count == 0) UpdateArrivedState(w);
        }
    }
}
