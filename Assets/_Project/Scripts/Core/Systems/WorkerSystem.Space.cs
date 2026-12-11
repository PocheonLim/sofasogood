using System;
using System.Collections.Generic;
using SofaSoGood.Core.Data;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Sim;

namespace SofaSoGood.Core.Systems
{
    /// <summary>
    /// 한 칸에 하나만 (SPEC 7.3 "통과 금지"): 직원·끄는 대차·둘이 든 물건은 칸을 차지하고, 다음 칸이 비어 있을 때만 들어간다.
    /// 막히면 쉬는 사람은 비켜 주고, 마주치면 급이 낮은 쪽(빈손 → 물건 든 사람 → 대차 → 2인 들기)이 비켜섰다가 상대가 지나간 뒤 돌아온다.
    /// </summary>
    public sealed partial class WorkerSystem
    {
        readonly List<GridPos> _marks = new List<GridPos>();
        GameState _state;

        /// <summary>서 있는 사람을 피해 더 걸을 수 있는 칸 수.</summary>
        const int DetourMaxExtra = 6;

        /// <summary>둘이 들고 가는 중인 앞사람인지.</summary>
        static bool LeadsPair(Worker o) => o.Task != null && o.Clear == null && o.Task.Kind == HaulKind.Lift && o.Task.Phase == HaulPhase.LiftCarry && !o.Task.Solo;

        static bool FollowsPair(Worker o) => o.Task != null && o.Clear == null && o.Task.Phase == HaulPhase.PairFollow;

        /// <summary>직원 o가 p 칸을 차지하는지: 선 칸(걷는 중이면 떠나는 칸과 들어가는 칸 모두), 끄는 대차의 칸, 둘이 든 물건과 짝의 칸.</summary>
        public static bool Occupies(Worker o, GridPos p)
        {
            if (Logistics.TowOccupies(o, p)) return true;
            if (LeadsPair(o) && o.Task.HasPose)
            {
                var t = o.Task;
                if (InPose(t.Pose, p) || (PoseProgress(o) > 1e-9 && t.Poses.Count > 0 && InPose(t.Poses[0], p))) return true;
            }
            if (p.X < Math.Floor(o.X + 1e-9) || p.X > Math.Ceiling(o.X - 1e-9)) return false;
            double y0 = Math.Floor(o.Y + 1e-9), y1 = Math.Ceiling(o.Y - 1e-9);
            return p.Y >= y0 && p.Y <= y1;
        }

        static bool InPoseOf(Worker o, LiftPose q) => Occupies(o, q.Lead) || Occupies(o, q.Item) || Occupies(o, q.Mate);

        /// <summary>w와 w의 짝이 아닌 직원 중 p 칸을 차지한 직원. 없으면 null.</summary>
        static Worker OccupantOf(GameState s, Worker w, GridPos p)
        {
            for (int i = 0; i < s.Workers.Count; i++)
            {
                var o = s.Workers[i];
                if (o == w || !Occupies(o, p)) continue;
                if (w != null && LeadsPair(w) && w.Task.PartnerId == o.Id) continue;
                if (w != null && FollowsPair(o) && o.Task.PartnerId == w.Id) continue;
                return o;
            }
            return null;
        }

        /// <summary>w가 next 칸으로 한 걸음 가는 것을 막는 직원. 없으면 null.</summary>
        static Worker StepBlocker(GameState s, Worker w, GridPos next, GridPos cartNext)
        {
            if (LeadsPair(w)) return w.Task.Poses.Count > 0 ? PoseBlocker(s, w, w.Task.Poses[0]) : null;
            var o = Occupies(w, next) ? null : OccupantOf(s, w, next);
            if (o != null) return o;
            if (w.TowCart >= 0) return cartNext.Equals(next) ? null : OccupantOf(s, w, cartNext);
            return null;
        }

        /// <summary>지금 막고 있는 직원 (다음 걸음 기준).</summary>
        static Worker CurrentBlocker(GameState s, Worker w)
        {
            if (w.Path.Count == 0) return null;
            var cart = w.TowCart < 0 ? w.Path[0] : w.HasTowNext && w.TowNext.Equals(w.Path[0]) ? w.CartNext : w.CartPath.Count == w.Path.Count ? w.CartPath[0] : w.TrailTo;
            return StepBlocker(s, w, w.Path[0], cart);
        }

