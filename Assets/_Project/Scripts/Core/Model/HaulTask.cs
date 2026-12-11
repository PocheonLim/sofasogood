using System;
using SofaSoGood.Core.Data;

namespace SofaSoGood.Core.Model
{
    /// <summary>운반 일 종류 (M1.5R).</summary>
    public enum HaulKind
    {
        /// <summary>배달: 채운 대차를 다음 공정 투입 자리로 (빈 투입 대차가 있으면 교체 순서, M1R 2.3).</summary>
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
        /// <summary>
        /// 당겨 오기 (M1.8R, 공정 사이): 다음 공정 작업자가 자기 빈 투입 대차를 끌고 앞 공정 완료 자리로 가서 맞바꾼다.
        /// 빈 대차를 완료 자리 옆 칸에 세움 → 찬 대차를 빼서 다른 옆 칸에 세움 → 빈 대차를 완료 자리에 넣음 → 찬 대차를 끌고 와 투입 자리에 놓음.
        /// 투입 대차가 없으면 찬 대차만 끌고 온다.
        /// </summary>
        Fetch,

        /// <summary>역할 고정 (M1.9R): 빈 투입 대차를 자재 적재 자리로 끌고 가 파렛트에서 싣고 투입 자리로 돌아온다.</summary>
        Restock,

        /// <summary>역할 고정 (M1.9R): 조립 완료품을 손으로 들고(큰 가구는 2명) 내려놓는 자리까지 옮긴다.</summary>
        CarryOut,

        /// <summary>도크 일 (M1.6): 자재 트럭에서 파렛트 자리로 하역.</summary>
        Unload,

        /// <summary>도크 일 (M1.6): 출고 영역의 완성품을 손으로 들어 픽업 트럭에 상차.</summary>
        TruckLoad,

        /// <summary>미리 싣기 (M1 침대 공장): 빈 대차를 끌고 파렛트 옆에서 자재를 실어 가공기 근처 대기 칸에 세운다.</summary>
        Prestage,

        /// <summary>
        /// 2인 들기 (M1 침대 공장): 물건을 사이에 두고 마주 본 두 칸(키패드 8과 2)에 서서 함께 들고, 그 모양 그대로 옮겨 내려놓는다.
        /// 조립 완료품 내려놓기·포장대에 올리기·포장 완료품 내려놓기 중 품목 handling이 2인 단계.
        /// </summary>
        Lift,

        /// <summary>대차 옮기기 지시 (플레이어).</summary>
        MoveCart,
        /// <summary>자재·부품을 손으로 나르기 (적을 때).</summary>
        HandCarry,

        /// <summary>엣지를 마친 찬 대차를 조립대 쪽 바닥에 모아 두기.</summary>
        Stock,

        /// <summary>모아 싣기: 빈 투입 대차를 끌고 가공 라인의 두 완료 대차에 나뉜 묶음을 한 대차에 실어 온다.</summary>
        Gather,
    }

    /// <summary>운반 일의 진행 단계.</summary>
    public enum HaulPhase
    {
        /// <summary>처음 붙을 대차로 걸어간다.</summary>
        GoToFirst,
        /// <summary>처음 대차에 붙는 중 (cartAttachSeconds).</summary>
        AttachFirst,
        /// <summary>교체: 찬 대차를 끌고 투입 자리 옆 칸으로 간다.</summary>
        HaulToPark,
        /// <summary>교체: 찬 대차를 옆 칸에 세우는 중 (cartAttachSeconds).</summary>
        Park,
        /// <summary>교체: 투입 자리의 빈 대차로 걸어간다.</summary>
        GoToEmpty,
        /// <summary>교체: 빈 대차에 붙는 중 (cartAttachSeconds).</summary>
        AttachEmpty,
        /// <summary>교체: 빈 대차를 반납 자리로 끌고 간다.</summary>
        HaulEmpty,
        /// <summary>교체: 세워 둔 찬 대차로 걸어간다.</summary>
        GoToParked,
        /// <summary>교체: 세워 둔 찬 대차에 다시 붙는 중 (cartAttachSeconds).</summary>
        AttachParked,
        /// <summary>바닥에 내릴 출고 칸 옆으로 대차를 끌고 간다.</summary>
        HaulToStack,
        /// <summary>옆 칸을 찾지 못해 찬 대차를 끈 채 기다린다 (판단 주기마다 다시 찾는다).</summary>
        WaitPark,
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
        /// <summary>당겨 오기: 자기 빈 투입 대차로 걸어간다.</summary>
        FetchGoToEmpty,
        /// <summary>당겨 오기: 빈 투입 대차에 붙는 중.</summary>
        FetchAttachEmpty,
        /// <summary>당겨 오기: 빈 대차를 앞 공정 완료 자리 옆 칸으로 끌고 간다 (칸이 없으면 끈 채 기다림).</summary>
        FetchHaulEmpty,
        /// <summary>당겨 오기: 빈 대차를 옆 칸에 세우는 중.</summary>
        FetchParkEmpty,
        /// <summary>당겨 오기: 찬 대차(완료 자리)로 걸어간다.</summary>
        FetchGoToFull,
        /// <summary>당겨 오기: 찬 대차에 붙어 완료 자리에서 빼는 중.</summary>
        FetchAttachFull,
        /// <summary>당겨 오기: 찬 대차를 다른 옆 칸으로 끌고 간다.</summary>
        FetchHaulFull,
        /// <summary>당겨 오기: 찬 대차를 옆 칸에 세우는 중.</summary>
        FetchParkFull,
        /// <summary>당겨 오기: 세워 둔 빈 대차로 걸어간다.</summary>
        FetchGoToEmptyParked,
        /// <summary>당겨 오기: 세워 둔 빈 대차에 붙는 중.</summary>
        FetchAttachEmptyParked,
        /// <summary>당겨 오기: 빈 대차를 완료 자리에 넣으러 간다.</summary>
        FetchPlaceEmpty,

