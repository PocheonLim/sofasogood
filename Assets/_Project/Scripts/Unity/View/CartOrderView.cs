using System.Collections.Generic;
using SofaSoGood.Core.Data;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Sim;
using SofaSoGood.Core.Systems;
using SofaSoGood.Unity.Localization;
using UnityEngine;

namespace SofaSoGood.Unity.View
{
    /// <summary>
    /// 대차 옮기기 지시 화면: 선택한 대차의 고리, 마우스가 가리키는 칸(놓을 수 있으면 초록, 없으면 빨강),
    /// 대기 중인 지시의 대차 위 표시와 목표 칸. 규칙 판단은 <see cref="Logistics.CartTargetIssue"/>가 한다.
    /// </summary>
    public sealed class CartOrderView : MonoBehaviour
    {
        const float HitHalfWidth = 0.3f, HitBelow = 0.18f, HitAbove = 0.16f, HitLoadedExtra = 0.22f;
        const float IssueCheckSeconds = 0.25f;
        const float RejectSeconds = 0.5f;
        const int RingPx = 52, RingThicknessPx = 3;
        const int MarkerPx = 10, MarkerBasePx = 34;
        const float BobPx = 3f, BobSpeed = 4f;

        static readonly Color RingColor = new Color32(0xFF, 0xE0, 0x5A, 0xFF);
        static readonly Color OkFill = new Color32(0x5B, 0xC0, 0x6B, 0x70), OkLine = new Color32(0x7B, 0xE0, 0x8B, 0xFF);
        static readonly Color BadFill = new Color32(0xD0, 0x50, 0x48, 0x80), BadLine = new Color32(0xFF, 0x70, 0x66, 0xFF);
        static readonly Color PendingFill = new Color32(0xFF, 0xE0, 0x5A, 0x28), PendingLine = new Color32(0xFF, 0xE0, 0x5A, 0xC0);

        readonly List<SpriteRenderer> _markers = new List<SpriteRenderer>();
        readonly List<SpriteRenderer> _targets = new List<SpriteRenderer>();
        Simulation _sim;
        CargoView _cargo;
        SpriteRenderer _ring, _hover;
        Sprite _okSprite, _badSprite, _pendingSprite, _markerSprite;
        GridPos? _hoverTile;
        string _hoverIssue;
        float _issueTimer, _rejectTimer;

        /// <summary>선택한 대차 ID. 없으면 -1.</summary>
        public int SelectedId { get; private set; } = -1;

        /// <summary>뷰를 만든다.</summary>
        public static CartOrderView Create(Transform parent, Simulation sim, CargoView cargo)
        {
            var go = new GameObject("CartOrderView");
            go.transform.SetParent(parent, false);
            var v = go.AddComponent<CartOrderView>();
            v._sim = sim;
            v._cargo = cargo;
            v._okSprite = SpriteCatalog.Get("tile_cart_ok", () => PlaceholderSprites.FloorMark("cart_ok", OkFill, OkLine, 3));
            v._badSprite = SpriteCatalog.Get("tile_cart_bad", () => PlaceholderSprites.FloorMark("cart_bad", BadFill, BadLine, 3));
            v._pendingSprite = SpriteCatalog.Get("tile_cart_pending", () => PlaceholderSprites.FloorMark("cart_pending", PendingFill, PendingLine, 5));
            v._markerSprite = SpriteCatalog.Get("icon_cart_order", () => PlaceholderSprites.OutlinedBox(MarkerPx, MarkerPx, new Vector2(0.5f, 0f)));
            v._ring = v.NewSprite("ring", SpriteCatalog.Get("fx_cart_ring", () => PlaceholderSprites.FlatRing(RingPx, RingThicknessPx)), SortOrders.Floor + 4);
            v._ring.color = RingColor;
            v._hover = v.NewSprite("hover", v._okSprite, SortOrders.Floor + 3);
            return v;
        }

        SpriteRenderer NewSprite(string name, Sprite sprite, int order)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            var sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = sprite;
            sr.sortingOrder = order;
            sr.enabled = false;
            return sr;
        }

        /// <summary>대차를 선택한다 (-1 = 해제).</summary>
        public void Select(int cartId)
        {
            SelectedId = cartId;
            if (cartId < 0) SetHover(null);
            _issueTimer = 0;
        }

        /// <summary>월드 좌표에 있는 대차 ID (겹쳐 보이면 앞쪽). 없으면 -1.</summary>
        public int HitTest(Vector2 world)
        {
            int best = -1;
            float bestY = float.MaxValue;
            foreach (var c in _sim.State.Carts)
            {
                if (!_cargo.TryCartWorld(c.Id, out var p)) continue;
                float dy = world.y - p.y;
                if (Mathf.Abs(world.x - p.x) > HitHalfWidth || dy < -HitBelow || dy > HitAbove + (c.IsEmpty ? 0 : HitLoadedExtra)) continue;
                if (p.y >= bestY) continue;
                bestY = p.y;
                best = c.Id;
            }
            return best;
        }