        /// <summary>길을 비키게 할 수 있는 직원인지: 대차를 잡거나 둘이 들고 있지 않고, 시간이 걸리는 손동작(집기·싣기·붙잡기) 중이 아니다.</summary>
        static bool Pushable(Worker o)
        {
            if (o.TowCart >= 0 || LeadsPair(o) || FollowsPair(o)) return false;
            if (o.Path.Count > 0) return true;
            return o.State == WorkerState.Idle || o.State == WorkerState.Walking || o.State == WorkerState.Working || o.State == WorkerState.Carrying
                || (o.Task != null && o.Task.Phase == HaulPhase.LiftWait);
        }

        /// <summary>길을 먼저 가는 급: 2인 들기 3, 대차 2, 물건을 든 사람 1, 빈손 0.</summary>
        static int WayRank(Worker o)
        {
            if (LeadsPair(o) || FollowsPair(o)) return 3;
            if (o.TowCart >= 0) return 2;
            return HandsFull(o.Task) ? 1 : 0;
        }

        static bool GoesFirst(Worker a, Worker b)
        {
            int x = WayRank(a), y = WayRank(b);
            return x != y ? x > y : a.Id < b.Id;
        }

        /// <summary>막혀서 기다리는 직원: 막은 사람을 비키게 하거나, 돌아가거나, 스스로 비켜선다.</summary>
        void ResolveBlocked(GameState s, StepContext ctx, Worker w)
        {
            if (FollowsPair(w) || w.Path.Count == 0) return;
            var o = CurrentBlocker(s, w);
            if (o == null) return;
            if (LeadsPair(w) && w.Task.Poses.Count > 0 && !InPoseOf(o, w.Task.Poses[0]))
            {
                // 다른 팀이 그 물건을 막 들려는 참이다: 밀어내지 않고 기다린다 (오래 걸리면 돌아간다)
                if (w.TowWait >= ctx.Data.Balance.Logistics.TowWaitSeconds * 2) Detour(s, ctx, w);
                return;
            }
            if (FollowsPair(o)) o = s.Worker(o.Task.PartnerId) ?? o;
            var L = ctx.Data.Balance.Logistics;
            if (LeadsPair(w) && LeadsPair(o))
            {
                // 두 팀이 마주 섰다: 트럭에 싣는 팀이 먼저 물러나고, 그래도 안 풀리면 다른 팀이 물러난다
                double patience = L.TowWaitSeconds * (w.Task.LiftStep == HandlingStep.LoadTruck ? 3 : 8);
                if (w.TowWait >= patience && Math.Floor(w.TowWait) != Math.Floor(w.TowWait - ctx.Dt) && !o.Task.Retreating && TryRetreat(s, ctx, w, o)) return;
            }
            bool idle = o.Path.Count == 0 && o.State == WorkerState.Idle && Pushable(o);
            w.TowRetry -= ctx.Dt;
            if (w.TowRetry > 1e-9 || (!idle && w.TowWait < L.TowWaitSeconds * 0.5)) return;
            w.TowRetry = L.TowWaitSeconds * 0.5;
            bool late = w.TowWait >= L.TowWaitSeconds * 2, stuck = w.TowWait >= L.TowWaitSeconds * 5;
            // 쉬는 사람은 바로 비켜 준다
            if (idle && (Push(s, ctx, o, w, 0) || LetOut(s, ctx, o, w))) return;
            bool still = o.Path.Count == 0;
            bool facing = !still && o.TowWait > 0;
            if (!still && !facing && !late) return; // 지나가는 중: 조금 기다린다
            // 서서 일하는 사람이나 지나가지 않는 사람은 돌아간다
            if ((still || late || !GoesFirst(w, o)) && Detour(s, ctx, w)) return;
            if (GoesFirst(w, o) || late)
            {
                if (Pushable(o) && (!still || late) && (Push(s, ctx, o, w, 0) || (late && LetOut(s, ctx, o, w)))) return;
            }
            if (!GoesFirst(w, o) || stuck || !Pushable(o))
            {
                if (w.TowCart >= 0) { if (o.TowWait > 0 || o.Path.Count > 0 || stuck) TryYield(s, ctx, w, o); }
                else if (Pushable(w) && (facing || stuck)) Push(s, ctx, w, o, 0);
            }
        }

