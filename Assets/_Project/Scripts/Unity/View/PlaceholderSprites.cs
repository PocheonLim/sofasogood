using System.Collections.Generic;
using UnityEngine;

namespace SofaSoGood.Unity.View
{
    /// <summary>아트가 없을 때 쓰는 박스·원·마름모 스프라이트를 코드로 만든다 (ART_SPEC 10장 색).</summary>
    public static class PlaceholderSprites
    {
        /// <summary>스프라이트 PPU (ART_SPEC 2장).</summary>
        public const int PixelsPerUnit = 64;

        const int TileW = 64;
        const int TileH = 32;

        static readonly Dictionary<string, Sprite> Cache = new Dictionary<string, Sprite>();
        static readonly HashSet<string> WarnedUnknown = new HashSet<string>();

        /// <summary>ID에 맞는 플레이스홀더. 모르는 ID면 자홍색 상자.</summary>
        public static Sprite Get(string id)
        {
            if (Cache.TryGetValue(id, out var s) && s != null) return s;
            s = Create(id);
            s.name = "placeholder_" + id;
            Cache[id] = s;
            return s;
        }

        static Sprite Create(string id)
        {
            switch (id)
            {
                case "tile_floor": return Diamond(Hex(0x8C8C8C));
                case "tile_floor_alt": return Diamond(Hex(0x7A7A7A));
                default:
                    if (WarnedUnknown.Add(id)) Debug.LogWarning($"[PlaceholderSprites] 정의되지 않은 ID: {id}");
                    return Box(16, 16, Hex(0xFF00FF), new Vector2(0.5f, 0f));
            }
        }

        /// <summary>64×32 마름모 바닥 타일 (2:1 기울기, 피벗 중앙).</summary>
        public static Sprite Diamond(Color fill)
        {
            var tex = NewTexture(TileW, TileH);
            var px = new Color32[TileW * TileH];
            Color32 c = fill;
            Color32 clear = new Color32(0, 0, 0, 0);
            for (int y = 0; y < TileH; y++)
            {
                // 위아래 대칭: 가운데 두 줄이 가장 넓다. 한 줄 내려갈 때 양쪽으로 2px씩 넓어진다 (2:1).
                int row = y < TileH / 2 ? y : TileH - 1 - y;
                int half = 2 * (row + 1);
                for (int x = 0; x < TileW; x++)
                {
                    bool inside = x >= TileW / 2 - half && x < TileW / 2 + half;
                    px[y * TileW + x] = inside ? c : clear;
                }
            }
            tex.SetPixels32(px);
            tex.Apply(false, true);
            return Sprite.Create(tex, new Rect(0, 0, TileW, TileH), new Vector2(0.5f, 0.5f), PixelsPerUnit, 0, SpriteMeshType.FullRect);
        }

        /// <summary>단색 사각형. pivot은 0~1 (바닥 중앙 = (0.5, 0)).</summary>
        public static Sprite Box(int w, int h, Color fill, Vector2 pivot)
        {
            var tex = NewTexture(w, h);
            var px = new Color32[w * h];
            Color32 c = fill;
            for (int i = 0; i < px.Length; i++) px[i] = c;
            tex.SetPixels32(px);
            tex.Apply(false, true);
            return Sprite.Create(tex, new Rect(0, 0, w, h), pivot, PixelsPerUnit, 0, SpriteMeshType.FullRect);
        }

        static Texture2D NewTexture(int w, int h)
        {
            return new Texture2D(w, h, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
                name = "placeholder",
            };
        }

        static Color Hex(int rgb) => new Color32((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255);
    }
}
