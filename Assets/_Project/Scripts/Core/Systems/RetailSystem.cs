using System;
using System.Collections.Generic;
using SofaSoGood.Core.Data;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Sim;

namespace SofaSoGood.Core.Systems
{
    /// <summary>
    /// 자사 모델 도매 (M2R, 명세 M2.md): 가구점 주문(주 단위), 해금, 자재 자동 구매, 완성품 배정, 기본 보유량, 신선도.
    /// Offer 다음, Truck 앞에서 돈다.
    /// </summary>
    public sealed class RetailSystem : ISimSystem
    {
        readonly List<Order> _short = new List<Order>();
        readonly List<int> _need = new List<int>();

        /// <inheritdoc />
        public void Step(GameState s, StepContext ctx)
        {
            bool first = s.Tick == 0;
            bool day = ctx.Boundary.DayStarted || first;
            if (ctx.Boundary.MonthStarted && s.TotalDays >= 1) Age(s, ctx.Data.Business.Freshness);
            Land(s, ctx);
            if (day)
            {
                Unlock(s, ctx);
                CancelOverdue(s, ctx);
            }
            if (ctx.Boundary.WeekStarted || first)
                foreach (var r in s.Retailers) TryOrder(s, ctx, r);
            OrderPriority.Refresh(s);
            AssignFree(s);
            foreach (var m in s.Models) Retag(s, m);
            if (day)
            {
                AdviseHire(s, ctx);
                FinishRetiring(s, ctx);
                foreach (var m in s.Models) Buy(s, ctx, m);
            }
        }

        // ───────────── 새 게임·해금 ─────────────

        /// <summary>새 게임: 처음부터 열린 모델을 출시하고 처음부터 열린 가구점과 거래를 튼다.</summary>
        public static void InitNewGame(GameState s, DataSet d, Rng rng)
        {
            foreach (var m in s.Models)
            {
                var def = d.Business.Model(m.ModelId);
                if (def == null || def.UnlockOrders > 0) continue;
                m.Unlocked = true;
                m.BaseStock = d.Business.Stock.BaseStockDefault;
                Launch(s, d, m);
            }
            foreach (var r in s.Retailers)
            {
                var def = d.Retail.Retailer(r.RetailerId);
                if (def == null || Opens(def)) continue;
                r.Open = true;
                r.Relation = d.Retail.Rules.RelationStart;
                r.NextOrderWeek = rng.Range(0, Math.Max(0, Math.Min(1, def.IntervalWeeks.Min - 1))); // 첫 주문이 한꺼번에 몰리지 않게
            }
        }

        /// <summary>끝낸 주문 수가 기준에 닿은 모델·가구점을 연다. 새 모델은 빈 슬롯에 바로 출시한다.</summary>
        static void Unlock(GameState s, StepContext ctx)
        {
            var d = ctx.Data;
            foreach (var m in s.Models)
            {
                var def = d.Business.Model(m.ModelId);
                if (m.Unlocked || def == null || def.UnlockOrders <= 0 || s.OrdersDone < def.UnlockOrders) continue;
                m.Unlocked = true;
                m.BaseStock = d.Business.Stock.BaseStockDefault;
                Launch(s, d, m);
                ctx.Events.Emit(new ModelUnlocked(m.ModelId));
            }
            int month = Month(s, d);
            foreach (var r in s.Retailers)
            {
                var def = d.Retail.Retailer(r.RetailerId);
                if (r.Open || def == null || !Opens(def) || s.OrdersDone < def.UnlockOrders || month < def.UnlockMonth) continue;
                r.Open = true;
                r.Relation = d.Retail.Rules.RelationStart;
                r.NextOrderWeek = Stock.Week(s, d) + 1;
                ctx.Events.Emit(new RetailerOpened(r.RetailerId));
            }
        }

        /// <summary>해금 조건이 있는 가구점인지 (주문 수나 달). 없으면 처음부터 열린다.</summary>
        static bool Opens(RetailerDef def) => def.UnlockOrders > 0 || def.UnlockMonth > 1;

