using System.Collections.Generic;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Sim;
using SofaSoGood.Core.Systems;
using UnityEngine;
using UnityEngine.UIElements;

namespace SofaSoGood.Unity.View
{
    /// <summary>
    /// 대차(적재물·개수), 파렛트(자재 더미), 조립 완료 내려놓는 자리를 그린다 (M1.5R).
    /// 끌려가는 대차는 끄는 직원 뒤를 따라간다. 오브젝트는 대차·파렛트·자리 수만큼 미리 만들고 재사용한다.
    /// </summary>
    public sealed class CargoView : MonoBehaviour
    {
        /// <summary>대차 위에 그리는 최대 상자 수 (2열 × 3단).</summary>
        public const int CartBoxes = 6;

        /// <summary>파렛트 위에 그리는 최대 상자 수 (2열 × 4단).</summary>
        public const int PalletBoxes = 8;

        /// <summary>출고 바닥 더미에 그리는 최대 상자 수 (2열 × 5단). 개수는 라벨로.</summary>
        public const int FloorBoxes = 10;

        const int CartSizePx = 36, CartHeightPx = 5;
        const int PalletSizePx = 44, PalletHeightPx = 4;
        const int BoxW = 10, BoxH = 7, RowStepPx = 5, ColStepPx = 9;
        const int DropBoxW = 16, DropBoxH = 12;
        /// <summary>내려놓는 자리 한 칸에 그리는 최대 단 수 (assembledStackCap보다 많이 쌓이면 개수 라벨로).</summary>
        const int DropStackDraw = 4, DropStackStepPx = 7;
        const int BoxBaseRaisePx = 2, LabelGapPx = 1;
        const float FrontEpsilon = 0.002f;

        sealed class Pile
        {
            public Transform Root;
            public SpriteRenderer Base;
            public SpriteRenderer[] Boxes;
            public SpriteRenderer[] Bands;
            public Label Count;
            public int ShownCount = -1;
            public bool ShownClosed;
        }

        readonly Dictionary<int, Pile> _carts = new Dictionary<int, Pile>();
        readonly Dictionary<string, Pile> _pallets = new Dictionary<string, Pile>();
        readonly Dictionary<string, Pile> _floors = new Dictionary<string, Pile>();
        readonly Dictionary<string, SpriteRenderer[]> _drops = new Dictionary<string, SpriteRenderer[]>();
        readonly Dictionary<string, SpriteRenderer[]> _dropBands = new Dictionary<string, SpriteRenderer[]>();
        readonly Dictionary<string, string> _colorIds = new Dictionary<string, string>();
        Sprite[] _boxSprites;
        Sprite[] _bandSprites;
        Sprite _dropSprite;
        Sprite _dropBandSprite;
        Simulation _sim;
        WorldLabels _labels;
        System.Func<float> _alpha;

        /// <summary>뷰를 만든다. alpha는 스텝 보간 비율.</summary>
        public static CargoView Create(Transform parent, Simulation sim, WorldLabels labels, System.Func<float> alpha)
        {
            var go = new GameObject("CargoView");
            go.transform.SetParent(parent, false);
            var v = go.AddComponent<CargoView>();
            v._sim = sim;
            v._labels = labels;
            v._alpha = alpha;
            v.Build();
            return v;
        }

