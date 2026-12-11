using System;
using System.Text;
using SofaSoGood.Core.Data;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Sim;
using SofaSoGood.Core.Systems;
using SofaSoGood.Unity.Localization;
using UnityEngine.UIElements;

namespace SofaSoGood.Unity.UI
{
    /// <summary>
    /// 모델 패널 (M2): HUD의 "모델" 버튼으로 연다. 위는 자사 모델(재고·목표 재고·출시·단종)과 묶인 자재비, 아래는 매장(관계도·최근 주문).
    /// 사업이 열리기 전에는 여는 조건을 보여 준다. 상태가 바뀔 때만 다시 그린다.
    /// </summary>
    public sealed class ModelsPanel
    {
        readonly Simulation _sim;
        readonly VisualElement _panel;
        readonly VisualElement _list;
        readonly Button _toggle;
        readonly StringBuilder _sb = new StringBuilder(256);
        string _sig;

        /// <summary>패널이 열려 있는지.</summary>
        public bool Visible { get; private set; }

        /// <summary>패널을 열 때 (다른 오른쪽 패널을 닫는 데 쓴다).</summary>
        public event Action Opened;

        /// <summary>HUD의 주문 버튼 뒤에 버튼을 붙이고 오른쪽 패널을 만든다 (처음에는 닫힘).</summary>
        public ModelsPanel(UIRoot ui, Simulation sim, VisualElement hud)
        {
            _sim = sim;
            _toggle = new Button { name = "models-btn", text = Loc.Get("ui.hud.models") };
            _toggle.AddToClassList("hud-btn");
            _toggle.clicked += () => SetVisible(!Visible);
            var orders = hud.Q("orders-btn");
            hud.Insert(orders != null ? hud.IndexOf(orders) + 1 : hud.childCount, _toggle);

            _panel = new VisualElement { name = "models-panel" };
            _panel.AddToClassList("side-panel");
            _panel.Add(Text(Loc.Get("ui.models.title"), "panel-title"));
            var scroll = new ScrollView(ScrollViewMode.Vertical) { horizontalScrollerVisibility = ScrollerVisibility.Hidden };
            scroll.style.flexShrink = 1;
            _panel.Add(scroll);
            _list = new VisualElement();
            scroll.Add(_list);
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

        /// <summary>모델·매장 상태가 바뀌었으면 다시 그린다.</summary>
        public void Refresh()
        {
            if (!Visible) return;
            var s = _sim.State;
            _sb.Clear();
            _sb.Append((int)Math.Floor(s.TotalDays + 1e-9)).Append(s.OwnModelsOpen).Append(s.OwnSold).Append('|').Append(s.DeliveredSubcontract).Append('|').Append(s.MonthMaterials);
            foreach (var m in s.Models)
                _sb.Append('|').Append(m.Unlocked).Append(m.Slot).Append(m.Retiring).Append(m.ManualTarget).Append(',').Append(Stock.Free(s, m.ModelId)).Append(',').Append(Stock.Making(s, m.ModelId)).Append(',').Append(Stock.InHouse(s, m.ModelId));
            foreach (var r in s.Retailers) _sb.Append('|').Append(r.Open).Append(r.Relation).Append(',').Append(r.PausedUntil);
            foreach (var o in s.Orders) if (o.Kind == OrderKind.Retail) _sb.Append('|').Append(o.Id).Append((int)o.State);
            string sig = _sb.ToString();
            if (sig == _sig) return;
            _sig = sig;
            Rebuild();
        }

        void Rebuild()
        {
            var s = _sim.State;
            var d = _sim.Data;
            _list.Clear();
            if (!s.OwnModelsOpen)
            {
                var u = d.Business.Unlock;
                _list.Add(Text(Loc.Get("ui.models.locked", u.DeliveredSubcontract, Money(u.Cash)), "row-text"));
                _list.Add(Text(Loc.Get("ui.models.locked.progress", s.DeliveredSubcontract, u.DeliveredSubcontract), "row-sub"));
                return;
            }
            long tied = 0;
            int used = 0;
            foreach (var m in s.Models)
            {
                tied += Stock.TiedUp(s, d, m.ModelId);
                if (m.Slot >= 0) used++;
            }
            _list.Add(Text(Loc.Get("ui.models.tied", Money(tied), Money(s.MonthMaterials)), "row-text"));
            _list.Add(Text(Loc.Get("ui.models.lineup", used, Stock.Slots(d, s.FactoryId)), "panel-section"));
            foreach (var m in s.Models) _list.Add(ModelRow(m));
            _list.Add(Text(Loc.Get("ui.models.retailers"), "panel-section"));
            foreach (var r in s.Retailers) _list.Add(RetailerRow(r));
        }

        VisualElement ModelRow(ModelState m)
        {
            var s = _sim.State;
            var d = _sim.Data;
            string id = m.ModelId;
            var def = d.Business.Model(id);
            var row = Row();
            if (!m.Unlocked)
            {
                row.Add(Text(Loc.Get("ui.models.model.locked", Loc.Get(def.NameKey), def.UnlockSold, s.OwnSold), "row-sub"));
                return row;
            }
            string price = Loc.Get("ui.models.model.price", Money(Stock.Price(d, m)), Money(def.MaterialCost), (int)Math.Round(m.Freshness * 100));
            if (m.Slot < 0)
            {
                row.Add(Text(Loc.Get(def.NameKey), "row-text"));
                row.Add(Text(price, "row-sub"));
                var launch = Btn("ui.models.launch", () => _sim.Enqueue(new LaunchModelCommand(id)));
                launch.SetEnabled(Stock.FreeSlot(s, d) >= 0);
                row.Add(Buttons(launch));
                return row;
            }
            int target = Stock.Target(s, d, m);
            string key = m.Retiring ? "ui.models.model.retiring" : m.ManualTarget >= 0 ? "ui.models.model.manual" : "ui.models.model.auto";
            row.Add(Text(Loc.Get(key, Loc.Get(def.NameKey), Stock.Free(s, id), target), "row-text"));
            int backlog = Stock.Backlog(s, id, out _);
            if (backlog > 0) row.Add(Text(Loc.Get("ui.models.model.short", backlog), "row-sub", "row-warn"));
            row.Add(Text(price, "row-sub"));
            row.Add(Text(Loc.Get("ui.models.model.tied", Stock.Making(s, id), Money(Stock.TiedUp(s, d, id)), m.Sold), "row-sub"));
            if (m.Retiring)
            {
                row.Add(Buttons(Btn("ui.models.unretire", () => _sim.Enqueue(new LaunchModelCommand(id)))));
                return row;
            }
            var minus = Btn("ui.models.target.minus", () => _sim.Enqueue(new SetTargetStockCommand(id, target - 1)));
            minus.SetEnabled(target > 0);
            var plus = Btn("ui.models.target.plus", () => _sim.Enqueue(new SetTargetStockCommand(id, target + 1)));
            plus.SetEnabled(target < d.Business.Stock.MaxPerModel);
            var auto = Btn("ui.models.target.auto", () => _sim.Enqueue(new SetTargetStockCommand(id, -1)));
            auto.SetEnabled(m.ManualTarget >= 0);
            row.Add(Buttons(minus, plus, auto, Btn("ui.models.retire", () => _sim.Enqueue(new RetireModelCommand(id)))));
            return row;
        }

        VisualElement RetailerRow(RetailerState r)
        {
            var s = _sim.State;
            var def = _sim.Data.Retail.Retailer(r.RetailerId);
            var row = Row();
            if (!r.Open)
            {
                row.Add(Text(Loc.Get("ui.models.retailer.locked", def.UnlockSold, s.OwnSold), "row-sub"));
                return row;
            }
            row.Add(Text(Loc.Get("ui.models.retailer.line1", Loc.Get(def.NameKey), (int)Math.Round(r.Relation), r.Sold), "row-text"));
            if (r.PausedUntil >= 0) row.Add(Text(Loc.Get("ui.models.retailer.paused", Math.Max(1, (int)Math.Ceiling(r.PausedUntil - s.TotalDays))), "row-sub", "row-warn"));
            Order last = null;
            foreach (var o in s.Orders) if (o.Kind == OrderKind.Retail && o.ClientId == r.RetailerId) last = o;
            if (last == null)
            {
                row.Add(Text(Loc.Get("ui.models.retailer.none"), "row-sub"));
                return row;
            }
            int today = (int)Math.Floor(s.TotalDays + 1e-9);
            string product = Loc.Get(_sim.Data.Product(last.ProductId).NameKey);
            if (last.State == OrderState.Done) row.Add(Text(Loc.Get("ui.models.retailer.done", product, last.Qty), "row-sub"));
            else if (last.State == OrderState.Late || last.PickupDay < today) row.Add(Text(Loc.Get("ui.models.retailer.late", product, last.Qty), "row-sub", "row-warn"));
            else row.Add(Text(Loc.Get("ui.models.retailer.open", product, last.Qty, last.PickupDay - today), "row-sub"));
            return row;
        }

        string Money(long v) => MoneyFormat.Format(v, _sim.Data.Config.CurrencySymbolKey);

        static VisualElement Row()
        {
            var v = new VisualElement();
            v.AddToClassList("panel-row");
            return v;
        }

        static VisualElement Buttons(params Button[] buttons)
        {
            var v = new VisualElement();
            v.AddToClassList("row-buttons");
            foreach (var b in buttons) v.Add(b);
            return v;
        }

        static Button Btn(string key, Action onClick)
        {
            var b = new Button(onClick) { text = Loc.Get(key) };
            b.AddToClassList("hud-btn");
            return b;
        }

        static Label Text(string text, params string[] classes)
        {
            var l = new Label(text);
            foreach (var c in classes) l.AddToClassList(c);
            return l;
        }
    }
}
