using System;
using System.Collections.Generic;
using SofaSoGood.Core.Data;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Sim;

namespace SofaSoGood.Core.Systems
{
    /// <summary>
    /// 자사 모델과 재고 (M2): 해금, 매장 주문, 재고 배정, 보충 작업, 신선도, 단종. Offer 다음, Truck 앞에서 돈다.
    /// </summary>
    public sealed class RetailSystem : ISimSystem
    {
        /// <inheritdoc />
        public void Step(GameState s, StepContext ctx)
        {
            if (!s.OwnModelsOpen)
            {
                if (ctx.Boundary.DayStarted) TryOpen(s, ctx);
                if (!s.OwnModelsOpen) return;
            }
            if (ctx.Boundary.MonthStarted && s.TotalDays >= 1) Age(s, ctx.Data.Business.Freshness);
            LandStock(s, ctx);
            if (ctx.Boundary.DayStarted)
            {
                Unlock(s, ctx);
                CancelOverdue(s, ctx);
                foreach (var r in s.Retailers) TryOrder(s, ctx, r);
            }
            Assign(s);
            if (ctx.Boundary.DayStarted)
            {
                FinishRetiring(s, ctx);
                foreach (var m in s.Models) Restock(s, ctx, m);
            }
            Prioritize(s, ctx);
        }

        // ───────────── 해금 ─────────────

        /// <summary>하청 누적 납품이나 현금이 기준에 닿으면 자사 모델 사업을 연다.</summary>
        static void TryOpen(GameState s, StepContext ctx)
        {
            var u = ctx.Data.Business.Unlock;
            if (s.DeliveredSubcontract >= u.DeliveredSubcontract || s.Cash >= u.Cash) Open(s, ctx);
        }

        /// <summary>자사 모델 사업을 연다: 첫 모델을 출시하고 첫 매장과 거래를 튼다.</summary>
        public static void Open(GameState s, StepContext ctx)
        {
            if (s.OwnModelsOpen) return;
            s.OwnModelsOpen = true;
            ctx.Events.Emit(new OwnModelsOpened());
            Unlock(s, ctx);
            foreach (var m in s.Models)
                if (m.Unlocked) { Launch(s, ctx.Data, m); break; }
        }

