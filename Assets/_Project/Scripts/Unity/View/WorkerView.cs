using System.Collections.Generic;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Sim;
using SofaSoGood.Core.Systems;
using SofaSoGood.Unity.Localization;
using UnityEngine;
using UnityEngine.UIElements;

namespace SofaSoGood.Unity.View
{
    /// <summary>
    /// 직원 원(상태별 색), 스텝 사이 보간, 선택 표시와 이름 라벨, 처리 완료 "+1" 떠오르기 (SPEC 8).
    /// </summary>
    public sealed class WorkerView : MonoBehaviour
    {
        const int BodyDiameterPx = 12;
        const float FloatSeconds = 0.9f;
        const float FloatRisePx = 14f;
        const int CarryBoxW = 16, CarryBoxH = 12, CarryBoxRaisePx = 8;
        const float PairSideTiles = 0.5f; // 2인 운반: 물건 칸에서 진행 방향에 수직으로 양옆 반 칸 (시뮬레이션 위치는 물건 칸 하나)

        static readonly Color WorkingColor = new Color32(0x5B, 0xB0, 0x5B, 0xFF);
        static readonly Color WalkingColor = new Color32(0x5B, 0x8B, 0xD0, 0xFF);
        static readonly Color HaulingColor = new Color32(0x6C, 0xC8, 0xE8, 0xFF);
        static readonly Color IdleColor = new Color32(0x5C, 0x5C, 0x64, 0xFF); // 바닥 회색과 구분되는 진한 회색
        static readonly Color HelpingColor = new Color32(0xE0, 0x90, 0x40, 0xFF);
        static readonly Color SelectColor = new Color32(0xFF, 0xD8, 0x50, 0xFF);

        sealed class Body
        {
            public int WorkerId;
            public Transform Root;
            public SpriteRenderer Sprite;
            public SpriteRenderer Box; // 손으로 들고 있는 조립품
            public SpriteRenderer Band; // 들고 있는 물건의 모델 색 띠 (M2R2)
            public SpriteRenderer Face; // 바라보는 쪽 표시 점
            public Vector2 PairPerp = new Vector2(0, 1); // 2인 운반: 진행 방향에 수직인 단위 벡터 (멈춰 있으면 마지막 값)
            int _fx = 99, _fy = 99;
            /// <summary>방향이 바뀌었을 때만 true.</summary>
            public bool SetFace(int fx, int fy) { if (fx == _fx && fy == _fy) return false; _fx = fx; _fy = fy; return true; }
        }

        const int FaceDotPx = 3;
        const float FaceOffsetTiles = 0.22f;
        static readonly Color FaceColor = new Color32(0x2A, 0x22, 0x1C, 0xFF);
        readonly Dictionary<int, Sprite> _faceSprites = new Dictionary<int, Sprite>();

        /// <summary>바라보는 방향(fx, fy) 쪽으로 몸 가운데에서 비켜난 점. 피벗을 옮겨 정렬점은 몸과 같게 둔다.</summary>
        Sprite FaceSprite(int fx, int fy)
        {
            int key = (fx + 1) * 3 + (fy + 1);
            if (_faceSprites.TryGetValue(key, out var sp)) return sp;
            var off = (IsoMapper.GridToWorld(fx * FaceOffsetTiles, fy * FaceOffsetTiles) - IsoMapper.GridToWorld(0, 0)) * PlaceholderSprites.PixelsPerUnit;
            float cy = BodyDiameterPx * 0.5f - FaceDotPx * 0.5f + off.y;
            sp = PlaceholderSprites.WhiteBox(FaceDotPx, FaceDotPx, new Vector2(0.5f - off.x / FaceDotPx, -cy / FaceDotPx));
            _faceSprites[key] = sp;
            return sp;
        }

        sealed class Floater
        {
            public Transform Anchor;
            public Label Label;
            public float Age = -1;
            public Vector3 Start;
        }

        readonly List<Body> _bodies = new List<Body>();
        readonly List<Floater> _floaters = new List<Floater>();
        Simulation _sim;
        WorldLabels _labels;
        System.Func<float> _alpha;
        System.Func<IReadOnlyList<SimEvent>> _events;
        SpriteRenderer _ring;
        Transform _nameAnchor;
        Label _nameLabel;
        int _shownNameFor = -1;
        Sprite _carrySprite;
        readonly Dictionary<string, string> _colorIds = new Dictionary<string, string>();
        string _shownAssignment;

        /// <summary>선택된 직원 ID. 없으면 -1.</summary>
        public int SelectedId { get; private set; } = -1;

