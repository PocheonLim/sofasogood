using System;
using SofaSoGood.Core.Data;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Sim;

namespace SofaSoGood.Core.Systems
{
    /// <summary>
    /// 직원 판단·운반 일 실행·이동 (SPEC 7.3, docs/specs/M1R-logistics.md 4장). 판단은 decisionInterval마다, 이동은 매 스텝.
    /// 우선순위: 0 하던 운반 끝내기 → (1 도크 일 M1.6) → 2 담당 스테이션 작업 → 3 담당 공급(당겨 오기·자재 싣기·출고 이동·빈 대차 반납)
    /// → 4 겸업(4a 운반 돕기, 4b 현장 돕기) → 6 담당 자리에서 대기.
    /// </summary>
    public sealed class WorkerSystem : ISimSystem
    {
        readonly System.Collections.Generic.List<GridPos> _path = new System.Collections.Generic.List<GridPos>();

        /// <inheritdoc />
        public void Step(GameState s, StepContext ctx)
        {
            double interval = ctx.Data.Workers.DecisionInterval;
            for (int i = 0; i < s.Workers.Count; i++)
            {
                var w = s.Workers[i];
                w.PrevX = w.X;
                w.PrevY = w.Y;
                w.TotalSeconds += ctx.Dt;
                if (w.Task != null)
                {
                    if (w.State != WorkerState.Working) w.HaulSeconds += ctx.Dt; // 들고 와서 포장 중인 시간은 운반이 아니다
                    RunTask(s, ctx, w);
                    if (w.Task != null) continue;
                    w.DecisionTimer = 0; // 일을 마쳤으면 이번 스텝에 바로 판단
                }
                w.DecisionTimer -= ctx.Dt;
                if (w.DecisionTimer <= 1e-9)
                {
                    Decide(s, ctx, w);
                    w.DecisionTimer += interval;
                    if (w.DecisionTimer <= 0) w.DecisionTimer = interval;
                }
            }
            for (int i = 0; i < s.Workers.Count; i++) Move(s, ctx, s.Workers[i]);
            for (int i = 0; i < s.Workers.Count; i++) SyncFollower(s, s.Workers[i]);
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
            foreach (var sp in spots.StationDrops[from]) if (s.Drop(sp.Id).ItemId >= 0) n++;
            return n;
        }

