using System;
using System.Collections.Generic;
using SofaSoGood.Core.Data;

namespace SofaSoGood.Core.Model
{
    /// <summary>직원 상태 (SPEC 7.3).</summary>
    public enum WorkerState
    {
        /// <summary>대기.</summary>
        Idle,
        /// <summary>이동 중.</summary>
        Walking,
        /// <summary>스테이션에서 작업 중.</summary>
        Working,
        /// <summary>대차를 끄는 중 (M1.5R).</summary>
        Hauling,
        /// <summary>대차 붙이기·교환·싣기 중 (M1.5R).</summary>
        Handling,
        /// <summary>조립품을 손으로 들고 걷는 중 (M1.5R.5).</summary>
        Carrying,
        /// <summary>둘이 함께 들고 걷는 중 (M1.5R.5).</summary>
        PairCarrying,
        /// <summary>자재 하역 중 (M1.6).</summary>
        Unloading,
        /// <summary>상차 중 (M1.6).</summary>
        Loading,
    }

    /// <summary>직원 한 명.</summary>
    [Serializable]
    public sealed class Worker
    {
        /// <summary>고유 ID.</summary>
        public int Id;

        /// <summary>이름.</summary>
        public string Name;

        /// <summary>손재주 0~100 (작업 속도).</summary>
        public int Craft;

        /// <summary>체력 0~100 (걷기 속도).</summary>
        public int Stamina;

        /// <summary>감각 0~100 (M5).</summary>
        public int Sense;

        /// <summary>영업 0~100 (M5).</summary>
        public int Sales;

        /// <summary>담당: 스테이션 ID 또는 null(담당 없음).</summary>
        public string Assignment;

        /// <summary>현재 상태.</summary>
        public WorkerState State;

        /// <summary>현재 위치 (타일 좌표, 이동 중에는 실수).</summary>
        public double X;

        /// <summary>현재 위치 (타일 좌표, 이동 중에는 실수).</summary>
        public double Y;

        /// <summary>직전 스텝 위치 (View 보간용).</summary>
        public double PrevX;

        /// <summary>직전 스텝 위치 (View 보간용).</summary>
        public double PrevY;

        /// <summary>가는 중이거나 일하는 스테이션 ID. 없으면 null.</summary>
        public string TargetStation;

        /// <summary>가는 중이거나 서 있는 workSpot.</summary>
        public GridPos TargetSpot;

        /// <summary>TargetSpot이 유효한지.</summary>
        public bool HasTargetSpot;

        /// <summary>남의 스테이션을 돕는 중인지 (겸업).</summary>
        public bool Helping;

        /// <summary>남은 경로 (다음 칸부터).</summary>
        public List<GridPos> Path = new List<GridPos>();

        /// <summary>다음 판단까지 남은 시간(초).</summary>
        public double DecisionTimer;

        /// <summary>잡고 있는 운반 일. 없으면 null.</summary>
        public HaulTask Task;

        /// <summary>운반 일을 잡고 있던 누적 시간(초). 운반 시간 비율 측정용.</summary>
        public double HaulSeconds;

        /// <summary>누적 시간(초).</summary>
        public double TotalSeconds;

        /// <summary>바라보는 방향 x (-1, 0, 1). 상호작용 때는 대상 쪽.</summary>
        public int FaceX = 1;

        /// <summary>바라보는 방향 y (-1, 0, 1).</summary>
        public int FaceY;

        /// <summary>끝내기로 한 처리 중 아이템 (그 아이템이 끝날 때까지 자리를 떠나지 않는다). 없으면 -1.</summary>
        public int CommitItem = -1;

        /// <summary>도우러 간 스테이션 index (M1.10R, 한 묶음을 끝낼 때까지 머문다). 없으면 -1.</summary>
        public int HelpIndex = -1;

        /// <summary>고용한 날 (누적 일수, 시작 직원은 0). 월급 일할 계산에 쓴다.</summary>
        public double HiredDay;

        /// <summary>해고됨 (M1.9): 새 일을 잡지 않고, 하던 운반이 끝나면(또는 놓을 수 있으면) 공장을 떠난다.</summary>
        public bool Fired;

        /// <summary>도우러 가서 맡은 투입 대차 (그 대차가 빌 때까지가 한 묶음). 없으면 -1.</summary>
        public int HelpCartId = -1;

        /// <summary>도우러 가서 처리하기 시작한 아이템 (조립·포장은 1건이 한 묶음). 없으면 -1.</summary>
        public int HelpItem = -1;

        /// <summary>끄는 대차가 있는 칸 (M1.10R: 대차는 직원 한 칸 뒤를 따라온다). 직원이 TrailTo에서 다음 칸으로 가는 만큼 대차도 TrailFrom → TrailTo로 간다.</summary>
        public GridPos TrailFrom;

        /// <summary>직원이 마지막으로 지난 칸 중심 (끄는 대차가 향하는 칸).</summary>
        public GridPos TrailTo;

        /// <summary>끄는 대차를 넣을 칸 (경로를 다시 찾을 때 그 칸을 지나가게). HasHaulDest가 false면 없음.</summary>
        public GridPos HaulDest;

        /// <summary>HaulDest가 유효한지.</summary>
        public bool HasHaulDest;

        /// <summary>지금 서 있는 칸 (반올림).</summary>
        public GridPos Tile => new GridPos((int)Math.Round(X), (int)Math.Round(Y));

        /// <summary>stationId에서 실제로 작업 중인지 (자리에 도착해 Working 상태).</summary>
        public bool IsWorkingAt(string stationId) => State == WorkerState.Working && TargetStation == stationId;
    }
}
