using System;
using System.Collections.Generic;

namespace SofaSoGood.Core.Data
{
    /// <summary>models.json — 자사 모델 사업 (M2).</summary>
    [Serializable]
    public sealed class BusinessDef
    {
        public ModelDef[] Models;

        /// <summary>공장별 판매 라인업 슬롯 수.</summary>
        public Dictionary<string, int> LineupSlots;
        public OwnModelUnlockDef Unlock;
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

        /// <summary>자사 모델을 이만큼 팔면 열린다.</summary>
        public int UnlockSold;
    }

    /// <summary>자사 모델 사업을 여는 조건 (둘 중 하나).</summary>
    [Serializable]
    public sealed class OwnModelUnlockDef
    {
        public int DeliveredSubcontract;
        public int Cash;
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

    /// <summary>재고·보충 규칙.</summary>
    [Serializable]
    public sealed class StockRuleDef
    {
        /// <summary>추천 목표 재고 = 하루 수요 × 이 날 수.</summary>
        public double CoverDays;

        /// <summary>수요를 재는 최근 날 수.</summary>
        public double TrendDays;

        /// <summary>공장 안에 둘 수 있는 모델당 최대 수.</summary>
        public int MaxPerModel;

        /// <summary>보충 작업의 최소 수량 (주문이 밀렸으면 1부터).</summary>
        public int MinBatch;
        public double MaterialDelayDays;

        /// <summary>자재를 살 때 남겨 두는 현금.</summary>
        public int CashReserve;
    }

    /// <summary>retailers.json — 소매 거래처.</summary>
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
        public IntRange IntervalDays;
        public IntRange Qty;
        public IntRange LeadDays;
        public double PriceMultiplier;
        public int UnlockSold;
    }
}
