using System;
using SofaSoGood.Core.Data;

namespace SofaSoGood.Core.Path
{
    /// <summary>공장 걷기 맵. 스테이션·창고·자재 더미·벽이 차지한 칸은 걸을 수 없다.</summary>
    public sealed class GridMap
    {
        readonly bool[] _blocked;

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
        }

        /// <summary>공장 정의로 맵을 만든다.</summary>
        public static GridMap Build(FactoryDef f)
        {
            var m = new GridMap(f.GridW, f.GridH);
            if (f.Stations != null)
                foreach (var st in f.Stations) m.BlockRect(st.Pos, st.Footprint);
            if (f.Warehouse != null) m.BlockRect(f.Warehouse.Pos, f.Warehouse.Footprint);
            if (f.MaterialIn != null) m.Block(f.MaterialIn.Pos);
            if (f.Walls != null)
                foreach (var w in f.Walls) m.Block(w);
            return m;
        }

        /// <summary>그리드 안인지.</summary>
        public bool InBounds(int x, int y) => x >= 0 && y >= 0 && x < Width && y < Height;

        /// <summary>걸을 수 있는지 (그리드 밖은 false).</summary>
        public bool IsWalkable(int x, int y) => InBounds(x, y) && !_blocked[y * Width + x];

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
