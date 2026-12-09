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
    }
}
