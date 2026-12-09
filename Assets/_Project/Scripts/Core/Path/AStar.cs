using System.Collections.Generic;
using SofaSoGood.Core.Data;

namespace SofaSoGood.Core.Path
{
    /// <summary>4방향 그리드 A*. 같은 입력이면 항상 같은 경로를 낸다 (동점은 삽입 순서로 정한다).</summary>
    public sealed class AStar
    {
        static readonly GridPos[] Dirs = { new GridPos(1, 0), new GridPos(0, 1), new GridPos(-1, 0), new GridPos(0, -1) };

        readonly GridMap _map;
        readonly int[] _g;
        readonly int[] _parent;
        readonly bool[] _closed;
        readonly List<(int f, int h, int order, int idx)> _open = new List<(int, int, int, int)>();

        /// <summary>맵에 대한 탐색기를 만든다 (버퍼를 재사용한다).</summary>
        public AStar(GridMap map)
        {
            _map = map;
            int n = map.Width * map.Height;
            _g = new int[n];
            _parent = new int[n];
            _closed = new bool[n];
        }

        static int Manhattan(int ax, int ay, int bx, int by) => System.Math.Abs(ax - bx) + System.Math.Abs(ay - by);

        /// <summary>from → to 경로를 찾아 path에 채운다 (from 제외, to 포함). 못 찾으면 false. from == to면 빈 경로로 true.</summary>
        public bool FindPath(GridPos from, GridPos to, List<GridPos> path)
        {
            path.Clear();
            if (from.Equals(to)) return true;
            if (!_map.InBounds(from.X, from.Y) || !_map.IsWalkable(to)) return false;
            int w = _map.Width;
            for (int i = 0; i < _g.Length; i++) { _g[i] = int.MaxValue; _parent[i] = -1; _closed[i] = false; }
            _open.Clear();
            int order = 0;
            int start = from.Y * w + from.X, goal = to.Y * w + to.X;
            _g[start] = 0;
            int h0 = Manhattan(from.X, from.Y, to.X, to.Y);
            _open.Add((h0, h0, order++, start));
            while (_open.Count > 0)
            {
                // 작은 맵이라 선형 탐색으로 최소 f를 고른다 (f, h, order 순)
                int best = 0;
                for (int i = 1; i < _open.Count; i++)
                {
                    var a = _open[i];
                    var b = _open[best];
                    if (a.f < b.f || (a.f == b.f && (a.h < b.h || (a.h == b.h && a.order < b.order)))) best = i;
                }
                int cur = _open[best].idx;
                _open.RemoveAt(best);
                if (_closed[cur]) continue;
                _closed[cur] = true;
                if (cur == goal) break;
                int cx = cur % w, cy = cur / w;
                foreach (var d in Dirs)
                {
                    int nx = cx + d.X, ny = cy + d.Y;
                    if (!_map.IsWalkable(nx, ny)) continue;
                    int ni = ny * w + nx;
                    if (_closed[ni]) continue;
                    int ng = _g[cur] + 1;
                    if (ng >= _g[ni]) continue;
                    _g[ni] = ng;
                    _parent[ni] = cur;
                    int h = Manhattan(nx, ny, to.X, to.Y);
                    _open.Add((ng + h, h, order++, ni));
                }
            }
            if (_parent[goal] < 0) return false;
            for (int i = goal; i != start; i = _parent[i]) path.Add(new GridPos(i % w, i / w));
            path.Reverse();
            return true;
        }
    }
}