        /// <summary>지금이 몇째 달인지 (1 = 1년차 1월, 해를 넘어도 이어서 센다).</summary>
        public static int Month(GameState s, DataSet d) => (int)Math.Floor(s.TotalDays / Calendar.DaysPerMonth(d.Config) + 1e-9) + 1;

        /// <summary>그 가구점의 진행 중인 주문 수.</summary>
        public static int OpenOrders(GameState s, string retailerId)
        {
            int n = 0;
            foreach (var o in s.Orders) if (o.Kind == OrderKind.Retail && o.State != OrderState.Done && o.ClientId == retailerId) n++;
            return n;
        }

        /// <summary>
        /// 경리 실장의 고용 권유 (M4, 한 번): 진행 중 가구점 주문의 남은 수량 합이 직원 수 × backlogPerWorker 이상이거나 늦은 주문이 있으면.
        /// </summary>
        static void AdviseHire(GameState s, StepContext ctx)
        {
            if (s.HireAdvised) return;
            int left = 0;
            bool late = false;
            foreach (var o in s.Orders)
            {
                if (o.Kind != OrderKind.Retail || o.State == OrderState.Done) continue;
                left += Stock.Remaining(o);
                late |= o.State == OrderState.Late;
            }
            int workers = 0;
            foreach (var w in s.Workers) if (!w.Fired) workers++;
            if (!late && left < Math.Max(1, workers) * ctx.Data.Retail.Rules.HireHint.BacklogPerWorker) return;
            s.HireAdvised = true;
            ctx.Events.Emit(new HireAdvised());
        }

        /// <summary>가구점 주문이 늦어졌다 (TruckSystem): 경리 실장 코멘트를 남긴다.</summary>
        public static void OnLate(GameState s, StepContext ctx, Order o)
        {
            if (o.Kind != OrderKind.Retail) return;
            var r = Stock.Retailer(s, o.ClientId);
            if (r != null) r.CommentKey = "clerk.retailer.late";
            ctx.Events.Emit(new RetailerMissedDue(o.ClientId));
        }

        /// <summary>출시한다 (단종 예정이면 취소). 슬롯이 없거나 아직 열리지 않았으면 false.</summary>
        public static bool Launch(GameState s, DataSet d, ModelState m)
        {
            if (m.Slot >= 0) { m.Retiring = false; return true; }
            int slot = Stock.FreeSlot(s, d);
            if (!m.Unlocked || slot < 0) return false;
            m.Slot = slot;
            m.Retiring = false;
            m.LaunchedDay = s.TotalDays;
            return true;
        }

        static void Age(GameState s, FreshnessDef f)
        {
            foreach (var m in s.Models)
            {
                if (m.Slot >= 0) m.Freshness = Math.Max(f.Min, m.Freshness - f.MonthlyDecay);
                else m.Freshness = Math.Min(1, m.Freshness + f.MonthlyRest);
            }
        }

        /// <summary>단종 예정 모델의 물건과 주문이 모두 없어지면 슬롯을 비운다.</summary>
        static void FinishRetiring(GameState s, StepContext ctx)
        {
            foreach (var m in s.Models)
            {
                if (!m.Retiring || m.Slot < 0 || Stock.InHouse(s, m.ModelId) > 0) continue;
                bool open = false;
                foreach (var o in s.Orders) if (o.Kind != OrderKind.Subcontract && o.State != OrderState.Done && o.ProductId == m.ModelId) open = true;
                if (open) continue;
                m.Slot = -1;
                m.Retiring = false;
                ctx.Events.Emit(new ModelRetired(m.ModelId));
            }
        }

        // ───────────── 완성품 배정 ─────────────

