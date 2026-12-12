using System;
using System.Collections.Generic;
using SofaSoGood.Core.Data;
using SofaSoGood.Core.Sim;
using SofaSoGood.Unity.Data;
using SofaSoGood.Unity.Localization;
using SofaSoGood.Unity.UI;
using SofaSoGood.Unity.View;
using UnityEngine;
using UnityEngine.InputSystem;

namespace SofaSoGood.Unity.Bootstrap
{
    /// <summary>
    /// Boot 씬의 유일한 오브젝트. 데이터 로드 → Simulation 생성 → View/UI 생성 → 매 프레임 고정 스텝 진행 (SPEC 3장).
    /// </summary>
    public sealed class Boot : MonoBehaviour
    {
        /// <summary>현재 실행 중인 Boot (없으면 null).</summary>
        public static Boot Instance { get; private set; }

        readonly List<SimEvent> _events = new List<SimEvent>(64);
        FixedStepRunner _runner;
        int _lastNonZeroSpeed;

        /// <summary>시뮬레이션. 데이터 오류로 시작하지 못했으면 null.</summary>
        public Simulation Simulation { get; private set; }

        /// <summary>데이터 로드 결과.</summary>
        public DataLoadResult DataResult { get; private set; }

        /// <summary>카메라.</summary>
        public CameraController CameraController { get; private set; }

        /// <summary>UI 루트.</summary>
        public UIRoot UI { get; private set; }

        /// <summary>상단 HUD.</summary>
        public HudController Hud { get; private set; }


        /// <summary>월드 라벨 층.</summary>
        public WorldLabels Labels { get; private set; }

        /// <summary>직원 뷰 (선택 상태 포함).</summary>
        public WorkerView Workers { get; private set; }

        /// <summary>디버그 오버레이 (F1). 디버그가 허용되지 않으면 null.</summary>
        public DebugOverlay Overlay { get; private set; }

        /// <summary>대차·파렛트·내려놓는 자리 뷰.</summary>
        public CargoView Cargo { get; private set; }

        /// <summary>주문 패널 (M1.6).</summary>
        public OrdersPanel Orders { get; private set; }

        /// <summary>저장·불러오기 창 (M1.10).</summary>
        public SavePanel Saves { get; private set; }

        /// <summary>다음 Boot가 새 게임 대신 시작할 세이브 (불러오기 → 씬 다시 읽기, M1.10).</summary>
        static SaveFile _pendingLoad;

        /// <summary>직원 패널 (M1.9).</summary>
        public WorkersPanel Staff { get; private set; }

        /// <summary>모델·매장 패널 (M2).</summary>
        public ModelsPanel Models { get; private set; }

        /// <summary>거래처 탭 (M4).</summary>
        public RetailersPanel Retailers { get; private set; }

        /// <summary>경리 실장 소식 팝업 (M2).</summary>
        public NoticePopup News { get; private set; }

        /// <summary>월말 정산 팝업 (M1.7).</summary>
        public SettlementPopup Settlement { get; private set; }

        /// <summary>대차 옮기기 지시 화면.</summary>
        public CartOrderView CartOrders { get; private set; }

        /// <summary>바닥 뷰.</summary>
        public FactoryView FactoryView { get; private set; }

        /// <summary>실행 중인 캡처 시나리오 (명령줄 -scenario). 없으면 null.</summary>
        public CaptureScenario Scenario { get; private set; }

        /// <summary>마지막 프레임에 돌린 스텝 수.</summary>
        public int LastFrameSteps { get; private set; }

        /// <summary>시뮬레이션 보간 비율 (0~1).</summary>
        public float InterpolationAlpha => _runner != null ? (float)_runner.Alpha : 0f;

        /// <summary>이번 프레임에 꺼낸 SimEvent (다음 프레임 시작에 비워진다).</summary>
        public IReadOnlyList<SimEvent> FrameEvents => _events;

