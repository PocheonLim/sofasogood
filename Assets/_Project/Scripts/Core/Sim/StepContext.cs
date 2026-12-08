using SofaSoGood.Core.Data;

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
    }

    /// <summary>Simulation.Step 안에서 순서대로 도는 시스템.</summary>
    public interface ISimSystem
    {
        /// <summary>한 스텝 진행한다.</summary>
        void Step(GameState s, StepContext ctx);
    }
}
