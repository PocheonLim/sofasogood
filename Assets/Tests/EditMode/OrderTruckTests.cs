using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using SofaSoGood.Core.Data;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Sim;
using SofaSoGood.Core.Systems;

namespace SofaSoGood.Tests
{
    /// <summary>제안·주문·트럭·정산 (M1.6·M1.7, SPEC 7.4~7.6).</summary>
    public class OrderTruckTests
    {
        DataSet _data;

        [SetUp]
        public void SetUp() => _data = TestData.Load();

        Simulation NewGame(params string[] keep)
        {
            var s = Simulation.NewGame(_data, 1);
            var sim = new Simulation(_data, s) { AllowDebug = true };
            if (keep.Length > 0) s.Workers.RemoveAll(w => !keep.Contains(w.Assignment));
            return sim;
        }

        static double Step(Simulation sim) => sim.Data.Config.SimStep;

        /// <summary>정해 둔 제안을 넣고 수락한다.</summary>
        static Order Accept(Simulation sim, string product, int qty, int leadDays, int fee = 100)
        {
            var s = sim.State;
            var offer = new Offer { Id = s.NextOfferId++, ClientId = "client_a", ProductId = product, Qty = qty, UnitFee = fee, LeadDays = leadDays, ExpireDay = s.TotalDays + 10 };
            s.Offers.Add(offer);
            sim.Enqueue(new AcceptOfferCommand(offer.Id));
            sim.ApplyCommands();
            return s.Orders.Last();
        }

        static bool RunUntil(Simulation sim, System.Func<bool> cond, double seconds, RoleInvariants inv = null)
        {
            int n = (int)(seconds / sim.Data.Config.SimStep);
            for (int i = 0; i < n; i++)
            {
                if (cond()) return true;
                sim.Step(sim.Data.Config.SimStep);
                inv?.Check();
            }
            return cond();
        }

        [Test]
        public void FirstOffer_AppearsOnFirstDay()
        {
            var sim = NewGame();
            sim.Step(Step(sim));
            Assert.AreEqual(1, sim.State.Offers.Count, "새 게임 첫날 제안 1개 (firstOfferOnDay 0)");
            var o = sim.State.Offers[0];
            var c = _data.Clients.First(x => x.Id == o.ClientId);
            Assert.IsTrue(c.Products.ContainsKey(o.ProductId));
            Assert.AreEqual(0, o.UnitFee % 10, "단가는 10 단위");
            var fo = _data.Offers.FirstOffer;
            Assert.IsNotNull(fo, "첫 제안 고정값 (M1.7R2)");
            Assert.AreEqual(fo.Client, o.ClientId);
            Assert.AreEqual(fo.Product, o.ProductId, "첫날 제안은 작고 쉬운 주문 (침대 2~3개)");
            Assert.That(o.Qty, Is.InRange(fo.Qty.Min, fo.Qty.Max));
            Assert.That(o.LeadDays, Is.InRange(fo.LeadDays.Min, fo.LeadDays.Max));
        }

        [Test]
        public void FirstOffer_Accepted_MaterialTruckComesSameDay()
        {
            var sim = NewGame();
            sim.Step(Step(sim));
            var o = sim.State.Offers.Single();
            Assert.IsTrue(o.First);
            sim.Enqueue(new AcceptOfferCommand(o.Id));
            sim.Step(Step(sim));
            Assert.AreEqual(0, _data.Offers.FirstOffer.MaterialDelayDays, 1e-9);
            var t = sim.State.Trucks.First(x => x.Kind == TruckKind.Material);
            Assert.IsTrue(t.Docked, "첫 주문은 자재 트럭이 첫날 바로 온다");
            Assert.Less(sim.State.TotalDays, 0.05);
        }