        /// <summary>
        /// 스테이션의 일감 수: 투입 아이템 + 처리 중. 완료품을 놓을 곳이 없어 막혀 있으면 0 (지금 할 수 있는 일이 없다).
        /// </summary>
        public static int WorkCount(GameState s, SpotTable spots, int index)
        {
            var st = s.Stations[index];
            if (st.Current >= 0 && st.Progress >= 1) return 0;
            int n = InputCount(s, spots, index);
            if (st.Current >= 0 && st.Progress < 1) n++;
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
        static int NextInputItem(GameState s, SpotTable spots, int index)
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
            foreach (var sp in spots.StationDrops[from]) { int id = s.Drop(sp.Id).ItemId; if (id >= 0) return id; }
            return -1;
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
        static bool FreeSpot(GameState s, StationDef def, Worker w, out GridPos spot)
        {
            if (w.TargetStation == def.Id && w.HasTargetSpot)
            {
                spot = w.TargetSpot;
                return true;
            }
            foreach (var p in def.OperatorSpots)
            {
                if (Occupant(s, p, w) == null)
                {
                    spot = p;
                    return true;
                }
            }
            spot = default;
            return false;
        }

        void Decide(GameState s, StepContext ctx, Worker w)
        {
            var f = ctx.Factory;
            var cfg = ctx.Data.Workers;
            int own = WorkerOps.StationIndex(f, w.Assignment);
            int ownWork = own >= 0 ? WorkCount(s, ctx.Spots, own) : 0;

            // 겸업 중: 돕는 곳에 일감이 남아 있고 담당 일감이 returnThreshold 미만이면 계속 돕는다
            if (w.Helping && s.Multitask && w.TargetStation != null)
            {
                int cur = WorkerOps.StationIndex(f, w.TargetStation);
                bool ownWants = own >= 0 && ownWork >= cfg.ReturnThreshold;
                if (cur >= 0 && WorkCount(s, ctx.Spots, cur) > 0 && !ownWants)
                {
                    if (TryStartCarry(s, ctx, w, cur)) return;
                    GoTo(s, ctx, w, f.Stations[cur].Id, w.TargetSpot, true);
                    return;
                }
            }

            // 2. 담당 스테이션 작업 (포장 담당은 내려놓는 자리에서 들어 오는 것까지)
            if (own >= 0 && ownWork > 0 && TryStartCarry(s, ctx, w, own)) return;
            if (own >= 0 && (ownWork > 0 || s.Stations[own].Blocked == StationBlock.PairWait))
            {
                var def = f.Stations[own];
                if (FreeSpot(s, def, w, out var spot) || TakeFromHelper(s, def, w, out spot))
                {
                    GoTo(s, ctx, w, def.Id, spot, false);
                    return;
                }
            }

            // 3. 담당 공급
            var task = own >= 0 ? OwnSupply(s, ctx, w, own) : null;
            if (task == null && w.Assignment == Worker.ShippingAssignment) task = ShippingWork(s, ctx, w);
            if (task != null)
            {
                StartTask(s, ctx, w, task);
                return;
            }

            // 4. 겸업 지원 (담당 없는 직원은 이것만)
            if (s.Multitask && (own < 0 || ownWork == 0))
            {
                // 4a. 운반 돕기
                task = BestHelpHaul(s, ctx, w);
                if (task != null)
                {
                    StartTask(s, ctx, w, task);
                    return;
                }

                // 4b. 현장 돕기
                int best = -1, bestScore = 0;
                GridPos bestSpot = default;
                for (int i = 0; i < f.Stations.Length; i++)
                {
                    if (i == own) continue;
                    var st = s.Stations[i];
                    int q = WorkCount(s, ctx.Spots, i);
                    // 일감이 helpThreshold 미만이어도 더 올 아이템이 없으면(꼬리) 돕는다. 그러지 않으면 담당 없는 스테이션에 남은 몇 개가 끝나지 않는다.
                    // 앞 공정 완료 대차에 당겨 올 것이 기다리고 있으면 그것도 일감으로 친다 (투입을 비워야 당겨 온다).
                    if (q == 0 || (q < cfg.HelpThreshold && Logistics.MoreComing(s, ctx, i) && q + Logistics.WaitingUpstream(s, ctx, i) < cfg.HelpThreshold)) continue;
                    if (!FreeSpot(s, f.Stations[i], w, out var spot)) continue;
                    int present = Claimed(s, st.Id, w);
                    int score = q * (present < RequiredWorkers(s, ctx, i) ? 2 : 1);
                    if (score > bestScore)
                    {
                        best = i;
                        bestScore = score;
                        bestSpot = spot;
                    }
                }
                if (best >= 0)
                {
                    if (TryStartCarry(s, ctx, w, best)) return;
                    GoTo(s, ctx, w, f.Stations[best].Id, bestSpot, true);
                    return;
                }
            }

            // 6. 대기: 담당 자리로 (자리가 차 있으면 그 자리에 서 있지 않는다)
            GoIdle(s, ctx, w);
        }

        /// <summary>
        /// 담당 스테이션 공급 (우선순위 3). 처리 중인 아이템이 없을 때(또는 완료품을 놓을 곳을 기다릴 때)만 부른다.
        /// 당겨 오기 → 자재 싣기(첫 공정) → 자기 완료 자리 빈 대차 반납 → 완성품 출고 이동(출하 담당이 없거나 바쁠 때).
        /// </summary>
        static HaulTask OwnSupply(GameState s, StepContext ctx, Worker w, int own)
        {
            var t = Logistics.FindPull(s, ctx, own);
            if (t != null) return t;
            if (FeedsFromMaterial(s, ctx, own))
            {
                t = Logistics.FindLoadMaterial(s, ctx);
                if (t != null) return t;
                // 자재 적재 자리에 대차가 없으면 빈 대차를 가져다 놓는다 (모든 완료 자리에 대차가 있을 때만 — 반납 규칙)
                var m = ctx.Spots.MaterialCart;
                if (m != null && s.CartAt(m.Id) == null && s.Pallets.Count > 0)
                {
                    t = Logistics.FindReturnEmpty(s, ctx, w);
                    if (t != null && t.TargetSpot == m.Id) return t;
                }
            }
            var outSpot = ctx.Spots.StationOut[own];
            if (outSpot != null && s.Stations[own].Blocked == StationBlock.NoOutputCart)
            {
                t = Logistics.FindReturnEmpty(s, ctx, w);
                if (t != null && t.TargetSpot == outSpot.Id) return t;
            }
            if (outSpot != null && !FreeShippingWorker(s))
            {
                t = Logistics.FindMoveToOutbound(s, ctx, out _);
                if (t != null && t.SourceSpot == outSpot.Id) return t;
            }
            return null;
        }

        /// <summary>스테이션이 자재 파렛트를 처음 받는 공정인지 (파렛트·자재 대차의 아이템이 이 공정으로 간다).</summary>
        static bool FeedsFromMaterial(GameState s, StepContext ctx, int index)
        {
            string process = s.Stations[index].Process;
            foreach (var p in s.Pallets)
                if (p.Items.Count > 0 && ProductionOps.NextProcess(ctx.Data, s.Item(p.Items[0])) == process) return true;
            var m = ctx.Spots.MaterialCart;
            var c = m == null ? null : s.CartAt(m.Id);
            return c != null && !c.IsEmpty && ProductionOps.NextProcess(ctx.Data, s.Item(c.Items[0])) == process;
        }

        /// <summary>일이 없는 재고·출하 담당이 있는지.</summary>
        static bool FreeShippingWorker(GameState s)
        {
            for (int i = 0; i < s.Workers.Count; i++)
            {
                var o = s.Workers[i];
                if (o.Assignment == Worker.ShippingAssignment && o.Task == null) return true;
            }
            return false;
        }

        /// <summary>재고·출하 담당의 일: 출고 이동 → 빈 대차 반납 → 대차째 둔 것 정리.</summary>
        static HaulTask ShippingWork(GameState s, StepContext ctx, Worker w)
        {
            return Logistics.FindMoveToOutbound(s, ctx, out _) ?? Logistics.FindReturnEmpty(s, ctx, w) ?? Logistics.FindTidy(s, ctx);
        }

        /// <summary>겸업 운반 돕기 (4a): 열린 운반 일 중 점수가 가장 높은 것. 같으면 가까운 것, 그다음 후보 순서.</summary>
        static HaulTask BestHelpHaul(GameState s, StepContext ctx, Worker w)
        {
            HaulTask best = null;
            int bestScore = 0, bestDist = 0;
            void Offer(HaulTask t, int score)
            {
                if (t == null) return;
                int d = Logistics.Distance(ctx, w, t);
                if (best == null || score > bestScore || (score == bestScore && d < bestDist))
                {
                    best = t;
                    bestScore = score;
                    bestDist = d;
                }
            }
            var ob = Logistics.FindMoveToOutbound(s, ctx, out bool blocked);
            Offer(ob, blocked ? Logistics.ScoreOutboundBlocked : Logistics.ScoreOutbound);
            Offer(Logistics.FindReturnEmpty(s, ctx, w), Logistics.ScoreReturnEmpty);
            for (int i = 0; i < s.Stations.Count; i++)
            {
                var t = Logistics.FindPull(s, ctx, i);
                if (t == null) continue;
                var st = s.Stations[i];
                int score = st.Current >= 0 && st.Progress < 1
                    ? Logistics.ScorePullPrefetch
                    : Logistics.ScorePullIdle + Logistics.ScorePullPerWorker * CountWorkingAt(s, st.Id);
                Offer(t, score);
            }
            Offer(Logistics.FindLoadMaterial(s, ctx), Logistics.ScoreLoadMaterial);
            Offer(Logistics.FindTidy(s, ctx), Logistics.ScoreTidy);
            for (int i = 0; i < s.Stations.Count; i++)
                if (Logistics.IsCarryFed(ctx, i) && CountWorkingAt(s, s.Stations[i].Id) > 0)
                    Offer(Logistics.FindCarry(s, ctx, i), Logistics.ScoreCarry);
            return best;
        }

        static int CountWorkingAt(GameState s, string stationId)
        {
            int n = 0;
            for (int i = 0; i < s.Workers.Count; i++) if (s.Workers[i].IsWorkingAt(stationId)) n++;
            return n;
        }

        /// <summary>손으로 들어 오는 스테이션이고 포장대가 비었으면 들어 오기 일을 잡는다.</summary>
        bool TryStartCarry(GameState s, StepContext ctx, Worker w, int index)
        {
            if (!Logistics.IsCarryFed(ctx, index)) return false;
            var t = Logistics.FindCarry(s, ctx, index);
            if (t == null) return false;
            StartTask(s, ctx, w, t);
            return w.Task != null;
        }

        /// <summary>운반 일을 잡고 첫 칸으로 출발한다. 갈 수 없으면 일을 놓는다.</summary>
        void StartTask(GameState s, StepContext ctx, Worker w, HaulTask t)
        {
            Logistics.Claim(s, w, t);
            if (!PathTo(ctx, w, Logistics.FirstPos(ctx, t))) CancelTask(s, w);
        }

        // ───────────── 운반 일 실행 (우선순위 0: 끝날 때까지 다시 판단하지 않는다) ─────────────

        void RunTask(GameState s, StepContext ctx, Worker w)
        {
            var t = w.Task;
            var L = ctx.Data.Balance.Logistics;
            switch (t.Phase)
            {
                case HaulPhase.GoToFirst:
                {
                    var c = FirstCart(s, t, out string at);
                    if (c == null || c.SpotId != at) { CancelTask(s, w); return; }
                    if (!Arrived(w)) return;
                    if (t.Kind == HaulKind.Tidy)
                    {
                        t.Phase = HaulPhase.Unstack;
                        t.Remaining = L.FloorStackSecondsPerUnit;
                        w.State = WorkerState.Handling;
                        return;
                    }
                    t.Phase = HaulPhase.AttachFirst;
                    t.Remaining = L.CartAttachSeconds;
                    w.State = WorkerState.Handling;
                    return;
                }
                case HaulPhase.AttachFirst:
                {
                    t.Remaining -= ctx.Dt;
                    if (t.Remaining > 1e-9) return;
                    var c = FirstCart(s, t, out string at);
                    if (c == null || c.SpotId != at) { CancelTask(s, w); return; }
                    Logistics.Attach(s, ctx, c, w);
                    t.Attached = c.Id;
                    if (t.SwapCartId >= 0)
                    {
                        t.Phase = HaulPhase.HaulToSource;
                        HaulTo(s, ctx, w, t.SourceSpot);
                    }
                    else
                    {
                        t.Phase = HaulPhase.HaulToTarget;
                        HaulTo(s, ctx, w, t.TargetSpot);
                    }
                    return;
                }
                case HaulPhase.HaulToSource:
                {
                    if (!Arrived(w)) return;
                    var full = s.Cart(t.CartId);
                    if (full != null && full.SpotId == t.SourceSpot)
                    {
                        t.Phase = HaulPhase.Swap;
                        t.Remaining = L.CartAttachSeconds;
                        w.State = WorkerState.Handling;
                        return;
                    }
                    PlaceAtSourceOrRelocate(s, ctx, w, t);
                    return;
                }
                case HaulPhase.Swap:
                {
                    t.Remaining -= ctx.Dt;
                    if (t.Remaining > 1e-9) return;
                    var full = s.Cart(t.CartId);
                    if (full == null || full.SpotId != t.SourceSpot) { PlaceAtSourceOrRelocate(s, ctx, w, t); return; }
                    var empty = s.Cart(t.Attached);
                    Logistics.Detach(s, ctx, empty, t.SourceSpot);
                    Logistics.Attach(s, ctx, full, w);
                    t.Attached = full.Id;
                    t.Phase = HaulPhase.HaulToTarget;
                    HaulTo(s, ctx, w, t.TargetSpot);
                    return;
                }
                case HaulPhase.HaulToTarget:
                {
                    if (!Arrived(w)) return;
                    if (t.Kind == HaulKind.MoveToOutbound && s.CartAt(t.TargetSpot) == null && s.FloorAt(t.TargetSpot) == null)
                    {
                        // 출고 칸에 도착: 바닥 더미로 하나씩 내린다
                        t.Phase = HaulPhase.Unstack;
                        t.Remaining = L.FloorStackSecondsPerUnit;
                        w.State = WorkerState.Handling;
                        return;
                    }
                    if (s.CartAt(t.TargetSpot) == null && s.FloorAt(t.TargetSpot) == null)
                    {
                        Logistics.Detach(s, ctx, s.Cart(t.Attached), t.TargetSpot);
                        FinishTask(s, w);
                        return;
                    }
                    Relocate(s, ctx, w, t);
                    return;
                }
                case HaulPhase.WaitPlace:
                {
                    t.Remaining -= ctx.Dt;
                    if (t.Remaining > 1e-9) return;
                    Relocate(s, ctx, w, t);
                    return;
                }
                case HaulPhase.Unstack:
                {
                    w.State = WorkerState.Handling;
                    t.Remaining -= ctx.Dt;
                    if (t.Remaining > 1e-9) return;
                    bool moving = t.Kind == HaulKind.MoveToOutbound;
                    var c = s.Cart(moving ? t.Attached : t.CartId);
                    if (c == null || (!moving && c.SpotId != t.SourceSpot)) { FinishTask(s, w); return; }
                    if (c.IsEmpty) { FinishUnstack(s, ctx, w, t, c); return; }
                    var sp = Logistics.StackSpotFor(s, ctx, c.ProductId ?? s.Item(c.Items[0]).ProductId);
                    if (sp == null)
                    {
                        // 바닥 자리가 모자라다: 남은 것은 대차째 그 칸에 둔다
                        if (moving) Logistics.Detach(s, ctx, c, t.TargetSpot);
                        FinishTask(s, w);
                        return;
                    }
                    Logistics.StackOne(s, c, sp);
                    if (c.IsEmpty) { FinishUnstack(s, ctx, w, t, c); return; }
                    t.Remaining += L.FloorStackSecondsPerUnit;
                    return;
                }
                case HaulPhase.GoToPick:
                {
                    var slot = s.Drop(t.SourceSpot);
                    if (slot == null || slot.ItemId != t.ItemId) { CancelTask(s, w); return; }
                    if (!Arrived(w)) return;
                    slot.ItemId = -1;
                    var it = s.Item(t.ItemId);
                    it.State = ItemState.Carried;
                    it.Location = "worker." + w.Id;
                    ProductionOps.NoteProgress(s);
                    var def = ctx.Factory.Stations[t.StationIndex];
                    w.HasTargetSpot = false; // 지금 목표(내려놓는 자리)를 작업자 자리로 착각하지 않게
                    // 작업자 자리가 다 차 있으면 그 옆 빈 칸으로 가서 올려만 준다 (자리를 겹쳐 잡지 않는다)
                    var spot = FreeSpot(s, def, w, out var p) ? p : NearFreeTile(s, ctx, def, w);
                    t.Phase = HaulPhase.CarryToTable;
                    PathTo(ctx, w, spot);
                    return;
                }
                case HaulPhase.CarryToTable:
                {
                    if (w.Path.Count == 0 && !AtSpot(w)) { PathTo(ctx, w, w.TargetSpot); return; }
                    if (!Arrived(w)) return;
                    var st = s.Stations[t.StationIndex];
                    if (st.Current >= 0) { w.State = WorkerState.Handling; return; } // 포장대가 빌 때까지 들고 기다린다
                    var it = s.Item(t.ItemId);
                    st.Current = it.Id;
                    st.Progress = 0;
                    it.State = ItemState.InProcess;
                    it.Location = st.Id;
                    ProductionOps.NoteProgress(s);
                    ctx.Events.Emit(new ItemPlaced(it.Id, st.Id));
                    var def = ctx.Factory.Stations[t.StationIndex];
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
                case HaulPhase.GoToLoad:
                {
                    var c = s.Cart(t.CartId);
                    if (c == null || c.SpotId != t.SourceSpot) { CancelTask(s, w); return; }
                    if (!Arrived(w)) return;
                    t.Phase = HaulPhase.Loading;
                    t.Remaining = L.CartLoadSecondsPerUnit;
                    w.State = WorkerState.Handling;
                    return;
                }
                case HaulPhase.Loading:
                {
                    t.Remaining -= ctx.Dt;
                    if (t.Remaining > 1e-9) return;
                    if (!Logistics.LoadMaterialUnit(s, ctx, t.CartId)) { CancelTask(s, w); return; }
                    var c = s.Cart(t.CartId);
                    if (!Logistics.FindLoadMaterialContinues(s, ctx, c)) { CancelTask(s, w); return; }
                    t.Remaining += L.CartLoadSecondsPerUnit;
                    return;
                }
            }
        }

        /// <summary>다 내렸다: 출고 이동이면 빈 대차를 원래 완료 자리로 끌고 돌아간다 (차 있으면 대체 자리). 정리면 끝.</summary>
        void FinishUnstack(GameState s, StepContext ctx, Worker w, HaulTask t, Cart c)
        {
            if (t.Kind != HaulKind.MoveToOutbound) { FinishTask(s, w); return; }
            t.Kind = HaulKind.ReturnEmpty;
            t.TargetSpot = t.SourceSpot;
            t.Phase = HaulPhase.HaulToTarget;
            HaulTo(s, ctx, w, t.TargetSpot);
            UpdateArrivedState(w);
        }

        static Cart FirstCart(GameState s, HaulTask t, out string at)
        {
            if (t.SwapCartId >= 0)
            {
                at = t.TargetSpot;
                return s.Cart(t.SwapCartId);
            }
            at = t.SourceSpot;
            return s.Cart(t.CartId);
        }

        /// <summary>교환하러 간 자리에 찬 대차가 없다: 그 자리가 비었으면 빈 대차를 거기 두고 끝, 아니면 대체 자리 (교착 방지 2).</summary>
        void PlaceAtSourceOrRelocate(GameState s, StepContext ctx, Worker w, HaulTask t)
        {
            if (s.CartAt(t.SourceSpot) == null)
            {
                Logistics.Detach(s, ctx, s.Cart(t.Attached), t.SourceSpot);
                FinishTask(s, w);
                return;
            }
            Relocate(s, ctx, w, t);
        }

        /// <summary>목표가 막혔을 때 대체 자리로 간다. 없으면 끈 채 기다리며 판단 주기마다 다시 찾는다.</summary>
        void Relocate(GameState s, StepContext ctx, Worker w, HaulTask t)
        {
            var c = s.Cart(t.Attached);
            var alt = Logistics.FindAlternative(s, ctx, c, t);
            if (alt != null)
            {
                t.TargetSpot = alt.Id;
                t.Phase = HaulPhase.HaulToTarget;
                if (Arrived(w) && w.TargetSpot.Equals(alt.Pos)) return; // 이미 그 칸: 다음 스텝에 놓는다
                HaulTo(s, ctx, w, alt.Id);
                return;
            }
            t.Phase = HaulPhase.WaitPlace;
            t.Remaining = ctx.Data.Workers.DecisionInterval;
            w.State = WorkerState.Hauling;
        }

        void HaulTo(GameState s, StepContext ctx, Worker w, string spotId)
        {
            if (!PathTo(ctx, w, ctx.Spots.Get(spotId).Pos))
            {
                // 갈 수 없는 자리 (데이터 검증으로 막혀 있어 정상적으로는 없다): 끈 채 기다린다
                w.Task.Phase = HaulPhase.WaitPlace;
                w.Task.Remaining = ctx.Data.Workers.DecisionInterval;
            }
        }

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
            w.TargetSpot = spot;
            w.HasTargetSpot = true;
            var from = w.Tile;
            w.Path.Clear();
            if (Math.Abs(w.X - from.X) > 1e-9 || Math.Abs(w.Y - from.Y) > 1e-9) w.Path.Add(from);
            if (!from.Equals(spot))
            {
                if (!ctx.PathFinder.FindPath(from, spot, _path)) { w.Path.Clear(); return false; }
                w.Path.AddRange(_path);
            }
            UpdateArrivedState(w);
            return true;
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
                    o.Path.Clear();
                    if (o.State == WorkerState.Working) o.State = WorkerState.Idle;
                    o.DecisionTimer = 0;
                    spot = p;
                    return true;
                }
            }
            spot = default;
            return false;
        }

