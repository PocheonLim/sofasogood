using SofaSoGood.Core.Data;
using SofaSoGood.Unity.View;
using UnityEngine.UIElements;

namespace SofaSoGood.Unity.UI
{
    /// <summary>모델 이름 옆 색 칩 (M2R2): models.json color. 모델이 아니면 칩 없이 이름만.</summary>
    public static class ModelChip
    {
        /// <summary>칩 하나 (색이 없으면 null).</summary>
        public static VisualElement Chip(DataSet d, string productId)
        {
            if (!ModelColors.TryGet(d, productId, out var c)) return null;
            var chip = new VisualElement();
            chip.AddToClassList("color-chip");
            chip.style.backgroundColor = c;
            return chip;
        }

        /// <summary>줄에 칩과 이름 라벨을 붙인다.</summary>
        public static void Add(VisualElement line, DataSet d, string productId, string text, string labelClass)
        {
            var chip = Chip(d, productId);
            if (chip != null) line.Add(chip);
            var l = new Label(text);
            l.AddToClassList(labelClass);
            l.AddToClassList("chip-name");
            line.Add(l);
        }

        /// <summary>칩을 붙일 가로 줄.</summary>
        public static VisualElement Line()
        {
            var v = new VisualElement();
            v.AddToClassList("chip-line");
            return v;
        }
    }
}
