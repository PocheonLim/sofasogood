using System;
using System.Text;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Sim;
using SofaSoGood.Core.Systems;
using SofaSoGood.Unity.Localization;
using UnityEngine.UIElements;

namespace SofaSoGood.Unity.UI
{
    /// <summary>
    /// 주문 패널 (M1.6, SPEC 9장): HUD의 "주문" 버튼으로 연다. 위는 제안 목록(수락·거절), 아래는 진행 주문 (순위 순서, 순위 올리기·내리기·함께 진행).
    /// 진행 주문이 maxActiveOrders면 수락 버튼을 끄고 이유를 보여 준다. 상태가 바뀔 때만 다시 그린다.
    /// </summary>
    public sealed class OrdersPanel
    {
        readonly Simulation _sim;
        readonly VisualElement _panel;
        readonly VisualElement _offers;
        readonly VisualElement _orders;
        readonly Label _retailHead;
        readonly VisualElement _retail;
        readonly Button _toggle;
        readonly StringBuilder _sb = new StringBuilder(128);
        string _sig;

        /// <summary>패널이 열려 있는지.</summary>
        public bool Visible { get; private set; }

        /// <summary>패널을 열 때 (다른 오른쪽 패널을 닫는 데 쓴다).</summary>
        public event Action Opened;

        /// <summary>HUD에 버튼을 붙이고 오른쪽 패널을 만든다 (처음에는 닫힘).</summary>
        public OrdersPanel(UIRoot ui, Simulation sim, VisualElement hud)
        {
            _sim = sim;
            _toggle = new Button { name = "orders-btn", text = Loc.Get("ui.hud.orders") };
            _toggle.AddToClassList("hud-btn");
            _toggle.clicked += () => SetVisible(!Visible);
            var cash = hud.Q("cash-box");
            hud.Insert(cash != null ? hud.IndexOf(cash) + 1 : hud.childCount, _toggle);

            _panel = new VisualElement { name = "orders-panel" };
            _panel.AddToClassList("side-panel");
            var title = new Label(Loc.Get("ui.orders.title"));
            title.AddToClassList("panel-title");
            _panel.Add(title);
            // 제안·주문이 많으면 목록만 스크롤한다 (줄이 눌려 겹치지 않게)
            var list = new ScrollView(ScrollViewMode.Vertical) { horizontalScrollerVisibility = ScrollerVisibility.Hidden };
            list.style.flexShrink = 1;
            _panel.Add(list);
            var offersHead = new Label(Loc.Get("ui.orders.offers"));
            offersHead.AddToClassList("panel-section");
            list.Add(offersHead);
            _offers = new VisualElement();
            list.Add(_offers);
            var ordersHead = new Label(Loc.Get("ui.orders.active"));
            ordersHead.AddToClassList("panel-section");
            list.Add(ordersHead);
            _orders = new VisualElement();
            list.Add(_orders);
            _retailHead = new Label(Loc.Get("ui.orders.retail"));
            _retailHead.AddToClassList("panel-section");
            list.Add(_retailHead);
            _retail = new VisualElement();
            list.Add(_retail);
            _panel.style.display = DisplayStyle.None;
            ui.Root.Add(_panel);
        }

        /// <summary>패널을 열거나 닫는다.</summary>
        public void SetVisible(bool on)
        {
            Visible = on;
            _panel.style.display = on ? DisplayStyle.Flex : DisplayStyle.None;
            _toggle.EnableInClassList("hud-btn--active", on);
            _sig = null;
            if (on) Opened?.Invoke();
            Refresh();
        }

        /// <summary>제안·주문 목록이 바뀌었으면 다시 그린다.</summary>
        public void Refresh()
        {
            if (!Visible) return;
            var s = _sim.State;
            int today = (int)Math.Floor(s.TotalDays + 1e-9);
            _sb.Clear();
            _sb.Append(today).Append('|');
            foreach (var o in s.Offers) _sb.Append(o.Id).Append(',');
            _sb.Append('|');
            foreach (var o in s.Orders) _sb.Append(o.Id).Append(':').Append((int)o.State).Append(':').Append(o.Delivered).Append(':').Append(o.ReadyDay).Append(':').Append(o.PickupDay).Append(':').Append(o.Kind == OrderKind.Retail ? Stock.Unfilled(s, o) : 0).Append(',');
            _sb.Append(s.OrderQueueManual ? 'M' : 'A');
            foreach (var g in s.OrderQueue)
            {
                _sb.Append('/');
                foreach (int id in g) _sb.Append(id).Append(',');
            }
            string sig = _sb.ToString();
            if (sig == _sig) return;
            _sig = sig;
            Rebuild(today);
        }