        [Test]
        public void Offers_ExpireAfterOfferExpireDays_AndNeverExceedMaxOpen()
        {
            var sim = NewGame();
            sim.Step(Step(sim));
            int first = sim.State.Offers[0].Id;
            int max = 0;
            RunUntil(sim, () => { max = System.Math.Max(max, sim.State.Offers.Count); return false; }, _data.Config.SecondsPerDay * 40);
            Assert.IsFalse(sim.State.Offers.Any(o => o.Id == first), "만료된 제안은 사라진다");
            Assert.LessOrEqual(max, _data.Offers.MaxOpenOffers);
            Assert.Greater(sim.State.NextOfferId, 3, "40일 동안 제안이 여러 개 생긴다");
        }

        [Test]
        public void Accept_CreatesOrderAndTrucks_RespectsMaxActiveOrders()
        {
            var sim = NewGame();
            var s = sim.State;
            int max = sim.Factory.MaxActiveOrders;
            for (int i = 0; i < max; i++) Accept(sim, "nightstand", 4, 20);
            Assert.AreEqual(max, s.Orders.Count);
            Assert.AreEqual(max * 2, s.Trucks.Count, "주문마다 자재 트럭·픽업 트럭");
            var extra = new Offer { Id = s.NextOfferId++, ClientId = "client_a", ProductId = "nightstand", Qty = 4, UnitFee = 90, LeadDays = 20, ExpireDay = 9 };
            s.Offers.Add(extra);
            sim.Enqueue(new AcceptOfferCommand(extra.Id));
            sim.ApplyCommands();
            Assert.AreEqual(max, s.Orders.Count, "진행 주문이 maxActiveOrders면 수락하지 않는다");
            Assert.IsTrue(s.Offers.Contains(extra));
            sim.Enqueue(new RejectOfferCommand(extra.Id));
            sim.ApplyCommands();
            Assert.IsFalse(s.Offers.Contains(extra));
        }

        [Test]
        public void MaterialTruck_ArrivesNextDay_CutOwnerUnloadsToPallets()
        {
            var sim = NewGame();
            var s = sim.State;
            var order = Accept(sim, "bookshelf", 10, 20);
            var cut = s.Workers.First(w => w.Assignment == "st_cut");
            Assert.IsTrue(RunUntil(sim, () => TruckSystem.DockedTruck(s, TruckKind.Material) != null, _data.Config.SecondsPerDay * 1.5));
            Assert.GreaterOrEqual(s.TotalDays, 1.0 - 1e-6, "수락 다음 날 시작에 도착");
            Assert.IsTrue(RunUntil(sim, () => cut.Task != null && cut.Task.Kind == HaulKind.Unload, 5), "가공 담당이 하역 (1순위)\n" + SimTestKit.Dump(sim));
            Assert.IsTrue(RunUntil(sim, () => TruckSystem.DockedTruck(s, TruckKind.Material) == null, 20), "다 내리면 떠난다");
            var mats = s.Items.Where(i => i.OrderId == order.Id).ToList();
            Assert.AreEqual(10, mats.Count);
            Assert.IsTrue(mats.All(i => i.PickupDay == order.PickupDay));
            Assert.IsTrue(mats.All(i => i.State == ItemState.OnPallet || i.State == ItemState.OnCart || i.State == ItemState.InProcess));
        }

        [Test]
        public void NoCutOwner_IdleWorkerUnloads()
        {
            var sim = NewGame("st_edge", "st_asm", "st_pack");
            var s = sim.State;
            Accept(sim, "nightstand", 6, 20);
            Assert.IsTrue(RunUntil(sim, () => s.Workers.Any(w => w.Task != null && w.Task.Kind == HaulKind.Unload), _data.Config.SecondsPerDay * 2), SimTestKit.Dump(sim));
            Assert.IsTrue(RunUntil(sim, () => s.Items.Count(i => i.OrderId > 0) == 6, 20));
        }

