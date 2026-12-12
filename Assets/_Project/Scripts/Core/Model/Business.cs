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

        /// <summary>해금됐는지.</summary>
        public bool Unlocked;

        /// <summary>라인업 슬롯. 팔지 않으면 -1.</summary>
        public int Slot = -1;

        /// <summary>단종 예정: 남은 재고만 판다.</summary>
        public bool Retiring;

        /// <summary>신선도 (출고가 배율).</summary>
        public double Freshness = 1;

        /// <summary>기본 보유량: 주문과 별개로 늘 가지고 있을 재고 수 (M2R).</summary>
        public int BaseStock;

        /// <summary>누적 판매 수.</summary>
        public int Sold;

        /// <summary>출시한 날 (누적 일수).</summary>
        public double LaunchedDay;
    }

    /// <summary>가구점 상태 (M2).</summary>
    [Serializable]
    public sealed class RetailerState
    {
        /// <summary>매장 ID.</summary>
        public string RetailerId;

        /// <summary>거래를 시작했는지.</summary>
        public bool Open;

        /// <summary>관계도 0~100.</summary>
        public double Relation;

        /// <summary>다음 주문을 내는 주 (누적 주 번호, M2R).</summary>
        public int NextOrderWeek;

        /// <summary>거래를 쉬는 중이면 다시 시작하는 날. 아니면 -1.</summary>
        public double PausedUntil = -1;

        /// <summary>누적 납품 수.</summary>
        public int Sold;
    }
}
