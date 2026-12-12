using System.Collections.Generic;
using SofaSoGood.Core.Data;
using UnityEngine;

namespace SofaSoGood.Unity.View
{
    /// <summary>모델 표시 색 (models.json color, M2R2). 모델이 아닌 제품은 색이 없다.</summary>
    public static class ModelColors
    {
        static readonly Dictionary<string, Color?> Cache = new Dictionary<string, Color?>();
        static DataSet _for;

        /// <summary>제품(모델) ID의 표시 색. 없으면 false.</summary>
        public static bool TryGet(DataSet d, string productId, out Color color)
        {
            if (!ReferenceEquals(_for, d)) { Cache.Clear(); _for = d; }
            color = default;
            if (productId == null) return false;
            if (!Cache.TryGetValue(productId, out var c))
            {
                var m = d.Business?.Model(productId);
                c = m != null && ColorUtility.TryParseHtmlString(m.Color, out var parsed) ? parsed : (Color?)null;
                Cache[productId] = c;
            }
            if (!c.HasValue) return false;
            color = c.Value;
            return true;
        }
    }
}