        void Build()
        {
            int rows = Mathf.Max(PalletBoxes, FloorBoxes) / 2;
            _boxSprites = new Sprite[rows];
            _bandSprites = new Sprite[rows];
            for (int r = 0; r < rows; r++)
            {
                var pivot = new Vector2(0.5f, -(float)(r * RowStepPx + BoxBaseRaisePx) / BoxH);
                _boxSprites[r] = PlaceholderSprites.OutlinedBox(BoxW, BoxH, pivot);
                _bandSprites[r] = PlaceholderSprites.Band(BoxW, BoxH, pivot);
            }
            _dropSprite = PlaceholderSprites.OutlinedBox(DropBoxW, DropBoxH, new Vector2(0.5f, -2f / DropBoxH));
            _dropBandSprite = PlaceholderSprites.Band(DropBoxW, DropBoxH, new Vector2(0.5f, -2f / DropBoxH));
            var cartBase = SpriteCatalog.Get("obj_cart", () => PlaceholderSprites.MiniBlock("obj_cart", CartSizePx, CartHeightPx, PlaceholderSprites.ColorOf("obj_cart")));
            var palletBase = SpriteCatalog.Get("obj_pallet", () => PlaceholderSprites.MiniBlock("obj_pallet", PalletSizePx, PalletHeightPx, PlaceholderSprites.ColorOf("obj_pallet")));
            foreach (var c in _sim.State.Carts) _carts[c.Id] = NewPile("cart_" + c.Id, cartBase, CartBoxes, CartHeightPx);
            foreach (var sp in _sim.Spots.Pallets)
            {
                var p = NewPile("pallet_" + sp.Index, palletBase, PalletBoxes, PalletHeightPx);
                p.Root.localPosition = IsoMapper.GridToWorld(sp.Pos.X, sp.Pos.Y);
                _pallets[sp.Id] = p;
            }
            foreach (var sp in _sim.Spots.Finished)
            {
                var p = NewPile("floor_" + sp.Id, null, FloorBoxes, 0);
                p.Base.enabled = false; // 바닥에 바로 쌓는다
                p.Root.localPosition = IsoMapper.GridToWorld(sp.Pos.X, sp.Pos.Y);
                _floors[sp.Id] = p;
            }
            foreach (var sp in _sim.Spots.All)
            {
                if (sp.Kind != SpotKind.Drop) continue;
                // 조립 완료품은 한 칸에 여러 개 쌓는다 (assembledStackCap): 위로 한 단씩
                var arr = new SpriteRenderer[DropStackDraw];
                var bands = new SpriteRenderer[DropStackDraw];
                for (int k = 0; k < DropStackDraw; k++)
                {
                    var go = new GameObject("drop_" + sp.Id + "_" + k);
                    go.transform.SetParent(transform, false);
                    go.transform.localPosition = IsoMapper.GridToWorld(sp.Pos.X, sp.Pos.Y) - new Vector2(0, FrontEpsilon * (k + 1))
                        + new Vector2(0, k * DropStackStepPx / (float)PlaceholderSprites.PixelsPerUnit);
                    var sr = go.AddComponent<SpriteRenderer>();
                    sr.sprite = _dropSprite;
                    sr.sortingOrder = SortOrders.Objects;
                    sr.spriteSortPoint = SpriteSortPoint.Pivot;
                    sr.enabled = false;
                    arr[k] = sr;
                    bands[k] = NewBand(go.transform, _dropBandSprite);
                }
                _drops[sp.Id] = arr;
                _dropBands[sp.Id] = bands;
            }
        }

        Pile NewPile(string name, Sprite baseSprite, int boxes, int baseHeightPx)
        {
            var root = new GameObject(name).transform;
            root.SetParent(transform, false);
            var sr = root.gameObject.AddComponent<SpriteRenderer>();
            sr.sprite = baseSprite;
            sr.sortingOrder = SortOrders.Objects;
            sr.spriteSortPoint = SpriteSortPoint.Pivot;
            var pile = new Pile { Root = root, Base = sr, Boxes = new SpriteRenderer[boxes], Bands = new SpriteRenderer[boxes] };
            for (int i = 0; i < boxes; i++)
            {
                var b = new GameObject("box").AddComponent<SpriteRenderer>();
                b.transform.SetParent(root, false);
                int col = i & 1, row = i >> 1;
                // 피벗을 대차 피벗보다 살짝 앞(아래)에 두어 대차 위에 그려지게 한다. 높이는 스프라이트 피벗으로 올린다.
                b.transform.localPosition = new Vector3((col * ColStepPx - ColStepPx * 0.5f) / PlaceholderSprites.PixelsPerUnit,
                    -FrontEpsilon * (i + 1) + baseHeightPx / (float)PlaceholderSprites.PixelsPerUnit * 0f, 0);
                b.sprite = _boxSprites[row];
                b.sortingOrder = SortOrders.Objects;
                b.spriteSortPoint = SpriteSortPoint.Pivot;
                b.enabled = false;
                pile.Boxes[i] = b;
                pile.Bands[i] = NewBand(b.transform, _bandSprites[row]);
            }
            pile.Count = _labels.Add(root, CountOffset(1), string.Empty, "stack-count");
            pile.Count.style.display = DisplayStyle.None;
            return pile;
        }

        /// <summary>상자 앞에 겹쳐 그리는 모델 색 띠 (M2R2). 상자보다 아주 조금 앞에 둔다.</summary>
        static SpriteRenderer NewBand(Transform box, Sprite sprite)
        {
            var band = new GameObject("band").AddComponent<SpriteRenderer>();
            band.transform.SetParent(box, false);
            band.transform.localPosition = new Vector3(0, -FrontEpsilon * 0.5f, 0);
            band.sprite = sprite;
            band.sortingOrder = SortOrders.Objects;
            band.spriteSortPoint = SpriteSortPoint.Pivot;
            band.enabled = false;
            return band;
        }

        /// <summary>띠를 아이템 모델 색으로 켜고 끈다 (모델이 아니면 끈다).</summary>
        void SetBand(SpriteRenderer band, Item it, bool on)
        {
            Color c = default;
            bool show = on && it != null && ModelColors.TryGet(_sim.Data, it.ProductId, out c);
            if (show) band.color = c;
            if (band.enabled != show) band.enabled = show;
        }

        /// <summary>대차가 화면에 그려진 월드 위치 (바닥 중앙).</summary>
        public bool TryCartWorld(int cartId, out Vector2 pos)
        {
            bool ok = _carts.TryGetValue(cartId, out var pile);
            pos = ok ? (Vector2)pile.Root.localPosition : default;
            return ok;
        }

