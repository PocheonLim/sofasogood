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
        static List<MonthReport> PlayAutoAccept(DataSet data, ulong seed, int crew, int months, out int late, out int done, int maxOpen = int.MaxValue)
        {
            var s = Simulation.NewGame(data, seed);
            var sim = new Simulation(data, s);
            if (crew < s.Workers.Count) s.Workers.RemoveRange(crew, s.Workers.Count - crew);
            var cfg = data.Config;
            int steps = (int)System.Math.Round(months * cfg.WeeksPerMonth * cfg.DaysPerWeek * cfg.SecondsPerDay / cfg.SimStep) + 2;
            for (int k = 0; k < steps; k++)
            {
                sim.Step(cfg.SimStep);
                foreach (var o in s.Offers.ToList())
                {
                    if (!AcceptOfferCommand.CanAccept(s, sim.Factory) || s.OpenOrderCount() >= maxOpen) break;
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
                foreach (ulong seed in new ulong[] { 1, 2, 3 })
                {
                    var reps = PlayAutoAccept(_data, seed, crew, 3, out int late, out int done);
                    string months = string.Join(" / ", reps.Select(r => $"{r.Month}월 매출 {r.Revenue} 지출 {r.Salaries + r.Rent} 현금 {r.CashEnd}"));
                    TestContext.WriteLine($"[econ-play] {crew}명 seed {seed}: {months} | 완료 {done} 지연 {late}");
                }
            Assert.Pass();
        }

        /// <summary>신중한 정책: 진행 주문을 1건씩만 받는다 (1~2명 시작 생존 확인).</summary>
        [Test]
        public void OneAtATime_ThreeMonths_Report()
        {
            foreach (int crew in new[] { 1, 2 })
                foreach (ulong seed in new ulong[] { 1, 2, 3 })
                {
                    var reps = PlayAutoAccept(_data, seed, crew, 3, out int late, out int done, 1);
                    string months = string.Join(" / ", reps.Select(r => $"{r.Month}월 매출 {r.Revenue} 지출 {r.Salaries + r.Rent} 현금 {r.CashEnd}"));
                    TestContext.WriteLine($"[econ-one] {crew}명 seed {seed}: {months} | 완료 {done} 지연 {late}");
                }
            Assert.Pass();
        }

        /// <summary>비교용(데이터는 안 바꿈): 진행 주문 한도와 제안 간격을 바꾸면 4명이 실제로 얼마나 채워지는지.</summary>
        [Test]
        public void AutoAccept_SupplyVariants_Report()
        {
            foreach (var (maxActive, meanDays) in new[] { (3, 5.5), (4, 4.0), (5, 4.0), (5, 3.0) })
            {
                var data = TestData.Load();
                data.Factory(data.Config.StartFactory).MaxActiveOrders = maxActive;
                data.Offers.MeanDaysBetweenOffers = meanDays;
                foreach (int crew in new[] { 2, 4 })
                {
                    double rev23 = 0; long cash = 0; int late = 0;
                    foreach (ulong seed in new ulong[] { 1, 2, 3 })
                    {
                        var reps = PlayAutoAccept(data, seed, crew, 3, out int l, out _);
                        rev23 += (reps[1].Revenue + reps[2].Revenue) / 2.0;
                        cash += reps[2].CashEnd;
                        late += l;
                    }
                    TestContext.WriteLine($"[econ-var] 한도 {maxActive} 간격 {meanDays}일 {crew}명: 2~3월 평균 매출 {rev23 / 3:F0}, 3개월 뒤 현금 {cash / 3}, 지연 {late}건/3판");
                }
            }
            Assert.Pass();
        }
    }
}
