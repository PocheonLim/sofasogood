using SofaSoGood.Core.Data;
using UnityEngine;

namespace SofaSoGood.Unity.View
{
    /// <summary>공장 바닥(아이소 타일)을 그린다. M1.2에서 스테이션·창고가 추가된다.</summary>
    public sealed class FactoryView : MonoBehaviour
    {
        /// <summary>그리고 있는 공장 정의.</summary>
        public FactoryDef Factory { get; private set; }

        /// <summary>공장 뷰를 만들고 바닥 타일을 깐다.</summary>
        public static FactoryView Create(Transform parent, FactoryDef factory)
        {
            var go = new GameObject("FactoryView");
            go.transform.SetParent(parent, false);
            var view = go.AddComponent<FactoryView>();
            view.Build(factory);
            return view;
        }

        void Build(FactoryDef factory)
        {
            Factory = factory;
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
