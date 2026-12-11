using System;
using SofaSoGood.Core.Data;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Sim;

namespace SofaSoGood.Core.Systems
{
    /// <summary>자사 모델·재고 계산 (M2, 명세 M2.md 3·4장). 상태를 바꾸지 않는 조회만 있다.</summary>
    public static class Stock
    {
        /// <summary>보충 작업의 "납기 없음".</summary>
        public const int NoDue = 1000000;

        /// <summary>모델 상태. 자사 모델이 아니면 null.</summary>
        public static ModelState Model(GameState s, string modelId)
        {
            for (int i = 0; i < s.Models.Count; i++) if (s.Models[i].ModelId == modelId) return s.Models[i];
            return null;
        }

        /// <summary>매장 상태. 없으면 null.</summary>
        public static RetailerState Retailer(GameState s, string id)
        {
            for (int i = 0; i < s.Retailers.Count; i++) if (s.Retailers[i].RetailerId == id) return s.Retailers[i];
            return null;
        }

        /// <summary>그 품목이 쓰는 재고 칸. 자사 모델이 아니거나 라인업에 없으면 null (출고 칸을 쓴다).</summary>
        public static Spot SpotFor(GameState s, StepContext ctx, string productId)
        {
            var m = Model(s, productId);
            return m != null && m.Slot >= 0 && m.Slot < ctx.Spots.Stock.Count ? ctx.Spots.Stock[m.Slot] : null;
        }

        /// <summary>재고 칸에 그 품목을 내릴 수 있는지 (대차가 없고, 다른 품목이 없고, 자리가 남음).</summary>
        public static bool Accepts(GameState s, StepContext ctx, Spot sp, string productId)
        {
            if (SpotFor(s, ctx, productId) != sp || s.CartAt(sp.Id) != null || s.CartParkedAt(sp.Pos) != null) return false;
            var f = s.FloorAt(sp.Id);
            return f == null || f.Items.Count == 0 || (f.ProductId == productId && f.Items.Count < ctx.Data.Product(productId).FloorStackCap);
        }

        /// <summary>라인업 슬롯 수.</summary>
        public static int Slots(DataSet d, string factoryId) => d.Business.LineupSlots.TryGetValue(factoryId, out int n) ? n : 0;

        /// <summary>빈 라인업 슬롯. 없으면 -1.</summary>
        public static int FreeSlot(GameState s, DataSet d)
        {
            int n = Slots(d, s.FactoryId);
            for (int k = 0; k < n; k++)
            {
                bool used = false;
                for (int i = 0; i < s.Models.Count; i++) if (s.Models[i].Slot == k) used = true;
                if (!used) return k;
            }
            return -1;
        }

        /// <summary>팔 수 있는 재고 (재고 칸에 있고 매장 주문에 배정되지 않은 완성품).</summary>
        public static int Free(GameState s, string modelId)
        {
            int n = 0;
            for (int i = 0; i < s.Items.Count; i++) if (s.Items[i].OrderId == 0 && s.Items[i].ProductId == modelId) n++;
            return n;
        }

        /// <summary>공장 안이나 오는 트럭에 있는 그 모델의 수 (실려 나간 것 제외).</summary>
        public static int InHouse(GameState s, string modelId)
        {
            int n = 0;
            for (int i = 0; i < s.Items.Count; i++) if (s.Items[i].ProductId == modelId && s.Items[i].State != ItemState.Loaded) n++;
            for (int i = 0; i < s.Trucks.Count; i++)
                if (s.Trucks[i].Kind == TruckKind.Material && s.Order(s.Trucks[i].OrderId)?.ProductId == modelId) n += s.Trucks[i].Remaining;
            return n;
        }

        /// <summary>그 모델의 보충 작업. 없으면 null.</summary>
        public static Order Job(GameState s, string modelId)
        {
            for (int i = 0; i < s.Orders.Count; i++)
                if (s.Orders[i].Kind == OrderKind.Restock && s.Orders[i].ProductId == modelId && s.Orders[i].State != OrderState.Done) return s.Orders[i];
            return null;
        }