        [Test]
        public void FullOrder_NearestFreeWorkerLoadsByHand_PaidOnLastLoad()
        {
            var sim = NewGame();
            var s = sim.State;
            var order = Accept(sim, "nightstand", 8, 30, fee: 100);
            var inv = new RoleInvariants(sim);
            long cash0 = s.Cash;
            bool loaded = false, carried = false;
            Assert.IsTrue(RunUntil(sim, () =>
            {
                // 트럭 최우선: 손이 빈 사람 중 가까운 한 명이 싣는다 (한 트럭에 한 명)
                int loaders = s.Workers.Count(w => w.Task != null && w.Task.Kind == HaulKind.TruckLoad);
                Assert.LessOrEqual(loaders, 1);
                loaded |= loaders == 1;
                foreach (var w in s.Workers)
                    if (w.Task != null && w.Task.Kind == HaulKind.TruckLoad && w.Task.Phase == HaulPhase.LoadCarry && w.Task.Load.Count > 0) carried = true;
                return order.State == OrderState.Done;
            }, _data.Config.SecondsPerDay * 34, inv), SimTestKit.Dump(sim));
            Assert.IsTrue(loaded, "직원이 상차");
            Assert.IsTrue(carried, "손에 들고 도크까지 걸어간다 (순간 이동 없음)");
            Assert.AreEqual(8, order.Delivered);
            Assert.AreEqual(0, order.LateDays);
            Assert.AreEqual(800, order.Paid);
            Assert.AreEqual(cash0 + 800 - s.Reports.Sum(r => r.Salaries + r.Rent), s.Cash, "마지막 상차 때 입금 (그 사이 월말 정산 지출은 뺀다)");
            Assert.IsFalse(s.Items.Any(i => i.OrderId == order.Id), "실려 나간 아이템은 지운다");
            Assert.IsFalse(s.Trucks.Any(t => t.OrderId == order.Id), "트럭은 떠났다");
        }

        [Test]
        public void ShortLead_TruckLeavesPartial_OrderLate_RetryTruckFinishes_WithPenalty()
        {
            var sim = NewGame();
            var s = sim.State;
            var order = Accept(sim, "nightstand", 8, 3, fee: 100);
            var events = new List<SimEvent>();
            bool late = false;
            Assert.IsTrue(RunUntil(sim, () =>
            {
                sim.DrainEvents(events);
                if (events.OfType<OrderLate>().Any()) late = true;
                events.Clear();
                return order.State == OrderState.Done;
            }, _data.Config.SecondsPerDay * 40), SimTestKit.Dump(sim));
            Assert.IsTrue(late, "픽업 트럭이 다 싣지 못하고 떠나면 Late");
            Assert.Greater(order.LateDays, 0);
            var L = _data.Events.Late;
            double pen = System.Math.Min(L.MaxPenalty, L.PenaltyPerDay * order.LateDays);
            Assert.AreEqual((long)System.Math.Round(800 * (1 - pen)), order.Paid);
        }

        [Test]
        public void PickupTruck_NothingPacked_DoesNotCome_ComesDayAfterFirstPacked_LateRuleUnchanged()
        {
            var sim = NewGame();
            var s = sim.State;
            s.Workers.Clear();
            var order = Accept(sim, "nightstand", 4, 2);
            double day = _data.Config.SecondsPerDay, wait = _data.Events.Truck.PickupWaitDays;
            Assert.IsFalse(RunUntil(sim, () => TruckSystem.DockedTruck(s, TruckKind.Pickup) != null, day * (2 + wait) - 1), "실을 것이 없으면 오지 않는다");
            Assert.AreEqual(OrderState.Active, order.State);
            Assert.IsFalse(RunUntil(sim, () => TruckSystem.DockedTruck(s, TruckKind.Pickup) != null, 2));
            Assert.AreEqual(OrderState.Late, order.State, "늦는 때는 트럭이 와서 기다리다 떠나는 때와 같다");
            Assert.IsFalse(RunUntil(sim, () => TruckSystem.DockedTruck(s, TruckKind.Pickup) != null, day * 1.5));
            PutFinishedOnFloor(sim, order, 1);
            double made = s.TotalDays;
            Assert.IsTrue(RunUntil(sim, () => TruckSystem.DockedTruck(s, TruckKind.Pickup) != null, day * 1.2));
            Assert.AreEqual(System.Math.Floor(made) + 1, s.TotalDays, 0.02, "생기면 다음 날 온다");
        }