        /// <summary>뷰를 만든다. alpha는 스텝 보간 비율, events는 이번 프레임 SimEvent.</summary>
        public static WorkerView Create(Transform parent, Simulation sim, WorldLabels labels, System.Func<float> alpha, System.Func<IReadOnlyList<SimEvent>> events)
        {
            var go = new GameObject("WorkerView");
            go.transform.SetParent(parent, false);
            var v = go.AddComponent<WorkerView>();
            v._sim = sim;
            v._labels = labels;
            v._alpha = alpha;
            v._events = events;
            v._ring = new GameObject("select_ring").AddComponent<SpriteRenderer>();
            v._ring.transform.SetParent(go.transform, false);
            v._ring.sprite = PlaceholderSprites.FlatRing(20, 2);
            v._ring.color = SelectColor;
            v._ring.sortingOrder = SortOrders.Objects - 1;
            v._ring.enabled = false;
            v._nameAnchor = new GameObject("select_name").transform;
            v._nameAnchor.SetParent(go.transform, false);
            // 이름은 발밑 아래에 단다 (머리 위는 버퍼 상자·진행 바와 겹친다)
            v._nameLabel = labels.Add(v._nameAnchor, new Vector3(0, -8f / PlaceholderSprites.PixelsPerUnit, 0), string.Empty, "worker-name");
            v._nameLabel.style.translate = new Translate(Length.Percent(-50), 0);
            v._nameLabel.style.display = DisplayStyle.None;
            return v;
        }

        /// <summary>직원을 선택한다 (-1이면 해제).</summary>
        public void Select(int workerId)
        {
            SelectedId = _sim.State.Worker(workerId) != null ? workerId : -1;
            _shownNameFor = -2;
        }

        /// <summary>월드 좌표에서 가장 가까운(앞쪽) 직원 ID. 없으면 -1.</summary>
        public int HitTest(Vector2 world)
        {
            float r = (BodyDiameterPx * 0.5f + 2f) / PlaceholderSprites.PixelsPerUnit;
            int best = -1;
            float bestY = float.MaxValue;
            for (int i = 0; i < _bodies.Count; i++)
            {
                var b = _bodies[i];
                Vector2 c = (Vector2)b.Root.position + new Vector2(0, BodyDiameterPx * 0.5f / PlaceholderSprites.PixelsPerUnit);
                if ((world - c).sqrMagnitude > r * r) continue;
                if (b.Root.position.y < bestY)
                {
                    bestY = b.Root.position.y;
                    best = b.WorkerId;
                }
            }
            return best;
        }

        void LateUpdate()
        {
            if (_sim == null) return;
            var workers = _sim.State.Workers;
            while (_bodies.Count < workers.Count) _bodies.Add(NewBody());
            float a = Mathf.Clamp01(_alpha());
            for (int i = 0; i < _bodies.Count; i++)
            {
                var b = _bodies[i];
                bool on = i < workers.Count;
                if (b.Root.gameObject.activeSelf != on) b.Root.gameObject.SetActive(on);
                if (!on) continue;
                var w = workers[i];
                b.WorkerId = w.Id;
                float gx = Mathf.Lerp((float)w.PrevX, (float)w.X, a);
                float gy = Mathf.Lerp((float)w.PrevY, (float)w.Y, a);
                var t = w.Task;
                if (IsPair(t))
                {
                    // M1.10R: 물건 칸 기준으로 길을 찾고, 두 사람은 진행 방향에 수직으로 양옆 반 칸에 그린다 (리더 +, 함께 드는 사람 −)
                    var dir = new Vector2((float)(w.X - w.PrevX), (float)(w.Y - w.PrevY));
                    if (dir.sqrMagnitude > 1e-8f) { dir.Normalize(); b.PairPerp = new Vector2(-dir.y, dir.x); if (b.PairPerp.y < 0 || (b.PairPerp.y == 0 && b.PairPerp.x < 0)) b.PairPerp = -b.PairPerp; }
                    float sgn = t.Phase == HaulPhase.PairFollow ? -1f : 1f;
                    gx += b.PairPerp.x * PairSideTiles * sgn;
                    gy += b.PairPerp.y * PairSideTiles * sgn;
                }
                b.Root.localPosition = IsoMapper.GridToWorld(gx, gy);
                b.Sprite.color = ColorFor(w);
                if (b.SetFace(w.FaceX, w.FaceY)) b.Face.sprite = FaceSprite(w.FaceX, w.FaceY);
                UpdateCarryBox(b, w);
            }
            UpdateSelection(workers);
            SpawnFloaters();
            UpdateFloaters();
        }

        static bool IsPair(HaulTask t) => t != null && (t.Kind == HaulKind.PairCarry || (t.Kind == HaulKind.CarryOut && t.PartnerId >= 0)) && (t.Phase == HaulPhase.CarryOutWalk || t.Phase == HaulPhase.PairFollow);