        void Rebuild(int today)
        {
            var s = _sim.State;
            var d = _sim.Data;
            string sym = d.Config.CurrencySymbolKey;
            _offers.Clear();
            bool canAccept = AcceptOfferCommand.CanAccept(s, _sim.Factory);
            if (s.Offers.Count == 0) _offers.Add(Muted(Loc.Get("ui.orders.no_offers")));
            foreach (var o in s.Offers)
            {
                var row = Row();
                row.Add(Text(Loc.Get("ui.orders.offer.line1", ClientName(o.ClientId), ProductName(o.ProductId), o.Qty)));
                row.Add(Sub(Loc.Get("ui.orders.offer.line2", MoneyFormat.Format(o.UnitFee, sym), MoneyFormat.Format((long)o.UnitFee * o.Qty, sym), o.LeadDays,
                    Math.Max(0, (int)Math.Ceiling(o.ExpireDay - s.TotalDays - 1e-9)))));
                var buttons = new VisualElement();
                buttons.AddToClassList("row-buttons");
                int id = o.Id;
                var accept = new Button(() => _sim.Enqueue(new AcceptOfferCommand(id))) { text = Loc.Get("ui.orders.accept") };
                accept.AddToClassList("hud-btn");
                accept.SetEnabled(canAccept);
                var reject = new Button(() => _sim.Enqueue(new RejectOfferCommand(id))) { text = Loc.Get("ui.orders.reject") };
                reject.AddToClassList("hud-btn");
                buttons.Add(accept);
                buttons.Add(reject);
                row.Add(buttons);
                if (!canAccept) row.Add(Warn(Loc.Get("ui.orders.full", _sim.Factory.MaxActiveOrders)));
                _offers.Add(row);
            }

            _orders.Clear();
            int shown = 0;
            // 진행 주문은 순위 순서로
            for (int i = 0; i < s.OrderQueue.Count; i++)
                for (int k = 0; k < s.OrderQueue[i].Count; k++)
                {
                    var o = s.Order(s.OrderQueue[i][k]);
                    if (o == null || o.State == OrderState.Done) continue;
                    shown++;
                    _orders.Add(OrderRow(o, today, sym, i));
                }
            if (s.OrderQueueManual && s.OrderQueue.Count > 0) _orders.Add(Btn("ui.orders.auto_sort", () => _sim.Enqueue(new AutoSortOrdersCommand())));
            foreach (var o in s.Orders)
            {
                // 끝난 주문은 7일 동안만 보여 준다
                if (o.Kind == OrderKind.Retail || o.State != OrderState.Done || today - o.PickupDay - o.LateDays > 7) continue;
                shown++;
                _orders.Add(OrderRow(o, today, sym, -1));
            }
            if (shown == 0) _orders.Add(Muted(Loc.Get("ui.orders.no_orders")));

            // 매장 주문 (M2): 만드는 일이 아니라 재고에서 내보내는 일이라 순위가 없다
            _retail.Clear();
            foreach (var o in s.Orders)
                if (o.Kind == OrderKind.Retail && (o.State != OrderState.Done || today - o.PickupDay - o.LateDays <= 7)) _retail.Add(OrderRow(o, today, sym, -1));
            _retailHead.style.display = _retail.childCount > 0 ? DisplayStyle.Flex : DisplayStyle.None;
        }

