using System.Collections.Generic;
using UnityEngine;

namespace SofaSoGood.Unity.View
{
    /// <summary>모든 시각 요소를 ID로 찾는다. 등록된 아트가 없으면 PlaceholderSprites를 쓴다.</summary>
    public static class SpriteCatalog
    {
        static readonly Dictionary<string, Sprite> Sprites = new Dictionary<string, Sprite>();

        /// <summary>ID로 스프라이트를 찾는다. 없으면 플레이스홀더.</summary>
        public static Sprite Get(string id)
        {
            if (Sprites.TryGetValue(id, out var s) && s != null) return s;
            return PlaceholderSprites.Get(id);
        }

        /// <summary>ID로 스프라이트를 찾는다. 없으면 placeholder가 만든 스프라이트.</summary>
        public static Sprite Get(string id, System.Func<Sprite> placeholder)
        {
            if (Sprites.TryGetValue(id, out var s) && s != null) return s;
            return placeholder();
        }

        /// <summary>아트가 등록되어 있는지.</summary>
        public static bool HasArt(string id) => Sprites.ContainsKey(id);

        /// <summary>아트 스프라이트를 등록한다 (아트 로딩은 M7에서 연결).</summary>
        public static void Register(string id, Sprite sprite)
        {
            if (!string.IsNullOrEmpty(id) && sprite != null) Sprites[id] = sprite;
        }
    }
}
