using System;
using SofaSoGood.Core.Data;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Sim;

namespace SofaSoGood.Core.Systems
{
    /// <summary>자사 모델·재고 계산 (M2R, 명세 M2.md 4·5장). 상태를 바꾸지 않는 조회만 있다.</summary>
    public static class Stock
    {
        /// <summary>기본 보유량 채우기의 "납기 없음".</summary>
        public const int NoDue = 1000000;

        /// <summary>모델 상태. 자사 모델이 아니면 null.</summary>
        public static ModelState Model(GameState s, string modelId)
        {
            for (int i = 0; i < s.Models.Count; i++) if (s.Models[i].ModelId == modelId) return s.Models[i];
            return null;
        }

        /// <summary>가구점 상태. 없으면 null.</summary>
        public static RetailerState Retailer(GameState s, string id)
        {
            for (int i = 0; i < s.Retailers.Count; i++) if (s.Retailers[i].RetailerId == id) return s.Retailers[i];
            return null;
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

        /// <summary>재고: 완성품 구역에 놓였고 어느 주문에도 배정되지 않은 완성품 수.</summary>
        public static int Free(GameState s, string modelId)
        {
            int n = 0;
            for (int i = 0; i < s.Items.Count; i++)
            {
                var it = s.Items[i];
                if (it.Landed && it.OrderId == 0 && it.ProductId == modelId && it.State != ItemState.Loaded) n++;
            }
            return n;
        }

        /// <summary>공장 안이나 오는 자재 트럭에 있는 그 모델의 수 (실려 나간 것 제외).</summary>
        public static int InHouse(GameState s, string modelId)
        {
            int n = 0;
            for (int i = 0; i < s.Items.Count; i++) if (s.Items[i].ProductId == modelId && s.Items[i].State != ItemState.Loaded) n++;
            for (int i = 0; i < s.Trucks.Count; i++)
                if (s.Trucks[i].Kind == TruckKind.Material && s.Order(s.Trucks[i].OrderId)?.ProductId == modelId) n += s.Trucks[i].Remaining;
            return n;
        }

        /// <summary>그 모델의 기본 보유량 채우기 주문. 없으면 null.</summary>
        public static Order Restock(GameState s, string modelId)
        {
            for (int i = 0; i < s.Orders.Count; i++)
                if (s.Orders[i].Kind == OrderKind.Restock && s.Orders[i].ProductId == modelId && s.Orders[i].State != OrderState.Done) return s.Orders[i];
            return null;
        }

        /// <summary>지금 기본 보유량 (판매 중이 아니거나 단종 예정이면 0).</summary>
        public static int BaseStock(ModelState m) => m.Slot < 0 || m.Retiring ? 0 : m.BaseStock;

        /// <summary>주문에 아직 남은 수량 (실어 보내지 않은 것).</summary>
        public static int Remaining(Order o) => Math.Max(0, o.Qty - o.Delivered);

        /// <summary>완성품 구역에 모인 그 주문의 완성품 수 (싣는 중인 것 포함, 실린 것 제외).</summary>
        public static int Gathered(GameState s, Order o)
        {
            int n = 0;
            for (int i = 0; i < s.Items.Count; i++)
            {
                var it = s.Items[i];
                if (it.OrderId == o.Id && it.Landed && it.State != ItemState.Loaded) n++;
            }
            return n;
        }

        /// <summary>완성품이 모자란 수 (남은 수량 - 모인 수).</summary>
        public static int Short(GameState s, Order o) => Math.Max(0, Remaining(o) - Gathered(s, o));

        /// <summary>그 주문 몫으로 만들거나 오는 중인 수 (공장 안 물건 + 오는 자재, 실린 것 제외).</summary>
        public static int Covered(GameState s, Order o)
        {
            int n = 0;
            for (int i = 0; i < s.Items.Count; i++) if (s.Items[i].OrderId == o.Id && s.Items[i].State != ItemState.Loaded) n++;
            for (int i = 0; i < s.Trucks.Count; i++) if (s.Trucks[i].Kind == TruckKind.Material) n += TruckQtyFor(s.Trucks[i], o.Id);
            return n;
        }

        // ───────────── 자재 트럭 몫 (M2R2) ─────────────

        /// <summary>자재 트럭에 실린 그 주문 몫의 수.</summary>
        public static int TruckQtyFor(Truck t, int orderId)
        {
            if (t.Shares.Count == 0) return t.OrderId == orderId ? t.Remaining : 0;
            int n = 0;
            for (int i = 0; i < t.Shares.Count; i++) if (t.Shares[i].OrderId == orderId) n += t.Shares[i].Qty;
            return n;
        }

        /// <summary>자재 트럭의 from 주문 몫을 to 주문으로 옮긴다. 옮긴 수.</summary>
        public static int RetargetTruck(Truck t, int from, int to)
        {
            int moved = TruckQtyFor(t, from);
            if (moved == 0) return 0;
            if (t.OrderId == from) t.OrderId = to;
            for (int i = 0; i < t.Shares.Count; i++) if (t.Shares[i].OrderId == from) t.Shares[i].OrderId = to;
            return moved;
        }

        /// <summary>다음에 내릴 자재 하나의 주문을 정하고 트럭에서 하나를 뺀다 (몫이 있으면 앞 몫부터).</summary>
        public static int TakeFromTruck(Truck t)
        {
            int id = t.OrderId;
            t.Remaining--;
            if (t.Shares.Count == 0) return id;
            while (t.Shares.Count > 0 && t.Shares[0].Qty <= 0) t.Shares.RemoveAt(0);
            if (t.Shares.Count == 0) return id;
            id = t.Shares[0].OrderId;
            if (--t.Shares[0].Qty <= 0) t.Shares.RemoveAt(0);
            if (t.Shares.Count > 0) t.OrderId = t.Shares[0].OrderId;
            return id;
        }

        /// <summary>도착한 같은 모델의 다른 자재 트럭(도크에 서지 않음)을 into에 합친다: 한 번에 내려 모델별로 나눠 싣게.</summary>
        public static void MergeMaterialTrucks(GameState s, Truck into)
        {
            var product = s.Order(into.OrderId)?.ProductId;
            if (product == null) return;
            for (int i = s.Trucks.Count - 1; i >= 0; i--)
            {
                var t = s.Trucks[i];
                if (t == into || t.Kind != TruckKind.Material || t.Docked || t.ArriveDay > s.TotalDays + 1e-9 || s.Order(t.OrderId)?.ProductId != product) continue;
                if (into.Shares.Count == 0) into.Shares.Add(new TruckShare { OrderId = into.OrderId, Qty = into.Remaining });
                if (t.Shares.Count == 0) into.Shares.Add(new TruckShare { OrderId = t.OrderId, Qty = t.Remaining });
                else into.Shares.AddRange(t.Shares);
                into.Remaining += t.Remaining;
                s.Trucks.RemoveAt(i);
            }
        }

        /// <summary>그 모델에 더 사야 하는 자재 수: (열린 가구점 주문의 남은 수량 + 기본 보유량) - 공장 안·오는 중인 수.</summary>
        public static int Deficit(GameState s, ModelState m)
        {
            int need = BaseStock(m);
            for (int i = 0; i < s.Orders.Count; i++)
            {
                var o = s.Orders[i];
                if (o.Kind == OrderKind.Retail && o.State != OrderState.Done && o.ProductId == m.ModelId) need += Remaining(o);
            }
            return need - InHouse(s, m.ModelId);
        }

        /// <summary>신선도를 반영한 출고가 (10 단위).</summary>
        public static int Price(DataSet d, ModelState m, double multiplier = 1)
            => (int)(Math.Round(d.Business.Model(m.ModelId).Price * m.Freshness * multiplier / 10.0) * 10);

        /// <summary>오늘 (누적 일수의 정수 부분).</summary>
        public static int Today(GameState s) => (int)Math.Floor(s.TotalDays + 1e-9);

        /// <summary>이번 주 번호 (누적 주).</summary>
        public static int Week(GameState s, DataSet d) => Today(s) / d.Config.DaysPerWeek;

        /// <summary>납기까지 남은 주 (올림, 지났으면 0 이하: 지난 주 수의 음수).</summary>
        public static int WeeksLeft(GameState s, DataSet d, Order o)
        {
            int days = o.PickupDay - Today(s);
            int w = d.Config.DaysPerWeek;
            return days >= 0 ? (days + w - 1) / w : -((-days + w - 1) / w);
        }
    }
}
