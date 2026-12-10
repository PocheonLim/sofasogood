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
        public void SetUp() => _data = TestData.Load();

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

        /// <summary>"잘 돌리는" 수락 판단용 인원별 하루 생산량 (포화 측정 근사, 출력용 리포트에서만 쓴다).</summary>
        static readonly double[] CrewUnitsPerDay = { 0.15, 0.45, 0.66, 0.92 };

        /// <summary>
        /// 실제 플레이 정책. smart=false: 한도 안에서 오는 대로 다 받는다.
        /// smart=true: 남은 진행 수량 + 이 제안 수량을 인원별 하루 생산량으로 나눈 날 + 여유 3일이 납기 안이면 받는다.
        /// </summary>
        internal static List<MonthReport> PlayAutoAccept(DataSet data, ulong seed, int crew, int months, out int late, out int done, int maxOpen = int.MaxValue, bool smart = false)
        {
            var s = Simulation.NewGame(data, seed); // TestData는 4명(가공·엣지·조립·포장)으로 시작
            var sim = new Simulation(data, s);
            var keep = Crews[crew - 1];
            s.Workers.RemoveAll(w => System.Array.IndexOf(keep, w.Assignment) < 0);
            var cfg = data.Config;
            int steps = (int)System.Math.Round(months * cfg.WeeksPerMonth * cfg.DaysPerWeek * cfg.SecondsPerDay / cfg.SimStep) + 2;
            for (int k = 0; k < steps; k++)
            {
                sim.Step(cfg.SimStep);
                foreach (var o in s.Offers.ToList())
                {
                    if (!AcceptOfferCommand.CanAccept(s, sim.Factory) || s.OpenOrderCount() >= maxOpen) break;
                    if (smart)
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

        [Test]
        public void AutoAccept_ThreeMonths_Report()
        {
            foreach (int crew in new[] { 1, 2, 3, 4 })
            {
                long rev = 0, cost = 0, rev23 = 0, cost23 = 0, minCash = long.MaxValue;
                foreach (ulong seed in new ulong[] { 1, 2, 3 })
                {
                    var reps = PlayAutoAccept(_data, seed, crew, 3, out int late, out int done);
                    string months = string.Join(" / ", reps.Select(r => $"{r.Month}월 매출 {r.Revenue} 지출 {r.Salaries + r.Rent} 현금 {r.CashEnd}"));
                    TestContext.WriteLine($"[econ-play] {crew}명 seed {seed}: {months} | 완료 {done} 지연 {late}");
                    for (int m = 0; m < reps.Count; m++)
                    {
                        rev += reps[m].Revenue; cost += reps[m].Salaries + reps[m].Rent;
                        if (m > 0) { rev23 += reps[m].Revenue; cost23 += reps[m].Salaries + reps[m].Rent; }
                        minCash = System.Math.Min(minCash, reps[m].CashEnd);
                    }
                }
                TestContext.WriteLine($"[econ-sum] {crew}명: 3개월 매출/지출 {(double)rev / cost:F2} (월 평균 매출 {rev / 9}, 지출 {cost / 9}) | 2~3월 {(double)rev23 / cost23:F2} | 최저 현금 {minCash}");
            }
            Assert.Pass();
        }

        /// <summary>
        /// 다음 안 비교 (데이터는 안 바꿈, 출력만): 제안 간격 × 수락 정책별 3개월 매출/지출과 최저 현금 (시드 5개).
        /// 단가 배율 k는 매출에 비례하므로 "4명이 1.2배가 되려면 필요한 k"를 같이 적는다.
        /// </summary>
        [Test]
        public void NextPlan_Variants_Report()
        {
            foreach (double mean in new[] { 5.5, 4.0, 3.0, 2.5 })
                foreach (bool smart in new[] { false, true })
                {
                    var data = TestData.Load();
                    data.Offers.MeanDaysBetweenOffers = mean;
                    var line = new System.Text.StringBuilder();
                    double r4 = 0;
                    foreach (int crew in new[] { 1, 2, 3, 4 })
                    {
                        long rev = 0, cost = 0, minCash = long.MaxValue; int late = 0;
                        foreach (ulong seed in new ulong[] { 1, 2, 3, 4, 5 })
                        {
                            var reps = PlayAutoAccept(data, seed, crew, 3, out int l, out _, smart: smart);
                            late += l;
                            foreach (var r in reps) { rev += r.Revenue; cost += r.Salaries + r.Rent; minCash = System.Math.Min(minCash, r.CashEnd); }
                        }
                        double ratio = (double)rev / cost;
                        if (crew == 4) r4 = ratio;
                        line.Append($" | {crew}명 {ratio:F2} 현금≥{minCash} 지연{late}");
                    }
                    TestContext.WriteLine($"[econ-next] 간격 {mean}일 {(smart ? "골라 받기" : "다 받기")}{line} | 4명 1.2배 필요 단가 x{1.2 / r4:F2}");
                }
            Assert.Pass();
        }
    }
}
