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
        /// <summary>기계 블록 높이(px). ART_SPEC: 1×1 캔버스 64×64 → 바닥 32 + 높이 32.</summary>
        public const int StationHeightPx = 32;

        /// <summary>작업대(기계 없는 공정) 블록 높이(px).</summary>
        public const int BenchHeightPx = 18;

        static readonly Color CartSpotFill = new Color32(0x6F, 0x82, 0x96, 0x30);
        static readonly Color CartSpotLine = new Color32(0x6F, 0x82, 0x96, 0xA0);
        static readonly Color PalletFill = new Color32(0xA9, 0x82, 0x4F, 0x40);
        static readonly Color PalletLine = new Color32(0xA9, 0x82, 0x4F, 0xB0);
        static readonly Color DropFill = new Color32(0x9C, 0x6B, 0x43, 0x18);
        static readonly Color DropLine = new Color32(0xE8, 0xD8, 0xB0, 0x90);
        static readonly Color OutboundFill = new Color32(0x5B, 0x9B, 0x6B, 0x50);
        static readonly Color OutboundLine = new Color32(0x5B, 0x9B, 0x6B, 0xC0);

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

            foreach (var st in factory.Stations)
            {
                var process = data.Process(st.Process);
                int h = HeightFor(process);
                string spriteId = "station_" + st.Process;
                var t = MakeBlock(st.Id, spriteId, st.Pos, st.Footprint, h);
                _stations[st.Id] = t;
                _heights[st.Id] = h;
                labels?.Add(t, new Vector3(0, (h + 22f) / PlaceholderSprites.PixelsPerUnit, 0), Loc.Get(process.NameKey));
            }

            if (labels != null)
            {
                labels.Add(Anchor("label_material", Center(factory.MaterialIn.PalletSpots)), new Vector3(0, 6f / PlaceholderSprites.PixelsPerUnit, 0), Loc.Get("ui.factory.material_in"));
                labels.Add(Anchor("label_outbound", Center(factory.Outbound.Cells)), new Vector3(0, 10f / PlaceholderSprites.PixelsPerUnit, 0), Loc.Get("ui.factory.outbound"));
            }
        }

        Transform Anchor(string name, Vector2 pos)
        {
            var t = new GameObject(name).transform;
            t.SetParent(transform, false);
            t.localPosition = pos;
            return t;
        }

        static Vector2 Center(GridPos[] cells)
        {
            float x = 0, y = 0;
            foreach (var c in cells) { x += c.X; y += c.Y; }
            return IsoMapper.GridToWorld(x / cells.Length, y / cells.Length);
        }

        void BuildMarks(FactoryDef f)
        {
            var root = new GameObject("Marks").transform;
            root.SetParent(transform, false);
            var cart = PlaceholderSprites.FloorMark("cart_spot", CartSpotFill, CartSpotLine, 10);
            var pallet = PlaceholderSprites.FloorMark("pallet_spot", PalletFill, PalletLine, 6);
            var drop = PlaceholderSprites.FloorMark("drop_spot", DropFill, DropLine, 8);
            var outbound = PlaceholderSprites.FloorMark("outbound_cell", OutboundFill, OutboundLine, 1);
            foreach (var p in f.Outbound.Cells) Mark(root, SpriteCatalog.Get("tile_outbound", () => outbound), p);
            foreach (var p in f.MaterialIn.PalletSpots) Mark(root, SpriteCatalog.Get("tile_pallet", () => pallet), p);
            Mark(root, SpriteCatalog.Get("tile_cart_spot", () => cart), f.MaterialIn.CartSpot);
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
