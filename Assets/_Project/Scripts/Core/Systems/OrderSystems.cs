using System;
using System.Collections.Generic;
using SofaSoGood.Core.Data;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Sim;

namespace SofaSoGood.Core.Systems
{
    /// <summary>하청 제안 생성·만료 (SPEC 7.4, M1.6).</summary>
    public sealed class OfferSystem : ISimSystem
    {
        /// <inheritdoc />
        public void Step(GameState s, StepContext ctx)
        {
            var o = ctx.Data.Offers;
            if (!s.FirstOfferDone && s.TotalDays + 1e-9 >= o.FirstOfferOnDay)
            {
                s.FirstOfferDone = true;
                Create(s, ctx, o.FirstOffer);
            }
            if (!ctx.Boundary.DayStarted) return;
            for (int i = s.Offers.Count - 1; i >= 0; i--)
                if (s.Offers[i].ExpireDay <= s.TotalDays + 1e-9) s.Offers.RemoveAt(i);
            if (ctx.Rng.Chance(1.0 / o.MeanDaysBetweenOffers)) Create(s, ctx);
        }

        /// <summary>제안 하나를 만든다. 열린 제안이 maxOpenOffers면 만들지 않는다. fixedFirst가 있으면 그 거래처·품목·범위로 (첫날 쉬운 주문).</summary>
        public static Offer Create(GameState s, StepContext ctx, FirstOfferDef fixedFirst = null)
        {
            var d = ctx.Data;
            if (s.Offers.Count >= d.Offers.MaxOpenOffers || d.Clients.Count == 0) return null;
            var rng = ctx.Rng;
            var client = fixedFirst != null ? d.Client(fixedFirst.Client) : d.Clients[rng.Range(0, d.Clients.Count - 1)];
            string product = fixedFirst != null ? fixedFirst.Product : PickWeighted(client.Products, rng);
            var p = d.Product(product);
            var qr = fixedFirst != null ? fixedFirst.Qty : client.Qty;
            var lr = fixedFirst != null ? fixedFirst.LeadDays : client.LeadDays;
            int qty = rng.Range(qr.Min, qr.Max);
            int lead = rng.Range(lr.Min, lr.Max);
            int fee = (int)(Math.Round(rng.Range(p.SubcontractFee.Min, p.SubcontractFee.Max) * client.FeeMultiplier / 10.0) * 10);
            var offer = new Offer
            {
                Id = s.NextOfferId++, ClientId = client.Id, ProductId = product, Qty = qty, UnitFee = fee, LeadDays = lead,
                CreatedDay = s.TotalDays, ExpireDay = Math.Floor(s.TotalDays + 1e-9) + d.Offers.OfferExpireDays, First = fixedFirst != null,
            };
            s.Offers.Add(offer);
            ctx.Events.Emit(new OfferCreated(offer.Id));
            return offer;
        }

        /// <summary>가중치 표에서 하나를 고른다 (키 순서를 정렬해 결정론 유지).</summary>
        static string PickWeighted(Dictionary<string, int> weights, Rng rng)
        {
            var keys = new List<string>(weights.Keys);
            keys.Sort(StringComparer.Ordinal);
            int total = 0;
            foreach (var k in keys) total += weights[k];
            int roll = rng.Range(1, total);
            foreach (var k in keys)
            {
                roll -= weights[k];
                if (roll <= 0) return k;
            }
            return keys[keys.Count - 1];
        }
    }