        [Test]
        public void PickupTruck_WaitsWhileNotAllReady_ThenLeavesAfterPickupWaitDays()
        {
            var sim = NewGame();
            var s = sim.State;
            var order = Accept(sim, "nightstand", 4, 1);
            PutFinishedOnFloor(sim, order, 1);
            Assert.IsTrue(RunUntil(sim, () => TruckSystem.DockedTruck(s, TruckKind.Pickup) != null, _data.Config.SecondsPerDay * 1.5));
            double arrived = s.TotalDays;
            Assert.IsTrue(RunUntil(sim, () => TruckSystem.DockedTruck(s, TruckKind.Pickup) == null, _data.Config.SecondsPerDay * 3));
            Assert.AreEqual(_data.Events.Truck.PickupWaitDays, s.TotalDays - arrived, 0.01);
            Assert.AreEqual(OrderState.Late, order.State);
            var retry = s.Trucks.Single(t => t.Kind == TruckKind.Pickup && t.OrderId == order.Id);
            Assert.AreEqual(System.Math.Floor(s.TotalDays + 1e-9) + _data.Events.Late.RetryTruckEveryDays, retry.ArriveDay, 1e-9);
        }

        /// <summary>완성품 n개를 출고 첫 칸 바닥 더미로 둔다 (그 주문, 포장까지 끝난 것).</summary>
        static void PutFinishedOnFloor(Simulation sim, Order order, int n)
        {
            var s = sim.State;
            int last = sim.Data.Product(order.ProductId).Route.Length;
            var spot = sim.Spots.Outbound[0];
            var f = s.FloorStacks.FirstOrDefault(x => x.SpotId == spot.Id);
            if (f == null) { f = new FloorStack { SpotId = spot.Id, ProductId = order.ProductId }; s.FloorStacks.Add(f); }
            for (int i = 0; i < n; i++)
            {
                var it = new Item { Id = s.NextItemId++, OrderId = order.Id, ProductId = order.ProductId, StepIndex = last, PickupDay = order.PickupDay, State = ItemState.OnFloor, Location = spot.Id };
                s.Items.Add(it);
                f.Items.Add(it.Id);
            }
        }

        [Test]
        public void EarlyFinish_ReadyInOutbound_TruckNextDay_PaidImmediately_NoPenalty()
        {
            var sim = NewGame();
            var s = sim.State;
            var order = Accept(sim, "nightstand", 8, 30, fee: 100);
            var events = new List<SimEvent>();
            int readyEvents = 0, pickupArrivals = 0;
            Assert.IsTrue(RunUntil(sim, () =>
            {
                sim.DrainEvents(events);
                readyEvents += events.OfType<OrderReady>().Count();
                pickupArrivals += events.OfType<TruckArrived>().Count(e => e.Kind == TruckKind.Pickup);
                events.Clear();
                return order.State == OrderState.Done;
            }, _data.Config.SecondsPerDay * 34, new RoleInvariants(sim)), SimTestKit.Dump(sim));
            Assert.AreEqual(1, readyEvents, "수량이 모두 출고 영역에 모이면 납품 준비 완료 한 번");
            Assert.GreaterOrEqual(order.ReadyDay, 0);
            Assert.Less(order.ReadyDay + 1, order.PickupDay, "픽업일보다 일찍 준비됨");
            Assert.Less(s.TotalDays, order.PickupDay, "픽업일 전에 끝나 입금");
            Assert.AreEqual(1, pickupArrivals, "다음 날 시작에 온 트럭이 한 번에 다 싣는다 (다시 오지 않는다)");
            // 트럭은 기다릴 시간이 지나도 손에 들고 오는 직원이 있으면 그 짐까지 받고 떠난다 (침대 공장 배치에서 마지막 짐이 기다림 끝을 조금 넘는다)
            var tr = _data.Events.Truck;
            double lastCarryDays = (2 * tr.LoadCarryMax * tr.LoadSecondsPerUnit + 4) / _data.Config.SecondsPerDay;
            Assert.LessOrEqual(s.TotalDays, order.ReadyDay + 1 + tr.PickupWaitDays + lastCarryDays + 1e-6, "기다림 + 들고 오던 마지막 짐 안에 다 싣는다");
            Assert.AreEqual(0, order.LateDays);
            Assert.AreEqual(800, order.Paid, "감액 없이 전액");
        }

