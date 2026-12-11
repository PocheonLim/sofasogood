using SofaSoGood.Core.Model;
using SofaSoGood.Core.Sim;
using SofaSoGood.Unity.Localization;
using UnityEngine.UIElements;

namespace SofaSoGood.Unity.UI
{
    /// <summary>
    /// 월말 정산 팝업 (M1.7, SPEC 7.6·9장): 수입·지출 표, 경리 실장 한 줄, 확인 버튼. 떠 있는 동안 일시정지하고, 확인하면 원래 배속으로 돌아간다.
    /// </summary>
    public sealed class SettlementPopup
    {
        readonly Simulation _sim;
        readonly VisualElement _backdrop;
        readonly Label _title;
        readonly VisualElement _table;
        readonly Label _clerk;
        int _resumeSpeed = -1;

        /// <summary>팝업이 떠 있는지.</summary>
        public bool Visible => _backdrop.style.display == DisplayStyle.Flex;

        /// <summary>숨긴 채로 만든다.</summary>
        public SettlementPopup(UIRoot ui, Simulation sim)
        {
            _sim = sim;
            _backdrop = new VisualElement { name = "settlement" };
            _backdrop.AddToClassList("popup-backdrop");
            var box = new VisualElement();
            box.AddToClassList("popup");
            _title = new Label();
            _title.AddToClassList("panel-title");
            box.Add(_title);
            _table = new VisualElement();
            box.Add(_table);
            _clerk = new Label();
            _clerk.AddToClassList("popup-clerk");
            box.Add(_clerk);
            var ok = new Button(Close) { text = Loc.Get("ui.settlement.ok") };
            ok.AddToClassList("hud-btn");
            ok.AddToClassList("popup-ok");
            box.Add(ok);
            _backdrop.Add(box);
            _backdrop.style.display = DisplayStyle.None;
            ui.Root.Add(_backdrop);
        }

        /// <summary>정산 결과를 띄우고 일시정지한다.</summary>
        public void Show(MonthReport r)
        {
            string sym = _sim.Data.Config.CurrencySymbolKey;
            _title.text = Loc.Get("ui.settlement.title", r.Year, r.Month);
            _table.Clear();
            AddRow("ui.settlement.revenue", MoneyFormat.Format(r.Revenue, sym), false);
            if (r.OwnRevenue != 0) AddRow("ui.settlement.own_revenue", MoneyFormat.Format(r.OwnRevenue, sym), false);
            if (r.Materials != 0) AddRow("ui.settlement.materials", MoneyFormat.Format(-r.Materials, sym), false);
            AddRow("ui.settlement.salaries", MoneyFormat.Format(-r.Salaries, sym), false);
            AddRow("ui.settlement.rent", MoneyFormat.Format(-r.Rent, sym), false);
            if (r.Repairs != 0) AddRow("ui.settlement.repairs", MoneyFormat.Format(-r.Repairs, sym), false);
            if (r.Severance != 0) AddRow("ui.settlement.severance", MoneyFormat.Format(-r.Severance, sym), false);
            AddRow("ui.settlement.profit", MoneyFormat.Format(r.Profit, sym), true, r.Profit < 0);
            AddRow("ui.settlement.cash", MoneyFormat.Format(r.CashEnd, sym), true, r.CashEnd < 0);
            _clerk.text = Loc.Get("ui.settlement.clerk", Loc.Get(r.ClerkKey));
            if (!Visible) _resumeSpeed = _sim.State.SpeedIndex;
            _backdrop.style.display = DisplayStyle.Flex;
            _sim.Enqueue(new SetSpeedCommand(0));
        }

        void AddRow(string key, string value, bool strong, bool negative = false)
        {
            var row = new VisualElement();
            row.AddToClassList("popup-row");
            if (strong) row.AddToClassList("popup-row--total");
            var k = new Label(Loc.Get(key));
            k.AddToClassList("row-text");
            var v = new Label(value);
            v.AddToClassList("row-text");
            v.AddToClassList("popup-value");
            if (negative) v.AddToClassList("row-warn");
            row.Add(k);
            row.Add(v);
            _table.Add(row);
        }

        /// <summary>닫고 원래 배속으로 돌아간다.</summary>
        public void Close()
        {
            if (!Visible) return;
            _backdrop.style.display = DisplayStyle.None;
            if (_resumeSpeed > 0) _sim.Enqueue(new SetSpeedCommand(_resumeSpeed));
            _resumeSpeed = -1;
        }
    }
}
