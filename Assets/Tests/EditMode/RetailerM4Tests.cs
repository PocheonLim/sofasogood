using System.Linq;
using NUnit.Framework;
using SofaSoGood.Core.Data;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Sim;
using SofaSoGood.Core.Systems;

namespace SofaSoGood.Tests
{
    /// <summary>M4: 관계 단계, 동시 주문 상한, 가구점 실적, 경리 실장 코멘트, 고용 권유.</summary>
    public class RetailerM4Tests
    {
        DataSet _d;

        [SetUp]
        public void SetUp() => _d = TestData.LoadReal();

        static Simulation Live(DataSet d)
        {
            var sim = OwnKit.Quiet(d);
            sim.State.Retailers.First(r => r.RetailerId == "shop_maru").Open = false; // 햇살만 주문
            return sim;
        }

        [Test]
        public void Stage_FromRelation()
        {
            var rules = _d.Retail.Rules;
            Assert.AreEqual(0, rules.StageOf(0));
            Assert.AreEqual(1, rules.StageOf(rules.Stages[1].Min));
            Assert.AreEqual(1, rules.StageOf(rules.Stages[2].Min - 0.5));
            Assert.AreEqual(rules.Stages.Count - 1, rules.StageOf(100));
        }

        /// <summary>높은 단계일수록 주문이 잦고 많다: 같은 시드로 1년 동안 낸 주문 수·수량을 비교한다 (상한에 걸리지 않게 주문은 바로 끝낸다).</summary>
        [Test]
        public void HigherStage_MoreFrequentAndLarger()
        {
            int Count(double relation, out int qty)
            {
                var sim = Live(_d);
                var s = sim.State;
                var sunny = Stock.Retailer(s, "shop_sunny");
                sunny.NextOrderWeek = 0;
                int n = 0;
                qty = 0;
                for (int day = 0; day < 336; day++)
                {
                    sunny.Relation = relation;
                    OwnKit.Days(sim, 1);
                    foreach (var o in s.Orders.Where(o => o.Kind == OrderKind.Retail && o.State != OrderState.Done).ToList())
                    {
                        n++;
                        qty += o.Qty;
                        o.State = OrderState.Done; // 상한에 걸리지 않게
                    }
                }
                return n;
            }
            int lowN = Count(10, out int lowQ), highN = Count(95, out int highQ);
            Assert.Greater(highN, lowN, "파트너가 서먹함보다 자주 주문");
            Assert.Greater((double)highQ / highN, (double)lowQ / lowN, "파트너는 한 번에 더 많이");
        }

        [Test]
        public void MaxOpen_PostponesNewOrders()
        {
            var sim = Live(_d);
            var s = sim.State;
            var sunny = Stock.Retailer(s, "shop_sunny");
            for (int i = 0; i < _d.Retail.Rules.MaxOpen; i++) OwnKit.Retail(sim, "bed_basic", 1, 8, "shop_sunny");
            sunny.NextOrderWeek = 0;
            int before = s.Orders.Count;
            OwnKit.Days(sim, 21.01);
            Assert.AreEqual(before, s.Orders.Count(o => o.Kind != OrderKind.Restock), "진행 주문이 상한이면 새 주문이 없다");
            Assert.AreEqual(Stock.Week(s, _d) + 1, sunny.NextOrderWeek, "다음 주에 다시 본다");
        }

        [Test]
        public void Completed_UpdatesRetailerRecord_AndStageUpComment()
        {
            var sim = OwnKit.Quiet(_d, 2, true);
            var s = sim.State;
            var sunny = Stock.Retailer(s, "shop_sunny");
            sunny.Relation = _d.Retail.Rules.Stages[2].Min - 1;
            OwnKit.PutFinished(sim, "bed_basic", 2);
            var o = OwnKit.Retail(sim, "bed_basic", 2, 1, "shop_sunny");
            Assert.Greater(SimTestKit.RunUntil(sim, () => o.State == OrderState.Done, 200000), 0, SimTestKit.Dump(sim));
            Assert.AreEqual(1, sunny.Done);
            Assert.AreEqual(1, sunny.OnTime);
            Assert.AreEqual(o.Paid, sunny.Revenue);
            Assert.AreEqual(2, _d.Retail.Rules.StageOf(sunny.Relation));
            Assert.AreEqual("clerk.retailer.stage_up.2", sunny.CommentKey);
            Assert.IsTrue(OwnKit.Drain(sim).Any(e => e is RetailerStageUp u && u.RetailerId == "shop_sunny" && u.Stage == 2));
        }

        [Test]
        public void MissedDue_ClerkComment()
        {
            var sim = OwnKit.Quiet(_d);
            var s = sim.State;
            var o = OwnKit.Retail(sim, "bed_basic", 2, 1, "shop_maru");
            OwnKit.Days(sim, 7 + _d.Events.Truck.PickupWaitDays + 1);
            Assert.AreEqual(OrderState.Late, o.State);
            Assert.AreEqual("clerk.retailer.late", Stock.Retailer(s, "shop_maru").CommentKey);
            Assert.IsTrue(OwnKit.Drain(sim).Any(e => e is RetailerMissedDue m && m.RetailerId == "shop_maru"));
        }

        [Test]
        public void HireAdvice_OnceWhenBacklogPilesUp()
        {
            var sim = OwnKit.Quiet(_d, 1, true);
            var s = sim.State;
            int need = (int)System.Math.Ceiling(s.Workers.Count * _d.Retail.Rules.HireHint.BacklogPerWorker);
            OwnKit.Retail(sim, "bed_basic", need - 1, 6, "shop_sunny");
            OwnKit.Days(sim, 1.01);
            Assert.IsFalse(s.HireAdvised, "아직 밀리지 않았다");
            OwnKit.Retail(sim, "bed_basic", 1, 6, "shop_maru");
            OwnKit.Days(sim, 1.01);
            Assert.IsTrue(s.HireAdvised);
            Assert.AreEqual(1, OwnKit.Drain(sim).Count(e => e is HireAdvised));
            OwnKit.Retail(sim, "bed_basic", 5, 6, "shop_maru");
            OwnKit.Days(sim, 2.01);
            Assert.AreEqual(0, OwnKit.Drain(sim).Count(e => e is HireAdvised), "한 번만");
        }
    }
}
