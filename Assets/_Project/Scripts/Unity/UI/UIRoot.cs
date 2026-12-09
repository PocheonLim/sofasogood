using UnityEngine;
using System.Collections.Generic;
using UnityEngine.TextCore.LowLevel;
using UnityEngine.TextCore.Text;
using UnityEngine.UIElements;

namespace SofaSoGood.Unity.UI
{
    /// <summary>
    /// UI Toolkit 루트. PanelSettings와 UIDocument를 코드로 만든다.
    /// Scale Mode = Constant Pixel Size, scale = max(1, round(screenH / 540)) (SPEC 2장).
    /// </summary>
    public sealed class UIRoot : MonoBehaviour
    {
        /// <summary>UI 배율 기준 세로 해상도.</summary>
        public const float ScaleReferenceHeight = 540f;

        /// <summary>Resources 안의 기본 테마 경로.</summary>
        public const string ThemeResourcePath = "UI/DefaultTheme";

        /// <summary>Resources 안의 공통 스타일시트 경로.</summary>
        public const string CommonStylePath = "UI/Common";

        /// <summary>기본 도트 폰트 (Fusion Pixel 12px Proportional, KR). Resources 기준 경로.</summary>
        public const string FontResourcePath = "FusionPixel12/fusion-pixel-12px-proportional-ko";

        /// <summary>도트 폰트의 기준 크기(px). UI 글자 크기는 이 값의 정수배만 쓴다.</summary>
        public const int BaseFontSize = 12;

        const int FontAtlasSize = 2048;
        const int FontSamplingScale = 4;
        const int FontAtlasPadding = 6;

        /// <summary>도트 폰트에 없는 글자를 위한 OS 폰트 후보 (대체용).</summary>
        static readonly string[] FallbackFontFamilies = { "Malgun Gothic", "Apple SD Gothic Neo", "Noto Sans CJK KR", "Noto Sans KR" };

        static FontAsset _font;

        PanelSettings _panel;
        UIDocument _document;
        int _lastH = -1;

        /// <summary>최상위 VisualElement.</summary>
        public VisualElement Root => _document.rootVisualElement;

        /// <summary>패널 설정.</summary>
        public PanelSettings Panel => _panel;

        /// <summary>월드 위치를 따라가는 라벨·떠오르는 글자를 담는 층 (HUD 아래).</summary>
        public VisualElement WorldLayer { get; private set; }

        /// <summary>화면 좌표(좌하단 원점, Input System 기준)가 클릭 가능한 UI 위에 있는지.</summary>
        public bool IsPointerOverUI(Vector2 screenPos)
        {
            var panel = Root?.panel;
            if (panel == null) return false;
            float scale = _panel.scale > 0 ? _panel.scale : 1f;
            var p = new Vector2(screenPos.x / scale, (Screen.height - screenPos.y) / scale);
            var picked = panel.Pick(p);
            return picked != null && picked != Root && picked != WorldLayer;
        }

        /// <summary>월드 좌표 → 패널 좌표. 화면·캡처 텍스처 어느 쪽이든 렌더 높이와 패널 배율로 직접 계산한다.</summary>
        public Vector2 WorldToPanel(Camera cam, Vector3 world)
        {
            var sp = cam.WorldToScreenPoint(world);
            float h = cam.targetTexture != null ? cam.targetTexture.height : Screen.height;
            float scale = _panel.scale > 0 ? _panel.scale : 1f;
            return new Vector2(sp.x / scale, (h - sp.y) / scale);
        }

        /// <summary>UI 루트를 만든다.</summary>
        public static UIRoot Create(Transform parent)
        {
            var go = new GameObject("UIRoot");
            go.transform.SetParent(parent, false);

            var panel = ScriptableObject.CreateInstance<PanelSettings>();
            panel.name = "RuntimePanelSettings";
            panel.themeStyleSheet = Resources.Load<ThemeStyleSheet>(ThemeResourcePath);
            if (panel.themeStyleSheet == null) Debug.LogWarning($"[UIRoot] 테마를 찾지 못했습니다: Resources/{ThemeResourcePath}");
            panel.scaleMode = PanelScaleMode.ConstantPixelSize;

            var doc = go.AddComponent<UIDocument>();
            doc.panelSettings = panel;

            var ui = go.AddComponent<UIRoot>();
            ui._panel = panel;
            ui._document = doc;
            ui.ApplyScale();
            ui.ApplyFont();
            var common = Resources.Load<StyleSheet>(CommonStylePath);
            if (common != null) ui.Root.styleSheets.Add(common);
            ui.Root.pickingMode = PickingMode.Ignore;
            ui.WorldLayer = new VisualElement { name = "world-layer", pickingMode = PickingMode.Ignore };
            ui.WorldLayer.AddToClassList("world-layer");
            ui.Root.Add(ui.WorldLayer);
            return ui;
        }

        /// <summary>UI 배율 계산.</summary>
        public static float ScaleFor(int screenH) => Mathf.Max(1f, Mathf.Round(screenH / ScaleReferenceHeight));

        /// <summary>캡처용: UI를 화면 대신 지정 텍스처에 투명 배경으로 그린다. null이면 화면으로 되돌린다.</summary>
        public void SetTargetTexture(RenderTexture rt)
        {
            _panel.targetTexture = rt;
            _panel.clearColor = rt != null;
            _panel.colorClearValue = new Color(0, 0, 0, 0);
            _lastH = -1;
            ApplyScale();
        }

        int RenderHeight => _panel.targetTexture != null ? _panel.targetTexture.height : Screen.height;

        void Update() => ApplyScale();

        void ApplyScale()
        {
            int h = RenderHeight;
            if (h == _lastH) return;
            _lastH = h;
            _panel.scale = ScaleFor(h);
        }

        /// <summary>UI 전체에 쓰는 폰트 에셋 (도트 폰트 + OS 폰트 대체).</summary>
        public static FontAsset Font
        {
            get
            {
                if (_font == null) _font = CreateFont();
                return _font;
            }
        }

        static FontAsset CreateFont()
        {
            FontAsset fallback = null;
            foreach (var family in FallbackFontFamilies)
            {
                fallback = FontAsset.CreateFontAsset(family, "Regular");
                if (fallback != null) break;
            }

            var ttf = Resources.Load<Font>(FontResourcePath);
            if (ttf == null)
            {
                Debug.LogWarning($"[UIRoot] 도트 폰트를 찾지 못했습니다: Resources/{FontResourcePath}");
                return fallback;
            }
            // UI Toolkit은 비트맵(RASTER) 폰트 에셋을 제대로 그리지 못한다. 도트 외곽선을 기준 크기의 정수배로 SDF 샘플링하면
            // 정수 배율에서 선명하게 나온다.
            var fa = FontAsset.CreateFontAsset(ttf, BaseFontSize * FontSamplingScale, FontAtlasPadding, GlyphRenderMode.SDFAA, FontAtlasSize, FontAtlasSize, AtlasPopulationMode.Dynamic, true);
            if (fa == null) return fallback;
            fa.name = "FusionPixel12_KR";
            if (fallback != null) fa.fallbackFontAssetTable = new List<FontAsset> { fallback };
            return fa;
        }

        void ApplyFont()
        {
            var font = Font;
            if (font != null) Root.style.unityFontDefinition = new StyleFontDefinition(FontDefinition.FromSDFFont(font));
            Root.style.fontSize = BaseFontSize;
        }
    }
}