        /// <summary>
        /// 둘이 든 물건의 정한 길이 막혔고(세운 대차 등) 사람을 피해 가는 길도 없을 때, 사람이 선 칸을 지나는 길이라도 다시 정한다.
        /// 그 사람은 ResolveBlocked가 비키게 한다 (M2).
        /// </summary>
        bool ReroutePair(GameState s, StepContext ctx, Worker w)
        {
            var task = w.Task;
            if (!Centered(w) || task.Poses.Count == 0) return false;
            if (!FormationRoute(s, ctx, w, s.Worker(task.PartnerId), task, task.Pose, task.Poses[task.Poses.Count - 1].Item) || _liftRoute.Count == 0) return false;
            SetLiftRoute(w, task, task.Pose);
            w.TowWait = 0;
            return true;
        }

        /// <summary>
        /// 공장이 RescueSeconds 동안 멈췄으면(서로 기다리는 중) 빈손으로 기다리는 일을 모두 놓고 잠깐 쉬게 한다: 물건을 든 사람에게 길이 난다.
        /// 혼자 상차하다 갇힌 사람은 옆 재고 칸에 물건을 되돌린다. 풀릴 때까지 되풀이한다 (M2).
        /// </summary>
        void Rescue(GameState s, StepContext ctx)
        {
            double r = ctx.Data.Balance.Logistics.RescueSeconds;
            if (s.SinceProgress < r || Math.Floor(s.SinceProgress / r) == Math.Floor((s.SinceProgress - ctx.Dt) / r) || !Logistics.HasUnfinished(s, ctx)) return;
            for (int i = 0; i < s.Workers.Count; i++)
            {
                var w = s.Workers[i];
                var t = w.Task;
                if (t == null || w.Clear != null || w.TowCart >= 0 || w.State == WorkerState.Working) continue;
                if (t.Kind == HaulKind.Lift && t.Solo && t.Phase == HaulPhase.LiftCarry)
                {
                    var sp = t.LiftStep == HandlingStep.LoadTruck && t.SourceSpot != null ? ctx.Spots.Get(t.SourceSpot) : null;
                    var it = s.Item(t.ItemId);
                    if (sp == null || !sp.Stock || w.Path.Count > 0 || !Centered(w) || !Logistics.Adjacent(w.Tile, sp.Pos) || OtherWorkerOn(s, w, sp.Pos) || !Stock.Accepts(s, ctx, sp, it.ProductId)) continue;
                    Logistics.PutOnFloor(s, sp, it);
                    CancelTask(s, w);
                }
                else if (HandsFull(t)) continue;
                else if (t.Kind == HaulKind.Lift) CancelLift(s, w);
                else CancelTask(s, w);
                w.DecisionTimer = ctx.Data.Balance.Logistics.TowWaitSeconds * 2;
            }
        }

        bool _retreating;