        void LateUpdate()
        {
            if (_sim == null) return;
            var s = _sim.State;
            float a = Mathf.Clamp01(_alpha());
            foreach (var c in s.Carts)
            {
                var pile = _carts[c.Id];
                pile.Root.localPosition = CartPosition(s, c, pile, a);
                DrawBoxes(pile, c.Items, c.Closed);
            }
            foreach (var kv in _pallets)
            {
                var pallet = s.PalletAt(kv.Key);
                bool on = pallet != null;
                if (kv.Value.Base.enabled != on) kv.Value.Base.enabled = on;
                DrawBoxes(kv.Value, on ? pallet.Items : null, false);
            }
            foreach (var kv in _floors)
            {
                var f = s.FloorAt(kv.Key);
                bool full = f != null && f.Items.Count >= _sim.Data.Product(f.ProductId).FloorStackCap;
                DrawBoxes(kv.Value, f?.Items, full); // 가득 찬 더미는 닫힌 대차처럼 개수 색을 바꾼다
            }
            foreach (var slot in s.DropSlots)
            {
                var arr = _drops[slot.SpotId];
                for (int k = 0; k < arr.Length; k++)
                {
                    bool on = k < slot.Items.Count;
                    if (arr[k].enabled != on) arr[k].enabled = on;
                    if (on) arr[k].color = PlaceholderSprites.ColorOf(ColorIdFor(s.Item(slot.Items[k])));
                    SetBand(_dropBands[slot.SpotId][k], on ? s.Item(slot.Items[k]) : null, on);
                }
            }
        }

        /// <summary>대차 위치: 자리 위, 또는 끄는 직원 뒤 (이동 방향 반대쪽).</summary>
        Vector2 CartPosition(GameState s, Cart c, Pile pile, float a)
        {
            if (c.HaulerId < 0 && c.Parked) return IsoMapper.GridToWorld(c.ParkPos.X, c.ParkPos.Y); // 교체 중 바닥에 세운 대차
            if (c.HaulerId < 0)
            {
                var sp = _sim.Spots.Get(c.SpotId);
                return sp == null ? (Vector2)pile.Root.localPosition : IsoMapper.GridToWorld(sp.Pos.X, sp.Pos.Y);
            }
            var w = s.Worker(c.HaulerId);
            if (w == null) return pile.Root.localPosition;
            // M1.10R: 대차는 직원이 지나온 칸을 한 칸 뒤에서 따라온다 (Logistics.HauledCartPos와 같은 식, 화면 보간 위치로)
            float wx = Mathf.Lerp((float)w.PrevX, (float)w.X, a), wy = Mathf.Lerp((float)w.PrevY, (float)w.Y, a);
            float p = Mathf.Min(1f, Mathf.Abs(wx - w.TrailTo.X) + Mathf.Abs(wy - w.TrailTo.Y));
            var to = Logistics.CartStepTo(w);
            float gx = w.TrailFrom.X + (to.X - w.TrailFrom.X) * p;
            float gy = w.TrailFrom.Y + (to.Y - w.TrailFrom.Y) * p;
            return IsoMapper.GridToWorld(gx, gy);
        }

        void DrawBoxes(Pile pile, List<int> ids, bool closed)
        {
            int count = ids?.Count ?? 0;
            int n = Mathf.Min(count, pile.Boxes.Length);
            for (int i = 0; i < pile.Boxes.Length; i++)
            {
                var b = pile.Boxes[i];
                bool on = i < n;
                if (b.enabled != on) b.enabled = on;
                var it = on ? _sim.State.Item(ids[i]) : null;
                if (on) b.color = PlaceholderSprites.ColorOf(ColorIdFor(it));
                SetBand(pile.Bands[i], it, on);
            }
            if (count == pile.ShownCount && closed == pile.ShownClosed) return;
            pile.ShownCount = count;
            pile.ShownClosed = closed;
            pile.Count.text = count.ToString();
            _labels.SetOffset(pile.Count, CountOffset((n + 1) / 2));
            pile.Count.style.display = count > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            pile.Count.EnableInClassList("stack-count--closed", closed);
        }

        /// <summary>개수 라벨 위치: 그려진 맨 위 상자 윗면에서 LabelGapPx 위 (rows = 그려진 단 수).</summary>
        static Vector3 CountOffset(int rows)
        {
            int topPx = BoxBaseRaisePx + System.Math.Max(0, rows - 1) * RowStepPx + BoxH + LabelGapPx;
            return new Vector3(0, (float)topPx / PlaceholderSprites.PixelsPerUnit, 0);
        }

        /// <summary>플레이스홀더 색 ID item_{stage} (제품·단계별 캐시).</summary>
        string ColorIdFor(Item it)
        {
            string key = it.ProductId + "#" + it.StepIndex;
            if (!_colorIds.TryGetValue(key, out var id))
            {
                id = "item_" + ProductionOps.Stage(_sim.Data, it);
                _colorIds[key] = id;
            }
            return id;
        }
    }
}
