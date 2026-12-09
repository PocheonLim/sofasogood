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
    /// 버퍼에 쌓인 아이템을 작은 상자로 그린다 (SPEC 7.1: 병목이 보여야 한다). 스택마다 최대 8개 + 개수 라벨.
    /// 이동 중 아이템은 출발 스택과 도착 스택 사이를 미끄러진다. SpriteRenderer는 풀에서 재사용한다.
    /// </summary>
    public sealed class ItemStackView : MonoBehaviour
    {
        /// <summary>스택 하나에 그리는 최대 상자 수.</summary>
        public const int MaxBoxes = 8;

        const int BoxW = 10, BoxH = 7, RowStepPx = 5, ColStepPx = 9;
        const float DepthEpsilon = 0.0005f;

        sealed class Stack
        {
            public Transform Anchor;
            public Label Count;
            public int ShownCount = -1;
            public int SortingOrder;
            public string CountKey;   // 시설 라벨에 개수를 함께 쓰는 경우의 형식 키
            public int Capacity;
        }

        readonly List<SpriteRenderer> _pool = new List<SpriteRenderer>();
        readonly Dictionary<string, Stack> _inputs = new Dictionary<string, Stack>();
        readonly Dictionary<string, Stack> _outputs = new Dictionary<string, Stack>();
        readonly Dictionary<string, string[]> _spriteIds = new Dictionary<string, string[]>();
        readonly Dictionary<string, string[]> _colorIds = new Dictionary<string, string[]>();
        readonly Sprite[] _rowSprites = new Sprite[MaxBoxes / 2];
        Stack _pile;
        Stack _warehouse;
        Simulation _sim;
        int _used;

        /// <summary>뷰를 만든다.</summary>
        public static ItemStackView Create(Transform parent, Simulation sim, FactoryView factory, WorldLabels labels)
        {
            var go = new GameObject("ItemStackView");
            go.transform.SetParent(parent, false);
            var v = go.AddComponent<ItemStackView>();
            v.Build(sim, factory, labels);
            return v;
        }

        void Build(Simulation sim, FactoryView factory, WorldLabels labels)
        {
            _sim = sim;
            for (int r = 0; r < _rowSprites.Length; r++)
                _rowSprites[r] = PlaceholderSprites.OutlinedBox(BoxW, BoxH, new Vector2(0.5f, -(float)(r * RowStepPx) / BoxH));

            var f = sim.Factory;
            foreach (var st in f.Stations)
            {
                float midY = st.Pos.Y + (Mathf.Max(1, st.Footprint.Y) - 1) * 0.5f;
                // 버퍼 상자는 스테이션 블록 위에 그린다 (옆면에 가려지지 않게)
                _inputs[st.Id] = MakeStack("in_" + st.Id, IsoMapper.GridToWorld(st.Pos.X - 0.5f, midY + 0.3f), SortOrders.Objects + 1, labels);
                _outputs[st.Id] = MakeStack("out_" + st.Id, IsoMapper.GridToWorld(st.Pos.X + Mathf.Max(1, st.Footprint.X) - 0.5f, midY - 0.3f), SortOrders.Objects + 1, labels);
            }
            float pad = FactoryView.MaterialPadHeightPx / (float)PlaceholderSprites.PixelsPerUnit;
            _pile = MakeStack("pile", (Vector2)factory.MaterialIn.position + new Vector2(0, pad), SortOrders.Objects + 1, null);
            _pile.Count = factory.MaterialInLabel;
            _pile.CountKey = "ui.factory.material_in_count";
            _pile.Capacity = f.MaterialIn.Capacity;
            float wh = FactoryView.WarehouseHeightPx / (float)PlaceholderSprites.PixelsPerUnit;
            _warehouse = MakeStack("warehouse_stock", (Vector2)factory.Warehouse.position + new Vector2(0, wh - 0.12f), SortOrders.Objects + 1, null);
            _warehouse.Count = factory.WarehouseLabel;
            _warehouse.CountKey = "ui.factory.warehouse_count";
            _warehouse.Capacity = f.Warehouse.Capacity;
        }

        Stack MakeStack(string name, Vector2 pos, int order, WorldLabels labels)
        {
            var t = new GameObject(name).transform;
            t.SetParent(transform, false);
            t.localPosition = pos;
            var stack = new Stack { Anchor = t, SortingOrder = order };
            if (labels == null) return stack;
            float top = (BoxH + RowStepPx * (MaxBoxes / 2 - 1) + 10f) / PlaceholderSprites.PixelsPerUnit;
            stack.Count = labels.Add(t, new Vector3(0, top, 0), string.Empty, "stack-count");
            stack.Count.style.display = DisplayStyle.None;
            return stack;
        }

        void LateUpdate()
        {
            if (_sim == null) return;
            _used = 0;
            var s = _sim.State;
            for (int i = 0; i < s.Stations.Count; i++)
            {
                var st = s.Stations[i];
                DrawStack(_inputs[st.Id], st.Input, st.Input.Count + st.Incoming);
                DrawStack(_outputs[st.Id], st.Output, st.Output.Count);
            }
            DrawStack(_pile, s.MaterialPile, s.MaterialPile.Count);
            DrawStack(_warehouse, s.Warehouse, s.Warehouse.Count + s.WarehouseIncoming);
            DrawMoving(s);
            for (int i = _used; i < _pool.Count; i++)
                if (_pool[i].enabled) _pool[i].enabled = false;
        }

        void DrawStack(Stack stack, List<int> ids, int count)
        {
            int n = Mathf.Min(ids.Count, MaxBoxes);
            Vector3 basePos = stack.Anchor.position;
            for (int i = 0; i < n; i++)
            {
                var it = _sim.State.Item(ids[i]);
                int col = i & 1, row = i >> 1;
                var sr = Next();
                sr.sprite = _rowSprites[row];
                ApplyItemLook(sr, it);
                sr.sortingOrder = stack.SortingOrder;
                sr.transform.position = basePos + new Vector3((col * ColStepPx - ColStepPx * 0.5f) / PlaceholderSprites.PixelsPerUnit, -i * DepthEpsilon, 0);
            }
            if (count != stack.ShownCount && stack.Count != null)
            {
                stack.ShownCount = count;
                if (stack.CountKey != null) stack.Count.text = Loc.Get(stack.CountKey, count, stack.Capacity);
                else
                {
                    stack.Count.text = count.ToString();
                    stack.Count.style.display = count > 0 ? DisplayStyle.Flex : DisplayStyle.None;
                }
            }
        }

        void DrawMoving(GameState s)
        {
            float handoff = (float)_sim.Data.Balance.HandoffSeconds;
            for (int i = 0; i < s.Items.Count; i++)
            {
                var it = s.Items[i];
                if (it.State != ItemState.Moving) continue;
                var from = AnchorOf(it.From, true);
                var to = AnchorOf(it.Location, false);
                if (from == null || to == null) continue;
                float t = handoff > 0 ? 1f - (float)it.TransitRemaining / handoff : 1f;
                var sr = Next();
                sr.sprite = _rowSprites[0];
                ApplyItemLook(sr, it);
                sr.sortingOrder = SortOrders.Objects + 1;
                sr.transform.position = Vector3.Lerp(from.Anchor.position, to.Anchor.position, Mathf.Clamp01(t));
            }
        }

        Stack AnchorOf(string location, bool asSource)
        {
            if (location == null) return null;
            if (location == LocationIds.MaterialIn) return _pile;
            if (location == LocationIds.Warehouse) return _warehouse;
            var dict = asSource ? _outputs : _inputs;
            return dict.TryGetValue(location, out var st) ? st : null;
        }

        void ApplyItemLook(SpriteRenderer sr, Item it)
        {
            string id = SpriteIdFor(it);
            if (SpriteCatalog.HasArt(id))
            {
                sr.sprite = SpriteCatalog.Get(id);
                sr.color = Color.white;
            }
            else sr.color = PlaceholderSprites.ColorOf(ColorIdFor(it));
        }

        string StageName(Item it)
        {
            if (it.StepIndex <= 0) return "raw";
            var route = _sim.Data.Product(it.ProductId).Route;
            return _sim.Data.Process(route[it.StepIndex - 1].Process).DoneStage;
        }

        /// <summary>플레이스홀더 색 ID item_{stage} (제품·단계별 캐시).</summary>
        string ColorIdFor(Item it)
        {
            var ids = IdArray(_colorIds, it.ProductId);
            int k = Mathf.Clamp(it.StepIndex, 0, ids.Length - 1);
            return ids[k] ??= "item_" + StageName(it);
        }

        string[] IdArray(Dictionary<string, string[]> dict, string productId)
        {
            if (!dict.TryGetValue(productId, out var ids))
            {
                ids = new string[_sim.Data.Product(productId).Route.Length + 1];
                dict[productId] = ids;
            }
            return ids;
        }

        /// <summary>item_{productId}_{stage} (할당을 줄이려고 제품·단계별로 캐시).</summary>
        string SpriteIdFor(Item it)
        {
            var ids = IdArray(_spriteIds, it.ProductId);
            int k = Mathf.Clamp(it.StepIndex, 0, ids.Length - 1);
            return ids[k] ??= "item_" + it.ProductId + "_" + StageName(it);
        }

        SpriteRenderer Next()
        {
            if (_used == _pool.Count)
            {
                var go = new GameObject("item_box");
                go.transform.SetParent(transform, false);
                var sr = go.AddComponent<SpriteRenderer>();
                sr.spriteSortPoint = SpriteSortPoint.Pivot;
                _pool.Add(sr);
            }
            var r = _pool[_used++];
            if (!r.enabled) r.enabled = true;
            return r;
        }
    }
}