        static void Unlock(GameState s, StepContext ctx)
        {
            foreach (var m in s.Models)
            {
                var def = ctx.Data.Business.Model(m.ModelId);
                if (m.Unlocked || def == null || s.OwnSold < def.UnlockSold) continue;
                m.Unlocked = true;
                if (def.UnlockSold > 0) ctx.Events.Emit(new ModelUnlocked(m.ModelId));
            }
            foreach (var r in s.Retailers)
            {
                var def = ctx.Data.Retail.Retailer(r.RetailerId);
                if (r.Open || def == null || s.OwnSold < def.UnlockSold) continue;
                r.Open = true;
                r.Relation = ctx.Data.Retail.Rules.RelationStart;
                r.NextOrderDay = Today(s) + ctx.Rng.Range(def.IntervalDays.Min, def.IntervalDays.Max);
                ctx.Events.Emit(new RetailerOpened(r.RetailerId));
            }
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
            m.Demand.Clear();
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

        // ───────────── 재고 ─────────────

        /// <summary>재고 칸에 놓인 보충 작업 완성품을 재고로 바꾼다. 다 만든 작업은 없앤다.</summary>
        static void LandStock(GameState s, StepContext ctx)
        {
            for (int f = 0; f < s.FloorStacks.Count; f++)
            {
                var stack = s.FloorStacks[f];
                var sp = ctx.Spots.Get(stack.SpotId);
                if (sp == null || !sp.Stock) continue;
                for (int k = 0; k < stack.Items.Count; k++)
                {
                    var it = s.Item(stack.Items[k]);
                    if (it.OrderId == 0) continue;
                    var o = s.Order(it.OrderId);
                    if (o == null || o.Kind != OrderKind.Restock) continue;
                    it.OrderId = 0;
                    if (++o.Delivered >= o.Qty) s.Orders.Remove(o);
                }
            }
        }

        /// <summary>재고를 납기가 빠른 매장 주문부터 배정한다.</summary>
        static void Assign(GameState s)
        {
            while (true)
            {
                Order best = null;
                for (int i = 0; i < s.Orders.Count; i++)
                {
                    var o = s.Orders[i];
                    if (o.Kind != OrderKind.Retail || o.State == OrderState.Done || Stock.Unfilled(s, o) <= 0 || Stock.Free(s, o.ProductId) <= 0) continue;
                    if (best == null || o.PickupDay < best.PickupDay) best = o;
                }
                if (best == null) return;
                for (int i = 0; i < s.Items.Count; i++)
                {
                    var it = s.Items[i];
                    if (it.OrderId != 0 || it.ProductId != best.ProductId) continue;
                    it.OrderId = best.Id;
                    break;
                }
            }
        }

        // ───────────── 보충 작업 ─────────────

        /// <summary>재고가 모자라면 자재를 사고 보충 작업을 만든다 (모델마다 하나).</summary>
        static void Restock(GameState s, StepContext ctx, ModelState m)
        {
            if (m.Slot < 0 || Stock.Job(s, m.ModelId) != null) return;
            var d = ctx.Data;
            var rule = d.Business.Stock;
            int backlog = Stock.Backlog(s, m.ModelId, out _);
            int target = Stock.Target(s, d, m);
            int need = backlog + target - Stock.Free(s, m.ModelId);
            if (need <= 0 || (backlog == 0 && need < Math.Min(rule.MinBatch, target))) return;
            int qty = Math.Min(need, rule.MaxPerModel - Stock.InHouse(s, m.ModelId));
            if (qty <= 0) return;
            int cost = d.Business.Model(m.ModelId).MaterialCost;
            qty = (int)Math.Min(qty, Math.Max(0, (s.Cash - rule.CashReserve) / cost));
            if (qty <= 0) { ctx.Events.Emit(new RestockNoCash(m.ModelId)); return; }
            long paid = (long)qty * cost;
            s.Cash -= paid;
            s.MonthMaterials += paid;
            var o = new Order { Id = s.NextOrderId++, Kind = OrderKind.Restock, ProductId = m.ModelId, Qty = qty, AcceptedDay = s.TotalDays, PickupDay = Stock.NoDue, State = OrderState.Active };
            s.Orders.Add(o);
            s.Trucks.Add(new Truck { Id = s.NextTruckId++, Kind = TruckKind.Material, OrderId = o.Id, ArriveDay = Today(s) + rule.MaterialDelayDays, Remaining = qty });
            ctx.Events.Emit(new RestockCreated(o.Id, paid));
        }

        /// <summary>매장 주문이 밀린 모델의 보충 작업은 그 납기로 순위를 올리고, 풀리면 납기 없음으로 되돌린다.</summary>
        static void Prioritize(GameState s, StepContext ctx)
        {
            for (int i = 0; i < s.Orders.Count; i++)
            {
                var o = s.Orders[i];
                if (o.Kind != OrderKind.Restock) continue;
                Stock.Backlog(s, o.ProductId, out int due);
                if (o.PickupDay == due) continue;
                bool raised = o.PickupDay == Stock.NoDue;
                o.PickupDay = due;
                if (!raised) continue;
                // 순위 목록에서 빼면 OrderPriority.Refresh가 납기 자리에 다시 넣는다 (수동 정렬이어도 한 번)
                foreach (var g in s.OrderQueue) g.Remove(o.Id);
                s.OrderQueue.RemoveAll(g => g.Count == 0);
                ctx.Events.Emit(new StockShort(o.Id));
            }
        }

        // ───────────── 매장 ─────────────

        static int Today(GameState s) => (int)Math.Floor(s.TotalDays + 1e-9);

        static Order OpenOrder(GameState s, string retailerId)
        {
            for (int i = 0; i < s.Orders.Count; i++)
                if (s.Orders[i].Kind == OrderKind.Retail && s.Orders[i].State != OrderState.Done && s.Orders[i].ClientId == retailerId) return s.Orders[i];
            return null;
        }

        /// <summary>때가 된 매장이 주문을 낸다.</summary>
        static void TryOrder(GameState s, StepContext ctx, RetailerState r)
        {
            if (!r.Open) return;
            if (r.PausedUntil >= 0)
            {
                if (s.TotalDays + 1e-9 < r.PausedUntil) return;
                r.PausedUntil = -1;
                r.Relation = ctx.Data.Retail.Rules.PauseReturn;
            }
            if (s.TotalDays + 1e-9 < r.NextOrderDay || OpenOrder(s, r.RetailerId) != null) return;
            CreateOrder(s, ctx, r);
        }

        /// <summary>매장 주문 하나를 만든다. 판매 중인 모델이 없으면 null.</summary>
        public static Order CreateOrder(GameState s, StepContext ctx, RetailerState r)
        {
            var def = ctx.Data.Retail.Retailer(r.RetailerId);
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
            int qty = ctx.Rng.Range(def.Qty.Min, def.Qty.Max);
            if (m.Retiring) qty = Math.Min(qty, Stock.Free(s, id));
            var o = new Order
            {
                Id = s.NextOrderId++, Kind = OrderKind.Retail, ClientId = r.RetailerId, ProductId = id, Qty = qty, UnitFee = Stock.Price(ctx.Data, m, def.PriceMultiplier),
                AcceptedDay = s.TotalDays, PickupDay = Today(s) + ctx.Rng.Range(def.LeadDays.Min, def.LeadDays.Max), State = OrderState.Active,
            };
            s.Orders.Add(o);
            s.Trucks.Add(new Truck { Id = s.NextTruckId++, Kind = TruckKind.Pickup, OrderId = o.Id, ArriveDay = o.PickupDay });
            m.Demand.RemoveAll(e => s.TotalDays - e.Day > ctx.Data.Business.Stock.TrendDays);
            m.Demand.Add(new DemandEntry { Day = s.TotalDays, Qty = qty });
            var rules = ctx.Data.Retail.Rules;
            double mult = r.Relation >= rules.GoodAt ? rules.GoodInterval : r.Relation < rules.SlowBelow ? rules.SlowInterval : 1;
            r.NextOrderDay = Today(s) + Math.Round(ctx.Rng.Range(def.IntervalDays.Min, def.IntervalDays.Max) * mult);
            ctx.Events.Emit(new RetailOrderCreated(o.Id));
            return o;
        }

        /// <summary>너무 늦은 매장 주문을 취소한다: 배정한 재고를 되돌리고 관계도를 깎는다. 싣기 시작했으면 취소하지 않는다.</summary>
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
                foreach (var it in s.Items) if (it.OrderId == o.Id) it.OrderId = 0;
                s.Trucks.RemoveAll(t => t.OrderId == o.Id);
                s.Orders.RemoveAt(i);
                ctx.Events.Emit(new RetailOrderCancelled(o.ClientId, o.ProductId, o.Qty));
                ChangeRelation(s, ctx, o.ClientId, rules.Cancel);
            }
        }

