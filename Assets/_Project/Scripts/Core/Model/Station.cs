using System;

namespace SofaSoGood.Core.Model
{
    /// <summary>스테이션 하나의 실행 상태. 투입·완료 물건은 대차·내려놓는 자리에 있다 (M1.5R).</summary>
    [Serializable]
    public sealed class StationState
    {
        /// <summary>factories.json의 스테이션 ID.</summary>
        public string Id;

        /// <summary>공정 ID.</summary>
        public string Process;

        /// <summary>처리 중인 아이템 ID. 없으면 -1.</summary>
        public int Current = -1;

        /// <summary>처리 진행 0~1. 1이면 완료품을 내려놓을 자리를 기다리는 중.</summary>
        public double Progress;

        /// <summary>기계 고장 (M1.8).</summary>
        public bool Broken;

        /// <summary>수리 기사를 불렀는지 (M1.8). 고치면 false.</summary>
        public bool RepairCalled;

        /// <summary>수리 기사가 도착하는 날 (누적 일수). 부르지 않았으면 -1.</summary>
        public double TechArriveDay = -1;

        /// <summary>수리가 끝나는 날 (누적 일수). 기사가 오기 전이면 -1.</summary>
        public double RepairDoneDay = -1;

        /// <summary>막힘 사유 (StationBlock 상수). 막히지 않았으면 null.</summary>
        public string Blocked;

        /// <summary>2인 운반 짝을 기다린 시간(초). 내려놓거나 출발하면 0.</summary>
        public double PairWait;

        /// <summary>오늘 작업이 진행된 시간(초) (M1.11 디버그 통계).</summary>
        public double DayBusySeconds;

        /// <summary>오늘 끝낸 아이템 수 (M1.11).</summary>
        public int DayDone;

        /// <summary>어제 가동률 0~1 (작업이 진행된 시간 / 하루 길이, M1.11).</summary>
        public double LastDayUtilization;

        /// <summary>어제 끝낸 아이템 수 = 하루 처리량 (M1.11).</summary>
        public int LastDayDone;
    }

    /// <summary>스테이션 막힘 사유 (디버그 오버레이·로그 키의 끝부분).</summary>
    public static class StationBlock
    {
        /// <summary>완료 자리에 대차가 없음.</summary>
        public const string NoOutputCart = "no_output_cart";

        /// <summary>완료 대차가 가득 참.</summary>
        public const string OutputFull = "output_full";

        /// <summary>완료 대차의 품목이 달라 닫힘.</summary>
        public const string OutputClosed = "output_closed";

        /// <summary>내려놓는 자리가 꽉 참.</summary>
        public const string DropFull = "drop_full";

        /// <summary>2인 운반 짝을 기다리는 중 (pairWaitTimeout까지).</summary>
        public const string PairWait = "pair_wait";

        /// <summary>완료품을 조립 담당이 들어 옮기기를 기다림 (역할 고정).</summary>
        public const string AwaitCarry = "await_carry";
    }
}
