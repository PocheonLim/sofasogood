using System;
using System.Collections.Generic;
using SofaSoGood.Core.Data;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Sim;

namespace SofaSoGood.Core.Systems
{
    /// <summary>
    /// 2인 들기 (M1 침대 공장, SPEC 7.3). 품목 handling이 2인 단계(조립 완료품 내려놓기·포장대에 올리기·포장 완료품 내려놓기)는
    /// 되도록 둘이 하고, 손이 빈 짝이 없으면 혼자 느리게 든다 (BeginSoloLift). 둘이 들 때는 물건을 사이에 두고 마주 본 두 칸(키패드 8과 2, 물건의 위·아래 칸)에 서서 함께 들고, 그 모양 그대로 옮겨 내려놓는다.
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
                JoinLift(s, ctx, mate, t); // 짝이 올 수 없으면 혼자 든다
                return true;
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
            return true;
        }

        /// <summary>일 없는 직원: 아직 들기 전인 혼자 들기가 가까이 있으면 짝이 된다 (첫 사람이 닿을 때쯤 닿을 수 있을 때만).</summary>
        bool TryJoinLift(GameState s, StepContext ctx, Worker w)
        {
            if (w.Task != null || w.Fired) return false;
            var job = OpenLift(s, w);
            var first = job == null ? null : OwnerOf(s, job);
            if (first == null || Far(w.Tile, job.ParkPos) > first.Path.Count + 3) return false;
            return JoinLift(s, ctx, w, job);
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
                        // 짝이 없으면 혼자 든다
                        t.PartnerId = -1;
                        BeginSoloLift(s, ctx, w, t);
                        return;
                    }
                    if (!t.Leader) return; // 위쪽 사람이 들기를 시작한다
                    if (!Arrived(w) || partner.Task.Phase != HaulPhase.LiftWait || !Arrived(partner)) return;
                    var anchor = LiftAnchor(ctx, t);
                    if (!LiftTarget(s, ctx, t, out var goal) || !FormationPath(s, ctx, anchor, goal, _liftPath))
                    {
                        // 내려놓을 곳이나 둘이 지나갈 길이 막혔다: 잠깐 기다려 보고, 그래도 안 되면 혼자 든다
                        t.WaitSeconds += ctx.Dt;
                        if (t.WaitSeconds <= ctx.Data.Workers.DecisionInterval) return;
                        t.WaitSeconds = 0;
                        t.PartnerId = -1;
                        CancelTask(s, partner);
                        return;
                    }
                    TakeLifted(s, ctx, w, t);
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
                    if (t.Solo ? !Arrived(w) : w.Path.Count > 0) return;
                    var partner = t.Solo ? null : s.Worker(t.PartnerId);
                    var item = s.Item(t.ItemId);
                    var goal = t.Solo ? SoloGoal(ctx, t) : new GridPos(w.Tile.X, w.Tile.Y + 1);
                    Face(w, goal);
                    w.State = WorkerState.Handling;
                    if (!PutDown(s, ctx, t, item))
                    {
                        // 내려놓을 곳이 막혔으면 든 채 기다린다. 다른 놓을 곳이 생겼으면 그리로 간다
                        var old = t.StackSpot;
                        if (t.LiftStep == HandlingStep.DropPacked && LiftTarget(s, ctx, t, out var other) && t.StackSpot != old && (t.Solo || FormationPath(s, ctx, goal, other, _liftPath)))
                        {
                            if (t.Solo) { PathTo(ctx, w, Logistics.Approach(s, ctx, w.Tile, other)); return; }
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
                    {
                        FinishLiftWorker(s, ctx, partner, table, item.Id);
                        if (toTable) SplitAfterLoad(s, ctx, w, partner, table);
                    }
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
                    if (OtherWorkerOn(s, OwnerOf(s, t), ctx.Spots.Get(t.StackSpot).Pos)) return false; // 지나가는 사람이 비킬 때까지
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
                        if (OtherWorkerOn(s, OwnerOf(s, t), sp.Pos) || !StackOk(s, ctx, sp, item.ProductId, t)) return false;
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
