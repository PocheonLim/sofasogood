using System.Collections.Generic;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Sim;

namespace SofaSoGood.Core.Systems
{
    /// <summary>
    /// 주문 우선순위·묶기 (SPEC 7.4): GameState.OrderQueue는 순위 순서의 묶음 목록이고, 묶음은 "함께 진행"하는 주문 ID 목록이다 (혼자면 1개).
    /// 유저가 건드리지 않았으면 픽업일 순으로 자동 정렬한다. 모든 공정은 높은 순위(작은 번호) 주문의 물건부터 처리한다.
    /// </summary>
    public static class OrderPriority
    {
        /// <summary>주문의 순위 (0이 가장 먼저). 순위가 없는 물건(디버그 자재 등)은 맨 뒤.</summary>
        public static int Rank(GameState s, int orderId)
        {
            for (int i = 0; i < s.OrderQueue.Count; i++)
            {
                var g = s.OrderQueue[i];
                for (int k = 0; k < g.Count; k++) if (g[k] == orderId) return i;
            }
            return int.MaxValue;
        }

        /// <summary>a를 b보다 먼저 처리하는지: 주문 순위 → (함께 진행끼리) 수량이 적은 주문 → 픽업일 → ID.</summary>
        public static bool Before(GameState s, Item a, Item b)
        {
            if (b == null) return true;
            if (a.OrderId != b.OrderId)
            {
                int ra = Rank(s, a.OrderId), rb = Rank(s, b.OrderId);
                if (ra != rb) return ra < rb;
                var oa = s.Order(a.OrderId);
                var ob = s.Order(b.OrderId);
                if (ra != int.MaxValue && oa != null && ob != null && oa.Qty != ob.Qty) return oa.Qty < ob.Qty; // 묶은 주문: 금방 끝나는 쪽부터 (완료 시간의 합이 가장 짧다)
            }
            if (a.PickupDay != b.PickupDay) return a.PickupDay < b.PickupDay;
            return a.Id < b.Id;
        }

        /// <summary>목록을 진행 주문에 맞춘다: 끝난 주문을 빼고 새 주문을 넣는다. 자동 정렬이면 픽업일 순으로 다시 늘어놓는다.</summary>
        public static void Refresh(GameState s)
        {
            var q = s.OrderQueue;
            for (int i = q.Count - 1; i >= 0; i--)
            {
                for (int k = q[i].Count - 1; k >= 0; k--)
                {
                    var o = s.Order(q[i][k]);
                    if (o == null || o.State == OrderState.Done) q[i].RemoveAt(k);
                }
                if (q[i].Count == 0) q.RemoveAt(i);
            }
            for (int i = 0; i < s.Orders.Count; i++)
            {
                var o = s.Orders[i];
                if (o.Kind == OrderKind.Retail || o.State == OrderState.Done || Rank(s, o.Id) != int.MaxValue) continue;
                int at = q.Count;
                for (int k = q.Count - 1; k >= 0 && PickupOf(s, q[k]) > o.PickupDay; k--) at = k;
                q.Insert(at, new List<int> { o.Id });
            }
            if (s.OrderQueueManual) return;
            for (int i = 1; i < q.Count; i++)
                for (int k = i; k > 0 && PickupOf(s, q[k]) < PickupOf(s, q[k - 1]); k--) (q[k], q[k - 1]) = (q[k - 1], q[k]);
        }

        /// <summary>묶음의 가장 빠른 픽업일.</summary>
        static int PickupOf(GameState s, List<int> group)
        {
            int day = int.MaxValue;
            for (int k = 0; k < group.Count; k++)
            {
                var o = s.Order(group[k]);
                if (o != null && o.PickupDay < day) day = o.PickupDay;
            }
            return day;
        }

        /// <summary>orderId와 묶을 수 있는 다음 주문: 같은 품목이고 다른 묶음인 주문 중 순위가 가장 높은 것. 없으면 null.</summary>
        public static Order GroupCandidate(GameState s, int orderId)
        {
            var me = s.Order(orderId);
            int mine = Rank(s, orderId);
            if (me == null || mine == int.MaxValue) return null;
            for (int i = 0; i < s.OrderQueue.Count; i++)
            {
                if (i == mine) continue;
                var o = s.Order(s.OrderQueue[i][0]);
                if (o != null && o.ProductId == me.ProductId) return o;
            }
            return null;
        }
    }
}
