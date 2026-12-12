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

        /// <summary>ART_SPEC 10장 플레이스홀더 색. 모르는 ID는 자홍색.</summary>
        public static Color ColorOf(string id)
        {
            switch (id)
            {
                case "station_cut": return Hex(0xC97B4A);
                case "station_edge": return Hex(0xD9A35F);
                case "station_assemble": return Hex(0x8E6B4A);
                case "station_pack": return Hex(0xB8A07A);
                case "area_warehouse": return Hex(0x6E5844);
                case "area_material_in": return Hex(0x9C8B6E);
                case "wall": return Hex(0x5A5A62);
                case "obj_cart": return Hex(0x6F8296);
                case "obj_pallet": return Hex(0xA9824F);
                case "item_raw": return Hex(0xE8D8B0);
                case "item_cut": return Hex(0xE2C08D);
                case "item_edged": return Hex(0xD8AE6E);
                case "item_assembled": return Hex(0x9C6B43);
                case "item_packed": return Hex(0xC9A46C);
                case "truck_material": return Hex(0xF0F0F0);
                case "truck_pickup": return Hex(0x2E3E6E);
                case "fx_smoke": return Hex(0xB0B0B0);
                default: return Hex(0xFF00FF);
            }
        }

        /// <summary>
        /// 아이소 블록 (footprint fx×fy 칸, 높이 heightPx). 윗면은 color, 왼쪽 면·오른쪽 면은 어둡게.
        /// 피벗은 footprint 바닥 중앙. 캐시 키는 id와 크기.
        /// </summary>
        public static Sprite Block(string id, int fx, int fy, int heightPx, Color color) => BlockCore($"{id}#{fx}x{fy}x{heightPx}", fx, fy, heightPx, color, TileW / 2);

        /// <summary>한 칸보다 작은 아이소 블록 (대차·파렛트 등). sizePx = 바닥 마름모 너비(짝수, 4의 배수 권장).</summary>
        public static Sprite MiniBlock(string id, int sizePx, int heightPx, Color color) => BlockCore($"{id}#mini{sizePx}x{heightPx}", 1, 1, heightPx, color, sizePx / 2);

        /// <summary>바닥 칸 표시 (반투명 채움 + 테두리). 피벗은 마름모 가운데. 흰색 기반이 아니라 지정 색 그대로.</summary>
        public static Sprite FloorMark(string id, Color fill, Color outline, int insetPx)
        {
            string key = $"mark#{id}";
            if (Cache.TryGetValue(key, out var cached) && cached != null) return cached;
            int w = TileW, h = TileH;
            var tex = NewTexture(w, h);
            var px = new Color32[w * h];
            float cx = w * 0.5f, cy = h * 0.5f;
            float rx = cx - insetPx, ry = cy - insetPx * 0.5f;
            float rxIn = rx - 2f, ryIn = ry - 1f;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    float dx = Mathf.Abs(x + 0.5f - cx), dy = Mathf.Abs(y + 0.5f - cy);
                    float d = dx / rx + dy / ry;
                    float dIn = dx / rxIn + dy / ryIn;
                    px[y * w + x] = d > 1f ? new Color32(0, 0, 0, 0) : (dIn > 1f ? (Color32)outline : (Color32)fill);
                }
            tex.SetPixels32(px);
            tex.Apply(false, true);
            var sprite = Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f), PixelsPerUnit, 0, SpriteMeshType.FullRect);
            sprite.name = "placeholder_" + key;
            Cache[key] = sprite;
            return sprite;
        }

        static Sprite BlockCore(string key, int fx, int fy, int heightPx, Color color, int halfW)
        {
            if (Cache.TryGetValue(key, out var cached) && cached != null) return cached;
            int halfH = halfW / 2;
            int w = (fx + fy) * halfW;
            int groundH = (fx + fy) * halfH;
            int h = groundH + heightPx;
            var tex = NewTexture(w, h);
            var px = new Color32[w * h];
            Color32 top = color;
            Color32 left = Shade(color, 0.72f);
            Color32 right = Shade(color, 0.56f);
            Color32 edge = Shade(color, 0.42f);
            // 바닥 마름모 꼭짓점 (픽셀, y 위쪽): A 위, B 오른쪽, C 아래, D 왼쪽
            float ax = fy * (float)halfW, ay = groundH;
            float bx = (fx + fy) * (float)halfW, by = groundH - fx * (float)halfH;
            float cx = fx * (float)halfW, cy = 0f;
            float dx = 0f, dy = groundH - fy * (float)halfH;
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    float sx = x + 0.5f, sy = y + 0.5f;
                    Color32 c = new Color32(0, 0, 0, 0);
                    if (InQuad(sx, sy, ax, ay + heightPx, bx, by + heightPx, cx, cy + heightPx, dx, dy + heightPx)) c = top;
                    else if (InQuad(sx, sy, dx, dy, cx, cy, cx, cy + heightPx, dx, dy + heightPx)) c = left;
                    else if (InQuad(sx, sy, cx, cy, bx, by, bx, by + heightPx, cx, cy + heightPx)) c = right;
                    px[y * w + x] = c;
                }
            }
            // 윗면 테두리 1px로 모양을 읽기 쉽게 (원본 복사본으로 판정해 번지지 않게)
            var src = (Color32[])px.Clone();
            for (int y = 1; y < h - 1; y++)
                for (int x = 1; x < w - 1; x++)
                {
                    if (!src[y * w + x].Equals(top)) continue;
                    if (!src[y * w + x - 1].Equals(top) || !src[y * w + x + 1].Equals(top) || !src[(y - 1) * w + x].Equals(top) || !src[(y + 1) * w + x].Equals(top))
                        px[y * w + x] = edge;
                }
            tex.SetPixels32(px);
            tex.Apply(false, true);
            var pivot = new Vector2((ax + cx) * 0.5f / w, (ay + cy) * 0.5f / h);
            var sprite = Sprite.Create(tex, new Rect(0, 0, w, h), pivot, PixelsPerUnit, 0, SpriteMeshType.FullRect);
            sprite.name = "placeholder_" + key;
            Cache[key] = sprite;
            return sprite;
        }

        /// <summary>흰색 원 (색은 SpriteRenderer.color로 입힌다). 피벗은 바닥 중앙.</summary>
        public static Sprite Circle(int diameter)
        {
            string key = "circle#" + diameter;
            if (Cache.TryGetValue(key, out var cached) && cached != null) return cached;
            var tex = NewTexture(diameter, diameter);
            var px = new Color32[diameter * diameter];
            float r = diameter * 0.5f;
            for (int y = 0; y < diameter; y++)
                for (int x = 0; x < diameter; x++)
                {
                    float ddx = x + 0.5f - r, ddy = y + 0.5f - r;
                    float d2 = ddx * ddx + ddy * ddy;
                    px[y * diameter + x] = d2 <= r * r ? (d2 >= (r - 1.2f) * (r - 1.2f) ? new Color32(60, 50, 40, 255) : new Color32(255, 255, 255, 255)) : new Color32(0, 0, 0, 0);
                }
            tex.SetPixels32(px);
            tex.Apply(false, true);
            var sprite = Sprite.Create(tex, new Rect(0, 0, diameter, diameter), new Vector2(0.5f, 0f), PixelsPerUnit, 0, SpriteMeshType.FullRect);
            sprite.name = "placeholder_" + key;
            Cache[key] = sprite;
            return sprite;
        }

        /// <summary>바닥에 깔리는 납작한 고리 (선택 표시). 피벗은 가운데. 흰색이라 color로 색을 입힌다.</summary>
        public static Sprite FlatRing(int width, int thickness)
        {
            string key = "ring#" + width + "#" + thickness;
            if (Cache.TryGetValue(key, out var cached) && cached != null) return cached;
            int h = width / 2;
            var tex = NewTexture(width, h);
            var px = new Color32[width * h];
            float rx = width * 0.5f, ry = h * 0.5f;
            float irx = rx - thickness, iry = ry - thickness * 0.5f;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < width; x++)
                {
                    float dx = x + 0.5f - rx, dy = y + 0.5f - ry;
                    bool outer = dx * dx / (rx * rx) + dy * dy / (ry * ry) <= 1f;
                    bool inner = dx * dx / (irx * irx) + dy * dy / (iry * iry) < 1f;
                    px[y * width + x] = outer && !inner ? new Color32(255, 255, 255, 255) : new Color32(0, 0, 0, 0);
                }
            tex.SetPixels32(px);
            tex.Apply(false, true);
            var sprite = Sprite.Create(tex, new Rect(0, 0, width, h), new Vector2(0.5f, 0.5f), PixelsPerUnit, 0, SpriteMeshType.FullRect);
            sprite.name = "placeholder_" + key;
            Cache[key] = sprite;
            return sprite;
        }

        /// <summary>테두리 있는 흰 사각형 (캐시). 색을 입히면 테두리는 같은 색의 어두운 톤이 된다. 상자가 겹쳐도 구분된다.</summary>
        public static Sprite OutlinedBox(int w, int h, Vector2 pivot)
        {
            string key = $"obox#{w}x{h}#{pivot.x}:{pivot.y}";
            if (Cache.TryGetValue(key, out var cached) && cached != null) return cached;
            var tex = NewTexture(w, h);
            var px = new Color32[w * h];
            var border = new Color32(140, 140, 140, 255);
            var fill = new Color32(255, 255, 255, 255);
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    px[y * w + x] = (x == 0 || y == 0 || x == w - 1 || y == h - 1) ? border : fill;
            tex.SetPixels32(px);
            tex.Apply(false, true);
            var sprite = Sprite.Create(tex, new Rect(0, 0, w, h), pivot, PixelsPerUnit, 0, SpriteMeshType.FullRect);
            sprite.name = "placeholder_" + key;
            Cache[key] = sprite;
            return sprite;
        }

        /// <summary>
        /// 상자 위에 겹쳐 그리는 가로 띠 (M2R2 모델 색): OutlinedBox(w, h, pivot)와 같은 크기·피벗, 테두리 안쪽 가운데 몇 줄만 흰색(색은 SpriteRenderer.color로).
        /// </summary>
        public static Sprite Band(int w, int h, Vector2 pivot)
        {
            string key = $"band#{w}x{h}#{pivot.x}:{pivot.y}";
            if (Cache.TryGetValue(key, out var cached) && cached != null) return cached;
            var tex = NewTexture(w, h);
            var px = new Color32[w * h];
            int rows = Mathf.Max(2, (h - 2) / 2), y0 = (h - rows) / 2;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    px[y * w + x] = x >= 1 && x <= w - 2 && y >= y0 && y < y0 + rows ? new Color32(255, 255, 255, 255) : new Color32(0, 0, 0, 0);
            tex.SetPixels32(px);
            tex.Apply(false, true);
            var sprite = Sprite.Create(tex, new Rect(0, 0, w, h), pivot, PixelsPerUnit, 0, SpriteMeshType.FullRect);
            sprite.name = "placeholder_" + key;
            Cache[key] = sprite;
            return sprite;
        }

        /// <summary>단색 사각형 (캐시). 색은 SpriteRenderer.color로 입히도록 흰색으로 만든다.</summary>
        public static Sprite WhiteBox(int w, int h, Vector2 pivot)
        {
            string key = $"box#{w}x{h}#{pivot.x}:{pivot.y}";
            if (Cache.TryGetValue(key, out var cached) && cached != null) return cached;
            var sprite = Box(w, h, Color.white, pivot);
            sprite.name = "placeholder_" + key;
            Cache[key] = sprite;
            return sprite;
        }

        static Color32 Shade(Color c, float k) => new Color(c.r * k, c.g * k, c.b * k, 1f);

        static bool InQuad(float px, float py, float x0, float y0, float x1, float y1, float x2, float y2, float x3, float y3)
        {
            // 볼록 사각형: 모든 변에 대해 같은 쪽에 있으면 안
            float c0 = Cross(x0, y0, x1, y1, px, py), c1 = Cross(x1, y1, x2, y2, px, py);
            float c2 = Cross(x2, y2, x3, y3, px, py), c3 = Cross(x3, y3, x0, y0, px, py);
            bool neg = c0 < 0 || c1 < 0 || c2 < 0 || c3 < 0;
            bool pos = c0 > 0 || c1 > 0 || c2 > 0 || c3 > 0;
            return !(neg && pos);
        }

        static float Cross(float ax, float ay, float bx, float by, float px, float py) => (bx - ax) * (py - ay) - (by - ay) * (px - ax);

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
