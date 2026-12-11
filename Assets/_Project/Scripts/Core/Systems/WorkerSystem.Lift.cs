using System;
using System.Collections.Generic;
using SofaSoGood.Core.Data;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Sim;

namespace SofaSoGood.Core.Systems
{
    /// <summary>
    /// 2인 들기 (M1 침대 공장, SPEC 7.3). 품목 handling이 2인 단계(조립 완료품 내려놓기·포장대에 올리기·포장 완료품 내려놓기)는
    /// 반드시 둘이 한다: 물건을 사이에 두고 마주 본 두 칸(키패드 8과 2, 물건의 위·아래 칸)에 서서 함께 들고, 그 모양 그대로 옮겨 내려놓는다.
    /// 짝이 올 때까지 기다린다. 같은 작업대의 직원과 일 없는 직원은 바로 짝이 되고, pairWaitTimeout이 지나면
    /// 공정 순서(가공 → 엣지 → 조립 → 포장, 담당 없음은 마지막)로 다른 직원을 짝으로 부른다 (하던 물건·운반은 끝내고 온다).
    /// 짝 없는 들기가 둘 생기면 나중에 시작한 쪽이 먼저 시작한 쪽의 짝이 된다 (교착 방지).
    /// </summary>
    public sealed partial class WorkerSystem
    {
        readonly List<GridPos> _liftPath = new List<GridPos>();
        int[] _liftParent = new int[0];
        readonly Queue<int> _liftQueue = new Queue<int>();

        /// <summary>작업대의 들기 기준 칸: 작업자 자리(위·아래)와 같은 열의 작업대 칸.</summary>
        public static GridPos TableAnchor(StationDef def)
        {
            int fw = Math.Max(1, def.Footprint.X);
            foreach (var op in def.OperatorSpots)
                if (op.X >= def.Pos.X && op.X < def.Pos.X + fw) return new GridPos(op.X, def.Pos.Y);
            return def.Pos;
        }

        /// <summary>물건 칸(anchor)의 위(top) 또는 아래 들기 칸.</summary>
        public static GridPos LiftTile(GridPos anchor, bool top) => new GridPos(anchor.X, anchor.Y + (top ? -1 : 1));

        /// <summary>이 아이템의 2인 들기 일이 이미 있는지.</summary>
        static HaulTask LiftFor(GameState s, int itemId)
        {
            for (int i = 0; i < s.Workers.Count; i++)
            {
                var t = s.Workers[i].Task;
                if (t != null && t.Kind == HaulKind.Lift && t.ItemId == itemId) return t;
            }
            return null;
        }

        /// <summary>짝이 없는(짝을 기다리는) 들기 일 중 가장 먼저 시작한 것 (except 직원의 일은 뺀다). 없으면 null.</summary>
        static HaulTask OpenLift(GameState s, Worker except)
        {
            HaulTask best = null;
            for (int i = 0; i < s.Workers.Count; i++)
            {
                var o = s.Workers[i];
                var t = o.Task;
                if (o == except || t == null || t.Kind != HaulKind.Lift || t.PartnerId >= 0) continue;
                if (t.Phase != HaulPhase.LiftGo && t.Phase != HaulPhase.LiftWait) continue;
                if (best == null || t.Id < best.Id) best = t;
            }
            return best;
        }

        static Worker OwnerOf(GameState s, HaulTask t)
        {
            for (int i = 0; i < s.Workers.Count; i++) if (s.Workers[i].Task == t) return s.Workers[i];
            return null;
        }

        /// <summary>들기 일의 물건 칸 (내려놓는 자리에서 들면 그 자리, 아니면 작업대 기준 칸).</summary>
        static GridPos LiftAnchor(StepContext ctx, HaulTask t)
            => t.SourceSpot != null ? ctx.Spots.Get(t.SourceSpot).Pos : TableAnchor(ctx.Factory.Stations[t.StationIndex]);

