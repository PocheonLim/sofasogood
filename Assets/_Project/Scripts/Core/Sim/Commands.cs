namespace SofaSoGood.Core.Sim
{
    /// <summary>GameState를 바꾸는 유일한 경로. 다음 스텝 시작에 처리된다.</summary>
    public interface ICommand
    {
        /// <summary>커맨드를 적용한다. 조건이 맞지 않으면 아무것도 하지 않는다.</summary>
        void Execute(GameState s, StepContext ctx);
    }

    /// <summary>배속 변경. 인덱스는 config.speeds 기준, 디버그 허용 시 speeds.Count = debugSpeed.</summary>
    public sealed class SetSpeedCommand : ICommand
    {
        /// <summary>바꿀 배속 인덱스.</summary>
        public readonly int SpeedIndex;

        /// <summary>배속 인덱스로 만든다.</summary>
        public SetSpeedCommand(int speedIndex) { SpeedIndex = speedIndex; }

        /// <inheritdoc />
        public void Execute(GameState s, StepContext ctx)
        {
            if (!SpeedTable.IsValidIndex(ctx.Data.Config, SpeedIndex, ctx.AllowDebug)) return;
            if (s.SpeedIndex == SpeedIndex) return;
            s.SpeedIndex = SpeedIndex;
            ctx.Events.Emit(new SpeedChanged(SpeedIndex));
        }
    }
}