        /// <summary>둘이 든 물건을 든 채 다른 팀 o의 길 밖으로 물러난다. 물러날 곳이 없으면 false.</summary>
        bool TryRetreat(GameState s, StepContext ctx, Worker w, Worker o)
        {
            var t = w.Task;
            if (!Centered(w) || t.Retreating || t.Poses.Count == 0) return false;
            var map = ctx.Map;
            var pose = t.Pose;
            var mate = s.Worker(t.PartnerId);
            var best = new List<LiftPose>();
            _retreating = true;
            MarkOthers(s, ctx, w, false, w.Tile);
            _retreating = false;
            for (int y = 0; y < map.Height; y++)
                for (int x = 0; x < map.Width; x++)
                {
                    var p = new GridPos(x, y);
                    if (p.Equals(pose.Item) || !map.IsWalkable(p) || OnWayOf(o, p)) continue;
                    if (best.Count > 0 && Math.Abs(x - pose.Item.X) + Math.Abs(y - pose.Item.Y) >= best.Count) continue;
                    if (!FormationRoute(s, ctx, w, mate, t, pose, p) || _liftRoute.Count == 0 || (best.Count > 0 && _liftRoute.Count >= best.Count)) continue;
                    var end = _liftRoute[_liftRoute.Count - 1];
                    if (OnWayOf(o, end.Lead) || OnWayOf(o, end.Mate) || PoseBlocker(s, w, _liftRoute[0]) != null) continue;
                    best.Clear();
                    best.AddRange(_liftRoute);
                }
            Unmark(ctx);
            if (best.Count == 0) return false;
            t.RetreatGoal = t.Poses[t.Poses.Count - 1].Item;
            t.Retreating = true;
            t.WaitSeconds = ctx.Data.Balance.Logistics.TowYieldSeconds;
            _liftRoute.Clear();
            _liftRoute.AddRange(best);
            SetLiftRoute(w, t, pose);
            w.TowWait = 0;
            return true;
        }

        /// <summary>물러나 있던 팀: 잠깐 기다린 뒤 가던 곳으로 다시 간다.</summary>
        void ResumeLift(GameState s, StepContext ctx, Worker w, HaulTask t)
        {
            t.WaitSeconds -= ctx.Dt;
            if (t.WaitSeconds > 1e-9) return;
            t.WaitSeconds = ctx.Data.Balance.Logistics.TowWaitSeconds;
            if (!FormationRoute(s, ctx, w, s.Worker(t.PartnerId), t, t.Pose, t.RetreatGoal) || _liftRoute.Count == 0) return;
            t.Retreating = false;
            t.WaitSeconds = 0;
            SetLiftRoute(w, t, t.Pose);
        }

        /// <summary>다른 직원들이 있는 칸을 피해 다시 길을 찾는다. 찾으면 그 길로 간다.</summary>
        bool Detour(GameState s, StepContext ctx, Worker w)
        {
            if (w.TowCart >= 0) return TryDetour(s, ctx, w);
            bool pair = LeadsPair(w);
            MarkOthers(s, ctx, w, false, w.HasTargetSpot ? w.TargetSpot : w.Tile);
            bool ok = false;
            if (pair)
            {
                var task = w.Task;
                ok = Centered(w) && task.Poses.Count > 0 && FormationRoute(s, ctx, w, s.Worker(task.PartnerId), task, task.Pose, task.Poses[task.Poses.Count - 1].Item) && _liftRoute.Count > 0;
            }
            else if (w.HasTargetSpot)
            {
                var from = FirstTile(ctx, w, w.TargetSpot);
                ok = !from.Equals(w.TargetSpot) && ctx.PathFinder.FindPath(from, w.TargetSpot, _path) && _path.Count > 0;
                if (ok)
                {
                    _probe.Clear();
                    if (Math.Abs(w.X - from.X) > 1e-9 || Math.Abs(w.Y - from.Y) > 1e-9) _probe.Add(from);
                    _probe.AddRange(_path);
                }
            }
            Unmark(ctx);
            if (pair)
            {
                if (!ok || PoseBlocker(s, w, _liftRoute[0]) != null) return false;
                SetLiftRoute(w, w.Task, w.Task.Pose);
                w.TowWait = 0;
                w.TowHold = 0;
                return true;
            }
            var way = _probe;
            if (!ok || (!way[0].Equals(w.Tile) && StepBlocker(s, w, way[0], way[0]) != null)) return false;
            w.ClearPath();
            w.Path.AddRange(way);
            w.TowWait = 0;
            w.TowHold = 0;
            return true;
        }