        void Awake()
        {
            Instance = this;
            var capture = CaptureArgs.FromCommandLine();
            if (capture != null) CaptureRunner.BeginLogWatch();
            Scenario = capture != null ? CaptureScenarios.Find(capture.ScenarioId) : null;
            if (capture != null && Scenario == null)
                Debug.LogError($"[Boot] 알 수 없는 캡처 시나리오: {capture.ScenarioId}");

            Loc.Init();
            UI = UIRoot.Create(transform);

            IDataSource source = new StreamingAssetsDataSource();
            if (Scenario?.ConfigureData != null) source = Scenario.ConfigureData(source);
            DataResult = DataLoader.Load(source, Loc.DefaultLocale);
            if (!DataResult.Ok)
            {
                foreach (var e in DataResult.Errors)
                {
                    string msg = $"[Data] {e}";
                    if (Scenario != null && Scenario.ExpectDataErrors) Debug.LogWarning(msg);
                    else Debug.LogError(msg);
                }
                DataErrorScreen.Show(UI, DataResult.Errors);
                CameraController = CameraController.Create(transform, 1, 1);
            }
            else
            {
                if (Scenario != null && !Scenario.RealStart) DebugScenarios.UseFourCrew(DataResult.Data); // 캡처 시나리오는 4명 (M1.7R)
                Scenario?.ConfigureSet?.Invoke(DataResult.Data);
                StartGame(DataResult.Data);
            }

            if (capture != null && Scenario != null) CaptureRunner.Attach(gameObject, capture, Scenario);
        }

        void StartGame(DataSet data)
        {
            ulong entropy = Scenario != null ? Scenario.Seed : (ulong)DateTime.UtcNow.Ticks;
            GameState state;
            if (Scenario?.SavePath != null) _pendingLoad = SaveCodec.Deserialize(System.IO.File.ReadAllText(Scenario.SavePath), out _);
            bool loaded = _pendingLoad != null;
            if (loaded)
            {
                state = _pendingLoad.State;
                state.SpeedIndex = data.Config.DefaultSpeedIndex; // 저장 창이 일시정지한 배속은 가져오지 않는다
                _pendingLoad = null;
            }
            else state = Simulation.NewGame(data, entropy, Loc.Get("ui.newgame.default_company"));
            if (Scenario != null) state.SpeedIndex = Scenario.SpeedIndex;
            Simulation = new Simulation(data, state) { AllowDebug = Debug.isDebugBuild };
            _runner = new FixedStepRunner(data.Config.SimStep, data.Config.MaxStepsPerFrame, data.Config.MaxFrameDelta);
            _lastNonZeroSpeed = data.Config.DefaultSpeedIndex;

            Scenario?.Setup?.Invoke(Simulation); // 뷰를 만들기 전에: 시나리오가 대차 수 등을 바꿀 수 있다
            var factory = data.Factory(state.FactoryId);
            CameraController = CameraController.Create(transform, factory.GridW, factory.GridH);
            Labels = WorldLabels.Create(transform, UI, CameraController.Camera);
            FactoryView = FactoryView.Create(transform, factory, data, Labels);
            Cargo = CargoView.Create(transform, Simulation, Labels, () => InterpolationAlpha);
            StationBarsView.Create(transform, Simulation, FactoryView);
            Workers = WorkerView.Create(transform, Simulation, Labels, () => InterpolationAlpha, () => _events);
            CartOrders = CartOrderView.Create(transform, Simulation, Cargo);
            TruckView.Create(transform, Simulation, Labels, FactoryView.MaterialLabel);
            BreakdownView.Create(transform, Simulation, FactoryView, UI, CameraController.Camera);
            if (Scenario != null && Scenario.ZoomIndex >= 0) CameraController.SetZoom(Scenario.ZoomIndex);
            CameraController.PointerBlocked = UI.IsPointerOverUI;
            Hud = new HudController(UI, Simulation, CameraController);
            Orders = new OrdersPanel(UI, Simulation, Hud.Root);
            Staff = new WorkersPanel(UI, Simulation, Hud.Root);
            Models = new ModelsPanel(UI, Simulation, Hud.Root);
            Retailers = new RetailersPanel(UI, Simulation, Hud.Root);
            Orders.Opened += () => { Staff.SetVisible(false); Models.SetVisible(false); Retailers.SetVisible(false); };
            Staff.Opened += () => { Orders.SetVisible(false); Models.SetVisible(false); Retailers.SetVisible(false); };
            Models.Opened += () => { Orders.SetVisible(false); Staff.SetVisible(false); Retailers.SetVisible(false); };
            Retailers.Opened += () => { Orders.SetVisible(false); Staff.SetVisible(false); Models.SetVisible(false); };
            Saves = new SavePanel(UI, Simulation, Hud.Root, LoadGame) { Toast = Hud.ShowText };
            if (loaded) Hud.ShowText(Loc.Get("notice.loaded"));
            Settlement = new SettlementPopup(UI, Simulation);
            News = new NoticePopup(UI, Simulation);
            if (Simulation.AllowDebug)
            {
                Overlay = new DebugOverlay(UI, Simulation);
                if (Scenario != null && Scenario.DebugOverlay) Overlay.SetVisible(true);
            }
            Scenario?.ViewSetup?.Invoke(this); // HUD·초상까지 만든 뒤
        }