        /// <summary>
        /// 2인 들기를 시작한다 (w가 첫 사람). 이미 짝을 기다리는 다른 들기가 있으면 그 짝이 된다. 이 아이템의 들기가 이미 있으면 false.
        /// </summary>
        bool TryStartLift(GameState s, StepContext ctx, Worker w, int station, HandlingStep step, int itemId, string sourceSpot, int truckId = -1, Worker mate = null)
        {
            // 팀(mate)의 들기는 짝이 정해져 있다: 다른 들기의 짝이 되지 않는다 (포장하던 한 명이 다른 침대를 들러 가 남은 한 명이 멈추던 문제)
            var other = mate == null ? OpenLift(s, w) : null;
            if (other != null) return JoinLift(s, ctx, w, other);
            if (LiftFor(s, itemId) != null) return false;
            var t = new HaulTask { Kind = HaulKind.Lift, StationIndex = station, ItemId = itemId, SourceSpot = sourceSpot, LiftStep = step, TruckId = truckId, Phase = HaulPhase.LiftGo };
            var anchor = LiftAnchor(ctx, t);
            var top = LiftTile(anchor, true);
            var bot = LiftTile(anchor, false);
            var here = w.Tile;
            EnsurePlanDist(ctx.Map);
            Logistics.DistanceMap(ctx.Map, here, _planDist); // 걸어서 가까운 쪽 (작업대·물건을 돌아가지 않게)
            int mw = ctx.Map.Width;
            bool mineTop = !ctx.Map.InBounds(bot.X, bot.Y) || (ctx.Map.InBounds(top.X, top.Y) && _planDist[top.Y * mw + top.X] <= _planDist[bot.Y * mw + bot.X]);
            if (mate != null && ctx.Map.InBounds(bot.X, bot.Y) && ctx.Map.InBounds(top.X, top.Y))
            {
                // 둘의 걸음 합이 짧게 위·아래를 나눈다
                long wt = _planDist[top.Y * mw + top.X], wb = _planDist[bot.Y * mw + bot.X];
                Logistics.DistanceMap(ctx.Map, mate.Tile, _planDist);
                long mt = _planDist[top.Y * mw + top.X], mb = _planDist[bot.Y * mw + bot.X];
                mineTop = wt + mb <= wb + mt;
            }
            if (mate == null && !ctx.Map.IsWalkable(mineTop ? top : bot) && !here.Equals(mineTop ? top : bot)) mineTop = !mineTop;
            t.Leader = mineTop;
            t.ParkPos = mineTop ? top : bot;
            t.HasPark = true; // 들기 칸에는 대차를 세우지 않는다
            t.Id = s.NextTaskId++;
            EndHelp(w);
            w.Task = t;
            w.TargetStation = null;
            w.CommitItem = -1;
            if (!PathTo(ctx, w, t.ParkPos) && !TryStartClear(s, ctx, w, t.ParkPos)) { Logistics.Release(s, w); w.HasTargetSpot = false; return false; }
            if (mate != null)
            {
                if (JoinLift(s, ctx, mate, t)) return true;
                CancelTask(s, w);
                return false;
            }
            if (sourceSpot == null)
            {
                // 작업대 반대편에서 같이 일하던 직원이 바로 짝이 된다
                var stId = ctx.Factory.Stations[station].Id;
                for (int i = 0; i < s.Workers.Count; i++)
                {
                    var o = s.Workers[i];
                    if (o != w && o.Task == null && !o.Fired && o.MateId < 0 && o.IsWorkingAt(stId) && AtSpot(o)) { JoinLift(s, ctx, o, t); break; }
                }
            }
            return true;
        }

        /// <summary>짝을 기다리는 들기 job의 짝이 되어 반대편 들기 칸으로 간다.</summary>
        bool JoinLift(GameState s, StepContext ctx, Worker w, HaulTask job)
        {
            var first = OwnerOf(s, job);
            if (first == null) return false;
            var t = new HaulTask
            {
                Kind = HaulKind.Lift, StationIndex = job.StationIndex, ItemId = job.ItemId, SourceSpot = job.SourceSpot, LiftStep = job.LiftStep, TruckId = job.TruckId,
                Leader = !job.Leader, ParkPos = new GridPos(job.ParkPos.X, job.ParkPos.Y + (job.Leader ? 2 : -2)), HasPark = true,
                PartnerId = first.Id, Phase = HaulPhase.LiftGo,
            };
            t.Id = s.NextTaskId++;
            EndHelp(w);
            w.Task = t;
            w.TargetStation = null;
            w.CommitItem = -1;
            if (!PathTo(ctx, w, t.ParkPos) && !TryStartClear(s, ctx, w, t.ParkPos)) { Logistics.Release(s, w); w.HasTargetSpot = false; return false; }
            job.PartnerId = w.Id;
            job.CallId = -1;
            return true;
        }

