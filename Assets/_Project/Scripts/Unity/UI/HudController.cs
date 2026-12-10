using System.Collections.Generic;
using SofaSoGood.Core.Sim;
using SofaSoGood.Unity.Localization;
using SofaSoGood.Unity.View;
using UnityEngine;
using UnityEngine.UIElements;

namespace SofaSoGood.Unity.UI
{
    /// <summary>상단 HUD: 회사명, 날짜, 현금, 배속 버튼, 줌 버튼 (SPEC 9장). 값이 바뀔 때만 글자를 갱신한다.</summary>
    public sealed class HudController
    {
        /// <summary>Resources 안의 HUD UXML 경로.</summary>
        public const string UxmlPath = "UI/Hud";

        readonly Simulation _sim;
        readonly CameraController _camera;
        readonly Label _company;
        readonly Label _date;
        readonly Label _cash;
        readonly List<Button> _speedButtons = new List<Button>();
        readonly List<int> _speedIndices = new List<int>();

        int _shownDay = -1;
        long _shownCash = long.MinValue;
        int _shownSpeed = -1;
        string _shownCompany;
        readonly Label _notice;
        float _noticeLeft;

        /// <summary>HUD 루트 요소.</summary>
        public VisualElement Root { get; }

        /// <summary>UXML을 불러와 UI 루트에 붙이고 버튼을 연결한다.</summary>
        public HudController(UIRoot ui, Simulation sim, CameraController camera)
        {
            _sim = sim;
            _camera = camera;
            var tree = Resources.Load<VisualTreeAsset>(UxmlPath);
            var container = tree.Instantiate();
            container.pickingMode = PickingMode.Ignore;
            container.style.position = Position.Absolute;
            container.style.left = 0; container.style.right = 0; container.style.top = 0; container.style.bottom = 0;
            ui.Root.Add(container);
            Root = container.Q("hud");
            _company = Root.Q<Label>("company");
            _date = Root.Q<Label>("date");
            _cash = Root.Q<Label>("cash");
            Root.Q("coin-icon").style.display = MoneyFormat.HasCoinIcon ? DisplayStyle.Flex : DisplayStyle.None;

            var cfg = sim.Data.Config;
            var speeds = Root.Q("speeds");
            for (int i = 0; i < cfg.Speeds.Length; i++) AddSpeedButton(speeds, i, cfg.Speeds[i]);
            if (sim.AllowDebug) AddSpeedButton(speeds, SpeedTable.DebugIndex(cfg), cfg.DebugSpeed);

            var zin = Root.Q<Button>("zoom-in");
            var zout = Root.Q<Button>("zoom-out");
            zin.text = Loc.Get("ui.hud.zoom.in");
            zout.text = Loc.Get("ui.hud.zoom.out");
            zin.clicked += () => _camera?.SetZoom(0);
            zout.clicked += () => _camera?.SetZoom(1);

            // 알림 토스트 (Notice 이벤트): 화면 아래 가운데, noticeSeconds 뒤 사라진다
            _notice = new Label { name = "notice", pickingMode = PickingMode.Ignore };
            _notice.style.position = Position.Absolute;
            _notice.style.bottom = 24; _notice.style.left = 0; _notice.style.right = 0;
            _notice.style.marginLeft = new StyleLength(StyleKeyword.Auto); _notice.style.marginRight = new StyleLength(StyleKeyword.Auto);
            _notice.style.maxWidth = 640;
            _notice.style.unityTextAlign = TextAnchor.MiddleCenter;
            _notice.style.whiteSpace = WhiteSpace.Normal;
            _notice.style.paddingLeft = 12; _notice.style.paddingRight = 12; _notice.style.paddingTop = 6; _notice.style.paddingBottom = 6;
            _notice.style.backgroundColor = new Color(0.12f, 0.1f, 0.08f, 0.85f);
            _notice.style.color = new Color(1f, 0.96f, 0.86f);
            _notice.style.fontSize = 16;
            _notice.style.display = DisplayStyle.None;
            container.Add(_notice);
            Refresh();
        }

        void AddSpeedButton(VisualElement parent, int index, double multiplier)
        {
            string text = multiplier <= 0
                ? Loc.Get("ui.hud.speed.pause")
                : Loc.Get("ui.hud.speed.multiplier", multiplier.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture));
            var b = new Button { text = text, name = "speed-" + index };
            b.AddToClassList("hud-btn");
            b.clicked += () => _sim.Enqueue(new SetSpeedCommand(index));
            parent.Add(b);
            _speedButtons.Add(b);
            _speedIndices.Add(index);
        }

        /// <summary>알림 토스트를 띄운다 (Loc 키).</summary>
        public void ShowNotice(string key) => ShowText(Loc.Get(key));

        /// <summary>이미 만든 문구를 알림 토스트로 띄운다 (M1.6: 주문·트럭·입금 알림).</summary>
        public void ShowText(string text)
        {
            _notice.text = text;
            _notice.style.display = DisplayStyle.Flex;
            _noticeLeft = (float)_sim.Data.Config.NoticeSeconds;
        }

        /// <summary>바뀐 값만 다시 그린다. 매 프레임 호출. realDelta는 토스트 시간용 실제 초.</summary>
        public void Refresh(float realDelta = 0f)
        {
            if (_noticeLeft > 0f)
            {
                _noticeLeft -= realDelta;
                if (_noticeLeft <= 0f) _notice.style.display = DisplayStyle.None;
            }
            var s = _sim.State;
            if (s.CompanyName != _shownCompany)
            {
                _shownCompany = s.CompanyName;
                _company.text = s.CompanyName ?? string.Empty;
            }
            var date = _sim.Date;
            if (date.DayIndex != _shownDay)
            {
                _shownDay = date.DayIndex;
                _date.text = Loc.Get("ui.hud.date", date.Year, date.Month, date.Week);
            }
            if (s.Cash != _shownCash)
            {
                _shownCash = s.Cash;
                _cash.text = MoneyFormat.Format(s.Cash, _sim.Data.Config.CurrencySymbolKey);
            }
            if (s.SpeedIndex != _shownSpeed)
            {
                _shownSpeed = s.SpeedIndex;
                for (int i = 0; i < _speedButtons.Count; i++)
                    _speedButtons[i].EnableInClassList("hud-btn--active", _speedIndices[i] == s.SpeedIndex);
            }
        }
    }
}