        /// <summary>당겨 오기 (역할 고정): 빈 대차를 앞 공정 완료 자리 옆 대기 칸에 세우고, 완료 대차에 충분히 쌓일 때까지 기다린다.</summary>
        FetchWait,

        /// <summary>도크 일 (M1.6): 하역 자리로 걸어감.</summary>
        UnloadWalk,
        /// <summary>도크 일: 트럭에서 파렛트로 하나씩 내림.</summary>
        Unload,
        /// <summary>도크 일: 실을 물건(바닥 더미·대차) 옆으로 걸어감.</summary>
        LoadPickWalk,
        /// <summary>도크 일: 물건을 손에 듦 (하나씩).</summary>
        LoadPick,
        /// <summary>도크 일: 들고 도크 자리로 걸어감.</summary>
        LoadCarry,
        /// <summary>도크 일: 트럭에 하나씩 실음.</summary>
        LoadPut,

        /// <summary>조립 완료품을 들고 내려놓는 자리 옆으로 걷는다.</summary>
        CarryOutWalk,

        /// <summary>자재 싣기·미리 싣기: 대차를 끌고 파렛트에 (대각선 포함) 붙은 칸으로 간다.</summary>
        LoadHaul,

        /// <summary>2인 들기: 내 들기 칸(물건 위 또는 아래)으로 걸어간다.</summary>
        LiftGo,
        /// <summary>2인 들기: 들기 칸에서 짝을 기다린다.</summary>
        LiftWait,
        /// <summary>2인 들기: 둘이 들고 옮긴다 (앞사람만 경로를 따르고 짝은 반대편 칸에서 따라온다).</summary>
        LiftCarry,

        // 대차 계획 (SPEC 7.3): HaulTask.Plan의 순서대로 대차를 잡으러 감 → 잡음 → 그 칸으로 옮겨 놓음
        PlanGo,
        PlanAttach,
        PlanHaul,

        // 손으로 나르기 (SPEC 7.3): 물건 옆으로 → 집음 → 들고 가서 내려놓음
        HandGo,
        HandPick,
        HandBring,
    }

    /// <summary>대차 계획의 한 단계: 대차 CartId를 To 칸(자리면 Spot)에 옮겨 놓는다.</summary>
    [Serializable]
    public sealed class CartStep
    {
        /// <summary>옮길 대차.</summary>
        public int CartId;

        /// <summary>놓을 칸.</summary>
        public GridPos To;

        /// <summary>놓을 자리 ID. 바닥에 세우면 null.</summary>
        public string Spot;
    }

    /// <summary>둘이 든 모양: 앞사람(경로를 따르는 사람)·물건·짝의 칸.</summary>
    [Serializable]
    public struct LiftPose
    {
        /// <summary>앞사람 칸.</summary>
        public GridPos Lead;

        /// <summary>물건 칸.</summary>
        public GridPos Item;

        /// <summary>짝 칸.</summary>
        public GridPos Mate;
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

        /// <summary>대차를 놓을 자리 (예약). 바닥 칸에 세우는 반납이면 null (ParkPos).</summary>
        public string TargetSpot;