        void GoIdle(GameState s, StepContext ctx, Worker w)
        {
            var f = ctx.Factory;
            GridPos home;
            bool hasHome = false;
            var ownDef = WorkerOps.FindStation(f, w.Assignment);
            home = default;
            if (ownDef != null)
            {
                // 지금 서 있는(가는) 자리가 담당 스테이션 자리면 그대로
                if (w.HasTargetSpot)
                    foreach (var p in ownDef.OperatorSpots)
                        if (p.Equals(w.TargetSpot)) { home = p; hasHome = true; break; }
                if (!hasHome)
                foreach (var p in ownDef.OperatorSpots)
                    if (Occupant(s, p, w) == null) { home = p; hasHome = true; break; }
            }
            else if (w.Assignment == Worker.ShippingAssignment && f.Outbound.WorkSpots != null && f.Outbound.WorkSpots.Length > 0)
            {
                home = f.Outbound.WorkSpots[0];
                hasHome = Occupant(s, home, w) == null;
            }
            w.Helping = false;
            w.TargetStation = null;
            if (!hasHome)
            {
                // 담당 없음 또는 자리 없음: 그 자리에 선다 (걷는 중이면 지금 칸에서 멈춘다)
                w.HasTargetSpot = false;
                if (w.Path.Count > 0) StopAtNearestTile(w);
                if (w.Path.Count == 0) w.State = WorkerState.Idle;
                return;
            }
            SetTarget(ctx, w, home);
        }

