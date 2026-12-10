using System;
using System.Collections.Generic;
using SofaSoGood.Core.Data;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Sim;

namespace SofaSoGood.Core.Systems
{
    /// <summary>
    /// 막는 대차 치우기 (SPEC 7.3): 길이 세워진 대차에 막히면 그 대차를 가까운 빈 칸으로 끌어내 길을 열고,
    /// (끌던 대차가 있으면 그 대차와 함께) 지나간 뒤 원래 자리로 되돌려 놓고 하던 일을 이어 간다. 치울 빈 칸이 없으면 기다렸다 다시 시도한다.
    /// </summary>
    public sealed partial class WorkerSystem
    {
        readonly List<GridPos> _route = new List<GridPos>();
        readonly List<GridPos> _lifted = new List<GridPos>();
        int[] _clearDist = new int[0];

        static readonly int[] CX = { 1, -1, 0, 0 };
        static readonly int[] CY = { 0, 0, 1, -1 };

        static bool HandsFull(HaulTask t)
            => t != null && (t.Phase == HaulPhase.CarryToTable || t.Phase == HaulPhase.CarryOutWalk || t.Phase == HaulPhase.LoadCarry || t.Phase == HaulPhase.LoadPut
                || t.Phase == HaulPhase.LiftCarry || t.Phase == HaulPhase.PairFollow || t.Load.Count > 0);

        static bool Centered(Worker w) => Math.Abs(w.X - w.Tile.X) < 1e-9 && Math.Abs(w.Y - w.Tile.Y) < 1e-9;

