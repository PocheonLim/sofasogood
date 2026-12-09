using System.Collections.Generic;
using SofaSoGood.Core.Data;
using SofaSoGood.Unity.Localization;
using UnityEngine;

namespace SofaSoGood.Unity.View
{
    /// <summary>공장 바닥·스테이션·창고·자재 반입구를 그린다 (factories.json 배치 그대로).</summary>
    public sealed class FactoryView : MonoBehaviour
    {
        /// <summary>스테이션 블록 높이(px). ART_SPEC: 1×1 캔버스 64×64 → 바닥 32 + 높이 32.</summary>
        public const int StationHeightPx = 32;

        /// <summary>창고 블록 높이(px). ART_SPEC: 2×1 캔버스 128×96 → 바닥 48 + 높이 48.</summary>
        public const int WarehouseHeightPx = 48;

        /// <summary>자재 받침대 높이(px).</summary>
        public const int MaterialPadHeightPx = 4;

        readonly Dictionary<string, Transform> _stations = new Dictionary<string, Transform>();

        /// <summary>그리고 있는 공장 정의.</summary>
        public FactoryDef Factory { get; private set; }

        /// <summary>창고 오브젝트.</summary>
        public Transform Warehouse { get; private set; }

        /// <summary>자재 반입구 오브젝트.</summary>
        public Transform MaterialIn { get; private set; }

        /// <summary>창고 라벨 (재고 수를 함께 표시).</summary>
        public UnityEngine.UIElements.Label WarehouseLabel { get; private set; }

        /// <summary>자재 반입구 라벨 (자재 수를 함께 표시).</summary>
        public UnityEngine.UIElements.Label MaterialInLabel { get; private set; }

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

        /// <summary>footprint의 바닥 중앙 월드 좌표.</summary>
        public static Vector2 FootprintCenter(GridPos pos, GridPos size)
        {
            return IsoMapper.GridToWorld(pos.X + (Mathf.Max(1, size.X) - 1) * 0.5f, pos.Y + (Mathf.Max(1, size.Y) - 1) * 0.5f);
        }

        void Build(FactoryDef factory, DataSet data, WorldLabels labels)
        {
            Factory = factory;
            BuildFloor(factory);
            float labelLift = (StationHeightPx + 22f) / PlaceholderSprites.PixelsPerUnit;

            foreach (var st in factory.Stations)
            {
                string spriteId = "station_" + st.Process;
                var t = MakeBlock(st.Id, spriteId, st.Pos, st.Footprint, StationHeightPx);
                _stations[st.Id] = t;
                var process = data.Process(st.Process);
                labels?.Add(t, new Vector3(0, labelLift, 0), Loc.Get(process.NameKey));
            }

            var wh = factory.Warehouse;
            Warehouse = MakeBlock("warehouse", "area_warehouse", wh.Pos, wh.Footprint, WarehouseHeightPx);
            WarehouseLabel = labels?.Add(Warehouse, new Vector3(0, (WarehouseHeightPx + 30f) / PlaceholderSprites.PixelsPerUnit, 0), Loc.Get("ui.factory.warehouse"));

            // 자재 반입구: 얇은 받침대 위에 자재 더미가 쌓인다 (ItemStackView)
            MaterialIn = MakeBlock("material_in", "area_material_in", factory.MaterialIn.Pos, new GridPos(1, 1), MaterialPadHeightPx);
            var mi = MaterialIn;
            MaterialInLabel = labels?.Add(mi, new Vector3(0, (MaterialPadHeightPx + 46f) / PlaceholderSprites.PixelsPerUnit, 0), Loc.Get("ui.factory.material_in"));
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
