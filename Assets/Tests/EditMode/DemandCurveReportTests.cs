using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using NUnit.Framework;
using SofaSoGood.Core.Data;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Sim;
using SofaSoGood.Core.Systems;

namespace SofaSoGood.Tests
{
    /// <summary>
    /// M4 수요 곡선 측정 (출력만, docs/specs/M4.md 5장): 실제 새 게임, 고장 포함, 개입 없음.
    /// 2명 고정 / 3명 / 4명 / 봇 고용(2명 시작, 남은 수량이 쌓이면 한 명씩, 최대 4명). 시드 1~8, 1년.
    /// 결과는 TestResults/demand_curve.md. 오래 걸려서 Explicit (이름으로 골라 돌린다).
    /// </summary>
    [Explicit("리포트: 오래 걸린다")]
    public class DemandCurveReportTests
    {
        /// <summary>봇: 진행 주문의 남은 수량이 직원 수 × 이 값 이상이면 고용 (고용 뒤 2주는 쉰다).</summary>
        const double BotBacklogPerWorker = 3.0;
        const int BotMaxWorkers = 4, BotCooldownDays = 14;

        sealed class Run
        {
            public long[] Revenue = new long[12], Profit = new long[12];
            public int[] Late = new int[12], Workers = new int[12];
            public double[] Busy = new double[12];
            public int Stalls;
        }

        [Test]
        public void DemandCurve_OneYear_Report()
        {
            var modes = new[] { "2명", "3명", "4명", "봇 고용" };
            var results = new Dictionary<string, List<Run>>();
            foreach (var mode in modes)
            {
                results[mode] = new List<Run>();
                for (ulong seed = 1; seed <= 8; seed++) results[mode].Add(Play(mode, seed));
            }
            var sb = new StringBuilder();
            sb.AppendLine("| 인원 | 월 | 매출 | 이익 | 지연 | 바쁨 | (봇) 인원 |");
            sb.AppendLine("| --- | --- | --- | --- | --- | --- | --- |");
            foreach (var mode in modes)
            {
                var rs = results[mode];
                for (int m = 0; m < 12; m++)
                    sb.AppendLine($"| {(m == 0 ? mode : "")} | {m + 1} | {rs.Average(r => r.Revenue[m]):F0} | {rs.Average(r => r.Profit[m]):F0} | {rs.Average(r => r.Late[m]):F1} | {rs.Average(r => r.Busy[m]) * 100:F0}% | {rs.Average(r => r.Workers[m]):F1} |");
            }
            sb.AppendLine();
            sb.AppendLine("| 인원 | 1년 이익 | 1~2월 | 3~4월 | 5~9월 | 10~12월 | 1년 지연 | 멈춤 |");
            sb.AppendLine("| --- | --- | --- | --- | --- | --- | --- | --- |");
            foreach (var mode in modes)
            {
                var rs = results[mode];
                double P(int a, int b) => rs.Average(r => r.Profit.Skip(a).Take(b - a).Sum());
                sb.AppendLine($"| {mode} | {P(0, 12):F0} ({rs.Min(r => r.Profit.Sum())}~{rs.Max(r => r.Profit.Sum())}) | {P(0, 2):F0} | {P(2, 4):F0} | {P(4, 9):F0} | {P(9, 12):F0} | {rs.Average(r => r.Late.Sum()):F1} | {rs.Sum(r => r.Stalls)} |");
            }
            sb.AppendLine();
            foreach (var mode in modes)
                sb.AppendLine($"{mode} 시드별 1년 이익: " + string.Join(", ", results[mode].Select(r => r.Profit.Sum())) + " · 매출: " + string.Join(", ", results[mode].Select(r => r.Revenue.Sum())));
            Directory.CreateDirectory("TestResults");
            File.WriteAllText("TestResults/demand_curve.md", sb.ToString());
            TestContext.WriteLine(sb.ToString());
            Assert.Pass();
        }

        Run Play(string mode, ulong seed)
        {
            var d = TestData.LoadReal();
            int start = mode == "3명" ? 3 : mode == "4명" ? 4 : 2;
            d.Config.StartWorkers = start;
            var sim = new Simulation(d, Simulation.NewGame(d, seed));
            var s = sim.State;
            var run = new Run();
            var events = new List<SimEvent>();
            int perDay = (int)Math.Round(d.Config.SecondsPerDay / d.Config.SimStep);
            int dpm = Calendar.DaysPerMonth(d.Config);
            double lastHire = -999;
            var rng = new Rng(Rng.CreateState(seed * 7919UL + 13UL));
            double busy = 0, total = 0;
            int settled = 0;
            for (int day = 0; day < dpm * 12 + 1; day++)
            {
                int month = Math.Min(11, day / dpm);
                if (mode == "봇 고용" && s.Workers.Count < BotMaxWorkers && day - lastHire >= BotCooldownDays)
                {
                    int left = s.Orders.Where(o => o.Kind == OrderKind.Retail && o.State != OrderState.Done).Sum(Stock.Remaining);
                    if (left >= s.Workers.Count * BotBacklogPerWorker)
                    {
                        var w = WorkerOps.CreateRandom(s, d, rng, null, WorkerSystem.FreeTileNear(s, sim.Context.Map, WorkerOps.HomeSpot(sim.Factory, null)));
                        w.HiredDay = Math.Floor(s.TotalDays + 1e-9);
                        s.Workers.Add(w);
                        lastHire = day;
                    }
                }
                for (int i = 0; i < perDay; i++)
                {
                    sim.Step(d.Config.SimStep);
                    foreach (var w in s.Workers) { total++; if (w.State != WorkerState.Idle) busy++; }
                }
                sim.DrainEvents(events);
                foreach (var e in events)
                {
                    if (e is MonthSettled me && settled < 12)
                    {
                        run.Revenue[settled] = me.Report.Revenue;
                        run.Profit[settled] = me.Report.Profit;
                        settled++;
                    }
                    else if (e is OrderLate ol && s.Order(ol.OrderId)?.Kind == OrderKind.Retail) run.Late[month]++;
                    else if (e is StallWarning) run.Stalls++;
                }
                events.Clear();
                if ((day + 1) % dpm == 0 && day < dpm * 12)
                {
                    run.Busy[month] = total > 0 ? busy / total : 0;
                    run.Workers[month] = s.Workers.Count;
                    busy = total = 0;
                }
            }
            return run;
        }
    }
}