        /// <summary>w가 goal까지 갈 길이 세워진 대차에 막혔으면 치우기 일을 시작한다. 막는 대차가 없거나(다른 것이 막음) 치울 수 없으면 false.</summary>
        bool TryStartClear(GameState s, StepContext ctx, Worker w, GridPos goal)
        {
            if (_noClear || w.Clear != null || w.Fired || HandsFull(w.Task) || w.ClearWait > 0 || !Centered(w)) return false;
            var from = w.Tile;
            w.ClearWait = ctx.Data.Balance.Logistics.ClearRetrySeconds;
            var map = ctx.Map;
            if (!map.IsWalkable(goal) || goal.Equals(from)) return false;
            // 쓰는 사람이 없는 세워진 대차를 무시하고 찾은 길의 첫 대차
            _lifted.Clear();
            foreach (var c in s.Carts)
            {
                if (c.ReservedBy >= 0) continue;
                var p = Logistics.CartPos(ctx, c);
                if (p.HasValue && map.IsCartBlocked(p.Value)) { map.SetCart(p.Value, false); _lifted.Add(p.Value); }
            }
            bool ok = ctx.PathFinder.FindPath(from, goal, _route);
            foreach (var p in _lifted) map.SetCart(p, true);
            if (!ok) return false;
            int idx = -1;
            for (int i = 0; i < _route.Count && idx < 0; i++) if (map.IsCartBlocked(_route[i])) idx = i;
            if (idx < 0 || idx + 1 >= _route.Count) return false;
            var home = _route[idx];
            Cart blocker = null;
            foreach (var c in s.Carts)
            {
                var p = Logistics.CartPos(ctx, c);
                if (p.HasValue && p.Value.Equals(home)) blocker = c;
            }
            if (blocker == null) return false;

            bool towing = w.TowCart >= 0;
            if (towing && (OtherWorkerOn(s, w, w.TrailFrom) || w.TrailFrom.Equals(from) || !map.IsWalkable(w.TrailFrom))) return false;
            var near = idx > 0 ? _route[idx - 1] : from;
            if (towing)
                for (int i = 0; i < idx; i++)
                    if (_route[i].Equals(w.TrailFrom))
                    {
                        // 끌던 대차가 막는 대차 쪽에 있다: 먼저 대차와 엇갈려 막는 대차 앞까지 간다 (거기서 다시 찾는다)
                        w.Path.Clear();
                        for (int k = 0; k < idx; k++) w.Path.Add(_route[k]);
                        w.State = WorkerState.Hauling;
                        return true;
                    }
            int n = map.Width * map.Height;
            if (_clearDist.Length < n) _clearDist = new int[n];

            // 치울 칸: 막는 대차를 잡은 자리(near)에서 가까운 빈 바닥. 열려는 길·작업 자리·자리·사람이 선 칸은 빼고, 세워도 작업 자리들이 이어져야 한다
            map.SetCart(home, false);
            if (towing) map.SetCart(w.TrailFrom, true);
            Logistics.DistanceMap(map, near, _clearDist);
            if (towing) map.SetCart(w.TrailFrom, false);
            GridPos dest = default;
            int best = int.MaxValue;
            for (int y = 0; y < map.Height; y++)
                for (int x = 0; x < map.Width; x++)
                {
                    int d = _clearDist[y * map.Width + x];
                    if (d == int.MaxValue || d == 0 || d >= best) continue;
                    var p = new GridPos(x, y);
                    if (p.Equals(from) || (towing && p.Equals(w.TrailFrom)) || _route.Contains(p) || OtherWorkerOn(s, w, p) || !Logistics.IsFreeFloor(s, ctx, p)) continue;
                    best = d;
                    dest = p;
                }
            if (best == int.MaxValue) { map.SetCart(home, true); return false; }

            // 되돌려 놓을 수 있는지 미리 본다. 끌던 대차가 있으면 막던 칸을 지나 대차를 잠시 세울 곳(길 위)을 찾는다
            var far = _route[idx + 1];
            bool restore = !towing;
            GridPos pass = far;
            if (towing)
                for (int k = idx + 2; k + 1 < _route.Count && !restore; k++)
                {
                    if (!map.IsWalkable(_route[k]) || !map.IsWalkable(_route[k + 1])) break;
                    map.SetCart(_route[k], true);
                    map.SetCart(dest, true);
                    Logistics.DistanceMap(map, _route[k + 1], _clearDist);
                    bool reach = false;
                    for (int d = 0; d < 4; d++)
                    {
                        var q = new GridPos(dest.X + CX[d], dest.Y + CY[d]);
                        if (map.IsWalkable(q) && _clearDist[q.Y * map.Width + q.X] != int.MaxValue) reach = true;
                    }
                    if (_clearDist[far.Y * map.Width + far.X] == int.MaxValue) reach = false;
                    map.SetCart(_route[k], false);
                    map.SetCart(dest, false);
                    if (!reach) continue;
                    restore = true;
                    pass = _route[k + 1];
                }
            map.SetCart(home, true);

            var j = new ClearJob
            {
                Id = s.NextTaskId++, CartId = blocker.Id, HomeSpot = blocker.SpotId, Home = home, Dest = dest, Near = near, Far = far, PassTile = pass, Restore = restore,
                SavedTarget = w.TargetSpot, SavedHasTarget = w.HasTargetSpot, SavedHaulDest = w.HaulDest, SavedHasHaulDest = w.HasHaulDest,
                Phase = ClearPhase.WalkToBlocker,
            };
            blocker.ReservedBy = j.Id;
            if (towing)
            {
                // 끌던 대차는 제자리에 세운다
                j.OwnCart = w.TowCart;
                j.OwnTile = w.TrailFrom;
                Logistics.ParkCart(s, ctx, s.Cart(j.OwnCart), j.OwnTile);
            }
            w.Clear = j;
            w.HasTowNext = false;
            w.TowHold = 0;
            w.TowWait = 0;
            if (w.Task == null) w.TargetStation = null;
            PathTo(ctx, w, near);
            return true;
        }

