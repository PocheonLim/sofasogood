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
    /// 주문 패널 (M2R, M2R2): HUD의 "주문" 버튼으로 연다. 가구점마다 한 줄, 진행 주문이 있는 가구점은 순위 순서로 위에.
    /// 줄마다 가구점, 모델(색 칩), 모인 수/수량 합, 가장 빠른 납기, 상태. 버튼은 순위 올리기·내리기만 (가구점 사이 묶기는 없앴다).
    /// 기본 보유량 채우기(맨 아래 순위)는 보이지 않는다. 상태가 바뀔 때만 다시 그린다.
    /// </summary>
    public sealed class OrdersPanel
    {
        readonly Simulation _sim;
        readonly VisualElement _panel;
        readonly VisualElement _orders;
        readonly Button _toggle;
        readonly StringBuilder _sb = new StringBuilder(128);
        readonly System.Collections.Generic.List<string> _seen = new System.Collections.Generic.List<string>();
        readonly System.Collections.Generic.List<int> _have = new System.Collections.Generic.List<int>(), _qty = new System.Collections.Generic.List<int>();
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
            foreach (var r in s.Retailers) _sb.Append(r.Open ? 'o' : 'x').Append(r.LastDoneDay).Append(';');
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
            _orders.Clear();
            int shown = 0;
            // 진행 주문이 있는 가구점은 순위 순서로 한 줄씩 (기본 보유량 채우기는 빼고)
            int groups = OrderPriority.UserGroups(s);
            for (int i = 0; i < groups; i++)
            {
                var g = s.OrderQueue[i];
                Order lead = null;
                for (int k = 0; k < g.Count && lead == null; k++)
                {
                    var o = s.Order(g[k]);
                    if (o != null && o.Kind == OrderKind.Retail && o.State != OrderState.Done) lead = o;
                }
                if (lead == null) continue;
                shown++;
                _orders.Add(ActiveRow(lead.ClientId, g, today, i, groups));
            }
            // 진행 주문이 없는 가구점은 맨 아래에 짧은 상태만
            foreach (var r in s.Retailers)
            {
                if (!r.Open || OrderPriority.RetailerGroup(s, r.RetailerId) >= 0) continue;
                shown++;
                var row = Row();
                row.Add(Text(RetailerName(r.RetailerId)));
                bool recent = r.LastDoneDay >= 0 && today - r.LastDoneDay <= _sim.Data.Config.DaysPerWeek;
                row.Add(Sub(Loc.Get(recent ? "ui.orders.shop.recent_done" : "ui.orders.shop.waiting")));
                _orders.Add(row);
            }
            if (shown == 0) _orders.Add(Sub(Loc.Get("ui.orders.no_orders")));
        }

        /// <summary>진행 주문이 있는 가구점 한 줄: 순위, 이름, 모델 칩, 모인 수/수량 합, 가장 빠른 납기, 순위 버튼.</summary>
        VisualElement ActiveRow(string retailerId, System.Collections.Generic.List<int> group, int today, int rank, int groups)
        {
            var s = _sim.State;
            var row = Row();
            row.Add(Sub(Loc.Get("ui.orders.rank", rank + 1)));
            row.Add(Text(RetailerName(retailerId)));
            var models = ModelChip.Line();
            int firstId = -1;
            Order earliest = null;
            bool late = false, ready = true;
            _seen.Clear();
            _have.Clear();
            _qty.Clear();
            for (int k = 0; k < group.Count; k++)
            {
                var o = s.Order(group[k]);
                if (o == null || o.Kind != OrderKind.Retail || o.State == OrderState.Done || o.ClientId != retailerId) continue;
                if (firstId < 0) firstId = o.Id;
                late |= o.State == OrderState.Late;
                ready &= o.ReadyDay >= 0;
                if (earliest == null || o.PickupDay < earliest.PickupDay) earliest = o;
                // 모델별로 모인 수/수량 (M3 0부): "■기본형 1/1 · ■수납형 0/2"
                int at = _seen.IndexOf(o.ProductId);
                if (at < 0) { _seen.Add(o.ProductId); _have.Add(0); _qty.Add(0); at = _seen.Count - 1; }
                _have[at] += o.Delivered + Stock.Gathered(s, o);
                _qty[at] += o.Qty;
            }
            for (int k = 0; k < _seen.Count; k++)
            {
                if (k > 0)
                {
                    var sep = new Label(Loc.Get("ui.orders.shop.model_sep"));
                    sep.AddToClassList("row-text");
                    models.Add(sep);
                }
                ModelChip.Add(models, _sim.Data, _seen[k], Loc.Get("ui.orders.shop.model_count", ProductName(_seen[k]), _have[k], _qty[k]), "row-text");
            }
            row.Add(models);
            int weeks = Stock.WeeksLeft(s, _sim.Data, earliest);
            string due = late || weeks < 0 ? Loc.Get("ui.orders.due.late", Math.Max(1, -weeks)) : weeks == 0 ? Loc.Get("ui.orders.due.now") : Loc.Get("ui.orders.due.weeks", weeks);
            string st = ready ? Loc.Get("ui.orders.status.ready") : late ? Loc.Get("ui.orders.status.late") : Loc.Get("ui.orders.status.making");
            var l = Sub(Loc.Get("ui.orders.order.line2", due, st));
            if (late) l.AddToClassList("row-warn");
            row.Add(l);
            if (groups < 2) return row;
            var buttons = new VisualElement();
            buttons.AddToClassList("row-buttons");
            int id = firstId;
            var up = Btn("ui.orders.up", () => _sim.Enqueue(new MoveOrderCommand(id, -1)));
            up.SetEnabled(rank > 0);
            buttons.Add(up);
            var down = Btn("ui.orders.down", () => _sim.Enqueue(new MoveOrderCommand(id, 1)));
            down.SetEnabled(rank < groups - 1);
            buttons.Add(down);
            row.Add(buttons);
            return row;
        }

        static Button Btn(string key, Action onClick)
        {
            var b = new Button(onClick) { text = Loc.Get(key) };
            b.AddToClassList("hud-btn");
            return b;
        }

        string RetailerName(string id)
        {
            var r = _sim.Data.Retail.Retailer(id);
            return r != null ? Loc.Get(r.NameKey) : id;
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
