using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using SofaSoGood.Core.Data;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Sim;
using SofaSoGood.Core.Systems;

namespace SofaSoGood.Tests
{
    /// <summary>자사 모델 테스트 공통 도우미 (M2).</summary>
    static class OwnKit
    {
        /// <summary>직원 없이 자사 모델 사업이 열린 게임을 만든다.</summary>
        public static Simulation Open(DataSet d, ulong seed = 1)
        {
            var sim = SimTestKit.NewSim(d, seed);
            RetailSystem.Open(sim.State, sim.Context);
            return sim;
        }

        /// <summary>모델 재고 n개를 재고 칸에 놓는다.</summary>
        public static void PutStock(Simulation sim, string model, int n)
        {
            var s = sim.State;
            var spot = Stock.SpotFor(s, sim.Context, model);
            for (int i = 0; i < n; i++)
            {
                var it = new Item { Id = s.NextItemId++, OrderId = 0, ProductId = model, StepIndex = sim.Data.Product(model).Route.Length };
                s.Items.Add(it);
                Logistics.PutOnFloor(s, spot, it);
            }
        }

        public static void Days(Simulation sim, double days)
        {
            int n = (int)System.Math.Round(days * sim.Data.Config.SecondsPerDay / sim.Data.Config.SimStep);
            for (int i = 0; i < n; i++) sim.Step(sim.Data.Config.SimStep);
        }

        public static void Do(Simulation sim, ICommand c)
        {
            sim.Enqueue(c);
            sim.ApplyCommands();
        }

        /// <summary>매장 주문을 바로 만든다.</summary>
        public static Order Retail(Simulation sim, string model, int qty, int leadDays, string shop = "shop_sunny")
        {
            var s = sim.State;
            var o = new Order { Id = s.NextOrderId++, Kind = OrderKind.Retail, ClientId = shop, ProductId = model, Qty = qty, UnitFee = 900, AcceptedDay = s.TotalDays, PickupDay = (int)s.TotalDays + leadDays, State = OrderState.Active };
            s.Orders.Add(o);
            s.Trucks.Add(new Truck { Id = s.NextTruckId++, Kind = TruckKind.Pickup, OrderId = o.Id, ArriveDay = o.PickupDay });
            return o;
        }

        /// <summary>매장이 스스로 주문하지 않게 한다 (준비된 주문만 보려고).</summary>
        public static void Silence(Simulation sim)
        {
            foreach (var r in sim.State.Retailers) r.NextOrderDay = 1e9;
        }

        public static List<SimEvent> Drain(Simulation sim)
        {
            var l = new List<SimEvent>();
            sim.DrainEvents(l);
            return l;
        }
    }

    /// <summary>모델 데이터·해금·라인업·신선도·단종.</summary>
    public class OwnModelTests
    {
        DataSet _d;

        [SetUp]
        public void SetUp() => _d = TestData.Load();

        [Test]
        public void Model_IsProduct_WithOwnTimes()
        {
            var bed = _d.Product("bed");
            var p = _d.Product("bed_drawer");
            Assert.AreEqual(bed.Route.Length, p.Route.Length);
            Assert.AreEqual(9.0, p.Route.First(r => r.Process == "assemble").BaseTime);
            Assert.AreNotEqual(9.0, bed.Route.First(r => r.Process == "assemble").BaseTime, "기준 제품은 그대로");
            Assert.IsFalse(_d.Products.Any(x => x.Id == "bed_drawer"), "하청 제안 품목에는 섞이지 않는다");
        }

        [Test]
        public void Closed_UntilDeliveredOrCash()
        {
            var sim = SimTestKit.NewSim(_d);
            OwnKit.Days(sim, 2);
            Assert.IsFalse(sim.State.OwnModelsOpen);
            Assert.IsTrue(sim.State.Retailers.All(r => !r.Open), "처음에는 매장이 없다");
            sim.State.DeliveredSubcontract = _d.Business.Unlock.DeliveredSubcontract;
            OwnKit.Days(sim, 1.01);
            Assert.IsTrue(sim.State.OwnModelsOpen);
            Assert.AreEqual(1, OwnKit.Drain(sim).Count(e => e is OwnModelsOpened));
            Assert.AreEqual(0, Stock.Model(sim.State, "bed_basic").Slot, "첫 모델은 자동 출시");
            Assert.AreEqual("shop_sunny", string.Join(",", sim.State.Retailers.Where(r => r.Open).Select(r => r.RetailerId)));
        }

