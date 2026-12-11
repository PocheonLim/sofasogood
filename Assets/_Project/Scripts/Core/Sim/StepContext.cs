using SofaSoGood.Core.Data;
using SofaSoGood.Core.Path;

namespace SofaSoGood.Core.Sim
{
    /// <summary>시스템과 커맨드에 넘기는 스텝 공통 정보.</summary>
    public sealed class StepContext
    {
        /// <summary>스텝 길이(초, 1배속 기준).</summary>
        public double Dt;

        /// <summary>로드·검증된 게임 데이터.</summary>
        public DataSet Data;

        /// <summary>결정론 난수.</summary>
        public Rng Rng;

        /// <summary>이벤트 출력.</summary>
        public IEventSink Events;

        /// <summary>디버그 커맨드 허용 여부 (개발 빌드·에디터).</summary>
        public bool AllowDebug;

        /// <summary>현재 공장 정의.</summary>
        public FactoryDef Factory;

        /// <summary>현재 공장 걷기 맵.</summary>
        public GridMap Map;

        /// <summary>경로 탐색기 (버퍼 재사용).</summary>
        public AStar PathFinder;

        /// <summary>대차 밀기·당기기 탐색기 (버퍼 재사용).</summary>
        public CartPlanner CartPlanner;

        /// <summary>물건 자리 목록.</summary>
        public Model.SpotTable Spots;

        /// <summary>이번 스텝에 넘은 달력 경계 (ClockSystem이 매 스텝 채운다).</summary>
        public CalendarBoundary Boundary;
    }

    /// <summary>한 스텝 동안 넘은 달력 경계.</summary>
    public struct CalendarBoundary
    {
        /// <summary>새 날이 시작됐다.</summary>
        public bool DayStarted;

        /// <summary>새 주가 시작됐다.</summary>
        public bool WeekStarted;

        /// <summary>새 달이 시작됐다 (= 지난달이 끝났다).</summary>
        public bool MonthStarted;

        /// <summary>새 해가 시작됐다.</summary>
        public bool YearStarted;
    }

    /// <summary>Simulation.Step 안에서 순서대로 도는 시스템.</summary>
    public interface ISimSystem
    {
        /// <summary>한 스텝 진행한다.</summary>
        void Step(GameState s, StepContext ctx);
    }
}
