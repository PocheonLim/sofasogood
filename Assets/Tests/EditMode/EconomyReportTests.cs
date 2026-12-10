using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using SofaSoGood.Core.Data;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Sim;
using SofaSoGood.Core.Systems;

namespace SofaSoGood.Tests.EditMode
{
    /// <summary>
    /// 경제 측정 (M1.7, 출력만): 직원 1~4명이 일감을 채워 일할 때의 월 매출·지출·이익,
    /// 그리고 실제 제안을 자동 수락하며 3개월 플레이한 월별 매출·지출·현금.
    /// </summary>
    public class EconomyReportTests
    {
        DataSet _data;

        [SetUp]
        public void SetUp()
        {
            _data = TestData.Load();
            _data.Events.Breakdown.DailyChancePerMachine = TestData.LoadReal().Events.Breakdown.DailyChancePerMachine; // 경제는 고장 포함 (봇이 바로 수리를 부른다)
        }

        /// <summary>품목 평균 단가 = 단가 범위 중간 × 그 품목을 주는 거래처 배율 평균.</summary>
        double AvgFee(string product)
        {
            var p = _data.Product(product);
            var mult = _data.Clients.Where(c => c.Products.ContainsKey(product)).Select(c => c.FeeMultiplier).DefaultIfEmpty(1.0).Average();
            return (p.SubcontractFee.Min + p.SubcontractFee.Max) / 2.0 * mult;
        }

        [Test]
        public void Saturated_Economy_Report()
        {
            var soak = new LogisticsSoakTests();
            soak.SetUp();
            long rent = _data.Config.RentPerMonth[_data.Config.StartFactory];
            TestContext.WriteLine("[econ-sat] 직원 | 월 생산 | 월 매출 | 월급 | 임대료 | 지출 | 이익 | 매출/지출");
            foreach (int crew in new[] { 1, 2, 3, 4 })
            {
                double units = 0, revenue = 0, salaries = 0;
                var seeds = new ulong[] { 1, 2, 3 };
                foreach (ulong seed in seeds)
                {
                    var r = soak.Saturated(seed, crew);
                    units += r.PerMonth;
                    revenue += r.ByProduct.Sum(kv => kv.Value * AvgFee(kv.Key)) / 2.0;
                    salaries += r.Salaries;
                }
                units /= seeds.Length; revenue /= seeds.Length; salaries /= seeds.Length;
                double cost = salaries + rent;
                TestContext.WriteLine($"[econ-sat] {crew}명 | {units:F1}개 | {revenue:F0} | {salaries:F0} | {rent} | {cost:F0} | {revenue - cost:F0} | {revenue / cost:F2}");
            }
            Assert.Pass();
        }

        /// <summary>실제 플레이 정책: 제안이 오면 진행 주문 한도 안에서 바로 수락한다.</summary>
        /// <summary>인원별 담당: 1명 가공, 2명 가공·조립(새 게임 시작), 3명 +엣지, 4명 +포장.</summary>
        internal static readonly string[][] Crews =
        {
            new[] { "st_cut" },
            new[] { "st_cut", "st_asm" },
            new[] { "st_cut", "st_edge", "st_asm" },
            new[] { "st_cut", "st_edge", "st_asm", "st_pack" },
        };

        /// <summary>"골라 받기" 봇의 인원별 하루 처리량 가정 (M1.7R2: 인원마다 0.3~1.1을 훑어 2~3월 매출/지출이 가장 좋은 값, 시드 5개). 출력용 리포트에서만 쓴다.</summary>
        internal static readonly double[] CrewUnitsPerDay = { 0.12, 0.3, 0.45, 0.92 };

        /// <summary>
        /// 실제 플레이 정책. smart=false: 한도 안에서 오는 대로 다 받는다.
        /// smart=true(골라 받기, SPEC 5.1): 첫날 쉬운 제안은 받고, 그 뒤로는 남은 진행 수량 + 이 제안 수량을 인원별 하루 처리량으로 나눈 날 + 여유 3일이 납기 안이면 받는다.
        /// </summary>
        internal static List<MonthReport> PlayAutoAccept(DataSet data, ulong seed, int crew, int months, out int late, out int done, int maxOpen = int.MaxValue, bool smart = false)
            => PlayAutoAccept(data, seed, crew, months, out late, out done, out _, maxOpen, smart);