        /// <summary>다른 직원이 차지한 칸을 잠시 막힌 칸으로 표시한다. stillOnly면 서 있는 사람만. keep 칸은 표시하지 않는다.</summary>
        void MarkOthers(GameState s, StepContext ctx, Worker w, bool stillOnly, GridPos keep)
        {
            Unmark(ctx);
            var map = ctx.Map;
            for (int i = 0; i < s.Workers.Count; i++)
            {
                var o = s.Workers[i];
                if (o == w || (stillOnly && o.Path.Count > 0)) continue;
                if (LeadsPair(w) && w.Task.PartnerId == o.Id) continue;
                if (o.TowCart >= 0)
                {
                    Mark(map, o.TrailFrom, keep);
                    Mark(map, o.TrailTo, keep);
                    if (o.HasTowNext) { Mark(map, o.TowNext, keep); Mark(map, o.CartNext, keep); }
                }
                int x0 = (int)Math.Floor(o.X + 1e-9), x1 = (int)Math.Ceiling(o.X - 1e-9), y0 = (int)Math.Floor(o.Y + 1e-9), y1 = (int)Math.Ceiling(o.Y - 1e-9);
                if (LeadsPair(o))
                {
                    MarkPose(map, o.Task.Pose, keep);
                    // 물러날 때는 서서 기다리는 상대의 다음 칸은 비어 있는 것으로 본다
                    if (o.Task.Poses.Count > 0 && !(_retreating && PoseProgress(o) < 1e-9)) MarkPose(map, o.Task.Poses[0], keep);
                }
                for (int x = x0; x <= x1; x++) for (int y = y0; y <= y1; y++) Mark(map, new GridPos(x, y), keep);
            }
        }

        void Mark(Path.GridMap map, GridPos p, GridPos keep)
        {
            if (p.Equals(keep) || !map.IsWalkable(p)) return;
            map.SetCart(p, true);
            _marks.Add(p);
        }

        void Unmark(StepContext ctx)
        {
            for (int i = 0; i < _marks.Count; i++) ctx.Map.SetCart(_marks[i], false);
            _marks.Clear();
        }

        /// <summary>p 칸이 o가 갈 길(대차 길, 둘이 든 물건의 길 포함)이나 지금 차지한 칸인지.</summary>
        static bool OnWayOf(Worker o, GridPos p)
        {
            if (Occupies(o, p)) return true;
            bool pair = LeadsPair(o);
            for (int i = 0; i < o.Path.Count; i++)
            {
                var q = o.Path[i];
                if (q.Equals(p) || (pair && i < o.Task.Poses.Count && InPose(o.Task.Poses[i], p))) return true;
            }
            for (int i = 0; i < o.CartPath.Count; i++) if (o.CartPath[i].Equals(p)) return true;
            return false;
        }

        /// <summary>
        /// 직원 o를 w의 길 밖의 가장 가까운 빈 칸으로 비켜서게 한다. 상대가 지나가면 가던 곳(일하던 자리)으로 돌아온다.
        /// 다른 사람에게 막혀 있으면 그 사람부터 비키게 한다. 비킬 곳이 없으면 false.
        /// </summary>
        bool Push(GameState s, StepContext ctx, Worker o, Worker w, int depth)
        {
            if (o.TowHold > 0 && o.Path.Count > 0 && o.TowYieldTo == w.Id && o.TowWait <= 0) return true; // 이미 비켜서는 중
            var map = ctx.Map;
            int mw = map.Width, n = map.Width * map.Height;
            if (_yieldParent.Length < n) _yieldParent = new int[n];
            var from = o.Tile;
            for (int pass = 0; pass < 2; pass++)
            {
                for (int i = 0; i < n; i++) _yieldParent[i] = -2;
                int s0 = from.Y * mw + from.X, found = -1;
                _yieldParent[s0] = -1;
                _yieldQueue.Clear();
                _yieldQueue.Enqueue(s0);
                while (_yieldQueue.Count > 0 && found < 0)
                {
                    int cur = _yieldQueue.Dequeue();
                    for (int d = 0; d < 4 && found < 0; d++)
                    {
                        var p = new GridPos(cur % mw + CX[d], cur / mw + CY[d]);
                        if (!map.IsWalkable(p)) continue;
                        int pi = p.Y * mw + p.X;
                        if (_yieldParent[pi] != -2 || Occupies(w, p)) continue;
                        var q = OccupantOf(s, o, p);
                        if (q != null && (pass == 0 || !Pushable(q))) continue;
                        _yieldParent[pi] = cur;
                        if (q == null && !OnWayOf(w, p)) found = pi;
                        _yieldQueue.Enqueue(pi);
                    }
                }
                if (found < 0) continue;
                _probe.Clear();
                for (int i = found; i != s0; i = _yieldParent[i]) _probe.Add(new GridPos(i % mw, i / mw));
                _probe.Reverse();
                if (pass == 1)
                {
                    // 길목의 다른 사람부터 비키게 한다
                    if (depth >= s.Workers.Count) return false;
                    Worker q = null;
                    for (int i = 0; i < _probe.Count && q == null; i++) q = OccupantOf(s, o, _probe[i]);
                    return q != null && q != w && Push(s, ctx, q, o.Path.Count > 0 ? o : w, depth + 1);
                }
                o.ClearPath();
                if (Math.Abs(o.X - from.X) > 1e-9 || Math.Abs(o.Y - from.Y) > 1e-9) o.Path.Add(from);
                o.Path.AddRange(_probe);
                o.TowHold = ctx.Data.Balance.Logistics.TowYieldSeconds;
                o.TowYieldTo = w.Id;
                o.TowWait = 0;
                if (o.State == WorkerState.Working || o.State == WorkerState.Idle) o.State = WorkerState.Walking;
                return true;
            }
            return false;
        }

