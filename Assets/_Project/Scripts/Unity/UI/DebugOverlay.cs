using System.Text;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Sim;
using SofaSoGood.Unity.Localization;
using SofaSoGood.Unity.View;
using UnityEngine.UIElements;

namespace SofaSoGood.Unity.UI
{
    /// <summary>
    /// 최소 디버그 오버레이 (F1, M1.5R.3): 운반 시간 비율(평균·직원별), 스테이션 막힘 사유, 정체 경고.
    /// 개발 빌드·에디터에서만 만든다. 글자는 refreshSeconds마다만 다시 만든다 (매 프레임 할당 방지).
    /// </summary>
    public sealed class DebugOverlay
    {
        const float RefreshSeconds = 0.25f;

        readonly Simulation _sim;
        readonly Label _text;
        readonly StringBuilder _sb = new StringBuilder(512);
        float _timer;

        /// <summary>오버레이 루트.</summary>
        public VisualElement Root { get; }

        /// <summary>보이는지.</summary>
        public bool Visible => Root.style.display == DisplayStyle.Flex;

        /// <summary>UI 루트에 숨긴 상태로 붙인다.</summary>
        public DebugOverlay(UIRoot ui, Simulation sim)
        {
            _sim = sim;
            Root = new VisualElement { name = "debug-overlay", pickingMode = PickingMode.Ignore };
            Root.AddToClassList("debug-overlay");
            _text = new Label { pickingMode = PickingMode.Ignore };
            _text.AddToClassList("debug-overlay__text");
            Root.Add(_text);
            Root.style.display = DisplayStyle.None;
            ui.Root.Add(Root);
        }

        /// <summary>보이기·숨기기.</summary>
        public void SetVisible(bool on)
        {
            Root.style.display = on ? DisplayStyle.Flex : DisplayStyle.None;
            _timer = 0;
            if (on) Rebuild();
        }

        /// <summary>매 프레임 호출. 보일 때만 주기적으로 글자를 다시 만든다.</summary>
        public void Refresh(float deltaTime)
        {
            if (!Visible) return;
            _timer += deltaTime;
            if (_timer < RefreshSeconds) return;
            _timer = 0;
            Rebuild();
        }

        void Rebuild()
        {
            var s = _sim.State;
            _sb.Clear();
            _sb.Append(Loc.Get("ui.debug.title")).Append('\n');
            double haul = 0, total = 0;
            foreach (var w in s.Workers) { haul += w.HaulSeconds; total += w.TotalSeconds; }
            _sb.Append(Loc.Get("ui.debug.haul_ratio", Percent(haul, total))).Append('\n');
            foreach (var w in s.Workers)
                _sb.Append("  ").Append(Loc.Get("ui.debug.haul_worker", w.Name, WorkerView.AssignmentName(_sim, w.Assignment), Percent(w.HaulSeconds, w.TotalSeconds))).Append('\n');
            foreach (var st in s.Stations)
            {
                if (st.Blocked == null) continue;
                var def = Core.Systems.WorkerOps.FindStation(_sim.Factory, st.Id);
                _sb.Append(Loc.Get("ui.debug.blocked", Loc.Get(_sim.Data.Process(def.Process).NameKey), BlockText(st.Blocked))).Append('\n');
            }
            if (s.StallWarned)
                _sb.Append(Loc.Get("ui.debug.stall", ((int)s.SinceProgress).ToString(), StallText(s.StallReason))).Append('\n');
            _text.text = _sb.ToString().TrimEnd('\n');
        }

        /// <summary>스테이션 막힘 사유 글자 (사유마다 키를 그대로 적어 키 테스트가 확인하게 한다).</summary>
        public static string BlockText(string reason)
        {
            switch (reason)
            {
                case StationBlock.NoOutputCart: return Loc.Get("ui.debug.block.no_output_cart");
                case StationBlock.OutputFull: return Loc.Get("ui.debug.block.output_full");
                case StationBlock.OutputClosed: return Loc.Get("ui.debug.block.output_closed");
                case StationBlock.DropFull: return Loc.Get("ui.debug.block.drop_full");
                case StationBlock.PairWait: return Loc.Get("ui.debug.block.pair_wait");
                case StationBlock.AwaitCarry: return Loc.Get("ui.debug.block.await_carry");
                default: return reason;
            }
        }

        /// <summary>정체 사유 글자.</summary>
        public static string StallText(string reason)
        {
            switch (reason)
            {
                case StallReasons.OutboundFull: return Loc.Get("ui.debug.stall.outbound_full");
                case StallReasons.NoEmptyCart: return Loc.Get("ui.debug.stall.no_empty_cart");
                case StallReasons.NoFreeSpot: return Loc.Get("ui.debug.stall.no_free_spot");
                default: return Loc.Get("ui.debug.stall.unknown");
            }
        }

        static string Percent(double part, double whole) => whole > 0 ? (part / whole * 100).ToString("0") + "%" : "-";
    }
}