        /// <summary>위와 같고 첫 입금 날(누적 일수, 없으면 -1)도 돌려준다.</summary>
        internal static List<MonthReport> PlayAutoAccept(DataSet data, ulong seed, int crew, int months, out int late, out int done, out double firstPaidDay, int maxOpen = int.MaxValue, bool smart = false)
        {
            var s = Simulation.NewGame(data, seed); // TestData는 4명(가공·엣지·조립·포장)으로 시작
            var sim = new Simulation(data, s);
            var keep = Crews[crew - 1];
            s.Workers.RemoveAll(w => System.Array.IndexOf(keep, w.Assignment) < 0);
            var cfg = data.Config;
            int steps = (int)System.Math.Round(months * cfg.WeeksPerMonth * cfg.DaysPerWeek * cfg.SecondsPerDay / cfg.SimStep) + 2;
            firstPaidDay = -1;
            for (int k = 0; k < steps; k++)
            {
                sim.Step(cfg.SimStep);
                foreach (var st in s.Stations) if (st.Broken && !st.RepairCalled) sim.Enqueue(new CallRepairCommand(st.Id)); // 고장 나면 바로 수리 (M1.8)
                if (firstPaidDay < 0 && s.Orders.Any(x => x.State == OrderState.Done)) firstPaidDay = s.TotalDays;
                foreach (var o in s.Offers.ToList())
                {
                    if (!AcceptOfferCommand.CanAccept(s, sim.Factory) || s.OpenOrderCount() >= maxOpen) break;
                    if (smart && !(s.Orders.Count == 0 && s.TotalDays < 1)) // 첫날 쉬운 제안은 늘 받는다
                    {
                        int backlog = s.Orders.Where(x => x.State != OrderState.Done).Sum(x => x.Qty - x.Delivered);
                        if ((backlog + o.Qty) / CrewUnitsPerDay[crew - 1] + 3 > o.LeadDays) continue;
                    }
                    sim.Enqueue(new AcceptOfferCommand(o.Id));
                    sim.ApplyCommands();
                }
            }
            late = s.Orders.Count(o => o.LateDays > 0 || o.State == OrderState.Late);
            done = s.Orders.Count(o => o.State == OrderState.Done);
            return s.Reports.ToList();
        }

        /// <summary>
        /// 경제 판정 (M1.7R2): 골라 받기 봇으로 3개월, 시드 3개. 판정은 2~3월 매출/지출 (첫 달 제외).
        /// 목표: 2명 ≥ 0.9이고 현금 바닥 없음, 3명 ≥ 1.1, 4명 1.15~1.3. 출력만 한다 (정밀 밸런스는 M8).
        /// </summary>
        /// <summary>골라 받기 판정 시드 (SPEC 5.1: 3개). 지출에는 수리비·퇴직금도 넣는다 (M1.8).</summary>
        static readonly ulong[] SmartSeeds = { 1, 2, 3 };

        [Test]
        public void Smart_TwoToThreeMonths_Report()
        {
            foreach (int crew in new[] { 1, 2, 3, 4 })
            {
                long rev23 = 0, cost23 = 0, minCash = long.MaxValue;
                var firsts = new List<string>();
                foreach (ulong seed in SmartSeeds)
                {
                    var reps = PlayAutoAccept(_data, seed, crew, 3, out int late, out int done, out double first, smart: true);
                    string months = string.Join(" / ", reps.Select(r => $"{r.Month}월 매출 {r.Revenue} 지출 {r.Salaries + r.Rent} 현금 {r.CashEnd}"));
                    TestContext.WriteLine($"[econ-smart] {crew}명 seed {seed}: {months} | 완료 {done} 지연 {late} | 첫 입금 {first:F1}일");
                    firsts.Add(first.ToString("F1"));
                    for (int m = 0; m < reps.Count; m++)
                    {
                        if (m > 0) { rev23 += reps[m].Revenue; cost23 += reps[m].Salaries + reps[m].Rent + reps[m].Repairs + reps[m].Severance; }
                        minCash = System.Math.Min(minCash, reps[m].CashEnd);
                    }
                }
                TestContext.WriteLine($"[econ-judge] {crew}명: 2~3월 매출/지출 {(double)rev23 / cost23:F2} (월 평균 매출 {rev23 / (2 * SmartSeeds.Length)}, 지출 {cost23 / (2 * SmartSeeds.Length)}, 시드 {SmartSeeds.Length}개) | 최저 현금 {minCash} | 첫 입금 {string.Join("/", firsts)}일");
            }
            Assert.Pass();
        }
    }
}
