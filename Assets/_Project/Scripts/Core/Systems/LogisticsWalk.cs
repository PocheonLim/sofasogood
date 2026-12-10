using System.Collections.Generic;
using SofaSoGood.Core.Data;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Path;
using SofaSoGood.Core.Sim;

namespace SofaSoGood.Core.Systems
{
    /// <summary>세워진 대차와 걷기 맵 (M1.9R): 자리·바닥에 세워진 대차 칸은 걸을 수 없다. 끌고 가는 대차는 막지 않는다.</summary>
    public static partial class Logistics
    {
        static readonly Queue<int> _bfs = new Queue<int>();
        static bool[] _seen = new bool[0];

        static int[] _distA = new int[0];
        static int[] _distP = new int[0];
        static int[] _distB = new int[0];

        /// <summary>start에서 각 칸까지 걸음 수 (BFS, 4방향). start 칸은 걸을 수 없어도 출발점으로 친다. 못 가는 칸은 int.MaxValue.</summary>
        public static void DistanceMap(GridMap map, GridPos start, int[] dist)
        {
            int w = map.Width, n = map.Width * map.Height;
            for (int i = 0; i < n; i++) dist[i] = int.MaxValue;
            if (!map.InBounds(start.X, start.Y)) return;
            _bfs.Clear();
            int s0 = start.Y * w + start.X;
            dist[s0] = 0;
            _bfs.Enqueue(s0);
            while (_bfs.Count > 0)
            {
                int cur = _bfs.Dequeue();
                int cx = cur % w, cy = cur / w;
                for (int d = 0; d < 4; d++)
                {
                    int nx = cx + DX[d], ny = cy + DY[d];
                    if (!map.IsWalkable(nx, ny)) continue;
                    int ni = ny * w + nx;
                    if (dist[ni] != int.MaxValue) continue;
                    dist[ni] = dist[cur] + 1;
                    _bfs.Enqueue(ni);
                }
            }
        }

        /// <summary>
        /// 물건(대차·들 물건) obj를 잡을 이웃 칸 (M1.10R): (from → 그 칸) + (그 칸 → next) 걸음 수 합이 가장 짧은 칸.
        /// 같으면 from에서 가까운 칸, 그다음 물건이 없는 칸. 갈 수 있는 이웃이 없으면 Approach와 같다.
        /// </summary>
        public static GridPos GrabTile(GameState s, StepContext ctx, GridPos from, GridPos obj, GridPos next)
        {
            var map = ctx.Map;
            int n = map.Width * map.Height;
            if (_distA.Length < n) { _distA = new int[n]; _distB = new int[n]; }
            DistanceMap(map, from, _distA);
            DistanceMap(map, next, _distB);
            GridPos best = default;
            long bestCost = long.MaxValue;
            bool found = false;
            for (int d = 0; d < 4; d++)
            {
                var p = new GridPos(obj.X + DX[d], obj.Y + DY[d]);
                if (!map.IsWalkable(p) && !p.Equals(from)) continue;
                int i = p.Y * map.Width + p.X;
                int a = _distA[i], b = p.Equals(next) ? 0 : _distB[i];
                if (a == int.MaxValue || b == int.MaxValue) continue;
                long cost = ((long)(a + b) * 1000 + a) * 2 + (TileBusy(s, ctx, p) ? 1 : 0);
                if (ClaimedByOther(s, p, from)) cost += 1L << 40; // 다른 직원이 가려는 칸은 다른 칸이 없을 때만 (두 사람이 한 칸에 서지 않게)
                if (cost < bestCost) { bestCost = cost; best = p; found = true; }
            }
            return found ? best : Approach(s, ctx, from, obj);
        }

        /// <summary>from에 있지 않은 다른 직원이 p를 목표 칸으로 잡고 있는지.</summary>
        static bool ClaimedByOther(GameState s, GridPos p, GridPos from)
        {
            for (int i = 0; i < s.Workers.Count; i++)
            {
                var o = s.Workers[i];
                if (o.HasTargetSpot && o.TargetSpot.Equals(p) && !o.Tile.Equals(from)) return true;
            }
            return false;
        }