        void Update()
        {
            _events.Clear();
            if (Simulation == null) return;
            HandleInput();
            HandlePointer();

            double speed = Simulation.SpeedMultiplier;
            // 캡처 중에는 captureDeltaTime으로 고정된 deltaTime을 써서 결과가 실행 속도와 무관하게 같아지게 한다
            float frameDelta = CaptureRunner.Active ? Time.deltaTime : Time.unscaledDeltaTime;
            int steps = _runner.Consume(frameDelta, speed);
            if (steps == 0 && Simulation.PendingCommands > 0) Simulation.ApplyCommands(); // 일시정지 중에도 커맨드(배속 해제 등)는 처리
            double dt = _runner.StepSeconds;
            for (int i = 0; i < steps; i++) Simulation.Step(dt);
            LastFrameSteps = steps;
            Simulation.DrainEvents(_events);
            for (int i = 0; i < _events.Count; i++)
            {
                if (_events[i] is StallWarning sw) Debug.LogWarning($"[Stall] {sw.Reason} ({sw.Seconds:F0}s) ui.debug.stall.{sw.Reason}");
                else if (_events[i] is Notice nt) Hud.ShowNotice(nt.Key);
                else if (_events[i] is MaterialOverflow mo) Debug.LogWarning($"[Material] 파렛트 자리가 모자라 {mo.ProductId} {mo.Dropped}개를 버림");
                else HandleOrderEvent(_events[i]);
            }
            if (Scenario?.Script != null) RunScenarioScript(frameDelta);
            Hud.Refresh(frameDelta);
            Orders.Refresh();
            Staff.Refresh();
            Models.Refresh();
            Retailers.Refresh();
            News.Refresh(Settlement.Visible);
            Overlay?.Refresh(frameDelta);
        }

        float _scriptTime;
        int _scriptNext;

        /// <summary>캡처 시나리오의 정해진 시각 조작 (마우스 대신).</summary>
        void RunScenarioScript(float dt)
        {
            _scriptTime += dt;
            while (_scriptNext < Scenario.Script.Length && Scenario.Script[_scriptNext].At <= _scriptTime) Scenario.Script[_scriptNext++].Do(this);
        }

