using System;
using System.Collections.Generic;

namespace SofaSoGood.Core.Data
{
    /// <summary>models.json — 자사 모델 (M2, M2R).</summary>
    [Serializable]
    public sealed class BusinessDef
    {
        public ModelDef[] Models;

        /// <summary>공장별 판매 라인업 슬롯 수.</summary>
        public Dictionary<string, int> LineupSlots;
        public FreshnessDef Freshness;
        public StockRuleDef Stock;

        /// <summary>ID로 모델을 찾는다. 없으면 null.</summary>
        public ModelDef Model(string id)
        {
            if (Models != null) foreach (var m in Models) if (m != null && m.Id == id) return m;
            return null;
        }
    }

    /// <summary>자사 모델 하나. 로드할 때 기준 제품을 복사하고 공정 시간을 덮어써 제품이 된다.</summary>
    [Serializable]
    public sealed class ModelDef
    {
        public string Id;
        public string NameKey;
        public string BaseProduct;

        /// <summary>공정별 작업 시간(초). 없는 공정은 기준 제품 값.</summary>
        public Dictionary<string, double> Times;
        public int MaterialCost;
        public int Price;

        /// <summary>가구점 주문을 이만큼 끝내면 열린다 (0 = 처음부터).</summary>
        public int UnlockOrders;

        /// <summary>표시 색 "#RRGGBB" (M2R2): 자재·반제품·완성품 플레이스홀더의 띠와 UI 색 칩. 아트 단계에서 바꿀 수 있게 데이터로 둔다.</summary>
        public string Color;
    }

    /// <summary>모델 신선도: 달마다 줄고 출고가에 곱한다.</summary>
    [Serializable]
    public sealed class FreshnessDef
    {
        public double MonthlyDecay;
        public double Min;

        /// <summary>라인업에 없는 모델이 달마다 되찾는 양.</summary>
        public double MonthlyRest;
    }

    /// <summary>재고·자재 규칙 (M2R).</summary>
    [Serializable]
    public sealed class StockRuleDef
    {
        /// <summary>새 모델의 기본 보유량.</summary>
        public int BaseStockDefault;

        /// <summary>기본 보유량의 최대값.</summary>
        public int MaxPerModel;

        /// <summary>자재를 산 뒤 자재 트럭이 오기까지 날 수.</summary>
        public double MaterialDelayDays;

        /// <summary>자재를 살 때 남겨 두는 현금.</summary>
        public int CashReserve;
    }

    /// <summary>retailers.json — 가구점 (도매 거래처).</summary>
    [Serializable]
    public sealed class RetailDef
    {
        public RetailRulesDef Rules;
        public RetailerDef[] Retailers;

        /// <summary>ID로 매장을 찾는다. 없으면 null.</summary>
        public RetailerDef Retailer(string id)
        {
            if (Retailers != null) foreach (var r in Retailers) if (r != null && r.Id == id) return r;
            return null;
        }
    }

    /// <summary>매장 관계도 규칙.</summary>
    [Serializable]
    public sealed class RetailRulesDef
    {
        public double RelationStart;
        public double OnTime;
        public double Late;
        public double Cancel;

        /// <summary>납기에서 이 날 수가 지나면 주문을 취소한다.</summary>
        public int CancelAfterDays;
        public double GoodAt;
        public double GoodInterval;
        public double SlowBelow;
        public double SlowInterval;
        public double PauseBelow;
        public double PauseDays;
        public double PauseReturn;
    }

    /// <summary>매장 하나.</summary>
    [Serializable]
    public sealed class RetailerDef
    {
        public string Id;
        public string NameKey;

        /// <summary>모델 ID → 선호 가중치.</summary>
        public Dictionary<string, int> Models;
        /// <summary>주문 간격 (주).</summary>
        public IntRange IntervalWeeks;
        public IntRange Qty;

        /// <summary>납기: 주문한 주에서 몇 주 뒤 (그 주 시작에 픽업 트럭이 온다).</summary>
        public IntRange LeadWeeks;
        public double PriceMultiplier;

        /// <summary>가구점 주문을 이만큼 끝내면 거래가 열린다 (0 = 처음부터).</summary>
        public int UnlockOrders;
    }
}