        /// <summary>완성품 구역(바닥 더미, 구역에 세운 대차)에 새로 놓인 완성품을 배정한다.</summary>
        static void Land(GameState s, StepContext ctx)
        {
            for (int f = 0; f < s.FloorStacks.Count; f++)
            {
                var stack = s.FloorStacks[f];
                var sp = ctx.Spots.Get(stack.SpotId);
                if (sp == null || sp.Kind != SpotKind.Outbound) continue;
                for (int k = 0; k < stack.Items.Count; k++) LandItem(s, ctx, s.Item(stack.Items[k]));
            }
            for (int i = 0; i < s.Carts.Count; i++)
            {
                var c = s.Carts[i];
                if (c.SpotId == null || c.HaulerId >= 0 || c.IsEmpty) continue;
                var sp = ctx.Spots.Get(c.SpotId);
                if (sp == null || sp.Kind != SpotKind.Outbound) continue;
                for (int k = 0; k < c.Items.Count; k++) LandItem(s, ctx, s.Item(c.Items[k]));
            }
        }

        /// <summary>
        /// 완성품 하나를 배정한다: 그 모델의 완성품이 모자란 주문 중 순위가 가장 높은 주문(같은 묶음이면 납기가 빠른 쪽), 없으면 재고.
        /// 기본 보유량 채우기 몫이었으면 그 진행을 센다. 하청 주문 물건은 그대로 둔다.
        /// </summary>
        static void LandItem(GameState s, StepContext ctx, Item it)
        {
            if (it == null || it.Landed || it.State == ItemState.Loaded || !ProductionOps.IsFinished(ctx.Data, it)) return;
            it.Landed = true;
            var o = s.Order(it.OrderId);
            if (o != null && o.Kind == OrderKind.Subcontract) return;
            if (o != null && o.Kind == OrderKind.Restock && ++o.Delivered >= o.Qty) s.Orders.Remove(o);
            it.OrderId = 0;
            var best = BestShort(s, it.ProductId);
            if (best != null) it.OrderId = best.Id;
        }

        /// <summary>그 모델의 완성품이 모자란 가구점 주문 중 순위가 가장 높은 것 (같은 묶음이면 납기가 빠른 것). 없으면 null.</summary>
        public static Order BestShort(GameState s, string productId)
        {
            for (int g = 0; g < s.OrderQueue.Count; g++)
            {
                Order best = null;
                var group = s.OrderQueue[g];
                for (int k = 0; k < group.Count; k++)
                {
                    var o = s.Order(group[k]);
                    if (!OpenRetail(o, productId) || Stock.Short(s, o) <= 0) continue;
                    if (best == null || o.PickupDay < best.PickupDay || (o.PickupDay == best.PickupDay && o.Id < best.Id)) best = o;
                }
                if (best != null) return best;
            }
            return null;
        }

        static bool OpenRetail(Order o, string productId) => o != null && o.Kind == OrderKind.Retail && o.State != OrderState.Done && (productId == null || o.ProductId == productId);

        /// <summary>재고를 완성품이 모자란 주문에 순위대로 배정한다 (주문이 오면 재고부터).</summary>
        void AssignFree(GameState s)
        {
            bool any = false;
            for (int i = 0; i < s.Items.Count && !any; i++) any = s.Items[i].Landed && s.Items[i].OrderId == 0 && s.Items[i].State != ItemState.Loaded;
            if (!any) return;
            _short.Clear();
            _need.Clear();
            for (int g = 0; g < s.OrderQueue.Count; g++)
            {
                var group = s.OrderQueue[g];
                int from = _short.Count;
                for (int k = 0; k < group.Count; k++)
                {
                    var o = s.Order(group[k]);
                    if (!OpenRetail(o, null)) continue;
                    int n = Stock.Short(s, o);
                    if (n <= 0) continue;
                    // 같은 묶음 안에서는 납기 순
                    int at = _short.Count;
                    while (at > from && (_short[at - 1].PickupDay > o.PickupDay || (_short[at - 1].PickupDay == o.PickupDay && _short[at - 1].Id > o.Id))) at--;
                    _short.Insert(at, o);
                    _need.Insert(at, n);
                }
            }
            for (int i = 0; i < s.Items.Count; i++)
            {
                var it = s.Items[i];
                if (!it.Landed || it.OrderId != 0 || it.State == ItemState.Loaded) continue;
                for (int k = 0; k < _short.Count; k++)
                {
                    if (_need[k] <= 0 || _short[k].ProductId != it.ProductId) continue;
                    it.OrderId = _short[k].Id;
                    _need[k]--;
                    break;
                }
            }
        }

