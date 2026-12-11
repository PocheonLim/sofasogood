using System.Collections.Generic;
using SofaSoGood.Core.Data;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Sim;

namespace SofaSoGood.Core.Systems
{
    /// <summary>
    /// 끌고 가는 대차의 겹침 금지 (SPEC 7.3): 직원은 다음 칸을 예약하고 나서 들어간다. 다른 끌려가는 대차가 차지한 칸이면 기다리고,
    /// towWaitSeconds가 지나면 돌아가는 길을 찾는다. 돌아갈 길이 없으면 한쪽(직원 번호가 큰 쪽 먼저)이 비켜선다.
    /// </summary>
    public sealed partial class WorkerSystem
    {
        readonly List<GridPos> _savedPath = new List<GridPos>();
        readonly List<GridPos> _savedCart = new List<GridPos>();
        readonly List<GridPos> _towMarks = new List<GridPos>();
        readonly List<GridPos> _probe = new List<GridPos>();
        readonly Queue<int> _yieldQueue = new Queue<int>();
        int[] _yieldParent = new int[0];
        bool _noClear;

        /// <summary>끄는 직원이 다음 칸으로 들어가도 되는지. 되면 그 칸을 예약한다.</summary>
        static bool ReserveNext(GameState s, Worker w, GridPos next, GridPos cartNext)
        {
            if (next.Equals(w.TrailTo) || (w.HasTowNext && w.TowNext.Equals(next))) return true;
            if (Logistics.TowerOn(s, w, next) != null || Logistics.TowerOn(s, w, cartNext) != null) return false;
            w.TowNext = next;
            w.CartNext = cartNext;
            w.HasTowNext = true;
            w.TowWait = 0;
            w.TowRetry = 0;
            return true;
        }

        /// <summary>끌려가는 대차에 막혀 오래 기다린 직원: 돌아가는 길을 찾고, 없으면 비켜선다.</summary>
        void ResolveTow(GameState s, StepContext ctx, Worker w)
        {
            var L = ctx.Data.Balance.Logistics;
            if (w.TowWait < L.TowWaitSeconds || w.Path.Count == 0) return;
            w.TowRetry -= ctx.Dt;
            if (w.TowRetry > 1e-9) return;
            w.TowRetry = L.TowWaitSeconds * 0.5;
            var o = Logistics.TowerOn(s, w, w.Path[0]);
            if (o == null && w.CartPath.Count == w.Path.Count) o = Logistics.TowerOn(s, w, w.CartPath[0]);
            if (o == null) return;
            bool myTurn = w.Id > o.Id || w.TowWait >= L.TowWaitSeconds * 3;
            // 서로 막고 있으면 한쪽(번호가 큰 쪽)만 먼저 돌아간다: 둘이 같이 돌아가다 다시 마주치기를 되풀이하지 않게
            if (!myTurn) return;
            if (TryDetour(s, ctx, w)) return;
            if (o.TowWait > 0) TryYield(s, ctx, w, o);
        }

        /// <summary>다른 끌려가는 대차들이 차지한 칸을 피해 목표까지 다시 찾는다. 찾으면 그 길로 간다.</summary>
        bool TryDetour(GameState s, StepContext ctx, Worker w)
        {
            _savedPath.Clear();
            _savedPath.AddRange(w.Path);
            _savedCart.Clear();
            _savedCart.AddRange(w.CartPath);
            var target = w.TargetSpot;
            bool hasTarget = w.HasTargetSpot, hasDest = w.HasHaulDest;
            var dest = w.HaulDest;
            var state = w.State;
            _towMarks.Clear();
            for (int i = 0; i < s.Workers.Count; i++)
            {
                var o = s.Workers[i];
                if (o == w || o.TowCart < 0) continue;
                MarkTow(ctx, o.TrailFrom);
                MarkTow(ctx, o.TrailTo);
                if (!o.HasTowNext) continue;
                MarkTow(ctx, o.TowNext);
                MarkTow(ctx, o.CartNext);
            }
            _noClear = true;
            var goal = hasDest ? dest : target;
            bool ok = ctx.Map.IsWalkable(goal) && (hasDest ? HaulTo(s, ctx, w, goal) : HaulStand(s, ctx, w, goal)) && w.Path.Count > 0;
            _noClear = false;
            foreach (var p in _towMarks) ctx.Map.SetCart(p, false);
            if (ok && Logistics.TowerOn(s, w, w.Path[0]) == null && (w.CartPath.Count == 0 || Logistics.TowerOn(s, w, w.CartPath[0]) == null)) { w.TowWait = 0; return true; }
            w.ClearPath();
            w.Path.AddRange(_savedPath);
            w.CartPath.AddRange(_savedCart);
            w.TargetSpot = target;
            w.HasTargetSpot = hasTarget;
            w.HaulDest = dest;
            w.HasHaulDest = hasDest;
            w.State = state;
            return false;
        }

