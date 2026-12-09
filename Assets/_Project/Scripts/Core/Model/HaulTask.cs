using System;

namespace SofaSoGood.Core.Model
{
    /// <summary>운반 일 종류 (M1.5R).</summary>
    public enum HaulKind
    {
        /// <summary>당겨 오기: 앞 공정 완료 대차를 투입 자리로 (빈 투입 대차가 있으면 교환).</summary>
        Pull,
        /// <summary>자재 싣기: 파렛트 자재를 자재 적재 대차로.</summary>
        LoadMaterial,
        /// <summary>출고 이동: 완성품 대차를 출고 영역 빈 칸으로.</summary>
        MoveToOutbound,
        /// <summary>빈 대차 반납: 대차 없는 완료 자리(또는 자재 적재 자리)로.</summary>
        ReturnEmpty,
        /// <summary>출고 칸에 대차째 둔 포장품을 바닥 더미로 옮기기 (M1.5R.6).</summary>
        Tidy,
        /// <summary>내려놓는 자리의 조립품을 들고 포장대로 (M1.5R.5).</summary>
        Carry,
        /// <summary>조립 직후 두 사람이 함께 들고 포장대로 (M1.5R.5).</summary>
        PairCarry,
    }

    /// <summary>운반 일의 진행 단계.</summary>
    public enum HaulPhase
    {
        /// <summary>처음 붙을 대차로 걸어간다.</summary>
        GoToFirst,
        /// <summary>처음 대차에 붙는 중 (cartAttachSeconds).</summary>
        AttachFirst,
        /// <summary>빈 투입 대차를 끌고 앞 공정 완료 자리로 간다 (교환).</summary>
        HaulToSource,
        /// <summary>빈 대차를 두고 찬 대차에 붙는 중 (cartAttachSeconds).</summary>
        Swap,
        /// <summary>대차를 끌고 목표 자리로 간다.</summary>
        HaulToTarget,
        /// <summary>대차를 놓을 자리가 없어 끈 채 기다린다 (교착 방지 2).</summary>
        WaitPlace,
        /// <summary>자재 싣기 자리로 걸어간다.</summary>
        GoToLoad,
        /// <summary>파렛트에서 대차로 하나씩 싣는 중.</summary>
        Loading,
        /// <summary>출고 칸에서 대차의 포장품을 바닥 더미로 하나씩 내리는 중 (floorStackSecondsPerUnit).</summary>
        Unstack,
        /// <summary>내려놓는 자리로 가는 중 (Carry).</summary>
        GoToPick,
        /// <summary>들고 포장대로 가는 중 (Carry, PairCarry 리더).</summary>
        CarryToTable,
        /// <summary>리더를 따라가는 중 (PairCarry 팔로워). 위치는 리더와 같다.</summary>
        PairFollow,
        /// <summary>포장대에 올려 포장하는 중. 포장이 끝나면(진행 1) 일을 마친다.</summary>
        Process,
    }

    /// <summary>직원이 잡은 운반 일. 잡히지 않은 후보는 상태에 저장하지 않는다.</summary>
    [Serializable]
    public sealed class HaulTask
    {
        /// <summary>생성 순번.</summary>
        public int Id;

        /// <summary>종류.</summary>
        public HaulKind Kind;

        /// <summary>관련 스테이션 인덱스 (당겨 오기 대상). 없으면 -1.</summary>
        public int StationIndex = -1;

        /// <summary>옮길 대차 (자재 싣기는 싣는 대차).</summary>
        public int CartId = -1;

        /// <summary>교환할 빈 투입 대차. 없으면 -1.</summary>
        public int SwapCartId = -1;

        /// <summary>옮길 대차가 있는 자리.</summary>
        public string SourceSpot;

        /// <summary>대차를 놓을 자리 (예약).</summary>
        public string TargetSpot;

        /// <summary>진행 단계.</summary>
        public HaulPhase Phase;

        /// <summary>현재 단계의 남은 시간(초).</summary>
        public double Remaining;

        /// <summary>지금 끌고 있는 대차. 없으면 -1.</summary>
        public int Attached = -1;

        /// <summary>들고 있는(들러 가는) 아이템 ID (Carry, PairCarry).</summary>
        public int ItemId = -1;

        /// <summary>2인 운반의 짝 직원 ID.</summary>
        public int PartnerId = -1;

        /// <summary>들고 다니는 일인지 (Carry, PairCarry).</summary>
        public bool IsCarry => Kind == HaulKind.Carry || Kind == HaulKind.PairCarry;
    }
}