        [Test]
        public void Ready_MovesPickupTruckToNextDayStart()
        {
            var sim = NewGame();
            var s = sim.State;
            var order = Accept(sim, "nightstand", 6, 20);
            s.Trucks.RemoveAll(t => t.Kind == TruckKind.Material && t.OrderId == order.Id);
            PutFinishedOnFloor(sim, order, 5);
            sim.Step(Step(sim));
            Assert.AreEqual(-1, order.ReadyDay, "5/6개는 아직 준비 완료가 아니다");
            PutFinishedOnFloor(sim, order, 1);
            sim.Step(Step(sim));
            Assert.AreEqual(0, order.ReadyDay);
            var truck = s.Trucks.Single(t => t.Kind == TruckKind.Pickup && t.OrderId == order.Id);
            Assert.AreEqual(1.0, truck.ArriveDay, 1e-9, "다음 날 시작에 온다");
            Assert.IsTrue(RunUntil(sim, () => TruckSystem.DockedTruck(s, TruckKind.Pickup) != null, _data.Config.SecondsPerDay * 1.2));
            Assert.AreEqual(1.0, s.TotalDays, 0.01);
        }

        [Test]
        public void EarlyTruck_CannotFinish_NotLate_ComesAgainNextDay()
        {
            var sim = NewGame();
            var s = sim.State;
            var order = Accept(sim, "nightstand", 4, 20);
            s.Trucks.RemoveAll(t => t.Kind == TruckKind.Material && t.OrderId == order.Id);
            PutFinishedOnFloor(sim, order, 4);
            s.Workers.Clear(); // 실을 사람이 없다
            Assert.IsTrue(RunUntil(sim, () => TruckSystem.DockedTruck(s, TruckKind.Pickup) != null, _data.Config.SecondsPerDay * 1.5));
            Assert.IsTrue(RunUntil(sim, () => TruckSystem.DockedTruck(s, TruckKind.Pickup) == null, _data.Config.SecondsPerDay * 2));
            Assert.AreEqual(OrderState.Active, order.State, "픽업일 전에 일찍 온 트럭이 못 실었으면 늦은 게 아니다");
            var again = s.Trucks.Single(t => t.Kind == TruckKind.Pickup && t.OrderId == order.Id);
            Assert.AreEqual(System.Math.Floor(s.TotalDays + 1e-9) + _data.Events.Late.RetryTruckEveryDays, again.ArriveDay, 1e-9);
        }

        [Test]
        public void NotReadyByPickupDay_TruckOnPickupDay_LatePenalty()
        {
            var sim = NewGame();
            var s = sim.State;
            var order = Accept(sim, "bookshelf", 10, 6, fee: 100);
            Assert.IsTrue(RunUntil(sim, () => order.State == OrderState.Done, _data.Config.SecondsPerDay * 40), SimTestKit.Dump(sim));
            Assert.AreEqual(-1, order.ReadyDay, "픽업일 전에 다 모이지 않았다");
            Assert.Greater(order.LateDays, 0);
            var L = _data.Events.Late;
            Assert.AreEqual((long)System.Math.Round(1000 * (1 - System.Math.Min(L.MaxPenalty, L.PenaltyPerDay * order.LateDays))), order.Paid, "지연 패널티");
            Assert.Less(order.Paid, 1000);
        }

