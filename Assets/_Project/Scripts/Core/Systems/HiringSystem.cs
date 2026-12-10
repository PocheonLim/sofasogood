using SofaSoGood.Core.Sim;

namespace SofaSoGood.Core.Systems
{
    /// <summary>고용 (SPEC 7.8, M1.9): 매월 1일에 지원자 candidatesPerMonth명을 새로 뽑는다 (지난달 지원자는 떠난다). 첫 달 지원자는 새 게임에서 만든다.</summary>
    public sealed class HiringSystem : ISimSystem
    {
        /// <inheritdoc />
        public void Step(GameState s, StepContext ctx)
        {
            if (!ctx.Boundary.MonthStarted || s.TotalDays < 1) return;
            s.Candidates = WorkerOps.CreateCandidates(s, ctx.Data, ctx.Rng, false);
            ctx.Events.Emit(new CandidatesArrived(s.Candidates.Count));
        }
    }
}
