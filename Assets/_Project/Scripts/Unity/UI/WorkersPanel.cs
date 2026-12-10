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
    /// 직원 패널 (M1.9, SPEC 7.8·9장): HUD의 "직원" 버튼으로 연다. 위는 지금 직원(능력치·월급·담당, 해고), 아래는 이번 달 지원자(고용).
    /// 직원 수가 workerCap이면 고용 버튼을 끈다. 마지막 1명은 해고할 수 없다. 상태가 바뀔 때만 다시 그린다.
    /// </summary>
    public sealed class WorkersPanel
    {
        readonly Simulation _sim;
        readonly VisualElement _panel;
        readonly Label _staffHead;
        readonly VisualElement _staff;
        readonly VisualElement _candidates;
        readonly Button _toggle;
        readonly StringBuilder _sb = new StringBuilder(128);
        string _sig;

        /// <summary>패널이 열려 있는지.</summary>
        public bool Visible { get; private set; }

        /// <summary>패널을 열 때 (다른 오른쪽 패널을 닫는 데 쓴다).</summary>
        public event Action Opened;

        /// <summary>HUD의 주문 버튼 뒤에 버튼을 붙이고 오른쪽 패널을 만든다 (처음에는 닫힘).</summary>
        public WorkersPanel(UIRoot ui, Simulation sim, VisualElement hud)
        {
            _sim = sim;
            _toggle = new Button { name = "workers-btn", text = Loc.Get("ui.hud.workers") };
            _toggle.AddToClassList("hud-btn");
            _toggle.clicked += () => SetVisible(!Visible);
            var orders = hud.Q("orders-btn");
            hud.Insert(orders != null ? hud.IndexOf(orders) + 1 : hud.childCount, _toggle);

            _panel = new VisualElement { name = "workers-panel" };
            _panel.AddToClassList("side-panel");
            var title = new Label(Loc.Get("ui.workers.title"));
            title.AddToClassList("panel-title");
            _panel.Add(title);
            _staffHead = new Label();
            _staffHead.AddToClassList("panel-section");
            _panel.Add(_staffHead);
            _staff = new VisualElement();
            _panel.Add(_staff);
            var candHead = new Label(Loc.Get("ui.workers.candidates"));
            candHead.AddToClassList("panel-section");
            _panel.Add(candHead);
            _candidates = new VisualElement();
            _panel.Add(_candidates);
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

        /// <summary>직원·지원자 목록이 바뀌었으면 다시 그린다.</summary>
        public void Refresh()
        {
            if (!Visible) return;
            var s = _sim.State;
            _sb.Clear();
            foreach (var w in s.Workers) _sb.Append(w.Id).Append(':').Append(w.Assignment).Append(':').Append(w.Fired ? 1 : 0).Append(',');
            _sb.Append('|');
            foreach (var c in s.Candidates) _sb.Append(c.Name).Append(',');
            string sig = _sb.ToString();
            if (sig == _sig) return;
            _sig = sig;
            Rebuild();
        }

        void Rebuild()
        {
            var s = _sim.State;
            var d = _sim.Data;
            string sym = d.Config.CurrencySymbolKey;
            int cap = _sim.Factory.WorkerCap;
            _staffHead.text = Loc.Get("ui.workers.staff", s.Workers.Count, cap);
            _staff.Clear();
            bool canFire = FireWorkerCommand.Remaining(s) > 1;
            foreach (var w in s.Workers)
            {
                var row = Row();
                row.Add(Text(Loc.Get("ui.workers.line1", w.Name, AssignmentName(w.Assignment), MoneyFormat.Format(WorkerOps.Salary(w, d.Workers), sym))));
                row.Add(Sub(Stats(w)));
                if (w.Fired)
                {
                    row.Add(Warn(Loc.Get("ui.workers.leaving")));
                }
                else
                {
                    int id = w.Id;
                    var fire = new Button(() => _sim.Enqueue(new FireWorkerCommand(id)))
                    {
                        text = Loc.Get("ui.workers.fire", MoneyFormat.Format(FireWorkerCommand.Severance(w, d.Workers), sym)),
                    };
                    fire.AddToClassList("hud-btn");
                    fire.SetEnabled(canFire);
                    row.Add(Buttons(fire));
                }
                _staff.Add(row);
            }

            _candidates.Clear();
            bool canHire = HireCandidateCommand.CanHire(s, _sim.Factory);
            if (s.Candidates.Count == 0) _candidates.Add(Sub(Loc.Get("ui.workers.no_candidates")));
            for (int i = 0; i < s.Candidates.Count; i++)
            {
                var c = s.Candidates[i];
                var row = Row();
                row.Add(Text(Loc.Get("ui.workers.cand_line1", c.Name, MoneyFormat.Format(WorkerOps.Salary(c, d.Workers), sym))));
                row.Add(Sub(Stats(c)));
                int index = i;
                string name = c.Name;
                var hire = new Button(() => _sim.Enqueue(new HireCandidateCommand(index, name))) { text = Loc.Get("ui.workers.hire") };
                hire.AddToClassList("hud-btn");
                hire.SetEnabled(canHire);
                row.Add(Buttons(hire));
                if (!canHire) row.Add(Warn(Loc.Get("ui.workers.full", cap)));
                _candidates.Add(row);
            }
        }

        static string Stats(Worker w) => Loc.Get("ui.workers.stats", w.Craft, w.Stamina, w.Sense, w.Sales);

        string AssignmentName(string assignment)
        {
            var st = assignment != null ? _sim.State.Station(assignment) : null;
            var p = st != null ? _sim.Data.Process(st.Process) : null;
            return p != null ? Loc.Get(p.NameKey) : Loc.Get("ui.worker.unassigned");
        }

        static VisualElement Row()
        {
            var v = new VisualElement();
            v.AddToClassList("panel-row");
            return v;
        }

        static VisualElement Buttons(Button b)
        {
            var v = new VisualElement();
            v.AddToClassList("row-buttons");
            v.Add(b);
            return v;
        }

        static Label Text(string t) { var l = new Label(t); l.AddToClassList("row-text"); return l; }
        static Label Sub(string t) { var l = new Label(t); l.AddToClassList("row-sub"); return l; }
        static Label Warn(string t) { var l = new Label(t); l.AddToClassList("row-sub"); l.AddToClassList("row-warn"); return l; }
    }
}