        // ───────────── 자재 ─────────────

        /// <summary>
        /// 기본 보유량 채우기로 만드는 중인 물건(과 오는 자재)을 그 모델의 몫이 모자란 가구점 주문으로 옮긴다:
        /// 그래야 주문의 순위로 만든다. 같은 이송 묶음이 섞이지 않게 통째로 옮긴다.
        /// </summary>
        static void Retag(GameState s, ModelState m)
        {
            var r = Stock.Restock(s, m.ModelId);
            if (r == null || r.Qty <= r.Delivered) return;
            Order to = null;
            for (int g = 0; g < s.OrderQueue.Count && to == null; g++)
                foreach (int id in s.OrderQueue[g])
                {
                    var o = s.Order(id);
                    if (OpenRetail(o, m.ModelId) && Stock.Covered(s, o) < Stock.Remaining(o)) { to = o; break; }
                }
            if (to == null) return;
            int moved = 0;
            foreach (var it in s.Items)
                if (it.OrderId == r.Id && !it.Landed && it.State != ItemState.Loaded) { it.OrderId = to.Id; it.PickupDay = to.PickupDay; moved++; }
            foreach (var t in s.Trucks)
                if (t.Kind == TruckKind.Material) moved += Stock.RetargetTruck(t, r.Id, to.Id);
            r.Qty -= moved;
            if (r.Qty <= r.Delivered) s.Orders.Remove(r);
        }

        /// <summary>
        /// 자재를 자동으로 산다: (열린 주문의 남은 수량 + 기본 보유량) - (공장 안 + 오는 자재)만큼, 현금 하한을 남기고.
        /// 산 자재는 몫이 모자란 주문부터 순위대로 붙이고, 남으면 기본 보유량 채우기 몫이다.
        /// </summary>
        static void Buy(GameState s, StepContext ctx, ModelState m)
        {
            if (!m.Unlocked) return;
            int deficit = Stock.Deficit(s, m);
            if (deficit <= 0) return;
            var d = ctx.Data;
            var rule = d.Business.Stock;
            int cost = d.Business.Model(m.ModelId).MaterialCost;
            int qty = (int)Math.Min(deficit, Math.Max(0, (s.Cash - rule.CashReserve) / cost));
            if (qty <= 0) { ctx.Events.Emit(new MaterialsNoCash(m.ModelId)); return; }
            long paid = (long)qty * cost;
            s.Cash -= paid;
            s.MonthMaterials += paid;
            int left = qty;
            for (int g = 0; g < s.OrderQueue.Count && left > 0; g++)
                foreach (int id in s.OrderQueue[g])
                {
                    var o = s.Order(id);
                    if (!OpenRetail(o, m.ModelId)) continue;
                    int n = Math.Min(left, Stock.Remaining(o) - Stock.Covered(s, o));
                    if (n <= 0) continue;
                    AddMaterial(s, rule, o, n);
                    left -= n;
                    if (left <= 0) break;
                }
            if (left > 0) AddMaterial(s, rule, RestockOrder(s, m.ModelId, left), left);
            ctx.Events.Emit(new MaterialsBought(m.ModelId, qty, paid));
        }

        /// <summary>그 모델의 기본 보유량 채우기에 n개를 더한다 (없으면 만든다).</summary>
        static Order RestockOrder(GameState s, string modelId, int n)
        {
            var r = Stock.Restock(s, modelId);
            if (r == null)
            {
                r = new Order { Id = s.NextOrderId++, Kind = OrderKind.Restock, ProductId = modelId, AcceptedDay = s.TotalDays, PickupDay = Stock.NoDue, State = OrderState.Active };
                s.Orders.Add(r);
            }
            r.Qty += n;
            return r;
        }