        [Test]
        public void RealNewGame_StartsWithTwoWorkers_CutAndAssembly()
        {
            var real = TestData.LoadReal();
            var s = Simulation.NewGame(real, 1);
            CollectionAssert.AreEqual(new[] { "st_cut", "st_asm" }, s.Workers.Select(w => w.Assignment).ToArray(), "새 게임은 2명: 가공·조립 담당 (M1.7R)");
        }

        [Test]
        public void MonthEnd_PaysSalariesAndRent_EmitsReportWithClerkComment()
        {
            var sim = NewGame();
            var s = sim.State;
            s.Cash = 5000;
            s.MonthRevenue = 1000;
            long salaries = s.Workers.Sum(w => (long)WorkerOps.Salary(w, _data.Workers));
            long rent = _data.Config.RentPerMonth["tier1"];
            var events = new List<SimEvent>();
            int monthDays = _data.Config.DaysPerWeek * _data.Config.WeeksPerMonth;
            Assert.IsTrue(RunUntil(sim, () => { sim.DrainEvents(events); return events.OfType<MonthSettled>().Any(); }, _data.Config.SecondsPerDay * (monthDays + 1)));
            var rep = events.OfType<MonthSettled>().First().Report;
            Assert.AreEqual(monthDays, System.Math.Floor(s.TotalDays + 1e-9), "28일째 끝 = 다음 달 1일 시작에 정산");
            Assert.AreEqual(1, rep.Month);
            Assert.AreEqual(salaries, rep.Salaries);
            Assert.AreEqual(rent, rep.Rent);
            Assert.AreEqual(rep.Revenue - salaries - rent, rep.Profit);
            Assert.AreEqual(rep.CashEnd, s.Cash);
            StringAssert.StartsWith("clerk.month.", rep.ClerkKey);
            Assert.AreEqual(0, s.MonthRevenue, "이번 달 매출은 0으로");
        }

        [Test]
        public void ClerkKey_FollowsMarginBands()
        {
            var m = _data.Balance.Money;
            var rng = new Rng(Rng.CreateState(1));
            StringAssert.StartsWith("clerk.month.loss.", MoneySystem.ClerkKey(m, new MonthReport { Revenue = 1000, Profit = -1 }, rng));
            StringAssert.StartsWith("clerk.month.thin.", MoneySystem.ClerkKey(m, new MonthReport { Revenue = 1000, Profit = 50 }, rng));
            StringAssert.StartsWith("clerk.month.ok.", MoneySystem.ClerkKey(m, new MonthReport { Revenue = 1000, Profit = 150 }, rng));
            StringAssert.StartsWith("clerk.month.great.", MoneySystem.ClerkKey(m, new MonthReport { Revenue = 1000, Profit = 400 }, rng));
        }

        [Test]
        public void NegativeCash_ThreeMonths_GameOverWarning()
        {
            var sim = NewGame();
            var s = sim.State;
            s.Cash = -1;
            var events = new List<SimEvent>();
            int monthDays = _data.Config.DaysPerWeek * _data.Config.WeeksPerMonth;
            RunUntil(sim, () => { sim.DrainEvents(events); return events.OfType<GameOverWarning>().Any(); }, _data.Config.SecondsPerDay * (monthDays * _data.Config.BankruptcyMonths + 1));
            Assert.IsTrue(events.OfType<GameOverWarning>().Any());
            Assert.AreEqual(_data.Config.BankruptcyMonths, s.NegativeMonths);
        }
    }
}