        [Test]
        public void Opens_ByCash()
        {
            var sim = SimTestKit.NewSim(_d);
            sim.State.Cash = _d.Business.Unlock.Cash;
            OwnKit.Days(sim, 1.01);
            Assert.IsTrue(sim.State.OwnModelsOpen);
        }

        [Test]
        public void Unlock_BySales_ThenLaunchCommand()
        {
            var sim = OwnKit.Open(_d);
            OwnKit.Do(sim, new LaunchModelCommand("bed_storage"));
            Assert.AreEqual(-1, Stock.Model(sim.State, "bed_storage").Slot, "열리기 전에는 출시 못 함");
            sim.State.OwnSold = _d.Business.Model("bed_storage").UnlockSold;
            OwnKit.Days(sim, 1.01);
            Assert.IsTrue(OwnKit.Drain(sim).Any(e => e is ModelUnlocked u && u.ModelId == "bed_storage"));
            OwnKit.Do(sim, new LaunchModelCommand("bed_storage"));
            Assert.AreEqual(1, Stock.Model(sim.State, "bed_storage").Slot);
            Assert.AreNotEqual(Stock.SpotFor(sim.State, sim.Context, "bed_basic"), Stock.SpotFor(sim.State, sim.Context, "bed_storage"), "모델마다 자기 재고 칸");
        }

        [Test]
        public void Lineup_SlotLimit()
        {
            _d.Business.LineupSlots["tier1"] = 1;
            var sim = OwnKit.Open(_d);
            var m = Stock.Model(sim.State, "bed_storage");
            m.Unlocked = true;
            Assert.IsFalse(RetailSystem.Launch(sim.State, _d, m));
        }

        [Test]
        public void Freshness_DropsMonthly_AndCutsPrice()
        {
            var sim = OwnKit.Open(_d);
            var m = Stock.Model(sim.State, "bed_basic");
            int p0 = Stock.Price(_d, m);
            var f = _d.Business.Freshness;
            m.Freshness = f.Min + f.MonthlyDecay / 2;
            OwnKit.Days(sim, _d.Config.DaysPerWeek * _d.Config.WeeksPerMonth + 0.5);
            Assert.AreEqual(f.Min, m.Freshness, 1e-9, "바닥 아래로 내려가지 않는다");
            Assert.Less(Stock.Price(_d, m), p0);
        }

        [Test]
        public void Retire_SellsOut_ThenFreesSlot()
        {
            var sim = OwnKit.Open(_d);
            OwnKit.Silence(sim);
            sim.State.Cash = 0; // 보충하지 않게
            OwnKit.PutStock(sim, "bed_basic", 1);
            OwnKit.Do(sim, new RetireModelCommand("bed_basic"));
            OwnKit.Days(sim, 2);
            var m = Stock.Model(sim.State, "bed_basic");
            Assert.IsTrue(m.Retiring);
            Assert.AreEqual(0, Stock.Target(sim.State, _d, m));
            Assert.AreEqual(0, m.Slot, "재고가 남은 동안은 슬롯을 지킨다");
            sim.State.Items.Clear();
            sim.State.FloorStacks.Clear();
            OwnKit.Days(sim, 1.01);
            Assert.AreEqual(-1, m.Slot);
            Assert.IsTrue(OwnKit.Drain(sim).Any(e => e is ModelRetired));
        }

        [Test]
        public void Validator_FindsBadModel()
        {
            _d.Business.Models[0].BaseProduct = "nope";
            Assert.IsTrue(DataValidator.Validate(_d).Any(e => e.File == DataLoader.ModelsFile && e.Code == DataErrorCodes.UnknownRef));
            _d.Retail.Retailers[0].Models["nope"] = 1;
            Assert.IsTrue(DataValidator.Validate(_d).Any(e => e.File == DataLoader.RetailersFile && e.Code == DataErrorCodes.UnknownRef));
        }
    }

    /// <summary>재고 보충 작업·자재비·순위.</summary>
    public class RestockTests
    {
        DataSet _d;

        [SetUp]
        public void SetUp() => _d = TestData.Load();

        Order Job(Simulation sim, string id = "bed_basic") => Stock.Job(sim.State, id);

