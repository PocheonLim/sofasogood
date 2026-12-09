using System.Collections.Generic;
using SofaSoGood.Core.Data;
using SofaSoGood.Unity.Localization;
using UnityEngine;
using UnityEngine.UIElements;

namespace SofaSoGood.Unity.UI
{
    /// <summary>데이터 검증 실패 시 오류 목록을 보여 주는 화면 (SPEC 6장).</summary>
    public static class DataErrorScreen
    {
        /// <summary>한 화면에 보여 줄 최대 줄 수 (나머지는 개수만 표시).</summary>
        public const int MaxLines = 200;

        /// <summary>오류 목록 화면을 UI 루트에 띄운다.</summary>
        public static VisualElement Show(UIRoot ui, IReadOnlyList<DataError> errors)
        {
            var screen = new VisualElement { name = "data-error-screen" };
            screen.style.position = Position.Absolute;
            screen.style.left = 0; screen.style.right = 0; screen.style.top = 0; screen.style.bottom = 0;
            screen.style.backgroundColor = (Color)new Color32(0x1E, 0x1A, 0x17, 0xF0);
            screen.style.paddingLeft = 16; screen.style.paddingRight = 16;
            screen.style.paddingTop = 12; screen.style.paddingBottom = 12;

            var title = new Label(Loc.Get("ui.error.data.title")) { name = "title" };
            title.style.fontSize = UIRoot.BaseFontSize * 2;
            title.style.color = (Color)new Color32(0xF2, 0x8B, 0x6B, 0xFF);
                        screen.Add(title);

            var hint = new Label(Loc.Get("ui.error.data.hint", errors.Count)) { name = "hint" };
            hint.style.fontSize = UIRoot.BaseFontSize;
            hint.style.color = (Color)new Color32(0xD8, 0xCF, 0xC4, 0xFF);
            hint.style.marginBottom = 8;
            hint.style.whiteSpace = WhiteSpace.Normal;
            screen.Add(hint);

            var list = new ScrollView(ScrollViewMode.Vertical) { name = "errors" };
            list.style.flexGrow = 1;
            int n = Mathf.Min(errors.Count, MaxLines);
            for (int i = 0; i < n; i++)
            {
                var e = errors[i];
                var line = new Label(Loc.Get(e.Code, e.File, e.Where, e.Detail));
                line.style.fontSize = UIRoot.BaseFontSize;
                line.style.color = Color.white;
                line.style.whiteSpace = WhiteSpace.Normal;
                line.style.marginBottom = 2;
                list.Add(line);
            }
            if (errors.Count > n)
                list.Add(new Label(Loc.Get("ui.error.data.more", errors.Count - n)));
            screen.Add(list);

            ui.Root.Add(screen);
            return screen;
        }
    }
}