        void RunClear(GameState s, StepContext ctx, Worker w)
        {
            var j = w.Clear;
            var c = s.Cart(j.CartId);
            double attach = ctx.Data.Balance.Logistics.CartAttachSeconds;
            j.Stuck += ctx.Dt; // 걷는 동안은 Move 뒤 위치가 바뀌므로 아래에서 0으로 되돌린다
            if (w.Path.Count > 0 && w.TowWait <= 0) j.Stuck = 0;
            if (c == null || j.Stuck > ctx.Data.Balance.Logistics.ClearStuckSeconds) { AbortClear(s, ctx, w); return; }
            switch (j.Phase)
            {
                case ClearPhase.WalkToBlocker:
                    if (c.HaulerId >= 0 || c.ReservedBy != j.Id) { AbortClear(s, ctx, w); return; }
                    if (!ClearWalk(ctx, w, j.Near)) return;
                    Face(w, j.Home);
                    NextClear(w, ClearPhase.AttachBlocker, attach);
                    return;
                case ClearPhase.AttachBlocker:
                    if (!ClearAttach(s, ctx, w, c)) return;
                    NextClear(w, ClearPhase.HaulAway, 0);
                    if (!ClearHaul(ctx, w, j.Dest, null)) AbortClear(s, ctx, w);
                    return;
                case ClearPhase.HaulAway:
                    if (!ClearHauled(s, ctx, w, j.Dest, null)) return;
                    Logistics.ParkCart(s, ctx, c, j.Dest);
                    j.Attached = -1;
                    NextClear(w, j.OwnCart >= 0 ? ClearPhase.WalkToOwn : ClearPhase.WalkBack, 0);
                    ClearGrab(s, ctx, w, j.OwnCart >= 0 ? j.OwnTile : j.Dest, j.Home);
                    return;
                case ClearPhase.WalkToOwn:
                case ClearPhase.ReturnToOwn:
                    if (!ClearAt(s, ctx, w, j.OwnTile, j.SavedTarget)) return;
                    Face(w, j.OwnTile);
                    NextClear(w, j.Phase == ClearPhase.WalkToOwn ? ClearPhase.AttachOwn : ClearPhase.ReattachOwn, attach);
                    return;
                case ClearPhase.AttachOwn:
                {
                    var own = s.Cart(j.OwnCart);
                    if (own == null) { EndClear(s, ctx, w); return; }
                    if (!ClearAttach(s, ctx, w, own)) return;
                    if (!j.Restore)
                    {
                        // 바로 되돌릴 수 없다: 되돌리기 지시를 남기고 하던 일을 이어 간다
                        LeaveReturnOrder(s, c, j.Home);
                        EndClear(s, ctx, w);
                        return;
                    }
                    NextClear(w, ClearPhase.Pass, 0);
                    HaulStand(s, ctx, w, j.PassTile);
                    return;
                }
                case ClearPhase.Pass:
                    if (!Arrived(w) || !w.Tile.Equals(j.PassTile)) { if (w.Path.Count == 0) HaulStand(s, ctx, w, j.PassTile); return; }
                    if (OtherWorkerOn(s, w, w.TrailFrom)) return;
                    j.OwnTile = w.TrailFrom;
                    Logistics.ParkCart(s, ctx, s.Cart(j.OwnCart), j.OwnTile);
                    j.Attached = -1;
                    NextClear(w, ClearPhase.WalkBack, 0);
                    ClearGrab(s, ctx, w, j.Dest, j.Home);
                    return;
                case ClearPhase.WalkBack:
                    if (!ClearAt(s, ctx, w, j.Dest, j.Home)) return;
                    Face(w, j.Dest);
                    NextClear(w, ClearPhase.AttachBack, attach);
                    return;
                case ClearPhase.AttachBack:
                    if (!ClearAttach(s, ctx, w, c)) return;
                    NextClear(w, ClearPhase.HaulHome, 0);
                    if (!ClearHaul(ctx, w, j.Home, j.Far)) AbortClear(s, ctx, w);
                    return;
                case ClearPhase.HaulHome:
                    if (!ClearHauled(s, ctx, w, j.Home, j.Far)) return;
                    if (j.HomeSpot != null && s.CartAt(j.HomeSpot) == null) Logistics.Detach(s, ctx, c, j.HomeSpot);
                    else Logistics.ParkCart(s, ctx, c, j.Home);
                    j.Attached = -1;
                    if (j.OwnCart < 0) { EndClear(s, ctx, w); return; }
                    NextClear(w, ClearPhase.ReturnToOwn, 0);
                    ClearGrab(s, ctx, w, j.OwnTile, j.SavedHasHaulDest ? j.SavedHaulDest : j.SavedTarget);
                    return;
                case ClearPhase.ReattachOwn:
                {
                    var own = s.Cart(j.OwnCart);
                    if (own != null && !ClearAttach(s, ctx, w, own)) return;
                    EndClear(s, ctx, w);
                    return;
                }
            }
        }

