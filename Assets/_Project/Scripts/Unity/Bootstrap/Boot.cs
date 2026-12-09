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

        /// <summary>아이템 상자 뷰.</summary>
        public ItemStackView Items { get; private set; }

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
                StartGame(DataResult.Data);
            }

            if (capture != null && Scenario != null) CaptureRunner.Attach(gameObject, capture, Scenario);
        }

        void StartGame(DataSet data)
        {
            ulong entropy = Scenario != null ? Scenario.Seed : (ulong)DateTime.UtcNow.Ticks;
            var state = Simulation.NewGame(data, entropy, Loc.Get("ui.newgame.default_company"));
            if (Scenario != null) state.SpeedIndex = Scenario.SpeedIndex;
            Simulation = new Simulation(data, state) { AllowDebug = Debug.isDebugBuild };
            _runner = new FixedStepRunner(data.Config.SimStep, data.Config.MaxStepsPerFrame);
            _lastNonZeroSpeed = data.Config.DefaultSpeedIndex;

            var factory = data.Factory(state.FactoryId);
            CameraController = CameraController.Create(transform, factory.GridW, factory.GridH);
            Labels = WorldLabels.Create(transform, UI, CameraController.Camera);
            FactoryView = FactoryView.Create(transform, factory, data, Labels);
            Items = ItemStackView.Create(transform, Simulation, FactoryView, Labels);
            StationBarsView.Create(transform, Simulation, FactoryView);
            Scenario?.Setup?.Invoke(Simulation);
            if (Scenario != null) CameraController.SetZoom(Scenario.ZoomIndex);
            CameraController.PointerBlocked = UI.IsPointerOverUI;
            Hud = new HudController(UI, Simulation, CameraController);
        }

        void Update()
        {
            _events.Clear();
            if (Simulation == null) return;
            HandleInput();

            double speed = Simulation.SpeedMultiplier;
            // 캡처 중에는 captureDeltaTime으로 고정된 deltaTime을 써서 결과가 실행 속도와 무관하게 같아지게 한다
            float frameDelta = CaptureRunner.Active ? Time.deltaTime : Time.unscaledDeltaTime;
            int steps = _runner.Consume(frameDelta, speed);
            if (steps == 0 && Simulation.PendingCommands > 0) Simulation.ApplyCommands(); // 일시정지 중에도 커맨드(배속 해제 등)는 처리
            double dt = _runner.StepSeconds;
            for (int i = 0; i < steps; i++) Simulation.Step(dt);
            LastFrameSteps = steps;
            Simulation.DrainEvents(_events);
            Hud.Refresh();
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
        }

        /// <summary>배속 변경 커맨드를 넣는다.</summary>
        public void RequestSpeed(int speedIndex) => Simulation?.Enqueue(new SetSpeedCommand(speedIndex));

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }
    }
}
