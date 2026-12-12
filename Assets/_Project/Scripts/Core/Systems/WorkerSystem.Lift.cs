using System;
using System.Collections.Generic;
using SofaSoGood.Core.Data;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Sim;

namespace SofaSoGood.Core.Systems
{
    /// <summary>
    /// 2인 들기 (M1 침대 공장, SPEC 7.3). 품목 handling이 2인 단계(조립 완료품 내려놓기·포장대에 올리기·포장 완료품 내려놓기)는
    /// 되도록 둘이 하고, 손이 빈 짝이 없으면 혼자 느리게 든다 (BeginSoloLift). 둘이 들 때는 물건 둘레의 두 칸에 서서 함께 들고 옮겨 내려놓는다 (대열은 WorkerSystem.Formation).
    /// </summary>
    public sealed partial class WorkerSystem
    {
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
            if (!ctx.Map.IsWalkable(mineTop ? top : bot) && !here.Equals(mineTop ? top : bot)) mineTop = !mineTop;
            t.Leader = mineTop;
            t.ParkPos = mineTop ? top : bot;
            t.HasPark = true; // 들기 칸에는 대차를 세우지 않는다
            t.Id = s.NextTaskId++;
            EndHelp(w);
            w.Task = t;
            w.TargetStation = null;
            w.CommitItem = -1;
            if (mate != null && JoinLift(s, ctx, mate, t)) return true; // 짝과 설 칸을 함께 정한다
            if (!PathTo(ctx, w, t.ParkPos) && !TryStartClear(s, ctx, w, t.ParkPos)) { Logistics.Release(s, w); w.HasTargetSpot = false; return false; }
            return true; // 짝이 올 수 없으면 혼자 든다
        }

        /// <summary>짝을 기다리는 들기 job의 짝이 되어 반대편 들기 칸으로 간다.</summary>
        bool JoinLift(GameState s, StepContext ctx, Worker w, HaulTask job)
        {
            var first = OwnerOf(s, job);
            if (first == null) return false;
            bool fixedSpot = job.Phase != HaulPhase.LiftGo;
            if (!ChooseForm(s, ctx, first, w, job, fixedSpot, out var mine, out var other)) return false;
            bool lead = mine.Y < other.Y || (mine.Y == other.Y && mine.X < other.X); // 위쪽(같으면 왼쪽) 사람이 앞사람
            var t = new HaulTask
            {
                Kind = HaulKind.Lift, StationIndex = job.StationIndex, ItemId = job.ItemId, SourceSpot = job.SourceSpot, LiftStep = job.LiftStep, TruckId = job.TruckId,
                Leader = !lead, ParkPos = other, HasPark = true, PartnerId = first.Id, Phase = HaulPhase.LiftGo,
            };
            t.Id = s.NextTaskId++;
            EndHelp(w);
            w.Task = t;
            w.TargetStation = null;
            w.CommitItem = -1;
            if (!PathTo(ctx, w, t.ParkPos) && !TryStartClear(s, ctx, w, t.ParkPos)) { Logistics.Release(s, w); w.HasTargetSpot = false; return false; }
            job.Leader = lead;
            job.PartnerId = w.Id;
            if (!fixedSpot && (!job.ParkPos.Equals(mine) || !first.HasTargetSpot || !first.TargetSpot.Equals(mine)))
            {
                job.ParkPos = mine;
                if (!PathTo(ctx, first, mine)) TryStartClear(s, ctx, first, mine);
            }
            return true;
        }