        [Test]
        public void Restock_PaysMaterial_AndSendsTruck()
        {
            var sim = OwnKit.Open(_d);
            OwnKit.Silence(sim);
            OwnKit.Do(sim, new SetTargetStockCommand("bed_basic", 5));
            long cash = sim.State.Cash;
            OwnKit.Days(sim, 1.01);
            var o = Job(sim);
            Assert.IsNotNull(o);
            Assert.AreEqual(5, o.Qty);
            long cost = 5L * _d.Business.Model("bed_basic").MaterialCost;
            Assert.AreEqual(cash - cost, sim.State.Cash);
            Assert.AreEqual(cost, sim.State.MonthMaterials);
            Assert.IsTrue(sim.State.Trucks.Any(t => t.Kind == TruckKind.Material && t.OrderId == o.Id && t.Remaining == 5), "자재 트럭이 온다");
            Assert.AreEqual(cost, Stock.TiedUp(sim.State, _d, "bed_basic"), "오는 자재도 묶인 돈이다");
            OwnKit.Days(sim, 0.5);
            Assert.AreEqual(1, sim.State.Orders.Count(x => x.Kind == OrderKind.Restock), "모델마다 하나");
        }

        [Test]
        public void Restock_CountsStock_AndWaitsForMinBatch()
        {
            var sim = OwnKit.Open(_d);
            OwnKit.Silence(sim);
            OwnKit.Do(sim, new SetTargetStockCommand("bed_basic", 5));
            OwnKit.PutStock(sim, "bed_basic", 4);
            OwnKit.Days(sim, 2);
            Assert.IsNull(Job(sim), "한 개 모자란 것으로는 만들지 않는다");
            OwnKit.Retail(sim, "bed_basic", 5, 20); // 재고 4개를 다 배정해도 하나 모자람
            OwnKit.Days(sim, 1.01);
            Assert.AreEqual(_d.Business.Stock.MaxPerModel - 4, Job(sim).Qty, "밀린 주문 1 + 목표 5, 공장 안 최대 8개까지");
        }

        [Test]
        public void Restock_LimitedByCash()
        {
            var sim = OwnKit.Open(_d);
            OwnKit.Silence(sim);
            OwnKit.Do(sim, new SetTargetStockCommand("bed_basic", 6));
            int c = _d.Business.Model("bed_basic").MaterialCost;
            sim.State.Cash = _d.Business.Stock.CashReserve + c * 2 + 10;
            OwnKit.Days(sim, 1.01);
            Assert.AreEqual(2, Job(sim).Qty);

            var poor = OwnKit.Open(_d);
            OwnKit.Silence(poor);
            OwnKit.Do(poor, new SetTargetStockCommand("bed_basic", 6));
            poor.State.Cash = _d.Business.Stock.CashReserve;
            OwnKit.Days(poor, 1.01);
            Assert.IsNull(Job(poor));
            Assert.IsTrue(OwnKit.Drain(poor).Any(e => e is RestockNoCash));
        }

        [Test]
        public void Target_ManualAutoAndCap()
        {
            var sim = OwnKit.Open(_d);
            var m = Stock.Model(sim.State, "bed_basic");
            int auto = Stock.Target(sim.State, _d, m);
            Assert.Greater(auto, 0);
            OwnKit.Do(sim, new SetTargetStockCommand("bed_basic", 99));
            Assert.AreEqual(_d.Business.Stock.MaxPerModel, Stock.Target(sim.State, _d, m));
            OwnKit.Do(sim, new SetTargetStockCommand("bed_basic", -1));
            Assert.AreEqual(auto, Stock.Target(sim.State, _d, m));
        }

        [Test]
        public void Target_FollowsTrend()
        {
            var sim = OwnKit.Open(_d);
            var s = sim.State;
            var m = Stock.Model(s, "bed_basic");
            s.TotalDays = 60;
            Assert.AreEqual(1, Stock.RecommendedTarget(s, _d, m), "한 달 동안 팔리지 않으면 최소");
            m.Demand.Add(new DemandEntry { Day = 50, Qty = 4 });
            m.Demand.Add(new DemandEntry { Day = 20, Qty = 50 }); // 오래된 기록은 안 센다
            Assert.AreEqual((int)System.Math.Ceiling(4 / _d.Business.Stock.TrendDays * _d.Business.Stock.CoverDays), Stock.RecommendedTarget(s, _d, m));
        }