        /// <summary>
        /// 바로 짝이 될 들기가 있으면 짝이 된다: 나를 부른 들기, 내가 일하던 작업대의 들기, 손이 빈 직원(작업대에 물건 없음), 또는 anyFree면 아무 들기.
        /// </summary>
        bool TryJoinLift(GameState s, StepContext ctx, Worker w, bool anyFree)
        {
            if (w.Task != null || w.Fired) return false;
            var job = OpenLift(s, w);
            if (job == null) return false;
            bool sameTable = job.SourceSpot == null && w.TargetStation == ctx.Factory.Stations[job.StationIndex].Id;
            // 작업대 앞에서 물건 없이 기다리는 직원도 손이 빈 것으로 본다 (포장대 앞에서 올릴 물건을 기다리던 직원 등)
            int at = w.TargetStation == null ? -1 : WorkerOps.StationIndex(ctx.Factory, w.TargetStation);
            bool handsFree = at < 0 || s.Stations[at].Current < 0;
            if (job.CallId == w.Id || sameTable || anyFree || handsFree) return JoinLift(s, ctx, w, job);
            return false;
        }

        /// <summary>짝으로 부를 직원 (공정 순서, 담당 없음은 마지막. 손이 빈 직원 먼저). 없으면 -1.</summary>
        int PickLiftCaller(GameState s, StepContext ctx, Worker first)
        {
            var order = ProcessOrder(ctx);
            int best = -1, bestRank = int.MaxValue;
            for (int i = 0; i < s.Workers.Count; i++)
            {
                var o = s.Workers[i];
                if (o == first || o.Fired || o.MateId >= 0 || (o.Task != null && o.Task.Kind == HaulKind.Lift)) continue;
                int st = WorkerOps.StationIndex(ctx.Factory, o.Assignment);
                int pos = order.Length;
                for (int k = 0; k < order.Length; k++) if (order[k] == st) pos = k;
                int rank = (o.Task == null ? 0 : 1000) + pos * 10;
                if (rank < bestRank) { bestRank = rank; best = o.Id; }
            }
            return best;
        }

        /// <summary>들 물건이 아직 그 자리에 있는지.</summary>
        static bool LiftSourceValid(GameState s, HaulTask t)
        {
            if (t.LiftStep == HandlingStep.LoadTruck)
            {
                if (FindTruck(s, t.TruckId) == null) return false;
                var list = LoadList(s, t.SourceSpot);
                return list != null && list.Contains(t.ItemId);
            }
            if (t.SourceSpot != null) { var slot = s.Drop(t.SourceSpot); return slot != null && slot.Items.Contains(t.ItemId); }
            var st = s.Stations[t.StationIndex];
            return st.Current == t.ItemId && st.Progress >= 1;
        }

