using System.Collections.Generic;
using SofaSoGood.Core.Data;

namespace SofaSoGood.Core.Path
{
    /// <summary>대차 이동 목표의 종류.</summary>
    public enum CartGoal
    {
        /// <summary>대차가 그 칸에 있다.</summary>
        CartAt,
        /// <summary>직원이 그 칸에 선다 (대차는 옆 칸).</summary>
        WorkerAt,
        /// <summary>직원이 그 칸 옆에 서고, 직원도 대차도 그 칸 위에 있지 않다 (물건 내리기).</summary>
        Beside,
    }

    /// <summary>
    /// 대차 옮기기 탐색 (SPEC 7.3): 상태 (직원 칸, 대차 칸, 잡은 방향)에서 걸음 수와 잡기 바꿈 비용이 가장 작은 길을 찾는다.
    /// 당기기 = 직원이 앞서 걷고 대차가 직원이 떠난 칸으로, 밀기 = 직원이 대차 칸으로 걷고 대차가 그 앞 칸으로 (옆으로 꺾어 밀기 포함).
    /// 14×9 맵이면 상태가 약 천 개라 매번 새로 찾아도 가볍다. 같은 입력이면 항상 같은 길이 나온다.
    /// </summary>
    public sealed class CartPlanner
    {
        /// <summary>한 걸음(대차를 잡고 걷기)의 비용.</summary>
        public const int StepCost = 100;
        /// <summary>꺾기 동점 처리 비용 (걸음 수를 바꾸지 않을 만큼 작다).</summary>
        const int TurnCost = 1;
        /// <summary>직원과 대차가 자리를 맞바꿔 엇갈리는 비용 (다른 길이 없을 때만).</summary>
        const int SwapCost = 1500;

        static readonly int[] DX = { 1, 0, -1, 0 };
        static readonly int[] DY = { 0, 1, 0, -1 };

        readonly GridMap _map;
        readonly int[] _g;
        readonly int[] _parent;
        readonly bool[] _done;
        readonly List<int> _heapKey = new List<int>();
        readonly List<int> _heapNode = new List<int>();

        /// <summary>마지막으로 찾은 길의 비용.</summary>
        public int Cost { get; private set; }
        /// <summary>마지막으로 찾은 길의 출발 상태 (직원 칸).</summary>
        public GridPos StartWorker { get; private set; }
        /// <summary>마지막으로 찾은 길의 도착 상태.</summary>
        public GridPos EndWorker { get; private set; }
        /// <summary>마지막으로 찾은 길의 도착 대차 칸.</summary>
        public GridPos EndCart { get; private set; }

        /// <summary>맵에 대한 탐색기를 만든다 (버퍼를 재사용한다).</summary>
        public CartPlanner(GridMap map)
        {
            _map = map;
            int n = map.Width * map.Height * 4 * 3;
            _g = new int[n];
            _parent = new int[n];
            _done = new bool[n];
        }

        /// <summary>탐색을 새로 시작한다. 이어서 AddStart로 출발 상태를 넣고 Run을 부른다.</summary>
        public void Begin()
        {
            for (int i = 0; i < _g.Length; i++) { _g[i] = int.MaxValue; _parent[i] = -1; _done[i] = false; }
            _heapKey.Clear();
            _heapNode.Clear();
        }

        // 상태 번호 = (직원 칸 × 4 + 대차 방향) × 3 + 잡은 방향 (0 없음, 1 당기기, 2 밀기)
        int Node(int wx, int wy, int dir, int grip) => ((wy * _map.Width + wx) * 4 + dir) * 3 + grip;

        static int DirOf(GridPos from, GridPos to)
        {
            for (int d = 0; d < 4; d++) if (from.X + DX[d] == to.X && from.Y + DY[d] == to.Y) return d;
            return -1;
        }

        /// <summary>출발 상태를 넣는다. 직원과 대차가 붙어 있지 않으면 무시한다.</summary>
        public void AddStart(GridPos worker, GridPos cart, int grip, int cost)
        {
            int d = DirOf(worker, cart);
            if (d < 0 || !_map.InBounds(worker.X, worker.Y)) return;
            int n = Node(worker.X, worker.Y, d, grip);
            if (cost >= _g[n]) return;
            _g[n] = cost;
            _parent[n] = -1;
            Push(cost, n);
        }

