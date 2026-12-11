using System;
using System.Collections.Generic;
using SofaSoGood.Core.Data;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Systems;

namespace SofaSoGood.Core.Sim
{
    /// <summary>GameState + 시스템 + 커맨드 큐 + 이벤트 큐. Step 한 번이 고정 스텝 하나다.</summary>
    public sealed class Simulation
    {
        readonly Queue<ICommand> _commands = new Queue<ICommand>();
        readonly EventQueue _events = new EventQueue();
        readonly List<ISimSystem> _systems = new List<ISimSystem>();
        readonly StepContext _ctx;

        /// <summary>현재 상태 (View는 읽기만).</summary>
        public GameState State { get; }

        /// <summary>게임 데이터.</summary>
        public DataSet Data { get; }

        /// <summary>현재 공장 정의.</summary>
        public FactoryDef Factory => _ctx.Factory;

        /// <summary>현재 공장 걷기 맵.</summary>
        public Path.GridMap Map => _ctx.Map;

        /// <summary>걷기 경로 탐색기.</summary>
        public Path.AStar PathFinder => _ctx.PathFinder;

        /// <summary>물건 자리 목록.</summary>
        public SpotTable Spots => _ctx.Spots;

        /// <summary>스텝 문맥 (테스트·디버그 조회용. 상태 변경은 커맨드로).</summary>
        public StepContext Context => _ctx;

        /// <summary>디버그 커맨드 허용 여부.</summary>
        public bool AllowDebug
        {
            get => _ctx.AllowDebug;
            set => _ctx.AllowDebug = value;
        }

        /// <summary>기존 상태(새 게임 또는 로드)로 만든다.</summary>
        public Simulation(DataSet data, GameState state)
        {
            Data = data ?? throw new ArgumentNullException(nameof(data));
            State = state ?? throw new ArgumentNullException(nameof(state));
            var factory = data.Factory(state.FactoryId) ?? throw new ArgumentException("unknown factory " + state.FactoryId);
            // 배치가 늘어난 뒤의 옛 세이브: 새 스테이션 상태를 채운다
            for (int i = state.Stations.Count; i < factory.Stations.Length; i++) state.Stations.Add(new StationState { Id = factory.Stations[i].Id, Process = factory.Stations[i].Process });
            AddBusinessStates(data, state);
            var map = Path.GridMap.Build(factory);
            _ctx = new StepContext { Data = data, Rng = new Rng(state.Rng), Events = _events, Factory = factory, Map = map, PathFinder = new Path.AStar(map), CartPlanner = new Path.CartPlanner(map), Spots = new SpotTable(factory) };
            // Step 순서는 SPEC 3장
            _systems.Add(new ClockSystem());
            _systems.Add(new OfferSystem());
            _systems.Add(new RetailSystem());
            _systems.Add(new TruckSystem());
            _systems.Add(new MoneySystem());
            _systems.Add(new HiringSystem());
            _systems.Add(new BreakdownSystem());
            _systems.Add(new LogisticsSystem());
            _systems.Add(new WorkerSystem());
            _systems.Add(new ProductionSystem());
            Logistics.RefreshCartBlocks(state, _ctx); // 첫 스텝 전에도 걷기 맵에 대차·물건 칸이 있다
            ClearStockSpots(state);
        }

        /// <summary>상태에 없는 자사 모델·매장을 채운다 (새 게임, 옛 세이브, 데이터 추가).</summary>
        static void AddBusinessStates(DataSet data, GameState s)
        {
            foreach (var m in data.Business.Models) if (Stock.Model(s, m.Id) == null) s.Models.Add(new ModelState { ModelId = m.Id });
            foreach (var r in data.Retail.Retailers) if (Stock.Retailer(s, r.Id) == null) s.Retailers.Add(new RetailerState { RetailerId = r.Id, Relation = data.Retail.Rules.RelationStart });
        }