        /// <summary>
        /// 내려놓을 곳이 준비됐는지 확인하고 물건 칸 목표를 정한다 (조립 완료품: 받을 수 있는 내려놓는 자리, 포장대: 비어 있음,
        /// 포장 완료품: 받을 수 있는 완료 대차). 아니면 false (들지 않고 기다린다).
        /// </summary>
        bool LiftTarget(GameState s, StepContext ctx, HaulTask t, out GridPos goal)
        {
            goal = default;
            var item = s.Item(t.ItemId);
            switch (t.LiftStep)
            {
                case HandlingStep.DropAssembled:
                {
                    var sp = Logistics.FreeDropFor(s, ctx, t.StationIndex, item.ProductId);
                    if (sp == null) return false;
                    t.StackSpot = sp.Id;
                    goal = sp.Pos;
                    return true;
                }
                case HandlingStep.LoadPack:
                {
                    int to = Logistics.CarryTarget(ctx, t.StationIndex);
                    if (to < 0 || s.Stations[to].Current >= 0 || !PackedPlace(s, ctx, to, item)) return false;
                    for (int i = 0; i < s.Workers.Count; i++)
                    {
                        var o = s.Workers[i].Task;
                        if (o != null && o != t && o.Kind == HaulKind.Lift && o.LiftStep == HandlingStep.LoadPack && o.Phase == HaulPhase.LiftCarry) return false;
                    }
                    t.StackSpot = ctx.Factory.Stations[to].Id;
                    goal = TableAnchor(ctx.Factory.Stations[to]);
                    return true;
                }
                case HandlingStep.LoadTruck:
                    goal = DockSpot(ctx);
                    return FindTruck(s, t.TruckId) != null;
                default:
                {
                    var o = ctx.Spots.StationOut[t.StationIndex];
                    var c = ProductionOps.OutputCart(s, ctx.Spots, t.StationIndex, item);
                    // 완료 자리에 대차가 있으면 그 대차에 모은다. 대차가 없을 때만 가까운 출고 칸에 바로
                    var direct = o != null && s.CartAt(o.Id) != null ? null : DirectOutbound(s, ctx, t.StationIndex, item, t);
                    if (direct != null)
                    {
                        t.StackSpot = direct.Id;
                        goal = direct.Pos;
                        return true;
                    }
                    if (o == null || c == null || c.SpotId != o.Id || !CartTakes(s, ctx, c, item)) return false;
                    t.StackSpot = o.Id;
                    goal = o.Pos;
                    return true;
                }
            }
        }

        /// <summary>포장 완료품을 둘이 바로 놓을 출고 칸 (완료 자리에 대차가 없을 때): directCarryMaxTiles 안의 놓을 수 있는 칸 중 가장 가까운 곳. 없으면 null.</summary>
        Spot DirectOutbound(GameState s, StepContext ctx, int pack, Item item, HaulTask t)
        {
            var at = TableAnchor(ctx.Factory.Stations[pack]);
            Spot best = null;
            int bestD = int.MaxValue;
            foreach (var sp in ctx.Spots.Outbound)
            {
                int d = Far(at, sp.Pos);
                if (d > ctx.Data.Balance.Logistics.DirectCarryMaxTiles || d >= bestD || !StackOk(s, ctx, sp, item.ProductId, t) || !FormationPath(s, ctx, at, sp.Pos, _liftPath)) continue;
                best = sp;
                bestD = d;
            }
            return best;
        }

        /// <summary>대차가 아이템을 받을 수 있는지 (상태를 바꾸지 않는다).</summary>
        static bool CartTakes(GameState s, StepContext ctx, Cart c, Item it)
        {
            if (c.Closed || (c.Items.Count > 0 && c.ProductId != it.ProductId)) return false;
            return c.Items.Count < ctx.Data.Product(it.ProductId).CartCapFor(ProductionOps.Stage(ctx.Data, it));
        }

