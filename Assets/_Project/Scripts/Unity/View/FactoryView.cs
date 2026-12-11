using System.Collections.Generic;
using SofaSoGood.Core.Data;
using SofaSoGood.Unity.Localization;
using UnityEngine;

namespace SofaSoGood.Unity.View
{
    /// <summary>
    /// 공장 바닥, 기계·작업대 블록, 물건 자리 표시(대차 자리·파렛트 자리·내려놓는 자리·출고 영역)를 그린다 (factories.json 그대로).
    /// </summary>
    public sealed class FactoryView : MonoBehaviour
    {
        const float StationLabelRaisePx = -6f; // 윗면 가운데쯤 (윗면 뒤쪽 대차를 가리지 않게)
        const float AreaLabelOutsideTiles = 0.8f;
        const float AreaLabelDropPx = 0f;
        const float AreaLabelFrontExtraTiles = 0.3f;
        const float MaterialLabelExtraTiles = 0.9f;

        /// <summary>기계 블록 높이(px). ART_SPEC: 1×1 캔버스 64×64 → 바닥 32 + 높이 32.</summary>
        public const int StationHeightPx = 32;

        /// <summary>작업대(기계 없는 공정) 블록 높이(px).</summary>
        public const int BenchHeightPx = 18;

        /// <summary>벽 블록 높이(px). 뒤에 선 대차·직원이 보이게 낮다.</summary>
        public const int WallHeightPx = 12;

        static readonly Color CartSpotFill = new Color32(0x6F, 0x82, 0x96, 0x30);
        static readonly Color CartSpotLine = new Color32(0x6F, 0x82, 0x96, 0xA0);
        static readonly Color PalletFill = new Color32(0xA9, 0x82, 0x4F, 0x40);
        static readonly Color PalletLine = new Color32(0xA9, 0x82, 0x4F, 0xB0);
        static readonly Color DropFill = new Color32(0x9C, 0x6B, 0x43, 0x18);
        static readonly Color DropLine = new Color32(0xE8, 0xD8, 0xB0, 0x90);
        static readonly Color OutboundFill = new Color32(0x5B, 0x9B, 0x6B, 0x50);
        static readonly Color OutboundLine = new Color32(0x5B, 0x9B, 0x6B, 0xC0);
        static readonly Color StockFill = new Color32(0x8A, 0x6B, 0xC8, 0x60);
        static readonly Color StockLine = new Color32(0x8A, 0x6B, 0xC8, 0xE0);

        readonly Dictionary<string, Transform> _stations = new Dictionary<string, Transform>();
        readonly Dictionary<string, int> _heights = new Dictionary<string, int>();

        /// <summary>그리고 있는 공장 정의.</summary>
        public FactoryDef Factory { get; private set; }

        /// <summary>공장 뷰를 만들고 바닥 타일·설비를 깐다.</summary>
        public static FactoryView Create(Transform parent, FactoryDef factory, DataSet data, WorldLabels labels)
        {
            var go = new GameObject("FactoryView");
            go.transform.SetParent(parent, false);
            var view = go.AddComponent<FactoryView>();
            view.Build(factory, data, labels);
            return view;
        }

        /// <summary>스테이션 오브젝트 (위치 = footprint 바닥 중앙). 없으면 null.</summary>
        public Transform Station(string id) => _stations.TryGetValue(id, out var t) ? t : null;

        /// <summary>스테이션 블록 높이(px).</summary>
        public int StationHeight(string id) => _heights.TryGetValue(id, out var h) ? h : StationHeightPx;

        /// <summary>공정 블록 높이: 기계가 있으면 기계 높이, 없으면 작업대 높이.</summary>
        public static int HeightFor(ProcessDef p) => p != null && p.HasMachine ? StationHeightPx : BenchHeightPx;

        /// <summary>footprint의 바닥 중앙 월드 좌표.</summary>
        public static Vector2 FootprintCenter(GridPos pos, GridPos size)
        {
            return IsoMapper.GridToWorld(pos.X + (Mathf.Max(1, size.X) - 1) * 0.5f, pos.Y + (Mathf.Max(1, size.Y) - 1) * 0.5f);
        }