    /// <summary>
    /// 트럭 도착·출발과 대금 (SPEC 7.5, M1.6). 하역·상차 동작은 직원이 한다 (WorkerSystem.Dock).
    /// 자재 트럭은 수락 다음 날 시작에, 픽업 트럭은 픽업일 시작에, 출고 영역에 실을 것이 있을 때만 온다 (없으면 생긴 다음 날). 같은 도크에는 한 대씩 선다 (나머지는 순서를 기다림).
    /// 일찍 가져가기 (M1.7R): 주문 수량이 모두 출고 영역에 모이면 픽업일 전이라도 다음 날 시작에 픽업 트럭이 온다.
    /// </summary>
    public sealed class TruckSystem : ISimSystem
    {
        /// <inheritdoc />
        public void Step(GameState s, StepContext ctx)
        {
            var ev = ctx.Data.Events;
            CheckReady(s, ctx);
            for (int i = 0; i < s.Trucks.Count; i++)
            {
                var t = s.Trucks[i];
                if (t.Docked || t.ArriveDay > s.TotalDays + 1e-9 || DockedTruck(s, t.Kind) != null) continue;
                if (t.Kind == TruckKind.Pickup && !MayCome(s, ctx, t)) continue;
                t.Docked = true;
                if (t.Kind == TruckKind.Pickup) t.LeaveDay = s.TotalDays + ev.Truck.PickupWaitDays;
                ctx.Events.Emit(new TruckArrived(t.Id, t.Kind, t.OrderId));
            }
            for (int i = s.Trucks.Count - 1; i >= 0; i--)
            {
                var t = s.Trucks[i];
                if (!t.Docked) continue;
                if (t.Kind == TruckKind.Material)
                {
                    if (t.Remaining > 0) continue;
                    Leave(s, ctx, i);
                    continue;
                }
                var order = s.Order(t.OrderId);
                if (order == null) { Leave(s, ctx, i); continue; }
                if (order.Delivered >= order.Qty)
                {
                    Complete(s, ctx, order);
                    Leave(s, ctx, i);
                    continue;
                }
                // 기다릴 시간이 지났고 지금 손에 들고 오는 사람이 없으면 실은 만큼 가지고 떠난다
                if (s.TotalDays + 1e-9 < t.LeaveDay || LoaderActive(s, t.Id)) continue;
                // 일찍 온 트럭이 다 못 실었으면 늦은 게 아니다 (픽업일 전): 다음 날 다시 온다
                if (order.State == OrderState.Active && s.TotalDays + 1e-9 >= order.PickupDay)
                {
                    order.State = OrderState.Late;
                    ctx.Events.Emit(new OrderLate(order.Id));
                }
                Leave(s, ctx, i);
                s.Trucks.Add(new Truck { Id = s.NextTruckId++, Kind = TruckKind.Pickup, OrderId = order.Id, ArriveDay = Math.Floor(s.TotalDays + 1e-9) + ev.Late.RetryTruckEveryDays });
            }
        }

        /// <summary>
        /// 픽업 트럭이 지금 와도 되는지: 그 주문에 실을 포장 완료품이 출고 영역에 하나라도 있을 때만. 없으면 오지 않고 다음 날 다시 본다.
        /// 지연 판정은 그대로다: 픽업일 + pickupWaitDays까지 실은 것이 없으면 늦은 주문이 된다.
        /// </summary>
        static bool MayCome(GameState s, StepContext ctx, Truck t)
        {
            var order = s.Order(t.OrderId);
            if (order == null) return true;
            bool any = CountInOutbound(s, ctx, order) > 0;
            if (!any)
            {
                t.Skipped = true;
                t.ArriveDay = Math.Floor(s.TotalDays + 1e-9) + 1;
            }
            if (t.Skipped && order.State == OrderState.Active && s.TotalDays + 1e-9 >= order.PickupDay + ctx.Data.Events.Truck.PickupWaitDays)
            {
                order.State = OrderState.Late;
                ctx.Events.Emit(new OrderLate(order.Id));
            }
            return any;
        }