        void RunLift(GameState s, StepContext ctx, Worker w, HaulTask t)
        {
            switch (t.Phase)
            {
                case HaulPhase.LiftGo:
                {
                    if (!LiftSourceValid(s, t)) { CancelLift(s, w); return; }
                    if (!Arrived(w)) return;
                    Face(w, LiftAnchor(ctx, t));
                    t.Phase = HaulPhase.LiftWait;
                    w.State = WorkerState.Handling;
                    return;
                }
                case HaulPhase.LiftWait:
                {
                    if (!LiftSourceValid(s, t)) { CancelLift(s, w); return; }
                    var partner = t.PartnerId >= 0 ? s.Worker(t.PartnerId) : null;
                    if (partner == null || partner.Task == null || partner.Task.Kind != HaulKind.Lift || partner.Task.ItemId != t.ItemId)
                    {
                        if (t.TruckId < 0 && t.PartnerId >= 0) { CancelLift(s, w); return; } // 짝이 떠났다: 팀을 다시 만든다
                        t.PartnerId = -1;
                        t.WaitSeconds += ctx.Dt;
                        // 짝이 될 직원이 아예 없어졌으면 (해고 등) 혼자 든다
                        if (!NeedsPair(s, ctx, s.Item(t.ItemId).ProductId, t.LiftStep)) { CancelLift(s, w); return; }
                        // 짝 없는 들기가 둘이면 나중에 시작한 쪽이 먼저 시작한 쪽의 짝이 된다
                        var other = OpenLift(s, w);
                        if (other != null && other.Id < t.Id)
                        {
                            Logistics.Release(s, w);
                            if (!JoinLift(s, ctx, w, other)) StopAtNearestTile(w);
                            return;
                        }
                        if (t.CallId >= 0)
                        {
                            var called = s.Worker(t.CallId);
                            if (called == null || called.Fired || (called.Task != null && called.Task.Kind == HaulKind.Lift)) t.CallId = -1;
                        }
                        if (t.CallId < 0 && t.WaitSeconds >= ctx.Data.Balance.Logistics.PairWaitTimeout - 1e-9) t.CallId = PickLiftCaller(s, ctx, w);
                        if (t.SourceSpot == null) s.Stations[t.StationIndex].PairWait = t.WaitSeconds;
                        return;
                    }
                    if (!t.Leader) return; // 위쪽 사람이 들기를 시작한다
                    if (!Arrived(w) || partner.Task.Phase != HaulPhase.LiftWait || !Arrived(partner)) return;
                    var anchor = LiftAnchor(ctx, t);
                    if (!LiftTarget(s, ctx, t, out var goal) || !FormationPath(s, ctx, anchor, goal, _liftPath))
                    {
                        // 내려놓을 곳이나 길이 막혔다: 팀이면 잠깐 기다려 보고 놓았다가 다시 판단한다 (막힌 것을 치울 수 있게)
                        t.WaitSeconds += ctx.Dt;
                        if (w.MateId >= 0 && t.WaitSeconds > ctx.Data.Workers.DecisionInterval) CancelLift(s, w);
                        return;
                    }
                    // 든다
                    var item = s.Item(t.ItemId);
                    if (t.LiftStep == HandlingStep.LoadTruck) TakeForTruck(s, t);
                    else if (t.SourceSpot != null) Logistics.TakeFromDrop(s, t.SourceSpot, t.ItemId);
                    else
                    {
                        var st = s.Stations[t.StationIndex];
                        st.Current = -1;
                        st.Progress = 0;
                        st.Blocked = null;
                        st.PairWait = 0;
                        ctx.Events.Emit(new ItemProcessed(st.Id, item.Id));
                    }
                    item.State = ItemState.Carried;
                    item.Location = "worker." + w.Id;
                    ProductionOps.NoteProgress(s);
                    partner.Task.StackSpot = t.StackSpot;
                    partner.Task.Phase = HaulPhase.PairFollow;
                    partner.ClearPath();
                    partner.HasTargetSpot = false;
                    t.Phase = HaulPhase.LiftCarry;
                    w.ClearPath();
                    w.Path.AddRange(_liftPath);
                    w.TargetSpot = _liftPath.Count > 0 ? _liftPath[_liftPath.Count - 1] : w.Tile;
                    w.HasTargetSpot = true;
                    UpdateArrivedState(w);
                    SyncFollower(s, partner);
                    UpdateArrivedState(partner);
                    return;
                }
                case HaulPhase.LiftCarry:
                {
                    if (w.Path.Count > 0) return;
                    var partner = s.Worker(t.PartnerId);
                    var item = s.Item(t.ItemId);
                    var goal = new GridPos(w.Tile.X, w.Tile.Y + 1);
                    Face(w, goal);
                    w.State = WorkerState.Handling;
                    if (!PutDown(s, ctx, t, item))
                    {
                        // 내려놓을 곳이 막혔으면 든 채 기다린다. 다른 놓을 곳이 생겼으면 그리로 간다
                        var old = t.StackSpot;
                        if (t.LiftStep == HandlingStep.DropPacked && LiftTarget(s, ctx, t, out var other) && t.StackSpot != old && FormationPath(s, ctx, goal, other, _liftPath))
                        {
                            w.ClearPath();
                            w.Path.AddRange(_liftPath);
                            w.TargetSpot = _liftPath[_liftPath.Count - 1];
                            UpdateArrivedState(w);
                        }
                        else t.StackSpot = old;
                        return;
                    }
                    Logistics.RefreshObjectBlocks(s, ctx); // 방금 내려놓은 물건 칸으로 다음 길을 잡지 않게
                    ProductionOps.NoteProgress(s);
                    ctx.Events.Emit(new ItemPlaced(item.Id, item.Location ?? "truck"));
                    bool toTable = t.LiftStep == HandlingStep.LoadPack;
                    int truck = t.TruckId;
                    int table = toTable ? Logistics.CarryTarget(ctx, t.StationIndex) : -1;
                    FinishLiftWorker(s, ctx, w, table, item.Id);
                    if (partner != null && partner.Task != null && partner.Task.Kind == HaulKind.Lift && partner.Task.ItemId == item.Id)
                        FinishLiftWorker(s, ctx, partner, table, item.Id);
                    // 상차: 더 실을 것이 있으면 그 둘이 이어서 싣는다
                    if (truck >= 0 && !w.Fired && partner != null && partner.Task == null && !partner.Fired && StartPairLoad(s, ctx, w)) JoinLift(s, ctx, partner, w.Task);
                    return;
                }
            }
        }

