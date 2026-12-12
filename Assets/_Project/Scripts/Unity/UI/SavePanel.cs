using System;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Sim;
using SofaSoGood.Unity.Bootstrap;
using SofaSoGood.Unity.Localization;
using UnityEngine.UIElements;

namespace SofaSoGood.Unity.UI
{
    /// <summary>
    /// 저장·불러오기 창 (M1.10, SPEC 7.9·9장): HUD "저장" 버튼으로 연다. 자동 저장(불러오기만) + 수동 슬롯 3개(저장·불러오기).
    /// 슬롯마다 회사명·날짜·현금을 보여 준다. 불러오기는 한 번 더 눌러야 한다 (지금 진행이 사라지므로). 떠 있는 동안 일시정지.
    /// </summary>
    public sealed class SavePanel
    {
        readonly Simulation _sim;
        readonly Action<SaveFile> _load;
        readonly VisualElement _backdrop;
        readonly VisualElement _rows;
        readonly Button _toggle;
        string _confirmSlot;
        int _resumeSpeed = -1;

        /// <summary>창이 떠 있는지.</summary>
        public bool Visible => _backdrop.style.display == DisplayStyle.Flex;

        /// <summary>HUD에 버튼을 붙이고 숨긴 창을 만든다. load는 불러온 세이브로 게임을 다시 시작하는 함수.</summary>
        public SavePanel(UIRoot ui, Simulation sim, VisualElement hud, Action<SaveFile> load)
        {
            _sim = sim;
            _load = load;
            _toggle = new Button { name = "save-btn", text = Loc.Get("ui.hud.save") };
            _toggle.AddToClassList("hud-btn");
            _toggle.clicked += () => { if (Visible) Close(); else Open(); };
            var after = hud.Q("workers-btn") ?? hud.Q("orders-btn");
            hud.Insert(after != null ? hud.IndexOf(after) + 1 : hud.childCount, _toggle);

            _backdrop = new VisualElement { name = "save-panel" };
            _backdrop.AddToClassList("popup-backdrop");
            var box = new VisualElement();
            box.AddToClassList("popup");
            box.AddToClassList("popup--wide");
            var title = new Label(Loc.Get("ui.save.title"));
            title.AddToClassList("panel-title");
            box.Add(title);
            _rows = new VisualElement();
            box.Add(_rows);
            var close = new Button(Close) { text = Loc.Get("ui.save.close") };
            close.AddToClassList("hud-btn");
            close.AddToClassList("popup-ok");
            box.Add(close);
            _backdrop.Add(box);
            _backdrop.style.display = DisplayStyle.None;
            ui.Root.Add(_backdrop);
        }

        /// <summary>창을 열고 일시정지한다.</summary>
        public void Open()
        {
            if (!Visible) _resumeSpeed = _sim.State.SpeedIndex;
            _confirmSlot = null;
            _backdrop.style.display = DisplayStyle.Flex;
            _toggle.EnableInClassList("hud-btn--active", true);
            _sim.Enqueue(new SetSpeedCommand(0));
            Rebuild();
        }

        /// <summary>닫고 원래 배속으로 돌아간다.</summary>
        public void Close()
        {
            if (!Visible) return;
            _backdrop.style.display = DisplayStyle.None;
            _toggle.EnableInClassList("hud-btn--active", false);
            if (_resumeSpeed > 0) _sim.Enqueue(new SetSpeedCommand(_resumeSpeed));
            _resumeSpeed = -1;
        }

        void Rebuild()
        {
            _rows.Clear();
            AddSlot(SaveService.AutoSlot, Loc.Get("ui.save.auto"), false);
            for (int n = 1; n <= SaveService.ManualSlots; n++) AddSlot(SaveService.Manual(n), Loc.Get("ui.save.slot", n), true);
        }

        void AddSlot(string slot, string name, bool canSave)
        {
            var file = SaveService.Load(slot, out bool incompatible);
            var row = new VisualElement();
            row.AddToClassList("panel-row");
            var head = new Label(name);
            head.AddToClassList("row-text");
            row.Add(head);
            var sub = new Label(file != null ? Describe(file) : Loc.Get(incompatible ? "ui.save.incompatible" : "ui.save.empty"));
            sub.AddToClassList("row-sub");
            if (incompatible) sub.AddToClassList("row-warn");
            row.Add(sub);
            var buttons = new VisualElement();
            buttons.AddToClassList("row-buttons");
            if (canSave)
            {
                var save = new Button(() =>
                {
                    bool ok = SaveService.Save(slot, _sim.State);
                    Rebuild();
                    Toast?.Invoke(Loc.Get(ok ? "notice.saved" : "notice.save_failed", name));
                }) { text = Loc.Get("ui.save.save") };
                save.AddToClassList("hud-btn");
                buttons.Add(save);
            }
            if (file != null)
            {
                bool confirm = _confirmSlot == slot;
                var load = new Button(() =>
                {
                    if (_confirmSlot != slot) { _confirmSlot = slot; Rebuild(); return; }
                    _load(file);
                }) { text = Loc.Get(confirm ? "ui.save.load_confirm" : "ui.save.load") };
                load.AddToClassList("hud-btn");
                if (confirm) load.AddToClassList("hud-btn--active");
                buttons.Add(load);
            }
            row.Add(buttons);
            _rows.Add(row);
        }

        /// <summary>저장 결과 토스트를 띄울 함수 (Boot가 넣는다).</summary>
        public Action<string> Toast;

        string Describe(SaveFile f)
        {
            var date = Calendar.FromTotalDays(_sim.Data.Config, f.SavedAtGameDay);
            string sym = _sim.Data.Config.CurrencySymbolKey;
            return Loc.Get("ui.save.info", f.State.CompanyName, Loc.Get("ui.hud.date", date.Year, date.Month, date.Week), MoneyFormat.Format(f.State.Cash, sym), f.State.Workers.Count);
        }
    }
}