        /// <summary>
        /// 목표까지 가장 싼 길을 찾는다. 찾으면 worker·cart에 걸음마다의 직원 칸·대차 칸을 채운다 (출발 상태 제외).
        /// own은 잡은 대차가 서 있던 칸 (막힌 칸으로 치지 않는다). endOk가 있으면 목표에서 직원이 설 수 있는 칸을 제한하고, avoid가 있으면 그 칸에 직원도 대차도 없이 끝나야 한다.
        /// </summary>
        public bool Run(CartGoal goal, GridPos target, GridPos own, int regripCost, int maxCost, List<GridPos> worker, List<GridPos> cart, System.Func<GridPos, bool> endOk = null, GridPos? avoid = null)
        {
            worker?.Clear();
            cart?.Clear();
            int w = _map.Width;
            int found = -1;
            while (_heapNode.Count > 0)
            {
                int cur = Pop();
                if (_done[cur]) continue;
                _done[cur] = true;
                int g = _g[cur];
                if (g >= maxCost) break;
                int grip = cur % 3, dir = cur / 3 % 4, tile = cur / 12;
                int wx = tile % w, wy = tile / w;
                int cx = wx + DX[dir], cy = wy + DY[dir];
                var here = new GridPos(wx, wy);
                if (IsGoal(goal, target, here, new GridPos(cx, cy)) && (endOk == null || endOk(here))
                    && (avoid == null || !(avoid.Value.Equals(here) || avoid.Value.Equals(new GridPos(cx, cy))))) { found = cur; break; }
                for (int d = 0; d < 4; d++)
                {
                    if (d == dir)
                    {
                        // 밀기: 직원이 대차 칸으로, 대차는 그 앞이나 옆 칸으로
                        for (int e = 0; e < 4; e++)
                        {
                            if (e == (dir + 2) % 4) continue;
                            if (!Free(cx + DX[e], cy + DY[e], own)) continue;
                            if (goal == CartGoal.Beside && cx == target.X && cy == target.Y) continue;
                            Relax(cur, g + StepCost + (grip == 1 ? regripCost : 0) + (e == dir ? 0 : TurnCost), Node(cx, cy, e, 2));
                        }
                        // 엇갈리기: 직원과 대차가 자리를 바꾼다 (막다른 곳에서 달리 길이 없을 때)
                        Relax(cur, g + SwapCost, Node(cx, cy, (dir + 2) % 4, 0));
                        continue;
                    }
                    // 당기기: 직원이 다음 칸으로, 대차는 직원이 있던 칸으로
                    int nx = wx + DX[d], ny = wy + DY[d];
                    if (!Free(nx, ny, own)) continue;
                    if (goal == CartGoal.Beside && nx == target.X && ny == target.Y) continue;
                    Relax(cur, g + StepCost + (grip == 2 ? regripCost : 0) + (d == (dir + 2) % 4 ? 0 : TurnCost), Node(nx, ny, (d + 2) % 4, 1));
                }
            }
            if (found < 0) return false;
            Cost = _g[found];
            EndWorker = Tile(found);
            EndCart = CartTile(found);
            int at = found;
            while (_parent[at] >= 0)
            {
                worker?.Add(Tile(at));
                cart?.Add(CartTile(at));
                at = _parent[at];
            }
            StartWorker = Tile(at);
            worker?.Reverse();
            cart?.Reverse();
            return true;
        }

        static bool IsGoal(CartGoal goal, GridPos target, GridPos worker, GridPos cart)
        {
            switch (goal)
            {
                case CartGoal.CartAt: return cart.Equals(target);
                case CartGoal.WorkerAt: return worker.Equals(target);
                default:
                    return !cart.Equals(target) && System.Math.Abs(worker.X - target.X) + System.Math.Abs(worker.Y - target.Y) == 1;
            }
        }

        GridPos Tile(int node) => new GridPos(node / 12 % _map.Width, node / 12 / _map.Width);

        GridPos CartTile(int node)
        {
            var t = Tile(node);
            int d = node / 3 % 4;
            return new GridPos(t.X + DX[d], t.Y + DY[d]);
        }

        bool Free(int x, int y, GridPos own) => _map.IsWalkable(x, y) || (own.X == x && own.Y == y);

        void Relax(int from, int cost, int to)
        {
            if (_done[to] || cost >= _g[to]) return;
            _g[to] = cost;
            _parent[to] = from;
            Push(cost, to);
        }

        static bool Less(int ka, int na, int kb, int nb) => ka < kb || (ka == kb && na < nb);

        void Push(int key, int node)
        {
            _heapKey.Add(key);
            _heapNode.Add(node);
            int i = _heapKey.Count - 1;
            while (i > 0)
            {
                int p = (i - 1) / 2;
                if (!Less(_heapKey[i], _heapNode[i], _heapKey[p], _heapNode[p])) break;
                Swap(i, p);
                i = p;
            }
        }

        int Pop()
        {
            int node = _heapNode[0], last = _heapKey.Count - 1;
            _heapKey[0] = _heapKey[last];
            _heapNode[0] = _heapNode[last];
            _heapKey.RemoveAt(last);
            _heapNode.RemoveAt(last);
            int i = 0;
            while (true)
            {
                int l = i * 2 + 1, r = l + 1, m = i;
                if (l < last && Less(_heapKey[l], _heapNode[l], _heapKey[m], _heapNode[m])) m = l;
                if (r < last && Less(_heapKey[r], _heapNode[r], _heapKey[m], _heapNode[m])) m = r;
                if (m == i) break;
                Swap(i, m);
                i = m;
            }
            return node;
        }

        void Swap(int a, int b)
        {
            (_heapKey[a], _heapKey[b]) = (_heapKey[b], _heapKey[a]);
            (_heapNode[a], _heapNode[b]) = (_heapNode[b], _heapNode[a]);
        }
    }
}