        /// <summary>
        /// 납품 준비 완료 판정: 아직 픽업일 전인 진행 주문의 완성품이 수량만큼 출고 영역(바닥 더미, 출고 칸에 세운 대차)에 있으면
        /// ReadyDay를 적고, 대기 중인 픽업 트럭을 다음 날 시작으로 당긴다.
        /// </summary>
        static void CheckReady(GameState s, StepContext ctx)
        {
            int today = (int)Math.Floor(s.TotalDays + 1e-9);
            for (int i = 0; i < s.Orders.Count; i++)
            {
                var o = s.Orders[i];
                if (o.State != OrderState.Active || o.ReadyDay >= 0 || today + 1 >= o.PickupDay) continue;
                if (CountInOutbound(s, ctx, o) < o.Qty - o.Delivered) continue;
                o.ReadyDay = today;
                int truckDay = today + 1;
                for (int k = 0; k < s.Trucks.Count; k++)
                {
                    var t = s.Trucks[k];
                    if (t.Kind == TruckKind.Pickup && t.OrderId == o.Id && !t.Docked && t.ArriveDay > truckDay) t.ArriveDay = truckDay;
                }
                ctx.Events.Emit(new OrderReady(o.Id, truckDay));
            }
        }

        /// <summary>출고 영역에 있는 그 주문의 완성품 수 (바닥 더미 + 출고 칸에 세운 대차).</summary>
        static int CountInOutbound(GameState s, StepContext ctx, Order o)
        {
            int last = ctx.Data.Product(o.ProductId).Route.Length;
            int n = 0;
            foreach (var f in s.FloorStacks) n += CountDone(s, f.Items, o.Id, last);
            foreach (var c in s.Carts)
            {
                if (c.SpotId == null || c.HaulerId >= 0 || c.IsEmpty) continue;
                if (ctx.Spots.Get(c.SpotId).Kind != SpotKind.Outbound) continue;
                n += CountDone(s, c.Items, o.Id, last);
            }
            return n;
        }

        static int CountDone(GameState s, List<int> ids, int orderId, int last)
        {
            int n = 0;
            for (int i = 0; i < ids.Count; i++)
            {
                var it = s.Item(ids[i]);
                if (it != null && it.OrderId == orderId && it.StepIndex >= last) n++;
            }
            return n;
        }

        /// <summary>그 종류의 도크에 서 있는 트럭. 없으면 null.</summary>
        public static Truck DockedTruck(GameState s, TruckKind kind)
        {
            for (int i = 0; i < s.Trucks.Count; i++) if (s.Trucks[i].Docked && s.Trucks[i].Kind == kind) return s.Trucks[i];
            return null;
        }

        /// <summary>그 트럭을 위한 도크 일을 잡은 직원이 있는지.</summary>
        public static bool LoaderActive(GameState s, int truckId)
        {
            for (int i = 0; i < s.Workers.Count; i++)
            {
                var t = s.Workers[i].Task;
                if (t != null && t.TruckId == truckId) return true;
            }
            return false;
        }

        static void Leave(GameState s, StepContext ctx, int index)
        {
            var t = s.Trucks[index];
            s.Trucks.RemoveAt(index);
            ctx.Events.Emit(new TruckLeft(t.Id, t.Kind, t.OrderId));
        }

        /// <summary>
        /// 주문을 끝내고 대금을 받는다: unitFee × qty × (1 - min(maxPenalty, penaltyPerDay × 늦은 일수)).
        /// 늦은 일수: 첫 픽업 트럭이 기다리는 동안 다 실으면 0, 늦어진 주문(Late)이면 마지막 상차한 날 - 픽업일 (최소 1). 실려 나간 아이템은 상태에서 지운다.
        /// </summary>
        public static void Complete(GameState s, StepContext ctx, Order order)
        {
            var late = ctx.Data.Events.Late;
            int lateDays = order.State == OrderState.Late ? Math.Max(1, (int)Math.Floor(s.TotalDays + 1e-9) - order.PickupDay) : 0;
            double penalty = Math.Min(late.MaxPenalty, late.PenaltyPerDay * lateDays);
            long paid = (long)Math.Round(order.UnitFee * (double)order.Qty * (1 - penalty));
            order.State = OrderState.Done;
            order.Paid = paid;
            order.LateDays = lateDays;
            s.Cash += paid;
            s.MonthRevenue += paid;
            s.Items.RemoveAll(it => it.OrderId == order.Id && it.State == ItemState.Loaded);
            ctx.Events.Emit(new OrderCompleted(order.Id, paid, lateDays));
        }
    }