        /// <summary>들고 걷는 동안 머리 위에 조립품 상자. 2인 운반·2인 들기는 앞사람 쪽에 두 사람 사이로 그린다.</summary>
        void UpdateCarryBox(Body b, Worker w)
        {
            var t = w.Task;
            bool on = t != null && (t.Phase == HaulPhase.CarryToTable || t.Phase == HaulPhase.CarryOutWalk) && t.ItemId >= 0 && _sim.State.Item(t.ItemId).State == ItemState.Carried;
            int itemId = on ? t.ItemId : -1;
            if (!on && t != null && (t.Kind == HaulKind.TruckLoad || t.Kind == HaulKind.HandCarry) && t.Load.Count > 0) { on = true; itemId = t.Load[0]; } // 상차: 손에 든 포장품 (M1.6)
            // 2인 들기 (M1 침대 공장): 앞사람 쪽에서 물건 칸에 그린다. 짝은 그리지 않는다
            bool lift = t != null && t.Kind == HaulKind.Lift && t.Leader && t.Phase == HaulPhase.LiftCarry && t.ItemId >= 0 && _sim.State.Item(t.ItemId).State == ItemState.Carried;
            if (lift) { on = true; itemId = t.ItemId; }
            if (b.Box.enabled != on) b.Box.enabled = on;
            var it = on ? _sim.State.Item(itemId) : null;
            bool band = on && ModelColors.TryGet(_sim.Data, it.ProductId, out var bandColor) && SetColor(b.Band, bandColor);
            if (b.Band.enabled != band) b.Band.enabled = band;
            if (!on) return;
            string key = it.ProductId + "#" + it.StepIndex;
            if (!_colorIds.TryGetValue(key, out var id)) { id = "item_" + ProductionOps.Stage(_sim.Data, it); _colorIds[key] = id; }
            b.Box.color = PlaceholderSprites.ColorOf(id);
            // 2인 운반이면 상자는 리더 몸에서 반 칸 되돌아간 가운데(물건 칸)에 그린다
            var side = IsPair(t) ? -b.PairPerp * PairSideTiles : lift && !t.Solo ? LiftSide(w) : Vector2.zero;
            var off = IsoMapper.GridToWorld(side.x, side.y) - IsoMapper.GridToWorld(0, 0);
            b.Box.transform.localPosition = new Vector3(off.x, off.y + (float)(BodyDiameterPx + CarryBoxRaisePx - CarryBoxH) / PlaceholderSprites.PixelsPerUnit, 0);
        }

        static bool SetColor(SpriteRenderer r, Color c)
        {
            r.color = c;
            return true;
        }

        /// <summary>앞사람에서 둘이 든 물건까지의 칸 차이.</summary>
        static Vector2 LiftSide(Worker w)
        {
            WorkerSystem.LiftItemPos(w, out double x, out double y);
            return new Vector2((float)(x - w.X), (float)(y - w.Y));
        }

        /// <summary>직원 상태 색 (물류 담당 초상도 같은 색을 쓴다).</summary>
        public static Color ColorFor(Worker w)
        {
            switch (w.State)
            {
                case WorkerState.Working: return w.Helping ? HelpingColor : WorkingColor;
                case WorkerState.Walking: return WalkingColor;
                case WorkerState.Hauling:
                case WorkerState.Handling:
                case WorkerState.Carrying:
                case WorkerState.PairCarrying:
                case WorkerState.Unloading:
                case WorkerState.Loading: return HaulingColor;
                default: return IdleColor;
            }
        }

        void UpdateSelection(List<Worker> workers)
        {
            Body sel = null;
            Worker sw = null;
            for (int i = 0; i < workers.Count && i < _bodies.Count; i++)
                if (workers[i].Id == SelectedId) { sel = _bodies[i]; sw = workers[i]; }
            bool on = sel != null;
            if (_ring.enabled != on) _ring.enabled = on;
            if (!on)
            {
                if (_shownNameFor != -1) { _nameLabel.style.display = DisplayStyle.None; _shownNameFor = -1; }
                SelectedId = -1;
                return;
            }
            _ring.transform.position = sel.Root.position;
            _nameAnchor.position = sel.Root.position;
            if (_shownNameFor != sw.Id || _shownAssignment != sw.Assignment)
            {
                _shownNameFor = sw.Id;
                _shownAssignment = sw.Assignment;
                _nameLabel.text = Loc.Get("ui.worker.label", sw.Name, AssignmentName(sw.Assignment));
                _nameLabel.style.display = DisplayStyle.Flex;
            }
        }

        string AssignmentName(string assignment) => AssignmentName(_sim, assignment);