        [Test]
        public void Priority_RestockBelowSubcontract_UntilShortage()
        {
            var sim = OwnKit.Open(_d);
            OwnKit.Silence(sim);
            var s = sim.State;
            OwnKit.Do(sim, new SetTargetStockCommand("bed_basic", 4));
            OwnKit.Days(sim, 1.01);
            var job = Job(sim);
            s.Orders.Add(new Order { Id = s.NextOrderId++, ClientId = "client_a", ProductId = "bed", Qty = 4, PickupDay = 40, State = OrderState.Active });
            var sub = s.Orders.Last();
            OwnKit.Days(sim, 0.1);
            Assert.Less(OrderPriority.Rank(s, sub.Id), OrderPriority.Rank(s, job.Id), "보충은 하청 아래");
            OwnKit.Drain(sim);
            OwnKit.Retail(sim, "bed_basic", 2, 15);
            OwnKit.Days(sim, 0.1);
            Assert.Less(OrderPriority.Rank(s, job.Id), OrderPriority.Rank(s, sub.Id), "품절이면 매장 납기로 올라간다");
            Assert.IsTrue(OwnKit.Drain(sim).Any(e => e is StockShort));
        }

        [Test]
        public void Priority_PlayerCanMoveRestockUp()
        {
            var sim = OwnKit.Open(_d);
            OwnKit.Silence(sim);
            var s = sim.State;
            OwnKit.Do(sim, new SetTargetStockCommand("bed_basic", 4));
            OwnKit.Days(sim, 1.01);
            s.Orders.Add(new Order { Id = s.NextOrderId++, ClientId = "client_a", ProductId = "bed", Qty = 4, PickupDay = 40, State = OrderState.Active });
            var sub = s.Orders.Last();
            OwnKit.Days(sim, 0.1);
            OwnKit.Do(sim, new MoveOrderCommand(Job(sim).Id, -1));
            OwnKit.Days(sim, 0.1);
            Assert.Less(OrderPriority.Rank(s, Job(sim).Id), OrderPriority.Rank(s, sub.Id));
        }

        [Test]
        public void Restock_DoesNotUseOrderLimit()
        {
            var sim = OwnKit.Open(_d);
            OwnKit.Silence(sim);
            OwnKit.Days(sim, 1.01);
            Assert.IsNotNull(Job(sim));
            Assert.AreEqual(0, sim.State.OpenOrderCount());
        }

        [Test]
        public void FullChain_MaterialToStock()
        {
            // 자재 구매 → 생산 → 재고 칸. 4명이 실제로 만든다
            var sim = new Simulation(_d, Simulation.NewGame(_d, 5));
            RetailSystem.Open(sim.State, sim.Context);
            OwnKit.Silence(sim);
            sim.Enqueue(new SetTargetStockCommand("bed_basic", 4));
            int made = SimTestKit.RunUntil(sim, () => Stock.Free(sim.State, "bed_basic") >= 4, 60 * 200);
            Assert.GreaterOrEqual(made, 0, SimTestKit.Dump(sim));
            Assert.IsNull(Job(sim), "다 만들면 작업이 사라진다");
            var spot = Stock.SpotFor(sim.State, sim.Context, "bed_basic");
            Assert.AreEqual(4, sim.State.FloorAt(spot.Id).Items.Count, "자기 재고 칸에 쌓인다");
        }
    }

    /// <summary>매장 주문·출고·관계도.</summary>
    public class RetailTests
    {
        DataSet _d;

        [SetUp]
        public void SetUp() => _d = TestData.Load();

        [Test]
        public void Retailer_OrdersSmall_FromOwnLineup()
        {
            var sim = OwnKit.Open(_d);
            sim.State.Cash = 0;
            var def = _d.Retail.Retailer("shop_sunny");
            OwnKit.Days(sim, def.IntervalDays.Max + 1);
            var o = sim.State.Orders.FirstOrDefault(x => x.Kind == OrderKind.Retail);
            Assert.IsNotNull(o);
            Assert.AreEqual("bed_basic", o.ProductId, "출시한 모델만 주문한다");
            Assert.That(o.Qty, Is.InRange(def.Qty.Min, def.Qty.Max));
            Assert.AreEqual(_d.Business.Model("bed_basic").Price, o.UnitFee);
        }

