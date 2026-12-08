using UnityEngine;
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

        /// <summary>도트 폰트가 들어오기 전까지 쓰는 OS 한글 폰트 후보 (M7 전 임시).</summary>
        static readonly string[] FallbackFontFamilies = { "Malgun Gothic", "Apple SD Gothic Neo", "Noto Sans CJK KR", "Noto Sans KR" };

        static FontAsset _fallbackFont;

        PanelSettings _panel;
        UIDocument _document;
        int _lastH = -1;

        /// <summary>최상위 VisualElement.</summary>
        public VisualElement Root => _document.rootVisualElement;

        /// <summary>패널 설정.</summary>
        public PanelSettings Panel => _panel;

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

        void ApplyFont()
        {
            if (_fallbackFont == null)
            {
                foreach (var family in FallbackFontFamilies)
                {
                    _fallbackFont = FontAsset.CreateFontAsset(family, "Regular");
                    if (_fallbackFont != null) break;
                }
                if (_fallbackFont == null) Debug.LogWarning("[UIRoot] 한글 폰트를 찾지 못했습니다. 기본 폰트를 씁니다.");
            }
            if (_fallbackFont != null)
                Root.style.unityFontDefinition = new StyleFontDefinition(FontDefinition.FromSDFFont(_fallbackFont));
        }
    }
}