        /// <summary>비켜선 채 기다리는 중인지. 상대가 내 길에서 벗어났거나 시간이 다 됐으면 false.</summary>
        bool HoldYield(GameState s, StepContext ctx, Worker w)
        {
            if (w.TowHold <= 0 || w.Path.Count > 0) return false; // 비켜서러 가는 중이면 계속 간다
            w.TowHold -= ctx.Dt;
            var o = s.Worker(w.TowYieldTo);
            bool wait = w.TowHold > 0 && o != null && WayCrosses(ctx, w, o);
            if (!wait) w.TowHold = 0;
            return wait;
        }

        bool WayCrosses(StepContext ctx, Worker w, Worker o)
        {
            if (o.Path.Count == 0 && o.TowCart < 0 && !LeadsPair(o)) return w.HasTargetSpot && Occupies(o, w.TargetSpot);
            var goal = w.HasHaulDest ? w.HaulDest : w.HasTargetSpot ? w.TargetSpot : w.Tile;
            if (goal.Equals(w.Tile)) return OnWayOf(o, goal);
            if (!ctx.PathFinder.FindPath(w.Tile, goal, _probe)) return false;
            for (int i = 0; i < _probe.Count; i++) if (OnWayOf(o, _probe[i])) return true;
            return OnWayOf(o, goal);
        }

        /// <summary>막다른 곳에 있는 o를 나오게 한다: 입구를 막고 선 w가 먼저 물러서고, o가 나온 뒤 w가 들어간다. 안 되면 false.</summary>
        bool LetOut(GameState s, StepContext ctx, Worker o, Worker w)
        {
            if (!Pushable(o) || !Centered(o) || !Centered(w) || LeadsPair(w)) return false;
            var map = ctx.Map;
            int mw = map.Width, n = map.Width * map.Height;
            if (_yieldParent.Length < n) _yieldParent = new int[n];
            for (int i = 0; i < n; i++) _yieldParent[i] = -2;
            int s0 = o.Tile.Y * mw + o.Tile.X, found = -1;
            _yieldParent[s0] = -1;
            _yieldQueue.Clear();
            _yieldQueue.Enqueue(s0);
            while (_yieldQueue.Count > 0 && found < 0)
            {
                int cur = _yieldQueue.Dequeue();
                for (int d = 0; d < 4 && found < 0; d++)
                {
                    var p = new GridPos(cur % mw + CX[d], cur / mw + CY[d]);
                    if (!map.IsWalkable(p)) continue;
                    int pi = p.Y * mw + p.X;
                    var q = OccupantOf(s, o, p);
                    if (_yieldParent[pi] != -2 || (q != null && q != w)) continue;
                    _yieldParent[pi] = cur;
                    if (!OnWayOf(w, p)) found = pi;
                    _yieldQueue.Enqueue(pi);
                }
            }
            if (found < 0) return false;
            o.ClearPath();
            for (int i = found; i != s0; i = _yieldParent[i]) o.Path.Add(new GridPos(i % mw, i / mw));
            o.Path.Reverse();
            bool ok = w.TowCart >= 0 ? TryYield(s, ctx, w, o) : Pushable(w) && Push(s, ctx, w, o, s.Workers.Count);
            if (!ok) { o.ClearPath(); return false; }
            o.TowHold = ctx.Data.Balance.Logistics.TowYieldSeconds;
            o.TowYieldTo = w.Id;
            o.TowWait = 0;
            if (o.State == WorkerState.Working || o.State == WorkerState.Idle) o.State = WorkerState.Walking;
            return true;
        }