        [Test]
        public void Order_ShipsFromStock_PaysAndRaisesRelation()
        {
            var sim = new Simulation(_d, Simulation.NewGame(_d, 3));
            var s = sim.State;
            RetailSystem.Open(s, sim.Context);
            OwnKit.Silence(sim);
            sim.Enqueue(new SetTargetStockCommand("bed_basic", 0));
            OwnKit.PutStock(sim, "bed_basic", 2);
            var o = OwnKit.Retail(sim, "bed_basic", 2, 6);
            long cash = s.Cash;
            double rel = Stock.Retailer(s, "shop_sunny").Relation;
            int n = SimTestKit.RunUntil(sim, () => o.State == OrderState.Done, 12 * 200);
            Assert.GreaterOrEqual(n, 0, SimTestKit.Dump(sim));
            Assert.Less(s.TotalDays, 6, "재고에서 바로 나가므로 납기보다 빠르다");
            Assert.AreEqual(cash + 2 * o.UnitFee, s.Cash);
            Assert.AreEqual(2, s.OwnSold);
            Assert.AreEqual(rel + _d.Retail.Rules.OnTime, Stock.Retailer(s, "shop_sunny").Relation);
            Assert.AreEqual(0, s.DeliveredSubcontract, "하청 납품으로 세지 않는다");
        }

        [Test]
        public void Stock_GoesToEarliestDue()
        {
            var sim = OwnKit.Open(_d);
            OwnKit.Silence(sim);
            var late = OwnKit.Retail(sim, "bed_basic", 1, 20);
            var early = OwnKit.Retail(sim, "bed_basic", 1, 10);
            OwnKit.PutStock(sim, "bed_basic", 1);
            OwnKit.Days(sim, 0.1);
            Assert.AreEqual(0, Stock.Unfilled(sim.State, early));
            Assert.AreEqual(1, Stock.Unfilled(sim.State, late));
        }

        [Test]
        public void Overdue_CancelsOrder_ReturnsStock_DropsRelation()
        {
            var sim = OwnKit.Open(_d);
            OwnKit.Silence(sim);
            var s = sim.State;
            s.Cash = 0;
            OwnKit.PutStock(sim, "bed_basic", 1);
            var o = OwnKit.Retail(sim, "bed_basic", 2, 2);
            double rel = Stock.Retailer(s, "shop_sunny").Relation;
            OwnKit.Days(sim, 1);
            Assert.AreEqual(0, Stock.Free(s, "bed_basic"), "있는 재고는 배정됨");
            OwnKit.Days(sim, 2 + _d.Retail.Rules.CancelAfterDays);
            Assert.IsNull(s.Order(o.Id));
            Assert.AreEqual(1, Stock.Free(s, "bed_basic"), "배정한 재고가 돌아온다");
            Assert.AreEqual(rel + _d.Retail.Rules.Cancel, Stock.Retailer(s, "shop_sunny").Relation);
            Assert.IsFalse(s.Trucks.Any(t => t.OrderId == o.Id));
        }

        [Test]
        public void LowRelation_PausesRetailer_ThenReturns()
        {
            var sim = OwnKit.Open(_d);
            var s = sim.State;
            s.Cash = 0;
            var r = Stock.Retailer(s, "shop_sunny");
            r.Relation = _d.Retail.Rules.PauseBelow + 1;
            OwnKit.Silence(sim);
            OwnKit.Retail(sim, "bed_basic", 1, 0);
            OwnKit.Days(sim, _d.Retail.Rules.CancelAfterDays + 1.01);
            Assert.GreaterOrEqual(r.PausedUntil, 0, "거래를 쉰다");
            Assert.IsTrue(OwnKit.Drain(sim).Any(e => e is RetailerPaused));
            r.NextOrderDay = 0;
            OwnKit.Days(sim, _d.Retail.Rules.PauseDays - 2);
            Assert.IsFalse(s.Orders.Any(o => o.Kind == OrderKind.Retail));
            OwnKit.Days(sim, 4);
            Assert.AreEqual(_d.Retail.Rules.PauseReturn, r.Relation, 1e-9);
        }