        static void AddMaterial(GameState s, StockRuleDef rule, Order o, int n)
            => s.Trucks.Add(new Truck { Id = s.NextTruckId++, Kind = TruckKind.Material, OrderId = o.Id, ArriveDay = Stock.Today(s) + rule.MaterialDelayDays, Remaining = n });

        // ───────────── 가구점 주문 ─────────────

        /// <summary>주가 시작될 때 차례가 된 가구점이 주문을 낸다.</summary>
        static void TryOrder(GameState s, StepContext ctx, RetailerState r)
        {
            if (!r.Open) return;
            if (r.PausedUntil >= 0)
            {
                if (s.TotalDays + 1e-9 < r.PausedUntil) return;
                r.PausedUntil = -1;
                r.Relation = ctx.Data.Retail.Rules.PauseReturn;
            }
            int week = Stock.Week(s, ctx.Data);
            if (week < r.NextOrderWeek) return;
            // 동시 주문 상한 (M4): 차면 다음 주로 미룬다
            if (OpenOrders(s, r.RetailerId) >= ctx.Data.Retail.Rules.MaxOpen) { r.NextOrderWeek = week + 1; return; }
            CreateOrder(s, ctx, r);
        }

        /// <summary>가구점 주문 하나를 만든다 (납기는 몇 주 뒤 그 주 시작). 판매 중인 모델이 없으면 null.</summary>
        public static Order CreateOrder(GameState s, StepContext ctx, RetailerState r)
        {
            var d = ctx.Data;
            var def = d.Retail.Retailer(r.RetailerId);
            if (def == null) return null;
            var keys = new List<string>(def.Models.Keys);
            keys.Sort(StringComparer.Ordinal);
            int total = 0;
            for (int i = keys.Count - 1; i >= 0; i--)
            {
                var ms = Stock.Model(s, keys[i]);
                if (ms == null || ms.Slot < 0 || def.Models[keys[i]] <= 0 || (ms.Retiring && Stock.Free(s, keys[i]) == 0)) keys.RemoveAt(i);
                else total += def.Models[keys[i]];
            }
            var rules = d.Retail.Rules;
            var stage = rules.Stages[rules.StageOf(r.Relation)];
            double mult = stage.Interval;
            int week = Stock.Week(s, d);
            r.NextOrderWeek = week + Math.Max(1, (int)Math.Round(ctx.Rng.Range(def.IntervalWeeks.Min, def.IntervalWeeks.Max) * mult));
            if (total == 0) return null;
            int roll = ctx.Rng.Range(1, total);
            string id = keys[0];
            foreach (var k in keys)
            {
                id = k;
                roll -= def.Models[k];
                if (roll <= 0) break;
            }
            var m = Stock.Model(s, id);
            int qty = ctx.Rng.Range(def.Qty.Min, def.Qty.Max) + stage.QtyBonus;
            if (m.Retiring) qty = Math.Min(qty, Stock.Free(s, id));
            int perWeek = d.Config.DaysPerWeek;
            var o = new Order
            {
                Id = s.NextOrderId++, Kind = OrderKind.Retail, ClientId = r.RetailerId, ProductId = id, Qty = qty, UnitFee = Stock.Price(d, m, def.PriceMultiplier),
                AcceptedDay = s.TotalDays, PickupDay = week * perWeek + ctx.Rng.Range(def.LeadWeeks.Min, def.LeadWeeks.Max) * perWeek, State = OrderState.Active,
            };
            s.Orders.Add(o);
            s.Trucks.Add(new Truck { Id = s.NextTruckId++, Kind = TruckKind.Pickup, OrderId = o.Id, ArriveDay = o.PickupDay });
            r.LastOrderDay = Stock.Today(s);
            r.LastOrderModel = id;
            r.LastOrderQty = qty;
            ctx.Events.Emit(new RetailOrderCreated(o.Id));
            return o;
        }

