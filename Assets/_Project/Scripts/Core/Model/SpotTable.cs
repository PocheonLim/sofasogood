using System.Collections.Generic;
using SofaSoGood.Core.Data;

namespace SofaSoGood.Core.Model
{
    /// <summary>자리 종류.</summary>
    public enum SpotKind
    {
        /// <summary>스테이션 투입 대차 자리.</summary>
        StationIn,
        /// <summary>스테이션 완료 대차 자리.</summary>
        StationOut,
        /// <summary>미리 실은 자재 대차 대기 칸.</summary>
        Stage,
        /// <summary>출고 영역 칸 (대차 또는 바닥 더미).</summary>
        Outbound,
        /// <summary>조립 완료 내려놓는 자리.</summary>
        Drop,
        /// <summary>파렛트 자리.</summary>
        Pallet,
    }

    /// <summary>물건을 놓는 칸 하나.</summary>
    public sealed class Spot
    {
        /// <summary>자리 ID (st_cut.in, material.cart, outbound.0 …).</summary>
        public string Id;

        /// <summary>종류.</summary>
        public SpotKind Kind;

        /// <summary>칸 좌표.</summary>
        public GridPos Pos;

        /// <summary>소속 스테이션 인덱스. 없으면 -1.</summary>
        public int StationIndex = -1;

        /// <summary>같은 종류 안의 순번.</summary>
        public int Index;

        /// <summary>자사 모델 재고 칸인지 (종류는 Outbound, 대차를 세우지 않는다, M2).</summary>
        public bool Stock;

        /// <summary>대차를 놓을 수 있는 자리인지.</summary>
        public bool HoldsCart => !Stock && (Kind == SpotKind.StationIn || Kind == SpotKind.StationOut || Kind == SpotKind.Stage || Kind == SpotKind.Outbound);
    }

    /// <summary>factories.json에서 만든 자리 목록과 스테이션별 자리 (게임 중 바뀌지 않는다).</summary>
    public sealed class SpotTable
    {
        readonly Dictionary<string, Spot> _byId = new Dictionary<string, Spot>();
        readonly Dictionary<GridPos, Spot> _byPos = new Dictionary<GridPos, Spot>();

        /// <summary>모든 자리 (정의 순서).</summary>
        public readonly List<Spot> All = new List<Spot>();

        /// <summary>스테이션별 투입 대차 자리 (없으면 null).</summary>
        public readonly Spot[] StationIn;

        /// <summary>스테이션별 완료 대차 자리 (없으면 null).</summary>
        public readonly Spot[] StationOut;

        /// <summary>스테이션별 두 번째 완료 대차 자리 (없으면 null, M1.8R).</summary>
        public readonly Spot[] StationOut2;

        /// <summary>스테이션별 내려놓는 자리.</summary>
        public readonly List<Spot>[] StationDrops;

        /// <summary>스테이션별 투입을 받는 스테이션 인덱스 (inputFrom). 없으면 -1.</summary>
        public readonly int[] InputFrom;

        /// <summary>스테이션이 딸린 본 스테이션 인덱스 (본 스테이션이면 자기).</summary>
        public readonly int[] MainOf;

        /// <summary>본 스테이션에 딸린 작업 자리들의 스테이션 인덱스 (자기 포함, 본 스테이션이 먼저).</summary>
        public readonly List<int>[] Lanes;

        /// <summary>미리 실은 자재 대차 대기 칸.</summary>
        public readonly List<Spot> Stage = new List<Spot>();

        /// <summary>파렛트 자리.</summary>
        public readonly List<Spot> Pallets = new List<Spot>();

        /// <summary>출고 영역 칸.</summary>
        public readonly List<Spot> Outbound = new List<Spot>();

        /// <summary>자사 모델 재고 칸 (라인업 슬롯 순서, M2).</summary>
        public readonly List<Spot> Stock = new List<Spot>();

        /// <summary>완성품을 두는 모든 칸: 출고 칸 + 재고 칸.</summary>
        public readonly List<Spot> Finished = new List<Spot>();