        /// <summary>일 없는 직원: 아직 들기 전인 혼자 들기가 가까이 있으면 짝이 된다 (첫 사람이 닿을 때쯤 닿을 수 있을 때만).</summary>
        bool TryJoinLift(GameState s, StepContext ctx, Worker w)
        {
            if (w.Task != null || w.Fired) return false;
            var job = OpenLift(s, w);
            var first = job == null ? null : OwnerOf(s, job);
            if (first != null && LiftStation(ctx, job) is int at && at >= 0 && (TeamHolds(s, ctx, at, w) || Reserved(s, ctx, at, w))) return false; // 그 공정 팀의 일이다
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
                    // 완료 자리에 대차가 있으면 그 대차에 모은다. 대차가 없거나 다른 일이 가져가려고 예약했을 때만 완성품 구역에 바로
                    var here = o != null ? s.CartAt(o.Id) : null;
                    bool usable = here != null && (here.ReservedBy < 0 || here.ReservedBy == t.Id);
                    var direct = usable ? null : DirectOutbound(s, ctx, t.StationIndex, item, t);
                    if (direct != null)
                    {
                        t.StackSpot = direct.Id;
                        goal = direct.Pos;
                        return true;
                    }
                    if (o == null || c == null || c.SpotId != o.Id || !usable || !CartTakes(s, ctx, c, item)) return false;
                    t.StackSpot = o.Id;
                    goal = o.Pos;
                    return true;
                }
            }
        }

        /// <summary>
        /// 포장 완료품을 둘이 바로 놓을 완성품 구역 칸 (완료 자리에 대차가 없을 때). M2R2: 같은 모델 더미 → 출구에 가까운 앞칸 순(StackSpotFor)으로 고른 칸이
        /// directCarryMaxTiles 안이고 들고 갈 길이 있을 때만. 아니면 null (완료 대차로 모은다).
        /// </summary>
        Spot DirectOutbound(GameState s, StepContext ctx, int pack, Item item, HaulTask t)
        {
            var at = TableAnchor(ctx.Factory.Stations[pack]);
            var sp = t != null && t.StackSpot != null && ctx.Spots.Get(t.StackSpot)?.Kind == SpotKind.Outbound && StackOk(s, ctx, ctx.Spots.Get(t.StackSpot), item.ProductId, t)
                ? ctx.Spots.Get(t.StackSpot) : Logistics.StackSpotFor(s, ctx, item.ProductId);
            if (sp == null || !StackOk(s, ctx, sp, item.ProductId, t)) return null;
            // 멀면 완료 대차로 모은다. 다만 완료 자리로 오는 대차가 없으면(대차가 모자람) 멀어도 들고 간다
            if (Far(at, sp.Pos) > ctx.Data.Balance.Logistics.DirectCarryMaxTiles && CartComing(s, ctx, pack)) return null;
            return CanCarry(s, ctx, at, sp.Pos) ? sp : null;
        }

        /// <summary>포장 완료 자리에 대차가 있거나 돌아오는 중인지 (그러면 그 대차에 모은다).</summary>
        static bool CartComing(GameState s, StepContext ctx, int pack)
        {
            var o = ctx.Spots.StationOut[pack];
            if (o == null) return false;
            if (s.CartAt(o.Id) != null) return true;
            for (int i = 0; i < s.Workers.Count; i++)
            {
                var t = s.Workers[i].Task;
                if (t != null && t.Attached >= 0 && (t.TargetSpot == o.Id || t.ReturnSpot == o.Id || (t.Kind == HaulKind.MoveToOutbound && t.SourceSpot == o.Id))) return true;
            }
            return false;
        }

        /// <summary>대차가 아이템을 받을 수 있는지 (상태를 바꾸지 않는다).</summary>
        static bool CartTakes(GameState s, StepContext ctx, Cart c, Item it, bool closedToo = false)
        {
            if ((c.Closed && !closedToo) || (c.Items.Count > 0 && !ProductionOps.Goes(s, ctx.Data, c, it))) return false;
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
                    t.Pose.Item = LiftAnchor(ctx, t); // 곧 들 물건 칸: 다른 팀이 그 위로 지나가지 않는다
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
                    var pose = new LiftPose { Lead = w.Tile, Item = anchor, Mate = partner.Tile };
                    if (!LiftTarget(s, ctx, t, out var goal) || !FormationRoute(s, ctx, w, partner, t, pose, goal))
                    {
                        // 내려놓을 곳이나 둘이 지나갈 길이 막혔다: 잠깐 기다려 보고, 그래도 안 되면 혼자 든다
                        t.WaitSeconds += ctx.Dt;
                        if (t.WaitSeconds <= ctx.Data.Workers.DecisionInterval) return;
                        t.WaitSeconds = 0;
                        t.PartnerId = -1;
                        CancelTask(s, partner);
                        // 바로 혼자 든다: 짝 자리를 비워 두면 일 없는 직원이 다시 짝이 되어 같은 자리를 끝없이 오간다 (M2R2, 앞 칸 더미 옆이 막힌 경우)
                        BeginSoloLift(s, ctx, w, t);
                        return;
                    }
                    if (OccupantOf(s, w, anchor) != null) return; // 다른 팀이 그 위를 지나가는 중
                    TakeLifted(s, ctx, w, t);
                    partner.Task.StackSpot = t.StackSpot;
                    partner.Task.Phase = HaulPhase.PairFollow;
                    partner.ClearPath();
                    partner.HasTargetSpot = false;
                    t.Phase = HaulPhase.LiftCarry;
                    SetLiftRoute(w, t, pose);
                    SyncFollower(s, partner);
                    UpdateArrivedState(partner);
                    return;
                }
                case HaulPhase.LiftCarry:
                {
                    if (t.Solo ? !Arrived(w) : w.Path.Count > 0) return;
                    if (t.Retreating) { ResumeLift(s, ctx, w, t); return; }
                    var partner = t.Solo ? null : s.Worker(t.PartnerId);
                    var item = s.Item(t.ItemId);
                    var goal = t.Solo ? SoloGoal(ctx, t) : t.Pose.Item;
                    Face(w, goal);
                    if (partner != null) Face(partner, goal);
                    w.State = WorkerState.Handling;
                    if (!PutDown(s, ctx, t, item))
                    {
                        // 내려놓을 곳이 막혔으면 든 채 기다린다. 다른 놓을 곳이 생겼으면 그리로 간다
                        var old = t.StackSpot;
                        if (t.LiftStep == HandlingStep.DropPacked && LiftTarget(s, ctx, t, out var other) && t.StackSpot != old && (t.Solo || FormationRoute(s, ctx, w, partner, t, t.Pose, other)))
                        {
                            if (t.Solo) { PathTo(ctx, w, Logistics.Approach(s, ctx, w.Tile, other)); return; }
                            SetLiftRoute(w, t, t.Pose);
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
                    if (c == null || !CartTakes(s, ctx, c, item, true)) return false; // 들고 오는 사이 닫혔어도 자리가 있으면 놓는다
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
            if (table >= 0 && IsOperatorSpot(ctx.Factory.Stations[table], w.Tile))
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
    }
}
