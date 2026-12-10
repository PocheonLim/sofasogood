using System;
using SofaSoGood.Core.Data;

namespace SofaSoGood.Core.Path
{
    /// <summary>
    /// 공장 걷기 맵. 기계·작업대와 벽이 차지한 칸(고정), 세워진 대차가 있는 칸(동적, M1.9R),
    /// 물건이 놓인 칸(자재 파렛트·조립 완료품·바닥 더미, 동적, M1 침대 공장)은 걸을 수 없다.
    /// </summary>
    public sealed class GridMap
    {
        readonly bool[] _blocked;
        readonly bool[] _cart;
        readonly bool[] _obj;

        /// <summary>가로 칸 수.</summary>
        public int Width { get; }

        /// <summary>세로 칸 수.</summary>
        public int Height { get; }

        /// <summary>빈 맵을 만든다.</summary>
        public GridMap(int width, int height)
        {
            Width = width;
            Height = height;
            _blocked = new bool[width * height];
            _cart = new bool[width * height];
            _obj = new bool[width * height];
        }

        /// <summary>공장 정의로 맵을 만든다.</summary>
        public static GridMap Build(FactoryDef f)
        {
            var m = new GridMap(f.GridW, f.GridH);
            if (f.Stations != null)
                foreach (var st in f.Stations) m.BlockRect(st.Pos, st.Footprint);
            if (f.Walls != null)
                foreach (var w in f.Walls) m.Block(w);
            return m;
        }

        /// <summary>그리드 안인지.</summary>
        public bool InBounds(int x, int y) => x >= 0 && y >= 0 && x < Width && y < Height;

        /// <summary>걸을 수 있는지 (그리드 밖은 false).</summary>
        public bool IsWalkable(int x, int y) => InBounds(x, y) && !_blocked[y * Width + x] && !_cart[y * Width + x] && !_obj[y * Width + x];

        /// <summary>대차와 상관없이 고정으로 걸을 수 있는지 (기계·벽만 본다).</summary>
        public bool IsStaticWalkable(GridPos p) => InBounds(p.X, p.Y) && !_blocked[p.Y * Width + p.X];

        /// <summary>세워진 대차가 막고 있는 칸인지.</summary>
        public bool IsCartBlocked(GridPos p) => InBounds(p.X, p.Y) && _cart[p.Y * Width + p.X];

        /// <summary>세워진 대차 칸 표시를 바꾼다.</summary>
        public void SetCart(GridPos p, bool blocked)
        {
            if (InBounds(p.X, p.Y)) _cart[p.Y * Width + p.X] = blocked;
        }

        /// <summary>물건(파렛트·조립 완료품·바닥 더미)이 놓인 칸 표시를 바꾼다.</summary>
        public void SetObject(GridPos p, bool blocked)
        {
            if (InBounds(p.X, p.Y)) _obj[p.Y * Width + p.X] = blocked;
        }

        /// <summary>물건 칸인지.</summary>
        public bool IsObjectBlocked(GridPos p) => InBounds(p.X, p.Y) && _obj[p.Y * Width + p.X];

        /// <summary>물건 칸 표시를 모두 지운다.</summary>
        public void ClearObjects() => System.Array.Clear(_obj, 0, _obj.Length);

        /// <summary>세워진 대차 칸 표시를 모두 지운다.</summary>
        public void ClearCarts() => System.Array.Clear(_cart, 0, _cart.Length);

        /// <summary>걸을 수 있는지.</summary>
        public bool IsWalkable(GridPos p) => IsWalkable(p.X, p.Y);

        /// <summary>칸을 막는다.</summary>
        public void Block(GridPos p)
        {
            if (InBounds(p.X, p.Y)) _blocked[p.Y * Width + p.X] = true;
        }

        /// <summary>사각형 영역을 막는다.</summary>
        public void BlockRect(GridPos pos, GridPos size)
        {
            for (int x = 0; x < Math.Max(1, size.X); x++)
                for (int y = 0; y < Math.Max(1, size.Y); y++)
                    Block(new GridPos(pos.X + x, pos.Y + y));
        }

        /// <summary>걸을 수 있는 칸 수.</summary>
        public int WalkableCount
        {
            get
            {
                int n = 0;
                for (int i = 0; i < _blocked.Length; i++) if (!_blocked[i]) n++;
                return n;
            }
        }
    }
}
