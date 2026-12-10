using System.Collections.Generic;
using SofaSoGood.Core.Data;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Sim;
using SofaSoGood.Core.Systems;
using SofaSoGood.Unity.Localization;
using SofaSoGood.Unity.UI;
using UnityEngine;
using UnityEngine.UIElements;

namespace SofaSoGood.Unity.View
{
    /// <summary>
    /// 고장 표시 (M1.8, SPEC 7.7·8장): 고장 난 기계 위에 깜빡이는 회색 연기 원(fx_smoke), 상태 글자와 "수리 기사 부르기" 버튼,
    /// 수리 기사가 도착하면 스테이션 앞에 주황 원(char_tech). 버튼은 CallRepairCommand를 넣는다.
    /// </summary>
    public sealed class BreakdownView : MonoBehaviour
    {
        const int SmokeDiameterPx = 14;
        const int TechDiameterPx = 11;
        static readonly Color SmokeColor = new Color(0.62f, 0.62f, 0.62f, 1f);
        static readonly Color TechColor = new Color(0.98f, 0.62f, 0.2f, 1f);

        sealed class Entry
        {
            public int Index;
            public string Id;
            public SpriteRenderer Smoke;
            public SpriteRenderer Tech;
            public Vector3 Top;
            public VisualElement Box;
            public Label Status;
            public Button Call;
            public string Shown;
            public int Mode = -1;
        }

        Simulation _sim;
        UIRoot _ui;
        Camera _camera;
        readonly List<Entry> _entries = new List<Entry>();

        /// <summary>기계 스테이션마다 표시를 만든다 (처음에는 숨김).</summary>
        public static BreakdownView Create(Transform parent, Simulation sim, FactoryView factory, UIRoot ui, Camera camera)
        {
            var go = new GameObject("BreakdownView");
            go.transform.SetParent(parent, false);
            var v = go.AddComponent<BreakdownView>();
            v._sim = sim;
            v._ui = ui;
            v._camera = camera;
            var defs = sim.Factory.Stations;
            for (int i = 0; i < defs.Length; i++)
            {
                var p = sim.Data.Process(defs[i].Process);
                if (p == null || !p.HasMachine) continue;
                v._entries.Add(v.Make(i, defs[i], factory.StationHeight(defs[i].Id)));
            }
            return v;
        }

        Entry Make(int index, StationDef def, int heightPx)
        {
            var e = new Entry { Index = index, Id = def.Id };
            Vector3 center = FactoryView.FootprintCenter(def.Pos, def.Footprint);
            e.Top = center + new Vector3(0, (heightPx + 4f) / PlaceholderSprites.PixelsPerUnit, 0);

            var smoke = new GameObject("fx_smoke_" + def.Id);
            smoke.transform.SetParent(transform, false);
            smoke.transform.localPosition = e.Top;
            e.Smoke = smoke.AddComponent<SpriteRenderer>();
            e.Smoke.sprite = SpriteCatalog.Get("fx_smoke", () => PlaceholderSprites.Circle(SmokeDiameterPx));
            e.Smoke.color = SmokeColor;
            e.Smoke.sortingOrder = SortOrders.Overlay;
            smoke.SetActive(false);

            // 수리 기사: 첫 작업자 자리(없으면 스테이션 앞 칸)에 선다
            var spot = def.OperatorSpots != null && def.OperatorSpots.Length > 0 ? def.OperatorSpots[def.OperatorSpots.Length - 1] : new GridPos(def.Pos.X, def.Pos.Y + def.Footprint.Y);
            var tech = new GameObject("char_tech_" + def.Id);
            tech.transform.SetParent(transform, false);
            tech.transform.localPosition = (Vector3)FactoryView.FootprintCenter(spot, new GridPos(1, 1)) + new Vector3(0.12f, -0.04f, 0);
            e.Tech = tech.AddComponent<SpriteRenderer>();
            e.Tech.sprite = SpriteCatalog.Get("char_tech", () => PlaceholderSprites.Circle(TechDiameterPx));
            e.Tech.color = TechColor;
            e.Tech.sortingOrder = SortOrders.Objects + 1;
            e.Tech.spriteSortPoint = SpriteSortPoint.Pivot;
            tech.SetActive(false);

            e.Box = new VisualElement { pickingMode = PickingMode.Ignore };
            e.Box.AddToClassList("repair-box");
            e.Box.style.translate = new Translate(Length.Percent(-50), Length.Percent(-100));
            e.Status = new Label { pickingMode = PickingMode.Ignore };
            e.Status.AddToClassList("repair-status");
            e.Box.Add(e.Status);
            string id = def.Id;
            e.Call = new Button(() => _sim.Enqueue(new CallRepairCommand(id)));
            e.Call.AddToClassList("hud-btn");
            e.Call.AddToClassList("repair-btn");
            e.Box.Add(e.Call);
            e.Box.style.display = DisplayStyle.None;
            _ui.WorldLayer.Add(e.Box);
            return e;
        }

        void LateUpdate()
        {
            if (_sim == null) return;
            var s = _sim.State;
            string sym = _sim.Data.Config.CurrencySymbolKey;
            int cost = _sim.Data.Events.Breakdown.RepairCost;
            foreach (var e in _entries)
            {
                var st = s.Stations[e.Index];
                int mode = !st.Broken ? 0 : !st.RepairCalled ? 1 : BreakdownSystem.Repairing(st) ? 3 : 2;
                if (mode != e.Mode)
                {
                    e.Mode = mode;
                    e.Smoke.gameObject.SetActive(mode != 0);
                    e.Tech.gameObject.SetActive(mode == 3);
                    e.Box.style.display = mode == 0 ? DisplayStyle.None : DisplayStyle.Flex;
                    e.Call.style.display = mode == 1 ? DisplayStyle.Flex : DisplayStyle.None;
                    e.Call.text = Loc.Get("ui.repair.call", MoneyFormat.Format(cost, sym));
                }
                if (mode == 0) continue;
                // 연기: 0.5초마다 깜빡임 (수리 중에는 옅게)
                float a = Mathf.PingPong(Time.time * 2f, 1f);
                e.Smoke.color = new Color(SmokeColor.r, SmokeColor.g, SmokeColor.b, mode == 3 ? 0.35f + 0.25f * a : 0.45f + 0.55f * a);
                string text;
                if (mode == 1) text = Loc.Get("ui.repair.broken");
                else if (mode == 2) text = Loc.Get("ui.repair.coming", Mathf.Max(0f, (float)(st.TechArriveDay - s.TotalDays)).ToString("0.0"));
                else
                {
                    double total = _sim.Data.Events.Breakdown.RepairDays;
                    double done = total <= 0 ? 1 : 1 - (st.RepairDoneDay - s.TotalDays) / total;
                    text = Loc.Get("ui.repair.working", Mathf.Clamp(Mathf.RoundToInt((float)done * 100f), 0, 100));
                }
                if (text != e.Shown) { e.Shown = text; e.Status.text = text; }
                var p = _ui.WorldToPanel(_camera, transform.TransformPoint(e.Top) + new Vector3(0, (SmokeDiameterPx + 2f) / PlaceholderSprites.PixelsPerUnit, 0));
                e.Box.style.left = Mathf.Round(p.x);
                e.Box.style.top = Mathf.Round(p.y);
            }
        }
    }
}