        /// <summary>마우스가 가리키는 칸을 정한다 (선택한 대차가 있을 때만 표시). null이면 숨긴다.</summary>
        public void SetHover(GridPos? tile)
        {
            if (_rejectTimer > 0 && SelectedId >= 0 && tile.HasValue == _hoverTile.HasValue && (!tile.HasValue || tile.Value.Equals(_hoverTile.Value))) return;
            if (tile.HasValue != _hoverTile.HasValue || (tile.HasValue && !tile.Value.Equals(_hoverTile.Value))) _issueTimer = 0;
            _hoverTile = tile;
        }

        /// <summary>선택한 대차를 tile로 옮기라고 지시한다. 놓을 수 없으면 빨갛게 표시하고 사유 문구를 돌려준다. 받아들였으면 null (선택 해제).</summary>
        public string Order(GridPos tile)
        {
            var c = _sim.State.Cart(SelectedId);
            if (c == null) { Select(-1); return null; }
            string issue = Logistics.CartTargetIssue(_sim.State, _sim.Context, c, tile);
            if (issue != null)
            {
                _hoverTile = tile;
                _hoverIssue = issue;
                _rejectTimer = RejectSeconds;
                string key = "notice.cart_reject." + issue;
                return Loc.Get(key);
            }
            _sim.Enqueue(new MoveCartOrder(c.Id, tile));
            Select(-1);
            return null;
        }

        /// <summary>우클릭·Esc: 선택한 대차에 대기 중인 지시가 있으면 지시를 취소하고, 선택을 푼다.</summary>
        public void Cancel()
        {
            if (SelectedId >= 0)
            {
                var order = _sim.State.CartOrderFor(SelectedId);
                if (order != null && !order.Auto) _sim.Enqueue(new CancelCartOrder(SelectedId));
            }
            Select(-1);
        }

        void LateUpdate()
        {
            if (_sim == null) return;
            var s = _sim.State;
            DrawSelection(s);
            int shown = 0;
            float bob = Mathf.Sin(Time.time * BobSpeed) * BobPx / PlaceholderSprites.PixelsPerUnit;
            for (int i = 0; i < s.CartOrders.Count; i++)
            {
                var o = s.CartOrders[i];
                if (o.Auto || !_cargo.TryCartWorld(o.CartId, out var pos)) continue;
                if (shown == _markers.Count)
                {
                    var m = NewSprite("marker", _markerSprite, SortOrders.Overlay);
                    m.color = RingColor;
                    _markers.Add(m);
                    _targets.Add(NewSprite("target", _pendingSprite, SortOrders.Floor + 2));
                }
                _markers[shown].transform.localPosition = pos + new Vector2(0, MarkerBasePx / (float)PlaceholderSprites.PixelsPerUnit + bob);
                _targets[shown].transform.localPosition = IsoMapper.GridToWorld(o.Target.X, o.Target.Y);
                _markers[shown].enabled = _targets[shown].enabled = true;
                shown++;
            }
            for (int i = shown; i < _markers.Count; i++) _markers[i].enabled = _targets[i].enabled = false;
        }

        void DrawSelection(GameState s)
        {
            if (_rejectTimer > 0) _rejectTimer -= Time.unscaledDeltaTime;
            var cart = SelectedId >= 0 ? s.Cart(SelectedId) : null;
            Vector2 pos = default;
            bool on = cart != null && _cargo.TryCartWorld(SelectedId, out pos);
            _ring.enabled = on;
            if (on) _ring.transform.localPosition = pos;
            bool hover = on && _hoverTile.HasValue && _sim.Context.Map.InBounds(_hoverTile.Value.X, _hoverTile.Value.Y);
            _hover.enabled = hover;
            if (!hover) return;
            _issueTimer -= Time.unscaledDeltaTime;
            if (_issueTimer <= 0)
            {
                _issueTimer = IssueCheckSeconds;
                _hoverIssue = Logistics.CartTargetIssue(s, _sim.Context, cart, _hoverTile.Value);
            }
            _hover.sprite = _hoverIssue == null ? _okSprite : _badSprite;
            _hover.sortingOrder = _hoverIssue == null ? SortOrders.Floor + 3 : SortOrders.Overlay - 1; // 거부 표시는 작업대·물건에 가리지 않게
            _hover.transform.localPosition = IsoMapper.GridToWorld(_hoverTile.Value.X, _hoverTile.Value.Y);
        }
    }
}