        /// <summary>만드는 중인 수 (보충 작업의 남은 수량).</summary>
        public static int Making(GameState s, string modelId)
        {
            var o = Job(s, modelId);
            return o == null ? 0 : o.Qty - o.Delivered;
        }

        /// <summary>매장 주문에 아직 배정하지 못한 수량.</summary>
        public static int Unfilled(GameState s, Order o)
        {
            int n = o.Qty - o.Delivered;
            for (int i = 0; i < s.Items.Count; i++) if (s.Items[i].OrderId == o.Id && s.Items[i].State != ItemState.Loaded) n--;
            return Math.Max(0, n);
        }

        /// <summary>그 모델의 밀린 매장 주문 수량과 가장 빠른 납기.</summary>
        public static int Backlog(GameState s, string modelId, out int due)
        {
            int n = 0;
            due = NoDue;
            for (int i = 0; i < s.Orders.Count; i++)
            {
                var o = s.Orders[i];
                if (o.Kind != OrderKind.Retail || o.State == OrderState.Done || o.ProductId != modelId) continue;
                int u = Unfilled(s, o);
                if (u <= 0) continue;
                n += u;
                due = Math.Min(due, o.PickupDay);
            }
            return n;
        }

        /// <summary>추천 목표 재고: 하루 수요 × coverDays. 출시한 지 trendDays가 안 됐으면 매장 정보로 어림한다.</summary>
        public static int RecommendedTarget(GameState s, DataSet d, ModelState m)
        {
            var r = d.Business.Stock;
            double perDay = 0;
            if (s.TotalDays - m.LaunchedDay >= r.TrendDays)
            {
                foreach (var e in m.Demand) if (s.TotalDays - e.Day <= r.TrendDays) perDay += e.Qty;
                perDay /= r.TrendDays;
            }
            else perDay = ExpectedDemand(s, d, m.ModelId);
            return Math.Max(1, Math.Min(r.MaxPerModel, (int)Math.Ceiling(perDay * r.CoverDays - 1e-9)));
        }

        /// <summary>지금 목표 재고 (단종 예정이면 0, 유저가 정했으면 그 값).</summary>
        public static int Target(GameState s, DataSet d, ModelState m)
        {
            if (m.Slot < 0 || m.Retiring) return 0;
            return m.ManualTarget >= 0 ? Math.Min(m.ManualTarget, d.Business.Stock.MaxPerModel) : RecommendedTarget(s, d, m);
        }

        /// <summary>매장 정보로 어림한 하루 수요.</summary>
        static double ExpectedDemand(GameState s, DataSet d, string modelId)
        {
            double sum = 0;
            foreach (var rs in s.Retailers)
            {
                var r = d.Retail.Retailer(rs.RetailerId);
                if (!rs.Open || r == null) continue;
                int total = 0, mine = 0;
                foreach (var kv in r.Models)
                {
                    var m = Model(s, kv.Key);
                    if (m == null || m.Slot < 0 || m.Retiring) continue;
                    total += kv.Value;
                    if (kv.Key == modelId) mine = kv.Value;
                }
                if (total > 0) sum += (double)mine / total * (r.Qty.Min + r.Qty.Max) / (r.IntervalDays.Min + r.IntervalDays.Max);
            }
            return sum;
        }

        /// <summary>신선도를 반영한 출고가 (10 단위).</summary>
        public static int Price(DataSet d, ModelState m, double multiplier = 1)
            => (int)(Math.Round(d.Business.Model(m.ModelId).Price * m.Freshness * multiplier / 10.0) * 10);

        /// <summary>그 모델에 묶인 자재비 (공장 안과 오는 자재 모두).</summary>
        public static long TiedUp(GameState s, DataSet d, string modelId) => (long)InHouse(s, modelId) * d.Business.Model(modelId).MaterialCost;
    }
}