        /// <summary>
        /// 대차를 dest 칸에 넣으려고 dest를 지나 한 칸 더 갈 칸: prev(dest 직전 칸)에서 곧장 나아가는 칸이 먼저,
        /// 그다음 걸을 수 있는 다른 이웃(물건 자리·작업자 자리가 아닌 칸 먼저). 갈 데가 없으면 prev (대차와 엇갈려 돌아 나온다).
        /// </summary>
        public static GridPos BeyondTile(GameState s, StepContext ctx, GridPos dest, GridPos prev)
        {
            var map = ctx.Map;
            var straight = new GridPos(dest.X + (dest.X - prev.X), dest.Y + (dest.Y - prev.Y));
            if (!straight.Equals(dest) && map.IsWalkable(straight)) return straight;
            GridPos best = prev;
            int bestCost = int.MaxValue;
            for (int d = 0; d < 4; d++)
            {
                var p = new GridPos(dest.X + DX[d], dest.Y + DY[d]);
                if (p.Equals(prev) || !map.IsWalkable(p)) continue;
                int cost = (TileBusy(s, ctx, p) ? 2 : 0) + (ctx.Spots.At(p) != null ? 1 : 0);
                if (cost < bestCost) { bestCost = cost; best = p; }
            }
            return best;
        }

        /// <summary>
        /// 찬 대차를 잡은 채 세워 둔 빈 대차(park)를 옆 완료 자리(src)로 밀어 넣으러 설 칸: park의 이웃 중 src가 아니고,
        /// 찬 대차가 아직 src에 있으면 지금 칸도 아닌 칸 (한 칸은 움직여야 찬 대차가 src에서 빠진다). (지금 → 칸) + (칸 → home)이 가장 짧은 칸.
        /// </summary>
        public static GridPos PushTile(GameState s, StepContext ctx, Worker w, GridPos park, GridPos src, GridPos home)
        {
            var map = ctx.Map;
            int n = map.Width * map.Height;
            if (_distA.Length < n) { _distA = new int[n]; _distB = new int[n]; }
            DistanceMap(map, w.Tile, _distA);
            DistanceMap(map, home, _distB);
            GridPos best = Approach(s, ctx, w.Tile, park);
            long bestCost = long.MaxValue;
            for (int d = 0; d < 4; d++)
            {
                var p = new GridPos(park.X + DX[d], park.Y + DY[d]);
                if (p.Equals(src) || !map.IsWalkable(p)) continue;
                if (p.Equals(w.Tile) && w.TrailFrom.Equals(src)) continue;
                int i = p.Y * map.Width + p.X;
                int a = _distA[i], b = p.Equals(home) ? 0 : _distB[i];
                if (a == int.MaxValue || b == int.MaxValue) continue;
                long cost = (long)(a + b) * 1000 + a;
                if (cost < bestCost) { bestCost = cost; best = p; }
            }
            return best;
        }

        /// <summary>끌려가는 대차의 그림 위치 (타일 좌표): 직원이 TrailTo에서 멀어진 만큼 TrailFrom → TrailTo로.</summary>
        public static void HauledCartPos(Worker w, out double x, out double y)
        {
            double p = System.Math.Abs(w.X - w.TrailTo.X) + System.Math.Abs(w.Y - w.TrailTo.Y);
            if (p > 1) p = 1;
            x = w.TrailFrom.X + (w.TrailTo.X - w.TrailFrom.X) * p;
            y = w.TrailFrom.Y + (w.TrailTo.Y - w.TrailFrom.Y) * p;
        }

        /// <summary>대차가 지금 서 있는 칸의 막힘 표시를 바꾼다 (끌려가는 중이면 아무것도 안 한다).</summary>
        static void SetCartTile(StepContext ctx, Cart c, bool blocked)
        {
            if (ctx.Map == null || c.HaulerId >= 0) return;
            var p = CartPos(ctx, c);
            if (p.HasValue) ctx.Map.SetCart(p.Value, blocked);
        }

        /// <summary>세워 둔 대차를 바로 옆 자리(spotId)로 밀어 넣는다 (역할 고정 맞바꿈: 찬 대차를 잡은 채 빈 대차를 완료 자리로).</summary>
        public static void Slide(GameState s, StepContext ctx, Cart c, string spotId)
        {
            SetCartTile(ctx, c, false);
            c.Parked = false;
            c.SpotId = spotId;
            c.HaulerId = -1;
            SetCartTile(ctx, c, true);
            ProductionOps.NoteProgress(s);
            ctx.Events.Emit(new CartDetached(c.Id, spotId));
        }

        /// <summary>
        /// 모든 대차 위치와 물건(파렛트·조립 완료품·바닥 더미) 위치로 걷기 맵의 동적 칸을 다시 채운다 (매 스텝 시작, 세이브 불러오기·디버그 배치 뒤에도 맞게).
        /// </summary>
        public static void RefreshCartBlocks(GameState s, StepContext ctx)
        {
            if (ctx.Map == null) return;
            ctx.Map.ClearCarts();
            for (int i = 0; i < s.Carts.Count; i++) SetCartTile(ctx, s.Carts[i], true);
            RefreshObjectBlocks(s, ctx);
        }

