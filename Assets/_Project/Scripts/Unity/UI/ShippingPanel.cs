using System.Collections.Generic;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Sim;
using SofaSoGood.Unity.Localization;
using SofaSoGood.Unity.View;
using UnityEngine.UIElements;

namespace SofaSoGood.Unity.UI
{
    /// <summary>
    /// 물류 담당 초상 (M1.5R.7): HUD 아래 왼쪽 48×48 칸에 직원 색 원 + 이름(없으면 "비어 있음").
    /// 누르면 직원 목록 팝업(이름 · 현재 담당)이 뜨고, 고르면 AssignWorker(id, "logistics")을 넣는다.
    /// 글자는 담당자가 바뀔 때만 다시 쓴다.
    /// </summary>
    public sealed class ShippingPanel
    {
        readonly Simulation _sim;
        readonly VisualElement _portrait;
        readonly VisualElement _dot;
        readonly Label _name;
        readonly VisualElement _popup;
        readonly VisualElement _list;
        readonly List<Button> _rows = new List<Button>();
        int _shownId = -2;
        string _shownName;

        /// <summary>초상 칸.</summary>
        public VisualElement Portrait => _portrait;

        /// <summary>팝업이 열려 있는지.</summary>
        public bool IsOpen => _popup.style.display == DisplayStyle.Flex;

        /// <summary>UI 루트에 초상과 (숨긴) 팝업을 붙인다.</summary>
        public ShippingPanel(UIRoot ui, Simulation sim)
        {
            _sim = sim;
            _portrait = new VisualElement { name = "shipping-portrait" };
            _portrait.AddToClassList("shipping-portrait");
            var title = new Label(Loc.Get("ui.logistics.title"));
            title.AddToClassList("shipping-portrait__title");
            _dot = new VisualElement();
            _dot.AddToClassList("shipping-portrait__dot");
            _name = new Label();
            _name.AddToClassList("shipping-portrait__name");
            _portrait.Add(title);
            _portrait.Add(_dot);
            _portrait.Add(_name);
            _portrait.RegisterCallback<ClickEvent>(_ => Toggle());
            ui.Root.Add(_portrait);

            _popup = new VisualElement { name = "shipping-popup" };
            _popup.AddToClassList("popup");
            _popup.AddToClassList("shipping-popup");
            var head = new Label(Loc.Get("ui.logistics.pick_title"));
            head.AddToClassList("popup__title");
            _popup.Add(head);
            _list = new VisualElement();
            _popup.Add(_list);
            var close = new Button(Close) { text = Loc.Get("ui.common.close") };
            close.AddToClassList("hud-btn");
            close.AddToClassList("popup__close");
            _popup.Add(close);
            _popup.style.display = DisplayStyle.None;
            ui.Root.Add(_popup);
        }

        /// <summary>팝업을 연다 (직원 목록을 지금 상태로 다시 만든다).</summary>
        public void Open()
        {
            RebuildList();
            _popup.style.display = DisplayStyle.Flex;
        }

        /// <summary>팝업을 닫는다.</summary>
        public void Close() => _popup.style.display = DisplayStyle.None;

        void Toggle()
        {
            if (IsOpen) Close();
            else Open();
        }

        void RebuildList()
        {
            var workers = _sim.State.Workers;
            while (_rows.Count < workers.Count)
            {
                var b = new Button();
                b.AddToClassList("popup__row");
                int index = _rows.Count;
                b.clicked += () => Pick(index);
                _rows.Add(b);
                _list.Add(b);
            }
            for (int i = 0; i < _rows.Count; i++)
            {
                bool on = i < workers.Count;
                _rows[i].style.display = on ? DisplayStyle.Flex : DisplayStyle.None;
                if (!on) continue;
                var w = workers[i];
                _rows[i].text = Loc.Get("ui.worker.label", w.Name, WorkerView.AssignmentName(_sim, w.Assignment));
                _rows[i].EnableInClassList("popup__row--current", w.Assignment == Worker.LogisticsAssignment);
            }
        }

        void Pick(int index)
        {
            var workers = _sim.State.Workers;
            if (index < workers.Count) _sim.Enqueue(new AssignWorkerCommand(workers[index].Id, Worker.LogisticsAssignment));
            Close();
        }

        /// <summary>매 프레임: 담당자 색을 맞추고, 담당자가 바뀌었을 때만 이름을 다시 쓴다.</summary>
        public void Refresh()
        {
            Worker cur = null;
            foreach (var w in _sim.State.Workers)
                if (w.Assignment == Worker.LogisticsAssignment) { cur = w; break; }
            int id = cur?.Id ?? -1;
            if (id != _shownId || (cur != null && cur.Name != _shownName))
            {
                _shownId = id;
                _shownName = cur?.Name;
                _name.text = cur != null ? cur.Name : Loc.Get("ui.logistics.empty");
                _dot.EnableInClassList("shipping-portrait__dot--empty", cur == null);
                if (IsOpen) RebuildList();
            }
            if (cur != null) _dot.style.backgroundColor = WorkerView.ColorFor(cur);
            else _dot.style.backgroundColor = StyleKeyword.Null;
        }
    }
}
