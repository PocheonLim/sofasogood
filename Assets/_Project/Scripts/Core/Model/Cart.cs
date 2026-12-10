using System;
using System.Collections.Generic;
using SofaSoGood.Core.Data;

namespace SofaSoGood.Core.Model
{
    /// <summary>대차: 정해진 자리에 놓이거나, 직원이 끌거나, 교체 중 바닥 칸에 잠시 세워 둔다. 한 품목만 싣는다 (M1.5R).</summary>
    [Serializable]
    public sealed class Cart
    {
        /// <summary>고유 ID.</summary>
        public int Id;

        /// <summary>놓인 자리 ID. 끌려가는 중이면 null.</summary>
        public string SpotId;

        /// <summary>끄는 직원 ID. 없으면 -1.</summary>
        public int HaulerId = -1;

        /// <summary>실린 품목. 비어 있으면 null.</summary>
        public string ProductId;

        /// <summary>닫힘: 더 싣지 않고 적재율과 상관없이 당겨 갈 수 있다.</summary>
        public bool Closed;

        /// <summary>실린 아이템 ID.</summary>
        public List<int> Items = new List<int>();

        /// <summary>이 대차를 예약한 운반 일 ID. 없으면 -1.</summary>
        public int ReservedBy = -1;

        /// <summary>마지막으로 아이템을 실은 직원 ID (그 직원이 배달한다). 없으면 -1.</summary>
        public int FilledBy = -1;

        /// <summary>자리가 아닌 바닥 칸에 세워 두었는지 (교체 순서 중, ParkPos).</summary>
        public bool Parked;

        /// <summary>세워 둔 칸 (Parked일 때만 의미).</summary>
        public GridPos ParkPos;

        /// <summary>비었는지.</summary>
        public bool IsEmpty => Items.Count == 0;

        /// <summary>아이템을 다 꺼냈을 때 품목·닫힘을 초기화한다.</summary>
        public void ResetIfEmpty()
        {
            if (Items.Count > 0) return;
            ProductId = null;
            Closed = false;
            FilledBy = -1;
        }
    }

    /// <summary>자재 파렛트: 같은 주문·품목의 자재 묶음.</summary>
    [Serializable]
    public sealed class Pallet
    {
        /// <summary>고유 ID.</summary>
        public int Id;

        /// <summary>파렛트 자리 ID.</summary>
        public string SpotId;

        /// <summary>품목.</summary>
        public string ProductId;

        /// <summary>남은 자재 아이템 ID.</summary>
        public List<int> Items = new List<int>();
    }

    /// <summary>출고 영역 칸 하나의 바닥 더미 (한 품목 포장품, 최대 floorStackCap개). 비면 지운다 (M1.5R.6).</summary>
    [Serializable]
    public sealed class FloorStack
    {
        /// <summary>출고 칸 자리 ID.</summary>
        public string SpotId;

        /// <summary>품목.</summary>
        public string ProductId;

        /// <summary>쌓인 포장품 아이템 ID.</summary>
        public List<int> Items = new List<int>();
    }

    /// <summary>조립 완료 내려놓는 자리 하나. 같은 품목을 assembledStackCap개까지 쌓는다 (M1 침대 공장).</summary>
    [Serializable]
    public sealed class DropSlot
    {
        /// <summary>자리 ID.</summary>
        public string SpotId;

        /// <summary>쌓인 아이템 (먼저 놓은 것이 앞).</summary>
        public List<int> Items = new List<int>();

        /// <summary>비었는지.</summary>
        public bool IsEmpty => Items.Count == 0;
    }
}
