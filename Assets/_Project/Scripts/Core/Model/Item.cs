using System;

namespace SofaSoGood.Core.Model
{
    /// <summary>아이템 상태 (SPEC 7.1).</summary>
    public enum ItemState
    {
        /// <summary>자재 더미 (materialIn).</summary>
        Raw,
        /// <summary>스테이션 입력 버퍼.</summary>
        Queued,
        /// <summary>처리 중.</summary>
        InProcess,
        /// <summary>출력 버퍼.</summary>
        Done,
        /// <summary>다음 버퍼로 미끄러지는 중.</summary>
        Moving,
        /// <summary>창고.</summary>
        Stored,
        /// <summary>트럭에 실림.</summary>
        Loaded,
    }

    /// <summary>자재 1유닛 = 가구 1개 (SPEC 7.1).</summary>
    [Serializable]
    public sealed class Item
    {
        /// <summary>고유 ID.</summary>
        public int Id;

        /// <summary>주문 ID.</summary>
        public int OrderId;

        /// <summary>제품 ID.</summary>
        public string ProductId;

        /// <summary>완료한 공정 수 (0 = 자재, route.Length = 완성).</summary>
        public int StepIndex;

        /// <summary>현재 상태.</summary>
        public ItemState State;

        /// <summary>주문 픽업일 (누적 일수). 입력 버퍼에서 작을수록 먼저 처리한다.</summary>
        public double PickupDay;

        /// <summary>있는 곳: 스테이션 ID, 또는 LocationIds의 상수.</summary>
        public string Location;

        /// <summary>Moving일 때 출발한 곳.</summary>
        public string From;

        /// <summary>Moving일 때 남은 시간(초).</summary>
        public double TransitRemaining;
    }

    /// <summary>스테이션이 아닌 장소 ID.</summary>
    public static class LocationIds
    {
        /// <summary>자재 반입구.</summary>
        public const string MaterialIn = "material_in";

        /// <summary>창고.</summary>
        public const string Warehouse = "warehouse";

        /// <summary>트럭.</summary>
        public const string Truck = "truck";
    }
}