        void Build(FactoryDef factory, DataSet data, WorldLabels labels)
        {
            Factory = factory;
            BuildFloor(factory);
            BuildMarks(factory);
            if (factory.Walls != null)
                foreach (var p in factory.Walls) MakeBlock($"wall_{p.X}_{p.Y}", "wall", p, new GridPos(1, 1), WallHeightPx);

            foreach (var st in factory.Stations)
            {
                var process = data.Process(st.Process);
                int h = HeightFor(process);
                string spriteId = "station_" + st.Process;
                if (!string.IsNullOrEmpty(st.LaneOf)) continue; // 가공 라인의 두 번째 자리: 본 스테이션 블록에 이어 그린다
                var pos = st.Pos;
                var size = st.Footprint;
                foreach (var lane in factory.Stations)
                {
                    if (lane.LaneOf != st.Id) continue;
                    int x0 = Mathf.Min(pos.X, lane.Pos.X), x1 = Mathf.Max(pos.X + size.X, lane.Pos.X + lane.Footprint.X);
                    pos = new GridPos(x0, pos.Y);
                    size = new GridPos(x1 - x0, size.Y);
                }
                var t = MakeBlock(st.Id, spriteId, pos, size, h);
                foreach (var lane in factory.Stations)
                    if (lane.LaneOf == st.Id)
                    {
                        _stations[lane.Id] = Anchor(lane.Id, FootprintCenter(lane.Pos, lane.Footprint));
                        _heights[lane.Id] = h;
                    }
                _stations[st.Id] = t;
                _heights[st.Id] = h;
                // 라벨은 블록 윗면 위에 얹는다 (대차·작업자를 가리지 않게)
                labels?.Add(t, new Vector3(0, (h + StationLabelRaisePx) / PlaceholderSprites.PixelsPerUnit, 0), Loc.Get(process.NameKey), "station-label");
            }

            if (labels != null)
            {
                // 영역 라벨은 영역 바깥 가장자리(벽 쪽 x−)에 둔다. 영역 안 대차·파렛트를 가리지 않게
                var materialCells = factory.MaterialIn.PalletSpots;
                var below = new Vector3(0, -AreaLabelDropPx / PlaceholderSprites.PixelsPerUnit, 0);
                labels.Add(Anchor("label_material", OuterEdge(materialCells) + MaterialLabelShift()), below, Loc.Get("ui.factory.material_in"), "area-label");
                labels.Add(Anchor("label_outbound", FrontEdge(factory.Outbound.Cells)), below, Loc.Get("ui.factory.outbound"), "area-label");
                // 자사 모델 재고 칸 (M2): 칸마다
                if (factory.Outbound.StockCells != null)
                    foreach (var c in factory.Outbound.StockCells) labels.Add(Anchor("label_stock", FrontEdge(new[] { c })), below, Loc.Get("ui.factory.stock"), "area-label");
            }
        }

        Transform Anchor(string name, Vector2 pos)
        {
            var t = new GameObject(name).transform;
            t.SetParent(transform, false);
            t.localPosition = pos;
            return t;
        }

        /// <summary>영역의 바깥 가장자리 점: 가장 작은 x 칸들의 y 가운데, x는 그 칸 반 칸 더 바깥.</summary>
        static Vector2 OuterEdge(GridPos[] cells)
        {
            int minX = int.MaxValue;
            foreach (var c in cells) if (c.X < minX) minX = c.X;
            float y = 0;
            int n = 0;
            foreach (var c in cells) if (c.X == minX) { y += c.Y; n++; }
            return IsoMapper.GridToWorld(minX - AreaLabelOutsideTiles, y / n);
        }

        /// <summary>영역의 앞쪽(y+, 화면 왼쪽 아래) 가장자리 점: 가장 큰 y 칸들의 x 가운데, y는 반 칸 넘어.</summary>
        static Vector2 FrontEdge(GridPos[] cells)
        {
            int maxY = int.MinValue;
            foreach (var c in cells) if (c.Y > maxY) maxY = c.Y;
            float x = 0;
            int n = 0;
            foreach (var c in cells) if (c.Y == maxY) { x += c.X; n++; }
            return IsoMapper.GridToWorld(x / n, maxY + AreaLabelOutsideTiles + AreaLabelFrontExtraTiles);
        }