        /// <summary>주문 한 줄. rank가 0 이상이면 순위와 순위 버튼을 붙인다.</summary>
        VisualElement OrderRow(Order o, int today, string sym, int rank)
        {
            var s = _sim.State;
            var row = Row();
            if (rank >= 0) row.Add(Sub(Loc.Get(s.OrderQueue[rank].Count > 1 ? "ui.orders.rank.group" : "ui.orders.rank", rank + 1)));
            bool retail = o.Kind == OrderKind.Retail, restock = o.Kind == OrderKind.Restock;
            int missing = retail && o.State != OrderState.Done ? Stock.Unfilled(s, o) : 0;
            row.Add(Text(restock ? Loc.Get("ui.orders.restock.line1", ProductName(o.ProductId), o.Delivered, o.Qty) : Loc.Get("ui.orders.order.line1", ClientName(o.ClientId), ProductName(o.ProductId), o.Delivered, o.Qty)));
            string sub;
            switch (o.State)
            {
                case OrderState.Active when restock && o.PickupDay >= Stock.NoDue:
                    sub = Loc.Get("ui.orders.restock.normal", MoneyFormat.Format((long)o.Qty * _sim.Data.Business.Model(o.ProductId).MaterialCost, sym));
                    break;
                case OrderState.Active when restock:
                    sub = o.PickupDay >= today ? Loc.Get("ui.orders.restock.short", o.PickupDay - today) : Loc.Get("ui.orders.restock.overdue", today - o.PickupDay);
                    break;
                case OrderState.Active when missing > 0: sub = Loc.Get("ui.orders.retail.short", missing, Math.Max(0, o.PickupDay - today)); break;
                case OrderState.Late when missing > 0: sub = Loc.Get("ui.orders.retail.late", missing, Math.Max(1, today - o.PickupDay)); break;
                case OrderState.Done: sub = Loc.Get("ui.orders.order.done", MoneyFormat.Format(o.Paid, sym), o.LateDays); break;
                case OrderState.Late: sub = Loc.Get("ui.orders.order.late", Math.Max(1, today - o.PickupDay)); break;
                case OrderState.Active when o.ReadyDay >= 0: sub = Loc.Get("ui.orders.order.ready", MoneyFormat.Format((long)o.UnitFee * o.Qty, sym)); break;
                default: sub = Loc.Get("ui.orders.order.active", Math.Max(0, o.PickupDay - today), MoneyFormat.Format((long)o.UnitFee * o.Qty, sym)); break;
            }
            var l = Sub(sub);
            if (o.State == OrderState.Late || missing > 0 || (restock && o.PickupDay < Stock.NoDue)) l.AddToClassList("row-warn");
            row.Add(l);
            if (rank < 0 || s.OrderQueue.Count < 2 && s.OrderQueue[rank].Count < 2) return row;
            var buttons = new VisualElement();
            buttons.AddToClassList("row-buttons");
            int id = o.Id;
            var up = Btn("ui.orders.up", () => _sim.Enqueue(new MoveOrderCommand(id, -1)));
            up.SetEnabled(rank > 0);
            buttons.Add(up);
            var down = Btn("ui.orders.down", () => _sim.Enqueue(new MoveOrderCommand(id, 1)));
            down.SetEnabled(rank < s.OrderQueue.Count - 1);
            buttons.Add(down);
            if (s.OrderQueue[rank].Count > 1) buttons.Add(Btn("ui.orders.ungroup", () => _sim.Enqueue(new UngroupOrderCommand(id))));
            var other = OrderPriority.GroupCandidate(s, id);
            if (other != null)
            {
                int otherId = other.Id;
                buttons.Add(Btn("ui.orders.group", () => _sim.Enqueue(new GroupOrdersCommand(id, otherId))));
            }
            row.Add(buttons);
            return row;
        }

        static Button Btn(string key, Action onClick)
        {
            var b = new Button(onClick) { text = Loc.Get(key) };
            b.AddToClassList("hud-btn");
            return b;
        }

        string ClientName(string id)
        {
            foreach (var c in _sim.Data.Clients) if (c.Id == id) return Loc.Get(c.NameKey);
            var r = _sim.Data.Retail.Retailer(id);
            if (r != null) return Loc.Get(r.NameKey);
            return id;
        }

        string ProductName(string id)
        {
            var p = _sim.Data.Product(id);
            return p != null ? Loc.Get(p.NameKey) : id;
        }

        static VisualElement Row()
        {
            var v = new VisualElement();
            v.AddToClassList("panel-row");
            return v;
        }

        static Label Text(string t) { var l = new Label(t); l.AddToClassList("row-text"); return l; }
        static Label Sub(string t) { var l = new Label(t); l.AddToClassList("row-sub"); return l; }
        static Label Muted(string t) { var l = new Label(t); l.AddToClassList("row-sub"); return l; }
        static Label Warn(string t) { var l = new Label(t); l.AddToClassList("row-sub"); l.AddToClassList("row-warn"); return l; }
    }
}