        /// <summary>공장 정의로 만든다.</summary>
        public SpotTable(FactoryDef f)
        {
            int n = f.Stations.Length;
            StationIn = new Spot[n];
            StationOut = new Spot[n];
            StationOut2 = new Spot[n];
            StationDrops = new List<Spot>[n];
            InputFrom = new int[n];
            MainOf = new int[n];
            Lanes = new List<int>[n];
            for (int i = 0; i < n; i++)
            {
                var st = f.Stations[i];
                StationDrops[i] = new List<Spot>();
                InputFrom[i] = -1;
                if (st.InputCart.HasValue) StationIn[i] = Add(st.Id + ".in", SpotKind.StationIn, st.InputCart.Value, i, 0);
                if (st.OutputCart.HasValue) StationOut[i] = Add(st.Id + ".out", SpotKind.StationOut, st.OutputCart.Value, i, 0);
                if (st.OutputCart2.HasValue) StationOut2[i] = Add(st.Id + ".out2", SpotKind.StationOut, st.OutputCart2.Value, i, 1);
                if (st.DropSpots != null)
                    for (int k = 0; k < st.DropSpots.Length; k++)
                        StationDrops[i].Add(Add($"{st.Id}.drop.{k}", SpotKind.Drop, st.DropSpots[k], i, k));
            }
            for (int i = 0; i < n; i++)
            {
                MainOf[i] = i;
                for (int k = 0; k < n; k++) if (f.Stations[i].LaneOf != null && f.Stations[k].Id == f.Stations[i].LaneOf) MainOf[i] = k;
            }
            for (int i = 0; i < n; i++)
            {
                Lanes[i] = new List<int> { i };
                if (MainOf[i] != i) StationIn[i] = StationIn[MainOf[i]];
                else
                    for (int k = 0; k < n; k++) if (k != i && MainOf[k] == i) Lanes[i].Add(k);
            }
            for (int i = 0; i < n; i++)
            {
                if (string.IsNullOrEmpty(f.Stations[i].InputFrom)) continue;
                for (int k = 0; k < n; k++) if (f.Stations[k].Id == f.Stations[i].InputFrom) InputFrom[i] = k;
            }
            if (f.MaterialIn.StageCells != null)
                for (int k = 0; k < f.MaterialIn.StageCells.Length; k++)
                    Stage.Add(Add("stage." + k, SpotKind.Stage, f.MaterialIn.StageCells[k], -1, k));
            for (int k = 0; k < f.MaterialIn.PalletSpots.Length; k++)
                Pallets.Add(Add("pallet." + k, SpotKind.Pallet, f.MaterialIn.PalletSpots[k], -1, k));
            for (int k = 0; k < f.Outbound.Cells.Length; k++)
                Outbound.Add(Add("outbound." + k, SpotKind.Outbound, f.Outbound.Cells[k], -1, k));
            if (f.Outbound.StockCells != null)
                for (int k = 0; k < f.Outbound.StockCells.Length; k++)
                {
                    var sp = Add("stock." + k, SpotKind.Outbound, f.Outbound.StockCells[k], -1, k);
                    sp.Stock = true;
                    Stock.Add(sp);
                }
            Finished.AddRange(Outbound);
            Finished.AddRange(Stock);
        }

        Spot Add(string id, SpotKind kind, GridPos pos, int station, int index)
        {
            var s = new Spot { Id = id, Kind = kind, Pos = pos, StationIndex = station, Index = index };
            _byId[id] = s;
            _byPos[pos] = s;
            All.Add(s);
            return s;
        }

        /// <summary>ID로 자리를 찾는다. 없으면 null.</summary>
        public Spot Get(string id) => id != null && _byId.TryGetValue(id, out var s) ? s : null;

        /// <summary>좌표의 자리. 없으면 null.</summary>
        public Spot At(GridPos p) => _byPos.TryGetValue(p, out var s) ? s : null;
    }
}