        /// <summary>든 물건을 목표에 내려놓는다. 못 놓으면 false.</summary>
        static bool PutDown(GameState s, StepContext ctx, HaulTask t, Item item)
        {
            switch (t.LiftStep)
            {
                case HandlingStep.DropAssembled:
                {
                    if (OtherWorkerOn(s, null, ctx.Spots.Get(t.StackSpot).Pos)) return false; // 지나가는 사람이 비킬 때까지
                    var slot = s.Drop(t.StackSpot);
                    int cap = ctx.Data.Product(item.ProductId).AssembledStackCap;
                    if (slot == null || slot.Items.Count >= Math.Max(1, cap) || (!slot.IsEmpty && s.Item(slot.Items[0]).ProductId != item.ProductId)) return false;
                    slot.Items.Add(item.Id);
                    item.State = ItemState.OnDropSpot;
                    item.Location = t.StackSpot;
                    return true;
                }
                case HandlingStep.LoadPack:
                {
                    var st = s.Station(t.StackSpot);
                    if (st == null || st.Current >= 0) return false;
                    st.Current = item.Id;
                    st.Progress = 0;
                    item.State = ItemState.InProcess;
                    item.Location = st.Id;
                    return true;
                }
                case HandlingStep.LoadTruck:
                {
                    var truck = FindTruck(s, t.TruckId);
                    var order = truck == null ? null : s.Order(truck.OrderId);
                    item.State = ItemState.Loaded;
                    item.Location = null;
                    if (order != null) order.Delivered++;
                    return true;
                }
                default:
                {
                    var sp = ctx.Spots.Get(t.StackSpot);
                    if (sp.Kind == SpotKind.Outbound)
                    {
                        if (OtherWorkerOn(s, null, sp.Pos) || !StackOk(s, ctx, sp, item.ProductId, t)) return false;
                        Logistics.PutOnFloor(s, sp, item);
                        return true;
                    }
                    var c = s.CartAt(t.StackSpot);
                    if (c == null || !CartTakes(s, ctx, c, item)) return false;
                    ProductionOps.LoadOnto(s, ctx.Data, c, item);
                    return true;
                }
            }
        }

        /// <summary>들기를 마친 직원: 포장대에 올렸으면 그 자리(포장 작업자 자리)에서 바로 포장한다, 아니면 다시 판단.</summary>
        void FinishLiftWorker(GameState s, StepContext ctx, Worker w, int table, int itemId)
        {
            Logistics.Release(s, w);
            w.ClearPath();
            if (table >= 0)
            {
                var def = ctx.Factory.Stations[table];
                w.TargetStation = def.Id;
                w.TargetSpot = w.Tile;
                w.HasTargetSpot = true;
                w.State = WorkerState.Working;
                w.CommitItem = itemId;
                if (w.Assignment != def.Id) BeginHelp(w, table, -1, itemId);
                Face(w, TableAnchor(def));
                return;
            }
            w.HasTargetSpot = false;
            w.TargetStation = null;
            w.State = WorkerState.Idle;
            w.DecisionTimer = 0;
        }

