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
            if (!o.Enabled) return; // M2R: 하청 제안은 꺼 둠 (대기업 하청으로 M4 이후)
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
    /// 자재 트럭은 수락 다음 날 시작에, 픽업 트럭은 픽업일 시작에, 주문 수량이 모두 출고 영역에 있을 때만 온다 (아니면 다음 날 다시 보고, 지연 패널티는 계속 붙는다). 같은 도크에는 한 대씩 선다 (나머지는 순서를 기다림).
    /// 일찍 가져가기 (M1.7R): 주문 수량이 모두 출고 영역에 모이면 픽업일 전이라도 다음 날 시작에 픽업 트럭이 온다.
    /// </summary>
    public sealed class TruckSystem : ISimSystem
    {
        /// <inheritdoc />
        public void Step(GameState s, StepContext ctx)
        {
            var ev = ctx.Data.Events;
            OrderPriority.Refresh(s);
            CheckReady(s, ctx);
            Dock(s, ctx, TruckKind.Material);
            Dock(s, ctx, TruckKind.Pickup);
            for (int i = s.Trucks.Count - 1; i >= 0; i--)
            {
                var t = s.Trucks[i];
                if (!t.Docked) continue;
                if (t.Kind == TruckKind.Material)
                {
                    if (t.Remaining <= 0) Leave(s, ctx, i);
                    continue;
                }
                var order = s.Order(t.OrderId);
                if (order == null) { Leave(s, ctx, i); continue; }
                if (order.Delivered < order.Qty) continue; // 다 실을 때까지 서 있는다 (일부만 싣고 떠나지 않는다)
                Complete(s, ctx, order);
                Leave(s, ctx, i);
            }
            // 픽업일 + pickupWaitDays까지 다 싣지 못하면 늦은 주문 (트럭이 왔든 안 왔든)
            for (int i = 0; i < s.Orders.Count; i++)
            {
                var o = s.Orders[i];
                if (o.Kind == OrderKind.Restock || o.State != OrderState.Active || s.TotalDays + 1e-9 < o.PickupDay + ev.Truck.PickupWaitDays) continue;
                o.State = OrderState.Late;
                ctx.Events.Emit(new OrderLate(o.Id));
                RetailSystem.OnLate(s, ctx, o);
            }
        }

        /// <summary>그 종류의 도크가 비었으면 도착한 트럭 중 주문 순위가 가장 높은 것을 세운다. 픽업 트럭은 주문 수량이 출고에 다 모였을 때만 온다.</summary>
        static void Dock(GameState s, StepContext ctx, TruckKind kind)
        {
            if (DockedTruck(s, kind) != null) return;
            Truck best = null;
            int bestRank = 0;
            for (int i = 0; i < s.Trucks.Count; i++)
            {
                var t = s.Trucks[i];
                if (t.Kind != kind || t.ArriveDay > s.TotalDays + 1e-9) continue;
                if (kind == TruckKind.Pickup && !MayCome(s, ctx, t)) continue;
                int rank = OrderPriority.Rank(s, t.OrderId);
                if (best != null && rank >= bestRank) continue;
                best = t;
                bestRank = rank;
            }
            if (best == null) return;
            var ev = new TruckArrived(best.Id, best.Kind, best.OrderId);
            if (kind == TruckKind.Material) CollectLoads(s, ev.Loads); // 합치기 전에 센다 (먼저 알린 트럭을 두 번 세지 않게)
            if (kind == TruckKind.Material) Stock.MergeMaterialTrucks(s, best); // M2R2: 같은 모델 자재는 한 번에 내린다
            best.Docked = true;
            if (kind == TruckKind.Pickup || ev.Loads.Count > 0) ctx.Events.Emit(ev);
        }

        /// <summary>
        /// 도착했지만 아직 알리지 않은 자재 트럭을 모델별 총량으로 모으고 알린 것으로 표시한다 (M3 0부):
        /// 같은 날 온 다른 모델 자재 트럭은 도크가 비기를 기다리지만 알림은 한 번에 나간다.
        /// </summary>
        static void CollectLoads(GameState s, List<ModelQty> loads)
        {
            for (int i = 0; i < s.Trucks.Count; i++)
            {
                var t = s.Trucks[i];
                if (t.Kind != TruckKind.Material || t.Announced || t.ArriveDay > s.TotalDays + 1e-9) continue;
                t.Announced = true;
                string model = s.Order(t.OrderId)?.ProductId;
                if (model == null) continue;
                int at = loads.FindIndex(x => x.ModelId == model);
                if (at < 0) loads.Add(new ModelQty(model, t.Remaining));
                else loads[at] = new ModelQty(model, loads[at].Qty + t.Remaining);
            }
        }

        /// <summary>픽업 트럭이 지금 와도 되는지: 주문 수량이 모두 출고 영역에 있을 때만. 아니면 오지 않고 retryTruckEveryDays 뒤에 다시 본다.</summary>
        static bool MayCome(GameState s, StepContext ctx, Truck t)
        {
            var order = s.Order(t.OrderId);
            if (order == null || CountInOutbound(s, ctx, order) >= order.Qty - order.Delivered) return true;
            t.ArriveDay = Math.Floor(s.TotalDays + 1e-9) + ctx.Data.Events.Late.RetryTruckEveryDays;
            return false;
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
                if (o.Kind == OrderKind.Restock || o.State != OrderState.Active || o.ReadyDay >= 0 || today + 1 >= o.PickupDay) continue;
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
            double penalty = order.Kind == OrderKind.Retail ? 0 : Math.Min(late.MaxPenalty, late.PenaltyPerDay * lateDays);
            long paid = (long)Math.Round(order.UnitFee * (double)order.Qty * (1 - penalty));
            order.State = OrderState.Done;
            order.Paid = paid;
            order.LateDays = lateDays;
            s.Cash += paid;
            s.MonthRevenue += paid;
            RetailSystem.OnCompleted(s, ctx, order);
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
            long cost = salaries + rent + s.MonthRepairs + s.MonthSeverance + s.MonthMaterials;
            s.Cash -= salaries - s.MonthSalaryPaid + rent; // 수리비·퇴직금·해고 직원 월급은 낼 때 이미 뺐다 (M1.8·M1.9)
            var rep = new MonthReport
            {
                Year = prev.Year, Month = prev.Month, Revenue = s.MonthRevenue, Salaries = salaries, Rent = rent,
                Repairs = s.MonthRepairs, Severance = s.MonthSeverance, Materials = s.MonthMaterials, OwnRevenue = s.MonthOwnRevenue, Profit = s.MonthRevenue - cost, CashEnd = s.Cash,
            };
            rep.ClerkKey = ClerkKey(d.Balance.Money, rep, ctx.Rng);
            s.Reports.Add(rep);
            s.MonthRevenue = 0;
            s.MonthRepairs = 0;
            s.MonthSeverance = 0;
            s.MonthMaterials = 0;
            s.MonthOwnRevenue = 0;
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
