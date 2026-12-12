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
    /// <summary>자사 모델 도매 테스트 공통 도우미 (M2R).</summary>
    static class OwnKit
    {
        /// <summary>실제 새 게임 (기본형 침대·가구점 2곳이 열린 상태). workers가 false면 직원을 뺀다. 가구점은 스스로 주문하지 않고 기본 보유량은 0.</summary>
        public static Simulation Quiet(DataSet d, ulong seed = 1, bool workers = false)
        {
            var s = Simulation.NewGame(d, seed);
            if (!workers) s.Workers.Clear();
            foreach (var r in s.Retailers) r.NextOrderWeek = int.MaxValue;
            foreach (var m in s.Models) m.BaseStock = 0;
            return new Simulation(d, s) { AllowDebug = true };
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

        /// <summary>가구점 주문을 바로 만든다 (납기는 weeks주 뒤 그 주 시작).</summary>
        public static Order Retail(Simulation sim, string model, int qty, int weeks, string shop = "shop_sunny")
        {
            var s = sim.State;
            int perWeek = sim.Data.Config.DaysPerWeek;
            var o = new Order
            {
                Id = s.NextOrderId++, Kind = OrderKind.Retail, ClientId = shop, ProductId = model, Qty = qty, UnitFee = 900,
                AcceptedDay = s.TotalDays, PickupDay = (Stock.Week(s, sim.Data) + weeks) * perWeek, State = OrderState.Active,
            };
            s.Orders.Add(o);
            s.Trucks.Add(new Truck { Id = s.NextTruckId++, Kind = TruckKind.Pickup, OrderId = o.Id, ArriveDay = o.PickupDay });
            return o;
        }

        /// <summary>완성품 구역 첫 칸 바닥에 완성품 n개를 놓는다 (다음 스텝에 배정된다).</summary>
        public static void PutFinished(Simulation sim, string model, int n)
        {
            var s = sim.State;
            var spot = sim.Spots.Outbound[0];
            for (int i = 0; i < n; i++)
            {
                var it = new Item { Id = s.NextItemId++, OrderId = 0, ProductId = model, StepIndex = sim.Data.Product(model).Route.Length, PickupDay = Stock.NoDue };
                s.Items.Add(it);
                Logistics.PutOnFloor(s, spot, it);
            }
        }

        /// <summary>자리의 대차에 단계 step의 물건을 n개까지 싣는다. 실은 수.</summary>
        public static int Load(Simulation sim, string spotId, Order o, string model, int step, int n)
        {
            var s = sim.State;
            var c = s.CartAt(spotId);
            int put = 0;
            while (c != null && put < n)
            {
                var it = new Item { Id = s.NextItemId, OrderId = o.Id, ProductId = model, StepIndex = step, PickupDay = o.PickupDay };
                if (ProductionOps.CanLoad(s, sim.Data, c, it) != null) break;
                s.NextItemId++;
                s.Items.Add(it);
                ProductionOps.LoadOnto(s, sim.Data, c, it);
                put++;
            }
            return put;
        }

        /// <summary>담당이 정확히 이것인 직원들로 바꾼다.</summary>
        public static void Crew(Simulation sim, params string[] assignments)
        {
            var s = sim.State;
            s.Workers.Clear();
            var rng = new Rng(s.Rng);
            foreach (var st in assignments)
                s.Workers.Add(WorkerOps.CreateRandom(s, sim.Data, rng, st, WorkerSystem.FreeTileNear(s, sim.Context.Map, WorkerOps.HomeSpot(sim.Factory, st))));
            s.Rng = rng.State;
        }

        public static List<SimEvent> Drain(Simulation sim)
        {
            var l = new List<SimEvent>();
            sim.DrainEvents(l);
            return l;
        }
    }

    /// <summary>
    /// 팀 공정 역할 뒤바뀜 세기 (M2R C4): 담당이 2명 이상인 2인 작업대(팀 공정)에서 팀이 아닌 직원이 일을 시작한 횟수.
    /// 일 = 그 작업대에서 작업 중, 또는 그 공정의 2인 들기(조립 내려놓기 = 조립, 포장대에 올리기·포장 완료 내리기 = 포장).
    /// </summary>
    sealed class SwapCounter
    {
        readonly Dictionary<int, int> _prev = new Dictionary<int, int>();

        /// <summary>센 횟수.</summary>
        public int Swaps;

        /// <summary>처음 몇 건의 설명.</summary>
        public readonly List<string> Notes = new List<string>();

        static int At(Simulation sim, Worker w)
        {
            var f = sim.Factory;
            if (w.Task == null && w.State == WorkerState.Working && w.TargetStation != null) return sim.Spots.MainOf[WorkerOps.StationIndex(f, w.TargetStation)];
            if (w.Task != null && w.Task.Kind == HaulKind.Lift)
            {
                var step = w.Task.LiftStep;
                string id = step == HandlingStep.LoadPack || step == HandlingStep.DropPacked ? "st_pack" : step == HandlingStep.DropAssembled ? "st_asm" : null;
                if (id != null) return WorkerOps.StationIndex(f, id);
            }
            return -1;
        }

        /// <summary>한 스텝을 본다.</summary>
        public void Step(Simulation sim)
        {
            var s = sim.State;
            foreach (var w in s.Workers)
            {
                int at = At(sim, w);
                string id = at >= 0 ? sim.Factory.Stations[at].Id : null;
                bool bad = false;
                if (id != null && w.Assignment != id && WorkerSystem.IsPairStation(sim.Context, at))
                {
                    int team = 0;
                    foreach (var o in s.Workers) if (o.Assignment == id && !o.Fired) team++;
                    bad = team >= 2;
                }
                _prev.TryGetValue(w.Id, out int prev);
                if (bad && prev != at + 1)
                {
                    Swaps++;
                    if (Notes.Count < 10) Notes.Add($"{s.TotalDays:F2}일 w{w.Id}({w.Assignment}) → {id} {w.Task?.Kind}/{w.Task?.LiftStep}");
                }
                _prev[w.Id] = bad ? at + 1 : 0;
            }
        }
    }

    /// <summary>새 게임·모델 해금·주 단위 주문·하청 비활성.</summary>
    public class OwnModelTests
    {
        DataSet _d;

        [SetUp]
        public void SetUp() => _d = TestData.LoadReal();

        [Test]
        public void Model_IsProduct_WithOwnTimes()
        {
            var bed = _d.Product("bed");
            var p = _d.Product("bed_drawer");
            Assert.AreEqual(bed.Route.Length, p.Route.Length);
            Assert.AreEqual(9.0, p.Route.First(r => r.Process == "assemble").BaseTime);
            Assert.AreNotEqual(9.0, bed.Route.First(r => r.Process == "assemble").BaseTime, "기준 제품은 그대로");
        }

        [Test]
        public void NewGame_StartsWithBasicModel_AndTwoRetailers()
        {
            var s = Simulation.NewGame(_d, 1);
            var basic = Stock.Model(s, "bed_basic");
            Assert.IsTrue(basic.Unlocked);
            Assert.AreEqual(0, basic.Slot, "처음부터 기본형 침대를 판다");
            Assert.AreEqual(_d.Business.Stock.BaseStockDefault, basic.BaseStock);
            Assert.IsFalse(Stock.Model(s, "bed_storage").Unlocked);
            Assert.AreEqual("shop_maru,shop_sunny", string.Join(",", s.Retailers.Where(r => r.Open).Select(r => r.RetailerId).OrderBy(x => x)));
        }

        [Test]
        public void Orders_ArriveAtWeekStart_DueInWeeks()
        {
            var sim = new Simulation(_d, Simulation.NewGame(_d, 3));
            OwnKit.Days(sim, 21.05);
            var retail = sim.State.Orders.Where(o => o.Kind == OrderKind.Retail).ToList();
            Assert.Greater(retail.Count, 1);
            foreach (var o in retail)
            {
                var def = _d.Retail.Retailer(o.ClientId);
                double off = o.AcceptedDay / _d.Config.DaysPerWeek;
                Assert.AreEqual(System.Math.Round(off), off, 0.01, "주 시작에 들어온다");
                Assert.AreEqual(0, o.PickupDay % _d.Config.DaysPerWeek, "납기는 주 시작");
                int weeks = (int)System.Math.Round((o.PickupDay - o.AcceptedDay) / _d.Config.DaysPerWeek);
                Assert.That(weeks, Is.InRange(def.LeadWeeks.Min, def.LeadWeeks.Max));
                Assert.That(o.Qty, Is.InRange(def.Qty.Min, def.Qty.Max));
                Assert.AreEqual("bed_basic", o.ProductId, "판매 중인 모델만");
            }
        }

        [Test]
        public void Unlock_SecondModelAt10Orders_ThirdLater()
        {
            var models = _d.Business.Models;
            Assert.AreEqual(0, models[0].UnlockOrders);
            Assert.AreEqual(10, models[1].UnlockOrders, "두 번째 모델은 주문 10건");
            Assert.Greater(models[2].UnlockOrders, models[1].UnlockOrders);
            var sim = OwnKit.Quiet(_d);
            var s = sim.State;
            s.OrdersDone = 9;
            OwnKit.Days(sim, 1.01);
            Assert.IsFalse(Stock.Model(s, "bed_storage").Unlocked);
            s.OrdersDone = 10;
            OwnKit.Days(sim, 1.01);
            var ev = OwnKit.Drain(sim);
            Assert.IsTrue(ev.Any(e => e is ModelUnlocked u && u.ModelId == "bed_storage"), "경리 실장 팝업");
            Assert.AreEqual(1, Stock.Model(s, "bed_storage").Slot, "열리면 바로 판다");
            Assert.IsFalse(Stock.Retailer(s, "shop_dalbit").Open);
            s.OrdersDone = models[2].UnlockOrders;
            OwnKit.Days(sim, 1.01);
            ev = OwnKit.Drain(sim);
            Assert.IsTrue(ev.Any(e => e is ModelUnlocked u && u.ModelId == "bed_drawer"));
        }

        /// <summary>M4: 새 가구점은 달(unlockMonth)과 끝낸 주문 수(unlockOrders)를 둘 다 넘어야 열린다.</summary>
        [Test]
        public void Retailer_OpensByMonthAndOrders()
        {
            var def = _d.Retail.Retailer("shop_dalbit");
            Assert.Greater(def.UnlockMonth, 1);
            var sim = OwnKit.Quiet(_d);
            var s = sim.State;
            s.OrdersDone = 99;
            OwnKit.Days(sim, 1.01);
            Assert.IsFalse(Stock.Retailer(s, "shop_dalbit").Open, "주문 수만 넘어서는 열리지 않는다");
            s.OrdersDone = def.UnlockOrders - 1;
            int dpm = Calendar.DaysPerMonth(_d.Config);
            OwnKit.Days(sim, (def.UnlockMonth - 1) * dpm);
            Assert.AreEqual(def.UnlockMonth, RetailSystem.Month(s, _d));
            Assert.IsFalse(Stock.Retailer(s, "shop_dalbit").Open, "달만 넘어서도 열리지 않는다");
            OwnKit.Drain(sim);
            s.OrdersDone = def.UnlockOrders;
            OwnKit.Days(sim, 1.01);
            Assert.IsTrue(Stock.Retailer(s, "shop_dalbit").Open);
            Assert.IsTrue(OwnKit.Drain(sim).Any(e => e is RetailerOpened r && r.RetailerId == "shop_dalbit"));
        }

        [Test]
        public void CompletedOrder_CountsTowardUnlock()
        {
            var sim = OwnKit.Quiet(_d, 2, true);
            var s = sim.State;
            OwnKit.PutFinished(sim, "bed_basic", 1);
            var o = OwnKit.Retail(sim, "bed_basic", 1, 1);
            int n = SimTestKit.RunUntil(sim, () => o.State == OrderState.Done, 10 * 200);
            Assert.GreaterOrEqual(n, 0, SimTestKit.Dump(sim));
            Assert.AreEqual(1, s.OrdersDone);
        }

        [Test]
        public void Subcontract_DisabledInRealGame()
        {
            Assert.IsFalse(_d.Offers.Enabled, "대기업 하청은 M4 이후");
            var sim = new Simulation(_d, Simulation.NewGame(_d, 1));
            OwnKit.Days(sim, 30);
            Assert.AreEqual(0, sim.State.Offers.Count);
            Assert.IsFalse(sim.State.Orders.Any(o => o.Kind == OrderKind.Subcontract));
        }

        [Test]
        public void Freshness_DropsMonthly_AndCutsPrice()
        {
            var sim = OwnKit.Quiet(_d);
            var m = Stock.Model(sim.State, "bed_basic");
            int p0 = Stock.Price(_d, m);
            var f = _d.Business.Freshness;
            m.Freshness = f.Min + f.MonthlyDecay / 2;
            OwnKit.Days(sim, _d.Config.DaysPerWeek * _d.Config.WeeksPerMonth + 0.5);
            Assert.AreEqual(f.Min, m.Freshness, 1e-9, "바닥 아래로 내려가지 않는다");
            Assert.Less(Stock.Price(_d, m), p0);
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

    /// <summary>완성품 구역·배정·자재 자동 구매·기본 보유량·순위.</summary>
    public class FinishedZoneTests
    {
        DataSet _d;

        [SetUp]
        public void SetUp() => _d = TestData.LoadReal();

        [Test]
        public void Landed_GoesToHighestRank_RestIsStock()
        {
            var sim = OwnKit.Quiet(_d);
            var s = sim.State;
            s.Cash = 0; // 자재를 사지 않게
            var first = OwnKit.Retail(sim, "bed_basic", 2, 3);
            var second = OwnKit.Retail(sim, "bed_basic", 1, 4, "shop_maru");
            OwnKit.PutFinished(sim, "bed_basic", 5);
            OwnKit.Days(sim, 0.05);
            Assert.AreEqual(2, Stock.Gathered(s, first));
            Assert.AreEqual(1, Stock.Gathered(s, second));
            Assert.AreEqual(2, Stock.Free(s, "bed_basic"), "남는 것은 재고");
        }

        [Test]
        public void Stock_GoesToNewOrder_ByRank()
        {
            var sim = OwnKit.Quiet(_d);
            var s = sim.State;
            s.Cash = 0;
            OwnKit.PutFinished(sim, "bed_basic", 1);
            OwnKit.Days(sim, 0.05);
            Assert.AreEqual(1, Stock.Free(s, "bed_basic"));
            var late = OwnKit.Retail(sim, "bed_basic", 1, 5);
            var early = OwnKit.Retail(sim, "bed_basic", 1, 3);
            OwnKit.Days(sim, 0.05);
            Assert.AreEqual(1, Stock.Gathered(s, early), "납기가 빠른(순위가 높은) 주문부터");
            Assert.AreEqual(0, Stock.Gathered(s, late));
        }

        [Test]
        public void Truck_LoadsFromZone_PaysAndRaisesRelation()
        {
            var sim = OwnKit.Quiet(_d, 3, true);
            var s = sim.State;
            s.Cash = 0;
            OwnKit.PutFinished(sim, "bed_basic", 2);
            var o = OwnKit.Retail(sim, "bed_basic", 2, 2);
            double rel = Stock.Retailer(s, "shop_sunny").Relation;
            int n = SimTestKit.RunUntil(sim, () => o.State == OrderState.Done, 20 * 200);
            Assert.GreaterOrEqual(n, 0, SimTestKit.Dump(sim));
            Assert.AreEqual(2 * o.UnitFee, s.Cash);
            Assert.AreEqual(rel + _d.Retail.Rules.OnTime, Stock.Retailer(s, "shop_sunny").Relation);
            Assert.AreEqual(0, s.Items.Count(i => i.State != ItemState.Loaded));
        }

        [Test]
        public void Overdue_Cancels_ZoneItemsBecomeStock()
        {
            var sim = OwnKit.Quiet(_d);
            var s = sim.State;
            s.Cash = 0;
            OwnKit.PutFinished(sim, "bed_basic", 1);
            var o = OwnKit.Retail(sim, "bed_basic", 2, 1);
            double rel = Stock.Retailer(s, "shop_sunny").Relation;
            OwnKit.Days(sim, 0.5);
            Assert.AreEqual(1, Stock.Gathered(s, o));
            OwnKit.Days(sim, o.PickupDay + _d.Retail.Rules.CancelAfterDays + 1.5 - s.TotalDays);
            Assert.IsNull(s.Order(o.Id));
            Assert.AreEqual(1, Stock.Free(s, "bed_basic"), "모인 완성품은 재고로 돌아온다");
            Assert.AreEqual(rel + _d.Retail.Rules.Cancel, Stock.Retailer(s, "shop_sunny").Relation);
            Assert.IsFalse(s.Trucks.Any(t => t.OrderId == o.Id));
        }

        [Test]
        public void Materials_BoughtForOrders_AndBaseStock_WithinCashReserve()
        {
            var sim = OwnKit.Quiet(_d);
            var s = sim.State;
            int cost = _d.Business.Model("bed_basic").MaterialCost;
            var o = OwnKit.Retail(sim, "bed_basic", 3, 4);
            OwnKit.Do(sim, new SetBaseStockCommand("bed_basic", 2));
            long cash = s.Cash;
            OwnKit.Days(sim, 1.01);
            Assert.AreEqual(cash - 5L * cost, s.Cash, "주문 3 + 기본 보유량 2");
            Assert.AreEqual(3, Stock.Covered(s, o), "주문 몫이 먼저");
            Assert.AreEqual(2, Stock.Restock(s, "bed_basic").Qty, "남는 2개는 기본 보유량 채우기");
            OwnKit.Days(sim, 1);
            Assert.AreEqual(cash - 5L * cost, s.Cash, "더 사지 않는다");

            var poor = OwnKit.Quiet(_d, 2);
            poor.State.Cash = _d.Business.Stock.CashReserve + cost + 10;
            var p = OwnKit.Retail(poor, "bed_basic", 3, 4);
            OwnKit.Days(poor, 1.01);
            Assert.AreEqual(1, Stock.Covered(poor.State, p), "현금 하한을 남긴다");
            poor.State.Cash = _d.Business.Stock.CashReserve;
            OwnKit.Days(poor, 1);
            Assert.IsTrue(OwnKit.Drain(poor).Any(e => e is MaterialsNoCash));
        }

        [Test]
        public void BaseStock_IsBottomRank_AndCannotMoveOrGroup()
        {
            var sim = OwnKit.Quiet(_d);
            var s = sim.State;
            OwnKit.Do(sim, new SetBaseStockCommand("bed_basic", 3));
            OwnKit.Days(sim, 1.01);
            var job = Stock.Restock(s, "bed_basic");
            Assert.IsNotNull(job);
            var o = OwnKit.Retail(sim, "bed_basic", 1, 5);
            OwnKit.Days(sim, 0.05);
            Assert.Less(OrderPriority.Rank(s, o.Id), OrderPriority.Rank(s, job.Id), "기본 보유량 채우기는 늘 맨 아래");
            OwnKit.Do(sim, new MoveOrderCommand(job.Id, -1));
            OwnKit.Do(sim, new GroupOrdersCommand(o.Id, job.Id));
            Assert.Less(OrderPriority.Rank(s, o.Id), OrderPriority.Rank(s, job.Id));
            Assert.AreEqual(1, OrderPriority.UserGroups(s));
        }

        [Test]
        public void BaseStock_Clamped()
        {
            var sim = OwnKit.Quiet(_d);
            OwnKit.Do(sim, new SetBaseStockCommand("bed_basic", 99));
            Assert.AreEqual(_d.Business.Stock.MaxPerModel, Stock.Model(sim.State, "bed_basic").BaseStock);
            OwnKit.Do(sim, new SetBaseStockCommand("bed_basic", -3));
            Assert.AreEqual(0, Stock.Model(sim.State, "bed_basic").BaseStock);
        }

        [Test]
        public void BaseStockItems_MoveToNewOrder()
        {
            var sim = OwnKit.Quiet(_d);
            var s = sim.State;
            OwnKit.Do(sim, new SetBaseStockCommand("bed_basic", 2));
            OwnKit.Days(sim, 1.01);
            var job = Stock.Restock(s, "bed_basic");
            Assert.AreEqual(2, job.Qty);
            OwnKit.Do(sim, new SetBaseStockCommand("bed_basic", 0));
            var o = OwnKit.Retail(sim, "bed_basic", 2, 4);
            OwnKit.Days(sim, 0.05);
            Assert.AreEqual(2, Stock.Covered(s, o), "만드는 중인 보유량 몫은 주문 몫이 된다");
            Assert.IsNull(Stock.Restock(s, "bed_basic"));
        }
    }

    /// <summary>일 고르기·대차·묶음·팀 공정 시나리오 (M2R C).</summary>
    public class WorkPickTests
    {
        DataSet _d;

        [SetUp]
        public void SetUp() => _d = TestData.LoadReal();

        [Test]
        public void Unloader_UsesNearestEmptyCart_NotCutterMiddle()
        {
            var sim = OwnKit.Quiet(_d, 1, true);
            var s = sim.State;
            s.Cash = 0;
            var o = OwnKit.Retail(sim, "bed_basic", 3, 4);
            s.Trucks.Add(new Truck { Id = s.NextTruckId++, Kind = TruckKind.Material, OrderId = o.Id, ArriveDay = 0.2, Remaining = 3 });
            int middle = s.CartAt("st_cut.in").Id;
            bool restock = false, middleLoaded = false;
            int n = SimTestKit.RunUntil(sim, () =>
            {
                foreach (var w in s.Workers) if (w.Task != null && w.Task.Kind == HaulKind.Restock) restock = true;
                var mc = s.Cart(middle);
                if (mc != null && !mc.IsEmpty && mc.SpotId != "st_cut.in") middleLoaded = true;
                return s.Items.Count(i => i.OrderId == o.Id && i.StepIndex >= 1) >= 1;
            }, 8 * 200);
            Assert.GreaterOrEqual(n, 0, SimTestKit.Dump(sim));
            Assert.IsFalse(restock, "가공기 가운데 대차를 끌고 가서 싣지 않는다");
            Assert.IsFalse(middleLoaded, "가운데 대차는 파렛트 앞에서 실리지 않는다");
        }

        [Test]
        public void TopOrderAtAssembly_BothWorkersAssembleAndPack()
        {
            var sim = OwnKit.Quiet(_d, 1, true); // 실제 시작 2명: 가공·조립 담당
            var s = sim.State;
            s.Cash = 0;
            var first = OwnKit.Retail(sim, "bed_basic", 7, 3);
            var second = OwnKit.Retail(sim, "bed_basic", 3, 4, "shop_maru");
            int left = 7 - OwnKit.Load(sim, "st_asm.in", first, "bed_basic", 2, 7);
            left -= OwnKit.Load(sim, "st_edge.out", first, "bed_basic", 2, left);
            Assert.AreEqual(0, left, "시험 준비: 7개가 조립 앞에 있어야 한다");
            sim.Enqueue(new DebugAddMaterialCommand("bed_basic", 3, second.PickupDay, second.Id));
            int atCut = 0;
            int n = SimTestKit.RunUntil(sim, () =>
            {
                foreach (var w in s.Workers)
                    if (w.Task == null && w.State == WorkerState.Working && w.TargetStation != null && s.Station(w.TargetStation).Process == "cut") atCut++;
                return s.Items.Count(i => i.OrderId == first.Id && !ProductionOps.IsFinished(_d, i)) == 0;
            }, 40 * 200);
            Assert.GreaterOrEqual(n, 0, SimTestKit.Dump(sim));
            Assert.AreEqual(0, atCut, "1순위를 다 포장할 때까지 아무도 가공(2순위)으로 가지 않는다");
            int done = SimTestKit.RunUntil(sim, () => s.Items.Any(i => i.OrderId == second.Id && i.StepIndex >= 1), 10 * 200);
            Assert.GreaterOrEqual(done, 0, "그다음 2순위를 한다\n" + SimTestKit.Dump(sim));
        }

        [Test]
        public void GroupedOrders_ProgressAsOne()
        {
            var sim = OwnKit.Quiet(_d, 1, true);
            var s = sim.State;
            s.Cash = 0;
            var a = OwnKit.Retail(sim, "bed_basic", 2, 4);
            var b = OwnKit.Retail(sim, "bed_basic", 2, 5, "shop_maru");
            sim.Enqueue(new DebugAddMaterialCommand("bed_basic", 2, a.PickupDay, a.Id));
            sim.Enqueue(new DebugAddMaterialCommand("bed_basic", 2, b.PickupDay, b.Id));
            OwnKit.Do(sim, new GroupOrdersCommand(a.Id, b.Id));
            Assert.AreEqual(OrderPriority.Rank(s, a.Id), OrderPriority.Rank(s, b.Id), "한 묶음");
            bool mixed = false;
            double bStarted = -1, aPacked = -1;
            int n = SimTestKit.RunUntil(sim, () =>
            {
                foreach (var c in s.Carts)
                    if (c.Items.Any(id => s.Item(id).OrderId == a.Id) && c.Items.Any(id => s.Item(id).OrderId == b.Id)) mixed = true;
                if (bStarted < 0 && s.Items.Any(i => i.OrderId == b.Id && i.StepIndex >= 1)) bStarted = s.TotalDays;
                if (aPacked < 0 && (a.ReadyDay >= 0 || a.State == OrderState.Done)) aPacked = s.TotalDays;
                return (a.State == OrderState.Done || a.ReadyDay >= 0) && (b.State == OrderState.Done || b.ReadyDay >= 0); // 둘 다 다 모임
            }, 60 * 200);
            Assert.GreaterOrEqual(n, 0, SimTestKit.Dump(sim));
            Assert.IsTrue(mixed, "묶음은 한 대차에 함께 실려 간다");
            Assert.GreaterOrEqual(bStarted, 0);
            Assert.Less(bStarted, aPacked, "주문 1을 다 끝낸 뒤에야 주문 2를 시작하지 않는다 (한 묶음으로 함께 흐른다)");
        }

        [Test]
        public void RealGame_ThreeMonths_TeamsNeverSwap([Values(1ul, 2ul, 3ul)] ulong seed)
        {
            var sim = new Simulation(_d, Simulation.NewGame(_d, seed));
            OwnKit.Crew(sim, "st_asm", "st_asm", "st_pack", "st_pack");
            var counter = new SwapCounter();
            var ev = new List<SimEvent>();
            var s = sim.State;
            for (int k = 0; k < 84 * 200; k++)
            {
                sim.Step(_d.Config.SimStep);
                counter.Step(sim);
                if (k % 4 == 0) SimTestKit.AssertNoCartOverlap(sim);
                sim.DrainEvents(ev);
                foreach (var e in ev) if (e is StallWarning) Assert.Fail($"{s.TotalDays:F1}일 멈춤\n" + SimTestKit.Dump(sim));
                ev.Clear();
            }
            Assert.AreEqual(0, counter.Swaps, "역할 뒤바뀜:\n" + string.Join("\n", counter.Notes));
            Assert.Greater(s.OrdersDone, 3, "실제로 주문을 쳐내야 의미가 있다");
        }
    }

    /// <summary>세이브 버전 (M2R 이전은 변환하지 않는다. M2R(3)은 4로 변환한다).</summary>
    public class SaveVersionTests
    {
        const string V1 = "Assets/Tests/EditMode/Fixtures/save_v1.json";

        [Test]
        public void OldSave_IsIncompatible()
        {
            string json = File.ReadAllText(V1);
            StringAssert.StartsWith("{\"Version\":1,", json);
            Assert.IsNull(SaveCodec.Deserialize(json, out string err));
            Assert.AreEqual(SaveCodec.IncompatibleError, err);
            Assert.IsNull(SaveCodec.Deserialize("{\"Version\":2,\"State\":{}}", out err));
            Assert.AreEqual(SaveCodec.IncompatibleError, err);
        }

        /// <summary>M2R(버전 3) 세이브: 새 필드(가구점 실적, 트럭 몫)가 없어도 읽고, 실적을 주문 기록으로 채우고, 이어서 돈다 (M2R2·M4).</summary>
        [Test]
        public void M2RSave_Migrates_AndKeepsPlaying()
        {
            var d = TestData.LoadReal();
            var a = new Simulation(d, Simulation.NewGame(d, 3));
            OwnKit.Days(a, 75);
            int done = 0;
            foreach (var o in a.State.Orders) if (o.Kind == OrderKind.Retail && o.State == OrderState.Done) done++;
            Assert.Greater(done, 0, "끝난 주문이 있어야 실적 변환을 확인할 수 있다");
            var j = Newtonsoft.Json.Linq.JObject.Parse(SaveCodec.Serialize(a.State));
            j["Version"] = 3;
            foreach (var r in j["State"]["Retailers"])
                foreach (var f in new[] { "Revenue", "Done", "OnTime", "LastOrderDay", "LastOrderModel", "LastOrderQty", "LastDoneDay", "CommentKey", "LastVisitDay" })
                    ((Newtonsoft.Json.Linq.JObject)r).Remove(f);
            foreach (var t in j["State"]["Trucks"]) ((Newtonsoft.Json.Linq.JObject)t).Remove("Shares");
            var file = SaveCodec.Deserialize(j.ToString(), out string err);
            Assert.IsNotNull(file, err);
            Assert.AreEqual(SaveCodec.CurrentVersion, file.Version);
            int migrated = 0;
            foreach (var r in file.State.Retailers) { migrated += r.Done; Assert.LessOrEqual(r.OnTime, r.Done); }
            Assert.AreEqual(done, migrated);
            var b = new Simulation(d, file.State);
            OwnKit.Days(b, 30);
            Assert.Greater(b.State.TotalDays, a.State.TotalDays + 29);
        }

        [Test]
        public void CurrentSave_RoundTrips_AndPlaysDeterministically()
        {
            var d = TestData.LoadReal();
            var a = new Simulation(d, Simulation.NewGame(d, 9));
            OwnKit.Days(a, 30);
            var c = new Simulation(d, SaveCodec.Deserialize(SaveCodec.Serialize(a.State), out string err).State);
            Assert.IsNull(err);
            OwnKit.Days(a, 20);
            OwnKit.Days(c, 20);
            Assert.IsTrue(a.State.Orders.Any(o => o.Kind == OrderKind.Retail), "도매 주문이 도는 상태여야 의미가 있다");
            Assert.AreEqual(SaveCodec.Fingerprint(a.State), SaveCodec.Fingerprint(c.State));
        }
    }

    /// <summary>실제 게임 장시간 테스트 (가구점 주문만): 멈춤 0·겹침 0.</summary>
    public class OwnModelSoakTests
    {
        [Test]
        public void ThreeMonths_NoStall_NoOverlap([Values(2, 3, 4, 5, 6)] int crew, [Values(1ul, 2ul)] ulong seed)
        {
            var d = TestData.LoadReal();
            var sim = new Simulation(d, Simulation.NewGame(d, seed));
            var s = sim.State;
            string[] all = { "st_cut", "st_asm", "st_edge", "st_pack", "st_cut", "st_asm" };
            OwnKit.Crew(sim, all.Take(crew).ToArray());
            var ev = new List<SimEvent>();
            for (int k = 0; k < 84 * 200; k++)
            {
                sim.Step(d.Config.SimStep);
                if (k % 4 == 0) SimTestKit.AssertNoCartOverlap(sim);
                sim.DrainEvents(ev);
                foreach (var e in ev) if (e is StallWarning) Assert.Fail($"{s.TotalDays:F1}일 멈춤\n" + SimTestKit.Dump(sim));
                ev.Clear();
            }
            Assert.Greater(s.OrdersDone, 3, "주문을 쳐내야 한다");
            Assert.AreEqual(0, s.Orders.Count(o => o.Kind == OrderKind.Retail && o.State == OrderState.Late), "늦은 주문 없음");
        }

        /// <summary>
        /// M2R2·M4 장기: 실제 게임 1년, 4명 (조립 2·포장 2 팀, 또는 기본 담당 + 담당 없는 2명): 멈춤 0, 대차 겹침 0, 역할 뒤바뀜 0,
        /// 그리고 주문이 밀려 있는데 4주 동안 하나도 못 파는 "말없는 헛돌기"도 없다 (시드 8에서 짝 들기가 헛돌던 문제).
        /// </summary>
        [Test]
        public void OneYear_FourWorkers_NoStall_NoOverlap_NoSwap_KeepsSelling([Values(1ul, 4ul, 8ul)] ulong seed, [Values(true, false)] bool teams)
        {
            var d = TestData.LoadReal();
            d.Config.StartWorkers = 4; // 팀이 아니면 새 게임 기본 담당 (가공·조립) + 담당 없는 2명
            var sim = new Simulation(d, Simulation.NewGame(d, seed));
            var s = sim.State;
            if (teams) OwnKit.Crew(sim, "st_asm", "st_asm", "st_pack", "st_pack");
            var counter = new SwapCounter();
            var ev = new List<SimEvent>();
            int perDay = (int)System.Math.Round(d.Config.SecondsPerDay / d.Config.SimStep);
            int dpm = Calendar.DaysPerMonth(d.Config);
            int soldAt = 0;
            for (int day = 0; day < dpm * 12; day++)
            {
                for (int i = 0; i < perDay; i++)
                {
                    sim.Step(d.Config.SimStep);
                    counter.Step(sim);
                    if (i % 4 == 0) SimTestKit.AssertNoCartOverlap(sim);
                }
                sim.DrainEvents(ev);
                foreach (var e in ev) if (e is StallWarning) Assert.Fail($"{s.TotalDays:F1}일 멈춤\n" + SimTestKit.Dump(sim));
                ev.Clear();
                if (day % dpm == dpm - 1)
                {
                    bool backlog = s.Orders.Any(o => o.Kind == OrderKind.Retail && o.State != OrderState.Done && o.AcceptedDay < s.TotalDays - dpm);
                    Assert.IsFalse(backlog && s.OwnSold == soldAt, $"{s.TotalDays:F0}일: 한 달 동안 하나도 못 팔았다\n" + SimTestKit.Dump(sim));
                    soldAt = s.OwnSold;
                }
            }
            Assert.AreEqual(0, counter.Swaps, "역할 뒤바뀜:\n" + string.Join("\n", counter.Notes));
            Assert.Greater(s.OrdersDone, 40, "1년이면 주문을 많이 쳐낸다");
        }
    }
}