        [Test]
        public void NewModel_SavesAndPlaysDeterministically()
        {
            Simulation Make() { var m = new Simulation(_d, Simulation.NewGame(_d, 9)); RetailSystem.Open(m.State, m.Context); return m; }
            var a = Make();
            var b = Make();
            OwnKit.Days(a, 30);
            OwnKit.Days(b, 30);
            Assert.AreEqual(SaveCodec.Fingerprint(a.State), SaveCodec.Fingerprint(b.State));
            var c = new Simulation(_d, SaveCodec.Deserialize(SaveCodec.Serialize(a.State), out _).State);
            OwnKit.Days(a, 20);
            OwnKit.Days(c, 20);
            Assert.IsTrue(a.State.Orders.Any(o => o.Kind != OrderKind.Subcontract), "자사 모델이 도는 상태여야 의미가 있다");
            Assert.AreEqual(SaveCodec.Fingerprint(a.State), SaveCodec.Fingerprint(c.State));
        }
    }

    /// <summary>옛 버전 세이브 (Fixtures/save_v1.json은 M1 코드로 만든 실제 세이브).</summary>
    public class SaveMigrationTests
    {
        const string V1 = "Assets/Tests/EditMode/Fixtures/save_v1.json";

        [Test]
        public void V1_LoadsAndKeepsPlaying()
        {
            var d = TestData.LoadReal();
            string json = File.ReadAllText(V1);
            StringAssert.StartsWith("{\"Version\":1,", json);
            var file = SaveCodec.Deserialize(json, out string err);
            Assert.IsNull(err);
            Assert.AreEqual(SaveCodec.CurrentVersion, file.Version);
            var s = file.State;
            Assert.AreEqual(s.Orders.Where(o => o.State == OrderState.Done).Sum(o => o.Qty), s.DeliveredSubcontract, "끝난 하청을 센다");
            Assert.Greater(s.DeliveredSubcontract, 0);
            var sim = new Simulation(d, s);
            Assert.AreEqual(d.Business.Models.Length, s.Models.Count);
            Assert.AreEqual(d.Retail.Retailers.Length, s.Retailers.Count);
            int days = (int)s.TotalDays;
            for (int i = 0; i < 30 * 200; i++)
            {
                sim.Step(d.Config.SimStep);
                SimTestKit.AssertNoCartOverlap(sim);
            }
            Assert.IsTrue(s.OwnModelsOpen, "조건을 이미 넘겼으면 하루 안에 열린다");
            Assert.Greater(s.TotalDays, days + 29);
            Assert.IsFalse(OwnKit.Drain(sim).Any(e => e is StallWarning));
        }
    }

    /// <summary>자사 모델까지 하는 실제 플레이 장시간 테스트: 멈춤 0·겹침 0.</summary>
    public class OwnModelSoakTests
    {
        [Test]
        public void ThreeMonths_NoStall_NoOverlap([Values(2, 3, 4, 5, 6)] int crew, [Values(1ul, 2ul)] ulong seed)
        {
            var d = TestData.Load();
            var s = Simulation.NewGame(d, seed);
            var sim = new Simulation(d, s);
            if (crew < 4) s.Workers.RemoveAll(w => w.Assignment == "st_pack" || (crew == 2 && w.Assignment == "st_edge"));
            for (int i = 4; i < crew; i++) LogisticsSoakTests.AddWorker(sim, d, i == 4 ? "st_cut" : "st_asm");
            RetailSystem.Open(s, sim.Context);
            s.OwnSold = 100;
            s.Cash = 20000;
            var ev = new List<SimEvent>();
            for (int k = 0; k < 84 * 200; k++)
            {
                sim.Step(d.Config.SimStep);
                if (k % 4 == 0) SimTestKit.AssertNoCartOverlap(sim);
                sim.DrainEvents(ev);
                foreach (var e in ev) if (e is StallWarning) Assert.Fail($"{s.TotalDays:F1}일 멈춤\n" + SimTestKit.Dump(sim));
                ev.Clear();
                foreach (var m in s.Models) if (m.Unlocked && m.Slot < 0) sim.Enqueue(new LaunchModelCommand(m.ModelId));
                if (s.Offers.Count > 0 && AcceptOfferCommand.CanAccept(s, sim.Factory) && s.OpenOrderCount() < 1) sim.Enqueue(new AcceptOfferCommand(s.Offers[0].Id));
            }
            Assert.Greater(s.OwnSold, 100, "자사 모델이 팔려야 한다");
        }
    }
}
