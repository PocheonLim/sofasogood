using System.Collections.Generic;
using SofaSoGood.Core.Data;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Sim;
using SofaSoGood.Unity.Localization;
using UnityEngine;
using UnityEngine.UIElements;

namespace SofaSoGood.Unity.View
{
    /// <summary>
    /// 도크에 선 트럭 (M1.6): 자재 트럭은 흰색, 픽업 트럭은 남색 긴 블록. 맵 밖 truckPos 칸에서 안쪽으로 2칸 길이.
    /// 도착하면 맵 바깥에서 미끄러져 들어온다 (화면 연출만). 위에 남은 하역 수 / 상차 수를 표시한다.
    /// </summary>
    public sealed class TruckView : MonoBehaviour
    {
        const int TruckHeightPx = 26;
        const int TruckLabelRaisePx = 22; // 트럭 지붕 위로 (M3 0부: 옆면에 걸쳐 바닥 라벨과 겹치지 않게)
        const float SlideSeconds = 0.6f;
        const float SlideTiles = 3f;

        sealed class Slot
        {
            public Transform Root;
            public SpriteRenderer Sprite;
            public Label Label;
            public Vector2 Home;
            public int TruckId = -1;
            public float Slide;
            public string Shown;
        }

        Simulation _sim;
        Label _areaLabel;
        readonly Dictionary<TruckKind, Slot> _slots = new Dictionary<TruckKind, Slot>();

        /// <summary>트럭 뷰를 만든다.</summary>
        public static TruckView Create(Transform parent, Simulation sim, WorldLabels labels, Label materialAreaLabel = null)
        {
            var go = new GameObject("TruckView");
            go.transform.SetParent(parent, false);
            var v = go.AddComponent<TruckView>();
            v._sim = sim;
            v._areaLabel = materialAreaLabel;
            var f = sim.Factory;
            v._slots[TruckKind.Material] = v.MakeSlot("truck_material", f.MaterialIn.TruckPos, f.GridH, labels);
            v._slots[TruckKind.Pickup] = v.MakeSlot("truck_pickup", f.DockOut.TruckPos, f.GridH, labels);
            return v;
        }

        Slot MakeSlot(string spriteId, GridPos truckPos, int gridH, WorldLabels labels)
        {
            // 트럭은 truckPos에서 맵 안쪽(세로 방향)으로 2칸
            var pos = truckPos.Y >= gridH / 2 ? new GridPos(truckPos.X, truckPos.Y - 1) : truckPos;
            var size = new GridPos(1, 2);
            var go = new GameObject(spriteId);
            go.transform.SetParent(transform, false);
            var slot = new Slot { Root = go.transform, Home = FactoryView.FootprintCenter(pos, size) };
            go.transform.localPosition = slot.Home;
            slot.Sprite = go.AddComponent<SpriteRenderer>();
            slot.Sprite.sprite = SpriteCatalog.Get(spriteId, () => PlaceholderSprites.Block(spriteId, 1, 2, TruckHeightPx, PlaceholderSprites.ColorOf(spriteId)));
            slot.Sprite.sortingOrder = SortOrders.Objects;
            slot.Sprite.spriteSortPoint = SpriteSortPoint.Pivot;
            slot.Label = labels?.Add(go.transform, new Vector3(0, (TruckHeightPx + TruckLabelRaisePx) / PlaceholderSprites.PixelsPerUnit, 0), string.Empty, "station-label");
            go.SetActive(false);
            if (slot.Label != null) slot.Label.style.display = DisplayStyle.None;
            return slot;
        }

        void Update()
        {
            if (_sim == null) return;
            foreach (var kv in _slots) UpdateSlot(kv.Key, kv.Value);
        }

        void UpdateSlot(TruckKind kind, Slot slot)
        {
            var t = Core.Systems.TruckSystem.DockedTruck(_sim.State, kind);
            bool on = t != null;
            if (slot.Root.gameObject.activeSelf != on) slot.Root.gameObject.SetActive(on);
            if (slot.Label != null) slot.Label.style.display = on ? DisplayStyle.Flex : DisplayStyle.None;
            if (kind == TruckKind.Material && _areaLabel != null) _areaLabel.style.display = on ? DisplayStyle.None : DisplayStyle.Flex;
            if (!on) { slot.TruckId = -1; return; }
            if (slot.TruckId != t.Id) { slot.TruckId = t.Id; slot.Slide = 0f; }
            if (slot.Slide < 1f) slot.Slide = Mathf.Min(1f, slot.Slide + Time.deltaTime / SlideSeconds);
            float k = 1f - (1f - slot.Slide) * (1f - slot.Slide);
            var off = IsoMapper.GridToWorld(-SlideTiles * (1f - k), 0) - IsoMapper.GridToWorld(0, 0);
            slot.Root.localPosition = slot.Home + off;
            string text;
            if (kind == TruckKind.Material) text = Loc.Get("ui.truck.material", t.Remaining);
            else
            {
                var o = _sim.State.Order(t.OrderId);
                text = o == null ? string.Empty : Loc.Get("ui.truck.pickup", o.Delivered, o.Qty);
            }
            if (slot.Label != null && text != slot.Shown) { slot.Shown = text; slot.Label.text = text; }
        }
    }
}
