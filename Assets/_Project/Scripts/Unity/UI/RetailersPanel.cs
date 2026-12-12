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
    /// 거래처 탭 (M4, docs/specs/M4.md 6장): HUD의 "거래처" 버튼으로 연다. 가구점마다 이름, 관계 단계와 막대, 매출, 끝낸 주문,
    /// 납기 지킴률, 최근 주문, 주문 경향, 경리 실장 최근 코멘트. 잠긴 가구점은 여는 조건. 상태가 바뀔 때만 다시 그린다.
    /// </summary>
    public sealed class RetailersPanel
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

        /// <summary>HUD의 모델 버튼 뒤에 버튼을 붙이고 오른쪽 패널을 만든다 (처음에는 닫힘).</summary>
        public RetailersPanel(UIRoot ui, Simulation sim, VisualElement hud)
        {
            _sim = sim;
            _toggle = new Button { name = "retailers-btn", text = Loc.Get("ui.hud.retailers") };
            _toggle.AddToClassList("hud-btn");
            _toggle.clicked += () => SetVisible(!Visible);
            var models = hud.Q("models-btn");
            hud.Insert(models != null ? hud.IndexOf(models) + 1 : hud.childCount, _toggle);

            _panel = new VisualElement { name = "retailers-panel" };
            _panel.AddToClassList("side-panel");
            _panel.Add(Text(Loc.Get("ui.retailers.title"), "panel-title"));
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

        /// <summary>가구점 상태가 바뀌었으면 다시 그린다.</summary>
        public void Refresh()
        {
            if (!Visible) return;
            var s = _sim.State;
            _sb.Clear();
            _sb.Append(RetailSystem.Month(s, _sim.Data)).Append('|').Append(s.OrdersDone);
            foreach (var r in s.Retailers)
                _sb.Append('|').Append(r.Open).Append((int)Math.Round(r.Relation)).Append(',').Append(r.PausedUntil).Append(',').Append(r.Done)
                    .Append(',').Append(r.LastOrderDay).Append(',').Append(r.CommentKey);
            string sig = _sb.ToString();
            if (sig == _sig) return;
            _sig = sig;
            _list.Clear();
            foreach (var r in s.Retailers) if (r.Open) _list.Add(RetailerRow(r));
            bool header = false;
            foreach (var r in s.Retailers)
            {
                if (r.Open) continue;
                if (!header) { _list.Add(Text(Loc.Get("ui.retailers.locked_section"), "panel-section")); header = true; }
                _list.Add(LockedRow(r));
            }
        }

        VisualElement RetailerRow(RetailerState r)
        {
            var s = _sim.State;
            var d = _sim.Data;
            var def = d.Retail.Retailer(r.RetailerId);
            var rules = d.Retail.Rules;
            int stage = rules.StageOf(r.Relation);
            var row = Row();
            // 한 줄: 이름 · 관계 단계 + 막대 (0~100). M3 0부: 줄 수를 줄여 잠긴 가구점까지 한 화면에
            var rel = new VisualElement();
            rel.AddToClassList("chip-line");
            rel.Add(Text(Loc.Get(def.NameKey), "row-text", "chip-name"));
            var stageLabel = Text(Loc.Get("ui.retailers.stage", Loc.Get(rules.Stages[stage].NameKey)), "row-sub", "chip-name");
            rel.Add(stageLabel);
            var bar = new VisualElement();
            bar.AddToClassList("relation-bar");
            var fill = new VisualElement();
            fill.AddToClassList("relation-fill");
            fill.style.width = Length.Percent((float)Math.Max(0, Math.Min(100, r.Relation)));
            if (stage == 0) fill.AddToClassList("relation-fill--low");
            bar.Add(fill);
            rel.Add(bar);
            row.Add(rel);
            if (r.PausedUntil >= 0) row.Add(Text(Loc.Get("ui.retailers.paused", Math.Max(1, (int)Math.Ceiling(r.PausedUntil - s.TotalDays))), "row-sub", "row-warn"));
            int rate = r.Done > 0 ? (int)Math.Round(100.0 * r.OnTime / r.Done) : 100;
            var record = Text(Loc.Get("ui.retailers.record", Money(r.Revenue), r.Done, rate), "row-sub");
            if (r.Done > 0 && rate < 80) record.AddToClassList("row-warn");
            row.Add(record);
            // 한 줄: 최근 주문(색 칩) · 주문 경향
            var st = rules.Stages[stage];
            string trendKey = st.Interval < 1 - 1e-9 ? "ui.retailers.trend.often" : st.Interval > 1 + 1e-9 ? "ui.retailers.trend.rare" : "ui.retailers.trend.normal";
            string trend = Loc.Get(trendKey, def.Qty.Min + st.QtyBonus, def.Qty.Max + st.QtyBonus);
            var last = ModelChip.Line();
            if (r.LastOrderDay < 0 || r.LastOrderModel == null) last.Add(Text(Loc.Get("ui.join", Loc.Get("ui.retailers.no_order"), trend), "row-sub", "chip-name"));
            else
            {
                var p = d.Product(r.LastOrderModel);
                string order = Loc.Get("ui.retailers.last_order", p != null ? Loc.Get(p.NameKey) : r.LastOrderModel, r.LastOrderQty);
                ModelChip.Add(last, d, r.LastOrderModel, Loc.Get("ui.join", order, trend), "row-sub");
            }
            row.Add(last);
            if (!string.IsNullOrEmpty(r.CommentKey))
            {
                var c = Text(Loc.Get("ui.retailers.comment", Loc.Get(r.CommentKey)), "row-sub", "clerk-line");
                if (r.CommentKey == "clerk.retailer.late") c.AddToClassList("row-warn");
                row.Add(c);
            }
            return row;
        }

        VisualElement LockedRow(RetailerState r)
        {
            var s = _sim.State;
            var def = _sim.Data.Retail.Retailer(r.RetailerId);
            var row = Row();
            string when = def.UnlockMonth > 1
                ? Loc.Get("ui.retailers.locked_when", def.UnlockMonth, def.UnlockOrders, Math.Min(s.OrdersDone, def.UnlockOrders))
                : Loc.Get("ui.retailers.locked_orders", def.UnlockOrders, Math.Min(s.OrdersDone, def.UnlockOrders));
            row.Add(Text(Loc.Get("ui.join", Loc.Get(def.NameKey), when), "row-sub")); // 잠긴 가구점은 한 줄
            return row;
        }

        string Money(long v) => MoneyFormat.Format(v, _sim.Data.Config.CurrencySymbolKey);

        static VisualElement Row()
        {
            var v = new VisualElement();
            v.AddToClassList("panel-row");
            return v;
        }

        static Label Text(string text, params string[] classes)
        {
            var l = new Label(text);
            foreach (var c in classes) l.AddToClassList(c);
            return l;
        }
    }
}
