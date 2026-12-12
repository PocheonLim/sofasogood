using System;

namespace SofaSoGood.Core.Model
{
    /// <summary>아이템(가구 1개분)의 상태 (M1.5R).</summary>
    public enum ItemState
    {
        /// <summary>자재 구역의 파렛트 위.</summary>
        OnPallet,
        /// <summary>대차 위.</summary>
        OnCart,
        /// <summary>스테이션에서 처리 중.</summary>
        InProcess,
        /// <summary>조립 완료 내려놓는 자리 위.</summary>
        OnDropSpot,
        /// <summary>직원이 손으로 들고 있음 (M1.5R.5).</summary>
        Carried,
        /// <summary>출고 영역 바닥 더미 (M1.5R.6).</summary>
        OnFloor,
        /// <summary>트럭에 실림 (M1.6).</summary>
        Loaded,
    }

    /// <summary>가구 1개분 자재·반제품·완성품.</summary>
    [Serializable]
    public sealed class Item
    {
        /// <summary>고유 ID.</summary>
        public int Id;

        /// <summary>주문 ID (디버그 가짜 주문은 음수).</summary>
        public int OrderId;

        /// <summary>제품 ID.</summary>
        public string ProductId;

        /// <summary>다음에 할 route 단계 인덱스 (마친 공정 수).</summary>
        public int StepIndex;

        /// <summary>상태.</summary>
        public ItemState State;

        /// <summary>픽업일 (누적 일수). 작을수록 먼저 처리한다.</summary>
        public double PickupDay;

        /// <summary>있는 곳: 자리 ID, 스테이션 ID, 또는 "cart.{id}".</summary>
        public string Location;

        /// <summary>완성품 구역에 놓여 주문 배정을 마쳤는지 (M2R). 그 뒤 OrderId가 0이면 재고.</summary>
        public bool Landed;
    }
}
