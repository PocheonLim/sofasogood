using SofaSoGood.Core.Sim;

namespace SofaSoGood.Core.Systems
{
    /// <summary>
    /// 스텝 시작 물류 검사 (M1.5R): 자재 적재 대차 닫기, 정체 시간 누적과 정체 경고.
    /// Step 순서: Clock → Logistics → Worker → Production.
    /// </summary>
    public sealed class LogisticsSystem : ISimSystem
    {
        /// <inheritdoc />
        public void Step(GameState s, StepContext ctx)
        {
            Logistics.CloseMaterialCartIfDone(s, ctx);
            s.SinceProgress += ctx.Dt;
            for (int i = 0; i < s.Stations.Count; i++)
                if (s.Stations[i].Broken) { s.SinceProgress = 0; break; } // 고장으로 멈춘 것은 교착이 아니다 (M1.8)
            if (s.StallWarned || s.SinceProgress < ctx.Data.Balance.Logistics.StallWarnSeconds) return;
            if (!Logistics.HasUnfinished(s, ctx)) return;
            s.StallWarned = true;
            s.StallReason = Logistics.StallReason(s, ctx);
            ctx.Events.Emit(new StallWarning(s.StallReason, s.SinceProgress));
        }
    }
}
