using System.Collections.Generic;
using SofaSoGood.Core.Sim;
using SofaSoGood.Unity.Localization;
using UnityEngine.UIElements;

namespace SofaSoGood.Unity.UI
{
    /// <summary>경리 실장의 큰 소식 팝업 (M2: 자사 모델 해금). 떠 있는 동안 일시정지한다. 여러 개면 차례로 띄운다.</summary>
    public sealed class NoticePopup
    {
        readonly Simulation _sim;
        readonly VisualElement _backdrop;
        readonly Label _title;
        readonly Label _clerk;
        readonly Queue<string[]> _queue = new Queue<string[]>();
        int _resumeSpeed = -1;

        /// <summary>팝업이 떠 있는지.</summary>
        public bool Visible => _backdrop.style.display == DisplayStyle.Flex;

        /// <summary>숨긴 채로 만든다.</summary>
        public NoticePopup(UIRoot ui, Simulation sim)
        {
            _sim = sim;
            _backdrop = new VisualElement { name = "notice-popup" };
            _backdrop.AddToClassList("popup-backdrop");
            var box = new VisualElement();
            box.AddToClassList("popup");
            _title = new Label();
            _title.AddToClassList("panel-title");
            box.Add(_title);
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

        /// <summary>띄울 소식을 줄에 세운다 (이미 만든 문구).</summary>
        public void Enqueue(string title, string text) => _queue.Enqueue(new[] { title, Loc.Get("ui.settlement.clerk", text) });

        /// <summary>매 프레임: 기다리는 소식이 있고 다른 팝업이 없으면 띄우고 일시정지한다.</summary>
        public void Refresh(bool otherPopup)
        {
            if (Visible || otherPopup || _queue.Count == 0) return;
            var n = _queue.Dequeue();
            _title.text = n[0];
            _clerk.text = n[1];
            _resumeSpeed = _sim.State.SpeedIndex;
            _backdrop.style.display = DisplayStyle.Flex;
            _sim.Enqueue(new SetSpeedCommand(0));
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
