using System;
using System.Collections.Generic;

namespace SofaSoGood.Core.Model
{
    /// <summary>자사 모델 상태 (M2).</summary>
    [Serializable]
    public sealed class ModelState
    {
        /// <summary>모델(제품) ID.</summary>
        public string ModelId;

        /// <summary>출시할 수 있는지.</summary>
        public bool Unlocked;

        /// <summary>라인업 슬롯 (재고 칸 번호와 같다). 팔지 않으면 -1.</summary>
        public int Slot = -1;

        /// <summary>단종 예정: 남은 재고만 판다.</summary>
        public bool Retiring;

        /// <summary>신선도 (출고가 배율).</summary>
        public double Freshness = 1;

        /// <summary>유저가 정한 목표 재고. 자동이면 -1.</summary>
        public int ManualTarget = -1;

        /// <summary>누적 판매 수.</summary>
        public int Sold;

        /// <summary>출시한 날 (누적 일수).</summary>
        public double LaunchedDay;

        /// <summary>최근 매장 주문 기록 (목표 재고 추천용).</summary>
        public List<DemandEntry> Demand = new List<DemandEntry>();
    }

    /// <summary>매장 주문 기록 하나.</summary>
    [Serializable]
    public sealed class DemandEntry
    {
        /// <summary>주문한 날 (누적 일수).</summary>
        public double Day;

        /// <summary>수량.</summary>
        public int Qty;
    }

    /// <summary>매장 상태 (M2).</summary>
    [Serializable]
    public sealed class RetailerState
    {
        /// <summary>매장 ID.</summary>
        public string RetailerId;

        /// <summary>거래를 시작했는지.</summary>
        public bool Open;

        /// <summary>관계도 0~100.</summary>
        public double Relation;

        /// <summary>다음 주문을 낼 수 있는 날 (누적 일수).</summary>
        public double NextOrderDay;

        /// <summary>거래를 쉬는 중이면 다시 시작하는 날. 아니면 -1.</summary>
        public double PausedUntil = -1;

        /// <summary>누적 납품 수.</summary>
        public int Sold;
    }
}
