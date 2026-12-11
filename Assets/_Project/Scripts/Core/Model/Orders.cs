using System;

namespace SofaSoGood.Core.Model
{
    /// <summary>하청 제안 (SPEC 7.4). 수락하면 주문이 된다.</summary>
    [Serializable]
    public sealed class Offer
    {
        /// <summary>고유 ID.</summary>
        public int Id;

        /// <summary>거래처 ID.</summary>
        public string ClientId;

        /// <summary>제품 ID.</summary>
        public string ProductId;

        /// <summary>수량.</summary>
        public int Qty;

        /// <summary>개당 단가.</summary>
        public int UnitFee;

        /// <summary>수락한 날부터 픽업일까지 일수.</summary>
        public int LeadDays;

        /// <summary>만든 날 (누적 일수).</summary>
        public double CreatedDay;

        /// <summary>이 날(누적 일수)이 되면 사라진다.</summary>
        public double ExpireDay;

        /// <summary>새 게임 첫날 쉬운 제안인지 (수락하면 자재 트럭이 바로 온다).</summary>
        public bool First;
    }

    /// <summary>주문 상태.</summary>
    public enum OrderState
    {
        /// <summary>진행 중.</summary>
        Active,
        /// <summary>픽업 트럭이 다 싣지 못하고 떠났다 (다시 온다).</summary>
        Late,
        /// <summary>모두 상차하고 대금을 받았다.</summary>
        Done,
    }

    /// <summary>수락한 주문 (SPEC 7.4).</summary>
    [Serializable]
    public sealed class Order
    {
        /// <summary>고유 ID (양수. 디버그 자재는 음수 주문 ID를 쓴다).</summary>
        public int Id;

        /// <summary>거래처 ID.</summary>
        public string ClientId;

        /// <summary>제품 ID.</summary>
        public string ProductId;

        /// <summary>수량.</summary>
        public int Qty;

        /// <summary>개당 단가.</summary>
        public int UnitFee;

        /// <summary>수락한 시각 (누적 일수).</summary>
        public double AcceptedDay;

        /// <summary>픽업일 (누적 일수, 그날 시작에 트럭이 온다).</summary>
        public int PickupDay;

        /// <summary>상차한 수.</summary>
        public int Delivered;

        /// <summary>상태.</summary>
        public OrderState State;

        /// <summary>받은 대금 (끝났을 때).</summary>
        public long Paid;

        /// <summary>늦은 일수 (끝났을 때).</summary>
        public int LateDays;

        /// <summary>납품 준비 완료가 된 날 (주문 수량이 모두 출고 영역에 모임, M1.7R). 아직이면 -1.</summary>
        public int ReadyDay = -1;
    }

    /// <summary>트럭 종류.</summary>
    public enum TruckKind
    {
        /// <summary>자재 트럭: 자재 구역 앞에서 파렛트를 내린다.</summary>
        Material,
        /// <summary>픽업 트럭: 출고 도크에서 완성품을 싣는다.</summary>
        Pickup,
    }

    /// <summary>트럭 (SPEC 7.5). 도착 전에는 Docked = false.</summary>
    [Serializable]
    public sealed class Truck
    {
        /// <summary>고유 ID.</summary>
        public int Id;

        /// <summary>종류.</summary>
        public TruckKind Kind;

        /// <summary>주문 ID.</summary>
        public int OrderId;

        /// <summary>도착 예정 (누적 일수).</summary>
        public double ArriveDay;

        /// <summary>도크에 서 있는지.</summary>
        public bool Docked;

        /// <summary>자재 트럭: 아직 내리지 않은 수량.</summary>
        public int Remaining;

        /// <summary>픽업 트럭: 이 시각(누적 일수)이 지나면 실은 만큼 가지고 떠난다.</summary>
        public double LeaveDay;

        /// <summary>픽업일이 됐는데 실을 것이 없어 오지 않은 적이 있는지.</summary>
        public bool Skipped;
    }

    /// <summary>월말 정산 결과 (SPEC 7.6).</summary>
    [Serializable]
    public sealed class MonthReport
    {
        /// <summary>정산한 달 (연차).</summary>
        public int Year;

        /// <summary>정산한 달 (1~12).</summary>
        public int Month;

        /// <summary>그 달 입금 합계.</summary>
        public long Revenue;

        /// <summary>월급 합계.</summary>
        public long Salaries;

        /// <summary>임대료.</summary>
        public long Rent;

        /// <summary>수리비 (M1.8).</summary>
        public long Repairs;

        /// <summary>퇴직금 (M1.9).</summary>
        public long Severance;

        /// <summary>이익 = 매출 - 지출 합계.</summary>
        public long Profit;

        /// <summary>정산 뒤 현금.</summary>
        public long CashEnd;

        /// <summary>경리 실장 한 줄 코멘트 Loc 키.</summary>
        public string ClerkKey;
    }
}