        /// <summary>자재 라벨을 벽을 따라 앞쪽(y+)으로 민다 (자재 대차 개수 라벨·HUD와 겹치지 않게).</summary>
        static Vector2 MaterialLabelShift() => IsoMapper.GridToWorld(0, MaterialLabelExtraTiles) - IsoMapper.GridToWorld(0, 0);

        void BuildMarks(FactoryDef f)
        {
            var root = new GameObject("Marks").transform;
            root.SetParent(transform, false);
            var cart = PlaceholderSprites.FloorMark("cart_spot", CartSpotFill, CartSpotLine, 10);
            var pallet = PlaceholderSprites.FloorMark("pallet_spot", PalletFill, PalletLine, 6);
            var drop = PlaceholderSprites.FloorMark("drop_spot", DropFill, DropLine, 8);
            var outbound = PlaceholderSprites.FloorMark("outbound_cell", OutboundFill, OutboundLine, 1);
            foreach (var p in f.Outbound.Cells) Mark(root, SpriteCatalog.Get("tile_outbound", () => outbound), p);
            var stock = PlaceholderSprites.FloorMark("stock_cell", StockFill, StockLine, 1);
            if (f.Outbound.StockCells != null) foreach (var p in f.Outbound.StockCells) Mark(root, SpriteCatalog.Get("tile_stock", () => stock), p);
            foreach (var p in f.MaterialIn.PalletSpots) Mark(root, SpriteCatalog.Get("tile_pallet", () => pallet), p);
            if (f.MaterialIn.StageCells != null) foreach (var p in f.MaterialIn.StageCells) Mark(root, SpriteCatalog.Get("tile_cart_spot", () => cart), p);
            foreach (var st in f.Stations)
            {
                if (st.InputCart.HasValue) Mark(root, SpriteCatalog.Get("tile_cart_spot", () => cart), st.InputCart.Value);
                if (st.OutputCart.HasValue) Mark(root, SpriteCatalog.Get("tile_cart_spot", () => cart), st.OutputCart.Value);
                if (st.DropSpots != null) foreach (var p in st.DropSpots) Mark(root, SpriteCatalog.Get("tile_drop", () => drop), p);
            }
        }

        static void Mark(Transform root, Sprite sprite, GridPos p)
        {
            var go = new GameObject($"mark_{p.X}_{p.Y}");
            go.transform.SetParent(root, false);
            go.transform.localPosition = IsoMapper.GridToWorld(p.X, p.Y);
            var sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = sprite;
            sr.sortingOrder = SortOrders.Floor + 1;
        }

        Transform MakeBlock(string name, string spriteId, GridPos pos, GridPos size, int heightPx)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            go.transform.localPosition = FootprintCenter(pos, size);
            var sr = go.AddComponent<SpriteRenderer>();
            int fx = Mathf.Max(1, size.X), fy = Mathf.Max(1, size.Y);
            sr.sprite = SpriteCatalog.Get(spriteId, () => PlaceholderSprites.Block(spriteId, fx, fy, heightPx, PlaceholderSprites.ColorOf(spriteId)));
            sr.sortingOrder = SortOrders.Objects;
            sr.spriteSortPoint = SpriteSortPoint.Pivot;
            return go.transform;
        }

        void BuildFloor(FactoryDef factory)
        {
            var floor = new GameObject("Floor").transform;
            floor.SetParent(transform, false);
            var a = SpriteCatalog.Get("tile_floor");
            var b = SpriteCatalog.Get("tile_floor_alt");
            for (int gy = 0; gy < factory.GridH; gy++)
            {
                for (int gx = 0; gx < factory.GridW; gx++)
                {
                    var tile = new GameObject($"tile_{gx}_{gy}");
                    tile.transform.SetParent(floor, false);
                    tile.transform.localPosition = IsoMapper.GridToWorld(gx, gy);
                    var sr = tile.AddComponent<SpriteRenderer>();
                    sr.sprite = ((gx + gy) & 1) == 0 ? a : b;
                    sr.sortingOrder = SortOrders.Floor;
                }
            }
        }
    }
}