        void MarkTow(StepContext ctx, GridPos p)
        {
            if (!ctx.Map.IsWalkable(p)) return;
            ctx.Map.SetCart(p, true);
            _towMarks.Add(p);
        }

        static bool OnWayOf(Worker o, GridPos p)
        {
            if (Logistics.TowOccupies(o, p)) return true;
            for (int i = 0; i < o.Path.Count; i++) if (o.Path[i].Equals(p)) return true;
            for (int i = 0; i < o.CartPath.Count; i++) if (o.CartPath[i].Equals(p)) return true;
            return false;
        }

        /// <summary>
        /// o가 지나가게 비켜선다: 걸어갈 수 있는 칸(다른 끌려가는 대차 칸 제외, 자기 대차와는 엇갈릴 수 있음) 중 가장 가까운,
        /// 직원과 대차(한 칸 뒤)가 모두 o의 길에서 벗어나는 칸으로 간다. 없으면 false.
        /// </summary>
        bool TryYield(GameState s, StepContext ctx, Worker w, Worker o)
        {
            var map = ctx.Map;
            int mw = map.Width, n = map.Width * map.Height;
            if (_yieldParent.Length < n) _yieldParent = new int[n];
            for (int i = 0; i < n; i++) _yieldParent[i] = -2;
            var from = w.Tile;
            int s0 = from.Y * mw + from.X;
            _yieldParent[s0] = -1;
            _yieldQueue.Clear();
            _yieldQueue.Enqueue(s0);
            int found = -1;
            while (_yieldQueue.Count > 0 && found < 0)
            {
                int cur = _yieldQueue.Dequeue();
                int cx = cur % mw, cy = cur / mw;
                for (int d = 0; d < 4 && found < 0; d++)
                {
                    var p = new GridPos(cx + CX[d], cy + CY[d]);
                    if (!map.IsWalkable(p) || Logistics.TowerOn(s, w, p) != null) continue;
                    int pi = p.Y * mw + p.X;
                    if (_yieldParent[pi] != -2) continue;
                    _yieldParent[pi] = cur;
                    if (!OnWayOf(o, p) && !OnWayOf(o, new GridPos(cx, cy))) found = pi;
                    _yieldQueue.Enqueue(pi);
                }
            }
            if (found < 0) return false;
            w.ClearPath();
            for (int i = found; i != s0; i = _yieldParent[i]) w.Path.Add(new GridPos(i % mw, i / mw));
            w.Path.Reverse();
            w.TowHold = ctx.Data.Balance.Logistics.TowYieldSeconds;
            w.TowYieldTo = o.Id;
            w.TowWait = 0;
            w.State = WorkerState.Hauling;
            return true;
        }

        /// <summary>비켜선 채 기다리는 중인지. 상대가 내 길에서 벗어났거나 시간이 다 됐으면 false.</summary>
        bool HoldYield(GameState s, StepContext ctx, Worker w)
        {
            if (w.TowHold <= 0 || w.Path.Count > 0) return false; // 비켜서러 가는 중이면 계속 간다
            w.TowHold -= ctx.Dt;
            var o = s.Worker(w.TowYieldTo);
            bool wait = w.TowHold > 0 && o != null && o.TowCart >= 0 && WayCrosses(ctx, w, o);
            if (!wait) w.TowHold = 0;
            return wait;
        }

        /// <summary>다른 직원이 p 칸에 대차를 넣으려 하거나 끄는 대차로 차지하고 있는지.</summary>
        static bool CartWants(GameState s, Worker w, GridPos p)
        {
            for (int i = 0; i < s.Workers.Count; i++)
            {
                var o = s.Workers[i];
                if (o == w || o.TowCart < 0) continue;
                if (Logistics.TowOccupies(o, p) || (o.HasHaulDest && o.HaulDest.Equals(p))) return true;
                if (o.Clear != null && (o.Clear.Dest.Equals(p) || o.Clear.Home.Equals(p))) return true;
            }
            return false;
        }

