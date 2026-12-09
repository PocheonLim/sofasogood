using System;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Sim;

namespace SofaSoGood.Core.Systems
{
    /// <summary>시간 진행과 일·주·월·년 경계 판정. 경계 플래그는 같은 스텝의 뒤 시스템이 읽는다.</summary>
    public sealed class ClockSystem : ISimSystem
    {
        /// <inheritdoc />
        public void Step(GameState s, StepContext ctx)
        {
            var c = ctx.Data.Config;
            int before = (int)Math.Floor(s.TotalDays + 1e-9);
            s.TotalDays += Calendar.SecondsToDays(c, ctx.Dt);
            int after = (int)Math.Floor(s.TotalDays + 1e-9);

            ctx.Boundary = default;
            if (after == before) return;

            var date = Calendar.FromDayIndex(c, after);
            ctx.Boundary.DayStarted = true;
            ctx.Boundary.WeekStarted = date.Day == 1;
            ctx.Boundary.MonthStarted = date.DayOfMonth == 1;
            ctx.Boundary.YearStarted = date.DayOfMonth == 1 && date.Month == 1;
            ctx.Events.Emit(new DayStarted(date));
        }
    }
}