        static void NextClear(Worker w, ClearPhase phase, double seconds)
        {
            w.Clear.Phase = phase;
            w.Clear.Remaining = seconds;
            w.Clear.Stuck = 0;
            if (seconds > 0) w.State = WorkerState.Handling;
        }

        /// <summary>p 칸으로 걸어간다. 도착했으면 true.</summary>
        bool ClearWalk(StepContext ctx, Worker w, GridPos p)
        {
            if (Arrived(w) && w.Tile.Equals(p)) return true;
            if (w.Path.Count == 0) PathTo(ctx, w, p);
            return false;
        }

        /// <summary>대차 칸 obj 옆 칸(next로 가기 좋은 쪽)으로 걸어가기 시작한다.</summary>
        void ClearGrab(GameState s, StepContext ctx, Worker w, GridPos obj, GridPos next) => PathTo(ctx, w, Logistics.GrabTile(s, ctx, w.Tile, obj, next));

        /// <summary>대차 칸 obj 옆 칸에 닿았으면 true. 아니면 계속 걸어간다.</summary>
        bool ClearAt(GameState s, StepContext ctx, Worker w, GridPos obj, GridPos next)
        {
            if (Arrived(w) && Logistics.Adjacent(w.Tile, obj)) return true;
            if (w.Path.Count == 0) ClearGrab(s, ctx, w, obj, next);
            return false;
        }

        /// <summary>붙으려는 대차의 다른 옆 칸으로 옮겨 선다 (선 칸을 다른 끌려가는 대차가 차지해 오래 막혔을 때).</summary>
        void ClearSidestep(GameState s, StepContext ctx, Worker w, Cart c)
        {
            var pos = Logistics.CartPos(ctx, c);
            if (pos == null) return;
            for (int d = 0; d < 4; d++)
            {
                var p = new GridPos(pos.Value.X + CX[d], pos.Value.Y + CY[d]);
                if (!ctx.Map.IsWalkable(p) || p.Equals(w.Tile) || Logistics.TowerOn(s, w, p) != null || !ctx.PathFinder.FindPath(w.Tile, p, _probe)) continue;
                PathTo(ctx, w, p);
                return;
            }
        }

        bool ClearAttach(GameState s, StepContext ctx, Worker w, Cart c)
        {
            var j = w.Clear;
            j.Remaining -= ctx.Dt;
            if (j.Remaining > 1e-9 || w.Path.Count > 0 || !Centered(w) || c.HaulerId >= 0) return false;
            if (Logistics.TowerOn(s, w, w.Tile) != null)
            {
                if (j.Stuck >= ctx.Data.Balance.Logistics.TowWaitSeconds) ClearSidestep(s, ctx, w, c);
                return false;
            }
            Logistics.Attach(s, ctx, c, w);
            j.Attached = c.Id;
            return true;
        }

        /// <summary>끄는 대차를 dest 칸에 넣는 길을 만든다. end가 있으면 직원은 넣은 뒤 그 칸(dest의 이웃)에 선다 (필요하면 대차와 엇갈려 돌아 나온다).</summary>
        bool ClearHaul(StepContext ctx, Worker w, GridPos dest, GridPos? end)
        {
            if (!ctx.Map.IsWalkable(dest)) return false;
            var from = w.Tile;
            var cart = w.TrailFrom;
            bool tmp = !cart.Equals(dest) && ctx.Map.IsWalkable(cart);
            if (tmp) ctx.Map.SetCart(cart, true);
            bool ok = ctx.PathFinder.FindPath(from, dest, _path);
            if (tmp) ctx.Map.SetCart(cart, false);
            if (!ok && !ctx.PathFinder.FindPath(from, dest, _path)) return false;
            var prev = _path.Count >= 2 ? _path[_path.Count - 2] : _path.Count == 1 ? from : cart;
            var stand = end ?? PickClearEnd(ctx, dest, prev);
            w.Path.Clear();
            w.Path.AddRange(_path);
            w.Path.Add(stand);
            w.TargetSpot = stand;
            w.HasTargetSpot = true;
            w.HasHaulDest = false;
            w.State = WorkerState.Hauling;
            return true;
        }