        /// <summary>주문·트럭·정산 이벤트 → 토스트·팝업 (M1.6·M1.7).</summary>
        void HandleOrderEvent(SimEvent e)
        {
            var s = Simulation.State;
            switch (e)
            {
                case OfferCreated oc:
                {
                    var o = s.Offers.Find(x => x.Id == oc.OfferId);
                    if (o != null) Hud.ShowText(Loc.Get("notice.offer_new", ClientName(o.ClientId), ProductName(o.ProductId), o.Qty));
                    break;
                }
                case TruckArrived ta:
                {
                    if (ta.Kind == Core.Model.TruckKind.Material)
                    {
                        // 함께 도착한 자재를 모델별 총량으로 (M3 0부): "기본형 침대 10개 · 수납형 침대 4개"
                        string list = null;
                        foreach (var l in ta.Loads)
                        {
                            string one = Loc.Get("notice.model_qty", ProductName(l.ModelId), l.Qty);
                            list = list == null ? one : Loc.Get("ui.join", list, one);
                        }
                        if (list != null) Hud.ShowText(Loc.Get("notice.truck_material", list));
                        break;
                    }
                    var o = s.Order(ta.OrderId);
                    if (o != null) Hud.ShowText(Loc.Get("notice.truck_pickup", ProductName(o.ProductId), o.Qty));
                    break;
                }
                case OrderCompleted done:
                {
                    var o = s.Order(done.OrderId);
                    if (o != null) Hud.ShowText(Loc.Get(done.LateDays > 0 ? "notice.order_paid_late" : "notice.order_paid", ProductName(o.ProductId), MoneyFormat.Format(done.Paid, Simulation.Data.Config.CurrencySymbolKey), done.LateDays));
                    break;
                }
                case OrderReady ready:
                {
                    var o = s.Order(ready.OrderId);
                    if (o != null) Hud.ShowText(Loc.Get("notice.order_ready", ProductName(o.ProductId), o.Qty));
                    break;
                }
                case OrderLate late:
                {
                    var o = s.Order(late.OrderId);
                    if (o != null) Hud.ShowText(Loc.Get("notice.order_late", ProductName(o.ProductId), o.Delivered, o.Qty));
                    break;
                }
                case MonthSettled ms:
                    // 자동 저장: 매월 1일 정산 직후 (M1.10). 캡처 시나리오는 저장하지 않는다
                    if (Scenario == null && SaveService.Save(SaveService.AutoSlot, Simulation.State)) Hud.ShowText(Loc.Get("notice.autosaved"));
                    Settlement.Show(ms.Report);
                    break;
                case WorkerHired wh:
                    Hud.ShowText(Loc.Get("notice.worker_hired", Simulation.State.Worker(wh.WorkerId)?.Name));
                    break;
                case WorkerFired wf:
                    Hud.ShowText(Loc.Get("notice.worker_fired", wf.Name, MoneyFormat.Format(wf.Severance, Simulation.Data.Config.CurrencySymbolKey)));
                    break;
                case CandidatesArrived ca:
                    Hud.ShowText(Loc.Get("notice.candidates", ca.Count));
                    break;
                case StationBroken sb:
                    // 고장 나면 수리 기사를 자동으로 부른다: 토스트 하나로 고장과 수리비를 함께 알린다
                    Hud.ShowText(Loc.Get("notice.station_broken", StationName(sb.StationId), MoneyFormat.Format(Simulation.Data.Events.Breakdown.RepairCost, Simulation.Data.Config.CurrencySymbolKey)));
                    break;
                case StationRepaired sr:
                    Hud.ShowText(Loc.Get("notice.station_repaired", StationName(sr.StationId)));
                    break;
                case ModelUnlocked mu:
                    News.Enqueue(Loc.Get("ui.news.model.title"), Loc.Get("ui.news.model.text", ProductName(mu.ModelId)));
                    break;
                case ModelRetired mr:
                    Hud.ShowText(Loc.Get("notice.model_retired", ProductName(mr.ModelId)));
                    break;
                case RetailerOpened rt:
                    Hud.ShowText(Loc.Get("notice.retailer_open", ClientName(rt.RetailerId)));
                    break;
                case RetailerStageUp su:
                    Hud.ShowText(Loc.Get("notice.clerk", ClientName(su.RetailerId), Loc.Get(SofaSoGood.Core.Systems.Stock.Retailer(s, su.RetailerId)?.CommentKey ?? string.Empty)));
                    break;
                case RetailerMissedDue md:
                    Hud.ShowText(Loc.Get("notice.clerk", ClientName(md.RetailerId), Loc.Get("clerk.retailer.late")));
                    break;
                case HireAdvised _:
                    News.Enqueue(Loc.Get("ui.news.hire.title"), Loc.Get("clerk.hire"));
                    break;
                case RetailerPaused rp:
                    Hud.ShowText(Loc.Get("notice.retailer_paused", ClientName(rp.RetailerId)));
                    break;
                case MaterialsNoCash nc:
                    Hud.ShowText(Loc.Get("notice.materials_no_cash", ProductName(nc.ModelId)));
                    break;
                case RetailOrderCreated rn:
                {
                    var o = s.Order(rn.OrderId);
                    if (o != null) Hud.ShowText(Loc.Get("notice.retail_order", ClientName(o.ClientId), ProductName(o.ProductId), o.Qty));
                    break;
                }
                case RetailOrderCancelled rx:
                    Hud.ShowText(Loc.Get("notice.retail_cancelled", ClientName(rx.RetailerId), ProductName(rx.ModelId), rx.Qty));
                    break;
                case GameOverWarning gw:
                    Hud.ShowText(Loc.Get("notice.bankruptcy_warning", gw.Months));
                    break;
            }
        }

        string ClientName(string id)
        {
            foreach (var c in Simulation.Data.Clients) if (c.Id == id) return Loc.Get(c.NameKey);
            var r = Simulation.Data.Retail.Retailer(id);
            if (r != null) return Loc.Get(r.NameKey);
            return id;
        }

        string StationName(string id)
        {
            var st = Simulation.State.Station(id);
            var p = st != null ? Simulation.Data.Process(st.Process) : null;
            return p != null ? Loc.Get(p.NameKey) : id;
        }

        string ProductName(string id)
        {
            var p = Simulation.Data.Product(id);
            return p != null ? Loc.Get(p.NameKey) : id;
        }