        /// <summary>물건이 놓인 칸(파렛트·조립 완료품을 내려놓은 자리·출고 바닥 더미)을 걷기 불가로 다시 채운다 (M1 침대 공장: 물건은 장애물).</summary>
        public static void RefreshObjectBlocks(GameState s, StepContext ctx)
        {
            if (ctx.Map == null) return;
            ctx.Map.ClearObjects();
            for (int i = 0; i < s.Pallets.Count; i++)
            {
                var sp = ctx.Spots.Get(s.Pallets[i].SpotId);
                if (sp != null && s.Pallets[i].Items.Count > 0) ctx.Map.SetObject(sp.Pos, true);
            }
            for (int i = 0; i < s.DropSlots.Count; i++)
            {
                var sp = ctx.Spots.Get(s.DropSlots[i].SpotId);
                if (sp != null && !s.DropSlots[i].IsEmpty) ctx.Map.SetObject(sp.Pos, true);
            }
            for (int i = 0; i < s.FloorStacks.Count; i++)
            {
                var sp = ctx.Spots.Get(s.FloorStacks[i].SpotId);
                if (sp != null && s.FloorStacks[i].Items.Count > 0) ctx.Map.SetObject(sp.Pos, true);
            }
        }

        /// <summary>
        /// 작업 자리(작업자 자리, 하역·출고·상차 작업 칸)가 모두 서로 이어져 있고, 모든 물건 자리(대차·파렛트·내려놓는 자리·출고 칸)에
        /// 다가설 이웃 칸(파렛트는 대각선 이웃도)이 하나 이상 이어져 있는지. extra가 있으면 그 칸도 막힌 것으로 본다 (대차를 세워도 되는지 미리 볼 때).
        /// </summary>
        public static bool KeyTilesConnected(GameState s, StepContext ctx, GridPos? extra = null)
        {
            var map = ctx.Map;
            var f = ctx.Factory;
            int w = map.Width, n = map.Width * map.Height;
            if (_seen.Length < n) _seen = new bool[n];
            System.Array.Clear(_seen, 0, n);
            bool Open(int x, int y) => map.IsWalkable(x, y) && !(extra.HasValue && extra.Value.X == x && extra.Value.Y == y);
            GridPos start = default;
            bool found = false;
            foreach (var st in f.Stations)
                foreach (var op in st.OperatorSpots)
                    if (!found && Open(op.X, op.Y)) { start = op; found = true; }
            if (!found) return false;
            _bfs.Clear();
            _bfs.Enqueue(start.Y * w + start.X);
            _seen[start.Y * w + start.X] = true;
            while (_bfs.Count > 0)
            {
                int cur = _bfs.Dequeue();
                int cx = cur % w, cy = cur / w;
                for (int d = 0; d < 4; d++)
                {
                    int nx = cx + DX[d], ny = cy + DY[d];
                    if (!Open(nx, ny)) continue;
                    int ni = ny * w + nx;
                    if (_seen[ni]) continue;
                    _seen[ni] = true;
                    _bfs.Enqueue(ni);
                }
            }
            bool Reached(GridPos p) => map.InBounds(p.X, p.Y) && _seen[p.Y * w + p.X];
            foreach (var st in f.Stations)
                foreach (var op in st.OperatorSpots) if (!Reached(op)) return false;
            if (!AllReached(f.MaterialIn.WorkSpots, Reached) || !AllReached(f.Outbound.WorkSpots, Reached)) return false;
            if (f.DockOut != null && !AllReached(f.DockOut.WorkSpots, Reached)) return false;
            var all = ctx.Spots.All;
            for (int i = 0; i < all.Count; i++)
            {
                var p = all[i].Pos;
                bool ok = false;
                for (int d = 0; d < 4 && !ok; d++) ok = Reached(new GridPos(p.X + DX[d], p.Y + DY[d]));
                // 파렛트는 대각선으로 붙어도 자재를 싣고 내린다 (M1 침대 공장)
                if (!ok && all[i].Kind == SpotKind.Pallet)
                    for (int dx = -1; dx <= 1 && !ok; dx += 2)
                        for (int dy = -1; dy <= 1 && !ok; dy += 2) ok = Reached(new GridPos(p.X + dx, p.Y + dy));
                if (!ok) return false;
            }
            return true;
        }

        static bool AllReached(GridPos[] tiles, System.Func<GridPos, bool> reached)
        {
            if (tiles == null) return true;
            foreach (var t in tiles) if (!reached(t)) return false;
            return true;
        }
    }
}