        static void ChangeRelation(GameState s, StepContext ctx, string retailerId, double delta)
        {
            var r = Stock.Retailer(s, retailerId);
            if (r == null) return;
            var rules = ctx.Data.Retail.Rules;
            r.Relation = Math.Max(0, Math.Min(100, r.Relation + delta));
            if (r.Relation >= rules.PauseBelow || r.PausedUntil >= 0) return;
            r.PausedUntil = s.TotalDays + rules.PauseDays;
            ctx.Events.Emit(new RetailerPaused(retailerId));
        }

        /// <summary>주문을 다 실어 보냈다 (TruckSystem.Complete): 누적 납품·판매와 관계도를 고친다.</summary>
        public static void OnCompleted(GameState s, StepContext ctx, Order o)
        {
            if (o.Kind == OrderKind.Subcontract) { s.DeliveredSubcontract += o.Qty; return; }
            if (o.Kind != OrderKind.Retail) return;
            s.OwnSold += o.Qty;
            s.MonthOwnRevenue += o.Paid;
            var m = Stock.Model(s, o.ProductId);
            if (m != null) m.Sold += o.Qty;
            var r = Stock.Retailer(s, o.ClientId);
            if (r != null) r.Sold += o.Qty;
            var rules = ctx.Data.Retail.Rules;
            ChangeRelation(s, ctx, o.ClientId, o.LateDays > 0 ? rules.Late : rules.OnTime);
        }
    }
}
