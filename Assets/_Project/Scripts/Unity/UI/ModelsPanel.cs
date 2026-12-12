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
    /// 모델 패널 (M2R): HUD의 "모델" 버튼으로 연다. 위는 자사 모델(재고와 기본 보유량 하나), 아래는 거래처 가구점(관계도·최근 주문).
    /// 잠긴 모델·가구점은 여는 조건(주문 완료 수)을 보여 준다. 상태가 바뀔 때만 다시 그린다.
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
            _sb.Append(Stock.Week(s, _sim.Data)).Append('|').Append(s.OrdersDone);
            foreach (var m in s.Models)
                _sb.Append('|').Append(m.Unlocked).Append(m.Slot).Append(',').Append(m.BaseStock).Append(',').Append(Stock.Free(s, m.ModelId));
            foreach (var r in s.Retailers) _sb.Append('|').Append(r.Open).Append((int)Math.Round(r.Relation)).Append(',').Append(r.PausedUntil);
            foreach (var o in s.Orders) if (o.Kind == OrderKind.Retail) _sb.Append('|').Append(o.Id).Append((int)o.State);
            string sig = _sb.ToString();
            if (sig == _sig) return;
            _sig = sig;
            Rebuild();
        }

        void Rebuild()
        {
            var s = _sim.State;
            _list.Clear();
            _list.Add(Text(Loc.Get("ui.models.section"), "panel-section"));
            foreach (var m in s.Models) _list.Add(ModelRow(m));
            _list.Add(Text(Loc.Get("ui.models.retailers"), "panel-section"));
            foreach (var r in s.Retailers) _list.Add(RetailerRow(r));
        }

        // 모델마다: 이름·출고가, 재고, 기본 보유량 −/+ (M2R: 묶인 자재비·자동 추천·자동 켜기는 없다. 자재는 필요한 만큼 자동으로 산다)
        VisualElement ModelRow(ModelState m)
        {
            var s = _sim.State;
            var d = _sim.Data;
            string id = m.ModelId;
            var def = d.Business.Model(id);
            var row = Row();
            if (!m.Unlocked || m.Slot < 0)
            {
                var lockedLine = ModelChip.Line();
                ModelChip.Add(lockedLine, d, id, Loc.Get("ui.models.model.locked", Loc.Get(def.NameKey), def.UnlockOrders, Math.Min(s.OrdersDone, def.UnlockOrders)), "row-sub");
                row.Add(lockedLine);
                return row;
            }
            var line = ModelChip.Line();
            ModelChip.Add(line, d, id, Loc.Get("ui.models.model.line1", Loc.Get(def.NameKey), Money(Stock.Price(d, m))), "row-text");
            row.Add(line);
            row.Add(Text(Loc.Get("ui.models.model.stock", Stock.Free(s, id), m.BaseStock), "row-sub"));
            var minus = Btn("ui.models.base.minus", () => _sim.Enqueue(new SetBaseStockCommand(id, m.BaseStock - 1)));
            minus.SetEnabled(m.BaseStock > 0);
            var plus = Btn("ui.models.base.plus", () => _sim.Enqueue(new SetBaseStockCommand(id, m.BaseStock + 1)));
            plus.SetEnabled(m.BaseStock < d.Business.Stock.MaxPerModel);
            row.Add(Buttons(minus, plus));
            return row;
        }

        VisualElement RetailerRow(RetailerState r)
        {
            var s = _sim.State;
            var d = _sim.Data;
            var def = d.Retail.Retailer(r.RetailerId);
            var row = Row();
            if (!r.Open)
            {
                row.Add(Text(Loc.Get("ui.models.retailer.locked", def.UnlockOrders, Math.Min(s.OrdersDone, def.UnlockOrders)), "row-sub"));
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
            string product = Loc.Get(d.Product(last.ProductId).NameKey);
            int weeks = Stock.WeeksLeft(s, d, last);
            if (last.State == OrderState.Done) row.Add(Text(Loc.Get("ui.models.retailer.done", product, last.Qty), "row-sub"));
            else if (last.State == OrderState.Late || weeks < 0) row.Add(Text(Loc.Get("ui.models.retailer.late", product, last.Qty), "row-sub", "row-warn"));
            else row.Add(Text(Loc.Get("ui.models.retailer.open", product, last.Qty, weeks), "row-sub"));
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
