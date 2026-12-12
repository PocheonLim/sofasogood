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
    /// 주문 패널 (M2R, docs/specs/M2.md 12장): HUD의 "주문" 버튼으로 연다. 가구점 주문을 순위 순서로 보여 준다.
    /// 줄마다 거래처, 모델, 모인 수/수량, 납기까지 남은 주, 상태. 버튼은 순위 올리기·내리기, 묶기·풀기만.
    /// 기본 보유량 채우기(맨 아래 순위)는 보이지 않는다. 상태가 바뀔 때만 다시 그린다.
    /// </summary>
    public sealed class OrdersPanel
    {
        readonly Simulation _sim;
        readonly VisualElement _panel;
        readonly VisualElement _orders;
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
            // 주문이 많으면 목록만 스크롤한다 (줄이 눌려 겹치지 않게)
            var list = new ScrollView(ScrollViewMode.Vertical) { horizontalScrollerVisibility = ScrollerVisibility.Hidden };
            list.style.flexShrink = 1;
            _panel.Add(list);
            _orders = new VisualElement();
            list.Add(_orders);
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

        /// <summary>주문 목록이 바뀌었으면 다시 그린다.</summary>
        public void Refresh()
        {
            if (!Visible) return;
            var s = _sim.State;
            int today = Stock.Today(s);
            _sb.Clear();
            _sb.Append(today).Append('|');
            foreach (var o in s.Orders)
                if (o.Kind == OrderKind.Retail) _sb.Append(o.Id).Append(':').Append((int)o.State).Append(':').Append(o.Delivered).Append(':').Append(Stock.Gathered(s, o)).Append(':').Append(o.ReadyDay).Append(',');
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
            string sym = _sim.Data.Config.CurrencySymbolKey;
            _orders.Clear();
            int shown = 0;
            // 진행 주문은 순위 순서로 (기본 보유량 채우기는 빼고)
            for (int i = 0; i < s.OrderQueue.Count; i++)
            {
                if (OrderPriority.IsRestock(s, s.OrderQueue[i])) continue;
                for (int k = 0; k < s.OrderQueue[i].Count; k++)
                {
                    var o = s.Order(s.OrderQueue[i][k]);
                    if (o == null || o.Kind != OrderKind.Retail || o.State == OrderState.Done) continue;
                    shown++;
                    _orders.Add(OrderRow(o, today, sym, i));
                }
            }
            // 끝난 주문은 7일 동안만 보여 준다
            foreach (var o in s.Orders)
            {
                if (o.Kind != OrderKind.Retail || o.State != OrderState.Done || today - o.PickupDay - o.LateDays > 7) continue;
                shown++;
                _orders.Add(OrderRow(o, today, sym, -1));
            }
            if (shown == 0) _orders.Add(Sub(Loc.Get("ui.orders.no_orders")));
        }

        /// <summary>주문 한 줄. rank가 0 이상이면 순위와 순위 버튼을 붙인다.</summary>
        VisualElement OrderRow(Order o, int today, string sym, int rank)
        {
            var s = _sim.State;
            var row = Row();
            if (rank >= 0) row.Add(Sub(Loc.Get(s.OrderQueue[rank].Count > 1 ? "ui.orders.rank.group" : "ui.orders.rank", rank + 1)));
            int have = o.Delivered + (o.State == OrderState.Done ? 0 : Stock.Gathered(s, o));
            row.Add(Text(Loc.Get("ui.orders.order.line1", ClientName(o.ClientId), ProductName(o.ProductId), have, o.Qty)));
            string status;
            int weeks = Stock.WeeksLeft(s, _sim.Data, o);
            bool late = o.State == OrderState.Late;
            if (o.State == OrderState.Done) status = Loc.Get("ui.orders.order.done", MoneyFormat.Format(o.Paid, sym));
            else
            {
                string due = late || weeks < 0 ? Loc.Get("ui.orders.due.late", Math.Max(1, -weeks)) : weeks == 0 ? Loc.Get("ui.orders.due.now") : Loc.Get("ui.orders.due.weeks", weeks);
                string st = o.ReadyDay >= 0 ? Loc.Get("ui.orders.status.ready") : late ? Loc.Get("ui.orders.status.late") : Loc.Get("ui.orders.status.making");
                status = Loc.Get("ui.orders.order.line2", due, st);
            }
            var l = Sub(status);
            if (late) l.AddToClassList("row-warn");
            row.Add(l);
            int groups = OrderPriority.UserGroups(s);
            if (rank < 0 || groups < 2 && s.OrderQueue[rank].Count < 2) return row;
            var buttons = new VisualElement();
            buttons.AddToClassList("row-buttons");
            int id = o.Id;
            var up = Btn("ui.orders.up", () => _sim.Enqueue(new MoveOrderCommand(id, -1)));
            up.SetEnabled(rank > 0);
            buttons.Add(up);
            var down = Btn("ui.orders.down", () => _sim.Enqueue(new MoveOrderCommand(id, 1)));
            down.SetEnabled(rank < groups - 1);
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
    }
}
