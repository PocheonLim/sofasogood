using System.Collections.Generic;
using NUnit.Framework;
using SofaSoGood.Core.Data;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Sim;

namespace SofaSoGood.Tests
{
    public class CalendarTests
    {
        DataSet _data;
        ConfigDef C => _data.Config;

        [SetUp]
        public void SetUp() => _data = TestData.Load();

        [Test]
        public void StartIsYear1Month1Week1Day1()
        {
            var d = Calendar.FromTotalDays(C, 0);
            Assert.AreEqual((1, 1, 1, 1, 1), (d.Year, d.Month, d.Week, d.Day, d.DayOfMonth));
        }

        [Test]
        public void MonthIs28Days()
        {
            Assert.AreEqual(28, Calendar.DaysPerMonth(C));
            var last = Calendar.FromDayIndex(C, 27);
            Assert.AreEqual((1, 4, 7, 28), (last.Month, last.Week, last.Day, last.DayOfMonth));
            var next = Calendar.FromDayIndex(C, 28);
            Assert.AreEqual((2, 1, 1, 1), (next.Month, next.Week, next.Day, next.DayOfMonth));
        }

        [Test]
        public void WeekBoundary()
        {
            Assert.AreEqual(1, Calendar.FromDayIndex(C, 6).Week);
            Assert.AreEqual(7, Calendar.FromDayIndex(C, 6).Day);
            Assert.AreEqual(2, Calendar.FromDayIndex(C, 7).Week);
            Assert.AreEqual(1, Calendar.FromDayIndex(C, 7).Day);
        }

        [Test]
        public void YearBoundary()
        {
            int dpy = Calendar.DaysPerYear(C);
            Assert.AreEqual(336, dpy);
            var last = Calendar.FromDayIndex(C, dpy - 1);
            Assert.AreEqual((1, 12, 4, 7), (last.Year, last.Month, last.Week, last.Day));
            var first = Calendar.FromDayIndex(C, dpy);
            Assert.AreEqual((2, 1, 1, 1), (first.Year, first.Month, first.Week, first.Day));
        }

        [Test]
        public void FractionalDaysStayOnSameDay()
        {
            Assert.AreEqual(0, Calendar.FromTotalDays(C, 0.999).DayIndex);
            Assert.AreEqual(1, Calendar.FromTotalDays(C, 1.0).DayIndex);
        }

        [Test]
        public void ClockSystem_OneDayTakesSecondsPerDay_AndEmitsBoundaries()
        {
            var sim = new Simulation(_data, Simulation.NewGame(_data, 1));
            var events = new List<SimEvent>();
            int stepsPerDay = (int)System.Math.Round(C.SecondsPerDay / C.SimStep);
            int days = 0, weeks = 0, months = 0, years = 0;
            int totalSteps = stepsPerDay * Calendar.DaysPerYear(C) + 2;
            for (int i = 0; i < totalSteps; i++)
            {
                sim.Step(C.SimStep);
                events.Clear();
                sim.DrainEvents(events);
                foreach (var e in events)
                {
                    if (!(e is DayStarted ds)) continue;
                    days++;
                    if (ds.Date.Day == 1) weeks++;
                    if (ds.Date.DayOfMonth == 1) months++;
                    if (ds.Date.DayOfMonth == 1 && ds.Date.Month == 1) years++;
                }
            }
            // 시작일(0일차)은 경계를 넘지 않으므로 1년 = 336번의 새 날, 48주, 12달, 1년
            Assert.AreEqual(336, days);
            Assert.AreEqual(48, weeks);
            Assert.AreEqual(12, months);
            Assert.AreEqual(1, years);
            Assert.AreEqual(2, sim.Date.Year);
        }

        [Test]
        public void ClockSystem_FirstDayBoundaryAtSecondsPerDay()
        {
            var sim = new Simulation(_data, Simulation.NewGame(_data, 1));
            int stepsPerDay = (int)System.Math.Round(C.SecondsPerDay / C.SimStep);
            for (int i = 0; i < stepsPerDay - 1; i++) sim.Step(C.SimStep);
            Assert.AreEqual(0, sim.Date.DayIndex);
            sim.Step(C.SimStep);
            Assert.AreEqual(1, sim.Date.DayIndex);
        }
    }
}