        /// <summary>서 있는 사람들을 피해 가는 길. 그냥 가는 길보다 DetourMaxExtra칸 넘게 길거나 없으면 false.</summary>
        bool PathAround(StepContext ctx, Worker w, GridPos spot)
        {
            var from = FirstTile(ctx, w, spot);
            if (from.Equals(spot) || !ctx.PathFinder.FindPath(from, spot, _path)) return false;
            int direct = _path.Count;
            bool met = false;
            for (int i = 0; i < _path.Count && !met; i++)
            {
                var o = OccupantOf(_state, w, _path[i]);
                met = o != null && o.Path.Count == 0;
            }
            if (!met) return false;
            MarkOthers(_state, ctx, w, true, spot);
            bool ok = ctx.PathFinder.FindPath(from, spot, _path) && _path.Count <= direct + DetourMaxExtra;
            Unmark(ctx);
            if (!ok) return false;
            if (Math.Abs(w.X - from.X) > 1e-9 || Math.Abs(w.Y - from.Y) > 1e-9) w.Path.Add(from);
            w.Path.AddRange(_path);
            return true;
        }

        /// <summary>
        /// "한 칸에 하나만"이 깨진 곳을 설명한다 (테스트·디버그용). 없으면 null. 직원(걷는 중이면 두 칸), 대차(세운 것·끄는 것), 놓인 물건, 기계를 본다.
        /// 둘이 든 물건은 바닥 물건 위를 지나갈 수 있다.
        /// </summary>
        public static string SpaceIssue(GameState s, StepContext ctx)
        {
            Logistics.RefreshCartBlocks(s, ctx);
            for (int i = 0; i < s.Workers.Count; i++)
            {
                var w = s.Workers[i];
                for (int y = 0; y < ctx.Map.Height; y++)
                    for (int x = 0; x < ctx.Map.Width; x++)
                    {
                        var p = new GridPos(x, y);
                        if (!Occupies(w, p)) continue;
                        var o = OccupantOf(s, w, p);
                        if (o != null && !FollowsPair(w)) return $"직원 {w.Id}와 {o.Id}가 {p}에 겹침";
                        bool item = LeadsPair(w) && OnlyItemAt(w, p);
                        if (!item && !ctx.Map.IsWalkable(p)) return $"직원 {w.Id}가 {p}에서 {(ctx.Map.IsCartBlocked(p) ? "대차" : ctx.Map.IsObjectBlocked(p) ? "물건" : "기계")}와 겹침" + (LeadsPair(w) ? $" 모양 {w.Task.Pose.Lead}{w.Task.Pose.Item}{w.Task.Pose.Mate} → {(w.Task.Poses.Count > 0 ? w.Task.Poses[0].Lead + "" + w.Task.Poses[0].Item + w.Task.Poses[0].Mate : "-")}" : "");
                    }
            }
            return null;
        }

        /// <summary>새로 온 직원이 설 칸: pos에서 가장 가까운, 아무도 없는 칸.</summary>
        public static GridPos FreeTileNear(GameState s, Path.GridMap map, GridPos pos)
        {
            GridPos best = pos;
            int bd = int.MaxValue;
            for (int y = 0; y < map.Height; y++)
                for (int x = 0; x < map.Width; x++)
                {
                    var p = new GridPos(x, y);
                    int d = Math.Abs(x - pos.X) + Math.Abs(y - pos.Y);
                    if (d < bd && map.IsWalkable(p) && OccupantOf(s, null, p) == null) { bd = d; best = p; }
                }
            return best;
        }
    }
}
