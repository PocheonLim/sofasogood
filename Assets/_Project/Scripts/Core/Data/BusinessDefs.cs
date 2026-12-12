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
        public double PauseBelow;
        public double PauseDays;
        public double PauseReturn;

        /// <summary>관계 단계 (M4): min 오름차순. 단계마다 주문 간격 배율·수량 더하기.</summary>
        public List<RelationStageDef> Stages;

        /// <summary>가구점 하나가 동시에 진행할 수 있는 주문 수 (M4). 차면 새 주문을 다음 차례로 미룬다.</summary>
        public int MaxOpen;

        /// <summary>고용 권유 (M4).</summary>
        public HireHintDef HireHint;

        /// <summary>관계도가 들어가는 단계 번호.</summary>
        public int StageOf(double relation)
        {
            int k = 0;
            for (int i = 0; i < Stages.Count; i++) if (relation + 1e-9 >= Stages[i].Min) k = i;
            return k;
        }
    }

    /// <summary>관계 단계 하나 (M4).</summary>
    [Serializable]
    public sealed class RelationStageDef
    {
        /// <summary>이 관계도부터.</summary>
        public double Min;
        public string NameKey;

        /// <summary>주문 간격 배율 (작을수록 자주).</summary>
        public double Interval;

        /// <summary>주문 수량에 더하는 값.</summary>
        public int QtyBonus;
    }

    /// <summary>경리 실장의 고용 권유 조건 (M4): 진행 중 가구점 주문의 남은 수량 합이 직원 수 × backlogPerWorker 이상이거나 지연이 생기면 한 번.</summary>
    [Serializable]
    public sealed class HireHintDef
    {
        public double BacklogPerWorker;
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

        /// <summary>이 달부터 거래가 열린다 (M4, 1 = 1년차 1월, 0 = 조건 없음). unlockOrders와 둘 다 넘어야 한다.</summary>
        public int UnlockMonth;
    }
}
