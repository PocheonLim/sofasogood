using System.Collections.Generic;
using SofaSoGood.Unity.UI;
using UnityEngine;
using UnityEngine.UIElements;

namespace SofaSoGood.Unity.View
{
    /// <summary>월드 위치를 따라가는 UI Toolkit 라벨 (스테이션 이름, 버퍼 개수 등). 위치만 매 프레임 갱신한다.</summary>
    public sealed class WorldLabels : MonoBehaviour
    {
        sealed class Entry
        {
            public Label Label;
            public Transform Anchor;
            public Vector3 Offset;
        }

        readonly List<Entry> _entries = new List<Entry>();
        UIRoot _ui;
        Camera _camera;

        /// <summary>라벨 층을 만든다.</summary>
        public static WorldLabels Create(Transform parent, UIRoot ui, Camera camera)
        {
            var go = new GameObject("WorldLabels");
            go.transform.SetParent(parent, false);
            var w = go.AddComponent<WorldLabels>();
            w._ui = ui;
            w._camera = camera;
            return w;
        }

        /// <summary>앵커 위치 + 월드 오프셋에 라벨을 붙인다. 글자 가운데 아래가 그 점에 온다.</summary>
        public Label Add(Transform anchor, Vector3 offset, string text, string extraClass = null)
        {
            var label = new Label(text) { pickingMode = PickingMode.Ignore };
            label.AddToClassList("world-label");
            if (extraClass != null) label.AddToClassList(extraClass);
            label.style.translate = new Translate(Length.Percent(-50), Length.Percent(-100));
            _ui.WorldLayer.Add(label);
            _entries.Add(new Entry { Label = label, Anchor = anchor, Offset = offset });
            return label;
        }

        /// <summary>라벨의 월드 오프셋을 바꾼다 (쌓인 높이가 바뀔 때만 부른다).</summary>
        public void SetOffset(Label label, Vector3 offset)
        {
            for (int i = 0; i < _entries.Count; i++)
                if (_entries[i].Label == label) { _entries[i].Offset = offset; return; }
        }

        void LateUpdate()
        {
            if (_camera == null) return;
            for (int i = 0; i < _entries.Count; i++)
            {
                var e = _entries[i];
                bool visible = e.Anchor != null && e.Anchor.gameObject.activeInHierarchy;
                // display는 라벨 주인이 내용에 따라 켜고 끈다. 여기서는 앵커가 꺼졌을 때만 숨긴다.
                e.Label.style.visibility = visible ? Visibility.Visible : Visibility.Hidden;
                if (!visible) continue;
                var p = _ui.WorldToPanel(_camera, e.Anchor.position + e.Offset);
                e.Label.style.left = Mathf.Round(p.x);
                e.Label.style.top = Mathf.Round(p.y);
            }
        }
    }
}
