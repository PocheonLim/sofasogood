using System.Collections.Generic;
using NUnit.Framework;
using SofaSoGood.Core.Data;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Sim;
using SofaSoGood.Core.Systems;

namespace SofaSoGood.Tests
{
    /// <summary>M2R2: 주문 순위는 가구점 단위. 같은 가구점 주문은 한 묶음으로 함께 진행한다.</summary>
    public class RetailerRankTests
    {
        DataSet _data;

        [SetUp]
        public void SetUp() => _data = TestData.LoadReal();

        [Test]
        public void SameRetailer_Orders_ShareOneRank()
        {
            var sim = OwnKit.Quiet(_data);
            var s = sim.State;
            var a = OwnKit.Retail(sim, "bed_basic", 1, 4, "shop_sunny");
            var b = OwnKit.Retail(sim, "bed_basic", 2, 5, "shop_maru");
            var c = OwnKit.Retail(sim, "bed_storage", 1, 6, "shop_sunny");
            OrderPriority.Refresh(s);
            Assert.AreEqual(2, OrderPriority.UserGroups(s), "가구점 2곳 = 순위 2개");
            Assert.AreEqual(OrderPriority.Rank(s, a.Id), OrderPriority.Rank(s, c.Id), "같은 가구점은 같은 순위");
            Assert.AreEqual(0, OrderPriority.Rank(s, a.Id), "납기가 가장 빠른 가구점이 1순위");
            Assert.AreEqual(1, OrderPriority.Rank(s, b.Id));
        }

        [Test]
        public void NewOrder_JoinsItsRetailer_AndRanksByEarliestDue()
        {
            var sim = OwnKit.Quiet(_data);
            var s = sim.State;
            var maru = OwnKit.Retail(sim, "bed_basic", 1, 4, "shop_maru");
            var sunny = OwnKit.Retail(sim, "bed_basic", 1, 6, "shop_sunny");
            OrderPriority.Refresh(s);
            Assert.AreEqual(1, OrderPriority.Rank(s, sunny.Id));
            // 해바라기에서 더 급한 주문이 오면 해바라기 줄이 위로 올라온다
            var urgent = OwnKit.Retail(sim, "bed_basic", 1, 2, "shop_sunny");
            OrderPriority.Refresh(s);
            Assert.AreEqual(0, OrderPriority.Rank(s, urgent.Id));
            Assert.AreEqual(0, OrderPriority.Rank(s, sunny.Id));
            Assert.AreEqual(1, OrderPriority.Rank(s, maru.Id));
        }

        [Test]
        public void PlayerRank_KeptWhenRetailerOrdersAgain()
        {
            var sim = OwnKit.Quiet(_data);
            var s = sim.State;
            var maru = OwnKit.Retail(sim, "bed_basic", 1, 4, "shop_maru");
            var sunny = OwnKit.Retail(sim, "bed_basic", 1, 6, "shop_sunny");
            OwnKit.Do(sim, new MoveOrderCommand(sunny.Id, -1)); // 유저가 해바라기를 1순위로
            Assert.AreEqual(0, OrderPriority.Rank(s, sunny.Id));
            var more = OwnKit.Retail(sim, "bed_storage", 1, 3, "shop_maru");
            OrderPriority.Refresh(s);
            Assert.AreEqual(0, OrderPriority.Rank(s, sunny.Id), "유저가 정한 가구점 순위는 그대로");
            Assert.AreEqual(1, OrderPriority.Rank(s, more.Id), "새 주문은 자기 가구점 순위로");
            Assert.AreEqual(1, OrderPriority.Rank(s, maru.Id));
        }

        [Test]
        public void SplitRetailerGroups_FromOldSave_AreMerged()
        {
            var sim = OwnKit.Quiet(_data);
            var s = sim.State;
            var a = OwnKit.Retail(sim, "bed_basic", 1, 4, "shop_sunny");
            var b = OwnKit.Retail(sim, "bed_basic", 1, 5, "shop_maru");
            var c = OwnKit.Retail(sim, "bed_basic", 1, 6, "shop_sunny");
            // M2R 세이브처럼 주문마다 따로 묶음
            s.OrderQueue.Clear();
            s.OrderQueue.Add(new List<int> { a.Id });
            s.OrderQueue.Add(new List<int> { b.Id });
            s.OrderQueue.Add(new List<int> { c.Id });
            OrderPriority.Refresh(s);
            Assert.AreEqual(2, OrderPriority.UserGroups(s));
            Assert.AreEqual(0, OrderPriority.Rank(s, c.Id));
        }

        [Test]
        public void SameRetailer_ItemsWorkedInArrivalOrder_BeforeLowerRetailer()
        {
            var sim = OwnKit.Quiet(_data);
            var s = sim.State;
            var a = OwnKit.Retail(sim, "bed_basic", 1, 4, "shop_sunny");
            var b = OwnKit.Retail(sim, "bed_basic", 1, 5, "shop_maru");
            var c = OwnKit.Retail(sim, "bed_basic", 1, 6, "shop_sunny");
            OrderPriority.Refresh(s);
            Item Mk(Order o) { var it = new Item { Id = s.NextItemId++, OrderId = o.Id, ProductId = o.ProductId, PickupDay = o.PickupDay }; return it; }
            var ia = Mk(a); var ib = Mk(b); var ic = Mk(c);
            Assert.IsTrue(OrderPriority.Before(s, ic, ib), "1순위 가구점의 늦은 주문도 2순위 가구점보다 먼저");
            Assert.IsTrue(OrderPriority.Before(s, ia, ic), "같은 가구점 안에서는 들어온 순서");
        }
    }
}