        /// <summary>할 일 없이 선 직원이 대차가 들어올 칸에 있으면 가까운 빈 칸으로 비킨다. 비키는 중이면 true.</summary>
        bool StepAside(GameState s, StepContext ctx, Worker w, bool offSpots = false)
        {
            if (w.Aside && w.Path.Count > 0) return true;
            w.Aside = false;
            if (!CartWants(s, w, w.Tile) && !(offSpots && Logistics.IsOperatorTile(ctx, w.Tile))) return false;
            int n = ctx.Map.Width * ctx.Map.Height;
            if (_clearDist.Length < n) _clearDist = new int[n];
            Logistics.DistanceMap(ctx.Map, w.Tile, _clearDist);
            int best = int.MaxValue;
            GridPos to = default;
            for (int i = 0; i < n; i++)
            {
                if (_clearDist[i] == 0 || _clearDist[i] >= best) continue;
                var p = new GridPos(i % ctx.Map.Width, i / ctx.Map.Width);
                if (!ctx.Map.IsWalkable(p) || CartWants(s, w, p) || OtherWorkerOn(s, w, p) || (offSpots && Logistics.IsOperatorTile(ctx, p))) continue;
                best = _clearDist[i];
                to = p;
            }
            if (best == int.MaxValue || !PathTo(ctx, w, to)) return false;
            w.Aside = true;
            return true;
        }

        bool WayCrosses(StepContext ctx, Worker w, Worker o)
        {
            var goal = w.HasHaulDest ? w.HaulDest : w.TargetSpot;
            if (!ctx.PathFinder.FindPath(w.Tile, goal, _probe)) return false;
            for (int i = 0; i < _probe.Count; i++) if (OnWayOf(o, _probe[i])) return true;
            return OnWayOf(o, goal);
        }

        /// <summary>
        /// 대차에 붙는 순간 확인: 직원이 선 칸을 다른 끌려가는 대차가 차지하고 있으면 비킬 때까지 붙지 않는다 (오래 걸리면 대차의 다른 옆 칸으로 옮긴다).
        /// </summary>
        bool AttachBlocked(GameState s, StepContext ctx, Worker w, HaulTask t)
        {
            HaulPhase go;
            switch (t.Phase)
            {
                case HaulPhase.AttachFirst: go = HaulPhase.GoToFirst; break;
                case HaulPhase.AttachEmpty: go = HaulPhase.GoToEmpty; break;
                case HaulPhase.AttachParked: go = HaulPhase.GoToParked; break;
                case HaulPhase.FetchAttachEmpty: go = HaulPhase.FetchGoToEmpty; break;
                case HaulPhase.FetchAttachFull: go = HaulPhase.FetchGoToFull; break;
                case HaulPhase.FetchAttachEmptyParked: go = HaulPhase.FetchGoToEmptyParked; break;
                case HaulPhase.PlanAttach: go = HaulPhase.PlanGo; break;
                default: return false;
            }
            if (t.Attached >= 0 || t.Remaining - ctx.Dt > 1e-9 || Logistics.TowerOn(s, w, w.Tile) == null) { w.AttachWait = 0; return false; }
            w.AttachWait += ctx.Dt;
            if (w.AttachWait < ctx.Data.Balance.Logistics.TowWaitSeconds) return true;
            w.AttachWait = 0;
            bool first = t.Phase == HaulPhase.AttachFirst || t.Phase == HaulPhase.AttachParked || t.Phase == HaulPhase.FetchAttachFull;
            var c = s.Cart(t.Phase == HaulPhase.PlanAttach ? t.Plan[0].CartId : first ? t.CartId : t.SwapCartId);
            var pos = c == null ? null : Logistics.CartPos(ctx, c);
            if (pos == null) return false;
            for (int d = 0; d < 4; d++)
            {
                var p = new GridPos(pos.Value.X + CX[d], pos.Value.Y + CY[d]);
                if (!ctx.Map.IsWalkable(p) || p.Equals(w.Tile) || Logistics.TowerOn(s, w, p) != null || !ctx.PathFinder.FindPath(w.Tile, p, _probe)) continue;
                t.Phase = go;
                PathTo(ctx, w, p);
                break;
            }
            return true;
        }
    }
}