        /// <summary>
        /// 너무 늦은 주문을 취소한다: 구역의 완성품은 재고로, 만드는 중인 물건과 오는 자재는 기본 보유량 채우기 몫으로 돌리고 관계도를 깎는다.
        /// 싣기 시작했으면 취소하지 않는다.
        /// </summary>
        static void CancelOverdue(GameState s, StepContext ctx)
        {
            var rules = ctx.Data.Retail.Rules;
            for (int i = s.Orders.Count - 1; i >= 0; i--)
            {
                var o = s.Orders[i];
                if (o.Kind != OrderKind.Retail || o.State == OrderState.Done || s.TotalDays + 1e-9 < o.PickupDay + rules.CancelAfterDays) continue;
                bool docked = false;
                foreach (var t in s.Trucks) if (t.OrderId == o.Id && t.Docked) docked = true;
                if (docked) continue;
                s.Orders.RemoveAt(i);
                int making = 0;
                foreach (var it in s.Items)
                {
                    if (it.OrderId != o.Id) continue;
                    if (it.Landed) it.OrderId = 0;
                    else making++;
                }
                foreach (var t in s.Trucks) if (t.Kind == TruckKind.Material) making += Stock.TruckQtyFor(t, o.Id);
                s.Trucks.RemoveAll(t => t.Kind == TruckKind.Pickup && t.OrderId == o.Id);
                if (making > 0)
                {
                    var r = RestockOrder(s, o.ProductId, making);
                    foreach (var it in s.Items) if (it.OrderId == o.Id) { it.OrderId = r.Id; it.PickupDay = r.PickupDay; }
                    foreach (var t in s.Trucks) if (t.Kind == TruckKind.Material) Stock.RetargetTruck(t, o.Id, r.Id);
                }
                ctx.Events.Emit(new RetailOrderCancelled(o.ClientId, o.ProductId, o.Qty));
                ChangeRelation(s, ctx, o.ClientId, rules.Cancel);
            }
        }

        static void ChangeRelation(GameState s, StepContext ctx, string retailerId, double delta)
        {
            var r = Stock.Retailer(s, retailerId);
            if (r == null) return;
            var rules = ctx.Data.Retail.Rules;
            int before = rules.StageOf(r.Relation);
            r.Relation = Math.Max(0, Math.Min(100, r.Relation + delta));
            int after = rules.StageOf(r.Relation);
            if (after > before)
            {
                r.CommentKey = "clerk.retailer.stage_up." + after;
                ctx.Events.Emit(new RetailerStageUp(retailerId, after));
            }
            if (r.Relation >= rules.PauseBelow || r.PausedUntil >= 0) return;
            r.PausedUntil = s.TotalDays + rules.PauseDays;
            ctx.Events.Emit(new RetailerPaused(retailerId));
        }

        /// <summary>주문을 다 실어 보냈다 (TruckSystem.Complete): 끝낸 주문 수·판매와 관계도를 고친다.</summary>
        public static void OnCompleted(GameState s, StepContext ctx, Order o)
        {
            if (o.Kind != OrderKind.Retail) return;
            s.OrdersDone++;
            s.OwnSold += o.Qty;
            s.MonthOwnRevenue += o.Paid;
            var m = Stock.Model(s, o.ProductId);
            if (m != null) m.Sold += o.Qty;
            var r = Stock.Retailer(s, o.ClientId);
            if (r != null)
            {
                r.Sold += o.Qty;
                r.Revenue += o.Paid;
                r.Done++;
                if (o.LateDays <= 0) r.OnTime++;
                r.LastDoneDay = Stock.Today(s);
            }
            var rules = ctx.Data.Retail.Rules;
            ChangeRelation(s, ctx, o.ClientId, o.LateDays > 0 ? rules.Late : rules.OnTime);
        }
    }
}
