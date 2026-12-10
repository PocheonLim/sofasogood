using SofaSoGood.Core.Data;
using SofaSoGood.Core.Model;
using UnityEngine;

namespace SofaSoGood.Unity.View
{
    /// <summary>클릭한 월드 좌표가 어느 스테이션 블록(옆면·윗면 포함) 또는 출고 영역 칸 위인지 찾는다.</summary>
    public static class FactoryPicker
    {
        /// <summary>담당 지정 대상 ID (스테이션 ID 또는 "logistics"). 없으면 null.</summary>
        public static string Pick(FactoryDef f, Vector2 world)
        {
            string best = null;
            float bestDepth = float.MinValue;
            foreach (var st in f.Stations)
                Consider(world, st.Pos, st.Footprint, FactoryView.StationHeightPx, st.Id, ref best, ref bestDepth);
            foreach (var cell in f.Outbound.Cells)
                Consider(world, cell, new GridPos(1, 1), 0, Worker.LogisticsAssignment, ref best, ref bestDepth);
            return best;
        }

        static void Consider(Vector2 world, GridPos pos, GridPos size, int heightPx, string id, ref string best, ref float bestDepth)
        {
            int fx = Mathf.Max(1, size.X), fy = Mathf.Max(1, size.Y);
            float h = heightPx / (float)PlaceholderSprites.PixelsPerUnit;
            // 바닥 높이부터 윗면 높이까지 몇 단계로 내려 보며 발자국 안에 들어오는지 본다
            const int Samples = 8;
            for (int k = 0; k <= Samples; k++)
            {
                var g = IsoMapper.WorldToGridF(world - new Vector2(0, h * k / Samples));
                // 타일 중심이 정수 좌표이므로 ±0.5까지가 그 타일
                if (g.x < pos.X - 0.5f || g.x > pos.X + fx - 0.5f || g.y < pos.Y - 0.5f || g.y > pos.Y + fy - 0.5f) continue;
                float depth = pos.X + pos.Y + fx + fy; // 앞쪽(화면 아래) 블록이 우선
                if (depth > bestDepth)
                {
                    bestDepth = depth;
                    best = id;
                }
                return;
            }
        }
    }
}
