using UnityEngine;

namespace SofaSoGood.Unity.View
{
    /// <summary>2:1 아이소 타일 좌표 ↔ 월드 좌표 변환 (SPEC 2장). 타일 1개 = 가로 1유닛, 세로 0.5유닛.</summary>
    public static class IsoMapper
    {
        /// <summary>타일 가로 길이(유닛).</summary>
        public const float TileWidth = 1f;

        /// <summary>타일 세로 길이(유닛).</summary>
        public const float TileHeight = 0.5f;

        /// <summary>타일 좌표(실수 가능) → 월드 좌표. 타일 중심이 반환된다.</summary>
        public static Vector2 GridToWorld(float gx, float gy)
        {
            return new Vector2((gx - gy) * (TileWidth * 0.5f), -(gx + gy) * (TileHeight * 0.5f));
        }

        /// <summary>월드 좌표 → 타일 좌표(실수).</summary>
        public static Vector2 WorldToGridF(Vector2 world)
        {
            float a = world.x / (TileWidth * 0.5f);   // gx - gy
            float b = -world.y / (TileHeight * 0.5f); // gx + gy
            return new Vector2((a + b) * 0.5f, (b - a) * 0.5f);
        }

        /// <summary>월드 좌표 → 가장 가까운 타일 좌표 (클릭 판정용).</summary>
        public static Vector2Int WorldToGrid(Vector2 world)
        {
            var g = WorldToGridF(world);
            return new Vector2Int(Mathf.RoundToInt(g.x), Mathf.RoundToInt(g.y));
        }

        /// <summary>gridW × gridH 그리드가 차지하는 월드 사각형 (타일 가장자리 포함).</summary>
        public static Rect GridBounds(int gridW, int gridH)
        {
            var top = GridToWorld(-0.5f, -0.5f);
            var right = GridToWorld(gridW - 0.5f, -0.5f);
            var bottom = GridToWorld(gridW - 0.5f, gridH - 0.5f);
            var left = GridToWorld(-0.5f, gridH - 0.5f);
            return Rect.MinMaxRect(left.x, bottom.y, right.x, top.y);
        }
    }
}
