using System.Collections.Generic;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Sim;
using UnityEngine;

namespace SofaSoGood.Unity.View
{
    /// <summary>스테이션 위 진행 바 (0~1). 처리 중일 때만 보인다. 작업자가 없으면 회색으로 멈춰 보인다.</summary>
    public sealed class StationBarsView : MonoBehaviour
    {
        /// <summary>바 안쪽 길이(px).</summary>
        public const int BarWidthPx = 22;

        const int BarHeightPx = 3;

        static readonly Color BgColor = new Color32(0x2B, 0x26, 0x22, 0xFF);
        static readonly Color ActiveColor = new Color32(0x5B, 0xB0, 0x5B, 0xFF);
        static readonly Color IdleColor = new Color32(0x9A, 0x9A, 0x9A, 0xFF);
        static readonly Color BrokenColor = new Color32(0xD0, 0x50, 0x40, 0xFF);

        sealed class Bar
        {
            public GameObject Root;
            public SpriteRenderer Fill;
            public int ShownPx = -1;
        }

        readonly List<Bar> _bars = new List<Bar>();
        Simulation _sim;

        /// <summary>스테이션마다 바를 만든다.</summary>
        public static StationBarsView Create(Transform parent, Simulation sim, FactoryView factory)
        {
            var go = new GameObject("StationBars");
            go.transform.SetParent(parent, false);
            var v = go.AddComponent<StationBarsView>();
            v._sim = sim;
            float ppu = PlaceholderSprites.PixelsPerUnit;
            var bgSprite = PlaceholderSprites.WhiteBox(BarWidthPx + 2, BarHeightPx + 2, new Vector2(0f, 0.5f));
            var fillSprite = PlaceholderSprites.WhiteBox(1, BarHeightPx, new Vector2(0f, 0.5f));
            foreach (var st in sim.Factory.Stations)
            {
                var anchor = factory.Station(st.Id);
                var root = new GameObject("bar_" + st.Id);
                root.transform.SetParent(go.transform, false);
                root.transform.position = anchor.position + new Vector3(-(BarWidthPx + 2) * 0.5f / ppu, (factory.StationHeight(st.Id) + 10f) / ppu, 0);
                var bg = new GameObject("bg").AddComponent<SpriteRenderer>();
                bg.transform.SetParent(root.transform, false);
                bg.sprite = bgSprite;
                bg.color = BgColor;
                bg.sortingOrder = SortOrders.Overlay;
                var fill = new GameObject("fill").AddComponent<SpriteRenderer>();
                fill.transform.SetParent(root.transform, false);
                fill.transform.localPosition = new Vector3(1f / ppu, 0, 0);
                fill.sprite = fillSprite;
                fill.sortingOrder = SortOrders.Overlay + 1;
                root.SetActive(false);
                v._bars.Add(new Bar { Root = root, Fill = fill });
            }
            return v;
        }

        void LateUpdate()
        {
            var s = _sim.State;
            for (int i = 0; i < _bars.Count; i++)
            {
                var st = s.Stations[i];
                var bar = _bars[i];
                bool show = st.Current >= 0;
                if (bar.Root.activeSelf != show) bar.Root.SetActive(show);
                if (!show) continue;
                int px = Mathf.Clamp(Mathf.RoundToInt((float)st.Progress * BarWidthPx), 0, BarWidthPx);
                if (px != bar.ShownPx)
                {
                    bar.ShownPx = px;
                    bar.Fill.transform.localScale = new Vector3(px, 1, 1);
                }
                bar.Fill.color = st.Broken ? BrokenColor : (HasWorker(s, st.Id) ? ActiveColor : IdleColor);
            }
        }

        static bool HasWorker(GameState s, string stationId)
        {
            for (int i = 0; i < s.Workers.Count; i++) if (s.Workers[i].IsWorkingAt(stationId)) return true;
            return false;
        }
    }
}