        /// <summary>재고 칸이 생기기 전 세이브: 그 칸에 세워 둔 대차를 가까운 빈 칸으로 옮기고, 그 칸으로 옮기라는 지시를 지운다.</summary>
        void ClearStockSpots(GameState s)
        {
            foreach (var sp in _ctx.Spots.Stock)
            {
                s.CartOrders.RemoveAll(o => o.Target.Equals(sp.Pos));
                var c = s.CartParkedAt(sp.Pos);
                if (c == null || c.ReservedBy >= 0 || c.HaulerId >= 0) continue;
                var p = Logistics.ParkTileNear(s, _ctx, sp.Pos, Factory.Stations[0].OperatorSpots[0]);
                if (p.HasValue) c.ParkPos = p.Value;
                Logistics.RefreshCartBlocks(s, _ctx);
            }
        }

        /// <summary>새 게임 상태를 만든다. 시드는 config.rngSeed, 그것이 0이면 entropySeed를 쓴다.</summary>
        public static GameState NewGame(DataSet data, ulong entropySeed, string companyName = null)
        {
            ulong seed = data.Config.RngSeed != 0 ? data.Config.RngSeed : entropySeed;
            var s = new GameState
            {
                Seed = seed,
                Rng = Rng.CreateState(seed),
                SpeedIndex = data.Config.DefaultSpeedIndex,
                FactoryId = data.Config.StartFactory,
                CompanyName = companyName,
                Cash = data.Config.StartCash,
            };
            var f = data.Factory(s.FactoryId);
            foreach (var st in f.Stations) s.Stations.Add(new StationState { Id = st.Id, Process = st.Process });
            var spots = new SpotTable(f);
            int cartId = 1;
            foreach (var p in f.Carts)
            {
                var sp = spots.At(p);
                s.Carts.Add(sp != null ? new Cart { Id = cartId++, SpotId = sp.Id } : new Cart { Id = cartId++, Parked = true, ParkPos = p });
            }
            foreach (var sp in spots.All)
                if (sp.Kind == SpotKind.Drop) s.DropSlots.Add(new DropSlot { SpotId = sp.Id });
            var rng = new Rng(s.Rng);
            var map = Path.GridMap.Build(f);
            foreach (var p in f.Carts) map.SetCart(p, true);
            var assigns = data.Config.StartAssignments;
            for (int i = 0; i < data.Config.StartWorkers; i++)
            {
                string a = assigns != null && i < assigns.Length ? assigns[i] : null;
                s.Workers.Add(WorkerOps.CreateRandom(s, data, rng, a, WorkerSystem.FreeTileNear(s, map, WorkerOps.HomeSpot(f, a))));
            }
            AddBusinessStates(data, s);
            s.Candidates = WorkerOps.CreateCandidates(s, data, rng, true); // 첫 달 지원자 (체력 보장 1명, M1.9)
            s.Rng = rng.State;
            return s;
        }

        /// <summary>현재 달력 날짜.</summary>
        public CalendarDate Date => Calendar.FromTotalDays(Data.Config, State.TotalDays);

        /// <summary>현재 배속 배율.</summary>
        public double SpeedMultiplier => SpeedTable.Multiplier(Data.Config, State.SpeedIndex);

        /// <summary>커맨드를 넣는다. 다음 Step 시작에 처리된다.</summary>
        public void Enqueue(ICommand command)
        {
            if (command != null) _commands.Enqueue(command);
        }

        /// <summary>처리 대기 중인 커맨드 수.</summary>
        public int PendingCommands => _commands.Count;

        /// <summary>대기 중인 커맨드를 시간 진행 없이 처리한다. 일시정지 중(스텝 0회) 프레임에서만 쓴다.</summary>
        public void ApplyCommands()
        {
            while (_commands.Count > 0) _commands.Dequeue().Execute(State, _ctx);
        }

        /// <summary>고정 스텝 하나를 진행한다: 커맨드 처리 → 시스템 순서대로.</summary>
        public void Step(double dt)
        {
            _ctx.Dt = dt;
            ApplyCommands();
            for (int i = 0; i < _systems.Count; i++) _systems[i].Step(State, _ctx);
            State.Tick++;
            State.SimTime += dt;
        }

        /// <summary>쌓인 이벤트를 into에 옮긴다.</summary>
        public void DrainEvents(List<SimEvent> into) => _events.DrainTo(into);
    }
}