    /// <summary>월말 정산 (SPEC 7.6, M1.7): 월급 + 임대료를 빼고 MonthReport를 이벤트로 보낸다.</summary>
    public sealed class MoneySystem : ISimSystem
    {
        /// <inheritdoc />
        public void Step(GameState s, StepContext ctx)
        {
            if (!ctx.Boundary.MonthStarted || s.TotalDays < 1) return;
            var d = ctx.Data;
            var cfg = d.Config;
            int today = (int)Math.Floor(s.TotalDays + 1e-9);
            var prev = Calendar.FromDayIndex(cfg, today - 1); // 정산하는 달 = 어제가 속한 달
            // 월급 일할 계산: 이번 달에 일한 날 / 한 달 일수 (월중 고용), 해고한 직원 몫은 해고할 때 이미 냈다
            long salaries = s.MonthSalaryPaid;
            foreach (var w in s.Workers) if (!w.Fired) salaries += ProratedSalary(w, d, s.TotalDays);
            long rent = cfg.RentPerMonth != null && cfg.RentPerMonth.TryGetValue(s.FactoryId, out int r) ? r : 0;
            long cost = salaries + rent + s.MonthRepairs + s.MonthSeverance;
            s.Cash -= salaries - s.MonthSalaryPaid + rent; // 수리비·퇴직금·해고 직원 월급은 낼 때 이미 뺐다 (M1.8·M1.9)
            var rep = new MonthReport
            {
                Year = prev.Year, Month = prev.Month, Revenue = s.MonthRevenue, Salaries = salaries, Rent = rent,
                Repairs = s.MonthRepairs, Severance = s.MonthSeverance, Profit = s.MonthRevenue - cost, CashEnd = s.Cash,
            };
            rep.ClerkKey = ClerkKey(d.Balance.Money, rep, ctx.Rng);
            s.Reports.Add(rep);
            s.MonthRevenue = 0;
            s.MonthRepairs = 0;
            s.MonthSeverance = 0;
            s.MonthSalaryPaid = 0;
            ctx.Events.Emit(new MonthSettled(rep));
            s.NegativeMonths = s.Cash < 0 ? s.NegativeMonths + 1 : 0;
            if (s.NegativeMonths >= cfg.BankruptcyMonths) ctx.Events.Emit(new GameOverWarning(s.NegativeMonths));
        }

        /// <summary>
        /// 이번 달 월급 (일할 계산): 월급 × (이번 달 일한 날 / 한 달 일수). now는 정산 시점(다음 달 첫날) 또는 해고 시점 (누적 일수).
        /// 일한 날 = 오늘 − max(이번 달 첫날, 고용한 날).
        /// </summary>
        public static long ProratedSalary(Worker w, DataSet d, double now)
        {
            var cfg = d.Config;
            int perMonth = cfg.DaysPerWeek * cfg.WeeksPerMonth;
            int today = (int)Math.Floor(now + 1e-9);
            // 정산 시점(월 첫날)이면 지난달, 아니면 이번 달
            int monthStart = today % perMonth == 0 ? today - perMonth : today - today % perMonth;
            int from = Math.Max(monthStart, (int)Math.Floor(w.HiredDay + 1e-9));
            int days = Math.Max(0, Math.Min(perMonth, today - from));
            return (long)Math.Round((double)WorkerOps.Salary(w, d.Workers) * days / perMonth);
        }

        /// <summary>경리 실장 코멘트 키: 이익률 구간(loss·thin·ok·great) + 문구 번호 1~clerkVariants.</summary>
        public static string ClerkKey(MoneyDef m, MonthReport rep, Rng rng)
        {
            string band;
            if (rep.Profit < 0) band = "loss";
            else
            {
                double margin = rep.Revenue > 0 ? (double)rep.Profit / rep.Revenue : 0;
                band = margin < m.ClerkMarginBands[0] ? "loss" : margin < m.ClerkMarginBands[1] ? "thin" : margin < m.ClerkMarginBands[2] ? "ok" : "great";
            }
            return $"clerk.month.{band}.{rng.Range(1, m.ClerkVariants)}";
        }
    }
}
