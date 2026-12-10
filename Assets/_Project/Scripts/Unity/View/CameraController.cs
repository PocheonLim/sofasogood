using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering.Universal;

namespace SofaSoGood.Unity.View
{
    /// <summary>
    /// 정수 배율 픽셀 퍼펙트 카메라 (SPEC 2장). 기본 배율 = floor(screenH / 360), 축소 = 기본 − 1.
    /// 마우스 휠로 줌 단계 전환, 드래그로 이동, 공장 범위 밖으로는 나가지 않는다.
    /// </summary>
    public sealed class CameraController : MonoBehaviour
    {
        /// <summary>월드 기준 세로 해상도(px).</summary>
        public const int ReferenceHeight = 360;

        /// <summary>드래그로 인정하는 최소 이동(px). 그 아래는 클릭.</summary>
        public const float DragThresholdPx = 4f;

        /// <summary>카메라 중심이 그리드 경계 밖으로 나갈 수 있는 여유(유닛).</summary>
        public const float BoundsMargin = 1f;

        /// <summary>시작 화면에서 맵을 아래로 내리는 양(월드 픽셀). HUD 줄과 그 아래 라벨 높이.</summary>
        public const int StartHudOffsetPx = 16;

        Camera _camera;
        PixelPerfectCamera _ppc;
        Rect _bounds;
        Vector2 _center;
        int _zoomIndex;
        int _lastW, _lastH, _lastZoomIndex = -1;

        bool _pressing;
        bool _dragging;
        Vector2 _pressPos;
        Vector2 _lastMousePos;

        /// <summary>Unity 카메라.</summary>
        public Camera Camera => _camera;

        /// <summary>현재 줌 단계 (0 = 기본, 1 = 축소).</summary>
        public int ZoomIndex => _zoomIndex;

        /// <summary>현재 정수 배율 (화면 px / 월드 px).</summary>
        public int PixelScale => ScaleFor(RenderHeight, _zoomIndex);

        /// <summary>이번 프레임에 드래그 중인지 (클릭 판정에서 무시하기 위함).</summary>
        public bool IsDragging => _dragging;

        /// <summary>마지막 누름이 드래그로 끝났는지 (버튼을 뗀 프레임의 클릭 판정용).</summary>
        public bool LastPressWasDrag { get; private set; }

        /// <summary>화면 좌표가 UI 위면 true를 돌려주는 판정 (UI 위에서 시작한 누름은 드래그하지 않는다).</summary>
        public System.Func<Vector2, bool> PointerBlocked;

        /// <summary>카메라를 만들고 그리드 중앙을 비춘다.</summary>
        public static CameraController Create(Transform parent, int gridW, int gridH)
        {
            var go = new GameObject("Main Camera") { tag = "MainCamera" };
            go.transform.SetParent(parent, false);
            var cam = go.AddComponent<Camera>();
            cam.orthographic = true;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color32(0x2B, 0x26, 0x22, 0xFF);
            cam.nearClipPlane = -100f;
            cam.farClipPlane = 100f;
            go.AddComponent<UniversalAdditionalCameraData>();
            var ppc = go.AddComponent<PixelPerfectCamera>();
            ppc.assetsPPU = PlaceholderSprites.PixelsPerUnit;
            ppc.gridSnapping = PixelPerfectCamera.GridSnapping.PixelSnapping;
            ppc.cropFrame = PixelPerfectCamera.CropFrame.None;

            var cc = go.AddComponent<CameraController>();
            cc._camera = cam;
            cc._ppc = ppc;
            cc._bounds = IsoMapper.GridBounds(gridW, gridH);
            // 처음 화면은 맵을 HUD 높이만큼 아래로 내린다 (맨 위 파렛트 개수 라벨이 HUD에 가리지 않게)
            cc._center = cc._bounds.center + new Vector2(0, StartHudOffsetPx / (float)PlaceholderSprites.PixelsPerUnit);
            // 기본 배율에서 공장 전체가 화면에 들어오지 않으면 축소로 시작한다 (M1 침대 공장: 14x9 배치)
            if (!cc.FitsAt(0)) cc._zoomIndex = 1;
            cc.ApplyResolution(true);
            cc.ApplyPosition();
            return cc;
        }

        /// <summary>정수 배율 계산: 기본 = floor(h / 360) (최소 1), 축소 = 기본 − 1 (최소 1).</summary>
        public static int ScaleFor(int screenH, int zoomIndex)
        {
            int baseScale = Mathf.Max(1, screenH / ReferenceHeight);
            return Mathf.Max(1, baseScale - zoomIndex);
        }

