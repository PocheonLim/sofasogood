using System.Collections.Generic;
using SofaSoGood.Core.Data;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Sim;

namespace SofaSoGood.Core.Systems
{
    /// <summary>세워진 대차와 걷기 맵 (M1.9R): 자리·바닥에 세워진 대차 칸은 걸을 수 없다. 끌고 가는 대차는 막지 않는다.</summary>
    public static partial class Logistics
    {
        static readonly Queue<int> _bfs = new Queue<int>();
        static bool[] _seen = new bool[0];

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

        /// <summary>모든 대차 위치로 걷기 맵의 대차 칸을 다시 채운다 (세이브 불러오기·디버그 배치 뒤에도 맞게).</summary>
        public static void RefreshCartBlocks(GameState s, StepContext ctx)
        {
            if (ctx.Map == null) return;
            ctx.Map.ClearCarts();
            for (int i = 0; i < s.Carts.Count; i++) SetCartTile(ctx, s.Carts[i], true);
        }

        /// <summary>
        /// 작업 자리(작업자 자리, 하역·출고·상차 작업 칸)가 모두 서로 이어져 있고, 모든 물건 자리(대차·파렛트·내려놓는 자리·출고 칸)에
        /// 다가설 이웃 칸이 하나 이상 이어져 있는지. extra가 있으면 그 칸도 막힌 것으로 본다 (대차를 세워도 되는지 미리 볼 때).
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