        /// <summary>대차를 dest에 넣고 설 칸: 곧장 나아간 칸에서 들어온 칸으로 (dest가 막혀도) 돌아갈 수 있으면 그 칸, 아니면 들어온 칸.</summary>
        GridPos PickClearEnd(StepContext ctx, GridPos dest, GridPos prev)
        {
            var straight = new GridPos(dest.X * 2 - prev.X, dest.Y * 2 - prev.Y);
            if (!ctx.Map.IsWalkable(straight)) return prev;
            ctx.Map.SetCart(dest, true);
            bool back = ctx.PathFinder.FindPath(straight, prev, _probe);
            ctx.Map.SetCart(dest, false);
            return back ? straight : prev;
        }

        /// <summary>끄는 대차가 dest 칸에 들어갔고 놓아도 되면 true. 길이 끊겼으면 다시 찾는다.</summary>
        bool ClearHauled(GameState s, StepContext ctx, Worker w, GridPos dest, GridPos? end)
        {
            if (w.Path.Count > 0 || !Centered(w)) return false;
            if (w.TrailFrom.Equals(dest) && w.Tile.Equals(w.TrailTo) && (end == null || w.Tile.Equals(end.Value))) return CanSetCart(s, ctx, w, dest);
            ClearHaul(ctx, w, dest, end);
            return false;
        }

        static void LeaveReturnOrder(GameState s, Cart c, GridPos home)
        {
            if (s.CartOrderFor(c.Id) != null) return; // 플레이어가 그 대차를 옮기라고 했으면 그쪽이 먼저
            s.CartOrders.Add(new CartOrder { CartId = c.Id, Target = home, Auto = true });
        }

        /// <summary>치우기를 그만둔다: 잡고 있던 대차는 제자리에 세우고 되돌리기 지시를 남긴 뒤, 끌던 대차가 있으면 다시 잡으러 간다.</summary>
        void AbortClear(GameState s, StepContext ctx, Worker w)
        {
            var j = w.Clear;
            j.Stuck = 0;
            var c = s.Cart(j.CartId);
            if (j.Attached >= 0)
            {
                if (!Centered(w) || OtherWorkerOn(s, w, w.TrailFrom)) { StopAtNearestTile(w); return; }
                if (j.Attached == j.OwnCart) { EndClear(s, ctx, w); return; }
                Logistics.ParkCart(s, ctx, s.Cart(j.Attached), w.TrailFrom);
                j.Attached = -1;
            }
            if (c != null)
            {
                if (c.ReservedBy == j.Id) c.ReservedBy = -1;
                var p = Logistics.CartPos(ctx, c);
                if (p.HasValue && !p.Value.Equals(j.Home)) LeaveReturnOrder(s, c, j.Home);
            }
            j.Restore = false;
            if (j.OwnCart >= 0) { NextClear(w, ClearPhase.ReturnToOwn, 0); ClearGrab(s, ctx, w, j.OwnTile, j.SavedTarget); return; }
            EndClear(s, ctx, w);
        }

        /// <summary>치우기를 마치고 하던 일로 돌아간다.</summary>
        static void EndClear(GameState s, StepContext ctx, Worker w)
        {
            var j = w.Clear;
            var c = s.Cart(j.CartId);
            if (c != null && c.ReservedBy == j.Id) c.ReservedBy = -1;
            w.Clear = null;
            w.Path.Clear();
            w.TowHold = 0;
            if (w.Task == null)
            {
                w.HasTargetSpot = false;
                w.TargetStation = null;
                w.State = WorkerState.Idle;
                w.DecisionTimer = 0;
                return;
            }
            w.TargetSpot = j.SavedTarget;
            w.HasTargetSpot = j.SavedHasTarget;
            w.HaulDest = j.SavedHaulDest;
            w.HasHaulDest = j.SavedHasHaulDest;
            w.State = w.TowCart >= 0 ? WorkerState.Hauling : WorkerState.Walking;
        }
    }
}