        /// <summary>담당 표시 이름: 공정 이름, "재고·출하", "담당 없음".</summary>
        public static string AssignmentName(Simulation sim, string assignment)
        {
            if (assignment == null) return Loc.Get("ui.worker.unassigned");
            var st = WorkerOps.FindStation(sim.Factory, assignment);
            return st != null ? Loc.Get(sim.Data.Process(st.Process).NameKey) : assignment;
        }

        void SpawnFloaters()
        {
            var events = _events();
            if (events == null) return;
            for (int i = 0; i < events.Count; i++)
            {
                if (!(events[i] is ItemProcessed p)) continue;
                var body = FirstWorkerAt(p.StationId);
                if (body == null) continue;
                var f = GetFloater();
                f.Start = body.Root.position + new Vector3(0, (BodyDiameterPx + 4f) / PlaceholderSprites.PixelsPerUnit, 0);
                f.Anchor.position = f.Start;
                f.Age = 0;
                f.Label.style.display = DisplayStyle.Flex;
                f.Label.style.opacity = 1;
            }
        }

        Body FirstWorkerAt(string stationId)
        {
            var workers = _sim.State.Workers;
            for (int i = 0; i < workers.Count && i < _bodies.Count; i++)
                if (workers[i].IsWorkingAt(stationId)) return _bodies[i];
            return null;
        }

        void UpdateFloaters()
        {
            float dt = Time.deltaTime;
            for (int i = 0; i < _floaters.Count; i++)
            {
                var f = _floaters[i];
                if (f.Age < 0) continue;
                f.Age += dt;
                if (f.Age >= FloatSeconds)
                {
                    f.Age = -1;
                    f.Label.style.display = DisplayStyle.None;
                    continue;
                }
                float t = f.Age / FloatSeconds;
                f.Anchor.position = f.Start + new Vector3(0, Mathf.Round(t * FloatRisePx) / PlaceholderSprites.PixelsPerUnit, 0);
                f.Label.style.opacity = t < 0.6f ? 1f : 1f - (t - 0.6f) / 0.4f;
            }
        }

        Floater GetFloater()
        {
            for (int i = 0; i < _floaters.Count; i++) if (_floaters[i].Age < 0) return _floaters[i];
            var anchor = new GameObject("float").transform;
            anchor.SetParent(transform, false);
            var label = _labels.Add(anchor, Vector3.zero, Loc.Get("ui.fx.processed"), "float-text");
            label.style.display = DisplayStyle.None;
            var f = new Floater { Anchor = anchor, Label = label };
            _floaters.Add(f);
            return f;
        }

        Body NewBody()
        {
            var go = new GameObject("worker");
            go.transform.SetParent(transform, false);
            var sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = SpriteCatalog.Get("char_worker", () => PlaceholderSprites.Circle(BodyDiameterPx));
            sr.sortingOrder = SortOrders.Objects;
            sr.spriteSortPoint = SpriteSortPoint.Pivot;
            if (_carrySprite == null) _carrySprite = PlaceholderSprites.OutlinedBox(CarryBoxW, CarryBoxH, new Vector2(0.5f, 0f));
            var box = new GameObject("carry").AddComponent<SpriteRenderer>();
            box.transform.SetParent(go.transform, false);
            box.sprite = _carrySprite;
            box.sortingOrder = SortOrders.Objects;
            box.sortingLayerID = sr.sortingLayerID;
            box.enabled = false;
            // 상자는 몸보다 앞에 보이게 같은 정렬점에서 살짝 위로 (Pivot 정렬이라 y가 같으면 순서로)
            box.spriteSortPoint = SpriteSortPoint.Pivot;
            var face = new GameObject("face").AddComponent<SpriteRenderer>();
            face.transform.SetParent(go.transform, false);
            face.transform.localPosition = new Vector3(0, -0.001f, 0); // 몸보다 앞에 그려지게
            face.sortingOrder = SortOrders.Objects;
            face.sortingLayerID = sr.sortingLayerID;
            face.spriteSortPoint = SpriteSortPoint.Pivot;
            face.color = FaceColor;
            var band = new GameObject("band").AddComponent<SpriteRenderer>();
            band.transform.SetParent(box.transform, false);
            band.transform.localPosition = new Vector3(0, -0.0005f, 0);
            band.sprite = PlaceholderSprites.Band(CarryBoxW, CarryBoxH, new Vector2(0.5f, 0f));
            band.sortingOrder = SortOrders.Objects;
            band.sortingLayerID = sr.sortingLayerID;
            band.spriteSortPoint = SpriteSortPoint.Pivot;
            band.enabled = false;
            return new Body { Root = go.transform, Sprite = sr, Box = box, Band = band, Face = face, WorkerId = -1 };
        }
    }
}
