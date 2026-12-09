using System;
using SofaSoGood.Core.Data;

namespace SofaSoGood.Core.Model
{
    /// <summary>달력 날짜. 모든 값은 1부터 센다 (1년차 1월 1주 1일 = 게임 시작일).</summary>
    [Serializable]
    public struct CalendarDate : IEquatable<CalendarDate>
    {
        /// <summary>연차 (1~).</summary>
        public int Year;

        /// <summary>월 (1~monthsPerYear).</summary>
        public int Month;

        /// <summary>주 (1~weeksPerMonth).</summary>
        public int Week;

        /// <summary>주 안의 날 (1~daysPerWeek).</summary>
        public int Day;

        /// <summary>달 안의 날 (1~daysPerMonth).</summary>
        public int DayOfMonth;

        /// <summary>게임 시작부터 지난 날 수 (0~).</summary>
        public int DayIndex;

        /// <inheritdoc />
        public bool Equals(CalendarDate o) => DayIndex == o.DayIndex;

        /// <inheritdoc />
        public override bool Equals(object obj) => obj is CalendarDate o && Equals(o);

        /// <inheritdoc />
        public override int GetHashCode() => DayIndex;

        /// <inheritdoc />
        public override string ToString() => $"Y{Year} M{Month} W{Week} D{Day}";
    }

    /// <summary>누적 일수(totalDays) ↔ 달력 변환 (SPEC 5장). 한 달 = daysPerWeek × weeksPerMonth.</summary>
    public static class Calendar
    {
        /// <summary>한 달의 날 수.</summary>
        public static int DaysPerMonth(ConfigDef c) => c.DaysPerWeek * c.WeeksPerMonth;

        /// <summary>한 해의 날 수.</summary>
        public static int DaysPerYear(ConfigDef c) => DaysPerMonth(c) * c.MonthsPerYear;

        /// <summary>1배속 초 → 일.</summary>
        public static double SecondsToDays(ConfigDef c, double seconds) => seconds / c.SecondsPerDay;

        /// <summary>누적 일수의 달력 날짜.</summary>
        public static CalendarDate FromTotalDays(ConfigDef c, double totalDays)
        {
            int dayIndex = (int)Math.Floor(totalDays + 1e-9);
            if (dayIndex < 0) dayIndex = 0;
            return FromDayIndex(c, dayIndex);
        }

        /// <summary>시작부터 지난 날 수의 달력 날짜.</summary>
        public static CalendarDate FromDayIndex(ConfigDef c, int dayIndex)
        {
            int dpm = DaysPerMonth(c);
            int dpy = DaysPerYear(c);
            int inYear = dayIndex % dpy;
            int inMonth = inYear % dpm;
            return new CalendarDate
            {
                DayIndex = dayIndex,
                Year = dayIndex / dpy + 1,
                Month = inYear / dpm + 1,
                Week = inMonth / c.DaysPerWeek + 1,
                Day = inMonth % c.DaysPerWeek + 1,
                DayOfMonth = inMonth + 1,
            };
        }
    }
}