        /// <summary>줌 단계 zoomIndex에서 공장 바닥 전체가 HUD 아래 화면에 들어오는지.</summary>
        bool FitsAt(int zoomIndex)
        {
            int scale = ScaleFor(RenderHeight, zoomIndex);
            float ppu = PlaceholderSprites.PixelsPerUnit * scale;
            return _bounds.width * ppu <= RenderWidth && _bounds.height * ppu + 2 * StartHudOffsetPx * scale <= RenderHeight;
        }

        int RenderWidth => _camera.targetTexture != null ? _camera.targetTexture.width : Screen.width;
        int RenderHeight => _camera.targetTexture != null ? _camera.targetTexture.height : Screen.height;

        /// <summary>줌 단계를 지정한다 (0 기본, 1 축소).</summary>
        public void SetZoom(int index)
        {
            _zoomIndex = Mathf.Clamp(index, 0, 1);
            ApplyResolution(false);
            ApplyPosition();
        }

        /// <summary>카메라 중심을 월드 좌표로 옮긴다 (경계 안으로 제한).</summary>
        public void CenterOn(Vector2 world)
        {
            _center = world;
            ApplyPosition();
        }

        void LateUpdate()
        {
            HandleInput();
            ApplyResolution(false);
            ApplyPosition();
        }

        void HandleInput()
        {
            var mouse = Mouse.current;
            if (mouse == null) return;

            float scroll = mouse.scroll.ReadValue().y;
            if (scroll != 0 && PointerBlocked != null && PointerBlocked(mouse.position.ReadValue())) scroll = 0;
            if (scroll > 0.01f) SetZoom(0);
            else if (scroll < -0.01f) SetZoom(1);

            Vector2 pos = mouse.position.ReadValue();
            bool down = mouse.leftButton.isPressed || mouse.rightButton.isPressed || mouse.middleButton.isPressed;
            if (down && !_pressing)
            {
                if (PointerBlocked != null && PointerBlocked(pos)) return;
                _pressing = true;
                _dragging = false;
                LastPressWasDrag = false;
                _pressPos = pos;
                _lastMousePos = pos;
            }
            else if (down && _pressing)
            {
                if (!_dragging && (pos - _pressPos).sqrMagnitude >= DragThresholdPx * DragThresholdPx)
                {
                    _dragging = true;
                    LastPressWasDrag = true;
                }
                if (_dragging)
                {
                    Vector2 deltaPx = pos - _lastMousePos;
                    float unitsPerPx = 1f / (PlaceholderSprites.PixelsPerUnit * PixelScale);
                    _center -= deltaPx * unitsPerPx;
                }
                _lastMousePos = pos;
            }
            else if (!down)
            {
                _pressing = false;
                _dragging = false;
            }
        }

        void ApplyResolution(bool force)
        {
            int w = RenderWidth, h = RenderHeight;
            if (!force && w == _lastW && h == _lastH && _zoomIndex == _lastZoomIndex) return;
            _lastW = w;
            _lastH = h;
            _lastZoomIndex = _zoomIndex;
            // 기준 해상도 = 화면 / 배율 → PPC가 정확히 그 정수 배율을 고른다.
            int scale = ScaleFor(h, _zoomIndex);
            _ppc.refResolutionX = Mathf.Max(1, w / scale);
            _ppc.refResolutionY = Mathf.Max(1, h / scale);
            _camera.orthographicSize = h / (2f * PlaceholderSprites.PixelsPerUnit * scale);
        }

        void ApplyPosition()
        {
            float xMin = _bounds.xMin - BoundsMargin, xMax = _bounds.xMax + BoundsMargin;
            float yMin = _bounds.yMin - BoundsMargin, yMax = _bounds.yMax + BoundsMargin;
            _center.x = Mathf.Clamp(_center.x, xMin, xMax);
            _center.y = Mathf.Clamp(_center.y, yMin, yMax);
            // 월드 1px 단위로 스냅해 도트가 흔들리지 않게 한다.
            float ppu = PlaceholderSprites.PixelsPerUnit;
            var snapped = new Vector3(Mathf.Round(_center.x * ppu) / ppu, Mathf.Round(_center.y * ppu) / ppu, -10f);
            transform.position = snapped;
        }
    }
}