        void HandleInput()
        {
            var kb = Keyboard.current;
            if (kb == null) return;
            var cfg = Simulation.Data.Config;
            int cur = Simulation.State.SpeedIndex;
            if (cur > 0) _lastNonZeroSpeed = cur;

            if (kb.spaceKey.wasPressedThisFrame) RequestSpeed(cur == 0 ? _lastNonZeroSpeed : 0);
            else if (kb.digit0Key.wasPressedThisFrame || kb.backquoteKey.wasPressedThisFrame) RequestSpeed(0);
            else if (kb.digit1Key.wasPressedThisFrame) RequestSpeed(1);
            else if (kb.digit2Key.wasPressedThisFrame) RequestSpeed(2);
            else if (kb.digit3Key.wasPressedThisFrame) RequestSpeed(3);
            else if (kb.f9Key.wasPressedThisFrame && Simulation.AllowDebug) RequestSpeed(SpeedTable.DebugIndex(cfg));
            else if (kb.f10Key.wasPressedThisFrame && Simulation.AllowDebug) DebugScenarios.AddSampleOrders(Simulation);
            else if (kb.f2Key.wasPressedThisFrame && Simulation.AllowDebug)
            {
                Simulation.Enqueue(new DebugAddCashCommand());
                Hud.ShowText(Loc.Get("notice.debug_cash", MoneyFormat.Format(Simulation.Data.Config.DebugCashAmount, Simulation.Data.Config.CurrencySymbolKey)));
            }
            else if (kb.f3Key.wasPressedThisFrame && Simulation.AllowDebug) Simulation.Enqueue(new DebugSpawnOfferCommand());
            else if (kb.f1Key.wasPressedThisFrame && Overlay != null) Overlay.SetVisible(!Overlay.Visible);
        }

        /// <summary>
        /// 클릭: 직원 클릭 → 선택. 선택 중 스테이션·창고 클릭 → AssignWorker. 빈 곳 클릭·우클릭·Esc → 선택 해제.
        /// 드래그(카메라 이동)와 UI 위 클릭은 무시한다.
        /// </summary>
        void HandlePointer()
        {
            var mouse = Mouse.current;
            if (mouse == null || Workers == null) return;
            var kb = Keyboard.current;
            if ((kb != null && kb.escapeKey.wasPressedThisFrame) || mouse.rightButton.wasReleasedThisFrame && !CameraController.LastPressWasDrag)
            {
                Workers.Select(-1);
                CartOrders.Cancel();
                return;
            }
            UpdateCartHover(mouse.position.ReadValue());
            if (!mouse.leftButton.wasReleasedThisFrame || CameraController.LastPressWasDrag) return;
            Vector2 screen = mouse.position.ReadValue();
            if (UI.IsPointerOverUI(screen)) return;
            Vector2 world = CameraController.Camera.ScreenToWorldPoint(new Vector3(screen.x, screen.y, 0));
            int hit = Workers.HitTest(world);
            if (hit >= 0)
            {
                Workers.Select(hit);
                CartOrders.Select(-1);
                return;
            }
            if (Workers.SelectedId >= 0)
            {
                string target = FactoryPicker.Pick(Simulation.Factory, world);
                if (target != null)
                {
                    Simulation.Enqueue(new AssignWorkerCommand(Workers.SelectedId, target));
                    return;
                }
            }
            Workers.Select(-1);
            ClickCart(world);
        }

        /// <summary>대차 클릭 → 선택(선택한 대차를 다시 클릭하면 해제), 선택 중 바닥 칸 클릭 → 대차 옮기기 지시.</summary>
        void ClickCart(Vector2 world)
        {
            int cart = CartOrders.HitTest(world);
            if (cart >= 0) { CartOrders.Select(cart == CartOrders.SelectedId ? -1 : cart); return; }
            if (CartOrders.SelectedId < 0) return;
            var tile = TileAt(world);
            if (!Simulation.Context.Map.InBounds(tile.X, tile.Y)) { CartOrders.Select(-1); return; }
            string reject = CartOrders.Order(tile);
            if (reject != null) Hud.ShowText(reject);
        }

        void UpdateCartHover(Vector2 screen)
        {
            if (CartOrders.SelectedId < 0) return;
            if (UI.IsPointerOverUI(screen)) { CartOrders.SetHover(null); return; }
            CartOrders.SetHover(TileAt(CameraController.Camera.ScreenToWorldPoint(new Vector3(screen.x, screen.y, 0))));
        }

        static GridPos TileAt(Vector2 world)
        {
            var g = IsoMapper.WorldToGrid(world);
            return new GridPos(g.x, g.y);
        }

        /// <summary>세이브로 게임을 다시 시작한다: 씬을 다시 읽고 새 Boot가 이 상태로 시작한다 (모든 뷰를 코드로 만들므로 씬 재시작이 가장 깨끗하다).</summary>
        public void LoadGame(SaveFile file)
        {
            if (file == null) return;
            _pendingLoad = file;
            UnityEngine.SceneManagement.SceneManager.LoadScene(UnityEngine.SceneManagement.SceneManager.GetActiveScene().buildIndex);
        }

        /// <summary>배속 변경 커맨드를 넣는다.</summary>
        public void RequestSpeed(int speedIndex) => Simulation?.Enqueue(new SetSpeedCommand(speedIndex));

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }
    }
}