        static void StopAtNearestTile(Worker w)
        {
            var t = w.Tile;
            w.Path.Clear();
            if (Math.Abs(w.X - t.X) > 1e-9 || Math.Abs(w.Y - t.Y) > 1e-9) w.Path.Add(t);
            w.State = w.Path.Count > 0 ? WorkerState.Walking : WorkerState.Idle;
        }

        void GoTo(GameState s, StepContext ctx, Worker w, string stationId, GridPos spot, bool helping)
        {
            w.TargetStation = stationId;
            w.Helping = helping;
            SetTarget(ctx, w, spot);
        }

        /// <summary>목표 칸을 정하고 경로를 만든다. 이미 같은 칸으로 가는 중이면 경로를 유지한다.</summary>
        void SetTarget(StepContext ctx, Worker w, GridPos spot)
        {
            bool same = w.HasTargetSpot && w.TargetSpot.Equals(spot);
            w.TargetSpot = spot;
            w.HasTargetSpot = true;
            if (same && (w.Path.Count > 0 || AtSpot(w))) { UpdateArrivedState(w); return; }

            var from = w.Tile;
            w.Path.Clear();
            // 칸 사이에 있으면 가까운 칸 중심으로 먼저 돌아가 축 방향 이동을 지킨다
            if (Math.Abs(w.X - from.X) > 1e-9 || Math.Abs(w.Y - from.Y) > 1e-9) w.Path.Add(from);
            if (!from.Equals(spot))
            {
                if (!ctx.PathFinder.FindPath(from, spot, _path))
                {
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

        static void Move(GameState s, StepContext ctx, Worker w)
        {
            if (w.Path.Count == 0) return;
            double speed = WorkerOps.WalkSpeed(w, ctx.Data.Workers);
            var t = w.Task;
            var L = ctx.Data.Balance.Logistics;
            if (t != null && t.Attached >= 0) speed *= L.HaulSpeedMultiplier;
            else if (t != null && t.Phase == HaulPhase.CarryToTable)
            {
                if (t.Kind == HaulKind.PairCarry)
                {
                    var p = s.Worker(t.PartnerId);
                    if (p != null) speed = Math.Min(speed, WorkerOps.WalkSpeed(p, ctx.Data.Workers));
                    speed *= L.PairCarrySpeedMultiplier;
                }
                else
                {
                    string size = ctx.Data.Product(s.Item(t.ItemId).ProductId).Size;
                    if (L.CarrySpeedMultiplier != null && L.CarrySpeedMultiplier.TryGetValue(size, out double m)) speed *= m;
                }
            }
            double dist = speed * ctx.Dt;
            while (dist > 1e-12 && w.Path.Count > 0)
            {
                var next = w.Path[0];
                double dx = next.X - w.X, dy = next.Y - w.Y;
                double len = Math.Abs(dx) + Math.Abs(dy); // 축 방향 이동만 하므로 맨해튼 = 유클리드
                if (len <= dist + 1e-12)
                {
                    w.X = next.X;
                    w.Y = next.Y;
                    dist -= len;
                    w.Path.RemoveAt(0);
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
