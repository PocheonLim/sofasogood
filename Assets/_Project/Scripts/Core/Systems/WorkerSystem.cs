using System;
using SofaSoGood.Core.Data;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Sim;

namespace SofaSoGood.Core.Systems
{
    /// <summary>
    /// 직원 판단과 이동 (SPEC 7.3). 판단은 decisionInterval마다, 이동은 매 스텝.
    /// 우선순위: (도크 일 M1.6) → 담당 스테이션 → 겸업 지원 → 담당 자리에서 대기.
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
                w.DecisionTimer -= ctx.Dt;
                if (w.DecisionTimer <= 1e-9)
                {
                    Decide(s, ctx, w);
                    w.DecisionTimer += interval;
                    if (w.DecisionTimer <= 0) w.DecisionTimer = interval;
                }
            }
            for (int i = 0; i < s.Workers.Count; i++) Move(s, ctx, s.Workers[i]);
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

        /// <summary>스테이션의 일감 수: 투입 아이템 + 처리 중 (완료품을 놓을 곳을 기다리는 것은 뺀다).</summary>
        public static int WorkCount(GameState s, SpotTable spots, int index)
        {
            var st = s.Stations[index];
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
                    GoTo(s, ctx, w, f.Stations[cur].Id, w.TargetSpot, true);
                    return;
                }
            }

            // 담당 스테이션
            if (own >= 0 && ownWork > 0)
            {
                var def = f.Stations[own];
                if (FreeSpot(s, def, w, out var spot) || TakeFromHelper(s, def, w, out spot))
                {
                    GoTo(s, ctx, w, def.Id, spot, false);
                    return;
                }
            }

            // 겸업 지원 (담당 없는 직원은 이것만)
            if (s.Multitask && (own < 0 || ownWork == 0))
            {
                int best = -1, bestScore = 0;
                GridPos bestSpot = default;
                for (int i = 0; i < f.Stations.Length; i++)
                {
                    if (i == own) continue;
                    var st = s.Stations[i];
                    int q = WorkCount(s, ctx.Spots, i);
                    if (q < cfg.HelpThreshold) continue;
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
                    GoTo(s, ctx, w, f.Stations[best].Id, bestSpot, true);
                    return;
                }
            }

            // 대기: 담당 자리로 (자리가 차 있으면 그 자리에 서 있지 않는다)
            GoIdle(s, ctx, w);
        }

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
            if (w.Path.Count > 0) w.State = WorkerState.Walking;
            else if (AtSpot(w)) w.State = w.TargetStation != null ? WorkerState.Working : WorkerState.Idle;
            else w.State = WorkerState.Idle;
        }

        static void Move(GameState s, StepContext ctx, Worker w)
        {
            if (w.Path.Count == 0) return;
            double dist = WorkerOps.WalkSpeed(w, ctx.Data.Workers) * ctx.Dt;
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
