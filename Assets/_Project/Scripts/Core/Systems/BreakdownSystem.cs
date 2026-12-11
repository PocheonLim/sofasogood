using SofaSoGood.Core.Model;
using SofaSoGood.Core.Sim;

namespace SofaSoGood.Core.Systems
{
    /// <summary>
    /// 고장 (SPEC 7.7, M1.8): 매일 시작에 기계 스테이션마다 dailyChancePerMachine 확률로 고장. 고장 나면 작업이 멈춘다 (ProductionSystem 속도 0).
    /// 고장 나면 수리 기사를 자동으로 부른다 (M1 플레이테스트 피드백): repairCost를 바로 내고 정산의 수리비에 적는다.
    /// techArrivalDays 뒤 기사가 오고 repairDays 뒤 고친다.
    /// </summary>
    public sealed class BreakdownSystem : ISimSystem
    {
        /// <inheritdoc />
        public void Step(GameState s, StepContext ctx)
        {
            var b = ctx.Data.Events.Breakdown;
            for (int i = 0; i < s.Stations.Count; i++)
            {
                var st = s.Stations[i];
                if (!st.Broken || !st.RepairCalled) continue;
                if (st.RepairDoneDay < 0 && s.TotalDays + 1e-9 >= st.TechArriveDay) st.RepairDoneDay = st.TechArriveDay + b.RepairDays;
                if (st.RepairDoneDay >= 0 && s.TotalDays + 1e-9 >= st.RepairDoneDay)
                {
                    st.Broken = false;
                    st.RepairCalled = false;
                    st.TechArriveDay = -1;
                    st.RepairDoneDay = -1;
                    s.SinceProgress = 0;
                    ctx.Events.Emit(new StationRepaired(st.Id));
                }
            }
            if (!ctx.Boundary.DayStarted) return;
            for (int i = 0; i < s.Stations.Count; i++)
            {
                var st = s.Stations[i];
                if (st.Broken || ctx.Spots.MainOf[i] != i || !ctx.Data.Process(st.Process).HasMachine) continue; // 가공 라인의 두 작업 자리는 기계 한 대
                if (ctx.Rng.Chance(b.DailyChancePerMachine)) Break(s, ctx, st);
            }
        }

        /// <summary>스테이션을 고장 내고 수리 기사를 자동으로 부른다 (기계 공정만). 처리 중인 아이템은 그대로 멈춘다.</summary>
        public static void Break(GameState s, StepContext ctx, StationState st)
        {
            if (st.Broken || !ctx.Data.Process(st.Process).HasMachine) return;
            st.Broken = true;
            st.RepairDoneDay = -1;
            ctx.Events.Emit(new StationBroken(st.Id));
            // 자동 수리 호출: 수리비는 바로 지출되고 이번 달 정산에 기록된다
            var b = ctx.Data.Events.Breakdown;
            st.RepairCalled = true;
            st.TechArriveDay = s.TotalDays + b.TechArrivalDays;
            s.Cash -= b.RepairCost;
            s.MonthRepairs += b.RepairCost;
            ctx.Events.Emit(new RepairCalled(st.Id, b.RepairCost));
        }

        /// <summary>수리 기사가 와서 고치는 중인지.</summary>
        public static bool Repairing(StationState st) => st.Broken && st.RepairDoneDay >= 0;
    }
}