        /// <summary>교체 때 빈 대차를 가져다 둘 반납 자리 (예약). 정하기 전이면 null.</summary>
        public string ReturnSpot;

        /// <summary>대차를 세워 둘 바닥 칸 (교체의 찬 대차, 또는 놓을 자리가 없는 빈 대차).</summary>
        public GridPos ParkPos;

        /// <summary>ParkPos가 유효한지 (예약).</summary>
        public bool HasPark;

        /// <summary>교체 때 빈 대차를 둘 반납 자리가 없어 세울 바닥 칸 (예약).</summary>
        public GridPos ReturnPark;

        /// <summary>ReturnPark가 유효한지.</summary>
        public bool HasReturnPark;

        /// <summary>바닥에 내릴 출고 칸 (Unstack 중).</summary>
        public string StackSpot;

        /// <summary>바닥에 더 내릴 수 없어 대차째 목표 칸에 두러 가는 중인지.</summary>
        public bool PlaceOnly;

        /// <summary>미리 세워 두기 (M1.7R): 투입 대차가 아직 비기 전에 찬 대차를 옆 칸에 세우고 빌 때까지 기다린 뒤 교체한다.</summary>
        public bool Prestage;

        /// <summary>당겨 오기 (역할 고정): 대기 칸에서 앞 공정 완료 대차가 찰 때까지 기다리는 일 (CartId는 그때 정한다).</summary>
        public bool Wait;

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

        /// <summary>도크 일 (M1.6): 트럭 ID.</summary>
        public int TruckId = -1;

        /// <summary>2인 들기: 옮기는 단계.</summary>
        public HandlingStep LiftStep;

        /// <summary>2인 들기: 위쪽 칸(앞사람, 경로를 따름)인지.</summary>
        public bool Leader;

        /// <summary>2인 들기: 둘이 든 지금 모양 (앞사람의 일에만). 걷는 중이면 떠나는 모양.</summary>
        public LiftPose Pose;

        /// <summary>Pose가 유효한지.</summary>
        public bool HasPose;

        /// <summary>2인 들기: 앞으로 갈 모양들 (Worker.Path와 길이가 같다).</summary>
        public System.Collections.Generic.List<LiftPose> Poses = new System.Collections.Generic.List<LiftPose>();

        /// <summary>2인 들기를 혼자 하는지 (짝이 없어 느리게 든다).</summary>
        public bool Solo;

        /// <summary>마주 온 다른 팀에게 길을 내주려고 물러나 있는지 (2인 들기, M2).</summary>
        public bool Retreating;

        /// <summary>물러나기 전에 가던 물건 칸.</summary>
        public GridPos RetreatGoal;

        /// <summary>2인 들기: 내려놓을 곳이나 길을 기다린 시간(초).</summary>
        public double WaitSeconds;

        /// <summary>손으로 나르기: 하나만 들고 가서 대차를 거치지 않고 바로 작업대에 올리는지.</summary>
        public bool Single;

        /// <summary>남은 대차 계획 (맞바꾸기). 비었으면 없음.</summary>
        public System.Collections.Generic.List<CartStep> Plan = new System.Collections.Generic.List<CartStep>();

        /// <summary>계획을 마친 뒤 찬 대차를 빼면서 빈 대차를 밀어 넣는지.</summary>
        public bool PlanSlide;

        /// <summary>상차 (M1.6): 손에 든 아이템들.</summary>
        public System.Collections.Generic.List<int> Load = new System.Collections.Generic.List<int>();

        /// <summary>들고 다니는 일인지 (Carry, PairCarry).</summary>
        public bool IsCarry => Kind == HaulKind.Carry || Kind == HaulKind.PairCarry;

        /// <summary>아직 아무것도 옮기지 않아 놓아도 되는 단계인지 (담당 변경 시).</summary>
        public bool CanAbandon => Phase == HaulPhase.GoToFirst || Phase == HaulPhase.AttachFirst || Phase == HaulPhase.GoToLoad || Phase == HaulPhase.Loading || Phase == HaulPhase.GoToPick
            || Phase == HaulPhase.FetchGoToEmpty || Phase == HaulPhase.FetchAttachEmpty || Phase == HaulPhase.UnloadWalk || Phase == HaulPhase.LoadPickWalk || Phase == HaulPhase.HandGo
            || (Kind == HaulKind.Lift && (Phase == HaulPhase.LiftGo || Phase == HaulPhase.LiftWait));
    }
}