        /// <summary>들기 전 일을 놓는다 (물건이 없어짐). 짝도 놓는다.</summary>
        void CancelLift(GameState s, Worker w)
        {
            var t = w.Task;
            var p = t.PartnerId >= 0 ? s.Worker(t.PartnerId) : null;
            CancelTask(s, w);
            if (p != null && p.Task != null && p.Task.Kind == HaulKind.Lift && p.Task.ItemId == t.ItemId && p.Task.Phase != HaulPhase.LiftCarry) CancelTask(s, p);
        }

        /// <summary>앞사람의 다음 칸과 짝의 다음 칸이 둘 다 걸을 수 있는지.</summary>
        static bool LiftStepClear(StepContext ctx, Worker w)
        {
            var n = w.Path[0];
            if (n.Equals(w.Tile)) return true;
            return ctx.Map.IsWalkable(n) && ctx.Map.IsWalkable(new GridPos(n.X, n.Y + 2));
        }

        /// <summary>
        /// 둘이 든 모양(물건 칸 + 위·아래 칸) 그대로 from → goal로 가는 경로 (앞사람 = 위 칸 기준). 위·아래 칸은 걸을 수 있어야 하고,
        /// 물건 칸은 출발·도착 칸이거나 걸을 수 있는 칸이거나 내려놓는 자리·포장 완료 대차 자리·출고 칸(들고 넘어간다)이어야 한다. 없으면 false.
        /// </summary>
        bool FormationPath(GameState s, StepContext ctx, GridPos from, GridPos goal, List<GridPos> leaderPath)
        {
            leaderPath.Clear();
            var map = ctx.Map;
            int w = map.Width, n = map.Width * map.Height;
            if (_liftParent.Length < n) _liftParent = new int[n];
            for (int i = 0; i < n; i++) _liftParent[i] = -2;
            bool Ok(int x, int y)
            {
                var m = new GridPos(x, y);
                if (!map.InBounds(x, y)) return false;
                var top = new GridPos(x, y - 1);
                var bot = new GridPos(x, y + 1);
                bool startCol = m.Equals(from);
                if (!startCol && (!map.IsWalkable(top) || !map.IsWalkable(bot))) return false;
                if (m.Equals(from) || m.Equals(goal) || map.IsWalkable(m)) return true;
                var sp = ctx.Spots.At(m);
                return sp != null && (sp.Kind == SpotKind.Drop || sp.Kind == SpotKind.Outbound || (sp.Kind == SpotKind.StationOut && Logistics.IsCarryFed(ctx, sp.StationIndex)));
            }
            int s0 = from.Y * w + from.X, g = goal.Y * w + goal.X;
            if (!map.InBounds(goal.X, goal.Y)) return false;
            _liftQueue.Clear();
            _liftParent[s0] = -1;
            _liftQueue.Enqueue(s0);
            while (_liftQueue.Count > 0)
            {
                int cur = _liftQueue.Dequeue();
                if (cur == g) break;
                int cx = cur % w, cy = cur / w;
                for (int d = 0; d < 4; d++)
                {
                    int nx = cx + (d == 0 ? 1 : d == 1 ? -1 : 0), ny = cy + (d == 2 ? 1 : d == 3 ? -1 : 0);
                    if (!map.InBounds(nx, ny)) continue;
                    int ni = ny * w + nx;
                    if (_liftParent[ni] != -2 || !Ok(nx, ny)) continue;
                    _liftParent[ni] = cur;
                    _liftQueue.Enqueue(ni);
                }
            }
            if (_liftParent[g] == -2) return false;
            for (int i = g; i != s0; i = _liftParent[i]) leaderPath.Add(new GridPos(i % w, i / w - 1));
            leaderPath.Reverse();
            return true;
        }
    }
}
